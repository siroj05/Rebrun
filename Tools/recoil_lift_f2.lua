-- Units made under a hatch (experimental, user 2026-12-26: "kalau udah beres baru kebuka bukan kebuka saat dibuat"), for the
-- factories with customParams.lift (Barracks T2 F2, Vehicle Factory T2 F2). The engine hands a unit over on the frame it is
-- finished, but then the hatch has yet to open. So the end of the work is held back here: the factory's own unit script says how far
-- its unit may be made (MostDone in Tools/recoil_pabrik_lift_f2.lua), opens the hatch, brings the unit up and finishes it there.
function gadget:GetInfo()
    return {name = "Experimental lifts", layer = 0, enabled = true}
end

if not gadgetHandler:IsSyncedCode() then return end

local sp = Spring
local factories, made = {}, {}        -- unit definitions with a lift; unit being made -> its factory

function gadget:Initialize()
    for id, def in pairs(UnitDefs) do
        if def.customParams.lift then factories[id] = true end
    end
    if next(factories) == nil then gadgetHandler:RemoveGadget(self) end
end

function gadget:UnitCreated(unit, _, _, builder)
    if builder and factories[sp.GetUnitDefID(builder)] then made[unit] = builder end
end
function gadget:UnitFinished(unit) made[unit] = nil end
function gadget:UnitDestroyed(unit) made[unit] = nil end

-- The engine asks before every step of every builder, so engineers that help the factory are held back too.
function gadget:AllowUnitBuildStep(_, _, unit, _, step)
    local factory = made[unit]
    if not factory or step <= 0 then return true end
    local script = sp.UnitScript.GetScriptEnv(factory)
    local most = script and script.MostDone and script.MostDone() or 1
    local health, full, _, _, done = sp.GetUnitHealth(unit)
    if most >= 1 or done + step < most then return true end
    if done < most then sp.SetUnitHealth(unit, {health = health + full * (most - done), build = most}) end
    return false
end
