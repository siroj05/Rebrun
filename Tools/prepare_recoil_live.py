"""Prepare an isolated Recoil game for live orders from the Unity path test."""
import argparse
import os
import hashlib
import json
import shutil
import time

from test_recoil_paths import (
    ASSETS, PROJECT, V3, WORK, compile_map, map_dimensions, package_map, setup,
    start_positions,
)


PRODUCTION_IRON = 6000
PRODUCTION_ENERGY = 24000


def stage(key):
    # Read by Unity (RecoilMoveSession) for the loading screen.
    print("STAGE " + key, flush=True)


def terrain_signature(config, ground):
    # Only what compile_map reads: heights, size, blockers and the ground image. Titles, flora,
    # starts and deposits can change without the ~1.5 min Recoil map compile.
    digest = hashlib.sha1()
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
        signature_file.write_text(signature, encoding="ascii")
    elif not (compiler / "galangan.smf").is_file():
        stage("compile")
        compiler = compile_map(config)
    stage("package")
    map_name = package_map(compiler, scratch, config, closed, config.get("title", "Wadi Merah") + " QTPFS" if desert else None)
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


def prepare_marksman_f2(game, defs_code):
    """Marksman Robot F2 (sniper), only in experimental. Model, textures and build picture come from
    Tools/recoil_units/robot_skirmisher_f2 (blender-assets/fraksi-2/robot-marksman-f2). Piece names match the
    F1 Marksman, so it uses the same unit script and a copy of its rig. Returns defs.lua with the unit added."""
    source = PROJECT / "Tools/recoil_units/robot_skirmisher_f2"
    for folder in ("objects3d", "unittextures", "unitpics"):
        for file in (source / folder).iterdir():
            shutil.copy2(file, game / folder / file.name)
    shutil.copy2(game / "gamedata/robot_skirmisher-rig.lua", game / "gamedata/robot_skirmisher_f2-rig.lua")
    anchor = 'table.insert(units.pabrik_robot.buildOptions, "robot_skirmisher")\n'
    assert anchor in defs_code, "defs.lua changed in v3"
    return defs_code.replace(anchor, anchor + """
-- Experimental: Marksman Robot F2, the sniper version of the F1 Marksman (user 2026-12-09: "gua pilih stat B").
-- Outranges its own sight (48 m), so shots past 48 m need a spotter. Slower and more fragile than the F1 Marksman.
do
    local function salin(t)
        if type(t) ~= "table" then return t end
        local hasil = {}
        for k, v in pairs(t) do hasil[k] = salin(v) end
        return hasil
    end
    local def = salin(units.robot_skirmisher)
    def.name, def.description = "Marksman Robot", "Long-range sniper. Needs a spotter beyond 48 m"
    def.objectname, def.buildpic = "robot-skirmisher-f2.glb", "robot-skirmisher-f2.png"
    def.health, def.speed = 140, 3.0 * 8
    def.customparams.dasar, def.customparams.fraksi = "robot_skirmisher", "2"
    def.weapons[1].name = "rts_robot_skirmisher_f2"
    units.robot_skirmisher_f2 = def
    local weapon = salin(weapons.rts_robot_skirmisher)
    weapon.name, weapon.range, weapon.reloadtime, weapon.weaponVelocity = "Long Coil Rifle", 60 * 8, 5, 200 * 8
    weapon.damage = {default = 160, berat = 160 * .8, bangunan = 160 * .6}
    weapons.rts_robot_skirmisher_f2 = weapon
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
    source = PROJECT / "Tools/recoil_units/robot_artileri_f2"
    for folder in ("objects3d", "unittextures", "unitpics"):
        for file in (source / folder).iterdir():
            shutil.copy2(file, game / folder / file.name)
    # F2: the rocket pods (laras) tilt up to aim; no barrel kick, just a short shove per rocket.
    (game / "gamedata/robot_artileri_f2-rig.lua").write_text(ARTILLERY_ROBOT_RIG.replace(
        "jarak = 2.4, pulih = 5", "jarak = .5, pulih = 8").replace("Artillery Robot F1", "Rocket Artillery Robot F2")
        .replace("fraksi-1/robot-artileri-f1", "fraksi-2/robot-artileri-f2"), encoding="utf-8")
    # Its own minimum range (15 m) in place of the shared 30 m: the unit script's aim and the arc gadget's target check.
    for path, old, new in (
        ("scripts/unit_fraksi1.lua", "    if distant and jarak < lontar.jarakMin then return end\n",
         "    if distant and jarak < (tonumber(WeaponDefs[def.weapons[weapon].weaponDef].customParams.jarak_min)"
         " or lontar.jarakMin) then return end\n"),
        ("LuaRules/Gadgets/lintasan_meriam.lua",
         "    return x ~= nil and tx ~= nil and (tx - x)^2 + (tz - z)^2 >= lontar.jarakMin^2, priority\n",
         "    local min = tonumber(WeaponDefs[weapon].customParams.jarak_min) or lontar.jarakMin\n"
         "    return x ~= nil and tx ~= nil and (tx - x)^2 + (tz - z)^2 >= min^2, priority\n"),
        # F2 lobber whose base has no entry in rig_fraksi1 (Rocket Artillery Robot): keep its own rig's fire limits
        # instead of the +-10 deg fallback for direct-fire tanks, or it never fires.
        ("scripts/unit_fraksi1.lua",
         "if dasarNama and not tembakSaatDiam then batasTembak = rigF1[dasarNama] or {min = -10, max = 10} end\n",
         "if dasarNama and not tembakSaatDiam then batasTembak = rigF1[dasarNama] or (distant and rig) or {min = -10, max = 10} end\n"),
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
-- Out-ranges every T1 robot but cannot hit anything closer than 15 m, and sees only 40 m, so it needs spotters.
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

    -- Faction II version: Rocket Artillery Robot (model blender-assets/fraksi-2/robot-artileri-f2, Gemini 2026-12-09).
    -- Mirror of the F1 mortar (same range, cost and damage per second), different rhythm: a salvo of 8 small
    -- rockets that scatter over 2 m every 9 s. Walks at the Blender demo speed, so Unity plays the demo walk 1:1.
    local f2 = salin(def)
    f2.name, f2.description = "Rocket Artillery Robot", "Walking rocket battery. Salvo of 8. Minimum range: 15 m"
    f2.objectname, f2.buildpic = "robot-artileri-f2.glb", "robot-artileri-f2.png"
    f2.health, f2.speed = 280, 1.46 * elmo
    f2.footprintx, f2.footprintz, f2.movementclass = 3, 3, "robot_artileri_f2"
    f2.collisionvolumescales, f2.collisionvolumeoffsets = "22 22 22", "0 11 0"
    f2.customparams = {duduki = "1", turret_speed = "80", lontar = "1", ganti_moncong = "tembak",
        dasar = "robot_artileri", fraksi = "2"}
    f2.weapons = {{name = "rts_robot_artileri_f2", onlytargetcategory = "DARAT", mainDir = "0 0 1", maxAngleDif = 360}}
    units.robot_artileri_f2 = f2
    local salvo = salin(weapon)
    salvo.name, salvo.reloadtime, salvo.burst, salvo.burstrate = "Rocket Salvo", 9, 8, .15
    salvo.damage = {default = 22, berat = 18, bangunan = 22}
    salvo.areaofeffect = 4 * elmo
    salvo.craterareaofeffect, salvo.cratermult = 14, 2
    salvo.model = "fx-tracer-roket-kecil.glb"
    salvo.customparams.fx_jejak = "roket_kecil"
    salvo.customparams.skala_benturan = ".6"
    salvo.customparams.volume_tembak, salvo.customparams.volume_bentur = 4, 3
    salvo.customparams.sebaran = tostring(2 * elmo)
    weapons.rts_robot_artileri_f2 = salvo
    movement[#movement + 1] = {name = "robot_artileri_f2", footprintx = 3, footprintz = 3, speedmodclass = 1,
        maxslope = 28, maxwaterdepth = 0}
    table.insert(units.pabrik_robot_f2.buildOptions, "robot_artileri_f2")
    padananF2.robot_artileri_f2 = "robot_artileri"
    table.insert(fraksi.armor.ringan, "robot_artileri_f2")
end
""", 1)


