-- A squad with a gun it must set up (or any unit that is strong on one side): attacked while it stands ready, from the front, the
-- side and behind, while it walks, and when both attack-move. About the same iron on both sides, 40 duels per line. Not part of
-- "semua": run it by its name.
function gadget:GetInfo() return {name = "ceklis sergap", layer = 999, enabled = true} end
if not gadgetHandler:IsSyncedCode() then
    local n = 0
    function gadget:Update() n = n + 1; if n == 5 or n == 60 then Spring.SendCommands("setmaxspeed 30", "setminspeed 30", "speed 30") end end
    return
end
local sp, UNIT, REPEAT, LIMIT, APART = Spring, "@UNIT@", 2, 1500, 44
local ours = UnitDefNames[UNIT]
local FOES = {"robot_infanteri", "robot_infanteri_f2", "robot_roket"}
local CASES = {{"siap, dari depan", 0}, {"siap, dari samping", 90}, {"siap, dari belakang", 180}, {"sedang jalan", nil}, {"sama-sama maju", 0, 56}}
local rounds, spots, lanes, round, start = {}, {}, {}, 0, 0
for _, name in ipairs(FOES) do
    local d = UnitDefNames[name]
    if d then
        local best, n, m = 1e9
        for a = 1, 2 do for b = 1, 2 do
            local x, y = a * ours.metalCost, b * d.metalCost
            local score = math.abs(x - y) / math.max(x, y) + (a + b) * .1
            if score < best then best, n, m = score, a, b end
        end end
        for _, c in ipairs(CASES) do
            local e = {d = d, case = c, n = n, m = m, won = 0, lost = 0, even = 0, left = 0, them = 0, time = 0, count = 0}
            for _ = 1, REPEAT do rounds[#rounds + 1] = e end
        end
    end
end
local function rough(x, z)
    local lo, hi = 1e9, -1e9
    for a = -360, 360, 60 do for b = -360, 360, 60 do local h = sp.GetGroundHeight(x + a, z + b); lo, hi = math.min(lo, h), math.max(hi, h) end end
    return hi - lo
end
local function health(list)
    local t = 0
    for _, u in ipairs(list) do if sp.ValidUnitID(u) and not sp.GetUnitIsDead(u) then local h, m = sp.GetUnitHealth(u); t = t + h / m / #list end end
    return t
end
-- `n` units side by side, 9 m apart, `angle` round the middle (0 = towards +z), looking along `face`.
local function row(d, n, team, p, angle, away, face)
    local list, a = {}, math.rad(angle)
    for k = 1, n do
        local side = (k - (n + 1) / 2) * 9 * 8
        local x, z = p.x + math.sin(a) * away * 8 + math.cos(a) * side, p.z + math.cos(a) * away * 8 - math.sin(a) * side
        local u = sp.CreateUnit(d.id, x, sp.GetGroundHeight(x, z), z, 0, team)
        if u then list[#list + 1] = u; sp.SetUnitRotation(u, 0, -math.rad(face), 0); sp.SetUnitHeadingAndUpDir(u, math.floor(face / 360 * 65536 + 32768) % 65536 - 32768, 0, 1, 0) end
    end
    return list
end
local function begin(f)
    round, start, lanes = round + 1, f, {}
    local e = rounds[round]
    if not e then
        local seen = {}
        for _, q in ipairs(rounds) do if not seen[q] then
            seen[q] = true
            sp.Echo(("UJI S %-20s %d lawan %d  %-20s menang %3.0f%% kalah %3.0f%% dari %d, sisa kita %2.0f%% lawan %2.0f%%, %.0f dtk"):format(q.d.name, q.n, q.m, q.case[1],
                q.won / q.count * 100, q.lost / q.count * 100, q.count, q.left / q.count * 100, q.them / q.count * 100, q.time / q.count))
        end end
        sp.Echo("UJI END")
        return
    end
    for i = 1, math.min(20, #spots) do
        local l = {p = spots[i], turn = (i * 90 + round * 45) % 360, e = e}
        l.b = row(ours, e.n, 1, l.p, l.turn, 0, l.turn)
        lanes[#lanes + 1] = l
    end
end
function gadget:GameFrame(f)
    if f == 60 then
        for t = 0, 1 do for _, k in ipairs({"ms", "es", "m", "e"}) do sp.SetTeamResource(t, k, 1e6) end end
        for z = 560, Game.mapSizeZ - 560, 900 do for x = 560, Game.mapSizeX - 560, 900 do
            if #sp.GetUnitsInRectangle(x - 450, z - 450, x + 450, z + 450) == 0 then spots[#spots + 1] = {x = x, z = z, d = rough(x, z)} end
        end end
        table.sort(spots, function(a, b) return a.d < b.d end)
        begin(f)
        return
    end
    if f < 60 or #lanes == 0 then return end
    local e = rounds[round]
    if f - start == (e.case[3] and 1 or 120) then             -- set up by now; the enemy comes from `angle` off the gun's heading
        for _, l in ipairs(lanes) do
            local angle = l.turn + (e.case[2] or 90)
            local r = math.rad(angle)
            l.a = row(e.d, e.m, 0, l.p, angle, e.case[3] or APART, (angle + 180) % 360)
            for _, u in ipairs(l.a) do sp.GiveOrderToUnit(u, CMD.FIGHT, {l.p.x - math.sin(r) * 40, 0, l.p.z - math.cos(r) * 40}, {}) end
            if e.case[3] then
                for _, u in ipairs(l.b) do sp.GiveOrderToUnit(u, CMD.FIGHT, {l.p.x + math.sin(r) * e.case[3] * 8, 0, l.p.z + math.cos(r) * e.case[3] * 8}, {}) end
            end
            if not e.case[2] then
                for _, u in ipairs(l.b) do
                    local x, _, z = sp.GetUnitPosition(u)
                    sp.GiveOrderToUnit(u, CMD.MOVE, {x + math.sin(math.rad(l.turn)) * 28 * 8, 0, z + math.cos(math.rad(l.turn)) * 28 * 8}, {})
                end
            end
        end
    end
    if f - start < 125 or f % 5 ~= 0 then return end
    local busy = 0
    for _, l in ipairs(lanes) do
        if not l.done then
            local a, b = health(l.a), health(l.b)
            if a <= 0 or b <= 0 or f - start > LIMIT then
                l.done, e.count, e.time, e.left, e.them = true, e.count + 1, e.time + (f - start - 120) / 30, e.left + b, e.them + a
                if b > 0 and a <= 0 then e.won = e.won + 1 elseif a > 0 and b <= 0 then e.lost = e.lost + 1 else e.even = e.even + 1 end
            else busy = busy + 1 end
        end
    end
    if busy == 0 then
        for _, l in ipairs(lanes) do for _, t in ipairs({l.a, l.b}) do for _, u in ipairs(t) do if sp.ValidUnitID(u) then sp.DestroyUnit(u, false, true) end end end end
        begin(f)
    end
end
