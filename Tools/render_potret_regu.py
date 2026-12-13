"""Squad card portraits for the HUD (user 2026-12-13: "card nya sekarang pakai foto asli, untuk yang udah berubah jadi
regu"). Renders each squad's troopers from <model>/paket/<model>-paket.blend (idle pose) with the BAKED game maps
(bunker-grey camo, team colour, glow) on a transparent background, 512 px.

    blender -b --factory-startup --python Tools/render_potret_regu.py -- <out folder>

Then crop each PNG to its alpha bounds, pad 10 % to a square, resize to 256 and copy over
Assets/Resources/RtsUi/Portraits/<unit key with ->.png (PNGs are not in git).
"""
import bpy, sys, math
from pathlib import Path
from mathutils import Vector
ASSETS = Path("D:/code/GAME DEV/blender-assets")
def folder(model): return ASSETS / ("fraksi-2" if model.endswith("f2") else "fraksi-1") / model
OUT = Path(sys.argv[sys.argv.index("--")+1])
TEAM = (0.12, 0.35, 0.85)   # linear blue, like the player colour in the HUD screenshots
SQUADS = {
    "robot-infanteri": [("infanteri-berat-f1", (0, 0)), ("infanteri-rifle-f1", (-1.7, -1.1)), ("infanteri-rifle-f1", (1.7, -1.3))],
    "robot-roket":     [("infanteri-bazooka-f1", (0, 0)), ("infanteri-rifle-f1", (-1.7, -1.1)), ("infanteri-bazooka-f1", (1.7, -1.3))],
    "robot-skirmisher":[("infanteri-sniper-f1", (-1.0, 0)), ("infanteri-sniper-f1", (1.1, -1.1))],
    "robot-infanteri-f2": [("infanteri-smg-f2", (0, 0)), ("infanteri-smg-f2", (-1.7, -1.1)), ("infanteri-smg-f2", (1.7, -1.3))],
    "robot-roket-f2":  [("infanteri-bazooka-f2", (0, 0)), ("infanteri-rifle-f2", (-1.7, -1.1)), ("infanteri-bazooka-f2", (1.7, -1.3))],
}
ONLY = sys.argv[sys.argv.index("--")+2:]   # optional portrait keys to render
SQUADS = {k: v for k, v in SQUADS.items() if not ONLY or k in ONLY}
mats = {}
def material(model):
    if model in mats: return mats[model]
    peta = folder(model) / "paket/peta"
    m = bpy.data.materials.new(model); m.use_nodes = True
    nt = m.node_tree; N = nt.nodes; L = nt.links
    bsdf = next(n for n in N if n.type == "BSDF_PRINCIPLED")
    def img(name, colour=True):
        t = N.new("ShaderNodeTexImage"); t.image = bpy.data.images.load(str(peta / name))
        if not colour: t.image.colorspace_settings.name = "Non-Color"
        return t
    base, mask, metal, emit = img("base-color.png"), img("mask-tim.png", False), img("metallic.png", False), img("emissive.png", False)
    mix = N.new("ShaderNodeMix"); mix.data_type = "RGBA"; mix.blend_type = "MULTIPLY"
    L.new(mask.outputs[0], mix.inputs[0]); L.new(base.outputs[0], mix.inputs[6]); mix.inputs[7].default_value = (*TEAM, 1)
    L.new(mix.outputs[2], bsdf.inputs["Base Color"])
    L.new(metal.outputs[0], bsdf.inputs["Metallic"])
    bsdf.inputs["Roughness"].default_value = .55
    L.new(emit.outputs[0], bsdf.inputs["Emission Strength"]); bsdf.inputs["Emission Color"].default_value = (.4, .85, 1, 1)
    mats[model] = m; return m

def clear():
    for o in list(bpy.data.objects): bpy.data.objects.remove(o, do_unlink=True)

sc = bpy.context.scene
try: sc.render.engine = "BLENDER_EEVEE_NEXT"
except TypeError: sc.render.engine = "BLENDER_EEVEE"
sc.render.film_transparent = True
sc.render.resolution_x = sc.render.resolution_y = 512
sc.view_settings.view_transform = "AgX"
try: sc.view_settings.look = "AgX - Medium High Contrast"
except TypeError: pass
sc.view_settings.exposure = -.5
w = bpy.data.worlds.new("w"); sc.world = w; w.use_nodes = True
bg = next(n for n in w.node_tree.nodes if n.type == "BACKGROUND"); bg.inputs[0].default_value = (.5, .55, .62, 1); bg.inputs[1].default_value = .9

clear()
for key, members in SQUADS.items():
    clear()
    for model, (x, y), rot in [(m, p, (k*17) % 40 - 15) for k, (m, p) in enumerate(members)]:
        src = folder(model) / "paket" / f"{model}-paket.blend"
        with bpy.data.libraries.load(str(src), link=False) as (data_from, data_to):
            data_to.objects = [n for n in data_from.objects if not n.startswith("DEMO")]
        new = [o for o in data_to.objects if o]
        for o in new:
            sc.collection.objects.link(o)
            if o.type == "MESH":
                o.data = o.data.copy(); o.data.materials.clear(); o.data.materials.append(material(model))
        root = next(o for o in new if o.parent is None and o.name.startswith("akar"))
        root.location = (x, y, 0); root.rotation_euler = (0, 0, math.radians(rot))
    sc.frame_set(20)
    bpy.context.view_layer.update()
    meshes = [o for o in bpy.data.objects if o.type == "MESH" and not o.hide_render]
    pts = [o.matrix_world @ Vector(c) for o in meshes for c in o.bound_box]
    lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
    hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
    centre = (lo + hi) / 2; size = (hi - lo).length
    sun = bpy.data.objects.new("sun", bpy.data.lights.new("sun", "SUN")); sun.data.energy = 4; sun.data.color = (1, .96, .9)
    sun.rotation_euler = (math.radians(45), 0, math.radians(200)); sc.collection.objects.link(sun)
    cam = bpy.data.objects.new("cam", bpy.data.cameras.new("cam")); sc.collection.objects.link(cam); sc.camera = cam
    cam.data.lens = 50; cam.data.clip_start = .1
    d = Vector((-.55, 1.0, .55)).normalized()   # front (-Y in Blender after glTF +Y-up -> front faces -Y?) 3/4 high
    cam.location = centre + d * size * 1.75
    cam.rotation_euler = (centre - cam.location).to_track_quat("-Z", "Y").to_euler()
    sc.render.filepath = str(OUT / f"{key}.png")
    bpy.ops.render.render(write_still=True)
    print("RENDERED", key, [round(v,2) for v in hi - lo])
