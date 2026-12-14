"""Two connections, Windows player + TCP peer, isolated DB, actual runtime captures."""
import socket, tempfile, subprocess, time, shutil
from pathlib import Path
from PIL import Image, ImageStat
import combat_fixture as fx

fx.addr = ("127.0.0.1", 47808)
base = Path(tempfile.mkdtemp(dir=fx.root, prefix="visual008-"))
print(base, flush=True)
server, log = fx.start_server(base/"qa.db",base/"server.log",["--market-slice"])
market = fx.root/"Market"
try:
    with socket.create_connection(fx.addr,timeout=5) as s:
        s.sendall(b"HELLO 1\nSYNC 1\nMOVE Redweir_MarketSlice 0 2 -2\n")
        start=time.time()
        with subprocess.Popen([market/"EternalMarket.exe","--port","47808","--market-qa",
                               "-screen-width","1920","-screen-height","1080","-screen-fullscreen","0",
                               "-logFile",base/"player.log"]) as player:
            while player.poll() is None:
                try:
                    player.wait(timeout=4)
                except subprocess.TimeoutExpired:
                    if time.time()-start>90:
                        player.kill()
                        raise RuntimeError("QA player timed out")
                    s.sendall(b"PING\n")
            assert player.returncode==0
        s.sendall(b"BYE\n")
finally:
    fx.stop_server(server,log)
evidence=(base/"player.log").read_text(encoding="utf-8",errors="replace")
assert "MARKET_ACTORS 2" in evidence
assert not any(e in evidence for e in ["Exception:", "Assertion failed", "Did not arrive","mismatch","Shader error"])
for name in "arrival center left right front behind diagonal sprite overview river crossing lane west".split():
    path=market/(name+".png")
    assert "SHOT "+name+" " in evidence and path.stat().st_mtime>=start
    stat=ImageStat.Stat(Image.open(path).convert("L"))
    assert stat.mean[0]>35 and stat.stddev[0]>15
    shutil.copyfile(path,base/path.name)
for name,expected in [("front","1"),("behind","0.3"),("diagonal","0.3"),("sprite","1")]:
    line=next(v for v in evidence.splitlines() if v.startswith("SHOT "+name+" "))
    assert " alpha="+expected+" " in line,line
print("PASS shots, picks, positions, angles, fading, peer")
