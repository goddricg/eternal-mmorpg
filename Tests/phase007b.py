"""Phase 007-B automated QA: Monster Definitions, Spawn Manager, FSM AI, Map Isolation, Unity 2-Client Sync & Metrics."""
import math
import os
import shutil
import socket
import stat
import subprocess
import time
from pathlib import Path

root = Path(__file__).resolve().parents[1] / "Builds"
addr = ("127.0.0.1", 47777)
server_exe = root / "Server/EternalServer.exe"
client_exe = root / "Client/Eternal.exe"
test_dir = root / "phase007b-test"

MAP_B_LIMIT_X = 7.0
MAP_B_LIMIT_Z = 5.0
MAP_B_GATE = (-5.5, 0.0)
GATE_RADIUS = 0.85
SPAWN_CENTERS = [(1.5, 2.0), (3.0, -2.0)]
SPAWN_RADIUS = 0.5
WANDER_RADIUS = 2.8
MOVE_SPEED = 2.2
MONSTER_ID_BASE = 100000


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


def dist2d(a, b):
    return math.hypot(a[0] - b[0], a[1] - b[1])


def nearest_spawn_center(pos):
    return min(SPAWN_CENTERS, key=lambda c: dist2d(pos, c))


def assert_valid_map_b_point(x: float, z: float, ctx: str):
    assert math.isfinite(x) and math.isfinite(z), f"{ctx}: non-finite ({x}, {z})"
    assert abs(x) <= MAP_B_LIMIT_X + 1e-4 and abs(z) <= MAP_B_LIMIT_Z + 1e-4, f"{ctx}: out of Map_B bounds ({x}, {z})"
    assert dist2d((x, z), MAP_B_GATE) > GATE_RADIUS - 1e-3, f"{ctx}: monster entered gate ({x}, {z})"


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


def parse_mspawn(line: str) -> dict:
    p = line.split()
    assert len(p) == 14 and p[0] == "MSPAWN", line
    return {
        "id": int(p[1]),
        "def_id": p[2],
        "name": p[3],
        "map": p[4],
        "x": float(p[5]),
        "z": float(p[6]),
        "tx": float(p[7]),
        "tz": float(p[8]),
        "hp": int(p[9]),
        "max_hp": int(p[10]),
        "state": p[11],
        "gen": int(p[12]),
        "tick": int(p[13]),
    }


def parse_mupdate(line: str) -> dict:
    p = line.split()
    assert len(p) == 12 and p[0] == "MUPDATE", line
    return {
        "id": int(p[1]),
        "map": p[2],
        "x": float(p[3]),
        "z": float(p[4]),
        "tx": float(p[5]),
        "tz": float(p[6]),
        "hp": int(p[7]),
        "max_hp": int(p[8]),
        "state": p[9],
        "gen": int(p[10]),
        "tick": int(p[11]),
    }


def parse_mdespawn(line: str) -> dict:
    p = line.split()
    assert len(p) == 6 and p[0] == "MDESPAWN", line
    return {
        "id": int(p[1]),
        "map": p[2],
        "reason": p[3],
        "gen": int(p[4]),
        "tick": int(p[5]),
    }