RAIDER_ROBOT_RIG = """-- Rig Raider Robot (experimental). Models: blender-assets/fraksi-1/robot-raider-f1 and fraksi-2/robot-raider-f2
-- (Gemini, 2026-12-09/10). Four legs, walked by Unity's RobotGait. Recoil turns the body (badan) and tilts the twin gun (laras).
return {
    min = -10, max = 25, roda = {kiri = {}, kanan = {}}, track = {},
    putar_badan = {bagian = "badan", min_deg = -180, max_deg = 180},
    recoil = {piece = "laras", jarak = .6, pulih = 10},
}
"""


def prepare_raider_robot(game, defs_code):
    """Raider Robot for both factions, only in experimental. F2 first (user 2026-12-10: "iya boleh, lanjut" to Claude's
    stats), then F1 with its own model (user 2026-12-10: "integrasikan ke game"); F1 is robot_raider and the F2 unit is its
    counterpart (dasar), same stats. Fast four-legged raider with a twin autocannon: 6-round burst alternating barrels,
    bonus against economy buildings. No wreck (no -bangkai.glb). Models, textures and build pictures come from
    Tools/recoil_units/robot_raider and robot_raider_f2. Returns defs.lua with the units added."""
    for unit in ("robot_raider", "robot_raider_f2"):
        source = PROJECT / "Tools/recoil_units" / unit
        for folder in ("objects3d", "unittextures", "unitpics"):
            for file in (source / folder).iterdir():
                shutil.copy2(file, game / folder / file.name)
        (game / f"gamedata/{unit}-rig.lua").write_text(RAIDER_ROBOT_RIG, encoding="utf-8")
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
-- Experimental: Raider Robot F1 and F2 (user 2026-12-10). Cheaper and a little weaker than the Light Tank (DPS 22.5 vs
-- 27), walks at the Blender demo speed (6 m/s) so Unity plays the demo walk 1:1. Both factions share the stats.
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

    local f2 = salin(def)
    f2.objectname, f2.buildpic = "robot-raider-f2.glb", "robot-raider-f2.png"
    f2.movementclass = "robot_raider_f2"
    f2.customparams.dasar, f2.customparams.fraksi = "robot_raider", "2"
    f2.weapons[1].name = "rts_robot_raider_f2"
    units.robot_raider_f2 = f2
    weapons.rts_robot_raider_f2 = salin(weapon)
    movement[#movement + 1] = {name = "robot_raider_f2", footprintx = 2, footprintz = 2, speedmodclass = 1,
        maxslope = 28, maxwaterdepth = 0}
    table.insert(units.pabrik_robot_f2.buildOptions, "robot_raider_f2")
    padananF2.robot_raider_f2 = "robot_raider"
    table.insert(fraksi.armor.ringan, "robot_raider_f2")
