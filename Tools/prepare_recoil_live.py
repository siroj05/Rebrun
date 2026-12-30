"""Prepare an isolated Recoil game for live orders from the Unity path test."""
import argparse
import os
import hashlib
import json
import shutil
import time

import map_solids
from test_recoil_paths import (
    ASSETS, PROJECT, V3, WORK, compile_map, map_dimensions, package_map, setup,
    start_positions, raster_mask,
)


PRODUCTION_IRON = 6000
# Unit cap per team, read by the engine from the maxunits modoption (user 2026-12-21: "maksimal unit dibuat 500 per tim").
# A squad counts as its number of troopers (user 2026-12-22), see recoil_batas_unit.lua. The variable is for tests.
MAX_UNITS = int(os.environ.get("EXPERIMENTAL_MAX_UNITS", "500"))
PRODUCTION_ENERGY = 24000


def stage(key):
    # Read by Unity (RecoilMoveSession) for the loading screen.
    print("STAGE " + key, flush=True)


def terrain_signature(config, ground):
    # Only what compile_map reads: heights, size, blockers and the ground image. Titles, flora,
    # starts and deposits can change without the ~1.5 min Recoil map compile.
    digest = hashlib.sha1()
    digest.update(b"height-range-2")   # bump when compile_map changes its output for the same inputs
    digest.update(json.dumps({key: config.get(key) for key in ("width", "depth", "heights", "blockers")},
                             sort_keys=True).encode())
    digest.update(ground.read_bytes())
    return digest.hexdigest()


def remove_old_sessions(keep):
    # Each session is a ~220 MB isolated copy of the game; keep the last half day for debugging.
    cutoff = time.time() - 12 * 3600
    for folder in WORK.glob("recoil-live-*"):
        if folder != keep and folder.is_dir() and folder.stat().st_mtime < cutoff:
            shutil.rmtree(folder, ignore_errors=True)


def prepare(port, token, closed, map_key="galangan", faction2=False, production_test=False, fire_test=False, spectator=False,
            players=2, factions=None, slope_test=False, sandbox=False):
    # Every map other than Galangan Runtuh is a generated terrain folder with its own Map.json.
    desert = map_key != "galangan"
    folder = ASSETS / map_key
    config = json.loads((folder / "Map.json" if desert else WORK / "map-source.json").read_text(encoding="utf-8"))
    width, _, depth = map_dimensions(config)
    stage("copy")
    scratch = setup(WORK / f"recoil-live-{port}")
    remove_old_sessions(scratch)
    compiler = WORK / (f"compiler-{map_key}" if desert else "compiler")
    if desert:
        ground = folder / "Ground.jpg"
        smf = compiler / "galangan.smf"
        signature_file = compiler / "terrain.sha1"
        signature = terrain_signature(config, ground)
        known = signature_file.read_text(encoding="ascii").strip() if signature_file.is_file() else None
        if known is None and smf.is_file() and smf.stat().st_mtime >= max(ground.stat().st_mtime, (folder / "Map.json").stat().st_mtime):
            known = signature   # compiled before signatures existed and still newer than its sources
        if not smf.is_file() or known != signature:
            stage("compile")
            compiler = compile_map(config, compiler, ground)
        # Only when it changed: a second session that reads the file while it is being rewritten finds it empty
        # and would compile the whole map again (minutes).
        if known != signature or not signature_file.is_file():
            signature_file.write_text(signature, encoding="ascii")
    elif not (compiler / "galangan.smf").is_file():
        stage("compile")
        compiler = compile_map(config)
    stage("package")
    # Houses, wrecks and woods (Tools/map_solids.py). EXPERIMENTAL_PENGHALANG=0 leaves them out, for before/after tests.
    solids = map_solids.build(folder, config) if desert and os.environ.get("EXPERIMENTAL_PENGHALANG", "1") != "0" else None
    map_name = package_map(compiler, scratch, config, closed, config.get("title", "Wadi Merah") + " QTPFS" if desert else None, solids)
    game = scratch / "games/RTSPC.sdd"
    original_game = V3 / "game/RTSPC.sdd"
    if faction2:
        (game / "LuaRules/Gadgets/unity_path_test.lua").unlink()
        prepare_faction2(scratch, game, original_game, config, map_name, port, token, production_test, fire_test, spectator, map_key,
                         players, factions, slope_test, sandbox)
        return

    # A small native buffer catches crossing and turning hulls. The traffic
    # controller handles approach speed within each army.
    defs = game / "gamedata/defs.lua"
    # Use the actual Riot Tank weapons and turret. The Medium Tank definition is
    # present for the v3 AI's walkability probe and never spawned in this test.
    defs.write_text("local source = (function()\n" + (original_game / "gamedata/defs.lua").read_text(encoding="utf-8")
                    + f"""
end)()
local riot = source.unitdefs.riot_tank_f2
local medium = source.unitdefs.medium_tank
for _, move in ipairs(source.movedefs) do
    if move.name == "tank_f2" then
        -- This test uses the long Riot hull, not the shared square F2 footprint.
        move.footprintz = 4
        break
    end
end
riot.footprintz = 4
-- Unity draws tracers using the headless projectile positions.
local cannon = source.weapondefs.rts_riot_tank_f2
cannon.model = nil
cannon.explosiongenerator = nil
medium.script = "fixture.lua"
medium.objectname = riot.objectname
medium.weapons = {{}}
riot.separationdistance = 16
riot.pushresistant = true
return {{
    unitdefs = {{riot_tank_f2 = riot, medium_tank = medium}},
    movedefs = source.movedefs, weapondefs = {{
        rts_riot_tank_f2 = cannon, noweapon = {{name = "No Weapon", damage = {{default = 0}}}},
    }}, featuredefs = {{}},
    armordefs = {{ringan = {{"riot_tank_f2"}}, berat = {{"medium_tank"}}}},
}}
""", encoding="utf-8")
    shutil.copytree(original_game / "LuaRules/ai", game / "LuaRules/ai", dirs_exist_ok=True)
    # All live opponents share a unit type. Use stock speed for the squad's
    # nominal speed so a temporary traffic brake never propagates to the squad.
    squad = game / "LuaRules/ai/gerak_regu.lua"
    code = squad.read_text(encoding="utf-8")
    live_speed = "local normal = laju[u] and laju[u].normal or (tipe and tipe.maxSpeed) or UnitDefs[sp.GetUnitDefID(u)].speed"
    assert live_speed in code
    squad.write_text(code.replace("            local tipe = not laju[u] and sp.GetUnitMoveTypeData(u)\n", "")
                     .replace(live_speed, "local normal = UnitDefs[sp.GetUnitDefID(u)].speed"), encoding="utf-8")
    shutil.copy2(original_game / "LuaRules/Gadgets/unit_script.lua", game / "LuaRules/Gadgets")
    shutil.copy2(original_game / "scripts/unit_fraksi1.lua", game / "scripts/unit_fraksi1.lua")
    shutil.copy2(original_game / "objects3d/riot-tank-f2.glb.lua", game / "objects3d")
    (game / "unittextures").mkdir(exist_ok=True)
    for texture in ("riot-tank-f2-tex1.png", "riot-tank-f2-tex2.png"):
        shutil.copy2(original_game / "unittextures" / texture, game / "unittextures")

    positions = config["spawns"] if desert else start_positions()
    placements = ",".join(f"{{{x},{z}}}" for x, z in positions)
    opponent = (PROJECT / "Tools/recoil_unity_opponent.lua").read_text(encoding="utf-8")
    (game / "LuaRules/Gadgets/unity_opponent.lua").write_text(
        opponent.replace("@PLAYER_SPAWNS@", placements).replace("@PLAYABLE_X@", str(width * 8))
        .replace("@PLAYABLE_Z@", str(depth * 8)), encoding="utf-8")
    (game / "LuaRules/Gadgets/unity_path_test.lua").write_text(f"""
function gadget:GetInfo() return {{name="Unity live formation", layer=900, enabled=true}} end
if not gadgetHandler:IsSyncedCode() then return end
local spawn = {{{placements}}}
function gadget:GameStart()
    Spring.SetGlobalLos(0, true)
    for _, location in ipairs(spawn) do
        local x, z = location[1], location[2]
        assert(Spring.CreateUnit("riot_tank_f2", x, Spring.GetGroundHeight(x, z), z, 1, 0))
    end
end
""", encoding="utf-8")
    shutil.copy2(PROJECT / "Tools/recoil_unity_traffic.lua", game / "LuaRules/Gadgets/unity_traffic.lua")

    # Export just the click planner from a copy of the original v3 module (v3 itself is untouched).
    # The test tank is 7.0 m long and 3.7 m wide, so slots get separate spacing across (side)
    # and along (depth) the move direction instead of one square spacing.
    formation = (V3 / "game/RTSPC.sdd/LuaUI/formasi.lua").read_text(encoding="utf-8")
    signature = "local function clickFormation(units, target, queued)"
    spacing = "local spacing = (footprint + 2) * Game.squareSize"
    grid = "local side, depth = col * spacing, row * spacing"
    assert signature in formation and spacing in formation and grid in formation
    assert formation.rstrip().endswith("return M")
    formation = formation.replace(signature, signature.replace("queued)", "queued, sideSpacing, depthSpacing)"), 1)
    formation = formation.replace(grid, "local side, depth = col * (sideSpacing or spacing), row * (depthSpacing or spacing)", 1)
    formation = formation.rstrip()[:-len("return M")] + "M.PlanMove = clickFormation\nreturn M\n"
    (game / "LuaUI/formasi.lua").write_text(formation, encoding="utf-8")
    (game / "LuaUI/main.lua").write_text((PROJECT / "Tools/recoil_unity_live.lua").read_text(encoding="utf-8-sig"),
                                        encoding="utf-8")
    (game / "LuaUI/unity_config.lua").write_text(
        f'return {{port={port}, token="{token}", count={len(positions)}, playableZ={depth * 8}}}', encoding="ascii")

    original = (original_game / "gamedata/skenario/bukit-start.txt").read_text(encoding="utf-8")
    start = original.replace("Central Hill 1v1 1.0", map_name).replace("GameStartDelay=1;", "GameStartDelay=0;")
    (scratch / "start.txt").write_text(start, encoding="ascii")
    (scratch / "bridge.cfg").write_text(
        f"LuaSocketEnabled = 1\nTCPAllowConnect = 127.0.0.1:{port}\n"
        "TCPAllowListen = \nUDPAllowConnect = \nUDPAllowListen = \n",
        encoding="ascii",
    )


WALKER_MG_F1_RIG = """-- Rig Gatling Walker F1 (experimental, Tech 2). Model: blender-assets/fraksi-1/walker-mg-kembar (GPT's Walker 07),
-- packaged 1:1 by paket_walker_mg_f1.py. Two legs, walked by Unity's RobotGait (gait clip robot-mg-t2-f1.json, the
-- Blender run: 3.63 m per cycle, 4.95 m/s). Script: scripts/walker_mg_f1.lua (two rotary guns).
return {min = -10, max = 25, hentak = .089, putaran = 1440}
"""


def prepare_walker_mg_f1(game, defs_code):
    """Gatling Walker F1, Tech 2 anti-infantry walker (user 2026-12-20: "masukin ke game ... 1:1 ama blender ...
    pasang camo"; role and stats are Claude's proposal accepted with "iya"). GPT's model as it is, built in the
    Advanced Robot Factory. Inserted right before the "Ruang pemisah" tail, so the Siege Walker and the Tech 2 robot
    factory already exist. Returns defs.lua with the unit added."""
    source = PROJECT / "Tools/recoil_units/robot_mg_t2_f1"
    for folder in ("objects3d", "unittextures", "unitpics"):
        for file in (source / folder).iterdir():
            shutil.copy2(file, game / folder / file.name)
    (game / "gamedata/robot_mg_t2_f1-rig.lua").write_text(WALKER_MG_F1_RIG, encoding="utf-8")
    shutil.copy2(PROJECT / "Tools/recoil_walker_mg_f1.lua", game / "scripts/walker_mg_f1.lua")
    file = game / "gamedata/ikon_unit.lua"
    code = file.read_text(encoding="utf-8-sig")
    old = '    robot_skirmisher = "robot",\n'
    assert code.count(old) == 1, "ikon_unit.lua changed in v3"
    file.write_text(code.replace(old, old + '    robot_mg_t2_f1 = "robot",\n', 1), encoding="utf-8")
    tail = "-- Ruang pemisah antarkendaraan"
    assert defs_code.count(tail) == 1, "defs.lua changed in v3"
    block = """-- Experimental: Gatling Walker F1 (Tech 2, user 2026-12-20). Claude's proposal: the fastest Tech 2 robot (the Blender run,
-- 4.95 m/s; Siege Walker 2.3), escorts the slow Tech 2 army against infantry. Two rotary guns, bursts of 16 x 14
-- every 2 s (about 112 DPS against infantry before the scatter); small-arms rule below: x.4 against light vehicles, x.25 against heavy. 27 m.
do
    local function salin(t)
        if type(t) ~= "table" then return t end
        local hasil = {}
        for k, v in pairs(t) do hasil[k] = salin(v) end
        return hasil
    end
    local elmo, fps = 8, 30
    local def = salin(units.robot_assault_t2_f1)
    def.name, def.description = "Gatling Walker", "Tech 2 anti-infantry walker. Two rotary guns"
    def.objectname, def.buildpic, def.script = "robot-mg-t2-f1.glb", "robot-mg-t2-f1.png", "walker_mg_f1.lua"
    def.health, def.metalcost, def.energycost, def.buildtime = 1600, 380, 1500, 30 * fps
    def.speed, def.maxacc, def.turnrate = 4.95 * elmo, 3 * elmo / (fps * fps), 90 * 65536 / (360 * fps)
    def.sightdistance = 40 * elmo
    def.movementclass = "robot_mg_t2_f1"
    def.collisionvolumescales, def.collisionvolumeoffsets = "32 42 32", "0 21 0"
    def.customparams = {duduki = "1", turret_speed = "120", tier = "2"}
    def.weapons = {{name = "rts_robot_mg_t2_f1", onlytargetcategory = "DARAT", mainDir = "0 0 1", maxAngleDif = 360}}
    def.corpse = nil
    units.robot_mg_t2_f1 = def
    local gun = salin(weapons.rts_pengintai)
    -- Bursts with scatter (user 2026-12-20: "pelurunya ngeburst terus aimnya mencar mencar menyebar"): 16 rounds in
    -- about 1 s, then a pause (2 s cycle), same 112 DPS on paper. Spray about 6 degrees (Recoil angle units, 65536 a
    -- full turn), so at 27 m the rounds land over a few metres and part of them miss.
    gun.name, gun.range, gun.reloadtime = "Twin Rotary Guns", 27 * elmo, 2
    gun.burst, gun.burstrate = 16, .066
    gun.accuracy, gun.sprayangle = 300, 1100
    gun.damage = {default = 14}
    weapons.rts_robot_mg_t2_f1 = gun
    movement[#movement + 1] = {name = "robot_mg_t2_f1", footprintx = 2, footprintz = 2, speedmodclass = 1,
        maxslope = 30, maxwaterdepth = 0}
    table.insert(units.pabrik_t2_robot.buildOptions, "robot_mg_t2_f1")
    table.insert(fraksi.armor.berat, "robot_mg_t2_f1")
end

"""
    return defs_code.replace(tail, block + tail, 1)

SNIPER_F1_RIG = """-- Rig Sniper Mech F1 (experimental, Tech 2 skirmisher). Model: blender-assets/fraksi-1/mech-sniper, packaged 1:1 by
-- paket_sniper_f1.py. Two legs, walked by Unity's RobotGait (gait clip robot-sniper-t2-f1.json, the Blender run:
-- 6.34 m per cycle, 7.925 m/s). Script: scripts/sniper_f1.lua (turret, elevasi, barrel kick 0.134 m).
return {min = -10, max = 20, hentak = .134}
"""


def prepare_sniper_f1(game, defs_code):
    """Sniper Mech F1, Tech 2 skirmisher (user 2026-12-20: "skirmisher tech 2 fraksi 1 udah jadi, masukin game tanpa
    ada yang dikurangi"). The model as it is (16,278 triangles, ghillie nets included), built in the Advanced Robot
    Factory. Stats are Claude's proposal. One hitscan BeamLaser; Unity draws the beam from the "laser" combat event
    (recoil_unity_faction2_fx.lua, LaserBeams.cs). Inserted right before the "Ruang pemisah" tail."""
    source = PROJECT / "Tools/recoil_units/robot_sniper_t2_f1"
    for folder in ("objects3d", "unittextures", "unitpics"):
        for file in (source / folder).iterdir():
            shutil.copy2(file, game / folder / file.name)
    (game / "gamedata/robot_sniper_t2_f1-rig.lua").write_text(SNIPER_F1_RIG, encoding="utf-8")
    shutil.copy2(PROJECT / "Tools/recoil_sniper_f1.lua", game / "scripts/sniper_f1.lua")
    file = game / "gamedata/ikon_unit.lua"
    code = file.read_text(encoding="utf-8-sig")
    old = '    robot_skirmisher = "robot",\n'
    assert code.count(old) == 1, "ikon_unit.lua changed in v3"
    file.write_text(code.replace(old, old + '    robot_sniper_t2_f1 = "robot",\n', 1), encoding="utf-8")
    tail = "-- Ruang pemisah antarkendaraan"
    assert defs_code.count(tail) == 1, "defs.lua changed in v3"
    block = """-- Experimental: Sniper Mech F1 (Tech 2 skirmisher, user 2026-12-20). Claude's proposal: outranges everything that shoots
-- straight (62 m; Sniper Team 48 m, Siege Walker / tanks less) and runs at the Blender run speed (7.925 m/s), so it can
-- keep its distance; fragile (900 HP) once caught. One laser every 6 s, 450 damage to any armour (75 DPS).
do
    local function salin(t)
        if type(t) ~= "table" then return t end
        local hasil = {}
        for k, v in pairs(t) do hasil[k] = salin(v) end
        return hasil
    end
    local elmo, fps = 8, 30
    local def = salin(units.robot_assault_t2_f1)
    def.name, def.description = "Sniper Mech", "Tech 2 skirmisher. Long-range laser"
    def.objectname, def.buildpic, def.script = "robot-sniper-t2-f1.glb", "robot-sniper-t2-f1.png", "sniper_f1.lua"
    def.health, def.metalcost, def.energycost, def.buildtime = 900, 450, 2500, 35 * fps
    def.speed, def.maxacc, def.turnrate = 7.925 * elmo, 4 * elmo / (fps * fps), 120 * 65536 / (360 * fps)
    def.sightdistance = 64 * elmo
    def.movementclass = "robot_sniper_t2_f1"
    def.collisionvolumescales, def.collisionvolumeoffsets = "32 46 32", "0 23 0"
    def.customparams = {duduki = "1", turret_speed = "60", tier = "2"}
    def.weapons = {{name = "rts_robot_sniper_t2_f1", onlytargetcategory = "DARAT", mainDir = "0 0 1", maxAngleDif = 360}}
    def.corpse = nil
    units.robot_sniper_t2_f1 = def
    local gun = salin(weapons.rts_robot_skirmisher)
    gun.name, gun.weapontype, gun.range, gun.reloadtime = "Sniper Laser", "BeamLaser", 62 * elmo, 6
    gun.beamtime, gun.beamttl, gun.rgbcolor, gun.thickness, gun.corethickness = .33, 0, "0.2 0.6 1", 3, .3
    gun.accuracy, gun.sprayangle, gun.burst, gun.areaofeffect = 0, 0, 1, 8
    gun.damage = {default = 450}
    gun.customparams = gun.customparams or {}
    gun.customparams.fx_jejak, gun.customparams.fx_unity = nil, "laser"
    weapons.rts_robot_sniper_t2_f1 = gun
    movement[#movement + 1] = {name = "robot_sniper_t2_f1", footprintx = 2, footprintz = 2, speedmodclass = 1,
        maxslope = 30, maxwaterdepth = 0}
    table.insert(units.pabrik_t2_robot.buildOptions, "robot_sniper_t2_f1")
    table.insert(fraksi.armor.berat, "robot_sniper_t2_f1")
end

"""
    return defs_code.replace(tail, block + tail, 1)



def prepare_skirmisher_f2(game, defs_code):
    """Rail Skirmisher F2 (user 2026-12-25, blender-assets/skirmisher-railgun-f2: "ini skirmisher gantiin yang lama senjatanya
    railgun"). A walker built after a drawing, with the paint of that drawing, packaged 1:1 by paket_skirmisher_f2.py. It takes the
    place of the F2 Sniper (one infantryman, before that the Marksman Robot F2) and keeps its key, so the AI treats it as before.
    Returns defs.lua with the unit added."""
    source = PROJECT / "Tools/recoil_units/robot_skirmisher_f2"
    for folder in ("objects3d", "unittextures", "unitpics"):
        for file in (source / folder).iterdir():
            shutil.copy2(file, game / folder / file.name)
    shutil.copy2(source / "robot_skirmisher_f2-rig.lua", game / "gamedata/robot_skirmisher_f2-rig.lua")
    shutil.copy2(PROJECT / "Tools/recoil_robot_skirmisher_f2.lua", game / "scripts/robot_skirmisher_f2.lua")
    anchor = 'table.insert(units.pabrik_robot.buildOptions, "robot_skirmisher")\n'
    assert anchor in defs_code, "defs.lua changed in v3"
    return defs_code.replace(anchor, anchor + """
-- Experimental: Rail Skirmisher F2 in place of the F2 Sniper (2026-12-25). Cost, build time, health, range, sight, damage, reload
-- and top speed are the Sniper's (user 2026-12-09: "gua pilih stat B"): it outranges its own sight (48 m), so shots past 48 m need
-- a spotter. A railgun hits at once, so the round is a beam of one frame; the unit script charges it during the reload.
-- Claude's proposal: 140 degrees/s (300). Its body is bigger but its shots never miss: with the Sniper's 140 health it wins 50 % of
-- 400 simulated duels at equal cost, the Sniper 54 % (better against infantry, a little worse against scouts). From 155 up it wins
-- three of four. Three of them lose to one Medium Tank.
do
    local elmo, fps = 8, 30
    local function salin(t)
        if type(t) ~= "table" then return t end
        local hasil = {}
        for k, v in pairs(t) do hasil[k] = salin(v) end
        return hasil
    end
    local def = salin(units.robot_skirmisher)
    def.name, def.description = "Rail Skirmisher", "Railgun walker, needs a spotter beyond 48 m"
    def.objectname, def.buildpic, def.script = "robot-skirmisher-f2.glb", "robot-skirmisher-f2.png", "robot_skirmisher_f2.lua"
    def.corpse, def.featuredefs = nil, nil
    def.movementclass, def.footprintx, def.footprintz = "robot_skirmisher_f2", 3, 3
    movement[#movement + 1] = {name = "robot_skirmisher_f2", footprintx = 3, footprintz = 3, speedmodclass = 1,
        maxslope = 28, maxwaterdepth = 0}
    -- the body with its arms, without the gun and the antenna: 2.5 x 2.1 m, 3.9 m tall
    def.collisionvolumetype, def.collisionvolumescales, def.collisionvolumeoffsets = "Box", "20 31 17", "0 0 0"
    def.health = 140
    def.speed, def.maxacc, def.turnrate = 3 * elmo, 4 * elmo / (fps * fps), 140 * 65536 / (360 * fps)
    def.customparams.dasar, def.customparams.fraksi, def.customparams.turret_speed = "robot_skirmisher", "2", "120"
    def.weapons[1].name, def.weapons[1].maxAngleDif = "rts_robot_skirmisher_f2", 360
    units.robot_skirmisher_f2 = def
    local gun = salin(weapons.rts_robot_skirmisher)
    gun.name, gun.weaponType, gun.range, gun.reloadtime = "Railgun", "BeamLaser", 60 * elmo, 5
    gun.beamtime, gun.beamttl, gun.minintensity = 1 / fps, 0, 1          -- one hit, as strong at every distance
    gun.accuracy, gun.sprayangle = 0, 0
    gun.damage = {default = 160, berat = 160 * .8, bangunan = 160 * .6}
    gun.customparams = gun.customparams or {}
    -- Unity draws the shot and its hit from the "rel" event (recoil_unity_faction2_fx.lua), not from v3's hit event.
    gun.customparams.fx_jejak, gun.customparams.fx_unity, gun.customparams.efek_benturan_baja = nil, "rel", "0"
    weapons.rts_robot_skirmisher_f2 = gun
    table.insert(units.pabrik_robot_f2.buildOptions, "robot_skirmisher_f2")
    padananF2.robot_skirmisher_f2 = "robot_skirmisher"
    table.insert(fraksi.armor.ringan, "robot_skirmisher_f2")
end
""", 1)


ARTILLERY_ROBOT_RIG = """-- Rig Artillery Robot F1 (experimental). Model: blender-assets/fraksi-1/robot-artileri-f1 (Gemini, 2026-12-09).
-- Four legs, walked by Unity's RobotGait. Recoil only turns the turret (badan) and lifts the barrel (laras).
return {
    min = 0, max = 50, roda = {kiri = {}, kanan = {}}, track = {},
    putar_badan = {bagian = "badan", min_deg = -180, max_deg = 180},
    recoil = {piece = "laras", jarak = 2.4, pulih = 5},
}
"""


def prepare_artillery_robot(game, defs_code):
    """Artillery Robot F1, only in experimental (user 2026-12-09: "lanjut masukin ke game"). Four-legged walker with
    a turret mortar: range 15-75 m, 120 damage in a 4 m blast every 6 s. No wreck: there is no
    robot-artileri-bangkai.glb, so it blows apart and leaves nothing (user: "hancur aja jadi berkeping keping").
    Model, textures and build picture come from Tools/recoil_units/robot_artileri. Returns defs.lua with the unit added."""
    source = PROJECT / "Tools/recoil_units/robot_artileri"
    for folder in ("objects3d", "unittextures", "unitpics"):
        for file in (source / folder).iterdir():
            shutil.copy2(file, game / folder / file.name)
    (game / "gamedata/robot_artileri-rig.lua").write_text(ARTILLERY_ROBOT_RIG, encoding="utf-8")
    # Its own minimum range (15 m) in place of the shared 30 m: the unit script's aim and the arc gadget's target check.
    for path, old, new in (
        ("scripts/unit_fraksi1.lua", "    if distant and jarak < lontar.jarakMin then return end\n",
         "    if distant and jarak < (tonumber(WeaponDefs[def.weapons[weapon].weaponDef].customParams.jarak_min)"
         " or lontar.jarakMin) then return end\n"),
        ("LuaRules/Gadgets/lintasan_meriam.lua",
         "    return x ~= nil and tx ~= nil and (tx - x)^2 + (tz - z)^2 >= lontar.jarakMin^2, priority\n",
         "    local min = tonumber(WeaponDefs[weapon].customParams.jarak_min) or lontar.jarakMin\n"
         "    return x ~= nil and tx ~= nil and (tx - x)^2 + (tz - z)^2 >= min^2, priority\n"),
        ("gamedata/ikon_unit.lua", '    robot_skirmisher = "robot",\n',
         '    robot_skirmisher = "robot",\n    robot_artileri = "artileri",\n'),
    ):
        file = game / path
        code = file.read_text(encoding="utf-8-sig")
        assert code.count(old) == 1, f"{path} changed in v3"
        file.write_text(code.replace(old, new, 1), encoding="utf-8")
    anchor = 'table.insert(units.pabrik_robot.buildOptions, "robot_skirmisher")\n'
    assert anchor in defs_code, "defs.lua changed in v3"
    return defs_code.replace(anchor, anchor + """
-- Experimental: Artillery Robot F1 (user 2026-12-09). Stats proposed by Claude, the user said "lanjut masukin ke game".
-- Out-ranges every T1 robot but cannot hit anything closer than 15 m, and sees only 35 m, so it needs spotters.
do
    local function salin(t)
        if type(t) ~= "table" then return t end
        local hasil = {}
        for k, v in pairs(t) do hasil[k] = salin(v) end
        return hasil
    end
    local elmo, fps = 8, 30
    local def = salin(units.robot_skirmisher)
    def.name, def.description = "Artillery Robot", "Walking mortar. Area damage. Minimum range: 15 m"
    def.objectname, def.buildpic = "robot-artileri.glb", "robot-artileri.png"
    def.health, def.metalcost, def.energycost, def.buildtime = 260, 130, 440, 13 * fps
    def.speed, def.maxacc, def.turnrate = 1.8 * elmo, 2.5 * elmo / (fps * fps), 120 * 65536 / (360 * fps)
    def.sightdistance = 40 * elmo
    def.footprintx, def.footprintz, def.movementclass = 2, 2, "robot_artileri"
    def.collisionvolumescales, def.collisionvolumeoffsets = "20 16 20", "0 9 0"
    def.customparams = {duduki = "1", turret_speed = "90", lontar = "1"}
    def.weapons = {{name = "rts_robot_artileri", onlytargetcategory = "DARAT", mainDir = "0 0 1", maxAngleDif = 360}}
    units.robot_artileri = def
    local weapon = salin(weapons.rts_artileri_ringan)
    weapon.name, weapon.range, weapon.reloadtime = "Walker Mortar", 75 * elmo, 6
    weapon.areaofeffect = 4 * elmo
    weapon.damage = {default = 120, berat = 100, bangunan = 120}
    weapon.craterareaofeffect, weapon.cratermult, weapon.craterboost = 32, 6, 0
    weapon.customparams.jarak_min = tostring(15 * elmo)
    weapons.rts_robot_artileri = weapon
    movement[#movement + 1] = {name = "robot_artileri", footprintx = 2, footprintz = 2, speedmodclass = 1,
        maxslope = 28, maxwaterdepth = 0}
    table.insert(units.pabrik_robot.buildOptions, "robot_artileri")
    table.insert(fraksi.armor.ringan, "robot_artileri")
end
""", 1)


RAIDER_ROBOT_RIG = """-- Rig Raider Robot F1 (experimental). Model: blender-assets/fraksi-1/robot-raider-f1 (Gemini, 2026-12-10).
-- Four legs, walked by Unity's RobotGait. Recoil turns the body (badan) and tilts the twin gun (laras).
return {
    min = -10, max = 25, roda = {kiri = {}, kanan = {}}, track = {},
    putar_badan = {bagian = "badan", min_deg = -180, max_deg = 180},
    recoil = {piece = "laras", jarak = .6, pulih = 10},
}
"""


def prepare_raider_robot(game, defs_code):
    """Raider Robot of Faction I, only in experimental (user 2026-12-10: "iya boleh, lanjut" to Claude's stats, "integrasikan
    ke game" for this model). Fast four-legged raider with a twin autocannon: 6-round burst alternating barrels, bonus
    against economy buildings. No wreck (no -bangkai.glb). Model, textures and build picture come from
    Tools/recoil_units/robot_raider. Faction II had its own robot until 2026-12-25, now it has a car (prepare_raider_f2).
    Returns defs.lua with the unit added."""
    source = PROJECT / "Tools/recoil_units/robot_raider"
    for folder in ("objects3d", "unittextures", "unitpics"):
        for file in (source / folder).iterdir():
            shutil.copy2(file, game / folder / file.name)
    (game / "gamedata/robot_raider-rig.lua").write_text(RAIDER_ROBOT_RIG, encoding="utf-8")
    for path, old, new in (
        ("gamedata/ikon_unit.lua", '    robot_skirmisher = "robot",\n',
         '    robot_skirmisher = "robot",\n    robot_raider = "robot",\n'),
        ("LuaRules/ai/militer.lua", '    pengintai = "scout", tank_ringan = "raider",',
         '    pengintai = "scout", tank_ringan = "raider", robot_raider = "raider",'),
    ):
        file = game / path
        code = file.read_text(encoding="utf-8-sig")
        assert code.count(old) == 1, f"{path} changed in v3"
        file.write_text(code.replace(old, new, 1), encoding="utf-8")
    anchor = 'table.insert(units.pabrik_robot.buildOptions, "robot_skirmisher")\n'
    assert anchor in defs_code, "defs.lua changed in v3"
    return defs_code.replace(anchor, anchor + """
-- Experimental: Raider Robot F1 (user 2026-12-10). Cheaper and a little weaker than the Light Tank (DPS 22.5 vs 27),
-- walks at the Blender demo speed (6 m/s) so Unity plays the demo walk 1:1. The Raider F2 further down starts from it.
do
    local function salin(t)
        if type(t) ~= "table" then return t end
        local hasil = {}
        for k, v in pairs(t) do hasil[k] = salin(v) end
        return hasil
    end
    local elmo, fps = 8, 30
    local def = salin(units.robot_skirmisher)
    def.name, def.description = "Raider Robot", "Fast raider. Twin autocannon, bonus against economy buildings"
    def.objectname, def.buildpic = "robot-raider.glb", "robot-raider.png"
    def.health, def.metalcost, def.energycost, def.buildtime = 260, 100, 330, 9 * fps
    def.speed, def.maxacc, def.turnrate = 6 * elmo, 9 * elmo / (fps * fps), 300 * 65536 / (360 * fps)
    def.sightdistance = 44 * elmo
    def.footprintx, def.footprintz, def.movementclass = 2, 2, "robot_raider"
    def.collisionvolumescales, def.collisionvolumeoffsets = "21 18 21", "0 9 0"
    def.customparams = {duduki = "1", turret_speed = "180", peran_tempur = "raider", ganti_moncong = "tembak"}
    def.weapons = {{name = "rts_robot_raider", onlytargetcategory = "DARAT", mainDir = "0 0 1", maxAngleDif = 360}}
    units.robot_raider = def
    local weapon = salin(weapons.rts_pengintai)
    weapon.name, weapon.range, weapon.reloadtime = "Twin Autocannon", 24 * elmo, 2.4
    weapon.burst, weapon.burstrate = 6, .2
    weapon.damage = {default = 9, berat = 9 * .5, bangunan = 9 * .5}
    weapon.customparams.bonus_ekonomi = "1.6"
    weapons.rts_robot_raider = weapon
    movement[#movement + 1] = {name = "robot_raider", footprintx = 2, footprintz = 2, speedmodclass = 1,
        maxslope = 28, maxwaterdepth = 0}
    table.insert(units.pabrik_robot.buildOptions, "robot_raider")
    table.insert(fraksi.armor.ringan, "robot_raider")
end
""", 1)


# Infantry squads (user 2026-12-12: CoH-style squads; "jumlah dalam regu harus bisa dinamis"). One Recoil unit = one
# squad; Unity draws its troopers around it (SquadTroopers.cs) from each model's Blender clips.
# - A squad REPLACES an existing unit with the same role (user 2026-12-12: "regu ini perannya sama hanya mengganti unit
#   yang sekarang"): `replace=True` keeps the unit key, so the factories, the AI roles and every other reference keep
#   working. Option A (user 2026-12-12): the squad's own cost and stats, not the old unit's.
# - A squad can mix trooper types (user 2026-12-12: "bazooka bisa aja isinya 5, 2 bazooka 3 pengawal"): `members`
#   lists each type with its model, count, HP and weapon. Each type is one Recoil weapon; its burst is the number of
#   that type still alive (Tools/recoil_regu.lua). Formation slots follow the member order (first = front).
# - Stats are PER TROOPER (Company of Heroes); fallen troopers come back as the same type when the squad heals at a
#   Command Core (user 2026-12-12).
# Each model needs Tools/recoil_units/<model with _>/ and Assets/Resources/Faction2/Squads/<model>.json, both made by
# Tools/buat_regu.py. Fields: key, replace, test (sandbox only, not in a factory), name, description, base (unit copied
# when not replacing), factory, armour class, iron, energy, build seconds, speed m/s, members (model, count, hp,
# weapon: copied weapon, name, damage per shot, reload s, range m, optional vs = damage multiplier per armour class).
# Guns carried by infantry that are weak against vehicles (user 2026-12-20: x.4 light, x.25 heavy). The rule goes by the
# weapon's name, so a new rifle must be listed here (the Assault Rifle was missing until 2026-12-25).
SMALL_ARMS = ("Rifle", "Submachine Gun", "Assault Rifle", "Twin Battle Rifle", "Heavy Machine Gun", "Twin Machine Guns",
              "Twin Rotary Guns")   # the last one: Gatling Walker F1
# Armed units that keep their own sight; every other tank and walker sees 35 m like infantry (user 2026-12-30). Seeing is the
# job of scouts, raiders and snipers. A new unit of these kinds must be listed here.
KEEP_SIGHT = ("pengintai", "pengintai_f2", "robot_raider", "raider_f2", "robot_skirmisher", "robot_skirmisher_f2", "robot_sniper_t2_f1")
HEAVY_MG = dict(base="rts_robot_infanteri", name="Heavy Machine Gun", damage=6, reload=.24, range=26)
# spread=2.5 (2026-12-25, with the aim fix in recoil_regu.lua): rockets scatter 2.5 times as wide as bullets, .1 m close by and
# .8 m at full range. At 22 m they still hit vehicles 93 times in 100 and troopers about 6 times in 10. With the scatter of
# bullets the bazooka squads drew with Infantry Squads, the unit that has to stop them; now those win 85 duels in 100.
BAZOOKA = dict(base="rts_robot_roket", name="Bazooka", damage=80, reload=2.5, range=26, stationary=True, spread=2.5,
               vs=dict(berat=1.25, bangunan=1.2))
ESCORT_RIFLE = dict(base="rts_robot_infanteri", name="Rifle", damage=10, reload=.6, range=26)
# Faction 2 bazooka since 2026-12-25 (user: "bazooka menembak 4 kali dengan jeda 2 detik, setelah 4 bazookanya menembak
# reload 5 detik"): `magazine` = rounds per trooper, seconds between them, seconds from the last one to the next.
# Tools/recoil_regu.lua keeps the count; reload here is only the average (11 s for 4 rounds) for cards and estimates.
# 88 per rocket keeps the 32 DPS of the old one (80 every 2.5 s) over the whole cycle.
BAZOOKA_F2 = dict(base="rts_robot_roket", name="Bazooka", damage=88, reload=2.75, range=26, stationary=True,
                  spread=2.5, magazine=(4, 2, 5), vs=dict(berat=1.25, bangunan=1.2))
# The Marksman Robot's Coil Rifle (110 per shot, 48 m, x.8 heavy, x.6 buildings). Each of the two snipers fires every
# 6.4 s, so the team still lands one round per 3.2 s like the robot did (34 DPS).
# Faction 2 assault rifle: more damage up close than the F1 Rifle/HMG. Since 2026-12-25 six rifles instead of five SMGs,
# same totals: 6 x 4.2 per .2 s = 126 DPS (was 125). Range 25 m (was 20; F1 has 26), approved by the user 2026-12-25 to
# even out the duel with the F1 Infantry Squad: 45 won, 45 lost of 96 (at 20 m: 4 of 48). Three squads against three
# still go to F1 (7 of 40 won, at 20 m none); 4.6 damage would even those out, but then one against one goes 37 to 9.
# Until it was listed in SMALL_ARMS (2026-12-25) it beat half of the Medium Tanks; now none, as the SMGs before it.
RIFLE_F2 = dict(base="rts_robot_infanteri", name="Assault Rifle", damage=4.2, reload=.2, range=25)
# Anti-Swarm F1 (GPT model, 2026-12-18): a machine gun in each hand, both firing a steady stream. Built on the Anti-Swarm
# Robot's Twin Repeater (4.6 m blast, edge .55). 10 rounds/s per trooper (5 per gun, the two barrels take turns in
# SquadTroopers). Same damage split as the robot (infantry x4.27 of light vehicles, heavy x.5, buildings x.4). Weakness
# (user 2026-12-18: "aimnya agak menyebar nyebar"): wide spread. First try 3.2 per round and x6 spread lost 1v1 to an
# F2 SMG squad in 4.5 s; user 2026-12-18 "spread dikurangi, damage naik": 4.0 per round on infantry = 40 DPS per
# trooper on a centre hit, spread x3.5 of the other squads (about .2 m close up to 1.1 m at 23 m).
TWIN_MG = dict(base="rts_robot_anti_swarm", name="Twin Machine Guns", damage=.94, reload=.1, range=23, spread=3.5,
               vs=dict(anti_swarm_infanteri=4.27, berat=.5, bangunan=.4))
