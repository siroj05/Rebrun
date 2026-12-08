"""Audit the F2 rig packets against Unity meshes during a scripted Recoil run."""
import argparse
import collections
import json
import math
from pathlib import Path
import socket
import struct
import subprocess
import time
import uuid

from prepare_recoil_live import prepare
from test_recoil_paths import ENGINE, PROJECT, WORK


ROSTER = (
    "tank_insinyur_f2", "pengintai_f2", "tank_ringan_f2", "medium_tank_f2",
    "heavy_tank_f2", "medium_tank_destroyer_f2", "riot_tank_f2", "artileri_ringan_f2",
    "medium_artileri_f2", "robot_infanteri_f2", "robot_roket_f2", "robot_anti_swarm_f2",
)


def mesh_parts(key):
    data = (PROJECT / "Assets/Resources/Faction2/Models" / (key.replace("_", "-") + ".bytes")).read_bytes()
    count, = struct.unpack_from("<I", data)
    offset, nodes = 4, []
    for _ in range(count):
        length, parent, *pivot = struct.unpack_from("<Ii3f", data, offset)
        offset += 20
        name = data[offset:offset+length].decode()
        offset += length
        vertices, indices = struct.unpack_from("<II", data, offset)
        offset += 8 + vertices * 32 + indices * 4
        nodes.append((name, parent, pivot, vertices))

    def pivot_world(index):
        _, parent, pivot, _ = nodes[index]
        return pivot if parent < 0 else list(map(sum, zip(pivot, pivot_world(parent))))

    return {name: (pivot_world(i), vertices != 0)
            for i, (name, _, _, vertices) in enumerate(nodes)}


def stage_game(work):
    start = work / "start.txt"
    start.write_text(start.read_text().replace("lawanuji=1;", "lawanuji=0;"))
    game = work / "games/RTSPC.sdd"
    roster = ", ".join(json.dumps(key) for key in ROSTER)
    probe = """
function gadget:GetInfo() return {name="Unity Rig Audit", enabled=true} end
if not gadgetHandler:IsSyncedCode() then return end
local sp = Spring
local names = {@ROSTER@}
local units, shots = {}, {}
local function ground(x, z) return sp.GetGroundHeight(x, z) end
local function order(id, cmd, x, z)
    sp.GiveOrderToUnit(id, cmd, {x, ground(x, z), z}, 0)
end
function gadget:Initialize()
    for id in pairs(WeaponDefs) do Script.SetWatchProjectile(id, true) end
end
function gadget:ProjectileCreated(_, owner)
    if not shots[owner] then return end
    shots[owner] = shots[owner] + 1
    sp.SetUnitRulesParam(owner, "rig_audit_shots", shots[owner])
end
function gadget:GameFrame(frame)
    if frame == 3 then
        local labels = {}
        for i, name in ipairs(names) do
            local x, z = 736, 416 + (i - 1) * 96 + (i > 4 and 192 or 0)
            local id = assert(sp.CreateUnit(name, x, ground(x, z), z, 1, 0), name)
            units[i] = {id=id, x=x, z=z}
            shots[id] = 0
            labels[i] = id .. ":" .. name
            sp.GiveOrderToUnit(id, CMD.FIRE_STATE, {0}, 0)
        end
        sp.SetGameRulesParam("rig_audit_units", table.concat(labels, ","))
    elseif frame == 36 then
        for _, u in ipairs(units) do order(u.id, CMD.MOVE, u.x + 290, u.z) end
    elseif frame == 234 then
        for _, u in ipairs(units) do order(u.id, CMD.MOVE, u.x + 320, u.z + 78) end
    elseif frame == 312 then
        for _, u in ipairs(units) do sp.GiveOrderToUnit(u.id, CMD.STOP, {}, 0) end
    elseif frame == 363 then
        for i, u in ipairs(units) do
            local x, _, z = sp.GetUnitPosition(u.id)
            if i == 1 then
                order(u.id, -UnitDefNames.pompa_minyak.id, x + 55, z + 45)
            else
                local def = UnitDefs[sp.GetUnitDefID(u.id)]
                local reach = WeaponDefs[def.weapons[1].weaponDef].range
                local aimZ = z + reach * 0.25
                if i == 2 then aimZ = z + reach * 0.07 end
                local aimX = x + reach * 0.68
                if i == 12 then
                    local target = assert(sp.CreateUnit("inti_komando_f2", aimX, ground(aimX, aimZ), aimZ, 3, 1))
                    sp.GiveOrderToUnit(u.id, CMD.ATTACK, {target}, 0)
                else
                    order(u.id, CMD.ATTACK, aimX, aimZ)
                end
            end
        end
    end
end
""".replace("@ROSTER@", roster)
    (game / "LuaRules/Gadgets/rig_audit.lua").write_text(probe, encoding="utf-8")
    bridge = game / "LuaUI/main.lua"
    with bridge.open("a", encoding="utf-8") as stream:
        stream.write("""
local original = Update
local sentAudit, lastReport
function Update()
    original()
    if not client then return end
    local frame = sp.GetGameFrame()
    if not sentAudit then
        local IDs = sp.GetGameRulesParam("rig_audit_units")
        if IDs then send("AUDIT|" .. IDs); sentAudit = IDs end
    end
    if sentAudit and frame % 30 == 0 and frame ~= lastReport then
        lastReport = frame
        for id in sentAudit:gmatch("(%d+):") do
            send("FIRES|" .. id .. "|" .. (sp.GetUnitRulesParam(tonumber(id), "rig_audit_shots") or 0))
        end
    end
end
""")


