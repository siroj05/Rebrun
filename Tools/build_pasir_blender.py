"""Build the Hamparan Pasir source scene in Blender (run in its own background process):

  blender -b --factory-startup --python Tools/build_pasir_blender.py

Reads Assets/Resources/PathTest/pasir (make_pasir.py output), builds the 2 m terrain, a layered
sand material on the scanned Rippled Sand / Canyon Dry Mud maps, the lighting from CLAUDE.md,
three cameras and a Riot Tank for scale, renders them, and saves blender-assets/peta/hamparan-pasir.
"""
import json
import math
import time
from pathlib import Path

import bpy
from mathutils import Vector

PROJECT = Path(__file__).resolve().parents[1]
DATA = PROJECT / "Assets/Resources/PathTest/pasir"
OUT = PROJECT.parent / "blender-assets/peta/hamparan-pasir"
TANK = PROJECT.parent / "rts-pc-v3/game/RTSPC.sdd/objects3d/riot-tank-f2.glb"
WIND = math.radians(-35)          # ripple crests run across this direction
SAND_GAIN = (3.3, 2.5, 1.75)      # scanned sand averages linear (0.14, 0.12, 0.07) -> warm (0.46, 0.29, 0.12)

config = json.loads((DATA / "Map.json").read_text(encoding="utf-8"))
W, D, DATA_STEP = config["width"], config["depth"], config["grid"]
DATA_COLS = W // DATA_STEP + 1
# Experimental asset budget is 600-17,000 triangles. The gentle dunes keep an 8 m mesh within
# 1 cm of the 2 m height data that Recoil uses: 96 x 80 quads = 15,360 triangles.
STEP = 8
COLS, ROWS = W // STEP + 1, D // STEP + 1
SKIP = STEP // DATA_STEP
HEIGHTS = [config["heights"][r * SKIP * DATA_COLS + c * SKIP] for r in range(ROWS) for c in range(COLS)]


def ground_z(x, y):
    """Height of the rendered 8 m mesh (bilinear), so props sit on the visible surface."""
    fx, fy = (x + W / 2) / STEP, (y + D / 2) / STEP
    c, r = min(int(fx), COLS - 2), min(int(fy), ROWS - 2)
    tx, ty = fx - c, fy - r
    h = lambda cc, rr: HEIGHTS[rr * COLS + cc]
    return (h(c, r) * (1 - tx) + h(c + 1, r) * tx) * (1 - ty) + (h(c, r + 1) * (1 - tx) + h(c + 1, r + 1) * tx) * ty


# ---------------------------------------------------------------- scene
bpy.ops.wm.read_factory_settings(use_empty=True)
scene = bpy.context.scene
scene.name = "Hamparan Pasir"
scene.unit_settings.system = "METRIC"
collection = bpy.data.collections.new("Hamparan Pasir")
scene.collection.children.link(collection)
root = bpy.data.objects.new("Medan", None)
collection.objects.link(root)

vertices = [(c * STEP - W / 2, r * STEP - D / 2, HEIGHTS[r * COLS + c]) for r in range(ROWS) for c in range(COLS)]
faces = [(r * COLS + c, r * COLS + c + 1, (r + 1) * COLS + c + 1, (r + 1) * COLS + c)
         for r in range(ROWS - 1) for c in range(COLS - 1)]
mesh = bpy.data.meshes.new("Pasir 8 m")
mesh.from_pydata(vertices, [], faces)
mesh.shade_smooth()
uv = mesh.uv_layers.new(name="Peta")
coords = [0.0] * (len(mesh.loops) * 2)
for loop in mesh.loops:
    x, y, _ = vertices[loop.vertex_index]
    coords[loop.index * 2], coords[loop.index * 2 + 1] = x / W + .5, y / D + .5
uv.data.foreach_set("uv", coords)
ground = bpy.data.objects.new("Medan Hamparan Pasir", mesh)
ground.parent = root
collection.objects.link(ground)


