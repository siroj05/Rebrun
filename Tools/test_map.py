"""Recoil path test for any map-editor map (also run by the editor's "Tes jalur Recoil" button).

  python Tools/test_map.py <key>

Checks in headless Recoil (QTPFS, the Faction II game from rts-pc-v3, trees from Map.json as blockers):
  1. every deposit passes TestBuildOrder for the iron extractor and has a path from every start,
  2. a light tank drives from each start to the enemy start(s),
  3. an engineer drives from the nearest start to every deposit.
Prints MAPTEST_* lines, writes Logs/Pathfinding/map-test-<key>.json, exits 0 only when everything passes.
"""
import json
import math
import re
import socket
import struct
import subprocess
import sys
import time
import uuid

from prepare_recoil_live import prepare
from test_recoil_paths import ASSETS, ENGINE, WORK


def elmo(x, z, width, depth):
    return (x + width / 2.0) * 8.0, (z + depth / 2.0) * 8.0


def toward(a, b, distance):
    """Point `distance` m from a toward b."""
    dx, dz = b[0] - a[0], b[1] - a[1]
    length = math.hypot(dx, dz) or 1.0
    return a[0] + dx / length * distance, a[1] + dz / length * distance


def houses(path):
    """Middles of the buildings in Scenery.bytes (Tools/cinder_reach.py)."""
    data, at, names, out = path.read_bytes(), 8, [], []
    for _ in range(struct.unpack_from("<i", data, 4)[0]):
        length, = struct.unpack_from("<i", data, at)
        names.append(data[at + 4:at + 4 + length].decode())
        at += 4 + length
    count, = struct.unpack_from("<i", data, at)
    for name, _, x, z, *_ in struct.iter_unpack("<HH7f", data[at + 4:at + 4 + count * 32]):
        if names[name].rsplit("_", 1)[0] in ("cottage", "house", "brick", "town", "inn", "hall", "church", "barn", "factory", "depot", "chimney", "watertower"):
            out.append((x, z))
    return out


