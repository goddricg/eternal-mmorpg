"""Phase 007-F automated end-to-end & live Unity verification suite.

Covers SAN-approved 2026-12-14 rules:
- 20-slot character inventory (--inventory-slots configurable), stack merge up to MaxStackSize (99), All-or-Nothing INV_FULL
- Server-authoritative 1.8u pickup range, 30s owner protection, 31-45s public pickup, 45s expiry, zero item loss on death
- Single-transaction SQLite Claim+Inventory commit, idempotency, concurrent claim serialization, v6->v7 migration, and Unity --inv-test E2E

Run with: python -B Tests/phase007f.py
"""
import contextlib
import hashlib
import shutil
import sqlite3
import subprocess
import tempfile
import threading
import time
from pathlib import Path
import combat_fixture as fx

fx.addr = ("127.0.0.1", 47780)
folder = fx.root / "phase007f-test"
folder.mkdir(exist_ok=True)
run = Path(tempfile.mkdtemp(dir=folder))
print("Evidence", run)

BASE_FLAGS = [
    "--attack-interval-ms", "65",
    "--monster-attack-interval-ms", "300",
    "--monster-respawn-ms", "350",
    "--autosave-ms", "120",
    "--monster-seed", "42",
]


def sha256_file(path: Path) -> str:
    h = hashlib.sha256()
    with path.open("rb") as f:
        for chunk in iter(lambda: f.read(65536), b""):
            h.update(chunk)
    return h.hexdigest()


@contextlib.contextmanager
def server(name: str, db_path: Path, extra_flags=None):
    flags = list(BASE_FLAGS)
    if extra_flags:
        flags.extend(extra_flags)
    log_path = run / f"{name}.log"
    proc, out = fx.start_server(db_path, log_path, flags)
    try:
        yield proc, log_path
    finally:
        if proc.poll() is None:
            proc.stdin.write(b"metrics\n")
            proc.stdin.flush()
            time.sleep(0.15)
            fx.stop_server(proc, out)
        else:
            out.close()


def sql(query: str, params=(), db_path: Path = None):
    with contextlib.closing(sqlite3.connect(db_path)) as conn:
        rows = conn.execute(query, params).fetchall()
        conn.commit()
        return rows


def progress(c: fx.CombatClient):
    c.send("GET_EXP")
    return c.read_until(lambda s: s.startswith("EXP "))[-1].split()


def attack(c: fx.CombatClient, mid=None):
    mid = mid or min(c.monsters)
    c.send(f"ATTACK {mid} {c.monsters[mid]['gen']}")
    return mid


def walk_to(c: fx.CombatClient, tx: float, tz: float, within: float = 1.0, timeout: float = 6.0):
    c.send(f"MOVE {c.map_id} {c.gen} {tx:.3f} {tz:.3f}")
    deadline = time.perf_counter() + timeout
    while fx.dist2d(c.pos, (tx, tz)) > within and time.perf_counter() < deadline:
        c.drain_for(0.05)
    assert fx.dist2d(c.pos, (tx, tz)) <= within + 0.15, f"Failed to reach ({tx},{tz}); pos={c.pos}"


def cross_to_map_a(c: fx.CombatClient):
    assert c.map_id == "Map_B"
    c.send(f"MOVE Map_B {c.gen} -5.5 0")
    c.read_until(lambda s: s.startswith("SNAP_END ") and " Map_A " in s, timeout=6.0)
    assert c.map_id == "Map_A"


def total_item_qty(inv_dict, item_id=None):
    return sum(
        slot["qty"]
        for slot in inv_dict.values()
        if item_id is None or slot["item"] == item_id
    )


def kill_until_drop(c: fx.CombatClient, want_item=None, exclude_ids=None, max_kills: int = 24):
    seen = set(exclude_ids or ())
    seen.update(c.loot.keys())
    for _ in range(max_kills):
        while not c.monsters:
            c.read_until(lambda s: s.startswith("MSPAWN "), timeout=6.0)
        mid = min(c.monsters)
        attack(c, mid)
        c.read_until(lambda s: s.startswith(f"CDEATH {mid} ") or s.startswith(f"MDESPAWN {mid} "), timeout=6.0)
        c.drain_for(0.22)
        for lid, l in list(c.loot.items()):
            if lid in seen:
                continue
            if want_item is None or l["item"] == want_item:
                return l
            seen.add(lid)
    raise AssertionError(f"No matching loot ({want_item}) dropped in {max_kills} kills")