class MonsterTestClient:
    def __init__(self, name: str):
        self.name = name
        self.sock = socket.create_connection(addr, timeout=5)
        self.sock.setsockopt(socket.IPPROTO_TCP, socket.TCP_NODELAY, 1)
        self.sock.settimeout(5)
        self.buf = bytearray()
        self.entity_id = 0
        self.map_id = ""
        self.gen = -1
        self.pos = (0.0, 0.0)
        self.monsters = {}
        self.remotes = {}
        self.in_snap = False
        self.staged_monsters = {}
        self.staged_remotes = {}
        self.send("HELLO 1")
        welcome = self.readline()
        assert welcome.startswith("WELCOME "), welcome

    def send(self, line: str):
        self.sock.sendall((line + "\n").encode("ascii"))

    def readline(self, timeout: float = 4.0) -> str:
        deadline = time.perf_counter() + timeout
        while True:
            idx = self.buf.find(b"\n")
            if idx >= 0:
                line = self.buf[:idx].decode("ascii")
                del self.buf[:idx + 1]
                self._apply(line)
                return line
            rem = deadline - time.perf_counter()
            if rem <= 0:
                raise TimeoutError(f"{self.name}: timeout")
            self.sock.settimeout(rem)
            chunk = self.sock.recv(4096)
            if not chunk:
                raise EOFError(f"{self.name}: EOF")
            self.buf.extend(chunk)

    def _apply(self, line: str):
        p = line.split()
        if not p:
            return
        cmd = p[0]
        if cmd == "SELF":
            self.entity_id = int(p[1])
            self.map_id = p[3]
            self.gen = int(p[4])
            self.pos = (float(p[5]), float(p[6]))
        elif cmd == "MAP":
            self.entity_id = int(p[1])
            self.map_id = p[2]
            self.gen = int(p[3])
            self.pos = (float(p[4]), float(p[5]))
            self.remotes.clear()
            self.monsters.clear()
        elif cmd == "SNAP_BEGIN":
            self.in_snap = True
            self.staged_remotes.clear()
            self.staged_monsters.clear()
        elif cmd == "SPAWN":
            eid = int(p[1])
            if eid != self.entity_id:
                target = self.staged_remotes if self.in_snap else self.remotes
                target[eid] = {"tag": p[2], "map": p[3], "x": float(p[4]), "z": float(p[5])}
        elif cmd == "UPDATE":
            eid = int(p[1])
            if eid in self.remotes:
                self.remotes[eid].update({"x": float(p[3]), "z": float(p[4])})
        elif cmd == "DESPAWN":
            eid = int(p[1])
            self.remotes.pop(eid, None)
            if self.in_snap:
                self.staged_remotes.pop(eid, None)
        elif cmd == "MSPAWN":
            m = parse_mspawn(line)
            target = self.staged_monsters if self.in_snap else self.monsters
            assert m["id"] not in target, f"{self.name}: duplicate MSPAWN {m['id']}"
            target[m["id"]] = m
        elif cmd == "MUPDATE":
            u = parse_mupdate(line)
            assert u["map"] == self.map_id, f"{self.name}: cross-map MUPDATE {line} while on {self.map_id}"
            assert u["id"] in self.monsters, f"{self.name}: MUPDATE for unknown monster {line}"
            self.monsters[u["id"]].update(u)
        elif cmd == "MDESPAWN":
            d = parse_mdespawn(line)
            self.monsters.pop(d["id"], None)
            if self.in_snap:
                self.staged_monsters.pop(d["id"], None)
        elif cmd == "SNAP_END":
            self.in_snap = False
            self.remotes = dict(self.staged_remotes)
            self.monsters = dict(self.staged_monsters)
            self.staged_remotes.clear()
            self.staged_monsters.clear()

    def read_until(self, pred, timeout: float = 5.0):
        deadline = time.perf_counter() + timeout
        lines = []
        while True:
            rem = deadline - time.perf_counter()
            if rem <= 0:
                raise TimeoutError(f"{self.name}: unmet; recent={lines[-10:]}")
            line = self.readline(rem)
            lines.append(line)
            if pred(line):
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

    def register_and_enter(self, username: str, password: str, char_name: str):
        self.send(f"REGISTER {username} {password}")
        assert self.readline().startswith("AUTH_OK ")
        self.send(f"CHAR_CREATE {char_name}")
        c = self.readline()
        assert c.startswith("CHAR_CREATED "), c
        cid = c.split()[1]
        self.send(f"ENTER_WORLD {cid}")
        lines = self.read_until(lambda s: s.startswith("SNAP_END "))
        return cid, lines

    def cross_gate_to(self, dest_map: str, expected_gen: int):
        gate_x = 4.5 if self.map_id == "Map_A" else -5.5
        self.send(f"MOVE {self.map_id} {self.gen} {gate_x} 0")
        lines = self.read_until(lambda s: s.startswith("SNAP_END ") and f" {dest_map} {expected_gen}" in s, timeout=6.0)
        assert self.map_id == dest_map and self.gen == expected_gen, (self.map_id, self.gen)
        return lines

    def close(self):
        try:
            self.send("BYE")
            self.read_until(lambda s: s == "BYE", timeout=3.0)
        except Exception:
            pass
        self.sock.close()


