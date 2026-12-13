"""Phase 007-A automated QA: Character Stats, Migration v1->v2, Validation, Isolation & Unity Sync."""
import contextlib
import os
import shutil
import socket
import sqlite3
import stat
import subprocess
import time
from pathlib import Path

root = Path(__file__).resolve().parents[1] / "Builds"
addr = ("127.0.0.1", 47777)
server_exe = root / "Server/EternalServer.exe"
client_exe = root / "Client/Eternal.exe"
test_dir = root / "phase007a-test"


def clean_dir(path: Path):
    if path.exists():
        for item in path.rglob("*"):
            if item.is_file():
                try:
                    os.chmod(item, stat.S_IWRITE | stat.S_IREAD)
                except OSError:
                    pass
        shutil.rmtree(path)
    path.mkdir(parents=True, exist_ok=True)


def start_server(db_path: Path, log_path: Path, extra_args=None):
    with socket.socket() as probe:
        probe.bind(addr)
    args = [str(server_exe), "--db", str(db_path)]
    if extra_args:
        args.extend(extra_args)
    out = log_path.open("w", encoding="utf-8")
    proc = subprocess.Popen(
        args,
        stdin=subprocess.PIPE,
        stdout=out,
        stderr=subprocess.STDOUT,
        creationflags=subprocess.CREATE_NO_WINDOW,
    )
    for _ in range(100):
        if log_path.exists() and "LISTEN" in log_path.read_text(encoding="utf-8", errors="replace"):
            return proc, out
        assert proc.poll() is None, f"Server exited early: {log_path.read_text(encoding='utf-8', errors='replace')}"
        time.sleep(0.1)
    raise RuntimeError("Server failed to listen in time")


def stop_server(proc, out):
    if proc.poll() is None:
        proc.stdin.write(b"stop\n")
        proc.stdin.flush()
        proc.wait(timeout=10)
    out.close()
    assert proc.returncode == 0


class Client:
    def __init__(self, name: str):
        self.name = name
        self.sock = socket.create_connection(addr, timeout=5)
        self.sock.setsockopt(socket.IPPROTO_TCP, socket.TCP_NODELAY, 1)
        self.sock.settimeout(5)
        self.buf = bytearray()
        self.send("HELLO 1")
        assert self.readline().startswith("WELCOME ")

    def send(self, line: str):
        self.sock.sendall((line + "\n").encode("ascii"))

    def readline(self, timeout: float = 4.0) -> str:
        deadline = time.perf_counter() + timeout
        while True:
            idx = self.buf.find(b"\n")
            if idx >= 0:
                line = self.buf[:idx].decode("ascii")
                del self.buf[:idx + 1]
                return line
            rem = deadline - time.perf_counter()
            if rem <= 0:
                raise TimeoutError(f"{self.name}: timeout")
            self.sock.settimeout(rem)
            chunk = self.sock.recv(4096)
            if not chunk:
                raise EOFError(f"{self.name}: EOF")
            self.buf.extend(chunk)

    def read_until(self, pred, timeout: float = 5.0):
        deadline = time.perf_counter() + timeout
        lines = []
        while True:
            rem = deadline - time.perf_counter()
            if rem <= 0:
                raise TimeoutError(f"{self.name}: unmet; recent={lines[-8:]}")
            line = self.readline(rem)
            lines.append(line)
            if pred(line):
                return lines

    def close(self):
        try:
            self.send("BYE")
            self.read_until(lambda s: s == "BYE", timeout=3.0)
        except Exception:
            pass
        self.sock.close()


def parse_stats(line: str) -> dict:
    p = line.split()
    assert len(p) == 16 and p[0] == "STATS", line
    return {
        "char_id": p[1],
        "class_id": p[2],
        "level": int(p[3]),
        "hp": int(p[4]),
        "max_hp": int(p[5]),
        "sp": int(p[6]),
        "max_sp": int(p[7]),
        "str": int(p[8]),
        "agi": int(p[9]),
        "vit": int(p[10]),
        "int": int(p[11]),
        "dex": int(p[12]),
        "luk": int(p[13]),
        "atk": int(p[14]),
        "def": int(p[15]),
    }