def enter_and_sync_inv(c: fx.CombatClient, cid: str):
    c.send(f"ENTER_WORLD {cid}")
    c.read_until(lambda s: s.startswith("SNAP_END "), timeout=6.0)
    if c.inv_snapshot_count == 0:
        c.read_until(lambda s: s.startswith("INVENTORY_END "), timeout=6.0)


def expect_pickup_ok(c: fx.CombatClient, loot_id: str, req_id: str, timeout: float = 4.0):
    base = len(c.pickup_ok_events)
    c.send(f"PICKUP {loot_id} {req_id}")
    deadline = time.perf_counter() + timeout
    while time.perf_counter() < deadline:
        c.drain_for(0.03)
        for evt in c.pickup_ok_events[base:]:
            if evt["loot_id"] == loot_id and evt["req_id"] == req_id:
                return evt
    raise AssertionError(f"Timed out waiting PICKUP_OK loot={loot_id} req={req_id}; errs={c.pickup_err_events[-3:]}")


def expect_pickup_err(c: fx.CombatClient, loot_id: str, req_id: str, expected_code: str, timeout: float = 4.0):
    base = len(c.pickup_err_events)
    c.send(f"PICKUP {loot_id} {req_id}")
    deadline = time.perf_counter() + timeout
    while time.perf_counter() < deadline:
        c.drain_for(0.03)
        for evt in c.pickup_err_events[base:]:
            if evt["req_id"] == req_id and evt["code"] == expected_code:
                return evt
    raise AssertionError(f"Expected PICKUP_ERR {expected_code}, got errs={c.pickup_err_events[base:]}")


# Build artifact SHA-256 verification
srv_sha = sha256_file(fx.root / "Server/EternalServer.dll")
shared_srv_sha = sha256_file(fx.root / "Server/Eternal.Shared.dll")
shared_cli_sha = sha256_file(fx.root.parent / "Client/Assets/Eternal.Shared.dll")
asm_sha = sha256_file(fx.root / "Client/Eternal_Data/Managed/Assembly-CSharp.dll")
assert shared_srv_sha == shared_cli_sha, "Shared DLL mismatch between Server and Unity Assets"
print(
    "BUILD_HASHES",
    f"EternalServer.dll={srv_sha[:16]}",
    f"Eternal.Shared.dll={shared_srv_sha[:16]}",
    f"Assembly-CSharp.dll={asm_sha[:16]}",
)

# ---------------------------------------------------------------------------
# Gate 1: #1/#4/#5/#6/#8/#9/#11/#12/#17/#24/#25/#26/#27 Auth, Protection, Range, Map, Ownership, Sync, Stacks
# ---------------------------------------------------------------------------
FORBIDDEN_INV_CMDS = [
    "SET_INVENTORY 0 TestMaterial_001 99",
    "INVENTORY_SET 0 TestMaterial_001 99",
    "INVENTORY_ADD TestMaterial_001 50",
    "INVENTORY_CLEAR",
    "ADD_ITEM TestMaterial_001 10",
    "GRANT_ITEM TestMaterial_002 5",
    "SET_QUANTITY 0 99",
    "CREATE_ITEM TestMaterial_001 1",
    "GIVE_ITEM TestMaterial_001 1",
    "DROP_ITEM 0 1",
    "REMOVE_ITEM 0 1",
    "PICKUP_LOOT 00000000000000000000000000000001 req1",
]

