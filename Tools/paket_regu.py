"""Squad trooper game package (headless Blender), step 1 of Tools/buat_regu.py: UV, bake maps, Recoil GLB, clips.

Works on any trooper model made to the squad rules (see Tools/buat_regu.py): rigid pieces under an Empty "akar",
an Empty "moncong" at the muzzle, the gun piece named "laras" (or "senjata", exported as laras), one timeline marker
per clip (idle, walk, run, aim, fire, walk_fire, hit, death_a, death_b) and one action per clip giving its length.

    blender -b <trooper>.blend --python Tools/paket_regu.py -- <stem> <output folder>

Output folder: peta/*.png 1024 bake maps, objects3d/<stem>.glb (+ .glb.lua), klip.json (every clip as model-space
piece poses in Unity axes, plus the walk and run speed), geometri.json.
"""
import json
import math
import struct
import sys
from pathlib import Path

import bpy
import numpy as np
from mathutils import Matrix, Vector

ARGS = sys.argv[sys.argv.index("--") + 1:]
STEM = ARGS[0]
PAKET = Path(ARGS[1]).resolve()
MAPS = PAKET / "peta"
OBJ3D = PAKET / "objects3d"
for d in (MAPS, OBJ3D):
    d.mkdir(parents=True, exist_ok=True)
SIZE = 1024
ELMO = 8.0
TEAM = {"FX1_TEAM_COLOR", "FX2_TEAM_COLOR"}   # team-colour material per faction kit
# Armour paint per faction (user 2026-12-13: "ubah camo nya jadi warna abu bunker bangunan fraksi 1 untuk regu infantry
# dan seterusnya yang regu"). The paint materials bake in this colour (linear) instead of their own, keeping their
# light/dark variation (wear, stains); steel, brass, team colour, glow and hazard stripes stay as modelled.
# F1_Beton is the Faction 1 bunker concrete (rts-pc/tools/blender/f1_kit.py), about sRGB 94 97 91 on the buildings.
F1_CONCRETE = (0.150, 0.146, 0.136)
PAINT = {
    # x1.3: troopers carry more crevices and AO than a bunker wall; this lands their baked armour on the buildings'
    # baked concrete (measured 2026-12-13: x1.0 gave sRGB 74 vs 94).
    "F1_Unit_Hitam": tuple(c * 1.3 for c in F1_CONCRETE),          # main armour
    "F1_Unit_Arang": tuple(c * 1.3 * .62 for c in F1_CONCRETE),    # panels, a shade darker so they still read
}
RENAME = {"senjata": "laras"}      # scripts/unit_fraksi1.lua aims the piece named laras
LOOPS = {"idle", "walk", "run", "fire", "walk_fire"}


def piece_tree():
    """Blender object -> (game piece, parent piece), the root Empty "akar" first, parents before children."""
    root = bpy.data.objects["akar"]
    tree, todo = {}, [(root, None)]
    while todo:
        obj, parent = todo.pop(0)
        name = RENAME.get(obj.name, obj.name)
        tree[obj.name] = (name, parent)
        todo += [(child, name) for child in sorted(obj.children, key=lambda c: c.name) if child.type in ("MESH", "EMPTY")]
    return tree


TREE = piece_tree()
assert "moncong" in TREE and "laras" in {v[0] for v in TREE.values()}, "trooper needs pieces moncong and laras/senjata"

scene = bpy.context.scene
FPS = scene.render.fps
scene.frame_set(1)
objs = {n: bpy.data.objects[n] for n in TREE}
meshes = [o for o in objs.values() if o.type == "MESH"]
for o in scene.objects:
    o.select_set(False)
    if o.type == "MESH" and o.name not in objs:
        o.hide_render = True          # demo ground and extra troopers stay out of the bakes

# ----------------------------------------------------------------------------- UV: one shared atlas
for o in meshes:
    if not o.data.uv_layers:
        o.data.uv_layers.new(name="UVMap")
    o.select_set(True)
bpy.context.view_layer.objects.active = meshes[0]
bpy.ops.object.mode_set(mode="EDIT")
bpy.ops.mesh.select_all(action="SELECT")
bpy.ops.uv.smart_project(angle_limit=math.radians(60), island_margin=.004, area_weight=0.0,
                         correct_aspect=True, scale_to_bounds=False)
bpy.ops.uv.select_all(action="SELECT")
bpy.ops.uv.pack_islands(margin=.006, rotate=True)
bpy.ops.object.mode_set(mode="OBJECT")

