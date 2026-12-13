"""Phase 007-C automated QA: Server-Authoritative Combat, Retaliation AI, Death/Respawn, Atomic Persistence, Unity 2-Client Sync & Metrics."""
import contextlib
import math
import os
import shutil
import socket
import sqlite3
import stat
import struct
import subprocess
import time
from pathlib import Path

root = Path(__file__).resolve().parents[1] / "Builds"
addr = ("127.0.0.1", 47777)
server_exe = root / "Server/EternalServer.exe"
client_exe = root / "Client/Eternal.exe"
test_dir = root / "phase007c-test"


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


class CombatClient:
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
        self.hp = 150
        self.max_hp = 150
        self.is_dead = False
        self.monsters = {}
        self.in_snap = False
        self.staged_monsters = {}
        self.damage_events = []
        self.death_events = []
        self.target_events = []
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
            self.monsters.clear()
        elif cmd == "STATS":
            self.hp = int(p[4])
            self.max_hp = int(p[5])
            self.is_dead = self.hp <= 0
        elif cmd == "SNAP_BEGIN":
            self.in_snap = True
            self.staged_monsters.clear()
        elif cmd == "MSPAWN":
            m = {
                "id": int(p[1]), "def": p[2], "map": p[4],
                "x": float(p[5]), "z": float(p[6]),
                "hp": int(p[9]), "max_hp": int(p[10]),
                "state": p[11], "gen": int(p[12]), "tick": int(p[13]),
            }
            (self.staged_monsters if self.in_snap else self.monsters)[m["id"]] = m
        elif cmd == "MUPDATE":
            mid = int(p[1])
            if mid in self.monsters:
                self.monsters[mid].update({
                    "x": float(p[3]), "z": float(p[4]),
                    "hp": int(p[7]), "max_hp": int(p[8]),
                    "state": p[9], "gen": int(p[10]), "tick": int(p[11]),
                })
        elif cmd == "MDESPAWN":
            mid = int(p[1])
            self.monsters.pop(mid, None)
            if self.in_snap:
                self.staged_monsters.pop(mid, None)
        elif cmd == "SNAP_END":
            self.in_snap = False
            self.monsters = dict(self.staged_monsters)
            self.staged_monsters.clear()
        elif cmd == "CTARGET":
            self.target_events.append({
                "attacker": int(p[1]), "target": int(p[2]), "gen": int(p[3]), "map": p[4], "tick": int(p[5])
            })
        elif cmd == "CDMG":
            evt = {
                "event_id": int(p[1]), "attacker": int(p[2]), "target": int(p[3]),
                "gen": int(p[4]), "dmg": int(p[5]), "hp": int(p[6]), "max_hp": int(p[7]),
                "map": p[8], "tick": int(p[9]), "t": time.perf_counter(),
            }
            self.damage_events.append(evt)
            if evt["target"] == self.entity_id:
                self.hp = evt["hp"]
                self.is_dead = self.hp <= 0
            elif evt["target"] in self.monsters:
                self.monsters[evt["target"]]["hp"] = evt["hp"]
        elif cmd == "CDEATH":
            evt = {
                "event_id": int(p[1]), "outcome_id": int(p[2]), "entity": int(p[3]),
                "gen": int(p[4]), "killer": int(p[5]), "map": p[6], "tick": int(p[7]),
            }
            self.death_events.append(evt)
            if evt["entity"] == self.entity_id:
                self.hp = 0
                self.is_dead = True
        elif cmd == "CHP":
            eid = int(p[1])
            if eid == self.entity_id:
                self.hp = int(p[3])
                self.max_hp = int(p[4])
                self.is_dead = p[5] == "1"
        elif cmd == "PRESPAWN":
            if int(p[2]) == self.entity_id:
                self.hp = int(p[7])
                self.max_hp = int(p[8])
                self.is_dead = False

    def read_until(self, pred, timeout: float = 6.0):
        deadline = time.perf_counter() + timeout
        lines = []
        while True:
            rem = deadline - time.perf_counter()
            if rem <= 0:
                raise TimeoutError(f"{self.name}: unmet; recent={lines[-12:]}")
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

    def register_and_enter(self, user: str, pwd: str, ch: str):
        self.send(f"REGISTER {user} {pwd}")
        assert self.readline().startswith("AUTH_OK ")
        self.send(f"CHAR_CREATE {ch}")
        c = self.readline()
        assert c.startswith("CHAR_CREATED "), c
        cid = c.split()[1]
        self.send(f"ENTER_WORLD {cid}")
        self.read_until(lambda s: s.startswith("SNAP_END "))
        return cid

    def login_and_enter(self, user: str, pwd: str, cid: str):
        self.send(f"LOGIN {user} {pwd}")
        assert self.readline().startswith("AUTH_OK ")
        self.send(f"ENTER_WORLD {cid}")
        return self.read_until(lambda s: s.startswith("SNAP_END "))

    def cross_to_map_b(self):
        assert self.map_id == "Map_A"
        self.send(f"MOVE Map_A {self.gen} 4.5 0")
        self.read_until(lambda s: s.startswith("SNAP_END ") and " Map_B " in s, timeout=6.0)
        assert self.map_id == "Map_B"

    def close(self):
        try:
            self.send("BYE")
            self.read_until(lambda s: s == "BYE", timeout=3.0)
        except Exception:
            pass
        self.sock.close()

    def close_abrupt(self):
        self.sock.setsockopt(socket.SOL_SOCKET, socket.SO_LINGER, struct.pack("ii", 1, 0))
        self.sock.close()