SNIPER = dict(base="rts_robot_skirmisher", name="Sniper Rifle", damage=110, reload=6.4, range=48,
              vs=dict(berat=.8, bangunan=.6))
# Elite squads F1, Tech 2 (user 2026-12-20, models blender-assets/fraksi-1/duo-smg-granat/lari-v2 via
# Tools/buat_game_elite_f1.py): 3.9 m armoured troopers in their own camo. Stats are PROPOSALS (not approved yet).
# Grenades: the Medium Tank Cannon slowed to 26-28 m/s so the round lobs; customparams.regu_lontar makes
# Tools/recoil_regu.lua aim and fire them under the weapon's gravity.
ELITE_SMG = dict(base="rts_robot_infanteri", name="Elite Submachine Gun", damage=8, reload=.2, range=22,
                 vs=dict(berat=.3, bangunan=.3),
                 lua="weapon.customparams.fx_unity = 'smg_merah'")   # Unity: glowing red tracer (user 2026-12-20)
AT_GRENADE = dict(base="rts_meriam_medium", name="Anti-Tank Grenade Launcher", damage=70, reload=3.5, range=38,
                  vs=dict(berat=2.4, bangunan=1.3),
                  lua="weapon.weaponvelocity, weapon.areaofeffect, weapon.edgeeffectiveness = 28 * elmo, 5 * elmo, .35"
                        "; weapon.customparams.regu_lontar, weapon.customparams.fx_unity = '1', 'granat'")
# Heavy machine gun of the Machine Gun Team F2, served by the whole squad (Tools/recoil_awak.lua): 10 rounds a second in bursts,
# the next burst `reload` seconds after the start of the last one. PROPOSAL (2026-12-26): four hits fell an infantryman (125 HP).
MG_F2 = dict(base="rts_robot_infanteri", name="Heavy Machine Gun", damage=32, reload=2.5, range=33, burst=(14, .1), spread=1.0,
             lua="weapon.avoidfriendly = false")   # its rounds pass between friends, as those of every squad
# Twin-barrelled rifle of the Elite Squad F2, held in one hand; its two barrels take turns. PROPOSAL (2026-12-29), from duels.
ELITE_RIFLE_F2 = dict(base="rts_robot_infanteri", name="Twin Battle Rifle", damage=11, reload=.2, range=27,
                      # Unity: white neon tracer (user 2026-12-28). The four fire one frame after the other.
                      lua="weapon.customparams.fx_unity, weapon.burstrate = 'smg_putih', 1 / fps")
SQUADS = [
    # Run speed 4.5 m/s for every squad: the Blender run clips were redone with a 2.1 m stride (Gemini, user
    # 2026-12-13: "semua regu kenapa larinya pelan"), so the squad still moves 1:1 with its clip.
    # Heavy Infantry Squad F1 (Gemini model, 2026-12-12) replaces the Infantry Robot F1 (role riot). Per trooper:
    # 160 HP, one heavy machine gun firing a steady stream (user "senapan mesin menembak terus"): 6 per shot every
    # .24 s = 25 DPS. Six troopers -> 960 HP, 240 iron. Stats approved by the user 2026-12-12. Moves at the troopers'
    # Blender run, 2.8 m/s (user: "secara default move itu berlari"; the walk is 1.44 m/s).
    # User 2026-12-13 ("infantry terlalu op"): one heavy machine gun, the rest rifles. Six troopers: 1 HMG (160 HP,
    # 25 DPS, rear=True so it sits in the protected rear row) + 5 Rifles (130 HP, 16.7 DPS each) -> 810 HP, ~108 DPS
    # (was 960 HP, 150 DPS). Cost and speed unchanged; per-trooper HP reuses the approved/proposed values above.
    dict(key="robot_infanteri", replace=True, name="Infantry Squad",
         description="One heavy machine gun with five riflemen", armour="ringan", iron=240, energy=670, seconds=18,
         speed=4.5, members=[dict(model="infanteri-berat-f1", count=1, hp=160, weapon=HEAVY_MG, rear=True),
                             dict(model="infanteri-rifle-f1", count=5, hp=130, weapon=ESCORT_RIFLE)]),
    # Anti-Armour Squad F1 (Gemini models, 2026-12-13) replaces the Rocket Robot F1 (anti-armour). User: "2 bazooka
    # dan 3 rifle dalam 1 regu". Bazooka = the Rocket Robot's launcher (80 per rocket every 2.5 s, x1.25 against heavy
    # armour, x1.2 against buildings); rifles 10 every .6 s (16.7 DPS) keep infantry off them. rear=True places the
    # 2 Bazookas in the protected rear row while the 3 Rifle escorts hold the front point and flanks (weapon 1 & icon
    # stay Bazooka). Stats approved by the user 2026-12-13 ("stat gua setujui"): bazooka 150 HP, rifle 130 HP (690 HP), 220 iron.
    dict(key="robot_roket", replace=True, name="Anti-Armour Squad",
         description="Two bazookas with three rifle escorts", armour="ringan", iron=220, energy=700, seconds=18,
         speed=4.5, members=[dict(model="infanteri-bazooka-f1", count=2, hp=150, weapon=BAZOOKA, rear=True),
                             dict(model="infanteri-rifle-f1", count=3, hp=130, weapon=ESCORT_RIFLE)]),
    # Sniper Team F1 (Gemini model, 2026-12-13) replaces the Marksman Robot F1 (skirmisher). User: "marksman udah jadi
    # 1 regu 2 orang sniper", animation 1:1 with the Blender clips (run 2.79 m/s -> 2.8). Stats approved by the user
    # 2026-12-13: the robot's totals split over two troopers (85 HP each = 170, one shot per 3.2 s), same cost.
    dict(key="robot_skirmisher", replace=True, name="Sniper Team",
         description="Two long-range snipers", armour="ringan", iron=90, energy=300, seconds=9,
         speed=4.5, members=[dict(model="infanteri-sniper-f1", count=2, hp=85, weapon=SNIPER)]),
    # Anti-Swarm Squad F1 (GPT model infanteri-anti-swarm-f1, 2026-12-18) replaces the Anti-Swarm Robot F1. User: "squad
    # anti swarm jumlah personel 2 prajurit", then 2026-12-18 "tambah jadi 3 orang, hp naik biaya naik" (2 x 240 HP at
    # 160 iron lost 1v1 to an F2 SMG squad): 3 x 320 HP = 960, 260 iron / 850 energy / 20 s (proposal); speed = the
    # model's Blender run, 3.36 m/s (heavy armour, 1:1 with the clip). It is
    # infantry now, so it moves from the light-vehicle armour class to anti_swarm_infanteri (anti-infantry weapons).
    dict(key="robot_anti_swarm", replace=True, name="Anti-Swarm Squad",
         description="Three heavy troopers with twin machine guns", armour="ringan", iron=260, energy=850, seconds=20,
         speed=3.36, move_armour=("ringan", "anti_swarm_infanteri"),
         members=[dict(model="infanteri-anti-swarm-f1", count=3, hp=320, weapon=TWIN_MG)]),
    # Elite Raider F1 (T2 robot factory): 5 SMGs. Fast (the run clip, 6.875 m/s)
    # to hit extractors and artillery. Elite Anti-Tank F1: 5 grenade launchers, heavy damage to vehicles.
    dict(key="elite_raider_f1", base="robot_infanteri", factory="pabrik_t2_robot", name="Elite Raider Squad",
         description="Tech 2 raiders. Five SMGs", armour="ringan", iron=350, energy=1400,
         seconds=30, speed=6.875, hitbox=(1.6, 3.9), wide=1.5,
         # All SMGs (user 2026-12-20: "udah gini aja isinya smg semua"): with two grenade launchers the squad halted at
         # the grenades' 34 m and its SMGs (22 m) never fired.
         members=[dict(model="elite-smg-f1", count=5, hp=280, weapon=ELITE_SMG)]),
    dict(key="elite_anti_tank_f1", base="robot_infanteri", factory="pabrik_t2_robot", name="Elite Anti-Tank Squad",
         description="Tech 2 anti-armour. Five grenade launchers", armour="ringan", iron=450, energy=1800,
         seconds=35, speed=6.875, hitbox=(1.6, 3.9), wide=1.5,
         members=[dict(model="elite-gl-f1", count=5, hp=300, weapon=AT_GRENADE)]),
    # Infantry Squad F2 replaces the Infantry Robot F2. Totals approved by the user 2026-12-13, matched to the F1
    # Infantry Squad (810 HP, ~108 DPS at 26 m, 240 iron): 750 HP, 125 DPS, same cost and build time.
    # User 2026-12-25: new model (blender-assets/regu-infanteri-f2, packed by its paket_prajurit_f2.py), six troopers.
    # The same totals split over six (approved 2026-12-25): 6 x 125 HP. A trooper is 15 % wider than the old one, so the formation
    # opens up by as much; the hit box stays 1 x 2 m (48 duels against the F1 squad: as strong as the old squad, a box
    # 15 % wider lost them all). No fall clips: a killed trooper explodes (SquadTroopers.cs). The model of the five SMG
    # troopers (infanteri-smg-f2) is no longer used.
    dict(key="robot_infanteri_f2", replace=True, name="Infantry Squad",
         description="Six armoured troopers with assault rifles", armour="ringan", iron=240, energy=670, seconds=18,
         speed=4.5, wide=1.15,
         members=[dict(model="prajurit-f2", count=6, hp=125, weapon=RIFLE_F2)]),
    # Anti-Armour Squad F2 replaces the Rocket Robot F2. User 2026-12-13: "formasi 5, 3 rifle, 2 bazooka untuk fraksi 2",
    # stats of the F1 Anti-Armour Squad: bazooka 150 HP, 220 iron; the Bazookas hold the rear row.
    # User 2026-12-25: new squad, "isi regu 3 smg 2 bazooka" (blender-assets/regu-bazooka-f2, packed by its
    # paket_bazooka_f2.py). The escorts are the troopers of the Infantry Squad F2 (125 HP). PROPOSAL, from duels
    # with the rockets aimed right (2026-12-25): F1 Anti-Armour Squad 43 won, 40 lost of 84; F1 Infantry Squad 8 to 70;
    # Medium Tank 2 to 8, two of them against three squads 3 to 7; Defense Tower down in 10.7 s. The rifles do 2.8 per shot
    # (3.1: 49 to 29 against the F1 squad), at the bazooka's 26 m, or the squad would halt where they cannot reach. The
    # models infanteri-bazooka-f2 and infanteri-rifle-f2 are no longer used.
    dict(key="robot_roket_f2", replace=True, name="Anti-Armour Squad",
         description="Two four-tube bazookas, three rifles", armour="ringan", iron=220, energy=700, seconds=18,
         speed=4.5, wide=1.15,
         members=[dict(model="bazooka-f2", count=2, hp=150, weapon=BAZOOKA_F2, rear=True),
                  dict(model="prajurit-f2", count=3, hp=125, weapon=dict(RIFLE_F2, damage=2.8, range=26))]),
    # Machine Gun Team F2 (user 2026-12-26: "regu senapan mesin", three men, in the Barracks slot the Rocket Artillery Robot left;
    # the Heavy Assault Robot stays). Model and motion: blender-assets/regu-senapan-mesin-f2, packed by its paket_mg_f2.py. `gun` =
    # the model they carry: the squad walks, turns, sets up and fires as one crew (Tools/recoil_awak.lua, WeaponCrew.cs in Unity).
    # No `dasar`: it has no counterpart in Faction I. PROPOSAL, from duels against one squad of the same price (Tools/ceklis/
    # uji_sergap.lua): set up and attacked from the front it wins about 8 of 10, from the side 2 of 10 against rifles, from behind
    # or while it walks almost none.
    dict(key="robot_mg_f2", base="robot_infanteri_f2", factory="pabrik_robot_f2", name="Machine Gun Team", gun="mg-f2",
         description="Heavy machine gun. Sets up before firing", armour="ringan", iron=240, energy=670,
         seconds=18, speed=3, turn=75, members=[dict(model="prajurit-f2", count=3, hp=160, weapon=MG_F2)]),
    # Elite Squad F2 (user 2026-12-28: "masukin ke game fraksi 2 tech 2 sebagai pasukan elite warna tracer putih agak neon"). Model and
    # motion after the user's drawing: blender-assets/regu-elit-f2, packed by its paket_elit_f2.py. It comes up the lift of the Barracks
    # T2, whose shaft is 5 m from middle to wall: `stand` = their places on it, further back than ahead because the rifles reach 2 m
    # out in front. `alone`: no counterpart in Faction I, so no `dasar`. PROPOSAL, all numbers.
    dict(key="robot_elit_t2_f2", base="robot_infanteri_f2", factory="pabrik_t2_robot_f2", name="Elite Squad", alone=True,
         description="Four heavy troopers with twin rifles", armour="ringan", iron=400, energy=1400, seconds=30,
         speed=4.5, hitbox=(1.5, 2.6), wide=1.1, stand=((0, 2.6), (-2, -.3), (2, -.3), (0, -3.2)),
         members=[dict(model="elit-f2", count=4, hp=330, weapon=ELITE_RIFLE_F2)]),
]

SQUAD_SCRIPT = """-- Squad unit script (Tools/prepare_recoil_live.py). Recoil fires from here, but Tools/recoil_regu.lua replaces
-- every round with one from its trooper's own hit box and Unity turns the troopers, so every weapon is always ready.
local aim = piece("moncong") or piece("akar")
local kena = {}
function script.Create() end
function script.AimFromWeapon() return aim end
function script.QueryWeapon() return aim end
function script.AimWeapon() return true end
function script.Killed() return 1 end
-- Called via Spring.UnitScript.CallAsUnit from Tools/recoil_regu.lua to position each member relative to the squad.
function SetKenaOffset(i, dx, dz, dy)
    local p = kena[i]
    if p == nil then
        p = piece("kena_" .. i) or false
        kena[i] = p
    end
    if p then
        Move(p, x_axis, dx)
        Move(p, z_axis, dz)
        if dy then Move(p, y_axis, dy) end
    end
end
"""

# A crew with one gun: Tools/recoil_awak.lua aims and fires, so the engine's own weapon never does. It also keeps the muzzle, from
# which Recoil looks for targets, where the gun is.
SQUAD_CREW_SCRIPT = SQUAD_SCRIPT.replace("function script.AimWeapon() return true end", "function script.AimWeapon() return false end") + """
function SetMuzzle(dx, dy, dz)
    Move(aim, x_axis, dx)
    Move(aim, y_axis, dy)
    Move(aim, z_axis, dz)
end
"""

# Squads with a magazine weapon: a round only leaves when one of its troopers is ready for it.
SQUAD_MAGAZINE_SCRIPT = SQUAD_SCRIPT + """-- Magazines (Tools/recoil_regu.lua): weapons without one are always ready.
function script.BlockShot(weapon) return not GG.ReguSiap(unitID, weapon) end
"""


def squad_slots(count, spacing=3.6, row_depth=3.0):
    """SquadTroopers.Slots: wedge rows of 1, 2, 3, ... (metres, x right, z forward), centred on z."""
    slots, row = [], 0
    while len(slots) < count:
        in_row = min(row + 1, count - len(slots))
        slots += [((k - (in_row - 1) * .5) * spacing, -row * row_depth) for k in range(in_row)]
        row += 1
    mean = sum(z for _, z in slots) / count
    return [(x, z - mean) for x, z in slots]


def add_squad_hitboxes(glb_path, count, width=1.0, height=2.0, wide=1.0, stand=None):
    """Adds one box piece per trooper ("kena_0".."kena_<n-1>", children of the root) at its formation slot, so
    Recoil's per-piece collision (usepiececollisionvolumes) hits troopers, not one box around the whole squad
    (user 2026-12-12: "hit nya masih 1 object regu bukan per unit"). Model axes: y forward, z up, elmos; x is
    mirrored against Unity's slots.
    Only the Recoil copy gets them; Unity draws its own troopers.
    stand: other places for a squad while it is being made, one (x right, z ahead) in metres per trooper. Unity draws a trooper at the
    first corner of his box, so that corner is what goes there. Once the squad is done Tools/recoil_formation.lua places everybody."""
    import json as _json, struct as _struct
    data = glb_path.read_bytes()
    js_len = _struct.unpack("<I", data[12:16])[0]
    doc = _json.loads(data[20:20 + js_len])
    blob = bytearray(data[20 + js_len + 8:])
    w, h = width * 4, height * 8                     # half width and full height in elmos
    corners = [(x, y, z) for z in (0, h) for y in (-w, w) for x in (-w, w)]
    faces = [(0, 1, 3, 2), (4, 6, 7, 5), (0, 4, 5, 1), (2, 3, 7, 6), (0, 2, 6, 4), (1, 5, 7, 3)]
    normals = [(0, 0, -1), (0, 0, 1), (0, -1, 0), (0, 1, 0), (-1, 0, 0), (1, 0, 0)]
    pos, nor, uv, idx = [], [], [], []
    for face, n in zip(faces, normals):
        base = len(pos)
        for c in face:
            pos.append(corners[c]); nor.append(n); uv.append((0.0, 0.0))
        idx += [base, base + 1, base + 2, base, base + 2, base + 3]

    def array(values, fmt, kind, component, bounds=False):
        raw = b"".join(_struct.pack(fmt, *v) if isinstance(v, tuple) else _struct.pack(fmt, v) for v in values)
        blob.extend(bytes(-len(blob) % 4))
        doc["bufferViews"].append({"buffer": 0, "byteOffset": len(blob), "byteLength": len(raw)})
        blob.extend(raw)
        spec = {"bufferView": len(doc["bufferViews"]) - 1, "type": kind, "componentType": component,
                "count": len(values)}
        if bounds:
            spec["min"] = [float(min(v[i] for v in values)) for i in range(3)]
            spec["max"] = [float(max(v[i] for v in values)) for i in range(3)]
        doc["accessors"].append(spec)
        return len(doc["accessors"]) - 1

    mesh = len(doc["meshes"])
    doc["meshes"].append({"primitives": [{"attributes": {
        "POSITION": array(pos, "<3f", "VEC3", 5126, True), "NORMAL": array(nor, "<3f", "VEC3", 5126),
        "TEXCOORD_0": array(uv, "<2f", "VEC2", 5126)}, "indices": array(idx, "<I", "SCALAR", 5125)}]})
    root = doc["scenes"][0]["nodes"][0]
    assert not any(n["name"].startswith("kena_") for n in doc["nodes"]), f"{glb_path.name} already has hitboxes"
    for i, (x, z) in enumerate(squad_slots(count, 3.6 * wide, 3.0 * wide)):
        # Recoil reads the model's X the other way round from Unity (the importer's xBasis -1 for mobile units):
        # without the minus, trooper 1 here was Unity's trooper 2 (log 2026-12-12).
        place = [-x * 8, z * 8, 0.0] if stand is None else [-stand[i][0] * 8 + w, stand[i][1] * 8 + w, 0.0]
        doc["nodes"].append({"name": f"kena_{i}", "translation": place, "mesh": mesh})
        doc["nodes"][root].setdefault("children", []).append(len(doc["nodes"]) - 1)
    blob.extend(bytes(-len(blob) % 4))
    doc["buffers"][0]["byteLength"] = len(blob)
    js = _json.dumps(doc, separators=(",", ":")).encode()
    js += b" " * (-len(js) % 4)
    head = _struct.pack("<4s3I4s", b"glTF", 2, 28 + len(js) + len(blob), len(js), b"JSON")
    glb_path.write_bytes(head + js + _struct.pack("<I4s", len(blob), b"BIN\0") + bytes(blob))


def prepare_squads(game, defs_code):
    """Every squad in SQUADS, only in experimental. customParams: regu = troopers, regu_jenis = weapon number per
    slot, regu_hp = HP per slot, regu_model = model per member type (Unity reads them from the DEF line). Health = sum
    of the troopers' HP. Returns defs.lua."""
    ikon = game / "gamedata/ikon_unit.lua"
    ikon_code = ikon.read_text(encoding="utf-8-sig")
    old = '    robot_skirmisher = "robot",\n'
    assert ikon_code.count(old) == 1, "ikon_unit.lua changed in v3"
    anchor = 'table.insert(units.pabrik_robot.buildOptions, "robot_skirmisher")\n'
    assert anchor in defs_code, "defs.lua changed in v3"
    (game / "scripts/regu.lua").write_text(SQUAD_SCRIPT, encoding="utf-8")
    (game / "scripts/regu_magasin.lua").write_text(SQUAD_MAGAZINE_SCRIPT, encoding="utf-8")
    (game / "scripts/regu_awak.lua").write_text(SQUAD_CREW_SCRIPT, encoding="utf-8")
    lua = []
    for squad in SQUADS:
        key, members = squad["key"], squad["members"]
        size = sum(m["count"] for m in members)
        # Front/escort members fill the leading wedge slots first; rear=True (heavy weapons like Bazooka) stay behind.
        ordered = [(i + 1, m) for i, m in enumerate(members) if not m.get("rear")] + \
                  [(i + 1, m) for i, m in enumerate(members) if m.get("rear")]
        kinds = [w_idx for w_idx, m in ordered for _ in range(m["count"])]
        hps = [m["hp"] for _, m in ordered for _ in range(m["count"])]
        stationary = ["1" if m["weapon"].get("stationary") else "0" for m in members]
        gun = squad.get("gun")
        for model in [m["model"] for m in members] + ([gun] if gun else []):
            source = PROJECT / "Tools/recoil_units" / model.replace("-", "_")
            for folder in ("objects3d", "unittextures", "unitpics"):
                for file in (source / folder).iterdir():
                    shutil.copy2(file, game / folder / file.name)
        # The squad's own Recoil model: the first member's model (or the crew's gun) plus one hit box per trooper.
        lead = gun or members[0]["model"]
        shutil.copy2(game / "objects3d" / f"{lead}.glb", game / "objects3d" / f"regu-{key}.glb")
        shutil.copy2(game / "objects3d" / f"{lead}.glb.lua", game / "objects3d" / f"regu-{key}.glb.lua")
        add_squad_hitboxes(game / "objects3d" / f"regu-{key}.glb", size, *squad.get("hitbox", (1.0, 2.0)),
                           wide=squad.get("wide", 1.0), stand=squad.get("stand"))
        if not squad.get("replace"):
            ikon_code = ikon_code.replace(old, old + f'    {key} = "robot",\n', 1)
        # Click area grows with the formation (about 2.6 m between troopers).
        across = 72 if gun else max(3, round(3.6 * squad.get("wide", 1.0) * (1 + (2 * size) ** .5) * 8))
        tall = max(18, round(squad.get("hitbox", (1.0, 2.0))[1] * 8))
        weapon_lua, weapon_list = [], []
        for i, m in enumerate(members, 1):
            w = m["weapon"]
            assert w["base"] != "rts_robot_infanteri" or "vs" in w or w["name"] in SMALL_ARMS, f'{w["name"]}: SMALL_ARMS'
            name = f"rts_{key}_{i}"
            box = w.get("magazine")
            burst = (1, .1) if box else w["burst"] if gun else (m["count"], round(w["reload"] * .9 / m["count"], 4))
            weapon_list.append(f'{{name = "{name}", onlytargetcategory = "DARAT", mainDir = "0 0 1", maxAngleDif = 360}}')
            weapon_lua.append(f"""
    local weapon = salin(weapons.{w["base"]})
    weapon.name, weapon.range, weapon.reloadtime = "{w["name"]}", {w["range"]} * elmo, {w["reload"]}
    -- One shot per living trooper of this type per reload, spread over it (Tools/recoil_regu.lua keeps it in step).
    weapon.burst, weapon.burstrate = {burst[0]}, {burst[1]}
    weapon.tracks = false   -- squad rounds never home (user 2026-12-12)
{"" if not box else f"""    weapon.customparams = weapon.customparams or {{}}
    weapon.customparams.regu_isi, weapon.customparams.regu_jeda, weapon.customparams.regu_muat = "{box[0]}", "{box[1]}", "{box[2]}"
"""}{"" if "spread" not in w else f"""    weapon.customparams = weapon.customparams or {{}}
    weapon.customparams.regu_sebar = "{w['spread']}"
"""}    weapon.damage = {{default = {w["damage"]}{"".join(f", {c} = {round(w['damage'] * f, 2)}" for c, f in w.get("vs", {}).items())}}}
{"    " + w["lua"] + chr(10) if "lua" in w else ""}    weapons.{name} = weapon""")
        start = f"kecil(units.{key})" if squad.get("replace") else f'kecil(salin(units.{squad["base"]}))'
        place = "" if squad.get("replace") or squad.get("test") else f"""
    table.insert(units.{squad.get("factory", "pabrik_robot")}.buildOptions, "{key}")"""
        armour = "" if squad.get("replace") else f"""
    table.insert(fraksi.armor.{squad["armour"]}, "{key}")"""
        if squad.get("move_armour"):
            old_class, new_class = squad["move_armour"]
            armour = f"""
    for i = #fraksi.armor.{old_class}, 1, -1 do
        if fraksi.armor.{old_class}[i] == "{key}" then table.remove(fraksi.armor.{old_class}, i) end
    end
    table.insert(fraksi.armor.{new_class}, "{key}")"""
        lua.append(f"""
-- Experimental squad: {squad["name"]} ({", ".join(f'{m["count"]} {m["weapon"]["name"]}' for m in members)}).
do
    local def = {start}
    def.name, def.description = "{squad["name"]}", "{squad["description"]}"
    def.objectname, def.buildpic, def.script = "regu-{key}.glb", "{lead}.png", "{"regu_awak.lua" if gun else "regu_magasin.lua" if any("magazine" in m["weapon"] for m in members) else "regu.lua"}"
    def.health, def.metalcost, def.energycost, def.buildtime = {sum(hps)}, {squad["iron"]}, {squad["energy"]}, {squad["seconds"]} * fps
    def.speed, def.maxacc, def.turnrate = {squad["speed"]} * elmo, {3 if gun else 6} * elmo / (fps * fps), {squad.get("turn", 240)} * 65536 / (360 * fps)
    def.footprintx, def.footprintz, def.movementclass = 3, 3, "regu_{key}"
    def.collisionvolumescales, def.collisionvolumeoffsets = "{across} {tall} {across}", "0 {tall // 2} 0"
    -- Hits land on the troopers' own boxes (kena_* pieces; Tools/recoil_regu.lua turns the others off).
    def.usepiececollisionvolumes = true
    local old = def.customparams or {{}}
    def.customparams = {{duduki = "1", regu = "{size}", regu_jenis = "{",".join(map(str, kinds))}",
        regu_hp = "{",".join(map(str, hps))}", regu_model = "{",".join(m["model"] for m in members)}",
        regu_diam = "{",".join(stationary)}"}}
    -- A Faction 2 unit keeps its F1 counterpart and faction (gamedata/fraksi.lua, AI roles in LuaRules/ai).
    def.customparams.dasar, def.customparams.fraksi = old.dasar, old.fraksi{f'''
    def.customparams.regu_lebar = "{squad["wide"]}"   -- formation scale (SquadTroopers.Slots, Tools/recoil_regu.lua)''' if "wide" in squad else ""}{f'''
    -- One crew with one gun (Tools/recoil_awak.lua). It holds its ground: left alone it must not pack up to chase somebody. With the
    -- gun on their shoulders they need a step or two to stop.
    def.customparams.regu_awak, def.customparams.dasar, def.movestate, def.turninplaceanglelimit = "{gun}", nil, 0, 30
    def.maxdec = 5 * elmo / (fps * fps)''' if gun else ""}{'''
    def.customparams.dasar = nil''' if squad.get("alone") else ""}
    def.weapons = {{{", ".join(weapon_list)}}}
    def.corpse, def.featuredefs = nil, nil
    units.{key} = def{"".join(weapon_lua)}
    movement[#movement + 1] = {{name = "regu_{key}", footprintx = 3, footprintz = 3, speedmodclass = 1,
        maxslope = 28, maxwaterdepth = 0}}{place}{armour}
end
""")
    ikon.write_text(ikon_code, encoding="utf-8")
    # After every other experimental block (they all insert at `anchor`, so later ones run first): the Marksman Robot
    # F2 and the Heavy Assault Robot copy units.robot_skirmisher, which must still be the robot when they do, not the
    # Sniper Team that replaces it here (user 2026-12-13).
    tail = "-- Ruang pemisah antarkendaraan"
    assert defs_code.count(tail) == 1, "defs.lua changed in v3"
    return defs_code.replace(tail, """
do
    local function salin(t)
        if type(t) ~= "table" then return t end
        local hasil = {}
        for k, v in pairs(t) do hasil[k] = salin(v) end
        return hasil
    end
    -- Faction 2 defs carry camelCase keys (gamedata/fraksi2.lua: customParams, objectName, buildPic, script); writing
    -- the lowercase ones beside them left two of each and Recoil kept either (user 2026-12-13: F2 Anti-Armour rifles
    -- never fired, F2 squads lost dasar/fraksi). Fold every key to lowercase before the squad overwrites it.
    local function kecil(t)
        local hasil = {}
        for k, v in pairs(t) do hasil[type(k) == "string" and k:lower() or k] = v end
        return hasil
    end
    local elmo, fps = 8, 30
""" + "".join(lua) + "end\n\n" + tail, 1)


def raider_robot_ai_patches():
    """AI production of the Raider Robot; F.versi gives each faction its own version.
    Same shape as the Light Tank weight (BARb "raider"): more early, less late, a little more per visible light enemy."""
    return [("""    {nama = "robot_infanteri", dasar = 2, lawanBerat = 0, lawanRingan = .3},
""", """    {nama = "robot_raider", dasar = 1.2, ekonomi = {1.35, 1, .8}, lawanBerat = 0, lawanRingan = .25},
    {nama = "robot_infanteri", dasar = 2, lawanBerat = 0, lawanRingan = .3},
""")]


ASSAULT_ROBOT_RIG = """-- Rig Heavy Assault Robot F1 (experimental). Model: blender-assets/fraksi-1/robot-penyerbu-f1 (Gemini, 2026-12-10).
-- Six legs, walked by Unity's RobotGait (gait clip). Recoil turns the turret (badan) and lifts the long gun (laras).
return {
    min = -8, max = 20, roda = {kiri = {}, kanan = {}}, track = {},
    putar_badan = {bagian = "badan", min_deg = -180, max_deg = 180},
    recoil = {piece = "laras", jarak = 2.0, pulih = 6},
}
"""

def prepare_assault_robot(game, defs_code):
    """Heavy Assault Robot F1, only in experimental (user 2026-12-10: "lanjutin camo dan bangkai dan integrasi game").
    Six-legged frontline robot between the Medium and the Heavy Tank, slow (2.5 m/s, the Blender demo speed), long
    cannon. Its Faction II counterpart is the Heavy Robot (prepare_heavy_robot_f2). Leaves a wreck (-bangkai.glb).
    Model, textures and build picture come from Tools/recoil_units/robot_penyerbu. Returns defs.lua with the unit added."""
    source = PROJECT / "Tools/recoil_units/robot_penyerbu"
    for folder in ("objects3d", "unittextures", "unitpics"):
        for file in (source / folder).iterdir():
            shutil.copy2(file, game / folder / file.name)
    (game / "gamedata/robot_penyerbu-rig.lua").write_text(ASSAULT_ROBOT_RIG, encoding="utf-8")
    # The script of the first Heavy Assault Robot F2 (Gemini, 2026-12-10). The Tech 2 walkers and Main Battle Tanks still run on it.
    shutil.copy2(PROJECT / "Tools/recoil_penyerbu_f2.lua", game / "scripts/robot_penyerbu_f2.lua")
    for path, old, new in (
        ("gamedata/ikon_unit.lua", '    robot_skirmisher = "robot",\n',
         '    robot_skirmisher = "robot",\n    robot_penyerbu = "robot",\n'),
        ("LuaRules/ai/militer.lua", '    robot_roket = "assault",', '    robot_roket = "assault", robot_penyerbu = "assault", robot_mg_f2 = "riot", robot_elit_t2_f2 = "assault",'),
    ):
        file = game / path
        code = file.read_text(encoding="utf-8-sig")
        assert code.count(old) == 1, f"{path} changed in v3"
        file.write_text(code.replace(old, new, 1), encoding="utf-8")
    anchor = 'table.insert(units.pabrik_robot.buildOptions, "robot_skirmisher")\n'
    assert anchor in defs_code, "defs.lua changed in v3"
    return defs_code.replace(anchor, anchor + """
-- Experimental: Heavy Assault Robot F1. Stats proposed by Claude, approved by the user 2026-12-10 ("gua setujui"):
-- tougher than the Medium Tank,
-- lighter than the Heavy Tank, much slower than both; long cannon with the Medium Tank's reach plus 2 m.
do
    local function salin(t)
        if type(t) ~= "table" then return t end
        local hasil = {}
        for k, v in pairs(t) do hasil[k] = salin(v) end
        return hasil
    end
    local elmo, fps = 8, 30
    local def = salin(units.robot_skirmisher)
    def.name, def.description = "Heavy Assault Robot", "Armoured six-legged frontline walker. Long cannon"
    def.objectname, def.buildpic = "robot-penyerbu.glb", "robot-penyerbu.png"
    def.health, def.metalcost, def.energycost, def.buildtime = 1700, 380, 1330, 28 * fps
    def.speed, def.maxacc, def.turnrate = 2.5 * elmo, 1.5 * elmo / (fps * fps), 60 * 65536 / (360 * fps)
    def.sightdistance = 42 * elmo
    def.footprintx, def.footprintz, def.movementclass = 3, 3, "robot_penyerbu"
    def.collisionvolumescales, def.collisionvolumeoffsets = "34 24 38", "0 12 0"
    def.customparams = {duduki = "1", turret_speed = "70"}
    def.weapons = {{name = "rts_robot_penyerbu", onlytargetcategory = "DARAT", mainDir = "0 0 1", maxAngleDif = 360}}
    units.robot_penyerbu = def
    local weapon = salin(weapons.rts_meriam_medium)
    weapon.name, weapon.range, weapon.reloadtime = "Long Assault Cannon", 40 * elmo, 3.2
    weapon.damage = {default = 150}
    weapons.rts_robot_penyerbu = weapon
    movement[#movement + 1] = {name = "robot_penyerbu", footprintx = 3, footprintz = 3, speedmodclass = 1,
        maxslope = 28, maxwaterdepth = 0}
    table.insert(units.pabrik_robot.buildOptions, "robot_penyerbu")
    table.insert(fraksi.armor.berat, "robot_penyerbu")
end
""", 1)


def prepare_heavy_robot_f2(game, defs_code):
    """Heavy Robot F2 (user 2026-12-26, blender-assets/heavy-robot-64: "bikin robot kaya di gambar itu gantiin heavy robot yang lama,
    dia punya senjata mg dan shotgun dan pelontar roket kecil"). A walker built after a drawing, packaged 1:1 by paket_heavy_f2.py.
    It takes the place of the Heavy Assault Robot F2 (Gemini, 2026-12-10) and keeps its key, so the AI treats it as before. Must be
    called right before prepare_assault_robot: each step inserts after the same anchor, so this code then runs after the
    Faction I robot it copies. Returns defs.lua with the unit added."""
    source = PROJECT / "Tools/recoil_units/robot_penyerbu_f2"
    for folder in ("objects3d", "unittextures", "unitpics"):
        for file in (source / folder).iterdir():
            shutil.copy2(file, game / folder / file.name)
    shutil.copy2(source / "robot_penyerbu_f2-rig.lua", game / "gamedata/robot_penyerbu_f2-rig.lua")
    shutil.copy2(PROJECT / "Tools/recoil_robot_heavy_f2.lua", game / "scripts/robot_heavy_f2.lua")
    anchor = 'table.insert(units.pabrik_robot.buildOptions, "robot_skirmisher")\n'
    assert anchor in defs_code, "defs.lua changed in v3"
    return defs_code.replace(anchor, anchor + """
-- Experimental: Heavy Robot F2 in place of the Heavy Assault Robot F2 (2026-12-26). Cost, build time, health, speed, sight and
-- armour are the old one's, which are the Faction I robot's (user 2026-12-10: "setuju"). Three weapons instead of two: the damage
-- of machine gun and rockets goes down a little and the shotgun makes up for it close by. Claude's proposal, tuned with duels.
do
    local elmo, fps = 8, 30
    local function salin(t)
        if type(t) ~= "table" then return t end
        local hasil = {}
        for k, v in pairs(t) do hasil[k] = salin(v) end
        return hasil
    end
    local def = salin(units.robot_penyerbu)
    def.name, def.description = "Heavy Robot", "Machine gun, shotgun and small rockets"
    def.objectname, def.buildpic, def.script = "robot-penyerbu-f2.glb", "robot-penyerbu-f2.png", "robot_heavy_f2.lua"
    def.corpse, def.featuredefs = nil, nil
    def.movementclass = "robot_penyerbu_f2"
    movement[#movement + 1] = {name = "robot_penyerbu_f2", footprintx = 3, footprintz = 3, speedmodclass = 1,
        maxslope = 28, maxwaterdepth = 0}
    -- the body with its arms, without the reach of the barrels and the launchers on the roof: 4 x 2.75 m, 4.25 m tall
    def.collisionvolumetype, def.collisionvolumescales, def.collisionvolumeoffsets = "Box", "32 34 22", "0 0 0"
    -- senjata_dekat: it walks on until weapon 3 reaches, and fires the other two on the way (Tools/recoil_roket_pasif.lua)
    def.customparams.dasar, def.customparams.fraksi, def.customparams.senjata_dekat = "robot_penyerbu", "2", "3"
    -- The shotgun shoots at the target of the machine gun, once that is near enough.
    def.weapons = {
        {name = "rts_robot_penyerbu_f2_mg", onlytargetcategory = "DARAT", mainDir = "0 0 1", maxAngleDif = 360},
        {name = "rts_robot_penyerbu_f2_roket", onlytargetcategory = "DARAT", mainDir = "0 0 1", maxAngleDif = 360},
        {name = "rts_robot_penyerbu_f2_gentel", onlytargetcategory = "DARAT", mainDir = "0 0 1", maxAngleDif = 360, slaveTo = 1},
    }
    units.robot_penyerbu_f2 = def
    local mg = salin(weapons.rts_pengintai)
    mg.name, mg.range, mg.reloadtime = "Arm Machine Gun", 32 * elmo, 2.5
    mg.burst, mg.burstrate = 10, .1
    mg.damage = {default = 5, berat = 2.5, bangunan = 2.5}
    mg.customparams = mg.customparams or {}
    mg.customparams.target_terdekat = "1"
    weapons.rts_robot_penyerbu_f2_mg = mg
    -- Eight pellets that spread by 4.4 degrees: all of them hit a tank at 18 m, about half of them a squad.
    local gentel = salin(mg)
    gentel.name, gentel.range, gentel.reloadtime = "Arm Shotgun", 18 * elmo, 2.4
    gentel.burst, gentel.burstrate, gentel.projectiles, gentel.sprayangle, gentel.accuracy = 1, nil, 8, 800, 0
    gentel.damage = {default = 10, berat = 5, bangunan = 5}
    gentel.customparams.target_terdekat, gentel.customparams.fx_unity = nil, "gentel"
    weapons.rts_robot_penyerbu_f2_gentel = gentel
    -- Passive homing rockets like those of the old robot (user 2026-12-11: "roketnya pelan dan mengincar"): 22 m/s, 4 s of fuel. The
    -- tubes are fixed to the torso, so a rocket leaves in the direction of its tube and turns towards the target (radius 5 m).
    local roket = salin(weapons.rts_robot_roket_f2)
    roket.name, roket.range, roket.reloadtime = "Small Rockets", 40 * elmo, 5
    roket.burst, roket.burstrate = 6, 4 / fps
    roket.damage = {default = 17, berat = 21, bangunan = 20}
    roket.customparams.roket_pasif = "1"
    roket.weaponVelocity, roket.startvelocity, roket.weaponacceleration, roket.flighttime = 22 * elmo, 22 * elmo, 0, 4
    roket.fixedLauncher, roket.leadLimit, roket.turnrate = true, 0, 45000
    weapons.rts_robot_penyerbu_f2_roket = roket
    table.insert(units.pabrik_robot_f2.buildOptions, "robot_penyerbu_f2")
    padananF2.robot_penyerbu_f2 = "robot_penyerbu"
    table.insert(fraksi.armor.berat, "robot_penyerbu_f2")
end
""", 1)