# ----------------------------------------------------------------------------- bake
try:
    scene.render.engine = "CYCLES"
except TypeError:
    pass
scene.cycles.device = "CPU"
scene.render.bake.margin = 6
scene.render.bake.use_clear = True
materials = sorted({s.material for o in meshes for s in o.material_slots if s.material}, key=lambda m: m.name)


def image(name, color):
    img = bpy.data.images.new(name, SIZE, SIZE, alpha=False, float_buffer=False)
    img.colorspace_settings.name = "sRGB" if color else "Non-Color"
    return img


def bake(kind, img, value):
    """value(material, bsdf) -> socket or constant. Bakes it as emission into img."""
    saved = []
    for m in materials:
        nt = m.node_tree
        out = next(n for n in nt.nodes if n.type == "OUTPUT_MATERIAL" and n.is_active_output)
        bsdf = next(n for n in nt.nodes if n.type == "BSDF_PRINCIPLED")
        old = out.inputs["Surface"].links[0].from_socket if out.inputs["Surface"].is_linked else None
        em = nt.nodes.new("ShaderNodeEmission")
        v = value(m, bsdf)
        if isinstance(v, bpy.types.NodeSocket):
            nt.links.new(v, em.inputs["Color"])
        else:
            em.inputs["Color"].default_value = (v, v, v, 1) if isinstance(v, float) else v
        nt.links.new(em.outputs[0], out.inputs["Surface"])
        tex = nt.nodes.new("ShaderNodeTexImage")
        tex.image = img
        nt.nodes.active = tex
        saved.append((nt, out, old, em, tex))
    bpy.ops.object.bake(type=kind)
    for nt, out, old, em, tex in saved:
        nt.nodes.remove(em)
        nt.nodes.remove(tex)
        if old is not None:
            nt.links.new(old, out.inputs["Surface"])
    img.filepath_raw = str(MAPS / (img.name + ".png"))
    img.file_format = "PNG"
    img.save()


def repaint(m, bsdf, colour):
    """colour x (the material's own brightness / its design brightness): new hue, same variation."""
    s = bsdf.inputs["Base Color"]
    ref = max(.004, sum(c * w for c, w in zip(s.default_value[:3], (.2126, .7152, .0722))))
    if not s.is_linked:
        return tuple(colour) + (1,)
    nt = m.node_tree
    bw = nt.nodes.new("ShaderNodeRGBToBW")
    nt.links.new(s.links[0].from_socket, bw.inputs[0])
    ratio = nt.nodes.new("ShaderNodeMath")
    ratio.operation, ratio.use_clamp = "DIVIDE", False
    nt.links.new(bw.outputs[0], ratio.inputs[0])
    ratio.inputs[1].default_value = ref
    low = nt.nodes.new("ShaderNodeMath")
    low.operation = "MAXIMUM"
    nt.links.new(ratio.outputs[0], low.inputs[0])
    low.inputs[1].default_value = .55
    high = nt.nodes.new("ShaderNodeMath")
    high.operation = "MINIMUM"
    nt.links.new(low.outputs[0], high.inputs[0])
    high.inputs[1].default_value = 1.6
    mix = nt.nodes.new("ShaderNodeMix")
    mix.data_type, mix.blend_type = "RGBA", "MULTIPLY"
    mix.inputs[0].default_value = 1.0
    mix.inputs[6].default_value = tuple(colour) + (1,)
    nt.links.new(high.outputs[0], mix.inputs[7])
    return mix.outputs[2]


def base_color(m, bsdf):
    if m.name in TEAM:
        return (.5, .5, .5, 1)          # neutral under the team mask
    if m.name in PAINT:
        return repaint(m, bsdf, PAINT[m.name])
    s = bsdf.inputs["Base Color"]
    return s.links[0].from_socket if s.is_linked else tuple(s.default_value)


def emission(m, bsdf):
    strength = bsdf.inputs["Emission Strength"]
    return float(min(1.0, strength.default_value)) if not strength.is_linked else 1.0


scene.cycles.samples = 1
bake("EMIT", image("base-color", True), base_color)
bake("EMIT", image("mask-tim", False), lambda m, b: 1.0 if m.name in TEAM else 0.0)
bake("EMIT", image("emissive", False), emission)
bake("EMIT", image("metallic", False), lambda m, b: float(b.inputs["Metallic"].default_value))
scene.cycles.samples = 48
ao = image("ao", False)
for m in materials:
    nt = m.node_tree
    tex = nt.nodes.new("ShaderNodeTexImage")
    tex.image = ao
    nt.nodes.active = tex
