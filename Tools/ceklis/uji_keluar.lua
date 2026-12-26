-- One factory per facing builds everything it can: where a unit starts, how long it takes, whether it gets out of the gate.
function gadget:GetInfo() return {name = "ceklis keluar", layer = 999, enabled = true} end
if not gadgetHandler:IsSyncedCode() then
    local n = 0
    function gadget:Update() n = n + 1; if n == 5 or n == 60 then Spring.SendCommands("setmaxspeed 30", "setminspeed 30", "speed 30") end end
    return
end
local sp, UNIT = Spring, "@UNIT@"
local AXES = {[0] = {0, 1}, {1, 0}, {0, -1}, {-1, 0}}
local factory, plants, born = nil, {}, {}
for _, d in pairs(UnitDefs) do
    for _, o in ipairs(d.isBuilding and d.buildOptions or {}) do
        if UnitDefs[o].name == UNIT and not (factory and factory.name < d.name) then factory = d end
    end
end
if UnitDefNames[UNIT] and UnitDefNames[UNIT].isBuilding and #UnitDefNames[UNIT].buildOptions > 0 then factory = UnitDefNames[UNIT] end
local function place(h, x, z)   -- metres in front of the plant and to its side
    local a = AXES[h.f]
    return ((x - h.x) * a[1] + (z - h.z) * a[2]) / 8, ((x - h.x) * a[2] - (z - h.z) * a[1]) / 8
end
local function rough(x, z, f)
    local a, lo, hi = AXES[f], 1e9, -1e9
    for i = -8, 24, 4 do for j = -8, 8, 4 do
        local h = sp.GetGroundHeight(x + (a[1] * i + a[2] * j) * 8, z + (a[2] * i - a[1] * j) * 8)
        lo, hi = math.min(lo, h), math.max(hi, h)
    end end
    return hi - lo
end
local function build(f, hx, hz)
    local best, bx, bz = 1e9
    for r = 40, 150, 6 do for i = 0, 23 do
        local x, z = math.floor((hx + math.cos(i / 24 * 6.283) * r * 8) / 16) * 16, math.floor((hz + math.sin(i / 24 * 6.283) * r * 8) / 16) * 16
        local ok = x > 300 and z > 300 and x < Game.mapSizeX - 300 and z < Game.mapSizeZ - 300 and #sp.GetUnitsInRectangle(x - 200, z - 200, x + 200, z + 200) == 0
        for _, p in ipairs(plants) do if math.abs(p.x - x) < 400 and math.abs(p.z - z) < 400 then ok = false end end
        if ok then
            local d = rough(x, z, f) + r * .02
            if d < best and sp.TestBuildOrder(factory.id, x, sp.GetGroundHeight(x, z), z, f) == 2 then best, bx, bz = d, x, z end
        end
    end end
    local u = bx and sp.CreateUnit(factory.id, bx, sp.GetGroundHeight(bx, bz), bz, f, 0)
    if u then local x, _, z = sp.GetUnitPosition(u); plants[#plants + 1] = {u = u, x = x, z = z, f = f, n = 0} end
end
function gadget:UnitCreated(u, d, _, by)
    for i, h in ipairs(plants) do if h.u == by then h.n = h.n + 1; born[u] = {h = h, i = i, d = d, side = 0} end end
end
function gadget:UnitFinished(u) if born[u] then born[u].done = sp.GetGameFrame() end end
function gadget:GameFrame(f)
    if f == 60 then
        if not factory then sp.Echo("UJI GAGAL tidak ada pabrik yang membuat " .. UNIT) sp.Echo("UJI END") return end
        for _, k in ipairs({"ms", "es", "m", "e"}) do sp.SetTeamResource(0, k, 1e6) end
        local hx, hz = Game.mapSizeX / 2, Game.mapSizeZ / 2
        for _, u in ipairs(sp.GetTeamUnits(0)) do if UnitDefs[sp.GetUnitDefID(u)].name:find("inti_komando") then hx, _, hz = sp.GetUnitPosition(u) end end
        for g = 0, 3 do build(g, hx, hz) end
        sp.Echo(("UJI F %d %s, masing-masing membuat %d macam unit"):format(#plants, factory.name, #factory.buildOptions))
    end
    if f == 75 then for _, h in ipairs(plants) do for _, o in ipairs(factory.buildOptions) do sp.GiveOrderToUnit(h.u, -o, {}, {}) end end end
    for u, b in pairs(born) do
        if not b.out and sp.ValidUnitID(u) then
            local x, _, z = sp.GetUnitPosition(u)
            local ahead, side = place(b.h, x, z)
            if b.done and ahead < 8 then b.side = math.max(b.side, math.abs(side)) end
            if b.done and ahead * ahead + side * side > 225 then
                b.out = f
                if UnitDefs[b.d].name == UNIT then sp.Echo(("UJI F %s di pabrik %d: 15 m dari pusat %.1f dtk setelah jadi, paling jauh %.2f m ke samping di pintu"):format(UNIT, b.i, (f - b.done) / 30, b.side)) end
            elseif b.done and f - b.done == 600 then sp.Echo(("UJI GAGAL %s menyangkut di pabrik %d, %.1f m di depan pusatnya"):format(UnitDefs[b.d].name, b.i, ahead)) end
        end
    end
    if factory and f > 75 and f % 30 == 0 then
        local made, out = 0, 0
        for _, b in pairs(born) do made = made + 1; if b.out then out = out + 1 end end
        local all = #plants * #factory.buildOptions
        if out == all or f >= 30 * 60 * 9 then sp.Echo(("UJI HASIL %s %d dari %d unit keluar"):format(out == all and #plants == 4 and "OK" or "GAGAL", out, all)) sp.Echo("UJI END") end
    end
end
