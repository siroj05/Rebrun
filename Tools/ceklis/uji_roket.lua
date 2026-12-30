-- A launcher that lifts and turns its own box (Rocket Artillery F2): every bearing, near and far, on slopes, and orders that come at a
-- bad moment. Whole map in sight, so no spotters are needed. Each truck shoots at a point on the ground by order.
--   python -X utf8 Tools/ceklis/sim.py Tools/ceklis/uji_roket.lua artileri_roket_t2_f2 150
function gadget:GetInfo() return {name = "ceklis roket", layer = 9999, enabled = true} end
if not gadgetHandler:IsSyncedCode() then
    local n = 0
    function gadget:Update() n = n + 1; if n == 5 or n == 60 then Spring.SendCommands("setmaxspeed 30", "setminspeed 30", "speed 30") end end
    return
end
local sp, UNIT = Spring, "@UNIT@"
local def, rad, deg, abs = UnitDefNames[UNIT], math.rad, math.deg, math.abs
local gun = WeaponDefs[def.weapons[1].weaponDef]
local SALVO, NEAR = gun.salvoSize, tonumber(gun.customParams.jarak_min)
local LAUNCH = tonumber(gun.customParams.sudut_tetap)
-- name, bearing seen from the truck (right is positive), metres, steepness wanted (how level the ground is), order that disturbs it
local LANES = {
    {"depan 60 m", 0, 60}, {"kanan 100 m", 90, 100}, {"kiri 100 m", -90, 100}, {"belakang 150 m", 180, 150}, {"serong 190 m", 135, 190},
    {"dekat 32 m", -45, 32}, {"terlalu dekat 26 m", 20, 26, none = true},
    {"lereng, atas", 0, 90, steep = 1}, {"lereng, samping", 90, 90, steep = 1}, {"lereng, bawah", 180, 90, steep = 1},
    {"disuruh jalan di tengah salvo", 70, 100, go = "salvo"}, {"disuruh jalan waktu terangkat", 100, 100, go = "angkat"},
    {"pindah sasaran", -60, 80, other = 150}, {"jalan di tengah salvo, musuh", 70, 100, go = "salvo", enemy = true},
}
local lanes, mine, rockets = {}, {}, {}
local function height(x, z) return sp.GetGroundHeight(x, z) end
-- fall of the ground over the length of the truck, and how uneven it is
local function lie(x, z)
    local gx, gz = (height(x + 24, z) - height(x - 24, z)) / 48, (height(x, z + 24) - height(x, z - 24)) / 48
    local rough, h = 0, height(x, z)
    for a = -32, 32, 16 do for b = -32, 32, 16 do rough = math.max(rough, abs(height(x + a, z + b) - h - gx * a - gz * b)) end end
    return math.sqrt(gx * gx + gz * gz), rough, gx, gz
