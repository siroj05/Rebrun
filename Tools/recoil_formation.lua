-- Squad movement in Recoil map units (8 per metre, 30 simulation ticks per second).
local sp = Spring
local roads = VFS.Include("gamedata/skenario.lua").roads or {}
local formation = {}
local LEAPFROG = false   -- see formation.adjust

-- Match the old and new wedges by element and seniority, independently of roster indices.
-- In the six-member wedge the core owns slots 1 and 5, the wings 2/4 and 3/6.
local function assign(s, shape)
    local leaders, roles, available = {}, {}, {}
    for index, slot in ipairs(shape) do
        local side = slot.x == 0 and 0 or (slot.x < 0 and -1 or 1)
        local leader = leaders[side]
        roles[index] = {side=side, parent=leader or (index > 1 and 1 or nil), lead=not leader}
        leaders[side] = leader or index
    end
    for i, hp in ipairs(s.hp) do available[i] = hp > 0 end
    local order = {}
    -- First retain leaders, then ordinary members on the same side, then fill vacancies.
    for pass = 1, 3 do
        for rank, role in ipairs(roles) do
            if not order[rank] then
                local best, score
                for i, hp in ipairs(s.hp) do
                    local old = s.roles and s.roles[i]
                    local same = old and old.side == role.side
                    if hp > 0 and available[i] and (pass == 3 or (same and (pass == 2 or old.lead == role.lead))) then
                        local distance = old and math.abs(old.side-role.side) or 0
                        local cost = distance*100 + math.abs(i-rank)
                        if not score or cost < score then best, score = i, cost end
                    end
                end
                if best then order[rank], available[best] = best, nil end
            end
        end
    end
    s.order, s.roles, s.leaps = order, {}, {}
    for rank, i in ipairs(order) do
        s.roles[i] = roles[rank]
        local m = s.members[i]
        if m then m.goal, m.next, m.hold = nil, nil, nil end
    end
end

-- Project onto the current path segment, then walk up to two seconds along real path nodes.
local function forecast(unit, s, frame, x, z, fx, fz, speed)
    if not s.pathFrame or frame-s.pathFrame >= 15 then
        s.path, s.pathFrame = sp.GetUnitEstimatedPath(unit), frame
    end
    local path = s.path
    local left = speed*60
    if not path or #path < 2 then return x+fx*left, z+fz*left, fx, fz end
    local start, nearest = 2, math.huge
    for j = 2, #path do
        local a,b = path[j-1],path[j]
        local dx,dz = b[1]-a[1],b[3]-a[3]
        local t = math.max(0, math.min(1, ((x-a[1])*dx+(z-a[3])*dz)/math.max(.01,dx*dx+dz*dz)))
        local d = (a[1]+t*dx-x)^2 + (a[3]+t*dz-z)^2
        if d < nearest then nearest, start = d, j end
        if d < 1 then break end
    end
    for j = start, #path do
        local dx,dz = path[j][1]-x,path[j][3]-z
        local length = math.sqrt(dx*dx+dz*dz)
        if length > .1 then
            fx,fz = dx/length,dz/length
            if length >= left then return x+fx*left,z+fz*left,fx,fz end
            x,z,left = path[j][1],path[j][3],left-length
        end
    end
    return x,z,fx,fz
end

local function context(s, x, z, blocked)
    local row = roads[math.floor(z/16)+1]
    if row and row:byte(math.floor(x/16)+1) == 49 then return "road" end
    for k = 0, 7 do
        local angle = k*math.pi/4
        if blocked(s.boxes, x+math.sin(angle)*30, z+math.cos(angle)*30) then return "tight" end
    end
    return "wide"
end

-- A drag order is associated with its own move, including shift-queued moves.
function formation.face(s, yaw, x, z, frame)
    s.facings = s.facings or {}
    table.insert(s.facings, {yaw=yaw, x=x, z=z, frame=frame})
end