def run(native=False):
    with socket.create_server(("127.0.0.1", 0)) as server:
        port, token = server.getsockname()[1], uuid.uuid4().hex
        prepare(port, token, False, faction2=True)
        work = WORK / f"recoil-live-{port}"
        stage_game(work)
        print(work, flush=True)
        launch = [ENGINE / "spring-headless.exe", "--config", work / "bridge.cfg", "--isolation",
                  "--isolation-dir", work, "--write-dir", work, "--only-local", "--hidden", work / "start.txt"]
        with (work / "commands.log").open("wb") as log, subprocess.Popen(launch, cwd=work, stdout=log, stderr=subprocess.STDOUT) as process:
            try:
                server.settimeout(35)
                conn, _ = server.accept()
                with conn, conn.makefile("rb") as pipe, (work / "rig-stream.txt").open("wb") as capture:
                    conn.settimeout(18)
                    ready = pipe.readline()
                    assert ready.decode().strip() == f"READY {token}"
                    capture.write(ready)
                    if native:
                        conn.sendall(b"POSEMODE RECOIL\n")
                    deadline = time.monotonic() + 65
                    while time.monotonic() < deadline:
                        raw = pipe.readline()
                        if not raw:
                            break
                        capture.write(raw)
                        if raw.startswith(b"FRAME|") and int(raw.split(b"|")[1]) >= 800:
                            conn.sendall(b"QUIT\n")
                            break
            finally:
                if process.poll() is None:
                    process.terminate()
    analyze(work, native)