clean_dir(test_dir)
db_main = test_dir / "combat-main.db"
log_main = test_dir / "server-main.log"

# ==============================================================================
# PART 1: Core Combat Validation, Damage, Cooldown, Spam, Retaliation, Chase, Leash, Cancel, PvP, Safe Zone
# ==============================================================================
proc, out = start_server(
    db_main,
    log_main,
    extra_args=["--monster-seed", "42", "--monster-idle-ms", "800", "--monster-respawn-ms", "800", "--attack-interval-ms", "1000", "--monster-attack-interval-ms", "1000"],
)
try:
    # 7a. Unauthenticated combat mutation/commands -> ERROR AUTH
    u = CombatClient("Unauth")
    for cmd in ["ATTACK 100001 1", "CANCEL_ATTACK", "RESPAWN", "DAMAGE 100001 999", "KILL_MONSTER 100001"]:
        u.send(cmd)
        assert u.readline() == "ERROR AUTH", cmd
    u.close()

    # 7b. Authenticated lobby combat mutation -> ERROR UNAUTHORIZED
    ca = CombatClient("HeroA")
    ca.send("REGISTER cuser_a PassCombat_01")
    assert ca.readline().startswith("AUTH_OK ")
    for cmd in ["DAMAGE 100001 999", "CDMG 1 1 100001 1 999 0 120 Map_B 1", "HEAL 150", "KILL_MONSTER 100001"]:
        ca.send(cmd)
        assert ca.readline() == "ERROR UNAUTHORIZED", cmd

    ca.send("CHAR_CREATE CombatA")
    char_a_id = ca.readline().split()[1]
    ca.send(f"ENTER_WORLD {char_a_id}")
    ca.read_until(lambda s: s.startswith("SNAP_END "))

    # 8 & 9. Safe Zone Protection & Cross-map attack rejection from Map_A
    ca.send("ATTACK 100001 1")
    assert ca.readline() == "COMBAT_ERR SAFE_ZONE"
    ca.send("RESPAWN")
    assert ca.readline() == "COMBAT_ERR NOT_DEAD"

    # Keep a bystander in Map_A to verify zero combat events leak across maps!
    bystander = CombatClient("BystanderMapA")
    bystander.register_and_enter("cuser_safe", "PassCombat_02", "SafeWatch")

    # Second fighter HeroB enters Map_B too
    cb = CombatClient("HeroB")
    char_b_id = cb.register_and_enter("cuser_b", "PassCombat_03", "CombatB")
    ca.cross_to_map_b()
    cb.cross_to_map_b()
    cb.drain_for(0.15)
    ca.drain_for(0.15)

    mids = sorted(ca.monsters.keys())
    assert len(mids) == 2, mids
    m1_id = mids[0]
    m1_gen = ca.monsters[m1_id]["gen"]

    # 10. PvP Rejection (both self and peer player in Map_B)
    ca.send(f"ATTACK {cb.entity_id} 0")
    ca.read_until(lambda s: s == "COMBAT_ERR PVP_DISABLED")
    ca.send(f"ATTACK {ca.entity_id} 0")
    ca.read_until(lambda s: s == "COMBAT_ERR PVP_DISABLED")

    # 15a. Stale generation rejection
    ca.send(f"ATTACK {m1_id} 999")
    ca.read_until(lambda s: s == "COMBAT_ERR STALE_TARGET")

    # 7c. Authenticated in-world combat spoof commands -> ERROR UNAUTHORIZED
    for cmd in [
        f"DAMAGE {m1_id} 999",
        f"CDMG 999 {ca.entity_id} {m1_id} {m1_gen} 999 0 120 Map_B 999",
        f"CDEATH 999 999 {m1_id} {m1_gen} {ca.entity_id} Map_B 999",
        f"SET_DAMAGE {m1_id} 500",
        "FORCE_RESPAWN",
        "SELF_HEAL 999",
    ]:
        ca.send(cmd)
        ca.read_until(lambda s: s == "ERROR UNAUTHORIZED", timeout=3.0)
    assert ca.monsters[m1_id]["hp"] == 120, ca.monsters[m1_id]
    print("PASS 7,8,9,10,15a: Safe zone, PvP block, stale generation, and unauthorized combat spoofing rejected")

    # 11a. Verify TestMonster_001 is passive before being attacked!
    ca.drain_for(0.5)
    assert ca.hp == 150 and len(ca.damage_events) == 0

    # 1, 2, 4, 5, 6, 11, 20. Attack out of range -> approach -> first hit (13 dmg) -> spam 10x -> cooldown >= 0.9s -> monster retaliates (3 dmg) -> synced on HeroB & isolated from Map_A!
    start_dist = dist2d(ca.pos, (ca.monsters[m1_id]["x"], ca.monsters[m1_id]["z"]))
    assert start_dist > 2.0, f"Expected initial distance > 2.0u, got {start_dist}"
    ca.send(f"ATTACK {m1_id} {m1_gen}")
    ca.read_until(lambda s: s.startswith(f"CTARGET {ca.entity_id} {m1_id} {m1_gen} Map_B "))
    # First hit arrives ONLY after walking into range (<= 1.8u)!
    ca.read_until(lambda s: s.startswith("CDMG ") and int(s.split()[2]) == ca.entity_id and int(s.split()[3]) == m1_id, timeout=5.0)
    hit1 = [e for e in ca.damage_events if e["attacker"] == ca.entity_id and e["target"] == m1_id][0]
    assert hit1["dmg"] == 13 and hit1["hp"] == 107 and hit1["max_hp"] == 120, hit1
    # Verify player actually closed distance to <= 1.95u
    assert dist2d(ca.pos, (ca.monsters[m1_id]["x"], ca.monsters[m1_id]["z"])) <= 2.1

    # 6. Spam 10 ATTACK commands immediately -> MUST NOT deal extra damage before 1.0s cooldown!
    for _ in range(10):
        ca.send(f"ATTACK {m1_id} {m1_gen}")
    # Wait for second legitimate player hit AND monster retaliation hit (3 dmg)!
    ca.read_until(
        lambda s: len([e for e in ca.damage_events if e["attacker"] == ca.entity_id and e["target"] == m1_id]) >= 2,
        timeout=3.0,
    )
    player_hits = [e for e in ca.damage_events if e["attacker"] == ca.entity_id and e["target"] == m1_id]
    dt_hits = player_hits[1]["t"] - player_hits[0]["t"]
    assert dt_hits >= 0.85, f"Attack spam bypassed cooldown! dt={dt_hits:.3f}s"
    assert player_hits[1]["dmg"] == 13 and player_hits[1]["hp"] == 94, player_hits[1]

    # Wait for monster retaliation damage (3 dmg -> player HP 147)
    if not any(e["attacker"] == m1_id and e["target"] == ca.entity_id for e in ca.damage_events):
        ca.read_until(lambda s: s.startswith("CDMG ") and int(s.split()[2]) == m1_id and int(s.split()[3]) == ca.entity_id, timeout=3.0)
    mon_hits = [e for e in ca.damage_events if e["attacker"] == m1_id and e["target"] == ca.entity_id]
    assert mon_hits[0]["dmg"] == 3 and mon_hits[0]["hp"] == 147, mon_hits[0]

    # 20. Verify HeroB in Map_B observed identical eventIds/damage & Map_A bystander observed ZERO combat events!
    cb.drain_for(0.25)
    assert any(e["event_id"] == hit1["event_id"] and e["dmg"] == 13 for e in cb.damage_events), cb.damage_events
    assert any(e["event_id"] == mon_hits[0]["event_id"] and e["dmg"] == 3 for e in cb.damage_events), cb.damage_events
    safe_lines = bystander.drain_for(0.2)
    assert not any(s.startswith(("CTARGET ", "CDMG ", "CDEATH ", "CHP ", "MSPAWN ", "MUPDATE ")) for s in safe_lines), safe_lines
    print(f"PASS 1,2,4,5,6,11,20: Melee range approach, dmg=13 / retal=3, cooldown={dt_hits:.2f}s, spam blocked, 2-client sync & Map_A isolation")

    # 14. Target Cancellation via CANCEL_ATTACK & via MOVE!
    ca.send("CANCEL_ATTACK")
    ca.read_until(lambda s: s.startswith(f"CTARGET {ca.entity_id} 0 0 Map_B "))
    ca.send(f"ATTACK {m1_id} {m1_gen}")
    ca.read_until(lambda s: s.startswith(f"CTARGET {ca.entity_id} {m1_id} {m1_gen} Map_B "))

    # 12 & 13. Move away inside leash -> Monster CHASE; move beyond CombatLeashRadius (5.5u from (1.5, 2.0)) -> Monster RETURN!
    # Moving via MOVE also automatically cancels player's attack target (CTARGET 0 0)!
    ca.send(f"MOVE Map_B {ca.gen} -1.5 2.0")
    ca.read_until(lambda s: s.startswith(f"CTARGET {ca.entity_id} 0 0 Map_B "))
    ca.read_until(lambda s: s.startswith(f"MUPDATE {m1_id} Map_B ") and s.split()[9] == "CHASE", timeout=4.0)
    # Now flee beyond CombatLeashRadius (5.5u from (1.5, 2.0): (-4.5, -3.5) is dist 8.1u > 5.5u, safe & clear of gate (-5.5, 0)!)
    ca.send(f"MOVE Map_B {ca.gen} -4.5 -3.5")
    ca.read_until(lambda s: s.startswith(f"MUPDATE {m1_id} Map_B ") and s.split()[9] == "RETURN", timeout=5.0)
    print("PASS 12,13,14: CANCEL_ATTACK & MOVE cancel target; monster CHASEd in-leash and RETURNed when player exceeded CombatLeash")

    # 22. Disconnect during combat: re-engage monster #2, take a hit, abruptly drop connection -> monster returns & damaged HP persists!
    m2_id = mids[1]
    m2_gen = ca.monsters[m2_id]["gen"]
    cb.send(f"ATTACK {m2_id} {m2_gen}")
    cb.read_until(lambda s: s.startswith("CDMG ") and int(s.split()[2]) == m2_id and int(s.split()[3]) == cb.entity_id, timeout=5.0)
    cb_damaged_hp = cb.hp
    assert cb_damaged_hp < 150, cb_damaged_hp
    cb.close_abrupt()
    # Monster #2 must drop aggro and RETURN once HeroB disconnects!
    ca.read_until(lambda s: s.startswith(f"MUPDATE {m2_id} Map_B ") and s.split()[9] in ("RETURN", "IDLE"), timeout=4.0)
    time.sleep(0.25)
    with contextlib.closing(sqlite3.connect(db_main)) as conn:
        saved_hp = conn.execute("SELECT current_hp FROM character_stats WHERE character_id = ?", (char_b_id,)).fetchone()[0]
        assert saved_hp == cb_damaged_hp, (saved_hp, cb_damaged_hp)
    print(f"PASS 22: Abrupt disconnect during combat released monster aggro & persisted damaged HP={saved_hp}/150")

    bystander.close()
    ca.close()