ASSAULT_T2_F2_RIG = """-- Rig Tech 2 Assault Robot F2 (experimental). Model: blender-assets/fraksi-2/robot-assault-t2-f2 (Gemini, 2026-12-10).
-- Two legs, walked by Unity's RobotGait (gait clip). Script: scripts/robot_penyerbu_f2.lua (twin gun + two rocket pods).
return {min = -10, max = 25, max_roket = 45, hentak_laras = .8, hentak_roket = 1.2}
"""


ASSAULT_T2_F1_RIG = """-- Rig Tech 2 Assault Robot F1 (experimental). Model: blender-assets/fraksi-1/robot-assault-t2-f1 (Gemini, 2026-12-10).
-- Two legs, walked by Unity's RobotGait (gait clip). Script: scripts/robot_penyerbu_f2.lua (four cannons in turn).
return {min = -10, max = 25, hentak_laras = .8}
"""


MBT_T2_F2_RIG = """-- Rig Tech 2 Main Battle Tank F2 (experimental). Model: blender-assets/fraksi-2/tank-mbt-t2-f2 (Gemini, 2026-12-10),
-- numbers from paket_mbt_t2_f2.py (paket/geometri.json). Tracks and wheels are driven by Unity (TRACKRIG).
-- Script: scripts/robot_penyerbu_f2.lua with putar = "turret" (main gun + four corner rocket pods).
return {
    track = {kiri = {fase = {"track_kiri", "track_kiri_1", "track_kiri_2", "track_kiri_3"}, pitch = 1.40800, jarak = 18.8800},
             kanan = {fase = {"track_kanan", "track_kanan_1", "track_kanan_2", "track_kanan_3"}, pitch = 1.40800, jarak = 18.8800}},
    roda = {kiri = {{"roda_kiri_0", 3.5200}, {"roda_kiri_1", 4.0000}, {"roda_kiri_2", 4.0000}, {"roda_kiri_3", 4.0000}, {"roda_kiri_4", 4.0000}, {"roda_kiri_5", 4.0000}, {"roda_kiri_6", 4.0000}, {"roda_kiri_7", 4.0000}, {"roda_kiri_8", 4.3748}},
            kanan = {{"roda_0", 3.5200}, {"roda_1", 4.0000}, {"roda_2", 4.0000}, {"roda_3", 4.0000}, {"roda_4", 4.0000}, {"roda_5", 4.0000}, {"roda_6", 4.0000}, {"roda_7", 4.0000}, {"roda_8", 4.3748}}},
    putar = "turret", min = -8, max = 20, max_roket = 30, hentak_laras = 0, hentak_roket = .8,
}
"""


def prepare_mbt_t2_f2(game, defs_code):
    """Tech 2 Main Battle Tank F2, only in experimental (user 2026-12-10, Gemini model from the user's reference). Built
    in the Tech 2 Vehicle Factory F2. Long main gun plus four corner rocket pods (one piece). Tracks and wheels are
    driven by Unity from the rig. No Faction I version yet. Leaves a wreck. Must be called before
    prepare_t2_factory: each step inserts right after the same anchor, so this code runs after the factory exists.
    Returns defs.lua with the unit added."""
    source = PROJECT / "Tools/recoil_units/tank_mbt_t2_f2"
    for folder in ("objects3d", "unittextures", "unitpics"):
        for file in (source / folder).iterdir():
            shutil.copy2(file, game / folder / file.name)
    (game / "gamedata/tank_mbt_t2_f2-rig.lua").write_text(MBT_T2_F2_RIG, encoding="utf-8")
    file = game / "gamedata/ikon_unit.lua"
    code = file.read_text(encoding="utf-8-sig")
    old = '    robot_skirmisher = "robot",\n'
    assert code.count(old) == 1, "ikon_unit.lua changed in v3"
    file.write_text(code.replace(old, old + '    tank_mbt_t2_f2 = "tank",\n', 1), encoding="utf-8")
    anchor = 'table.insert(units.pabrik_robot.buildOptions, "robot_skirmisher")\n'
    assert anchor in defs_code, "defs.lua changed in v3"
    return defs_code.replace(anchor, anchor + """
-- Experimental: Tech 2 Main Battle Tank F2. Stats approved by the user ("setuju", 2026-12-10): about 1.9x the Heavy Tank's cost
-- for 2.5x its health and 1.7x its DPS, slower (2.6 m/s, the Blender demo speed). Main gun 73 DPS at 44 m, rocket pods
-- 30 DPS at 40 m.
do
    local function salin(t)
        if type(t) ~= "table" then return t end
        local hasil = {}
        for k, v in pairs(t) do hasil[k] = salin(v) end
        return hasil
    end
    local elmo, fps = 8, 30
    local def = salin(units.heavy_tank_f2)
    def.name, def.description = "Main Battle Tank", "Tech 2 battle tank. Long main gun and rocket pods"
    def.objectname, def.buildPic, def.script = "tank-mbt-t2-f2.glb", "tank-mbt-t2-f2.png", "robot_penyerbu_f2.lua"
    def.maxdamage, def.metalcost, def.energycost, def.buildtime = 5000, 850, 3400, 55 * fps
    def.speed, def.turnrate = 2.6 * elmo, 65536 / 7 / fps
    def.sightdistance = 48 * elmo
    def.footprintx, def.footprintz, def.movementclass = 4, 4, "tank_mbt_t2_f2"
    def.collisionvolumescales, def.collisionvolumeoffsets = "56 30 76", "0 15 0"
    def.customparams = {duduki = "1", turret_speed = "55", fraksi = "2", tier = "2"}
    def.weapons = {
        {name = "rts_tank_mbt_t2_f2_meriam", onlytargetcategory = "DARAT", mainDir = "0 0 1", maxAngleDif = 360},
        {name = "rts_tank_mbt_t2_f2_roket", onlytargetcategory = "DARAT", mainDir = "0 0 1", maxAngleDif = 360},
    }
    units.tank_mbt_t2_f2 = def
    local gun = salin(weapons.rts_meriam_berat)
    gun.name, gun.range, gun.reloadtime = "Long Main Gun", 44 * elmo, 3
    -- 100 m/s (user 2026-12-16 "pelan banget"): inherited 70 m/s from the Medium Tank cannon.
    gun.weaponvelocity = 100 * elmo
    gun.burst, gun.burstrate = 1, .1
    gun.damage = {default = 220}
    weapons.rts_tank_mbt_t2_f2_meriam = gun
    local roket = salin(weapons.rts_robot_roket_f2)
    roket.name, roket.range, roket.reloadtime = "Corner Rocket Pods", 40 * elmo, 6
    roket.burst, roket.burstrate = 12, .1
    roket.damage = {default = 15, berat = 18, bangunan = 18}
    -- Passive homing rocket (user 2026-12-11: "roketnya pelan dan mengincar"). Proposal: 22 m/s instead of 45-56,
    -- steady speed, 4 s of fuel; Tools/recoil_roket_pasif.lua bursts it when its target dies.
    roket.customparams.roket_pasif = "1"
    roket.weaponVelocity, roket.startvelocity, roket.weaponacceleration, roket.flighttime = 22 * elmo, 22 * elmo, 0, 4
    weapons.rts_tank_mbt_t2_f2_roket = roket
    movement[#movement + 1] = {name = "tank_mbt_t2_f2", footprintx = 4, footprintz = 4, speedmodclass = 0,
        maxslope = 28, maxwaterdepth = 0}
    table.insert(units.pabrik_t2_kendaraan_f2.buildOptions, "tank_mbt_t2_f2")
    table.insert(fraksi.armor.berat, "tank_mbt_t2_f2")
end
""", 1)


MBT_T2_F1_RIG = """-- Rig Tech 2 Super Heavy Tank F1 (experimental). Model: blender-assets/fraksi-1/super-heavy-f1-t2 (user's model,
-- 2026-12-19), numbers from paket_super_heavy_f1.py (Tools/recoil_units/tank_mbt_t2_f1/geometri.json). Tracks and wheels
-- are driven by Unity (TRACKRIG). Script: scripts/super_heavy_f1.lua (Tools/recoil_super_heavy_f1.lua).
return {
    track = {kiri = {fase = {"track_kiri", "track_kiri_1", "track_kiri_2", "track_kiri_3"}, pitch = 2.75574, jarak = 20.4360},
             kanan = {fase = {"track_kanan", "track_kanan_1", "track_kanan_2", "track_kanan_3"}, pitch = 2.75574, jarak = 20.4360}},
    roda = {kiri = {{"roda_kiri_0", 4.9280}, {"roda_kiri_1", 4.6720}, {"roda_kiri_2", 4.6720}, {"roda_kiri_3", 4.6720}, {"roda_kiri_4", 4.6720}, {"roda_kiri_5", 4.6720}, {"roda_kiri_6", 4.6720}, {"roda_kiri_7", 4.6720}, {"roda_kiri_8", 4.6720}, {"roda_kiri_9", 3.5600}},
            kanan = {{"roda_0", 4.9280}, {"roda_1", 4.6720}, {"roda_2", 4.6720}, {"roda_3", 4.6720}, {"roda_4", 4.6720}, {"roda_5", 4.6720}, {"roda_6", 4.6720}, {"roda_7", 4.6720}, {"roda_8", 4.6720}, {"roda_9", 3.5600}}},
    putar = "turret", min = -8, max = 15,
    recoil = {piece = "laras_kiri,laras_kanan", jarak = 3.5, pulih = 5},
}
"""


def prepare_mbt_t2_f1(game, defs_code):
    """Tech 2 tank F1, only in experimental. Since 2026-12-19 the user's Super Heavy model (blender-assets/fraksi-1/
    super-heavy-f1-t2: twin main gun, two twin MG stations on the glacis, rear gun; F1 grey camo and rust baked in)
    replaces the Gemini "Siege Tank" model (twin rotary cannons + roof missiles); the unit key stays tank_mbt_t2_f1.
    Built in the Tech 2 Vehicle Factory F1. Faction II counterpart: tank_mbt_t2_f2. Leaves a wreck. Must be called
    before prepare_mbt_t2_f2: each step inserts right after the same anchor, so this code runs after the F2 tank exists
    (it copies it). Returns defs.lua with the unit added."""
    source = PROJECT / "Tools/recoil_units/tank_mbt_t2_f1"
    for folder in ("objects3d", "unittextures", "unitpics"):
        for file in (source / folder).iterdir():
            shutil.copy2(file, game / folder / file.name)
    (game / "gamedata/tank_mbt_t2_f1-rig.lua").write_text(MBT_T2_F1_RIG, encoding="utf-8")
    shutil.copy2(PROJECT / "Tools/recoil_super_heavy_f1.lua", game / "scripts/super_heavy_f1.lua")
    file = game / "gamedata/ikon_unit.lua"
    code = file.read_text(encoding="utf-8-sig")
    old = '    robot_skirmisher = "robot",\n'
    assert code.count(old) == 1, "ikon_unit.lua changed in v3"
    file.write_text(code.replace(old, old + '    tank_mbt_t2_f1 = "tank",\n', 1), encoding="utf-8")
    anchor = 'table.insert(units.pabrik_robot.buildOptions, "robot_skirmisher")\n'
    assert anchor in defs_code, "defs.lua changed in v3"
    return defs_code.replace(anchor, anchor + """
-- Experimental: Tech 2 tank F1 "Siege Tank" (name, cost, health and speed approved by the user, "setuju", 2026-12-10).
-- Weapons follow the user's Super Heavy model (2026-12-19), Claude's proposal at about the old total DPS (107): twin
-- main gun 200 every 2.5 s, barrels in turn (80 DPS) at 44 m; rear gun 90 every 3 s (30 DPS) at 36 m, rear arc; two
-- twin MG stations (+-32 degrees) 3 every 0.1 s each vs infantry, 30 m, wide spray (tank MGs nerfed, user 2026-12-18).
do
    local function salin(t)
        if type(t) ~= "table" then return t end
        local hasil = {}
        for k, v in pairs(t) do hasil[k] = salin(v) end
        return hasil
    end
    local elmo, fps = 8, 30
    local def = salin(units.tank_mbt_t2_f2)
    def.name, def.description = "Siege Tank", "Tech 2 super heavy tank. Twin main gun, two machine gun stations and a rear gun"
    def.objectname, def.buildPic, def.script = "tank-mbt-t2-f1.glb", "tank-mbt-t2-f1.png", "super_heavy_f1.lua"
    def.speed = 2.5 * elmo
    def.movementclass = "tank_mbt_t2_f1"   -- footprint 4 x 4 like before: Recoil paths on a square
    -- 6.5 x 12.8 m hull, turret roof 5.6 m (model 15 m long with the guns)
    def.collisionvolumescales, def.collisionvolumeoffsets = "50 44 100", "0 22 0"
    def.customparams = {duduki = "1", turret_speed = "60", tier = "2"}
    def.weapons = {
        {name = "rts_tank_mbt_t2_f1_meriam_kembar", onlytargetcategory = "DARAT", mainDir = "0 0 1", maxAngleDif = 360},
        {name = "rts_tank_mbt_t2_f1_mg", onlytargetcategory = "DARAT", mainDir = "0 0 1", maxAngleDif = 64},
        {name = "rts_tank_mbt_t2_f1_mg", onlytargetcategory = "DARAT", mainDir = "0 0 1", maxAngleDif = 64},
        {name = "rts_tank_mbt_t2_f1_belakang", onlytargetcategory = "DARAT", mainDir = "0 0 -1", maxAngleDif = 270},
    }
    units.tank_mbt_t2_f1 = def
    local gun = salin(weapons.rts_meriam_berat)
    gun.name, gun.range, gun.reloadtime = "Twin Main Gun", 44 * elmo, 2.5
    gun.weaponvelocity = 100 * elmo
    gun.burst, gun.burstrate = 1, nil
    gun.damage = {default = 200}
    weapons.rts_tank_mbt_t2_f1_meriam_kembar = gun
    local back = salin(weapons.rts_meriam_berat)
    back.name, back.range, back.reloadtime = "Rear Gun", 36 * elmo, 3
    back.weaponvelocity = 90 * elmo
    back.burst, back.burstrate = 1, nil
    back.damage = {default = 90}
    back.customparams = back.customparams or {}
    back.customparams.gerbang_bidik = "mati"
    weapons.rts_tank_mbt_t2_f1_belakang = back
    local mg = salin(assert(weapons.rts_pengintai, "rts_pengintai missing"))
    mg.name, mg.range, mg.reloadtime = "Machine Gun Station", 30 * elmo, .1
    mg.burst, mg.burstrate = 1, .1
    mg.predictboost, mg.accuracy, mg.sprayangle = .5, .06, .1
    mg.damage = {default = 3, ringan = 3, berat = .75, bangunan = .6, anti_swarm_infanteri = 3.5}
    weapons.rts_tank_mbt_t2_f1_mg = mg
    movement[#movement + 1] = {name = "tank_mbt_t2_f1", footprintx = 4, footprintz = 4, speedmodclass = 0,
        maxslope = 28, maxwaterdepth = 0}
    table.insert(units.pabrik_t2_kendaraan.buildOptions, "tank_mbt_t2_f1")
    table.insert(fraksi.armor.berat, "tank_mbt_t2_f1")
    units.tank_mbt_t2_f2.customparams.dasar = "tank_mbt_t2_f1"
    padananF2.tank_mbt_t2_f2 = "tank_mbt_t2_f1"
end
""", 1)


def prepare_heavy_tank_t2(defs_code):
    """Heavy Tank F1 and F2 move from the Tech 1 to the Tech 2 Vehicle Factory (user 2026-12-21: "ya pindahin ke t2").
    Inserted before v3's weapon loop, so it runs after every factory and both Heavy Tank blocks (prepare_heavy_tank_f1
    makes the F1 cannon). Returns defs.lua."""
    anchor = "\n-- Unit tidak terlempar oleh ledakan"
    assert defs_code.count(anchor) == 1, "defs.lua changed in v3 (weapon loop comment)"
    return defs_code.replace(anchor, """
-- Experimental: Heavy Tank F1/F2 are Tech 2 (user 2026-12-21). Stats approved by the user ("oke", 2026-12-21): 2800 HP
-- (was 2000), 650 iron / 2400 energy / 45 s (was 450 / 1575 / 35 s), cannon damage x1.25 (F1 105 -> 131 per shell,
-- F2 70 -> 87.5 per barrel). Speed, range, reload and machine guns unchanged.
do
    local function lepas(list, key)
        for i = #list, 1, -1 do if list[i] == key then table.remove(list, i) end end
    end
    for _, pair in ipairs({{"heavy_tank", "pabrik_kendaraan", "pabrik_t2_kendaraan"},
                           {"heavy_tank_f2", "pabrik_kendaraan_f2", "pabrik_t2_kendaraan_f2"}}) do
        local key, t1, t2 = pair[1], pair[2], pair[3]
        local def = assert(units[key], key .. " missing")
        lepas(units[t1].buildOptions, key)
        table.insert(assert(units[t2], t2 .. " missing").buildOptions, 1, key)
        def.maxdamage, def.health = 2800, nil
        def.metalcost, def.energycost, def.buildtime = 650, 2400, 45 * 30
        def.metalCost, def.energyCost, def.buildTime = nil, nil, nil
        -- One table: v3 writes customParams for F2, and of two spellings the engine only keeps the lowercase one. Until 2026-12-27 the
        -- F2 tank lost its faction, base unit and combat mark that way: the AI never built it.
        local marks = def.customparams or def.customParams or {}
        def.customParams, def.customparams = nil, marks
        marks.tier = "2"
        local gun = weapons[def.weapons[1].name]
        local damage = {}
        for k, v in pairs(gun.damage) do damage[k] = v * 1.25 end
        gun.damage = damage    -- new table: the F1 cannon shares v3's rts_meriam_berat damage table
    end
end
""" + anchor, 1)


def prepare_heavy_tank_f2(game, defs_code):
    """Heavy Tank F2 "400" (user 2026-12-26, blender-assets/heavy-tank-400: "ini tank pengganti heavy tank yang sekarang di t2,
    senjatanya rail gun"; "gua setuju usulannya", 2026-12-27). Built after a drawing, packaged 1:1 by paket_tank_berat_f2.py. Same
    key and file names, so v3's copies are overwritten and the AI treats it as before; v3's rig_fraksi2.lua entry is renamed so
    gamedata/heavy_tank_f2-rig.lua is used. No turret: the hull turns to the target. Call after prepare_heavy_tank_t2: both Tech 2
    battle tanks copy the old tank before this code runs. Returns defs.lua with the changes."""
    source = PROJECT / "Tools/recoil_units/heavy_tank_f2"
    for folder in ("objects3d", "unittextures", "unitpics"):
        for file in (source / folder).iterdir():
            shutil.copy2(file, game / folder / file.name)
    shutil.copy2(source / "heavy_tank_f2-rig.lua", game / "gamedata/heavy_tank_f2-rig.lua")
    shutil.copy2(PROJECT / "Tools/recoil_heavy_tank_f2.lua", game / "scripts/heavy_tank_f2.lua")
    shutil.copy2(PROJECT / "Tools/recoil_tembus.lua", game / "LuaRules/Gadgets/experimental_tembus.lua")
    file = game / "gamedata/rig_fraksi2.lua"
    code = file.read_text(encoding="utf-8-sig")
    assert code.count("    heavy_tank_f2 = {") == 1, "rig_fraksi2.lua changed in v3 (heavy_tank_f2)"
    file.write_text(code.replace("    heavy_tank_f2 = {", "    heavy_tank_f2_lama = {", 1), encoding="utf-8")
    anchor = "\n-- Unit tidak terlempar oleh ledakan"
    assert defs_code.count(anchor) == 1, "defs.lua changed in v3 (weapon loop comment)"
    return defs_code.replace(anchor, """
-- Experimental: Heavy Tank F2 "400" with a railgun (2026-12-27). Health, cost, build time, speed and turn rate are the old tank's.
-- The user agreed to one heavy shot about every 5 s after 1.5 s of charging, and to a slug that goes through every enemy in line
-- (Tools/recoil_tembus.lua). Claude's numbers, set by simulated duels: 375 damage (the old gun's 75 per second), a quarter less
-- after each body, x.6 to buildings, 45 m (the old gun 38 m; past 35 m it needs a spotter, see KEEP_SIGHT); the slug flies on to 60 m.
do
    local function salin(t)
        if type(t) ~= "table" then return t end
        local hasil = {}
        for k, v in pairs(t) do hasil[k] = salin(v) end
        return hasil
    end
    local def = units.heavy_tank_f2
    def.script = "heavy_tank_f2.lua"
    def.description = "Turretless railgun tank, pierces a whole line"
    for key in pairs(def) do
        if type(key) == "string" and key:lower():match("^collisionvolume") then def[key] = nil end
    end
    -- hull and tracks without the gun and the antennas: 5.6 x 5.4 m, 6 m tall
    def.collisionvolumetype, def.collisionvolumescales, def.collisionvolumeoffsets = "box", "44.7 48.1 43.5", "0 0 0"
    def.customparams.ganti_moncong, def.customparams.turret_speed = nil, nil
    def.weapons = {{name = "rts_heavy_tank_f2_rel", onlytargetcategory = "DARAT", mainDir = "0 0 1", maxAngleDif = 360}}
    local gun = salin(assert(weapons.rts_robot_skirmisher_f2, "call prepare_skirmisher_f2 first"))
    gun.name, gun.range, gun.reloadtime = "Heavy Railgun", 45 * 8, 5
    gun.damage = {default = 375, bangunan = 375 * .6}
    -- The slug has no blast (recoil_tembus.lua cancels the engine's hit). The engine lets a gun fire at a point on the ground, or steeply
    -- down at a target close by, only when its line ends within this distance.
    gun.areaofeffect = 24
    gun.customparams.tembus, gun.customparams.tembus_jauh, gun.customparams.tembus_rupa = ".75", tostring(60 / 45), "berat"
    weapons.rts_heavy_tank_f2_rel = gun
    weapons.rts_meriam_berat_f2 = nil
end
""" + anchor, 1)


def prepare_tank_destroyer_t2_f1(game, defs_code):
    """Heavy Tank Destroyer F1 T2 (user 2026-12-20: "tank destroyer t2 udah jadi tolong masukin ke game, tambahin spot
    warna tim, model harus sama jgn ada yg dikompres"). Model blender-assets/fraksi-1/tank-destroyer-f1/heavy-v2,
    packaged 1:1 by paket_td_t2_f1.py (16,612 tris as in the source, own camo kept, team spots on the side guards and
    three bands on the barrel, 2048 textures). Casemate gun fixed in the hull plus a hull MG: script scripts/td_t2_f1.lua
    (Tools/recoil_td_t2_f1.lua). Built in the Tech 2 Vehicle Factory F1, F1 only. Call before prepare_t2_factory (each
    step inserts right after the same anchor, so the factory exists when this code runs). Returns defs.lua."""
    source = PROJECT / "Tools/recoil_units/tank_destroyer_t2_f1"
    for folder in ("objects3d", "unittextures", "unitpics"):
        for file in (source / folder).iterdir():
            shutil.copy2(file, game / folder / file.name)
    shutil.copy2(source / "tank_destroyer_t2_f1-rig.lua", game / "gamedata/tank_destroyer_t2_f1-rig.lua")
    shutil.copy2(PROJECT / "Tools/recoil_td_t2_f1.lua", game / "scripts/td_t2_f1.lua")
    file = game / "gamedata/ikon_unit.lua"
    code = file.read_text(encoding="utf-8-sig")
    old = '    robot_skirmisher = "robot",\n'
    assert code.count(old) == 1, "ikon_unit.lua changed in v3"
    file.write_text(code.replace(old, old + '    tank_destroyer_t2_f1 = "tank",\n', 1), encoding="utf-8")
    anchor = 'table.insert(units.pabrik_robot.buildOptions, "robot_skirmisher")\n'
    assert anchor in defs_code, "defs.lua changed in v3"
    return defs_code.replace(anchor, anchor + """
-- Experimental: Heavy Tank Destroyer F1 T2 (user's model 2026-12-20, scale 1:1 kept). Stats approved (user 2026-12-21):
-- 2400 HP, 600 iron / 2400 energy, 40 s, 3.5 m/s. Heavy Destroyer Cannon 480 every 5 s (96 DPS) at 56 m, fixed in
-- the hull (+-3 degrees, the script turns the stopped hull). Hull MG 3 every 0.3 s at 22 m, +-20 degrees.
do
    local function salin(t)
        if type(t) ~= "table" then return t end
        local hasil = {}
        for k, v in pairs(t) do hasil[k] = salin(v) end
        return hasil
    end
    local elmo, fps = 8, 30
    local def = salin(assert(units.medium_tank_destroyer, "medium_tank_destroyer missing"))
    def.name, def.description = "Heavy Tank Destroyer", "Tech 2 heavy casemate tank destroyer. Long-range anti-tank gun and a hull machine gun"
    def.objectname, def.buildpic, def.buildPic, def.script = "tank-destroyer-t2-f1.glb", "tank-destroyer-t2-f1.png", nil, "td_t2_f1.lua"
    def.health, def.metalcost, def.energycost, def.buildtime = 2400, 600, 2400, 40 * fps
    def.speed = 3.5 * elmo
    def.movementclass = "tank_destroyer_t2_f1"
    def.footprintx, def.footprintz = 3, 3
    -- 4.8 x 9.3 m with the barrel, 3.2 m tall; the box covers the hull (7.6 m)
    def.collisionvolumescales, def.collisionvolumeoffsets = "38 26 62", "0 13 0"
    def.customparams = def.customparams or {}
    def.customparams.tier = "2"
    def.weapons = {
        {name = "rts_tank_destroyer_t2_f1_meriam", onlytargetcategory = "DARAT", mainDir = "0 0 1", maxAngleDif = 48},
        {name = "rts_tank_destroyer_t2_f1_mg", onlytargetcategory = "DARAT", mainDir = "0 0 1", maxAngleDif = 40},
    }
    units.tank_destroyer_t2_f1 = def
    local gun = salin(assert(weapons.rts_medium_tank_destroyer, "rts_medium_tank_destroyer missing"))
    local factor = 480 / gun.damage.default
    for k, v in pairs(gun.damage) do gun.damage[k] = v * factor end
    gun.name, gun.range, gun.reloadtime = "Heavy Destroyer Cannon", 56 * elmo, 5
    gun.weaponvelocity, gun.weaponVelocity = nil, 110 * elmo
    weapons.rts_tank_destroyer_t2_f1_meriam = gun
    local mg = salin(assert(weapons.rts_pengintai, "rts_pengintai missing"))
    mg.name, mg.range, mg.reloadtime = "Hull MG", 22 * elmo, .3
    mg.damage = {default = 3, ringan = 3, berat = .9, bangunan = .75, anti_swarm_infanteri = 3.5}
    weapons.rts_tank_destroyer_t2_f1_mg = mg
    movement[#movement + 1] = {name = "tank_destroyer_t2_f1", footprintx = 3, footprintz = 3, speedmodclass = 0,
        maxslope = 28, maxwaterdepth = 0}
    table.insert(units.pabrik_t2_kendaraan.buildOptions, "tank_destroyer_t2_f1")
    table.insert(fraksi.armor.berat, "tank_destroyer_t2_f1")
end
""", 1)


ROCKET_ARTILLERY_T2_RIG = """-- Rig Rocket Artillery T2 F1 (experimental). Model: blender-assets/fraksi-1/rocket-artillery-f1-t2 (user's model,
-- game mesh by buat_mesh_game.py), numbers from paket_artileri_roket_t2_f1.py (paket/geometri.json). Tracks and wheels
-- are driven by Unity (TRACKRIG). Script: scripts/artileri_roket_t2.lua (naik = pod angle when firing, piston = ram
-- swing for that angle, both in degrees).
return {
    track = {kiri = {fase = {"track_kiri", "track_kiri_1", "track_kiri_2", "track_kiri_3"}, pitch = PITCH, jarak = JARAK},
             kanan = {fase = {"track_kanan", "track_kanan_1", "track_kanan_2", "track_kanan_3"}, pitch = PITCH, jarak = JARAK}},
    roda = {kiri = {RODA_KIRI},
            kanan = {RODA_KANAN}},
    naik = NAIK, piston = PISTON, laju_naik = 18,
    recoil = {piece = "pod", jarak = .25, pulih = 6},
}
"""


def prepare_rocket_artillery_t2(game, defs_code):
    """Rocket Artillery T2 F1, only in experimental (user 2026-12-15: "lanjutin"; the user's model brought into the
    triangle budget). Built in the Tech 2 Vehicle Factory F1. Fixed launcher: the hull turns to the target, the pod
    rises and fires 15 rockets that land at random within 10 m (at 30 m) to 30 m (at 200 m) of the aim point (user: "sebaran jatuh roket secara
    random dalam radius N, tentuin N nya"). Leaves a wreck. Returns defs.lua with the unit added."""
    source = PROJECT / "Tools/recoil_units/artileri_roket_t2_f1"
    for folder in ("objects3d", "unittextures", "unitpics"):
        for file in (source / folder).iterdir():
            shutil.copy2(file, game / folder / file.name)
    geo = json.loads((source / "geometri.json").read_text(encoding="utf-8"))["rig"]
    wheels = {side: ", ".join(f'{{"{prefix}{i}", {geo["roda_elmo"][f"{prefix}{i}"]:.4f}}}'
                              for i in range(sum(1 for k in geo["roda_elmo"] if k.startswith(prefix) and k[len(prefix):].isdigit())))
              for side, prefix in (("kiri", "roda_kiri_"), ("kanan", "roda_"))}
    rig = (ROCKET_ARTILLERY_T2_RIG.replace("PITCH", f'{geo["pitch_elmo"]:.5f}').replace("JARAK", f'{geo["jarak_elmo"]:.4f}')
           .replace("RODA_KIRI", wheels["kiri"]).replace("RODA_KANAN", wheels["kanan"])
           .replace("NAIK", f'{geo["pod_naik_deg"]:.1f}').replace("PISTON", f'{geo["piston_deg"]:.1f}'))
    (game / "gamedata/artileri_roket_t2_f1-rig.lua").write_text(rig, encoding="utf-8")
    shutil.copy2(PROJECT / "Tools/recoil_artileri_roket_t2.lua", game / "scripts/artileri_roket_t2.lua")
    shutil.copy2(PROJECT / "Tools/recoil_smg_terdekat.lua", game / "LuaRules/Gadgets/experimental_smg_terdekat.lua")
    file = game / "gamedata/ikon_unit.lua"
    code = file.read_text(encoding="utf-8-sig")
    old = '    robot_skirmisher = "robot",\n'
    assert code.count(old) == 1, "ikon_unit.lua changed in v3"
    file.write_text(code.replace(old, old + '    artileri_roket_t2_f1 = "artileri",\n', 1), encoding="utf-8")
    # A weapon with customparams sudut_tetap leaves at that elevation (degrees) instead of the 25-55 deg lob, and the
    # gadget solves the drop for it. The Rocket Artillery's rockets then leave along its raised launcher (user
    # 2026-12-15: "elevasi peluncuran roket biar singkron sama elevasi peluncurnya").
    file = game / "LuaRules/Gadgets/lintasan_meriam.lua"
    code = file.read_text(encoding="utf-8-sig")
    for old, new in (
        ("            sebaran[id] = {r = tonumber(def.customParams.sebaran), range = def.range}\n        end\n",
         "            sebaran[id] = {r = tonumber(def.customParams.sebaran), range = def.range}\n        end\n"
         "        if def.customParams.sudut_tetap then sudutTetap[id] = math.rad(tonumber(def.customParams.sudut_tetap)) end\n"
         "        if def.customParams.sebaran_min then\n"
         "            sebaran[id].min = tonumber(def.customParams.sebaran_min)\n"
         "            sebaran[id].dekat = tonumber(def.customParams.jarak_min) or 0\n"
         "        end\n"),
        ("local arcs, exact, sebaran = {}, {}, {}\n", "local arcs, exact, sebaran, sudutTetap = {}, {}, {}, {}\n"),
        ("        local pitch = lontar.sudut(math.sqrt((tx-bx)^2 + (tz-bz)^2))\n",
         "        local pitch = sudutTetap[weapon] or lontar.sudut(math.sqrt((tx-bx)^2 + (tz-bz)^2))\n"),
        # sebaran_min: the radius grows linearly from sebaran_min at jarak_min to sebaran at full range (user
        # 2026-12-15: "sebaran naikin jadi 30m, makin deket makin merapat sebaran sampai 10m").
        ("            local r = s.r * math.min(1, d / s.range) * math.sqrt(math.random())\n",
         "            local r = s.r * math.min(1, d / s.range)\n"
         "            if s.min then\n"
         "                local t = math.max(0, math.min(1, (d - s.dekat) / math.max(1, s.range - s.dekat)))\n"
         "                r = s.min + (s.r - s.min) * t\n"
         "            end\n"
         "            r = r * math.sqrt(math.random())\n"),
    ):
        assert code.count(old) == 1, "lintasan_meriam.lua changed in v3"
        code = code.replace(old, new, 1)
    # Salvo lock (user 2026-12-16: "ga pindah target mendadak kalau roketnya belum habis disembur"). A weapon with
    # customparams kunci_salvo keeps the target of its salvo's first rocket until the salvo is over: the engine may
    # not pick another target while that unit lives (AllowWeaponTarget), and every rocket of the salvo flies to that
    # unit (followed while it moves, its last known spot once it is dead or out of sight). The unit script reads the
    # rules param kunci_salvo (last frame of the lock) and does not turn the hull meanwhile.
    for old, new in (
        ("local arcs, exact, sebaran, sudutTetap = {}, {}, {}, {}\n",
         "local arcs, exact, sebaran, sudutTetap = {}, {}, {}, {}\n"
         "local kunciSalvo, kunci = {}, {}\n"),
        ("        if def.customParams.sudut_tetap then",
         "        if def.customParams.kunci_salvo then\n"
         "            kunciSalvo[id] = math.ceil((def.salvoSize or 1) * (def.salvoDelay or 0) * 30) + 20\n"
         "        end\n"
         "        if def.customParams.sudut_tetap then"),
        ("    if not arcs[weapon] then return true, priority end\n",
         "    if not arcs[weapon] then return true, priority end\n"
         "    local k = kunci[unit]\n"
         "    if k and k.unit and target ~= k.unit and k.sampai >= sp.GetGameFrame() and sp.ValidUnitID(k.unit)\n"
         "            and not sp.GetUnitIsDead(k.unit) then\n"
         "        return false, priority\n"
         "    end\n"),
        ("        local tx, ty, tz = lontar.target(owner, 1)\n        if not tx then return end\n",
         "        local tx, ty, tz\n"
         "        local hold, frame = kunciSalvo[weapon], sp.GetGameFrame()\n"
         "        local k = hold and kunci[owner]\n"
         "        if k and k.sampai >= frame then\n"
         "            if k.unit and sp.ValidUnitID(k.unit) and not sp.GetUnitIsDead(k.unit) then\n"
         "                local ux, uy, uz = lontar.posisiUnit(owner, k.unit)\n"
         "                if ux then k.x, k.y, k.z = ux, uy, uz end\n"
         "            end\n"
         "            tx, ty, tz = k.x, k.y, k.z\n"
         "        else\n"
         "            tx, ty, tz = lontar.target(owner, 1)\n"
         "            if hold and tx then\n"
         "                local kind, _, aim = sp.GetUnitWeaponTarget(owner, 1)\n"
         "                kunci[owner] = {unit = kind == 1 and aim or nil, x = tx, y = ty, z = tz, sampai = frame + hold}\n"
         "                sp.SetUnitRulesParam(owner, \"kunci_salvo\", frame + hold)\n"
         "            end\n"
         "        end\n"
         "        if not tx then return end\n"),
    ):
        assert code.count(old) == 1, "lintasan_meriam.lua changed in v3 (salvo lock)"
        code = code.replace(old, new, 1)
    code += "\nfunction gadget:UnitDestroyed(unit) kunci[unit] = nil end\n"
    file.write_text(code, encoding="utf-8")
    tail = "-- Ruang pemisah antarkendaraan"
    assert defs_code.count(tail) == 1, "defs.lua changed in v3"
    block = """-- Experimental: Rocket Artillery T2 F1 (user 2026-12-15). Stats are Claude's proposal (direction accepted by the user:
-- "cocok, lanjutin"): out-ranges the Medium Artillery (160 m), 15 rockets every 20 s that land at random within 30 m
-- of the aim point at full range, closing to 10 m at the 30 m minimum range, weak up close and blind
-- (needs spotters). Tech 2 Vehicle Factory F1.
do
    local function salin(t)
        if type(t) ~= "table" then return t end
        local hasil = {}
        for k, v in pairs(t) do hasil[k] = salin(v) end
        return hasil
    end
    local elmo, fps = 8, 30
    local def = salin(units.medium_artileri)
    def.name, def.description = "Rocket Artillery", "Tech 2 rocket battery. 15-rocket salvo, 10-30 m spread (tighter up close). Minimum range: 30 m. Two front SMGs fire on their own at the nearest enemy"
    def.objectname, def.buildpic, def.script = "artileri-roket-t2-f1.glb", "artileri-roket-t2-f1.png", "artileri_roket_t2.lua"
    def.health, def.metalcost, def.energycost, def.buildtime = 1400, 650, 2600, 45 * fps
    def.speed, def.turnrate = 2.2 * elmo, 40 * 65536 / (360 * fps)
    def.sightdistance = 45 * elmo
    def.footprintx, def.footprintz, def.movementclass = 4, 4, "artileri_roket_t2_f1"
    def.collisionvolumetype, def.collisionvolumescales, def.collisionvolumeoffsets = "Box", "42 28 72", "0 14 0"
    def.customparams = {duduki = "1", lontar = "1", tier = "2"}
    -- Weapons 2-3: the two front submachine guns, passive and independent (user 2026-12-15: "senjata utamanya roket,
    -- pasifnya 2x smg"). Each covers a 70 deg cone ahead (+-35 deg, about the traverse of the user's "Tengok" mounts)
    -- and shoots the enemy nearest its own muzzle (customparams target_terdekat, Tools/recoil_smg_terdekat.lua).
    local gun = {name = "rts_artileri_roket_t2_f1_smg", onlytargetcategory = "DARAT", mainDir = "0 0 1", maxAngleDif = 70}
    def.weapons = {{name = "rts_artileri_roket_t2_f1", onlytargetcategory = "DARAT", mainDir = "0 0 1", maxAngleDif = 360},
        gun, salin(gun)}
    units.artileri_roket_t2_f1 = def
    -- Same numbers as the F2 squad Submachine Gun (5 damage every 0.2 s) with 30 m reach, the rockets' minimum range.
    local smg = salin(weapons.rts_robot_infanteri)
    smg.name, smg.range, smg.reloadtime, smg.burst, smg.burstrate = "Submachine Gun", 30 * elmo, .2, 1, .1
    smg.tracks = false
    smg.damage = {default = 5}
    smg.customparams = smg.customparams or {}
    smg.customparams.fx_jejak = "kecil"         -- v3 effects: small-gun muzzle and hits
    smg.customparams.fx_unity = "smg_biru"      -- Unity: white-blue tracer (user: "warna tracer putih kebiruan")
    smg.customparams.target_terdekat = "1"
    weapons.rts_artileri_roket_t2_f1_smg = smg
    local w = salin(weapons.rts_robot_artileri)
    w.model = "fx-tracer-roket-kecil.glb"
    w.name, w.range, w.reloadtime, w.burst, w.burstrate = "Rocket Barrage", 200 * elmo, 20, 15, .2
    w.damage = {default = 60, berat = 50, bangunan = 70}
    -- 14 m across (7 m radius, 35% at the edge): bigger than the Medium Artillery's 8 m so a salvo spread over
    -- up to 30 m still blankets the area (user 2026-12-15: "damage areanya harusnya lebih besar").
    w.areaofeffect, w.edgeeffectiveness = 14 * elmo, .35
    w.craterareaofeffect, w.cratermult = 48, 3
    w.customparams.skala_benturan = "1"
    w.customparams.volume_tembak, w.customparams.volume_bentur = 6, 5
    w.customparams.jarak_min = tostring(30 * elmo)
    w.customparams.sebaran = tostring(30 * elmo)       -- at 200 m
    w.customparams.sebaran_min = tostring(10 * elmo)   -- at the 30 m minimum range, linear between
    w.customparams.sudut_tetap = "%.1f"
    w.customparams.kunci_salvo = "1"   -- whole salvo on one target (lintasan_meriam.lua salvo lock); F2 copies it
    w.customparams.fx_jejak = "roket_t2"   -- Unity: Gemini launch flipbooks + FX5-style trail
    weapons.rts_artileri_roket_t2_f1 = w
    movement[#movement + 1] = {name = "artileri_roket_t2_f1", footprintx = 4, footprintz = 4, speedmodclass = 0,
        maxslope = 28, maxwaterdepth = 0}
    table.insert(units.pabrik_t2_kendaraan.buildOptions, "artileri_roket_t2_f1")
    table.insert(fraksi.armor.berat, "artileri_roket_t2_f1")
end

""".replace('sudut_tetap = "%.1f"', f'sudut_tetap = "{geo["pod_naik_deg"]:.1f}"')
    return defs_code.replace(tail, block + tail, 1)


