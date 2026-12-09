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
            players=2, factions=None):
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
                         players, factions)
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
                     players=2, factions=None):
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
    patches = [(v3_order, robot_first), (v3_assist, assist_either)] + marksman_ai_patches()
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
            args.players, args.factions)
