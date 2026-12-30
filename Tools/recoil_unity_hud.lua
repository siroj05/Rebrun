-- HUD data for Unity, the same content as the final v3 HUD (rts-pc-v3 game/RTSPC.sdd/LuaUI/hud.lua): command list
-- with states, build options, factory queue, production activity, resources, Deathmatch score, rally point and the
-- one-second info card. Unity only draws it. Copied to LuaUI/experimental_hud.lua by prepare_recoil_live.py.
local sp = Spring
local M = {}
local elmoPerMeter = 8
local minArtileri = VFS.FileExists("gamedata/lontar.lua") and VFS.Include("gamedata/lontar.lua").jarakMin or 0

local peran = {
    medium_tank = "Frontline tank", robot_insinyur = "Construction unit",
    tank_ringan = "Fast raider", medium_tank_destroyer = "Anti-tank",
    pengintai = "Reconnaissance", artileri_ringan = "Indirect fire", medium_artileri = "Siege barrage",
    medium_artileri_f2 = "Mobile area artillery",
    robot_infanteri = "Burst-fire infantry", robot_roket = "Anti-armor infantry",
    inti_komando = "Headquarters", pabrik_kendaraan = "Vehicle production",
    pabrik_robot = "Robot production",
    ekstraktor_besi = "Iron production", pompa_minyak = "Energy generation",
    konverter_besi = "Energy to iron",
    radar = "Early warning", menara_pertahanan = "Ground defense",
}
local sandi = {
    pengintai = {"Elster", "Spähwagen \"Elster\""},
    tank_ringan = {"Dachs", "Leichter Kampfwagen \"Dachs\""},
    medium_tank = {"Keiler", "Kampfwagen \"Keiler\""},
    medium_tank_destroyer = {"Habicht", "Jagdwagen \"Habicht\""},
    artileri_ringan = {"Donner", "Feldhaubitze \"Donner\""},
    medium_artileri = {"Gewitter", "Mittlere Feldhaubitze \"Gewitter\""},
}
local ikonUnit = VFS.FileExists("gamedata/ikon_unit.lua") and VFS.Include("gamedata/ikon_unit.lua") or {}
for _, ud in pairs(UnitDefs) do
    local dasar = ud.customParams.dasar
    if dasar then
        peran[ud.name] = peran[ud.name] or peran[dasar]
        ikonUnit[ud.name] = ikonUnit[ud.name] or ikonUnit[dasar]
    end
end
peran.heavy_tank, ikonUnit.heavy_tank = "Assault tank", "tank"
peran.heavy_tank_f2, ikonUnit.heavy_tank_f2 = "Railgun tank", "tank"
peran.robot_elit_t2_f2 = "Elite infantry"
local idArmor, namaArmor = Game.armorTypes or {}, {}
for nama, id in pairs(idArmor) do namaArmor[id] = nama end

-- Same order, names, help text and state names as the v3 command grid.
local order = {
    {CMD.MOVE, "Move", "Click a destination."},
    {CMD.ATTACK, "Attack", "Choose a target. Shortcut A."},
    {CMD.FIGHT, "Attack Move", "Move while engaging enemies."},
    {CMD.PATROL, "Patrol", "Choose a patrol point."},
    {CMD.GUARD, "Guard", "Choose a unit to guard."},
    {CMD.REPAIR, "Repair", "Choose a damaged unit."},
    {CMD.STOP, "Stop", "Clear current orders."},
    {CMD.WAIT, "Wait", "Pause or resume orders."},
    {CMD.ONOFF, "Power", "Turn the building on or off.", {"Off", "On"}},
    {CMD.FIRE_STATE, "Fire Stance", "Set when the unit fires.", {"Hold Fire", "Return Fire", "Fire at Will"}},
    {CMD.MOVE_STATE, "Move Stance", "Set how freely the unit moves.", {"Hold", "Maneuver", "Roam"}},
    {CMD.REPEAT, "Repeat", "Repeat queued orders.", {"Off", "On"}},
}
M.order = order

local function clean(s)
    return (tostring(s or ""):gsub("[|~;\r\n]", " "))
end

local function angka(value)
    local s = tostring(math.floor(value + 0.5))
    return (s:reverse():gsub("(%d%d%d)", "%1,"):reverse():gsub("^,", ""))
end
local function satu(v) return (string.format("%.1f", v):gsub("%.0$", "")) end