def prepare_riot_tank_f1(game, defs_code):
    """Riot Tank F1 with the user's new tracked model (user 2026-12-17, blender-assets/fraksi-1/anti-riot-tank-f1-t1),
    replacing the old wheeled one. Same files names (riot-tank.glb, riot-tank-bangkai.glb, riot-tank.png), so v3's
    copies are overwritten. The rig (Tools/recoil_units/riot_tank_f1/riot_tank-rig.lua) replaces the 4WS rig: tracks
    and wheels are driven by Unity. Script scripts/riot_tank_f1.lua: Riot Repeater on the turret (four barrels in
    turn) plus a weak hull machine gun as weapon 2 (user: "kemampuan dan jaraknya lemah"). Main weapon, cost and
    hit points stay. Returns defs.lua with the changes."""
    source = PROJECT / "Tools/recoil_units/riot_tank_f1"
    for folder in ("objects3d", "unittextures", "unitpics"):
        for file in (source / folder).iterdir():
            shutil.copy2(file, game / folder / file.name)
    shutil.copy2(source / "riot_tank-rig.lua", game / "gamedata/riot_tank-rig.lua")
    shutil.copy2(PROJECT / "Tools/recoil_riot_tank_f1.lua", game / "scripts/riot_tank_f1.lua")
    anchor = 'VFS.Include("gamedata/unit/riot_tank.lua")(units, weapons, fraksi.armor, padananF2)\n'
    assert anchor in defs_code, "defs.lua changed in v3 (riot_tank include)"
    return defs_code.replace(anchor, anchor + """
-- Experimental: Riot Tank F1, user's tracked model (2026-12-17). Hull machine gun as weapon 2: proposal 4 damage
-- every 0.25 s (16 DPS, 20 vs infantry squads) at 18 m, front arc +-35 degrees.
do
    local def = units.riot_tank
    def.script = "riot_tank_f1.lua"
    def.collisionvolumescales, def.collisionvolumeoffsets = "28 22 42", "0 11 -1"
    def.weapons[2] = {name = "rts_riot_tank_smg", onlytargetcategory = "DARAT", mainDir = "0 0 1", maxAngleDif = 70}
    local mg = {}
    for k, v in pairs(assert(weapons.rts_pengintai, "rts_pengintai missing")) do mg[k] = v end
    mg.customparams = {}
    for k, v in pairs(weapons.rts_pengintai.customparams or {}) do mg.customparams[k] = v end
    mg.name, mg.range, mg.reloadtime = "Hull Machine Gun", 18 * 8, .25
    mg.burst, mg.burstrate = 1, .1
    mg.damage = {default = 4, ringan = 4, berat = 1.2, bangunan = 1, anti_swarm_infanteri = 5}
    weapons.rts_riot_tank_smg = mg
    -- Main gun fires fast like a machine gun, the four barrels in turn (user 2026-12-17: "cepet nembaknya kaya
    -- senapan mesin silih berganti"). Same DPS as the old 1.55 s shot (74/31/22/12 per shot): 0.2 s per round,
    -- damage x 0.2/1.55; smaller splash per round (7 -> 3.5 m).
    local gun = assert(weapons.rts_riot_tank, "rts_riot_tank missing")
    local f = .2 / gun.reloadtime
    for armour, value in pairs(gun.damage) do gun.damage[armour] = value * f end
    gun.reloadtime, gun.areaofeffect = .2, 3.5 * 8
end
""", 1)


INK_UNITS = ("medium_artileri_f1", "medium_tank_destroyer_f1", "ink_f1")   # ink_f1: Tools/ink_semua_f1.py


def prepare_ink_lines(game):
    """F1 units with ink panel lines (user 2026-12-18: "medium artillery tambahin ink lines juga", "tank medium
    destroyer kasih ink lines"): v3's model with tex1 redrawn by Tools/tambah_ink_lines.py (4096, like the Medium Tank
    F1) into Tools/recoil_units/<unit>. Same file names, so v3's copies are overwritten; the F2 versions keep theirs."""
    for unit in INK_UNITS:
        source = PROJECT / "Tools/recoil_units" / unit
        for folder in ("objects3d", "unittextures"):
            for file in (source / folder).iterdir():
                shutil.copy2(file, game / folder / file.name)


def prepare_medium_tank_f1(game, defs_code):
    """Medium Tank F1 with the user's new model (user 2026-12-17, blender-assets/fraksi-1/medium-tank-f1-t1), replacing
    the old one. Same file names (medium-tank.glb, medium-tank-bangkai.glb, medium-tank.png), so v3's copies are
    overwritten; Medium Tank F2 keeps its own model and script. The rig (Tools/recoil_units/medium_tank_f1/
    medium_tank-rig.lua) is found before v3's flat medium_tank_rig.lua: tracks and wheels are driven by Unity. Script
    scripts/medium_tank_f1.lua: main gun on the turret plus the cupola machine gun (a rifleman in the open cupola,
    user: "infantry yang memegang senapan mesin tanknya") as weapon 2 and the hull gun as weapon 3.
    Returns defs.lua with the changes."""
    source = PROJECT / "Tools/recoil_units/medium_tank_f1"
    for folder in ("objects3d", "unittextures", "unitpics"):
        for file in (source / folder).iterdir():
            shutil.copy2(file, game / folder / file.name)
    shutil.copy2(source / "medium_tank-rig.lua", game / "gamedata/medium_tank-rig.lua")
    shutil.copy2(PROJECT / "Tools/recoil_medium_tank_f1.lua", game / "scripts/medium_tank_f1.lua")
    anchor = 'VFS.Include("gamedata/unit/riot_tank.lua")(units, weapons, fraksi.armor, padananF2)\n'
    assert anchor in defs_code, "defs.lua changed in v3 (riot_tank include)"
    return defs_code.replace(anchor, anchor + """
-- Experimental: Medium Tank F1, user's model (2026-12-17). Runs after fraksi2.lua, so Medium Tank F2 (a deep copy) keeps
-- its own script and weapons. Both machine guns share stats, with independent aim and reload.
do
    local def = units.medium_tank
    def.script = "medium_tank_f1.lua"
    def.collisionvolumescales, def.collisionvolumeoffsets = "39 28 56", "0 14 -4"
    def.weapons[2] = {name = "rts_medium_tank_mg", onlytargetcategory = "DARAT"}
    def.weapons[3] = {name = "rts_medium_tank_smg", onlytargetcategory = "DARAT", mainDir = "0 0 1", maxAngleDif = 120}
    local function machineGun(name)
        local mg = {}
        for k, v in pairs(assert(weapons.rts_pengintai, "rts_pengintai missing")) do mg[k] = v end
        mg.customparams = {}
        for k, v in pairs(weapons.rts_pengintai.customparams or {}) do mg.customparams[k] = v end
        -- Proposal (user 2026-12-18: "lemah, aimnya jelek, pelurunya nyebar, angle terbatas"): 6 every 0.15 s
        -- (40 DPS vs infantry), 30 m like the Rocket Artillery SMGs, full target lead, no spread.
        mg.name, mg.range, mg.reloadtime = name, 30 * 8, .15
        mg.burst, mg.burstrate = 1, .1
        mg.predictboost, mg.accuracy, mg.sprayangle = 1, 0, 0
        mg.damage = {default = 6, ringan = 6, berat = 1.5, bangunan = 1.2, anti_swarm_infanteri = 7}
        return mg
    end
    weapons.rts_medium_tank_mg = machineGun("Cupola Machine Gun")
    weapons.rts_medium_tank_smg = machineGun("Hull Machine Gun")
end
""", 1)


def prepare_medium_tank_f2(game, defs_code):
    """Medium Tank F2 "138" (user 2026-12-22, blender-assets/medium-tank-138: "medium tank baru mobilitas tinggi",
    "gantiin medium tank yang ada saat ini di fraksi 2", "harus 1:1 sama yang di blender"): four big wheels, twin cannon,
    radar dish, the new F2 green paint. Same file names (medium-tank-f2.glb, .png), so v3's copies are overwritten; v3's
    rig_fraksi2.lua entry is renamed so gamedata/medium_tank_f2-rig.lua is used. Returns defs.lua with the changes."""
    source = PROJECT / "Tools/recoil_units/medium_tank_f2"
    for folder in ("objects3d", "unittextures", "unitpics"):
        for file in (source / folder).iterdir():
            shutil.copy2(file, game / folder / file.name)
    shutil.copy2(source / "medium_tank_f2-rig.lua", game / "gamedata/medium_tank_f2-rig.lua")
    shutil.copy2(PROJECT / "Tools/recoil_medium_tank_f2.lua", game / "scripts/medium_tank_f2.lua")
    file = game / "gamedata/rig_fraksi2.lua"
    code = file.read_text(encoding="utf-8-sig")
    assert code.count("    medium_tank_f2 = {") == 1, "rig_fraksi2.lua changed in v3 (medium_tank_f2)"
    file.write_text(code.replace("    medium_tank_f2 = {", "    medium_tank_f2_lama = {", 1), encoding="utf-8")
    anchor = 'VFS.Include("gamedata/unit/riot_tank.lua")(units, weapons, fraksi.armor, padananF2)\n'
    assert anchor in defs_code, "defs.lua changed in v3 (riot_tank include)"
    return defs_code.replace(anchor, anchor + """
-- Experimental: Medium Tank F2 "138" (2026-12-22). High mobility, Claude's proposal: 6.8 m/s (was 5.5; Light Tank 7.4),
-- 5 m/s2 (was 3), 130 degrees/s (was 90). The twin cannon fires one barrel at a time: 55 every 0.95 s (58 DPS; user
-- 2026-12-23: "naikin kecepatan nembaknya", was 1.25 s = 44 DPS, the Heavy Tank has 60). Health, cost, range and sight stay.
do
    local def = units.medium_tank_f2
    def.script = "medium_tank_f2.lua"
    def.description = "Fast wheeled medium tank with radar jammer"
    -- Radar jammer (user 2026-12-23, agreed: 80 m across): everything of its side within 40 m is off enemy radar; enemy
    -- sight still sees it. Always on (the engine jams only while the unit is active), no energy cost.
    def.radarDistanceJam, def.activateWhenBuilt = 40 * 8, true
    def.speed, def.maxacc, def.turnrate = 6.8 * 8, 5 * 8 / (30 * 30), 130 * 65536 / (360 * 30)
    for key in pairs(def) do
        if type(key) == "string" and key:lower():match("^collisionvolume") then def[key] = nil end
    end
    -- hull and turret without the radar dish and antenna: 4.4 x 6.1 m, 4.0 m tall
    def.collisionvolumetype = "box"
    def.collisionvolumescales, def.collisionvolumeoffsets = "33 31 47", "0 15.5 0"
    local cannon = {}
    for k, v in pairs(weapons.rts_meriam_medium) do cannon[k] = v end
    cannon.customparams, cannon.damage = {}, {}
    for k, v in pairs(weapons.rts_meriam_medium.customparams or {}) do cannon.customparams[k] = v end
    for k, v in pairs(weapons.rts_meriam_medium.damage) do cannon.damage[k] = v / 2 end
    cannon.name, cannon.reloadtime = "Twin Medium Cannon", .95
    weapons.rts_medium_tank_f2_cannon = cannon
    def.weapons = {{name = "rts_medium_tank_f2_cannon", onlytargetcategory = "DARAT"}}
end
""", 1)


def prepare_tank_destroyer_f2(game, defs_code):
    """Tank Destroyer F2 "139" (user 2026-12-23, blender-assets/medium-destroyer-139/v2: "destroyer medium baru untuk
    fraksi 2 gantiin yang lama", "camo nya jangan diubah", "jangan ada yang dikompres"): the user's model 1:1. Same file
    names (medium-tank-destroyer-f2.glb, .png), so v3's copies are overwritten; v3's rig_fraksi2.lua entry is renamed so
    gamedata/medium_tank_destroyer_f2-rig.lua is used. Health, gun, cost and speed stay. Returns defs.lua with the changes."""
    source = PROJECT / "Tools/recoil_units/medium_tank_destroyer_f2"
    for folder in ("objects3d", "unittextures", "unitpics"):
        for file in (source / folder).iterdir():
            shutil.copy2(file, game / folder / file.name)
    shutil.copy2(source / "medium_tank_destroyer_f2-rig.lua", game / "gamedata/medium_tank_destroyer_f2-rig.lua")
    shutil.copy2(PROJECT / "Tools/recoil_destroyer_f2.lua", game / "scripts/destroyer_f2.lua")
    file = game / "gamedata/rig_fraksi2.lua"
    code = file.read_text(encoding="utf-8-sig")
    assert code.count("    medium_tank_destroyer_f2 = {") == 1, "rig_fraksi2.lua changed in v3 (medium_tank_destroyer_f2)"
    file.write_text(code.replace("    medium_tank_destroyer_f2 = {", "    medium_tank_destroyer_f2_lama = {", 1), encoding="utf-8")
    anchor = 'VFS.Include("gamedata/unit/riot_tank.lua")(units, weapons, fraksi.armor, padananF2)\n'
    assert anchor in defs_code, "defs.lua changed in v3 (riot_tank include)"
    return defs_code.replace(anchor, anchor + """
-- Experimental: Tank Destroyer F2 "139" (2026-12-23). Only the model, its script and the collision box change.
do
    local def = units.medium_tank_destroyer_f2
    def.script = "destroyer_f2.lua"
    for key in pairs(def) do
        if type(key) == "string" and key:lower():match("^collisionvolume") then def[key] = nil end
    end
    -- hull without the roof sight and barrel: 4.6 x 6.2 m, 4.4 m tall
    def.collisionvolumetype = "box"
    def.collisionvolumescales, def.collisionvolumeoffsets = "35 34 47", "0 17 0"
end
""", 1)


def prepare_scout_f2(game, defs_code):
    """Scout F2 "140" (user 2026-12-23, blender-assets/scout-140: "ada tank scout baru gantiin yang lama ... punya fraksi 2,
    seperti biasa jangan ada yang dikompress"): the user's model 1:1. Same file names (pengintai-f2.glb, .png), so v3's
    copies are overwritten; v3's rig_fraksi2.lua entry is renamed so gamedata/pengintai_f2-rig.lua is used. Health, gun,
    cost and speed stay. Returns defs.lua with the changes."""
    source = PROJECT / "Tools/recoil_units/pengintai_f2"
    for folder in ("objects3d", "unittextures", "unitpics"):
        for file in (source / folder).iterdir():
            shutil.copy2(file, game / folder / file.name)
    shutil.copy2(source / "pengintai_f2-rig.lua", game / "gamedata/pengintai_f2-rig.lua")
    shutil.copy2(PROJECT / "Tools/recoil_scout_f2.lua", game / "scripts/scout_f2.lua")
    file = game / "gamedata/rig_fraksi2.lua"
    code = file.read_text(encoding="utf-8-sig")
    assert code.count("    pengintai_f2 = {") == 1, "rig_fraksi2.lua changed in v3 (pengintai_f2)"
    file.write_text(code.replace("    pengintai_f2 = {", "    pengintai_f2_lama = {", 1), encoding="utf-8")
    anchor = 'VFS.Include("gamedata/unit/riot_tank.lua")(units, weapons, fraksi.armor, padananF2)\n'
    assert anchor in defs_code, "defs.lua changed in v3 (riot_tank include)"
    return defs_code.replace(anchor, anchor + """
-- Experimental: Scout F2 "140" (2026-12-23). Only the model, its script, name and collision box change.
do
    local def = units.pengintai_f2
    def.script = "scout_f2.lua"
    def.name = "Scout Tank"    -- was "Scout Halftrack"; full tracks now, same name as the Scout F1
    for key in pairs(def) do
        if type(key) == "string" and key:lower():match("^collisionvolume") then def[key] = nil end
    end
    -- hull without the turret, roof bar and bumper bars: 3.4 x 4.1 m, 3.0 m tall
    def.collisionvolumetype = "box"
    def.collisionvolumescales, def.collisionvolumeoffsets = "27 24 32", "0 12 0"
end
""", 1)


def prepare_engineer_f2(game, defs_code):
    """Engineer F2 "73" (user 2026-12-23, blender-assets/engineer-73/v2: "ada engineer baru fraksi 2 gantiin yang lama", its
    lasers "harusnya hadap depan"): the user's model with both laser arms turned to the front. Same file names
    (tank-insinyur-f2.glb, .png), so v3's copies are overwritten; v3's rig_fraksi2.lua entry is renamed so
    gamedata/tank_insinyur_f2-rig.lua is used. Health, cost, speed and build power stay. Returns defs.lua with the changes."""
    source = PROJECT / "Tools/recoil_units/tank_insinyur_f2"
    for folder in ("objects3d", "unittextures", "unitpics"):
        for file in (source / folder).iterdir():
            shutil.copy2(file, game / folder / file.name)
    shutil.copy2(source / "tank_insinyur_f2-rig.lua", game / "gamedata/tank_insinyur_f2-rig.lua")
    shutil.copy2(PROJECT / "Tools/recoil_insinyur_f2.lua", game / "scripts/insinyur_f2.lua")
    file = game / "gamedata/rig_fraksi2.lua"
    code = file.read_text(encoding="utf-8-sig")
    assert code.count("    tank_insinyur_f2 = {") == 1, "rig_fraksi2.lua changed in v3 (tank_insinyur_f2)"
    file.write_text(code.replace("    tank_insinyur_f2 = {", "    tank_insinyur_f2_lama = {", 1), encoding="utf-8")
    anchor = 'VFS.Include("gamedata/unit/riot_tank.lua")(units, weapons, fraksi.armor, padananF2)\n'
    assert anchor in defs_code, "defs.lua changed in v3 (riot_tank include)"
    return defs_code.replace(anchor, anchor + """
-- Experimental: Engineer F2 "73" (2026-12-23). Only the model, its script and the collision box change.
do
    local def = units.tank_insinyur_f2
    def.script = "insinyur_f2.lua"
    for key in pairs(def) do
        if type(key) == "string" and key:lower():match("^collisionvolume") then def[key] = nil end
    end
    -- hull without the arms and roof of the cab: 3.9 x 4.8 m, 5.2 m tall
    def.collisionvolumetype = "box"
    def.collisionvolumescales, def.collisionvolumeoffsets = "30 41 38", "0 20.5 0"
end
""", 1)


def prepare_medium_artillery_f2(game, defs_code):
    """Medium Artillery F2 "141" (user 2026-12-23, blender-assets/medium-artillery-141: "lanjut masukin ke game medium
    artillery fraksi 2 gantikan yang lama, sekalian dikasih strip warna tim"): built after the user's photos, 1:1. Same
    file names (medium-artileri-f2.glb, .png, medium_artileri_f2-rig.lua), so v3's copies are overwritten. The old one had
    a turret; this gun sits in the hull, which turns to the target (100 degrees/s; the turret had 90). Health, gun, cost
    and speed stay. Returns defs.lua with the changes."""
    source = PROJECT / "Tools/recoil_units/medium_artileri_f2"
    for folder in ("objects3d", "unittextures", "unitpics"):
        for file in (source / folder).iterdir():
            shutil.copy2(file, game / folder / file.name)
    rig = game / "gamedata/medium_artileri_f2-rig.lua"
    assert rig.exists(), "v3 moved the rig of medium_artileri_f2"
    shutil.copy2(source / rig.name, rig)
    shutil.copy2(PROJECT / "Tools/recoil_artileri_f2.lua", game / "scripts/artileri_f2.lua")
    anchor = 'VFS.Include("gamedata/unit/riot_tank.lua")(units, weapons, fraksi.armor, padananF2)\n'
    assert anchor in defs_code, "defs.lua changed in v3 (riot_tank include)"
    return defs_code.replace(anchor, anchor + """
-- Experimental: Medium Artillery F2 "141" (2026-12-23). Only the model, its script and the collision box change.
do
    local def = units.medium_artileri_f2
    def.script = "artileri_f2.lua"
    for key in pairs(def) do
        if type(key) == "string" and key:lower():match("^collisionvolume") then def[key] = nil end
    end
    -- hull without the gun, hatch, sight and outer pipes: 4.6 x 6.0 m, 4.4 m tall
    def.collisionvolumetype = "box"
    def.collisionvolumescales, def.collisionvolumeoffsets = "37 35 48", "0 17.5 -3"
end
""", 1)


def prepare_light_artillery_f2(game, defs_code):
    """Light Artillery F2 "155" (user 2026-12-23, blender-assets/light-artillery-155: "ini light artillery tank fraksi 2 ...
    selain main cannon, depan dan kiri kanannya ada mg sebagai pelindungnya", "lannjut integrasi ke game"): built after the
    user's drawing. Same file names (artileri-ringan-f2.glb, .png), so v3's copies are overwritten; v3's rig_fraksi2.lua entry
    is renamed so gamedata/artileri_ringan_f2-rig.lua is used. Like the 141 the gun sits in the hull, which turns to the target.
    Health, gun, cost and speed stay; the three machine guns are new. Returns defs.lua with the changes. Call after
    prepare_medium_artillery_f2 (same unit script)."""
    source = PROJECT / "Tools/recoil_units/artileri_ringan_f2"
    for folder in ("objects3d", "unittextures", "unitpics"):
        for file in (source / folder).iterdir():
            shutil.copy2(file, game / folder / file.name)
    shutil.copy2(source / "artileri_ringan_f2-rig.lua", game / "gamedata/artileri_ringan_f2-rig.lua")
    assert (game / "scripts/artileri_f2.lua").exists(), "call prepare_medium_artillery_f2 first"
    file = game / "gamedata/rig_fraksi2.lua"
    code = file.read_text(encoding="utf-8-sig")
    assert code.count("    artileri_ringan_f2 = {") == 1, "rig_fraksi2.lua changed in v3 (artileri_ringan_f2)"
    file.write_text(code.replace("    artileri_ringan_f2 = {", "    artileri_ringan_f2_lama = {", 1), encoding="utf-8")
    anchor = 'VFS.Include("gamedata/unit/riot_tank.lua")(units, weapons, fraksi.armor, padananF2)\n'
    assert anchor in defs_code, "defs.lua changed in v3 (riot_tank include)"
    return defs_code.replace(anchor, anchor + """
-- Experimental: Light Artillery F2 "155" (2026-12-23). The howitzer stays as it was. Weapons 2-4 are the machine guns on the
-- front, left and right (user: "depan dan kiri kanannya ada mg sebagai pelindungnya"). Numbers are Claude's proposal: 3 damage
-- every 0.3 s (10 DPS) like the hull MG of the Light Tank F1, 30 m reach = the howitzer's minimum range, +-40 degrees each, so
-- the four corners between them and the back stay open. Each gun shoots the enemy nearest its muzzle on its own
-- (customparams target_terdekat, Tools/recoil_smg_terdekat.lua).
do
    local def = units.artileri_ringan_f2
    def.script = "artileri_f2.lua"
    def.description = "Long-range indirect fire. Minimum range: 30 m. Three machine guns guard the front and both sides"
    for key in pairs(def) do
        if type(key) == "string" and key:lower():match("^collisionvolume") then def[key] = nil end
    end
    -- hull and tracks without the gun, cupola, crane and exhausts: 3.5 x 3.5 m, 3.7 m tall
    def.collisionvolumetype = "box"
    def.collisionvolumescales, def.collisionvolumeoffsets = "28 29.5 28", "0 14.8 0"
    local mg = {}
    for k, v in pairs(assert(weapons.rts_pengintai, "rts_pengintai missing")) do mg[k] = v end
    mg.customparams = {}
    for k, v in pairs(weapons.rts_pengintai.customparams or {}) do mg.customparams[k] = v end
    mg.name, mg.range, mg.reloadtime = "Hull MG", 30 * 8, .3
    mg.damage = {default = 3, ringan = 3, berat = .9, bangunan = .75, anti_swarm_infanteri = 3.5}
    mg.customparams.target_terdekat = "1"
    mg.customparams.gerbang_bidik = "mati"    -- the side barrels point across the hull; the script waits for the turn itself
    weapons.rts_artileri_ringan_f2_mg = mg
    -- mainDir x positive = heading -90 of the simulation, which Unity (a mirrored view of it) shows on the hull's left
    for i, direction in ipairs({"0 0 1", "1 0 0", "-1 0 0"}) do
        def.weapons[i + 1] = {name = "rts_artileri_ringan_f2_mg", onlytargetcategory = "DARAT", mainDir = direction, maxAngleDif = 80}
    end
end
""", 1)


def prepare_light_tank_f2(game, defs_code):
    """Light Tank F2 "01" (user 2026-12-23, blender-assets/light-tank-01: "ini light tank bentuknya memang destroyer, punya 2 mg
    di belakangnya, fraksi 2 gantiin model lama, punya mobilitas tinggi"): built after the drawing "Special Block 01" by Patrick
    Wagesreither. Same file names (tank-ringan-f2.glb, .png), so v3's copies are overwritten; v3's rig_fraksi2.lua entry is
    renamed so gamedata/tank_ringan_f2-rig.lua is used. No turret: the hull turns to the target. Health, cannon and cost stay;
    speed and the two machine guns are new. Returns defs.lua with the changes. Call after prepare_tank_destroyer_f2 (same unit
    script)."""
    source = PROJECT / "Tools/recoil_units/tank_ringan_f2"
    for folder in ("objects3d", "unittextures", "unitpics"):
        for file in (source / folder).iterdir():
            shutil.copy2(file, game / folder / file.name)
    shutil.copy2(source / "tank_ringan_f2-rig.lua", game / "gamedata/tank_ringan_f2-rig.lua")
    assert (game / "scripts/destroyer_f2.lua").exists(), "call prepare_tank_destroyer_f2 first"
    file = game / "gamedata/rig_fraksi2.lua"
    code = file.read_text(encoding="utf-8-sig")
    assert code.count("    tank_ringan_f2 = {") == 1, "rig_fraksi2.lua changed in v3 (tank_ringan_f2)"
    file.write_text(code.replace("    tank_ringan_f2 = {", "    tank_ringan_f2_lama = {", 1), encoding="utf-8")
    anchor = 'VFS.Include("gamedata/unit/riot_tank.lua")(units, weapons, fraksi.armor, padananF2)\n'
    assert anchor in defs_code, "defs.lua changed in v3 (riot_tank include)"
    return defs_code.replace(anchor, anchor + """
-- Experimental: Light Tank F2 "01" (2026-12-23). Numbers proposed by Claude, approved by the user 2026-12-24 ("usulan gua
-- setujui"). High mobility (user: "punya mobilitas tinggi"):
-- 8.4 m/s (was 7.4; Scout 9), 8 m/s2 (was 5.2), 200 degrees/s (was 145), which also makes up for the missing turret. Weapons 2
-- and 3 are the machine guns on the rear corners (user: "punya 2 mg di belakangnya"): 2 damage every 0.2 s (10 DPS) and 20 m
-- like the hull MG of the Light Tank F1. Each covers its own side from the nose to the back and shoots the enemy nearest its
-- muzzle on its own (customparams target_terdekat, Tools/recoil_smg_terdekat.lua). Health, cannon, cost and sight stay.
do
    local def = units.tank_ringan_f2
    def.script = "destroyer_f2.lua"
    def.description = "Fast turretless raider. Two machine guns cover its sides and back"
    def.speed, def.maxacc, def.turnrate = 8.4 * 8, 8 * 8 / (30 * 30), 200 * 65536 / (360 * 30)
    for key in pairs(def) do
        if type(key) == "string" and key:lower():match("^collisionvolume") then def[key] = nil end
    end
    -- hull and tracks without the gun, sight, antenna, machine guns and rear pipes: 3.2 x 3.5 m, 3.2 m tall
    def.collisionvolumetype = "box"
    def.collisionvolumescales, def.collisionvolumeoffsets = "26 26 28", "0 13 -2.5"
    local mg = {}
    for k, v in pairs(assert(weapons.rts_pengintai, "rts_pengintai missing")) do mg[k] = v end
    mg.customparams = {}
    for k, v in pairs(weapons.rts_pengintai.customparams or {}) do mg.customparams[k] = v end
    mg.name, mg.range, mg.reloadtime = "Rotary MG", 20 * 8, .2
    mg.damage = {default = 2, ringan = 2, berat = .6, bangunan = .5, anti_swarm_infanteri = 2.3}
    mg.customparams.target_terdekat = "1"
    mg.customparams.gerbang_bidik = "mati"    -- the drum guns are a single piece each; the script waits for the turn itself
    weapons.rts_tank_ringan_f2_mg = mg
    -- 89.5 degrees off the nose, +-100.5 (mg_busur + mg_longgar of the rig); mainDir x positive = heading -90 of the
    -- simulation, which Unity (a mirrored view of it) shows on the hull's left
    for i, direction in ipairs({"0.99996 0 0.0087", "-0.99996 0 0.0087"}) do
        def.weapons[i + 1] = {name = "rts_tank_ringan_f2_mg", onlytargetcategory = "DARAT", mainDir = direction, maxAngleDif = 201}
    end
end
""", 1)


def prepare_riot_robot_f2(game, defs_code):
    """Riot Robot F2 "370" (user 2026-12-24, blender-assets/riot-robot-370: "ini pengganti tank riot fraksi 2, jadi gada tank riot
    adanya robot riot, perannya dipindah ke robot", "senapannya senjata mesin"). Built after two drawings, packaged 1:1 by
    paket_robot_riot_f2.py. v3's Riot Tank F2 leaves the game: Faction II's version of riot_tank is this robot now
    (customparams.dasar), so rules that ask for the riot unit find it, and the robot factory builds it. The chest lasers and
    the rocket rack on its back do nothing yet. Returns defs.lua with the changes."""
    source = PROJECT / "Tools/recoil_units/robot_riot_f2"
    for folder in ("objects3d", "unittextures", "unitpics"):
        for file in (game / folder).glob("riot-tank-f2*"):     # the tank it replaces (this is the copy of v3's game)
            file.unlink()
        for file in (source / folder).iterdir():
            shutil.copy2(file, game / folder / file.name)
    shutil.copy2(source / "robot_riot_f2-rig.lua", game / "gamedata/robot_riot_f2-rig.lua")
    shutil.copy2(PROJECT / "Tools/recoil_robot_riot_f2.lua", game / "scripts/robot_riot_f2.lua")
    file = game / "gamedata/ikon_unit.lua"
    code = file.read_text(encoding="utf-8-sig")
    old = '    robot_skirmisher = "robot",\n'
    assert code.count(old) == 1, "ikon_unit.lua changed in v3"
    file.write_text(code.replace(old, old + '    robot_riot_f2 = "robot",\n', 1), encoding="utf-8")
    anchor = 'VFS.Include("gamedata/unit/riot_tank.lua")(units, weapons, fraksi.armor, padananF2)\n'
    assert anchor in defs_code, "defs.lua changed in v3 (riot_tank include)"
    return defs_code.replace(anchor, anchor + """
-- Experimental: Riot Robot F2 "370" in place of the Riot Tank F2 (2026-12-24). Speed is the walk of the Blender demo, 3.0 m/s
-- (user: yes); the other numbers are Claude's proposal. Cost, build time, sight, range and armour class are the tank's. It
-- walks half as fast as the tank drove, so it is tougher (1000 instead of 700) and its gun beats infantry a little faster:
-- bursts of 12 rounds, 15 per second like the demo, one burst every 1.8 s.
do
    local function salin(t)
        if type(t) ~= "table" then return t end
        local hasil = {}
        for k, v in pairs(t) do hasil[k] = salin(v) end
        return hasil
    end
    local function cabut(daftar, kunci)
        for i = #daftar, 1, -1 do if daftar[i] == kunci then table.remove(daftar, i) end end
    end
    local elmo, fps = 8, 30
    local tank, meriam = assert(units.riot_tank_f2, "riot_tank_f2 missing"), assert(weapons.rts_riot_tank_f2)
    units.riot_tank_f2, weapons.rts_riot_tank_f2, padananF2.riot_tank_f2 = nil, nil, nil
    cabut(units.pabrik_kendaraan_f2.buildOptions, "riot_tank_f2")
    cabut(fraksi.armor.ringan, "riot_tank_f2")

    local def = salin(units.robot_skirmisher)
    def.name, def.description = "Riot Robot", "Anti-infantry walker. Heavy machine gun"
    def.objectname, def.buildpic, def.script = "robot-riot-f2.glb", "robot-riot-f2.png", "robot_riot_f2.lua"
    def.health = 1000
    def.metalcost, def.energycost, def.buildtime, def.sightdistance = tank.metalcost, tank.energycost, tank.buildtime, tank.sightdistance
    def.speed, def.maxacc, def.turnrate = 3 * elmo, 4 * elmo / (fps * fps), 100 * 65536 / (360 * fps)
    def.footprintx, def.footprintz, def.movementclass = 2, 2, "robot_riot_f2"
    -- shoulder to shoulder with gun and shield, without barrel, antenna and rocket rack: 3.2 x 2.5 m, 3.6 m tall
    def.collisionvolumescales, def.collisionvolumeoffsets = "26 29 20", "0 14.5 0"
    def.customparams = {duduki = "1", turret_speed = "115", dasar = "riot_tank", fraksi = "2"}
    def.weapons = {{name = "rts_robot_riot_f2", onlytargetcategory = "DARAT", mainDir = "0 0 1", maxAngleDif = 360}}
    units.robot_riot_f2 = def
    -- "Heavy Machine Gun" on an rts_robot_ key: the small-arms rule below sets x.4 for light vehicles and x.25 for heavy ones.
    local gun = salin(weapons.rts_pengintai)
    gun.name, gun.range, gun.reloadtime = "Heavy Machine Gun", meriam.range, 1.8
    gun.burst, gun.burstrate = 12, .066
    gun.accuracy, gun.sprayangle = 150, 500
    gun.damage = {default = 6, ringan = 6, bangunan = 1.4, anti_swarm_infanteri = 9}
    weapons.rts_robot_riot_f2 = gun
    movement[#movement + 1] = {name = "robot_riot_f2", footprintx = 2, footprintz = 2, speedmodclass = 1,
        maxslope = 28, maxwaterdepth = 0}
    table.insert(units.pabrik_robot_f2.buildOptions, "robot_riot_f2")
    table.insert(fraksi.armor.ringan, "robot_riot_f2")      -- moves on to "kendaraan" with the light vehicles (see below)
    padananF2.robot_riot_f2 = "riot_tank"
end
""", 1)