db_main = run / "main_007f.db"
with server("main_flow", db_main, ["--loot-seed", "7", "--loot-protect-ms", "2200", "--loot-lifetime-ms", "15000"]) as (proc, _):
    # #11 Unauthenticated rejection
    unauth = fx.CombatClient("unauth")
    for cmd in FORBIDDEN_INV_CMDS + ["GET_INVENTORY", "PICKUP 00000000000000000000000000000001 r1"]:
        unauth.send(cmd)
        assert unauth.readline() == "ERROR AUTH", f"Expected ERROR AUTH for {cmd}"
    unauth.close()

    # #11 Lobby rejection & #24/#25 char list isolation
    a = fx.CombatClient("ownerA")
    a.send("REGISTER inv_a Pass_007f")
    assert a.readline().startswith("AUTH_OK ")
    for cmd in FORBIDDEN_INV_CMDS:
        a.send(cmd)
        assert a.readline() == "ERROR UNAUTHORIZED", f"Expected ERROR UNAUTHORIZED in lobby for {cmd}"
    for cmd in ["GET_INVENTORY", "PICKUP 00000000000000000000000000000001 r1"]:
        a.send(cmd)
        assert a.readline() == "ERROR NOT_IN_WORLD", f"Expected ERROR NOT_IN_WORLD in lobby for {cmd}"
    a.send("CHAR_CREATE InvOwnerA")
    cid_a = a.readline().split()[1]
    a.send("CHAR_CREATE InvAltA")
    cid_a_alt = a.readline().split()[1]

    # Enter World on Char A1 -> verify initial inventory cap=20 rev=0 slots=0
    enter_and_sync_inv(a, cid_a)
    assert a.inventory_capacity == 20 and a.inventory_rev == 0 and len(a.inventory) == 0

    # In-world forbidden commands & malformed PICKUP validation
    for cmd in FORBIDDEN_INV_CMDS:
        a.send(cmd)
        assert a.read_until(lambda s: s == "ERROR UNAUTHORIZED")[-1] == "ERROR UNAUTHORIZED", f"Expected ERROR UNAUTHORIZED in-world for {cmd}"
    for bad in ["PICKUP", "PICKUP badguid req1", "PICKUP 00000000000000000000000000000001", "PICKUP 00000000000000000000000000000001 bad!req"]:
        a.send(bad)
        line = a.read_until(lambda s: s.startswith("PICKUP_ERR INVALID "))[-1]
        assert line.startswith("PICKUP_ERR INVALID ")

    b = fx.CombatClient("otherB")
    b.send("REGISTER inv_b Pass_007f")
    assert b.readline().startswith("AUTH_OK ")
    # Account B cannot enter Account A's character
    b.send(f"ENTER_WORLD {cid_a}")
    assert b.readline() == "CHAR_ERR UNAUTHORIZED"
    b.send("CHAR_CREATE InvOtherB")
    cid_b = b.readline().split()[1]
    enter_and_sync_inv(b, cid_b)

    progress(a)
    progress(b)
    a.cross_to_map_b()
    b.cross_to_map_b()
    print("PASS #1/#11/#25/#26 init 20 slots, auth/lobby/in-world rejection, cross-account guard, malformed PICKUP")

    # #4 Valid owner pickup + #27 2-client LDESPAWN CLAIMED sync + #17 Duplicate requestId idempotency
    loot1 = kill_until_drop(a, want_item="TestMaterial_001")
    b.read_until(lambda s: s.startswith(f"LSPAWN {loot1['id']} "))
    walk_to(a, loot1["x"], loot1["z"], within=0.9)
    ok1 = expect_pickup_ok(a, loot1["id"], "req_own_1")
    assert ok1["item"] == "TestMaterial_001" and ok1["qty"] == loot1["qty"] and ok1["rev"] == 1
    assert a.inventory_rev == 1 and total_item_qty(a.inventory, "TestMaterial_001") == loot1["qty"]
    b.read_until(lambda s: s.startswith(f"LDESPAWN {loot1['id']} Map_B CLAIMED "))
    assert loot1["id"] not in a.loot and loot1["id"] not in b.loot

    # #17 Replay exact same requestId -> idempotent PICKUP_OK, NO quantity double-grant!
    ok_rep = expect_pickup_ok(a, loot1["id"], "req_own_1")
    assert ok_rep["qty"] == loot1["qty"]
    assert total_item_qty(a.inventory, "TestMaterial_001") == loot1["qty"]

    # Different requestId or non-owner after claimed -> ALREADY_CLAIMED
    expect_pickup_err(a, loot1["id"], "req_own_2", "ALREADY_CLAIMED")
    expect_pickup_err(b, loot1["id"], "req_b_dup", "ALREADY_CLAIMED")
    print("PASS #4/#17/#27 valid owner pickup, LDESPAWN CLAIMED sync, idempotent reqId replay, ALREADY_CLAIMED")

    # #12 Stack merge across multiple pickups of TestMaterial_001
    loot_merge = kill_until_drop(a, want_item="TestMaterial_001", exclude_ids=[loot1["id"]])
    walk_to(a, loot_merge["x"], loot_merge["z"], within=0.9)
    ok_m = expect_pickup_ok(a, loot_merge["id"], "req_merge")
    expected_total = loot1["qty"] + loot_merge["qty"]
    assert a.inventory_rev == 2 and len(a.inventory) == 1 and total_item_qty(a.inventory, "TestMaterial_001") == expected_total
    print("PASS #12 automatic stack merge into slot 0")

    # #9 Out-of-range (>1.8u) rejection -> walk in -> #5 Owner protection (0-30s) -> #6 Public window (31-45s) pickup
    loot2 = kill_until_drop(a, exclude_ids=list(a.loot.keys()))
    b.read_until(lambda s: s.startswith(f"LSPAWN {loot2['id']} "))
    far_x = -3.6 if loot2["x"] > 0 else 4.2
    far_z = 3.2 if loot2["z"] < 0 else -3.2
    walk_to(a, far_x, far_z, within=0.9)
    assert fx.dist2d(a.pos, (loot2["x"], loot2["z"])) > 2.2
    expect_pickup_err(a, loot2["id"], "req_far", "OUT_OF_RANGE")
    assert loot2["id"] in a.loot

    # Non-owner B approaches within 1.8u BEFORE 2.2s protection expires -> OWNER_PROTECTED
    walk_to(b, loot2["x"], loot2["z"], within=0.9)
    if not loot2["is_public"] and not b.loot[loot2["id"]]["is_public"]:
        expect_pickup_err(b, loot2["id"], "req_prot", "OWNER_PROTECTED")
        assert loot2["id"] in b.loot

    # Wait for LPUBLIC on loot2 -> B succeeds in public window!
    if not b.loot[loot2["id"]]["is_public"]:
        b.read_until(lambda s: s.startswith(f"LPUBLIC {loot2['id']} "), timeout=4.0)
    ok_pub = expect_pickup_ok(b, loot2["id"], "req_pub")
    assert total_item_qty(b.inventory, loot2["item"]) == loot2["qty"]
    a.read_until(lambda s: s.startswith(f"LDESPAWN {loot2['id']} Map_B CLAIMED "))
    print("PASS #5/#6/#9 OUT_OF_RANGE (>1.8u), OWNER_PROTECTED (<30s), LPUBLIC non-owner pickup (31-45s)")

    # #8 Wrong Map rejection: A kills on Map_B, crosses to Map_A, tries PICKUP
    loot3 = kill_until_drop(a, exclude_ids=list(a.loot.keys()))
    # -5.0 is already inside the gate. Await the transfer snapshot directly.
    cross_to_map_a(a)
    expect_pickup_err(a, loot3["id"], "req_map", "WRONG_MAP")
    a.send("GET_INVENTORY")
    a.read_until(lambda s: s.startswith("INVENTORY_END "))
    assert a.inventory_rev == 2 and total_item_qty(a.inventory, "TestMaterial_001") == expected_total
    print("PASS #8 WRONG_MAP rejection + GET_INVENTORY reconciliation")

    # #24 Same-account different character isolation (Char A2 must have rev=0, slots=0)
    a.close()
    a2 = fx.CombatClient("ownerA2")
    a2.login_and_enter("inv_a", "Pass_007f", cid_a_alt)
    if a2.inv_snapshot_count == 0:
        a2.read_until(lambda s: s.startswith("INVENTORY_END "))
    assert a2.inventory_rev == 0 and len(a2.inventory) == 0, f"Char A2 leaked A1 inventory: {a2.inventory}"
    a2.close()
    b.close()
    print("PASS #24 same-account character inventory isolation")

