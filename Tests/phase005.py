"""Phase 005 automated multiplayer & world-state verification (protocol + live Unity clients)."""
import socket
import struct
import subprocess
import time
from pathlib import Path

root = Path(__file__).resolve().parents[1] / "Builds"
addr = ("127.0.0.1", 47777)
server_exe = root / "Server/EternalServer.exe"
client_exe = root / "Client/Eternal.exe"
log = root / "mp-server.log"


class SyncClient:
    def __init__(self, name: str, enable_sync: bool = True):
        self.name = name
        self.sock = socket.create_connection(addr, timeout=5)
        self.sock.setsockopt(socket.IPPROTO_TCP, socket.TCP_NODELAY, 1)
        self.sock.settimeout(5)
        self.buf = bytearray()
        self.session = ""
        self.entity_id = 0
        self.tag = ""
        self.map_id = ""
        self.gen = -1
        self.pos = (0.0, 0.0)
        self.remotes = {}
        self.history = []

        self.send("HELLO 1")
        welcome = self.readline(5)
        assert welcome.startswith("WELCOME "), (name, welcome)
        self.session = welcome.split()[1]
        if enable_sync:
            self.send("SYNC 1")
            self.read_until_snapshot(5)

    def send(self, line: str):
        self.sock.sendall((line + "\n").encode("ascii"))

    def readline(self, timeout: float = 4.0) -> str:
        deadline = time.perf_counter() + timeout
        while True:
            idx = self.buf.find(b"\n")
            if idx >= 0:
                line = self.buf[:idx].decode("ascii")
                del self.buf[:idx + 1]
                self.history.append(line)
                self._apply(line)
                return line
            rem = deadline - time.perf_counter()
            if rem <= 0:
                raise TimeoutError(f"{self.name}: timed out waiting for line")
            self.sock.settimeout(rem)
            chunk = self.sock.recv(4096)
            if not chunk:
                raise EOFError(f"{self.name}: connection closed")
            self.buf.extend(chunk)

    def _apply(self, line: str):
        parts = line.split()
        if not parts:
            return
        cmd = parts[0]
        if cmd == "SELF":
            self.entity_id = int(parts[1])
            self.tag = parts[2]
            self.map_id = parts[3]
            self.gen = int(parts[4])
            self.pos = (float(parts[5]), float(parts[6]))
        elif cmd == "MAP":
            self.entity_id = int(parts[1])
            self.map_id = parts[2]
            self.gen = int(parts[3])
            self.pos = (float(parts[4]), float(parts[5]))
            self.remotes.clear()
        elif cmd == "SPAWN":
            eid = int(parts[1])
            if eid != self.entity_id and parts[3] == self.map_id:
                self.remotes[eid] = {
                    "tag": parts[2],
                    "map": parts[3],
                    "x": float(parts[4]),
                    "z": float(parts[5]),
                    "moving": parts[8] == "1",
                    "tick": int(parts[9]),
                }
        elif cmd == "UPDATE":
            eid = int(parts[1])
            assert parts[2] == self.map_id, f"{self.name} received cross-map UPDATE: {line} while on {self.map_id}"
            assert eid in self.remotes, f"{self.name} received UPDATE for unknown entity: {line}"
            self.remotes[eid].update({
                "x": float(parts[3]),
                "z": float(parts[4]),
                "moving": parts[7] == "1",
                "tick": int(parts[8]),
            })
        elif cmd == "DESPAWN":
            eid = int(parts[1])
            self.remotes.pop(eid, None)

    def read_until(self, predicate, timeout: float = 5.0):
        deadline = time.perf_counter() + timeout
        collected = []
        while True:
            rem = deadline - time.perf_counter()
            if rem <= 0:
                raise TimeoutError(f"{self.name}: condition not met; collected={collected[-8:]}")
            line = self.readline(rem)
            collected.append(line)
            if predicate(line):
                return collected

    def read_until_snapshot(self, timeout: float = 5.0):
        return self.read_until(lambda s: s.startswith("SNAP_END "), timeout=timeout)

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

    def close_graceful(self):
        self.send("BYE")
        self.read_until(lambda s: s == "BYE", timeout=4.0)
        self.sock.close()

    def close_abrupt(self):
        # Force TCP RST / immediate drop without BYE to simulate crash.
        self.sock.setsockopt(socket.SOL_SOCKET, socket.SO_LINGER, struct.pack("ii", 1, 0))
        self.sock.close()


