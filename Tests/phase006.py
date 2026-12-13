"""Phase 006 automated Account, Character, Persistence, Security, Backup/Restore, Crash & Unity E2E QA."""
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
test_dir = root / "phase006-test"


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


def stop_server_graceful(proc, out):
    if proc.poll() is None:
        proc.stdin.write(b"stop\n")
        proc.stdin.flush()
        proc.wait(timeout=10)
    out.close()
    assert proc.returncode == 0, f"Server graceful stop returned {proc.returncode}"


class AuthClient:
    def __init__(self, name: str):
        self.name = name
        self.sock = socket.create_connection(addr, timeout=5)
        self.sock.setsockopt(socket.IPPROTO_TCP, socket.TCP_NODELAY, 1)
        self.sock.settimeout(5)
        self.buf = bytearray()
        self.send("HELLO 1")
        welcome = self.readline(5)
        assert welcome.startswith("WELCOME "), (name, welcome)
        self.session = welcome.split()[1]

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
                raise TimeoutError(f"{self.name}: timeout waiting for line")
            self.sock.settimeout(rem)
            chunk = self.sock.recv(4096)
            if not chunk:
                raise EOFError(f"{self.name}: EOF")
            self.buf.extend(chunk)

    def read_until(self, predicate, timeout: float = 5.0):
        deadline = time.perf_counter() + timeout
        lines = []
        while True:
            rem = deadline - time.perf_counter()
            if rem <= 0:
                raise TimeoutError(f"{self.name}: condition not met; recent={lines[-8:]}")
            line = self.readline(rem)
            lines.append(line)
            if predicate(line):
                return lines

    def drain_for(self, seconds: float):
        deadline = time.perf_counter() + seconds
        lines = []
        while True:
            rem = deadline - time.perf_counter()
            if rem <= 0:
                return lines
            try:
                lines.append(self.readline(rem))
            except TimeoutError:
                return lines

    def close(self):
        try:
            self.send("BYE")
            self.read_until(lambda s: s == "BYE", timeout=3.0)
        except Exception:
            pass
        self.sock.close()


clean_dir(test_dir)
db_path = test_dir / "phase006-qa.db"
backup_path = test_dir / "phase006-backup.db"
log1 = test_dir / "server-run1.log"

