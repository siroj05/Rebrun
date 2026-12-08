"""Measure allied hull overlap during a native 20 vs 20 Attack Move."""
import argparse
import socket
import subprocess
import time
import uuid

import numpy as np

from prepare_recoil_live import prepare
from test_recoil_paths import ENGINE, WORK, measure_body_gaps


def report(label, frames):
    tracks = [[] for _ in frames[0].split(";")]
    # Keep a fixed track index after losses, outside the playable area.
    for frame in frames:
        for i, record in enumerate(frame.split(";")):
            if record == "-":
                x, z, heading = 1_000_000 * (i + 1), 0, 0
            else:
                x, z, heading, *_ = map(float, record.split(","))
            tracks[i].append({"x": x / 8, "y": z / 8, "heading": heading * 360 / 65536})
    gaps = measure_body_gaps(tracks)
    packed = int(np.count_nonzero(gaps < -.25))
    worst = float(gaps.min())
    print(f"{label}: {len(gaps)} samples, {packed} with >25 cm overlap, worst gap {worst:.2f} m")
    return packed, worst


def run(map_key, observe, closed):
    with socket.create_server(("127.0.0.1", 0)) as server:
        port, token = server.getsockname()[1], uuid.uuid4().hex
        prepare(port, token, closed=closed, map_key=map_key)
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
        frames = {"STATE": [], "ENEMY": []}
        counts = {}
        damaged = set()
        slots = None
        with (work / "commands.log").open("wb") as log, subprocess.Popen(
            command, cwd=work, stdout=log, stderr=subprocess.STDOUT,
        ) as process:
            try:
                server.settimeout(20)
                client, _ = server.accept()
                with client, client.makefile("rb") as pipe:
                    client.settimeout(10)
                    assert pipe.readline().decode().strip() == f"READY {token}"
                    x, z = {"galangan": (2350, 1420), "wadi": (4700, 3050), "pasir": (4800, 2670)}[map_key]
                    client.sendall(f"FIGHT 1 {x} {z}\n".encode())
                    deadline = time.monotonic() + 45
                    while time.monotonic() < deadline:
                        key, _, payload = pipe.readline().decode().strip().partition(" ")
                        if key == "ERROR":
                            raise RuntimeError(payload)
                        if key == "PLAN":
                            slots = payload.split(";")[1:]
                        if key not in frames:
                            continue
                        frames[key].append(payload)
                        records = payload.split(";")
                        counts[key] = sum(record != "-" for record in records)
                        if any(0 < float(p[3]) < float(p[4]) for p in
                               (record.split(",") for record in records if record != "-")):
                            damaged.add(key)
                        if len(counts) == 2 and min(counts.values()) == 0:
                            break
                    client.sendall(b"QUIT\n")
            finally:
                if process.poll() is None:
                    process.terminate()
        assert slots and len(slots) == len(set(slots)) == 20 and damaged == frames.keys()
        print(f"Survivors: {counts}, both sides damaged")
        metrics = [report(label, poses) for label, poses in frames.items()]
        if not observe:
            assert len(counts) == 2 and max(counts.values()) < 20, "Neither army lost a tank"
            assert all(count == 0 for count, _ in metrics), metrics
        errors = (work / "commands.log").read_text(encoding="utf-8", errors="replace").lower()
        assert "lua call-in execution error" not in errors


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--map", choices=("pasir", "wadi", "galangan"), default="pasir")
    parser.add_argument("--closed", action="store_true", help="Block the central gate on Galangan Runtuh.")
    parser.add_argument("--observe", action="store_true", help="Print the spacing metrics without enforcing them.")
    args = parser.parse_args()
    if args.closed and args.map != "galangan":
        parser.error("Only Galangan Runtuh has a gate.")
    run(args.map, args.observe, args.closed)
