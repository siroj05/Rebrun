function gadget:GetInfo()
    -- Capture the hit before v3's effect gadget can consume the Explosion call-in.
    return {name = "Experimental projectile feed", layer = -12, enabled = true}
end
if not gadgetHandler:IsSyncedCode() then return end
local sp = Spring
local live, impacts = {}, {}
local previous = false
local animatedVehicles = {}
local fireEvents, pendingFire, fireSerial = {}, {}, 0
local fxSerial, combatEvents, combatDirty = 0, {}, false
-- Enlarge the main gun tracers of both Tech 2 super-heavy tanks.
local largeShellWeapons = {
    "rts_tank_mbt_t2_f1_meriam_kembar",
    "rts_tank_mbt_t2_f2_meriam",
    "rts_tank_destroyer_t2_f1_meriam",
}
local projectileProfiles = {}
local rotaryWeapon
local mediumTank, mediumCannon
-- Tanks whose extra weapons (machine guns) must not kick the main barrel: unitDefID -> main weapon def.
local mainGunOnly = {}
local forwarded = {v2_muzzle = true, v2_death = true, v2_impact = true, v2_hit_unit = true, rts_benturan = true, laser = true}
-- Hitscan lasers (fx_unity = "laser", Sniper Mech F1): no projectile sample; Explosion reports muzzle -> hit instead.
local laserWeapons = {}
-- A BeamLaser with beamtime fires every frame of the beam (about 10 explosions per shot): one event per shot.
local lastLaser = {}

