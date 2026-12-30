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
-- Ground explosion Unity draws for each weapon: size * 10 + variation (0 = any of the three; 1 burst of earth,
-- 2 fireball, 3 wide burst). Sizes: 0 bullet, 1 small, 2 light gun, 3 medium gun, 4 heavy gun and artillery, 5 Tech 2 gun.
-- Looks only: damage and its area stay in the weapon defs. Weapons not listed here follow the rule in blastOf.
local blasts = {rts_robot_roket_f2_1 = 20,   -- 88 a rocket, but still a squad's rocket
    rts_robot_anti_armor_t2_f2 = 30,   -- 55 by default, 130 to the armour it is made for
    rts_heavy_tank_f2_rel = 30}        -- the heavy slug where it ends
local blastProfiles = {}
local function blastOf(def, style)
    if blasts[def.name] then return blasts[def.name] end
    if style == "kecil" or style == "smg_biru" or style == "smg_merah" or style == "smg_putih" or style == "laser" or style == "gentel" then return 0 end
    if style == "artileri" or style == "roket_t2" then return 40 end
    if style == "roket_kecil" then return 10 end
    if style == "rel" then return 20 end           -- a small slug: a hard hit, but no shell that explodes
    local damage = def.damages and def.damages[0] or 50
    return damage < 10 and 10 or damage < 82 and 20 or damage < 125 and 30 or damage < 190 and 40 or 50
end
local projectileProfiles = {}
local rotaryWeapon
local mediumTank, mediumCannon
-- Tanks whose extra weapons (machine guns) must not kick the main barrel: unitDefID -> main weapon def.
local mainGunOnly = {}
local forwarded = {v2_muzzle = true, v2_death = true, v2_impact = true, v2_hit_unit = true, rts_benturan = true, laser = true,
    rel = true, tembus = true}
-- These two end with GetGameFrame(), which returns two numbers; what this gadget appends must keep its place. (With the
-- eighth value of v2_impact Unity took every bullet in the dirt for a hit on a unit.)
local valueCount = {
    v2_impact = 7,      -- x, y, z, projectile, small, ground, frame
    v2_hit_unit = 10,   -- x, y, z, normal, velocity, projectile
}
-- Hitscan lasers (fx_unity = "laser", Sniper Mech F1): no projectile sample; Explosion reports muzzle -> hit instead.
local laserWeapons = {}
-- A BeamLaser with beamtime fires every frame of the beam (about 10 explosions per shot): one event per shot.
local lastLaser = {}
-- Railguns (fx_unity = "rel", Rail Skirmisher F2) are hitscan too, with one hit per shot. The shot is noted when the beam is
-- made (muzzle, direction) and reported when it hits: owner, weapon, muzzle, end, frame, what it met (0 nothing, 1 unit or
-- building, 2 open ground, 3 a house of the map), size of the hit. A beam that meets nothing gives no Explosion: reported one
-- frame later.
-- A slug that goes through everything in line (customparam tembus) is worked out and reported by recoil_tembus.lua.
local railWeapons, rails, piercing = {}, {}, {}
local function reportRail(owner, x, y, z, what)
    local shot = rails[owner]
    rails[owner] = nil
    GG.ExperimentalCombatEvent("rel", owner, shot.weapon, shot.x, shot.y, shot.z, x, y, z, shot.frame, what,
        what > 0 and blastProfiles[shot.weapon] or 0)
end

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

