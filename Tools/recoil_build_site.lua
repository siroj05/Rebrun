-- Recoil path terrain types stop movement, but the flat bridge decks and ruins
-- must also reject foundations. UnitDef dimensions are in 8-elmo squares.
local rows = VFS.Include("gamedata/skenario.lua").noBuild
if not rows then return function() return true end end

return function(defID, x, z, facing)
    local def = UnitDefs[defID]
    if not x or not z or not def or def.speed > 0 then return true end
    local hx, hz = def.xsize * 4, def.zsize * 4
    if (facing or 0) % 2 == 1 then hx, hz = hz, hx end
    local left = math.floor((x - hx) / 16) + 1
    local right = math.ceil((x + hx) / 16)
    if left < 1 or right > #rows[1] then return false end
    for i = math.floor((z - hz) / 16) + 1, math.ceil((z + hz) / 16) do
        if not rows[i] or rows[i]:sub(left, right):find("1", 1, true) then return false end
    end
    return true
end
