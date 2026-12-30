-- Five factories with a hatch and a lift. 1: everything it can build, while a car wants to park on the hatch and then on the rim of
-- the open hole. 2: with six engineers helping. 3: with twenty. 4: the economy stops while the lift rises. 5: the order is taken
-- back while the lift rises. The hatch may only open for a unit that is done, and hands it over at ground level.
function gadget:GetInfo() return {name = "ceklis lift", layer = 999, enabled = true} end
if not gadgetHandler:IsSyncedCode() then
    local n = 0
    function gadget:Update() n = n + 1; if n == 5 or n == 60 then Spring.SendCommands("setmaxspeed 30", "setminspeed 30", "speed 30") end end
    return
end
local sp, UNIT = Spring, "@UNIT@"
local def = UnitDefNames[UNIT]
local AXES = {[0] = {0, 1}, {1, 0}, {0, -1}, {-1, 0}}
local HELPERS = {[2] = 6, [3] = 20}
local list, by, stopped, over, early, wrong = {}, {}, false, false, 0, 0
local function say(...) sp.Echo("UJI F " .. string.format(...)) end
local function bad(...) wrong = wrong + 1; sp.Echo("UJI GAGAL " .. string.format(...)) end
local function lift(h) local _, y = sp.GetUnitPiecePosition(h.u, h.map.lift); return y / 8 end
local function leaf(h) local m = {sp.GetUnitPieceMatrix(h.u, h.map.pintu_kanan)}; return math.deg(math.atan2(math.abs(m[2]), m[1])) end
local function progress(id) return id and sp.ValidUnitID(id) and select(5, sp.GetUnitHealth(id)) or 0 end
local function ahead(h, id) local a, x, _, z = AXES[h.f], sp.GetUnitPosition(id); return ((x - h.x) * a[1] + (z - h.z) * a[2]) / 8, ((x - h.x) * a[2] - (z - h.z) * a[1]) / 8 end
local function name(id) return UnitDefs[sp.GetUnitDefID(id)].name end
-- Metres from the middle of the building to the nearest living man of a squad; nil for anything else.
local function nearest(h, id)
    local men, health, n, best = sp.GetUnitRulesParam(id, "regu_pos"), sp.GetUnitRulesParam(id, "regu") or "", 0, nil
    for x, z in (men or ""):gmatch("([%-%d%.]+),([%-%d%.]+)") do
        n = n + 1
        local far = math.sqrt((x - h.x) ^ 2 + (z - h.z) ^ 2) / 8
        if health:sub(n, n) ~= "0" and far < (best or 1e9) then best = far end
    end
    return best
end

