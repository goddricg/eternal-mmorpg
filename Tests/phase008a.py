"""Real TCP loopback test, no player accounts or persistent gameplay data."""
import socket, time, tempfile
from pathlib import Path
import combat_fixture as fx

fx.addr = ("127.0.0.1", 47808)
base = Path(tempfile.mkdtemp(dir=fx.root, prefix="grid008-"))
print(base)
server, log = fx.start_server(base/"qa.db",base/"server.log",["--market-slice"])
try:
    with socket.create_connection(fx.addr,timeout=5) as s, s.makefile("rb") as io:
        def ask(msg):
            s.sendall((msg+"\n").encode())
            return io.readline().decode().strip()

        assert ask("HELLO 1").startswith("WELCOME ")
        name = "Redweir_MarketSlice"
        assert ask("STATE") == f"POS {name} 0 0.0000 0.0000"
        def move(x,z):
            return ask(f"MOVE {name} 0 {x} {z}")
        for x,z in [(-6,0),(-9,0),(7,0),(-9,4.5),(17,0)]:
            assert move(x,z) == "ERROR MOVE", (x,z)
        for x,z in [(0,-4),(-9,-4),(-9,0)]:
            start=time.monotonic()
            assert move(x,z).startswith("POS ")
            while True:
                time.sleep(.08)
                pos=ask("STATE").split()
                if tuple(map(float,pos[-2:])) == (x,z): break
                assert time.monotonic()-start < 4
            assert time.monotonic()-start > .7
        assert move(0,0) == "ERROR MOVE"
        print("PASS walls, water, bounds, tunneling both directions, legal detour, speed")
        ask("BYE")
finally:
    fx.stop_server(server,log)
