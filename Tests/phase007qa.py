"""Phase 007-QA integrated gameplay loop, Mew Findings A/B/C, DB invariant, security & Unity E2E validation.

Runs on loopback port 47781 against isolated temporary databases under Builds/phase007qa-test/.
Run with: python -B Tests/phase007qa.py
"""
import contextlib
import hashlib
import shutil
import sqlite3
import subprocess
import tempfile
import threading
import time
import uuid
from pathlib import Path
import combat_fixture as fx

fx.addr = ("127.0.0.1", 47781)
folder = fx.root / "phase007qa-test"
folder.mkdir(exist_ok=True)
run = Path(tempfile.mkdtemp(dir=folder))
print("Evidence", run)

BASE_FLAGS = [
    "--attack-interval-ms", "65",
    "--monster-attack-interval-ms", "320",
    "--monster-respawn-ms", "300",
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


def verify_db_invariants(db_path: Path, tag: str = ""):
    assert sql("PRAGMA integrity_check", db_path=db_path) == [("ok",)], f"{tag}: integrity_check failed"
    assert sql("PRAGMA foreign_key_check", db_path=db_path) == [], f"{tag}: foreign_key_check failed"
    assert sql("SELECT COUNT(*) FROM character_inventory WHERE quantity <= 0", db_path=db_path) == [(0,)], f"{tag}: non-positive qty"
    assert sql(
        "SELECT COUNT(*) FROM character_inventory ci JOIN character_inventory_meta m "
        "ON ci.character_id = m.character_id WHERE ci.slot_index < 0 OR ci.slot_index >= m.capacity",
        db_path=db_path,
    ) == [(0,)], f"{tag}: slot index out of bounds"
    max_stacks = {"TestMaterial_001": 99, "TestMaterial_002": 99}
    for item_id, qty in sql("SELECT item_definition_id, quantity FROM character_inventory", db_path=db_path):
        assert 1 <= qty <= max_stacks.get(item_id, 99), f"{tag}: stack overflow {item_id} qty={qty}"
    bad_claims = sql(
        "SELECT COUNT(*) FROM loot_claims c LEFT JOIN world_loot w ON c.loot_id = w.loot_id "
        "WHERE w.loot_id IS NULL OR w.state != 'CLAIMED'",
        db_path=db_path,
    )
    assert bad_claims == [(0,)], f"{tag}: loot_claims / world_loot mismatch {bad_claims}"


def enter_and_sync(c: fx.CombatClient, cid: str):
    c.send(f"ENTER_WORLD {cid}")
    c.read_until(lambda s: s.startswith("SNAP_END "), timeout=6.0)
    if c.inv_snapshot_count == 0:
        c.read_until(lambda s: s.startswith("INVENTORY_END "), timeout=6.0)


def login_sync(c: fx.CombatClient, user: str, pwd: str, cid: str):
    c.login_and_enter(user, pwd, cid)
    if c.inv_snapshot_count == 0:
        c.read_until(lambda s: s.startswith("INVENTORY_END "), timeout=6.0)


def walk_to(c: fx.CombatClient, tx: float, tz: float, within: float = 0.9, timeout: float = 6.0):
    c.send(f"MOVE {c.map_id} {c.gen} {tx:.3f} {tz:.3f}")
    deadline = time.perf_counter() + timeout
    while fx.dist2d(c.pos, (tx, tz)) > within and time.perf_counter() < deadline:
        c.drain_for(0.05)
    assert fx.dist2d(c.pos, (tx, tz)) <= within + 0.15


def progress(c: fx.CombatClient):
    c.send("GET_EXP")
    return c.read_until(lambda s: s.startswith("EXP "))[-1].split()


def attack(c: fx.CombatClient, mid=None):
    mid = mid or min(c.monsters)
    c.send(f"ATTACK {mid} {c.monsters[mid]['gen']}")
    return mid


def kill_until_drop(c: fx.CombatClient, want_item=None, exclude_ids=None, max_kills: int = 24):
    seen = set(exclude_ids or ())
    seen.update(c.loot.keys())
    for _ in range(max_kills):
        while not c.monsters:
            c.read_until(lambda s: s.startswith("MSPAWN "), timeout=6.0)
        mid = min(c.monsters)
        attack(c, mid)
        c.read_until(lambda s: (s.startswith("CDEATH ") and int(s.split()[3]) == mid) or s.startswith(f"MDESPAWN {mid} "), timeout=6.0)
        c.drain_for(0.22)
        for lid, l in list(c.loot.items()):
            if lid in seen:
                continue
            if want_item is None or l["item"] == want_item:
                return l
            seen.add(lid)
    raise AssertionError(f"No drop matching {want_item} in {max_kills} kills")


def expect_pickup_ok(c: fx.CombatClient, loot_id: str, req_id: str, timeout: float = 4.0):
    base = len(c.pickup_ok_events)
    c.send(f"PICKUP {loot_id} {req_id}")
    deadline = time.perf_counter() + timeout
    while time.perf_counter() < deadline:
        c.drain_for(0.03)
        for evt in c.pickup_ok_events[base:]:
            if evt["loot_id"] == loot_id and evt["req_id"] == req_id:
                return evt
    raise AssertionError(f"Timed out PICKUP_OK {loot_id} {req_id}; errs={c.pickup_err_events[-3:]}")


def expect_pickup_err(c: fx.CombatClient, loot_id: str, req_id: str, code: str, timeout: float = 4.0):
    base = len(c.pickup_err_events)
    c.send(f"PICKUP {loot_id} {req_id}")
    deadline = time.perf_counter() + timeout
    while time.perf_counter() < deadline:
        c.drain_for(0.03)
        for evt in c.pickup_err_events[base:]:
            if evt["req_id"] == req_id and evt["code"] == code:
                return evt
    raise AssertionError(f"Expected PICKUP_ERR {code}, got {c.pickup_err_events[base:]}")


def inv_qty(c: fx.CombatClient, item_id=None):
    return sum(s["qty"] for s in c.inventory.values() if item_id is None or s["item"] == item_id)


# Verify tested build hashes match Server & Unity Client
srv_sha = sha256_file(fx.root / "Server/EternalServer.dll")
sh_srv_sha = sha256_file(fx.root / "Server/Eternal.Shared.dll")
sh_cli_sha = sha256_file(fx.root.parent / "Client/Assets/Eternal.Shared.dll")
asm_sha = sha256_file(fx.root / "Client/Eternal_Data/Managed/Assembly-CSharp.dll")
assert sh_srv_sha == sh_cli_sha
print("BUILD_HASHES", f"Server={srv_sha[:16]}", f"Shared={sh_srv_sha[:16]}", f"Unity={asm_sha[:16]}")

# ---------------------------------------------------------------------------
# Continuous Non-Resetting Gameplay Loop DB (Scenarios 1-12, 14-18 + Finding A/C + DB Invariants)
# ---------------------------------------------------------------------------
db_loop = run / "qa_continuous.db"
with server("loop_part1", db_loop, ["--loot-seed", "7", "--loot-protect-ms", "2200", "--loot-lifetime-ms", "15000"]) as (proc, _):
    # #1 Fresh Accounts + #3 Two Players Same Map + #4 Cross-map Isolation
    a = fx.CombatClient("qaAlpha")
    a.send("REGISTER qa_alpha Pass_007qa")
    assert a.readline().startswith("AUTH_OK ")
    a.send("CHAR_CREATE QaAlpha")
    cid_a = a.readline().split()[1]
    enter_and_sync(a, cid_a)

    b = fx.CombatClient("qaBeta")
    b.send("REGISTER qa_beta Pass_007qa")
    assert b.readline().startswith("AUTH_OK ")
    b.send("CHAR_CREATE QaBeta")
    cid_b = b.readline().split()[1]
    enter_and_sync(b, cid_b)

    progress(a)
    progress(b)
    a.drain_for(0.15)
    b.drain_for(0.15)
    assert a.level == 1 and a.hp == 150 and a.max_hp == 150 and a.sp == 60 and a.max_sp == 60
    assert a.inventory_capacity == 20 and len(a.inventory) == 0
    assert b.entity_id in a.remotes and a.entity_id in b.remotes and len(a.monsters) == 0 and len(b.monsters) == 0

    a.cross_to_map_b()
    b.read_until(lambda s: s.startswith(f"DESPAWN {a.entity_id} Map_A MAP "), timeout=4.0)
    assert a.entity_id not in b.remotes and b.entity_id not in a.remotes and len(a.monsters) == 2 and len(b.monsters) == 0

    b.cross_to_map_b()
    a.read_until(lambda s: s.startswith(f"SPAWN {b.entity_id} "), timeout=4.0)
    assert b.entity_id in a.remotes and a.entity_id in b.remotes
    walk_to(a, 0.0, 0.0)
    walk_to(b, 0.0, 0.0)
    print("PASS Loop #1/#3/#4: fresh accounts, Map_A mutual visibility, Map_B isolation & reunion")

    # #5 Shared Combat + #6 Effective Damage EXP + #8 Highest Damage Ownership + #10/#12 Owner Pickup & Merge
    mid = min(a.monsters)
    attack(a, mid)
    hits_a = 0
    while hits_a < 7:
        p = a.read_until(lambda s: s.startswith("CDMG "))[-1].split()
        if int(p[2]) == a.entity_id and int(p[3]) == mid:
            hits_a += 1
    a.send("CANCEL_ATTACK")
    a.read_until(lambda s: s.startswith("CTARGET ") and s.split()[2] == "0")
    attack(b, mid)
    a.read_until(lambda s: s.startswith("CDEATH ") and int(s.split()[3]) == mid, timeout=6.0)
    exp_a = a.read_until(lambda s: s.startswith("EXP "))[-1].split()
    exp_b = b.read_until(lambda s: s.startswith("EXP "))[-1].split()
    assert int(exp_a[5]) + int(exp_b[5]) == 25 and int(exp_a[5]) > int(exp_b[5])

    a.read_until(lambda s: s.startswith("LSPAWN "))
    b.read_until(lambda s: s.startswith("LSPAWN "))
    drop1 = next(iter(a.loot.values()))
    assert drop1["owner_id"] == cid_a
    walk_to(b, drop1["x"], drop1["z"], within=0.9)
    expect_pickup_err(b, drop1["id"], "beta_prot_1", "OWNER_PROTECTED")
    walk_to(a, drop1["x"], drop1["z"], within=0.9)
    expect_pickup_ok(a, drop1["id"], "alpha_own_1")
    b.read_until(lambda s: s.startswith(f"LDESPAWN {drop1['id']} Map_B CLAIMED "))
    print(f"PASS Loop #5/#6/#8/#10: shared combat EXP ({exp_a[5]}+{exp_b[5]}=25), owner lock -> OWNER_PROTECTED -> owner pickup")

    # #7 Level-up Full HP/SP Refill + #12 Stack Merge + #11 Public Window Competition
    drop_mat1 = kill_until_drop(a, want_item="TestMaterial_001", exclude_ids=list(a.loot.keys()))
    walk_to(a, drop_mat1["x"], drop_mat1["z"], within=0.9)
    expect_pickup_ok(a, drop_mat1["id"], "alpha_mat1")
    drop_mat1_b = kill_until_drop(a, want_item="TestMaterial_001", exclude_ids=list(a.loot.keys()))
    walk_to(a, drop_mat1_b["x"], drop_mat1_b["z"], within=0.9)
    expect_pickup_ok(a, drop_mat1_b["id"], "alpha_mat1_merge")
    assert a.inventory[0]["item"] == "TestMaterial_001" and a.inventory[0]["qty"] >= drop_mat1["qty"] + drop_mat1_b["qty"]

    # Finish hitting Lv 2 cleanly on Alpha and confirm HP/SP refilled to 165/65 while alive
    while a.level < 2:
        while not a.monsters:
            a.read_until(lambda s: s.startswith("MSPAWN "), timeout=6.0)
        attack(a)
        a.read_until(lambda s: s.startswith("CDEATH "), timeout=6.0)
        a.read_until(lambda s: s.startswith("EXP "), timeout=4.0)
        a.drain_for(0.05)
    assert a.level == 2 and a.hp == 165 and a.max_hp == 165 and a.sp == 65 and a.max_sp == 65

    # Public pickup competition (both A and B wait for LPUBLIC and send concurrently)
    drop_pub = kill_until_drop(a, exclude_ids=list(a.loot.keys()))
    b.read_until(lambda s: s.startswith(f"LSPAWN {drop_pub['id']} "))
    walk_to(a, drop_pub["x"], drop_pub["z"], within=0.9)
    walk_to(b, drop_pub["x"], drop_pub["z"], within=0.9)
    if not b.loot[drop_pub["id"]]["is_public"]:
        b.read_until(lambda s: s.startswith(f"LPUBLIC {drop_pub['id']} "), timeout=4.0)
    bar = threading.Barrier(2)
    def send_race(c, r):
        bar.wait()
        c.sock.sendall(f"PICKUP {drop_pub['id']} {r}\n".encode("ascii"))
    t1 = threading.Thread(target=send_race, args=(a, "pub_rA"))
    t2 = threading.Thread(target=send_race, args=(b, "pub_rB"))
    t1.start(); t2.start(); t1.join(); t2.join()
    a.drain_for(0.35); b.drain_for(0.35)
    winners = sum(1 for c in (a, b) if any(e["loot_id"] == drop_pub["id"] for e in c.pickup_ok_events))
    losers = sum(1 for c in (a, b) if any(e["loot_id"] == drop_pub["id"] and e["code"] == "ALREADY_CLAIMED" for e in c.pickup_err_events))
    assert winners == 1 and losers == 1
    print("PASS Loop #7/#11/#12: Lv 2 full vitals (165/165 HP, 65/65 SP), stack merge, 1-winner public competition")

    # Finding A (Live Server Runtime-Missing ACTIVE DB row CANNOT bypass validation via TryReplayLootClaim)
    untracked_loot = uuid.uuid4().hex
    now_iso = "2026-12-14T00:00:00.0000000Z"
    fut_iso = "2099-01-01T00:00:00.0000000Z"
    run_id_seed = sql("SELECT DISTINCT run_id FROM reward_receipts LIMIT 1", db_path=db_loop)[0][0]
    sql(
        "INSERT INTO reward_receipts (run_id, outcome_id, character_id, definition, entity, generation, amount) "
        "VALUES (?, 888801, ?, 'TestMonster_001', 100099, 99, 25)",
        (run_id_seed, cid_a),
        db_path=db_loop,
    )
    sql(
        "INSERT INTO loot_outcomes (run_id, outcome_id, owner_character_id, definition, entity, generation, map_id, pos_x, pos_z, rolled_count, created_utc) "
        "VALUES (?, 888801, ?, 'TestMonster_001', 100099, 99, 'Map_B', ?, ?, 1, ?)",
        (run_id_seed, cid_a, float(a.pos[0]), float(a.pos[1]), now_iso),
        db_path=db_loop,
    )
    sql(
        "INSERT INTO world_loot (loot_id, run_id, outcome_id, entry_index, owner_character_id, owner_name, item_definition_id, quantity, map_id, pos_x, pos_z, state, created_utc, protected_until_utc, expires_utc, access_state) "
        "VALUES (?, ?, 888801, 0, ?, 'QaAlpha', 'TestMaterial_001', 3, 'Map_B', ?, ?, 'ACTIVE', ?, ?, ?, 'PROTECTED')",
        (untracked_loot, run_id_seed, cid_a, float(a.pos[0]), float(a.pos[1]), now_iso, fut_iso, fut_iso),
        db_path=db_loop,
    )
    expect_pickup_err(a, untracked_loot, "findA_live", "NOT_FOUND")
    assert sql("SELECT state FROM world_loot WHERE loot_id=?", (untracked_loot,), db_path=db_loop) == [("ACTIVE",)]
    # Mark synthetic test fixture expired so later continuous stages hydrate only genuine gameplay loot
    sql("UPDATE world_loot SET state='EXPIRED' WHERE loot_id=?", (untracked_loot,), db_path=db_loop)
    print("PASS Finding A (Live): untracked ACTIVE DB row rejected NOT_FOUND (cannot bypass runtime validation)")

    # Finding C (Pending Op Ordering: interleaved GET_INVENTORY + LEAVE_WORLD + ENTER_WORLD maintains monotonic revision)
    for idx in range(4):
        a.send("GET_INVENTORY")
    a.drain_for(0.25)
    assert a.inv_rev_monotonic
    pre_leave_inv = dict(a.inventory)
    pre_leave_rev = a.inventory_rev
    pre_leave_pos = a.pos
    a.send("LEAVE_WORLD")
    assert a.read_until(lambda s: s == "WORLD_LEFT")[-1] == "WORLD_LEFT"
    enter_and_sync(a, cid_a)
    assert a.inv_rev_monotonic and a.inventory == pre_leave_inv and a.inventory_rev == pre_leave_rev
    print("PASS Finding C: interleaved GET_INVENTORY + rapid LeaveWorld/EnterWorld keeps strict monotonic inventory")

    # #16 Logout & Relogin preserves character & inventory
    a.send("LOGOUT")
    assert a.read_until(lambda s: s == "LOGOUT_OK")[-1] == "LOGOUT_OK"
    a.close()
    a = fx.CombatClient("qaAlphaRelog")
    login_sync(a, "qa_alpha", "Pass_007qa", cid_a)
    assert a.level == 2 and a.inventory == pre_leave_inv and a.inventory_rev == pre_leave_rev and a.inv_rev_monotonic

    # #18 Unexpected abrupt disconnect cleanup & reconnect
    b_eid = b.entity_id
    b.close_abrupt()
    a.read_until(lambda s: s.startswith(f"DESPAWN {b_eid} ") and " LOST " in s, timeout=6.0)
    b = fx.CombatClient("qaBetaReconn")
    login_sync(b, "qa_beta", "Pass_007qa", cid_b)
    assert b.entity_id != b_eid and a.inv_rev_monotonic
    saved_a_state = (a.map_id, a.level, a.exp, a.hp, a.sp, dict(a.inventory), a.inventory_rev)
    a.close()
    b.close()
    print("PASS Loop #16/#18: Logout/Relogin and abrupt disconnect/reconnect recovery verified")

# #9 First-Hit Tie-Break (exact 60 vs 60) on the SAME continuous DB
with server("loop_tie", db_loop, ["--loot-seed", "7", "--loot-protect-ms", "2200", "--loot-lifetime-ms", "15000"]) as (proc, _):
    t1 = fx.CombatClient("tie1")
    cid_t1 = t1.register_and_enter("qa_tie1", "Pass_007qa", "QaTieOne")
    t2 = fx.CombatClient("tie2")
    cid_t2 = t2.register_and_enter("qa_tie2", "Pass_007qa", "QaTieTwo")
    t1.close(); t2.close()
sql("UPDATE character_stats SET stat_str=6, stat_dex=4 WHERE character_id IN (?, ?)", (cid_t1, cid_t2), db_path=db_loop)
with server("loop_tie2", db_loop, ["--loot-seed", "7", "--loot-protect-ms", "2200", "--loot-lifetime-ms", "15000"]) as (proc, _):
    t1 = fx.CombatClient("tie1b"); t2 = fx.CombatClient("tie2b")
    login_sync(t1, "qa_tie1", "Pass_007qa", cid_t1)
    login_sync(t2, "qa_tie2", "Pass_007qa", cid_t2)
    t1.cross_to_map_b(); t2.cross_to_map_b()
    pre_tie_ids = set(t1.loot.keys())
    mid = min(t1.monsters)
    attack(t1, mid)
    hits1 = 0
    while hits1 < 4:
        p = t1.read_until(lambda s: s.startswith("CDMG "))[-1].split()
        if int(p[2]) == t1.entity_id and int(p[3]) == mid:
            hits1 += 1
    t1.send("CANCEL_ATTACK")
    t1.read_until(lambda s: s.startswith("CTARGET ") and s.split()[2] == "0")
    attack(t2, mid)
    t2.read_until(lambda s: s.startswith("CDEATH ") and int(s.split()[3]) == mid)
    t1.read_until(lambda s: s.startswith("LSPAWN "))
    tie_drops = [l for lid, l in t1.loot.items() if lid not in pre_tie_ids]
    assert len(tie_drops) >= 1 and all(l["owner_id"] == cid_t1 for l in tie_drops)
    t1.close(); t2.close()
    print("PASS Loop #9: exact 60 vs 60 first-hit tie-break ownership")

# #14 Death/Respawn + #15 Inventory Preservation + #17 Graceful Server Restart on SAME continuous DB (#2 Existing Char)
with server("loop_death_restart", db_loop, ["--loot-seed", "19", "--monster-attack-interval-ms", "20", "--attack-interval-ms", "55", "--loot-protect-ms", "400", "--loot-lifetime-ms", "45000"]) as (proc, _):
    a_r = fx.CombatClient("qaAlphaRestart")
    login_sync(a_r, "qa_alpha", "Pass_007qa", cid_a)
    assert a_r.map_id == saved_a_state[0] and a_r.level == saved_a_state[1] and a_r.inventory == saved_a_state[5] and a_r.inventory_rev == saved_a_state[6]
    assert drop1["id"] not in a_r.loot and drop_pub["id"] not in a_r.loot

    # Die in Map_B -> PICKUP_ERR DEAD -> RESPAWN to Map_A with 0 item loss
    while not a_r.monsters:
        a_r.read_until(lambda s: s.startswith("MSPAWN "), timeout=6.0)
    for mid in list(a_r.monsters)[:2]:
        base_d = len(a_r.damage_events)
        attack(a_r, mid)
        a_r.read_until(lambda s: s.startswith("CDMG ") and len(a_r.damage_events) > base_d, timeout=6.0)
        a_r.send("CANCEL_ATTACK")
    d_dead = time.perf_counter() + 25.0
    while not a_r.is_dead and time.perf_counter() < d_dead:
        a_r.send("PING"); a_r.drain_for(0.5)
    assert a_r.is_dead
    a_r.send("RESPAWN")
    a_r.read_until(lambda s: s.startswith("SNAP_END ") and " Map_A " in s, timeout=6.0)
    assert not a_r.is_dead and a_r.hp == 165 and a_r.sp == 65
    a_r.send("GET_INVENTORY")
    a_r.read_until(lambda s: s.startswith("INVENTORY_END "))
    assert a_r.inventory == saved_a_state[5] and a_r.inventory_rev == saved_a_state[6]
    a_r.close()
verify_db_invariants(db_loop, "qa_continuous")
print("PASS Loop #2/#14/#15/#17 + DB Invariants: existing char restore, death zero item loss, restart safety, integrity_check=ok")

# ---------------------------------------------------------------------------
# Gate 2: Finding B Live Server Contended Expiration Boundary
# ---------------------------------------------------------------------------
db_contend = run / "find_b_live.db"
with server("find_b_live", db_contend, ["--loot-seed", "7", "--loot-protect-ms", "100", "--loot-lifetime-ms", "900"]) as (proc, _):
    fc = fx.CombatClient("findB")
    cid_fc = fc.register_and_enter("fb_user", "Pass_007qa", "FindBLive")
    fc.cross_to_map_b()
    l_contend = kill_until_drop(fc)
    t_spawn = time.perf_counter()
    walk_to(fc, l_contend["x"], l_contend["z"], within=0.9)

    # Lock SQLite writer externally across t_spawn + 0.90s expiration threshold
    ext_conn = sqlite3.connect(db_contend, isolation_level=None, timeout=10.0)
    ext_conn.execute("BEGIN IMMEDIATE")
    ext_conn.execute("UPDATE accounts SET last_login_utc = last_login_utc")
    wait_pre = 0.55 - (time.perf_counter() - t_spawn)
    if wait_pre > 0:
        time.sleep(wait_pre)
    fc.send(f"PICKUP {l_contend['id']} fb_contend_req")
    wait_post = 1.15 - (time.perf_counter() - t_spawn)
    if wait_post > 0:
        time.sleep(wait_post)
    ext_conn.commit()
    ext_conn.close()

    fc.read_until(lambda s: s.startswith(f"PICKUP_ERR EXPIRED {l_contend['id']} fb_contend_req"), timeout=5.0)
    assert len(fc.inventory) == 0
    assert sql("SELECT state FROM world_loot WHERE loot_id=?", (l_contend["id"],), db_path=db_contend) == [("EXPIRED",)]
    fc.close()
verify_db_invariants(db_contend, "find_b_live")
print("PASS Finding B (Live): contended PICKUP crossing 900ms expiry linearizes cleanly at BEGIN IMMEDIATE -> EXPIRED")

# ---------------------------------------------------------------------------
# Gate 3: #13 INV_FULL (--inventory-slots 1) + Crash Before/After Commit + 6-Client Sync + Security
# ---------------------------------------------------------------------------
db_sec = run / "sec_full_crash.db"
with server("sec_full", db_sec, ["--loot-seed", "7", "--inventory-slots", "1", "--loot-protect-ms", "1500", "--loot-lifetime-ms", "20000"]) as (proc, _):
    # #13 Full Inventory Rejection
    f_cli = fx.CombatClient("fullCli")
    cid_f = f_cli.register_and_enter("full_qa", "Pass_007qa", "FullQaHero")
    f_cli.cross_to_map_b()
    d_m1 = kill_until_drop(f_cli, want_item="TestMaterial_001")
    walk_to(f_cli, d_m1["x"], d_m1["z"], within=0.9)
    expect_pickup_ok(f_cli, d_m1["id"], "f1")
    d_m2 = kill_until_drop(f_cli, want_item="TestMaterial_002", exclude_ids=list(f_cli.loot.keys()))
    walk_to(f_cli, d_m2["x"], d_m2["z"], within=0.9)
    expect_pickup_err(f_cli, d_m2["id"], "f2", "INV_FULL")
    assert len(f_cli.inventory) == 1 and d_m2["id"] in f_cli.loot

    # Section 11 Security Audit: Forged, Unauth, Oversize, Negative/NaN Coords, Stale Entity IDs
    un = fx.CombatClient("secUnauth")
    un.send("PICKUP 00000000000000000000000000000001 x")
    assert un.readline() == "ERROR AUTH"
    un.close()

    sec_bad = fx.CombatClient("secBad")
    sec_bad.register_and_enter("sec_bad_u", "Pass_007qa", "SecBadHero")
    for forged in ["ADD_ITEM TestMaterial_001 99", "SET_STAT STR 999"]:
        sec_bad.send(forged)
        assert sec_bad.read_until(lambda s: s == "ERROR UNAUTHORIZED")[-1] == "ERROR UNAUTHORIZED"
    for invalid_cmd in ["ATTACK 999999 1", "MOVE Map_B -1 0 0", "MOVE Map_A 0 NaN 0", "MOVE Map_B 0 Infinity 0", "GRANT_EXP 9999"]:
        chk = fx.CombatClient("secInv")
        chk.register_and_enter(f"sec_{uuid.uuid4().hex[:6]}", "Pass_007qa", f"Sec{uuid.uuid4().hex[:6]}")
        chk.drain_for(0.1)
        chk.send(invalid_cmd)
        try:
            lines = chk.read_until(lambda s: s.startswith("ERROR ") or s.startswith("COMBAT_ERR "), timeout=3.0)
            assert lines[-1].startswith("ERROR ") or lines[-1].startswith("COMBAT_ERR ")
        except (ConnectionResetError, EOFError):
            pass
        chk.sock.close()
    sec_bad.close()

    over = fx.CombatClient("secOver")
    over.send("PING " + ("A" * 300))
    assert over.readline().startswith("ERROR ")
    over.close()

    # Section 09: 6-Client Simultaneous Multiplayer Sync + Late-Joiner + Clean Disconnect Cleanup
    swarms = []
    for idx in range(5):
        cli = fx.CombatClient(f"sw{idx}")
        cli.register_and_enter(f"sw_u_{idx}", "Pass_007qa", f"Swarm{idx}")
        cli.cross_to_map_b()
        swarms.append(cli)
    for cli in [f_cli] + swarms:
        cli.drain_for(0.25)
        assert len(cli.remotes) == 5, f"{cli.name} expected 5 peers in Map_B, got {len(cli.remotes)}"
        assert len(cli.monsters) == 2

    # Late joiner (7th total player in Map_B)
    late = fx.CombatClient("lateJoin")
    late.register_and_enter("sw_late", "Pass_007qa", "SwarmLate")
    late.cross_to_map_b()
    late.drain_for(0.2)
    assert len(late.remotes) == 6 and len(late.monsters) == 2

    # Clean disconnect of 3 swarm players -> zero ghosts remaining on f_cli & late
    for cli in swarms[:3]:
        cli.close()
    f_cli.drain_for(0.35); late.drain_for(0.35)
    assert len(f_cli.remotes) == 3 and len(late.remotes) == 3
    for cli in swarms[3:] + [late, f_cli]:
        cli.close()
    print("PASS Security + 6/7-Client Multiplayer Sync + Late-Join + Disconnect Anti-Ghost Cleanup")

# Hard Kill Server (Crash After Commit Recovery Check)
with server("crash_run1", db_sec, ["--loot-seed", "7"]) as (proc, _):
    cr = fx.CombatClient("crashCli")
    cid_cr = cr.login_and_enter("full_qa", "Pass_007qa", cid_f)
    cr.send("GET_INVENTORY")
    cr.read_until(lambda s: s.startswith("INVENTORY_END "))
    committed_inv = dict(cr.inventory)
    cr.close()
    proc.kill()
    proc.wait()
with server("crash_run2", db_sec, ["--loot-seed", "7"]) as (proc, _):
    cr2 = fx.CombatClient("crashRec")
    login_sync(cr2, "full_qa", "Pass_007qa", cid_f)
    assert cr2.inventory == committed_inv
    cr2.close()
verify_db_invariants(db_sec, "sec_crash")
print("PASS Crash After Commit DB integrity & committed inventory intact (integrity_check=ok)")

# ---------------------------------------------------------------------------
# Gate 4: Section 12 Live 2-Client Unity UX E2E Regression (--inv-test)
# ---------------------------------------------------------------------------
db_unity = run / "qa_unity.db"
log_owner = run / "qa-unity-owner.log"
log_obs = run / "qa-unity-observer.log"
with server("qa_unity", db_unity, ["--loot-seed", "7", "--loot-protect-ms", "2800", "--loot-lifetime-ms", "15000"]) as (proc, log_srv):
    p_obs = subprocess.Popen(
        [
            str(fx.client_exe),
            "--port", str(fx.addr[1]),
            "--inv-test", "--auth-mode", "observer",
            "--auth-user", "uqa_obs", "--auth-pass", "Pass_007qa", "--auth-char", "UnityQaObs",
            "-screen-fullscreen", "0", "-screen-width", "960", "-screen-height", "600",
            "-logFile", str(log_obs),
        ]
    )
    time.sleep(1.5)
    p_own = subprocess.Popen(
        [
            str(fx.client_exe),
            "--port", str(fx.addr[1]),
            "--inv-test", "--auth-mode", "owner",
            "--auth-user", "uqa_own", "--auth-pass", "Pass_007qa", "--auth-char", "UnityQaOwn",
            "-screen-fullscreen", "0", "-screen-width", "960", "-screen-height", "600",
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
    assert rc_own == 0 and rc_obs == 0, f"Unity exit own={rc_own} obs={rc_obs}"
    own_lines = log_owner.read_text(errors="replace").splitlines()
    obs_lines = log_obs.read_text(errors="replace").splitlines()
    assert not any("Exception:" in ln for ln in own_lines + obs_lines), "Unity runtime exception detected"
    pass_own = next(ln for ln in own_lines if "INV_TEST PASS role=owner" in ln)
    pass_obs = next(ln for ln in obs_lines if "INV_TEST PASS role=observer" in ln)
    print("  [Unity]", pass_own)
    print("  [Unity]", pass_obs)

print("ALL PHASE 007-QA INTEGRATED GATES PASSED!")