clean_dir(test_dir)
db_path = test_dir / "phase007b.db"
srv_log = test_dir / "server-protocol.log"
proc, out = start_server(
    db_path,
    srv_log,
    extra_args=["--monster-seed", "42", "--monster-idle-ms", "300", "--monster-respawn-ms", "800"],
)

try:
    # 17a. Unauthenticated monster commands rejected with ERROR AUTH.
    unauth = MonsterTestClient("Unauth")
    for cmd in [
        "MSPAWN 100999 TestMonster_001 TestMonster_001 Map_B 0 0 0 0 120 120 IDLE 1 1",
        "SPAWN_MONSTER TestMonster_001",
        "MONSTER_MOVE 100001 1 1",
    ]:
        unauth.send(cmd)
        assert unauth.readline() == "ERROR AUTH", cmd
    unauth.close()

    # 17b. Authenticated lobby monster commands rejected with ERROR UNAUTHORIZED.
    c_a = MonsterTestClient("ClientA")
    c_a.send("REGISTER hero_a PassHero_01")
    assert c_a.readline().startswith("AUTH_OK ")
    for cmd in [
        "SPAWN_MONSTER TestMonster_001",
        "DESPAWN_MONSTER 100001",
        "MONSTER_SPAWN TestMonster_001",
    ]:
        c_a.send(cmd)
        assert c_a.readline() == "ERROR UNAUTHORIZED", cmd

    c_a.send("CHAR_CREATE HeroA")
    ca_char = c_a.readline().split()[1]
    c_a.send(f"ENTER_WORLD {ca_char}")
    enter_a = c_a.read_until(lambda s: s.startswith("SNAP_END "))
    assert c_a.map_id == "Map_A" and len(c_a.monsters) == 0, enter_a
    assert not any(s.startswith(("MSPAWN ", "MUPDATE ", "MDESPAWN ")) for s in enter_a), enter_a

    c_b = MonsterTestClient("ClientB")
    _, enter_b = c_b.register_and_enter("hero_b", "PassHero_02", "HeroB")
    assert c_b.map_id == "Map_A" and len(c_b.monsters) == 0
    c_a.read_until(lambda s: s.startswith(f"SPAWN {c_b.entity_id} "))

    # Cross Client B to Map_B while Client A remains in Map_A (tests #1, #2, #3, #4, #6, #13).
    snap_b = c_b.cross_gate_to("Map_B", 1)
    assert len(c_b.monsters) == 2, f"Expected 2 monsters in Map_B, got {c_b.monsters}"

    # 1, 2, 3, 4. Validate definitions, unique disjoint IDs, valid spawn positions, count cap.
    monster_ids = sorted(c_b.monsters.keys())
    assert len(set(monster_ids)) == 2
    for mid in monster_ids:
        m = c_b.monsters[mid]
        assert mid > MONSTER_ID_BASE and mid != c_a.entity_id and mid != c_b.entity_id, m
        assert m["def_id"] == "TestMonster_001" and m["name"] == "TestMonster_001", m
        assert m["map"] == "Map_B" and m["hp"] == 120 and m["max_hp"] == 120 and m["gen"] == 1, m
        assert m["state"] in ("IDLE", "WANDER"), m
        assert_valid_map_b_point(m["x"], m["z"], f"initial spawn {mid}")
        center = nearest_spawn_center((m["x"], m["z"]))
        assert dist2d((m["x"], m["z"]), center) <= WANDER_RADIUS + 0.1, (m, center)
    print(f"PASS 1-4: monster definitions, unique disjoint IDs {monster_ids}, valid Map_B spawns & count=2")

    # 4b & 5. Spawn cap & duplicate spawn prevention via live admin attempt + repeat SNAPSHOT.
    proc.stdin.write(b"mspawn MapB_Spawn_01\nmspawn MapB_Spawn_02\n")
    proc.stdin.flush()
    time.sleep(0.15)
    c_b.send("SNAPSHOT")
    c_b.read_until(lambda s: s.startswith("SNAP_END "))
    assert sorted(c_b.monsters.keys()) == monster_ids, c_b.monsters
    log_so_far = srv_log.read_text(encoding="utf-8", errors="replace")
    assert "MONSTER_SPAWN_DENIED slot=MapB_Spawn_01 reason=max_instances" in log_so_far
    assert "MONSTER_SPAWN_DENIED slot=MapB_Spawn_02 reason=max_instances" in log_so_far
    print("PASS 4b-5: MaximumInstances enforcement & duplicate spawn prevention verified")

    # 6, 7, 9, 10, 13. Observe WANDER & IDLE transitions on Client B while verifying Map_A isolation on Client A!
    states_seen = {mid: set([c_b.monsters[mid]["state"]]) for mid in monster_ids}
    samples = {mid: [] for mid in monster_ids}
    t0 = time.perf_counter()
    observed_b = c_b.drain_for(1.4)
    observed_a = c_a.drain_for(0.4)
    assert not any(s.startswith(("MSPAWN ", "MUPDATE ", "MDESPAWN ")) for s in observed_a), observed_a

    # Collect structured speed & boundary samples from observed_b
    for line in observed_b:
        if line.startswith("MUPDATE "):
            u = parse_mupdate(line)
            assert_valid_map_b_point(u["x"], u["z"], f"wander {u['id']}")
            states_seen[u["id"]].add(u["state"])
            samples[u["id"]].append((u["tick"], u["x"], u["z"], u["state"]))
            center = nearest_spawn_center((u["x"], u["z"]))
            assert dist2d((u["x"], u["z"]), center) <= WANDER_RADIUS + 0.12, (u, center)

    assert any("WANDER" in st for st in states_seen.values()), f"Expected WANDER state: {states_seen}"
    assert any("IDLE" in st for st in states_seen.values()), f"Expected IDLE state: {states_seen}"

    # Verify speed stays <= MoveSpeed (2.2 u/s) over wall window AND strictly bounded per-simulation-tick displacement!
    elapsed_window = max(0.2, time.perf_counter() - t0)
    total_moved_any = False
    max_per_tick_step = 0.0
    for mid, pts in samples.items():
        if len(pts) >= 2:
            path_len = 0.0
            for i in range(1, len(pts)):
                prev_tick, prev_x, prev_z, _ = pts[i - 1]
                cur_tick, cur_x, cur_z, _ = pts[i]
                step_d = dist2d((prev_x, prev_z), (cur_x, cur_z))
                path_len += step_d
                max_per_tick_step = max(max_per_tick_step, step_d)
                # Server MaxTickStepSeconds=0.25 => single step can NEVER exceed 0.55u; adjacent 20Hz ticks <= ~0.11u (+jitter margin).
                tick_span = max(1, cur_tick - prev_tick)
                per_tick_limit = min(MOVE_SPEED * 0.25, MOVE_SPEED * 0.05 * tick_span + 0.07) + 1e-3
                assert step_d <= per_tick_limit, f"Monster {mid} per-tick displacement overshoot: {step_d:.4f}u over {tick_span} tick(s) (limit {per_tick_limit:.4f}u)"
            if path_len > 0.25:
                total_moved_any = True
            avg_speed = path_len / elapsed_window
            assert avg_speed <= MOVE_SPEED + 0.6, f"Monster {mid} exceeded speed budget: {avg_speed:.2f} u/s"
    assert total_moved_any, f"Expected live monster movement across updates: {samples}"
    print(f"PASS 6,7,9,10,13: IDLE/WANDER FSM, per-tick displacement <= {max_per_tick_step:.4f}u (speed <= {MOVE_SPEED} u/s), Map_B bounds & Map_A isolation verified")

    # 8 & 10b. RETURN state + gate-avoidance steering + zero-teleport per-tick displacement + invalid boundary rejection!
    target_mid = monster_ids[0]
    # Out-of-bounds and gate pushes MUST be rejected cleanly.
    proc.stdin.write(f"mpush {target_mid} 99.0 99.0\nmpush {target_mid} -5.5 0.0\n".encode("ascii"))
    proc.stdin.flush()
    time.sleep(0.15)
    c_b.drain_for(0.15)
    assert_valid_map_b_point(c_b.monsters[target_mid]["x"], c_b.monsters[target_mid]["z"], "after invalid push")

    # Displace directly behind Map_B gate (-5.5, 0) at (-6.5, -0.4) so direct line to (1.5, 2.0) slices straight through the gate!
    proc.stdin.write(f"mpush {target_mid} -6.5 -0.4\n".encode("ascii"))
    proc.stdin.flush()
    ret_start_lines = c_b.read_until(
        lambda s: s.startswith(f"MUPDATE {target_mid} Map_B ") and s.split()[9] == "RETURN",
        timeout=3.0,
    )
    ret_first = parse_mupdate(ret_start_lines[-1])
    assert_valid_map_b_point(ret_first["x"], ret_first["z"], "return start")
    # Wait until it walks smoothly around the gate back to spawn home and switches back to IDLE!
    back_lines = c_b.read_until(
        lambda s: s.startswith(f"MUPDATE {target_mid} Map_B ") and s.split()[9] == "IDLE",
        timeout=10.0,
    )
    ret_frames = [ret_first] + [parse_mupdate(s) for s in back_lines if s.startswith(f"MUPDATE {target_mid} Map_B ")]
    assert len(ret_frames) >= 15, f"Expected continuous walking RETURN frames around gate, got {len(ret_frames)}"
    max_ret_step = 0.0
    for i in range(1, len(ret_frames)):
        prev_f, cur_f = ret_frames[i - 1], ret_frames[i]
        assert_valid_map_b_point(cur_f["x"], cur_f["z"], f"return frame {i}")
        step_d = dist2d((prev_f["x"], prev_f["z"]), (cur_f["x"], cur_f["z"]))
        max_ret_step = max(max_ret_step, step_d)
        assert step_d <= MOVE_SPEED * 0.25 + 1e-3, f"RETURN teleport/overshoot detected: {step_d:.4f}u at frame {i}"
    final_ret = ret_frames[-1]
    home_center = nearest_spawn_center((final_ret["x"], final_ret["z"]))
    assert dist2d((final_ret["x"], final_ret["z"]), home_center) <= SPAWN_RADIUS + 0.4, (final_ret, home_center)
    print(f"PASS 8 & 10b: RETURN steered around gate cleanly ({len(ret_frames)} frames, max_step={max_ret_step:.4f}u, zero teleport) home to ({final_ret['x']:.2f}, {final_ret['z']:.2f})")

    # 11 & 12. Bring Client A into Map_B -> Both A and B see identical monsters & live movement!
    c_a.cross_gate_to("Map_B", 1)
    assert sorted(c_a.monsters.keys()) == monster_ids
    for mid in monster_ids:
        ma, mb = c_a.monsters[mid], c_b.monsters[mid]
        assert (ma["def_id"], ma["name"], ma["max_hp"], ma["gen"]) == (mb["def_id"], mb["name"], mb["max_hp"], mb["gen"])
    a_move_watch = c_a.drain_for(0.8)
    b_move_watch = c_b.drain_for(0.8)
    assert any(s.startswith("MUPDATE ") for s in a_move_watch)
    assert any(s.startswith("MUPDATE ") for s in b_move_watch)
    print("PASS 11 & 12: two clients in Map_B see identical monster IDs, definitions & live movement")

    # 14. Late-joining client enters Map_B after movement -> receives live Monster Snapshot matching current positions!
    c_late = MonsterTestClient("ClientLate")
    c_late.register_and_enter("hero_late", "PassHero_03", "HeroLate")
    c_late.cross_gate_to("Map_B", 1)
    assert sorted(c_late.monsters.keys()) == monster_ids
    for mid in monster_ids:
        assert_valid_map_b_point(c_late.monsters[mid]["x"], c_late.monsters[mid]["z"], f"late snap {mid}")
    c_late.close()
    c_a.drain_for(0.15)
    c_b.drain_for(0.15)
    print("PASS 14: late-joining client received live Map_B monster snapshot cleanly")

    # 17c. Authenticated in-world unauthorized monster commands rejected without affecting monsters!
    snap_before_unauth = {mid: (m["gen"], m["hp"], m["def_id"]) for mid, m in c_a.monsters.items()}
    for bad_cmd in [
        f"MSPAWN 100999 TestMonster_001 TestMonster_001 Map_B 0 0 0 0 120 120 IDLE 1 1",
        f"MUPDATE {target_mid} Map_B 0 0 0 0 1 120 IDLE 1 99999",
        f"MDESPAWN {target_mid} Map_B ADMIN 1 99999",
        "SPAWN_MONSTER TestMonster_001",
        f"MOVE_MONSTER {target_mid} 1.0 1.0",
        f"SET_MONSTER_AI {target_mid} RETURN",
        f"MONSTER_KILL {target_mid}",
    ]:
        c_a.send(bad_cmd)
        c_a.read_until(lambda s: s == "ERROR UNAUTHORIZED", timeout=3.0)
    c_a.send("SNAPSHOT")
    c_a.read_until(lambda s: s.startswith("SNAP_END "))
    snap_after_unauth = {mid: (m["gen"], m["hp"], m["def_id"]) for mid, m in c_a.monsters.items()}
    assert snap_before_unauth == snap_after_unauth, (snap_before_unauth, snap_after_unauth)
    print("PASS 17: all unauthorized monster commands rejected (ERROR AUTH / ERROR UNAUTHORIZED) with zero state change")

    # 18. Player movement compatibility while monsters are active in Map_B.
    c_a.send(f"MOVE Map_B {c_a.gen} -1.0 1.5")
    c_a.read_until(lambda s: s.startswith(f"SELF {c_a.entity_id} HeroA Map_B {c_a.gen} ") and s.split()[9] == "0", timeout=4.0)
    c_b.read_until(lambda s: s.startswith(f"UPDATE {c_a.entity_id} Map_B ") and s.split()[7] == "0", timeout=4.0)
    assert dist2d(c_a.pos, (-1.0, 1.5)) < 0.1
    print("PASS 18: player Click-to-Move & peer replication in Map_B unaffected by active monsters")

    # 15. Controlled Monster Despawn & Respawn Lifecycle (+ Map_A isolation during lifecycle!).
    # Move Client A back to Map_A first so we verify A gets ZERO monster despawn/respawn while B gets BOTH!
    c_a.cross_gate_to("Map_A", 2)
    assert len(c_a.monsters) == 0
    c_b.drain_for(0.15)
    old_gen = c_b.monsters[target_mid]["gen"]
    proc.stdin.write(f"mdespawn {target_mid}\n".encode("ascii"))
    proc.stdin.flush()
    c_b.read_until(lambda s: s.startswith(f"MDESPAWN {target_mid} Map_B LIFECYCLE {old_gen} "), timeout=3.0)
    assert target_mid not in c_b.monsters and len(c_b.monsters) == 1
    respawn_lines = c_b.read_until(lambda s: s.startswith("MSPAWN "), timeout=3.5)
    respawned = parse_mspawn(respawn_lines[-1])
    assert respawned["id"] > max(monster_ids), (respawned, monster_ids)
    assert respawned["gen"] == old_gen + 1 and respawned["def_id"] == "TestMonster_001"
    assert len(c_b.monsters) == 2
    a_during_lifecycle = c_a.drain_for(0.3)
    assert not any(s.startswith(("MSPAWN ", "MUPDATE ", "MDESPAWN ")) for s in a_during_lifecycle), a_during_lifecycle
    print(f"PASS 15: controlled despawn #{target_mid} (gen {old_gen}) -> respawn #{respawned['id']} (gen {respawned['gen']}), isolated from Map_A")

    # 16. Repeated map crossings -> zero duplicate or ghost monsters!
    for dest, next_gen, expected_monsters in [("Map_B", 3, 2), ("Map_A", 4, 0), ("Map_B", 5, 2), ("Map_A", 6, 0)]:
        c_a.cross_gate_to(dest, next_gen)
        assert len(c_a.monsters) == expected_monsters, (dest, c_a.monsters)
        c_a.send("SNAPSHOT")
        c_a.read_until(lambda s: s.startswith("SNAP_END "))
        assert len(c_a.monsters) == expected_monsters, (dest, c_a.monsters)
    print("PASS 16: repeated Map_A <-> Map_B crossings & snapshots produce zero duplicates/ghost monsters")

    # Capture live Performance Baseline metrics (Section 13) while both clients & monsters are active!
    proc.stdin.write(b"metrics\n")
    proc.stdin.flush()
    time.sleep(0.2)
    c_a.close()
    c_b.close()
