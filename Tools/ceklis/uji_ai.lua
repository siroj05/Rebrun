-- Twelve minutes of AI against AI (24 for a Tech 2 unit: the AI only goes there after ten), two against two: what each team builds
-- (count, iron, first second), and what it does with it.
-- One line per team and kind of unit, so the same result serves every unit that is checked against this version.
function gadget:GetInfo() return {name = "ceklis ai", layer = 998, enabled = true} end
if not gadgetHandler:IsSyncedCode() then
    local n = 0
    function gadget:Update() n = n + 1; if n == 5 or n == 60 then Spring.SendCommands("setmaxspeed 30", "setminspeed 30", "speed 30") end end
    return
end
local late = ("@UNIT@"):find("_t2", 1, true) or ("@UNIT@"):find("^heavy_tank")   -- the Heavy Tanks are Tech 2 as well
local sp, LAST = Spring, 30 * 60 * (late and 24 or 12)
local made, mine = {}, {}
function gadget:UnitFinished(u, d, t)
    local ud = UnitDefs[d]
    if t == sp.GetGaiaTeamID() then return end
    made[t] = made[t] or {}
    local e = made[t][ud.name] or {n = 0, iron = 0, first = math.floor(sp.GetGameFrame() / 30), damage = 0, lost = 0, still = ud.isImmobile}
    e.n, e.iron = e.n + 1, e.iron + ud.metalCost
    made[t][ud.name], mine[u] = e, {e, t}
end
function gadget:UnitDamaged(_, _, t, dmg, _, _, _, by) local m = by and mine[by]; if m and m[2] ~= t then m[1].damage = m[1].damage + dmg end end
function gadget:UnitDestroyed(u) local m = mine[u]; if m then m[1].lost = m[1].lost + 1; mine[u] = nil end end
function gadget:GameFrame(f)
    if f ~= LAST then return end
    for t, list in pairs(made) do
        for name, e in pairs(list) do
            sp.Echo(("UJI R %d %s %d %.0f %d %.0f %d %s"):format(t, name, e.n, e.iron, e.first, e.damage, e.lost, e.still and "bangunan" or "gerak"))
        end
    end
    sp.Echo("UJI END")
end