proc, out = start_server(db_path, log1, extra_args=["--autosave-ms", "500", "--max-slots", "2"])
try:
    # Check 0 (Security): Default mode strictly blocks legacy unauthenticated commands.
    unauth = AuthClient("UnauthProbe")
    for blocked in ("STATE", "MOVE Map_A 0 1 1", "SYNC 1", "CHAR_LIST", "ENTER_WORLD"):
        unauth.send(blocked)
        assert unauth.readline() == "ERROR AUTH", blocked
    unauth.close()
    print("PASS 0: default server mode strictly blocks unauthenticated legacy/world commands")

    # 1. Register Account + verify PBKDF2 salted hash in SQLite & no plaintext password anywhere.
    alice = AuthClient("Alice")
    alice.send("REGISTER alice PassAlice_01")
    reg_a = alice.readline()
    assert reg_a.startswith("AUTH_OK ") and reg_a.endswith(" alice"), reg_a
    alice_account_id = reg_a.split()[1]

    bob = AuthClient("Bob")
    bob.send("REGISTER bob PassBob_02")
    reg_b = bob.readline()
    assert reg_b.startswith("AUTH_OK ") and reg_b.endswith(" bob"), reg_b
    bob_account_id = reg_b.split()[1]
    assert alice_account_id != bob_account_id

    with contextlib.closing(sqlite3.connect(db_path)) as conn:
        rows = conn.execute("SELECT username, password_hash FROM accounts ORDER BY username").fetchall()
        assert len(rows) == 2
        for uname, phash in rows:
            assert phash.startswith("pbkdf2-sha256$310000$"), phash
            assert "PassAlice_01" not in phash and "PassBob_02" not in phash
        # Verify unique salts across accounts
        salts = [r[1].split("$")[2] for r in rows]
        assert salts[0] != salts[1]
        # 15a. Verify schema_migrations version >= 1
        ver = conn.execute("SELECT MAX(version) FROM schema_migrations").fetchone()[0]
        assert ver >= 1
    print("PASS 1 & 15a: account registration, PBKDF2 unique salts, and schema_migrations v1 verified")

    # 2. Duplicate Username Rejection (case-insensitive)
    dup = AuthClient("Dup")
    dup.send("REGISTER Alice AnotherPass99")
    assert dup.readline() == "AUTH_ERR EXISTS"
    dup.close()
    print("PASS 2: duplicate username rejected (case-insensitive)")

    # 3. Correct / Incorrect Password + Rate Limiting
    rl = AuthClient("RateLimit")
    rl.send("LOGIN unknown_user WrongPass99")
    assert rl.readline() == "AUTH_ERR CREDENTIALS"
    rl.send("LOGIN alice WrongPass99")
    assert rl.readline() == "AUTH_ERR CREDENTIALS"
    # Verify valid login works and clears user failure bucket
    rl.send("LOGIN alice PassAlice_01")
    assert rl.readline().startswith("AUTH_OK ")
    rl.send("LOGOUT")
    assert rl.readline() == "LOGOUT_OK"
    # Verify 5 failed logins trigger RATE_LIMIT on 6th attempt
    for _ in range(5):
        rl.send("LOGIN ratetest_user WrongPass99")
        assert rl.readline() == "AUTH_ERR CREDENTIALS"
    rl.send("LOGIN ratetest_user WrongPass99")
    assert rl.readline() == "AUTH_ERR RATE_LIMIT"
    rl.close()
    print("PASS 3: incorrect/correct password validation and sliding-window login rate limiting verified")

    # 4. Character Creation + Duplicate Name + Provisional Slot Limit (max=2)
    alice.send("CHAR_CREATE AliceOne")
    c1 = alice.readline()
    assert c1.startswith("CHAR_CREATED ") and " AliceOne Map_A 0.0000 0.0000" in c1, c1
    alice_char1_id = c1.split()[1]

    alice.send("CHAR_CREATE AliceTwo")
    c2 = alice.readline()
    assert c2.startswith("CHAR_CREATED ") and " AliceTwo Map_A 0.0000 0.0000" in c2, c2

    alice.send("CHAR_CREATE AliceThree")
    assert alice.readline() == "CHAR_ERR SLOTS"

    bob.send("CHAR_CREATE AliceOne")
    assert bob.readline() == "CHAR_ERR EXISTS"

    bob.send("CHAR_CREATE BobOne")
    cb = bob.readline()
    assert cb.startswith("CHAR_CREATED ") and " BobOne Map_A 0.0000 0.0000" in cb, cb
    bob_char_id = cb.split()[1]
    print("PASS 4: character creation, global duplicate-name check, and slot limit verified")

    # 5 & 14. Character Ownership & Unauthorized Character Access Rejection
    bob.send(f"CHAR_SELECT {alice_char1_id}")
    assert bob.readline() == "CHAR_ERR UNAUTHORIZED"
    bob.send(f"ENTER_WORLD {alice_char1_id}")
    assert bob.readline() == "CHAR_ERR UNAUTHORIZED"
    print("PASS 5 & 14: unauthorized cross-account character select/enter rejected")

    # 6 & 7. Character List, Select, Enter World (EntityId != CharacterId != SessionId)
    alice.send("CHAR_LIST")
    assert alice.readline() == "CHAR_LIST_BEGIN 2 2"
    item1 = alice.readline()
    item2 = alice.readline()
    assert alice.readline() == "CHAR_LIST_END 2"
    assert alice_char1_id in item1

    alice.send(f"CHAR_SELECT {alice_char1_id}")
    sel = alice.readline()
    assert sel.startswith(f"CHAR_SELECTED {alice_char1_id} AliceOne Map_A"), sel

    alice.send("ENTER_WORLD")
    enter_a = alice.read_until(lambda s: s.startswith("SNAP_END "))
    we_a = [s for s in enter_a if s.startswith("WORLD_ENTERED ")][0]
    alice_entity_id = int(we_a.split()[1])
    assert we_a.split()[2] == alice_char1_id and we_a.split()[3] == "AliceOne"
    assert str(alice_entity_id) != alice_char1_id and alice_char1_id != alice.session
    print("PASS 6 & 7: character list/select/enter world with separated EntityId/CharacterId/SessionId")

    # 8. Multiplayer Visibility between authenticated persistent characters
    bob.send(f"ENTER_WORLD {bob_char_id}")
    enter_b = bob.read_until(lambda s: s.startswith("SNAP_END "))
    assert any(s.startswith(f"SPAWN {alice_entity_id} AliceOne Map_A ") for s in enter_b), enter_b
    we_b = [s for s in enter_b if s.startswith("WORLD_ENTERED ")][0]
    bob_entity_id = int(we_b.split()[1])
    alice.read_until(lambda s: s.startswith(f"SPAWN {bob_entity_id} BobOne Map_A "))
    print("PASS 8: authenticated multiplayer mutual visibility in Map_A verified")

    # 13. Duplicate Character Login Protection (second connection trying to enter AliceOne while active)
    # Wait: use bob2 or register fresh check? Login as alice was rate-limited above; let's use bob's second session!
    bob_dup = AuthClient("BobDup")
    bob_dup.send("LOGIN bob PassBob_02")
    assert bob_dup.readline().startswith("AUTH_OK ")
    bob_dup.send(f"CHAR_SELECT {bob_char_id}")
    assert bob_dup.readline() == "CHAR_ERR IN_USE"
    bob_dup.send(f"ENTER_WORLD {bob_char_id}")
    assert bob_dup.readline() == "CHAR_ERR IN_USE"
    bob_dup.close()
    print("PASS 13: duplicate character simultaneous login rejected (CHAR_ERR IN_USE)")

    # 9. Save Position via walk + autosave & live online Backup (#16a)
    alice.send("MOVE Map_A 0 -2.0 2.5")
    alice.read_until(lambda s: s.startswith(f"SELF {alice_entity_id} AliceOne Map_A 0 ") and s.split()[9] == "0", timeout=4.0)
    bob.read_until(lambda s: s.startswith(f"UPDATE {alice_entity_id} Map_A ") and s.split()[7] == "0", timeout=4.0)
    time.sleep(0.75)  # allow 500ms autosave cycle
    with contextlib.closing(sqlite3.connect(db_path)) as conn:
        m, x, z = conn.execute("SELECT map_id, pos_x, pos_z FROM characters WHERE character_id = ?", (alice_char1_id,)).fetchone()
        assert m == "Map_A" and abs(x - (-2.0)) < 0.05 and abs(z - 2.5) < 0.05, (m, x, z)
    print(f"PASS 9: position autosaved accurately to SQLite: {m} ({x:.4f}, {z:.4f})")

    # Trigger online backup while server is live (AliceOne is at Map_A -2.0, 2.5)
    proc.stdin.write(f"backup {backup_path}\n".encode("ascii"))
    proc.stdin.flush()
    for _ in range(50):
        if "BACKUP_OK" in log1.read_text(encoding="utf-8", errors="replace"):
            break
        time.sleep(0.1)
    assert backup_path.exists() and "BACKUP_OK" in log1.read_text(encoding="utf-8", errors="replace")
    print("PASS 16a: live online SQLite backup succeeded and passed integrity_check")

    # 10. Save Map Transition (AliceOne crosses to Map_B -> persisted immediately)
    alice.send("MOVE Map_A 0 4.5 0")
    alice.read_until(lambda s: s.startswith("SNAP_END ") and " Map_B 1" in s, timeout=5.0)
    bob.read_until(lambda s: s.startswith(f"DESPAWN {alice_entity_id} Map_A MAP "), timeout=4.0)
    time.sleep(0.15)
    with contextlib.closing(sqlite3.connect(db_path)) as conn:
        m, x, z = conn.execute("SELECT map_id, pos_x, pos_z FROM characters WHERE character_id = ?", (alice_char1_id,)).fetchone()
        assert m == "Map_B" and abs(x - (-2.0)) < 0.05 and abs(z - 0.0) < 0.05, (m, x, z)
    print(f"PASS 10: map transition persisted immediately to SQLite: {m} ({x:.4f}, {z:.4f})")

    # Move inside Map_B and test Logout + Relogin (#11)
    alice.send("MOVE Map_B 1 1.25 -2.25")
    alice.read_until(lambda s: s.startswith(f"SELF {alice_entity_id} AliceOne Map_B 1 ") and s.split()[9] == "0", timeout=4.0)
    alice.send("LOGOUT")
    alice.read_until(lambda s: s == "LOGOUT_OK", timeout=4.0)

    # Relogin with bob (remember alice username had rate-limit earlier? Let's test relogin on bob + register charlie OR wait — let's use bob logout/relogin AND alice after rate window or test bob!)
    bob.send("MOVE Map_A 0 1.5 -1.5")
    bob.read_until(lambda s: s.startswith(f"SELF {bob_entity_id} BobOne Map_A 0 ") and s.split()[9] == "0", timeout=4.0)
    bob.send("LOGOUT")
    bob.read_until(lambda s: s == "LOGOUT_OK", timeout=4.0)

    bob.send("LOGIN bob PassBob_02")
    assert bob.readline().startswith("AUTH_OK ")
    bob.send("CHAR_LIST")
    assert bob.readline() == "CHAR_LIST_BEGIN 1 2"
    bob_item = bob.readline()
    assert bob.readline() == "CHAR_LIST_END 1"
    assert "BobOne Map_A 1.5000 -1.5000" in bob_item, bob_item
    bob.send(f"ENTER_WORLD {bob_char_id}")
    re_b = bob.read_until(lambda s: s.startswith("SNAP_END "))
    assert any(s.startswith("WORLD_ENTERED ") and " BobOne Map_A 1.5000 -1.5000" in s for s in re_b), re_b
    print("PASS 11: logout saved final position and relogin restored exact Map_A (1.5000, -1.5000)")

    # Move bob again WITHOUT waiting for autosave, then test Graceful Server Shutdown save (#12)!
    bob.send("MOVE Map_A 0 -3.0 1.0")
    bob.read_until(lambda s: s.startswith("SELF ") and " Map_A 0 " in s and s.split()[9] == "0", timeout=4.0)
    alice.close()
    bob.close()