# ---------------------------------------------------------------- node builder
class B:
    def __init__(self, material):
        material.use_nodes = True
        self.nodes, self.links = material.node_tree.nodes, material.node_tree.links
        self.nodes.clear()
        self.output = self.nodes.new("ShaderNodeOutputMaterial")
        self.bsdf = self.nodes.new("ShaderNodeBsdfPrincipled")
        self.links.new(self.bsdf.outputs[0], self.output.inputs["Surface"])
        tc = self.nodes.new("ShaderNodeTexCoord")
        self.obj, self.uv = tc.outputs["Object"], tc.outputs["UV"]

    @staticmethod
    def sock(sockets, key):
        if isinstance(key, int):
            return [s for s in sockets if s.enabled][key]
        return next(s for s in sockets if s.enabled and (s.name == key or s.identifier == key))

    def node(self, kind, inputs=None, **props):
        n = self.nodes.new(kind)
        for k, v in props.items():
            setattr(n, k, v)
        for k, v in (inputs or {}).items():
            s = self.sock(n.inputs, k)
            if isinstance(v, bpy.types.NodeSocket):
                self.links.new(v, s)
            else:
                s.default_value = v
        return n

    def warped(self):
        """Object coordinates pushed about +-0.3 m by noise, so image tiles lose their straight seams."""
        if not hasattr(self, "_warped"):
            n = self.node("ShaderNodeTexNoise", {"Vector": self.obj, "Scale": .35, "Detail": 2.0})
            centred = self.node("ShaderNodeVectorMath", {0: self.sock(n.outputs, "Color"), 1: (.5, .5, 0)},
                                operation="SUBTRACT").outputs[0]
            push = self.node("ShaderNodeVectorMath", {0: centred, "Scale": .6}, operation="SCALE").outputs[0]
            self._warped = self.node("ShaderNodeVectorMath", {0: self.obj, 1: push}, operation="ADD").outputs[0]
        return self._warped

    def coords(self, scale=1.0, angle=0.0, stretch=(1, 1), offset=(0, 0), warp=False):
        m = self.node("ShaderNodeMapping", {"Vector": self.warped() if warp else self.obj})
        m.inputs["Rotation"].default_value = (0, 0, angle)
        m.inputs["Scale"].default_value = (stretch[0] / scale, stretch[1] / scale, 1 / scale)
        m.inputs["Location"].default_value = (offset[0], offset[1], 0)
        return m.outputs["Vector"]

    def image(self, name, vector, data=False):
        n = self.node("ShaderNodeTexImage", {"Vector": vector})
        n.image = bpy.data.images.load(str(DATA / f"{name}.png"), check_existing=True)
        if data:
            n.image.colorspace_settings.name = "Non-Color"
        else:
            n.image.alpha_mode = "CHANNEL_PACKED"
        return n

    def noise(self, vector, scale, detail=3.0, rough=.55):
        return self.sock(self.node("ShaderNodeTexNoise", {"Vector": vector, "Scale": scale, "Detail": detail,
                                                          "Roughness": rough}).outputs, "Fac")

    def vor(self, vector, scale, feature="F1", output="Distance", **props):
        n = self.node("ShaderNodeTexVoronoi", {"Vector": vector, "Scale": scale}, feature=feature, **props)
        return self.sock(n.outputs, output)

    def ramp(self, value, lo, hi, a=0.0, b=1.0):
        n = self.node("ShaderNodeMapRange", {"Value": value, "From Min": lo, "From Max": hi, "To Min": a, "To Max": b})
        return n.outputs["Result"]

    def mix(self, factor, a, b, blend="MIX"):
        n = self.nodes.new("ShaderNodeMix")
        n.data_type, n.blend_type, n.clamp_result = "RGBA", blend, False
        for index, value in ((0, factor), (6, a), (7, b)):
            if isinstance(value, bpy.types.NodeSocket):
                self.links.new(value, n.inputs[index])
            else:
                n.inputs[index].default_value = value if index else value
        return n.outputs[2]

    def mulf(self, color, value):
        """Multiply a color by a scalar socket."""
        return self.mix(1.0, color, self.node("ShaderNodeCombineColor", {"Red": value, "Green": value,
                                                                         "Blue": value}).outputs[0], "MULTIPLY")

    def _math(self, op, a, b):
        n = self.nodes.new("ShaderNodeMath")
        n.operation = op
        for i, v in enumerate((a, b)):
            if isinstance(v, bpy.types.NodeSocket):
                self.links.new(v, n.inputs[i])
            else:
                n.inputs[i].default_value = v
        return n.outputs[0]

    def bump(self, height, distance, strength=1.0, normal=None):
        n = self.node("ShaderNodeBump", {"Height": height, "Distance": distance, "Strength": strength})
        if normal is not None:
            self.links.new(normal, n.inputs["Normal"])
        return n.outputs["Normal"]