clean_dir(test_dir)

# 1. Existing Character Migration (Phase 006 v1 DB fixture -> v2 migration without losing any data).
v1_db = test_dir / "legacy-v1-fixture.db"
acc_legacy = "11111111111111111111111111111111"
char_legacy_a = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"
char_legacy_b = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb"
with contextlib.closing(sqlite3.connect(v1_db)) as conn:
    conn.executescript(
        """
        CREATE TABLE schema_migrations (version INTEGER PRIMARY KEY, description TEXT NOT NULL, applied_utc TEXT NOT NULL);
        INSERT INTO schema_migrations VALUES (1, 'Initial accounts and characters schema', '2026-12-13T08:00:00Z');
        CREATE TABLE accounts (
            account_id TEXT PRIMARY KEY,
            username TEXT NOT NULL UNIQUE COLLATE NOCASE,
            password_hash TEXT NOT NULL,
            created_utc TEXT NOT NULL,
            last_login_utc TEXT NULL
        );
        CREATE TABLE characters (
            character_id TEXT PRIMARY KEY,
            account_id TEXT NOT NULL,
            name TEXT NOT NULL UNIQUE COLLATE NOCASE,
            created_utc TEXT NOT NULL,
            last_login_utc TEXT NULL,
            map_id TEXT NOT NULL,
            pos_x REAL NOT NULL,
            pos_z REAL NOT NULL,
            FOREIGN KEY (account_id) REFERENCES accounts(account_id) ON DELETE CASCADE
        );
        """
    )
    conn.execute(
        "INSERT INTO accounts VALUES (?, 'legacy_owner', 'pbkdf2-sha256$310000$AAAA$BBBB', '2026-12-13T08:00:00Z', NULL)",
        (acc_legacy,),
    )
    conn.execute(
        "INSERT INTO characters VALUES (?, ?, 'LegacyHeroA', '2026-12-13T08:01:00Z', NULL, 'Map_B', 1.25, -0.5)",
        (char_legacy_a, acc_legacy),
    )
    conn.execute(
        "INSERT INTO characters VALUES (?, ?, 'LegacyHeroB', '2026-12-13T08:02:00Z', NULL, 'Map_A', -1.0, 2.0)",
        (char_legacy_b, acc_legacy),
    )
    conn.commit()

log_mig = test_dir / "server-migration.log"
proc_m, out_m = start_server(v1_db, log_mig)
stop_server(proc_m, out_m)

# Verify v1->v2 migration preserved existing accounts/characters and backfilled villager defaults.
with contextlib.closing(sqlite3.connect(v1_db)) as conn:
    assert conn.execute("SELECT MAX(version) FROM schema_migrations").fetchone()[0] == 6
    assert conn.execute("SELECT COUNT(*) FROM schema_migrations WHERE version=2").fetchone()[0] == 1
    assert conn.execute("SELECT COUNT(*) FROM accounts").fetchone()[0] == 1
    chars = conn.execute("SELECT character_id, name, map_id, pos_x, pos_z FROM characters ORDER BY name").fetchall()
    assert len(chars) == 2 and chars[0][1] == "LegacyHeroA" and chars[0][2] == "Map_B" and abs(chars[0][3] - 1.25) < 0.001
    stats_rows = conn.execute(
        "SELECT character_id, class_id, level, stat_str, stat_agi, stat_vit, stat_int, stat_dex, stat_luk, current_hp, current_sp "
        "FROM character_stats ORDER BY character_id"
    ).fetchall()
    assert len(stats_rows) == 2
    for row in stats_rows:
        assert row[1:] == ("villager", 1, 5, 5, 5, 5, 5, 5, 150, 60), row

# Verify idempotent second startup on already-migrated v2 DB.
log_mig2 = test_dir / "server-migration2.log"
proc_m2, out_m2 = start_server(v1_db, log_mig2)
stop_server(proc_m2, out_m2)
print("PASS 1: existing Phase 006 v1 DB migrated cleanly to v2 with 0 data loss and idempotent restart")

