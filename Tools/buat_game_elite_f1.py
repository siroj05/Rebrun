"""Elite squad troopers F1 (Tech 2) -> squad game files for Tools/buat_regu.py (headless Blender).

    blender -b <lari-v2/SMG.blend | GL.blend> --python Tools/buat_game_elite_f1.py -- <output .blend>

Source: blender-assets/fraksi-1/duo-smg-granat/lari-v2 (user 2026-12-20: Elite Raider 3 SMG + 2 GL, Elite Anti-Tank
5 GL, camo kept as modelled). The source files are only read; the game copy is saved elsewhere.
- Pieces lose their SMG_/GL_ prefix; the root becomes "akar". "senjata" becomes "senjata_badan" because the squad
  exporter renames a piece called "senjata" to "laras" and these models already have a laras.
- Clips are the demo frames 1:1 (PIVOT.md): idle = frame 1, walk 42-78, run 144-168, aim = frame 224 held, fire = one SMG kick
  period (228-231) or one grenade launch with the drum's 45 degree turn (234-256). walk_fire reuses walk.
- death_a / death_b (user 2026-12-20: "unit hancur kaya pecah satu satu ... kaya unit tank"): the trooper breaks
  into its armour pieces, which fly out, tumble and come to rest on the ground. No hit clip.
- Team colour: material "19 | Merah bata" (the red accents) becomes FX1_TEAM_COLOR; the camo stays.
"""
import math
import random
import sys

import bpy
from mathutils import Matrix, Quaternion, Vector

OUT = sys.argv[sys.argv.index("--") + 1]
scene = bpy.context.scene
root = next(o for o in bpy.data.objects if o.name.endswith("_akar"))
PREFIX = root.name.split("_")[0] + "_"
GL = PREFIX == "GL_"
objs = [root] + sorted(root.children_recursive, key=lambda o: len(o.name))
order = []                                    # parents before children
todo = [root]
while todo:
    o = todo.pop(0)
    order.append(o)
    todo += sorted(o.children, key=lambda c: c.name)

FIRE = (234, 256) if GL else (228, 231)
CLIPS = [("idle", [1] * 30), ("walk", list(range(42, 79))), ("run", list(range(144, 169))),
         # aim HOLDS the raised pose (frame 224). Frames 198-224 are the raise itself: looped between shots it swung the
         # gun and arms up and down (user 2026-12-20: "senjatanya naik turun sama tangan robotnya").
         ("aim", [224] * 30), ("fire", list(range(FIRE[0], FIRE[1] + 1))),
         ("walk_fire", list(range(42, 79)))]

# ----------------------------------------------------------------------------- sample the demo (root space)
need = sorted({f for _, frames in CLIPS for f in frames})
poses = {}
for f in need:
    scene.frame_set(f)
    inv = root.matrix_world.inverted()
    poses[f] = {o.name: inv @ o.matrix_world for o in order[1:]}
rest = poses[1]