bpy.ops.object.bake(type="AO")
ao.filepath_raw = str(MAPS / "ao.png")
ao.file_format = "PNG"
ao.save()
for m in materials:
    for n in [n for n in m.node_tree.nodes if n.type == "TEX_IMAGE" and n.image == ao]:
        m.node_tree.nodes.remove(n)

# ----------------------------------------------------------------------------- Recoil GLB


def geometry(obj, matrix):
    """Per-corner vertices (model space, metres), normals, UV (v flipped) and indices for one mesh."""
    me = obj.data
    me.calc_loop_triangles()
    uv = me.uv_layers.active.data
    normals = me.corner_normals
    nm = matrix.to_3x3().inverted().transposed()
    keys, pos, nor, tex, idx = {}, [], [], [], []
    for tri in me.loop_triangles:
        for li in tri.loops:
            v = me.loops[li].vertex_index
            p = matrix @ me.vertices[v].co
            n = (nm @ normals[li].vector).normalized()
            u = uv[li].uv
            key = (v, round(u.x, 6), round(u.y, 6), round(n.x, 4), round(n.y, 4), round(n.z, 4))
            if key not in keys:
                keys[key] = len(pos)
                pos.append(tuple(p))
                nor.append(tuple(n))
                tex.append((u.x, 1.0 - u.y))
            idx.append(keys[key])
    return (np.array(pos, "<f4"), np.array(nor, "<f4"), np.array(tex, "<f4"), np.array(idx, "<u4"))