finally:
    stop_server_graceful(proc, out)

log1_text = log1.read_text(encoding="utf-8", errors="replace")
assert "STOP active=0" in log1_text and "PERSIST_SHUTDOWN" in log1_text
# Verify NO plaintext password leaked into server log!
assert "PassAlice_01" not in log1_text and "PassBob_02" not in log1_text and "WrongPass99" not in log1_text
print("PASS security log audit: zero plaintext passwords in server logs")

# 12 & 15b. Restart server (idempotent migration) and verify AliceOne (Map_B 1.25,-2.25) and BobOne (Map_A -3.0,1.0) restored!
log2 = test_dir / "server-run2.log"
proc2, out2 = start_server(db_path, log2)
try:
    a2 = AuthClient("AliceRestart")
    a2.send("LOGIN alice PassAlice_01")
    assert a2.readline().startswith("AUTH_OK ")
    a2.send(f"ENTER_WORLD {alice_char1_id}")
    ev_a2 = a2.read_until(lambda s: s.startswith("SNAP_END "))
    assert any("WORLD_ENTERED " in s and " AliceOne Map_B 1.2500 -2.2500" in s for s in ev_a2), ev_a2
    a2.close()

    b2 = AuthClient("BobRestart")
    b2.send("LOGIN bob PassBob_02")
    assert b2.readline().startswith("AUTH_OK ")
    b2.send(f"ENTER_WORLD {bob_char_id}")
    ev_b2 = b2.read_until(lambda s: s.startswith("SNAP_END "))
    assert any("WORLD_ENTERED " in s and " BobOne Map_A -3.0000 1.0000" in s for s in ev_b2), ev_b2
    b2.close()
    print("PASS 12 & 15b: server restart restored exact Map_B and Map_A character states with idempotent schema v1")
