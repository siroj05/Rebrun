function gadget:GetInfo()
    return {name = "Unit Limit", desc = "Unit cap per team; a squad counts every trooper", layer = 0, enabled = true}
end

if not gadgetHandler:IsSyncedCode() then return false end

-- Replaces v3's batas_unit.lua (user 2026-12-22: "1 regu itu dihitung jumlah prajuritnya bukan dihitung 1 unit, jadi
-- kalau 1 regu ada 6 ya limitnya jadi 6/500"). The cap is the maxunits modoption. A living squad keeps its full size
-- reserved: fallen troopers come back when it heals at a Command Core.
local sp = Spring
local CAP = tonumber((sp.GetModOptions() or {}).maxunits) or 500
local size, squads = {}, {}
for id, def in pairs(UnitDefs) do
    size[id] = math.max(1, tonumber(def.customParams.regu) or 1)
    if size[id] > 1 then squads[#squads + 1] = id end
end
table.sort(squads)

local function used(team)
    local sum = sp.GetTeamUnitCount(team) or 0
    for i = 1, #squads do
        sum = sum + (size[squads[i]] - 1) * (sp.GetTeamUnitDefCount(team, squads[i]) or 0)
    end
    return sum
end

-- A factory asks first and places the unit moments later (doors, a blocked exit), so its seats are held from the
-- approval until the unit exists; otherwise several factories get the same last seat. Engineers place at once.
local pending = {}  -- factory -> {team, def}

local function reserved(team, except)
    local sum = 0
    for id, order in pairs(pending) do
        if id ~= except and order.team == team then sum = sum + size[order.def] end
    end
    return sum
end

function gadget:AllowUnitCreation(unitDefID, builderID, builderTeam)
    local builder = builderID and UnitDefs[sp.GetUnitDefID(builderID) or -1]
    local factory = builder and builder.isFactory
    if used(builderTeam) + reserved(builderTeam, builderID) + size[unitDefID] <= CAP then
        if factory then pending[builderID] = {team = builderTeam, def = unitDefID} end
        return true, true
    end
    -- A factory waits with its queue intact, like the engine's own limit; an engineer drops the order.
    if factory and pending[builderID] and pending[builderID].def ~= unitDefID then pending[builderID] = nil end
    return false, not factory
end

-- The HUD number (user 2026-12-22: on events, not every second). Always recounted, never added up, so it cannot drift.
-- A destroyed unit holds its seats until the engine removes it (death animation), so its team is recounted then.
local dirty, dying = {}, {}

function gadget:UnitCreated(unitID, unitDefID, team, builderID)
    if builderID then pending[builderID] = nil end
    if dying[unitID] then dirty[dying[unitID]], dying[unitID] = true, nil end  -- the ID was reused
    dirty[team] = true
end

function gadget:UnitDestroyed(unitID, unitDefID, team)
    pending[unitID] = nil
    dying[unitID] = team
end

function gadget:UnitGiven(unitID, unitDefID, newTeam, oldTeam)
    if pending[unitID] then pending[unitID].team = newTeam end
    dirty[newTeam], dirty[oldTeam] = true, true
end

function gadget:Initialize()
    sp.SetGameRulesParam("unit_cap", CAP)  -- HUD "Units 6 / 500"
    for _, team in ipairs(sp.GetTeamList()) do dirty[team] = true end
end

function gadget:GameFrame(frame)
    for id, team in pairs(dying) do
        if not sp.ValidUnitID(id) then dirty[team], dying[id] = true, nil end
    end
    for team in pairs(dirty) do
        sp.SetTeamRulesParam(team, "unit_cap_used", used(team))
        dirty[team] = nil
    end
    if frame % 30 ~= 0 then return end
    for id in pairs(pending) do  -- the order was cancelled
        if (sp.GetFactoryCommandCount(id) or 0) == 0 then pending[id] = nil end
    end
end