material = bpy.data.materials.new("Pasir beriak")
b = B(material)

# 1. Base per area: two scanned sand samples (second rotated and larger) blended by a 20 m noise.
mask = b.node("ShaderNodeSeparateColor", {"Color": b.image("SurfaceMask", b.uv, data=True).outputs["Color"]})
mask_img = mask.inputs["Color"].links[0].from_node
mask_img.extension = "EXTEND"
packed_w, tint_w, deposit_w = mask.outputs["Red"], mask.outputs["Green"], mask.outputs["Blue"]
p1 = b.coords(2.6, WIND, warp=True)
# Same wind direction (crossed ripples read as a diamond grid); only scale and offset differ.
p2 = b.coords(3.3, WIND + math.radians(6), offset=(.43, .17), warp=True)
breakup = b.ramp(b.noise(b.coords(1, 0), .045, 4), .38, .62)
sand1, sand2 = b.image("SandSurface", p1), b.image("SandSurface", p2)
sand = b.mix(breakup, sand1.outputs["Color"], sand2.outputs["Color"])
sand_rough = b.mix(breakup, sand1.outputs["Alpha"], sand2.outputs["Alpha"])
sand = b.mix(1.0, sand, (*SAND_GAIN, 1), "MULTIPLY")
mud_p = b.coords(3.4, .4, offset=(.27, .61), warp=True)
mud = b.image("MudSurface", mud_p)
mud_col = b.mix(1.0, mud.outputs["Color"], (1.55, 1.42, 1.32, 1), "MULTIPLY")
# Packed sand stays sand-coloured; the mud scan only lends its grain, never its cracks.
packed = b.ramp(packed_w, .18, .42, 0, .4)
color = b.mix(packed, sand, b.mix(.55, mud_col, sand))

# 2. Layered variation: large stains, medium patches, small grain, mask tint/deposits.
large = b.noise(b.coords(1, .3), .011, 3, .5)
color = b.mix(b.ramp(large, .32, .7), color, b.mix(1.0, color, (1.16, .93, .78, 1), "MULTIPLY"))
color = b.mulf(color, b.ramp(b.noise(b.coords(1, 2.2), .02, 3), .3, .72, .84, 1.1))
color = b.mulf(color, b.ramp(b.noise(b.coords(1, 1.1), .07, 3), .3, .7, .9, 1.07))
color = b.mulf(color, b.ramp(b.noise(b.coords(1, .0), 3.1, 2), .3, .7, .95, 1.04))
color = b.mulf(color, b.ramp(tint_w, 0, 1, .9, 1.08))
color = b.mulf(color, b.ramp(deposit_w, 0, 1, .86, 1.1))

# 3. Wear for sand: wind streaks, coarse grit in the hollows.
streak = b.noise(b.coords(1, WIND + math.pi / 2, stretch=(.12, 1.0)), .9, 3, .6)
color = b.mulf(color, b.ramp(streak, .3, .72, .93, 1.06))
grit_cells = b.vor(b.coords(1, .7), 7.5, "F1", "Distance")
grit_cluster = b.ramp(b.noise(b.coords(1, 0), .55, 2), .48, .66)
hollow = b.ramp(b.node("ShaderNodeSeparateXYZ", {"Vector": b.node("ShaderNodeNewGeometry").outputs["Position"]})
                .outputs["Z"], .5, 1.6, 1, 0)
grit_amount = b._math("MULTIPLY", grit_cluster, b._math("ADD", b._math("MULTIPLY", hollow, .7),
                                                         b._math("MULTIPLY", packed_w, 1.5)))
grit = b._math("MULTIPLY", b.ramp(grit_cells, .16, .05), grit_amount)
color = b.mix(b._math("MINIMUM", grit, 1.0), color, (.055, .04, .028, 1))