local impactX, impactY, impactZ, impactOwner, impactWeapon
local impactWall = false   -- a house, ruin or wreck of the map stopped the shot (Tools/recoil_penghalang.lua)
local function isTerrainContact(x, y, z)
    if x == nil or impactWall then return false end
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
        for i = 1, valueCount[action] or select("#", ...) do
            local value = select(i, ...)
            fields[#fields + 1] = value == nil and "-1" or tostring(value)
        end
        if action == "v2_muzzle" then
            local weapon = select(10, ...)
            -- fx_unity: a Unity-only look on top of fx_jejak (the v3 effects keep reading fx_jejak).
            fields[#fields + 1] = WeaponDefs[weapon].customParams.fx_unity or WeaponDefs[weapon].customParams.fx_jejak
            fields[#fields + 1] = GG.ReguShooter ~= nil and tostring(GG.ReguShooter) or "-1"
            if GG.ReguTube then fields[#fields + 1] = "T" .. GG.ReguTube end   -- the tube of a trooper's launcher
            if rotaryWeapon and weapon == rotaryWeapon.id then fields[#fields + 1] = "rotary" end
        -- Every hit ends with "open ground" (true / false, or wall) and the size of its explosion (blastOf).
        elseif action == "rts_benturan" then
            -- The original ground event snaps y to terrain, so use the original explosion coordinates.
            fields[#fields + 1] = impactWall and "wall" or tostring((...) ~= "baja" and isTerrainContact(impactX, impactY, impactZ))
            fields[#fields + 1] = tostring(blastProfiles[impactWeapon] or 30)
        elseif action == "v2_impact" then
            fields[#fields + 1] = impactWall and "wall" or tostring(select(6, ...) == true and isTerrainContact(...))
            fields[#fields + 1] = tostring(blastProfiles[impactWeapon] or (select(5, ...) and 0 or 20))
        elseif action == "v2_hit_unit" then
            fields[#fields + 1] = tostring(blastProfiles[impactWeapon] or 40)
            if impactWall then fields[#fields + 1] = "wall" end
        end
        combatEvents[#combatEvents + 1] = table.concat(fields, ",")
        if #combatEvents > 192 then table.remove(combatEvents, 1) end
        combatDirty = true
    end
    GG.ExperimentalBlast = function(weapon) return blastProfiles[weapon] end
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
        if style == "rel" then railWeapons[id] = def.range end
        piercing[id] = def.customParams.tembus ~= nil
        local scale = enlarged[id] and 2 or 1
        projectileProfiles[id] = string.format("%s,%.2f", style, scale)
        blastProfiles[id] = blastOf(def, style)
        Script.SetWatchProjectile(id, true)
        Script.SetWatchExplosion(id, true)
    end
end

function gadget:Shutdown()
    GG.ExperimentalCombatEvent, GG.ExperimentalBlast = nil, nil
end

function gadget:ProjectileCreated(id, owner, weapon)
    if weapon and laserWeapons[weapon] then return end
    if weapon and railWeapons[weapon] then
        local x, y, z = sp.GetProjectilePosition(id)
        if not (owner and x) then return end
        if not piercing[weapon] then
            local dx, dy, dz = sp.GetProjectileDirection(id)
            rails[owner] = {weapon = weapon, frame = sp.GetGameFrame(), x = x, y = y, z = z, dx = dx, dy = dy, dz = dz}
        end
    elseif weapon then
        live[id] = projectileProfiles[weapon]
    end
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

function gadget:Explosion(weapon, x, y, z, owner, projectile)
    impactWall = sp.ExperimentalSolidStopped ~= nil and sp.ExperimentalSolidStopped(projectile)
    if laserWeapons[weapon] and owner and GG.ExperimentalCombatEvent then
        local pieces = sp.GetUnitPieceMap(owner)
        local mx, my, mz = sp.GetUnitPiecePosDir(owner, pieces and pieces.moncong or 1)
        local frame = sp.GetGameFrame()
        if mx and frame - (lastLaser[owner] or -100) > 20 then
            lastLaser[owner] = frame
            GG.ExperimentalCombatEvent("laser", owner, mx, my, mz, x, y, z, frame)
        end
    end
    impactX, impactY, impactZ, impactOwner, impactWeapon = x, y, z, owner, weapon
    if railWeapons[weapon] and owner and rails[owner] then
        reportRail(owner, x, y, z, impactWall and 3 or isTerrainContact(x, y, z) and 2 or 1)
    end
    impacts[#impacts+1] = string.format("%.2f,%.2f,%.2f", x, y, z)
    return false
end

function gadget:GameFrame(frame)
    for owner, shot in pairs(rails) do
        if shot.frame < frame then
            local far = railWeapons[shot.weapon]
            reportRail(owner, shot.x + shot.dx * far, shot.y + shot.dy * far, shot.z + shot.dz * far, 0)
        end
    end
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