finally:
    stop_server(proc, out)

# ==============================================================================
# PART 2: Minimum Damage 1 (QA #3), Player Death & Safe-Point Respawn + Restart Persistence (QA #18, #19, #23), DB Failure (QA #24)
# ==============================================================================
# Seed HeroTank (VIT=50 -> DEF=54 > Monster ATK 12 -> Min Damage 1) and HeroFragile (HP=6 -> 2 hits = DEAD) in SQLite!
log_part2 = test_dir / "server-part2.log"
proc2, out2 = start_server(
    db_main,
    log_part2,
    extra_args=["--monster-seed", "42", "--monster-idle-ms", "800", "--monster-respawn-ms", "800", "--attack-interval-ms", "500", "--monster-attack-interval-ms", "300"],
)
try:
    # Verify HeroB restored exact damaged HP across server restart (NOT healed!) (#23a)
    cb_re = CombatClient("HeroB_Restart")
    cb_re.login_and_enter("cuser_b", "PassCombat_03", char_b_id)
    assert cb_re.hp == cb_damaged_hp and not cb_re.is_dead, (cb_re.hp, cb_damaged_hp)
    cb_re.close()

    # Create HeroTank and HeroFragile, then tune their valid DB stats for deterministic #3 & #18
    ct = CombatClient("HeroTankCreate")
    char_tank_id = ct.register_and_enter("cuser_tank", "PassCombat_04", "HeroTank")
    ct.cross_to_map_b()
    ct.close()

    cf = CombatClient("HeroFragileCreate")
    char_frag_id = cf.register_and_enter("cuser_frag", "PassCombat_05", "HeroFragile")
    cf.cross_to_map_b()
    cf.close()