def prepare_anti_swarm_f2(game, defs_code):
    """Anti-Swarm Robot F2 "228" (user 2026-12-25, blender-assets/anti-swarm-228: "ini anti swarm senjatanya MG yang menembak tiada
    henti", "menggantikan robot swarm yang lama"). Built after a drawing, packaged 1:1 by paket_anti_swarm_f2.py. It keeps the
    key, the file names and the place in the Barracks' list of v3's robot, so the AI treats it as before. Returns defs.lua with
    the changes."""
    source = PROJECT / "Tools/recoil_units/robot_anti_swarm_f2"
    for folder in ("objects3d", "unittextures", "unitpics"):
        for file in (game / folder).glob("robot-anti-swarm-f2*"):     # the robot it replaces (this is the copy of v3's game)
            file.unlink()
        for file in (source / folder).iterdir():
            shutil.copy2(file, game / folder / file.name)
    shutil.copy2(source / "robot_anti_swarm_f2-rig.lua", game / "gamedata/robot_anti_swarm_f2-rig.lua")
    shutil.copy2(PROJECT / "Tools/recoil_robot_anti_swarm_f2.lua", game / "scripts/robot_anti_swarm_f2.lua")
    anchor = 'VFS.Include("gamedata/unit/robot_anti_swarm.lua")(units, weapons, movement, fraksi.armor)\n'
    assert anchor in defs_code, "defs.lua changed in v3 (robot_anti_swarm include)"
    return defs_code.replace(anchor, anchor + """
-- Experimental: Anti-Swarm Robot F2 "228" in place of v3's (2026-12-25). Cost, build time, sight, speed, range, the blast of its
-- rounds and the damage per second are the old robot's. Claude's proposal: 15 rounds per second without a pause like the demo
-- (it was 10) with two thirds of the damage each, a little scatter, 160 degrees/s (240), and 700 health (420): it is 3.6 m
-- tall instead of 2, so more rounds hit it. In simulated duels it does as well as the old robot against vehicles; three of
-- them beat two rifle squads, the same iron, in 17 of 20 (the old one: 3 of 20).
do
    local elmo, fps = 8, 30
    local def, gun = assert(units.robot_anti_swarm_f2), assert(weapons.rts_robot_anti_swarm_f2)
    def.description, def.script = "Anti-infantry walker. Machine gun that never pauses", "robot_anti_swarm_f2.lua"
    def.health = 700
    def.turnrate = 160 * 65536 / (360 * fps)
    def.footprintx, def.footprintz = 3, 3
    -- the box with its arms, without gun, bags and antenna: 2.3 x 2.5 m, 3.5 m tall
    def.collisionvolumescales, def.collisionvolumeoffsets = "18 28 20", "0 0 0"
    def.customparams.turret_speed = "150"
    def.weapons[1].maxAngleDif = 360
    gun.name = "Rotary Machine Gun"
    gun.reloadtime, gun.burstrate, gun.burst = 2 / fps, 2 / fps, 1
    gun.sprayangle = 100
    for kelas, damage in pairs(gun.damage) do gun.damage[kelas] = damage * 2 / 3 end
    for _, class in ipairs(movement) do
        if class.name == "robot_anti_swarm_f2" then class.footprintx, class.footprintz = 3, 3 end
    end
end
""", 1)


def prepare_raider_f2(game, defs_code):
    """Raider F2 "28" (user 2026-12-25, blender-assets/raider-28: "tank raider pengganti peran robot raider fraksi 2", "masukin ke
    game"). A small car built after a drawing, with the machine guns of the Light Tank F2 on its sides, packaged 1:1 by
    paket_raider_f2.py. It takes the place of the Raider Robot F2: Faction II's version of robot_raider (customparams.dasar), in
    the same place of the Barracks' list, so the AI treats it as before. Returns defs.lua with the changes. Call after
    prepare_raider_robot and after prepare_rocket_artillery_t2 (nearest-target gadget)."""
    source = PROJECT / "Tools/recoil_units/raider_f2"
    for folder in ("objects3d", "unittextures", "unitpics"):
        for file in (source / folder).iterdir():
            shutil.copy2(file, game / folder / file.name)
    shutil.copy2(source / "raider_f2-rig.lua", game / "gamedata/raider_f2-rig.lua")
    shutil.copy2(PROJECT / "Tools/recoil_raider_f2.lua", game / "scripts/raider_f2.lua")
    assert (game / "LuaRules/Gadgets/experimental_smg_terdekat.lua").exists(), "call prepare_rocket_artillery_t2 first"
    file = game / "gamedata/ikon_unit.lua"
    code = file.read_text(encoding="utf-8-sig")
    old = '    tank_ringan = "tank_ringan",\n'
    assert code.count(old) == 1, "ikon_unit.lua changed in v3"
    file.write_text(code.replace(old, old + '    raider_f2 = "tank_ringan",\n', 1), encoding="utf-8")
    anchor = 'VFS.Include("gamedata/unit/riot_tank.lua")(units, weapons, fraksi.armor, padananF2)\n'
    assert anchor in defs_code, "defs.lua changed in v3 (riot_tank include)"
    return defs_code.replace(anchor, anchor + """
-- Experimental: Raider F2 "28" in place of the Raider Robot F2 (2026-12-25). Health, cost, build time, sight, speed, range,
-- the bonus against economy buildings and the damage per second are the robot's (the Raider Robot F1 above). Claude's
-- proposal: 7 m/s2 and 160 degrees/s (the robot: 9 and 300, on legs), and the fire split over two guns that each look after
-- their own side (scripts/raider_f2.lua): bursts of 9 rounds, 15 per second like the demo, every 1.6 s = 11.25 per gun,
-- 22.5 together. As a vehicle it moves on to the armour class "kendaraan" (see below): rifles do x.4 to it.
do
    local function salin(t)
        if type(t) ~= "table" then return t end
        local hasil = {}
        for k, v in pairs(t) do hasil[k] = salin(v) end
        return hasil
    end
    local elmo, fps = 8, 30
    local def = salin(assert(units.robot_raider, "robot_raider missing"))
    def.name, def.description = "Raider Car", "Fast raider. Two machine guns, bonus against economy buildings"
    def.objectname, def.buildpic, def.script = "raider-f2.glb", "raider-f2.png", "raider_f2.lua"
    def.maxacc, def.turnrate = 7 * elmo / (fps * fps), 160 * 65536 / (360 * fps)
    -- 3 x 3 squares like the other light vehicles of Faction II; on the robot's 2 x 2 parked cars stood 1.3 m into each other
    def.footprintx, def.footprintz, def.movementclass = 3, 3, "raider_f2"
    -- the car without its antenna and the outer half of the drum guns: 2.4 x 3.75 m, 3 m tall, from the ground up (the offset
    -- counts from the middle of the model, which the antenna raises)
    def.collisionvolumescales, def.collisionvolumeoffsets = "19 24 30", "0 -1.7 0"
    def.customparams = {duduki = "1", peran_tempur = "raider", dasar = "robot_raider", fraksi = "2"}
    -- left gun, right gun. Both all round for the engine, their arcs are in the unit script
    def.weapons = {}
    for i = 1, 2 do
        def.weapons[i] = {name = "rts_raider_f2", onlytargetcategory = "DARAT", mainDir = "0 0 1", maxAngleDif = 360}
    end
    units.raider_f2 = def
    local gun = salin(weapons.rts_robot_raider)
    gun.name, gun.reloadtime, gun.burst, gun.burstrate = "Rotary MG", 1.6, 9, .07
    gun.damage = {default = 2, berat = 1, bangunan = 1}
    gun.customparams.target_terdekat = "1"
    gun.customparams.gerbang_bidik = "mati"      -- the script waits for the turn itself, like the light tank's drum guns
    weapons.rts_raider_f2 = gun
    movement[#movement + 1] = {name = "raider_f2", footprintx = 3, footprintz = 3, speedmodclass = 0,
        maxslope = 28, maxwaterdepth = 0}
    -- Built in the Barracks although it is a car, to be there from the start like the robot was (user 2026-12-25: "masukin
    -- raider itu ke barracks sehingga masuk produksi awal"). It fits: room 5.9 x 8 m, gate 5.4 m wide, car 2.6 x 4.1 m.
    local list, place = units.pabrik_robot_f2.buildOptions, nil
    for i, key in ipairs(list) do
        if key == "robot_penyerbu_f2" then place = i + 1 end
    end
    table.insert(list, assert(place, "robot_penyerbu_f2 missing in the Barracks' list"), "raider_f2")
    table.insert(fraksi.armor.ringan, "raider_f2")
    padananF2.raider_f2 = "robot_raider"
end
""", 1)


def prepare_hq_f2(game, defs_code):
    """HQ F2 (user 2026-12-24, blender-assets/hq-f2-baru: "lanjutin bangunan hq baru fraksi 2") in place of v3's Command Core F2.
    Same file names (inti-komando-f2.glb, .png), so v3's copies are overwritten. Health, income, repair zone, sight and the
    time an engineer takes stay. New: the engineer is built in the garage and drives out through the gate, the footprint is the
    size of the smaller building, and shells hit its walls (mins/maxs in the .glb.lua). Returns defs.lua with the changes."""
    source = PROJECT / "Tools/recoil_units/inti_komando_f2"
    for folder in ("objects3d", "unittextures", "unitpics"):
        for file in (source / folder).iterdir():
            shutil.copy2(file, game / folder / file.name)
    shutil.copy2(PROJECT / "Tools/recoil_hq_f2.lua", game / "scripts/inti_komando_f2.lua")
    # The free Defense Tower of the match start stands 19 m from the HQ towards the middle of the map, often straight in front.
    # The old HQ built its engineer outside; now that place is the way out of the gate.
    file = game / "luarules/Gadgets/mulai_skenario.lua"
    code = file.read_text(encoding="utf-8-sig")
    for old, new in (
        ("local function menaraAwal(nama, x, z, team, awal)\n", "local function menaraAwal(nama, x, z, team, awal, gerbang)\n"),
        ("            if bebas and Spring.TestBuildOrder(def.id, bx, by, bz, hadap) == 2 then\n",
         """            -- Experimental: not in front of the HQ's gate. Half the tower (4 m) and half an engineer's lane (3.5 m).
            if gerbang then
                local ax, az = unpack(({[0] = {0, 1}, {1, 0}, {0, -1}, {-1, 0}})[gerbang])
                local depan, samping = (bx - x) * ax + (bz - z) * az, math.abs((bx - x) * az - (bz - z) * ax)
                if depan > 0 and samping < 32 + 28 then bebas = false end
            end
            if bebas and Spring.TestBuildOrder(def.id, bx, by, bz, hadap) == 2 then
"""),
        ('            menaraAwal(k("menara_pertahanan"), x, z, team, awal)\n',
         '            menaraAwal(k("menara_pertahanan"), x, z, team, awal, k("inti_komando") == "inti_komando_f2" and facing or nil)\n'),
    ):
        assert code.count(old) == 1, "mulai_skenario.lua changed in v3: " + old.strip()
        code = code.replace(old, new, 1)
    file.write_text(code, encoding="utf-8")
    anchor = 'VFS.Include("gamedata/unit/riot_tank.lua")(units, weapons, fraksi.armor, padananF2)\n'
    assert anchor in defs_code, "defs.lua changed in v3 (riot_tank include)"
    return defs_code.replace(anchor, anchor + """
-- Experimental: HQ F2 (2026-12-24). 9 x 9 squares (18 m) like the HQ of Faction I; v3 used 11 x 11 for its 21 m model.
-- Yard map, 1 m cells, back row first: solid behind the garage, a 6 m lane from the garage through the gate, and the last
-- metre in front of the wall free, where only the ramp lies.
do
    local def = units.inti_komando_f2
    assert(def.script and def.footprintx == 11 and def.footprintz == 11 and def.yardMap, "inti_komando_f2 changed in v3")
    def.script, def.footprintx, def.footprintz = "inti_komando_f2.lua", 9, 9
    def.yardMap = "h" .. ("o"):rep(18 * 8) .. ("oooooo" .. "cccccc" .. "oooooo"):rep(9) .. ("y"):rep(18)
end
""", 1)


def prepare_barracks_f2(game, defs_code):
    """Barracks F2 (user 2026-12-24, blender-assets/barracks-f2: "lanjut ke barracks pengganti pabrik robot") in place of v3's Robot
    Factory F2. Same key and file names (pabrik-robot-f2.glb, .png), so the AI and every rule that asks for the robot factory find
    it and v3's copies are overwritten. Cost, health, build time, footprint, sight and the time each squad or robot takes stay.
    New: the name, the sliding doors and the searchlight, a lane that starts in the middle of the room, where squads are made
    now, and shells hit its walls (mins/maxs in the .glb.lua). Returns defs.lua with the changes."""
    source = PROJECT / "Tools/recoil_units/pabrik_robot_f2"
    for folder in ("objects3d", "unittextures", "unitpics"):
        for file in (source / folder).iterdir():
            shutil.copy2(file, game / folder / file.name)
    shutil.copy2(PROJECT / "Tools/recoil_barracks_f2.lua", game / "scripts/barracks_f2.lua")
    anchor = 'VFS.Include("gamedata/unit/riot_tank.lua")(units, weapons, fraksi.armor, padananF2)\n'
    assert anchor in defs_code, "defs.lua changed in v3 (riot_tank include)"
    return defs_code.replace(anchor, anchor + """
-- Experimental: Barracks F2 in place of the Robot Factory F2 (2026-12-24).
-- Yard map, 1 m cells, back row first: solid behind the room, then a 6 m lane from the room through the gate. The last 2 m left
-- and right of the ramp are free: the walls end there. v3 took the way out from Faction I's factory, whose door is 2 m aside.
do
    local def = units.pabrik_robot_f2
    assert(def.script and def.footprintx == 8 and def.footprintz == 8 and def.yardMap, "pabrik_robot_f2 changed in v3")
    def.name, def.description, def.script = "Barracks", "Produces infantry squads, combat robots and raider cars", "barracks_f2.lua"
    def.yardMap = "h" .. ("o"):rep(16 * 4) .. ("oooooccccccooooo"):rep(10) .. ("yyyyyccccccyyyyy"):rep(2)
end
""", 1)


def prepare_vehicle_factory_f2(game, defs_code):
    """Vehicle Factory F2 (user 2026-12-24, blender-assets/pabrik-kendaraan-f2-baru: "lanjut pabrik kendaraan") in place of v3's.
    Same key and file names (pabrik-kendaraan-f2.glb, .png), so the AI and every rule that asks for the vehicle factory find it
    and v3's copies are overwritten. Name, cost, health, build time, footprint, sight and the time each vehicle takes stay.
    New: a block that splits in two instead of a gate, the lasers, a free last metre left and right of the way out, and shells
    hit the block as wide as it stands open (mins/maxs in the .glb.lua, then the unit script). Returns defs.lua with the changes."""
    source = PROJECT / "Tools/recoil_units/pabrik_kendaraan_f2"
    for folder in ("objects3d", "unittextures", "unitpics"):
        for file in (source / folder).iterdir():
            shutil.copy2(file, game / folder / file.name)
    shutil.copy2(PROJECT / "Tools/recoil_vehicle_factory_f2.lua", game / "scripts/vehicle_factory_f2.lua")
    anchor = 'VFS.Include("gamedata/unit/riot_tank.lua")(units, weapons, fraksi.armor, padananF2)\n'
    assert anchor in defs_code, "defs.lua changed in v3 (riot_tank include)"
    return defs_code.replace(anchor, anchor + """
-- Experimental: the new Vehicle Factory F2 (2026-12-24).
-- Yard map, 1 m cells, back row first: solid engine block, then the 6 m lane through the gap. Left and right of it is solid too,
-- because the halves slide there; only the last metre is free, the front walls end before it.
do
    local def = units.pabrik_kendaraan_f2
    assert(def.script and def.footprintx == 8 and def.footprintz == 8 and def.yardMap, "pabrik_kendaraan_f2 changed in v3")
    def.script = "vehicle_factory_f2.lua"
    def.yardMap = "h" .. ("o"):rep(16 * 4) .. ("oooooccccccooooo"):rep(11) .. "yyyyyccccccyyyyy"
end
""", 1)


def riot_robot_ai_patches():
    """AI production of the Riot Robot F2: the weight the Riot Tank has in the vehicle list, now in the robot list. Faction II's
    vehicle factory can no longer build its riot unit, so its list keeps only what it can build. The same goes for the Barracks,
    because Faction II has no artillery robot any more (user 2026-12-26). After t2_ai_patches (bisaDibuat)."""
    return [
        ("""    {nama = "robot_infanteri", dasar = 2, lawanBerat = 0, lawanRingan = .3},
""", """    {nama = "robot_riot_f2", dasar = 1, lawanBerat = 0, lawanRingan = 0, antiGerombolan = true, lawanRaider = .25},
    -- Machine Gun Team F2 (2026-12-26, proposal): a few of them, more against visible infantry and light vehicles.
    {nama = "robot_mg_f2", dasar = 1, lawanBerat = 0, lawanRingan = .25, maks = 4, porsi = .15},
    {nama = "robot_infanteri", dasar = 2, lawanBerat = 0, lawanRingan = .3},
"""),
        ("""    local bobotKendaraan = versiBobot(tim, bobotKendaraan)
""", """    local bobotKendaraan = bisaDibuat(pabrik, versiBobot(tim, bobotKendaraan))
"""),
        ("""    local bobotRobot = versiBobot(tim, bobotRobot)
""", """    local bobotRobot = bisaDibuat(pabrikRobot, versiBobot(tim, bobotRobot))
"""),
    ]


def prepare_scout_f1(game, defs_code):
    """Scout F1 with the user's new tracked model (user 2026-12-19, blender-assets/fraksi-1/scout-f1: 360 degree turret
    gun plus a hull gun, F1 grey camo baked in, the painted number "7" kept), replacing the Scout Halftrack. Same file
    names (pengintai.glb, pengintai.png), so v3's copies are overwritten; Scout F2 keeps its own model. v3's
    rig_fraksi1.lua entry is renamed so gamedata/pengintai-rig.lua (tracks and wheels driven by Unity) is used.
    Script scripts/scout_f1.lua (Tools/recoil_scout_f1.lua). No wreck (small unit). Returns defs.lua with the changes."""
    source = PROJECT / "Tools/recoil_units/pengintai_f1"
    for folder in ("objects3d", "unittextures", "unitpics"):
        for file in (source / folder).iterdir():
            shutil.copy2(file, game / folder / file.name)
    shutil.copy2(source / "pengintai-rig.lua", game / "gamedata/pengintai-rig.lua")
    shutil.copy2(PROJECT / "Tools/recoil_scout_f1.lua", game / "scripts/scout_f1.lua")
    file = game / "gamedata/rig_fraksi1.lua"
    code = file.read_text(encoding="utf-8-sig")
    assert code.count("    pengintai = {") == 1, "rig_fraksi1.lua changed in v3 (pengintai)"
    file.write_text(code.replace("    pengintai = {", "    pengintai_halftrack = {", 1), encoding="utf-8")
    anchor = 'VFS.Include("gamedata/unit/riot_tank.lua")(units, weapons, fraksi.armor, padananF2)\n'
    assert anchor in defs_code, "defs.lua changed in v3 (riot_tank include)"
    return defs_code.replace(anchor, anchor + """
-- Experimental: Scout F1, user's tracked model (2026-12-19). Runs after fraksi2.lua, so Scout F2 (a deep copy) keeps
-- its own script. Weapon 1 (Scout Autocannon) moves to the 360 degree turret, unchanged. Weapon 2, hull gun: Claude's
-- proposal, 3 damage every 0.3 s (10 DPS) at 16 m, +-20 degrees of the hull front.
do
    local def = units.pengintai
    def.script = "scout_f1.lua"
    def.name = "Scout Tank"
    -- model 4.3 x 5.9 m, 3.0 m tall (the old halftrack was 2.1 x 4.3 m); the footprint stays 1 x 2
    def.collisionvolumescales, def.collisionvolumeoffsets = "34 24 47", "0 12 0"
    def.weapons[2] = {name = "rts_pengintai_smg", onlytargetcategory = "DARAT", mainDir = "0 0 1", maxAngleDif = 40}
    local mg = {}
    for k, v in pairs(assert(weapons.rts_pengintai, "rts_pengintai missing")) do mg[k] = v end
    mg.customparams = {}
    for k, v in pairs(weapons.rts_pengintai.customparams or {}) do mg.customparams[k] = v end
    mg.name, mg.range, mg.reloadtime = "Hull Gun", 16 * 8, .3
    mg.damage = {default = 3, ringan = 3, berat = .9, bangunan = .75, anti_swarm_infanteri = 3.5}
    weapons.rts_pengintai_smg = mg
end
""", 1)


def prepare_light_tank_f1(game, defs_code):
    """Light Tank F1 with GPT's new model (user 2026-12-20, blender-assets/fraksi-1/light-tank-f1 V3: "1:1 sama di
    blender", 360 degree turret cannon plus a hull MG, F1 grey camo baked in, 2048 textures), replacing the old one.
    Same file names (tank-ringan.glb, tank-ringan.png), so v3's copies are overwritten; Light Tank F2 keeps its own
    model. v3's rig_fraksi1.lua entry is renamed so gamedata/tank_ringan-rig.lua is used. Script scripts/scout_f1.lua
    (copied by prepare_scout_f1: same turret gun + hull gun layout). Call after prepare_scout_f1."""
    source = PROJECT / "Tools/recoil_units/tank_ringan_f1"
    for folder in ("objects3d", "unittextures", "unitpics"):
        for file in (source / folder).iterdir():
            shutil.copy2(file, game / folder / file.name)
    shutil.copy2(source / "tank_ringan-rig.lua", game / "gamedata/tank_ringan-rig.lua")
    assert (game / "scripts/scout_f1.lua").exists(), "call prepare_scout_f1 first"
    file = game / "gamedata/rig_fraksi1.lua"
    code = file.read_text(encoding="utf-8-sig")
    assert code.count("    tank_ringan = {") == 1, "rig_fraksi1.lua changed in v3 (tank_ringan)"
    file.write_text(code.replace("    tank_ringan = {", "    tank_ringan_lama = {", 1), encoding="utf-8")
    anchor = 'VFS.Include("gamedata/unit/riot_tank.lua")(units, weapons, fraksi.armor, padananF2)\n'
    assert anchor in defs_code, "defs.lua changed in v3 (riot_tank include)"
    return defs_code.replace(anchor, anchor + """
-- Experimental: Light Tank F1, GPT's V3 model (2026-12-20). Runs after fraksi2.lua, so Light Tank F2 (a deep copy) keeps
-- its own script. Weapon 1 (Light Cannon) moves to the 360 degree turret, unchanged. Weapon 2, hull MG: Claude's
-- proposal, 3 damage every 0.3 s (10 DPS) at 20 m, +-17 degrees of the hull front.
do
    local def = units.tank_ringan
    def.script = "scout_f1.lua"
    -- model scaled x0.65 to 2.9 x 5.3 m, 2.2 m tall (user: it was bigger than the Light Artillery; the old light
    -- tank was 2.9 x 4.1 m); the footprint stays 2 x 2
    def.collisionvolumescales, def.collisionvolumeoffsets = "24 18 42", "0 9 0"
    def.weapons[2] = {name = "rts_tank_ringan_mg", onlytargetcategory = "DARAT", mainDir = "0 0 1", maxAngleDif = 34}
    local mg = {}
    for k, v in pairs(assert(weapons.rts_pengintai, "rts_pengintai missing")) do mg[k] = v end
    mg.customparams = {}
    for k, v in pairs(weapons.rts_pengintai.customparams or {}) do mg.customparams[k] = v end
    mg.name, mg.range, mg.reloadtime = "Hull MG", 20 * 8, .3
    mg.damage = {default = 3, ringan = 3, berat = .9, bangunan = .75, anti_swarm_infanteri = 3.5}
    weapons.rts_tank_ringan_mg = mg
end
""", 1)


def prepare_heavy_tank_f1(game, defs_code):
    """Heavy Tank F1 T1 with the user's new model (user 2026-12-18, blender-assets/fraksi-1/heavy-tank-f1: twin main gun,
    roof and bow machine guns, F1 grey camo and rust baked in), replacing the old one. Same file names (heavy-tank.glb,
    heavy-tank-bangkai.glb, heavy-tank.png), so v3's copies and the ink_f1 version are overwritten: call after
    prepare_ink_lines. Rig Tools/recoil_units/heavy_tank_f1/heavy_tank-rig.lua (tracks and wheels driven by Unity),
    script scripts/heavy_tank_f1.lua (Tools/recoil_heavy_tank_f1.lua, laid out like the Medium Tank F1). Heavy Tank F2
    keeps its own model and script. Returns defs.lua with the changes."""
    source = PROJECT / "Tools/recoil_units/heavy_tank_f1"
    for folder in ("objects3d", "unittextures", "unitpics"):
        for file in (source / folder).iterdir():
            shutil.copy2(file, game / folder / file.name)
    shutil.copy2(source / "heavy_tank-rig.lua", game / "gamedata/heavy_tank-rig.lua")
    shutil.copy2(PROJECT / "Tools/recoil_heavy_tank_f1.lua", game / "scripts/heavy_tank_f1.lua")
    anchor = 'VFS.Include("gamedata/unit/riot_tank.lua")(units, weapons, fraksi.armor, padananF2)\n'
    assert anchor in defs_code, "defs.lua changed in v3 (riot_tank include)"
    return defs_code.replace(anchor, anchor + """
-- Experimental: Heavy Tank F1, user's model (2026-12-18). Runs after fraksi2.lua, so Heavy Tank F2 (a deep copy) keeps
-- its own script and weapons. Weapon 1: heavy twin cannon, no burst (user 2026-12-18: "bukan senapan mesin burst lagi,
-- tapi canon berat, nembaknya kiri kanan"): one 105 shell every 1.75 s, left and right barrel in turn (same DPS as the
-- old 2 x 105 burst per 3.5 s). Machine guns (user 2026-12-18: "mg bawah dua larasnya, kiri kanan secara cepat, mg atas
-- lebih lambat"; "aim buat mg dibuat jelek, dmg kecil aja sering nyebar"), proposal, both 20 DPS vs infantry (half the
-- Medium Tank F1's), 30 m, wide spray: bow gun 2 every 0.1 s (barrels in turn), roof gun 6 every 0.3 s.
do
    local def = units.heavy_tank
    local cannon = {}
    for k, v in pairs(weapons.rts_meriam_berat) do cannon[k] = v end
    cannon.customparams = {}
    for k, v in pairs(weapons.rts_meriam_berat.customparams or {}) do cannon.customparams[k] = v end
    cannon.burst, cannon.burstrate, cannon.reloadtime = 1, nil, 1.75
    weapons.rts_heavy_tank_f1_cannon = cannon
    def.weapons[1] = {name = "rts_heavy_tank_f1_cannon", onlytargetcategory = "DARAT"}
    def.script = "heavy_tank_f1.lua"
    def.customparams.ganti_moncong = nil
    def.collisionvolumescales, def.collisionvolumeoffsets = "35 31 70", "0 15 4"
    def.weapons[2] = {name = "rts_heavy_tank_mg", onlytargetcategory = "DARAT"}
    def.weapons[3] = {name = "rts_heavy_tank_smg", onlytargetcategory = "DARAT", mainDir = "0 0 1", maxAngleDif = 120}
    local function machineGun(name, reload, scale)
        local mg = {}
        for k, v in pairs(assert(weapons.rts_pengintai, "rts_pengintai missing")) do mg[k] = v end
        mg.customparams = {}
        for k, v in pairs(weapons.rts_pengintai.customparams or {}) do mg.customparams[k] = v end
        mg.name, mg.range, mg.reloadtime = name, 30 * 8, reload
        mg.burst, mg.burstrate = 1, .1
        mg.predictboost, mg.accuracy, mg.sprayangle = .5, .06, .1
        mg.damage = {default = 6 * scale, ringan = 6 * scale, berat = 1.5 * scale, bangunan = 1.2 * scale,
                     anti_swarm_infanteri = 7 * scale}
        return mg
    end
    weapons.rts_heavy_tank_mg = machineGun("Roof Machine Gun", .3, 1)
    weapons.rts_heavy_tank_smg = machineGun("Bow Machine Gun", .1, 1 / 3)
end
""", 1)


def prepare_rocket_artillery_t2_f2(game, defs_code):
    """Rocket Artillery F2 "257" (user 2026-12-30, blender-assets/rocket-artillery-257: "buat ini untuk fraksi 2 tech 2 gantiin peluncur
    roket yang sekarang"). A truck with a box of 12 rockets that rises from its deck and turns to the target, built after a drawing and
    packaged 1:1 by paket_roket_f2.py. Same key and file names as the tracked battery of 2026-12-16 that it replaces, so the AI treats it
    as before. Own unit script (Tools/recoil_artileri_roket_t2_f2.lua): the F1 battery turns its whole hull, this one only the box. Built
    in the Vehicle Factory T2. Must be called after prepare_rocket_artillery_t2 (copies its unit and weapon). Returns defs.lua with the
    unit added."""
    source = PROJECT / "Tools/recoil_units/artileri_roket_t2_f2"
    for folder in ("objects3d", "unittextures", "unitpics"):
        for file in (source / folder).iterdir():
            shutil.copy2(file, game / folder / file.name)
    shutil.copy2(source / "artileri_roket_t2_f2-rig.lua", game / "gamedata/artileri_roket_t2_f2-rig.lua")
    shutil.copy2(PROJECT / "Tools/recoil_artileri_roket_t2_f2.lua", game / "scripts/artileri_roket_t2_f2.lua")
    file = game / "gamedata/ikon_unit.lua"
    code = file.read_text(encoding="utf-8-sig")
    old = '    robot_skirmisher = "robot",\n'
    assert code.count(old) == 1, "ikon_unit.lua changed in v3"
    file.write_text(code.replace(old, old + '    artileri_roket_t2_f2 = "artileri",\n', 1), encoding="utf-8")
    tail = "-- Ruang pemisah antarkendaraan"
    assert defs_code.count(tail) == 1, "defs.lua changed in v3"
    block = """-- Experimental: Rocket Artillery F2 "257" (2026-12-30). Health, cost, build time, turn rate, range, spread, minimum range and reload
-- are those of the battery it replaces. Claude's proposal: 12 rockets of 67 (that battery: 10 of 80, the same salvo), 3 m/s on
-- wheels (2.2 on tracks), and it fires in any direction without turning the truck. The hit box is the closed box on its deck.
do
    local function salin(t)
        if type(t) ~= "table" then return t end
        local hasil = {}
        for k, v in pairs(t) do hasil[k] = salin(v) end
        return hasil
    end
    local def = salin(units.artileri_roket_t2_f1)
    def.description = "Tech 2 rocket truck. 12-rocket salvo in any direction, 10-30 m spread (tighter up close). Minimum range: 30 m"
    def.objectname, def.buildpic, def.script = "artileri-roket-t2-f2.glb", "artileri-roket-t2-f2.png", "artileri_roket_t2_f2.lua"
    def.movementclass, def.speed = "artileri_roket_t2_f2", 3 * 8
    -- 4.3 x 5.6 m, 5.5 m tall
    def.collisionvolumescales, def.collisionvolumeoffsets = "34.4 44 45", "0 0 0"
    def.customparams = {duduki = "1", lontar = "1", tier = "2", fraksi = "2", dasar = "artileri_roket_t2_f1"}
    def.weapons = {{name = "rts_artileri_roket_t2_f2", onlytargetcategory = "DARAT", mainDir = "0 0 1", maxAngleDif = 360}}
    units.artileri_roket_t2_f2 = def
    local w = salin(weapons.rts_artileri_roket_t2_f1)
    w.burst = 12
    w.damage = {default = 67, berat = 56, bangunan = 78}
    w.customparams.sudut_tetap = "28.0"        -- the tilt of the raised box
    weapons.rts_artileri_roket_t2_f2 = w
    movement[#movement + 1] = {name = "artileri_roket_t2_f2", footprintx = 4, footprintz = 4, speedmodclass = 0,
        maxslope = 28, maxwaterdepth = 0}
    table.insert(units.pabrik_t2_kendaraan_f2.buildOptions, "artileri_roket_t2_f2")
    table.insert(fraksi.armor.berat, "artileri_roket_t2_f2")
    padananF2.artileri_roket_t2_f2 = "artileri_roket_t2_f1"
end

"""
    return defs_code.replace(tail, block + tail, 1)


def prepare_anti_armor_t2_f2(game, defs_code):
    """Anti-Armour Mech F2 (user 2026-12-26: "setuju lanjut masukin", blender-assets/anti-armor-140): a hunter of big units from the
    Barracks T2, next to the Assault Walker and in nobody's place. The lens on its chest holds a target for 1.5 s, then eight homing
    rockets leave one after another, and it reloads for 12 s. Packaged 1:1 by paket_anti_armor_f2.py. Must be called right before
    prepare_assault_t2_f1: each step inserts after the same anchor, so this code then runs after the factory, the Assault Walkers and
    the robot it copies exist. Returns defs.lua with the unit added."""
    source = PROJECT / "Tools/recoil_units/robot_anti_armor_t2_f2"
    for folder in ("objects3d", "unittextures", "unitpics"):
        for file in (source / folder).iterdir():
            shutil.copy2(file, game / folder / file.name)
    shutil.copy2(source / "robot_anti_armor_t2_f2-rig.lua", game / "gamedata/robot_anti_armor_t2_f2-rig.lua")
    shutil.copy2(PROJECT / "Tools/recoil_robot_anti_armor_f2.lua", game / "scripts/robot_anti_armor_f2.lua")
    file = game / "gamedata/ikon_unit.lua"
    code = file.read_text(encoding="utf-8-sig")
    old = '    robot_skirmisher = "robot",\n'
    assert code.count(old) == 1, "ikon_unit.lua changed in v3"
    file.write_text(code.replace(old, old + '    robot_anti_armor_t2_f2 = "robot",\n', 1), encoding="utf-8")
    anchor = 'table.insert(units.pabrik_robot.buildOptions, "robot_skirmisher")\n'
    assert anchor in defs_code, "defs.lua changed in v3"
    return defs_code.replace(anchor, anchor + """
-- Experimental: Anti-Armour Mech F2 (2026-12-26). Cost, health, range, speed and reload: approved by the user, with 130 damage to
-- heavy units "to be tested in duels". At 130 it lost to the heavy tanks it is meant to hunt (5% of 60 duels one against one, at 150
-- 90%), so 150. What a rocket does to everything else is Claude's proposal: long pauses and little harm to infantry and fast cars, so
-- it needs others around it.
do
    local elmo, fps = 8, 30
    local function salin(t)
        if type(t) ~= "table" then return t end
        local hasil = {}
        for k, v in pairs(t) do hasil[k] = salin(v) end
        return hasil
    end
    local def = salin(units.robot_penyerbu)
    def.name, def.description = "Anti-Armour Mech", "Tech 2 tank hunter. Locks on, then fires eight homing rockets"
    def.objectname, def.buildpic, def.script = "robot-anti-armor-t2-f2.glb", "robot-anti-armor-t2-f2.png", "robot_anti_armor_f2.lua"
    def.corpse, def.featuredefs = nil, nil
    def.health, def.metalcost, def.energycost, def.buildtime = 1800, 600, 2400, 40 * fps
    def.speed, def.maxacc, def.turnrate = 2.8 * elmo, 1.5 * elmo / (fps * fps), 60 * 65536 / (360 * fps)
    def.sightdistance = 46 * elmo
    def.movementclass = "robot_anti_armor_t2_f2"
    movement[#movement + 1] = {name = "robot_anti_armor_t2_f2", footprintx = 3, footprintz = 3, speedmodclass = 1,
        maxslope = 28, maxwaterdepth = 0}
    -- the body with its pods, without the handles behind them: 4.5 x 2.75 m, 5 m tall
    def.collisionvolumetype, def.collisionvolumescales, def.collisionvolumeoffsets = "Box", "36 40 22", "0 0 0"
    def.customparams = {duduki = "1", turret_speed = "60", fraksi = "2", tier = "2"}
    def.weapons = {{name = "rts_robot_anti_armor_t2_f2", onlytargetcategory = "DARAT", mainDir = "0 0 1", maxAngleDif = 360}}
    units.robot_anti_armor_t2_f2 = def
    -- The tubes are fixed to their pods: a rocket leaves in the direction of its tube, speeds up, climbs and comes down on its target.
    -- roket_pasif: it bursts when its target dies, and none leaves before the torso faces the target (Tools/recoil_roket_pasif.lua).
    local roket = salin(weapons.rts_robot_roket_f2)
    roket.name, roket.range, roket.reloadtime = "Anti-Armour Rockets", 60 * elmo, 12
    roket.burst, roket.burstrate = 8, 5 / fps
    roket.damage = {default = 55, kendaraan = 90, berat = 150, bangunan = 90}
    roket.startvelocity, roket.weaponVelocity, roket.weaponacceleration, roket.flighttime = 16 * elmo, 34 * elmo, 30 * elmo, 4
    roket.fixedLauncher, roket.leadLimit, roket.turnrate, roket.trajectoryHeight = true, 0, 45000, .27
    -- An enemy that touches the robot is nearer than the mouth of its tubes: the rocket bursts there, and two salvos killed the robot.
    roket.noSelfDamage = true
    roket.customparams.roket_pasif, roket.customparams.fx_unity = "1", "roket_mech"
    weapons.rts_robot_anti_armor_t2_f2 = roket
    table.insert(units.pabrik_t2_robot_f2.buildOptions, "robot_anti_armor_t2_f2")
    table.insert(fraksi.armor.berat, "robot_anti_armor_t2_f2")
end
""", 1)


def prepare_assault_t2_f1(game, defs_code):
    """Tech 2 Assault Robot F1, only in experimental (user 2026-12-10, Gemini model from the user's reference). Built
    in the Tech 2 Robot Factory F1. Four front cannons on one laras, fired in turn. Faction II counterpart:
    robot_assault_t2_f2. Leaves a wreck. Must be called before prepare_assault_t2_f2: each step inserts right after the
    same anchor, so this code runs after the F2 unit exists (it copies it). Returns defs.lua with the unit added."""
    source = PROJECT / "Tools/recoil_units/robot_assault_t2_f1"
    for folder in ("objects3d", "unittextures", "unitpics"):
        for file in (source / folder).iterdir():
            shutil.copy2(file, game / folder / file.name)
    (game / "gamedata/robot_assault_t2_f1-rig.lua").write_text(ASSAULT_T2_F1_RIG, encoding="utf-8")
    file = game / "gamedata/ikon_unit.lua"
    code = file.read_text(encoding="utf-8-sig")
    old = '    robot_skirmisher = "robot",\n'
    assert code.count(old) == 1, "ikon_unit.lua changed in v3"
    file.write_text(code.replace(old, old + '    robot_assault_t2_f1 = "robot",\n', 1), encoding="utf-8")
    anchor = 'table.insert(units.pabrik_robot.buildOptions, "robot_skirmisher")\n'
    assert anchor in defs_code, "defs.lua changed in v3"
    return defs_code.replace(anchor, anchor + """
-- Experimental: Tech 2 Assault Robot F1 "Siege Walker". Stats and name approved by the user ("setuju", 2026-12-10): same body and cost as the F2
-- Assault Walker; four cannons fired in turn, 4 x 60 every 2.6 s (about 92 DPS, the F2 walker's total), 38 m.
do
    local function salin(t)
        if type(t) ~= "table" then return t end
        local hasil = {}
        for k, v in pairs(t) do hasil[k] = salin(v) end
        return hasil
    end
    local elmo = 8
    local def = salin(units.robot_assault_t2_f2)
    def.name, def.description = "Siege Walker", "Tech 2 frontline walker. Four heavy cannons"
    def.objectname, def.buildpic = "robot-assault-t2-f1.glb", "robot-assault-t2-f1.png"
    def.speed = 2.3 * elmo
    def.movementclass = "robot_assault_t2_f1"
    def.customparams = {duduki = "1", turret_speed = "60", tier = "2"}
    def.weapons = {{name = "rts_robot_assault_t2_f1", onlytargetcategory = "DARAT", mainDir = "0 0 1", maxAngleDif = 360}}
    units.robot_assault_t2_f1 = def
    local weapon = salin(weapons.rts_meriam_medium)
    weapon.name, weapon.range, weapon.reloadtime = "Quad Assault Cannons", 38 * elmo, 2.6
    weapon.burst, weapon.burstrate = 4, .2
    weapon.damage = {default = 60}
    weapons.rts_robot_assault_t2_f1 = weapon
    movement[#movement + 1] = {name = "robot_assault_t2_f1", footprintx = 3, footprintz = 3, speedmodclass = 1,
        maxslope = 28, maxwaterdepth = 0}
    table.insert(units.pabrik_t2_robot.buildOptions, "robot_assault_t2_f1")
    table.insert(fraksi.armor.berat, "robot_assault_t2_f1")
    units.robot_assault_t2_f2.customparams.dasar = "robot_assault_t2_f1"
    padananF2.robot_assault_t2_f2 = "robot_assault_t2_f1"
end
""", 1)