# 4. Environment: wind-bleached crests, slightly redder and darker hollows.
height = b.node("ShaderNodeSeparateXYZ", {"Vector": b.node("ShaderNodeNewGeometry").outputs["Position"]}).outputs["Z"]
color = b.mix(b.ramp(height, 1.3, 2.4, 0, .35), color, b.mix(1.0, color, (1.1, 1.08, 1.06, 1), "MULTIPLY"))
color = b.mix(b.ramp(height, 1.0, .25, 0, .3), color, b.mix(1.0, color, (.93, .86, .8, 1), "MULTIPLY"))
b.links.new(color, b.sock(b.bsdf.inputs, "Base Color"))
rough = b.ramp(b.mix(packed, sand_rough, mud.outputs["Alpha"]), 0, 1, .74, .97)
grit_f = b._math("MINIMUM", grit, 1.0)
b.links.new(b._math("ADD", rough, b._math("MULTIPLY", b._math("SUBTRACT", .62, rough), grit_f)),
            b.sock(b.bsdf.inputs, "Roughness"))
b.sock(b.bsdf.inputs, "Specular IOR Level").default_value = .35

# 5. Bump in two layers on top of the scanned normals: wind ripples (shape), then grain (micro).
nmap = b.node("ShaderNodeNormalMap", {"Strength": .5,
                                      "Color": b.mix(breakup, b.image("SandNormal", p1, True).outputs["Color"],
                                                     b.image("SandNormal", p2, True).outputs["Color"])})
ripple_p = b.coords(1, WIND)
ripples = b.node("ShaderNodeTexWave", {"Vector": ripple_p, "Scale": 1.35, "Distortion": 6.0, "Detail": 3.0,
                                       "Detail Scale": .8, "Detail Roughness": .5},
                 wave_type="BANDS", bands_direction="X", wave_profile="SAW")
ripple_h = b._math("MULTIPLY", b.sock(ripples.outputs, "Fac"), b.ramp(packed_w, 0, .35, 1, .2))
normal = b.bump(ripple_h, .03, .7, nmap.outputs["Normal"])
# Ripple crests catch light, troughs hold darker grains: keeps the pattern readable from the RTS camera.
color = b.mulf(color, b.ramp(ripple_h, 0, 1, .9, 1.07))
b.links.new(color, b.sock(b.bsdf.inputs, "Base Color"))
micro = b._math("ADD", b.noise(b.coords(1, 0), 160, 2), b._math("MULTIPLY", grit, .8))
normal = b.bump(micro, .003, .6, normal)
b.links.new(normal, b.sock(b.bsdf.inputs, "Normal"))
mesh.materials.append(material)

# ---------------------------------------------------------------- tank for scale
before = set(bpy.data.objects)
bpy.ops.import_scene.gltf(filepath=str(TANK))
parts = [o for o in bpy.data.objects if o not in before]
tank_root = bpy.data.objects.new("Tank uji (skala)", None)
collection.objects.link(tank_root)
for o in parts:
    for c in o.users_collection:
        c.objects.unlink(o)
    collection.objects.link(o)
    if o.parent is None:
        o.parent = tank_root
meshes = [o for o in parts if o.type == "MESH"]
# Recoil model: elmos (8 per metre), Y up, Z forward. tex1 = colour + team mask in alpha.
tank_mat = bpy.data.materials.new("Tank uji tex1")
tb = B(tank_mat)
tex1 = tb.node("ShaderNodeTexImage", {"Vector": tb.uv})
tex1.image = bpy.data.images.load(str(TANK.parent.parent / "unittextures/riot-tank-f2-tex1.png"))
tex1.image.alpha_mode = "CHANNEL_PACKED"
team = tb.mix(tex1.outputs["Alpha"], tex1.outputs["Color"],
              tb.mix(1.0, tex1.outputs["Color"], (.08, .3, .75, 1), "MULTIPLY"))
tb.links.new(team, tb.sock(tb.bsdf.inputs, "Base Color"))
tb.sock(tb.bsdf.inputs, "Roughness").default_value = .55
tb.sock(tb.bsdf.inputs, "Metallic").default_value = .45
for o in meshes:
    o.data.materials.clear()
    o.data.materials.append(tank_mat)