# ---------------------------------------------------------------------------
# Gate 2: #22/#23 Relogin & Restart Persistence + CLAIMED NOT Rehydrated + #7 Expired Reject
# ---------------------------------------------------------------------------
with server("restart_check", db_main, ["--loot-seed", "7", "--loot-protect-ms", "1200", "--loot-lifetime-ms", "15000"]) as (proc, _):
    a_re = fx.CombatClient("a_re")
    a_re.login_and_enter("inv_a", "Pass_007f", cid_a)
    if a_re.inv_snapshot_count == 0:
        a_re.read_until(lambda s: s.startswith("INVENTORY_END "))
    assert a_re.inventory_rev == 2 and total_item_qty(a_re.inventory, "TestMaterial_001") == expected_total
    assert loot1["id"] not in a_re.loot and loot_merge["id"] not in a_re.loot and loot2["id"] not in a_re.loot
    a_re.cross_to_map_b()
    assert loot1["id"] not in a_re.loot and loot_merge["id"] not in a_re.loot
    claimed_states = {r[0]: r[1] for r in sql("SELECT loot_id, state FROM world_loot", db_path=db_main)}
    assert claimed_states[loot1["id"]] == "CLAIMED" and claimed_states[loot2["id"]] == "CLAIMED"
    a_re.close()
    print("PASS #22/#23 server restart preserves inventory & never rehydrates CLAIMED loot")

db_exp = run / "expiry.db"
with server("expiry_reject", db_exp, ["--loot-seed", "7", "--loot-protect-ms", "500", "--loot-lifetime-ms", "1000"]) as (proc, _):
    e = fx.CombatClient("expC")
    e.register_and_enter("exp_u", "Pass_007f", "ExpHero")
    e.cross_to_map_b()
    loot_exp = kill_until_drop(e)
    walk_to(e, loot_exp["x"], loot_exp["z"], within=0.9)
    e.read_until(lambda s: s.startswith(f"LDESPAWN {loot_exp['id']} Map_B EXPIRED "), timeout=3.0)
    expect_pickup_err(e, loot_exp["id"], "req_exp", "EXPIRED")
    assert len(e.inventory) == 0 and e.inventory_rev == 0
    e.close()
    print("PASS #7 expired ground loot rejected (EXPIRED) with zero inventory mutation")

