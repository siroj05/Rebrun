"""Smoke test the 768 x 640 m desert with a native attack move."""
import math
import socket
import subprocess
import time
import uuid

from prepare_recoil_live import prepare
from test_recoil_paths import ENGINE, WORK


def run():
    with socket.create_server(("127.0.0.1", 0)) as listener:
        port = listener.getsockname()[1]
        token = uuid.uuid4().hex
        prepare(port, token, closed=False, map_key="wadi")
        work = WORK / f"recoil-live-{port}"
        print(work, flush=True)
        start = work / "start.txt"
        start.write_text(start.read_text().replace("GameStartDelay=0;", "GameStartDelay=0;MinSpeed=10;MaxSpeed=10;"))
        with (work / "games/RTSPC.sdd/LuaUI/main.lua").open("a", encoding="utf-8") as bridge:
            bridge.write("""
local update = Update
local accelerated = false
function Update()
    update()
    if client and not accelerated then
        accelerated = true
        sp.SendCommands("setspeed 10")
    end
end
""")
        command = [ENGINE / "spring-headless.exe", "--config", work / "bridge.cfg", "--isolation",
                   "--isolation-dir", work, "--write-dir", work, "--only-local", "--nocolor", "--hidden", start]
        with (work / "commands.log").open("wb") as log, subprocess.Popen(
            command, cwd=work, stdout=log, stderr=subprocess.STDOUT,
        ) as process:
            try:
                listener.settimeout(20)
                conn, _ = listener.accept()
                with conn, conn.makefile("rb") as pipe:
                    conn.settimeout(10)
                    assert pipe.readline().decode().strip() == f"READY {token}"
                    initial, damaged = {}, set()
                    plan = False
                    max_x = 0
                    deadline = time.monotonic() + 35
                    while time.monotonic() < deadline:
                        key, _, message = pipe.readline().decode().strip().partition(" ")
                        if key == "ERROR":
                            raise RuntimeError(message)
                        if key == "PLAN":
                            slots = [tuple(map(float, s.split(","))) for s in message.split(";")[1:]]
                            assert len(slots) == len({(x, z) for _, x, z in slots}) == 20
                            assert all(3072 < x <= 6144 and 2560 < z <= 5120 for _, x, z in slots)
                            plan = True
                        if key not in ("STATE", "ENEMY"):
                            continue
                        units = [tuple(map(float, p.split(","))) for p in message.split(";") if p != "-"]
                        if key not in initial:
                            assert len(units) == 20
                            initial[key] = units
                            if len(initial) == 2:
                                for a, b in zip(sorted(initial["STATE"]), sorted(initial["ENEMY"], reverse=True)):
                                    assert math.isclose(a[0] + b[0], 6144, abs_tol=2)
                                    assert math.isclose(a[1] + b[1], 5120, abs_tol=2)
                                conn.sendall(b"FIGHT 1 4700 3050\n")
                        if any(0 < u[3] < u[4] for u in units):
                            damaged.add(key)
                        if key == "STATE" and units:
                            max_x = max(max_x, max(u[0] for u in units))
                        if plan and len(damaged) == 2 and max_x > 3072:
                            break
                    assert plan and len(damaged) == 2 and max_x > 3072, (plan, damaged, max_x)
                    print(f"20 vs 20, 20 unique slots, both sides damaged; player crossed center to {max_x / 8 - 384:.1f} m")
                    conn.sendall(b"QUIT\n")
            finally:
                if process.poll() is None:
                    process.terminate()
        log_text = (work / "commands.log").read_text(encoding="utf-8", errors="replace")
        assert "using QTPFS" in log_text and "UNITY_EXPERT" in log_text
        assert "lua call-in execution error" not in log_text.lower()


if __name__ == "__main__":
    run()
