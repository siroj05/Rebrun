-- Do the AIs use a unit of a Tech 2 factory? In a normal match they get there late and build so few that zero or one is chance
-- (docs/ceklis-aset.md). Here every AI team is given the finished factory, two of @UNIT@ and enough iron from the first minute on, for
-- twelve minutes. The two show whether the AI knows what to do with the unit; the ones it builds itself come after minute seven.
-- how many of @UNIT@ it builds, how often they fire, what they hit, how many are lost, next to the other units of that factory.
-- For every single @UNIT@ also what it did while a visible enemy was in its range: stood or drove, had a target or not, and with which order.
--   python -X utf8 Tools/ceklis/sim.py Tools/ceklis/uji_ai_t2.lua KEY 420 ai
function gadget:GetInfo() return {name = "ceklis ai t2", layer = 998, enabled = true} end
if not gadgetHandler:IsSyncedCode() then
    local n = 0
    function gadget:Update() n = n + 1; if n == 5 or n == 60 then Spring.SendCommands("setmaxspeed 30", "setminspeed 30", "speed 30") end end
    return
end
local sp, GIVE, LAST = Spring, 30 * 60, 30 * 60 * 12
local unit = UnitDefNames["@UNIT@"]
local factory, watched = nil, {}
for id, ud in pairs(UnitDefs) do
    for _, option in ipairs(ud.buildOptions) do if option == unit.id and ud.isImmobile then factory = ud end end
end
for _, option in ipairs(factory.buildOptions) do watched[option] = true end
local shooters = {}
for option in pairs(watched) do
    for _, w in ipairs(UnitDefs[option].weapons) do shooters[w.weaponDef] = option; Script.SetWatchWeapon(w.weaponDef, true) end
end
local teams, count, owner, life = {}, {}, {}, {}
local gun = WeaponDefs[unit.weapons[1].weaponDef]
local near = tonumber(gun.customParams.jarak_min) or 0
local function row(t, d) count[t] = count[t] or {}; local r = count[t][d] or {built = 0, shots = 0, damage = 0, lost = 0}; count[t][d] = r; return r end

-- A free place to stand near the factory.
local function beside(x, z)
    for radius = 220, 800, 50 do
        for turn = 0, 330, 30 do
            local px, pz = x + radius * math.sin(math.rad(turn)), z + radius * math.cos(math.rad(turn))
            local py = sp.GetGroundHeight(px, pz)
            if px > 100 and pz > 100 and px < Game.mapSizeX - 100 and pz < Game.mapSizeZ - 100 and sp.TestMoveOrder(unit.id, px, py, pz, 0, 0, 0, true, true)
                and #sp.GetUnitsInRectangle(px - 50, pz - 50, px + 50, pz + 50) == 0 then return px, py, pz end
        end
    end
end

-- The nearest free place around the team's base, with room in front of the factory.
local function place(t)
    local list = sp.GetTeamUnits(t)
    local x, _, z = sp.GetUnitPosition(list[1])
    for radius = 260, 1400, 60 do
        for turn = 0, 330, 30 do
            local px, pz = x + radius * math.sin(math.rad(turn)), z + radius * math.cos(math.rad(turn))
            px, pz = math.floor(px / 16) * 16, math.floor(pz / 16) * 16
            local py = sp.GetGroundHeight(px, pz)
            if px > 200 and pz > 200 and px < Game.mapSizeX - 200 and pz < Game.mapSizeZ - 200 and sp.TestBuildOrder(factory.id, px, py, pz, 0) == 2
                and #sp.GetUnitsInRectangle(px - 110, pz - 110, px + 110, pz + 200) == 0 then return px, py, pz end
        end
    end
end

function gadget:UnitFinished(u, d, t)
    if watched[d] and teams[t] then row(t, d).built = row(t, d).built + 1; owner[u] = {t, d} end
    if d == unit.id and teams[t] then life[u] = {team = t, born = sp.GetGameFrame(), last = sp.GetGameFrame(), closest = 1e9, seen = 0, stood = 0, aimed = 0, ready = 0, shots = 0, orders = {}} end
