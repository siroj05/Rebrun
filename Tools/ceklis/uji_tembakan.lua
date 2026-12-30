-- One UNIT per lane against a target that cannot die: every side, near and far, standing, walking, and a target passing by.
function gadget:GetInfo() return {name = "ceklis tembakan", layer = -9999, enabled = true} end
if not gadgetHandler:IsSyncedCode() then
    local n = 0
    function gadget:Update() n = n + 1; if n == 5 or n == 60 then Spring.SendCommands("setmaxspeed 30", "setminspeed 30", "speed 30") end end
    return
end
local sp, UNIT, SECONDS = Spring, "@UNIT@", 30
local def = UnitDefNames[UNIT]
local range, near = 0, 0
for _, s in ipairs(def.weapons) do
    local w = WeaponDefs[s.weaponDef]
    range = math.max(range, w.range / 8)
    near = math.max(near, (tonumber(w.customParams.jarak_min) or 0) / 8)
end
local lob = (def.customParams.dasar or def.name) == "artileri_ringan" or def.customParams.lontar == "1"
if lob and near == 0 then near = (VFS.FileExists("gamedata/lontar.lua") and VFS.Include("gamedata/lontar.lua").jarakMin or 0) / 8 end
local far = math.min(range, (def.sightDistance or 1e9) / 8) * .9   -- beyond its own sight it needs a spotter, that is intended
local LANES = {
    {"depan, jauh", 0, far}, {"depan, tengah", 0, math.max(far * .5, near + 2)}, {"depan, dekat", 0, math.max(7, near + 2)},
    {"serong 45", 45, far * .8}, {"kiri", -90, far * .7}, {"kanan", 90, far * .7}, {"belakang", 180, far * .8},
    {"regu, jauh", 0, far, "robot_infanteri"}, {"regu, tengah", 0, math.max(far * .5, near + 2), "robot_infanteri"},
    {"jalan, musuh depan", 0, far + 10, walk = 25}, {"jalan, musuh kiri", -40, far * .9, walk = 20}, {"musuh lewat", 0, math.max(far * .6, near + 4), pass = 30},
}
-- touching: a big vehicle and a small tank stand further apart than two robots
if near == 0 then LANES[#LANES + 1] = {"menempel", 0, math.max(4, (def.zsize + UnitDefNames.tank_ringan.zsize) / 2)} end
local lanes, mine, target = {}, {}, {}
local function rough(x, z)
    local lo, hi = 1e9, -1e9
    for a = -400, 400, 80 do for b = -400, 400, 80 do local h = sp.GetGroundHeight(x + a, z + b); lo, hi = math.min(lo, h), math.max(hi, h) end end
    return hi - lo
end
local function places()
    local t = {}
    for z = 700, Game.mapSizeZ - 700, 860 do for x = 700, Game.mapSizeX - 700, 860 do
        if #sp.GetUnitsInRectangle(x - 430, z - 430, x + 430, z + 430) == 0 then t[#t + 1] = {x = x, z = z, d = rough(x, z)} end
    end end
    table.sort(t, function(a, b) return a.d < b.d end)
    return t
end
local function tough(u) sp.SetUnitMaxHealth(u, 1e5); sp.SetUnitHealth(u, 1e5) end
local function go(u, x, z, more) sp.GiveOrderToUnit(u, CMD.MOVE, {x, sp.GetGroundHeight(x, z), z}, more and {"shift"} or {}) end
function gadget:Initialize() for _, s in ipairs(def.weapons) do Script.SetWatchProjectile(s.weaponDef, true) end end
function gadget:ProjectileCreated(_, by) local l = mine[by]; if l then l.shots = l.shots + 1 end end
function gadget:UnitDamaged(u, _, _, dmg, _, _, _, by)
    local l = target[u]
    if l and by == l.u then l.damage, l.hits, l.first = l.damage + dmg, l.hits + 1, l.first or sp.GetGameFrame() end
end
function gadget:GameFrame(f)
    if f == 60 then
        local free = places()
        for i, s in ipairs(LANES) do
            local p = free[i]
            if not p then sp.Echo("UJI GAGAL peta kurang luas") break end
            local z0 = p.z - (s.walk or 0) * 4
            local u = sp.CreateUnit(UNIT, p.x, sp.GetGroundHeight(p.x, z0), z0, 0, 1)
            local a = math.rad(s[2])
            local x, z = p.x + math.sin(a) * s[3] * 8 - (s.pass or 0) * 4, z0 + math.cos(a) * s[3] * 8
            local e = sp.CreateUnit(s[4] or "tank_ringan", x, sp.GetGroundHeight(x, z), z, s.pass and 1 or 0, 0)
            tough(u); tough(e)
            local l = {s = s, u = u, e = e, shots = 0, hits = 0, damage = 0}
            lanes[i], mine[u], target[e] = l, l, l
            sp.GiveOrderToUnit(e, CMD.FIRE_STATE, {0}, {}); sp.GiveOrderToUnit(u, CMD.MOVE_STATE, {0}, {})
            if s.pass then for k = 1, 8 do go(e, x + (k % 2 == 1 and s.pass * 8 or 0), z, k > 1) end else sp.SetUnitHealth(e, {paralyze = 1e9}) end
            if s.walk then go(u, p.x, z0 + s.walk * 8) end
        end
    end
    if f == 60 + SECONDS * 30 then
        local good = 0
        for _, l in ipairs(lanes) do
            if l.hits > 0 then good = good + 1 end
            sp.Echo(("UJI F %-20s %5.1f m: %4d tembakan, kena %4d kali, damage %6.0f, kena pertama di detik %s"):format(l.s[1], l.s[3], l.shots, l.hits, l.damage, l.first and ("%.1f"):format((l.first - 60) / 30) or "-"))
        end
        sp.Echo(("UJI HASIL %s %d dari %d arah kena"):format(good == #LANES and "OK" or "GAGAL", good, #LANES))
        sp.Echo("UJI END")
    end
end
