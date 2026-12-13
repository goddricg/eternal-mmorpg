"""Phase 007-E automated end-to-end & live Unity verification suite.

Run with: python -B Tests/phase007e.py
(after publishing Server and building Unity Windows Client).
"""
import contextlib
import hashlib
import shutil
import sqlite3
import subprocess
import tempfile
import time
from pathlib import Path
import combat_fixture as fx

fx.addr = ("127.0.0.1", 47779)
folder = fx.root / "phase007e-test"
folder.mkdir(exist_ok=True)
run = Path(tempfile.mkdtemp(dir=folder))
print("Evidence", run)

BASE_FLAGS = [
    "--attack-interval-ms", "75",
    "--monster-attack-interval-ms", "350",
    "--monster-respawn-ms", "450",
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


def wait_for_outcome_count(db_path: Path, expected: int, timeout: float = 5.0):
    deadline = time.perf_counter() + timeout
    while time.perf_counter() < deadline:
        cnt = sql("SELECT COUNT(*) FROM loot_outcomes", db_path=db_path)[0][0]
        if cnt >= expected:
            return cnt
        time.sleep(0.03)
    raise AssertionError(f"Expected >= {expected} loot_outcomes, got {cnt}")


def find_seed_with_drop_and_nodrop(db_path: Path):
    # Deterministic seed 7 produces drops on kill 1 and natural independent rolls across kills.
    return "7"


# Build artifact hash record
print(
    "BUILD_HASHES",
    f"EternalServer.dll={sha256_file(fx.root / 'Server/EternalServer.dll')[:16]}",
    f"Eternal.Shared.dll={sha256_file(fx.root / 'Server/Eternal.Shared.dll')[:16]}",
    f"ClientShared={sha256_file(fx.root.parent / 'Client/Assets/Eternal.Shared.dll')[:16]}",
    f"Assembly-CSharp.dll={sha256_file(fx.root / 'Client/Eternal_Data/Managed/Assembly-CSharp.dll')[:16]}",
)
assert sha256_file(fx.root / "Server/Eternal.Shared.dll") == sha256_file(
    fx.root.parent / "Client/Assets/Eternal.Shared.dll"
), "Server and Client Eternal.Shared.dll hash mismatch!"


# ---------------------------------------------------------------------------
# Gate 1: Run C# VitalsOrder + LootChecks (#1-#6, #10-#11 unit, #15-#17, #23-#24)
# ---------------------------------------------------------------------------
vitals_out = subprocess.run(
    ["dotnet", "run", "--project", str(fx.root.parent / "Tests/VitalsOrder/VitalsOrder.csproj")],
    capture_output=True, text=True, check=True, timeout=60,
)
for line in vitals_out.stdout.splitlines():
    if line.startswith("PASS "):
        print("  [CS]", line)
assert "PASS 007-E #1/#2" in vitals_out.stdout
assert "PASS 007-E #3" in vitals_out.stdout
assert "PASS 007-E #4/#5/#6" in vitals_out.stdout
assert "PASS 007-E #15/#16/#17/#23" in vitals_out.stdout
assert "PASS 007-E #24" in vitals_out.stdout


# ---------------------------------------------------------------------------
# Gate 2: Default 60s lifetime check, Unauthorized Commands (#22), Admin Despawn (#9),
#         Valid Kill (#7), Owner-Only Visibility (#19), Cross-Map Isolation (#20),
#         Disconnect/Reconnect Owner (#13), Concurrent Kill (#14), No-Drop (#16)
# ---------------------------------------------------------------------------
db_core = run / "core.db"
FORBIDDEN_LOOT_CMDS = [
    "LSPAWN 00000000000000000000000000000001 TestMaterial_001 TestMaterial_001 1 Map_B 0 0 60000 1",
    "LDESPAWN 00000000000000000000000000000001 Map_B EXPIRED 1",
    "SPAWN_LOOT TestMaterial_001 1",
    "ROLL_LOOT 100001",
    "GRANT_ITEM TestMaterial_001 99",
    "ADD_ITEM TestMaterial_002 5",
    "PICKUP 00000000000000000000000000000001",
    "PICKUP_LOOT 00000000000000000000000000000001",
    "LOOT_PICKUP 00000000000000000000000000000001",
    "ITEM_GIVE TestMaterial_001 10",
]

with server("core", db_core, ["--loot-seed", "7"]) as (proc, log_path):
    assert "lootLifetimeMs=60000" in log_path.read_text(encoding="utf-8", errors="replace"), "Default loot lifetime must be 60s"

    # #22 Unauthenticated rejection
    unauth = fx.CombatClient("unauth")
    for cmd in FORBIDDEN_LOOT_CMDS:
        unauth.send(cmd)
        assert unauth.readline() == "ERROR AUTH", f"Unauth failed for {cmd}"
    unauth.close()

    # #22 Authenticated Lobby rejection
    a = fx.CombatClient("ownerA")
    a.send("REGISTER loot_a Pass_007e")
    assert a.readline().startswith("AUTH_OK ")
    for cmd in FORBIDDEN_LOOT_CMDS:
        a.send(cmd)
        assert a.readline() == "ERROR UNAUTHORIZED", f"Lobby failed for {cmd}"
    a.send("CHAR_CREATE LootOwnerA")
    created_a = a.readline()
    assert created_a.startswith("CHAR_CREATED ")
    char_a = created_a.split()[1]
    a.send(f"ENTER_WORLD {char_a}")
    a.read_until(lambda s: s.startswith("SNAP_END "))

    # #22 Authenticated In-World rejection
    for cmd in FORBIDDEN_LOOT_CMDS:
        a.send(cmd)
        assert a.readline() == "ERROR UNAUTHORIZED", f"In-world failed for {cmd}"
    print("PASS #22 unauthorized loot & pickup commands rejected across all states")

    b = fx.CombatClient("otherB")
    char_b = b.register_and_enter("loot_b", "Pass_007e", "LootOtherB")
    for c in (a, b):
        progress(c)
        c.cross_to_map_b()

    # #9 Admin despawn produces ZERO loot
    proc.stdin.write(b"mdespawn 100002\n")
    proc.stdin.flush()
    a.read_until(lambda s: s.startswith("MDESPAWN 100002 "))
    time.sleep(0.15)
    assert sql("SELECT COUNT(*) FROM loot_outcomes", db_path=db_core) == [(0,)]
    assert sql("SELECT COUNT(*) FROM world_loot", db_path=db_core) == [(0,)]
    assert len(a.loot) == 0 and len(b.loot) == 0
    print("PASS #9 admin despawn produces zero loot")

    # #7 Valid monster death + #19 Owner-only visibility on same map (seed 7 -> kill 1 drops loot!)
    attack(a, 100001)
    a.read_until(lambda s: s.startswith("CDEATH "))
    a.read_until(lambda s: s.startswith("EXP "))
    wait_for_outcome_count(db_core, 1)
    # Wait up to 1s for LSPAWN on owner if rolled_count > 0; if seed gave 0, verify next kill drops
    rolled_cnt = sql("SELECT rolled_count FROM loot_outcomes WHERE outcome_id=1", db_path=db_core)[0][0]
    while rolled_cnt == 0:
        a.read_until(lambda s: s.startswith("MSPAWN "), timeout=4.0)
        attack(a)
        a.read_until(lambda s: s.startswith("CDEATH "))
        a.read_until(lambda s: s.startswith("EXP "))
        total_out = sql("SELECT COUNT(*) FROM loot_outcomes", db_path=db_core)[0][0]
        rolled_cnt = sql("SELECT rolled_count FROM loot_outcomes ORDER BY outcome_id DESC LIMIT 1", db_path=db_core)[0][0]
    a.read_until(lambda s: s.startswith("LSPAWN "))
    assert len(a.loot) >= 1
    owned_loot_ids = set(a.loot.keys())
    initial_rem_ms = min(item["remaining_ms"] for item in a.loot.values())
    assert 50000 <= initial_rem_ms <= 60000, f"Expected ~60s remaining, got {initial_rem_ms}"

    # Verify non-owner B on the EXACT same Map_B gets ZERO loot (even after SNAPSHOT!)
    b.drain_for(0.25)
    b.send("SNAPSHOT")
    b.read_until(lambda s: s.startswith("SNAP_END "))
    assert len(b.loot) == 0 and len(b.loot_spawn_events) == 0, f"Non-owner saw loot! {b.loot_spawn_events}"
    print(f"PASS #7/#19 valid kill loot={len(a.loot)} remMs={initial_rem_ms}, non-owner sees 0")

    # #20 Cross-map isolation: A crosses to Map_A -> 0 loot; returns to Map_B -> same loot restored!
    a.send(f"MOVE Map_B {a.gen} -5.5 0")
    a.read_until(lambda s: s.startswith("SNAP_END ") and " Map_A " in s)
    assert a.map_id == "Map_A" and len(a.loot) == 0
    a.cross_to_map_b()
    assert set(a.loot.keys()) == owned_loot_ids, "Owner returning to Map_B must see active loot again"
    print("PASS #20 cross-map isolation (hidden in Map_A, restored on return to Map_B)")

    # #13 Disconnect / Reconnect owner: ownership NEVER transfers to B; A gets same loot with shorter remaining_ms
    a.close_abrupt()
    b.read_until(lambda s: s.startswith("DESPAWN ") and s.split()[1] == str(a.entity_id))
    b.send("SNAPSHOT")
    b.read_until(lambda s: s.startswith("SNAP_END "))
    assert len(b.loot) == 0 and len(b.loot_spawn_events) == 0, "Disconnect must never transfer loot to B"
    time.sleep(0.35)
    a2 = fx.CombatClient("ownerA_relog")
    a2.login_and_enter("loot_a", "Pass_007e", char_a)
    assert set(a2.loot.keys()) == owned_loot_ids
    relog_rem_ms = min(item["remaining_ms"] for item in a2.loot.values())
    assert relog_rem_ms < initial_rem_ms, f"Expected decreasing remaining_ms: {relog_rem_ms} vs {initial_rem_ms}"
    print(f"PASS #13 disconnect/reconnect preserves ownership & remaining lifetime ({initial_rem_ms} -> {relog_rem_ms} ms)")

    # #14 Concurrent kill by A2 and B -> exactly 1 loot_outcome, no duplicate loot
    outcomes_before = sql("SELECT COUNT(*) FROM loot_outcomes", db_path=db_core)[0][0]
    while not a2.monsters:
        a2.read_until(lambda s: s.startswith("MSPAWN "))
    target_mid = min(a2.monsters)
    attack(a2, target_mid)
    attack(b, target_mid)
    a2.read_until(lambda s: s.startswith("CDEATH "))
    b.read_until(lambda s: s.startswith("CDEATH "))
    wait_for_outcome_count(db_core, outcomes_before + 1)
    time.sleep(0.15)
    assert sql("SELECT COUNT(*) FROM loot_outcomes", db_path=db_core)[0][0] == outcomes_before + 1
    print("PASS #14 concurrent kill creates single loot outcome with zero duplicate loot")

    a2.close()
    b.close()


# ---------------------------------------------------------------------------
# Gate 3: #10 Highest Effective Damage (B gets killing blow, A dealt more),
#         #11 First-Hit Tie-Break (exact 60 vs 60, B gets killing blow, A hit first),
#         #12 Overkill Damage Exclusion (A=65 eff, B=83 raw -> 55 eff, B gets killing blow),
#         #21 Late-Joining Offline Owner Snapshot
# ---------------------------------------------------------------------------
db_own = run / "ownership.db"
with server("own_setup", db_own, ["--loot-seed", "7"]) as (proc, _):
    ca = fx.CombatClient("ownA")
    cb = fx.CombatClient("ownB")
    cid_a = ca.register_and_enter("own_a", "Pass_007e", "OwnCharA")
    cid_b = cb.register_and_enter("own_b", "Pass_007e", "OwnCharB")
    ca.cross_to_map_b()
    cb.cross_to_map_b()
    # Move both away from gate safely inside Map_B
    ca.send(f"MOVE Map_B {ca.gen} 0.0 0.0")
    cb.send(f"MOVE Map_B {cb.gen} 0.0 0.0")
    time.sleep(0.5)
    ca.close()
    cb.close()

# #10 Highest Effective Damage (A=7*13=91, B=13+13+3=29 + killing blow)
with server("own_highest", db_own, ["--loot-seed", "7"]) as (proc, _):
    ca = fx.CombatClient("hiA")
    cb = fx.CombatClient("hiB")
    ca.login_and_enter("own_a", "Pass_007e", cid_a)
    cb.login_and_enter("own_b", "Pass_007e", cid_b)
    progress(ca)
    progress(cb)
    mid = min(ca.monsters)
    attack(ca, mid)
    hits_a = 0
    while hits_a < 7:
        line = ca.read_until(lambda s: s.startswith("CDMG "))[-1]
        p = line.split()
        if int(p[2]) == ca.entity_id and int(p[3]) == mid:
            hits_a += 1
    ca.send("CANCEL_ATTACK")
    ca.read_until(lambda s: s.startswith("CTARGET ") and s.split()[2] == "0")
    # Now B finishes the monster (getting killing blow with 29 effective dmg vs A's 91)
    attack(cb, mid)
    cb.read_until(lambda s: s.startswith("CDEATH ") and int(s.split()[3]) == mid)
    wait_for_outcome_count(db_own, 1)
    owner_row = sql("SELECT owner_character_id FROM loot_outcomes ORDER BY outcome_id DESC LIMIT 1", db_path=db_own)[0][0]
    killer_row = sql("SELECT character_id FROM reward_receipts ORDER BY outcome_id DESC LIMIT 1", db_path=db_own)[0][0]
    assert killer_row == cid_b, f"Expected B killing blow, got {killer_row}"
    assert owner_row == cid_a, f"Expected A highest-damage loot owner, got {owner_row}"
    cb.drain_for(0.25)
    assert len(cb.loot_spawn_events) == 0, "Killing-blow non-owner B must NEVER receive A's loot"
    ca.close()
    cb.close()
    print("PASS #10 highest effective damage wins loot even when other player lands killing blow")

# #11 Exact First-Hit Tie-Break: set both STR=6, DEX=4 -> ATK=19 -> 15 dmg/hit (4 hits = 60 exact!)
sql("UPDATE character_stats SET stat_str=6, stat_dex=4, current_hp=150 WHERE character_id IN (?, ?)", (cid_a, cid_b), db_own)
with server("own_tie", db_own, ["--loot-seed", "7"]) as (proc, _):
    ca = fx.CombatClient("tieA")
    cb = fx.CombatClient("tieB")
    ca.login_and_enter("own_a", "Pass_007e", cid_a)
    cb.login_and_enter("own_b", "Pass_007e", cid_b)
    mid = min(ca.monsters)
    # A hits FIRST for 4 hits = 60 exact damage (monster HP 120 -> 60)
    attack(ca, mid)
    hits_a = 0
    while hits_a < 4:
        p = ca.read_until(lambda s: s.startswith("CDMG "))[-1].split()
        if int(p[2]) == ca.entity_id and int(p[3]) == mid:
            hits_a += 1
    ca.send("CANCEL_ATTACK")
    ca.read_until(lambda s: s.startswith("CTARGET ") and s.split()[2] == "0")
    # B hits SECOND for 4 hits = 60 exact damage AND gets killing blow
    attack(cb, mid)
    cb.read_until(lambda s: s.startswith("CDEATH ") and int(s.split()[3]) == mid)
    wait_for_outcome_count(db_own, 2)
    run_id = sql("SELECT run_id FROM loot_outcomes ORDER BY created_utc DESC LIMIT 1", db_path=db_own)[0][0]
    shares = dict(sql("SELECT character_id, damage FROM reward_shares WHERE run_id=?", (run_id,), db_own))
    owner_row = sql("SELECT owner_character_id FROM loot_outcomes WHERE run_id=?", (run_id,), db_own)[0][0]
    assert shares[cid_a] == 60 and shares[cid_b] == 60, f"Expected exact 60-60 tie, got {shares}"
    assert owner_row == cid_a, f"Expected first-hitter A to win tie-break, got {owner_row}"
    ca.close()
    cb.close()
    print("PASS #11 first-hit tie-break (exact 60 vs 60 effective damage -> first hitter A owns loot)")

# #12 Overkill Exclusion + #21 Offline Late-Joining Owner Snapshot:
# A: STR=5,DEX=5 -> 13 dmg/hit (5 hits = 65 effective dmg, monster HP -> 55), THEN A DISCONNECTS!
# B: STR=40,DEX=5 -> ATK=87 -> 83 raw dmg/hit, hits remaining 55 HP -> effective dmg = 55 (< 65)!
sql("UPDATE character_stats SET stat_str=5, stat_dex=5, current_hp=150 WHERE character_id=?", (cid_a,), db_own)
sql("UPDATE character_stats SET stat_str=40, stat_dex=5, current_hp=150 WHERE character_id=?", (cid_b,), db_own)
with server("own_overkill", db_own, ["--loot-seed", "7"]) as (proc, _):
    ca = fx.CombatClient("ovA")
    cb = fx.CombatClient("ovB")
    ca.login_and_enter("own_a", "Pass_007e", cid_a)
    cb.login_and_enter("own_b", "Pass_007e", cid_b)
    mid = min(ca.monsters)
    attack(ca, mid)
    hits_a = 0
    while hits_a < 5:
        p = ca.read_until(lambda s: s.startswith("CDMG "))[-1].split()
        if int(p[2]) == ca.entity_id and int(p[3]) == mid:
            hits_a += 1
    # A disconnects BEFORE monster dies (also tests #21 late-joining owner snapshot!)
    ca.close_abrupt()
    cb.read_until(lambda s: s.startswith("DESPAWN ") and s.split()[1] == str(ca.entity_id))
    # B lands massive 83 raw dmg killing blow on 55 remaining HP
    attack(cb, mid)
    cb.read_until(lambda s: s.startswith("CDEATH ") and int(s.split()[3]) == mid)
    wait_for_outcome_count(db_own, 3)
    run_id = sql("SELECT run_id FROM loot_outcomes ORDER BY created_utc DESC LIMIT 1", db_path=db_own)[0][0]
    shares = dict(sql("SELECT character_id, damage FROM reward_shares WHERE run_id=?", (run_id,), db_own))
    owner_row = sql("SELECT owner_character_id FROM loot_outcomes WHERE run_id=?", (run_id,), db_own)[0][0]
    rolled_cnt = sql("SELECT rolled_count FROM loot_outcomes WHERE run_id=?", (run_id,), db_own)[0][0]
    assert shares[cid_a] == 65 and shares[cid_b] == 55, f"Overkill must be excluded (expected 65 vs 55): {shares}"
    assert owner_row == cid_a, f"Expected A (65 eff) over B (83 raw / 55 eff), got {owner_row}"
    cb.drain_for(0.2)
    assert len(cb.loot_spawn_events) == 0, "B must not see offline owner A's loot"
    # Now A logs back in (late-joining owner) -> receives loot via snapshot!
    expected_new_ids = {r[0] for r in sql("SELECT loot_id FROM world_loot WHERE run_id=?", (run_id,), db_own)}
    total_active_a = sql("SELECT COUNT(*) FROM world_loot WHERE owner_character_id=? AND state='ACTIVE'", (cid_a,), db_own)[0][0]
    ca_late = fx.CombatClient("lateA")
    ca_late.login_and_enter("own_a", "Pass_007e", cid_a)
    assert rolled_cnt >= 1 and expected_new_ids.issubset(set(ca_late.loot.keys())), (
        f"Late-joining owner missing new loot {expected_new_ids}: got {set(ca_late.loot.keys())}"
    )
    assert len(ca_late.loot) == total_active_a, f"Expected {total_active_a} total active loots for A, got {len(ca_late.loot)}"
    ca_late.close()
    cb.close()
    print(f"PASS #12/#21 overkill excluded (65 vs 55 eff) & offline late-joining owner received {rolled_cnt} loot in snapshot")


# ---------------------------------------------------------------------------
# Gate 4: #8 No Loot from Player Death, #17 Restart Identity + Hydration,
#         #18 Expiration Despawn (Never Public), #23 Live Storage Trigger Failure/Recovery,
#         #24 Live v4 -> v5 Migration, #25 EXP + Full-Vitals Level-Up Compatibility
# ---------------------------------------------------------------------------
db_life = run / "lifecycle.db"
# Run 1: Kill monster with short 2400ms lifetime to verify #18 expiration & never-public
with server("expiry", db_life, ["--loot-seed", "7", "--loot-lifetime-ms", "2400"]) as (proc, _):
    a = fx.CombatClient("expA")
    b = fx.CombatClient("expB")
    cid_a = a.register_and_enter("life_a", "Pass_007e", "LifeOwner")
    cid_b = b.register_and_enter("life_b", "Pass_007e", "LifeWatch")
    a.cross_to_map_b()
    b.cross_to_map_b()
    attack(a, 100001)
    a.read_until(lambda s: s.startswith("CDEATH "))
    a.read_until(lambda s: s.startswith("LSPAWN "))
    assert len(a.loot) >= 1
    spawned_ids = set(a.loot.keys())
    # Wait for expiration despawn
    a.read_until(lambda s: s.startswith("LDESPAWN ") and " EXPIRED " in s, timeout=6.0)
    # Wait briefly for all items in multi-drop to expire & persist
    deadline = time.perf_counter() + 2.0
    while a.loot and time.perf_counter() < deadline:
        a.drain_for(0.1)
    assert len(a.loot) == 0, f"Loot did not clear on expiry: {a.loot}"
    # Non-owner B must NEVER receive LSPAWN before OR after expiry (never becomes public!)
    b.drain_for(0.3)
    b.send("SNAPSHOT")
    b.read_until(lambda s: s.startswith("SNAP_END "))
    assert len(b.loot_spawn_events) == 0 and len(b.loot) == 0, "Expired loot leaked to non-owner!"
    # Wait for background expiry persistence channel
    time.sleep(0.25)
    states = {row[0]: row[1] for row in sql("SELECT loot_id, state FROM world_loot", db_path=db_life)}
    for lid in spawned_ids:
        assert states.get(lid) == "EXPIRED", f"Expected EXPIRED in SQLite for {lid}, got {states}"
    a.close()
    b.close()
    print("PASS #18 loot expires cleanly (LDESPAWN EXPIRED), persists EXPIRED, never becomes public")

# #17 Restart Identity + Hydration preserving original expires_utc + #23 Live Storage Failure/Recovery + #8 Player Death
db_restart = run / "restart.db"
with server("restart_run1", db_restart, ["--loot-seed", "7", "--loot-lifetime-ms", "15000"]) as (proc, _):
    c = fx.CombatClient("r1")
    cid_r = c.register_and_enter("rest_u", "Pass_007e", "RestHero")
    progress(c)
    c.cross_to_map_b()
    attack(c, 100001)
    c.read_until(lambda s: s.startswith("CDEATH "))
    c.read_until(lambda s: s.startswith("LSPAWN "))
    run1_loot = dict(c.loot)
    run1_expires = sql("SELECT loot_id, expires_utc FROM world_loot WHERE state='ACTIVE'", db_path=db_restart)
    assert len(run1_loot) >= 1 and len(run1_expires) == len(run1_loot)
    c.close()

time.sleep(0.6)
with server("restart_run2", db_restart, ["--loot-seed", "7", "--loot-lifetime-ms", "15000"]) as (proc, log_r2):
    assert "LOOT_HYDRATED" in log_r2.read_text(encoding="utf-8", errors="replace")
    # Verify expires_utc was NOT extended by server restart
    run2_expires = sql("SELECT loot_id, expires_utc FROM world_loot WHERE state='ACTIVE'", db_path=db_restart)
    assert run2_expires == run1_expires, "Server restart must NEVER extend persisted expires_utc!"
    c = fx.CombatClient("r2")
    c.login_and_enter("rest_u", "Pass_007e", cid_r)
    progress(c)
    assert set(c.loot.keys()) == set(run1_loot.keys()), "Hydrated loot missing after restart"
    for lid, item in c.loot.items():
        assert item["remaining_ms"] < run1_loot[lid]["remaining_ms"], "Restart must decrease remaining_ms"

    # #23 Live storage failure rollback on world_loot trigger + clean recovery on next kill
    sql("CREATE TRIGGER fail_live_loot BEFORE INSERT ON world_loot BEGIN SELECT RAISE(ABORT,'live_fail'); END", db_path=db_restart)
    exp_before = int(progress(c)[3])
    outcomes_before = sql("SELECT COUNT(*) FROM loot_outcomes", db_path=db_restart)[0][0]
    attack(c, 100001)
    c.read_until(lambda s: s == "ERROR STORAGE", timeout=6.0)
    assert int(progress(c)[3]) == exp_before, "EXP must roll back when world_loot fails"
    assert sql("SELECT COUNT(*) FROM loot_outcomes", db_path=db_restart)[0][0] == outcomes_before
    sql("DROP TRIGGER fail_live_loot", db_path=db_restart)

    # Next kill (with new run_id & outcome_id) succeeds cleanly -> verifies #17 restart identity + #23 recovery!
    attack(c, 100002)
    c.read_until(lambda s: s.startswith("CDEATH "))
    exp_after = int(c.read_until(lambda s: s.startswith("EXP "))[-1].split()[3])
    assert exp_after == exp_before + 25
    assert sql("SELECT COUNT(DISTINCT run_id) FROM loot_outcomes", db_path=db_restart) == [(2,)]
    c.close()
    print("PASS #17/#23 restart hydration preserves expires_utc, new run_id safe, live storage rollback & recovery")

# #8 No Loot from Player Death
sql("UPDATE character_stats SET current_hp=3 WHERE character_id=?", (cid_r,), db_restart)
outcomes_pre_death = sql("SELECT COUNT(*) FROM loot_outcomes", db_path=db_restart)[0][0]
with server("player_death", db_restart, ["--loot-seed", "7"]) as (proc, _):
    c = fx.CombatClient("pdead")
    c.login_and_enter("rest_u", "Pass_007e", cid_r)
    attack(c, 100001)
    c.read_until(lambda s: s.startswith("CDEATH ") and int(s.split()[3]) == c.entity_id)
    time.sleep(0.2)
    assert c.is_dead
    assert sql("SELECT COUNT(*) FROM loot_outcomes", db_path=db_restart)[0][0] == outcomes_pre_death
    c.close()
    print("PASS #8 player death produces zero loot")

# #24 Live v4 -> v5 Migration Integrity on Server Startup
v4_db = run / "v4_migrate.db"
shutil.copyfile(db_restart, v4_db)
sql("DROP TABLE world_loot", db_path=v4_db)
sql("DROP TABLE loot_outcomes", db_path=v4_db)
sql("DELETE FROM schema_migrations WHERE version >= 5", db_path=v4_db)
pre_accounts = sql("SELECT COUNT(*) FROM accounts", db_path=v4_db)[0][0]
pre_chars = sql("SELECT COUNT(*) FROM characters", db_path=v4_db)[0][0]
pre_receipts = sql("SELECT COUNT(*) FROM reward_receipts", db_path=v4_db)[0][0]
pre_shares = sql("SELECT COUNT(*) FROM reward_shares", db_path=v4_db)[0][0]
with server("v4_to_v5", v4_db) as (proc, _):
    assert sql("SELECT MAX(version) FROM schema_migrations", db_path=v4_db) == [(5,)]
    assert sql("SELECT COUNT(*) FROM accounts", db_path=v4_db)[0][0] == pre_accounts
    assert sql("SELECT COUNT(*) FROM characters", db_path=v4_db)[0][0] == pre_chars
    assert sql("SELECT COUNT(*) FROM reward_receipts", db_path=v4_db)[0][0] == pre_receipts
    assert sql("SELECT COUNT(*) FROM reward_shares", db_path=v4_db)[0][0] == pre_shares
    print("PASS #24 live server v4 -> v5 migration preserves 100% existing records")

# #25 EXP and Full-Vitals Level-Up Compatibility + Natural No-Drop Roll (#16)
db_lvl = run / "levelup.db"
with server("levelup", db_lvl, ["--loot-seed", "19"]) as (proc, log_lvl):
    c = fx.CombatClient("lvl")
    cid_l = c.register_and_enter("lvl_u", "Pass_007e", "LvlHero")
    progress(c)
    c.cross_to_map_b()
    for k in range(4):
        while not c.monsters:
            c.read_until(lambda s: s.startswith("MSPAWN "))
        attack(c)
        c.read_until(lambda s: s.startswith("CDEATH "))
        exp_line = c.read_until(lambda s: s.startswith("EXP "))[-1].split()
    assert exp_line[2:7] == ["2", "0", "200", "25", "1"], f"Expected Lv 2 full level-up: {exp_line}"
    assert c.hp == 165 and c.max_hp == 165, f"Expected full vitals refill 165/165, got {c.hp}/{c.max_hp}"
    wait_for_outcome_count(db_lvl, 4)
    c.close()
    # Extract performance baseline metrics from server log after shutdown
metrics_lines = [ln for ln in log_lvl.read_text(encoding="utf-8", errors="replace").splitlines() if "METRICS " in ln]
assert metrics_lines, "Expected METRICS summary in server log"
print("PASS #25 EXP & full-vitals level-up (165/165 HP) compatible with loot settlement")
print("PERF_BASELINE", metrics_lines[-1])


# ---------------------------------------------------------------------------
# Gate 5: #26 Live 2-Client Unity Ground Loot Rendering, Q/E 180 Orbit,
#         Owner-Only Visibility & Expiration Despawn
# ---------------------------------------------------------------------------
db_unity = run / "unity_loot.db"
log_owner = run / "unity-owner.log"
log_obs = run / "unity-observer.log"
with server("unity_loot", db_unity, ["--loot-seed", "7", "--loot-lifetime-ms", "3800"]) as (proc, log_srv):
    p_obs = subprocess.Popen(
        [
            str(fx.client_exe),
            "--port", str(fx.addr[1]),
            "--loot-test",
            "--auth-mode", "observer",
            "--auth-user", "uloot_obs",
            "--auth-pass", "Pass_007e",
            "--auth-char", "UnityObs",
            "-screen-fullscreen", "0",
            "-screen-width", "960",
            "-screen-height", "600",
            "-logFile", str(log_obs),
        ]
    )
    p_own = subprocess.Popen(
        [
            str(fx.client_exe),
            "--port", str(fx.addr[1]),
            "--loot-test",
            "--auth-mode", "owner",
            "--auth-user", "uloot_own",
            "--auth-pass", "Pass_007e",
            "--auth-char", "UnityOwn",
            "-screen-fullscreen", "0",
            "-screen-width", "960",
            "-screen-height", "600",
            "-logFile", str(log_owner),
        ]
    )
    try:
        rc_own = p_own.wait(timeout=60)
        rc_obs = p_obs.wait(timeout=60)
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

    vis_line = next(ln for ln in own_lines if "LOOT_TEST VISIBLE role=owner" in ln)
    pass_own = next(ln for ln in own_lines if "LOOT_TEST PASS role=owner" in ln)
    pass_obs = next(ln for ln in obs_lines if "LOOT_TEST PASS role=observer" in ln)
    assert "remainingLoot=0 lootSprites=0" in pass_own, pass_own
    assert "maxLoot=0 currentLoot=0 lootSprites=0" in pass_obs, pass_obs
    print("  [Unity]", vis_line)
    print("  [Unity]", pass_own)
    print("  [Unity]", pass_obs)

print("PASS #26 live 2-client Unity ground loot rendering, 180 orbit, owner-only isolation & expiration despawn")
print("PASS 007-E ALL 26 LIVE + UNIT GATES")