# ----------------------------------------------------------------------------- death: break into pieces
def shatter(seed, push, frames=60):
    """World poses per frame: every mesh piece flies from the idle pose, tumbles under gravity, bounces and rests."""
    rnd = random.Random(seed)
    fps = scene.render.fps
    g = 9.81
    centre = Vector((0, 0, 1.9))
    pieces = []
    for o in order[1:]:
        m0 = rest[o.name]
        if o.type != "MESH":
            continue
        corners = [Vector(c) for c in o.bound_box]
        mid = sum(corners, Vector()) / 8
        p = m0 @ mid
        heavy = o.name[len(PREFIX):] in ("pinggul", "dada")
        out = (p - centre)
        out.z *= .35
        out = (out.normalized() if out.length > 1e-4 else Vector((1, 0, 0))) + push
        out += Vector((rnd.uniform(-.45, .45), rnd.uniform(-.45, .45), 0))
        out.z = 0
        speed = rnd.uniform(.6, 1.1) if heavy else rnd.uniform(1.6, 3.4)
        vel = out.normalized() * speed + Vector((0, 0, rnd.uniform(1.0, 2.0) if heavy else rnd.uniform(2.4, 4.6)))
        axis = Vector((rnd.uniform(-1, 1), rnd.uniform(-1, 1), rnd.uniform(-1, 1))).normalized()
        spin = rnd.uniform(2, 5) if heavy else rnd.uniform(6, 16)          # rad/s
        pieces.append(dict(o=o, mid=mid, pos=p.copy(), rot=m0.to_quaternion(), scale=m0.to_scale(),
                           vel=vel, axis=axis, spin=spin, delay=rnd.uniform(0, 2) if not heavy else 0,
                           corners=corners))
    out_frames = []
    dt = 1 / fps
    for f in range(frames + 1):
        pose = {}
        for pc in pieces:
            if f > pc["delay"]:
                pc["vel"].z -= g * dt
                pc["pos"] += pc["vel"] * dt
                pc["rot"] = Quaternion(pc["axis"], pc["spin"] * dt) @ pc["rot"]
            m = Matrix.LocRotScale(None, pc["rot"], pc["scale"])
            low = min((m @ (c - pc["mid"])).z for c in pc["corners"]) + pc["pos"].z
            if low < 0:
                pc["pos"].z -= low
                if pc["vel"].z < 0:
                    pc["vel"].z = -pc["vel"].z * .22
                    pc["vel"].x *= .55
                    pc["vel"].y *= .55
                    pc["spin"] *= .5
                if pc["vel"].z < .6:                       # sliding on the ground: friction, no hop
                    pc["vel"].z = 0
                    pc["vel"].x *= .82
                    pc["vel"].y *= .82
                    pc["spin"] *= .8
            pose[pc["o"].name] = Matrix.Translation(pc["pos"]) @ m @ Matrix.Translation(-pc["mid"])
        out_frames.append(pose)
    return out_frames


def full(pose):
    """Non-mesh pieces (moncong) follow their parent as at rest."""
    result = dict(pose)
    for o in order[1:]:
        if o.name not in result:
            parent = result.get(o.parent.name, rest.get(o.parent.name, Matrix())) if o.parent != root else Matrix()
            parent_rest = rest.get(o.parent.name, Matrix()) if o.parent != root else Matrix()
            result[o.name] = parent @ parent_rest.inverted() @ rest[o.name]
    return result


timeline = []                                   # (clip name, [pose dict per frame])
for name, frames in CLIPS:
    timeline.append((name, [poses[f] for f in frames]))
timeline.append(("death_a", [full(p) for p in shatter(11, Vector((0, -.6, 0)))]))   # blown backwards
timeline.append(("death_b", [full(p) for p in shatter(29, Vector((.5, .3, 0)))]))   # thrown to the side

# ----------------------------------------------------------------------------- rebuild the file
for o in objs:
    o.animation_data_clear()
    for c in list(o.constraints):
        o.constraints.remove(c)
for a in list(bpy.data.actions):
    bpy.data.actions.remove(a)
scene.timeline_markers.clear()
for o in scene.objects:                          # studio floor etc. stay out of the game file
    if o not in objs:
        o.hide_render = True
for o in objs:
    o.rotation_mode = "QUATERNION"

start = 1
for name, frames in timeline:
    scene.timeline_markers.new(name, frame=start)
    for i, pose in enumerate(frames):
        for o in order[1:]:
            w = pose[o.name]
            parent = Matrix() if o.parent == root else pose[o.parent.name]
            basis = (parent @ o.matrix_parent_inverse).inverted() @ w
            loc, rot, scale = basis.decompose()
            o.location, o.rotation_quaternion, o.scale = loc, rot, scale
            o.keyframe_insert("location", frame=start + i)
            o.keyframe_insert("rotation_quaternion", frame=start + i)
            o.keyframe_insert("scale", frame=start + i)
    action = bpy.data.actions.new(name)           # clip length for Tools/paket_regu.py
    action.use_fake_user = True
    action.use_frame_range = True
    action.frame_start, action.frame_end = start, start + len(frames) - 1
    start += len(frames) + 10
# The exporter samples whole frames only, so the interpolation between keys never shows.
scene.frame_start, scene.frame_end = 1, start

for o in objs:
    o.name = "akar" if o is root else ("senjata_badan" if o.name == PREFIX + "senjata" else o.name[len(PREFIX):])
team = bpy.data.materials.get("19 | Merah bata")
assert team is not None, "red accent material missing"
team.name = "FX1_TEAM_COLOR"
scene.frame_set(1)
bpy.ops.wm.save_as_mainfile(filepath=OUT)
print("GAME", OUT, [(n, len(f)) for n, f in timeline])