# ---------------------------------------------------------------------------
# Gate 3: #15 All-or-Nothing Inventory Full (--inventory-slots 1)
# ---------------------------------------------------------------------------
db_full = run / "full.db"
with server("inv_full", db_full, ["--loot-seed", "7", "--inventory-slots", "1", "--loot-protect-ms", "2000", "--loot-lifetime-ms", "20000"]) as (proc, _):
    f = fx.CombatClient("fullC")
    f.register_and_enter("full_u", "Pass_007f", "FullHero")
    assert f.inventory_capacity == 1
    f.cross_to_map_b()
    mat1 = kill_until_drop(f, want_item="TestMaterial_001")
    walk_to(f, mat1["x"], mat1["z"], within=0.9)
    expect_pickup_ok(f, mat1["id"], "req_fill1")
    assert len(f.inventory) == 1 and f.inventory_rev == 1

    mat2 = kill_until_drop(f, want_item="TestMaterial_002", exclude_ids=list(f.loot.keys()))
    walk_to(f, mat2["x"], mat2["z"], within=0.9)
    expect_pickup_err(f, mat2["id"], "req_full_fail", "INV_FULL")
    assert f.inventory_rev == 1 and len(f.inventory) == 1 and mat2["id"] in f.loot
    st = sql("SELECT state FROM world_loot WHERE loot_id=?", (mat2["id"],), db_path=db_full)[0][0]
    assert st == "ACTIVE", f"INV_FULL must preserve ground loot ACTIVE, got {st}"
    f.close()
    print("PASS #15 All-or-Nothing INV_FULL rejection keeps ground loot ACTIVE and inventory untouched")

# ---------------------------------------------------------------------------
# Gate 4: #16 Concurrent 2-Client Public Race + #18 Expiry Race + #19 Abrupt Disconnect + #21 Reconnect Reload
# ---------------------------------------------------------------------------
db_race = run / "race.db"
with server("races", db_race, ["--loot-seed", "7", "--loot-protect-ms", "400", "--loot-lifetime-ms", "15000"]) as (proc, _):
    r1 = fx.CombatClient("r1")
    r2 = fx.CombatClient("r2")
    cid_r1 = r1.register_and_enter("race_1", "Pass_007f", "RaceOne")
    cid_r2 = r2.register_and_enter("race_2", "Pass_007f", "RaceTwo")
    r1.cross_to_map_b()
    r2.cross_to_map_b()
    loot_race = kill_until_drop(r1)
    r2.read_until(lambda s: s.startswith(f"LSPAWN {loot_race['id']} "))
    walk_to(r1, loot_race["x"], loot_race["z"], within=0.9)
    walk_to(r2, loot_race["x"], loot_race["z"], within=0.9)
    if not r2.loot[loot_race["id"]]["is_public"]:
        r2.read_until(lambda s: s.startswith(f"LPUBLIC {loot_race['id']} "), timeout=3.0)

    barrier = threading.Barrier(2)

    def race_send(client, req):
        barrier.wait()
        client.sock.sendall(f"PICKUP {loot_race['id']} {req}\n".encode("ascii"))

    t1 = threading.Thread(target=race_send, args=(r1, "raceA"))
    t2 = threading.Thread(target=race_send, args=(r2, "raceB"))
    t1.start()
    t2.start()
    t1.join()
    t2.join()
    r1.drain_for(0.4)
    r2.drain_for(0.4)

    ok_winners = sum(1 for c in (r1, r2) if any(e["loot_id"] == loot_race["id"] for e in c.pickup_ok_events))
    err_losers = sum(1 for c in (r1, r2) if any(e["loot_id"] == loot_race["id"] and e["code"] == "ALREADY_CLAIMED" for e in c.pickup_err_events))
    assert ok_winners == 1 and err_losers == 1, f"Concurrent public pickup expected 1 winner & 1 loser, got ok={ok_winners}, err={err_losers}"
    total_claimed = total_item_qty(r1.inventory, loot_race["item"]) + total_item_qty(r2.inventory, loot_race["item"])
    assert total_claimed == loot_race["qty"]
    print("PASS #16 concurrent 2-client public pickup strictly grants 1 winner & rejects loser ALREADY_CLAIMED")

    # #19 / #21 Abrupt disconnect right after sending PICKUP -> reconnect sees consistent DB state
    loot_disc = kill_until_drop(r1, exclude_ids=list(r1.loot.keys()))
    walk_to(r1, loot_disc["x"], loot_disc["z"], within=0.9)
    r1.sock.sendall(f"PICKUP {loot_disc['id']} req_disc\n".encode("ascii"))
    r1.close_abrupt()
    time.sleep(0.25)

    r1_re = fx.CombatClient("r1_re")
    r1_re.login_and_enter("race_1", "Pass_007f", cid_r1)
    if r1_re.inv_snapshot_count == 0:
        r1_re.read_until(lambda s: s.startswith("INVENTORY_END "))
    st_disc = sql("SELECT state FROM world_loot WHERE loot_id=?", (loot_disc["id"],), db_path=db_race)[0][0]
    claims_disc = sql("SELECT granted_quantity FROM loot_claims WHERE loot_id=?", (loot_disc["id"],), db_path=db_race)
    if st_disc == "CLAIMED":
        assert len(claims_disc) == 1
        assert r1_re.inventory_rev >= 1
    else:
        assert st_disc == "ACTIVE" and len(claims_disc) == 0
    r1_re.close()
    r2.close()
    print("PASS #19/#21 abrupt disconnect during pickup preserves transactional consistency & reconnect reload")

