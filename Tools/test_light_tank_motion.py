"""Capture and measure the same 20-Light-Tank scenario in both pose modes."""
import argparse
import json
import math
from pathlib import Path
import shutil
import socket
import statistics
import subprocess
import time
import uuid

from prepare_recoil_live import prepare
from test_recoil_paths import ENGINE, WORK


def configure(work):
    start = work / "start.txt"
    start.write_text(start.read_text().replace("lawanuji=1;", "lawanuji=0;"))
    game = work / "games/RTSPC.sdd"
    (game / "LuaRules/Gadgets/light_motion_test.lua").write_text("""
function gadget:GetInfo() return {name="Light Tank Motion Test", enabled=true} end
if not gadgetHandler:IsSyncedCode() then return end
local sp, tanks = Spring, {}
local function order(id, command, x, z)
    sp.GiveOrderToUnit(id, command, {x, sp.GetGroundHeight(x, z), z}, 0)
end
function gadget:GameFrame(frame)
    if frame == 9 then
        for idx = 0, 19 do
            local x, z = 699 + math.floor(idx / 5) * 72, 910 + (idx % 5) * 102
            local id = assert(sp.CreateUnit("tank_ringan_f2", x, sp.GetGroundHeight(x,z), z, 1, 0))
            tanks[idx+1] = {id=id, x=x, z=z}
            sp.GiveOrderToUnit(id, CMD.FIRE_STATE, {0}, 0)
        end
        sp.SetGameRulesParam("light_motion_subject", tanks[3].id)
    elseif frame == 33 then
        for _, u in ipairs(tanks) do order(u.id, CMD.MOVE, u.x + 420, u.z) end
    elseif frame == 135 then
        for _, u in ipairs(tanks) do order(u.id, CMD.MOVE, u.x + 510, u.z + 200) end
    elseif frame == 232 then
        for _, u in ipairs(tanks) do sp.GiveOrderToUnit(u.id, CMD.STOP, {}, 0) end
    elseif frame == 306 then
        for _, u in ipairs(tanks) do
            local x, _, z = sp.GetUnitPosition(u.id)
            local dx, _, dz = sp.GetUnitDirection(u.id)
            order(u.id, CMD.ATTACK, x + dx * 122, z + dz * 122)
        end
    end
end
""", encoding="utf-8")
    with (game / "LuaUI/main.lua").open("a", encoding="utf-8") as bridge:
        bridge.write("""
local original, subject = Update
function Update()
    original()
    if client and not subject then
        subject = Spring.GetGameRulesParam("light_motion_subject")
        if subject then send("SUBJECT|" .. subject) end
    end
end
""")


def run(mode, baseline_from=None, side_fire=False):
    with socket.create_server(("127.0.0.1", 0)) as server:
        port, token = server.getsockname()[1], uuid.uuid4().hex
        prepare(port, token, False, faction2=True, fire_test=side_fire)
        work = WORK / f"recoil-live-{port}"
        if baseline_from:
            original = baseline_from / "games/RTSPC.sdd"
            staged = work / "games/RTSPC.sdd"
            old = (original / "LuaUI/main.lua").read_text(encoding="utf-8")
            (staged / "LuaUI/main.lua").write_text(old.split("\nlocal original, subject = Update")[0], encoding="utf-8")
            shutil.copy2(original / "LuaRules/Gadgets/experimental_fx.lua", staged / "LuaRules/Gadgets/experimental_fx.lua")
        if not side_fire:
            configure(work)
        print(work, flush=True)
        raw_path = work / f"light-motion-{mode}.txt"
        launch = [ENGINE / "spring-headless.exe", "--config", work / "bridge.cfg", "--isolation",
                  "--isolation-dir", work, "--write-dir", work, "--only-local", "--hidden", work / "start.txt"]
        with (work / "commands.log").open("wb") as log, raw_path.open("wb") as capture:
            process = subprocess.Popen(launch, cwd=work, stdout=log, stderr=subprocess.STDOUT)
            try:
                server.settimeout(35)
                conn, _ = server.accept()
                with conn, conn.makefile("rb") as pipe:
                    conn.settimeout(18)
                    assert pipe.readline().decode().strip() == f"READY {token}"
                    if mode in ("recoil", "unity"):
                        conn.sendall(f"POSEMODE {mode.upper()}\n".encode())
                    switched_to_recoil = switched_to_unity = False
                    frame, start_time, end_time = 0, None, None
                    nbytes = 0
                    deadline = time.monotonic() + 60
                    while frame < 555 and time.monotonic() < deadline:
                        line = pipe.readline()
                        if not line:
                            break
                        if line.startswith(b"FRAME|"):
                            frame = int(line.split(b"|")[1])
                            if mode == "switch":
                                if frame >= 125 and not switched_to_recoil:
                                    conn.sendall(b"POSEMODE RECOIL\n")
                                    switched_to_recoil = True
                                if frame >= 215 and not switched_to_unity:
                                    conn.sendall(b"POSEMODE UNITY\n")
                                    switched_to_unity = True
                            if frame >= 45 and start_time is None:
                                start_time = time.monotonic()
                            if frame >= 540 and end_time is None:
                                end_time = time.monotonic()
                        if 45 <= frame < 540:
                            nbytes += len(line)
                        if frame < 555:
                            capture.write(line)
                    assert end_time is not None and frame >= 555, frame
                    conn.sendall(b"QUIT\n")
            finally:
                if process.poll() is None:
                    process.terminate()
        return raw_path, nbytes, end_time - start_time


