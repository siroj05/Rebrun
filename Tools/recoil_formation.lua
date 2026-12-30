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
    formation.place(s, order, roles)
end

-- Give every rank its trooper: s.order[rank] = i, s.roles[i] = the rank's role. Old goals and holds are dropped.
function formation.place(s, order, roles)
    s.order, s.rankRoles, s.roles, s.leaps = order, roles, {}, {}
    for rank, i in ipairs(order) do
        s.roles[i] = roles[rank]
        if s.native then
            sp.ExperimentalSquadClear(s.unit, i, true)
        else
            local m = s.members[i]
            if m then m.goal, m.next, m.hold = nil, nil, nil end
        end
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

-- Room for the squad: "gap" (something on both sides within 3.7 m), "road", "tight" (something on one side) or "wide".
-- Looked at round the centre and round the point two seconds ahead, so the squad draws in before it reaches a gap.
local function context(s, x, z, blocked)
    local near = false
    for pass = 1, s.aheadX and not s.settled and 2 or 1 do
        local cx, cz = pass == 1 and x or s.aheadX, pass == 1 and z or s.aheadZ
        local left, right = false, false
        for k = 0, 7 do
            local angle = (s.formYaw or 0) + k*math.pi/4
            if blocked(s.boxes, cx+math.sin(angle)*30, cz+math.cos(angle)*30) then
                near = true
                if k >= 1 and k <= 3 then right = true elseif k >= 5 then left = true end
            end
        end
        if left and right then return "gap" end
    end
    local row = roads[math.floor(z/16)+1]
    if row and row:byte(math.floor(x/16)+1) == 49 then return "road" end
    return near and "tight" or "wide"
end

-- A drag order is associated with its own move, including shift-queued moves.
function formation.face(s, yaw, x, z, frame)
    s.facings = s.facings or {}
    table.insert(s.facings, {yaw=yaw, x=x, z=z, frame=frame})
end

local function destination(unit, s, frame, x, z, fx, fz)
    local cmd,_,tag,gx,_,gz = sp.GetUnitCurrentCommand(unit)
    local travel = (cmd == CMD.MOVE or cmd == CMD.FIGHT or cmd == CMD.PATROL) and gx and gz
    s.goalX, s.goalZ = travel and gx or nil, travel and gz or nil
    if tag ~= s.tag then
        s.tag, s.pathFrame, s.pending, s.resting = tag, nil, nil, travel and s.resting or nil
        if travel then
            s.pending = frame   -- formation.update: turn or set off once the new route is known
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

-- Loose walking ------------------------------------------------------------------------------------------------------
-- User 2026-12-22: "polanya jangan rapih banget ketika jalan, offset nya juga dinamis, samain kaya squad di game company
-- of heroes, squad kita sekarang gerakannya kaku selalu berbaris ketika jalan". Jurney gives the reason: fixed offsets
-- look robotic because everybody is kept exactly on the spot, so each soldier adds a personal drift that floats about
-- within a maximum radius, also at the destination. Here every trooper owns a spot in the squad's frame, s.loose[i], in
-- metres (x right, z forward along s.formYaw):
--   * walking: the spot wanders between random points round the trooper's place in the wedge, each trooper on its own
--     clock, never into a row, a file or another trooper, and slowly enough to stay a run (pace about +-20%);
--   * setting off, or an order more than SHARP away from the heading: nobody wheels round. The frame takes the new
--     heading at once while every trooper keeps its place on the ground, reacts after its own delay and speeds up on
--     its own. The troopers now in front take the front places, within their weapon type, so Bazookas end up behind;
--   * arriving: the spots stay as they are, give or take a step, so the squad stops one by one and stands loose.
-- A spot carries its own walking speed (v, map units per frame), so advanceMember does not trail behind it. Shared by
-- the Lua and the C++ trooper movement. Random numbers come from the synced math.random.
local SHARP = math.rad(55)
local SIDE, AHEAD = 1.7, 2.2      -- metres a spot may wander from its place in the wedge
local APART = 2.1                 -- metres between the points two spots wander to
local CLOSE = 1.9                 -- metres: spots nearer than this push each other away (bodies touch at 1.25)
-- Closer together sideways and lengthwise, by room (context); a gap is passed narrow and long, never in one file.
local SQUEEZE = {wide = {1,1}, road = {.72,.72}, tight = {.72,.72}, gap = {.5,.95}}
local NARROW = {wide = 0, road = 1, tight = 1, gap = 2}
local LEAD = 2.5                  -- metres a trooper may get ahead while the squad's centre still turns
local random, abs, sqrt, min, max = math.random, math.abs, math.sqrt, math.min, math.max