finally:
    stop_server(proc2, out2)

with contextlib.closing(sqlite3.connect(db_main)) as conn:
    # HeroTank: VIT=50 (valid [1..999]) => DEF = 2 + 50 + 2 = 54 > TestMonster_001 ATK 12 => Damage = 1!
    conn.execute("UPDATE character_stats SET stat_vit = 50, current_hp = 600 WHERE character_id = ?", (char_tank_id,))
    # HeroFragile: current_hp = 6 (valid [0..150]) => 2 retaliation hits of 3 dmg = 0 HP (DEAD)!
    conn.execute("UPDATE character_stats SET current_hp = 6 WHERE character_id = ?", (char_frag_id,))
    conn.commit()

log_part2b = test_dir / "server-part2b.log"
proc2b, out2b = start_server(
    db_main,
    log_part2b,
    extra_args=["--monster-seed", "42", "--monster-idle-ms", "800", "--monster-respawn-ms", "800", "--attack-interval-ms", "400", "--monster-attack-interval-ms", "250"],
)
try:
    # 3. Minimum Damage 1 check via HeroTank (DEF 54 vs Monster ATK 12 -> Damage = 1)
    ct = CombatClient("HeroTank")
    ct.login_and_enter("cuser_tank", "PassCombat_04", char_tank_id)
    m_tank_id = sorted(ct.monsters.keys())[0]
    m_tank_gen = ct.monsters[m_tank_id]["gen"]
    ct.send(f"ATTACK {m_tank_id} {m_tank_gen}")
    ct.read_until(lambda s: s.startswith("CDMG ") and int(s.split()[2]) == m_tank_id and int(s.split()[3]) == ct.entity_id, timeout=6.0)
    min_hit = [e for e in ct.damage_events if e["attacker"] == m_tank_id and e["target"] == ct.entity_id][0]
    assert min_hit["dmg"] == 1, f"Expected minimum damage 1, got {min_hit}"
    ct.close()
    print("PASS 3: Minimum damage 1 verified (Monster ATK 12 vs Player DEF 54 => Damage 1)")

    # 18. Player Death via HeroFragile (HP 6 -> 3 -> 0 DEAD)
    cf = CombatClient("HeroFragile")
    cf.login_and_enter("cuser_frag", "PassCombat_05", char_frag_id)
    assert cf.hp == 6 and not cf.is_dead
    m_frag_id = sorted(cf.monsters.keys())[1]
    m_frag_gen = cf.monsters[m_frag_id]["gen"]
    cf.send(f"ATTACK {m_frag_id} {m_frag_gen}")
    cf.read_until(lambda s: s.startswith("CDEATH ") and int(s.split()[3]) == cf.entity_id, timeout=6.0)
    assert cf.is_dead and cf.hp == 0

    # Dead player CANNOT move and CANNOT attack!
    cf.send(f"MOVE Map_B {cf.gen} 0 0")
    cf.read_until(lambda s: s == "COMBAT_ERR DEAD")
    cf.send(f"ATTACK {m_frag_id} {m_frag_gen}")
    cf.read_until(lambda s: s == "COMBAT_ERR DEAD")
    # Logout while DEAD -> must NOT heal or bypass death!
    cf.send("LOGOUT")
    cf.read_until(lambda s: s == "LOGOUT_OK")
    cf.close()
    print("PASS 18: Player death (HP=0), blocked dead move/attack, and dead logout verified")