def prepare_assault_t2_f2(game, defs_code):
    """Tech 2 Assault Robot F2, only in experimental (user 2026-12-10, Gemini model from the user's reference). Built
    in the Tech 2 Robot Factory F2. Twin front autocannon (alternating) owns the torso, two shoulder rocket pods fire
    8-rocket salvos. No Faction I version yet. Leaves a wreck. Must be called before prepare_assault_robot and
    prepare_t2_factory: each step inserts right after the same anchor, so this code then runs after theirs. Returns defs.lua with the unit added."""
    source = PROJECT / "Tools/recoil_units/robot_assault_t2_f2"
    for folder in ("objects3d", "unittextures", "unitpics"):
        for file in (source / folder).iterdir():
            shutil.copy2(file, game / folder / file.name)
    (game / "gamedata/robot_assault_t2_f2-rig.lua").write_text(ASSAULT_T2_F2_RIG, encoding="utf-8")
    file = game / "gamedata/ikon_unit.lua"
    code = file.read_text(encoding="utf-8-sig")
    old = '    robot_skirmisher = "robot",\n'
    assert code.count(old) == 1, "ikon_unit.lua changed in v3"
    file.write_text(code.replace(old, old + '    robot_assault_t2_f2 = "robot",\n', 1), encoding="utf-8")
    anchor = 'table.insert(units.pabrik_robot.buildOptions, "robot_skirmisher")\n'
    assert anchor in defs_code, "defs.lua changed in v3"
    return defs_code.replace(anchor, anchor + """
-- Experimental: Tech 2 Assault Robot F2. Stats approved by the user ("setuju", 2026-12-10): about 1.8x the Heavy Assault Robot's
-- cost for about 2x its health and DPS (BAR Sumo/Welder pattern). Twin autocannon 60 DPS (34 m), rocket pods 33 DPS
-- (40 against heavy, 40 m). Walks at the Blender demo speed (2.4 m/s).
do
    local function salin(t)
        if type(t) ~= "table" then return t end
        local hasil = {}
        for k, v in pairs(t) do hasil[k] = salin(v) end
        return hasil
    end
    local elmo, fps = 8, 30
    local def = salin(units.robot_penyerbu)
    def.script = "robot_penyerbu_f2.lua"
    def.name, def.description = "Assault Walker", "Tech 2 frontline walker. Twin autocannon and rocket pods"
    def.objectname, def.buildpic = "robot-assault-t2-f2.glb", "robot-assault-t2-f2.png"
    def.health, def.metalcost, def.energycost, def.buildtime = 3600, 700, 2800, 45 * fps
    def.speed, def.maxacc, def.turnrate = 2.4 * elmo, 1.5 * elmo / (fps * fps), 55 * 65536 / (360 * fps)
    def.sightdistance = 46 * elmo
    def.movementclass = "robot_assault_t2_f2"
    def.collisionvolumescales, def.collisionvolumeoffsets = "36 40 30", "0 20 0"
    def.customparams = {duduki = "1", turret_speed = "60", fraksi = "2", tier = "2"}
    def.weapons = {
        {name = "rts_robot_assault_t2_f2_meriam", onlytargetcategory = "DARAT", mainDir = "0 0 1", maxAngleDif = 360},
        {name = "rts_robot_assault_t2_f2_roket", onlytargetcategory = "DARAT", mainDir = "0 0 1", maxAngleDif = 360},
    }
    units.robot_assault_t2_f2 = def
    local gun = salin(weapons.rts_pengintai)
    gun.name, gun.range, gun.reloadtime = "Twin Autocannon", 34 * elmo, .5
    gun.burst, gun.burstrate = 1, .1
    gun.damage = {default = 30, berat = 30, bangunan = 30}
    weapons.rts_robot_assault_t2_f2_meriam = gun
    local roket = salin(weapons.rts_robot_roket_f2)
    roket.name, roket.range, roket.reloadtime = "Shoulder Rocket Pods", 40 * elmo, 6
    roket.burst, roket.burstrate = 8, .12
    roket.damage = {default = 25, berat = 30, bangunan = 30}
    -- Passive homing rocket (user 2026-12-11: "roketnya pelan dan mengincar"). Proposal: 22 m/s instead of 45-56,
    -- steady speed, 4 s of fuel; Tools/recoil_roket_pasif.lua bursts it when its target dies.
    roket.customparams.roket_pasif = "1"
    roket.weaponVelocity, roket.startvelocity, roket.weaponacceleration, roket.flighttime = 22 * elmo, 22 * elmo, 0, 4
    weapons.rts_robot_assault_t2_f2_roket = roket
    movement[#movement + 1] = {name = "robot_assault_t2_f2", footprintx = 3, footprintz = 3, speedmodclass = 1,
        maxslope = 28, maxwaterdepth = 0}
    table.insert(units.pabrik_t2_robot_f2.buildOptions, "robot_assault_t2_f2")
    table.insert(fraksi.armor.berat, "robot_assault_t2_f2")
end
""", 1)


def prepare_t2_factory(game, defs_code):
    """Tech 2 Robot and Vehicle Factories F1, only in experimental (user 2026-12-10: tiers like BAR, "setuju" to the stats). Open-air
    build pad with three nano emitters, no doors (blender-assets/fraksi-1/pabrik-t2-robot-f1, Gemini). Built by the
    Faction I Engineer Bot; about 5x the Tech 1 Robot Factory like BAR. No build options yet: Tech 2 units come later.
    Leaves a wreck (pabrik-t2-robot-bangkai.glb). Returns defs.lua with the factory added."""
    for unit in ("pabrik_t2_robot", "pabrik_t2_kendaraan"):      # F2's: prepare_barracks_t2_f2, prepare_vehicle_factory_t2_f2
        source = PROJECT / "Tools/recoil_units" / unit
        for folder in ("objects3d", "unittextures", "unitpics"):
            for file in (source / folder).iterdir():
                shutil.copy2(file, game / folder / file.name)
    shutil.copy2(PROJECT / "Tools/recoil_pabrik_t2.lua", game / "scripts/pabrik_t2.lua")
    anchor = 'table.insert(units.pabrik_robot.buildOptions, "robot_skirmisher")\n'
    assert anchor in defs_code, "defs.lua changed in v3"
    return defs_code.replace(anchor, anchor + """
-- Experimental: Tech 2 Robot Factory F1 (user 2026-12-10, stats "setuju"): 1300 iron, 5500 energy, 90 s with one
-- Engineer Bot (workerTime 30), 6000 HP. 10 x 10 squares (20 m); the open pad lane (10 m wide) runs from the rear mast
-- to the front ramp, the towers and the rear mast are solid.
do
    local function salin(t)
        if type(t) ~= "table" then return t end
        local hasil = {}
        for k, v in pairs(t) do hasil[k] = salin(v) end
        return hasil
    end
    local def = salin(units.pabrik_robot)
    def.name, def.description = "Advanced Robot Factory", "Tech 2. Builds advanced robots on an open pad"
    def.objectname, def.buildPic, def.script = "pabrik-t2-robot.glb", "pabrik-t2-robot.png", "pabrik_t2.lua"
    def.health, def.metalCost, def.energyCost, def.buildTime = 6000, 1300, 5500, 90 * 30
    def.footprintx, def.footprintz = 10, 10
    def.yardMap = "h" .. ("o"):rep(20 * 5) .. ("ooooo" .. ("c"):rep(10) .. "ooooo"):rep(15)
    def.buildOptions = {}
    def.customParams = {tier = "2"}
    units.pabrik_t2_robot = def
    table.insert(units.robot_insinyur.buildOptions, "pabrik_t2_robot")
    table.insert(fraksi.armor.bangunan, "pabrik_t2_robot")

    -- Tech 2 Vehicle Factory F1 (blender-assets/fraksi-1/pabrik-t2-kendaraan-f1). Stats approved by the user
    -- 2026-12-10 ("setuju"): about 5x the Tech 1 Vehicle Factory like the robot one (1750 iron, 7000 energy, 120 s, 7000 HP).
    -- 11 x 13 squares (22 x 26 m); the pad lane (12 m wide) runs from the rear machinery block to the front ramp.
    local car = salin(units.pabrik_kendaraan)
    car.name, car.description = "Advanced Vehicle Factory", "Tech 2. Builds advanced vehicles on an open pad"
    car.objectname, car.buildPic, car.script = "pabrik-t2-kendaraan.glb", "pabrik-t2-kendaraan.png", "pabrik_t2.lua"
    car.health, car.metalCost, car.energyCost, car.buildTime = 7000, 1750, 7000, 120 * 30
    car.footprintx, car.footprintz = 11, 13
    car.yardMap = "h" .. ("o"):rep(22 * 4) .. ("ooooo" .. ("c"):rep(12) .. "ooooo"):rep(22)
    car.buildOptions = {}
    car.customParams = {tier = "2"}
    units.pabrik_t2_kendaraan = car
    table.insert(units.robot_insinyur.buildOptions, "pabrik_t2_kendaraan")
    table.insert(fraksi.armor.bangunan, "pabrik_t2_kendaraan")

    -- Faction II counterparts (same stats and footprint, own models from blender-assets/fraksi-2), built by the
    -- Engineer Tank F2. Both added 2026-12-10.
    local function versiF2(key, model)
        local f2 = salin(units[key])
        f2.objectname, f2.buildPic = model .. ".glb", model .. ".png"
        f2.customParams.dasar, f2.customParams.fraksi = key, "2"
        units[key .. "_f2"] = f2
        padananF2[key .. "_f2"] = key
        table.insert(units.tank_insinyur_f2.buildOptions, key .. "_f2")
        table.insert(fraksi.armor.bangunan, key .. "_f2")
    end
    versiF2("pabrik_t2_robot", "pabrik-t2-robot-f2")
    versiF2("pabrik_t2_kendaraan", "pabrik-t2-kendaraan-f2")
end
""", 1)


def prepare_barracks_t2_f2(game, defs_code):
    """Tech 2 Barracks F2 (user 2026-12-26: "lanjutin buat barracks t2 fraksi 2", blender-assets/barracks-t2-f2) in place of the
    open-pad Advanced Robot Factory F2 of prepare_t2_factory. The user's idea: a lift sunk into the ground, the hatch opens when a
    robot is done. Same key and file names, so the AI and everything else that asks for the factory find it. Cost, health, build
    time, footprint, yard and the time each robot takes stay. New: robots are made 8 m under the hatch, which opens only when they
    are done (recoil_lift_f2.lua holds the last step back until the lift is up), and shells hit the slab (mins/maxs in the
    .glb.lua). Returns defs.lua with the changes."""
    source = PROJECT / "Tools/recoil_units/pabrik_t2_robot_f2"
    for folder in ("objects3d", "unittextures", "unitpics"):
        for file in (source / folder).iterdir():
            shutil.copy2(file, game / folder / file.name)
    shutil.copy2(PROJECT / "Tools/recoil_pabrik_lift_f2.lua", game / "scripts/pabrik_lift_f2.lua")
    shutil.copy2(PROJECT / "Tools/recoil_lift_f2.lua", game / "LuaRules/Gadgets/experimental_lift.lua")
    anchor = 'VFS.Include("gamedata/unit/riot_tank.lua")(units, weapons, fraksi.armor, padananF2)\n'
    assert anchor in defs_code, "defs.lua changed in v3 (riot_tank include)"
    return defs_code.replace(anchor, anchor + """
-- Experimental: Barracks T2 F2 in place of the Advanced Robot Factory F2 (2026-12-26), a lift under a hatch instead of an open pad.
-- The way up takes 4 s after a robot is done; the work goes 10 % faster, so a robot takes as long as before.
-- Yard map: the lane is for going out only (e). Engineers that help used to drive into it and stand on the lift: with twenty of them
-- the hatch waited for them to leave, and they for the unit under it (sim.py lift).
do
    local def = units.pabrik_t2_robot_f2
    def.name, def.description = "Barracks T2", "Tech 2. Builds advanced robots underground and lifts them up"
    def.script, def.workerTime, def.customParams.lift = "pabrik_lift_f2.lua", 33, "1"
    def.yardMap = def.yardMap:gsub("c", "e")
end
""", 1)


def prepare_vehicle_factory_t2_f2(game, defs_code):
    """Tech 2 Vehicle Factory F2 (user 2026-12-26: "lanjut pabrik kendaraan masukin ke game yang fraksi 2 tech 2 udah dibuat gpt",
    blender-assets/pabrik-t2-kendaraan-f2-baru) in place of the open-pad Advanced Vehicle Factory F2 of prepare_t2_factory: the big
    sister of the Barracks T2, with the same lift, hatch and unit script (prepare_barracks_t2_f2). Same key and file names. Cost,
    health, build time and footprint stay, and so does the time the vehicles take (Main Battle Tank: 54 s, was 55).
    Returns defs.lua with the changes."""
    source = PROJECT / "Tools/recoil_units/pabrik_t2_kendaraan_f2"
    for folder in ("objects3d", "unittextures", "unitpics"):
        for file in (source / folder).iterdir():
            shutil.copy2(file, game / folder / file.name)
    shutil.copy2(PROJECT / "Tools/recoil_pabrik_lift_f2.lua", game / "scripts/pabrik_lift_f2.lua")
    shutil.copy2(PROJECT / "Tools/recoil_lift_f2.lua", game / "LuaRules/Gadgets/experimental_lift.lua")
    anchor = 'VFS.Include("gamedata/unit/riot_tank.lua")(units, weapons, fraksi.armor, padananF2)\n'
    assert anchor in defs_code, "defs.lua changed in v3 (riot_tank include)"
    return defs_code.replace(anchor, anchor + """
-- Experimental: Vehicle Factory T2 F2 in place of the Advanced Vehicle Factory F2 (2026-12-26), a lift under a hatch as in the
-- Barracks T2. Yard map, 1 m cells, back row first: control room and tower, then the lane over hole and way out, for going out only.
-- It is 10 m wide instead of 12: the slab beside it is 0.8 m high.
do
    local def = units.pabrik_t2_kendaraan_f2
    assert(def.footprintx == 11 and def.footprintz == 13, "pabrik_t2_kendaraan_f2 changed")
    def.name, def.description = "Vehicle Factory T2", "Tech 2. Builds advanced vehicles underground and lifts them up"
    def.script, def.workerTime, def.customParams.lift = "pabrik_lift_f2.lua", 33, "1"
    def.yardMap = "h" .. ("o"):rep(22 * 5) .. ("oooooo" .. ("e"):rep(10) .. "oooooo"):rep(21)
end
""", 1)


def assault_robot_ai_patches():
    """AI production of the Heavy Assault Robot (BARb "assault"): steady weight that grows with the economy, a little
    more per visible heavy enemy, at most 6. Each faction builds its own version. The `hanyaF1` flag stays available
    for future Faction I-only units: F.versi falls back to the Faction I unit when a faction has no version of its own."""
    return [
        ("""    {nama = "robot_infanteri", dasar = 2, lawanBerat = 0, lawanRingan = .3},
""", """    {nama = "robot_penyerbu", dasar = .8, ekonomi = {.4, 1, 1.3}, lawanBerat = .2, lawanRingan = .05, maks = 6},
    {nama = "robot_infanteri", dasar = 2, lawanBerat = 0, lawanRingan = .3},
"""),
        ("""        local def = fraksi.versi(tim, b.nama)
        if def then
""", """        local def = fraksi.versi(tim, b.nama)
        if def and not (b.hanyaF1 and fraksi.tim(tim) == 2) then
"""),
    ]


def artillery_robot_ai_patches():
    """AI production of the Artillery Robot, BARb "artillery" role: small routine weight, more per visible enemy
    defence tower, hard limit 10, and at most 20 % of the army's iron (BARb max_percent .20). Faction I
    only: Faction II's was removed (user 2026-12-26), and bisaDibuat drops what a factory cannot build."""
    return [
        ("""    {nama = "robot_infanteri", dasar = 2, lawanBerat = 0, lawanRingan = .3},
""", """    {nama = "robot_artileri", dasar = .5, lawanBerat = 0, lawanRingan = 0, lawanMenara = .5, maks = 10,
        porsi = .20},
    {nama = "robot_infanteri", dasar = 2, lawanBerat = 0, lawanRingan = .3},
"""),
        ("""    local function produksiBerbobot(""", """    -- Share cap: the unit's iron (counting the next one) may not pass `porsi` of the army, once two are out.
    local function lewatPorsi(b, hidup, anggaran)
        if not b.porsi then return false end
        local biaya = UnitDefs[b.def].metalCost
        return (hidup + 1) * biaya > math.max(2 * biaya, (anggaran.pasukan + biaya) * b.porsi)
    end

    local function produksiBerbobot("""),
        ("""            if not maks or hidup < maks then
""", """            if (not maks or hidup < maks) and not lewatPorsi(b, hidup, anggaran) then
"""),
    ]


def marksman_ai_patches():
    """AI production of the Marksman, following BARb's role system (user 2026-12-09: "kerjain"):
    - F1 Marksman = BARb "skirmish": small routine weight, hard limit 8 (like the Rocketeer/Aggravator limit 10).
    - F2 Marksman (sniper) = BARb "anti_heavy_ass" (Sharpshooter): tiny routine weight, hard limit 8, plus a
      response to visible enemy heavy armour: order while sniper iron < 1.5 x visible heavy iron, capped at 40 %
      of the army's iron (response.json max_percent .40).
    F.versi resolves robot_skirmisher to each faction's own version; entries in `f2` override it for Faction II."""
    return [
        # Robot weights
        ("""local bobotRobot = {
    {nama = "robot_anti_swarm", dasar = .7, lawanBerat = 0, lawanRingan = 0, antiGerombolan = true},
""", """local bobotRobot = {
    {nama = "robot_anti_swarm", dasar = .7, lawanBerat = 0, lawanRingan = 0, antiGerombolan = true},
    {nama = "robot_skirmisher", dasar = .4, lawanBerat = .1, lawanRingan = .1, maks = 8,
        f2 = {dasar = .2, lawanBerat = 0, lawanRingan = 0, sniper = true}},
"""),
        # Faction II overrides
        ("""            salinan.def = def
""", """            salinan.def = def
            if b.f2 and UnitDefs[def].customParams.fraksi == "2" then
                for k, v in pairs(b.f2) do salinan[k] = v end
            end
"""),
        # Iron value of visible heavy enemies
        ("besiInfanteri = 0, besiRaider = 0}", "besiInfanteri = 0, besiRaider = 0, besiBerat = 0}"),
        ("""                        hasil[kelas] = hasil[kelas] + 1
""", """                        hasil[kelas] = hasil[kelas] + 1
                        if kelas == "berat" then hasil.besiBerat = hasil.besiBerat + def.metalCost end
"""),
        # Sniper response
        ("""    local function produksiBerbobot(""", """    local function bobotSniper(b, terlihat, anggaran, hidup)
        if not b.sniper then return 0 end
        local biaya = UnitDefs[b.def].metalCost
        local besiSniper = (hidup + 1) * biaya
        local ancaman = 1.5 * terlihat.besiBerat
        local pagu = math.max(2 * biaya, (anggaran.pasukan + biaya) * .40)
        if ancaman <= 0 or besiSniper > math.min(ancaman, pagu) then return 0 end
        return math.min(10, 4 + 4 * ancaman / besiSniper)
    end

    local function produksiBerbobot("""),
        ("""                local counter = bobotCounter(b, terlihat, anggaran)
""", """                local counter = bobotCounter(b, terlihat, anggaran) + bobotSniper(b, terlihat, anggaran, hidup)
"""),
    ]


def passive_rocket_ai_patch():
    """The AI places and orders units by UnitDefs[...].maxWeaponRange (firing arcs, attack checks, threat range).
    Passive rockets (customParams.roket_pasif, Tools/recoil_roket_pasif.lua) outrange some main weapons; the AI must
    plan with the main weapon's range, or it parks the unit where only the rockets reach. The AI gadget gets its own
    UnitDefs table with that one field replaced; every other field reads through to the real def."""
    return ("""local sp = Spring
local opsi = sp.GetModOptions()
""", """local sp = Spring
local opsi = sp.GetModOptions()
-- experimental: passive rockets do not count towards the range the AI plans with.
do
    local asli, salinan = UnitDefs, {}
    for id, def in pairs(asli) do
        local utama, pasif = 0, false
        for _, w in ipairs(def.weapons) do
            local wd = WeaponDefs[w.weaponDef]
            if wd.customParams.roket_pasif then pasif = true else utama = math.max(utama, wd.range) end
        end
        salinan[id] = pasif and utama > 0 and setmetatable({maxWeaponRange = utama}, {__index = def}) or def
    end
    UnitDefs = salinan
end
""")


def ai_spacing_patches(game):
    """AI squads fought over paths (user 2026-12-11: "unit suka berebut jalur"). v3 hands out formation slots in list
    order with fixed 30-75 elmo spacing, so a unit on the left could get the rightmost slot and cut through its
    squad, and large Tech 2 units (up to 9.5 m long) had slots narrower than themselves. Here slots follow each
    unit's current position (front units take the front row, left units the left slots) and spacing follows the
    largest unit in the squad. Firing arcs keep units at least their collision diameter apart."""
    front = game / "LuaRules/ai/garis_depan.lua"
    code = front.read_text(encoding="utf-8-sig")
    patches = [
        ("""local FormasiTembak = VFS.Include("LuaRules/ai/formasi_tembak.lua")
""", """local FormasiTembak = VFS.Include("LuaRules/ai/formasi_tembak.lua")

-- experimental: one global table, because o.Perintah is at Lua 5.1's limit of 60 upvalues.
ExperimentalFormasi = {}
-- Slot spacing follows the largest unit (its collision diameter plus a gap).
function ExperimentalFormasi.jarak(anggota, minimum)
    local r = 0
    for _, u in ipairs(anggota) do r = math.max(r, Spring.GetUnitRadius(u) or 0) end
    return math.max(minimum, 2 * r + 16)
end

-- experimental: slot number per unit from its current position. Rows are filled front first and each row left to
-- right, so no unit crosses its squad on the way to its slot. (dx, dz) points forward; slots step sideways along
-- (-dz, dx) and rows step back along -(dx, dz).
function ExperimentalFormasi.urut(anggota, dx, dz, kolom)
    local p = math.max(1e-6, math.sqrt(dx * dx + dz * dz))
    local l = {}
    for _, u in ipairs(anggota) do
        local x, _, z = Spring.GetUnitPosition(u)
        if x then l[#l + 1] = {u = u, maju = (x * dx + z * dz) / p, sisi = (x * -dz + z * dx) / p} end
    end
    table.sort(l, function(a, b)
        if a.maju ~= b.maju then return a.maju > b.maju end
        return a.u < b.u
    end)
    local hasil = {}
    for awal = 1, #l, kolom do
        local baris = {}
        for i = awal, math.min(#l, awal + kolom - 1) do baris[#baris + 1] = l[i] end
        table.sort(baris, function(a, b)
            if a.sisi ~= b.sisi then return a.sisi < b.sisi end
            return a.u < b.u
        end)
        for i, e in ipairs(baris) do hasil[e.u] = awal + i - 1 end
    end
    return hasil
end
"""),
        # Wave attack (ikutRencana).
        ("""        for n, u in ipairs(milik) do
            local lama = tujuanUnit[u]
            local geser = ((n - 1) % 7 - 3) * 60
            local baris = math.floor((n - 1) / 7) * 64
""", """        local selaRencana = ExperimentalFormasi.jarak(milik, 60)
        local nomorRencana = ExperimentalFormasi.urut(milik, dx, dz, 7)
        for n0, u in ipairs(milik) do
            local n = nomorRencana[u] or n0
            local lama = tujuanUnit[u]
            local geser = ((n - 1) % 7 - 3) * selaRencana
            local baris = math.floor((n - 1) / 7) * math.max(64, selaRencana)
"""),
        # Waypoints kept the squad at 40% spacing, about 3 m apart: everyone squeezed onto one spot.
        ("""                perintahPosisi(u, jalurTerhalang and CMD.MOVE or CMD.FIGHT, x + gx * .4, z + gz * .4, k)""",
         """                perintahPosisi(u, jalurTerhalang and CMD.MOVE or CMD.FIGHT, x + gx * .7, z + gz * .7, k)"""),
        # Units waiting at the rally point.
        ("""        local sisa = 0
        for i, u in ipairs(cadangan) do
            if not ikut[u] then
                sisa = sisa + 1
                local geser = ((i - 1) % 7 - 3) * 60
                local mundur = math.floor((i - 1) / 7) * 64
""", """        local sisa = 0
        local selaSiap = ExperimentalFormasi.jarak(cadangan, 60)
        local nomorSiap = ExperimentalFormasi.urut(cadangan, arahX, arahZ, 7)
        for i0, u in ipairs(cadangan) do
            if not ikut[u] then
                local i = nomorSiap[u] or i0
                sisa = sisa + 1
                local geser = ((i - 1) % 7 - 3) * selaSiap
                local mundur = math.floor((i - 1) / 7) * math.max(64, selaSiap)
"""),
        # Squads (points, front line, buildings).
        ("""                for n, u in ipairs(anggota) do
                    if slot and slot[u] then
                        tembakDariSlot(u, slot[u], sasaranUnit, sx, sz)
                    else
""", """                local selaRegu = ExperimentalFormasi.jarak(anggota, 60)
                local nomorRegu = ExperimentalFormasi.urut(anggota, ni or 0, nj or 0, 5)
                for n0, u in ipairs(anggota) do
                    local n = nomorRegu[u] or n0
                    if slot and slot[u] then
                        tembakDariSlot(u, slot[u], sasaranUnit, sx, sz)
                    else
"""),
        ("""                        local geser = ((n - 1) % 5 - 2) * ((diTitik or gerakAntara) and 30 or 75)
                        local baris = tugasRegu and math.floor((n - 1) / 5) * 64 or 0
""", """                        -- At a capture point the squad stays inside the 88 elmo radius, so only half spacing there.
                        local geser = ((n - 1) % 5 - 2) * (diTitik and math.max(30, selaRegu * .5)
                            or gerakAntara and math.max(45, selaRegu * .7) or math.max(75, selaRegu))
                        local baris = tugasRegu and math.floor((n - 1) / 5) * math.max(64, selaRegu) or 0
"""),
    ]
    # Speed only, same results (profile 2026-12-21: o.Amati ~0.75 s per 900 frames in a 4v4, the largest AI step):
    # the grid loops built 5 tables per cell for the four directions and called idx/pusat per cell. One direction
    # table, the same expressions inline, the same order.
    patches += [
        ("""        depan = {}
        for j = 0, nz - 1 do""", """        depan = {}
        local arahDepan = {{1, 0}, {-1, 0}, {0, 1}, {0, -1}}
        for j = 0, nz - 1 do"""),
        ("for _, d in ipairs({{1, 0}, {-1, 0}, {0, 1}, {0, -1}}) do", "for _, d in ipairs(arahDepan) do"),
        ("""                local k = idx(i, j)
                wilayah[k] = (pengaruhKita[k] or 0) - (pengaruhMusuh[k] or 0)
                local x, z = pusat(i, j)""", """                local k = j * nx + i
                wilayah[k] = (pengaruhKita[k] or 0) - (pengaruhMusuh[k] or 0)
                local x, z = (i + .5) * S, (j + .5) * S"""),
        ("""                local k = idx(i, j)
                if lewat[k] and wilayah[k] > 0 then""", """                local k = j * nx + i
                if lewat[k] and wilayah[k] > 0 then"""),
        ("local kk = idx(ii, jj)", "local kk = jj * nx + ii"),
    ]
    if AI_PUSH:
        patches += ai_push_patches()
    for old, new in patches:
        assert code.count(old) == 1, f"garis_depan.lua changed in v3: {old[:60]!r}"
        code = code.replace(old, new, 1)
    front.write_text(code, encoding="utf-8")
    brain = game / "LuaRules/ai/otak_brutal.lua"
    code = brain.read_text(encoding="utf-8-sig") if AI_PUSH else None
    # C: retreat for repair at 25% HP instead of 45%, and never while the unit is in a base assault.
    old = """            local batasHP = tingkat.mundurHP or (c.aturan.mode == "hancur" and .45 or .3)
            if not mundur[u] and r < batasHP and adaInsinyur and tingkat.mundur then
"""
    new = """            local batasHP = tingkat.mundurHP or (c.aturan.mode == "hancur" and .25 or .3)
            local serbuan = ExperimentalFormasi and ExperimentalFormasi.rencana[tim]
            local diSerbuan = serbuan and serbuan.fase == "serbu" and serbuan.anggota and serbuan.anggota[u]
            if not mundur[u] and not diSerbuan and r < batasHP and adaInsinyur and tingkat.mundur then
"""
    if AI_PUSH:
        assert code.count(old) == 1, "otak_brutal.lua changed in v3"
        code = code.replace(old, new, 1)
        # E1: in that 2v2 one side led 1.5x for 20 minutes and never entered mode tekan (1.6x), so none of the
        # pressing behaviour ran. Press at 1.3x.
        old = "elseif kekuatanKita > 1.6 * kekuatanMusuh and kekuatanKita > 1500 then mode = \"tekan\""
        assert code.count(old) == 1, "otak_brutal.lua mode changed in v3"
        code = code.replace(old, old.replace("1.6 *", "1.3 *"), 1)
        brain.write_text(code, encoding="utf-8")
    arc = game / "LuaRules/ai/formasi_tembak.lua"
    code = arc.read_text(encoding="utf-8-sig")
    old = "            local lebar = math.max(def.xsize, def.zsize) * 8\n"
    assert code.count(old) == 1, "formasi_tembak.lua changed in v3"
    arc.write_text(code.replace(old, "            local lebar = math.max(def.xsize * 8, def.zsize * 8, (def.radius or 0) * 2)\n", 1),
                   encoding="utf-8")


AI_PUSH = True  # tests switch this off to compare with the old behaviour


def ai_push_patches():
    """AI never pressed home a lead (user 2026-12-12: "meskipun jumlah unggul selalu maju mundur seperti ragu ragu").
    A: when far ahead (mode tekan) squads leave the rally point at 2.5x the usual strength, one big wave instead of
    a trickle of 3-5 units. B: fear (stop before a hot target, hold at weapon range) compares the enemy with all our
    combat units within 3 cells, not just the one small squad. C (otak_brutal.lua, in ai_spacing_patches): retreat
    at 25% HP and not during a base assault."""
    return [
        ("""ExperimentalFormasi = {}
""", """ExperimentalFormasi = {rencana = {}}
-- E2: a wave is beaten only if the enemy around its centre outguns what is left of it.
function ExperimentalFormasi.kalah(anggota, kuat, panas, panasDi, S)
    local x, z, n = 0, 0, 0
    for u in pairs(anggota) do
        local ux, _, uz = Spring.GetUnitPosition(u)
        if ux then x, z, n = x + ux, z + uz, n + 1 end
    end
    if n == 0 then return true end
    x, z = x / n, z / n
    return kuat < 1.2 * math.max(panas(x, z), panasDi(x, z, 2 * S) * .3)
end
-- B: strength of a squad plus every other combat unit of ours within r.
function ExperimentalFormasi.kuatSekitar(semua, anggota, x, z, kuat, r, nilai)
    local milik = {}
    for _, u in ipairs(anggota) do milik[u] = true end
    for _, u in ipairs(semua) do
        if not milik[u] then
            local ux, _, uz = Spring.GetUnitPosition(u)
            if ux and (ux - x)^2 + (uz - z)^2 <= r * r then kuat = kuat + nilai(u, Spring.GetUnitDefID(u)) end
        end
    end
    return kuat
end
"""),
        # A
        ("""        local cukup = c.tingkat.kekuatanRegu
""", """        local cukup = c.tingkat.kekuatanRegu * (c.otak.Mode() == "tekan" and 2.5 or 1)
"""),
        # C: the base assault plan is visible to otak_brutal (same table, mutated in place).
        ("""        local r = rencanaMarkas
""", """        local r = rencanaMarkas
        ExperimentalFormasi.rencana[c.tim] = r
"""),
        # B
        ("""            x, z = x / kuat, z / kuat
""", """            x, z = x / kuat, z / kuat
            local kuatTakut = ExperimentalFormasi.kuatSekitar(tempur, anggota, x, z, kuat, 768, nilaiUnit)
"""),
        ("= sasaranTempur(x, z, kuat, frame)", "= sasaranTempur(x, z, kuatTakut, frame)"),
        ("sasaranBangunan(x, z, kuat, dituju, kunciSasaran)", "sasaranBangunan(x, z, kuatTakut, dituju, kunciSasaran)"),
        ("= sasaranRegu(x, z, kuat) end", "= sasaranRegu(x, z, kuatTakut) end"),
        ("local tertahan = kuat < 2", "local tertahan = kuatTakut < 2"),
        # Found by the 30-min test: when far ahead, squads still picked empty iron fields near home (weight 0.9,
        # close) over the enemy HQ (2.2, far), parked there, were banned for 2 min and came back. Fields drop to 0.25
        # in mode tekan, so the enemy economy and HQ win.
        ("calon[#calon + 1] = {x = l[1], z = l[2], w = .9, ladang = kk}",
         "calon[#calon + 1] = {x = l[1], z = l[2], w = tekan and .25 or .9, ladang = kk}"),
        # Found by the test: the wave stopped outside the range of any enemy defence on the way (the HQ itself
        # counts), waited for artillery, and gave up after minutes ("jalur terhalang"). When far ahead it walks in.
        ("""        if not j or not j.blok then r.blokSejak, r.menungguSejak = nil, nil; return j end
""", """        if j and j.blok and c.otak.Mode() == "tekan" then j = {x = j.x, z = j.z, sisi = j.sisi} end
        if not j or not j.blok then r.blokSejak, r.menungguSejak = nil, nil; return j end
"""),
        # Found by the trace: a 25-unit assault wave moved ~600 elmo in 3 min, regrouping every few seconds. When
        # far ahead, waves and squads no longer stop to regroup (members still share the slowest unit's speed).
        ("gerak.kompak(k, milik, tx, tz, kuat, not kumpulAwal)",
         "gerak.kompak(k, milik, tx, tz, kuat, not kumpulAwal and c.otak.Mode() ~= \"tekan\")"),
        ("gerak.kompak(key, anggota, tx, tz, kuat, not bela and not tahan)",
         "gerak.kompak(key, anggota, tx, tz, kuat, not bela and not tahan and c.otak.Mode() ~= \"tekan\")"),
        # D (user 2026-12-12: "d gw setujui"): base assault at 1.2x the threat (was 1.5x), leave once half the wave
        # has gathered (was 70%), and reserves waiting at the rally point join the wave instead of staying home.
        ("kuat >= (c.tingkat.serbuRasio or 1.5) * ancaman",
         "kuat >= math.min(1.2, c.tingkat.serbuRasio or 1.5) * ancaman"),
        ("if dekat >= 4 and dekat >= (telat and .5 or .7) * n then",
         "if dekat >= 4 and dekat >= (telat and .4 or .5) * n then"),
        ("""        if tujuan or (sejakSiap and (daya >= ambang
""", """        local rencanaKini = ExperimentalFormasi.rencana[c.tim]
        if #siap > 0 and rencanaKini and rencanaKini.fase == "kumpul" and rencanaKini.semua then tujuan = nil; sejakSiap = sejakSiap or frame; daya = math.huge end
        if tujuan or (sejakSiap and (daya >= ambang
"""),
        # E3 (user 2026-12-12, 2v2 minute 60: "semua unit seperti 1 perintah maju mundur"): a new wave gathered at
        # the home rally point whenever the front was even mildly contested, so the whole army walked home first.
        ("if panasDi(x, z, S) > .25 * kuat then x, z = titikSiap() end",
         "if panasDi(x, z, S) > .6 * kuat then x, z = titikSiap() end"),
        # Log why a base assault ends (losses, or the path stayed blocked).
        ("""            elseif kuat < .4 * r.kuatAwal then
                r.fase, r.sampai, r.anggota = "pulih", frame + MENIT, {}
""", """            elseif kuat < .4 * r.kuatAwal and ExperimentalFormasi.kalah(sedang, kuat, panas, panasDi, S) then
                sp.Echo(string.format("AI tim %d: pulih serbu, kekuatan %d dari %d (%d unit)", c.tim, kuat, r.kuatAwal, n))
                r.fase, r.sampai, r.anggota = "pulih", frame + MENIT, {}
"""),
        ("""            r.fase, r.sampai, r.anggota, r.gagal = "pulih", frame + 25 * Game.gameSpeed, {}, true
""", """            sp.Echo(string.format("AI tim %d: pulih serbu, jalur terhalang", c.tim))
            r.fase, r.sampai, r.anggota, r.gagal = "pulih", frame + 25 * Game.gameSpeed, {}, true
"""),
    ]


def economy_ai_patches():
    """AI economy after the BARb comparison (user 2026-12-21: "lanjut kerjain"). The diagnostic run showed 6-10 of 17
    deposits taken by minute 40 and 13-22 Oil Pumps: the pump rule read net energy, which the AI converters always
    hold at zero. Now, like BARb: extractors are the default engineer job while a safe deposit is free (one engineer
    stays on the build plan, once a factory stands); pumps keep energy income at 3.5x iron income, and in a stall
    (judged from the stock against the AI reference) up to about 6x; converters wait until no safe deposit is free; a second factory of a kind
    waits for 8 iron/s of income per finished factory. Factory counts per level stay as approved (2 + 2 Hard/Expert)."""
    return [
        ("""                    local perluEnergi = pompaJalan < 2 and (listrikMacet or (e < 600 and bersih < 12) or bersih < 4)
""", """                    -- Stall from the stock share of the AI energy reference (BARb uses storage share); the converters keep
                    -- net energy at zero, so net flow is no signal. Pumps stop at ~6 energy per iron of income.
                    local acuanEnergi = EkonomiKonverter.cadanganEnergi / .75
                    local listrikSeret = e < acuanEnergi * .2 or (eMasuk < eTarik and e < acuanEnergi * .65)
                    -- Also ahead of a stall up to 3.5 energy per iron of income (unit energy costs are ~3.5x iron).
                    local perluEnergi = pompaJalan < 2 and (eMasuk < 25 or listrikMacet
                        or eMasuk < (besiMasuk or 0) * 3.5
                        or (listrikSeret and eMasuk < (besiMasuk or 0) * 6 + 40))
"""),
        ("""    local function pesanEkstraktor(kerja, frame)
""", """    local ladangHabis = -99999 -- last frame no safe free deposit was found (converters wait for it)
    local function pesanEkstraktor(kerja, frame)
"""),
        ("""        if not x then return false end
""", """        if not x then ladangHabis = frame return false end
"""),
        ("""                        and (#pekerja > 1 or jumlah(ekstraktor) == #unitJadi(ekstraktor))
""", """                        and (#pekerja > 1 or jumlah(ekstraktor) == #unitJadi(ekstraktor))
                        and frame - ladangHabis < 45 * Game.gameSpeed
"""),
        ("""                        perluEnergi = perluEnergi,
""", """                        perluEnergi = perluEnergi,
                        -- Extractor first once a factory stands, while fewer are under way than engineers minus one,
                        -- so one engineer always follows the build plan (first run: a lone engineer took all 17
                        -- deposits and no factory was built for 16 minutes).
                        ekstraktorDulu = (pabrikJadi[1] or robotJadi[1]) and #pekerja >= 2
                            and jumlah(ekstraktor) - #unitJadi(ekstraktor) < #pekerja - 1,
                        tahan = function(b)
                            if b.def ~= pabrik and b.def ~= pabrikRobot or jumlah(b.def) < 1 then return false end
                            return (besiMasuk or 0) < 8 * (#pabrikJadi + #robotJadi)
                        end,
"""),
    ]


