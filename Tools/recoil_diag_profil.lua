-- Diagnostic only (copied when EXPERIMENTAL_DIAG_PROFIL=1). Every 900 frames:
--   synced:   DIAGGAD  time per gadget call-in since the last dump (wrapper per gadget file, see wrap_gadgets_for_timing)
--   unsynced: DIAGPROF the Recoil profiler timers that took the most time since the last dump
-- Used to see what costs simulation time on big maps (4v4, 3 km).
-- Layer -1000: first in the RecvFromSynced list, which stops at the first gadget returning true.
function gadget:GetInfo() return {name = "Profiler Diagnostic", layer = -1000, enabled = true} end

if gadgetHandler:IsSyncedCode() then
    -- Synced Lua has no timer. SendToUnsynced runs the unsynced handler at once, so the unsynced half times each
    -- wrapped call-in (inclusive of nested call-ins) with Spring.GetTimer.
    local send = SendToUnsynced

    -- DIAGSUM: units per team and a position checksum. Two engine builds that simulate identically print the same
    -- lines at the same frames (used to prove a Recoil fork build matches the official one).
    -- DIAGREGU2 every 30 frames: hash of every squad's trooper positions (regu_pos) and yaws (regu_hadap), so a
    -- squad movement port that differs shows up at once (hash kept below 2^24: exact in float Lua).
    local function hash(h, text)
        for k = 1, #text do h = (h * 31 + text:byte(k)) % 65521 end
        return h
    end
    -- DIAGARC: per projectile style, how high shells climb above their first sample (from experimental_shots).
    local flying, arcCount, arcPeak, arcMax = {}, {}, {}, {}
    local function trackArcs()
        local seen = {}
        for entry in (Spring.GetGameRulesParam("experimental_shots") or ""):gmatch("[^;]+") do
            local _, y, id, style = entry:match("^([^,]+),([^,]+),[^,]+,[^,]+,[^,]+,[^,]+,(%d+),([^,]*)")
            if id then
                y = tonumber(y)
                local f = flying[id]
                if not f then f = {y0 = y, top = y, style = style} flying[id] = f end
                if y > f.top then f.top = y end
                seen[id] = true
            end
        end
        for id, f in pairs(flying) do
            if not seen[id] then
                local peak = (f.top - f.y0) / 8
                arcCount[f.style] = (arcCount[f.style] or 0) + 1
                arcPeak[f.style] = (arcPeak[f.style] or 0) + peak
                if peak > (arcMax[f.style] or -1) then arcMax[f.style] = peak end
                flying[id] = nil
            end
        end
    end
    function gadget:GameFrame(frame)
        trackArcs()
        if frame % 900 == 0 then
            local parts = {}
            for style, n in pairs(arcCount) do parts[#parts + 1] = string.format("%s:%d/%.1f/%.1f", style, n, arcPeak[style] / n, arcMax[style]) end
            table.sort(parts)
            Spring.Echo(string.format("DIAGARC f=%d %s", frame, table.concat(parts, " ")))
            arcCount, arcPeak, arcMax = {}, {}, {}
        end
        if frame % 30 == 0 then
            local hp, hy, n = 0, 0, 0
            for _, unit in ipairs(Spring.GetAllUnits()) do
                local pos = Spring.GetUnitRulesParam(unit, "regu_pos")
                if type(pos) == "string" then hp = hash(hp, pos); n = n + 1 end
                local yaw = Spring.GetUnitRulesParam(unit, "regu_hadap")
                if type(yaw) == "string" then hy = hash(hy, yaw) end
            end
            Spring.Echo(string.format("DIAGREGU2 f=%d squads=%d pos=%d yaw=%d", frame, n, hp, hy))
        end
        if frame % 300 == 0 then
            -- DIAGPIECE: hash of every unit's piece matrices (script animation: tracks, tyres, legs, turrets).
            local h, pieces = 0, 0
            for _, unit in ipairs(Spring.GetAllUnits()) do
                for i = 1, #(Spring.GetUnitPieceList(unit) or {}) do
                    local m = {Spring.GetUnitPieceMatrix(unit, i)}
                    if m[1] then
                        h = hash(h, string.format("%.3f%.3f%.3f%.3f%.3f%.3f%.3f%.3f%.3f%.2f%.2f%.2f",
                            m[1], m[2], m[3], m[5], m[6], m[7], m[9], m[10], m[11], m[13], m[14], m[15]))
                        pieces = pieces + 1
                    end
                end
            end
            Spring.Echo(string.format("DIAGPIECE f=%d pieces=%d hash=%d", frame, pieces, h))
        end
        if frame % 900 ~= 0 then return end
        send("diagdump", frame)
        local perTeam, sum = {}, 0
        for _, unit in ipairs(Spring.GetAllUnits()) do
            local team = Spring.GetUnitTeam(unit)
            perTeam[team + 1] = (perTeam[team + 1] or 0) + 1
            local x, y, z = Spring.GetUnitPosition(unit)
            if x then sum = (sum + math.floor(x * 16) * 3 + math.floor(y * 16) * 5 + math.floor(z * 16) * 7) % 1000000007 end
        end
        local counts = {}
        for team = 1, 8 do counts[team] = perTeam[team] or 0 end
        Spring.Echo(string.format("DIAGSUM f=%d teams=%s pos=%d", frame, table.concat(counts, ","), sum))
        -- Unit cap (recoil_batas_unit.lua): used seats, and the same number counted unit by unit.
        local seats, check = {}, {}
        for team = 1, 8 do
            seats[team] = Spring.GetTeamRulesParam(team - 1, "unit_cap_used") or -1
            check[team] = 0
            for _, unit in ipairs(Spring.GetTeamUnits(team - 1) or {}) do
                check[team] = check[team] + math.max(1, tonumber(UnitDefs[Spring.GetUnitDefID(unit)].customParams.regu) or 1)
            end
        end
        Spring.Echo(string.format("DIAGCAP f=%d seats=%s counted=%s", frame, table.concat(seats, ","), table.concat(check, ",")))
        if Spring.ExperimentalSquadProfile then Spring.Echo(string.format("DIAGCPP f=%d %s", frame, Spring.ExperimentalSquadProfile())) end
    end
    return
end

local timer, diff = Spring.GetTimer, Spring.DiffTimers
local stack, depth, spent = {}, 0, {}

function gadget:RecvFromSynced(kind, value)
    if kind == "diagt0" then
        depth = depth + 1
        stack[depth] = timer()
        return true
    elseif kind == "diagt1" then
        if depth > 0 then
            spent[value] = (spent[value] or 0) + diff(timer(), stack[depth]) * 1000
            depth = depth - 1
        end
        return true
    elseif kind == "diagdump" then
        local rows = {}
        for label, ms in pairs(spent) do rows[#rows + 1] = {label, ms} end
        for label, ms in pairs(GG.diagSpent or {}) do rows[#rows + 1] = {label, ms} end
        GG.diagSpent = {}
        table.sort(rows, function(a, b) return a[2] > b[2] end)
        local parts = {}
        for i = 1, math.min(16, #rows) do parts[#parts + 1] = string.format("%s=%.0f", rows[i][1], rows[i][2]) end
        Spring.Echo(string.format("DIAGGAD f=%d | %s", value, table.concat(parts, " ")))
        spent = {}
    end
end

local names = Spring.GetProfilerRecordNames and Spring.GetProfilerRecordNames() or {}
local last = {}

function gadget:GameFrame(frame)
    if frame % 900 ~= 0 then return end
    -- Timers register on first use (Sim::*, Path::*), so read the names again each dump.
    if Spring.GetProfilerRecordNames then names = Spring.GetProfilerRecordNames() end
    local rows = {}
    for _, name in ipairs(names) do
        local ok, total = pcall(Spring.GetProfilerTimeRecord, name)
        if ok and type(total) == "number" then
            local delta = total - (last[name] or total)
            last[name] = total
            if delta > 0 then rows[#rows + 1] = {name, delta} end
        end
    end
    table.sort(rows, function(a, b) return a[2] > b[2] end)
    local parts = {}
    for i = 1, math.min(18, #rows) do parts[#parts + 1] = string.format("%s=%.0f", rows[i][1], rows[i][2]) end
    local okCap, cap = pcall(Spring.GetTeamMaxUnits, 0)
    Spring.Echo(string.format("DIAGPROF f=%d units=%d cap0=%s | %s", frame, #Spring.GetAllUnits(), okCap and tostring(cap) or "?",
        table.concat(parts, " ")))
end