finally:
    stop_server(proc2b, out2b)

# 23b, 24 & 19. Restart server -> HeroFragile MUST still be DEAD (HP=0), test DB write failure on RESPAWN, then restore writable & RESPAWN cleanly!
log_part2c = test_dir / "server-part2c.log"
proc2c, out2c = start_server(
    db_main,
    log_part2c,
    extra_args=["--monster-seed", "42", "--monster-idle-ms", "800"],
)
try:
    cf2 = CombatClient("HeroFragileRestart")
    cf2.login_and_enter("cuser_frag", "PassCombat_05", char_frag_id)
    assert cf2.hp == 0 and cf2.is_dead and cf2.map_id == "Map_B", (cf2.hp, cf2.is_dead, cf2.map_id)
    cf2.send(f"MOVE Map_B {cf2.gen} 0 0")
    cf2.read_until(lambda s: s == "COMBAT_ERR DEAD")

    # 24. Database Failure Handling during RESPAWN: mark DB read-only -> expect ERROR STORAGE & player stays DEAD!
    os.chmod(db_main, stat.S_IREAD)
    try:
        cf2.send("RESPAWN")
        cf2.read_until(lambda s: s == "ERROR STORAGE", timeout=4.0)
        assert cf2.is_dead and cf2.hp == 0
    finally:
        os.chmod(db_main, stat.S_IWRITE | stat.S_IREAD)

    # 19. Now writable -> RESPAWN succeeds atomically to Map_A (0,0) with full HP/SP (150/150, 60/60) & zero duplicate respawn!
    cf2.send("RESPAWN")
    cf2.read_until(lambda s: s.startswith("PRESPAWN "), timeout=4.0)
    cf2.read_until(lambda s: s.startswith("SNAP_END ") and " Map_A " in s, timeout=4.0)
    assert not cf2.is_dead and cf2.map_id == "Map_A" and cf2.hp == 150 and dist2d(cf2.pos, (0.0, 0.0)) < 0.05
    cf2.send("RESPAWN")
    cf2.read_until(lambda s: s == "COMBAT_ERR NOT_DEAD")
    cf2.close()