def t2_ai_patches():
    """AI Tech 2 (user 2026-12-10: "ai udah tau? gua mau test sebagai penonton"). Like BARb: once the economy is up
    (iron income 20/s or minute 10; 12/s until 2026-12-21, when the economy fix brought Tech 2 to minute 4-5), one Tech 2 Vehicle Factory and one Tech 2 Robot Factory, each faction
    its own version. They produce the Tech 2 units (Main Battle Tank / Siege Tank, Assault Walker / Siege Walker) by
    the same weighted production as the Tech 1 factories, and count as factories for releasing units and placement."""
    return [
        # Heavy Tank moved to Tech 2 (user 2026-12-21): out of the Tech 1 vehicle weights, into bobotT2Kendaraan.
        ("""    -- Heavy Tank: kedua fraksi (🟡 2026-11-28).
    {nama = "heavy_tank", dasar = 1.5, ekonomi = {.4, .8, 1.25}, lawanBerat = .3, lawanRingan = .1},
""", """    -- Heavy Tank: Tech 2 since 2026-12-21 (experimental), see bobotT2Kendaraan.
"""),
        ("""for _, jenis in ipairs({"inti_komando", "pabrik_kendaraan", "pabrik_robot"}) do""",
         """for _, jenis in ipairs({"inti_komando", "pabrik_kendaraan", "pabrik_robot", "pabrik_t2_kendaraan", "pabrik_t2_robot"}) do"""),
        # Tech 2 joins the build plan once, at the front, when iron income reaches 20/s or at minute 10, whichever
        # comes first (BAR AIs usually go Tech 2 around minute 8-10). `lewati`: skipped while it cannot be afforded,
        # so it never holds up extractors or towers (rencana_bangun.lua patch in prepare_faction2).
        ("""                    local waktu = frame / Game.gameSpeed
                    local tugas = RencanaBangun.pilih({
""", """                    local waktu = frame / Game.gameSpeed
                    if not rencanaT2 and pabrikT2 and pabrikT2Robot and (pabrikJadi[1] or robotJadi[1])
                        and ((besiMasuk or 0) >= 20 or waktu >= 600) then
                        rencanaT2 = true
                        table.insert(rencanaBangun, 1, {def = pabrikT2Robot, jumlah = 1, lewati = true})
                        table.insert(rencanaBangun, 1, {def = pabrikT2, jumlah = 1, lewati = true})
                        sp.Echo(string.format("AI tim %d: naik Tech 2 (t=%d, besi +%.1f)", tim, waktu, besiMasuk or 0))
                    end
                    local tugas = RencanaBangun.pilih({
"""),
        ("""for _, daftar in ipairs({bobotKendaraan, bobotRobot}) do
""", """-- Tech 2 factories (experimental). Each faction builds its own version through fraksi.versi.
local bobotT2Kendaraan = {{nama = "tank_mbt_t2_f1", dasar = 1, lawanBerat = 0, lawanRingan = 0},
    -- Rocket Artillery T2 (user 2026-12-16, Claude's proposal after the BAR comparison): rarer than the MBT, more
    -- per visible enemy tower, at most 4 and 20% of the army's iron. F2 builds its own through padananF2.
    {nama = "artileri_roket_t2_f1", dasar = .5, lawanBerat = 0, lawanRingan = 0, lawanMenara = .5, maks = 4, porsi = .20},
    -- Heavy Tank Destroyer F1 (user 2026-12-20): more per visible heavy enemy, at most 4. F1 only (bisaDibuat).
    {nama = "tank_destroyer_t2_f1", dasar = .4, lawanBerat = .3, lawanRingan = 0, maks = 4},
    -- Heavy Tank, Tech 2 since 2026-12-21: the steady main line tank of the T2 vehicle factory, both factions. Base
    -- above the Siege Tank's so it comes first: iron-starved AIs needed ~25 game minutes per Siege Tank (test 2026-12-21).
    {nama = "heavy_tank", dasar = 1.2, lawanBerat = .2, lawanRingan = .1}}
local bobotT2Robot = {{nama = "robot_assault_t2_f1", dasar = 1, lawanBerat = 0, lawanRingan = 0},
    -- Anti-Armour Mech F2 (2026-12-26): more per visible heavy enemy, at most 4. F2 only (bisaDibuat).
    {nama = "robot_anti_armor_t2_f2", dasar = 1, lawanBerat = .3, lawanRingan = 0, maks = 4},
    -- Elite Squad F2 (2026-12-29, proposal): more against visible infantry and light vehicles, at most 4. F2 only (bisaDibuat).
    {nama = "robot_elit_t2_f2", dasar = .8, lawanBerat = 0, lawanRingan = .25, maks = 4},
    -- Gatling Walker F1 and Sniper Mech F1 (user 2026-12-20: "buat agar AI memproduksi robot ini dan yang sebelumnya"):
    -- Gatling more per visible light enemy (infantry), Sniper more per visible heavy one; at most 4 each. F1 only.
    {nama = "robot_mg_t2_f1", dasar = .5, lawanBerat = 0, lawanRingan = .25, maks = 4},
    {nama = "robot_sniper_t2_f1", dasar = .6, lawanBerat = .2, lawanRingan = 0, maks = 4},
    -- Elite squads F1 (user 2026-12-20: "ai udah tau?"): Raider (5 SMG) more per visible light enemy, Anti-Tank
    -- (5 grenade launchers) more per visible heavy one; at most 3 each. F1 only.
    {nama = "elite_raider_f1", dasar = .4, lawanBerat = 0, lawanRingan = .2, maks = 3},
    {nama = "elite_anti_tank_f1", dasar = .4, lawanBerat = .25, lawanRingan = 0, maks = 3}}
-- Keep only what the team's factory can build (F1-only walkers have no F2 version, fraksi.versi falls back to them).
local function bisaDibuat(pabrik, daftar)
    local boleh, hasil = {}, {}
    for _, id in ipairs(pabrik and UnitDefs[pabrik].buildOptions or {}) do boleh[id] = true end
    for _, b in ipairs(daftar) do if boleh[b.def] then hasil[#hasil + 1] = b end end
    return hasil
end
for _, daftar in ipairs({bobotKendaraan, bobotRobot}) do
"""),
        ("""    local bobotRobot = versiBobot(tim, bobotRobot)
""", """    local bobotRobot = versiBobot(tim, bobotRobot)
    local bobotT2Kendaraan = bisaDibuat(fraksi.versi(tim, "pabrik_t2_kendaraan"), versiBobot(tim, bobotT2Kendaraan))
    local pabrikT2 = fraksi.versi(tim, "pabrik_t2_kendaraan")
    local pabrikT2Robot = fraksi.versi(tim, "pabrik_t2_robot")
    local bobotT2Robot = bisaDibuat(pabrikT2Robot, versiBobot(tim, bobotT2Robot))
    local rencanaT2 = false
"""),
        ("""            for _, f in ipairs(robotJadi) do produksiBerbobot(f, bobotRobot, terlihat, anggaran, nil, kebutuhanBot) end
        end
""", """            for _, f in ipairs(robotJadi) do produksiBerbobot(f, bobotRobot, terlihat, anggaran, nil, kebutuhanBot) end
        end
        if not bangunEko then
            for _, f in ipairs(pabrikT2 and unitJadi(pabrikT2) or {}) do produksiBerbobot(f, bobotT2Kendaraan, terlihat, anggaran) end
            for _, f in ipairs(pabrikT2Robot and unitJadi(pabrikT2Robot) or {}) do produksiBerbobot(f, bobotT2Robot, terlihat, anggaran) end
        end
"""),
        ("""            for _, bangunan in ipairs(robotJadi) do pabrikJadi[#pabrikJadi + 1] = bangunan end
""", """            for _, bangunan in ipairs(robotJadi) do pabrikJadi[#pabrikJadi + 1] = bangunan end
            for _, d in ipairs({pabrikT2, pabrikT2Robot}) do
                for _, bangunan in ipairs(unitJadi(d)) do pabrikJadi[#pabrikJadi + 1] = bangunan end
            end
"""),
    ]