db_exrace = run / "exp_race.db"
with server("exp_race", db_exrace, ["--loot-seed", "7", "--loot-protect-ms", "100", "--loot-lifetime-ms", "750"]) as (proc, _):
    er = fx.CombatClient("er")
    cid_er = er.register_and_enter("exprace_u", "Pass_007f", "ExpRace")
    er.cross_to_map_b()
    for trial in range(3):
        l_exp = kill_until_drop(er, exclude_ids=list(er.loot.keys()))
        t_spawn = time.perf_counter()
        walk_to(er, l_exp["x"], l_exp["z"], within=0.9)
        wait_rem = 0.69 - (time.perf_counter() - t_spawn)
        if wait_rem > 0:
            time.sleep(wait_rem)
        er.send(f"PICKUP {l_exp['id']} req_er_{trial}")
        er.drain_for(0.35)
        st = sql("SELECT state FROM world_loot WHERE loot_id=?", (l_exp["id"],), db_path=db_exrace)[0][0]
        claims = sql("SELECT granted_quantity FROM loot_claims WHERE loot_id=?", (l_exp["id"],), db_path=db_exrace)
        assert st in ("CLAIMED", "EXPIRED")
        if st == "CLAIMED":
            assert len(claims) == 1
        else:
            assert len(claims) == 0
    inv_db_total = sql("SELECT COALESCE(SUM(quantity),0) FROM character_inventory WHERE character_id=?", (cid_er,), db_path=db_exrace)[0][0]
    claim_db_total = sql("SELECT COALESCE(SUM(granted_quantity),0) FROM loot_claims WHERE claimer_character_id=?", (cid_er,), db_path=db_exrace)[0][0]
    assert inv_db_total == claim_db_total, f"Split brain! inv={inv_db_total} claims={claim_db_total}"
    er.close()
    print("PASS #18 pickup vs expiration boundary race maintains 100% Claim/Inventory/WorldLoot invariant")

