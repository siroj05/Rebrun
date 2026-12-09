"""Procedural robot locomotion demo (headless Blender).

One rule for every legged robot: legs are found from piece names, feet stay planted and step when the
body leaves them behind (walk, turn, turn in place, stop and slopes all come from that), two-bone IK with
the model's own knee bend, a pelvis with weight (bob, sway, roll, twist, lean, landing dip), a lagging
upper body and weapons on springs, and pistons that keep aiming at each other.

    blender -b --factory-startup --python Tools/demo_gerak_robot.py -- [--render] [--frames N]
"""
import math
import os
import re
import sys

import bpy
from mathutils import Matrix, Quaternion, Vector

ARGS = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
OBJ = "D:/code/GAME DEV/rts-pc-v3/game/RTSPC.sdd/objects3d/"
OUT = "D:/code/GAME DEV/blender-assets/gerak-robot/"
FPS, SUB = 30, 4
DT = 1.0 / (FPS * SUB)
ELMO = 8.0  # elmos per metre
# model, speed m/s, acceleration m/s^2, turn deg/s (v3 gamedata fraksi1.lua; F2 mirrors F1)
ROBOTS = [
    ("robot-infanteri", 4.0, 10, 400),
    ("robot-infanteri-f2", 4.0, 10, 400),
    ("robot-roket", 3.6, 8, 360),
    ("robot-roket-f2", 3.6, 8, 360),
    ("robot-skirmisher", 3.4, 8, 300),
    ("robot-anti-swarm", 3.4, 8, 300),
    ("robot-anti-swarm-f2", 3.4, 8, 300),
]
LANE = 30.0
C = Matrix.Rotation(-math.pi / 2, 4, "X")  # glTF import (up = -Y) -> Z up, forward +Y

# Timeline: (end time s, speed fraction, yaw rate deg/s or None = use unit turn rate * sign)
SCRIPT = [
    (1.2, 0.0, 0.0),     # idle
    (2.6, 1.0, 0.0),     # start, run straight
    (3.5, 1.0, 45.0),    # gentle S-curve
    (4.4, 1.0, -45.0),
    (6.6, 1.0, 0.0),     # over the hill
    (8.2, 0.0, 0.0),     # stop, idle
    (9.7, 0.0, 120.0),   # turn in place 180
    (10.6, 0.0, 0.0),
    (13.0, 0.4, 0.0),    # slow walk back
    (15.0, 0.0, 0.0),    # stop, idle
]
DURATION = SCRIPT[-1][0]


def ground(x, y):
    hill = 6.0 * math.exp(-((y - 150.0) / 26.0) ** 2) * (0.75 + 0.25 * math.cos(x * 0.035))
    return hill + 0.012 * y


def ground_normal(x, y):
    e = .5
    dx = (ground(x + e, y) - ground(x - e, y)) / (2 * e)
    dy = (ground(x, y + e) - ground(x, y - e)) / (2 * e)
    return Vector((-dx, -dy, 1)).normalized()


def wrap(a):
    return (a + math.pi) % (2 * math.pi) - math.pi


def basis(d, s):
    y = d.normalized()
    x = (s - s.dot(y) * y)
    x = x.normalized() if x.length > 1e-6 else Vector((1, 0, 0))
    z = x.cross(y)
    return Matrix((x, y, z)).transposed()


def align(d0, s0, d1, s1):
    """Rotation taking rest segment frame (d0, side s0) to posed frame (d1, s1)."""
    return basis(d1, s1) @ basis(d0, s0).transposed()


class Spring:
    def __init__(self, k, damping):
        self.k, self.c, self.x, self.v = k, 2 * math.sqrt(k) * damping, 0.0, 0.0

    def step(self, target, force=0.0):
        self.v += (self.k * (target - self.x) - self.c * self.v + force) * DT
        self.x += self.v * DT
        return self.x


# ----------------------------------------------------------------------------- rig discovery

def role(name):
    if "piston" in name:
        return "piston_h" if "housing" in name else "piston_b"
    if "paha" in name:
        return "hip" if name.startswith("poros") else "thigh"
    if "lutut" in name:
        return "knee"
    if "betis" in name:
        return "shin"
    if "telapak" in name:
        return "ankle" if name.startswith("poros") else "foot"
    if name in ("akar", "gerak_pinggul", "pinggul"):
        return "pelvis"
    if any(k in name for k in ("lengan", "laras", "hentak", "moncong")):
        return "arm"
    return "upper"


