-- A weapon that goes through everything in line (Tools/recoil_tembus.lua): rows of enemies in front of one UNIT each.
-- python -X utf8 Tools/ceklis/sim.py Tools/ceklis/uji_tembus.lua heavy_tank_f2 60
function gadget:GetInfo() return {name = "ceklis tembus", layer = -9999, enabled = true} end
if not gadgetHandler:IsSyncedCode() then
    local n = 0
    function gadget:Update() n = n + 1; if n == 5 or n == 60 then Spring.SendCommands("setmaxspeed 30", "setminspeed 30", "speed 30") end end
    return
end
local sp, UNIT, SECONDS = Spring, "@UNIT@", 30
local def = UnitDefNames[UNIT]
local gun = def.weapons[1].weaponDef
-- metres ahead, unit, side (0 enemy of the shooter, 1 its own team)
local ROWS = {
    {"lima tank berjajar", {14, "tank_ringan"}, {19, "tank_ringan"}, {24, "tank_ringan"}, {29, "tank_ringan"}, {34, "tank_ringan"}},
    {"teman di belakang musuh", {14, "tank_ringan"}, {20, "medium_tank", 1}, {26, "tank_ringan"}},
    {"bangunan di tengah", {14, "tank_ringan"}, {22, "pompa_minyak"}, {30, "tank_ringan"}},
    {"dua regu", {18, "robot_infanteri"}, {22, "robot_infanteri"}},
    {"regu lalu tank", {12, "robot_infanteri"}, {17, "medium_tank"}},
    {"lewat jangkauan", {40, "medium_tank"}, {48, "medium_tank"}},
}
local rows, by, who = {}, {}, {}
local function rough(x, z)
    local lo, hi = 1e9, -1e9
    for a = -80, 80, 40 do for b = -40, 440, 40 do local h = sp.GetGroundHeight(x + a, z + b); lo, hi = math.min(lo, h), math.max(hi, h) end end
    return hi - lo
