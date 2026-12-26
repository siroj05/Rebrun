-- Every unit, weapon and movement class as the engine reads them (sim.py compares two of these lists), then the facts of UNIT.
function gadget:GetInfo() return {name = "ceklis data", layer = 901, enabled = true} end
if not gadgetHandler:IsSyncedCode() then return end
local sp, UNIT = Spring, "@UNIT@"
local function show(t)
    if type(t) == "number" then return ("%.6g"):format(t) end
    if type(t) ~= "table" then return (tostring(t):gsub("[\r\n]", " ")) end
    local keys = {}
    for k in pairs(t) do keys[#keys + 1] = k end
    table.sort(keys, function(a, b) return tostring(a) < tostring(b) end)
    local out = {}
    for i, k in ipairs(keys) do out[i] = tostring(k) .. "=" .. show(t[k]) end
    return "{" .. table.concat(out, ",") .. "}"
end
function gadget:GameFrame(f)
    if f == 5 then
        local ok, d = pcall(VFS.Include, "gamedata/defs.lua")
        if not ok then sp.Echo("UJI GAGAL defs.lua " .. tostring(d)) else
            for k, v in pairs(d.unitdefs) do sp.Echo("UJI U " .. k .. " " .. show(v)) end
            for k, v in pairs(d.weapondefs) do sp.Echo("UJI W " .. k .. " " .. show(v)) end
            for _, v in ipairs(d.movedefs) do sp.Echo("UJI M " .. v.name .. " " .. show(v)) end
        end
        for _, d in pairs(UnitDefs) do
            local guns = {}
            for i, w in ipairs(d.weapons) do guns[i] = WeaponDefs[w.weaponDef].name end
            sp.Echo("UJI E " .. d.name .. " name=" .. d.humanName .. " guns=" .. table.concat(guns, "+") .. " armor=" .. tostring(Game.armorTypes[d.armorType]))
        end
        local def = UnitDefNames[UNIT]
        if not def then sp.Echo("UJI END") return end
        local x, z = Game.mapSizeX / 2, Game.mapSizeZ / 2
        local u = sp.CreateUnit(def.id, x, sp.GetGroundHeight(x, z), z, 0, 0)
        if not u then sp.Echo("UJI GAGAL tidak bisa dibuat di tengah peta") sp.Echo("UJI END") return end
        local _, by, _, _, my, _, _, ay = sp.GetUnitPosition(u, true, true)
        local w, h, l, _, oy = sp.GetUnitCollisionVolumeData(u)
        local m = def.model
        sp.Echo(("UJI F kotak %.2f x %.2f m, dari %.2f sampai %.2f m di atas tanah, titik bidik %.2f m, model %.2f x %.2f x %.2f m, tapak %.0f x %.0f m")
            :format(w / 8, l / 8, (my - by + oy - h / 2) / 8, (my - by + oy + h / 2) / 8, (ay - by) / 8, (m.maxx - m.minx) / 8, (m.maxz - m.minz) / 8, (m.maxy - m.miny) / 8, def.xsize, def.zsize))
        for _, b in pairs(UnitDefs) do
            for i, o in ipairs(b.buildOptions or {}) do
                if o == def.id then sp.Echo(("UJI F dibuat di %s, urutan %d dari %d"):format(b.name, i, #b.buildOptions)) end
            end
        end
        for i, s in ipairs(def.weapons) do
            local g = WeaponDefs[s.weaponDef]
            sp.Echo(("UJI F senjata %d %s: %s, jarak %.0f m, jeda %.2f dtk, beruntun %d tiap %.3f dtk"):format(i, g.name, g.type, g.range / 8, g.reload, g.salvoSize or 1, g.salvoDelay or 0))
        end
        sp.Echo("UJI END")
    end
end