local function destination(unit, s, frame, x, z, fx, fz)
    local cmd,_,tag,gx,_,gz = sp.GetUnitCurrentCommand(unit)
    local travel = (cmd == CMD.MOVE or cmd == CMD.FIGHT or cmd == CMD.PATROL) and gx and gz
    if tag ~= s.tag then
        s.tag, s.pathFrame = tag, nil
        if travel then
            s.dragYaw, s.arrivalYaw = nil, nil
            s.course = math.atan2(gx-x,gz-z)
        elseif cmd then
            s.dragYaw, s.course = nil, nil
        end
    end
    if s.facings and #s.facings > 0 then
        local pendingOrders, matched
        for k = #s.facings, 1, -1 do
            local f = s.facings[k]
            -- Short moves can finish before the next simulation tick.
            if (travel and (f.x-gx)^2+(f.z-gz)^2 < 1)
                or (not cmd and frame-f.frame <= 2 and (x-f.x)^2+(z-f.z)^2 < 24^2) then
                if not matched then s.dragYaw, matched = f.yaw, true end
                table.remove(s.facings,k)
            elseif frame-f.frame > 30 and frame%30 == 0 then
                local pending = false
                pendingOrders = pendingOrders or sp.GetUnitCommands(unit, -1) or {}
                for _, order in ipairs(pendingOrders) do
                    local p = order.params
                    if order.id == CMD.MOVE and p[3] and (f.x-p[1])^2+(f.z-p[3])^2 < 1 then pending = true; break end
                end
                if not pending then table.remove(s.facings,k) end
            end
        end
    end
    local near = travel and (gx-x)^2+(gz-z)^2 < 24^2
    local stopped = s.speed < .04 and not travel
    if not near and not stopped and not (s.finalYaw and not cmd) then
        s.arrivalYaw = nil
        return
    end
    if s.dragYaw then return s.dragYaw,stopped end
    if not s.arrivalYaw then
        local enemyYaw
        for _, id in ipairs(sp.GetUnitsInCylinder(x,z,200)) do
            if not sp.AreTeamsAllied(sp.GetUnitTeam(unit),sp.GetUnitTeam(id)) then
                local state = sp.GetUnitLosState(id,sp.GetUnitAllyTeam(unit))
                if state and state.los then
                    local ex,_,ez = sp.GetUnitPosition(id)
                    enemyYaw = math.atan2(ex-x,ez-z)
                    break
                end
            end
        end
        -- Without a drag or an enemy: the way the squad was walking, not the straight start-goal line (a curved
        -- path used to swing the whole squad round on arrival, user 2026-12-13).
        s.arrivalYaw = s.dragYaw or enemyYaw or s.formYaw or s.course or math.atan2(fx,fz)
    end
    return s.arrivalYaw, stopped
end

