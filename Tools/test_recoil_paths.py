"""Build the Galangan test map and sample routes with the installed v3 Recoil."""
import json
import math
import os
from pathlib import Path
import random
import re
import shutil
import struct
import sys
import subprocess
import time
from zipfile import ZipFile, ZIP_DEFLATED

import numpy as np
from PIL import Image

PROJECT = Path(__file__).resolve().parents[1]
V3 = PROJECT.parent / "rts-pc-v3"
# Engine: our Recoil fork (recoil-fork/engine, GPL: squad movement in C++, user decision 2026-12-21), else the
# official 2026.09.03 build. EXPERIMENTAL_RECOIL_ENGINE: another engine folder (comparisons).
FORK_ENGINE = PROJECT.parent / "recoil-fork/engine"
ENGINE = Path(os.environ["EXPERIMENTAL_RECOIL_ENGINE"]) if os.environ.get("EXPERIMENTAL_RECOIL_ENGINE") \
    else FORK_ENGINE if (FORK_ENGINE / "spring-headless.exe").is_file() else V3 / ".deps/recoil/2026.09.03"
COMPILER = V3 / ".deps/pymapconv/0.6.3"
WORK = PROJECT / "Logs/Pathfinding"
ASSETS = PROJECT / "Assets/Resources/PathTest"
MAP_SIZE = (384, 384)
PLAYABLE_HEIGHT = 320
START = (-141, -24)
GOAL = (141, 24)
BARRIER = dict(x=0, y=0, width=44, depth=14)
# Conservative half extents of the imported Riot Tank F2 blockout in meters.
TANK_HALF_LENGTH = 3.51
TANK_HALF_WIDTH = 1.83
MIN_TEST_GAP = 1.0
FORMATION_ROWS = 10
TANK_COUNT = 2 * FORMATION_ROWS
FORMATION_SEED = 82

GAP_CONTROLLER = """
local function setConvoySpeeds(units, safeCenterGap, lateralRange, collect, canFollow)
    for _, tank in ipairs(units) do
        local x, _, z = Spring.GetUnitPosition(tank.id)
        local vx, _, vz = Spring.GetUnitVelocity(tank.id)
        tank.px, tank.pz, tank.vx, tank.vz = x, z, vx, vz
        tank.heading = Spring.GetUnitHeading(tank.id)
        if collect then collect(tank, x, z) end
    end
    for _, tank in ipairs(units) do
        local yaw = tank.heading * (2 * math.pi / 65536)
        local fx, fz = math.sin(yaw), math.cos(yaw)
        local limit = tank.normal
        for _, ahead in ipairs(units) do
            local dx, dz = ahead.px - tank.px, ahead.pz - tank.pz
            local forward = dx * fx + dz * fz
            local lateral = math.abs(dx * fz - dz * fx)
            if forward > 0 and forward < 112 and lateral < lateralRange
                and (not canFollow or canFollow(tank, ahead)) then
                local aheadSpeed = math.max(0, (ahead.vx * fx + ahead.vz * fz) * Game.gameSpeed)
                local closingSpeed = (forward - safeCenterGap) * 1.3
                limit = math.min(limit, math.max(0, aheadSpeed + closingSpeed))
            end
        end
        if math.abs(limit - tank.limit) >= .15 or (limit == 0 and tank.limit ~= 0) then
            Spring.MoveCtrl.SetGroundMoveTypeData(tank.id, {maxSpeed=limit, maxWantedSpeed=limit})
            tank.limit = limit
        end
    end
end
"""