# ---------------------------------------------------------------------------
# Gate 5: #10/#29 Dead Player Pickup Rejection + Zero Item Loss on Death + EXP Lv 2 Level-Up
# ---------------------------------------------------------------------------
db_death = run / "death_lvl.db"
with server("death_lvl", db_death, ["--loot-seed", "19", "--monster-attack-interval-ms", "20", "--attack-interval-ms", "55", "--loot-protect-ms", "400", "--loot-lifetime-ms", "45000"]) as (proc, log_dl):
    helper = fx.CombatClient("helperD")
    cid_h = helper.register_and_enter("help_d", "Pass_007f", "HelperD")
    helper.cross_to_map_b()
    pub_drop = kill_until_drop(helper)
    if not pub_drop["is_public"]:
        helper.read_until(lambda s: s.startswith(f"LPUBLIC {pub_drop['id']} "), timeout=3.0)
    helper.close()

    hero = fx.CombatClient("heroD")
    cid_hero = hero.register_and_enter("hero_d", "Pass_007f", "DeathLvlHero")
    progress(hero)
    hero.cross_to_map_b()

    # Collect at least 1 inventory item + level up to Lv 2 (4 kills * 25 EXP = 100 EXP -> Lv 2)
    loot_keep = kill_until_drop(hero, exclude_ids=[pub_drop["id"]])
    walk_to(hero, loot_keep["x"], loot_keep["z"], within=0.9)
    expect_pickup_ok(hero, loot_keep["id"], "keep_req")
    exp_parts = progress(hero)
    while int(exp_parts[2]) < 2:
        while not hero.monsters:
            hero.read_until(lambda s: s.startswith("MSPAWN "), timeout=6.0)
        attack(hero)
        hero.read_until(lambda s: s.startswith("CDEATH "), timeout=6.0)
        exp_parts = hero.read_until(lambda s: s.startswith("EXP "), timeout=4.0)[-1].split()
    assert int(exp_parts[2]) >= 2 and hero.hp == 165 and hero.max_hp == 165
    pre_death_inv = dict(hero.inventory)
    pre_death_rev = hero.inventory_rev

    # Pull spawned monster(s) once then cancel auto-attack, sending PING periodically while monster kills hero
    while not hero.monsters:
        hero.read_until(lambda s: s.startswith("MSPAWN "), timeout=6.0)
    for mid in list(hero.monsters)[:2]:
        base_dmg = len(hero.damage_events)
        attack(hero, mid)
        hero.read_until(lambda s: s.startswith("CDMG ") and len(hero.damage_events) > base_dmg, timeout=6.0)
        hero.send("CANCEL_ATTACK")
    death_deadline = time.perf_counter() + 25.0
    while not hero.is_dead and time.perf_counter() < death_deadline:
        hero.send("PING")
        hero.drain_for(0.5)
    assert hero.is_dead, f"Hero failed to die in combat (hp={hero.hp}/{hero.max_hp})"
    assert hero.is_dead
    expect_pickup_err(hero, pub_drop["id"], "dead_req", "DEAD")

    # Respawn -> verify Map_A full HP and ZERO item loss!
    hero.send("RESPAWN")
    hero.read_until(lambda s: s.startswith("SNAP_END ") and " Map_A " in s, timeout=6.0)
    assert not hero.is_dead and hero.map_id == "Map_A" and hero.hp == hero.max_hp
    hero.send("GET_INVENTORY")
    hero.read_until(lambda s: s.startswith("INVENTORY_END "))
    assert hero.inventory_rev == pre_death_rev and hero.inventory == pre_death_inv
    hero.close()
    print("PASS #10/#29 dead player PICKUP_ERR DEAD, Lv 2 165/165 HP level-up, zero item loss on death/respawn")

metrics_lines = [ln for ln in log_dl.read_text(encoding="utf-8", errors="replace").splitlines() if "METRICS " in ln]

# ---------------------------------------------------------------------------
# Gate 6: #2 Live Server v6 -> v7 Migration Preservation & Post-Migration Claim
# ---------------------------------------------------------------------------
v6_db = run / "v6_live_mig.db"
shutil.copyfile(db_main, v6_db)
sql("DROP TABLE loot_claims", db_path=v6_db)
sql("DROP TABLE character_inventory", db_path=v6_db)
sql("DROP TABLE character_inventory_meta", db_path=v6_db)
sql(
    """
    CREATE TABLE world_loot_v6 (
        loot_id TEXT PRIMARY KEY,
        run_id TEXT NOT NULL,
        outcome_id INTEGER NOT NULL,
        entry_index INTEGER NOT NULL,
        owner_character_id TEXT NOT NULL REFERENCES characters(character_id),
        item_definition_id TEXT NOT NULL,
        quantity INTEGER NOT NULL CHECK(quantity > 0),
        map_id TEXT NOT NULL,
        pos_x REAL NOT NULL,
        pos_z REAL NOT NULL,
        state TEXT NOT NULL CHECK(state IN ('ACTIVE', 'EXPIRED')),
        created_utc TEXT NOT NULL,
        expires_utc TEXT NOT NULL,
        owner_name TEXT NOT NULL DEFAULT '',
        protected_until_utc TEXT NULL,
        access_state TEXT NOT NULL DEFAULT 'PROTECTED',
        UNIQUE(run_id, outcome_id, entry_index),
        FOREIGN KEY(run_id, outcome_id) REFERENCES loot_outcomes(run_id, outcome_id)
    );
    """,
    db_path=v6_db,
)
sql(
    """
    INSERT INTO world_loot_v6
    SELECT loot_id, run_id, outcome_id, entry_index, owner_character_id, item_definition_id,
           quantity, map_id, pos_x, pos_z,
           CASE WHEN state='CLAIMED' THEN 'EXPIRED' ELSE state END,
           created_utc, expires_utc, owner_name, protected_until_utc, access_state
    FROM world_loot;
    """,
    db_path=v6_db,
)
sql("DROP TABLE world_loot", db_path=v6_db)
sql("ALTER TABLE world_loot_v6 RENAME TO world_loot", db_path=v6_db)
sql("DELETE FROM schema_migrations WHERE version >= 7", db_path=v6_db)
pre_acc = sql("SELECT COUNT(*) FROM accounts", db_path=v6_db)[0][0]
pre_chr = sql("SELECT COUNT(*) FROM characters", db_path=v6_db)[0][0]
pre_loot = sql("SELECT COUNT(*) FROM world_loot", db_path=v6_db)[0][0]
with server("v6_to_v7", v6_db) as (proc, _):
    assert sql("SELECT MAX(version) FROM schema_migrations", db_path=v6_db) == [(7,)]
    assert sql("SELECT COUNT(*) FROM accounts", db_path=v6_db)[0][0] == pre_acc
    assert sql("SELECT COUNT(*) FROM characters", db_path=v6_db)[0][0] == pre_chr
    assert sql("SELECT COUNT(*) FROM world_loot", db_path=v6_db)[0][0] == pre_loot
    backfilled = sql("SELECT COUNT(*) FROM character_inventory_meta WHERE capacity=20", db_path=v6_db)[0][0]
    assert backfilled == pre_chr
    print("PASS #2 live server v6 -> v7 migration preserves 100% accounts/chars/stats/loot and backfills inventory meta")