end
local function places()
    local t = {}
    for z = 300, Game.mapSizeZ - 700, 300 do for x = 500, Game.mapSizeX - 500, 700 do
        if #sp.GetUnitsInRectangle(x - 350, z - 100, x + 350, z + 460) == 0 then t[#t + 1] = {x = x, z = z, d = rough(x, z)} end
    end end
    table.sort(t, function(a, b) return a.d < b.d end)
    local free = {}
    for _, p in ipairs(t) do
        local ok = true
        for _, q in ipairs(free) do if math.abs(p.x - q.x) < 600 and math.abs(p.z - q.z) < 700 then ok = false end end
        if ok then free[#free + 1] = p end
    end
    return free
end
local function angle(a) return (a + math.pi) % (2 * math.pi) - math.pi end
-- The line Unity will draw against the barrel (daya = its axis, moncong = its mouth, 10 cm below the axis): degrees to the side and up.
local function shot(owner, weapon, x, y, z, ex, ey, ez, _, met)
    local row = by[owner]
    if not row or weapon ~= gun then return end
    row.shots[#row.shots + 1] = sp.GetGameFrame()
    local map = sp.GetUnitPieceMap(owner)
    local ax, ay, az = sp.GetUnitPiecePosDir(owner, map.daya)
    local bx, by_, bz = sp.GetUnitPiecePosDir(owner, map.moncong)
    x, y, z, ex, ey, ez = tonumber(x), tonumber(y), tonumber(z), tonumber(ex), tonumber(ey), tonumber(ez)
    local long = math.sqrt((ex - x) ^ 2 + (ey - y) ^ 2 + (ez - z) ^ 2)
    row.long, row.met = long / 8, met
    row.start = math.max(row.start or 0, math.sqrt((bx - x) ^ 2 + (by_ - y) ^ 2 + (bz - z) ^ 2) / 8)
    row.side = math.max(row.side or 0, math.abs(math.deg(angle(math.atan2(ex - x, ez - z) - math.atan2(bx - ax, bz - az)))))
    local barrel = math.asin((by_ - ay) / math.sqrt((bx - ax) ^ 2 + (by_ - ay) ^ 2 + (bz - az) ^ 2)) + math.atan(.8 / 37)
    row.up = math.max(row.up or 0, math.abs(math.deg(math.asin((ey - y) / long) - barrel)))
end
function gadget:UnitDamaged(u, _, _, dmg, _, _, projectile, attacker)
    local t = who[u]
    if t and by[attacker] == t.row and dmg > 0 then t.damage, t.hits, t.list[#t.list + 1] = t.damage + dmg, t.hits + 1, ("%.0f"):format(dmg) end
end
function gadget:GameFrame(f)
    if f == 30 then
        local send = GG.ExperimentalCombatEvent
        GG.ExperimentalCombatEvent = function(action, ...)
            if action == "rel" then shot(...) end
            return send(action, ...)
        end
    end
    if f == 60 then
        local free = places()
        for i, r in ipairs(ROWS) do
            local p = free[i]
            if not p then sp.Echo("UJI GAGAL peta kurang luas") break end
            local u = sp.CreateUnit(UNIT, p.x, sp.GetGroundHeight(p.x, p.z), p.z, 0, 1)
            local row = {name = r[1], u = u, shots = {}, bodies = {}}
            rows[i], by[u] = row, row
            sp.SetUnitMaxHealth(u, 1e5); sp.SetUnitHealth(u, 1e5)
            for k = 2, #r do
                local z = p.z + r[k][1] * 8
                local e = sp.CreateUnit(r[k][2], p.x, sp.GetGroundHeight(p.x, z), z, 0, r[k][3] or 0)
                local t = {row = row, name = r[k][2] .. (r[k][3] and " (teman)" or ""), far = r[k][1], damage = 0, hits = 0, list = {}, u = e}
                sp.SetUnitMaxHealth(e, 1e5); sp.SetUnitHealth(e, 1e5); sp.SetUnitHealth(e, {paralyze = 1e9})
                sp.GiveOrderToUnit(e, CMD.FIRE_STATE, {0}, {})
                row.bodies[k - 1], who[e] = t, t
            end
            if r[2][1] > 33 then   -- a tank sees 35 m: a squad beside the line sees the first body for it
                local x, z = p.x + 100, p.z + (r[2][1] - 22) * 8
                local e = sp.CreateUnit("robot_infanteri", x, sp.GetGroundHeight(x, z), z, 0, 1)
                sp.SetUnitMaxHealth(e, 1e5); sp.SetUnitHealth(e, 1e5)
                sp.GiveOrderToUnit(e, CMD.FIRE_STATE, {0}, {})
            end
            sp.GiveOrderToUnit(u, CMD.MOVE_STATE, {0}, {})
            sp.GiveOrderToUnit(u, CMD.ATTACK, {row.bodies[1].u}, {})
        end
    end
    if f == 60 + SECONDS * 30 then
        for _, row in ipairs(rows) do
            local gaps = {}
            for i = 2, #row.shots do gaps[#gaps + 1] = ("%.2f"):format((row.shots[i] - row.shots[i - 1]) / 30) end
            sp.Echo(("UJI F %s: %d tembakan, pertama %.1f dtk, jeda %s; dari laras %.2f samping %.2f atas-bawah derajat, %.2f m dari moncong; sampai %.0f m, %s"):format(row.name,
                #row.shots, row.shots[1] and (row.shots[1] - 60) / 30 or -1, table.concat(gaps, " "), row.side or -1, row.up or -1, row.start or -1, row.long or -1,
                ({[0] = "lepas", "bangunan", "tanah"})[row.met or 0]))
            for _, t in ipairs(row.bodies) do
                sp.Echo(("UJI F    %2d m %-24s kena %2d kali, damage %6.0f: %s"):format(t.far, t.name, t.hits, t.damage, table.concat(t.list, " ", 1, math.min(#t.list, 12))))
            end
        end
        sp.Echo("UJI END")
    end
end
