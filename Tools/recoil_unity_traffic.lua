-- Applies to both armies in the isolated Unity live test.
function gadget:GetInfo()
    return {name = "Unity tank traffic", layer = 902, enabled = true}
end
if not gadgetHandler:IsSyncedCode() then return end

local sp = Spring
local tanks = {}
local riot = UnitDefNames.riot_tank_f2.id
local halfLength, halfWidth = 3.51 * 8, 1.83 * 8
local clearance = 2 * 8
local lookAhead = 15 * 8

-- Brake along the tank's heading for traffic inside its projected hull
-- corridor. Use the other tank's hull orientation even when it is idle,
-- turning to shoot, or performing a temporary Attack Move attack.
local function followingLimit(tank, ahead, limit)
    if tank == ahead or tank.allyTeam ~= ahead.allyTeam then return limit end
    local dx, dz = ahead.x - tank.x, ahead.z - tank.z
    local distance = dx*tank.fx + dz*tank.fz
    if distance <= 0 or distance >= lookAhead then return limit end
    local parallel = ahead.fx*tank.fx + ahead.fz*tank.fz
    local cross = ahead.fx*tank.fz - ahead.fz*tank.fx
    local side = dx*tank.fz - dz*tank.fx
    local otherWidth = math.abs(parallel)*halfWidth + math.abs(cross)*halfLength
    if math.abs(side) >= halfWidth + otherWidth + 2 then return limit end
    local otherLength = math.abs(parallel)*halfLength + math.abs(cross)*halfWidth
    local leadSpeed = (ahead.vx*tank.fx + ahead.vz*tank.fz) * Game.gameSpeed
    local gap = distance - halfLength - otherLength
    return math.min(limit, math.max(0, leadSpeed + (gap - clearance) * 2))
end

function gadget:UnitCreated(unit, def, team)
    if def ~= riot then return end
    local speed = UnitDefs[def].speed
    tanks[unit] = {allyTeam = select(6, sp.GetTeamInfo(team, false)), normal = speed, limit = speed}
end

function gadget:UnitDestroyed(unit)
    tanks[unit] = nil
end

function gadget:GameFrame(frame)
    if frame == 0 or frame % 3 ~= 0 then return end
    for unit, tank in pairs(tanks) do
        local _
        tank.x, _, tank.z = sp.GetUnitPosition(unit)
        tank.vx, _, tank.vz = sp.GetUnitVelocity(unit)
        local yaw = sp.GetUnitHeading(unit) * (2 * math.pi / 65536)
        tank.fx, tank.fz = math.sin(yaw), math.cos(yaw)
    end
    for unit, tank in pairs(tanks) do
        local limit = tank.normal
        for _, ahead in pairs(tanks) do
            limit = followingLimit(tank, ahead, limit)
        end
        if limit ~= tank.limit and (limit == 0 or limit == tank.normal or math.abs(limit - tank.limit) >= .15) then
            sp.MoveCtrl.SetGroundMoveTypeData(unit, {maxSpeed = limit, maxWantedSpeed = limit})
            tank.limit = limit
        end
    end
end