def no_build_rows(folder, config):
    """Match the movement grid, but reserve the complete bridge approaches for traffic."""
    district = folder / "District.json"
    if not district.is_file():
        return "nil"
    decks = json.loads(district.read_text(encoding="utf-8"))["bridges"]
    spans = [dict(x=d["x"], y=d["z"], width=d["width"], depth=d["length"]) for d in decks]
    mask = raster_mask(dict(config, trees=[], blockers=config["blockers"] + spans), False)
    bits = (mask[:config["depth"]//2, :config["width"]//2] + 48)
    return "{" + ",\n".join('"' + row.tobytes().decode("ascii") + '"' for row in bits) + "}"


def road_rows(folder, config):
    """One cell per 2 metres, south first. Editor layer 3 is the road paint."""
    source = folder / "Splat1.png"
    if not config.get("editor") or not source.is_file():
        return "{}"
    from PIL import Image
    with Image.open(source) as image:
        road = image.getchannel("A").resize((config["width"] // 2, config["depth"] // 2), Image.Resampling.BOX)
    bits = road.point([int(value >= 128) + 48 for value in range(256)]).tobytes().decode("ascii")
    rows = [bits[i:i + road.width] for i in range(0, len(bits), road.width)]
    return "{" + ",\n".join(f'"{row}"' for row in reversed(rows)) + "}"


# Recoil team colours in Unity's order (Faction2Match.TeamColors): teal, orange, gold, violet, pink, white for teams 2-7.
EXTRA_TEAM_COLORS = ("0.10 0.80 0.72", "1 0.56 0.14", "0.98 0.84 0.22", "0.62 0.40 0.98", "1 0.45 0.72", "0.93 0.94 0.96")


def extra_teams(players):
    """Start-script lines for teams 2.. (2v2 through 4v4): even teams join ally team 0, odd teams ally team 1.
    RecoilMoveSession.ExtraTeams writes the same lines in the standalone build."""
    lines = []
    for team in range(2, players):
        lines.append(f"[TEAM{team}]{{TeamLeader=0;AllyTeam={team % 2};RgbColor={EXTRA_TEAM_COLORS[team - 2]};}}")
    for team in range(2, players):
        name = f"Ally AI {team // 2}" if team % 2 == 0 else f"Opponent {team // 2 + 1}"
        lines.append(f"[AI{team}]{{Name={name};ShortName=NullAI;Version=0.1;Team={team};Host=0;}}")
    return lines


def prepare_faction2(scratch, game, original_game, config, map_name, port, token, production_test, fire_test=False, spectator=False, map_key="galangan",
                     players=2, factions=None, slope_test=False, sandbox=False):
    # Keep the complete v3 game, including its economy, weapons, and both factions' AI.
    shutil.copytree(original_game, game, dirs_exist_ok=True)
    visibility = """
local hide, show = Hide, Show
if hide and show then
    local function visible(piece, value)
        Spring.SetUnitRulesParam(unitID, "experimental_hidden_" .. piece, value, {inlos = true})
    end
    Hide = function(piece) hide(piece); visible(piece, 1) end
    Show = function(piece) show(piece); visible(piece, 0) end
end
"""
    for script in (game / "scripts").glob("*.lua"):
        original = script.read_text(encoding="utf-8-sig")
        if "Hide(" in original or "Show(" in original:
            script.write_text(visibility + original, encoding="utf-8")
    shutil.copy2(PROJECT / "Tools/recoil_aim_gate.lua", game / "scripts/experimental_aim_gate.lua")
    for name in ("menara_pertahanan.lua", "unit_fraksi1.lua"):
        with (game / "scripts" / name).open("a", encoding="utf-8") as script:
            script.write('\nVFS.Include("scripts/experimental_aim_gate.lua")(unitID, script)\n')
    defs = game / "gamedata/defs.lua"
    defs_code = prepare_skirmisher_f2(game, defs.read_text(encoding="utf-8-sig"))
    defs_code = prepare_artillery_robot(game, defs_code)
    defs_code = prepare_raider_robot(game, defs_code)
    defs_code = prepare_squads(game, defs_code)
    defs_code = prepare_mbt_t2_f1(game, defs_code)
    defs_code = prepare_tank_destroyer_t2_f1(game, defs_code)
    defs_code = prepare_mbt_t2_f2(game, defs_code)
    defs_code = prepare_anti_armor_t2_f2(game, defs_code)
    defs_code = prepare_assault_t2_f1(game, defs_code)
    defs_code = prepare_assault_t2_f2(game, defs_code)
    defs_code = prepare_heavy_robot_f2(game, defs_code)
    defs_code = prepare_assault_robot(game, defs_code)
    defs_code = prepare_t2_factory(game, defs_code)
    defs_code = prepare_barracks_t2_f2(game, defs_code)
    defs_code = prepare_vehicle_factory_t2_f2(game, defs_code)
    defs_code = prepare_rocket_artillery_t2(game, defs_code)
    defs_code = prepare_rocket_artillery_t2_f2(game, defs_code)
    defs_code = prepare_riot_tank_f1(game, defs_code)
    defs_code = prepare_medium_tank_f1(game, defs_code)
    defs_code = prepare_medium_tank_f2(game, defs_code)
    defs_code = prepare_tank_destroyer_f2(game, defs_code)
    prepare_ink_lines(game)
    defs_code = prepare_heavy_tank_f1(game, defs_code)
    defs_code = prepare_scout_f1(game, defs_code)
    defs_code = prepare_scout_f2(game, defs_code)
    defs_code = prepare_engineer_f2(game, defs_code)
    defs_code = prepare_medium_artillery_f2(game, defs_code)
    defs_code = prepare_light_artillery_f2(game, defs_code)
    defs_code = prepare_light_tank_f2(game, defs_code)
    defs_code = prepare_riot_robot_f2(game, defs_code)
    defs_code = prepare_anti_swarm_f2(game, defs_code)
    defs_code = prepare_raider_f2(game, defs_code)
    defs_code = prepare_hq_f2(game, defs_code)
    defs_code = prepare_barracks_f2(game, defs_code)
    defs_code = prepare_vehicle_factory_f2(game, defs_code)
    defs_code = prepare_light_tank_f1(game, defs_code)
    defs_code = prepare_walker_mg_f1(game, defs_code)
    defs_code = prepare_sniper_f1(game, defs_code)
    defs_code = prepare_heavy_tank_t2(defs_code)
    defs_code = prepare_heavy_tank_f2(game, defs_code)
    defs.write_text("local source = (function()\n" + defs_code + """
end)()
-- Artillery damage (user 2026-12-10: "setuju ubah stats nya", Claude's proposal from the BAR comparison). BAR T1
-- artillery has about 85 % of a T1 tank's DPS per metal (Shellshocker 0.31 vs Stout 0.36); ours had 47-68 % of the
-- Light Tank's. Damage is raised so DPS per iron is about 0.19 (Light Tank 0.225). Cost, range and reload stay.
-- F2 versions follow the same factor. Crater multiplier is divided by the factor so craters keep their depth.
for name, factor in pairs({
        rts_artileri_ringan = 125 / 70, rts_medium_artileri = 95 / 75, rts_medium_artileri_f2 = 95 / 75,
        rts_robot_artileri = 150 / 120}) do
    local weapon = source.weapondefs[name]
    for kelas, damage in pairs(weapon.damage) do weapon.damage[kelas] = damage * factor end
    if weapon.cratermult then weapon.cratermult = weapon.cratermult / factor end
end
-- No reclaim and no wrecks (user 2026-12-19: "hapus sistem reclaim, kalau unit hancur tanpa bangkai"): every unit
-- blows apart and leaves nothing, no unit can reclaim, and no remaining feature can be reclaimed.
for _, unit in pairs(source.unitdefs) do
    if unit.corpse then source.featuredefs[unit.corpse] = nil end
    unit.corpse = nil
    unit.canreclaim = false
end
for _, feature in pairs(source.featuredefs) do feature.reclaimable = false end
-- Defense Tower (user 2026-12-22: "menara pertahanan terlalu powerful, hpnya tebel banget, tolong di nerf"): health
-- 2000 -> 1000 for both factions. It had 10 HP per iron (Light Tank 3.7) and most tank cannons do half damage to
-- buildings on top of that. Damage, range (50 m) and cost stay.
for _, name in ipairs({"menara_pertahanan", "menara_pertahanan_f2"}) do
    assert(source.unitdefs[name], name .. " missing").health = 1000
end
-- Small arms against vehicles (user 2026-12-20, Claude's proposal accepted: "iya gua setujui"). Light vehicles shared
-- the armour class "ringan" with infantry squads and light robots, and infantry Rifle/SMG/HMG did full damage even to
-- heavy tanks (an F2 SMG squad killed a Light Tank in about 8 s). New class "kendaraan" = every moving non-robot,
-- non-squad unit of "ringan". Every weapon first hits it exactly as it hit "ringan"; then infantry small arms do x.4
-- to light vehicles and x.25 to heavy ones, and vehicle machine guns do x.4 to light vehicles (their heavy factor
-- stays). Bazookas, snipers, cannons and artillery are unchanged.
do
    local armor = source.armordefs
    armor.kendaraan = {}
    for i = #armor.ringan, 1, -1 do
        local key = armor.ringan[i]
        local unit = source.unitdefs[key]
        local moving = unit and ((unit.speed or unit.maxvelocity or 0) > 0)
        -- The Riot Robot F2 keeps the class of the Riot Tank it replaced (2026-12-24).
        if moving and (key == "robot_riot_f2" or not key:match("^robot_")) and not (unit.customparams or {}).regu then
            table.remove(armor.ringan, i)
            table.insert(armor.kendaraan, key)
        end
    end
    for _, weapon in pairs(source.weapondefs) do
        local d = weapon.damage
        if d then d.kendaraan = d.ringan or d.default end
    end
    local smallArms = {SMALL_ARMS}
    local infantry, vehicleMg = 0, 0
    for key, weapon in pairs(source.weapondefs) do
        local d = weapon.damage
        if d and smallArms[weapon.name] and key:match("^rts_robot_") then
            local base = d.ringan or d.default
            d.kendaraan, d.berat = base * .4, base * .25
            infantry = infantry + 1
        end
    end
    for _, key in ipairs({"rts_tank_ringan_mg", "rts_pengintai_smg", "rts_riot_tank_smg", "rts_medium_tank_mg",
            "rts_medium_tank_smg", "rts_heavy_tank_mg", "rts_heavy_tank_smg", "rts_tank_mbt_t2_f1_mg",
            "rts_artileri_roket_t2_f1_smg", "rts_artileri_ringan_f2_mg"}) do
        local d = assert(source.weapondefs[key], key .. " missing").damage
        d.kendaraan = (d.ringan or d.default) * .4
        vehicleMg = vehicleMg + 1
    end
    assert(#armor.kendaraan > 0 and infantry > 0, "small arms nerf found nothing")
end
-- Tanks and walkers see as far as infantry, 35 m, as in Company of Heroes 2 and 3 (user 2026-12-30: "gua setuju ama
-- sarannya"; 34 to 48 m before). Most of their guns reach farther, so to use that range they need infantry, a scout or a
-- tower that sees the target, or radar. Scouts, raiders and snipers keep their own sight; so do engineers and buildings.
do
    local keep, changed = {KEEP_SIGHT}, 0
    for key, unit in pairs(source.unitdefs) do
        local moving = (unit.speed or unit.maxvelocity or 0) > 0
        if moving and next(unit.weapons or {}) and not keep[key] and not (unit.customparams or {}).regu then
            unit.sightDistance, unit.sightdistance = nil, 35 * 8
            changed = changed + 1
        end
    end
    for key in pairs(keep) do assert(source.unitdefs[key], key .. " missing") end
    assert(changed > 0, "no tank to change the sight of")
end
for key, unit in pairs(source.unitdefs) do
    -- Squads are skipped: their body never turns to the target, so out-of-arc control dropped every rifle/SMG round
    -- (F2 squads fired nothing, 2026-12-13). The squad gadget fires each round from the trooper's own hitbox.
    if key:match("_f2$") and not (unit.customparams or {}).regu then
        for _, slot in ipairs(unit.weapons or {}) do
            local weapon = source.weapondefs[slot.name or slot.def]
            if weapon and (weapon.weaponType or weapon.weapontype) == "Cannon" and (weapon.burst or 1) > 1 then
                -- Recoil tests BlockShot only when a burst starts. Use its native
                -- out-of-arc control to skip rounds that come due during retargeting.
                slot.burstControlWhenOutOfArc = 1
                weapon.firetolerance = math.min(weapon.firetolerance or 3640, 1274) -- 7 degrees in TA angles
            end
        end
    end
    for _, slot in ipairs(unit.weapons or {}) do
        local weapon = source.weapondefs[slot.name or slot.def]
        if weapon and (weapon.customparams or {}).roket_pasif then
            -- Pod & roof-rail homing rockets must wait until the turret/torso faces the target straight (user 2026-12-15).
            slot.burstControlWhenOutOfArc = 1
            weapon.firetolerance = math.min(weapon.firetolerance or 3640, 1274) -- 7 degrees in TA angles
            weapon.tolerance = math.min(weapon.tolerance or 3640, 1274)
        end
    end
end
return source
""".replace("SMALL_ARMS", ", ".join(f'["{gun}"] = true' for gun in SMALL_ARMS))
       .replace("KEEP_SIGHT", ", ".join(f'{key} = true' for key in KEEP_SIGHT)), encoding="utf-8")
    width, _, depth = map_dimensions(config)
    deposits = [] if production_test else config.get("iron", [])
    iron = ",".join(f"{{{(x + width / 2) * 8},{(z + depth / 2) * 8}}}" for x, z in deposits)
    # Map.json lists starts and awal in team order; a 1v1 uses only the first two.
    awal = config.get("awal", [])[:players]
    if awal:
        awal_lua = ", ".join(
            f"{{hadap = {entry['hadap']}, insinyur = {{{entry['insinyur'][0]},{entry['insinyur'][1]}}}}}"
            for entry in awal
        )
    else:
        awal_lua = "{hadap = 1, insinyur = {145,-85}}, {hadap = 3, insinyur = {-145,85}}"
    (game / "gamedata/skenario.lua").write_text(f"""
return {{
    mode = "hancur", titik = {{}}, ladang = {{{iron}}},
    roads = {road_rows(ASSETS / map_key, config)},
    noBuild = {no_build_rows(ASSETS / map_key, config)},
    awal = {{{awal_lua}}},
}}
""", encoding="utf-8")
    # AI build order: two extractors, then the robot factory (250 iron), the pump, the third extractor and the vehicle
    # factory. v3 built the robot factory only after three extractors, so robots arrived late in every match; the
    # extractors-first opening (user 2026-12-21, BARb comparison) costs about 20 s and keeps iron flowing from minute 1.
    ai = game / "LuaRules/Gadgets/lawan_skenario.lua"
    ai_code = ai.read_text(encoding="utf-8-sig")
    v3_order = """    {unit = "pabrik_kendaraan", jumlah = 1},
    {unit = "ekstraktor_besi", jumlah = 1},
    {unit = "pompa_minyak", jumlah = 1},
    {unit = "ekstraktor_besi", jumlah = 3},
    {unit = "pabrik_robot", jumlah = 1},
"""
    robot_first = """    {unit = "ekstraktor_besi", jumlah = 2},
    {unit = "pabrik_robot", jumlah = 1},
    {unit = "pompa_minyak", jumlah = 1},
    {unit = "ekstraktor_besi", jumlah = 3},
    {unit = "pabrik_kendaraan", jumlah = 1},
"""
    # Idle engineers assist the vehicle factory; until it exists, the robot factory.
    v3_assist = """                if not selesai and pabrikJadi[1] then
                    local kx, _, kz = sp.GetUnitPosition(kerja)
                    local dekat, d0
                    for _, f in ipairs(pabrikJadi) do"""
    assist_either = """                local bantuPabrik = pabrikJadi[1] and pabrikJadi or robotJadi
                if not selesai and bantuPabrik[1] then
                    local kx, _, kz = sp.GetUnitPosition(kerja)
                    local dekat, d0
                    for _, f in ipairs(bantuPabrik) do"""
    # Where to put a tower or a radar: v3 asked the engine for every enemy within 50 m, also for one that nobody sees. "Biar musuh
    # gatau ada target kalau visualnya terhalang" (user 2026-12-29): only what the side has in sight or on radar counts.
    unseen = [("""                for _, u in ipairs(sp.GetUnitsInCylinder(x, z, 400)) do
                    if not sp.AreTeamsAllied(sp.GetUnitTeam(u), tim) then ancam = true break end
""", """                for _, u in ipairs(sp.GetUnitsInCylinder(x, z, 400)) do
                    local tampak = sp.GetUnitLosState(u, sekutu, false)
                    if tampak and (tampak.los or tampak.radar) and not sp.AreTeamsAllied(sp.GetUnitTeam(u), tim) then ancam = true break end
"""), ("                local ancam = sp.GetUnitNearestEnemy(e, 400, false)\n", "                local ancam = sp.GetUnitNearestEnemy(e, 400, true)\n")]
    patches = unseen + [(v3_order, robot_first), (v3_assist, assist_either), passive_rocket_ai_patch()] + marksman_ai_patches() + artillery_robot_ai_patches() + raider_robot_ai_patches() + assault_robot_ai_patches() + t2_ai_patches() + riot_robot_ai_patches() + economy_ai_patches()
    for old, new in patches:
        assert ai_code.count(old) == 1, f"lawan_skenario.lua changed in v3: {old[:60]!r}"
        ai_code = ai_code.replace(old, new, 1)
    shutil.copy2(PROJECT / "Tools/recoil_build_site.lua", game / "gamedata/experimental_site.lua")
    ai_code = 'local validSite = VFS.Include("gamedata/experimental_site.lua")\n' + ai_code
    probe = "if sp.TestBuildOrder(def, px, py, pz, arahBangun)"
    assert ai_code.count(probe) == 1
    ai_code = ai_code.replace(probe, "if not validSite(def, px, pz, arahBangun) or sp.TestBuildOrder(def, px, py, pz, arahBangun)")
    ai.write_text(ai_code, encoding="utf-8")
    (game / "LuaRules/Gadgets/experimental_site.lua").write_text("""
function gadget:GetInfo() return {name="District foundations", layer=0, enabled=true} end
if not gadgetHandler:IsSyncedCode() then return end
local validSite = VFS.Include("gamedata/experimental_site.lua")
function gadget:AllowUnitCreation(def, builder, team, x, y, z, facing)
    return validSite(def, x, z, facing)
end
""", encoding="utf-8")
    # Build plan entries marked `lewati` (Tech 2 factories) are skipped while unaffordable instead of stopping the plan.
    plan = game / "LuaRules/ai/rencana_bangun.lua"
    plan_code = plan.read_text(encoding="utf-8-sig")
    plan_old = """        if boleh and c.jumlah(b.def) < b.jumlah then
            if not c.mampu(b.def, .5) then break end
            tambah(b.def, nil, b.tapak)
        end
"""
    plan_new = """        if boleh and c.jumlah(b.def) < b.jumlah and not (c.tahan and c.tahan(b)) then
            -- Tech 2 factories (lewati) start at a quarter of their cost: Recoil draws the rest during the build.
            if c.mampu(b.def, b.lewati and .25 or .5) then
                tambah(b.def, nil, b.tapak)
            elseif not b.lewati then
                break
            end
        end
"""
    assert plan_code.count(plan_old) == 1, "rencana_bangun.lua changed in v3"
    plan_code = plan_code.replace(plan_old, plan_new, 1)
    # Extractors are every engineer's default job (BARb): right after an energy stall, before the build plan.
    pump_first = "    if c.perluEnergi and c.mampu(c.pompa) then tambah(c.pompa) end\n"
    assert plan_code.count(pump_first) == 1, "rencana_bangun.lua changed in v3"
    plan_code = plan_code.replace(pump_first, pump_first
        + "    if c.ekstraktorDulu and c.bisaEkspansi and c.mampu(c.ekstraktor, .5) then tambah(c.ekstraktor) end\n", 1)
    plan.write_text(plan_code, encoding="utf-8")
    ai_spacing_patches(game)
    shutil.copy2(PROJECT / "Tools/recoil_unity_faction2.lua", game / "LuaUI/main.lua")
    if os.environ.get("EXPERIMENTAL_DIAG_PIECES") == "1":  # forked engine: compare C++ and Lua PIECE lines
        bridge = game / "LuaUI/main.lua"
        code = bridge.read_text(encoding="utf-8")
        assert code.count("local comparePieces = false") == 1, "bridge changed"
        bridge.write_text(code.replace("local comparePieces = false", "local comparePieces = true", 1), encoding="utf-8")
    artillery_arc_fixes(game)
    road_rules(game)
    shutil.copy2(PROJECT / "Tools/recoil_roket_pasif.lua", game / "LuaRules/Gadgets/experimental_roket_pasif.lua")
    shutil.copy2(PROJECT / "Tools/recoil_penghalang.lua", game / "LuaRules/Gadgets/experimental_penghalang.lua")
    shutil.copy2(PROJECT / "Tools/recoil_batas_unit.lua", game / "LuaRules/Gadgets/batas_unit.lua")
    shutil.copy2(PROJECT / "Tools/recoil_regu.lua", game / "LuaRules/Gadgets/experimental_regu.lua")
    # Right of way between allied ground units (user 2026-12-15): one of two converging units brakes.
    if os.environ.get("EXPERIMENTAL_MENGALAH", "1") != "0":  # 0 = off, for before/after tests
        shutil.copy2(PROJECT / "Tools/recoil_mengalah.lua", game / "LuaRules/Gadgets/experimental_mengalah.lua")
    shutil.copy2(PROJECT / "Tools/recoil_formation.lua", game / "LuaRules/experimental_formation.lua")
    shutil.copy2(PROJECT / "Tools/recoil_awak.lua", game / "LuaRules/experimental_awak.lua")
    shutil.copy2(PROJECT / "Tools/recoil_unity_hud.lua", game / "LuaUI/experimental_hud.lua")
    shutil.copy2(PROJECT / "Tools/recoil_unity_faction2_fx.lua", game / "LuaRules/Gadgets/experimental_fx.lua")
    if os.environ.get("EXPERIMENTAL_DIAG_PROFIL") == "1":  # engine profiler timers, analysis only
        shutil.copy2(PROJECT / "Tools/recoil_diag_profil.lua", game / "LuaRules/Gadgets/experimental_diag_profil.lua")
    if os.environ.get("EXPERIMENTAL_DIAG_EKO") == "1":  # per-minute AI economy lines for analysis only
        shutil.copy2(PROJECT / "Tools/recoil_diag_ekonomi.lua", game / "LuaRules/Gadgets/experimental_diag_ekonomi.lua")
    # Forward the original effects' synced decisions to Unity, including surface and scale.
    # The installed Recoil game is only read when preparing this isolated copy.
    # Unity draws these effects (COMBATFX). Recoil is headless, so the gadgets' own unsynced particles were drawn
    # for nobody: their DrawWorld cost ~3 s per 900 frames in a 4v4 (profile 2026-12-21). EXPERIMENTAL_RECOIL_FX=1
    # keeps them (for a Recoil window with graphics).
    recoil_fx = "nativeSend(action, ...)" if os.environ.get("EXPERIMENTAL_RECOIL_FX") == "1" else "-- headless: no particles"
    for name in ("efek_tempur_v2.lua", "efek_benturan_tanah.lua"):
        gadget = game / "LuaRules/Gadgets" / name
        gadget.write_text(f"""local nativeSend = SendToUnsynced
local function SendToUnsynced(action, ...)
    if GG.ExperimentalCombatEvent then GG.ExperimentalCombatEvent(action, ...) end
    {recoil_fx}
end
""" + gadget.read_text(encoding="utf-8-sig") + ("" if recoil_fx.startswith("native") else """
-- Headless (prepare_recoil_live.py): the unsynced half only draws particles and tracers for a Recoil window that
-- does not exist (it scanned every visible projectile per DrawWorld). Unity draws the effects; synced stays.
if not gadgetHandler:IsSyncedCode() then
    function gadget:Initialize() gadgetHandler:RemoveGadget(self) end
end
"""), encoding="utf-8")
    native_drive(game)
    formation = (game / "LuaUI/formasi.lua").read_text(encoding="utf-8").rstrip()
    assert formation.endswith("return M")
    (game / "LuaUI/experimental_formation.lua").write_text(
        formation[:-len("return M")] + "M.Plan = clickFormation\nreturn M\n", encoding="utf-8")
    (game / "LuaUI/unity_config.lua").write_text(
        f'return {{port={port}, token="{token}", playableZ={depth * 8}, spectator={str(spectator).lower()}}}', encoding="ascii")
    start = (original_game / "gamedata/skenario/bukit-start.txt").read_text(encoding="utf-8")
    start = start.replace("Central Hill 1v1 1.0", map_name).replace("GameStartDelay=1;", "GameStartDelay=0;")
    start = start.replace("skenario=bukit;lawanuji=1;ekonomi=1;",
                          f"skenario={map_key};lawanuji=1;ekonomi=1;fraksi_0=2;fraksi_1=2;tingkat_ai=expert;maxunits={MAX_UNITS};")
    if players > 2:
        # Even teams (west) against odd teams (east). Every team but the player's runs the scenario AI.
        start = start.replace("[MODOPTIONS]", "\n    ".join(extra_teams(players) + ["[MODOPTIONS]"]), 1)
    if factions:
        # One digit per team: "1" = Faction I, "2" = Faction II. Without it the start file keeps both teams on
        # Faction II, which the release package relies on (RecoilMoveSession.FactionOptions replaces it).
        start = start.replace("fraksi_0=2;fraksi_1=2;",
                              "".join(f"fraksi_{team}={'1' if factions[team:team + 1] == '1' else '2'};" for team in range(players)))
    elif players > 2:
        start = start.replace("fraksi_1=2;", "fraksi_1=2;" + "".join(f"fraksi_{team}=2;" for team in range(2, players)))
    if spectator:
        start = start.replace("Spectator=0;", "Spectator=1;")
        start = start.replace("GameStartDelay=0;", "GameStartDelay=0;\n    MinSpeed=1;\n    MaxSpeed=8;")
        start = start.replace("[MODOPTIONS]", "[AI1]{Name=Blue AI;ShortName=NullAI;Version=0.1;Team=0;Host=0;}\n    [MODOPTIONS]", 1)
    if production_test:
        start = start.replace("lawanuji=1;", "lawanuji=0;")
        prepare_production_stock(game)
    if fire_test:
        start = start.replace("lawanuji=1;", "lawanuji=0;")
        prepare_fire_test(game)
    if os.environ.get("EXPERIMENTAL_PARADE"):
        prepare_parade(game, os.environ["EXPERIMENTAL_PARADE"])
    # Slope test scenario (menu: SLOPE TEST): always installed, active only with modoption ujinanjak=1.
    prepare_slope_walk(game, "robot_riot_f2,robot_artileri")
    if slope_test:
        start = start.replace("ekonomi=1;", "ekonomi=1;ujinanjak=1;", 1)
    # Sandbox (Skirmish menu: SANDBOX): always installed, active only with modoption sandbox=1. No opponent AI.
    prepare_sandbox(game)
    if sandbox:
        start = start.replace("lawanuji=1;", "lawanuji=0;sandbox=1;", 1)
    if os.environ.get("EXPERIMENTAL_DIAG_PROFIL") == "1":
        wrap_gadgets_for_timing(game)
        time_bridge(game)
    if os.environ.get("EXPERIMENTAL_REGU_NATIVE") == "0":
        # Forked engine: keep the Lua squad movement instead of the C++ one (A/B tests, same engine).
        start = start.replace("skenario=", "regu_native=0;skenario=", 1)
    if os.environ.get("EXPERIMENTAL_DRIVE_NATIVE") == "0":
        # Forked engine: keep unit_fraksi1.lua's Lua drive thread (A/B tests, same engine).
        start = start.replace("skenario=", "drive_native=0;skenario=", 1)
    if os.environ.get("EXPERIMENTAL_REGU_LOG") != "1":
        # Same as the standalone build (RecoilMoveSession.StartRelease): no per-squad Echo lines.
        start = start.replace("skenario=", "regu_log=0;skenario=", 1)
    (scratch / "start.txt").write_text(start, encoding="ascii")
    (scratch / "bridge.cfg").write_text(
        f"TextureMemPoolSize = 0\nLuaSocketEnabled = 1\nTCPAllowConnect = 127.0.0.1:{port}\n"
        "TCPAllowListen = \nUDPAllowConnect = \nUDPAllowListen = \n", encoding="ascii")


BRIDGE_TIMING = [
    # (old, new): analysis only (EXPERIMENTAL_DIAG_PROFIL=1), times the Unity bridge's snapshot parts.
    ("local pending = {}", "local pending = {}\n"
     "local DT, DTT = {}, Spring.GetTimer\n"
     "local function dt(k, t0) DT[k] = (DT[k] or 0) + Spring.DiffTimers(DTT(), t0, true) end"),
    ("    pending[#pending + 1] = line\n", "    pending[#pending + 1] = line\n    DT.lines = (DT.lines or 0) + 1\n"),
    ("pieces(unit, id, seen)\n", "local t0_ = DTT(); pieces(unit, id, seen); dt(\"pieces\", t0_)\n"),
    ("local squad = sight == 1 and squadOffsets(unit, id, x, z) or \"\"",
     "local t1_ = DTT(); local squad = sight == 1 and squadOffsets(unit, id, x, z) or \"\"; dt(\"squad\", t1_)"),
    ("    for _, unit in ipairs(sp.GetAllUnits()) do", "    local t3_ = DTT()\n    for _, unit in ipairs(sp.GetAllUnits()) do"),
    ("    for unit in pairs(previousPieces) do", "    dt(\"unitloop\", t3_)\n    for unit in pairs(previousPieces) do"),
    ("        snapshot(frame)\n", "        local t2_ = DTT(); snapshot(frame); dt(\"snapshot\", t2_)\n"),
    ("function Update()", "local function UpdateOrig()"),
    ("function GameOver(", "function Update()\n"
     "    local t = DTT(); UpdateOrig(); dt(\"update\", t)\n"
     "    local f = sp.GetGameFrame()\n"
     "    if f >= (DT.next or 900) then\n"
     "        DT.next = f - f % 900 + 900\n"
     "        Spring.Echo(string.format(\"DIAGBRIDGE f=%d update=%.0f snapshot=%.0f unitloop=%.0f pieces=%.0f squad=%.0f lines=%d\",\n"
     "            f, DT.update or 0, DT.snapshot or 0, DT.unitloop or 0, DT.pieces or 0, DT.squad or 0, DT.lines or 0))\n"
     "        DT.update, DT.snapshot, DT.unitloop, DT.pieces, DT.squad, DT.lines = 0, 0, 0, 0, 0, 0\n"
     "    end\n"
     "end\n\nfunction GameOver("),
]


def time_bridge(game):
    """Analysis only: wrap the Unity bridge's snapshot parts with timers (DIAGBRIDGE lines every 900 frames)."""
    path = game / "LuaUI/main.lua"
    code = path.read_text(encoding="utf-8")
    for old, new in BRIDGE_TIMING:
        assert code.count(old) == 1, f"bridge changed: {old!r}"
        code = code.replace(old, new, 1)
    path.write_text(code, encoding="utf-8")


GADGET_TIMING_WRAPPER = """-- Diagnostic wrapper (EXPERIMENTAL_DIAG_PROFIL=1): runs the original gadget, then times each call-in.
local result = VFS.Include("LuaRules/Gadgets/diagorig/@NAME@", gadget)
local send, timer, diff = SendToUnsynced, Spring.GetTimer, Spring.DiffTimers
for key, fn in pairs(gadget) do
    if type(fn) == "function" and type(key) == "string" and key:match("^%u") and key ~= "GetInfo" and key ~= "RecvFromSynced" then
        local label = "@NAME@:" .. key
        if send then
            gadget[key] = function(...)
                send("diagt0")
                local a, b, c, d = fn(...)
                send("diagt1", label)
                return a, b, c, d
            end
        elseif timer then
            gadget[key] = function(...)
                local t = timer()
                local a, b, c, d = fn(...)
                local spent = GG.diagSpent or {}
                GG.diagSpent = spent
                spent["U " .. label] = (spent["U " .. label] or 0) + diff(timer(), t) * 1000
                return a, b, c, d
            end
        end
    end
end
return result
"""


REGU_SECTION_TIMING = """
-- Diagnostic (EXPERIMENTAL_DIAG_PROFIL=1): time the squad gadget's main steps; count the cheap, frequent helpers.
do
    local send, counts = SendToUnsynced, {}
    local function timed(label, fn)
        return function(...)
            send("diagt0")
            local a, b, c, d = fn(...)
            send("diagt1", "regu." .. label)
            return a, b, c, d
        end
    end
    local function counted(label, fn)
        return function(...) counts[label] = (counts[label] or 0) + 1 return fn(...) end
    end
    moveMembers, turnTroopers, moveAim = timed("moveMembers", moveMembers), timed("turnTroopers", turnTroopers), timed("moveAim", moveAim)
    reconcile, engage, obstacles = timed("reconcile", reconcile), timed("engage", engage), timed("obstacles", obstacles)
    search, advanceMember, reserveGoal = timed("search", search), timed("advanceMember", advanceMember), timed("reserveGoal", reserveGoal)
    publish, recordTrail, waypoint = timed("publish", publish), timed("recordTrail", recordTrail), timed("waypoint", waypoint)
    formation.update, formation.adjust = timed("formation.update", formation.update), timed("formation.adjust", formation.adjust)
    blocked, clearPath = counted("blocked", blocked), counted("clearPath", clearPath)
    moveMembersNative, obstaclesNative = timed("moveMembersNative", moveMembersNative), timed("obstaclesNative", obstaclesNative)
    candidates, salvoTargets = timed("candidates", candidates), timed("salvoTargets", salvoTargets)
    pickTargetPoint, trooperCentre = counted("pickTargetPoint", pickTargetPoint), counted("trooperCentre", trooperCentre)
    -- Engine calls inside moveMembersNative / turnTroopers (fields of the Spring table, looked up per call).
    if Spring.ExperimentalSquadStep then
        Spring.ExperimentalSquadStep = timed("cpp.Step", Spring.ExperimentalSquadStep)
        Spring.ExperimentalSquadTurn = timed("cpp.Turn", Spring.ExperimentalSquadTurn)
        Spring.ExperimentalSquadForecast = timed("cpp.Forecast", Spring.ExperimentalSquadForecast)
    end
    Spring.UnitScript.CallAsUnit = timed("CallAsUnit", Spring.UnitScript.CallAsUnit)
    Spring.SetUnitRulesParam = timed("SetUnitRulesParam", Spring.SetUnitRulesParam)
    search = counted("search", search)
    DIAG_REGU_COUNTS = function(frame)
        local n = 0
        for _ in pairs(squads) do n = n + 1 end
        local parts = {}
        for label, c in pairs(counts) do parts[#parts + 1] = label .. "=" .. c end
        Spring.Echo(string.format("DIAGREGU f=%d squads=%d | %s", frame, n, table.concat(parts, " ")))
        counts = {}
    end
end
"""


FORMATION_TIMING = """do
    local send = SendToUnsynced
    local function timed(label, fn)
        return function(...)
            send("diagt0")
            local a, b, c, d = fn(...)
            send("diagt1", "formation." .. label)
            return a, b, c, d
        end
    end
    assign, forecast, context, destination = timed("assign", assign), timed("forecast", forecast), timed("context", context), timed("destination", destination)
end
"""

LUS_TIMING = """if Spring.UnitScript then
    local send, call, names = SendToUnsynced, Spring.UnitScript.CallAsUnit, {}
    Spring.UnitScript.CallAsUnit = function(unitID, ...)
        local def = Spring.GetUnitDefID(unitID)
        local name = def and names[def]
        if def and not name then name = "lus." .. tostring(UnitDefs[def].scriptName):gsub("^.*/", "") names[def] = name end
        send("diagt0")
        local a, b, c, d = call(unitID, ...)
        send("diagt1", name or "lus.?")
        return a, b, c, d
    end
    if Spring.ExperimentalDriveStep then
        local step = Spring.ExperimentalDriveStep
        Spring.ExperimentalDriveStep = function(n) send("diagt0") step(n) send("diagt1", "lus.cpp.DriveStep") end
    end
end
"""

AI_TIMING = """    -- Diagnostic (EXPERIMENTAL_DIAG_REGU=1): time the AI controller's steps and its brain modules.
    do
        local send = SendToUnsynced
        local function timed(label, fn)
            return function(...)
                send("diagt0")
                local a, b, c, d = fn(...)
                send("diagt1", "ai." .. label)
                return a, b, c, d
            end
        end
        urusEkonomi, urusPasukan, unitJadi = timed("urusEkonomi", urusEkonomi), timed("urusPasukan", urusPasukan), timed("unitJadi", unitJadi)
        musuhTerlihat, nilaiTitik, produksiBerbobot = timed("musuhTerlihat", musuhTerlihat), timed("nilaiTitik", nilaiTitik), timed("produksiBerbobot", produksiBerbobot)
        periksaMacet, tempatBangun, urusDukungan = timed("periksaMacet", periksaMacet), timed("tempatBangun", tempatBangun), timed("urusDukungan", urusDukungan)
        sudahKeluar, cariPosLadang, cariRadar = timed("sudahKeluar", sudahKeluar), timed("cariPosLadang", cariPosLadang), timed("cariRadar", cariRadar)
        for name, module in pairs({otak = otak, garis = garis, militer = militer}) do
            if type(module) == "table" then
                for key, fn in pairs(module) do
                    if type(fn) == "function" then module[key] = timed(name .. "." .. key, fn) end
                end
            end
        end
    end
"""

IDLE_COUNT = """    if frame % 900 == 0 then
        local n, idle = 0, 0
        for _, q in pairs(squads) do n = n + 1 if q.idle then idle = idle + 1 end end
        Spring.Echo(string.format("DIAGIDLE f=%d squads=%d idle=%d", frame, n, idle))
    end
"""


DRIVE_CONFIG = """-- Forked engine (prepare_recoil_live.py): the body of gerak() runs in C++ (Spring.ExperimentalDriveStep, called
-- once per frame from LuaRules/Gadgets/unit_script.lua) instead of one thread per unit waking every frame.
-- Same float operations; units that turn the chassis to the target keep the thread (putarKeSasaran needs lontar).
local function nativeDrive()
    if putarBadan or not sp.ExperimentalDriveAdd or (sp.GetModOptions() or {}).drive_native == "0" then return false end
    if sides.kiri and sides.kanan then
        local data = {}
        for k, name in ipairs({"kiri", "kanan"}) do
            local side, flat = sides[name], {}
            flat[1], flat[2], flat[3] = side.pitch, side.gauge, #side.lane
            for _, lane in ipairs(side.lane) do flat[#flat + 1] = lane end
            for _, roda in ipairs(side.roda) do flat[#flat + 1] = roda[1]; flat[#flat + 1] = roda[2] end
            data[k] = flat
        end
        sp.ExperimentalDriveAdd(unitID, 1, turret or 0, data[1], data[2])
    elseif #ban > 0 then
        local flat = {}
        for _, roda in ipairs(ban) do
            local n = #flat
            flat[n + 1], flat[n + 2], flat[n + 3] = roda.putar, roda.kemudi or 0, roda.radius
            flat[n + 4], flat[n + 5], flat[n + 6] = roda.x, roda.z, roda.batas
        end
        sp.ExperimentalDriveAdd(unitID, 2, turret or 0, flat)
    elseif walk then
        local flat = {}
        for _, p in ipairs(poses) do
            flat[#flat + 1], flat[#flat + 2] = p.id, #p.frames
            for _, frame in ipairs(p.frames) do
                for i = 1, 6 do flat[#flat + 1] = frame[i] end
            end
        end
        sp.ExperimentalDriveAdd(unitID, 3, turret or 0, walk.langkah, flat)
    elseif #legPieces > 0 then
        sp.ExperimentalDriveAdd(unitID, 3, turret or 0, nil, nil, legPieces)
    end
    -- nothing to animate: gerak() would only have slept
    return true
end

"""

DRIVE_STEP = """local experimentalLus = VFS.Include("LuaGadgets/Gadgets/unit_script.lua", getfenv(1), VFS.BASE)
-- Forked engine (prepare_recoil_live.py): drive animation of unit_fraksi1.lua, after the threads of this frame.
if Spring.ExperimentalDriveStep and gadgetHandler:IsSyncedCode() then
    Spring.ExperimentalDriveReset()
    local frame = gadget.GameFrame
    function gadget:GameFrame(n)
        frame(self, n)
        Spring.ExperimentalDriveStep(n)
    end
end
return experimentalLus
"""


def native_drive(game):
    """Forked engine: unit_fraksi1.lua's per-frame drive thread runs in C++ (falls back to Lua elsewhere)."""
    script = game / "scripts/unit_fraksi1.lua"
    code = script.read_text(encoding="utf-8-sig")
    create, start = "function script.Create()\n", "    StartThread(gerak)\n"
    assert code.count(create) == 1 and code.count(start) == 1, "unit_fraksi1.lua changed in v3"
    code = code.replace(create, DRIVE_CONFIG + create, 1)
    code = code.replace(start, "    if not nativeDrive() then StartThread(gerak) end\n", 1)
    script.write_text(code, encoding="utf-8")
    lus = game / "LuaRules/Gadgets/unit_script.lua"
    old = 'return VFS.Include("LuaGadgets/Gadgets/unit_script.lua", getfenv(1), VFS.BASE)'
    lcode = lus.read_text(encoding="utf-8-sig")
    assert lcode.strip() == old, "unit_script.lua changed in v3"
    lus.write_text(DRIVE_STEP, encoding="utf-8")


def wrap_gadgets_for_timing(game):
    """Analysis only: move every gadget to LuaRules/Gadgets/diagorig and load it through a timing wrapper."""
    folder = game / "LuaRules/Gadgets"
    regu = folder / "experimental_regu.lua"
    code = regu.read_text(encoding="utf-8")
    frame_fn = "function gadget:GameFrame(frame)\n"
    assert code.count(frame_fn) == 1
    tick = "    if frame % 15 ~= 0 then return end\n"
    assert code.count(tick) == 1
    code = code.replace(tick, IDLE_COUNT + tick)
    regu.write_text(code, encoding="utf-8")
    # Section timing (EXPERIMENTAL_DIAG_REGU=1) sends ~2 messages per trooper per frame and inflates every number;
    # leave it off for before/after comparisons of the whole gadget.
    if os.environ.get("EXPERIMENTAL_DIAG_REGU") == "1":
        code = code.replace(frame_fn, REGU_SECTION_TIMING + frame_fn
                            + "    if frame % 900 == 0 and DIAG_REGU_COUNTS then DIAG_REGU_COUNTS(frame) end\n")
        regu.write_text(code, encoding="utf-8")
        # Inside formation.update: time its steps (locals of LuaRules/experimental_formation.lua).
        form = game / "LuaRules/experimental_formation.lua"
        fcode = form.read_text(encoding="utf-8")
        anchor = "-- slots(n) gives the wedge"
        assert fcode.count(anchor) == 1, "formation changed"
        fcode = fcode.replace(anchor, FORMATION_TIMING + anchor, 1)
        form.write_text(fcode, encoding="utf-8")
        ai = folder / "lawan_skenario.lua"
        acode = ai.read_text(encoding="utf-8")
        ai_frame = "    local function GameFrame(frame)\n"
        assert acode.count(ai_frame) == 1, "lawan_skenario.lua changed"
        ai.write_text(acode.replace(ai_frame, AI_TIMING + ai_frame, 1), encoding="utf-8")
        # Unit scripts: time every engine CallAsUnit (thread wake-ups, Create) per script file.
        lus = folder / "unit_script.lua"
        lcode = lus.read_text(encoding="utf-8")
        include = 'local experimentalLus = VFS.Include("LuaGadgets/Gadgets/unit_script.lua"'
        assert lcode.count(include) == 1, "unit_script.lua changed"
        lus.write_text(lcode.replace(include, LUS_TIMING + include, 1), encoding="utf-8")
    (folder / "diagorig").mkdir(exist_ok=True)
    for file in sorted(folder.glob("*.lua")):
        if file.name == "experimental_diag_profil.lua":
            continue
        shutil.move(file, folder / "diagorig" / file.name)
        file.write_text(GADGET_TIMING_WRAPPER.replace("@NAME@", file.name), encoding="utf-8")


def prepare_production_stock(game):
    defs = game / "gamedata/defs.lua"
    # Isolate spending from income while retaining each native cost, factory and build speed.
    defs.write_text("local source = (function()\n" + defs.read_text(encoding="utf-8") + """
end)()
local mineral = {ekstraktor_besi = true, konverter_besi = true, konverter_besi_f2 = true}
for _, def in pairs(source.unitdefs) do
    def.metalMake, def.metalUse, def.makesMetal, def.extractsMetal = 0, 0, 0, 0
    local options = def.buildOptions or {}
    for index = #options, 1, -1 do
        if mineral[options[index]] then table.remove(options, index) end
    end
end
for _, feature in pairs(source.featuredefs) do feature.metal = 0 end
return source
""", encoding="utf-8")
    (game / "LuaRules/Gadgets/experimental_production_stock.lua").write_text(f"""
function gadget:GetInfo() return {{name="Production Test Stock", layer=2, enabled=true}} end
if not gadgetHandler:IsSyncedCode() then return end

function gadget:GameStart()
    Spring.SetTeamResource(0, "metal", {PRODUCTION_IRON})
    Spring.SetTeamResource(0, "energy", {PRODUCTION_ENERGY})
end
""", encoding="utf-8")


def prepare_parade(game, keys):
    # Check-only: spawn the listed kinds for team 0 beside its first unit and drive them back and forth.
    names = ", ".join(f'"{k}"' for k in keys.split(",") if k)
    (game / "LuaRules/Gadgets/experimental_parade.lua").write_text("""
function gadget:GetInfo() return {name="Parade Test", layer=3, enabled=true} end
if not gadgetHandler:IsSyncedCode() then return end
local sp, keys, row, flip, spawned = Spring, {""" + names + """}, {}, 1, false
function gadget:GameFrame(frame)
    if not spawned and frame >= 30 and frame % 15 == 0 then
        local first = sp.GetTeamUnits(0)[1]
        if not first then return end
        spawned = frame
        local x0, _, z0 = sp.GetUnitPosition(first)
        for i, key in ipairs(keys) do
            local x, z = x0 - 160, z0 - 200 + i * 48
            local id = UnitDefNames[key] and sp.CreateUnit(key, x, sp.GetGroundHeight(x, z), z, 1, 0)
            sp.Echo("PARADE " .. key .. " at " .. math.floor(x) .. "," .. math.floor(z) .. " -> " .. tostring(id))
            if id then
                row[#row + 1] = {id = id, x = x, z = z}
                sp.GiveOrderToUnit(id, CMD.FIRE_STATE, {0}, 0)
            end
        end
    end
    if spawned and frame > spawned + 30 and frame % 240 == 45 then
        flip = -flip
        for _, u in ipairs(row) do
            if sp.ValidUnitID(u.id) then
                local x = u.x + (flip > 0 and 0 or -150)
                sp.GiveOrderToUnit(u.id, CMD.MOVE, {x, sp.GetGroundHeight(x, u.z + 20 * flip), u.z + 20 * flip}, 0)
            end
        end
    end
end
""", encoding="utf-8")


def road_rules(game):
    """How ground units share the road (user 2026-12-22: "sesama unit kadang rebutan jalan jadi mereka ngadu", "tank bisa
    di geser sama infantry harusnya infantry menghindari tank", and AI squads "melambat karna ngikutin unit paling
    lambat").
    1. The forked engine's road rules (recoil-fork/patch/ExperimentalTraffic.inl) are switched on. The official engine
       ignores the key; there the Lua right-of-way gadget (recoil_mengalah.lua) stays on duty.
    2. The engine shares a push out by mass, and mass was the iron cost: a squad (240) shoved a light tank (120). Squads
       and man-sized units now weigh 2. Crush resistance used to follow the mass, so it is written out.
    3. Vehicles and robots steer while they drive, and slow down only for a turn of more than 45 degrees.
    4. AI squads drive at their own speed and close up near the enemy (recoil_gerak_regu.lua)."""
    rules = game / "gamedata/modrules.lua"
    code = rules.read_text(encoding="utf-8-sig")
    assert code.count("    movement = {\n") == 1, "modrules.lua changed in v3"
    rules.write_text(code.replace("    movement = {\n", "    movement = {\n        experimentalTraffic = true,\n", 1), encoding="utf-8")
    defs = game / "gamedata/defs.lua"
    code = defs.read_text(encoding="utf-8-sig").rstrip()
    assert code.endswith("return source"), "defs.lua changed in v3 (road rules)"
    defs.write_text(code[:-len("return source")] + """for _, unit in pairs(source.unitdefs or {}) do
    if (unit.speed or 0) > 0 then
        local custom = unit.customparams or {}
        if custom.regu or custom.solo_infantry or ((unit.footprintx or 1) <= 1 and (unit.footprintz or 1) <= 1) then
            unit.mass, unit.crushresistance = 2, 1000
        end
        unit.turninplaceanglelimit = 45
    end
end
return source
""", encoding="utf-8")
    squad = game / "LuaRules/ai/gerak_regu.lua"
    code = squad.read_text(encoding="utf-8-sig")
    start, end = code.find("    -- Simpan batas asli."), code.find("    function o.laporan()")
    assert 0 < start < end and code.count("local function GerakBaru(panas)") == 1, "gerak_regu.lua changed in v3"
    code = code[:start] + (PROJECT / "Tools/recoil_gerak_regu.lua").read_text(encoding="utf-8") + "\n" + code[end:]
    squad.write_text(code.replace("local function GerakBaru(panas)", "local function GerakBaru(panas, artileri)"), encoding="utf-8")
    front = game / "LuaRules/ai/garis_depan.lua"
    code = front.read_text(encoding="utf-8")
    assert code.count("GerakBaru(panas)") == 1, "garis_depan.lua changed in v3 (road rules)"
    front.write_text(code.replace("GerakBaru(panas)", "GerakBaru(panas, c.artileriSet)"), encoding="utf-8")


def artillery_arc_fixes(game):
    """Every artillery shell flies its arc and leaves along the barrel (user 2026-12-22: "pelurunya ga kinetik ...
    tidak sesuai elevasi laras"; seen in 4v4, where many guns share one target).
    1. A target that died or vanished in the very frame of the shot left the shell on the engine's flat path (4 m high
       over 176 m). It now flies to the spot the gun last aimed at.
    2. The barrel pitch was relative to the hull, so on a slope the barrel was off the shell's path by the hull's tilt.
    3. The engine checks for friends along its own flat path, not along the arc. One ally on that line kept the gun
       from firing: it drove up to the target and fired almost level. Shells pass through allies anyway
       (collidefriendly = false in fraksi1.lua), so arc weapons skip the check.
    4. The same with houses (2026-12-30): the forked engine looks for them on the way the shell takes, and is told here how
       steep that is. Before, 33 of 42 guns drove up to 80 m closer instead of firing over the roof in front of them."""
    lob = (game / "gamedata/lontar.lua").read_text(encoding="utf-8-sig")
    assert "jarakMin = 240" in lob and "math.rad(25 + 30 * math.max(0, math.min(1, (jarak - lontar.jarakMin) / 720)))" in lob, \
        "lontar.lua changed in v3: solids_lob below has to follow it"
    defs = game / "gamedata/defs.lua"
    code = defs.read_text(encoding="utf-8-sig").rstrip()
    assert code.endswith("return source"), "defs.lua changed in v3 (artillery arc)"
    defs.write_text(code[:-len("return source")] + """local function busur(weapon)
    local c = weapon.customparams or {}
    if c.lintasan_artileri ~= "1" then return end
    weapon.avoidfriendly = false
    c.solids_lob = c.sudut_tetap and (c.sudut_tetap .. " " .. c.sudut_tetap .. " 0 1") or "25 55 240 960"      -- lontar.sudut
end
for _, unit in pairs(source.unitdefs or {}) do
    for _, weapon in pairs(unit.weapondefs or {}) do busur(weapon) end
end
for _, weapon in pairs(source.weapondefs or {}) do busur(weapon) end
return source
""", encoding="utf-8")
    for path, changes in (
        ("gamedata/lontar.lua", ((
            "function lontar.target(unit, weapon)\n",
            "-- The last spot each gun aimed at: unit -> {x, y, z}, shared by the unit scripts and lintasan_meriam.lua.\n"
            "-- The Unity bridge (LuaUI) includes this file too and has no GG.\n"
            "local bersama = GG or {}\n"
            "bersama.LontarTerakhir = bersama.LontarTerakhir or {}\n"
            "local terakhir = bersama.LontarTerakhir\n\n"
            "local cari\n"
            "function lontar.target(unit, weapon)\n"
            "    local x, y, z = cari(unit, weapon)\n"
            "    if x and weapon == 1 then\n"
            "        local t = terakhir[unit]\n"
            "        if t then t[1], t[2], t[3] = x, y, z else terakhir[unit] = {x, y, z} end\n"
            "    end\n"
            "    return x, y, z\n"
            "end\n\n"
            "function cari(unit, weapon)\n"),)),
        ("LuaRules/Gadgets/lintasan_meriam.lua", (
            ("        if not tx then return end\n        local x, y, z = sp.GetProjectilePosition(id)\n",
             "        if not tx then\n"
             "            local t = GG.LontarTerakhir[owner]\n"
             "            if not t then return end\n"
             "            tx, ty, tz = t[1], t[2], t[3]\n"
             "        end\n"
             "        local x, y, z = sp.GetProjectilePosition(id)\n"),
            ("\nfunction gadget:UnitDestroyed(unit) kunci[unit] = nil end\n",
             "\nfunction gadget:UnitDestroyed(unit) kunci[unit], GG.LontarTerakhir[unit] = nil, nil end\n"))),
        ("scripts/unit_fraksi1.lua", (
            ("function script.AimWeapon(weapon, heading, pitch)\n",
             "-- Turret heading and barrel pitch relative to the tilted hull, so the barrel points along the shell's arc.\n"
             "local function bidikLereng(heading, pitch)\n"
             "    local tx, _, tz = lontar.target(unitID, 1)\n"
             "    local x, _, z = sp.GetUnitPosition(unitID)\n"
             "    local f, u = sp.GetUnitVectors(unitID)\n"
             "    if not tx or not f then return heading, pitch end\n"
             "    local dx, dz = tx - x, tz - z\n"
             "    local d = math.sqrt(dx * dx + dz * dz)\n"
             "    if d < 1 then return heading, pitch end\n"
             "    local c, wy = math.cos(pitch), math.sin(pitch)\n"
             "    local wx, wz = dx / d * c, dz / d * c\n"
             "    local rx, ry, rz = u[2] * f[3] - u[3] * f[2], u[3] * f[1] - u[1] * f[3], u[1] * f[2] - u[2] * f[1]\n"
             "    local side, front = wx * rx + wy * ry + wz * rz, wx * f[1] + wy * f[2] + wz * f[3]\n"
             "    local lift = wx * u[1] + wy * u[2] + wz * u[3]\n"
             "    return math.atan2(side, front), math.asin(math.max(-1, math.min(1, lift)))\n"
             "end\n\n"
             "function script.AimWeapon(weapon, heading, pitch)\n"),
            ("        pitch = lontar.sudut(range)\n",
             "        pitch = lontar.sudut(range)\n"
             "        heading, elevasi = bidikLereng(heading, pitch)\n"),
            ("    if tembakSaatDiam and masihBergerak() then return false end\n    if distant then\n",
             "    if tembakSaatDiam and masihBergerak() then return false end\n    local elevasi\n    if distant then\n"),
            ("elevasiLaras(math.max(min, math.min(max, pitch)))", "elevasiLaras(math.max(min, math.min(max, elevasi or pitch)))"))),
    ):
        file = game / path
        code = file.read_text(encoding="utf-8-sig")
        for old, new in changes:
            assert code.count(old) == 1, f"{path} changed in v3 (artillery arc): {old[:50]!r}"
            code = code.replace(old, new, 1)
        file.write_text(code, encoding="utf-8")


def prepare_sandbox(game):
    """Sandbox mode (user 2026-12-09: "gua bisa spawn apapun di mode sandbox"). Active only with modoption
    sandbox=1. The Unity HUD sends SPAWN defId team x z count / REMOVE ids / CLEAR team through LuaUI
    (Spring.SendLuaRulesMsg "sandbox|VERB|args"); this synced gadget creates finished units (buildings snapped to the
    build grid) and removes units without explosion or wreck. Every team gets full iron and energy each second."""
    (game / "LuaRules/Gadgets/experimental_sandbox.lua").write_text("""
function gadget:GetInfo() return {name="Sandbox", layer=0, enabled=true} end
if (Spring.GetModOptions() or {}).sandbox ~= "1" then return end
if not gadgetHandler:IsSyncedCode() then return end
local sp = Spring
local gaia = sp.GetGaiaTeamID()

local function spawn(rest)
    local def, team, x, z, count = rest:match("^(%d+) (%d+) ([%d.]+) ([%d.]+) (%d+)$")
    def, team, x, z, count = tonumber(def), tonumber(team), tonumber(x), tonumber(z), tonumber(count)
    local ud = def and UnitDefs[def]
    if not ud or not team or team == gaia or not sp.GetTeamInfo(team, false) then return end
    count = math.max(1, math.min(20, count))
    local spacing = math.max(ud.xsize, ud.zsize) * 8 + 16
    local cols = math.ceil(math.sqrt(count))
    local rows = math.ceil(count / cols)
    local facing = team % 2 == 0 and 0 or 2
    for i = 0, count - 1 do
        local px = x + ((i % cols) - (cols - 1) / 2) * spacing
        local pz = z + (math.floor(i / cols) - (rows - 1) / 2) * spacing
        px = math.max(32, math.min(Game.mapSizeX - 32, px))
        pz = math.max(32, math.min(Game.mapSizeZ - 32, pz))
        local py = sp.GetGroundHeight(px, pz)
        if ud.speed == 0 then px, py, pz = sp.Pos2BuildPos(def, px, py, pz, facing) end
        sp.CreateUnit(def, px, py, pz, facing, team)
    end
end

function gadget:RecvLuaMsg(message, player)
    local verb, rest = message:match("^sandbox|(%u+)|(.*)$")
    if verb == "SPAWN" then
        spawn(rest)
    elseif verb == "REMOVE" then
        for id in rest:gmatch("%d+") do
            id = tonumber(id)
            if sp.ValidUnitID(id) then sp.DestroyUnit(id, false, true) end
        end
    elseif verb == "KILL" then
        -- A real death (explosion, death effect), for effect checks.
        for id in rest:gmatch("%d+") do
            id = tonumber(id)
            if sp.ValidUnitID(id) then sp.DestroyUnit(id, false, false) end
        end
    elseif verb == "CLEAR" then
        -- Every unit of that team except its Command Core (the match ends when a team has none).
        local team = tonumber(rest)
        if not team or team == gaia then return end
        for _, id in ipairs(sp.GetTeamUnits(team) or {}) do
            if not UnitDefs[sp.GetUnitDefID(id)].name:find("inti_komando", 1, true) then sp.DestroyUnit(id, false, true) end
        end
    end
end

function gadget:GameFrame(frame)
    if frame % 30 ~= 0 then return end
    for _, team in ipairs(sp.GetTeamList()) do
        if team ~= gaia then
            sp.SetTeamResource(team, "ms", 100000)
            sp.SetTeamResource(team, "es", 100000)
            sp.SetTeamResource(team, "m", 100000)
            sp.SetTeamResource(team, "e", 100000)
        end
    end
end
""", encoding="utf-8")


def prepare_slope_walk(game, keys):
    """Slope test scenario (user 2026-12-09: "buatin aja di menu skirmish skenario uji nanjak"). Active only when the
    match has modoption ujinanjak=1 (Skirmish menu: SLOPE TEST, editor and release). Finds the biggest walkable
    climb on the map (straight line 40-150 m, every 4 m step under 25 deg; the movedef allows 28; nearer the base
    wins ties), spawns two of each listed kind for team 0 at its foot and walks them up and down it whenever
    they are idle. Unity points the camera at the first one. The player's own orders win; once idle they resume. Fire is on hold."""
    names = ", ".join(f'"{k}"' for k in keys.replace(chr(10), ",").split(",") if k.strip())
    (game / "LuaRules/Gadgets/experimental_nanjak.lua").write_text("""
function gadget:GetInfo() return {name="Slope Walk Test", layer=3, enabled=true} end
if not gadgetHandler:IsSyncedCode() then return end
if (Spring.GetModOptions() or {}).ujinanjak ~= "1" then return end
local sp, keys, walkers, spawned = Spring, {""" + names + """}, {}, false
local A, B
local function h(x, z) return sp.GetGroundHeight(x, z) end
local function walkable(ax, az, bx, bz)
    local d = math.sqrt((bx - ax)^2 + (bz - az)^2)
    local n = math.max(1, math.floor(d / 32))
    local px, pz, ph = ax, az, h(ax, az)
    for i = 1, n do
        local x, z = ax + (bx - ax) * i / n, az + (bz - az) * i / n
        local y = h(x, z)
        if math.abs(y - ph) > math.tan(math.rad(25)) * (d / n) then return false end
        if x < 64 or z < 64 or x > Game.mapSizeX - 64 or z > Game.mapSizeZ - 64 then return false end
        px, pz, ph = x, z, y
    end
    return true
end
local function choose(x0, z0)
    -- Whole map, 16 m grid: the biggest climb (40-150 m long), slightly preferring climbs near the base.
    local best, bestScore, bestGain = nil, -math.huge, 0
    for ax = 128, Game.mapSizeX - 128, 128 do
        for az = 128, Game.mapSizeZ - 128, 128 do
            local ha = h(ax, az)
            for j = 0, 23 do
                local b = 2 * math.pi * j / 24
                for len = 320, 1200, 220 do
                    local bx, bz = ax + math.cos(b) * len, az + math.sin(b) * len
                    local gain = h(bx, bz) - ha
                    local score = gain - .03 * math.sqrt((ax - x0)^2 + (az - z0)^2)
                    if gain > 0 and score > bestScore and walkable(ax, az, bx, bz) then
                        best, bestScore, bestGain = {ax, az, bx, bz}, score, gain
                    end
                end
            end
        end
    end
    return best, bestGain
end
function gadget:GameFrame(frame)
    if not spawned and frame >= 30 and frame % 15 == 0 then
        local first = sp.GetTeamUnits(0)[1]
        if not first then return end
        spawned = true
        local x0, _, z0 = sp.GetUnitPosition(first)
        local best, gain = choose(x0, z0)
        if not best then sp.Echo("NANJAK no walkable slope found") return end
        A, B = {best[1], best[2]}, {best[3], best[4]}
        sp.Echo(string.format("NANJAK climb %.1f m over %.0f m", gain / 8,
            math.sqrt((B[1] - A[1])^2 + (B[2] - A[2])^2) / 8))
        local n = 0
        for _, key in ipairs(keys) do
            for i = 1, 2 do
                n = n + 1
                local x, z = A[1] + (n - 1.5) * 40, A[2]     -- at the foot (Unity moves the camera there)
                local id = UnitDefNames[key] and sp.CreateUnit(key, x, h(x, z), z, 0, 0)
                if id then
                    sp.GiveOrderToUnit(id, CMD.FIRE_STATE, {0}, 0)
                    walkers[#walkers + 1] = {id = id, up = false, dx = (n - 1.5) * 40}
                end
            end
        end
    end
    if A and frame % 30 == 0 then
        for _, w in ipairs(walkers) do
            if sp.ValidUnitID(w.id) and sp.GetUnitCommandCount(w.id) == 0 then
                local p = w.up and B or A
                local x, z = p[1] + w.dx, p[2]
                sp.GiveOrderToUnit(w.id, CMD.MOVE, {x, h(x, z), z}, 0)
                w.up = not w.up
            end
        end
    end
end
""", encoding="utf-8")


def prepare_fire_test(game):
    # Ten Team 1 Light Tanks drive back and forth beside a row of passive, very durable targets,
    # so turrets keep traversing sideways and firing while the hull moves. No AI orders.
    (game / "LuaRules/Gadgets/experimental_fire_test.lua").write_text("""
function gadget:GetInfo() return {name="Light Tank Fire Test", layer=3, enabled=true} end
if not gadgetHandler:IsSyncedCode() then return end
local sp = Spring
local tanks, targets, leg = {}, {}, 0
local X, Z, LANE, GAP = 760, 900, 64, 72

local function order(id, x, z)
    sp.GiveOrderToUnit(id, CMD.MOVE, {x, sp.GetGroundHeight(x, z), z}, 0)
end

function gadget:GameFrame(frame)
    if frame == 9 then
        local def = UnitDefNames.tank_ringan_f2
        local range = (def.weapons[1] and WeaponDefs[def.weapons[1].weaponDef].range) or 400
        local tx = X + math.floor(range * .7)
        for i = 0, 9 do
            local x, z = X + (i % 2) * LANE, Z + i * GAP
            local id = sp.CreateUnit("tank_ringan_f2", x, sp.GetGroundHeight(x, z), z, 2, 0)
            if id then
                tanks[#tanks + 1] = {id = id, x = x}
                sp.GiveOrderToUnit(id, CMD.FIRE_STATE, {2}, 0)
                sp.GiveOrderToUnit(id, CMD.MOVE_STATE, {0}, 0)
            end
            local tz = Z + i * GAP + 36
            local target = sp.CreateUnit("tank_ringan_f2", tx, sp.GetGroundHeight(tx, tz), tz, 3, 1)
            if target then
                targets[#targets + 1] = target
                sp.SetUnitMaxHealth(target, 1e7)
                sp.SetUnitHealth(target, 1e7)
                sp.GiveOrderToUnit(target, CMD.FIRE_STATE, {0}, 0)
                sp.GiveOrderToUnit(target, CMD.MOVE_STATE, {0}, 0)
            end
        end
    elseif frame > 9 and frame % 360 == 30 then
        -- Every 12 s: drive 60 m north, then back south, parallel to the target row.
        leg = 1 - leg
        for i, t in ipairs(tanks) do
            if sp.ValidUnitID(t.id) then order(t.id, t.x, Z + (i - 1) * GAP + leg * 480) end
        end
    end
    if frame % 90 == 0 then
        for _, id in ipairs(targets) do
            if sp.ValidUnitID(id) then sp.SetUnitHealth(id, 1e7) end
        end
    end
end
""", encoding="utf-8")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("port", type=int)
    parser.add_argument("token")
    parser.add_argument("--closed", action="store_true")
    parser.add_argument("--faction2", action="store_true")
    parser.add_argument("--production-test", action="store_true")
    parser.add_argument("--fire-test", action="store_true")
    parser.add_argument("--spectator", action="store_true")
    parser.add_argument("--players", type=int, choices=(2, 4, 6, 8), default=2)
    parser.add_argument("--sandbox", action="store_true", help="sandbox: spawn any unit, no opponent AI")
    parser.add_argument("--slope-test", action="store_true", help="slope test scenario (Riot Robot F2, Artillery Robot F1)")
    parser.add_argument("--factions", default=None, help="one digit per team, 1 or 2, e.g. 12")
    parser.add_argument("--map", default="galangan",
                        help="galangan, or any folder in Assets/Resources/PathTest with a Map.json")
    args = parser.parse_args()
    if args.map != "galangan" and (not args.map.isalnum() or not (ASSETS / args.map / "Map.json").is_file()):
        parser.error(f"Unknown map {args.map}")
    map_config = {} if args.map == "galangan" else json.loads((ASSETS / args.map / "Map.json").read_text(encoding="utf-8"))
    skirmish = args.map in ("galangan", "puncak") or map_config.get("editor", False)
    if not 1024 <= args.port <= 65535 or len(args.token) != 32 or any(c not in "0123456789abcdef" for c in args.token):
        parser.error("A valid loopback port and session token are required")
    if args.map != "galangan" and args.closed:
        parser.error("Only Galangan Runtuh has a gate")
    if args.faction2 and not skirmish:
        parser.error("Faction II skirmish requires Galangan Runtuh, Puncak Hijau or a map-editor map")
    if args.production_test and not args.faction2:
        parser.error("The production test requires Faction II")
    if args.fire_test and not args.faction2:
        parser.error("The fire test requires Faction II")
    if args.spectator and (not args.faction2 or args.production_test or args.fire_test):
        parser.error("Spectator mode requires the full Faction II skirmish")
    if args.players > 2 and (not args.faction2 or len(map_config.get("starts", [])) < args.players
                             or args.production_test or args.fire_test):
        parser.error(f"{args.players // 2}v{args.players // 2} requires the Faction II skirmish on a map with {args.players} starts")
    if args.factions is not None and (len(args.factions) != args.players or set(args.factions) - {"1", "2"}):
        parser.error("--factions needs one digit (1 or 2) per team")
    prepare(args.port, args.token, args.closed, args.map, args.faction2, args.production_test, args.fire_test, args.spectator,
            args.players, args.factions, args.slope_test, args.sandbox)
