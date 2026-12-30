-- Houses stop shots and hide units (Tools/recoil_penghalang.lua): every armed unit of the game stands behind a house of its own, its
-- enemy on the other side.
-- python -X utf8 Tools/ceklis/sim.py Tools/ceklis/uji_penghalang.lua TARGET 300 peta=cinderreach      (TARGET = the unit that is shot at)
-- TARGET:unit,unit tests only these, each at several houses far from each other (then "terlihat" is what the unit itself sees).
-- TARGET:unit,unit:10 puts them in the open instead, 10 m from their enemies.
--   1. 6 s: nobody may see its enemy or shoot at it.   2. 8 s: somebody else sees it: still nobody may shoot through the wall.
--   3. 45 s: order to attack: the unit has to find a clear line and hit. A second one of its kind does the same in the open.
-- All the time: no shot may pass a wall.
function gadget:GetInfo() return {name = "ceklis penghalang", layer = -9999, enabled = true} end
if not gadgetHandler:IsSyncedCode() then
    local n = 0
    function gadget:Update() n = n + 1; if n == 5 or n == 60 then Spring.SendCommands("setmaxspeed 30", "setminspeed 30", "speed 30") end end
    return
end
local sp, TARGET, ONLY, FAR = Spring, ("@UNIT@"):match("^([^:]+):?([^:]*):?(%d*)$")
local BEGIN, SEEN, ORDER, STOP = 60, 240, 480, 1830
local GAP = (tonumber(FAR) or 20) * 8          -- shooter to enemy
local sites, by, who, live, bad = {}, {}, {}, {}, {}
for id in pairs(WeaponDefs) do Script.SetWatchProjectile(id, true) end
local ray, top = sp.ExperimentalSolidRay, sp.ExperimentalSolidTop
local function free(x, z, r) return x > 200 and z > 200 and x < Game.mapSizeX - 200 and z < Game.mapSizeZ - 200 and not top(x, z, r) end
local function walled(ax, ay, az, bx, by, bz, skin)
    local dx, dy, dz = bx - ax, by - ay, bz - az
    local l = math.sqrt(dx * dx + dy * dy + dz * dz)
    return l > 2 * skin and ray(ax, ay, az, dx / l, dy / l, dz / l, l - skin, skin) or nil
