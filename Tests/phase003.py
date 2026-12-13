"""Run after publishing both Windows programs. Logs stay in ignored Builds."""
import re
import socket
import subprocess
from pathlib import Path

root = Path(__file__).resolve().parents[1] / "Builds"
address = ("127.0.0.1", 47777)
server = root / "Server/EternalServer.exe"
client = root / "Client/Eternal.exe"
log = root / "server.log"
flags = subprocess.CREATE_NO_WINDOW
with socket.socket() as probe:
    probe.bind(address)
with log.open("w") as out:
    proc = subprocess.Popen([server, "--db", str(root / "test-phase003.db")], stdin=subprocess.PIPE, stdout=out,
                            stderr=subprocess.STDOUT, creationflags=flags)
players = []
try:
    import time
    for _ in range(100):
        if "LISTEN" in log.read_text():
            break
        assert proc.poll() is None
        time.sleep(.1)
    assert "LISTEN 127.0.0.1:47777" in log.read_text()
    for payload, expected in [(b"HELLO 2\n", b"VERSION"), (b"BAD\n", b"INVALID"),
                              (b"\xff\n", b"INVALID"), (b"x"*257, b"SIZE"), (b"", b"TIMEOUT")]:
        with socket.create_connection(address, timeout=9) as s:
            s.sendall(payload)
            assert s.makefile("rb").readline() == b"ERROR " + expected + b"\n"
            print("PASS reject", expected.decode())
    with socket.create_connection(address, timeout=8) as s:
        s.sendall(b"HELLO 1\nBAD\n")
        f = s.makefile("rb")
        assert f.readline().startswith(b"WELCOME ")
        assert f.readline() == b"ERROR INVALID\n"
        f.close()
    for i in range(2):
        path = root / f"player{i}.log"
        startup = subprocess.STARTUPINFO()
        startup.dwFlags |= subprocess.STARTF_USESHOWWINDOW
        startup.wShowWindow = 0
        player = subprocess.Popen([client, "--session-test", "-screen-fullscreen", "0",
                                   "-screen-width", "800", "-screen-height", "450",
                                   "-logFile", path], startupinfo=startup)
        players.append((player, path))
    ids = []
    for player, path in players:
        assert player.wait(timeout=90) == 0
        text = path.read_text(errors="replace")
        found = re.findall(r"Network Connected ([0-9a-f]{32})", text)
        assert len(found) == 2
        for phase in ("PONG", "Disconnected"):
            assert re.findall("Network " + phase + r" ([0-9a-f]{32})", text) == found
        ids.extend(found)
        print("PASS player", player.pid, found)
    assert len(set(ids)) == 4 and "active=2" in log.read_text()
finally:
    if proc.poll() is None:
        proc.stdin.write(b"stop\n")
        proc.stdin.flush()
        proc.wait(timeout=10)
    for player, _ in players:
        if player.poll() is None:
            player.terminate()
assert proc.returncode == 0 and "STOP active=0" in log.read_text()
print("PASS simultaneous sessions, reconnect, shutdown")