def side_fire_report(raw_path, output):
    units, poses, snapshots = {}, {}, {}
    fires = []
    frame = 0
    for line in raw_path.read_text(encoding="ascii").splitlines():
        kind, *fields = line.split("|")
        if kind == "FRAME":
            frame = int(fields[0])
        elif kind == "UNIT":
            units[fields[0]] = tuple(map(float, fields[3:7]))
        elif kind == "PIECE" and fields[1] == "moncong":
            poses[fields[0]] = tuple(map(float, fields[2:5]))
        elif kind == "FIRE":
            fires.append((int(fields[1]), fields[2], tuple(map(float, fields[3:6]))))
        elif kind == "END":
            snapshots[frame] = {owner: (units[owner], position) for owner, position in poses.items() if owner in units}

    errors = {"old": [], "mirrored": []}
    for tick, owner, muzzle in fires:
        snapshot = snapshots.get(tick, {}).get(owner)
        if not snapshot:
            continue
        (x, y, z, heading), (mx, my, mz) = snapshot
        if abs(mx) < 1.5:  # Compare shots visibly off the centerline.
            continue
        angle = heading * math.tau / 65536
        sine, cosine = math.sin(angle), math.cos(angle)
        for key, sign in (("old", 1), ("mirrored", -1)):
            lateral = mx * sign
            predicted = (x + 8 * (lateral * cosine + mz * sine), y + 8 * my, z + 8 * (-lateral * sine + mz * cosine))
            errors[key].append(math.dist(muzzle, predicted) / 8)

    assert len(errors["mirrored"]) >= 24, f"Only {len(errors['mirrored'])} shots had comparable same-tick poses."
    result = {key: {"count": len(samples), "median_m": statistics.median(samples),
                    "p90_m": statistics.quantiles(samples, n=10)[8]} for key, samples in errors.items()}
    assert result["mirrored"]["median_m"] < .30 and result["mirrored"]["p90_m"] < .9, result
    result["capture"] = str(raw_path)
    output.write_text(json.dumps(result, indent=2), encoding="utf-8")
    print(json.dumps(result, indent=2))


def report(raw_path, mode, nbytes, elapsed, output):
    records = raw_path.read_bytes().splitlines()
    tank_type = next(line.split(b"|")[1] for line in records if b"|tank_ringan_f2|" in line)
    tank_ids = {line.split(b"|")[1] for line in records if line.startswith(b"UNIT|")
                and line.split(b"|")[2] == tank_type}
    assert len(tank_ids) == 20, len(tank_ids)
    if mode == "switch":
        counts = []
        for line in records:
            if line.startswith(b"POSEMODE|"):
                counts.append([line.split(b"|")[1].decode(), 0])
            elif is_drive_packet(line, tank_ids):
                counts[-1][1] += 1
        assert [name for name, _ in counts] == ["UNITY", "RECOIL", "UNITY"], counts
        assert counts[0][1] == counts[-1][1] == 0 and counts[1][1] >= 20 * 32, counts
        result = dict(modes_and_drive_packets=counts, tanks=len(tank_ids), capture=str(raw_path))
        output.write_text(json.dumps(result, indent=2), encoding="utf-8")
        print(json.dumps(result, indent=2))
        return
    pieces = sum(is_drive_packet(line, tank_ids) for line in records)
    shot_samples = [line for line in records if line.startswith(b"SHOT|")]
    assert shot_samples
    assert (pieces == 0) == (mode == "unity"), pieces
    fires = [line.split(b"|") for line in records if line.startswith(b"FIRE|")]
    if mode == "unity":
        subject = next(line.split(b"|")[1] for line in records if line.startswith(b"SUBJECT|"))
        assert subject in {line[3] for line in fires}, "The capture subject never fired."
        assert len({line[1] for line in fires}) == len(fires), "Repeated fire event"
    result = dict(mode=mode, tanks=len(tank_ids), bytes=nbytes, simulated_seconds=16.5,
                  wall_seconds=round(elapsed, 3), bytes_per_sim_second=round(nbytes/16.5, 1),
                  bytes_per_wall_second=round(nbytes/elapsed, 1), locomotion_packets=pieces,
                  shot_samples=len(shot_samples), fire_events=len(fires),
                  owners_that_fired=len({line[3] for line in fires}), capture=str(raw_path))
    output.write_text(json.dumps(result, indent=2), encoding="utf-8")
    print(json.dumps(result, indent=2))


def is_drive_packet(line, tank_ids):
    if not line.startswith(b"PIECE|"):
        return False
    _, owner, part, _ = line.split(b"|", 3)
    return owner in tank_ids and part.startswith((b"roda_", b"track_"))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("mode", choices=("baseline", "recoil", "unity", "switch"))
    parser.add_argument("output", type=Path)
    parser.add_argument("--baseline-from", type=Path, help="Use the archived bridge from a pre-change run.")
    parser.add_argument("--side-fire", action="store_true", help="Compare Light Tank lateral muzzle poses to native launch positions.")
    args = parser.parse_args()
    if args.side_fire and args.mode != "unity":
        parser.error("--side-fire requires the Unity event feed.")
    capture_path, size, time_elapsed = run(args.mode, args.baseline_from, args.side_fire)
    if args.side_fire:
        side_fire_report(capture_path, args.output)
    else:
        report(capture_path, args.mode, size, time_elapsed, args.output)