def main(key):
    config = json.loads((ASSETS / key / "Map.json").read_text(encoding="utf-8"))
    width, depth = config["width"], config["depth"]
    starts, iron = config["starts"], config["iron"]
    if len(starts) < 2:
        print("MAPTEST_FAIL the map needs at least two starts")
        return 1
    if not iron:
        print("MAPTEST_FAIL the map has no iron deposits")
        return 1

    with socket.create_server(("127.0.0.1", 0)) as listener:
        port = listener.getsockname()[1]
    print(f"MAPTEST preparing Recoil ({len(config.get('trees', []))} tree blockers)", flush=True)
    prepare(port, uuid.uuid4().hex, closed=False, map_key=key, faction2=True)
    scratch = WORK / f"recoil-live-{port}"
    game = scratch / "games/RTSPC.sdd"

    missions = []
    # Teams in Map.json order: even = west alliance, odd = east. Only teams 0 and 1 exist in the 1v1 script.
    for i, start in enumerate(starts):
        enemies = [j for j in range(len(starts)) if j % 2 != i % 2]
        for j in enemies:
            a = toward(start, starts[j], 26)
            b = toward(starts[j], start, 30)
            missions.append({"name": f"start{i + 1}_to_start{j + 1}", "team": i % 2, "unit": "tank_ringan_f2",
                             "start": elmo(*a, width, depth), "wps": [elmo(*b, width, depth)]})
    for d, (x, z) in enumerate(iron):
        nearest = min(range(len(starts)), key=lambda i: math.hypot(starts[i][0] - x, starts[i][1] - z))
        angle = d * 2.399963
        sx = starts[nearest][0] + math.cos(angle) * 22
        sz = starts[nearest][1] + math.sin(angle) * 22
        missions.append({"name": f"deposit{d + 1:02d}_from_start{nearest + 1}", "team": nearest % 2,
                         "unit": "tank_insinyur_f2", "start": elmo(sx, sz, width, depth),
                         "wps": [elmo(x, z, width, depth)]})

    district = ASSETS / key / "District.json"
    sites = []
    if district.is_file():
        plan = json.loads(district.read_text(encoding="utf-8"))
        for b in plan["bridges"]:
            x, z = b["x"], b["z"]
            dz = b["length"] / 2 + 7
            missions.append({"name": f"bridge{x}", "team": 0, "unit": "tank_ringan_f2",
                             "start": elmo(x, z - dz, width, depth),
                             "wps": [elmo(x, z, width, depth), elmo(x, z + dz, width, depth)]})
            sites.append((x, z, "deck"))
        sites.extend((x, z, "house") for x, z in houses(ASSETS / key / "Scenery.bytes"))
        for a in plan["river"]:
            if abs(a["x"]) < width / 2 - 8 and all(abs(a["x"] - b["x"]) > b["width"] / 2 + 8 for b in plan["bridges"]):
                sites.append((a["x"], a["z"], "channel"))

    lua_sites = ",".join(f'{{{(x+width/2)*8:.1f},{(z+depth/2)*8:.1f},"{kind}"}}' for x,z,kind in sites)

    def points(pts):
        return "{" + ",".join(f"{{{p[0]:.1f},{p[1]:.1f}}}" for p in pts) + "}"

    lua_missions = ",\n".join(
        f'    {{name="{m["name"]}", team={m["team"]}, unit="{m["unit"]}", start={{{m["start"][0]:.1f},{m["start"][1]:.1f}}}, '
        f'wps={points(m["wps"])}}}' for m in missions)
    # Path origins sit 26 m outside each base: the scenario's own base buildings are only just removed.
    origins = []
    for i, start in enumerate(starts):
        enemies = [starts[j] for j in range(len(starts)) if j % 2 != i % 2]
        centre = (sum(e[0] for e in enemies) / len(enemies), sum(e[1] for e in enemies) / len(enemies))
        origins.append(elmo(*toward(start, centre, 26), width, depth))
    lua_starts = points(origins)
    lua_iron = points([elmo(x, z, width, depth) for x, z in iron])
    gadget = f"""
function gadget:GetInfo() return {{name="Map Path Audit", layer=950, enabled=true}} end
if not gadgetHandler:IsSyncedCode() then return end
local sp = Spring
local missions = {{
{lua_missions}
}}
local starts = {lua_starts}
local deposits = {lua_iron}
local active = {{}}
local done = false
local START_FRAME = 15
local function M(x) return x / 8 - {width / 2} end
local function Z(z) return z / 8 - {depth / 2} end

local function orderNext(m)
    local wp = m.wps[m.step]
    if wp then sp.GiveOrderToUnit(m.id, CMD.MOVE, {{wp[1], sp.GetGroundHeight(wp[1], wp[2]), wp[2]}}, 0) end
end

function gadget:GameFrame(frame)
    if done then return end
    if frame == START_FRAME then
        for _, u in ipairs(sp.GetAllUnits()) do sp.DestroyUnit(u, false, true) end
        local extDef = UnitDefNames.ekstraktor_besi.id
        local tankMove = UnitDefNames.tank_ringan_f2.moveDef.id
        local sites = {{{lua_sites}}}
        if #sites > 0 then
            local validSite = VFS.Include("gamedata/experimental_site.lua")
            local errors = 0
            for _, site in ipairs(sites) do
                local x, z, kind = site[1], site[2], site[3]
                local ok = sp.TestMoveOrder(UnitDefNames.tank_ringan_f2.id, x, sp.GetGroundHeight(x,z), z, 0,0,0,true,false)
                if (not not ok) ~= (kind == "deck") or validSite(extDef, x, z, 0) then
                    errors = errors + 1
                    sp.Echo("MAPTEST_FAIL site " .. kind .. " " .. M(x) .. " " .. Z(z))
                end
            end
            for _, d in ipairs(deposits) do
                if not validSite(extDef, d[1], d[2], 0) then errors = errors + 1 end
            end
            sp.Echo("MAPTEST_SITES tested=" .. (#sites + #deposits) .. " errors=" .. errors)
        end
        local buildOk, pathOk = 0, 0
        for i, d in ipairs(deposits) do
            local bx, by, bz = sp.Pos2BuildPos(extDef, d[1], sp.GetGroundHeight(d[1], d[2]), d[2], 0)
            local canBuild = sp.TestBuildOrder(extDef, bx, by, bz, 0)
            local reach = ""
            local all = true
            for s, p in ipairs(starts) do
                local path = sp.RequestPath(tankMove, p[1], sp.GetGroundHeight(p[1], p[2]), p[2], d[1], sp.GetGroundHeight(d[1], d[2]), d[2], 32)
                local ok = path and #(path:GetPathWayPoints() or {{}}) >= 1
                if not ok then all = false end
                reach = reach .. (ok and "1" or "0")
            end
            if canBuild > 0 then buildOk = buildOk + 1 end
            if all then pathOk = pathOk + 1 end
            sp.Echo(string.format("MAPTEST_DEPOSIT %d build=%d paths=%s x=%.1f z=%.1f", i, canBuild, reach, M(d[1]), Z(d[2])))
        end
        sp.Echo(string.format("MAPTEST_DEPOSIT_SUMMARY build=%d/%d paths=%d/%d", buildOk, #deposits, pathOk, #deposits))
        for _, m in ipairs(missions) do
            local x, z = m.start[1], m.start[2]
            local id = assert(sp.CreateUnit(m.unit, x, sp.GetGroundHeight(x, z), z, m.team == 0 and 1 or 3, m.team))
            sp.GiveOrderToUnit(id, CMD.FIRE_STATE, {{0}}, 0)
            sp.GiveOrderToUnit(id, CMD.MOVE_STATE, {{0}}, 0)
            m.id, m.step, m.startFrame = id, 1, frame
            m.lastX, m.lastZ, m.stallTicks, m.maxStall, m.stuckEvents, m.finished = x, z, 0, 0, 0, false
            active[#active + 1] = m
            orderNext(m)
        end
    elseif frame > START_FRAME and frame % 15 == 0 then
        local allDone = true
        for _, m in ipairs(active) do
            if not m.finished then
                if not sp.ValidUnitID(m.id) then
                    sp.Echo("MAPTEST_FAIL " .. m.name .. " destroyed")
                    m.finished = true
                else
                    local x, y, z = sp.GetUnitPosition(m.id)
                    local wp = m.wps[m.step]
                    if math.hypot(x - wp[1], z - wp[2]) <= 112 then
                        m.step = m.step + 1
                        m.stallTicks = 0
                        if m.step > #m.wps then
                            m.finished = true
                            sp.Echo(string.format("MAPTEST_PASS %s time=%.1fs maxStall=%.1fs stuck=%d",
                                m.name, (frame - m.startFrame) / 30.0, m.maxStall / 30.0, m.stuckEvents))
                        else
                            orderNext(m)
                            allDone = false
                        end
                    else
                        if math.hypot(x - m.lastX, z - m.lastZ) < 12 then
                            m.stallTicks = m.stallTicks + 15
                            if m.stallTicks > m.maxStall then m.maxStall = m.stallTicks end
                            if m.stallTicks == 150 then
                                m.stuckEvents = m.stuckEvents + 1
                                sp.Echo(string.format("MAPTEST_STALL %s x=%.1f z=%.1f", m.name, M(x), Z(z)))
                            end
                        else
                            m.stallTicks = 0
                        end
                        m.lastX, m.lastZ = x, z
                        allDone = false
                    end
                end
            end
        end
        if allDone or frame >= START_FRAME + 18000 then
            for _, m in ipairs(active) do
                if not m.finished and sp.ValidUnitID(m.id) then
                    local x, _, z = sp.GetUnitPosition(m.id)
                    sp.Echo(string.format("MAPTEST_TIMEOUT %s x=%.1f z=%.1f", m.name, M(x), Z(z)))
                end
            end
            sp.Echo("MAPTEST_DONE")
            done = true
            sp.SendCommands("quitforce")
        end
    end
end
"""
    (game / "LuaRules/Gadgets/map_path_audit.lua").write_text(gadget, encoding="utf-8")
    (game / "LuaUI/main.lua").write_text("""
local fast = false
function Update()
    if not fast and Spring.GetGameFrame() >= 2 then
        fast = true
        Spring.SendCommands("setspeed 30")
    end
end
""", encoding="utf-8")
    start_path = scratch / "start.txt"
    text = start_path.read_text(encoding="utf-8")
    text = text.replace("lawanuji=1;", "lawanuji=0;").replace("GameStartDelay=0;", "GameStartDelay=0;MinSpeed=30;MaxSpeed=30;")
    start_path.write_text(text, encoding="ascii")

    log_path = WORK / f"map-test-{key}.log"
    print(f"MAPTEST running {len(missions)} missions at 30x", flush=True)
    t0 = time.monotonic()
    with log_path.open("wb") as stream:
        proc = subprocess.Popen(
            [ENGINE / "spring-headless.exe", "--config", scratch / "bridge.cfg", "--isolation", "--isolation-dir", scratch,
             "--write-dir", scratch, "--only-local", "--nocolor", "--hidden", start_path],
            cwd=scratch, stdout=stream, stderr=subprocess.STDOUT)
        try:
            proc.wait(timeout=300)
        finally:
            if proc.poll() is None:
                proc.terminate()
                proc.wait(timeout=10)
    elapsed = time.monotonic() - t0
    log = log_path.read_text(encoding="utf-8", errors="replace")

    deposits = re.findall(r"MAPTEST_DEPOSIT \d+.*", log)
    summary = re.search(r"MAPTEST_DEPOSIT_SUMMARY build=(\d+)/(\d+) paths=(\d+)/(\d+)", log)
    passes = re.findall(r"MAPTEST_PASS .*", log)
    stalls = re.findall(r"MAPTEST_STALL .*", log)
    failures = re.findall(r"MAPTEST_(?:FAIL|TIMEOUT) .*", log)
    problems = []
    if sites:
        expected = f"MAPTEST_SITES tested={len(sites)+len(iron)} errors=0"
        if expected not in log:
            problems.append("district movement or placement mismatch")
        else:
            print(expected)
    if "MAPTEST_DONE" not in log:
        problems.append(f"audit did not finish, see {log_path}")
    if not summary:
        problems.append("no deposit summary")
    else:
        if summary.group(1) != summary.group(2):
            problems.append(f"only {summary.group(1)}/{summary.group(2)} deposits buildable")
        if summary.group(3) != summary.group(4):
            problems.append(f"only {summary.group(3)}/{summary.group(4)} deposits reachable from every start")
    if len(passes) != len(missions):
        problems.append(f"{len(passes)}/{len(missions)} drives arrived")
    bad = [line for line in deposits if "build=0" in line or "paths=" in line and "0" in line.split("paths=")[1].split()[0]]

    result = {"map": key, "wall_seconds": round(elapsed, 1), "log": str(log_path), "ok": not problems,
              "problems": problems, "deposits": deposits, "drives": passes, "stalls": stalls, "failures": failures}
    (WORK / f"map-test-{key}.json").write_text(json.dumps(result, indent=1), encoding="utf-8")
    print(f"MAPTEST {len(passes)}/{len(missions)} drives arrived in {elapsed:.0f} s wall time")
    if summary:
        print(f"MAPTEST deposits buildable {summary.group(1)}/{summary.group(2)}, reachable {summary.group(3)}/{summary.group(4)}")
    for line in bad[:12] + failures[:12] + stalls[:8]:
        print(" ", line)
    times = [float(m) for m in re.findall(r"start\d+_to_start\d+ time=([\d.]+)s", "\n".join(passes))]
    if times:
        print(f"MAPTEST base to base {min(times):.0f}-{max(times):.0f} s")
    print("MAPTEST_OK" if not problems else "MAPTEST_FAIL " + "; ".join(problems))
    return 0 if not problems else 1


if __name__ == "__main__":
    if len(sys.argv) != 2 or not sys.argv[1].isalnum():
        raise SystemExit(__doc__)
    sys.exit(main(sys.argv[1]))