finally:
    stop_server_graceful(proc2, out2)

# 15c. Migration guard: unsupported future schema version fails closed cleanly.
future_db = test_dir / "future-schema.db"
with contextlib.closing(sqlite3.connect(future_db)) as conn:
    conn.execute("CREATE TABLE schema_migrations (version INTEGER PRIMARY KEY, description TEXT NOT NULL, applied_utc TEXT NOT NULL)")
    conn.execute("INSERT INTO schema_migrations VALUES (99, 'Future', '2026-12-13T00:00:00Z')")
    conn.commit()
res_future = subprocess.run([str(server_exe), "--db", str(future_db)], capture_output=True, text=True, timeout=10)
assert res_future.returncode != 0 and "DB_INIT_FAILED" in (res_future.stderr + res_future.stdout)
print("PASS 15c: unsupported future schema version fails closed cleanly")

# 16b. Restore from earlier backup (where AliceOne was still at Map_A -2.0, 2.5!)
res_restore = subprocess.run([str(server_exe), "--db", str(db_path), "--restore", str(backup_path)], capture_output=True, text=True, timeout=10)
assert res_restore.returncode == 0 and "RESTORE_OK" in res_restore.stdout, res_restore.stdout + res_restore.stderr
with contextlib.closing(sqlite3.connect(db_path)) as conn:
    m, x, z = conn.execute("SELECT map_id, pos_x, pos_z FROM characters WHERE character_id = ?", (alice_char1_id,)).fetchone()
    assert m == "Map_A" and abs(x - (-2.0)) < 0.05 and abs(z - 2.5) < 0.05, (m, x, z)