def analyze(work, native=False):
    states = collections.defaultdict(dict)
    bind = collections.defaultdict(dict)
    walk = collections.defaultdict(set)
    fight = collections.defaultdict(set)
    variants = collections.defaultdict(set)
    mismatches = collections.defaultdict(int)
    moves = collections.defaultdict(list)
    fires = {}
    wheel_steps = collections.defaultdict(list)
    seen_frames = set()
    roster = {}
    definitions, visual_parts = {}, collections.defaultdict(set)
    frame = 0
    for raw in (work / "rig-stream.txt").read_text().splitlines():
        kind, *fields = raw.split("|")
        if kind == "AUDIT":
            roster = dict(entry.split(":") for entry in fields[0].split(","))
        elif kind == "DEF":
            definitions[fields[0]] = fields[1]
        elif kind == "TRACKRIG":
            visual_parts[definitions[fields[0]]].update(fields[3].split(","))
            visual_parts[definitions[fields[0]]].update(wheel.split(",")[0] for wheel in fields[4].split(";"))
        elif kind == "TIRERIG":
            visual_parts[definitions[fields[0]]].update(name for name in fields[1:3] if name)
        elif kind == "WALKRIG":
            visual_parts[definitions[fields[0]]].add(fields[1])
        if kind == "FRAME":
            frame = int(fields[0])
            seen_frames.add(frame)
        elif kind == "UNIT":
            unit = fields[0]
            if 30 <= frame <= 315:
                moves[unit].append((float(fields[3]), float(fields[5])))
        elif kind == "FIRES":
            fires[fields[0]] = int(fields[1])
        elif kind == "PIECE":
            unit, part, *pose = fields
            pose = tuple(map(float, pose))
            previous = states[unit].get(part)
            states[unit][part] = pose
            if frame < 36:
                bind[unit][part] = pose
            elif previous and math.dist(previous[:-1], pose[:-1]) > 0.01:
                if frame < 315:
                    walk[unit].add(part)
                    if part.startswith("roda_"):
                        old = math.atan2(-previous[4], previous[5])
                        new = math.atan2(-pose[4], pose[5])
                        wheel_steps[unit, part].append((frame, math.remainder(new-old, math.tau)))
                elif frame >= 363:
                    fight[unit].add(part)
        elif kind == "END" and 36 <= frame <= 315:
            for unit in roster:
                for side in ("track_kiri", "track_kanan"):
                    parts = [(name, pose[-1]) for name, pose in states[unit].items()
                             if name == side or name.startswith(side + "_")]
                    if len(parts) > 1:
                        active = [name for name, hidden in parts if not hidden]
                        if len(active) == 1:
                            variants[unit].add(active[0])
                        else:
                            mismatches[unit] += 1

    assert set(roster.values()) == set(ROSTER), roster
    assert frame >= 790, frame
    report = {}
    for unit, key in roster.items():
        meshes = mesh_parts(key)
        missing = set(meshes) - states[unit].keys()
        extra = states[unit].keys() - set(meshes)
        local_drive = set() if native else visual_parts[key]
        deltas = sorted(((math.dist(meshes[part][0], pose[:3]), part)
                         for part, pose in bind[unit].items() if part in meshes and meshes[part][1]), reverse=True)
        report[key] = {
            "missing": sorted(missing - local_drive), "extra": sorted(extra),
            "unity_drive_parts": sorted(local_drive),
            "max_bind_delta_m": [round(deltas[0][0], 4), deltas[0][1]],
            "travel_m": round(math.dist(moves[unit][0], moves[unit][-1]) / 8, 2),
            "motion_parts": sorted(walk[unit]), "combat_parts": sorted(fight[unit]),
            "track_phases": sorted(variants[unit]), "bad_track_samples": mismatches[unit],
            "shots": fires.get(unit, 0),
        }
        intervals = collections.defaultdict(float)
        max_step = 0
        for (owner, part), values in wheel_steps.items():
            if owner != unit:
                continue
            for sample, delta in values:
                intervals[part, (sample - 1) // 3] += delta
                if sample - 1 in seen_frames:
                    max_step = max(max_step, abs(delta))
        report[key]["wheel_intervals_over_180deg_at_10hz"] = sum(abs(v) > math.pi for v in intervals.values())
        report[key]["max_wheel_step_deg_at_30hz"] = round(math.degrees(max_step), 1)
        print(key, "travel", report[key]["travel_m"], "motion", len(walk[unit]),
              "track", len(variants[unit]), "combat", len(fight[unit]), "shots", fires.get(unit, 0),
              "bind", report[key]["max_bind_delta_m"], "missing", len(missing - local_drive), "extra", len(extra))
        if local_drive:
            assert missing == local_drive, f"{key} locomotion should be owned by Unity."
        if key == "tank_ringan_f2":
            assert {"turret", "laras", "moncong"} <= set(fight[unit]), fight[unit]
    (work / "rig-audit.json").write_text(json.dumps(report, indent=2), encoding="utf-8")
    assert len(seen_frames & set(range(36, 315))) >= 265, "Not enough movement frames for a 30 Hz audit."
    assert all(visual_parts[key] for key in ROSTER), sorted(visual_parts)
    for key, stats in report.items():
        assert not stats["missing"] and not stats["extra"], (key, stats)
        assert stats["max_bind_delta_m"][0] < 0.002, (key, stats)
        assert stats["travel_m"] > 5 and (stats["motion_parts"] or stats["unity_drive_parts"]), (key, stats)
        assert not stats["bad_track_samples"], (key, stats)
        assert stats["max_wheel_step_deg_at_30hz"] < 179.9, (key, stats)
        if key == "tank_insinyur_f2":
            assert {"boom", "lampu_kerja"} <= set(stats["combat_parts"]), (key, stats)
        else:
            assert stats["shots"] > 0, (key, stats)


if __name__ == "__main__":
    args = argparse.ArgumentParser(description=__doc__)
    args.add_argument("--analyze", type=str, help="Analyze an existing capture directory.")
    args.add_argument("--native", action="store_true", help="Verify the fall-back poses from Recoil.")
    parsed = args.parse_args()
    if parsed.analyze:
        analyze(Path(parsed.analyze), parsed.native)
    else:
        run(parsed.native)