with socket.socket() as probe:
    probe.bind(addr)

with log.open("w") as out:
    server = subprocess.Popen(
        [server_exe, "--allow-legacy-unauth", "--db", str(root / "test-phase005.db")],
        stdin=subprocess.PIPE,
        stdout=out,
        stderr=subprocess.STDOUT,
        creationflags=subprocess.CREATE_NO_WINDOW,
    )

unity_procs = []
try:
    for _ in range(100):
        if "LISTEN" in log.read_text():
            break
        time.sleep(0.1)
    assert server.poll() is None and "LISTEN 127.0.0.1:47777" in log.read_text()

    # 1-2. Two clients connect simultaneously and see each other in Map_A.
    a = SyncClient("A")
    b = SyncClient("B")
    assert a.entity_id > 0 and b.entity_id > a.entity_id
    assert a.map_id == "Map_A" and b.map_id == "Map_A"
    assert a.entity_id in b.remotes and len(b.remotes) == 1
    a.read_until(lambda s: s.startswith(f"SPAWN {b.entity_id} "), timeout=3.0)
    assert b.entity_id in a.remotes and len(a.remotes) == 1
    print("PASS 1-2: simultaneous connect & mutual visibility in Map_A", a.tag, b.tag)

    # 3. A walks in Map_A, B sees live movement updates.
    a.send("MOVE Map_A 0 -2.5 1.5")
    b_updates = b.read_until(
        lambda s: s.startswith(f"UPDATE {a.entity_id} Map_A ") and s.split()[7] == "0" and float(s.split()[3]) < -2.4,
        timeout=4.0,
    )
    moving_frames = [u for u in b_updates if u.startswith(f"UPDATE {a.entity_id} Map_A ") and u.split()[7] == "1"]
    assert len(moving_frames) >= 3, b_updates
    a.drain_for(0.15)
    print(f"PASS 3: A walked in Map_A, B received {len(moving_frames)} live UPDATE frames + stop")

    # 4. B walks in Map_A, A sees live movement updates.
    b.send("MOVE Map_A 0 1.0 -2.0")
    a_updates = a.read_until(
        lambda s: s.startswith(f"UPDATE {b.entity_id} Map_A ") and s.split()[7] == "0" and float(s.split()[4]) < -1.9,
        timeout=4.0,
    )
    moving_frames_b = [u for u in a_updates if u.startswith(f"UPDATE {b.entity_id} Map_A ") and u.split()[7] == "1"]
    assert len(moving_frames_b) >= 3, a_updates
    b.drain_for(0.15)
    print(f"PASS 4: B walked in Map_A, A received {len(moving_frames_b)} live UPDATE frames + stop")

    # 5. A crosses to Map_B -> disappears from B; strict map isolation while split.
    a.send("MOVE Map_A 0 4.5 0")
    a.read_until(lambda s: s.startswith("SNAP_END ") and " Map_B 1" in s, timeout=5.0)
    assert a.map_id == "Map_B" and a.gen == 1 and len(a.remotes) == 0
    b.read_until(lambda s: s.startswith(f"DESPAWN {a.entity_id} Map_A MAP "), timeout=4.0)
    assert a.entity_id not in b.remotes and len(b.remotes) == 0

    # Walk in different maps -> neither player receives updates from the other map.
    a.send("MOVE Map_B 1 -1.0 2.0")
    b.send("MOVE Map_A 0 0.0 2.0")
    a_split = a.drain_for(0.7)
    b_split = b.drain_for(0.7)
    assert not any(s.split()[0] in ("SPAWN", "UPDATE", "DESPAWN") for s in a_split), a_split
    assert not any(s.split()[0] in ("SPAWN", "UPDATE", "DESPAWN") for s in b_split), b_split
    print("PASS 5: A crossed to Map_B, vanished from B, strict map isolation verified")

    # 6. B follows to Map_B -> both see each other again without duplicates.
    b.send("MOVE Map_A 0 4.5 0")
    b.read_until(lambda s: s.startswith("SNAP_END ") and " Map_B 1" in s, timeout=5.0)
    assert b.map_id == "Map_B" and b.gen == 1 and a.entity_id in b.remotes and len(b.remotes) == 1
    a.read_until(lambda s: s.startswith(f"SPAWN {b.entity_id} ") and " Map_B " in s, timeout=4.0)
    assert b.entity_id in a.remotes and len(a.remotes) == 1
    print("PASS 6: B followed to Map_B and both players reunited cleanly")

    # 7. Multiple round trips back to Map_A and Map_B -> session preserved, zero duplicates.
    session_a, session_b = a.session, b.session
    for expected_map, gate_x, next_gen in [
        ("Map_A", -5.5, 2),
        ("Map_B", 4.5, 3),
        ("Map_A", -5.5, 4),
    ]:
        cur_map = a.map_id
        a.send(f"MOVE {cur_map} {next_gen - 1} {gate_x} 0")
        b.send(f"MOVE {cur_map} {next_gen - 1} {gate_x} 0")
        a.read_until(lambda s: s.startswith("SNAP_END ") and f" {expected_map} {next_gen}" in s, timeout=5.0)
        b.read_until(lambda s: s.startswith("SNAP_END ") and f" {expected_map} {next_gen}" in s, timeout=5.0)
        # Allow any peer SPAWN from staggered arrival to settle.
        if b.entity_id not in a.remotes:
            a.read_until(lambda s: s.startswith(f"SPAWN {b.entity_id} ") and f" {expected_map} " in s, timeout=4.0)
        if a.entity_id not in b.remotes:
            b.read_until(lambda s: s.startswith(f"SPAWN {a.entity_id} ") and f" {expected_map} " in s, timeout=4.0)
        assert a.map_id == expected_map and b.map_id == expected_map
        assert len(a.remotes) == 1 and len(b.remotes) == 1
        assert a.session == session_a and b.session == session_b
    print("PASS 7: 3 extra map crossings (gen 0..4), session preserved, zero duplicates")

    # 10. Malformed / rogue client cannot alter A or B's state.
    a_state_before = (a.map_id, a.gen, a.pos)
    b_state_before = (b.map_id, b.gen, b.pos)

    # Unsupported SYNC version & invalid SYNC args & SNAPSHOT before SYNC
    for bad_cmd, expected_err in [
        ("SYNC 2", "ERROR VERSION"),
        ("SYNC abc", "ERROR INVALID"),
        ("SNAPSHOT", "ERROR INVALID"),
        (f"SPAWN 999 E999 Map_A 0 0 0 0 0 1", "ERROR INVALID"),
        (f"DESPAWN {a.entity_id} Map_A MAP 999", "ERROR INVALID"),
        (f"UPDATE {a.entity_id} Map_A 3 3 3 3 0 999", "ERROR INVALID"),
        ("TRANSFER Map_B", "ERROR INVALID"),
    ]:
        rogue = SyncClient("Rogue", enable_sync=False)
        rogue.send(bad_cmd)
        assert rogue.readline(3.0) == expected_err, (bad_cmd, expected_err)
        rogue.sock.close()
        # Drain rogue spawn/despawn on A and B.
        a.read_until(lambda s: s.startswith(f"DESPAWN "), timeout=3.0)
        b.read_until(lambda s: s.startswith(f"DESPAWN "), timeout=3.0)

    # Synced rogue sending bad MOVE commands & oversize frame
    rogue2 = SyncClient("Rogue2", enable_sync=True)
    a.read_until(lambda s: s.startswith(f"SPAWN {rogue2.entity_id} "), timeout=3.0)
    b.read_until(lambda s: s.startswith(f"SPAWN {rogue2.entity_id} "), timeout=3.0)
    for bad_move in [
        "MOVE Map_A 0 99 0",
        "MOVE Map_B 0 0 0",
        "MOVE Map_A 99 0 0",
        "MOVE Map_A 0 NaN 0",
        f"MOVE {a.entity_id} Map_A 0 1 1",
    ]:
        rogue2.send(bad_move)
        assert rogue2.readline(3.0) == "ERROR MOVE", bad_move
    rogue2.sock.sendall(b"x" * 260)
    assert rogue2.readline(3.0) == "ERROR SIZE"
    rogue2.sock.close()
    a.read_until(lambda s: s.startswith(f"DESPAWN {rogue2.entity_id} "), timeout=3.0)
    b.read_until(lambda s: s.startswith(f"DESPAWN {rogue2.entity_id} "), timeout=3.0)

    a.drain_for(0.25)
    b.drain_for(0.25)
    assert (a.map_id, a.gen, a.pos) == a_state_before
    assert (b.map_id, b.gen, b.pos) == b_state_before
    assert len(a.remotes) == 1 and len(b.remotes) == 1
    print("PASS 10: malformed/spoofed/oversize client traffic isolated; A & B unaffected")

    # 8. Graceful disconnect -> Remote player cleaned up.
    old_b_id = b.entity_id
    b.close_graceful()
    a.read_until(lambda s: s.startswith(f"DESPAWN {old_b_id} Map_A DISCONNECT "), timeout=4.0)
    assert len(a.remotes) == 0
    print("PASS 8a: graceful disconnect despawned B cleanly on A")

    # 9. Reconnect -> Fresh EntityId & spawn on both clients.
    b2 = SyncClient("B2")
    assert b2.entity_id > old_b_id and b2.map_id == "Map_A" and b2.gen == 0
    assert a.entity_id in b2.remotes and len(b2.remotes) == 1
    a.read_until(lambda s: s.startswith(f"SPAWN {b2.entity_id} ") and " Map_A " in s, timeout=4.0)
    assert b2.entity_id in a.remotes and len(a.remotes) == 1
    print("PASS 9: reconnect spawned new entity cleanly", b2.tag)

    # 8b. Abrupt drop / crash -> LOST despawn cleaned up immediately.
    abrupt_id = b2.entity_id
    b2.close_abrupt()
    a.read_until(lambda s: s.startswith(f"DESPAWN {abrupt_id} Map_A LOST "), timeout=4.0)
    assert len(a.remotes) == 0
    print("PASS 8b: abrupt disconnect despawned peer with reason=LOST")

    # 8c. Idle timeout (>15s silence) -> TIMEOUT despawn cleaned up while A stays alive via PING.
    d = SyncClient("D_Idle")
    d_id = d.entity_id
    a.read_until(lambda s: s.startswith(f"SPAWN {d_id} "), timeout=4.0)
    assert d_id in a.remotes
    deadline = time.perf_counter() + 20.0
    got_timeout_despawn = False
    last_ping = time.perf_counter()
    while time.perf_counter() < deadline:
        if time.perf_counter() - last_ping >= 2.0:
            a.send("PING")
            last_ping = time.perf_counter()
        lines = a.drain_for(0.5)
        if any(s.startswith(f"DESPAWN {d_id} Map_A TIMEOUT ") for s in lines):
            got_timeout_despawn = True
            break
    assert got_timeout_despawn, "Expected TIMEOUT despawn for idle client D"
    assert d.readline(3.0) == "ERROR TIMEOUT"
    d.sock.close()
    assert len(a.remotes) == 0
    a.close_graceful()
    print("PASS 8c: idle timeout rejected D and despawned peer with reason=TIMEOUT")

    # Part 2: Live two-instance Unity Windows client multiplayer verification.
    roles = ["A", "B"]
    for role in roles:
        path = root / f"mp-player-{role}.log"
        startup = subprocess.STARTUPINFO()
        startup.dwFlags |= subprocess.STARTF_USESHOWWINDOW
        startup.wShowWindow = 0
        p = subprocess.Popen(
            [
                client_exe,
                "--mp-test",
                "--mp-role",
                role,
                "-screen-fullscreen",
                "0",
                "-screen-width",
                "960",
                "-screen-height",
                "600",
                "-logFile",
                path,
            ],
            startupinfo=startup,
        )
        unity_procs.append((role, p, path))
        time.sleep(0.5)

    seen_palettes = {}
    for role, p, path in unity_procs:
        assert p.wait(timeout=60) == 0, f"Unity {role} exited {p.returncode}"
        lines = path.read_text(errors="replace").splitlines()
        assert not any("Exception:" in s for s in lines), f"Unity {role} exception!"
        if role == "A":
            match_a = [s for s in lines if "MP_TEST A_SEES_B_MAP_A" in s and "localSprites=1 totalSprites=2" in s]
            assert match_a, lines[-20:]
            toks = dict(item.split("=", 1) for item in match_a[0].split() if "=" in item)
            seen_palettes["A"] = (toks["self"], toks["selfPalette"], toks["peer"], toks["peerPalette"])
            assert any("MP_TEST A_OBSERVED_B_MOVE" in s for s in lines), lines[-20:]
            assert any("MP_TEST A_IN_MAP_B_ISOLATED remotes=0 totalSprites=1" in s for s in lines), lines[-20:]
            assert any("MP_TEST A_SEES_B_MAP_B" in s and "remotes=1 totalSprites=2" in s for s in lines), lines[-20:]
            assert any("MP_TEST A_REUNITED_MAP_A" in s and "remotes=1 localSprites=1" in s for s in lines), lines[-20:]
            assert any("MP_TEST A_OBSERVED_B_DISCONNECT remotes=0 totalSprites=1" in s for s in lines), lines[-20:]
            assert any("MP PASS role=A" in s and "localSprites=1 remotes=1" in s for s in lines), lines[-20:]
        else:
            match_b = [s for s in lines if "MP_TEST B_SEES_A_MAP_A" in s and "localSprites=1 totalSprites=2" in s]
            assert match_b, lines[-20:]
            toks = dict(item.split("=", 1) for item in match_b[0].split() if "=" in item)
            seen_palettes["B"] = (toks["self"], toks["selfPalette"], toks["peer"], toks["peerPalette"])
            assert any("MP_TEST B_OBSERVED_A_MOVE" in s for s in lines), lines[-20:]
            assert any("MP_TEST B_OBSERVED_A_LEFT_MAP_A remotes=0 totalSprites=1" in s for s in lines), lines[-20:]
            assert any("MP_TEST B_SEES_A_MAP_B" in s and "remotes=1 totalSprites=2" in s for s in lines), lines[-20:]
            assert any("MP_TEST B_REUNITED_MAP_A" in s and "remotes=1 localSprites=1" in s for s in lines), lines[-20:]
            assert any("MP_TEST B_DISCONNECTED_CLEAN" in s for s in lines), lines[-20:]
            assert any("MP PASS role=B" in s and "localSprites=1 remotes=1" in s for s in lines), lines[-20:]
        print(f"PASS Unity live multiplayer client role={role} pid={p.pid}")

    # Verify deterministic per-player visual identity across both windows:
    # A's self palette == B's rendered palette for A, B's self palette == A's rendered palette for B, and distinct from each other.
    a_self, a_pal, a_peer, a_peer_pal = seen_palettes["A"]
    b_self, b_pal, b_peer, b_peer_pal = seen_palettes["B"]
    assert a_self == b_peer and b_self == a_peer, seen_palettes
    assert a_pal == b_peer_pal and b_pal == a_peer_pal and a_pal != b_pal, seen_palettes
    print(f"PASS per-player visual identity consistent across both clients: {a_self}->palette {a_pal}, {b_self}->palette {b_pal}")

finally:
    for _, p, _ in unity_procs:
        if p.poll() is None:
            p.terminate()
    if server.poll() is None:
        server.stdin.write(b"stop\n")
        server.stdin.flush()
        server.wait(timeout=10)

server_log_text = log.read_text()
assert server.returncode == 0 and "STOP active=0" in server_log_text, server_log_text[-500:]
print("PASS ALL PHASE 005 AUTOMATED QA (protocol + live 2-client Unity multiplayer)")
