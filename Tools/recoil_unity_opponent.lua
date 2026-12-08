-- Only installed in the isolated Recoil match launched by experimental.
function gadget:GetInfo()
    return {name = "Unity Expert opponent", layer = 901, enabled = true}
end
if not gadgetHandler:IsSyncedCode() then return end

local sp = Spring
local Otak = VFS.Include("LuaRules/ai/otak_brutal.lua")
local GarisDepan = VFS.Include("LuaRules/ai/garis_depan.lua")
local profile = VFS.Include("gamedata/profil_ai.lua").expert
local ballistic = VFS.Include("gamedata/lontar.lua")
local riot = UnitDefNames.riot_tank_f2.id
local players = {@PLAYER_SPAWNS@}
local enemyTeam, enemyAllyTeam = 1, 1
local interval = math.max(1, math.floor(profile.interval * Game.gameSpeed))
local tactics, memory
local projectiles = {}
local hadProjectiles = false

function gadget:Initialize()
    Script.SetWatchProjectile(UnitDefs[riot].weapons[1].weaponDef, true)
end

function gadget:GameStart()
    -- Mirror the seeded positions across the playable terrain.
    for _, spot in ipairs(players) do
        local x, z = @PLAYABLE_X@ - spot[1], @PLAYABLE_Z@ - spot[2]
        assert(sp.TestMoveOrder(riot, x, sp.GetGroundHeight(x, z), z, 0, 0, 0, true, false))
        assert(sp.CreateUnit("riot_tank_f2", x, sp.GetGroundHeight(x, z), z, 3, enemyTeam))
    end
    local context = {
        tim = enemyTeam, tingkat = profile, gaya = "seimbang",
        aturan = {mode = "hancur", titik = {}, ladang = {}},
        tempur = {riot}, tempurSet = {[riot] = true}, artileriSet = {},
        armorBerat = {}, lontar = ballistic,
    }
    memory = Otak.baru(context)
    context.otak = memory
    tactics = GarisDepan.baru(context)
    local x, _, z = sp.GetTeamStartPosition(enemyTeam)
    memory.Mulai(enemyAllyTeam, x, z, {-1, 0})
    tactics.Mulai(enemyAllyTeam, x, z)
end

function gadget:ProjectileCreated(id)
    projectiles[id] = true
end

function gadget:ProjectileDestroyed(id)
    projectiles[id] = nil
end

function gadget:GameFrame(frame)
    if frame % 3 == 0 and (next(projectiles) or hadProjectiles) then
        local shots = {}
        for id in pairs(projectiles) do
            local x, y, z = sp.GetProjectilePosition(id)
            local vx, vy, vz = sp.GetProjectileVelocity(id)
            if x and vx then
                shots[#shots + 1] = string.format("%.2f,%.2f,%.2f,%.2f,%.2f,%.2f", x, y, z, vx, vy, vz)
            end
        end
        sp.SetGameRulesParam("unity_shells", table.concat(shots, ";"))
        hadProjectiles = #shots > 0
    end
    if frame < interval or frame % interval ~= 0 then return end
    local army = sp.GetTeamUnits(enemyTeam)
    if #army == 0 or sp.GetTeamUnitCount(0) == 0 then return end
    memory.Amati(frame)
    if frame % (2 * interval) < interval or frame == interval then tactics.Amati(frame) end
    tactics.Perintah(army, frame, memory.BelaBerbobot(nil, frame))
    if frame % (10 * interval) == 0 then
        sp.Echo("UNITY_EXPERT " .. frame .. " " .. tactics.laporan)
    end
end

function gadget:UnitDamaged(unit, def, team, damage, _, _, _, attacker, attackerDef, attackerTeam)
    if not memory or not attackerTeam or attackerTeam == team or damage <= 0 then return end
    memory.Rusak(unit, def, team, damage, attackerDef, attackerTeam)
    if team == enemyTeam then
        tactics.Kontak(unit, sp.GetGameFrame())
    elseif attackerTeam == enemyTeam and attacker then
        tactics.Kontak(attacker, sp.GetGameFrame())
    end
end

function gadget:UnitDestroyed(unit, def, team, _, _, attackerTeam)
    if not memory then return end
    memory.Hancur(unit, def, team, attackerTeam)
    tactics.Hancur(unit)
end