def side_of(name):
    return "kiri" if "kiri" in name else "kanan" if "kanan" in name else None


def material(name, color):
    mat = bpy.data.materials.get(name)
    if mat:
        return mat
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    bsdf = next(nd for nd in mat.node_tree.nodes if nd.type == "BSDF_PRINCIPLED")
    bsdf.inputs["Base Color"].default_value = (*color, 1)
    bsdf.inputs["Metallic"].default_value = .45
    bsdf.inputs["Roughness"].default_value = .5
    return mat


class Leg:
    pass


class Robot:
    def __init__(self, model, speed, accel, turn, lane_x):
        self.model = model
        before = set(bpy.data.objects)
        bpy.ops.import_scene.gltf(filepath=OBJ + model + ".glb")
        objs = [o for o in bpy.data.objects if o not in before]
        coll = bpy.data.collections.new(model)
        bpy.context.scene.collection.children.link(coll)
        rest = {o: C @ o.matrix_world.copy() for o in objs}
        for o in objs:
            for c in o.users_collection:
                c.objects.unlink(o)
            coll.objects.link(o)
            o.parent = None
        paint = material("F2 baja" if "f2" in model else "F1 feldgrau",
                         (0.075, 0.085, 0.10) if "f2" in model else (0.055, 0.062, 0.045))
        for o in objs:
            o.matrix_world = rest[o]
            o.rotation_mode = "QUATERNION"
            if o.type == "MESH":
                o.data.materials.clear()
                o.data.materials.append(paint)
        self.pieces = []
        for o in objs:
            base = re.sub(r"\.\d+$", "", o.name)
            o.name = f"{model}:{base}"
            self.pieces.append({"obj": o, "name": base, "role": role(base), "side": side_of(base),
                                "rest": rest[o].copy(), "loc": rest[o].translation.copy()})
        self.legs = []
        for side in ("kiri", "kanan"):
            mine = [p for p in self.pieces if p["side"] == side]
            got = {r: [p for p in mine if p["role"] == r] for r in
                   ("hip", "thigh", "knee", "shin", "ankle", "foot", "piston_h", "piston_b")}
            if not (got["thigh"] and got["shin"]):
                continue
            leg = Leg()
            leg.side = side
            leg.hip = (got["hip"] or got["thigh"])[0]["loc"]
            leg.knee = (got["knee"] or got["shin"])[0]["loc"]
            ankle = (got["ankle"] or got["foot"])
            leg.ankle = ankle[0]["loc"] if ankle else None
            sole_pieces = got["foot"] or got["shin"]
            verts = []
            for p in sole_pieces:
                if p["obj"].type == "MESH":
                    verts += [p["rest"] @ v.co for v in p["obj"].data.vertices]
            low = min(v.z for v in verts)
            span = max(v.z for v in verts) - low
            near = [v for v in verts if v.z < low + .12 * span]
            leg.sole = Vector((sum(v.x for v in near) / len(near), sum(v.y for v in near) / len(near), low))
            leg.end = leg.ankle if leg.ankle is not None else leg.sole
            leg.l1 = (leg.knee - leg.hip).length
            leg.l2 = (leg.end - leg.knee).length
            line = (leg.end - leg.hip).normalized()
            off = (leg.knee - leg.hip) - (leg.knee - leg.hip).dot(line) * line
            # A bent rest pose shows the knee direction. A straight leg whose foot is part of the shin
            # (no ankle) bends backward, so the welded foot tips toe-down instead of lifting its toe.
            if off.length > .05:
                leg.bend = off.normalized()
            else:
                leg.bend = Vector((0, -1, 0)) if leg.ankle is None else Vector((0, 1, 0))
            leg.thigh = got["hip"] + got["thigh"] + got["piston_h"]
            leg.shin = got["knee"] + got["shin"] + got["piston_b"]
            leg.foot = got["ankle"] + got["foot"]
            leg.pistons = list(zip(got["piston_h"], got["piston_b"]))
            leg.sign = 1.0 if leg.hip.x > 0 else -1.0
            self.legs.append(leg)
        assert len(self.legs) == 2, f"{model}: legs {len(self.legs)}"
        self.L = sum(l.l1 + l.l2 for l in self.legs) / 2
        self.hip_z = sum(l.hip.z for l in self.legs) / 2
        self.min_z = min(l.sole.z for l in self.legs)
        for p in self.pieces:   # stand the model on the ground
            p["rest"] = Matrix.Translation((0, 0, -self.min_z)) @ p["rest"]
            p["loc"] = p["rest"].translation.copy()
        for leg in self.legs:
            for a in ("hip", "knee", "sole"):
                setattr(leg, a, getattr(leg, a) + Vector((0, 0, -self.min_z)))
            if leg.ankle is not None:
                leg.ankle = leg.ankle + Vector((0, 0, -self.min_z))
            leg.end = leg.ankle if leg.ankle is not None else leg.sole
        self.hip_z -= self.min_z
        arms = [p for p in self.pieces if p["role"] == "arm"]
        self.arm_pivot = {}
        for s in ("kiri", "kanan", None):
            group = [p for p in arms if p["side"] == s]
            if group:
                first = next((p for p in group if p["name"].startswith("lengan")), None) or \
                    next((p for p in group if p["name"].startswith("laras")), group[0])
                self.arm_pivot[s] = first["loc"]
        # Motion state
        self.vmax = speed * ELMO
        self.amax = accel * ELMO
        self.turn = math.radians(turn)
        self.pos = Vector((lane_x, 0.0))
        self.yaw = 0.0
        self.speed = 0.0
        self.yaw_rate = 0.0
        self.prev_speed = 0.0
        L = self.L
        self.z = Spring(260, .55)
        self.lat = Spring(120, .8)
        self.roll = Spring(150, .7)
        self.twist = Spring(150, .7)
        self.pitch = Spring(90, .8)
        self.up_pitch = Spring(140, .35)
        self.up_roll = Spring(140, .4)
        self.arm_pitch = Spring(70, .25)
        self.base = Spring(60, 1.0)
        self.base.x = 0.0
        self.stopped = 0.0
        self.stats = {"steps": 0, "over": 0.0}
        for leg in self.legs:
            leg.plant = self.home(leg, Vector((0, 0)), 0.0)
            leg.plant_yaw = 0.0
            leg.swing, leg.s, leg.ts = False, 0.0, .3
            leg.from_, leg.to, leg.from_yaw, leg.to_yaw = leg.plant.copy(), leg.plant.copy(), 0.0, 0.0
            leg.pos = leg.plant.copy()
            leg.yaw = 0.0
            leg.pitch = 0.0
        self.t = 0.0

    def root(self, pos=None, yaw=None):
        pos = self.pos if pos is None else pos
        yaw = self.yaw if yaw is None else yaw
        return Matrix.Translation((pos.x, pos.y, 0)) @ Matrix.Rotation(yaw, 4, "Z")

    def home(self, leg, lead, yaw_lead):
        m = self.root(self.pos + lead, self.yaw + yaw_lead)
        p = m @ Vector((leg.sole.x, leg.sole.y, 0))
        return Vector((p.x, p.y, ground(p.x, p.y)))

    # ------------------------------------------------------------------------- simulation
    def command(self, t):
        prev = 0.0
        for end, frac, yaw in SCRIPT:
            if t < end:
                return frac, math.radians(yaw)
            prev = end
        return 0.0, 0.0

    def step(self):
        L = self.L
        frac, yaw_cmd = self.command(self.t)
        target = frac * self.vmax
        rate = self.amax if target > self.speed else self.amax * 1.6
        self.prev_speed = self.speed
        self.speed += max(-rate * DT, min(rate * DT, target - self.speed))
        if frac == 0.0 and yaw_cmd != 0.0:   # turn in place at the unit's turn rate cap
            yaw_cmd = math.copysign(min(abs(yaw_cmd), self.turn), yaw_cmd)
        self.yaw_rate += (yaw_cmd - self.yaw_rate) * min(1, DT * 8)
        self.yaw += self.yaw_rate * DT
        fwd = Vector((-math.sin(self.yaw), math.cos(self.yaw)))
        self.pos += fwd * self.speed * DT
        accel = (self.speed - self.prev_speed) / DT
        vfrac = self.speed / self.vmax
        moving = self.speed > .05 * self.vmax or abs(self.yaw_rate) > .2
        self.stopped = 0.0 if moving else self.stopped + DT

        # --- feet
        ts = (0.34 - 0.17 * vfrac) * math.sqrt(L / 7.4)
        self.run = vfrac
        vel = fwd * self.speed
        for leg in sorted(self.legs, key=lambda g: -(g.plant.xy - self.home(g, vel * ts * .55, self.yaw_rate * ts * .5).xy).length):
            other = self.legs[1] if leg is self.legs[0] else self.legs[0]
            pred = self.home(leg, vel * ts * .55, self.yaw_rate * ts * .5)
            pred_yaw = self.yaw + self.yaw_rate * ts * .5
            if leg.swing:
                leg.s += DT / leg.ts
                if leg.s < .75:
                    leg.to, leg.to_yaw = pred, pred_yaw
                if leg.s >= 1.0:
                    leg.swing = False
                    leg.plant, leg.plant_yaw = leg.to.copy(), leg.to_yaw
                    self.z.v -= L * (1.1 + 1.4 * vfrac)      # landing dip
                    self.up_pitch.v -= .25 + .5 * vfrac
                    self.arm_pitch.v -= .5 + .8 * vfrac
                continue
            err = (leg.plant.xy - pred.xy).length
            yaw_err = abs(wrap(leg.plant_yaw - pred_yaw))
            limit = L * (0.28 + 0.10 * vfrac) if moving else L * (0.09 if self.stopped > .15 else 1e9)
            free = not other.swing or (vfrac > .4 and other.s > .75 - .3 * vfrac)
            if free and (err > limit or yaw_err > math.radians(28 if moving else 12)):
                leg.swing, leg.s, leg.ts = True, 0.0, ts
                leg.from_, leg.from_yaw = leg.plant.copy(), leg.plant_yaw
                leg.to, leg.to_yaw = pred, pred_yaw
                self.stats["steps"] += 1
        for leg in self.legs:
            if leg.swing:
                s = leg.s
                e = s * s * (3 - 2 * s)
                p = leg.from_.lerp(leg.to, e)
                dist = (leg.to.xy - leg.from_.xy).length
                lift = min(L * (0.10 + 0.12 * vfrac), .25 * L + .4 * dist) * math.sin(math.pi * s) ** .8
                leg.pos = Vector((p.x, p.y, ground(p.x, p.y) + lift))
                leg.yaw = leg.from_yaw + wrap(leg.to_yaw - leg.from_yaw) * e
                leg.pitch = -math.radians(24) * math.sin(2 * math.pi * s) * (.35 + .65 * vfrac)
            else:
                leg.pos, leg.yaw, leg.pitch = leg.plant.copy(), leg.plant_yaw, 0.0

        # --- pelvis
        swing_sin = {id(l): (math.sin(math.pi * l.s) if l.swing else 0.0) for l in self.legs}
        bob = sum(swing_sin.values()) * L * (.03 + .03 * vfrac) - L * .015 * vfrac
        breath = 0.0 if moving else L * .006 * math.sin(2 * math.pi * .45 * self.t)
        crouch = L * (.03 + .11 * vfrac)
        z_target = -crouch + bob + breath
        z_acc = (self.z.k * (z_target - self.z.x) - self.z.c * self.z.v)
        self.z.step(z_target)
        lat_t = sum(-l.sign * L * .06 * swing_sin[id(l)] for l in self.legs) * (1 - .5 * vfrac)
        self.lat.step(lat_t)
        self.roll.step(sum(l.sign * math.radians(4) * swing_sin[id(l)] for l in self.legs)
                       - max(-.12, min(.12, self.yaw_rate * vfrac * .12)))
        self.twist.step(sum(l.sign * math.radians(6) * swing_sin[id(l)] for l in self.legs) * (.3 + .7 * vfrac))
        gx, gy = self.pos.x, self.pos.y
        slope = (ground(gx + fwd.x, gy + fwd.y) - ground(gx - fwd.x, gy - fwd.y)) / 2
        lean = -(math.radians(5) * vfrac + math.radians(4) * max(-1, min(1, accel / self.amax)))
        self.pitch.step(lean + .3 * math.atan(slope))
        self.up_pitch.step(math.radians(1.2) * math.sin(2 * math.pi * .45 * self.t) * (0 if moving else 1),
                           force=-z_acc * .002)
        self.up_roll.step(-self.roll.x * .5)
        self.arm_pitch.step(0.0, force=-accel / max(1, self.amax) * 8 - z_acc * .004)
        feet_z = [ground(l.plant.x, l.plant.y) for l in self.legs]
        self.base.step(sum(feet_z) / 2)
        self.t += DT

    # ------------------------------------------------------------------------- posing
    def pelvis(self, z_extra=0.0):
        hz = self.hip_z
        return (self.root() @ Matrix.Translation((self.lat.x, 0, self.base.x + self.z.x + z_extra))
                @ Matrix.Translation((0, 0, hz)) @ Matrix.Rotation(self.twist.x, 4, "Z")
                @ Matrix.Rotation(self.pitch.x, 4, "X") @ Matrix.Rotation(self.roll.x, 4, "Y")
                @ Matrix.Translation((0, 0, -hz)))

    def foot_rot(self, leg):
        n = ground_normal(leg.pos.x, leg.pos.y)
        yaw = Matrix.Rotation(leg.yaw, 3, "Z")
        tilt = Vector((0, 0, 1)).rotation_difference(n).to_matrix()
        return tilt @ yaw @ Matrix.Rotation(leg.pitch, 3, "X")

    def pose(self):
        out = {}
        P = self.pelvis()
        # Keep every leg within reach: lower the pelvis if a target is too far.
        for _ in range(3):
            drop = 0.0
            for leg in self.legs:
                R = self.foot_rot(leg)
                end = leg.pos + R @ (leg.end - leg.sole)
                hip = P @ leg.hip
                reach = .985 * (leg.l1 + leg.l2)
                h = (end.xy - hip.xy).length
                allowed = math.sqrt(max(0.0, reach * reach - h * h))
                drop = max(drop, hip.z - (end.z + allowed))
            floor = -self.L * (.03 + .11 * getattr(self, "run", 0.0) + .12)
            drop = min(drop, self.z.x - floor)
            if drop <= 1e-4:
                break
            self.z.x -= drop
            P = self.pelvis()
        rot3 = P.to_3x3()
        side_axis = rot3 @ Vector((1, 0, 0))
        hz = self.hip_z
        U = P @ Matrix.Translation((0, 0, hz)) @ Matrix.Rotation(-self.twist.x * .6, 4, "Z") \
            @ Matrix.Rotation(self.up_pitch.x, 4, "X") @ Matrix.Rotation(self.up_roll.x, 4, "Y") \
            @ Matrix.Translation((0, 0, -hz))
        for p in self.pieces:
            if p["role"] == "pelvis":
                out[p["obj"]] = P @ p["rest"]
            elif p["role"] == "upper":
                out[p["obj"]] = U @ p["rest"]
            elif p["role"] == "arm":
                piv = self.arm_pivot.get(p["side"], self.arm_pivot.get(None, p["loc"]))
                A = U @ Matrix.Translation(piv) @ Matrix.Rotation(self.arm_pitch.x, 4, "X") @ Matrix.Translation(-piv)
                out[p["obj"]] = A @ p["rest"]
        for leg in self.legs:
            R = self.foot_rot(leg)
            end = leg.pos + R @ (leg.end - leg.sole)
            hip = P @ leg.hip
            d = end - hip
            dist = d.length
            reach = leg.l1 + leg.l2 - 1e-3
            self.stats["over"] = max(self.stats["over"], dist / (leg.l1 + leg.l2))
            dist = max(abs(leg.l1 - leg.l2) + 1e-3, min(reach, dist))
            u = d.normalized()
            bend = rot3 @ leg.bend
            bp = (bend - bend.dot(u) * u)
            bp = bp.normalized() if bp.length > 1e-6 else rot3 @ Vector((0, 1, 0))
            a = (leg.l1 ** 2 - leg.l2 ** 2 + dist ** 2) / (2 * dist)
            h = math.sqrt(max(0.0, leg.l1 ** 2 - a * a))
            knee = hip + u * a + bp * h
            end = hip + u * dist if (end - hip).length > reach else end
            q_t = align(leg.knee - leg.hip, Vector((1, 0, 0)), knee - hip, side_axis).to_4x4()
            q_s = align(leg.end - leg.knee, Vector((1, 0, 0)), end - knee, side_axis).to_4x4()
            M_t = Matrix.Translation(hip) @ q_t @ Matrix.Translation(-leg.hip)
            M_s = Matrix.Translation(knee) @ q_s @ Matrix.Translation(-leg.knee)
            for p in leg.thigh:
                out[p["obj"]] = M_t @ p["rest"]
            for p in leg.shin:
                out[p["obj"]] = M_s @ p["rest"]
            if leg.ankle is not None:
                M_f = Matrix.Translation(end) @ R.to_4x4() @ Matrix.Translation(-leg.ankle)
                for p in leg.foot:
                    out[p["obj"]] = M_f @ p["rest"]
            for ph, pb in leg.pistons:   # each half aims at the other
                hw, bw = M_t @ ph["loc"], M_s @ pb["loc"]
                axis0 = pb["loc"] - ph["loc"]
                fix_h = (q_t.to_3x3() @ axis0).rotation_difference(bw - hw).to_matrix().to_4x4()
                fix_b = (q_s.to_3x3() @ -axis0).rotation_difference(hw - bw).to_matrix().to_4x4()
                out[ph["obj"]] = Matrix.Translation(hw) @ fix_h @ Matrix.Translation(-hw) @ out[ph["obj"]]
                out[pb["obj"]] = Matrix.Translation(bw) @ fix_b @ Matrix.Translation(-bw) @ out[pb["obj"]]
        return out