end
local function places(def, open)
    local t, turn = {}, 0
    for z = 260, Game.mapSizeZ - 300, 48 do for x = 260, Game.mapSizeX - 300, 48 do
        if free(x, z, 28) then
            turn = (turn + 3) % 8
            for k = 0, open and 0 or 7 do
                local a = (turn + k) * math.pi / 4
                local ex, ez = x + math.sin(a) * GAP, z + math.cos(a) * GAP
                local mx, mz = (x + ex) / 2, (z + ez) / 2
                if free(ex, ez, 28) and (open and free(mx, mz, 120) or not open and top(mx, mz, 0)) then
                    local y, ey = sp.GetGroundHeight(x, z), sp.GetGroundHeight(ex, ez)
                    -- a real house: 5.5 m high and wide enough to hide a tank and what aims past its corner
                    local ok = math.abs(y - ey) < (open and 8 or 20)
                    for side = -32, 32, 16 do
                        local sx, sz = math.cos(a) * side, -math.sin(a) * side
                        ok = ok and (open or walled(x + sx, y + 44, z + sz, ex + sx, ey + 44, ez + sz, 24))
                    end
                    if ok and sp.TestMoveOrder(def, x, y, z) and sp.TestMoveOrder(def, ex, ey, ez) then
                        t[#t + 1] = {x = x, z = z, ex = ex, ez = ez}
                        break
                    end
                end
            end
        end
    end end
    return t
end
local function apart(list, want, from)
    local kept
    for gap = 1000, 300, -100 do
        kept = {unpack(from or {})}
        for _, p in ipairs(list) do
            local ok = true
            for _, q in ipairs(kept) do if (p.x - q.x) ^ 2 + (p.z - q.z) ^ 2 < gap * gap then ok = false break end end
            if ok then kept[#kept + 1] = p end
        end
        if #kept >= want then return kept, gap end
    end
    return kept, 300
end
local function middle(u) local _, _, _, x, y, z = sp.GetUnitPosition(u, true); return x, y, z end
function gadget:ProjectileCreated(id, owner, weapon)
    local s = owner and by[owner]
    if not s then return end
    local x, y, z = sp.GetProjectilePosition(id)
    live[id] = {s = s, x = x, y = y, z = z, sx = x, sy = y, sz = z, weapon = weapon}
    s.shots[s.phase] = (s.shots[s.phase] or 0) + 1
end
function gadget:ProjectileDestroyed(id) live[id] = nil end
function gadget:UnitDamaged(u, _, _, dmg, _, weapon, projectile, attacker)
    local s = who[u]
    if not s or attacker ~= s.u or dmg <= 0 then return end
    s.damage[s.phase] = (s.damage[s.phase] or 0) + dmg
    if s.phase == 3 and not s.first then
        s.first = sp.GetGameFrame()
        local x, _, z = sp.GetUnitPosition(s.u)
        s.walked = math.sqrt((x - s.x) ^ 2 + (z - s.z) ^ 2) / 8
    end
end
function gadget:GameFrame(f)
    if f == BEGIN then
        if not ray then sp.Echo("UJI GAGAL mesin tanpa penghalang"); sp.Echo("UJI END") return end
        local names = {}
        for id, def in pairs(UnitDefs) do
            if (def.speed or 0) > 0 and not def.canFly and #def.weapons > 0 and not def.name:find("lama") then names[#names + 1] = def.name end
        end
        table.sort(names)
        if ONLY ~= "" then
            names = {}
            for turn = 1, 16 do for name in ONLY:gmatch("[^,]+") do names[#names + 1] = name end end
            for name in ONLY:gmatch("[^,]+") do           -- sim.py then asks uji_lewat_atap.lua as well
                if WeaponDefs[UnitDefNames[name].weapons[1].weaponDef].customParams.lintasan_artileri == "1" then sp.Echo("UJI F artileri") end
            end
        end
        local list = FAR == "" and places(UnitDefNames[TARGET].id) or {}
        local spots, gap = apart(list, ONLY == "" and #names or 12)
        for i = #names + 1, #spots do spots[i] = nil end
        local count = #spots
        local both, wide = apart(places(UnitDefNames[TARGET].id, true), FAR == "" and 2 * count or #names, spots)
        sp.Echo(("UJI F tempat terbuka: %d, berjarak minimal %d m"):format(#both - count, wide / 8))
        sp.Echo(("UJI F %d unit bersenjata, %d tempat di balik rumah, berjarak minimal %d m"):format(#names, #spots, gap / 8))
        for i, name in ipairs(names) do
          for turn = FAR == "" and 0 or 1, 1 do
            local p = both[i + turn * count]
            if i > count and FAR == "" or not p then break end
            local u = sp.CreateUnit(name, p.x, sp.GetGroundHeight(p.x, p.z), p.z, 0, 0)
            local e = sp.CreateUnit(TARGET, p.ex, sp.GetGroundHeight(p.ex, p.ez), p.ez, 0, 1)
            if u and e then
                local s = {name = name, open = turn == 1, u = u, e = e, x = p.x, z = p.z, ex = p.ex, ez = p.ez, phase = 1, shots = {}, damage = {}, seen = 0, hidden = 0}
                by[u], who[e] = s, s
                if s.open and FAR == "" then sites[#sites].twin = s else sites[#sites + 1] = s end
                sp.SetUnitMaxHealth(e, 1e7); sp.SetUnitHealth(e, 1e7)
                sp.GiveOrderToUnit(e, CMD.FIRE_STATE, {0}, {})
                sp.GiveOrderToUnit(e, CMD.MOVE_STATE, {0}, {})
                sp.GiveOrderToUnit(u, CMD.MOVE_STATE, {0}, {})
                if s.open then sp.GiveOrderToUnit(u, CMD.FIRE_STATE, {0}, {}) end
            end
          end
        end
    end
    if f > BEGIN and f <= STOP then
        for id, p in pairs(live) do
            local x, y, z = sp.GetProjectilePosition(id)
            if x then
                local flown = math.sqrt((p.x - p.sx) ^ 2 + (p.y - p.sy) ^ 2 + (p.z - p.sz) ^ 2)
                local hit = flown > 8 and walled(p.x, p.y, p.z, x, y, z, 0)
                if hit and p.through == nil then p.through = true elseif p.through then
                    p.through = false
                    bad[#bad + 1] = ("%s: peluru %s di (%.0f, %.0f) m"):format(p.s.name, WeaponDefs[p.weapon].name, x / 8, z / 8)
                end
                p.x, p.y, p.z = x, y, z
            end
        end
        if f < SEEN and f > BEGIN + 45 and f % 15 == 0 then
            for _, s in ipairs(sites) do
                local los = sp.GetUnitLosState(s.e, 0)
                if los and los.los then s.seen = s.seen + 1 else s.hidden = s.hidden + 1 end
            end
        end
    end
    if ONLY ~= "" and f >= ORDER and f <= STOP and (f - ORDER) % 150 == 0 then
        for _, s in ipairs(sites) do
            local x, _, z = sp.GetUnitPosition(s.u)
            local c, _, _, t = sp.GetUnitCurrentCommand(s.u)
            local speed = select(4, sp.GetUnitVelocity(s.u)) or 0
            s.track = (s.track or "") .. (" (%.0f,%.0f %s%s %.1f)"):format((x - s.x) / 8, (z - s.z) / 8, CMD[c or -1] or tostring(c), t == s.e and "!" or "", speed * 30 / 8)
        end
    end
    if f == SEEN or f == ORDER then
        for _, s in ipairs(sites) do
            s.phase = s.phase + 1
            local twin = s.twin
            if twin and f == ORDER then
                twin.phase = 3
                sp.GiveOrderToUnit(twin.u, CMD.FIRE_STATE, {2}, {})
                sp.GiveOrderToUnit(twin.u, CMD.ATTACK, {twin.e}, {})
            end
            if sp.ValidUnitID(s.e) then
                sp.SetUnitLosMask(s.e, 0, {los = true, prevLos = true, radar = true, contRadar = true})
                sp.SetUnitLosState(s.e, 0, {los = true, prevLos = true, radar = true, contRadar = true})
            end
            if f == ORDER and sp.ValidUnitID(s.u) then
                sp.GiveOrderToUnit(s.u, CMD.FIRE_STATE, {2}, {})
                sp.GiveOrderToUnit(s.u, CMD.ATTACK, {s.e}, {})
            end
        end
    end
    if f == STOP then
        for _, s in ipairs(sites) do
            if not s.first and s.twin and s.twin.first and sp.ValidUnitID(s.u) then   -- why not?
                local _, _, _, tx, ty, tz = sp.GetUnitPosition(s.e, false, true)
                for w = 1, #UnitDefs[sp.GetUnitDefID(s.u)].weapons do
                    local mx, my, mz, dx, dy, dz = sp.GetUnitWeaponVectors(s.u, w)
                    local flat = math.sqrt((tx - mx) ^ 2 + (tz - mz) ^ 2)
                    local kind, _, id = sp.GetUnitWeaponTarget(s.u, w)
                    sp.Echo(("UJI F    %s senjata %d %s: target %s%s, test %s, jarak %s, bebas %s, coba %s, bisa %s, dinding di %s; moncong %.1f m dari tanah, laras %.0f derajat dari musuh, musuh %.0f m"):format(s.name, w,
                        WeaponDefs[UnitDefs[sp.GetUnitDefID(s.u)].weapons[w].weaponDef].type, tostring(kind), id == s.e and "!" or "", tostring(sp.GetUnitWeaponTestTarget(s.u, w, s.e)),
                        tostring(sp.GetUnitWeaponTestRange(s.u, w, s.e)), tostring(sp.GetUnitWeaponHaveFreeLineOfFire(s.u, w, s.e)), tostring(sp.GetUnitWeaponTryTarget(s.u, w, s.e)),
                        tostring(sp.GetUnitWeaponCanFire(s.u, w)), tostring(walled(mx, my, mz, tx, ty, tz, 8) and "m " .. math.floor(walled(mx, my, mz, tx, ty, tz, 8) / 8) or "tidak ada"),
                        (my - sp.GetGroundHeight(mx, mz)) / 8, math.deg(math.acos(math.max(-1, math.min(1, (dx * (tx - mx) + dz * (tz - mz)) / math.max(1e-6, flat * math.sqrt(dx * dx + dz * dz)))))), flat / 8))
                end
            end
        end
        local seen, through, never = {}, {}, {}
        for _, s in ipairs(sites) do
            if s.seen > 0 then seen[#seen + 1] = s.name end
            if (s.damage[1] or 0) > 0 or (s.damage[2] or 0) > 0 then through[#through + 1] = s.name end
            if not s.first then never[#never + 1] = s.name end
            if s.track then sp.Echo(("UJI F    %s di (%.0f, %.0f) m, musuh di (%.0f, %.0f):%s"):format(s.name, s.x / 8, s.z / 8, s.ex / 8, s.ez / 8, s.track)) end
            sp.Echo(("UJI F %-26s terlihat %d/%d | tembakan %d, %d, %d | damage %.0f, %.0f, %.0f | kena %s dtk sesudah disuruh (di tempat terbuka %s), %s m dari tempatnya"):format(s.name, s.seen, s.seen + s.hidden,
                s.shots[1] or 0, s.shots[2] or 0, s.shots[3] or 0, s.damage[1] or 0, s.damage[2] or 0, s.damage[3] or 0,
                s.first and ("%.1f"):format((s.first - ORDER) / 30) or "TIDAK PERNAH", s.twin and s.twin.first and ("%.1f"):format((s.twin.first - ORDER) / 30) or "TIDAK PERNAH", s.walked and ("%.0f"):format(s.walked) or "-"))
        end
        sp.Echo("UJI F terlihat di balik rumah: " .. (seen[1] and table.concat(seen, " ") or "tidak ada"))
        sp.Echo("UJI F kena sebelum disuruh memutar: " .. (through[1] and table.concat(through, " ") or "tidak ada"))
        sp.Echo("UJI F tidak pernah kena: " .. (never[1] and table.concat(never, " ") or "tidak ada"))
        sp.Echo("UJI F peluru menembus tembok: " .. #bad)
        for i = 1, math.min(#bad, 12) do sp.Echo("UJI F    " .. bad[i]) end
        -- For the checklist. A gun that cannot hit in the open at that distance either (artillery) does not count.
        local able, hit = 0, 0
        for _, s in ipairs(sites) do if s.twin and s.twin.first then able, hit = able + 1, hit + (s.first and 1 or 0) end end
        local fine = #bad == 0 and #through == 0 and #sites > 0 and hit >= able * .75
        sp.Echo(("UJI HASIL %s%d tempat, %d peluru menembus tembok, %d kena lewat tembok, %d dari %d memutar sampai kena"):format(fine and "OK " or "", #sites, #bad, #through, hit, able))
        sp.Echo("UJI END")
    end
end
