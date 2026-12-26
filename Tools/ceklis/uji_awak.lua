-- A squad that serves one gun together (Tools/recoil_awak.lua): when it sets up, turns, packs up and changes places. One lane per case.
function gadget:GetInfo() return {name = "ceklis awak senjata", layer = -9999, enabled = true} end
if not gadgetHandler:IsSyncedCode() then
    local n = 0
    function gadget:Initialize()
        gadgetHandler:AddSyncAction("ceklis_gugur", function(_, u, slot) Spring.SendLuaRulesMsg(("regu|KILL|%d %d"):format(u, slot)) end)
        gadgetHandler:AddSyncAction("ceklis_arah", function(_, u, yaw, x, z) Spring.SendLuaRulesMsg(("regu|FACE|%d %d %.1f %.1f"):format(u, yaw, x, z)) end)
    end
    function gadget:Update() n = n + 1; if n == 5 or n == 60 then Spring.SendCommands("setmaxspeed 30", "setminspeed 30", "speed 30") end end
    return
end
local sp, UNIT = Spring, "@UNIT@"
local def, gun = UnitDefNames[UNIT], nil
local LANES = {
    {"jalan 14 m lalu berhenti", acts = {{2, "jalan", 0, 14}}},
    {"musuh depan 25 m", acts = {{1, "musuh", 0, 25}}},
    {"musuh regu depan 25 m", acts = {{1, "musuh", 0, 25, "robot_infanteri_f2"}}},
    {"musuh muncul di samping", acts = {{8, "musuh", 90, 20}}},
    {"musuh muncul di belakang", acts = {{8, "musuh", 180, 20}}},
    {"musuh di ujung ayunan", acts = {{8, "musuh", 7, 25}}},
    {"disuruh pindah waktu menembak", acts = {{1, "musuh", 0, 22}, {10, "jalan", 150, 16}}},
    {"serang sambil maju", acts = {{1, "musuh", 0, 45}, {2, "serang", 0, 45}}},
    {"jalan ke titik yang dekat", acts = {{8, "jalan", 30, 2}}},
    {"pembawa amunisi gugur, lalu yang depan", acts = {{1, "musuh", 0, 22}, {9, "gugur", 2}, {15, "gugur", 0}, {22, "jalan", 0, 8}, {36, "gugur", 1}}},
    {"yang depan gugur, lalu penembak", acts = {{1, "musuh", 0, 22}, {9, "gugur", 0}, {16, "gugur", 1}, {24, "jalan", 90, 8}}},
    {"penembak gugur waktu jalan", acts = {{1, "jalan", 0, 25}, {5, "gugur", 1}, {8, "gugur", 0}}},
    {"arah yang disuruh", acts = {{1, "arah", 90, 10}}},
    {"putar di tempat waktu terpasang", acts = {{6, "arah", 140, 0}}},
}
local lanes, mine = {}, {}
local function say(l, text, ...) sp.Echo(("UJI L%d %5.2f "):format(l.i, (sp.GetGameFrame() - l.t0) / 30) .. text:format(...)) end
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
local function at(l, angle, metres)
    local x, _, z = sp.GetUnitPosition(l.u)
    local a = math.rad(angle)
    x, z = x + math.sin(a) * metres * 8, z + math.cos(a) * metres * 8
    return x, sp.GetGroundHeight(x, z), z
end
function gadget:Initialize() for _, s in ipairs(def.weapons) do gun = s.weaponDef; Script.SetWatchProjectile(gun, true) end end
function gadget:ProjectileCreated(p, by, w)
    local l = mine[by]
    if not l or w ~= gun then return end
    local f = sp.GetGameFrame()
    if f - (l.last or -100) > 20 then
        if l.burst then l.bursts = (l.bursts or "") .. " " .. l.burst end
        l.burst = 0
        if not l.fired then
            local x, y, z = sp.GetProjectilePosition(p); local ux, _, uz = sp.GetUnitPosition(by)
            say(l, "peluru pertama, keluar %.2f m dari pusat regu, %.2f m di atas tanah", math.sqrt((x - ux) ^ 2 + (z - uz) ^ 2) / 8, (y - sp.GetGroundHeight(x, z)) / 8)
        end
    end
    if l.kill then l.kill = nil; say(l, "menembak lagi sesudah gugur") end
    l.fired, l.last, l.burst, l.shots = true, f, l.burst + 1, (l.shots or 0) + 1
end
-- The game takes "regu|KILL|" only in the sandbox: this gadget hears the message first and says that it is one.
local options = sp.GetModOptions
function gadget:RecvLuaMsg(message)
    if message:find("^regu|KILL") then sp.GetModOptions = function() local t = options(); t.sandbox = "1"; return t end end
end
function gadget:UnitDamaged(u, _, _, dmg, _, _, _, by)
    local l = mine[by]
    if l and u ~= by then l.hits, l.damage = (l.hits or 0) + 1, (l.damage or 0) + dmg end