# 2..10. Full Phase 007-A runtime stats, validation, boundary, isolation, and restart persistence tests.
db = test_dir / "phase007a.db"
log1 = test_dir / "server-1.log"
proc, out = start_server(db, log1)
try:
    u1 = Client("U1")
    u1.send("REGISTER stats_u1 PassStats_01")
    assert u1.readline().startswith("AUTH_OK ")

    # 2. New Character Default Stats
    u1.send("CHAR_CREATE CharAlpha")
    c_alpha = u1.readline()
    assert c_alpha.startswith("CHAR_CREATED ")
    char_alpha_id = c_alpha.split()[1]

    u1.send("CHAR_CREATE CharBeta")
    c_beta = u1.readline()
    assert c_beta.startswith("CHAR_CREATED ")
    char_beta_id = c_beta.split()[1]

    u2 = Client("U2")
    u2.send("REGISTER stats_u2 PassStats_02")
    assert u2.readline().startswith("AUTH_OK ")
    u2.send("CHAR_CREATE OtherHero")
    c_other = u2.readline()
    assert c_other.startswith("CHAR_CREATED ")
    char_other_id = c_other.split()[1]

    # 4a. Unauthorized Stat Modification Rejection in Lobby
    for bad in ("SET_STAT str 999", "SET_HP 9999", "SET_LEVEL 99", "STATS fake"):
        u1.send(bad)
        assert u1.readline() == "ERROR UNAUTHORIZED", bad

    # 6. Stat Synchronization on ENTER_WORLD and GET_STATS
    u1.send(f"ENTER_WORLD {char_alpha_id}")
    ev1 = u1.read_until(lambda s: s.startswith("SNAP_END "))
    stats_lines = [s for s in ev1 if s.startswith("STATS ")]
    assert len(stats_lines) == 1, ev1
    st_alpha = parse_stats(stats_lines[0])
    assert st_alpha == {
        "char_id": char_alpha_id, "class_id": "villager", "level": 1,
        "hp": 150, "max_hp": 150, "sp": 60, "max_sp": 60,
        "str": 5, "agi": 5, "vit": 5, "int": 5, "dex": 5, "luk": 5,
        "atk": 17, "def": 9,
    }, st_alpha

    # 4b. Unauthorized Stat Modification Rejection while InWorld
    for bad in ("SET_STAT str 999", "SET_HP 5000", "SET_SP 5000", "SET_LEVEL 50", "ADD_STAT vit 100", "STAT_MOD atk 500"):
        u1.send(bad)
        assert u1.readline() == "ERROR UNAUTHORIZED", bad
    u1.send("GET_STATS")
    assert parse_stats(u1.readline()) == st_alpha
    print("PASS 2, 4 & 6: default villager stats, STATS/GET_STATS sync, and unauthorized stat modification rejection verified")

    # 10. Multiple Account Isolation (U2 enters same Map_A -> U2 gets ONLY OtherHero stats; U1 does NOT get U2's STATS)
    u2.send(f"ENTER_WORLD {char_other_id}")
    ev2 = u2.read_until(lambda s: s.startswith("SNAP_END "))
    st_other = parse_stats([s for s in ev2 if s.startswith("STATS ")][0])
    assert st_other["char_id"] == char_other_id
    # U1 receives SPAWN for OtherHero, NOT STATS for OtherHero!
    u1_peer = u1.read_until(lambda s: s.startswith("SPAWN ") and " OtherHero " in s)
    assert not any(s.startswith("STATS ") for s in u1_peer), u1_peer

    u1.send("LEAVE_WORLD")
    u1.read_until(lambda s: s == "WORLD_LEFT")
    u2.send("LEAVE_WORLD")
    u2.read_until(lambda s: s == "WORLD_LEFT")
    # Cross-account unauthorized check remains intact
    u2.send(f"ENTER_WORLD {char_alpha_id}")
    assert u2.readline() == "CHAR_ERR UNAUTHORIZED"
    print("PASS 10: multiple account stats isolation verified")

    # 3 & 5. Server-side Stat Validation & HP/SP Boundary Validation
    # 5a. Upper bound clamping (current_hp > max_hp, current_sp > max_sp)
    with contextlib.closing(sqlite3.connect(db)) as conn:
        conn.execute("UPDATE character_stats SET current_hp = 99999, current_sp = 99999 WHERE character_id = ?", (char_alpha_id,))
        conn.commit()
    u1.send(f"ENTER_WORLD {char_alpha_id}")
    ev_hi = u1.read_until(lambda s: s.startswith("SNAP_END "))
    st_hi = parse_stats([s for s in ev_hi if s.startswith("STATS ")][0])
    assert st_hi["hp"] == st_hi["max_hp"] == 150 and st_hi["sp"] == st_hi["max_sp"] == 60, st_hi
    u1.send("LEAVE_WORLD")
    u1.read_until(lambda s: s == "WORLD_LEFT")

    # 5b. Lower bound clamping (current_hp < 0, current_sp < 0)
    with contextlib.closing(sqlite3.connect(db)) as conn:
        conn.execute("UPDATE character_stats SET current_hp = -42, current_sp = -10 WHERE character_id = ?", (char_alpha_id,))
        conn.commit()
    u1.send(f"ENTER_WORLD {char_alpha_id}")
    ev_lo = u1.read_until(lambda s: s.startswith("SNAP_END "))
    st_lo = parse_stats([s for s in ev_lo if s.startswith("STATS ")][0])
    assert st_lo["hp"] == 0 and st_lo["sp"] == 0, st_lo
    u1.send("LEAVE_WORLD")
    u1.read_until(lambda s: s == "WORLD_LEFT")

    # 3. Corrupted class/level/base-stat clamping (both below MinLevel and above MaxLevel)
    with contextlib.closing(sqlite3.connect(db)) as conn:
        conn.execute(
            "UPDATE character_stats SET class_id = 'invalid_cls', level = 0, exp = -50, stat_str = 0, stat_vit = 5000, current_hp = 50000 WHERE character_id = ?",
            (char_other_id,),
        )
        conn.commit()
    u2.send(f"ENTER_WORLD {char_other_id}")
    ev_san = u2.read_until(lambda s: s.startswith("SNAP_END "))
    st_san = parse_stats([s for s in ev_san if s.startswith("STATS ")][0])
    assert st_san["class_id"] == "villager" and st_san["level"] == 1 and st_san["str"] == 1 and st_san["vit"] == 999
    assert st_san["max_hp"] == 100 + 999 * 10 and st_san["hp"] == st_san["max_hp"], st_san
    u2.send("LEAVE_WORLD")
    u2.read_until(lambda s: s == "WORLD_LEFT")

    # 3b. Level upper-boundary clamping (level > StatCalculator.MaxLevel=99 -> clamped to 99)
    with contextlib.closing(sqlite3.connect(db)) as conn:
        conn.execute(
            "UPDATE character_stats SET level = 500, stat_str = 5, stat_vit = 5, current_hp = 99999, current_sp = 99999 WHERE character_id = ?",
            (char_other_id,),
        )
        conn.commit()
    u2.send(f"ENTER_WORLD {char_other_id}")
    ev_maxlv = u2.read_until(lambda s: s.startswith("SNAP_END "))
    st_maxlv = parse_stats([s for s in ev_maxlv if s.startswith("STATS ")][0])
    expected_max_hp = 100 + (99 - 1) * 15 + 5 * 10
    expected_max_sp = 30 + (99 - 1) * 5 + 5 * 6
    assert st_maxlv["level"] == 99 and st_maxlv["max_hp"] == expected_max_hp and st_maxlv["hp"] == expected_max_hp
    assert st_maxlv["max_sp"] == expected_max_sp and st_maxlv["sp"] == expected_max_sp, st_maxlv
    u2.send("LEAVE_WORLD")
    u2.read_until(lambda s: s == "WORLD_LEFT")
    print("PASS 3 & 5: server-side stat validation (including level > MaxLevel=99) and HP/SP min/max boundary clamping verified")

    # 7 & 9. Save/Load + Multiple Character Isolation within same account
    # Give CharAlpha distinct valid custom persisted stats (Lv 3, STR 12, VIT 10, HP 180/230, SP 45/70) while CharBeta stays default!
    with contextlib.closing(sqlite3.connect(db)) as conn:
        conn.execute(
            "UPDATE character_stats SET level = 3, stat_str = 12, stat_vit = 10, current_hp = 180, current_sp = 45 WHERE character_id = ?",
            (char_alpha_id,),
        )
        conn.commit()

    u1.send(f"ENTER_WORLD {char_alpha_id}")
    st_a = parse_stats([s for s in u1.read_until(lambda s: s.startswith("SNAP_END ")) if s.startswith("STATS ")][0])
    assert st_a["level"] == 3 and st_a["hp"] == 180 and st_a["max_hp"] == 230 and st_a["sp"] == 45 and st_a["max_sp"] == 70 and st_a["atk"] == 31 and st_a["def"] == 14, st_a
    u1.send("LEAVE_WORLD")
    u1.read_until(lambda s: s == "WORLD_LEFT")

    u1.send(f"ENTER_WORLD {char_beta_id}")
    st_b = parse_stats([s for s in u1.read_until(lambda s: s.startswith("SNAP_END ")) if s.startswith("STATS ")][0])
    assert st_b["char_id"] == char_beta_id and st_b["level"] == 1 and st_b["hp"] == 150 and st_b["max_hp"] == 150 and st_b["str"] == 5, st_b
    u1.send("LEAVE_WORLD")
    u1.read_until(lambda s: s == "WORLD_LEFT")
    u1.close()
    u2.close()
    print("PASS 7 & 9: save/load and multiple-character isolation within same account verified")