GADGET = """
function gadget:GetInfo() return {name="Unity native path test", layer=900, enabled=true} end
if not gadgetHandler:IsSyncedCode() then return end
local sx, sz, tx, tz = 408, 1088, 2664, 1472
local units = {}
local finished = false
local start = 1
local stopAt, resumeAt
local exitX = 1968 -- far enough past the center to clear the warehouse and barriers
local rowCount = @ROWS@
local startPositions = {@SPAWNS@}
local safeCenterGap = 80 -- 7 m hull plus a 3 m nominal gap
local lateralRange = 48
local function send(tank)
    Spring.GiveOrderToUnit(tank.id, CMD.MOVE,
        {tank.x, Spring.GetGroundHeight(tank.x, tank.z), tank.z}, {})
end
""" + GAP_CONTROLLER + """
function gadget:GameFrame(frame)
    if frame < start or finished then return end
    if frame == start then
        local def = assert(UnitDefNames.riot_tank_f2)
        Spring.Echo("UNITY_CONFIG", Game.mapSizeX, Game.mapSizeZ, def.moveDef.name, def.moveDef.id)
        local path = assert(Spring.RequestPath(def.moveDef.id, sx, Spring.GetGroundHeight(sx, sz), sz,
            tx, Spring.GetGroundHeight(tx, tz), tz, 16))
        for _, point in ipairs(path:GetPathWayPoints()) do
            Spring.Echo(string.format("UNITY_WAY %.3f %.3f", point[1], point[3]))
        end
        for i = 1, 2 * rowCount do
            local lane = math.floor((i-1)/rowCount)
            local row = (i-1)%rowCount
            local x, z = startPositions[i][1], startPositions[i][2]
            local targetX = 2984 - row*88 - lane*44
            local targetZ = tz - 36 + lane*72
            local id = assert(Spring.CreateUnit("riot_tank_f2", x, Spring.GetGroundHeight(x, z), z, 1, 0))
            local speed = Spring.GetUnitMoveTypeData(id).maxSpeed
            units[i] = {id = id, x = targetX, z = targetZ, normal = speed, limit = speed,
                dispatch = frame + row*45 + lane*23}
        end
    end
    for _, tank in ipairs(units) do
        if frame == tank.dispatch then send(tank) end
    end
    local leadX = Spring.GetUnitPosition(units[1].id)
    if not stopAt and leadX >= 1520 then
        stopAt, resumeAt = frame, frame + 3 * Game.gameSpeed
        Spring.Echo("UNITY_BRAKE", stopAt-start, resumeAt-start)
        Spring.GiveOrderToUnit(units[1].id, CMD.STOP, {}, {})
    end
    if frame == resumeAt then send(units[1]) end
    if frame % 3 == 0 then setConvoySpeeds(units, safeCenterGap, lateralRange) end
    if frame >= start then
        local complete = true
        for i, tank in ipairs(units) do
            local x, _, z = Spring.GetUnitPosition(tank.id)
            if x < exitX then complete = false end
            local heading = Spring.GetUnitHeading(tank.id)
            Spring.Echo(string.format("UNITY_UNIT %d %d %.6f %.6f %d", frame-start, i, x, z, heading))
        end
        if complete or frame == start + 5400 then
            Spring.Echo("UNITY_DONE", complete and 1 or 0)
            finished = true
        end
    end
end
"""