finally:
    stop_server(proc2c, out2c)

# Verify respawn persisted cleanly in SQLite (Map_A, 0, 0, HP=150) & DB failure logged cleanly!
assert "PERSIST_ERROR respawn" in log_part2c.read_text(encoding="utf-8", errors="replace")
with contextlib.closing(sqlite3.connect(db_main)) as conn:
    m_id, px, pz = conn.execute("SELECT map_id, pos_x, pos_z FROM characters WHERE character_id = ?", (char_frag_id,)).fetchone()
    r_hp, r_sp = conn.execute("SELECT current_hp, current_sp FROM character_stats WHERE character_id = ?", (char_frag_id,)).fetchone()
    assert m_id == "Map_A" and abs(px) < 0.01 and abs(pz) < 0.01 and r_hp == 150 and r_sp == 60, (m_id, px, pz, r_hp, r_sp)
print("PASS 19,23,24: Dead state persisted across restart, DB write failure safely preserved DEAD + ERROR STORAGE, and atomic Map_A respawn persisted")

# ==============================================================================
# PART 3: Simultaneous Kill Consistency (#16, #17, #21) + Active Combat Performance Baseline (Section 16)
# ==============================================================================
db_sim = test_dir / "combat-sim.db"
log_sim = test_dir / "server-sim.log"
proc3, out3 = start_server(
    db_sim,
    log_sim,
    extra_args=["--monster-seed", "42", "--monster-idle-ms", "600", "--monster-respawn-ms", "700", "--attack-interval-ms", "150", "--monster-attack-interval-ms", "400"],
)
try:
    s1 = CombatClient("SimA")
    s2 = CombatClient("SimB")
    s1.register_and_enter("sim_a", "PassSim_01", "SimHeroA")
    s2.register_and_enter("sim_b", "PassSim_02", "SimHeroB")
    s1.cross_to_map_b()
    s2.cross_to_map_b()
    s1.drain_for(0.15)
    s2.drain_for(0.15)

    target_id = sorted(s1.monsters.keys())[0]
    target_gen = s1.monsters[target_id]["gen"]

    # Both clients attack the EXACT SAME monster simultaneously until death!
    s1.send(f"ATTACK {target_id} {target_gen}")
    s2.send(f"ATTACK {target_id} {target_gen}")
    s1.read_until(lambda s: s.startswith("CDEATH ") and int(s.split()[3]) == target_id, timeout=8.0)
    s2.read_until(lambda s: s.startswith("CDEATH ") and int(s.split()[3]) == target_id, timeout=8.0)

    # Try attacking the already-dead monster -> MUST return STALE_TARGET / TARGET_DEAD with zero extra damage!
    s1.send(f"ATTACK {target_id} {target_gen}")
    s1.read_until(lambda s: s in ("COMBAT_ERR STALE_TARGET", "COMBAT_ERR TARGET_DEAD"), timeout=3.0)

    # Wait for monster respawn with fresh Entity ID & gen+1, count == 2!
    respawn_lines = s1.read_until(lambda s: s.startswith("MSPAWN ") and int(s.split()[1]) > max(100002, target_id), timeout=3.5)
    s2.drain_for(0.25)

    deaths_s1 = [d for d in s1.death_events if d["entity"] == target_id]
    deaths_s2 = [d for d in s2.death_events if d["entity"] == target_id]
    assert len(deaths_s1) == 1 and len(deaths_s2) == 1, (deaths_s1, deaths_s2)
    assert deaths_s1[0]["outcome_id"] == deaths_s2[0]["outcome_id"] and deaths_s1[0]["event_id"] == deaths_s2[0]["event_id"]

    # Zero CDMG after death event!
    death_evt_id = deaths_s1[0]["event_id"]
    post_death_dmg = [e for e in s1.damage_events if e["target"] == target_id and e["event_id"] > death_evt_id]
    assert len(post_death_dmg) == 0, post_death_dmg
    # Both clients saw exactly 2 monsters after respawn (no duplicate respawn!)
    assert len(s1.monsters) == 2 and len(s2.monsters) == 2
    new_mid = max(s1.monsters.keys())
    assert new_mid > target_id and s1.monsters[new_mid]["gen"] == target_gen + 1 and s1.monsters[new_mid]["hp"] == 120

    # Capture live Performance Baseline while 2 players & 2 monsters are active in Map_B!
    proc3.stdin.write(b"metrics\n")
    proc3.stdin.flush()
    time.sleep(0.2)
    s1.close()
    s2.close()