end
""", 1)


def raider_robot_ai_patches():
    """AI production of the Raider Robot; F.versi gives each faction its own version.
    Same shape as the Light Tank weight (BARb "raider"): more early, less late, a little more per visible light enemy."""
    return [("""    {nama = "robot_infanteri", dasar = 2, lawanBerat = 0, lawanRingan = .3},
""", """    {nama = "robot_raider", dasar = 1.2, ekonomi = {1.35, 1, .8}, lawanBerat = 0, lawanRingan = .25},
    {nama = "robot_infanteri", dasar = 2, lawanBerat = 0, lawanRingan = .3},
""")]


def artillery_robot_ai_patches():
    """AI production of the Artillery Robot, BARb "artillery" role: small routine weight, more per visible enemy
    defence tower, hard limit 10, and at most 20 % of the army's iron (BARb max_percent .20). Each faction builds its own version (F2: Rocket Artillery Robot)."""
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
    defs_code = prepare_marksman_f2(game, defs.read_text(encoding="utf-8-sig"))
    defs_code = prepare_artillery_robot(game, defs_code)
    defs_code = prepare_raider_robot(game, defs_code)
    defs.write_text("local source = (function()\n" + defs_code + """
end)()
for key, unit in pairs(source.unitdefs) do
    if key:match("_f2$") then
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
end
return source
""", encoding="utf-8")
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
    awal = {{{awal_lua}}},
}}
""", encoding="utf-8")
    # AI build order: the robot factory (250 iron) first, the vehicle factory after the first extractor and pump.
    # v3 built the robot factory only after three extractors, so robots arrived late in every match.
    ai = game / "LuaRules/Gadgets/lawan_skenario.lua"
    ai_code = ai.read_text(encoding="utf-8-sig")
    v3_order = """    {unit = "pabrik_kendaraan", jumlah = 1},
    {unit = "ekstraktor_besi", jumlah = 1},
    {unit = "pompa_minyak", jumlah = 1},
    {unit = "ekstraktor_besi", jumlah = 3},
    {unit = "pabrik_robot", jumlah = 1},