-- slots(n) gives the wedge for n members. Returns the wedge in use (its rank order is s.order).
function formation.update(unit, s, slots, frame, x, z, fx, fz, blocked)
    s.frame = frame
    local vx,_,vz = sp.GetUnitVelocity(unit)
    s.speed = math.sqrt(vx*vx + vz*vz)
    -- A fallen member leaves its spot empty while the squad holds (user 2026-12-18: survivors slid into a dead
    -- comrade's slot mid-fight, "gak natural"). The wedge closes up once the squad walks (over .5 m/s), so the move
    -- is part of the march. A member that joins (reinforced at a Command Core) still gets a slot at once.
    local joined, fallen = not s.order, false
    if s.order then
        local inOrder = {}
        for _, i in ipairs(s.order) do
            inOrder[i] = true
            if s.hp[i] <= 0 then fallen = true end
        end
        for i, hp in ipairs(s.hp) do if hp > 0 and not inOrder[i] then joined = true end end
    end
    if joined or (fallen and s.speed > .5*8/30) then assign(s,slots(s.alive)) end
    local shape = slots(#s.order)
    local old, oldYaw = s.settled, s.finalYaw
    s.finalYaw, s.settled = destination(unit,s,frame,x,z,fx,fz)
    if old and (not s.settled or oldYaw ~= s.finalYaw) then
        for _, m in pairs(s.members) do m.hold, m.goal = nil, nil end
    end
    if not s.layout or (s.settled and not old) or (not s.settled and frame%10 == unit%10) then
        s.layout = context(s,x,z,blocked)
    end
    local px,pz,hx,hz = x,z,fx,fz
    if s.finalYaw then
        hx,hz = math.sin(s.finalYaw),math.cos(s.finalYaw)
    elseif s.speed > .04 then
        px,pz,hx,hz = forecast(unit,s,frame,x,z,fx,fz,s.speed)
    end
    -- Formation heading turns smoothly: eased, at most 150 deg/s walking and 90 deg/s when settling at the goal,
    -- so neither a path refresh nor the arrival facing rotates the squad in one go like a vehicle.
    local want = math.atan2(hx,hz)
    s.formYaw = s.formYaw or want
    local turn = (want - s.formYaw + math.pi) % (2*math.pi) - math.pi
    local limit = math.rad(s.finalYaw and 90 or 150)/30
    s.formYaw = s.formYaw + math.max(-limit, math.min(limit, turn*.12))
    hx,hz = math.sin(s.formYaw),math.cos(s.formYaw)
    s.aheadX,s.aheadZ,s.hx,s.hz = px,pz,hx,hz
    -- Follow the actual core leader's deviation, except while it detours. Ease back afterwards.
    local leader = s.members[s.order[1]]
    local ax,az = 0,0
    if leader and leader.baseX and not s.leaps[1] and not s.finalYaw then
        ax,az = leader.x-leader.baseX,leader.z-leader.baseZ
        local limit = math.max(1,math.sqrt(ax*ax+az*az)/8)
        ax,az = ax/limit,az/limit
    end
    s.virtualX = (s.virtualX or 0)*.86 + ax*.14
    s.virtualZ = (s.virtualZ or 0)*.86 + az*.14
    return shape
end

function formation.offset(s, slot, rank)
    -- No column or paired files on roads or in gaps (user 2026-12-13: "gaperlu membentuk baris paralel"): the wedge
    -- only tightens; softening squeezes individual members past whatever is in the way.
    -- Tighten and widen gradually (~1.5 s): switching the scale in one frame jumped the point man's goal 1 m back.
    local target = (s.layout == "tight" or s.layout == "road") and .72 or 1
    if s.scaleFrame ~= s.frame then
        s.scaleFrame = s.frame
        s.scale = s.scale and s.scale + math.max(-.006, math.min(.006, target - s.scale)) or target
    end
    local scale = s.scale
    return slot.x*8*scale,slot.z*8*scale
end

-- Choose an accessible edge of a nearby object. Never move the Recoil command centre.
local function interest(boxes, x, z, hx, hz, clear)
    local best, gx, gz = 22^2
    for _, box in ipairs(boxes) do
        if not box.mobile then
            local dx,dz = x-box.x,z-box.z
            local px = box.x + math.max(-box.w,math.min(box.w,dx))
            local pz = box.z + math.max(-box.d,math.min(box.d,dz))
            if math.abs(dx)-box.w > math.abs(dz)-box.d then
                px = box.x + (dx<0 and -1 or 1)*(box.w+3)
            else
                pz = box.z + (dz<0 and -1 or 1)*(box.d+3)
            end
            local d = (px-x)^2+(pz-z)^2
            if d < best and (px-x)*hx+(pz-z)*hz > -8 and clear(boxes,x,z,px-x,pz-z) then
                best,gx,gz = d,px,pz
            end
        end
    end
    return gx,gz
end

function formation.adjust(s, rank, frame, x, z, clear)
    local i = s.order[rank]
    local role, m = s.roles[i], s.members[i]
    local dx,dz = 0,0
    if role.parent and not s.finalYaw then
        local parent = s.members[s.order[role.parent]]
        if role.parent == 1 then
            dx,dz = s.virtualX,s.virtualZ
        elseif parent and parent.baseX then
            dx,dz = parent.tx-parent.baseX,parent.tz-parent.baseZ
        end
    end
    m.baseX,m.baseZ = x,z
    x,z = x+dx,z+dz
    if s.finalYaw then
        s.leaps[rank] = nil
        if not m.hold then
            local px,pz = interest(s.boxes,x,z,s.hx,s.hz,clear)
            if px and (px-x)^2+(pz-z)^2 < 12^2 then return px,pz end
        end
        return x,z
    end
    if not role.lead then return x,z end
    -- Leapfrog while walking is off (user 2026-12-13: "setiap beberapa langkah regu berhenti sejenak"): without a
    -- cover system it sent the leaders to any rock or wall edge within 3 m every ~3 s, a hard stop or a sideways veer
    -- the whole wing followed. Bring it back together with real cover points (suppression/cover, on hold).
    if not LEAPFROG then return x,z end
    local leap = s.leaps[rank]
    if leap and (frame >= leap.untilFrame or (leap.x-x)^2+(leap.z-z)^2 > 26^2 or s.speed < .04) then
        s.leaps[rank], s.cooldown = nil,frame+60
        return x,z
    end
    if not leap and s.speed > .1 and frame >= (s.cooldown or 0) and (frame+i)%15 == 0 then
        local px,pz = interest(s.boxes,x+s.hx*12,z+s.hz*12,s.hx,s.hz,clear)
        if px and (px-x)^2+(pz-z)^2 < 24^2 and clear(s.boxes,x,z,px-x,pz-z) then
            leap = {x=px,z=pz,soft=s.speed > s.t.baseSpeed/30*.85,untilFrame=frame+24}
            s.leaps[rank],s.cooldown = leap,frame+60
        end
    end
    if not leap then return x,z end
    if leap.soft then return x*.2+leap.x*.8,z*.2+leap.z*.8 end
    if m.x and (m.x-leap.x)^2+(m.z-leap.z)^2 < 4 then
        leap.untilFrame = math.min(leap.untilFrame,frame+6)
    end
    return leap.x,leap.z
end

return formation
