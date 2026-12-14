"""Two connections, Windows player + TCP peer, isolated DB, actual runtime captures."""
import os, re, socket, tempfile, subprocess, time, shutil
from pathlib import Path
from PIL import Image, ImageStat
import combat_fixture as fx

adventure = os.getenv("ETERNAL_ADVENTURE_QA")=="1"
review = os.getenv("ETERNAL_MARKET_REVIEW")=="1"
fx.addr = ("127.0.0.1", 47812 if review else 47808)
base = Path(tempfile.mkdtemp(dir=fx.root, prefix="visual008-"))
print(base, flush=True)
server, log = fx.start_server(base/"qa.db",base/"server.log",["--market-slice"])
market = fx.root/("Market-Review" if review else "Market")
try:
    with socket.create_connection(fx.addr,timeout=5) as s:
        s.sendall(b"HELLO 1\nSYNC 1\nMOVE Redweir_MarketSlice 0 2 -2\n")
        start=time.time()
        with subprocess.Popen([market/"EternalMarket.exe","--port",str(fx.addr[1]),"--market-qa",
                               *(["--adventure-qa"] if adventure else []),
                               "-screen-width","1920","-screen-height","1080","-screen-fullscreen","0",
                               "-logFile",base/"player.log"]) as player:
            sent = False
            while player.poll() is None:
                try:
                    player.wait(timeout=1 if adventure else 4)
                except subprocess.TimeoutExpired:
                    if time.time()-start>90:
                        player.kill()
                        raise RuntimeError("QA player timed out")
                    if adventure and not sent and (base/"player.log").exists() and "ADVENTURE_PEER_READY" in (base/"player.log").read_text(errors="replace"):
                        s.sendall(b"MOVE Redweir_MarketSlice 0 -2 -2\n")
                        sent=True
                    s.sendall(b"PING\n")
            assert player.returncode==0
        s.sendall(b"BYE\n")
finally:
    fx.stop_server(server,log)
evidence=(base/"player.log").read_text(encoding="utf-8",errors="replace")
assert "MARKET_ACTORS 2" in evidence and "MARKET_ORBIT PASS" in evidence
motion=re.findall(r"MOTION (\w+) frames=(\d+) stops=(\d+) oldStops=(\d+) mae=([.\d]+) oldMae=([.\d]+)",evidence)
assert len(motion)>=6
n=sum(int(m[1]) for m in motion)
for col in (4,5):
    print("Speed MAE",sum(float(m[col])*int(m[1]) for m in motion)/n)
assert sum(float(m[4])*int(m[1]) for m in motion) < .5*n
assert not any(e in evidence for e in ["Exception:", "Assertion failed", "Did not arrive","mismatch","Shader error"])
assert "MARKET_ZOOM PASS" in evidence
for name in "normal zoom-in zoom-out reset click arrival center left right front behind diagonal sprite overview river crossing lane west".split():
    path=market/(name+".png")
    assert "SHOT "+name+" " in evidence and path.stat().st_mtime>=start
    stat=ImageStat.Stat(Image.open(path).convert("L"))
    assert stat.mean[0]>35 and stat.stddev[0]>15
    shutil.copyfile(path,base/path.name)
for name,expected in [("front","1"),("behind","0.3"),("diagonal","0.3"),("sprite","1")]:
    line=next(v for v in evidence.splitlines() if v.startswith("SHOT "+name+" "))
    assert " alpha="+expected+" " in line,line
print("PASS shots, picks, positions, angles, fading, peer")

if adventure:
    for check in ("CLIPS PASS","STACK PASS","PEER PASS","LOCAL frames=63 idle=True"):
        assert "ADVENTURE_"+check in evidence,check
    for name in ("south-layers","south-idle","peer-walk"):
        path=market/(name+".png")
        assert path.stat().st_mtime>=start
        shutil.copyfile(path,base/path.name)
    print("PASS Adventure clip timing, sockets, neutral stack, fallback, remote and local playback")
