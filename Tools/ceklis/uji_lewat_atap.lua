-- Does artillery fire over the houses? A gun stands behind a house, its enemy on the other side, at a distance where the shells pass
-- well above the roof. Its side sees the enemy and the gun is told to attack: it has to fire from where it stands.
-- python -X utf8 Tools/ceklis/sim.py Tools/ceklis/uji_lewat_atap.lua KEY 200 peta=cinderreach      (KEY = the gun, or semua = every one)
-- (2026-12-30: the engine tested its own flat arc, 3 m high over 100 m, not the lob the shells fly, so a garden shed kept a gun silent.)
function gadget:GetInfo() return {name = "ceklis lewat atap", layer = -9999, enabled = true} end
if not gadgetHandler:IsSyncedCode() then
    local n = 0
    function gadget:Update() n = n + 1; if n == 5 or n == 60 then Spring.SendCommands("setmaxspeed 30", "setminspeed 30", "speed 30") end end
    return
end
local sp, KEY = Spring, "@UNIT@"
local lob = VFS.Include("gamedata/lontar.lua")
local BEGIN, ORDER, STOP = 60, 240, 240 + 30 * 30
local ray, top = sp.ExperimentalSolidRay, sp.ExperimentalSolidTop
local sites, by, who = {}, {}, {}

local function free(x, z, r) return x > 200 and z > 200 and x < Game.mapSizeX - 200 and z < Game.mapSizeZ - 200 and not top(x, z, r) end
local function wall(ax, ay, az, bx, by_, bz)
    local dx, dy, dz = bx - ax, by_ - ay, bz - az
    local l = math.sqrt(dx * dx + dy * dy + dz * dz)
    return l > 0 and ray(ax, ay, az, dx / l, dy / l, dz / l, l, 0)
end
-- The way of the shell: it leaves at this angle and comes down at the enemy. True if nothing stands in it, also a little to the side.
local function over(x, y, z, ex, ey, ez, angle)
    local dx, dz = ex - x, ez - z
    local l = math.sqrt(dx * dx + dz * dz)
    dx, dz = dx / l, dz / l
    local rise = math.tan(angle)
    local bend = (ey - y - rise * l) / (l * l)
    for side = -32, 32, 16 do
        local px, py, pz = x + dz * side, y, z - dx * side
        for at = 32, l - 16, 32 do
            local nx, ny, nz = x + dx * at + dz * side, y + rise * at + bend * at * at, z + dz * at - dx * side
            if wall(px, py, pz, nx, ny, nz) then return false end
            px, py, pz = nx, ny, nz
        end
    end
    return true
