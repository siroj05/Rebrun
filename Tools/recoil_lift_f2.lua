-- Robots made under a hatch (experimental, user 2026-12-26: "kalau udah beres baru kebuka bukan kebuka saat dibuat"), for the
-- factories with customParams.lift (Barracks T2 F2). The engine hands a robot over on the frame it is finished, but then the hatch
-- has yet to open. So the end of the work is held back here: the factory's own unit script says how far its robot may be made
-- (MostDone in Tools/recoil_barracks_t2_f2.lua), opens the hatch, brings the robot up and finishes it there.
function gadget:GetInfo()
    return {name = "Experimental lifts", layer = 0, enabled = true}
end

if not gadgetHandler:IsSyncedCode() then return end

local sp = Spring
local factories, robots = {}, {}      -- unit definitions with a lift; robot being made -> its factory

function gadget:Initialize()
    for id, def in pairs(UnitDefs) do
        if def.customParams.lift then factories[id] = true end
    end
    if next(factories) == nil then gadgetHandler:RemoveGadget(self) end
end

function gadget:UnitCreated(unit, _, _, builder)
    if builder and factories[sp.GetUnitDefID(builder)] then robots[unit] = builder end
end
function gadget:UnitFinished(unit) robots[unit] = nil end
function gadget:UnitDestroyed(unit) robots[unit] = nil end

-- The engine asks before every step of every builder, so engineers that help the factory are held back too.
function gadget:AllowUnitBuildStep(_, _, unit, _, step)
    local factory = robots[unit]
    if not factory or step <= 0 then return true end
    local script = sp.UnitScript.GetScriptEnv(factory)
    local most = script and script.MostDone and script.MostDone() or 1
    local health, full, _, _, done = sp.GetUnitHealth(unit)
    if most >= 1 or done + step < most then return true end
    if done < most then sp.SetUnitHealth(unit, {health = health + full * (most - done), build = most}) end
    return false
end
