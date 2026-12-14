"""Run only against the Windows review player. New server and DB per case."""
import os
from pathlib import Path
import re
import shutil
import subprocess
import tempfile
import time
from PIL import Image, ImageStat
import combat_fixture as fx

fx.addr = ("127.0.0.1", 47812)
market = fx.root / "Market"
base = Path(tempfile.mkdtemp(dir=fx.root, prefix="sprites-"))
print(base, flush=True)


def player(folder, role, size):
    args = [market / "EternalMarket.exe", "--port", str(fx.addr[1]), "--sprite-" + role,
            "-screen-width", "1920", "-screen-height", "1080", "-screen-fullscreen", "0",
            "-logFile", folder / (role + ".log")]
    return subprocess.Popen(args, env=dict(os.environ, ETERNAL_SPRITE_SIZE=str(size)))


def evidence(folder, role):
    log = (folder / (role + ".log")).read_text(encoding="utf8", errors="replace")
    assert not re.search(r"Exception:|mismatch|Assertion failed|Shader error|ADVENTURE_FAIL", log), folder
    return log


def shots(folder, names, start):
    for name in names:
        path = market / (name + ".png")
        assert path.stat().st_mtime >= start, name
        with Image.open(path) as im:
            assert im.size == (1920, 1080) and ImageStat.Stat(im.convert("L")).stddev[0] > 15, name
        shutil.copyfile(path, folder / path.name)


def monitor(proc, folder):
    # WDDM counts all dedicated allocations for this player, including render targets.
    cmd = """
    $target = %d
    while (Get-Process -Id $target -ErrorAction SilentlyContinue) {
        $records = Get-CimInstance Win32_PerfFormattedData_GPUPerformanceCounters_GPUProcessMemory |
            Where-Object Name -like "pid_$($target)_*"
        if ($records) { ( $records | Measure-Object DedicatedUsage -Sum ).Sum }
        Start-Sleep -Milliseconds 750
    }
    """ % proc.pid
    with (folder / "dedicated-bytes.txt").open("w") as out:
        return subprocess.Popen(["powershell.exe", "-NoProfile", "-Command", cmd],
                                creationflags=subprocess.CREATE_NO_WINDOW, stdout=out)


projected = {}
for size in (128, 256, 512, "pair"):
    folder = base / str(size)
    folder.mkdir()
    server, handle = fx.start_server(folder/"qa.db", folder/"server.log", ["--market-slice"])
    players = []
    start = time.time()
    try:
        if size == "pair":
            for role in ("observe", "lead"):
                players.append(player(folder, role, 512))
                time.sleep(1)
            for proc in players:
                assert proc.wait(timeout=60) == 0
            poses = []
            for role in ("observe", "lead"):
                log = evidence(folder, role)
                assert "MARKET_ACTORS 2" in log
                poses.append(re.search(r"^SPRITE_PAIR \w+ (.+)$", log, re.M)[1])
            assert poses[0] == poses[1] and "Idle_SouthWest_00 512 Bilinear" in poses[0], poses
            shots(folder, ["lead-move","lead-stop","observer-move","observer-stop"], start)
            print("PASS two Windows clients", poses, flush=True)
            continue

        proc = player(folder, "bench", size)
        players.append(proc)
        sampler = monitor(proc, folder)
        assert proc.wait(timeout=150) == 0
        sampler.wait(timeout=20)
        log = evidence(folder, "bench")
        assert "SPRITE_BENCH PASS" in log and "ADVENTURE_DIAGONALS PASS" in log
        assert len(re.findall(r"^ADVENTURE_HEAD ", log, re.M)) == 10
        assert f"SPRITE_FRONT {size} width={52*size//128} height={125*size//128}" in log
        assert f"SPRITE_MEMORY size={size} raw={57*size*size*4} " in log
        names = [f"{size}-layers"]
        for mode in ("Point","Bilinear"):
            for step in (0,5,-4):
                prefix = f"SPRITE_VIEW size={size} mode={mode} step={step} px="
                px = float(re.search(prefix + r"([\d.]+)", log)[1])
                assert abs(px - projected.setdefault(step, px)) < .01
                names.append(f"{size}-{mode}-{step}")
            for count in (1,10,50,100):
                assert f"SPRITE_PERF size={size} mode={mode} actors={count} " in log
        names.extend(f"{side}-{phase}" for side in ("sw","se") for phase in ("start","walk","idle"))
        shots(folder, names, start)
        print("PASS", size, projected, flush=True)
    finally:
        for proc in players:
            if proc.poll() is None:
                proc.terminate()
                proc.wait(timeout=10)
        fx.stop_server(server, handle)