local function wrap(a) return (a + math.pi) % (2*math.pi) - math.pi end

-- Position, walking velocity (map units, per frame) and whether the stuck watchdog has it.
local function member(s, i)
    if s.native then   -- C++ squads (recoil_regu.lua) keep their members in the engine
        local mx,mz,_,_,_,_,vx,vz,_,lost = sp.ExperimentalSquadMember(s.unit, i)
        return mx,mz,vx,vz,lost
    end
    local m = s.members[i]
    if m then return m.x,m.z,m.vx,m.vz,m.rejoin end
end

-- Elite troopers are 1.5x taller (regu_lebar). Their squad opens up by 15%.
local function size(s) return 1 + ((s.t.wide or 1)-1)*.3 end

-- How far from the centre a spot may be (metres, by head count): inside Unity's selection ring (SquadTroopers.Footprint),
-- and near enough for Recoil's coarse hit test, which looks only within the unit's radius plus one frame of the round's
-- flight (a slow rocket covers under a metre).
local FAR = {2, 3.2, 3.8, 5, 5.1, 5.9}
local function farthest(s) return (FAR[#s.order] or 5.9 + .4*(#s.order-6))*size(s) end

-- The wedge the spots hang on, by rank. The last row, when it is not full, spreads out instead of lining up behind the
-- row before it (five troopers used to walk in two files, a pair in one); mirror and skew change with every start.
local function wedge(s, slots)
    local n, wide = #s.order, size(s)
    local base, list = slots(n, wide), {}
    local row, first = 1, 1
    for rank = 1, n do
        if rank >= first + row then first, row = first + row, row + 1 end
        local inRow = min(row, n - first + 1)
        local px = base[rank].x
        if inRow < row then px = inRow == 1 and 1.3*wide or px*1.6 end
        if n == 2 and rank == 1 then px = -1.3*wide end
        px = px*s.mirror
        list[rank] = {x = px, z = base[rank].z + px*s.skew}
    end
    s.wedge = list
end

-- How far spots wander sideways and along the march.
local function reach(s)
    local room, k = SQUEEZE[s.layout], size(s)
    return SIDE*k*room[1], AHEAD*k*room[2]
end

-- How near (squared) two spots pass while both walk to their points: from (ax,az) apart now to (bx,bz) apart then.
local function passes(ax, az, bx, bz)
    local dx,dz = bx-ax,bz-az
    local t = max(0,min(1,-(ax*dx+az*dz)/max(.0001,dx*dx+dz*dz)))
    return (ax+dx*t)^2+(az+dz*t)^2
end

-- Would somebody at (x,z) stand in a straight, evenly spaced line with two of the first `last` ranks? The eye picks three
-- in a line out at once, even in a loose pattern. (bx,bz) in the middle of the line from (ax,az) to (cx,cz):
local function middle(ax, az, bx, bz, cx, cz, long)
    local dx,dz,ex,ez = cx-ax,cz-az,bx-ax,bz-az
    local d2 = dx*dx+dz*dz
    if d2 > long then return false end
    local along, off = ex*dx+ez*dz, ex*dz-ez*dx
    return along > .37*d2 and along < .63*d2 and off*off < .17*d2   -- within .41 m of the line
end
local function lined(s, rank, x, z, last)
    local order, loose, long = s.order, s.loose, (7.3*size(s))^2
    for a = 1, last-1 do
        local p = a ~= rank and loose[order[a]]
        if p then
            local px,pz = p.tx,p.tz
            for b = a+1, last do
                local o = b ~= rank and loose[order[b]]
                if o and (middle(px,pz,x,z,o.tx,o.tz,long) or middle(x,z,px,pz,o.tx,o.tz,long)
                    or middle(x,z,o.tx,o.tz,px,pz,long)) then return 1 end
            end
        end
    end
    return 0
end

-- A new point for one spot to wander to: the best of a few random ones round its place in the wedge.
local function pick(s, rank, frame, first)
    local i = s.order[rank]
    local q, a = s.loose[i], s.wedge[rank]
    q.next = frame + 36 + random(80)
    if s.alive <= 1 then q.tx,q.tz = 0,0 return end
    local room = SQUEEZE[s.layout]
    local k = (room[1]+room[2])*.5*size(s)
    local far = farthest(s)
    local few = s.alive <= 3
    local side, ahead = reach(s)
    if few then side, ahead = side*.8, ahead*.8 end
    local best, bx, bz
    for try = 1, 8 do
        local cx = a.x*room[1] + (random()*2-1)*side
        local cz = a.z*room[2] + (random()*2-1)*ahead
        local out = sqrt(cx*cx+cz*cz)
        if out > far then cx,cz = cx*far/out,cz*far/out end
        local bad, row = 0, 0
        for _, j in ipairs(s.order) do
            local o = s.loose[j]
            if o and j ~= i and s.hp[j] > 0 then
                local dx,dz = abs(cx-o.tx),abs(cz-o.tz)
                local d = sqrt(dx*dx+dz*dz)
                if d < APART*k then bad = bad + 3 + (APART*k-d)*3 end
                if dx < .8*k then bad = bad + 1.2 - dx/k end      -- right behind one another: a file
                if dz < .6*k then row = row + 1 end
                if not first and passes(q.x-o.x,q.z-o.z,cx-o.tx,cz-o.tz) < (1.6*k)^2 then bad = bad + 1.5 end   -- through a comrade
            end
        end
        if row >= 2 or (few and row >= 1) then bad = bad + row*.8 end   -- side by side: a row
        if not first then
            local move = sqrt((cx-q.x)^2+(cz-q.z)^2)
            if move < 1 then bad = bad + 1 - move end                   -- standing still in the squad
        end
        if not best or bad < best then bad = bad + 1.5*lined(s,rank,cx,cz,#s.order) end
        if not best or bad < best then best,bx,bz = bad,cx,cz end
        if bad <= .05 then break end
    end
    q.tx,q.tz = bx,bz
end

-- Every trooper's place on the ground, read back into the squad's present frame. A trooper that is lost (stuck
-- watchdog) or far away keeps its spot: it has to come back to the squad.
local function anchor(s, x, z)
    local hx,hz = math.sin(s.formYaw),math.cos(s.formYaw)
    for _, i in ipairs(s.order) do
        local q = s.loose[i]
        if q and s.hp[i] > 0 then
            local mx,mz,vx,vz,lost = member(s,i)
            if mx and not lost and (mx-x)^2+(mz-z)^2 < 80^2 then
                q.wx,q.wz,q.ux,q.uz = mx,mz,vx or 0,vz or 0
                q.x,q.z = ((mx-x)*hz-(mz-z)*hx)/8,((mx-x)*hx+(mz-z)*hz)/8
                q.vx,q.vz = 0,0
            else
                q.wx = nil
            end
        end
    end
end

-- The troopers nearest a place in the wedge take it, front places first, within their own weapon type.
local function swap(s, slots)
    s.mirror, s.skew = random() < .5 and -1 or 1, (random()*2-1)*.4
    wedge(s, slots)
    local kind, order, taken = s.t.kind, {}, {}
    for rank, i in ipairs(s.order) do
        if s.hp[i] <= 0 or not s.loose[i].wx then order[rank],taken[i] = i,true end
    end
    for rank, old in ipairs(s.order) do
        if not order[rank] then
            local a, best, cost = s.wedge[rank]
            for i = 1, #s.hp do
                local q = s.loose[i]
                if q and q.wx and s.hp[i] > 0 and not taken[i] and kind[i] == kind[old] then
                    local c = (q.x-a.x)^2 + (q.z-a.z)^2
                    if not cost or c < cost then best,cost = i,c end
                end
            end
            order[rank],taken[best] = best,true
        end
    end
    formation.place(s, order, s.rankRoles)
end

-- Heading of the new route: toward the point two seconds along it. nil while Recoil is still planning (a few frames).
local function route(unit, s, frame, x, z)
    local path = sp.GetUnitEstimatedPath(unit)
    local last = path and path[#path]
    if not last or (last[1]-s.goalX)^2+(last[3]-s.goalZ)^2 > 64^2 then return end
    s.path, s.pathFrame = path, frame
    local px,pz = forecast(unit,s,frame,x,z,0,0,s.t.baseSpeed/30)
    s.pathFrame = nil
    if (px-x)^2+(pz-z)^2 > 64 then return math.atan2(px-x,pz-z) end
end

local function setOff(unit, s, slots, frame, x, z, yaw, resting)
    if abs(wrap(yaw-s.formYaw)) > math.rad(8) then s.formYaw = yaw end
    anchor(s,x,z)
    swap(s,slots)
    s.off, s.setOff = frame, frame
    local md = sp.GetUnitMoveTypeData(unit) or {}
    s.top = min(md.maxSpeed or 1e9, md.maxWantedSpeed or 1e9, s.t.baseSpeed)/30   -- given per second
    for rank, i in ipairs(s.order) do
        local q = s.loose[i]
        if q and q.wx then
            -- The front goes first, the rest follow in up to 0.6 s; troopers already running react within 0.4 s.
            q.go = frame + (resting and (rank-1)*2 + random(0,8) or random(0,12))
            if rank == 1 then q.go = frame end
            q.acc = (5.5 + random()*2.5)*8/900
            q.fast = .93 + random()*.14
            q.z0 = q.z
        end
    end
end

-- Setting off: each spot is walked on the ground (wx, wz) at the trooper's own speed (ux, uz) until everybody runs.
local function settingOff(s, frame, x, z, vx, vz)
    local hx,hz = s.hx,s.hz
    local busy = false
    for _, i in ipairs(s.order) do
        local q = s.loose[i]
        if q and s.hp[i] > 0 and q.wx then
            local waiting = frame < q.go
            if not waiting then
                local speed = s.top*q.fast
                if q.z-q.z0 > LEAD then speed = min(speed,s.speed) end
                local dx,dz = hx*speed-q.ux,hz*speed-q.uz
                local d = sqrt(dx*dx+dz*dz)
                if d > q.acc then dx,dz,busy = dx*q.acc/d,dz*q.acc/d,true end
                q.ux,q.uz = q.ux+dx,q.uz+dz
            else
                busy = true
            end
            if waiting and q.ux*q.ux+q.uz*q.uz < .0064 then   -- does not turn round before it goes
                s.still = s.still or {}
                s.still[i] = true
            end
            q.wx,q.wz = q.wx+q.ux,q.wz+q.uz
            local rx,rz = q.wx-x,q.wz-z
            q.x,q.z = (rx*hz-rz*hx)/8,(rx*hx+rz*hz)/8
            q.v = sqrt(q.ux*q.ux+q.uz*q.uz)
        end
    end
    local running = s.speed > .85*s.top and vx*hx+vz*hz > .94*s.speed
    if (running and not busy) or frame-s.off > 75 then
        s.off = nil
        local pace = s.speed/8
        for _, i in ipairs(s.order) do
            local q = s.loose[i]
            if q and q.wx then
                local rx,rz = q.ux-vx,q.uz-vz
                q.vx = max(-.2*pace,min(.2*pace,(rx*hz-rz*hx)/8))
                q.vz = max(-.3*pace,min(.3*pace,(rx*hx+rz*hz)/8))
                q.tx,q.tz,q.next,q.wx = q.x,q.z,frame+random(0,20),nil
            end
        end
    end
end

-- The busiest function here (every walking squad, every frame), so its limits are written out instead of min/max calls.
local function wander(s, frame)
    local order, loose, hp, speed = s.order, s.loose, s.hp, s.speed
    local pace = speed/8
    local gapped, tight = s.layout == "gap", s.layout ~= "wide"
    for rank = 1, #order do
        local i = order[rank]
        local q = loose[i]
        if q and hp[i] > 0 then
            local vx,vz = q.vx,q.vz
            if (frame+i)%3 == 0 then
                if frame >= q.next and pace > .02 then pick(s,rank,frame) end
                local qx,qz = q.x,q.z
                local ex,ez = q.tx-qx,q.tz-qz
                local gap = gapped and (ex > 1 or ex < -1)   -- drawing in before a gap: no time to lose
                local side = pace*(gap and .35 or (tight or ex > 3 or ex < -3) and .2 or .14)
                local wx, wz = ex*(gap and .06 or .035), ez*.035
                if wx > side then wx = side elseif wx < -side then wx = -side end
                local far = ez > 3 or ez < -3
                local back, front = -pace*(far and .25 or .18), pace*(far and .33 or .2)
                if wz > front then wz = front elseif wz < back then wz = back end
                local ease = gap and 4 or 1
                for r = 1, #order do
                    local o = loose[order[r]]
                    if o and o ~= q then
                        local dx,dz = qx-o.x,qz-o.z
                        local d2 = dx*dx+dz*dz
                        if d2 < CLOSE*CLOSE and d2 > .0001 then
                            local d = sqrt(d2)
                            local push = (CLOSE-d)*.05/d
                            wx,wz = wx+dx*push,wz+dz*push
                            if ease < 3 then ease = 3 end
                        end
                    end
                end
                if side < .2*pace then side = .2*pace end
                back, front = -.25*pace, .33*pace
                if wx > side then wx = side elseif wx < -side then wx = -side end
                if wz > front then wz = front elseif wz < back then wz = back end
                local ax,az,most = wx-vx,wz-vz,.002*ease
                if ax > most then ax = most elseif ax < -most then ax = -most end
                most = .003*ease
                if az > most then az = most elseif az < -most then az = -most end
                vx,vz = vx+ax,vz+az
                q.vx,q.vz = vx,vz
            end
            q.x,q.z = q.x+vx,q.z+vz
            local ahead,side = speed+vz*8,vx*8
            q.v = sqrt(ahead*ahead+side*side)
        end
    end
end

-- Near the goal and standing there. turned: a dragged facing or an enemy, more than SHARP away from the way they came;
-- everybody walks straight to a place in the wedge that faces it.
local function arrive(s, slots, frame, x, z, turned)
    s.off = nil
    anchor(s,x,z)
    if turned then swap(s,slots) end
    local room, far = SQUEEZE[s.layout], farthest(s)
    local side, ahead = reach(s)
    for rank, i in ipairs(s.order) do
        local q, a = s.loose[i], s.wedge[rank]
        if q and s.hp[i] > 0 then
            q.go, q.walk = nil, turned
            local best, bx, bz
            if not turned and q.wx then   -- about where they are: the best of a few places within a step or so
                for try = 1, 8 do
                    local cx = max(a.x*room[1]-side,min(a.x*room[1]+side,q.x+(random()-.5)*(.6+.2*try)))
                    local cz = max(a.z*room[2]-ahead,min(a.z*room[2]+ahead,q.z+random()*1.6-1))
                    local out = sqrt(cx*cx+cz*cz)
                    if out > far then cx,cz = cx*far/out,cz*far/out end
                    local bad = 0
                    for r = 1, rank-1 do
                        local o = s.loose[s.order[r]]
                        if o and s.hp[s.order[r]] > 0 and (o.tx-cx)^2+(o.tz-cz)^2 < 1.7^2 then bad = 9 break end
                    end
                    if bad == 0 then bad = lined(s,rank,cx,cz,rank-1) end
                    if bad < 9 and (not best or bad < best) then best,bx,bz = bad,cx,cz end
                    if best == 0 then break end
                end
            end
            if best then q.tx,q.tz = bx,bz else pick(s,rank,frame,true) end
        end
    end
end

local function arriving(s, frame, x, z)
    local pace, far = s.speed/8, farthest(s)
    for _, i in ipairs(s.order) do
        local q = s.loose[i]
        if q and s.hp[i] > 0 then
            if q.go and frame < q.go and q.wx then
                -- A nudge of a few steps from a standstill: not everybody at once either.
                local rx,rz = q.wx-x,q.wz-z
                q.x,q.z,q.v = (rx*s.hz-rz*s.hx)/8,(rx*s.hx+rz*s.hz)/8,0
                s.still = s.still or {}
                s.still[i] = true
            elseif s.settled or q.walk or q.go then
                -- On the spot, give or take a step already walked: nobody turns back for it, unless that is outside the
                -- squad (a unit that cannot move sent its troopers farther off with every order, 14 m in a test).
                if s.settled and not q.walk and not q.go and q.tz < q.z and q.tx*q.tx+q.z*q.z < far*far then q.tz = q.z end
                q.x,q.z,q.vx,q.vz,q.v = q.tx,q.tz,0,0,nil
            else
                local vx = max(-.3*pace,min(.3*pace,(q.tx-q.x)*.08))
                local vz = max(-.6*pace,min(.35*pace,(q.tz-q.z)*.08))
                q.vx = q.vx + max(-.004,min(.004,vx-q.vx))
                q.vz = q.vz + max(-.006,min(.006,vz-q.vz))
                q.vz = max(-.7*pace,q.vz)
                q.x,q.z = q.x+q.vx,q.z+q.vz
                local ahead,side = s.speed+q.vz*8,q.vx*8
                q.v = sqrt(ahead*ahead+side*side)
            end
        end
    end
end

-- slots(n, wide) gives the wedge for n members. Returns every rank's spot {x, z, v} (its rank order is s.order).
function formation.update(unit, s, slots, frame, x, z, fx, fz, blocked)
    s.frame = frame
    local vx,_,vz = sp.GetUnitVelocity(unit)
    s.speed = math.sqrt(vx*vx + vz*vz)
    -- A fallen member leaves its spot empty while the squad holds (user 2026-12-18: survivors slid into a dead
    -- comrade's slot mid-fight, "gak natural"). The wedge closes up once the squad walks (over .5 m/s for half a
    -- second: a step into firing range is not a march), so the move is part of the march. A member that joins
    -- (reinforced at a Command Core) still gets a slot at once.
    local joined, fallen, living = not s.order, false, 0
    local all = s.hp
    for i = 1, #all do if all[i] > 0 then living = living + 1 end end
    if s.order then
        local present = 0
        for _, i in ipairs(s.order) do
            if all[i] > 0 then present = present + 1 else fallen = true end
        end
        joined = present < living
    end
    if not s.loose then s.loose, s.shape, s.mirror, s.skew = {}, {}, random() < .5 and -1 or 1, (random()*2-1)*.4 end
    s.walked = s.speed > .5*8/30 and (s.walked or 0) + 1 or 0
    local regrouped = joined or (fallen and s.walked > 15)
    if regrouped then assign(s,slots(s.alive)) wedge(s,slots) end
    local old, oldYaw, oldLayout = s.settled, s.finalYaw, s.layout
    s.finalYaw, s.settled = destination(unit,s,frame,x,z,fx,fz)
    if old and (not s.settled or oldYaw ~= s.finalYaw) then
        if s.native then
            sp.ExperimentalSquadClear(s.unit, nil, false)
        else
            for _, m in pairs(s.members) do m.hold, m.goal = nil, nil end
        end
    end
    if not s.layout or (s.settled and not old) or (not s.settled and frame%10 == unit%10) then
        local room = context(s,x,z,blocked)
        -- Closing up at once, opening up only after 1.5 s without anything near.
        if not s.layout or s.settled or NARROW[room] >= NARROW[s.layout] or frame-s.roomFrame > 45 then
            s.layout, s.roomFrame = room, frame
        end
    end
    if living < #all then
        for i, hp in ipairs(all) do if hp <= 0 then s.loose[i] = nil end end
    end
    for rank, i in ipairs(s.order) do
        if s.hp[i] > 0 and not s.loose[i] then
            s.loose[i] = {x=0,z=0,tx=0,tz=0,vx=0,vz=0,next=0}
            pick(s,rank,frame,true)
            local q, stood = s.loose[i], s.lift and s.origins[i]
            if stood then q.x,q.z = stood.x/8,stood.z/8 else q.x,q.z = q.tx,q.tz end   -- off a lift: on from where they stand
        end
    end
    if oldLayout and oldLayout ~= s.layout and not s.finalYaw then   -- closer together or apart again, at a walk
        local a, b = SQUEEZE[oldLayout], SQUEEZE[s.layout]
        for _, i in ipairs(s.order) do
            local q = s.loose[i]
            if q then q.tx,q.tz = q.tx*b[1]/a[1],q.tz*b[2]/a[2] end
        end
    end
    s.still = nil
    -- The heading is the way to the point two seconds ahead, not the route's direction at that point (until 2026-12-22):
    -- so the frame turns with the bend instead of before it, and a short hook at the end of a route does not swing it.
    local px,pz = x,z
    local planned = false   -- does the heading come from Recoil's route?
    local want = s.finalYaw or s.formYaw or math.atan2(fx,fz)
    if not s.finalYaw and s.speed > .04 then
        local hx,hz
        if s.native then   -- C++ (recoil_regu.lua native): same result, the path stays in the engine
            px,pz,hx,hz = sp.ExperimentalSquadForecast(unit,s,frame,x,z,fx,fz,s.speed)
        else
            px,pz,hx,hz = forecast(unit,s,frame,x,z,fx,fz,s.speed)
        end
        planned = hx ~= fx or hz ~= fz
        local dx,dz = px-x,pz-z
        if not planned and s.goalX then dx,dz = s.goalX-x,s.goalZ-z end   -- no route yet: not the way the unit faces
        if dx*dx+dz*dz > 64 then want = math.atan2(dx,dz) end
    end
    s.formYaw = s.formYaw or want
    -- An ATTACK order has no point to walk to: it sets off once the unit moves and its route is known.
    if old and not s.settled and not s.finalYaw and not s.pending then s.pending = frame end
    if s.finalYaw then
        s.pending, s.resting = nil, nil
        if s.finalYaw ~= oldYaw then
            local turned = abs(wrap(want-s.formYaw)) > SHARP
            if turned then s.formYaw = want end
            arrive(s,slots,frame,x,z,turned)
        end
        if old and not s.settled then   -- a nudge from a standstill
            anchor(s,x,z)
            for rank, i in ipairs(s.order) do
                local q = s.loose[i]
                if q and q.wx then q.go = frame + (rank-1)*2 + random(0,8) end
            end
        end
    elseif s.pending then
        if old then s.resting = true end
        local yaw
        -- Half a second for an ATTACK: a step into firing range leaves everybody in place.
        if s.goalX then yaw = route(unit,s,frame,x,z) elseif planned and s.walked > 15 then yaw = want end
        if yaw or (s.goalX and frame-s.pending >= 4) or s.walked > 20 then
            yaw = yaw or (s.goalX and math.atan2(s.goalX-x,s.goalZ-z)) or want
            if s.resting or abs(wrap(yaw-s.formYaw)) > SHARP then
                setOff(unit,s,slots,frame,x,z,yaw,s.resting)
            end
            s.pending, s.resting = nil, nil
        end
        want = s.formYaw
    end
    -- Formation heading turns smoothly: eased, at most 150 deg/s walking and 90 deg/s when settling at the goal,
    -- so neither a path refresh nor the arrival facing rotates the squad in one go like a vehicle.
    local turn = wrap(want-s.formYaw)
    local limit = math.rad(s.finalYaw and 90 or 150)/30
    s.formYaw = s.formYaw + math.max(-limit, math.min(limit, turn*.12))
    local hx,hz = math.sin(s.formYaw),math.cos(s.formYaw)
    s.aheadX,s.aheadZ,s.hx,s.hz = px,pz,hx,hz
    if s.finalYaw then
        arriving(s,frame,x,z)
    elseif s.off then
        settingOff(s,frame,x,z,vx,vz)
        -- The old trail leads the way they came: lay a straight one behind the squad until it runs the new way.
        formation.trail(s,x,z,hx,hz,s.laid ~= s.setOff)
        s.laid = s.setOff
    elseif not s.pending then
        wander(s,frame)
    end
    -- Follow the actual core leader's deviation, except while it detours. Ease back afterwards.
    -- C++ squads (s.native, recoil_regu.lua) keep their members in the engine.
    local lx, lz, lbx, lbz
    if s.leaps[1] or s.finalYaw or s.off then
        lx = nil
    elseif s.native then
        if s.order[1] then
            local _
            lx, lz, _, _, lbx, lbz = sp.ExperimentalSquadMember(s.unit, s.order[1])
        end
    else
        local leader = s.members[s.order[1]]
        if leader then lx, lz, lbx, lbz = leader.x, leader.z, leader.baseX, leader.baseZ end
    end
    local ax,az = 0,0
    if lx and lbx then
        ax,az = lx-lbx,lz-lbz
        local limit = math.max(1,math.sqrt(ax*ax+az*az)/8)
        ax,az = ax/limit,az/limit
    end
    s.virtualX = (s.virtualX or 0)*.86 + ax*.14
    s.virtualZ = (s.virtualZ or 0)*.86 + az*.14
    local shape = s.shape
    for rank = 1, #all do shape[rank] = s.loose[s.order[rank]] end   -- nil past the last rank and for the fallen
    return shape
end

-- No column or paired files on roads or in gaps (user 2026-12-13: "gaperlu membentuk baris paralel"): the spots only move
-- closer together (SQUEEZE); softening squeezes individual members past whatever is in the way.
function formation.offset(slot)
    return slot.x*8,slot.z*8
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