# ----------------------------------------------------------------------------- scene

def build_scene():
    for o in list(bpy.data.objects):
        bpy.data.objects.remove(o)
    scene = bpy.context.scene
    scene.render.fps = FPS
    scene.frame_start, scene.frame_end = 1, int(DURATION * FPS)
    # Ground
    mesh = bpy.data.meshes.new("Tanah")
    n, size = 120, 320.0
    verts, faces = [], []
    for j in range(n + 1):
        for i in range(n + 1):
            x = -size / 2 + size * i / n + 78
            y = -60 + size * j / n
            verts.append((x, y, ground(x, y)))
    for j in range(n):
        for i in range(n):
            a = j * (n + 1) + i
            faces.append((a, a + 1, a + n + 2, a + n + 1))
    mesh.from_pydata(verts, [], faces)
    mesh.shade_smooth() if hasattr(mesh, "shade_smooth") else None
    ground_obj = bpy.data.objects.new("Tanah", mesh)
    scene.collection.objects.link(ground_obj)
    mat = bpy.data.materials.new("Tanah rumput")
    mat.use_nodes = True
    nt = mat.node_tree
    bsdf = next(nd for nd in nt.nodes if nd.type == "BSDF_PRINCIPLED")
    noise = nt.nodes.new("ShaderNodeTexNoise")
    noise.inputs["Scale"].default_value = .08
    ramp = nt.nodes.new("ShaderNodeValToRGB")
    ramp.color_ramp.elements[0].color = (0.020, 0.045, 0.008, 1)
    ramp.color_ramp.elements[1].color = (0.040, 0.075, 0.016, 1)
    nt.links.new(noise.outputs[0], ramp.inputs[0])
    nt.links.new(ramp.outputs[0], bsdf.inputs["Base Color"])
    bsdf.inputs["Roughness"].default_value = .9
    mesh.materials.append(mat)
    # Lane lines so foot slip is easy to judge
    world = bpy.data.worlds.new("Langit")
    world.use_nodes = True
    bg = next(nd for nd in world.node_tree.nodes if nd.type == "BACKGROUND")
    bg.inputs[0].default_value = (0.45, 0.55, 0.7, 1)
    bg.inputs[1].default_value = .55
    scene.world = world
    sun = bpy.data.objects.new("Matahari", bpy.data.lights.new("Matahari", "SUN"))
    sun.data.energy = 3.8
    sun.data.color = (1.0, .96, .9)
    sun.rotation_euler = (math.radians(50), 0, math.radians(35))
    scene.collection.objects.link(sun)
    try:
        scene.view_settings.view_transform = "AgX"
        scene.view_settings.look = "AgX - Medium High Contrast"
    except TypeError:
        pass
    scene.view_settings.exposure = -.2
    return scene