finally:
    stop_server(proc, out)

assert "AUTHZ_DENY stat_modify" in log1.read_text(encoding="utf-8", errors="replace")
assert "SANITIZE_STATS" in log1.read_text(encoding="utf-8", errors="replace")

# 8 & 12. Restart Server Persistence + Live Compiled Unity Client Stats Sync!
log2 = test_dir / "server-2.log"
proc2, out2 = start_server(db, log2)
u_unity_log = test_dir / "unity-stats.log"
try:
    u1_re = Client("U1Restart")
    u1_re.send("LOGIN stats_u1 PassStats_01")
    assert u1_re.readline().startswith("AUTH_OK ")
    u1_re.send(f"ENTER_WORLD {char_alpha_id}")
    st_re = parse_stats([s for s in u1_re.read_until(lambda s: s.startswith("SNAP_END ")) if s.startswith("STATS ")][0])
    assert st_re["level"] == 3 and st_re["hp"] == 180 and st_re["max_hp"] == 230 and st_re["sp"] == 45 and st_re["max_sp"] == 70 and st_re["str"] == 12 and st_re["vit"] == 10, st_re
    u1_re.close()
    print("PASS 8: server restart persisted and restored exact CharacterStats")

    startup = subprocess.STARTUPINFO()
    startup.dwFlags |= subprocess.STARTF_USESHOWWINDOW
    startup.wShowWindow = 0
    up = subprocess.Popen(
        [
            str(client_exe),
            "--auth-test",
            "--auth-mode", "relogin_verify",
            "--auth-user", "stats_u1",
            "--auth-pass", "PassStats_01",
            "--auth-char", "CharAlpha",
            "-screen-fullscreen", "0", "-screen-width", "960", "-screen-height", "600",
            "-logFile", str(u_unity_log),
        ],
        startupinfo=startup,
    )
    assert up.wait(timeout=60) == 0, f"Unity stats verify exited {up.returncode}"
    utext = u_unity_log.read_text(encoding="utf-8", errors="replace")
    assert "Exception:" not in utext
    assert "STATS_SYNC " in utext and "class=villager lv=3 hp=180/230 sp=45/70 str=12 agi=5 vit=10 int=5 dex=5 luk=5 atk=31 def=14" in utext, utext[-1200:]
    assert "AUTH_PASS mode=relogin_verify user=stats_u1 char=CharAlpha" in utext and "lv=3 hp=180/230 sp=45/70 localSprites=1" in utext, utext[-1200:]
    print("PASS Unity live client STATS_SYNC & Debug Stats Panel verification")
finally:
    stop_server(proc2, out2)

assert "STOP active=0" in log2.read_text(encoding="utf-8", errors="replace")
print("PASS ALL PHASE 007-A AUTOMATED QA")