def compiled_size(meters):
    # SMF maps are whole multiples of 128 squares (1 m = 1 square = 8 elmos). Larger editor maps (Sundering Pass,
    # 3000 m) are padded on the +X/+Z side with blocked ground, so Unity's x + width/2 conversion stays the same.
    return -(-meters // 128) * 128


def map_dimensions(config):
    """(width, compiled depth, playable depth) in metres; the compiled width is map_width()."""
    if "width" in config:
        return config["width"], compiled_size(config["depth"]), config["depth"]
    return (*MAP_SIZE, PLAYABLE_HEIGHT)


def map_width(config):
    return compiled_size(config["width"]) if "width" in config else MAP_SIZE[0]


def raster_mask(config, closed):
    w, h, playable = map_dimensions(config)
    full = map_width(config)
    y, x = np.mgrid[1-playable//2:h-playable//2:2, 1-w//2:full-w//2:2]
    result = np.zeros((h//2, full//2), np.uint8)
    result[y >= playable//2] = 1
    result[x >= w//2] = 1
    for b in config["blockers"] + ([BARRIER] if closed else []):
        # Slice only the occupied cells. Rotated ruins and curved banks can have thousands of spans.
        left = np.searchsorted(x[0], b["x"] - b["width"]/2, side="right")
        right = np.searchsorted(x[0], b["x"] + b["width"]/2)
        bottom = np.searchsorted(y[:, 0], b["y"] - b["depth"]/2, side="right")
        top = np.searchsorted(y[:, 0], b["y"] + b["depth"]/2)
        result[bottom:top, left:right] = 1
    x0, y0 = x[0, 0], y[0, 0]
    for tree in config["trees"]:
        # [x, z] blocks 3 m (Galangan); generated maps may give [x, z, radius].
        # Only the few cells around each trunk are tested: thousands of trees stay fast.
        px, py, r = (*tree[:2], tree[2] if len(tree) > 2 else 3)
        c0, c1 = max(0, int((px - r - x0) // 2)), min(result.shape[1], int((px + r - x0) // 2) + 2)
        r0, r1 = max(0, int((py - r - y0) // 2)), min(result.shape[0], int((py + r - y0) // 2) + 2)
        if c0 >= c1 or r0 >= r1:
            continue
        window = (x[r0:r1, c0:c1]-px)**2 + (y[r0:r1, c0:c1]-py)**2 < r**2
        result[r0:r1, c0:c1][window] = 1
    return result


def compile_map(config, dest=None, ground=None):
    dest = dest or WORK / "compiler"
    dest.mkdir(exist_ok=True)
    (dest / "resources").mkdir(exist_ok=True)
    for f in ("nvdxt.exe", "resources/geovent.bmp"):
        shutil.copy2(COMPILER / f, dest / f)
    source_width, height, playable = map_dimensions(config)
    width = map_width(config)
    # Preserve original 2m vertices and interpolate the intervals between them (padding repeats the edge).
    src = np.array(config["heights"]).reshape(playable//2+1, source_width//2+1)
    heights = np.array([np.interp(np.arange(width+1), np.arange(0,source_width+1,2), row) for row in src])
    heights = np.array([np.interp(np.arange(height+1), np.arange(0,playable+1,2), row) for row in heights.T]).T * 8
    # A constant datum shift avoids Recoil treating slightly low ground as water.
    low, high = 0, 256 if "width" in config else 96
    # The height range must hold the highest ground: Sundering Pass reaches 44.7 m and a fixed 256-elmo range (31 m)
    # flattened its ridges in Recoil, so units and shots up there flew metres under Unity's ground (user 2026-12-21:
    # "di permukaan tinggi ... pelurunya pada meluncur kebawah permukaan"). Maps that fit keep 256 (same compile).
    top = float(heights.max()) + 8
    while top > high - 8:
        high += 128
    np.rint((heights+8)*65535/(high-low)).clip(0,65535).astype("<u2").tofile(dest/"height.raw")
    # The diagnostic map only needs a valid surface texture. Unity uses the 2K+ Blender export.
    preview = Image.new("RGB", (width*8,height*8), (53,59,42))
    if width <= 2048:
        # Headless Recoil never draws it; maps over 2 km keep the flat colour (a 24k texture is ~2 GB in memory).
        image = Image.open(ground or ASSETS/"Ground.png").convert("RGB").transpose(Image.Transpose.FLIP_TOP_BOTTOM)
        preview.paste(image.resize((source_width*8,playable*8)), (0,0))
    preview.save(dest/"ground.bmp")
    preview.resize((1024,1024)).save(dest/"minimap.bmp")
    Image.fromarray(raster_mask(config, False)).convert("RGB").save(dest/"type.bmp")
    Image.new("RGB",(width//2,height//2)).save(dest/"metal.bmp")
    Image.new("RGB",(width//4,height//4)).save(dest/"grass.bmp")
    (dest/"features.lua").write_text("")
    env = dict(os.environ)
    env.pop("NoDefaultCurrentDirectoryInExePath", None)
    env["PATH"] = str(dest) + os.pathsep + env.get("PATH","")
    with (dest/"compile.log").open("wb") as log:
        subprocess.run([COMPILER/"pymapconv.exe","-t","ground.bmp","-a","height.raw","-y","type.bmp",
                        "-m","metal.bmp","-k","features.lua","-r","grass.bmp","-p","minimap.bmp",
                        # Nobody sees these tiles: quick compression in four threads takes a tenth of the time.
                        "-o","galangan.smf","-n",str(low),"-x",str(high),"-q","4","-v=-quick"],
                       cwd=dest, env=env, stdout=log, stderr=subprocess.STDOUT, timeout=300 * max(1, (width * height) >> 20))
    assert "All Done!" in (dest/"compile.log").read_text(errors="replace"), "See compiler/compile.log"
    return dest


def package_map(dest, output, config, closed, name=None, solids=None):
    smf = bytearray((dest/"galangan.smf").read_bytes())
    width, height = struct.unpack_from("<ii", smf,24)
    source_width, _, playable = map_dimensions(config)
    assert (width,height) == (map_width(config), map_dimensions(config)[1]), (width,height)
    type_offset, = struct.unpack_from("<i",smf,56)
    mask = raster_mask(config,closed)
    # The blocked-cell grid (blockers, trees, rocks) is written here on every launch, so changing only
    # those never needs the slow pymapconv compile. The compiled grid just has to have the same layout.
    assert mask.shape == ((height)//2, (width)//2) and type_offset + mask.size <= len(smf), "SMF type grid layout"
    smf[type_offset:type_offset+mask.size] = mask.tobytes()
    name = name or "Galangan QTPFS " + ("Closed" if closed else "Open")
    starts = config.get("starts") if "width" in config else [START, GOAL]
    team_defs = ",".join(
        "[%d]={startPos={x=%d,z=%d}}" % (i, (x + source_width/2)*8, (z + playable/2)*8)
        for i, (x, z) in enumerate(starts)
    )
    info = """return {
 name="%s", version="1", modtype=3, depend={"Map Helper v1"},
 mapfile="maps/galangan.smf", notDeformable=true,
 teams={%s},
 terrainTypes={
  [0]={name="Ground",receiveTracks=true},
  [1]={name="Blocked",moveSpeeds={tank=0,kbot=0,hover=0,ship=0}}
 }
}""" % (name, team_defs)
    map_path = output/"maps"/("closed.sdz" if closed else "open.sdz")
    with ZipFile(map_path,"w",ZIP_DEFLATED) as archive:
        archive.writestr("mapinfo.lua",info)
        archive.writestr("maps/galangan.smf",smf)
        archive.write(dest/"galangan.smt","maps/galangan.smt")
        if solids:  # what stops shots and hides units (map_solids.py, read by recoil_penghalang.lua)
            archive.writestr("mapdata/solids.bin", solids)
    return name+" 1"


def start_positions():
    """Seed both lanes consistently while leaving space around each hull."""
    rng = random.Random(FORMATION_SEED)
    positions = []
    hull_length = 2 * TANK_HALF_LENGTH * 8
    hull_width = 2 * TANK_HALF_WIDTH * 8
    for index in range(TANK_COUNT):
        lane, row = divmod(index, FORMATION_ROWS)
        for _ in range(64):
            x = 1016 - row*88 - lane*44 + rng.randint(-16, 16)
            z = 1056 + lane*64 + rng.randint(-20, 20)
            if all(max(abs(x-ax)-hull_length, abs(z-az)-hull_width) >= 12 for ax, az in positions):
                positions.append((x, z))
                break
        else:
            raise RuntimeError(f"No safe starting position for unit {index + 1}")
    return positions


def setup(scratch=None):
    scratch = scratch or WORK/"recoil-validation"
    (scratch/"maps").mkdir(parents=True,exist_ok=True)
    for f in ("base","fonts","AI/Interfaces","AI/Skirmish/NullAI"):
        shutil.copytree(ENGINE/f,scratch/f,dirs_exist_ok=True)
    original = V3/"game/RTSPC.sdd"
    game = scratch/"games/RTSPC.sdd"
    shutil.copytree(original/"gamedata",game/"gamedata",dirs_exist_ok=True)
    (game/"LuaRules/Gadgets").mkdir(parents=True,exist_ok=True)
    shutil.copy2(original/"modinfo.lua", game/"modinfo.lua")
    shutil.copy2(original/"LuaRules/main.lua", game/"LuaRules/main.lua")
    # Keep v3's QTPFS modrules and tank_f2 MoveDef. Enable native separation
    # for the test tank and omit combat parts of the unit definition.
    defs = game/"gamedata/defs.lua"
    original_defs = (original/"gamedata/defs.lua").read_text(encoding="utf-8")
    defs.write_text("local source = (function()\n" + original_defs + """
end)()
local unit = source.unitdefs.riot_tank_f2
unit.weapons = {}
unit.script = "fixture.lua"
unit.objectname = "riot-tank-f2.glb"
unit.separationdistance = 40
return {unitdefs={riot_tank_f2=unit},movedefs=source.movedefs,weapondefs={noweapon={name="No Weapon",damage={default=0}}},featuredefs={},armordefs={}}
""", encoding="utf-8")
    (game/"objects3d").mkdir(exist_ok=True)
    shutil.copy2(original/"objects3d/riot-tank-f2.glb",game/"objects3d/riot-tank-f2.glb")
    (game/"scripts").mkdir(exist_ok=True)
    (game/"scripts/fixture.lua").write_text("function script.Create() end\n")
    # Recoil initializes LuaRules as a synced/unsynced pair.
    (game/"LuaRules/draw.lua").write_text("-- Diagnostic fixture has no unsynced rules.\n")
    spawns = ",".join(f"{{{x},{z}}}" for x, z in start_positions())
    gadget = GADGET.replace("@ROWS@", str(FORMATION_ROWS)).replace("@SPAWNS@", spawns)
    (game/"LuaRules/Gadgets/unity_path_test.lua").write_text(gadget)
    (game/"LuaUI").mkdir(exist_ok=True)
    (game/"LuaUI/main.lua").write_text("""
local accelerated = false
function Update()
    if not accelerated and Spring.GetGameFrame() >= 2 then
        accelerated = true
        Spring.SendCommands("setspeed 20")
    end
end
""")
    return scratch


def measure_body_gaps(tracks):
    """Conservative lower bound on body clearance from the four box axes."""
    poses = np.array([[(p["x"], p["y"], p["heading"]) for p in track] for track in tracks])
    heading = np.deg2rad(poses[:, :, 2])
    forward = np.stack((np.sin(heading), np.cos(heading)), axis=2)
    right = np.stack((np.cos(heading), -np.sin(heading)), axis=2)
    min_gaps = np.full(poses.shape[1], np.inf)
    for i in range(len(tracks)):
        for j in range(i):
            axes = np.stack((forward[i], right[i], forward[j], right[j]), axis=1)
            center = poses[i, :, :2] - poses[j, :, :2]
            projected = abs(np.einsum("fkc,fc->fk", axes, center))
            for unit in (i, j):
                projected -= TANK_HALF_LENGTH * abs(np.einsum("fkc,fc->fk", axes, forward[unit]))
                projected -= TANK_HALF_WIDTH * abs(np.einsum("fkc,fc->fk", axes, right[unit]))
            min_gaps = np.minimum(min_gaps, projected.max(axis=1))
    return min_gaps


def on_traversable_ground(mask, point):
    x, y = point["x"], point["y"]
    if not (-192 <= x < 192 and -160 <= y < 160):
        return False
    # A center on a shared cell edge may be reported a fraction of a
    # millimeter to either side by Recoil and by the recording conversion.
    for dx in (-.001, .001):
        for dy in (-.001, .001):
            column, row = int((x+192+dx)//2), int((y+160+dy)//2)
            if 0 <= row < mask.shape[0] and 0 <= column < mask.shape[1] and mask[row, column] == 0:
                return True
    return False


def run(scratch, map_name, config, closed):
    start_path = scratch/"start.txt"
    original = (V3/"game/RTSPC.sdd/gamedata/skenario/bukit-start.txt").read_text()
    start = original.replace("Central Hill 1v1 1.0",map_name).replace(
        "skenario=bukit;lawanuji=1;ekonomi=1;", "skenario=unity_path_test;lawanuji=0;ekonomi=0;"
    )
    start_path.write_text(start.replace("GameStartDelay=1;", "GameStartDelay=0;MinSpeed=20;MaxSpeed=20;"))
    log_path = WORK/("closed.log" if closed else "open.log")
    with log_path.open("wb") as stream:
        process = subprocess.Popen([ENGINE/"spring-headless.exe","--isolation","--isolation-dir",scratch,
            "--write-dir",scratch,"--only-local","--nocolor","--hidden",start_path],
            cwd=scratch,stdout=stream,stderr=subprocess.STDOUT)
        try:
            for _ in range(500):
                time.sleep(.35)
                log = log_path.read_text(errors="replace")
                if "UNITY_DONE" in log or process.poll() is not None:
                    break
        finally:
            if process.poll() is None:
                process.terminate()
                process.wait(timeout=10)
    log = log_path.read_text(errors="replace")
    assert "using QTPFS" in log, f"Unexpected pathfinder; {log_path}"
    assert re.search(r"UNITY_CONFIG.*3072.*3072.*tank_f2",log), f"Unexpected Recoil config; {log_path}"
    assert re.search(r"UNITY_DONE[,\s]+1",log), f"Convoy did not complete; {log_path}"
    def position(x,z):
        return dict(x=round(float(x)/8-192,4), y=round(float(z)/8-160,4))
    waypoints = [position(x,z) for x,z in re.findall(r"UNITY_WAY ([\d.]+) ([\d.]+)",log)]
    tracks = [[] for _ in range(TANK_COUNT)]
    for frame,i,x,z,heading in re.findall(r"UNITY_UNIT (\d+) (\d+) ([\d.]+) ([\d.]+) (-?\d+)",log):
        track = tracks[int(i)-1]
        assert int(frame) == len(track), f"Missing position frame; {log_path}"
        track.append(dict(**position(x,z), time=round(int(frame)/30,5), heading=round(int(heading)*360/65536,4)))
    assert len(waypoints) >= 2 and len({len(track) for track in tracks}) == 1 and len(tracks[0]) > 2
    assert math.dist(tuple(waypoints[-1].values()),GOAL) < 4, f"Route did not reach the goal; {log_path}"
    crossings = [p["y"] for p in waypoints if abs(p["x"]) < 20]
    assert crossings, f"Missing central crossing; {log_path}"
    assert min(map(abs,crossings)) >= 76 if closed else max(map(abs,crossings)) <= 6, crossings
    mask = raster_mask(config,closed)
    for track in tracks:
        assert all(on_traversable_ground(mask, p) for p in track), "Tank center crossed a blocked cell"
        convoy_crossings = [abs(p["y"]) for p in track if abs(p["x"]) < 20]
        assert convoy_crossings, "Tank did not cross the center of the map"
        assert min(convoy_crossings) >= 76 if closed else max(convoy_crossings) < 6.1, convoy_crossings[:10]
    brake_start, brake_end = map(int, re.search(r"UNITY_BRAKE, (\d+), (\d+)", log).groups())
    gaps = measure_body_gaps(tracks)
    min_gap = float(gaps.min())
    brake_gap = float(gaps[brake_start:brake_end + 1].min())
    assert min_gap >= MIN_TEST_GAP, f"Tank bodies too close at tick {gaps.argmin()}: {min_gap:.2f} m; {log_path}"
    # Followers may brake or use the other lane. Verify the lead came to a
    # standstill and that the same body-clearance assertion covers the whole hold.
    lead = tracks[0]
    still = [math.hypot(p["x"]-q["x"], p["y"]-q["y"])
             for p, q in zip(lead[brake_end-15:brake_end], lead[brake_end-14:brake_end+1])]
    assert max(still) < .04, f"Lead tank did not stop in the brake test; {log_path}"
    distance = sum(math.dist(tuple(a.values()),tuple(b.values())) for a,b in zip(waypoints,waypoints[1:]))
    print(f"{map_name}: {TANK_COUNT}/{TANK_COUNT} crossed in {tracks[0][-1]['time']:.1f} s; minimum "
          f"body gap {min_gap:.2f} m ({brake_gap:.2f} m during brake)", flush=True)
    return dict(closed=closed,waypoints=waypoints, tracks=[dict(samples=track) for track in tracks],
                distance=round(distance,1),duration=tracks[0][-1]["time"], minGap=round(min_gap,2),
                brakeStart=brake_start/30, brakeEnd=brake_end/30)


if __name__ == "__main__":
    CONFIG = json.loads((WORK/"map-source.json").read_text())
    compiler = WORK/"compiler" if "--reuse-map" in sys.argv else compile_map(CONFIG)
    scratch = setup()
    results = [run(scratch,package_map(compiler,scratch,CONFIG,closed),CONFIG,closed) for closed in (False,True)]
    payload = dict(terrain=CONFIG["heights"], gate=BARRIER, cases=results)
    (ASSETS/"NativeRoutes.json").write_text(json.dumps(payload,separators=(",",":")))