end
local function inside(x, z) return x > 80 and z > 80 and x < Game.mapSizeX - 80 and z < Game.mapSizeZ - 80 end
local taken = {}
local function place(lane)
    local best, score
    for z = 300, Game.mapSizeZ - 300, 64 do for x = 300, Game.mapSizeX - 300, 64 do
        local fall, rough, gx, gz = lie(x, z)
        local free = rough < 5 and #sp.GetUnitsInRectangle(x - 200, z - 200, x + 200, z + 200) == 0
        for _, t in ipairs(taken) do free = free and (t[1] - x) ^ 2 + (t[2] - z) ^ 2 > 400 ^ 2 end
        if free then
            local face = lane.steep and math.atan2(gx, gz) or 0              -- on a slope the truck looks uphill
            local to = face - rad(lane[2])
            if inside(x + math.sin(to) * lane[3] * 8, z + math.cos(to) * lane[3] * 8) then
                local v = lane.steep and abs(fall - .22) or fall
                if not score or v < score then best, score = {x, z, face, fall}, v end
            end
        end
    end end
    taken[#taken + 1] = best
    return best
end
-- The box as it stands, from its empty pieces: direction of its tubes in the world, that as turn (right is positive) and tilt over the
-- hull, height of the tubes and of the rear end over the hull's foot.
local function box(l)
    local m = {}
    for i, k in ipairs({1, 4, 9}) do m[i] = {sp.GetUnitPiecePosDir(l.u, l.map["moncong_roket_" .. k])} end
    local ax, ay, az = m[2][1] - m[1][1], m[2][2] - m[1][2], m[2][3] - m[1][3]
    local bx, by, bz = m[1][1] - m[3][1], m[1][2] - m[3][2], m[1][3] - m[3][3]
    local fx, fy, fz = ay * bz - az * by, az * bx - ax * bz, ax * by - ay * bx
    local n = math.sqrt(fx * fx + fy * fy + fz * fz)
    fx, fy, fz = fx / n, fy / n, fz / n
    local f, up, r = sp.GetUnitVectors(l.u)
    if l.sign == nil then l.sign = fx * f[1] + fy * f[2] + fz * f[3] > 0 and 1 or -1 end                    -- at rest the tubes look forward
    fx, fy, fz = fx * l.sign, fy * l.sign, fz * l.sign
    local x, y, z = sp.GetUnitPosition(l.u)
    local cx, cy, cz = (m[1][1] + m[3][1]) / 2 - x, (m[1][2] + m[3][2]) / 2 - y, (m[1][3] + m[3][3]) / 2 - z
    return math.atan2(-(fx * r[1] + fy * r[2] + fz * r[3]), fx * f[1] + fy * f[2] + fz * f[3]), math.asin(math.max(-1, math.min(1, fx * up[1] + fy * up[2] + fz * up[3]))),
        fx, fy, fz, cx * up[1] + cy * up[2] + cz * up[3]
end
local function around(a) return (a + math.pi) % (2 * math.pi) - math.pi end
function gadget:Initialize() Script.SetWatchProjectile(gun.id, true) end
function gadget:ProjectileCreated(id, by)
    local l = mine[by]
    if not l then return end
    local f = sp.GetGameFrame()
    l.shots = l.shots + 1
    l.first = l.first or f
    local x, y, z = sp.GetProjectilePosition(id)
    local best, tube = 1e9, 0
    for k = 1, SALVO do
        local px, py, pz = sp.GetUnitPiecePosDir(by, l.map["moncong_roket_" .. k])
        local d = math.sqrt((px - x) ^ 2 + (py - y) ^ 2 + (pz - z) ^ 2)
        if d < best then best, tube = d, k end
    end
    l.off = math.max(l.off, best)
    if f - (l.last or f) > 60 then l.tubes = {} end
    l.last = f
    for _, t in ipairs(l.tubes) do if t == tube then l.twice = l.twice + 1 end end
    l.tubes[#l.tubes + 1] = tube
    local _, _, fx, fy, fz = box(l)
    rockets[id] = {l = l, f = f, dir = {fx, fy, fz}, x = x, z = z}
end
function gadget:ProjectileDestroyed(id)
    local r = rockets[id]
    if not r then return end
    local x, _, z = sp.GetProjectilePosition(id)
    if r.f - r.l.first < 90 then r.l.spread = math.max(r.l.spread, math.sqrt((x - r.l.tx) ^ 2 + (z - r.l.tz) ^ 2) / 8) end
    rockets[id] = nil
end
function gadget:GameFrame(f)
    if f == 30 then sp.SetGlobalLos(0, true) end
    if f == 60 then
        for i, s in ipairs(LANES) do
            local p = place(s)
            if not p then sp.Echo("UJI GAGAL tidak ada tempat untuk " .. s[1]) else
                local u = sp.CreateUnit(UNIT, p[1], height(p[1], p[2]), p[2], 0, 0)
                sp.SetUnitHeadingAndUpDir(u, math.floor(p[3] * 32768 / math.pi), sp.GetGroundNormal(p[1], p[2]))
                sp.GiveOrderToUnit(u, CMD.FIRE_STATE, {0}, {})
                local l = {s = s, u = u, p = p, map = sp.GetUnitPieceMap(u), shots = 0, off = 0, tubes = {}, twice = 0, spread = 0, aside = 0, wide = 0, jump = 0, low = 0}
                lanes[#lanes + 1], mine[u] = l, l
            end
        end
    end
    if f == 90 then
        for _, l in ipairs(lanes) do
            local x, _, z = sp.GetUnitPosition(l.u)
            local face = sp.GetUnitHeading(l.u) * math.pi / 32768
            local to = face - rad(l.s[2])
            l.x, l.z, l.face = x, z, face
            l.tx, l.tz = x + math.sin(to) * l.s[3] * 8, z + math.cos(to) * l.s[3] * 8
            l.rest = {box(l)}
            if l.s.enemy then
                l.e = sp.CreateUnit("tank_ringan", l.tx, height(l.tx, l.tz), l.tz, 0, 1)
                sp.SetUnitMaxHealth(l.e, 1e5); sp.SetUnitHealth(l.e, 1e5); sp.GiveOrderToUnit(l.e, CMD.FIRE_STATE, {0}, {}); sp.SetUnitHealth(l.e, {paralyze = 1e9})
                sp.GiveOrderToUnit(l.u, CMD.FIRE_STATE, {2}, {}); sp.GiveOrderToUnit(l.u, CMD.MOVE_STATE, {0}, {})
            else
                sp.GiveOrderToUnit(l.u, CMD.ATTACK, {l.tx, height(l.tx, l.tz), l.tz}, {})
            end
        end
    end
    if f > 90 then
        for _, l in ipairs(lanes) do
            local yaw, tilt, _, _, _, high = box(l)
            if l.yaw then
                l.jump = math.max(l.jump, abs(around(yaw - l.yaw)), abs(tilt - l.tilt))
                if high - l.rest[6] < 5 and abs(yaw) > rad(3) then l.low = math.max(l.low, abs(yaw)) end   -- 0.6 m over its place and not straight
            end
            l.yaw, l.tilt, l.high = yaw, tilt, high
            l.turned = math.max(l.turned or 0, l.done and 0 or abs(around(sp.GetUnitHeading(l.u) * math.pi / 32768 - l.face)))
            local function away() l.done = f; local g = l.face + math.pi * .15; local x, z = l.x + math.sin(g) * 400, l.z + math.cos(g) * 400; sp.GiveOrderToUnit(l.u, CMD.MOVE, {x, height(x, z), z}, {}) end
            if l.s.go == "salvo" and l.shots == 4 and not l.done then away() end
            if l.s.go == "angkat" and f == 90 + 45 and not l.done then away() end
            if l.s.other and l.shots == SALVO and not l.second then
                l.second = f
                local to = l.face - rad(l.s.other)
                l.bx, l.bz = l.x + math.sin(to) * 800, l.z + math.cos(to) * 800
                sp.GiveOrderToUnit(l.u, CMD.ATTACK, {l.bx, height(l.bx, l.bz), l.bz}, {})
            end
            if l.done and not l.folded and abs(yaw - l.rest[1]) < .002 and abs(tilt - l.rest[2]) < .002 and abs(high - l.rest[6]) < .05 then l.folded = f end
            if l.done and not l.off_ and (function() local x, _, z = sp.GetUnitPosition(l.u); return (x - l.x) ^ 2 + (z - l.z) ^ 2 > 64 end)() then l.off_ = f end
        end
        for id, r in pairs(rockets) do
            if f - r.f == 2 then                                              -- lintasan_meriam.lua has set its path by now
                local vx, vy, vz = sp.GetProjectileVelocity(id)
                local n = math.sqrt(vx * vx + vy * vy + vz * vz)
                local d = r.dir
                local flat, tube = math.atan2(vx, vz), math.atan2(d[1], d[3])
                r.l.aside = math.max(r.l.aside, abs(around(flat - tube)))
                r.l.wide = math.max(r.l.wide, abs(math.asin(vy / n) - math.asin(d[2])))
            end
        end
    end
    if f == 90 + 34 * 30 then
        local good = 0
        for _, l in ipairs(lanes) do
            local r = 10 + 20 * math.max(0, math.min(1, (l.s[3] - 30) / 170))
            local whole = l.shots % SALVO == 0 or l.s.go == "salvo"     -- the engine breaks off a salvo when the truck is told to go
            local ok = l.s.none and l.shots == 0 or not l.s.none and (l.shots >= SALVO or l.s.go and not l.s.enemy) and whole and l.twice == 0 and l.off < 1 and l.spread < r + 6
                and l.jump < rad(9) and l.low == 0 and (l.s.go or l.turned < rad(1)) and (not l.s.go or l.folded ~= nil)
            if ok then good = good + 1 end
            sp.Echo(("UJI F %-30s %2d roket, pertama %s dtk, tabung dobel %d, keluar %.2f m dari tabungnya, serong datar %4.1f dan tegak %4.1f derajat, jatuh sampai %4.1f m, badan berputar %.1f, loncat %.1f derajat per frame%s%s%s%s"):format(
                l.s[1], l.shots, l.first and ("%.1f"):format((l.first - 90) / 30) or "-", l.twice, l.off / 8, deg(l.aside), deg(l.wide), l.spread, deg(l.turned), deg(l.jump),
                l.low > 0 and (", TURUN SERONG %.0f"):format(deg(l.low)) or "", l.p[4] > .1 and (", lereng %.0f derajat"):format(deg(math.atan(l.p[4]))) or "",
                l.done and (", jalan setelah %s dtk, terlipat setelah %s dtk (sisa putar %.1f, dongak %.1f, tinggi %.2f)"):format(l.off_ and ("%.1f"):format((l.off_ - l.done) / 30) or "-", l.folded and ("%.1f"):format((l.folded - l.done) / 30) or "-",
                    deg(l.yaw - l.rest[1]), deg(l.tilt - l.rest[2]), l.high - l.rest[6]) or "", ok and "" or "  <-- GAGAL"))
        end
        sp.Echo(("UJI HASIL %s %d dari %d"):format(good == #LANES and "OK" or "GAGAL", good, #LANES))
        sp.Echo("UJI END")
    end
end
