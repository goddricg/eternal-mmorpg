"""Run with python -B Tests/phase007d.py after publishing the server and building Unity."""
import contextlib
import shutil
import sqlite3
import subprocess
import tempfile
import time
import combat_fixture as fx

fx.addr = ("127.0.0.1", 47778)
folder = fx.root / "phase007d-test"
folder.mkdir(exist_ok=True)
run = fx.root / tempfile.mkdtemp(dir=folder)
print("Evidence", run)
db = run / "world.db"
flags = ["--attack-interval-ms", "75", "--monster-attack-interval-ms", "350",
         "--monster-respawn-ms", "600", "--autosave-ms", "90", "--monster-seed", "42"]


@contextlib.contextmanager
def server(name, path=db):
    proc, out = fx.start_server(path, run / (name + ".log"), flags)
    try:
        yield proc
    finally:
        if proc.poll() is None:
            fx.stop_server(proc, out)
        else:
            out.close()


def sql(query, params=(), path=db):
    with contextlib.closing(sqlite3.connect(path)) as conn:
        rows = conn.execute(query, params).fetchall()
        conn.commit()
        return rows


def progress(c):
    c.send("GET_EXP")
    return c.read_until(lambda s: s.startswith("EXP "))[-1].split()


def attack(c, mid=None):
    mid = mid or min(c.monsters)
    c.send(f"ATTACK {mid} {c.monsters[mid]['gen']}")


def unity():
    path = run / "unity.db"
    log = run / "unity-player.log"
    with server("unity", path):
        subprocess.run([fx.client_exe, "--port", "47778", "--exp-test", "--auth-user", "exp_ui",
                        "--auth-pass", "Fixture_007", "--auth-char", "ExpUI", "-screen-fullscreen", "0",
                        "-screen-width", "1024", "-screen-height", "680", "-logFile", log],
                       timeout=65, check=True)
        lines = log.read_text(errors="replace").splitlines()
        assert not any("Exception:" in line for line in lines)
        assert sum("COMBAT_TEST ENGAGED" in line for line in lines) == 4
        for n in [25, 50, 75]:
            assert f"EXP_UI gain=25 exp={n}" in lines
        msg = next(line for line in lines if "EXP_UI PASS" in line)
        assert "+25 EXP" in msg and "Level up! Lv 2" in msg and "0 / 200" in msg and "hp=165/165 sp=65/65" in msg
        print(msg)
    assert sql("SELECT level,exp,class_id,stat_str,stat_agi,stat_vit,stat_int,stat_dex,stat_luk "
               "FROM character_stats", path=path) == [(2, 0, "villager", 5, 5, 5, 5, 5, 5)]
    assert sql("SELECT count(*) FROM reward_receipts", path=path) == [(4,)]


