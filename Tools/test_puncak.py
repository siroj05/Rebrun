"""Automated Recoil QTPFS pathfinding, deposit reachability, and AI vs AI test for Puncak Hijau.

Verifies:
  1. Both bases can send Faction II vehicles to the summit shelf of the central hill.
  2. Both bases can cross to the enemy base via Central, North, and South routes.
  3. All iron deposits pass Recoil's TestBuildOrder and are reachable by vehicles from both bases.
  4. Zero units get stuck on building blockers or cliffs.
  5. Expert vs Expert Faction II AI plays cleanly on Puncak Hijau and records a bridge packet log
     for Unity Play Mode slope-battle screenshot & FPS verification.
"""
import json
import math
import re
import socket
import subprocess
import time
import uuid
from pathlib import Path

from prepare_recoil_live import prepare
from test_recoil_paths import ASSETS, ENGINE, PROJECT, WORK, compile_map, package_map, setup


MAP_KEY = "puncak"


def to_elmo(x, z, w=1024, d=1024):
    return (x + w / 2.0) * 8.0, (z + d / 2.0) * 8.0


def run_route_and_deposit_test():
    config = json.loads((ASSETS / MAP_KEY / "Map.json").read_text(encoding="utf-8"))
    width, depth = config["width"], config["depth"]
    iron = config["iron"]
    starts = config["starts"]
    blockers = config["blockers"]

    compiler = WORK / f"compiler-{MAP_KEY}"
    smf = compiler / "galangan.smf"
    ground = ASSETS / MAP_KEY / "Ground.jpg"
    if not smf.is_file() or smf.stat().st_mtime < max(ground.stat().st_mtime, (ASSETS / MAP_KEY / "Map.json").stat().st_mtime):
        compiler = compile_map(config, compiler, ground)

    # Prepare an isolated Faction II Recoil folder with a custom path-audit gadget
    with socket.create_server(("127.0.0.1", 0)) as listener:
        port = listener.getsockname()[1]
    token = uuid.uuid4().hex
    prepare(port, token, closed=False, map_key=MAP_KEY, faction2=True, production_test=False)
    scratch = WORK / f"recoil-live-{port}"
    game = scratch / "games/RTSPC.sdd"

    # Build Lua mission table:
    # - 2 peak missions (Team 0 -> summit, Team 1 -> summit)
    # - 6 cross-map route missions (Team 0 & Team 1 x Central, North, South)
    # - 4 deposit sweepers (2 per team, one insinyur per deposit so every deposit is visited from BOTH bases!)
    s0x, s0z = to_elmo(starts[0][0] + 24, starts[0][1] + 10, width, depth)
    s1x, s1z = to_elmo(starts[1][0] - 24, starts[1][1] - 10, width, depth)
    peak_x, peak_z = to_elmo(0, 0, width, depth)
    # Flank waypoints sit on the ridge passes (puncak_layout: saddle near x = +/-18 m).
    north_wp = to_elmo(40, 380, width, depth)
    south_wp = to_elmo(-40, -380, width, depth)
    summit_w = to_elmo(-40, 100, width, depth)
    summit_e = to_elmo(40, -100, width, depth)
    t0_goal = to_elmo(starts[0][0] + 44, starts[0][1] + 12, width, depth)
    t1_goal = to_elmo(starts[1][0] - 44, starts[1][1] - 12, width, depth)

    missions = [
        {"name": "peak_from_west", "team": 0, "unit": "tank_ringan_f2", "start": [s0x, s0z], "wps": [[summit_w[0], summit_w[1]]]},
        {"name": "peak_from_east", "team": 1, "unit": "tank_ringan_f2", "start": [s1x, s1z], "wps": [[summit_e[0], summit_e[1]]]},
        {"name": "west_to_east_central", "team": 0, "unit": "tank_ringan_f2", "start": [s0x, s0z + 96], "wps": [[peak_x, peak_z], [t1_goal[0], t1_goal[1]]]},
        {"name": "west_to_east_north", "team": 0, "unit": "tank_ringan_f2", "start": [s0x, s0z + 192], "wps": [[north_wp[0], north_wp[1]], [t1_goal[0], t1_goal[1]]]},
        {"name": "west_to_east_south", "team": 0, "unit": "tank_ringan_f2", "start": [s0x, s0z - 96], "wps": [[south_wp[0], south_wp[1]], [t1_goal[0], t1_goal[1]]]},
        {"name": "east_to_west_central", "team": 1, "unit": "tank_ringan_f2", "start": [s1x, s1z - 96], "wps": [[peak_x, peak_z], [t0_goal[0], t0_goal[1]]]},
        {"name": "east_to_west_north", "team": 1, "unit": "tank_ringan_f2", "start": [s1x, s1z + 96], "wps": [[north_wp[0], north_wp[1]], [t0_goal[0], t0_goal[1]]]},
        {"name": "east_to_west_south", "team": 1, "unit": "tank_ringan_f2", "start": [s1x, s1z - 192], "wps": [[south_wp[0], south_wp[1]], [t0_goal[0], t0_goal[1]]]},
    ]
    # Spawn dedicated vehicles from West base to every side-0 deposit and from East base to every side-1 deposit
    # (plus QTPFS RequestPath verifies all 20 deposits from BOTH bases).
    iron_elmo = [list(to_elmo(ix, iz, width, depth)) for ix, iz in iron]
    half = len(iron) // 2
    for idx in range(half):
        missions.append({
            "name": f"deposit_west_{idx + 1:02d}", "team": 0, "unit": "tank_insinyur_f2",
            "start": [s0x + (idx % 5) * 48, s0z - 120 - (idx // 5) * 56],
            "wps": [iron_elmo[idx]],
        })
        missions.append({
            "name": f"deposit_east_{idx + half + 1:02d}", "team": 1, "unit": "tank_insinyur_f2",
            "start": [s1x - (idx % 5) * 48, s1z + 120 + (idx // 5) * 56],
            "wps": [iron_elmo[idx + half]],
        })

    def lua_pts(pts):
        return "{" + ",".join(f"{{{p[0]:.1f},{p[1]:.1f}}}" for p in pts) + "}"

    lua_missions = ",\n".join(
        f'    {{name="{m["name"]}", team={m["team"]}, unit="{m["unit"]}", start={{{m["start"][0]:.1f},{m["start"][1]:.1f}}}, wps={lua_pts(m["wps"])}}}'
        for m in missions
    )
    lua_iron = lua_pts(iron_elmo)
    lua_blockers = ",".join(
        f'{{name="{b["name"]}", x={(b["x"]+width/2)*8:.1f}, z={(b["y"]+depth/2)*8:.1f}, hw={b["width"]*4:.1f}, hd={b["depth"]*4:.1f}}}'
        for b in blockers
    )

    gadget = f"""
function gadget:GetInfo() return {{name="Puncak Path Audit", layer=950, enabled=true}} end
if not gadgetHandler:IsSyncedCode() then return end
local sp = Spring
local missions = {{
{lua_missions}
}}
local deposits = {lua_iron}
local blockers = {{{lua_blockers}}}
local active = {{}}
local done = false
local START_FRAME = 15

local function orderNext(m)
    local wp = m.wps[m.step]
    if not wp then return end
    local x, z = wp[1], wp[2]
    sp.GiveOrderToUnit(m.id, CMD.MOVE, {{x, sp.GetGroundHeight(x, z), z}}, 0)
end

function gadget:GameFrame(frame)
    if done then return end
    if frame == START_FRAME then
        -- Remove default starting units so nobody shoots at path-test vehicles!
        for _, u in ipairs(sp.GetAllUnits()) do
            sp.DestroyUnit(u, false, true)
        end
        local extDef = UnitDefNames.ekstraktor_besi.id
        local tankMove = UnitDefNames.tank_ringan_f2.moveDef.id
        local buildOk = 0
        for i, d in ipairs(deposits) do
            local bx, by, bz = sp.Pos2BuildPos(extDef, d[1], sp.GetGroundHeight(d[1], d[2]), d[2], 0)
            local canBuild = sp.TestBuildOrder(extDef, bx, by, bz, 0)
            local p0 = sp.RequestPath(tankMove, {s0x:.1f}, sp.GetGroundHeight({s0x:.1f}, {s0z:.1f}), {s0z:.1f}, d[1], sp.GetGroundHeight(d[1], d[2]), d[2], 32)
            local p1 = sp.RequestPath(tankMove, {s1x:.1f}, sp.GetGroundHeight({s1x:.1f}, {s1z:.1f}), {s1z:.1f}, d[1], sp.GetGroundHeight(d[1], d[2]), d[2], 32)
            local ok0 = p0 and #(p0:GetPathWayPoints() or {{}}) >= 1
            local ok1 = p1 and #(p1:GetPathWayPoints() or {{}}) >= 1
            if canBuild > 0 then buildOk = buildOk + 1 end
            sp.Echo(string.format("PUNCAK_DEPOSIT %d build=%d pathW=%d pathE=%d x=%.1f z=%.1f", i, canBuild, ok0 and 1 or 0, ok1 and 1 or 0, d[1]/8-{width/2}, d[2]/8-{depth/2}))
        end
        sp.Echo(string.format("PUNCAK_DEPOSIT_SUMMARY %d/%d", buildOk, #deposits))

        for _, m in ipairs(missions) do
            local x, z = m.start[1], m.start[2]
            local id = assert(sp.CreateUnit(m.unit, x, sp.GetGroundHeight(x, z), z, m.team == 0 and 1 or 3, m.team))
            sp.GiveOrderToUnit(id, CMD.FIRE_STATE, {{0}}, 0)
            sp.GiveOrderToUnit(id, CMD.MOVE_STATE, {{0}}, 0)
            m.id = id
            m.step = 1
            m.startFrame = frame
            m.lastX, m.lastZ, m.stallTicks, m.maxStall, m.stuckEvents = x, z, 0, 0, 0
            m.finished = false
            active[#active + 1] = m
            orderNext(m)
        end
    elseif frame > START_FRAME and frame % 15 == 0 then
        local allDone = true
        for _, m in ipairs(active) do
            if not m.finished then
                if not sp.ValidUnitID(m.id) then
                    sp.Echo("PUNCAK_FAIL " .. m.name .. " destroyed")
                    m.finished = true
                else
                    local x, y, z = sp.GetUnitPosition(m.id)
                    local wp = m.wps[m.step]
                    local dist = math.hypot(x - wp[1], z - wp[2])
                    if dist <= 112 then -- within 14 m
                        m.step = m.step + 1
                        m.stallTicks = 0
                        if m.step > #m.wps then
                            m.finished = true
                            local sec = (frame - m.startFrame) / 30.0
                            sp.Echo(string.format("PUNCAK_PASS %s time=%.1fs maxStall=%.1fs stuck=%d endX=%.1f endZ=%.1f endY=%.2f",
                                m.name, sec, m.maxStall / 30.0, m.stuckEvents, x/8-{width/2}, z/8-{depth/2}, y/8))
                        else
                            orderNext(m)
                            allDone = false
                        end
                    else
                        local moved = math.hypot(x - m.lastX, z - m.lastZ)
                        if moved < 12 then -- < 1.5 m in 0.5 s
                            m.stallTicks = m.stallTicks + 15
                            if m.stallTicks > m.maxStall then m.maxStall = m.stallTicks end
                            if m.stallTicks == 150 then -- 5 s stalled
                                m.stuckEvents = m.stuckEvents + 1
                                local nearB = "none"
                                for _, b in ipairs(blockers) do
                                    if math.abs(x - b.x) < b.hw + 80 and math.abs(z - b.z) < b.hd + 80 then
                                        nearB = b.name
                                        break
                                    end
                                end
                                sp.Echo(string.format("PUNCAK_STALL %s frame=%d x=%.1f z=%.1f near=%s",
                                    m.name, frame, x/8-{width/2}, z/8-{depth/2}, nearB))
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
                    sp.Echo(string.format("PUNCAK_TIMEOUT %s step=%d/%d x=%.1f z=%.1f",
                        m.name, m.step, #m.wps, x/8-{width/2}, z/8-{depth/2}))
                end
            end
            sp.Echo("PUNCAK_AUDIT_DONE " .. (allDone and "1" or "0"))
            done = true
            sp.SendCommands("quitforce")
        end
    end
end
"""
    (game / "LuaRules/Gadgets/puncak_path_audit.lua").write_text(gadget, encoding="utf-8")
    # Disable AI and TCP bridge for this fast standalone path audit; run at 30x speed!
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
    start_text = start_path.read_text(encoding="utf-8")
    start_text = start_text.replace("lawanuji=1;", "lawanuji=0;").replace("GameStartDelay=0;", "GameStartDelay=0;MinSpeed=30;MaxSpeed=30;")
    start_path.write_text(start_text, encoding="ascii")

    log_path = WORK / "puncak-path-audit.log"
    t0 = time.monotonic()
    with log_path.open("wb") as stream:
        proc = subprocess.Popen(
            [ENGINE / "spring-headless.exe", "--config", scratch / "bridge.cfg", "--isolation", "--isolation-dir", scratch,
             "--write-dir", scratch, "--only-local", "--nocolor", "--hidden", start_path],
            cwd=scratch, stdout=stream, stderr=subprocess.STDOUT,
        )
        try:
            proc.wait(timeout=180)
        finally:
            if proc.poll() is None:
                proc.terminate()
                proc.wait(timeout=10)

    elapsed = time.monotonic() - t0
    log = log_path.read_text(encoding="utf-8", errors="replace")
    assert "using QTPFS" in log, f"QTPFS missing in {log_path}"
    assert "PUNCAK_AUDIT_DONE, 1" in log or "PUNCAK_AUDIT_DONE 1" in log, f"Audit incomplete; see {log_path}"

    deposit_lines = re.findall(r"PUNCAK_DEPOSIT \d+.*", log)
    pass_lines = re.findall(r"PUNCAK_PASS .*", log)
    stall_lines = re.findall(r"PUNCAK_STALL .*", log)
    summary_m = re.search(r"PUNCAK_DEPOSIT_SUMMARY (\d+)/(\d+)", log)
    assert summary_m and summary_m.group(1) == summary_m.group(2) == str(len(iron)), f"Deposit build check failed: {summary_m}"
    assert len(pass_lines) == len(missions), f"Only {len(pass_lines)}/{len(missions)} missions passed; see {log_path}"
    for dl in deposit_lines:
        assert "pathW=1 pathE=1" in dl, f"Unreachable deposit: {dl}"

    result = {
        "wall_seconds": round(elapsed, 1),
        "log": str(log_path),
        "deposits_buildable": summary_m.group(0),
        "deposits_all_reachable_both_bases": True,
        "routes": pass_lines,
        "stalls": stall_lines,
    }
    (WORK / "puncak-path-audit.json").write_text(json.dumps(result, indent=2), encoding="utf-8")
    print(f"Path audit PASSED in {elapsed:.1f}s ({len(pass_lines)} missions, {len(stall_lines)} stalls)")
    for line in pass_lines:
        print(" ", line)
    if stall_lines:
        print("Stalls:")
        for s in stall_lines:
            print(" ", s)
    return result


def run_ai_vs_ai_and_capture(players=2):
    """Run Expert vs Expert Faction II AI on Puncak Hijau and record packets for Unity Play Mode capture."""
    with socket.create_server(("127.0.0.1", 0)) as listener:
        port = listener.getsockname()[1]
        token = uuid.uuid4().hex
        prepare(port, token, closed=False, map_key=MAP_KEY, faction2=True, spectator=True, players=players)
        work = WORK / f"recoil-live-{port}"
        start = work / "start.txt"
        start.write_text(start.read_text().replace("MaxSpeed=8;", "MaxSpeed=20;"), encoding="ascii")
        command = [
            ENGINE / "spring-headless.exe", "--config", work / "bridge.cfg", "--isolation",
            "--isolation-dir", work, "--write-dir", work, "--only-local", "--nocolor", "--hidden", start,
        ]
        suffix = "" if players == 2 else "-2v2"
        capture_path = WORK / f"puncak-ai-capture{suffix}.txt"
        t0 = time.monotonic()
        with (work / "commands.log").open("wb") as log, subprocess.Popen(
            command, cwd=work, stdout=log, stderr=subprocess.STDOUT,
        ) as proc:
            try:
                listener.settimeout(25)
                conn, _ = listener.accept()
                with conn, conn.makefile("rb") as pipe, capture_path.open("w", encoding="utf-8") as out:
                    conn.settimeout(15)
                    assert pipe.readline().decode().strip() == f"READY {token}"
                    conn.sendall(b"SPEED 8\n")
                    frame = 0
                    defs = {}
                    units_by_team = {t: set() for t in range(players)}
                    combat_events = 0
                    slope_combat_frame = None
                    slope_combat_pos = None
                    first_impact_frame = None
                    extractors = {t: 0 for t in range(players)}
                    factories = {t: 0 for t in range(players)}
                    unit_types_seen = set()
                    max_frame = 30 * 900  # up to 15 min sim time
                    deadline = time.monotonic() + 180
                    slope_combat_events = 0
                    while time.monotonic() < deadline and frame < max_frame:
                        raw = pipe.readline()
                        if not raw:
                            break
                        line = raw.decode("utf-8", errors="replace").strip()
                        if not line:
                            continue
                        # Always record header + deposits + definitions; record frames periodically and densely around combat!
                        parts = line.split("|")
                        tag = parts[0]
                        if tag in ("DEF", "TRACKRIG", "TIRERIG", "RECOILRIG", "WALKRIG", "DEPOSIT", "POSEMODE", "FXMODE"):
                            out.write(line + "\n")
                            if tag == "DEF":
                                defs[int(parts[1])] = parts[2]
                            continue
                        if tag == "FRAME":
                            frame = int(parts[1])
                            cur_snap = [line]
                            cur_has_slope_combat = False
                            cur_combat_pos = None
                            cur_ext = {t: 0 for t in range(players)}
                            cur_fac = {t: 0 for t in range(players)}
                            continue
                        cur_snap.append(line)
                        if tag == "UNIT":
                            uid, did, tm = int(parts[1]), int(parts[2]), int(parts[3])
                            key = defs.get(did, "")
                            unit_types_seen.add(key)
                            if tm in units_by_team:
                                units_by_team[tm].add(uid)
                                if key == "ekstraktor_besi":
                                    cur_ext[tm] += 1
                                elif key in ("pabrik_kendaraan_f2", "pabrik_robot_f2"):
                                    cur_fac[tm] += 1
                        elif tag in ("COMBATFX", "SHOT", "HIT"):
                            combat_events += 1
                            if first_impact_frame is None:
                                first_impact_frame = frame
                            if tag == "COMBATFX" and parts[2] == "v2_muzzle" and len(parts) > 5:
                                ux = float(parts[3]) / 8.0 - 512.0
                                uy = float(parts[4]) / 8.0
                                uz = float(parts[5]) / 8.0 - 512.0
                                # Specifically capture battle on the Central Plateau ramps / hillside slopes!
                                if uy >= 6.0 and math.hypot(ux, uz) <= 235.0:
                                    slope_combat_events += 1
                                    cur_has_slope_combat = True
                                    cur_combat_pos = (ux, uy, uz)
                        elif tag == "END":
                            for t in extractors:
                                extractors[t] = max(extractors[t], cur_ext[t])
                                factories[t] = max(factories[t], cur_fac[t])
                            # Record early base frames (frame <= 90) + frames during slope battle
                            if frame <= 90 or cur_has_slope_combat or (slope_combat_frame and frame <= slope_combat_frame + 120):
                                for s_line in cur_snap:
                                    out.write(s_line + "\n")
                            if cur_combat_pos and slope_combat_events >= 8 and slope_combat_frame is None:
                                slope_combat_frame = frame
                                slope_combat_pos = cur_combat_pos
                            if slope_combat_frame and frame >= slope_combat_frame + 90:
                                conn.sendall(b"QUIT\n")
                                break
                    conn.sendall(b"QUIT\n")
            finally:
                if proc.poll() is None:
                    proc.terminate()
                    proc.wait(timeout=10)

        log_text = (work / "commands.log").read_text(encoding="utf-8", errors="replace")
        assert "using QTPFS" in log_text
        assert "lua call-in execution error" not in log_text.lower()
        ai_report = {
            "wall_seconds": round(time.monotonic() - t0, 1),
            "sim_frames": frame,
            "sim_seconds": round(frame / 30.0, 1),
            "work_dir": str(work),
            "capture_file": str(capture_path),
            "extractors_peak": extractors,
            "factories_peak": factories,
            "combat_events": combat_events,
            "first_combat_frame": first_impact_frame,
            "slope_combat_frame": slope_combat_frame,
            "slope_combat_pos": slope_combat_pos,
            "unit_types_seen": sorted(unit_types_seen),
        }
        (WORK / f"puncak-ai-report{suffix}.json").write_text(json.dumps(ai_report, indent=2), encoding="utf-8")
        print("AI vs AI summary:", json.dumps(ai_report, indent=2))
        assert all(v >= 1 for v in extractors.values()), f"AI did not build extractors: {extractors}"
        assert all(v >= 1 for v in factories.values()), f"AI did not build factories: {factories}"
        assert combat_events >= 10, f"Too few combat events: {combat_events}"
        return ai_report


if __name__ == "__main__":
    run_route_and_deposit_test()
    run_ai_vs_ai_and_capture()
    run_ai_vs_ai_and_capture(players=4)