end
local function places(def, far, angle, want)
    local list = {}
    for z = 260, Game.mapSizeZ - 300, 64 do for x = 260, Game.mapSizeX - 300, 64 do
        if free(x, z, 40) then
            local k = math.floor(x / 64 + z / 64 * 3) % 8
            local a = k * math.pi / 4
            local ex, ez = x + math.sin(a) * far, z + math.cos(a) * far
            if free(ex, ez, 40) then
                local y, ey = sp.GetGroundHeight(x, z), sp.GetGroundHeight(ex, ez)
                if wall(x, y + 32, z, ex, ey + 24, ez) and over(x, y + 8, z, ex, ey + 12, ez, angle)
                    and sp.TestMoveOrder(def.id, x, y, z) and sp.TestMoveOrder(def.id, ex, ey, ez) then list[#list + 1] = {x = x, z = z, ex = ex, ez = ez} end
            end
        end
    end end
    local kept = {}
    for gap = 1200, 300, -100 do
        kept = {}
        for _, p in ipairs(list) do
            local ok = true
            for _, s in ipairs(sites) do if (p.x - s.x) ^ 2 + (p.z - s.z) ^ 2 < 300 ^ 2 or (p.ex - s.ex) ^ 2 + (p.ez - s.ez) ^ 2 < 300 ^ 2 then ok = false break end end
            for _, q in ipairs(kept) do if (p.x - q.x) ^ 2 + (p.z - q.z) ^ 2 < gap * gap then ok = false break end end
            if ok then kept[#kept + 1] = p end
        end
        if #kept >= want then break end
    end
    return kept, #list
end

function gadget:ProjectileCreated(id, owner, weapon)
    local s = owner and by[owner]
    if not s or weapon ~= s.weapon then return end
    s.shots = s.shots + 1
    if not s.first then
        local x, _, z = sp.GetUnitPosition(s.u)
        s.first, s.moved = sp.GetGameFrame(), math.sqrt((x - s.x) ^ 2 + (z - s.z) ^ 2) / 8
    end
end
function gadget:Explosion(weapon, _, _, _, owner, id)
    local s = owner and by[owner]
    if s and weapon == s.weapon and id and sp.ExperimentalSolidStopped(id) then s.stopped = s.stopped + 1 end
end
function gadget:UnitDamaged(u, _, _, dmg, _, _, _, attacker) local s = who[u]; if s and attacker == s.u then s.damage = s.damage + dmg end end
function gadget:UnitDestroyed(u, _, _, killer, _, _, weapon)
    local s = by[u] or who[u]
    if s then sp.Echo(("UJI F ! %s %s hancur di detik %d oleh %s, senjata %s"):format(s.name, by[u] and "sendiri" or "punya sasaran yang", (sp.GetGameFrame() - ORDER) / 30, killer and UnitDefs[sp.GetUnitDefID(killer)].name or "?", tostring(weapon))) end
end

function gadget:GameFrame(f)
    if f == BEGIN then
        if not ray then sp.Echo("UJI HASIL mesin tanpa penghalang"); sp.Echo("UJI END") return end
        local guns = {}
        for _, def in pairs(UnitDefs) do
            local w = def.weapons[1] and WeaponDefs[def.weapons[1].weaponDef]
            if w and w.customParams.lintasan_artileri == "1" and (def.speed or 0) > 0 and (KEY == "semua" or KEY == def.name) then guns[#guns + 1] = {def = def, w = w} end
        end
        table.sort(guns, function(a, b) return a.def.name < b.def.name end)
        for _, g in ipairs(guns) do
            local near = tonumber(g.w.customParams.jarak_min) or lob.jarakMin
            local far = math.max(near + 80, g.w.range * .6)
            local angle = g.w.customParams.sudut_tetap and math.rad(tonumber(g.w.customParams.sudut_tetap)) or lob.sudut(far)
            local want = #guns == 1 and 16 or 6
            local list, all = places(g.def, far, angle, want)
            sp.Echo(("UJI F %s: %d m, sudut %.0f derajat, %d tempat"):format(g.def.name, far / 8, math.deg(angle), all))
            Script.SetWatchProjectile(g.w.id, true); Script.SetWatchExplosion(g.w.id, true)
            for i = 1, math.min(want, #list) do
                local p = list[i]
                local u = sp.CreateUnit(g.def.id, p.x, sp.GetGroundHeight(p.x, p.z), p.z, 0, 0)
                local e = sp.CreateUnit("medium_tank", p.ex, sp.GetGroundHeight(p.ex, p.ez), p.ez, 0, 1)
                local s = {name = g.def.name, weapon = g.w.id, u = u, e = e, x = p.x, z = p.z, ex = p.ex, ez = p.ez, far = far, shots = 0, stopped = 0, damage = 0}
                by[u], who[e], sites[#sites + 1] = s, s, s
                for _, id in ipairs({u, e}) do
                    sp.SetUnitMaxHealth(id, 1e7); sp.SetUnitHealth(id, 1e7)
                    sp.GiveOrderToUnit(id, CMD.FIRE_STATE, {0}, {}); sp.GiveOrderToUnit(id, CMD.MOVE_STATE, {0}, {})
                end
            end
        end
    end
    if f == ORDER then
        for _, s in ipairs(sites) do
            sp.SetUnitLosMask(s.e, 0, {los = true, prevLos = true, radar = true, contRadar = true})
            sp.SetUnitLosState(s.e, 0, {los = true, prevLos = true, radar = true, contRadar = true})
            sp.GiveOrderToUnit(s.u, CMD.ATTACK, {s.e}, {})
        end
    end
    if f == ORDER + 150 or f == ORDER + 600 then           -- why does it not fire?
        for _, s in ipairs(sites) do
            if not s.first and sp.ValidUnitID(s.u) and sp.ValidUnitID(s.e) then
                local x, y, z = sp.GetUnitPosition(s.u)
                local _, _, _, tx, ty, tz = sp.GetUnitPosition(s.e, false, true)
                local mx, my, mz, dx, dy, dz = sp.GetUnitWeaponVectors(s.u, 1)
                local kind, _, id = sp.GetUnitWeaponTarget(s.u, 1)
                local flat = math.sqrt((tx - mx) ^ 2 + (tz - mz) ^ 2)
                local cmd, _, _, on = sp.GetUnitCurrentCommand(s.u)
                sp.Echo(("UJI F    detik %d %s (%.0f, %.0f): perintah %s%s, sudah jalan %.0f m, sasaran %s%s, jangkauan %s, garis bebas %s, coba %s, bisa %s, moncong %.1f m dari tanah dan %.1f m dari tengah, laras %.0f derajat dari musuh"):format((f - ORDER) / 30, s.name, s.x / 8, s.z / 8,
                    cmd and (CMD[cmd] or cmd) or "tidak ada", on == s.e and "!" or "", math.sqrt((x - s.x) ^ 2 + (z - s.z) ^ 2) / 8, tostring(kind), id == s.e and "!" or "",
                    tostring(sp.GetUnitWeaponTestRange(s.u, 1, s.e)), tostring(sp.GetUnitWeaponHaveFreeLineOfFire(s.u, 1, s.e)), tostring(sp.GetUnitWeaponTryTarget(s.u, 1, s.e)), tostring(sp.GetUnitWeaponCanFire(s.u, 1)),
                    (my - sp.GetGroundHeight(mx, mz)) / 8, math.sqrt((mx - x) ^ 2 + (mz - z) ^ 2) / 8, math.deg(math.acos(math.max(-1, math.min(1, (dx * (tx - mx) + dz * (tz - mz)) / math.max(1e-6, flat * math.sqrt(dx * dx + dz * dz))))))))
            end
        end
    end
    if f ~= STOP then return end
    local good, shots, stopped = 0, 0, 0
    for _, s in ipairs(sites) do
        local stood = s.first and s.moved < 4
        if stood then good = good + 1 end
        shots, stopped = shots + s.shots, stopped + s.stopped
        local x, _, z = sp.GetUnitPosition(s.u)
        x, z = x or s.x, z or s.z
        sp.Echo(("UJI F %s%-24s di (%.0f, %.0f) m, musuh %.0f m: tembakan pertama %s, %d tembakan, %d kena bangunan, damage %.0f, akhirnya %.0f m dari tempatnya"):format(stood and "" or "! ", s.name, s.x / 8, s.z / 8, s.far / 8,
            s.first and ("%.1f dtk, sudah jalan %.0f m"):format((s.first - ORDER) / 30, s.moved) or "TIDAK ADA", s.shots, s.stopped, s.damage, math.sqrt((x - s.x) ^ 2 + (z - s.z) ^ 2) / 8))
    end
    sp.Echo(("UJI HASIL %s%d dari %d menembak lewat atap dari tempatnya, %d dari %d peluru berhenti di bangunan"):format(#sites > 0 and good >= #sites * .9 and "OK " or "", good, #sites, stopped, shots))
    sp.Echo("UJI END")
end
