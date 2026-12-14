"""Shared loopback test server and client for the combat and progression suites."""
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
    args = [str(server_exe), "--db", str(db_path), "--port", str(addr[1])]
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
        self.sp = 60
        self.max_sp = 60
        self.level = 1
        self.exp = 0
        self.is_dead = False
        self.remotes = {}
        self.staged_remotes = {}
        self.despawn_events = []
        self.exp_events = []
        self.monsters = {}
        self.loot = {}
        self.in_snap = False
        self.staged_monsters = {}
        self.staged_loot = {}
        self.damage_events = []
        self.death_events = []
        self.target_events = []
        self.loot_spawn_events = []
        self.loot_despawn_events = []
        self.inventory_capacity = 20
        self.inventory_rev = 0
        self.inv_rev_monotonic = True
        self.inventory = {}
        self.inv_snapshot_count = 0
        self.in_inv = False
        self.staged_inventory = {}
        self.staged_inv_cap = 20
        self.staged_inv_rev = 0
        self.pickup_ok_events = []
        self.pickup_err_events = []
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
            self.remotes.clear()
            self.monsters.clear()
            self.loot.clear()
        elif cmd == "STATS":
            self.level = int(p[3])
            self.hp = int(p[4])
            self.max_hp = int(p[5])
            self.sp = int(p[6])
            self.max_sp = int(p[7])
            self.is_dead = self.hp <= 0
        elif cmd == "EXP":
            self.level = int(p[2])
            self.exp = int(p[3])
            self.exp_events.append({
                "cid": p[1], "level": int(p[2]), "exp": int(p[3]),
                "req": int(p[4]), "gain": int(p[5]), "levels": int(p[6])
            })
        elif cmd == "SNAP_BEGIN":
            self.in_snap = True
            self.staged_remotes.clear()
            self.staged_monsters.clear()
            self.staged_loot.clear()
        elif cmd == "SPAWN":
            eid = int(p[1])
            if eid != self.entity_id:
                rem = {"id": eid, "tag": p[2], "map": p[3], "x": float(p[4]), "z": float(p[5])}
                if self.in_snap:
                    self.staged_remotes[eid] = rem
                else:
                    self.remotes[eid] = rem
        elif cmd == "UPDATE":
            eid = int(p[1])
            if eid in self.remotes:
                self.remotes[eid].update({"map": p[2], "x": float(p[3]), "z": float(p[4])})
        elif cmd == "DESPAWN":
            eid = int(p[1])
            self.remotes.pop(eid, None)
            self.staged_remotes.pop(eid, None)
            self.despawn_events.append({"id": eid, "map": p[2], "reason": p[3], "tick": int(p[4])})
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
            self.remotes = dict(self.staged_remotes)
            self.staged_remotes.clear()
            self.monsters = dict(self.staged_monsters)
            self.staged_monsters.clear()
            self.loot = dict(self.staged_loot)
            self.staged_loot.clear()
        elif cmd == "LSPAWN":
            item = {
                "id": p[1], "item": p[2], "name": p[3], "qty": int(p[4]),
                "map": p[5], "x": float(p[6]), "z": float(p[7]),
                "owner_id": p[8], "owner_name": p[9],
                "is_public": p[10] == "1",
                "protect_ms": int(p[11]), "remaining_ms": int(p[12]),
                "seq": int(p[13]),
            }
            self.loot_spawn_events.append(item)
            (self.staged_loot if self.in_snap else self.loot)[item["id"]] = item
        elif cmd == "LPUBLIC":
            evt = {"id": p[1], "map": p[2], "remaining_ms": int(p[3]), "seq": int(p[4])}
            self.loot_public_events = getattr(self, "loot_public_events", [])
            self.loot_public_events.append(evt)
            target_dict = self.staged_loot if self.in_snap else self.loot
            if evt["id"] in target_dict:
                target_dict[evt["id"]]["is_public"] = True
                target_dict[evt["id"]]["protect_ms"] = 0
                target_dict[evt["id"]]["remaining_ms"] = evt["remaining_ms"]
        elif cmd == "LDESPAWN":
            evt = {"id": p[1], "map": p[2], "reason": p[3], "seq": int(p[4])}
            self.loot_despawn_events.append(evt)
            self.loot.pop(evt["id"], None)
            if self.in_snap:
                self.staged_loot.pop(evt["id"], None)
        elif cmd == "INVENTORY_BEGIN":
            self.in_inv = True
            self.staged_inv_cap = int(p[2])
            self.staged_inv_rev = int(p[3])
            self.staged_inventory = {}
        elif cmd == "INVENTORY_ITEM" and self.in_inv:
            slot_idx = int(p[1])
            self.staged_inventory[slot_idx] = {
                "slot": slot_idx,
                "item": p[2],
                "qty": int(p[3]),
                "instance": p[4],
            }
        elif cmd == "INVENTORY_END" and self.in_inv:
            self.in_inv = False
            new_rev = int(p[2])
            if new_rev < self.inventory_rev:
                self.inv_rev_monotonic = False
            self.inventory_capacity = self.staged_inv_cap
            self.inventory_rev = new_rev
            self.inventory = dict(self.staged_inventory)
            self.inv_snapshot_count += 1
        elif cmd == "INVENTORY_DELTA":
            rev = int(p[2])
            if rev < self.inventory_rev:
                self.inv_rev_monotonic = False
            slot_idx = int(p[3])
            item_id = p[4]
            qty = int(p[5])
            inst_id = p[6]
            self.inventory_rev = rev
            if qty <= 0:
                self.inventory.pop(slot_idx, None)
            else:
                self.inventory[slot_idx] = {
                    "slot": slot_idx,
                    "item": item_id,
                    "qty": qty,
                    "instance": inst_id,
                }
        elif cmd == "PICKUP_OK":
            self.pickup_ok_events.append({
                "loot_id": p[1],
                "req_id": p[2],
                "item": p[3],
                "qty": int(p[4]),
                "rev": int(p[5]),
            })
        elif cmd == "PICKUP_ERR":
            self.pickup_err_events.append({
                "code": p[1],
                "loot_id": p[2],
                "req_id": p[3],
            })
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
                self.sp = int(p[9])
                self.max_sp = int(p[10])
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

    def drain_available(self):
        lines = []
        self.sock.setblocking(False)
        try:
            while True:
                if b"\n" in self.buf:
                    raw, self.buf = self.buf.split(b"\n", 1)
                    line = raw.decode("ascii")
                    self._apply(line)
                    lines.append(line)
                    continue
                try:
                    chunk = self.sock.recv(8192)
                except (BlockingIOError, InterruptedError):
                    break
                if not chunk:
                    break
                self.buf.extend(chunk)
        finally:
            self.sock.settimeout(5)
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