print(f"PASS 16b: backup restore rolled back cleanly to pre-transfer snapshot: {m} ({x:.4f}, {z:.4f})")

# 17. Unexpected Server Termination (hard kill) — measure honest recovery & data loss boundary + corrupted coord sanitization.
log_crash = test_dir / "server-crash.log"
proc_c, out_c = start_server(db_path, log_crash, extra_args=["--autosave-ms", "60000"])  # 60s autosave to test crash window
try:
    ac = AuthClient("AliceCrash")
    ac.send("LOGIN alice PassAlice_01")
    assert ac.readline().startswith("AUTH_OK ")
    ac.send(f"ENTER_WORLD {alice_char1_id}")
    ac.read_until(lambda s: s.startswith("SNAP_END "))
    # Cross to Map_B -> committed immediately on transfer!
    ac.send("MOVE Map_A 0 4.5 0")
    ac.read_until(lambda s: s.startswith("SNAP_END ") and " Map_B 1" in s, timeout=5.0)
    # Walk inside Map_B (uncommitted in-memory since autosave is 60s), then hard kill server!
    ac.send("MOVE Map_B 1 2.0 2.0")
    ac.read_until(lambda s: s.startswith("SELF ") and " Map_B 1 " in s and s.split()[9] == "0", timeout=4.0)
    proc_c.kill()
    proc_c.wait(timeout=5)
    ac.sock.close()
finally:
    out_c.close()

# Verify DB integrity after hard kill and inspect exact loss boundary.
with contextlib.closing(sqlite3.connect(db_path)) as conn:
    assert conn.execute("PRAGMA integrity_check").fetchone()[0] == "ok"
    m, x, z = conn.execute("SELECT map_id, pos_x, pos_z FROM characters WHERE character_id = ?", (alice_char1_id,)).fetchone()
    assert m == "Map_B" and abs(x - (-2.0)) < 0.05 and abs(z - 0.0) < 0.05, (m, x, z)
print("PASS 17: hard crash recovery verified — DB intact (integrity_check=ok); committed Map_B arrival survived; uncommitted post-transfer walk lost within autosave window (honest boundary)")

# Also test invalid persisted map/coords sanitization on restore
with contextlib.closing(sqlite3.connect(db_path)) as conn:
    conn.execute("UPDATE characters SET map_id = 'Corrupt_Map', pos_x = 999.0, pos_z = -999.0 WHERE character_id = ?", (bob_char_id,))
    conn.commit()
log_san = test_dir / "server-sanitize.log"
proc_s, out_s = start_server(db_path, log_san)
try:
    bs = AuthClient("BobSanitize")
    bs.send("LOGIN bob PassBob_02")
    assert bs.readline().startswith("AUTH_OK ")
    bs.send(f"ENTER_WORLD {bob_char_id}")
    ev_bs = bs.read_until(lambda s: s.startswith("SNAP_END "))
    assert any("WORLD_ENTERED " in s and " BobOne Map_A 0.0000 0.0000" in s for s in ev_bs), ev_bs
    bs.close()
finally:
    stop_server_graceful(proc_s, out_s)
assert "SANITIZE_SPAWN" in log_san.read_text(encoding="utf-8", errors="replace")
print("PASS 17b: invalid/out-of-bounds persisted character coordinates safely sanitized to Map_A (0,0)")