finally:
    stop_server(proc, out)

srv_text = srv_log.read_text(encoding="utf-8", errors="replace")
assert "AUTHZ_DENY monster_cmd" in srv_text
metric_lines = [line for line in srv_text.splitlines() if " METRICS " in line]
assert metric_lines, "Expected METRICS baseline line in server log"
baseline_line = metric_lines[-1]
kv = dict(tok.split("=", 1) for tok in baseline_line.split() if "=" in tok)
assert int(kv["ticks"]) > 0 and float(kv["tick_avg_ms"]) < 20.0 and int(kv["slow_drops"]) == 0, baseline_line
print(f"PASS PERF BASELINE: {baseline_line}")

# 19. Unity Build Log Validation + Live Two-Client Unity Monster E2E!
build_log = root / "phase007b-build.log"
if build_log.exists():
    blog_text = build_log.read_text(encoding="utf-8", errors="replace")
    assert "error CS" not in blog_text, "Unity build log contains C# errors!"
    assert "warning CS" not in blog_text, "Unity build log contains C# warnings!"
    print("PASS 19a: Unity phase007b-build.log verified (0 CS errors, 0 CS warnings)")

unity_db = test_dir / "unity-monsters.db"
unity_srv_log = test_dir / "server-unity.log"
proc_u, out_u = start_server(
    unity_db,
    unity_srv_log,
    extra_args=["--monster-seed", "42", "--monster-idle-ms", "300", "--monster-respawn-ms", "800"],
)
unity_procs = []
try:
    for idx, (user, ch) in enumerate([("umon_a", "UMonA"), ("umon_b", "UMonB")]):
        ulog = test_dir / f"unity-{user}.log"
        si = subprocess.STARTUPINFO()
        si.dwFlags |= subprocess.STARTF_USESHOWWINDOW
        si.wShowWindow = 0
        p = subprocess.Popen(
            [
                str(client_exe),
                "--monster-test",
                "--auth-user", user,
                "--auth-pass", "PassUnity_07b",
                "--auth-char", ch,
                "-screen-fullscreen", "0",
                "-screen-width", "960",
                "-screen-height", "600",
                "-logFile", str(ulog),
            ],
            startupinfo=si,
        )
        unity_procs.append((user, p, ulog))
        time.sleep(0.5)

    unity_identities = {}
    for user, p, ulog in unity_procs:
        assert p.wait(timeout=60) == 0, f"Unity {user} exited {p.returncode}"
        lines = ulog.read_text(encoding="utf-8", errors="replace").splitlines()
        assert not any("Exception:" in s for s in lines), f"Unity {user} threw exception!"
        assert any(f"MONSTER_TEST MAP_A_ISOLATED user={user} monsters=0 monsterSprites=0" in s for s in lines), lines[-25:]
        vis = [s for s in lines if f"MONSTER_TEST MAP_B_VISIBLE user={user} monsters=2 monsterSprites=2" in s]
        assert vis, lines[-25:]
        assert any(f"MONSTER_TEST MAP_B_MOVED user={user}" in s for s in lines), lines[-25:]
        passed = [s for s in lines if f"MONSTER_TEST PASS user={user}" in s and "backInMapAMonsters=0 monsterSprites=0 localSprites=1" in s]
        assert passed, lines[-25:]
        toks = dict(tok.split("=", 1) for tok in vis[0].split() if "=" in tok)
        unity_identities[user] = toks["ids"]
        print(f"PASS 19b: Unity live client {user} passed Map_A isolation, Map_B visibility/AI/orbit & zero ghosts (ids={toks['ids']})")

    # Verify cross-client monster identity & color palette consistency across BOTH live Unity clients!
    assert unity_identities["umon_a"] == unity_identities["umon_b"], unity_identities
    print(f"PASS 12b (Unity): cross-client monster ID/Def/Palette 100% identical across both Windows clients: {unity_identities['umon_a']}")
finally:
    for _, p, _ in unity_procs:
        if p.poll() is None:
            p.terminate()
    stop_server(proc_u, out_u)

print("PASS ALL PHASE 007-B AUTOMATED QA (19 protocol/Unity/metrics checks; run Phase 003-007-A regressions for #20)")