class Glb:
    def __init__(self):
        self.blob, self.views, self.accessors, self.meshes, self.nodes = bytearray(), [], [], [], []
        self.index, self.pivot = {}, {}

    def array(self, data, kind, component, bounds=False):
        self.blob.extend(bytes(-len(self.blob) % 4))
        self.views.append({"buffer": 0, "byteOffset": len(self.blob), "byteLength": data.nbytes})
        self.blob.extend(data.tobytes())
        spec = {"bufferView": len(self.views) - 1, "type": kind, "componentType": component, "count": len(data)}
        if bounds:
            spec.update(min=data.min(axis=0).tolist(), max=data.max(axis=0).tolist())
        self.accessors.append(spec)
        return len(self.accessors) - 1

    def piece(self, name, pivot, parent, geo=None):
        node = {"name": name}
        self.index[name], self.pivot[name] = len(self.nodes), Vector(pivot)
        local = Vector(pivot) - (self.pivot[parent] if parent else Vector())
        node["translation"] = [c * ELMO for c in local]
        if parent:
            self.nodes[self.index[parent]].setdefault("children", []).append(self.index[name])
        if geo is not None:
            pos, nor, uv, idx = geo
            node["mesh"] = len(self.meshes)
            self.meshes.append({"primitives": [{"attributes": {
                "POSITION": self.array((pos - np.array(pivot, "<f4")) * ELMO, "VEC3", 5126, True),
                "NORMAL": self.array(nor, "VEC3", 5126),
                "TEXCOORD_0": self.array(uv, "VEC2", 5126)},
                "indices": self.array(idx, "SCALAR", 5125)}]})
        self.nodes.append(node)

    def save(self, stem):
        self.blob.extend(bytes(-len(self.blob) % 4))
        roots = [i for i, n in enumerate(self.nodes) if not any(i in m.get("children", ()) for m in self.nodes)]
        doc = {"asset": {"version": "2.0"}, "scene": 0, "scenes": [{"nodes": roots}], "nodes": self.nodes,
               "meshes": self.meshes, "bufferViews": self.views, "accessors": self.accessors,
               "buffers": [{"byteLength": len(self.blob)}]}
        js = json.dumps(doc, separators=(",", ":")).encode()
        js += b" " * (-len(js) % 4)
        head = struct.pack("<4s3I4s", b"glTF", 2, 28 + len(js) + len(self.blob), len(js), b"JSON")
        (OBJ3D / f"{stem}.glb").write_bytes(head + js + struct.pack("<I4s", len(self.blob), b"BIN\0") + self.blob)
        (OBJ3D / f"{stem}.glb.lua").write_text(
            f'return {{tex1 = "{stem}-tex1.png", tex2 = "{stem}-tex2.png", '
            'fliptextures = true, invertteamcolor = false, s3ocompat = true}\n', encoding="utf-8")
        return sum(self.accessors[m["primitives"][0]["indices"]]["count"] // 3 for m in self.meshes)


scene.frame_set(1)
rest = {n: o.matrix_world.copy() for n, o in objs.items()}
report = {}
living = Glb()
parts = {}
for name, (piece, parent) in TREE.items():
    o = objs[name]
    geo = geometry(o, o.matrix_world) if o.type == "MESH" else None
    if geo is not None:
        parts[piece] = len(geo[3]) // 3
    living.piece(piece, o.matrix_world.translation, parent, geo)
report["hidup"] = {"file": STEM + ".glb", "segitiga": living.save(STEM), "bagian": parts,
                   "pivot_m": {n: list(p) for n, p in living.pivot.items()}}

# ----------------------------------------------------------------------------- clips
# Feet: pieces named kaki_* / telapak_*, otherwise the two meshes lowest at rest.
FEET = [n for n in TREE if n.startswith(("kaki_", "telapak_"))] or sorted(
    (n for n, o in objs.items() if o.type == "MESH"),
    key=lambda n: min((objs[n].matrix_world @ Vector(c)).z for c in objs[n].bound_box))[:2]
# Unity axes as Tools/import_faction2.py + Faction2Match.LoadModel (infantry keep +X right, no X mirror): unity = (x, z, y).
M = Matrix(((1, 0, 0), (0, 0, 1), (0, 1, 0)))
lengths = {a.name: int(round(a.frame_range[1] - a.frame_range[0])) for a in bpy.data.actions if a.name != "all_clips"}
markers = {m.name: m.frame for m in scene.timeline_markers}
clips = []
for clip, start in sorted(markers.items(), key=lambda kv: kv[1]):
    count = lengths[clip] + 1
    tracks = {TREE[n][0]: {"pos": [], "fwd": [], "up": []} for n in TREE if n != "akar"}
    feet = {n: [] for n in FEET}
    for f in range(start, start + count):
        scene.frame_set(f)
        for name, (piece, _) in TREE.items():
            if name == "akar":
                continue
            o = objs[name]
            delta = o.matrix_world @ rest[name].inverted()
            t = M @ (delta @ rest[name].translation)
            r = M @ delta.to_3x3().normalized() @ M.transposed()
            fwd, up = r @ Vector((0, 0, 1)), r @ Vector((0, 1, 0))
            tracks[piece]["pos"] += [round(v, 4) for v in t]
            tracks[piece]["fwd"] += [round(v, 4) for v in fwd]
            tracks[piece]["up"] += [round(v, 4) for v in up]
        for foot in feet:
            w = objs[foot].matrix_world
            sole = min((w @ Vector(c)).z for c in objs[foot].bound_box)
            feet[foot].append((sole, w.translation.y))
    entry = {"name": clip, "frames": count, "fps": FPS, "loop": clip in LOOPS,
             "pieces": [{"name": k, **v} for k, v in tracks.items()]}
    if clip in ("walk", "run", "walk_fire"):
        # Planted feet slide backwards at the body's speed: average that over the frames each sole is down.
        speeds = []
        for samples in feet.values():
            low = min(s for s, _ in samples)
            for (s0, y0), (s1, y1) in zip(samples, samples[1:]):
                if s0 < low + .02 and s1 < low + .02:
                    speeds.append((y0 - y1) * FPS)
        speed = float(np.median(speeds)) if speeds else 0.0
        entry["speed"] = round(speed, 4)
        entry["stride"] = round(speed * (count - 1) / FPS, 4)
    clips.append(entry)
scene.frame_set(1)
(PAKET / "klip.json").write_text(json.dumps({"source": bpy.data.filepath,
                                             "clips": clips}, separators=(",", ":")), encoding="utf-8")
report["klip"] = {c["name"]: {k: c[k] for k in ("frames", "loop", "speed", "stride") if k in c} for c in clips}
report["atlas_px"] = SIZE
(PAKET / "geometri.json").write_text(json.dumps(report, indent=2), encoding="utf-8")
bpy.ops.wm.save_as_mainfile(filepath=str(PAKET / f"{STEM}-paket.blend"))
print("PAKET", json.dumps({"segitiga": report["hidup"]["segitiga"], "klip": report["klip"]}))