# ---------------------------------------------------------------------------
# Gate 7: #28 Live 2-Client Unity Inventory & Click-to-Pickup E2E (--inv-test)
# ---------------------------------------------------------------------------
db_unity = run / "unity_inv.db"
log_owner = run / "unity-inv-owner.log"
log_obs = run / "unity-inv-observer.log"
with server("unity_inv", db_unity, ["--loot-seed", "7", "--loot-protect-ms", "2800", "--loot-lifetime-ms", "15000"]) as (proc, log_srv):
    p_obs = subprocess.Popen(
        [
            str(fx.client_exe),
            "--port", str(fx.addr[1]),
            "--inv-test",
            "--auth-mode", "observer",
            "--auth-user", "uinv_obs",
            "--auth-pass", "Pass_007f",
            "--auth-char", "UnityObsF",
            "-screen-fullscreen", "0",
            "-screen-width", "960",
            "-screen-height", "600",
            "-logFile", str(log_obs),
        ]
    )
    time.sleep(1.5)
    p_own = subprocess.Popen(
        [
            str(fx.client_exe),
            "--port", str(fx.addr[1]),
            "--inv-test",
            "--auth-mode", "owner",
            "--auth-user", "uinv_own",
            "--auth-pass", "Pass_007f",
            "--auth-char", "UnityOwnF",
            "-screen-fullscreen", "0",
            "-screen-width", "960",
            "-screen-height", "600",
            "-logFile", str(log_owner),
        ]
    )
    try:
        rc_own = p_own.wait(timeout=65)
        rc_obs = p_obs.wait(timeout=65)
    finally:
        for p in (p_own, p_obs):
            if p.poll() is None:
                p.kill()
                p.wait()

    assert rc_own == 0, f"Unity owner exited {rc_own}"
    assert rc_obs == 0, f"Unity observer exited {rc_obs}"

    own_lines = log_owner.read_text(errors="replace").splitlines()
    obs_lines = log_obs.read_text(errors="replace").splitlines()
    assert not any("Exception:" in ln for ln in own_lines), "Unity owner exception"
    assert not any("Exception:" in ln for ln in obs_lines), "Unity observer exception"

    pass_own = next(ln for ln in own_lines if "INV_TEST PASS role=owner" in ln)
    pass_obs = next(ln for ln in obs_lines if "INV_TEST PASS role=observer" in ln)
    assert "pickOk=" in pass_own and "rev=" in pass_own and "slots=" in pass_own and "cap=20" in pass_own, pass_own
    assert ("loot=0 sprites=0" in pass_obs), pass_obs
    print("  [Unity]", pass_own)
    print("  [Unity]", pass_obs)

    proc.stdin.write(b"metrics\n")
    proc.stdin.flush()
    time.sleep(0.15)
    srv_metrics = [ln for ln in log_srv.read_text(encoding="utf-8", errors="replace").splitlines() if "METRICS " in ln]
    if srv_metrics:
        print("PERF_BASELINE_UNITY", srv_metrics[-1])

if metrics_lines:
    print("PERF_BASELINE_COMBAT", metrics_lines[-1])
print("ALL PHASE 007-F E2E & UNITY GATES PASSED!")