-- Where Unity draws the men of a squad (squadOffsets in recoil_unity_faction2.lua): regu_pos, and before that the first corner of their boxes.
local function men(id)
    local out, map = {}, sp.GetUnitPieceMap(id)
    for x, z in (sp.GetUnitRulesParam(id, "regu_pos") or ""):gmatch("([%-%d%.]+),([%-%d%.]+)") do out[#out + 1] = {tonumber(x) / 8, tonumber(z) / 8} end
    if #out > 0 then return out end
    for i = 1, tonumber(UnitDefs[sp.GetUnitDefID(id)].customParams.regu) do
        local x, _, z = sp.GetUnitPiecePosDir(id, map["kena_" .. (i - 1)])
        out[i] = {x / 8, z / 8}
    end
    return out
end
-- A squad must walk off the lift from where its men stand: no jumps on the frame it is handed over, nobody inside a comrade.
local walks = {}
local function follow(f)
    for id, w in pairs(walks) do
        local now = sp.ValidUnitID(id) and men(id) or w.at
        for i, m in ipairs(now) do
            local far = math.sqrt((m[1] - w.at[i][1]) ^ 2 + (m[2] - w.at[i][2]) ^ 2)
            if far > w.far then w.far, w.when = far, f - w.f end
            if not w.go[i] and math.sqrt((m[1] - w.first[i][1]) ^ 2 + (m[2] - w.first[i][2]) ^ 2) > .1 then w.go[i] = f - w.f end
            for j = 1, i - 1 do w.near = math.min(w.near, math.sqrt((m[1] - now[j][1]) ^ 2 + (m[2] - now[j][2]) ^ 2)) end
        end
        w.at = now
        if f >= w.f + 120 or not sp.ValidUnitID(id) then
            for i = 1, #now do w.go[i] = w.go[i] or -1 end
            say("    regu %d: langkah terpanjang %.2f m dalam satu frame (frame ke-%d), prajurit terdekat %.2f m, berangkat di frame %s", id, w.far, w.when or 0, w.near, table.concat(w.go, " "))
            if w.far > .3 then bad("prajuritnya meloncat %.2f m waktu diserahkan", w.far) end
            walks[id] = nil
        end
    end
end

function gadget:UnitCreated(id, _, _, builder)
    local h = builder and by[builder]
    if h then h.made, h.born, h.n, h.starts = id, sp.GetGameFrame(), h.n + 1, nil end
end
function gadget:UnitFinished(id)
    for i, h in ipairs(list) do if h.made == id then
        local f = sp.GetGameFrame()
        local _, y = sp.GetUnitPosition(id)
        local top, open, step = lift(h), leaf(h), (y - h.y) / 8
        say("pabrik %d hadap %d, %s: %.1f dtk, pintu mulai buka di progres %.4f, %d frame sebelum diserahkan; lift %.2f m, daun %.0f derajat, %.2f m dari lantai",
            i, h.f, name(id), (f - h.born) / 30, h.p or -1, f - (h.starts or f), top, open, step)
        if math.abs(top - .05) > .01 or open < 114.9 or math.abs(step) > .02 or (h.p or 0) < .999 then bad("%s diserahkan sebelum liftnya di atas", name(id)) end
        local work = UnitDefs[sp.GetUnitDefID(id)].buildTime / def.buildSpeed
        local plain = work + 4
        if stopped and h.born + work * 30 > stopped then plain = plain + math.max(0, stopped + 150 - math.max(h.born, stopped)) / 30 end   -- made during the stop
        if not HELPERS[i] and i ~= 4 and math.abs((f - h.born) / 30 - plain) > .6 then bad("%s butuh %.1f dtk, seharusnya %.1f", name(id), (f - h.born) / 30, plain) end
        h.last, h.done, h.left = id, f, nil
        if UnitDefs[sp.GetUnitDefID(id)].customParams.regu then
            local at = men(id)
            walks[id] = {f = f, at = at, first = at, far = 0, near = 1e9, go = {}}
            local text = {}
            for k, m in ipairs(at) do text[k] = string.format("%.2f %.2f", ((m[1] - h.x / 8) * AXES[h.f][2] - (m[2] - h.z / 8) * AXES[h.f][1]), ((m[1] - h.x / 8) * AXES[h.f][1] + (m[2] - h.z / 8) * AXES[h.f][2])) end
            say("    berdiri di lift (samping, depan dari pusat gedung): %s", table.concat(text, "; "))
        end
    end end
end
function gadget:UnitDestroyed(id)
    for i, h in ipairs(list) do if h.made == id and id ~= h.last then h.gone = sp.GetGameFrame(); say("pabrik %d: %s batal, lift %.2f m", i, name(id), lift(h)) end end
end

local function build(n, hx, hz)
    local reach = math.max(def.xsize, def.zsize) * 4 + 170
    for ring = 40, 260, 6 do for i = 0, 23 do
        local x, z = math.floor((hx + math.cos(i / 24 * 6.283) * ring * 8) / 16) * 16, math.floor((hz + math.sin(i / 24 * 6.283) * ring * 8) / 16) * 16
        if x > 400 and z > 400 and x < Game.mapSizeX - 400 and z < Game.mapSizeZ - 400 and #sp.GetUnitsInRectangle(x - reach, z - reach, x + reach, z + reach) == 0
            and sp.TestBuildOrder(def.id, x, sp.GetGroundHeight(x, z), z, n % 4) == 2 then
            local u = sp.CreateUnit(def.id, x, sp.GetGroundHeight(x, z), z, n % 4, 0)
            local bx, y, bz = sp.GetUnitPosition(u)
            local h = {u = u, x = bx, y = y, z = bz, f = n % 4, map = sp.GetUnitPieceMap(u), n = 0}
            local _, low, along = sp.GetUnitPiecePosition(u, h.map.lift)
            h.low, h.rim = low / 8, along + sp.GetUnitPieceInfo(u, h.map.lift).max[3]    -- lift at rest (m), front edge of the hole (elmos)
            list[#list + 1], by[u] = h, h
            return
        end
    end end
end

local function start()
    for _, k in ipairs({"ms", "es", "m", "e"}) do sp.SetTeamResource(0, k, 1e6) end
    local hx, hz = Game.mapSizeX / 2, Game.mapSizeZ / 2
    for _, id in ipairs(sp.GetTeamUnits(0)) do if name(id):find("inti_komando") then hx, _, hz = sp.GetUnitPosition(id) end end
    for n = 0, 4 do build(n, hx, hz) end
    for i, h in ipairs(list) do
        local a, all = AXES[h.f], def.buildOptions
        h.orders = i == 5 and 1 or i == 3 and 4 or math.max(2, i == 1 and #all or 0)
        for k = 1, h.orders do sp.GiveOrderToUnit(h.u, -all[(k - 1) % #all + 1], {}, {}) end
        local helpers, back = HELPERS[i] or 0, def.zsize * 4 + 40
        for k = 1, helpers do
            local side = (k - (helpers + 1) / 2) * 30
            local x, z = h.x - a[1] * back + a[2] * side, h.z - a[2] * back + a[1] * side
            local e = sp.CreateUnit("tank_insinyur_f2", x, sp.GetGroundHeight(x, z), z, 0, 0)
            if e then sp.GiveOrderToUnit(e, CMD.GUARD, {h.u}, {}) end
        end
        if i == 1 then h.guest = sp.CreateUnit("raider_f2", h.x + a[1] * (h.rim + 130), h.y, h.z + a[2] * (h.rim + 130), 0, 0) end
    end
end

-- Factory 1: a car is sent onto the shut hatch, and to the rim of the hole once the first unit is out.
local function guest(h, f, p, door)
    local a = AXES[h.f]
    local function go(far) sp.GiveOrderToUnit(h.guest, CMD.MOVE, {h.x + a[1] * far, h.y, h.z + a[2] * far}, {}) end
    if h.made and p > .5 and not h.sent then h.sent = true; go(0) end
    if h.starts and not h.away then
        local at, side = ahead(h, h.guest)
        h.away = math.max(math.abs(at - h.rim / 8 + 5) - 5, math.abs(side) - 5)      -- metres from its middle to the hole, about
        say("mobil waktu pintu mulai membuka: %.1f m di depan pusat gedung, %.1f m ke samping", at, side)
    end
    if h.done and not h.rimmed and f > h.done + 60 then h.rimmed = true; go(h.rim + 12) end
end

-- Why a factory stays open: who is near its hole, and where they want to go.
local function around(i, h)
    say("pabrik %d: lift %.2f m, daun %.0f derajat, unit ke-%d dari %d, progres %.4f", i, lift(h), leaf(h), h.n, h.orders, progress(h.made))
    for _, id in ipairs(sp.GetUnitsInCylinder(h.x, h.z, 160)) do
        if id ~= h.u then
            local at, side = ahead(h, id)
            local c = (sp.GetUnitCommands(id, 1) or {})[1]
            local to = c and #c.params >= 3 and string.format("ke %.1f m di depan, %.1f ke samping", ((c.params[1] - h.x) * AXES[h.f][1] + (c.params[3] - h.z) * AXES[h.f][2]) / 8,
                ((c.params[1] - h.x) * AXES[h.f][2] - (c.params[3] - h.z) * AXES[h.f][1]) / 8) or c and "perintah " .. c.id or "diam"
            say("    %s%s %.1f m di depan, %.1f m ke samping, %s", name(id), id == h.last and " (yang terakhir jadi)" or "", at, side, to)
        end
    end
end

function gadget:GameFrame(f)
    if f == 60 then start() end
    if over then return end
    follow(f)
    for i, h in ipairs(list) do
        local door, p = leaf(h), progress(h.made)
        local was = h.door or 0
        if h.made and not h.starts and door > .1 and was <= .1 then h.starts, h.p = f, p end
        if door > was + .001 and p < .999 and h.made ~= h.last then
            early = early + 1
            if early == 1 then bad("pintu membuka waktu unitnya baru %.4f jadi (pabrik %d, frame %d)", p, i, f) end
        end
        if h.done and not h.left and lift(h) < 0 then
            h.left = f
            local at, side = 0, 0
            if sp.ValidUnitID(h.last) then at, side = ahead(h, h.last) end
            say("pabrik %d: lift turun %.1f dtk setelah %s diserahkan, unitnya %.1f m di depan, %.1f m ke samping", i, (f - h.done) / 30, sp.ValidUnitID(h.last) and name(h.last) or "?", at, side)
            local man = sp.ValidUnitID(h.last) and nearest(h, h.last)
            if man then
                say("    prajurit terdekatnya %.1f m dari pusat gedung, tepi lubang %.1f m", man, h.rim / 8)
                if man < h.rim / 8 then bad("lift turun waktu masih ada prajurit di atasnya") end
            end
        end
        h.door = door
        if h.guest then guest(h, f, p, door) end
        if i == 4 and h.made and not stopped and lift(h) > h.low / 2 then
            stopped = f
            for _, k in ipairs({"m", "e", "ms", "es"}) do sp.SetTeamResource(0, k, 0) end
            say("sumber daya habis waktu lift di %.2f m", lift(h))
        end
        if i == 5 and h.made and not h.taken and lift(h) > h.low / 2 then h.taken = f; sp.GiveOrderToUnit(h.u, -def.buildOptions[1], {}, {"right"}) end
        if not h.shut and (h.gone or h.done and h.last == h.made and h.n == h.orders) and lift(h) < h.low + .01 and door < .1 then
            h.shut = f; say("pabrik %d tertutup %.1f dtk setelah unit terakhirnya %s", i, (f - (h.gone or h.done)) / 30, h.gone and "dibatalkan" or "jadi")
        end
    end
    if stopped and f == stopped + 150 then
        say("5 dtk tanpa sumber daya: lift %.2f m, daun %.0f derajat", lift(list[4]), leaf(list[4]))
        for _, k in ipairs({"ms", "es", "m", "e"}) do sp.SetTeamResource(0, k, 1e6) end
    end
    if f > 100 and f % 30 == 0 then
        local shut, units = 0, 0
        for _, h in ipairs(list) do shut, units = shut + (h.shut and 1 or 0), units + h.n end
        if #list == 5 and shut == 5 or f > 9000 then
            over = true
            for i, h in ipairs(list) do if not h.shut then around(i, h) end end
            if shut < 5 then bad("cuma %d dari 5 pabrik yang tertutup lagi", shut) end
            if list[1] and (list[1].away or 0) < 1 then bad("ada mobil di atas pintunya waktu membuka") end
            sp.Echo(("UJI HASIL %s pintu cuma membuka untuk unit yang sudah jadi, %d unit dari %d pabrik diserahkan rata tanah"):format(wrong == 0 and "OK" or "GAGAL", units - 1, #list))
            sp.Echo("UJI END")
        end
    end
end