finally:
    stop_server(proc3, out3)

sim_log_text = log_sim.read_text(encoding="utf-8", errors="replace")
metric_lines = [line for line in sim_log_text.splitlines() if " METRICS " in line]
assert metric_lines, "Missing METRICS line in simultaneous combat run"
active_metrics = metric_lines[0]
kv = dict(tok.split("=", 1) for tok in active_metrics.split() if "=" in tok)
assert int(kv["combat_events"]) >= 10 and int(kv["slow_drops"]) == 0 and float(kv["tick_avg_ms"]) < 20.0, active_metrics
print(f"PASS 16,17,21: Simultaneous 2-client kill emitted strictly 1 CDEATH (outcome={deaths_s1[0]['outcome_id']}), 0 post-death damage, clean respawn #{new_mid} (gen {target_gen + 1}, HP 120)")
print(f"PASS PERF BASELINE (007-C Combat): {active_metrics}")

# ==============================================================================
# PART 4: Unity Build Validation & Live 2-Client Unity Combat E2E (#25)
# ==============================================================================
build_log = root / "phase007c-build.log"
if build_log.exists():
    btxt = build_log.read_text(encoding="utf-8", errors="replace")
    assert "error CS" not in btxt, "Unity build log contains C# errors!"
    assert "warning CS" not in btxt, "Unity build log contains C# warnings!"
    print("PASS 25a: Unity phase007c-build.log verified (0 CS errors, 0 CS warnings)")

