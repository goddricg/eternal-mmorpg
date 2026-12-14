"""Check F8 via Unity keyboard events and compare actual Windows player pixels."""
from pathlib import Path
import re
import shutil
import subprocess
import tempfile
import time
from PIL import Image, ImageChops, ImageStat
import combat_fixture as fx

fx.addr = ("127.0.0.1", 47812)
market = fx.root / "Market"
folder = Path(tempfile.mkdtemp(dir=fx.root, prefix="f8-"))
print(folder, flush=True)
server, handle = fx.start_server(folder/"qa.db", folder/"server.log", ["--market-slice"])
start = time.time()
try:
    subprocess.run([market/"EternalMarket.exe", "--port", str(fx.addr[1]), "--sprite-f8",
                    "-screen-width", "1920", "-screen-height", "1080", "-screen-fullscreen", "0",
                    "-logFile", folder/"player.log"], timeout=90, check=True)
finally:
    fx.stop_server(server, handle)

log = (folder/"player.log").read_text(encoding="utf8", errors="replace")
assert not re.search(r"Exception:|Assertion failed|Shader error|ADVENTURE_FAIL", log), folder
assert "F8_REVIEW PASS" in log


def capture(name, step):
    path = market / (name + ".png")
    assert path.stat().st_mtime >= start, path
    shutil.copyfile(path, folder/path.name)
    with Image.open(path) as image:
        assert image.size == (1920, 1080)
        # Fixed camera. Include the full silhouette and feet, exclude status UI.
        bounds = {0: (896, 378, 1024, 640), 5: (870, 300, 1050, 675), -4: (910, 420, 1010, 620)}
        region = image.crop(bounds[step]).convert("RGB")
        assert ImageStat.Stat(region.convert("L")).stddev[0] > 15
        return region


for size in (128, 256, 512):
    assert f"F8_RGBA PASS size={size} pixels={size*size} different=0" in log
    for slot in range(1, 6):
        assert re.search(fr"F8_SLOT size={size} slot={slot} changed=[1-9]", log)
    for mode in ("Point", "Bilinear"):
        for step in (0, 5, -4):
            pair = f"{size}-{mode}-{step}"
            assert "F8_PAIR PASS " + pair in log
            diff = ImageChops.difference(capture(pair+"-off", step), capture(pair+"-on", step))
            assert diff.getbbox() is None, (pair, diff.getbbox(), diff.getextrema())
            print("PASS", pair, "changed pixels=0")

stock = capture("512-Bilinear-0-on", 0)
for slot in range(1, 6):
    diff = ImageChops.difference(stock, capture(f"F8-without-{slot}", 0))
    assert max(high for low, high in diff.getextrema()) > 20, slot
    print("PASS visible change when hiding slot", slot, diff.getbbox())