"""
    robot_first = """    {unit = "pabrik_robot", jumlah = 1},
    {unit = "ekstraktor_besi", jumlah = 1},
    {unit = "pompa_minyak", jumlah = 1},
    {unit = "pabrik_kendaraan", jumlah = 1},
    {unit = "ekstraktor_besi", jumlah = 3},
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
    patches = [(v3_order, robot_first), (v3_assist, assist_either)] + marksman_ai_patches() + artillery_robot_ai_patches() + raider_robot_ai_patches()
    for old, new in patches:
        assert ai_code.count(old) == 1, f"lawan_skenario.lua changed in v3: {old[:60]!r}"
        ai_code = ai_code.replace(old, new, 1)
    ai.write_text(ai_code, encoding="utf-8")
    shutil.copy2(PROJECT / "Tools/recoil_unity_faction2.lua", game / "LuaUI/main.lua")
    shutil.copy2(PROJECT / "Tools/recoil_unity_hud.lua", game / "LuaUI/experimental_hud.lua")
    shutil.copy2(PROJECT / "Tools/recoil_unity_faction2_fx.lua", game / "LuaRules/Gadgets/experimental_fx.lua")
    # Forward the original effects' synced decisions to Unity, including surface and scale.
    # The installed Recoil game is only read when preparing this isolated copy.
    for name in ("efek_tempur_v2.lua", "efek_benturan_tanah.lua"):
        gadget = game / "LuaRules/Gadgets" / name
        gadget.write_text("""local nativeSend = SendToUnsynced
local function SendToUnsynced(action, ...)
    if GG.ExperimentalCombatEvent then GG.ExperimentalCombatEvent(action, ...) end
    nativeSend(action, ...)
end
""" + gadget.read_text(encoding="utf-8-sig"), encoding="utf-8")
    formation = (game / "LuaUI/formasi.lua").read_text(encoding="utf-8").rstrip()
    assert formation.endswith("return M")
    (game / "LuaUI/experimental_formation.lua").write_text(
        formation[:-len("return M")] + "M.Plan = clickFormation\nreturn M\n", encoding="utf-8")
    (game / "LuaUI/unity_config.lua").write_text(
        f'return {{port={port}, token="{token}", playableZ={depth * 8}, spectator={str(spectator).lower()}}}', encoding="ascii")
    start = (original_game / "gamedata/skenario/bukit-start.txt").read_text(encoding="utf-8")
    start = start.replace("Central Hill 1v1 1.0", map_name).replace("GameStartDelay=1;", "GameStartDelay=0;")
    start = start.replace("skenario=bukit;lawanuji=1;ekonomi=1;",
                          f"skenario={map_key};lawanuji=1;ekonomi=1;fraksi_0=2;fraksi_1=2;tingkat_ai=expert;")
    if players == 4:
        # Teams 0 and 2 (west) against 1 and 3 (east). Every team but the player's runs the scenario AI.
        extra = ("[TEAM2]{TeamLeader=0;AllyTeam=0;RgbColor=0.10 0.80 0.72;}",
                 "[TEAM3]{TeamLeader=0;AllyTeam=1;RgbColor=1 0.56 0.14;}",
                 "[AI2]{Name=Ally AI;ShortName=NullAI;Version=0.1;Team=2;Host=0;}",
                 "[AI3]{Name=Opponent 2;ShortName=NullAI;Version=0.1;Team=3;Host=0;}",
                 "[MODOPTIONS]")
        start = start.replace("[MODOPTIONS]", "\n    ".join(extra), 1)
    if factions:
        # One digit per team: "1" = Faction I, "2" = Faction II. Without it the start file keeps both teams on
        # Faction II, which the release package relies on (RecoilMoveSession.FactionOptions replaces it).
        start = start.replace("fraksi_0=2;fraksi_1=2;",
                              "".join(f"fraksi_{team}={'1' if factions[team:team + 1] == '1' else '2'};" for team in range(players)))
    elif players == 4:
        start = start.replace("fraksi_1=2;", "fraksi_1=2;fraksi_2=2;fraksi_3=2;")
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
    prepare_slope_walk(game, "robot_artileri_f2,robot_artileri")
    if slope_test:
        start = start.replace("ekonomi=1;", "ekonomi=1;ujinanjak=1;", 1)
    # Sandbox (Skirmish menu: SANDBOX): always installed, active only with modoption sandbox=1. No opponent AI.
    prepare_sandbox(game)
    if sandbox:
        start = start.replace("lawanuji=1;", "lawanuji=0;sandbox=1;", 1)
    (scratch / "start.txt").write_text(start, encoding="ascii")
    (scratch / "bridge.cfg").write_text(
        f"TextureMemPoolSize = 1536\nLuaSocketEnabled = 1\nTCPAllowConnect = 127.0.0.1:{port}\n"
        "TCPAllowListen = \nUDPAllowConnect = \nUDPAllowListen = \n", encoding="ascii")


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
    parser.add_argument("--players", type=int, choices=(2, 4), default=2)
    parser.add_argument("--sandbox", action="store_true", help="sandbox: spawn any unit, no opponent AI")
    parser.add_argument("--slope-test", action="store_true", help="slope test scenario (Rocket Artillery Robot F2)")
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
    if args.players == 4 and (not args.faction2 or len(map_config.get("starts", [])) < 4
                              or args.production_test or args.fire_test):
        parser.error("2v2 requires the Faction II skirmish on a map with four starts")
    if args.factions is not None and (len(args.factions) != args.players or set(args.factions) - {"1", "2"}):
        parser.error("--factions needs one digit (1 or 2) per team")
    prepare(args.port, args.token, args.closed, args.map, args.faction2, args.production_test, args.fire_test, args.spectator,
            args.players, args.factions, args.slope_test, args.sandbox)