with server("duel") as proc:
    a, b = fx.CombatClient("one"), fx.CombatClient("two")
    a.send("ADD_EXP 500")
    assert a.readline() == "ERROR AUTH"
    ids = [a.register_and_enter("exp_one", "Fixture_001", "OneExp"),
           b.register_and_enter("exp_two", "Fixture_002", "TwoExp")]
    for c in [a, b]:
        assert progress(c)[2:] == ["1", "0", "100", "0", "0"]
        for verb in ["SET_EXP", "ADD_EXP", "EXP", "LEVEL_UP", "CLAIM_REWARD", "SET_LEVEL", "GRANT_REWARD"]:
            c.send(verb + " 1000")
            assert c.readline() == "ERROR UNAUTHORIZED"
        c.cross_to_map_b()
    proc.stdin.write(b"mdespawn 100002\n")
    proc.stdin.flush()
    a.read_until(lambda s: s.startswith("MDESPAWN 100002 "))
    assert not sql("SELECT 1 FROM reward_receipts")
    for c in [a, b]:
        attack(c, 100001)
    for c in [a, b]:
        c.read_until(lambda s: s.startswith("CDEATH "))
    winner = 0 if a.death_events[-1]["killer"] == a.entity_id else 1
    killer, other = (a,b) if winner == 0 else (b,a)
    hits = [e for e in a.damage_events if e["target"] == 100001]
    damage = [sum(e["dmg"] for e in hits if e["attacker"] == c.entity_id) for c in (a, b)]
    assert sum(damage) == 120 and min(damage) > 0
    gains = [d * 25 // 120 for d in damage]
    if sum(gains) < 25:
        first = 0 if hits[0]["attacker"] == a.entity_id else 1
        gains[max([first, 1 - first], key=lambda i: damage[i] * 25 % 120)] += 1
    for i, client in enumerate((a, b)):
        grant = client.read_until(lambda s: s.startswith("EXP "))[-1].split()
        assert grant[1:] == [ids[i], "1", str(gains[i]), "100", str(gains[i]), "0"]
        assert int(progress(client)[3]) == gains[i]
    initial = gains[winner]
    assert dict(sql("SELECT character_id,amount FROM reward_shares")) == dict(zip(ids, gains))
    assert sql("SELECT character_id,amount FROM reward_receipts") == [(ids[winner],25)]
    killer.send("LOGOUT")
    killer.read_until(lambda s: s == "LOGOUT_OK")
    killer.sock.close()
    other.close()
    print("PASS admin, unauthorized, concurrent kill, private gain, logout")

# Reconstruct a v2 fixture using only mock rows, leaving the original run intact.
legacy = run / "legacy.db"
shutil.copyfile(db, legacy)
sql("DROP TABLE world_loot", path=legacy)
sql("DROP TABLE loot_outcomes", path=legacy)
sql("DROP TABLE reward_shares", path=legacy)
sql("DROP TABLE reward_receipts", path=legacy)
sql("DELETE FROM schema_migrations WHERE version>=3", path=legacy)
with server("migrated", legacy):
    assert sql("SELECT max(version) FROM schema_migrations", path=legacy) == [(5,)]
    assert sql("SELECT exp FROM character_stats WHERE character_id=?", (ids[winner],), legacy) == [(initial,)]
    print("PASS v2 to v4 migration")
user, pwd = [("exp_one","Fixture_001"),("exp_two","Fixture_002")][winner]


def relog():
    c = fx.CombatClient("return")
    c.login_and_enter(user, pwd, ids[winner])
    return c


# Hold the SQLite writer until after the process exits. An in-memory outcome
# cannot be recovered here. Restart must never manufacture an extra reward.
with server("before-commit") as proc:
    c = relog()
    assert progress(c)[3] == str(initial)
    with contextlib.closing(sqlite3.connect(db)) as blocker:
        blocker.execute("BEGIN IMMEDIATE")
        attack(c)
        c.read_until(lambda s: s.startswith("CDEATH "))
        proc.kill()
        proc.wait()
        c.sock.close()
        blocker.rollback()
    assert sql("SELECT count(*) FROM reward_receipts") == [(1,)]
    print("PASS precommit crash leaves original balance and receipt count unchanged")

with server("restart") as proc:
    c = relog()
    assert progress(c)[3] == str(initial)
    with contextlib.closing(sqlite3.connect(db)) as blocker:
        blocker.execute("BEGIN IMMEDIATE")
        attack(c)
        c.read_until(lambda s: s.startswith("CDEATH "))
        c.close_abrupt()
        assert blocker.execute("SELECT count(*) FROM reward_receipts").fetchone() == (1,)
        blocker.rollback()
    for _ in range(100):
        if sql("SELECT count(*) FROM reward_receipts") == [(2,)]: break
        time.sleep(.02)
    assert sql("SELECT count(distinct run_id),count(distinct outcome_id) FROM reward_receipts") == [(2,1)]
    proc.kill()
    proc.wait()
with server("failure"):
    c = relog()
    assert progress(c)[3] == str(initial + 25)
    sql("CREATE TRIGGER fail_reward BEFORE UPDATE OF exp ON character_stats BEGIN SELECT RAISE(ABORT,'fixture'); END")
    attack(c)
    c.read_until(lambda s: s == "ERROR STORAGE")
    assert progress(c)[3] == str(initial + 25)
    assert sql("SELECT count(*) FROM reward_receipts") == [(2,)]
    sql("DROP TRIGGER fail_reward")
    attack(c)
    assert c.read_until(lambda s: s.startswith("EXP "))[-1].split()[3] == str(initial + 50)
    c.close()
    print("PASS restart identity, disconnect, abrupt stop, storage rollback and next kill")

sql("UPDATE character_stats SET current_hp=3 WHERE character_id=?", (ids[winner],))
with server("death"):
    c = relog()
    assert progress(c)[3] == str(initial + 50)
    attack(c)
    c.read_until(lambda s: s.startswith("CDEATH "))
    assert c.is_dead and progress(c)[3] == str(initial + 50)
    c.close()
    assert sql("SELECT count(*) FROM reward_receipts") == [(3,)]
    print("PASS no reward for player death")

burst = run / "burst.db"
with server("burst", burst):
    pair = [fx.CombatClient("alpha"), fx.CombatClient("beta")]
    for idx, client in enumerate(pair):
        client.register_and_enter(f"exp_b{idx}", "Fixture_004", ["AlphaExp", "BetaExp"][idx])
        progress(client)
    with contextlib.closing(sqlite3.connect(burst)) as blocker:
        blocker.execute("BEGIN IMMEDIATE")
        for client in pair:
            client.cross_to_map_b()
        for idx, client in enumerate(pair):
            attack(client, 100001 + idx)
        for _ in range(2):
            pair[0].read_until(lambda s: s.startswith("CDEATH "))
        blocker.rollback()
    for client in pair:
        assert client.read_until(lambda s: s.startswith("EXP "))[-1].split()[3] == "25"
        client.close()
    assert sql("SELECT count(distinct character_id) FROM reward_receipts", path=burst) == [(2,)]
    print("PASS two rewards while storage busy")

unity()
with server("ui-restart", run / "unity.db"):
    uid = sql("SELECT character_id FROM character_stats", path=run / "unity.db")[0][0]
    c = fx.CombatClient("ui-return")
    c.login_and_enter("exp_ui", "Fixture_007", uid)
    assert progress(c)[2:] == ["2", "0", "200", "0", "0"]
    c.close()
    print("PASS level and EXP after Unity restart")
v3 = run / "v3.db"
shutil.copyfile(run / "unity.db", v3)
sql("DROP TABLE world_loot", path=v3)
sql("DROP TABLE loot_outcomes", path=v3)
sql("DROP TABLE reward_shares", path=v3)
sql("DELETE FROM schema_migrations WHERE version>=4", path=v3)
with server("v3", v3):
    assert sql("SELECT count(*),sum(amount) FROM reward_shares", path=v3) == [(4, 100)]
    assert sql("SELECT level,exp,current_hp,current_sp FROM character_stats", path=v3) == [(2,0,165,65)]
    print("PASS v3 receipts and level migrated to v4")

offline = run / "offline.db"
with server("offline", offline):
    left, solo = fx.CombatClient("left"), fx.CombatClient("solo")
    cid = left.register_and_enter("exp_left", "Fixture_105", "LeftExp")
    solo.register_and_enter("exp_solo", "Fixture_106", "SoloExp")
    for client in [left, solo]:
        progress(client)
        client.cross_to_map_b()
    attack(left, 100001)
    left.read_until(lambda s: s.startswith("CDMG ") and s.split()[2] == str(left.entity_id))
    left.close_abrupt()
    solo.read_until(lambda s: s.startswith("DESPAWN ") and s.split()[1] == str(left.entity_id))
    attack(solo, 100001)
    grant = solo.read_until(lambda s: s.startswith("EXP "))[-1].split()
    back = fx.CombatClient("back")
    back.login_and_enter("exp_left", "Fixture_105", cid)
    share = int(progress(back)[3])
    assert 0 < share < 25 and share + int(grant[3]) == 25
    back.close()
    solo.close()
    print("PASS disconnected contributor relog", share, grant[3])
print("PASS 007-D")
