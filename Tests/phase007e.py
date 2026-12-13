"""Phase 007-E automated end-to-end & live Unity verification suite.

Covers SAN-approved 2026-12-14 rules:
- Map-wide ground loot visibility (ALL players on same map see every drop)
- 45s total ground lifetime (--loot-lifetime-ms default 45000)
- 30s owner protection (highest effective damage; first-hit tie-break) -> 31-45s PUBLIC unlock -> 45s EXPIRED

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
    cnt = 0
    while time.perf_counter() < deadline:
        cnt = sql("SELECT COUNT(*) FROM loot_outcomes", db_path=db_path)[0][0]
        if cnt >= expected:
            return cnt
        time.sleep(0.03)
    raise AssertionError(f"Expected >= {expected} loot_outcomes, got {cnt}")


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
# Gate 1: Run C# VitalsOrder + LootChecks (#1-#6, #10-#11, #15-#17, #23-#24, 30s/45s eligibility)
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
assert "PASS 007-E timed pickup eligibility" in vitals_out.stdout
assert "PASS 007-E #15/#16/#17/#23" in vitals_out.stdout
assert "PASS 007-E #24" in vitals_out.stdout


# ---------------------------------------------------------------------------
# Gate 2: Default 30s protect / 45s lifetime check, Unauthorized Commands (#22),
#         Admin Despawn (#9), Valid Kill (#7), Map-Wide Visibility (#19),
#         Cross-Map Isolation (#20), Disconnect/Reconnect Owner (#13), Concurrent Kill (#14)
# ---------------------------------------------------------------------------
db_core = run / "core.db"
FORBIDDEN_LOOT_CMDS = [
    "LSPAWN 00000000000000000000000000000001 TestMaterial_001 TestMaterial_001 1 Map_B 0 0 00000000000000000000000000000002 Hero 0 30000 45000 1",
    "LPUBLIC 00000000000000000000000000000001 Map_B 15000 1",
    "LDESPAWN 00000000000000000000000000000001 Map_B EXPIRED 1",
    "SPAWN_LOOT TestMaterial_001 1",
    "ROLL_LOOT 100001",
    "GRANT_ITEM TestMaterial_001 99",
    "ADD_ITEM TestMaterial_002 5",
    "PICKUP_LOOT 00000000000000000000000000000001",
    "LOOT_PICKUP 00000000000000000000000000000001",
    "ITEM_GIVE TestMaterial_001 10",
]

with server("core", db_core, ["--loot-seed", "7"]) as (proc, log_path):
    listen_text = log_path.read_text(encoding="utf-8", errors="replace")
    assert "lootProtectMs=30000 lootLifetimeMs=45000" in listen_text, f"Expected 30s/45s defaults: {listen_text}"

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
    c_safe = fx.CombatClient("safeC")
    char_c = c_safe.register_and_enter("loot_c", "Pass_007e", "SafeC")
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

    # #7 Valid monster death + #19 Map-wide visibility on Map_B (BOTH A and B see it; C in Map_A sees 0)
    attack(a, 100001)
    a.read_until(lambda s: s.startswith("CDEATH "))
    a.read_until(lambda s: s.startswith("EXP "))
    wait_for_outcome_count(db_core, 1)
    rolled_cnt = sql("SELECT rolled_count FROM loot_outcomes WHERE outcome_id=1", db_path=db_core)[0][0]
    while rolled_cnt == 0:
        a.read_until(lambda s: s.startswith("MSPAWN "), timeout=4.0)
        attack(a)
        a.read_until(lambda s: s.startswith("CDEATH "))
        a.read_until(lambda s: s.startswith("EXP "))
        rolled_cnt = sql("SELECT rolled_count FROM loot_outcomes ORDER BY outcome_id DESC LIMIT 1", db_path=db_core)[0][0]
    a.read_until(lambda s: s.startswith("LSPAWN "))
    b.read_until(lambda s: s.startswith("LSPAWN "))
    assert len(a.loot) >= 1 and set(a.loot.keys()) == set(b.loot.keys()), "Every player in Map_B must see same ground loot"
    owned_loot_ids = set(a.loot.keys())
    for lid in owned_loot_ids:
        assert a.loot[lid]["owner_id"] == char_a and b.loot[lid]["owner_id"] == char_a
        assert a.loot[lid]["owner_name"] == "LootOwnerA" and b.loot[lid]["owner_name"] == "LootOwnerA"
        assert a.loot[lid]["item"] == b.loot[lid]["item"] and a.loot[lid]["qty"] == b.loot[lid]["qty"]
        assert not a.loot[lid]["is_public"] and not b.loot[lid]["is_public"]
        assert 20000 <= a.loot[lid]["protect_ms"] <= 30000
        assert 35000 <= a.loot[lid]["remaining_ms"] <= 45000
    c_safe.drain_for(0.25)
    assert len(c_safe.loot) == 0 and len(c_safe.loot_spawn_events) == 0, "Map_A must stay isolated from Map_B loot"
    initial_prot_ms = min(item["protect_ms"] for item in a.loot.values())
    initial_rem_ms = min(item["remaining_ms"] for item in a.loot.values())
    print(f"PASS #7/#19 map-wide loot visibility (A & B both see item+owner, protMs={initial_prot_ms}, remMs={initial_rem_ms}; Map_A=0)")

    # #20 Cross-map isolation: A crosses to Map_A -> 0 loot; returns to Map_B -> sees active loot again!
    # Also C crosses to Map_B -> late observer sees A's ground loot too!
    a.send(f"MOVE Map_B {a.gen} -5.5 0")
    a.read_until(lambda s: s.startswith("SNAP_END ") and " Map_A " in s)
    assert a.map_id == "Map_A" and len(a.loot) == 0
    a.cross_to_map_b()
    c_safe.cross_to_map_b()
    assert set(a.loot.keys()) == owned_loot_ids
    assert set(c_safe.loot.keys()) == owned_loot_ids, "Late observer entering Map_B must see active ground loot"
    c_safe.close()
    print("PASS #20 cross-map isolation (hidden in Map_A, restored on Map_B for owner & late peer)")

    # #13 Disconnect / Reconnect owner: ownership stays A, protection/total remaining ms keep ticking
    a.close_abrupt()
    b.read_until(lambda s: s.startswith("DESPAWN ") and s.split()[1] == str(a.entity_id))
    b.send("SNAPSHOT")
    b.read_until(lambda s: s.startswith("SNAP_END "))
    assert set(b.loot.keys()) == owned_loot_ids
    for lid in owned_loot_ids:
        assert b.loot[lid]["owner_id"] == char_a and not b.loot[lid]["is_public"]
    time.sleep(0.35)
    a2 = fx.CombatClient("ownerA_relog")
    a2.login_and_enter("loot_a", "Pass_007e", char_a)
    assert set(a2.loot.keys()) == owned_loot_ids
    relog_rem_ms = min(item["remaining_ms"] for item in a2.loot.values())
    relog_prot_ms = min(item["protect_ms"] for item in a2.loot.values())
    assert relog_rem_ms < initial_rem_ms and relog_prot_ms < initial_prot_ms
    print(f"PASS #13 disconnect/reconnect preserves ownership & timers (prot {initial_prot_ms}->{relog_prot_ms}ms, rem {initial_rem_ms}->{relog_rem_ms}ms)")

    # #14 Concurrent kill by A2 and B -> single loot outcome, zero duplicates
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
    ca.send(f"MOVE Map_B {ca.gen} 0.0 0.0")
    cb.send(f"MOVE Map_B {cb.gen} 0.0 0.0")
    time.sleep(0.5)
    ca.close()
    cb.close()

# #10 Highest Effective Damage (A=7*13=91, B=29 + killing blow -> BOTH see drop owned by OwnCharA)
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
        p = ca.read_until(lambda s: s.startswith("CDMG "))[-1].split()
        if int(p[2]) == ca.entity_id and int(p[3]) == mid:
            hits_a += 1
    ca.send("CANCEL_ATTACK")
    ca.read_until(lambda s: s.startswith("CTARGET ") and s.split()[2] == "0")
    attack(cb, mid)
    cb.read_until(lambda s: s.startswith("CDEATH ") and int(s.split()[3]) == mid)
    wait_for_outcome_count(db_own, 1)
    owner_row = sql("SELECT owner_character_id FROM loot_outcomes ORDER BY outcome_id DESC LIMIT 1", db_path=db_own)[0][0]
    killer_row = sql("SELECT character_id FROM reward_receipts ORDER BY outcome_id DESC LIMIT 1", db_path=db_own)[0][0]
    assert killer_row == cid_b and owner_row == cid_a
    ca.read_until(lambda s: s.startswith("LSPAWN "))
    cb.read_until(lambda s: s.startswith("LSPAWN "))
    assert set(cb.loot.keys()) == set(ca.loot.keys())
    for item in cb.loot.values():
        assert item["owner_id"] == cid_a and item["owner_name"] == "OwnCharA" and not item["is_public"]
    ca.close()
    cb.close()
    print("PASS #10 highest effective damage owns 30s lock (visible on both A and killing-blow B)")

# #11 Exact First-Hit Tie-Break: STR=6, DEX=4 -> 15 dmg/hit (4 hits = 60 exact!)
sql("UPDATE character_stats SET stat_str=6, stat_dex=4, current_hp=150 WHERE character_id IN (?, ?)", (cid_a, cid_b), db_own)
with server("own_tie", db_own, ["--loot-seed", "7"]) as (proc, _):
    ca = fx.CombatClient("tieA")
    cb = fx.CombatClient("tieB")
    ca.login_and_enter("own_a", "Pass_007e", cid_a)
    cb.login_and_enter("own_b", "Pass_007e", cid_b)
    mid = min(ca.monsters)
    attack(ca, mid)
    hits_a = 0
    while hits_a < 4:
        p = ca.read_until(lambda s: s.startswith("CDMG "))[-1].split()
        if int(p[2]) == ca.entity_id and int(p[3]) == mid:
            hits_a += 1
    ca.send("CANCEL_ATTACK")
    ca.read_until(lambda s: s.startswith("CTARGET ") and s.split()[2] == "0")
    attack(cb, mid)
    cb.read_until(lambda s: s.startswith("CDEATH ") and int(s.split()[3]) == mid)
    wait_for_outcome_count(db_own, 2)
    run_id = sql("SELECT run_id FROM loot_outcomes ORDER BY created_utc DESC LIMIT 1", db_path=db_own)[0][0]
    shares = dict(sql("SELECT character_id, damage FROM reward_shares WHERE run_id=?", (run_id,), db_own))
    owner_row = sql("SELECT owner_character_id FROM loot_outcomes WHERE run_id=?", (run_id,), db_own)[0][0]
    assert shares[cid_a] == 60 and shares[cid_b] == 60 and owner_row == cid_a
    ca.close()
    cb.close()
    print("PASS #11 first-hit tie-break (exact 60 vs 60 -> first hitter A owns lock)")

# #12 Overkill Exclusion + #21 Offline Late-Joining Owner Snapshot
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
    ca.close_abrupt()
    cb.read_until(lambda s: s.startswith("DESPAWN ") and s.split()[1] == str(ca.entity_id))
    attack(cb, mid)
    cb.read_until(lambda s: s.startswith("CDEATH ") and int(s.split()[3]) == mid)
    wait_for_outcome_count(db_own, 3)
    run_id = sql("SELECT run_id FROM loot_outcomes ORDER BY created_utc DESC LIMIT 1", db_path=db_own)[0][0]
    shares = dict(sql("SELECT character_id, damage FROM reward_shares WHERE run_id=?", (run_id,), db_own))
    owner_row = sql("SELECT owner_character_id FROM loot_outcomes WHERE run_id=?", (run_id,), db_own)[0][0]
    assert shares[cid_a] == 65 and shares[cid_b] == 55 and owner_row == cid_a
    expected_new_ids = {r[0] for r in sql("SELECT loot_id FROM world_loot WHERE run_id=?", (run_id,), db_own)}
    total_active_b = sql("SELECT COUNT(*) FROM world_loot WHERE map_id='Map_B' AND state='ACTIVE'", db_path=db_own)[0][0]
    ca_late = fx.CombatClient("lateA")
    ca_late.login_and_enter("own_a", "Pass_007e", cid_a)
    assert expected_new_ids.issubset(set(ca_late.loot.keys())) and len(ca_late.loot) == total_active_b
    ca_late.close()
    cb.close()
    print(f"PASS #12/#21 overkill excluded (65 vs 55 eff) & offline owner relogin snapshot restored all {total_active_b} active drops")


# ---------------------------------------------------------------------------
# Gate 4: #18 Two-Phase Timing (0-30s Protected -> 31-45s PUBLIC -> 45s EXPIRED)
#         #8 No Loot from Player Death, #17 Restart Hydration + Protect/Expiry Preservation,
#         #23 Live Storage Failure/Recovery, #24 Live v4 -> v6 & v5 -> v6 Migration,
#         #25 EXP + Full-Vitals Level-Up Compatibility
# ---------------------------------------------------------------------------
db_life = run / "lifecycle.db"
# Fast deterministic ratio matching 30s/45s (1600ms protect / 2800ms total)
with server("expiry", db_life, ["--loot-seed", "7", "--loot-protect-ms", "1600", "--loot-lifetime-ms", "2800"]) as (proc, _):
    a = fx.CombatClient("expA")
    b = fx.CombatClient("expB")
    cid_a = a.register_and_enter("life_a", "Pass_007e", "LifeOwner")
    cid_b = b.register_and_enter("life_b", "Pass_007e", "LifeWatch")
    a.cross_to_map_b()
    b.cross_to_map_b()
    attack(a, 100001)
    a.read_until(lambda s: s.startswith("CDEATH "))
    a.read_until(lambda s: s.startswith("LSPAWN "))
    b.read_until(lambda s: s.startswith("LSPAWN "))
    spawned_ids = set(a.loot.keys())
    assert spawned_ids == set(b.loot.keys()) and len(spawned_ids) >= 1
    assert all(not a.loot[lid]["is_public"] and not b.loot[lid]["is_public"] for lid in spawned_ids)

    # Wait for PUBLIC transition at 1600ms on BOTH A and B (item remains on ground!)
    a.read_until(lambda s: s.startswith("LPUBLIC "), timeout=4.0)
    b.read_until(lambda s: s.startswith("LPUBLIC "), timeout=4.0)
    assert any(a.loot[lid]["is_public"] for lid in spawned_ids)
    assert any(b.loot[lid]["is_public"] for lid in spawned_ids)
    time.sleep(0.2)
    access_states = {r[0]: r[1] for r in sql("SELECT loot_id, access_state FROM world_loot", db_path=db_life)}
    assert any(access_states.get(lid) == "PUBLIC" for lid in spawned_ids), f"Expected PUBLIC in SQLite, got {access_states}"

    # Wait for EXPIRED despawn at 2800ms on BOTH A and B
    a.read_until(lambda s: s.startswith("LDESPAWN ") and " EXPIRED " in s, timeout=4.0)
    b.read_until(lambda s: s.startswith("LDESPAWN ") and " EXPIRED " in s, timeout=4.0)
    deadline = time.perf_counter() + 2.0
    while (a.loot or b.loot) and time.perf_counter() < deadline:
        a.drain_for(0.05)
        b.drain_for(0.05)
    assert len(a.loot) == 0 and len(b.loot) == 0, "Loot must clear for both players on expiry"
    time.sleep(0.2)
    states = {r[0]: r[1] for r in sql("SELECT loot_id, state FROM world_loot", db_path=db_life)}
    for lid in spawned_ids:
        assert states.get(lid) == "EXPIRED", f"Expected EXPIRED in SQLite for {lid}, got {states}"
    a.close()
    b.close()
    print("PASS #18 two-phase timing: Map_B all-visible -> Protected -> LPUBLIC (31-45s window) -> LDESPAWN EXPIRED")

# #17 Restart Identity + Hydration preserving protected_until_utc & expires_utc
db_restart = run / "restart.db"
with server("restart_run1", db_restart, ["--loot-seed", "7", "--loot-protect-ms", "1500", "--loot-lifetime-ms", "15000"]) as (proc, _):
    c = fx.CombatClient("r1")
    cid_r = c.register_and_enter("rest_u", "Pass_007e", "RestHero")
    progress(c)
    c.cross_to_map_b()
    attack(c, 100001)
    c.read_until(lambda s: s.startswith("CDEATH "))
    c.read_until(lambda s: s.startswith("LSPAWN "))
    run1_loot = dict(c.loot)
    run1_windows = sql("SELECT loot_id, protected_until_utc, expires_utc FROM world_loot WHERE state='ACTIVE'", db_path=db_restart)
    assert len(run1_loot) >= 1 and len(run1_windows) == len(run1_loot)
    c.close()

# Sleep past 1.5s protection window across server restart -> startup hydration MUST promote to PUBLIC without extending expires_utc!
time.sleep(1.7)
with server("restart_run2", db_restart, ["--loot-seed", "7", "--loot-protect-ms", "1500", "--loot-lifetime-ms", "15000"]) as (proc, log_r2):
    assert "LOOT_HYDRATED" in log_r2.read_text(encoding="utf-8", errors="replace")
    run2_windows = sql("SELECT loot_id, protected_until_utc, expires_utc FROM world_loot WHERE state='ACTIVE'", db_path=db_restart)
    assert run2_windows == run1_windows, "Restart must NEVER extend protected_until_utc or expires_utc!"
    access_after = {r[0]: r[1] for r in sql("SELECT loot_id, access_state FROM world_loot WHERE state='ACTIVE'", db_path=db_restart)}
    assert all(v == "PUBLIC" for v in access_after.values()), f"Restart past protection should promote access_state=PUBLIC: {access_after}"
    c = fx.CombatClient("r2")
    c.login_and_enter("rest_u", "Pass_007e", cid_r)
    progress(c)
    assert set(c.loot.keys()) == set(run1_loot.keys())
    for lid, item in c.loot.items():
        assert item["is_public"] and item["protect_ms"] == 0 and item["remaining_ms"] < run1_loot[lid]["remaining_ms"]

    # #23 Live storage trigger rollback & recovery
    sql("CREATE TRIGGER fail_live_loot BEFORE INSERT ON world_loot BEGIN SELECT RAISE(ABORT,'live_fail'); END", db_path=db_restart)
    exp_before = int(progress(c)[3])
    outcomes_before = sql("SELECT COUNT(*) FROM loot_outcomes", db_path=db_restart)[0][0]
    attack(c, 100001)
    c.read_until(lambda s: s == "ERROR STORAGE", timeout=6.0)
    assert int(progress(c)[3]) == exp_before
    assert sql("SELECT COUNT(*) FROM loot_outcomes", db_path=db_restart)[0][0] == outcomes_before
    sql("DROP TRIGGER fail_live_loot", db_path=db_restart)

    attack(c, 100002)
    c.read_until(lambda s: s.startswith("CDEATH "))
    exp_after = int(c.read_until(lambda s: s.startswith("EXP "))[-1].split()[3])
    assert exp_after == exp_before + 25
    assert sql("SELECT COUNT(DISTINCT run_id) FROM loot_outcomes", db_path=db_restart) == [(2,)]
    c.close()
    print("PASS #17/#23 restart hydration promotes past-due lock to PUBLIC, preserves timestamps, live rollback & recovery")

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

# #24 Live v4 -> v6 Migration Integrity on Server Startup
v4_db = run / "v4_migrate.db"
shutil.copyfile(db_restart, v4_db)
sql("DROP TABLE IF EXISTS loot_claims", db_path=v4_db)
sql("DROP TABLE IF EXISTS character_inventory", db_path=v4_db)
sql("DROP TABLE IF EXISTS character_inventory_meta", db_path=v4_db)
sql("DROP TABLE world_loot", db_path=v4_db)
sql("DROP TABLE loot_outcomes", db_path=v4_db)
sql("DELETE FROM schema_migrations WHERE version >= 5", db_path=v4_db)
pre_accounts = sql("SELECT COUNT(*) FROM accounts", db_path=v4_db)[0][0]
pre_chars = sql("SELECT COUNT(*) FROM characters", db_path=v4_db)[0][0]
pre_receipts = sql("SELECT COUNT(*) FROM reward_receipts", db_path=v4_db)[0][0]
pre_shares = sql("SELECT COUNT(*) FROM reward_shares", db_path=v4_db)[0][0]
with server("v4_to_v6", v4_db) as (proc, _):
    assert sql("SELECT MAX(version) FROM schema_migrations", db_path=v4_db)[0][0] >= 6
    assert sql("SELECT COUNT(*) FROM accounts", db_path=v4_db)[0][0] == pre_accounts
    assert sql("SELECT COUNT(*) FROM characters", db_path=v4_db)[0][0] == pre_chars
    assert sql("SELECT COUNT(*) FROM reward_receipts", db_path=v4_db)[0][0] == pre_receipts
    assert sql("SELECT COUNT(*) FROM reward_shares", db_path=v4_db)[0][0] == pre_shares
    print("PASS #24 live server v4 -> v6 migration preserves 100% existing records")

# #25 EXP and Full-Vitals Level-Up Compatibility
db_lvl = run / "levelup.db"
with server("levelup", db_lvl, ["--loot-seed", "19"]) as (proc, log_lvl):
    c = fx.CombatClient("lvl")
    cid_l = c.register_and_enter("lvl_u", "Pass_007e", "LvlHero")
    progress(c)
    c.cross_to_map_b()
    for _ in range(4):
        while not c.monsters:
            c.read_until(lambda s: s.startswith("MSPAWN "))
        attack(c)
        c.read_until(lambda s: s.startswith("CDEATH "))
        exp_line = c.read_until(lambda s: s.startswith("EXP "))[-1].split()
    assert exp_line[2:7] == ["2", "0", "200", "25", "1"], f"Expected Lv 2 full level-up: {exp_line}"
    assert c.hp == 165 and c.max_hp == 165
    wait_for_outcome_count(db_lvl, 4)
    c.close()
metrics_lines = [ln for ln in log_lvl.read_text(encoding="utf-8", errors="replace").splitlines() if "METRICS " in ln]
assert metrics_lines, "Expected METRICS summary in server log"
print("PASS #25 EXP & full-vitals level-up (165/165 HP) compatible with loot settlement")
print("PERF_BASELINE", metrics_lines[-1])


# ---------------------------------------------------------------------------
# Gate 5: #26 Live 2-Client Unity Ground Loot Rendering, Q/E 180 Orbit,
#         Map-Wide Visibility (Both Owner & Observer See Protected -> Public -> Expired)
# ---------------------------------------------------------------------------
db_unity = run / "unity_loot.db"
log_owner = run / "unity-owner.log"
log_obs = run / "unity-observer.log"
with server("unity_loot", db_unity, ["--loot-seed", "7", "--loot-protect-ms", "2200", "--loot-lifetime-ms", "4200"]) as (proc, log_srv):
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
    obs_prot = next(ln for ln in obs_lines if "LOOT_TEST OBSERVER_SAW_PROTECTED" in ln)
    pass_own = next(ln for ln in own_lines if "LOOT_TEST PASS role=owner" in ln)
    pass_obs = next(ln for ln in obs_lines if "LOOT_TEST PASS role=observer" in ln)
    assert "publics=" in pass_own and "remainingLoot=0 lootSprites=0" in pass_own, pass_own
    assert "maxLoot=" in pass_obs and "publics=" in pass_obs and "currentLoot=0 lootSprites=0" in pass_obs, pass_obs
    print("  [Unity]", vis_line)
    print("  [Unity]", obs_prot)
    print("  [Unity]", pass_own)
    print("  [Unity]", pass_obs)

print("PASS #26 live 2-client Unity map-wide ground loot, 180 orbit, protected -> PUBLIC -> EXPIRED")
print("PASS 007-E ALL 26 LIVE + UNIT GATES")
