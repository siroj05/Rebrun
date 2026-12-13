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
local forwarded = {v2_muzzle = true, v2_death = true, v2_impact = true, v2_hit_unit = true, rts_benturan = true}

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
            fields[#fields + 1] = WeaponDefs[weapon].customParams.fx_jejak
            fields[#fields + 1] = GG.ReguShooter ~= nil and tostring(GG.ReguShooter) or "-1"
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
    for id in pairs(WeaponDefs) do
        Script.SetWatchProjectile(id, true)
        Script.SetWatchExplosion(id, true)
    end
end

function gadget:Shutdown()
    GG.ExperimentalCombatEvent = nil
end

function gadget:ProjectileCreated(id, owner, weapon)
    if weapon and weapon > 0 then live[id] = WeaponDefs[weapon].customParams.fx_jejak or "meriam" end
    if not owner or not animatedVehicles[sp.GetUnitDefID(owner)] then return end
    local pieces = sp.GetUnitPieceMap(owner)
    local muzzle = pieces and pieces.moncong
    if not muzzle then return end
    local x, y, z = sp.GetUnitPiecePosDir(owner, muzzle)
    if not x then return end
    if pieces.moncong_2 then
        local px, py, pz = sp.GetProjectilePosition(id)
        if px then
            local nearest = (x-px)^2 + (y-py)^2 + (z-pz)^2
            local index = 2
            while pieces["moncong_" .. index] do
                local sx, sy, sz = sp.GetUnitPiecePosDir(owner, pieces["moncong_" .. index])
                if sx then
                    local distance = (sx-px)^2 + (sy-py)^2 + (sz-pz)^2
                    if distance < nearest then x, y, z, nearest = sx, sy, sz, distance end
                end
                index = index + 1
            end
        end
    end
    fireSerial = fireSerial + 1
    pendingFire[#pendingFire + 1] = string.format("%d,%d,%d,%.3f,%.3f,%.3f",
        fireSerial, sp.GetGameFrame(), owner, x, y, z)
end
function gadget:ProjectileDestroyed(id)
    live[id] = nil
end

function gadget:Explosion(_, x, y, z)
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
        for id, style in pairs(live) do
            local x, y, z = sp.GetProjectilePosition(id)
            local vx, vy, vz = sp.GetProjectileVelocity(id)
            if x and vx then
                samples[#samples+1] = string.format("%.2f,%.2f,%.2f,%.3f,%.3f,%.3f,%d,%s", x,y,z,vx,vy,vz,id,style)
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