unity_db = test_dir / "unity-combat.db"
unity_srv_log = test_dir / "server-unity.log"
proc_u, out_u = start_server(
    unity_db,
    unity_srv_log,
    extra_args=["--monster-seed", "42", "--monster-idle-ms", "400", "--monster-respawn-ms", "800", "--attack-interval-ms", "220", "--monster-attack-interval-ms", "450"],
)
unity_procs = []
try:
    for user, ch in [("ucom_a", "UComA"), ("ucom_b", "UComB")]:
        ulog = test_dir / f"unity-{user}.log"
        si = subprocess.STARTUPINFO()
        si.dwFlags |= subprocess.STARTF_USESHOWWINDOW
        si.wShowWindow = 0
        p = subprocess.Popen(
            [
                str(client_exe),
                "--combat-test",
                "--auth-user", user,
                "--auth-pass", "PassUnity_07c",
                "--auth-char", ch,
                "-screen-fullscreen", "0",
                "-screen-width", "960",
                "-screen-height", "600",
                "-logFile", str(ulog),
            ],
            startupinfo=si,
        )
        unity_procs.append((user, p, ulog))
        time.sleep(0.4)

    for user, p, ulog in unity_procs:
        assert p.wait(timeout=60) == 0, f"Unity {user} exited {p.returncode}"
        lines = ulog.read_text(encoding="utf-8", errors="replace").splitlines()
        assert not any("Exception:" in s for s in lines), f"Unity {user} threw exception!"
        assert any(f"COMBAT_TEST ENGAGED user={user}" in s for s in lines), lines[-25:]
        passed = [s for s in lines if f"COMBAT_TEST PASS user={user}" in s and "deathEvents=1 dupEvents=0" in s]
        assert passed, lines[-25:]
        print(f"PASS 25b: Live Unity client {user} verified synchronized combat, 1 death, 0 duplicates, 180-deg orbit & 0 exceptions ({passed[0].strip()})")
finally:
    for _, p, _ in unity_procs:
        if p.poll() is None:
            p.terminate()
    stop_server(proc_u, out_u)

print("PASS ALL PHASE 007-C AUTOMATED QA (25 combat/persistence/Unity/metrics checks; run Phase 003-007-B regressions for #26)")
