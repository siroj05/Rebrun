local body = piece("akar")
local rifle = piece("laras")
local muzzle = piece("moncong")
local AIM, LOWER = 1, 2

local function lowerRifle()
    Signal(LOWER)
    SetSignalMask(LOWER)
    Sleep(1500)
    Spring.SetUnitRulesParam(unitID, "sniper_aim", 0, {inlos = true})
    Turn(body, y_axis, 0, math.rad(260))
    Turn(rifle, x_axis, 0, math.rad(260))
end

function script.Create() end
function script.AimFromWeapon() return muzzle end
function script.QueryWeapon() return muzzle end

function script.AimWeapon(_, heading, pitch)
    Signal(AIM)
    Signal(LOWER)
    SetSignalMask(AIM)
    Spring.SetUnitRulesParam(unitID, "sniper_aim", 1, {inlos = true})
    Turn(body, y_axis, heading, math.rad(540))
    Turn(rifle, x_axis, -pitch, math.rad(540))
    WaitForTurn(body, y_axis)
    WaitForTurn(rifle, x_axis)
    StartThread(lowerRifle)
    return true
end

function script.Killed() return 0 end