end
local function read(u)
    local t = sp.GetUnitRulesParam(u, "regu_awak")
    if not t then return end
    local v = {}
    for a in t:gmatch("[^,]+") do v[#v + 1] = tonumber(a) or a end
    return {ox = v[1], oz = v[2], yaw = v[3], u = v[4], gy = v[5], gp = v[6], roles = tostring(t:match(",([%-%d][%-%d][%-%d]),")), hand = v[8], text = t}
end
function gadget:GameFrame(f)
    sp.GetModOptions = options
    if f == 60 then
        local free = places()
        for i, s in ipairs(LANES) do
            local p = free[i]
            local u = sp.CreateUnit(UNIT, p.x, sp.GetGroundHeight(p.x, p.z), p.z, 0, 0)   -- the player's: a facing is taken only from the owner
            local l = {i = i, s = s, u = u, t0 = f, phase = "", acts = {}}
            for k, a in ipairs(s.acts) do l.acts[k] = a end
            lanes[i], mine[u] = l, l
            sp.Echo(("UJI L%d ---- %s"):format(i, s[1]))
        end
    end
    for _, l in ipairs(lanes) do
        if sp.ValidUnitID(l.u) and not sp.GetUnitIsDead(l.u) then
            local a = l.acts[1]
            if a and f - l.t0 >= a[1] * 30 then
                table.remove(l.acts, 1)
                if a[2] == "jalan" or a[2] == "serang" then
                    local x, y, z = at(l, a[3], a[4])
                    sp.GiveOrderToUnit(l.u, a[2] == "jalan" and CMD.MOVE or CMD.FIGHT, {x, y, z}, {})
                    l.sx, _, l.sz = sp.GetUnitPosition(l.u)
                    l.wait = true
                elseif a[2] == "musuh" then
                    local x, y, z = at(l, a[3], a[4])
                    local e = sp.CreateUnit(a[5] or "tank_ringan", x, y, z, 0, 1)
                    sp.SetUnitMaxHealth(e, 1e5); sp.SetUnitHealth(e, 1e5); sp.GiveOrderToUnit(e, CMD.FIRE_STATE, {0}, {}); sp.SetUnitHealth(e, {paralyze = 1e9})
                    l.fired = nil
                elseif a[2] == "gugur" then l.kill = true; SendToUnsynced("ceklis_gugur", l.u, a[3])
                elseif a[2] == "arah" then
                    local x, y, z = at(l, a[3], a[4])
                    if a[4] == 0 then x, _, z = sp.GetUnitPosition(l.u) end
                    sp.GiveOrderToUnit(l.u, CMD.MOVE, {x, sp.GetGroundHeight(x, z), z}, {})
                    SendToUnsynced("ceklis_arah", l.u, a[3], x, z)
                end
                say(l, "perintah: %s %s", a[2], tostring(a[3] or ""))
            end
            local v = read(l.u)
            if v then
                local x, _, z = sp.GetUnitPosition(l.u)
                local vx, _, vz = sp.GetUnitVelocity(l.u)
                local speed = math.sqrt(vx * vx + vz * vz) * 30 / 8
                local top = v.roles:sub(1, 1) == "-" and 1.6 or 2.8
                local phase = v.hand > 0 and "ganti orang" or v.u >= top - .01 and (l.yaw and math.abs(v.yaw - l.yaw) > .2 and "berputar terpasang" or "terpasang")
                    or v.u > 0 and (l.pu and v.u < l.pu and "membongkar" or "memasang") or speed > .3 and "berjalan" or l.yaw and math.abs(v.yaw - l.yaw) > .3 and "berputar menggotong" or "berdiri menggotong"
                if l.wait and speed > .3 then l.wait = nil; say(l, "mulai berjalan") end
                if phase ~= l.phase then
                    say(l, "%-20s u %.2f arah %5.1f senapan %.1f/%.1f peran %s laju %.1f regu %s", phase, v.u, v.yaw, v.gy, v.gp, v.roles, speed, tostring(sp.GetUnitRulesParam(l.u, "regu")))
                    l.phase = phase
                end
                l.top = math.max(l.top or 0, speed)
                l.off = math.max(l.off or 0, math.abs(math.sqrt((v.ox - x) ^ 2 + (v.oz - z) ^ 2) / 8 - 1.435))
                l.yaw, l.pu = v.yaw, v.u
            end
        elseif not l.dead then l.dead = true; say(l, "regu hancur") end
    end
    if f == 60 + 40 * 30 then
        for _, l in ipairs(lanes) do
            say(l, "HASIL tembakan %d kena %d damage %.0f, rentetan%s %s, laju tertinggi %.2f m/dtk, geser senapan dari pusat %.2f m", l.shots or 0, l.hits or 0, l.damage or 0, l.bursts or "", tostring(l.burst or ""), l.top or 0, l.off or 0)
        end
        sp.Echo("UJI END")
    end
end