local function batasSenjata(def)
    local lontar = (def.customParams.dasar or def.name) == "artileri_ringan" or def.customParams.lontar == "1"
    -- A weapon's own jarak_min replaces the shared artillery minimum (Artillery Robot: 15 m).
    local jarak, jarakMin, sendiri = 0, 0, false
    for _, slot in ipairs(def.weapons) do
        local weapon = WeaponDefs[slot.weaponDef]
        jarak = math.max(jarak, weapon.range)
        local min = tonumber(weapon.customParams.jarak_min)
        if min then jarakMin, sendiri = math.max(jarakMin, min), true end
    end
    if lontar and not sendiri then jarakMin = minArtileri end
    return jarak, jarakMin
end

local function rentangSenjata(def)
    local jarak, jarakMin = batasSenjata(def)
    if jarak == 0 then return "" end
    if jarakMin > 0 then
        return string.format("Range %d–%d m", jarakMin / elmoPerMeter, jarak / elmoPerMeter)
    end
    return string.format("Range %d m", jarak / elmoPerMeter)
end

-- CARD|defId|role|range|short name|card title|card subtitle|type icon|label~value;label~value...
function M.Card(def)
    local baris = {}
    local function tambah(kiri, kanan) baris[#baris + 1] = clean(kiri) .. "~" .. clean(kanan) end
    local armor = namaArmor[def.armorType]
    tambah("HP", angka(def.health))
    tambah("Armor", armor == "berat" and "Heavy" or (armor == "bangunan" and "Structure" or "Light"))
    if def.speed and def.speed > 0 then tambah("Speed", satu(def.speed / elmoPerMeter) .. " m/s") end
    local w = def.weapons[1] and WeaponDefs[def.weapons[1].weaponDef]
    if w then
        -- the same gun twice (Raider Car): one on each side, and the rows below are for one of them
        if def.weapons[2] and def.weapons[2].weaponDef == def.weapons[1].weaponDef then tambah("Guns", "2, one per side") end
        local burst = (w.salvoSize or 1) > 1 and (" ×" .. w.salvoSize) or ""
        -- A squad weapon with a magazine fires single rounds: × the troopers that carry it (customParams.regu_jenis).
        local isi = tonumber(w.customParams.regu_isi)
        if isi then
            local _, orang = (def.customParams.regu_jenis or ""):gsub("1", "")
            burst = orang > 1 and (" ×" .. orang) or ""
        end
        local ringan = w.damages[idArmor.ringan or 0] or w.damages[0] or 0
        local berat = w.damages[idArmor.berat or 0] or ringan
        local infanteri = idArmor.anti_swarm_infanteri and w.damages[idArmor.anti_swarm_infanteri]
        if infanteri and infanteri > ringan then
            tambah("Damage", string.format("%.2f%s light · %.2f%s heavy", ringan, burst, berat, burst))
            tambah("Vs. infantry", string.format("%.2f", infanteri) .. burst)
        else
            tambah("Damage", angka(ringan) .. burst .. " light · " .. angka(berat) .. burst .. " heavy")
        end
        local tembus = tonumber(w.customParams.tembus)      -- a slug that goes through everything in line
        if tembus then tambah("Pierces", string.format("all in line, -%d%% each", math.floor((1 - tembus) * 100 + .5))) end
        local bonusEkonomi = tonumber(w.customParams.bonus_ekonomi)
        if bonusEkonomi then
            local struktur = w.damages[idArmor.bangunan or 0] or ringan
            tambah("Vs. economy", satu(struktur * bonusEkonomi) .. burst)
        end
        local reload = string.format("%.2f", w.reload):gsub("0+$", ""):gsub("%.$", "")
        tambah("Reload", isi and string.format("%d shots %s s apart, then %s s", isi, satu(tonumber(w.customParams.regu_jeda)),
            satu(tonumber(w.customParams.regu_muat))) or reload .. " s")
        local maks, mini = batasSenjata(def)
        tambah("Range", (mini > 0 and (angka(mini / elmoPerMeter) .. "–") or "") .. angka(maks / elmoPerMeter) .. " m")
    end
    local jammer = def.radarDistanceJam or def.jammerRadius or 0
    if jammer > 0 then tambah("Radar jammer", angka(jammer / elmoPerMeter) .. " m radius") end
    tambah("Cost", angka(def.metalCost) .. " iron · " .. angka(def.energyCost) .. " energy")
    tambah("Build time", satu(def.buildTime / 30) .. " s")
    local nama = sandi[def.name] and sandi[def.name][2] or def.humanName
    local tipe = (def.tooltip and def.tooltip ~= "" and def.tooltip ~= def.humanName) and def.tooltip or peran[def.name] or ""
    local sub = (sandi[def.name] and (def.humanName .. " · ") or "") .. tipe
    local short = sandi[def.name] and sandi[def.name][1] or def.humanName
    return table.concat({"CARD", def.id, clean(peran[def.name] or peran[def.customParams.dasar] or ""), clean(rentangSenjata(def)),
        clean(short), clean(nama), clean(sub), ikonUnit[def.name] or "", table.concat(baris, ";")}, "|")
end

local function sumber(tim, resource)
    local stok, _, pull, masuk, keluar = sp.GetTeamResources(tim, resource)
    stok, masuk, keluar = stok or 0, masuk or 0, keluar or 0
    return string.format("%.1f|%.2f|%.2f|%.2f", stok, masuk, keluar, math.max(0, (pull or 0) - masuk))
end

-- HUD|frame|iron stock|in|out|need|energy stock|in|out|need|left0|start0|left1|start1|winner|
--     commands (cmd~state index~state count~disabled;...)|factory 0/1|builds (defId~disabled;...)|
--     queue (defId~count;...)|activity (defId~progress~own 0/1)|rally (x~y~z)|
--     unit seats used (a squad counts every trooper)~unit cap
function M.Line(team, selection, frame)
    local units = {}
    for _, id in ipairs(selection) do
        if sp.ValidUnitID(id) and not sp.GetUnitIsDead(id) and sp.GetUnitTeam(id) == team then units[#units + 1] = id end
    end
    local descs, seenBuild, builds, pabrik = {}, {}, {}, false
    for _, id in ipairs(units) do
        for _, desc in ipairs(sp.GetUnitCmdDescs(id) or {}) do
            if desc.id < 0 and UnitDefs[-desc.id] then
                if not seenBuild[desc.id] then
                    seenBuild[desc.id] = true
                    builds[#builds + 1] = (-desc.id) .. "~" .. (desc.disabled and 1 or 0)
                    pabrik = pabrik or desc.type == CMDTYPE.ICON
                end
            elseif not desc.hidden and not descs[desc.id] then
                descs[desc.id] = desc
            end
        end
    end
    local commands = {}
    for _, item in ipairs(order) do
        local desc = descs[item[1]]
        if desc then
            local indeks = item[4] and (tonumber(desc.params[1]) or 0) + 1 or 0
            commands[#commands + 1] = table.concat({item[1], indeks, item[4] and #item[4] or 0, desc.disabled and 1 or 0}, "~")
        end
    end
    local queue, activity, rally = {}, "", ""
    local pertama = units[1]
    if pertama and #units == 1 then
        local def = UnitDefs[sp.GetUnitDefID(pertama)]
        if def and def.isFactory then
            local cmd, _, _, x, y, z = sp.GetUnitCurrentCommand(pertama, -1)
            if x and y and z and (cmd == CMD.MOVE or cmd == CMD.PATROL or cmd == CMD.FIGHT) then
                rally = string.format("%.1f~%.1f~%.1f", x, y, z)
            end
        end
        local totals = {}
        for _, kelompok in pairs(sp.GetFactoryCounts(pertama) or {}) do
            if type(kelompok) == "table" then
                for id, jumlah in pairs(kelompok) do totals[id] = (totals[id] or 0) + jumlah end
            end
        end
        for id, jumlah in pairs(totals) do queue[#queue + 1] = id .. "~" .. jumlah end
        local inBuild = sp.GetUnitIsBeingBuilt(pertama)
        local target = inBuild and pertama or sp.GetUnitIsBuilding(pertama)
        if target then
            local _, _, _, _, progres = sp.GetUnitHealth(target)
            local tdef = sp.GetUnitDefID(target)
            if tdef and progres and progres < 1 then
                activity = string.format("%d~%.3f~%d", tdef, progres, inBuild and 1 or 0)
            end
        end
    end
    local function rule(name) return sp.GetGameRulesParam(name) or 0 end
    return table.concat({"HUD", frame, sumber(team, "metal"), sumber(team, "energy"),
        rule("deathmatch_sisa_0"), math.max(1, rule("deathmatch_awal_0")),
        rule("deathmatch_sisa_1"), math.max(1, rule("deathmatch_awal_1")),
        sp.GetGameRulesParam("deathmatch_pemenang") or -1,
        table.concat(commands, ";"), pabrik and 1 or 0, table.concat(builds, ";"), table.concat(queue, ";"),
        activity, rally, (sp.GetTeamRulesParam(team, "unit_cap_used") or 0) .. "~" .. rule("unit_cap")}, "|")
end

return M
