-- Check the native cannon pose before Recoil starts a burst.
-- Recoil handles rounds already in the burst with burstControlWhenOutOfArc.
local sp = Spring
local weaponTarget = VFS.Include("gamedata/lontar.lua").target
local facingTolerance = math.cos(math.rad(7))

return function(unit, unitScript)
    local def = UnitDefs[sp.GetUnitDefID(unit)]
    local parts = sp.GetUnitPieceMap(unit)
    local nativeAim, nativeBlock = unitScript.AimWeapon, unitScript.BlockShot
    if not (nativeAim and parts.laras and parts.moncong and unitScript.QueryWeapon) then return end

    local cannons, podRockets, aimed, byHull = {}, {}, {}, {}
    for slot, weapon in ipairs(def.weapons) do
        local wd = WeaponDefs[weapon.weaponDef]
        -- gerbang_bidik = "mati": the script's own WaitForTurn is the gate (Super Heavy F1 rear gun: its barrel points
        -- along the piece's -Z, so the muzzle heading below would always look wrong).
        if wd.customParams and wd.customParams.gerbang_bidik == "mati" then
            -- no gate
        elseif wd.type == "Cannon" then
            cannons[slot] = true
            byHull[slot] = not parts.turret and wd.customParams and wd.customParams.lintasan_artileri == "1"
        elseif wd.customParams and wd.customParams.roket_pasif then
            cannons[slot] = true
            podRockets[slot] = true
        end
    end
    if not next(cannons) then return end

    function unitScript.AimWeapon(weapon, heading, pitch)
        if not cannons[weapon] then return nativeAim(weapon, heading, pitch) end
        aimed[weapon] = false
        local ready = nativeAim(weapon, heading, pitch)
        aimed[weapon] = ready == true
        return ready
    end

    function unitScript.BlockShot(weapon, target, userTarget)
        if nativeBlock and nativeBlock(weapon, target, userTarget) then return true end
        if not cannons[weapon] then return false end
        if not aimed[weapon] then return true end

        -- The target may change before Recoil runs AimWeapon again. Check the real
        -- muzzle heading too. The native script still decides the intended elevation.
        local tx, _, tz = weaponTarget(unit, weapon)
        if not tx then return true end
        local muzzle = unitScript.QueryWeapon(weapon)
        if not muzzle then return true end
        local x, _, z, dx, _, dz = sp.GetUnitPiecePosDir(unit, muzzle)
        if not x then return true end
        -- Measure the target bearing from the aim point (the piece Recoil aims the turret from), not from the muzzle:
        -- side-by-side barrels sit metres off that line (Main Battle Tank F1 twin cannons, 1.6 m) and would otherwise
        -- see a close target outside the tolerance and never fire.
        local from = podRockets[weapon] and (parts.turret or parts.badan)
            or (unitScript.AimFromWeapon and unitScript.AimFromWeapon(weapon))
        if from then
            local ax, _, az = sp.GetUnitPiecePosDir(unit, from)
            if ax then x, z = ax, az end
        end
        local vx, vz = tx - x, tz - z
        local function beside(dirX, dirZ)
            local norm = math.sqrt((dirX * dirX + dirZ * dirZ) * (vx * vx + vz * vz))
            return norm <= .0001 or dirX * vx + dirZ * vz < norm * facingTolerance
        end
        if not beside(dx, dz) then return false end
        if not byHull[weapon] then return true end
        -- Artillery without a turret lines up with its hull. On ground that slopes sideways by 8 degrees its raised barrel then points
        -- 10 degrees beside the target, which nothing can correct: it stood there for good and never fired (2026-12-30). The shell
        -- flies straight to the target either way (lintasan_meriam.lua).
        local frontX, _, frontZ = sp.GetUnitDirection(unit)
        return not frontX or beside(frontX, frontZ)
    end
end
