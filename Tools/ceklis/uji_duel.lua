-- UNIT (team 1) against the first-tier units of the other faction (team 0) for the same iron: 80 duels each, sides swapped.
function gadget:GetInfo() return {name = "ceklis duel", layer = 999, enabled = true} end
if not gadgetHandler:IsSyncedCode() then
    local n = 0
    function gadget:Update() n = n + 1; if n == 5 or n == 60 then Spring.SendCommands("setmaxspeed 30", "setminspeed 30", "speed 30") end end
    return
end
local sp, UNIT, REPEAT, LIMIT, APART = Spring, "@UNIT@", 4, 2400, 56
local ours = UnitDefNames[UNIT]
local other = ours.customParams.fraksi == "2" and "" or "_f2"
local foes = {}
for _, plant in ipairs({"pabrik_robot" .. other, "pabrik_kendaraan" .. other}) do
    for _, o in ipairs(UnitDefNames[plant].buildOptions) do
        local d = UnitDefs[o]
        local base = d.customParams.dasar or d.name
        -- artillery needs a spotter and distance, engineers do not fight
        if #d.weapons > 0 and not base:find("artileri") and d.customParams.lontar ~= "1" then
            local best, n, m = 1e9
            for a = 1, 5 do for b = 1, 5 do
                local x, y = a * ours.metalCost, b * d.metalCost
                local score = math.abs(x - y) / math.max(x, y) + (a + b) * .012
                if score < best then best, n, m = score, a, b end
            end end
            foes[#foes + 1] = {d = d, n = n, m = m, won = 0, lost = 0, even = 0, left = 0, them = 0, time = 0, count = 0}
        end
    end
end
local rounds, spots, lanes, round, start = {}, {}, {}, 0, 0
for _ = 1, REPEAT do for _, e in ipairs(foes) do rounds[#rounds + 1] = e end end
local function rough(x, z)
    local lo, hi = 1e9, -1e9
    for a = -300, 300, 60 do for b = -120, 120, 40 do local h = sp.GetGroundHeight(x + a, z + b); lo, hi = math.min(lo, h), math.max(hi, h) end end
    return hi - lo
end
local function health(list)
    local t = 0
    for _, u in ipairs(list) do
        if sp.ValidUnitID(u) and not sp.GetUnitIsDead(u) then local h, m = sp.GetUnitHealth(u); t = t + h / m / #list end
    end
    return t
end
local function row(d, n, team, x, z, facing, tx)
    local list = {}
    for k = 1, n do
        local at = z + (k - (n + 1) / 2) * 9 * 8
        local u = sp.CreateUnit(d.id, x, sp.GetGroundHeight(x, at), at, facing, team)
        if u then list[#list + 1] = u; sp.GiveOrderToUnit(u, CMD.FIGHT, {tx, 0, at}, {}) end
    end
    return list
end
local function begin(f)
    round, start, lanes = round + 1, f, {}
    local e = rounds[round]
    -- the table after every pass: slow units do not get through all passes in the time that sim.py gives
    if (round - 1) % #foes == 0 and round > 1 then
        sp.Echo("UJI PUTARAN " .. (round - 1) / #foes)
        local total, count = 0, 0
        for _, q in ipairs(foes) do
            local rate = q.won / math.max(1, q.count) * 100
            total, count = total + rate, count + q.count
            sp.Echo(("UJI D %-24s %d lawan %d: menang %3.0f%% dari %d, sisa kita %2.0f%% lawan %2.0f%%, %.0f dtk"):format(q.d.name, q.n, q.m, rate, q.count, q.left / math.max(1, q.count) * 100, q.them / math.max(1, q.count) * 100, q.time / math.max(1, q.count)))
        end
        sp.Echo(("UJI HASIL OK rata-rata menang %.0f%% dari %d duel"):format(total / math.max(1, #foes), count))
    end
    if not e then sp.Echo("UJI END"); return end
    for i = 1, math.min(20, #spots) do
        local p, way = spots[i], (i + round) % 2 == 0 and 1 or -1
        local ax, bx = p.x - way * APART * 4, p.x + way * APART * 4
        local a = row(e.d, e.m, 0, ax, p.z, way > 0 and 1 or 3, bx)
        local b = row(ours, e.n, 1, bx, p.z, way > 0 and 3 or 1, ax)
        if #a == e.m and #b == e.n then lanes[#lanes + 1] = {a = a, b = b} end
    end
end
function gadget:GameFrame(f)
    if f == 60 then
        for t = 0, 1 do for _, k in ipairs({"ms", "es", "m", "e"}) do sp.SetTeamResource(t, k, 1e6) end end
        for z = 500, Game.mapSizeZ - 500, 800 do for x = 600, Game.mapSizeX - 600, 1000 do
            if #sp.GetUnitsInRectangle(x - 600, z - 420, x + 600, z + 420) == 0 then spots[#spots + 1] = {x = x, z = z, d = rough(x, z)} end
        end end
        table.sort(spots, function(a, b) return a.d < b.d end)
        begin(f)
        return
    end
    if f < 60 or #lanes == 0 or f % 5 ~= 0 then return end
    local busy, e = 0, rounds[round]
    for _, l in ipairs(lanes) do
        if not l.done then
            local a, b = health(l.a), health(l.b)
            if a <= 0 or b <= 0 or f - start > LIMIT then
                l.done, e.count, e.time, e.left, e.them = true, e.count + 1, e.time + (f - start) / 30, e.left + b, e.them + a
                if b > 0 and a <= 0 then e.won = e.won + 1 elseif a > 0 and b <= 0 then e.lost = e.lost + 1 else e.even = e.even + 1 end
            else busy = busy + 1 end
        end
    end
    if busy == 0 then
        for _, l in ipairs(lanes) do for _, t in ipairs({l.a, l.b}) do for _, u in ipairs(t) do if sp.ValidUnitID(u) then sp.DestroyUnit(u, false, true) end end end end
        begin(f)
    end
end
