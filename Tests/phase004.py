"""Loopback server validation and two real Unity player round trips."""
import socket
import subprocess
import time
from pathlib import Path

root = Path(__file__).resolve().parents[1] / "Builds"
addr = ("127.0.0.1", 47777)
log = root / "world-server.log"
with socket.socket() as check:
    check.bind(addr)
with log.open("w") as out:
    server = subprocess.Popen([root / "Server/EternalServer.exe", "--allow-legacy-unauth", "--db", str(root / "test-phase004.db")], stdin=subprocess.PIPE,
                              stdout=out, stderr=subprocess.STDOUT, creationflags=subprocess.CREATE_NO_WINDOW)
players = []
try:
    for _ in range(100):
        if "LISTEN" in log.read_text():
            break
        time.sleep(.1)
    assert server.poll() is None
    with socket.create_connection(addr, timeout=4) as sock, sock.makefile("rb") as stream:
        def query(command):
            sock.sendall((command + "\n").encode())
            return stream.readline().decode().strip()
        assert query("HELLO 1").startswith("WELCOME ")
        origin = query("STATE")
        assert origin == "POS Map_A 0 0.0000 0.0000"
        for request in ("Map_B 0 1 1", "unknown 0 1 1", "Map_A 0 7 0",
                        "Map_A 0 0 -6", "Map_A 0 NaN 0", "Map_A 0 Infinity 0", "Map_A 1 1 0"):
            assert query("MOVE " + request) == "ERROR MOVE"
            assert query("STATE") == origin
        start = time.perf_counter()
        assert query("MOVE Map_A 0 4.5 0") == origin
        time.sleep(.2)
        x = float(query("STATE").split()[3])
        elapsed = time.perf_counter()-start
        assert 0 < x <= 5*elapsed+.001, (x, elapsed)
        print("distance/seconds", x, elapsed)
        time.sleep(.8)
        dest = query("STATE")
        assert dest == "POS Map_B 1 -2.0000 0.0000"
        assert query("MOVE Map_A 0 4.5 0") == "ERROR MOVE"
        time.sleep(.4)
        assert query("STATE") == dest
        assert query("BYE") == "BYE"
        print("PASS spawn, speed, boundary, invalid map, stale move, stable arrival", x)
    with socket.create_connection(addr, timeout=4) as sock:
        sock.sendall(b"HELLO 1\nTRANSFER Map_B\n")
        with sock.makefile("rb") as stream:
            assert stream.readline().startswith(b"WELCOME ")
            assert stream.readline() == b"ERROR INVALID\n"
    ids = set()
    for i in range(2):
        path = root / f"world-player{i}.log"
        startup = subprocess.STARTUPINFO()
        startup.dwFlags |= subprocess.STARTF_USESHOWWINDOW
        startup.wShowWindow = 0
        p = subprocess.Popen([root / "Client/Eternal.exe","--world-test","-screen-fullscreen","0",
                              "-screen-width","1024","-screen-height","640","-logFile",path], startupinfo=startup)
        players.append((p,path))
        time.sleep(.4)
    for p,path in players:
        assert p.wait(timeout=70)==0
        lines = path.read_text(errors="replace").splitlines()
        assert not any("Exception:" in s for s in lines)
        sessions = [s.split()[-1] for s in lines if s.startswith("Network Connected ")]
        assert len(sessions)==1
        ids.add(sessions[0])
        assert sum(s.startswith("Orbit 180 ray") for s in lines)==20
        assert any(s.startswith("WORLD PASS") and "sprites=1" in s for s in lines)
        positions = [s.split()[2:4] for s in lines if s.startswith("World POS")]
        assert positions == [["Map_A" if i%2==0 else "Map_B",str(i)] for i in range(21)]
        assert sum("TRANSFER "+sessions[0] in s for s in log.read_text().splitlines())==20
        print("PASS",p.pid,"10 round trips, rotated ground ray, single session and sprite")
    assert len(ids)==2 and "active=2" in log.read_text()
finally:
    for p,_ in players:
        if p.poll() is None:
            p.terminate()
    if server.poll() is None:
        server.stdin.write(b"stop\n")
        server.stdin.flush()
        server.wait(timeout=10)
assert "STOP active=0" in log.read_text()