end
function gadget:ProjectileCreated(_, u)
    local o = u and owner[u]
    if o then row(o[1], o[2]).shots = row(o[1], o[2]).shots + 1 end
    if u and life[u] then life[u].shots = life[u].shots + 1 end
end
-- Once a second: is there an enemy its side sees in its range, and what is it doing then?
local function look(f)
    for u, l in pairs(life) do
        if sp.ValidUnitID(u) and not sp.GetUnitIsDead(u) then
            l.last = f
            local x, _, z = sp.GetUnitPosition(u)
            local ally, seen = select(6, sp.GetTeamInfo(l.team, false)), false
            for _, e in ipairs(sp.GetUnitsInCylinder(x, z, 2 * gun.range)) do
                if not sp.AreTeamsAllied(sp.GetUnitTeam(e), l.team) and sp.GetUnitTeam(e) ~= sp.GetGaiaTeamID() and sp.IsUnitInLos(e, ally) then
                    local far = sp.GetUnitSeparation(u, e, true)
                    l.closest = math.min(l.closest, far)
                    if far > near and far < gun.range then seen = true end
                end
            end
            if seen then
                l.seen = l.seen + 1
                local _, _, _, speed = sp.GetUnitVelocity(u)
                if speed < .05 then l.stood = l.stood + 1 end
                if (sp.GetUnitWeaponTarget(u, 1) or 0) > 0 then l.aimed = l.aimed + 1 end
                if (sp.GetUnitWeaponState(u, 1, "reloadState") or 0) <= f then l.ready = l.ready + 1 end
                local cmd = sp.GetUnitCurrentCommand(u)
                local name = (cmd and (CMD[cmd] or tostring(cmd)) or "none") .. (speed < .05 and " standing" or " driving")
                l.orders[name] = (l.orders[name] or 0) + 1
            end
        end
    end
end
function gadget:UnitDamaged(_, _, t, dmg, _, _, _, by)
    local o = by and owner[by]
    if o and not sp.AreTeamsAllied(o[1], t) then row(o[1], o[2]).damage = row(o[1], o[2]).damage + dmg end
end
function gadget:UnitDestroyed(u) local o = owner[u]; if o then row(o[1], o[2]).lost = row(o[1], o[2]).lost + 1; owner[u] = nil end end
function gadget:GameFrame(f)
    if f % 30 == 7 then look(f) end
    if f == GIVE then
        for _, t in ipairs(sp.GetTeamList()) do
            if t ~= 0 and t ~= sp.GetGaiaTeamID() then
                local x, y, z = place(t)
                teams[t] = x and true or nil
                sp.Echo(("UJI team %d: %s %s"):format(t, factory.name, x and sp.CreateUnit(factory.id, x, y, z, 0, t) and ("at (%d, %d) m"):format(x / 8, z / 8) or "has no place"))
                for _ = 1, x and 2 or 0 do
                    local ux, uy, uz = beside(x, z)
                    if ux then sp.CreateUnit(unit.id, ux, uy, uz, 0, t) end
                end
            end
        end
    elseif f > GIVE and f % 30 == 0 then
        for t in pairs(teams) do
            sp.SetTeamResource(t, "ms", 6000); sp.SetTeamResource(t, "es", 30000)
            sp.AddTeamResource(t, "metal", 45); sp.AddTeamResource(t, "energy", 400)
        end
    end
    if f ~= LAST then return end
    for t, list in pairs(count) do
        for d, r in pairs(list) do sp.Echo(("UJI team %d %s: built %d, shots %d, damage %.0f, lost %d"):format(t, UnitDefs[d].name, r.built, r.shots, r.damage, r.lost)) end
    end
    for u, l in pairs(life) do
        local orders = {}
        for name, n in pairs(l.orders) do orders[#orders + 1] = ("%s %d s"):format(name, n) end
        sp.Echo(("UJI team %d %s finished at %d:%02d, lived %d s, closest visible enemy %d m, %d s with one in range: stood %d s, had a target %d s, loaded %d s, %d shots; %s"):format(
            l.team, unit.name, l.born / 1800, l.born / 30 % 60, (l.last - l.born) / 30, math.min(9999, l.closest / 8), l.seen, l.stood, l.aimed, l.ready, l.shots, table.concat(orders, ", ")))
    end
    sp.Echo("UJI END")
end