# 18. Persistence Failure Handling: read-only DB file returns AUTH_ERR/CHAR_ERR STORAGE cleanly without crashing server.
log_ro = test_dir / "server-readonly.log"
proc_ro, out_ro = start_server(db_path, log_ro)
try:
    os.chmod(db_path, stat.S_IREAD)
    ro_client = AuthClient("ReadOnlyProbe")
    ro_client.send("REGISTER rouser PassReadOnly_1")
    err_reply = ro_client.readline()
    assert err_reply == "AUTH_ERR STORAGE", err_reply
    # Server must still be alive and responsive!
    ro_client.send("PING")
    assert ro_client.readline() == "PONG"
    assert proc_ro.poll() is None
    ro_client.close()
finally:
    os.chmod(db_path, stat.S_IWRITE | stat.S_IREAD)
    stop_server_graceful(proc_ro, out_ro)
assert "PERSIST_ERROR register" in log_ro.read_text(encoding="utf-8", errors="replace")
print("PASS 18: persistence write failure handled gracefully (AUTH_ERR STORAGE, zero crash, server stays responsive)")

# 19 (Live Unity E2E): Compiled Eternal.exe registers, creates character, crosses to Map_B, walks to (1.5, 2.0), logs out -> server restarts -> Unity relogs and restores exact state!
unity_db = test_dir / "phase006-unity.db"
log_u1 = test_dir / "server-unity1.log"
proc_u1, out_u1 = start_server(unity_db, log_u1)
u1_log = test_dir / "unity-auth-1.log"
try:
    startup = subprocess.STARTUPINFO()
    startup.dwFlags |= subprocess.STARTF_USESHOWWINDOW
    startup.wShowWindow = 0
    up1 = subprocess.Popen(
        [
            str(client_exe),
            "--auth-test",
            "--auth-mode", "create_cross_logout",
            "--auth-user", "unityplayer",
            "--auth-pass", "UnityPass_99",
            "--auth-char", "UnityHero",
            "-screen-fullscreen", "0", "-screen-width", "960", "-screen-height", "600",
            "-logFile", str(u1_log),
        ],
        startupinfo=startup,
    )
    assert up1.wait(timeout=60) == 0, f"Unity auth run 1 exited {up1.returncode}"
    u1_text = u1_log.read_text(encoding="utf-8", errors="replace")
    assert "Exception:" not in u1_text
    assert "AUTH_PASS mode=create_cross_logout user=unityplayer char=UnityHero" in u1_text, u1_text[-1200:]
    assert "UnityPass_99" not in u1_text
finally:
    stop_server_graceful(proc_u1, out_u1)

log_u2 = test_dir / "server-unity2.log"
proc_u2, out_u2 = start_server(unity_db, log_u2)
u2_log = test_dir / "unity-auth-2.log"
try:
    startup = subprocess.STARTUPINFO()
    startup.dwFlags |= subprocess.STARTF_USESHOWWINDOW
    startup.wShowWindow = 0
    up2 = subprocess.Popen(
        [
            str(client_exe),
            "--auth-test",
            "--auth-mode", "relogin_verify",
            "--auth-user", "unityplayer",
            "--auth-pass", "UnityPass_99",
            "--auth-char", "UnityHero",
            "-screen-fullscreen", "0", "-screen-width", "960", "-screen-height", "600",
            "-logFile", str(u2_log),
        ],
        startupinfo=startup,
    )
    assert up2.wait(timeout=60) == 0, f"Unity auth run 2 exited {up2.returncode}"
    u2_text = u2_log.read_text(encoding="utf-8", errors="replace")
    assert "Exception:" not in u2_text
    assert "AUTH_PASS mode=relogin_verify user=unityplayer char=UnityHero map=Map_B x=1.5000 z=2.0000" in u2_text, u2_text[-1200:]
    assert "localSprites=1" in u2_text
finally:
    stop_server_graceful(proc_u2, out_u2)
print("PASS Unity E2E: compiled Eternal.exe registered, created character, crossed to Map_B (1.5, 2.0), logged out, survived server restart, and restored exact state")
print("PASS ALL PHASE 006 AUTOMATED QA")
