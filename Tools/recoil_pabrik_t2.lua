-- Unit script for the open-pad Tech 2 factories (experimental). Model: blender-assets/fraksi-1/pabrik-t2-robot-f1.
-- No hall and no doors: the unit is built in the open at `produksi` while the emitters (nano_1, nano_2, ...) spray at
-- it. The production lamp (indikator_produksi) is lit only while building. Unity draws the beams and the hologram.
local hide, show = Hide, Show
local function visible(part, value)
    Spring.SetUnitRulesParam(unitID, "experimental_hidden_" .. part, value, {inlos = true})
end
local function sembunyi(part) hide(part); visible(part, 1) end
local function tampil(part) show(part); visible(part, 0) end

local map = Spring.GetUnitPieceMap(unitID)
local produksi = piece("produksi")
local nanos = {}
while map["nano_" .. (#nanos + 1)] do nanos[#nanos + 1] = piece("nano_" .. (#nanos + 1)) end
local lampu = map.indikator_produksi and piece("indikator_produksi")

function script.Create()
    Spring.SetUnitNanoPieces(unitID, nanos)
    if lampu then sembunyi(lampu) end
    -- The pad is always open, so the yard stays passable and the factory is always ready to build.
    SetUnitValue(COB.INBUILDSTANCE, 1)
end

function script.QueryBuildInfo() return produksi end
function script.Activate() SetUnitValue(COB.INBUILDSTANCE, 1) end
function script.Deactivate() SetUnitValue(COB.INBUILDSTANCE, 1) end
function script.StartBuilding() if lampu then tampil(lampu) end end
function script.StopBuilding() if lampu then sembunyi(lampu) end end
function script.Killed() return 1 end