-- Explosion supplies a position, but no ID for the struck object. Ground-height hits
-- inside a possible collision volume keep the old effect (e.g. a hit on a building's base).
local function overlapsCollider(ids, position, volume, radius, owner, x, y, z)
    for _, id in ipairs(ids) do
        if id ~= owner then
            local bx, by, bz, mx, my, mz = position(id, true)
            mx, my, mz = mx or bx, my or by, mz or bz
            local sx, sy, sz, ox, oy, oz = volume(id)
            if mx and sx then
                local horizontal = math.max(radius(id) or 0, .5 * math.sqrt(sx*sx + sz*sz))
                    + math.sqrt(ox*ox + oz*oz) + 1
                local dx, dz = x - mx, z - mz
                if dx*dx + dz*dz <= horizontal*horizontal and math.abs(y - my - oy) <= sy*.5 + 2 then
                    return true
                end
            end
        end
    end
    return false
end

local impactX, impactY, impactZ, impactOwner
local function isTerrainContact(x, y, z)
    if x == nil then return false end
    local ground = sp.GetGroundHeight(x, z)
    if ground < 0 or math.abs(y - ground) > 1.5 then return false end
    local units = sp.GetUnitsInCylinder(x, z, 128)
    if overlapsCollider(units, sp.GetUnitPosition, sp.GetUnitCollisionVolumeData, sp.GetUnitRadius,
        impactOwner, x, y, z) then return false end
    return not overlapsCollider(sp.GetFeaturesInCylinder(x, z, 128), sp.GetFeaturePosition,
        sp.GetFeatureCollisionVolumeData, sp.GetFeatureRadius, nil, x, y, z)
end

function gadget:Initialize()
    GG.ExperimentalCombatEvent = function(action, ...)
        if not forwarded[action] then return end
        -- A squad round replaced by one from its trooper's slot (recoil_regu.lua): only the replacement shows.
        if action == "v2_muzzle" and GG.ReguSuppress and GG.ReguSuppress[select(11, ...)] then return end
        fxSerial = fxSerial + 1
        local fields = {fxSerial, action}
        for i = 1, select("#", ...) do
            local value = select(i, ...)
            fields[#fields + 1] = value == nil and "-1" or tostring(value)
        end
        if action == "v2_muzzle" then
            local weapon = select(10, ...)
            -- fx_unity: a Unity-only look on top of fx_jejak (the v3 effects keep reading fx_jejak).
            fields[#fields + 1] = WeaponDefs[weapon].customParams.fx_unity or WeaponDefs[weapon].customParams.fx_jejak
            fields[#fields + 1] = GG.ReguShooter ~= nil and tostring(GG.ReguShooter) or "-1"
            if rotaryWeapon and weapon == rotaryWeapon.id then fields[#fields + 1] = "rotary" end
        elseif action == "rts_benturan" and (...) ~= "baja" then
            -- The original ground event snaps y to terrain, so use the original explosion coordinates.
            fields[#fields + 1] = tostring(isTerrainContact(impactX, impactY, impactZ))
        elseif action == "v2_impact" and select(6, ...) then
            fields[#fields + 1] = tostring(isTerrainContact(...))
        end
        combatEvents[#combatEvents + 1] = table.concat(fields, ",")
        if #combatEvents > 192 then table.remove(combatEvents, 1) end
        combatDirty = true
    end
    for _, name in ipairs({"pengintai", "tank_ringan", "medium_tank", "heavy_tank",
            "medium_tank_destroyer", "riot_tank", "artileri_ringan", "medium_artileri"}) do
        for _, key in ipairs({name, name .. "_f2"}) do
            if UnitDefNames[key] then animatedVehicles[UnitDefNames[key].id] = true end
        end
    end
    -- Tech 2 tank F1 (user's Super Heavy model, 2026-12-19): twin main gun instead of the old rotary cannons, so it is
    -- an animated vehicle with a main-gun-only FIRE like the heavy tank. No rotary weapon is left (rotaryWeapon nil).
    rotaryWeapon = WeaponDefNames.rts_tank_mbt_t2_f1_meriam
    if UnitDefNames.tank_mbt_t2_f1 then animatedVehicles[UnitDefNames.tank_mbt_t2_f1.id] = true end
    -- Heavy Tank Destroyer F1 T2 (2026-12-20): casemate gun kicks back, the hull MG does not.
    if UnitDefNames.tank_destroyer_t2_f1 then animatedVehicles[UnitDefNames.tank_destroyer_t2_f1.id] = true end
    mediumTank = UnitDefNames.medium_tank
    if mediumTank then mediumCannon = mediumTank.weapons[1].weaponDef end
    -- Weapon 1 is the main gun of every animated vehicle; its machine guns (weapons 2+) must not kick that barrel
    -- (user 2026-12-18, Heavy Tank F1: "ketika mg nembak main cannon geter"). A rule, not a list: new units are covered.
    for id in pairs(animatedVehicles) do
        local weapons = UnitDefs[id].weapons
        if #weapons > 1 then mainGunOnly[id] = weapons[1].weaponDef end
    end
    local enlarged = {}
    for _, name in ipairs(largeShellWeapons) do
        local weapon = WeaponDefNames[name]
        if weapon then enlarged[weapon.id] = true end
    end
    for id, def in pairs(WeaponDefs) do
        local style = def.customParams.fx_unity or def.customParams.fx_jejak or "meriam"
        if style == "laser" then laserWeapons[id] = true end
        local scale = enlarged[id] and 2 or 1
        projectileProfiles[id] = string.format("%s,%.2f", style, scale)
        Script.SetWatchProjectile(id, true)
        Script.SetWatchExplosion(id, true)
    end
end

function gadget:Shutdown()
    GG.ExperimentalCombatEvent = nil
end

function gadget:ProjectileCreated(id, owner, weapon)
    if weapon and laserWeapons[weapon] then return end
    if weapon then live[id] = projectileProfiles[weapon] end
    if not owner then return end
    local ownerDef = sp.GetUnitDefID(owner)
    -- FIRE drives the main barrel's recoil. The two MG projectiles and their muzzle FX travel separately.
    if mainGunOnly[ownerDef] and weapon ~= mainGunOnly[ownerDef] then return end
    if not animatedVehicles[ownerDef] then
        return
    end
    local pieces = sp.GetUnitPieceMap(owner)
    local muzzle = pieces and pieces.moncong
    if not muzzle then return end
    local x, y, z = sp.GetUnitPiecePosDir(owner, muzzle)
    if not x then return end
    local fired = 1                      -- muzzle number (moncong = 1, moncong_2 = 2, ...): Unity kicks that barrel
    if pieces.moncong_2 then
        local px, py, pz = sp.GetProjectilePosition(id)
        if px then
            local nearest = (x-px)^2 + (y-py)^2 + (z-pz)^2
            local index = 2
            while pieces["moncong_" .. index] do
                local sx, sy, sz = sp.GetUnitPiecePosDir(owner, pieces["moncong_" .. index])
                if sx then
                    local distance = (sx-px)^2 + (sy-py)^2 + (sz-pz)^2
                    if distance < nearest then x, y, z, nearest, fired = sx, sy, sz, distance, index end
                end
                index = index + 1
            end
        end
    end
    fireSerial = fireSerial + 1
    pendingFire[#pendingFire + 1] = string.format("%d,%d,%d,%.3f,%.3f,%.3f,%d",
        fireSerial, sp.GetGameFrame(), owner, x, y, z, fired)
end
function gadget:ProjectileDestroyed(id)
    live[id] = nil
end

function gadget:Explosion(weapon, x, y, z, owner)
    if laserWeapons[weapon] and owner and GG.ExperimentalCombatEvent then
        local pieces = sp.GetUnitPieceMap(owner)
        local mx, my, mz = sp.GetUnitPiecePosDir(owner, pieces and pieces.moncong or 1)
        local frame = sp.GetGameFrame()
        if mx and frame - (lastLaser[owner] or -100) > 20 then
            lastLaser[owner] = frame
            GG.ExperimentalCombatEvent("laser", owner, mx, my, mz, x, y, z, frame)
        end
    end
    impactX, impactY, impactZ, impactOwner = x, y, z, owner
    impacts[#impacts+1] = string.format("%.2f,%.2f,%.2f", x, y, z)
    return false
end

function gadget:GameFrame(frame)
    if combatDirty then
        sp.SetGameRulesParam("experimental_combat_fx", table.concat(combatEvents, ";"))
        sp.SetGameRulesParam("experimental_combat_serial", fxSerial)
        combatDirty = false
    end
    if #pendingFire > 0 then
        for _, event in ipairs(pendingFire) do fireEvents[#fireEvents + 1] = event end
        if #fireEvents > 48 then
            local recent = {}
            for i = #fireEvents - 47, #fireEvents do recent[#recent + 1] = fireEvents[i] end
            fireEvents = recent
        end
        sp.SetGameRulesParam("experimental_vehicle_fire", table.concat(fireEvents, ";"))
        pendingFire = {}
    end
    -- Projectile samples every frame (30 Hz): Unity interpolates between them like the units. At every
    -- third frame (10 Hz) shells visibly jumped on a 60+ fps screen.
    if next(live) or previous then
        local samples = {}
        for id, profile in pairs(live) do
            local x, y, z = sp.GetProjectilePosition(id)
            local vx, vy, vz = sp.GetProjectileVelocity(id)
            if x and vx then
                samples[#samples+1] = string.format("%.2f,%.2f,%.2f,%.3f,%.3f,%.3f,%d,%s", x,y,z,vx,vy,vz,id,profile)
            end
        end
        sp.SetGameRulesParam("experimental_shots", table.concat(samples,";"))
        previous = #samples > 0
    end
    if frame % 3 ~= 0 then return end
    if #impacts > 0 then
        sp.SetGameRulesParam("experimental_impacts", table.concat(impacts,";"))
        sp.SetGameRulesParam("experimental_hit_frame", frame)
        impacts = {}
    end
end
