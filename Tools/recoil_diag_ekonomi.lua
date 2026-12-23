-- Diagnostic only (EXPERIMENTAL_DIAG_EKO=1): one economy line per team per game minute in the infolog.
function gadget:GetInfo() return {name = "Economy Diagnostic", layer = 99, enabled = true} end
if not gadgetHandler:IsSyncedCode() then return end

local sp = Spring
local function ids(...)
    local set = {}
    for _, name in ipairs({...}) do
        for _, suffix in ipairs({"", "_f2"}) do
            local d = UnitDefNames[name .. suffix]
            if d then set[d.id] = true end
        end
    end
    return set
end
local kind = {
    mex = ids("ekstraktor_besi"), pompa = ids("pompa_minyak"), konv = ids("konverter_besi"),
    ins = ids("robot_insinyur", "tank_insinyur"), pab = ids("pabrik_kendaraan", "pabrik_robot"),
    pab2 = ids("pabrik_t2_kendaraan", "pabrik_t2_robot"), menara = ids("menara_pertahanan"), radar = ids("radar"),
}
local lost = {}

function gadget:UnitDestroyed(unitID, unitDefID, team)
    for k, set in pairs(kind) do
        if set[unitDefID] then
            lost[team] = lost[team] or {}
            lost[team][k] = (lost[team][k] or 0) + 1
        end
    end
end

function gadget:GameFrame(frame)
    if frame % 1800 ~= 0 or frame == 0 then return end
    for _, team in ipairs(sp.GetTeamList()) do
        if team ~= sp.GetGaiaTeamID() then
            local m, _, mPull, mIn, mOut = sp.GetTeamResources(team, "metal")
            local e, _, ePull, eIn, eOut = sp.GetTeamResources(team, "energy")
            local done, building, army, armyIron = {}, {}, 0, 0
            for _, u in ipairs(sp.GetTeamUnits(team)) do
                local d = sp.GetUnitDefID(u)
                local hit = false
                for k, set in pairs(kind) do
                    if set[d] then
                        hit = true
                        if sp.GetUnitIsBeingBuilt(u) then building[k] = (building[k] or 0) + 1
                        else done[k] = (done[k] or 0) + 1 end
                    end
                end
                local ud = UnitDefs[d]
                if not hit and ud.speed > 0 and not sp.GetUnitIsBeingBuilt(u) then
                    army = army + 1
                    armyIron = armyIron + ud.metalCost
                end
            end
            local parts = {}
            for _, k in ipairs({"mex", "pompa", "konv", "ins", "pab", "pab2", "menara", "radar"}) do
                parts[#parts + 1] = string.format("%s %d+%d/-%d", k, done[k] or 0, building[k] or 0, (lost[team] or {})[k] or 0)
            end
            sp.Echo(string.format("DIAGEKO t=%d tim %d | besi %.0f in %.1f tarik %.1f keluar %.1f | energi %.0f in %.1f tarik %.1f keluar %.1f | %s | army %d (%d besi)",
                frame / 1800, team, m, mIn, mPull, mOut, e, eIn, ePull, eOut, table.concat(parts, " "), army, armyIron))
        end
    end
end