def camera(scene, name, lens):
    cam = bpy.data.objects.new(name, bpy.data.cameras.new(name))
    cam.data.lens = lens
    cam.data.clip_start = .5
    cam.data.clip_end = 4000
    scene.collection.objects.link(cam)
    cam.rotation_mode = "XYZ"
    return cam


def look_at(cam, eye, target):
    cam.location = eye
    cam.rotation_euler = (Vector(target) - Vector(eye)).to_track_quat("-Z", "Y").to_euler()


def main():
    frames = int(ARGS[ARGS.index("--frames") + 1]) if "--frames" in ARGS else int(DURATION * FPS)
    scene = build_scene()
    robots = [Robot(m, s, a, t, i * LANE) for i, (m, s, a, t) in enumerate(ROBOTS)]
    cam_all = camera(scene, "Kamera RTS", 30)
    cam_close = camera(scene, "Kamera dekat", 32)
    focus = robots[-1]
    cam_inf = camera(scene, "Kamera infanteri F1", 32)
    for f in range(1, frames + 1):
        for r in robots:
            for _ in range(SUB):
                r.step()
            for obj, m in r.pose().items():
                loc, rot, scl = m.decompose()
                obj.location, obj.rotation_quaternion, obj.scale = loc, rot, scl
                obj.keyframe_insert("location", frame=f)
                obj.keyframe_insert("rotation_quaternion", frame=f)
        cx = sum(r.pos.x for r in robots) / len(robots)
        cy = sum(r.pos.y for r in robots) / len(robots)
        look_at(cam_all, (cx + 45, cy - 95, 88), (cx, cy + 6, 4))
        cam_all.keyframe_insert("location", frame=f)
        cam_all.keyframe_insert("rotation_euler", frame=f)
        fx, fy = focus.pos.x, focus.pos.y
        look_at(cam_close, (fx + 36, fy - 18, ground(fx, fy) + 12), (fx - 4, fy + 2, ground(fx, fy) + 5))
        cam_close.keyframe_insert("location", frame=f)
        cam_close.keyframe_insert("rotation_euler", frame=f)
        ix, iy = robots[0].pos.x, robots[0].pos.y
        look_at(cam_inf, (ix - 36, iy - 14, ground(ix, iy) + 11), (ix + 3, iy + 2, ground(ix, iy) + 5))
        cam_inf.keyframe_insert("location", frame=f)
        cam_inf.keyframe_insert("rotation_euler", frame=f)
    scene.frame_end = frames
    for r in robots:
        print(f"ROBOT {r.model}: leg {r.L / ELMO:.2f} m, steps {r.stats['steps']}, max reach {r.stats['over']:.3f}")
    os.makedirs(OUT, exist_ok=True)
    scene.camera = cam_all
    bpy.ops.wm.save_as_mainfile(filepath=OUT + "demo-gerak-robot.blend")
    if "--render" in ARGS:
        try:
            scene.render.engine = "BLENDER_EEVEE"
        except TypeError:
            scene.render.engine = "BLENDER_EEVEE_NEXT"
        scene.render.resolution_x, scene.render.resolution_y = 960, 540
        try:
            scene.eevee.taa_render_samples = 16
        except AttributeError:
            pass
        settings = scene.render.image_settings
        try:
            settings.media_type = "VIDEO"
        except (AttributeError, TypeError):
            pass
        settings.file_format = "FFMPEG"
        scene.render.ffmpeg.format = "MPEG4"
        scene.render.ffmpeg.codec = "H264"
        scene.render.ffmpeg.constant_rate_factor = "HIGH"
        for cam, name in ((cam_all, "demo-gerak-robot-rts.mp4"), (cam_close, "demo-gerak-robot-dekat.mp4")):
            scene.camera = cam
            scene.render.filepath = OUT + name
            bpy.ops.render.render(animation=True)
            print("RENDERED", OUT + name)


main()
