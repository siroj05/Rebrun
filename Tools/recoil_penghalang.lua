function gadget:GetInfo()
    return {name = "Houses", desc = "Houses, ruins and wrecks stop shots; they and dense woods hide units", layer = -1000, enabled = true}
end

if not gadgetHandler:IsSyncedCode() then return false end

-- "Peluru masih menembus rumah. fix ini dan apalagi ya biar musuh gatau ada target kalau visualnya terhalang" (user 2026-12-29).
-- Unity draws the houses, the simulation has never heard of them. Tools/map_solids.py measures the models and puts three maps of
-- what stands where into the map archive; the forked engine (recoil-fork/patch/ExperimentalSolids.cpp) does the rest: a shot ends at
-- the wall, no weapon fires through one, and what is behind a house or in a dense wood is out of sight. The AI only knows what its
-- side sees, so it does not know of it either. Has to run before the first unit exists. The official engine lacks the call: there
-- houses stay air.
local sp = Spring

function gadget:Initialize()
    local data = sp.ExperimentalSolids and VFS.FileExists("mapdata/solids.bin", VFS.MAP) and VFS.LoadFile("mapdata/solids.bin", VFS.MAP)
    if data then
        local ok, wrong = sp.ExperimentalSolids(data)
        sp.Echo("PENGHALANG|" .. (ok and "on|" .. #data or "off|" .. tostring(wrong)))
    else
        sp.Echo("PENGHALANG|off|" .. (sp.ExperimentalSolids and "nothing in this map" or "engine without solids"))
    end
    gadgetHandler:RemoveGadget(self)
end