tank_root.scale = (1 / 8, 1 / 8, 1 / 8)
tank_root.rotation_euler = (math.radians(-90), 0, math.radians(28))
bpy.context.view_layer.update()
pts = [o.matrix_world @ Vector(c) for o in meshes for c in o.bound_box]
cx = (max(p.x for p in pts) + min(p.x for p in pts)) / 2
cy = (max(p.y for p in pts) + min(p.y for p in pts)) / 2
tank_root.location = (-cx, -cy, ground_z(0, 0) - min(p.z for p in pts))

# ---------------------------------------------------------------- light, colour, render
SUN_EL, SUN_AZ = math.radians(27), math.radians(205)
sun_dir = Vector((math.cos(SUN_EL) * math.cos(SUN_AZ), math.cos(SUN_EL) * math.sin(SUN_AZ), math.sin(SUN_EL)))
light = bpy.data.lights.new("Matahari", "SUN")
light.energy, light.color, light.angle = 4.0, (1.0, .93, .82), math.radians(.8)
sun = bpy.data.objects.new("Matahari", light)
scene.collection.objects.link(sun)
sun.rotation_euler = (-sun_dir).to_track_quat("-Z", "Y").to_euler()

world = bpy.data.worlds.new("Langit gurun")
scene.world = world
world.use_nodes = True
wn = world.node_tree.nodes
sky = wn.new("ShaderNodeTexSky")
types = [i.identifier for i in sky.bl_rna.properties["sky_type"].enum_items]
sky.sky_type = "MULTIPLE_SCATTERING" if "MULTIPLE_SCATTERING" in types else types[0]
if hasattr(sky, "sun_disc"):
    sky.sun_disc = False
sky.sun_elevation = SUN_EL
sky.sun_rotation = math.atan2(sun_dir.x, sun_dir.y)
world.node_tree.links.new(sky.outputs["Color"], wn["Background"].inputs["Color"])
wn["Background"].inputs["Strength"].default_value = .22

for engine in ("BLENDER_EEVEE", "BLENDER_EEVEE_NEXT"):
    try:
        scene.render.engine = engine
        break
    except TypeError:
        pass
scene.eevee.use_raytracing = True
scene.eevee.taa_render_samples = 40
scene.eevee.use_shadows = True
scene.view_settings.view_transform = "AgX"
looks = [i.identifier for i in scene.view_settings.bl_rna.properties["look"].enum_items]
scene.view_settings.look = next((l for l in looks if "Medium High" in l), "None")
scene.view_settings.exposure = -.4
scene.render.resolution_x, scene.render.resolution_y = 1600, 900
scene.render.image_settings.file_format = "PNG"


def camera(name, location, focus, lens):
    data = bpy.data.cameras.new(name)
    data.lens, data.clip_start, data.clip_end = lens, .1, 3000
    obj = bpy.data.objects.new(name, data)
    collection.objects.link(obj)
    obj.location = location
    obj.rotation_euler = (Vector(focus) - Vector(location)).to_track_quat("-Z", "Y").to_euler()
    return obj


def at(x, y, up):
    return (x, y, ground_z(x, y) + up)


g0 = ground_z(0, 0)
shots = [
    (camera("Kamera RTS penuh", (0, -520, 560), (0, -10, 0), 32), "pasir-rts-penuh.png"),
    (camera("Kamera RTS main", at(14, -44, 56), at(6, 2, 0), 30), "pasir-rts-main.png"),
    (camera("Close-up tank", at(9, -12, 4.2), (0, 0, g0 + 1.0), 35), "pasir-dekat.png"),
    (camera("Close-up pasir", at(-16, -24, 1.5), at(-14.5, -19.5, 0), 30), "pasir-butir.png"),
]
scene.camera = shots[1][0]
OUT.mkdir(parents=True, exist_ok=True)
bpy.ops.file.pack_all()
bpy.ops.wm.save_as_mainfile(filepath=str(OUT / "hamparan-pasir.blend"))
report = {"triangles": 2 * len(faces), "renders": {}}
for cam, name in shots:
    scene.camera = cam
    scene.render.filepath = str(OUT / name)
    t = time.time()
    bpy.ops.render.render(write_still=True)
    report["renders"][name] = round(time.time() - t, 1)
scene.camera = shots[1][0]
bpy.ops.wm.save_mainfile()
print("PASIR_REPORT", json.dumps(report))
