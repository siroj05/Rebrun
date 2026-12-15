"""Bake the Rocket Artillery T2 F1 launch effects (Gemini, blender-assets/efek/peluncuran-roket-t2) for CombatEffects.

    blender -b peluncuran-roket-t2.blend --python Tools/bake_peluncuran_roket_t2.py

The effects are EEVEE volumes, so they come into the game as camera-facing flipbooks, the same way as the baked
explosions (bake_paket5_ledakan.py). They are not symmetric (the backblast goes back, the flames come out of the
launcher), so each one is rendered from five azimuths around the tank: 0 (camera behind the tank, looking the same way
as it), 45, 90, 135 and 180 degrees. The game mirrors 225-315 from 135-45 (the launcher is symmetric left to right).
Camera: orthographic, 55 degrees down (the default game RTS pitch).
Two sets of atlases per azimuth:
  api   FX1 muzzle + FX2 backblast, frames 12-110 every 2 frames (12 fps), the fast flashes
  asap  FX3 dust + FX4 smoke cloud, frames 14-230 every 4 frames (6 fps; the shader blends neighbouring tiles)
FX5 trail stays out: the game draws a trail behind each real rocket (CombatEffects style "roket_t2").
The tank is a holdout, so smoke behind it is cut out where the tank hides it. The 15 flying rockets are hidden.
The two orange point lights (FX1_MuzzleLight, FX2_BackblastLight) are sampled every frame: position relative to the
tank origin (metres, tank space: +y forward) and energy, for the game's own lights.

Output: Assets/Resources/CombatFx/roket-t2-<set>-<azimuth>.png (8 x 6 tiles) and roket-t2.json (placement, light
curves). The tank origin is the model origin of artileri-roket-t2-f1.glb (centre of the hull on the ground).
"""
from pathlib import Path
import json
import math
import shutil
import subprocess
import tempfile

import bpy
from mathutils import Matrix, Vector

ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / "Assets/Resources/CombatFx"
PITCH = math.radians(55)
COLS, ROWS, TILE = 8, 6, 320
VIEW, RES = 46.0, 1152
AZIMUTHS = (0, 45, 90, 135, 180)
SETS = {"api": (("FX1 muzzle", "FX2 backblast"), 12, 110, 2),
        "asap": (("FX3 dust", "FX4 smoke cloud"), 14, 230, 4)}
FX = ("FX1 muzzle", "FX2 backblast", "FX3 dust", "FX4 smoke cloud", "FX5 trail")

PACK = """
from pathlib import Path
import sys
from PIL import Image
folder, output = map(Path, sys.argv[1:3])
cols, rows, tile = map(int, sys.argv[3:6])
box = tuple(map(int, sys.argv[6:10]))
paths = sorted(folder.glob('*.png'))
count = cols * rows
atlas = Image.new('RGBA', (cols * tile, rows * tile))
for i in range(count):
    k = round((len(paths) - 1) * i / (count - 1))
    with Image.open(paths[k]) as im:
        # Resize in premultiplied RGBa to prevent dark edge fringes, then unpremultiply back to straight RGBA
        # because CombatEffects.shader premultiplies (rgba.rgb * rgba.a) on sample (same as bake_paket5_ledakan.py).
        frame = im.convert('RGBa').crop(box).resize((tile, tile), Image.LANCZOS).convert('RGBA')
    if i == count - 1:
        frame = Image.new('RGBA', frame.size)   # the last tile is empty so the effect fades out
    atlas.paste(frame, ((i % cols) * tile, (i // cols) * tile))
atlas.save(output, optimize=True)
"""

BOX = """
from pathlib import Path
import sys
from PIL import Image
folders = [Path(p) for p in sys.argv[1:]]
w = h = None
# Use union alpha bounding box (alpha > 8) across all frames so brief bright muzzle flashes (FX1) are NEVER cropped!
x0_all, y0_all, x1_all, y1_all = 10**9, 10**9, 0, 0
for folder in folders:
    for p in sorted(folder.glob('*.png')):
        with Image.open(p) as im:
            w, h = im.size
            mask = im.getchannel('A').point(lambda a: 255 if a > 8 else 0)
            bb = mask.getbbox()
            if bb:
                x0_all = min(x0_all, bb[0])
                y0_all = min(y0_all, bb[1])
                x1_all = max(x1_all, bb[2])
                y1_all = max(y1_all, bb[3])
if x1_all <= x0_all or y1_all <= y0_all:
    x0_all, y0_all, x1_all, y1_all = 0, 0, w, h
cx, cy = (x0_all + x1_all) / 2, (y0_all + y1_all) / 2
side = max(x1_all - x0_all, y1_all - y0_all) * 1.12
print(round(cx - side / 2), round(cy - side / 2), round(cx + side / 2), round(cy + side / 2))
"""


def flat(info):
    """Unity JsonUtility reads only arrays and plain fields: azimuths in AZIMUTHS order, light samples as columns."""
    sets = [{"name": name, "start": data["start"], "life": data["life"],
             "azimuths": [data["azimuths"][str(az)] for az in AZIMUTHS]} for name, data in info["sets"].items()]
    lights = [{"name": name, "color": data["color"], "radius": data["radius"],
               "x": [s[0] for s in data["samples"]], "y": [s[1] for s in data["samples"]],
               "z": [s[2] for s in data["samples"]], "watt": [s[3] for s in data["samples"]]}
              for name, data in info["lights"].items()]
    return {"fps": info["fps"], "pitch": info["pitch"], "cols": info["cols"], "rows": info["rows"],
            "step": 45, "sets": sets, "lights": lights}


def main():
    python = shutil.which("python")
    scene = bpy.context.scene
    root = bpy.data.objects["F1 • Artileri roket T2"]
    scene.frame_set(1)
    origin = Vector((root.matrix_world.translation.x, root.matrix_world.translation.y, 0))
    fx_objects = {name: set(bpy.data.collections[name].all_objects) for name in FX}
    every_fx = set().union(*fx_objects.values())
    # Gemini keyframed hide_render on almost every effect object (each flash appears on its own frame), so objects
    # are hidden by excluding whole collections from the view layer, which no keyframe overrides.
    def layer(collection, lc=None):
        lc = lc or bpy.context.view_layer.layer_collection
        if lc.collection == collection:
            return lc
        for child in lc.children:
            found = layer(collection, child)
            if found:
                return found
    hidden = bpy.data.collections.new("Bake hidden")
    scene.collection.children.link(hidden)
    for obj in list(scene.objects):
        if obj in every_fx or obj.type in {"LIGHT", "CAMERA"}:
            continue
        if obj.name == "Medan_Tanah" or obj.name.startswith("Salvo "):
            for c in list(obj.users_collection):
                c.objects.unlink(obj)
            hidden.objects.link(obj)
        elif obj.type == "MESH":
            obj.is_holdout = True
    layer(hidden).exclude = True
    # The two orange lights also light the smoke, so they stay on in both sets (their collections get excluded).
    for name in ("FX1_MuzzleLight", "FX2_BackblastLight"):
        obj = bpy.data.objects[name]
        for c in list(obj.users_collection):
            c.objects.unlink(obj)
        scene.collection.objects.link(obj)
    layer(bpy.data.collections["FX5 trail"]).exclude = True

    # Lights: tank-space position and energy every frame (the tank does not turn or move in this file).
    lights = {}
    to_tank = Matrix.Translation(-origin)
    for name in ("FX1_MuzzleLight", "FX2_BackblastLight"):
        obj = bpy.data.objects[name]
        samples = []
        for f in range(scene.frame_start, scene.frame_end + 1):
            scene.frame_set(f)
            p = to_tank @ obj.matrix_world.translation
            samples.append([round(p.x, 3), round(p.y, 3), round(p.z, 3), round(obj.data.energy, 1)])
        lights[name] = {"color": [round(c, 3) for c in obj.data.color], "radius": round(obj.data.shadow_soft_size, 3),
                        "samples": samples}

    cam_data = bpy.data.cameras.new("Bake cam")
    cam = bpy.data.objects.new("Bake cam", cam_data)
    scene.collection.objects.link(cam)
    scene.camera = cam
    cam_data.type = "ORTHO"
    cam_data.ortho_scale = VIEW
    cam_data.clip_start, cam_data.clip_end = 10, 110
    scene.render.film_transparent = True
    scene.eevee.taa_render_samples = 24
    scene.eevee.volumetric_samples = 64
    scene.render.resolution_x = scene.render.resolution_y = RES
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.render.image_settings.color_mode = "RGBA"
    lift = 5.0      # image centre this far up the image plane from the origin

    info = {"fps": scene.render.fps, "pitch": 55, "cols": COLS, "rows": ROWS, "lights": lights, "sets": {}}
    for set_name, (collections, first, last, step) in SETS.items():
        info["sets"][set_name] = {"start": (first - 1) / scene.render.fps, "life": (last - first) / scene.render.fps,
                                  "azimuths": {}}
    metres = VIEW / RES
    for az in AZIMUTHS:
        turn = Matrix.Rotation(math.radians(az), 3, "Z")
        toward = turn @ Vector((0, -math.cos(PITCH), math.sin(PITCH)))    # from the effect to the camera
        up = turn @ Vector((0, math.sin(PITCH), math.cos(PITCH)))
        right = up.cross(toward)
        cam.location = origin + up * lift + toward * 60
        cam.rotation_euler = (-toward).to_track_quat("-Z", "Y").to_euler()
        with tempfile.TemporaryDirectory(prefix="rts-roket-t2-") as tmp:
            folders = {}
            for set_name, (collections, first, last, step) in SETS.items():
                for name in FX[:4]:
                    layer(bpy.data.collections[name]).exclude = name not in collections
                folder = Path(tmp) / set_name
                folder.mkdir()
                for f in range(first, last + 1, step):
                    scene.frame_set(f)
                    scene.render.filepath = str(folder / f"{f:04}.png")
                    bpy.ops.render.render(write_still=True)
                folders[set_name] = folder
            for set_name, folder in folders.items():
                box = subprocess.run([python, "-c", BOX, str(folder)], check=True, capture_output=True,
                                     text=True).stdout.split()
                x0, y0, x1, y1 = map(int, box)
                output = OUT / f"roket-t2-{set_name}-{az}.png"
                subprocess.run([python, "-c", PACK, str(folder), str(output), str(COLS), str(ROWS), str(TILE),
                                str(x0), str(y0), str(x1), str(y1)], check=True)
                cx, cy, side = (x0 + x1) / 2, (y0 + y1) / 2, x1 - x0
                # Quad centre = tank origin + camera right * right + camera up * up (image plane, metres).
                info["sets"][set_name]["azimuths"][str(az)] = {
                    "halfSize": round(side * metres / 2, 3),
                    "right": round((cx - RES / 2) * metres, 3),
                    "up": round(lift + (RES / 2 - cy) * metres, 3)}
                print("ATLAS", output.name, info["sets"][set_name]["azimuths"][str(az)], flush=True)
    (OUT / "roket-t2.json").write_text(json.dumps(flat(info), separators=(",", ":")), encoding="utf-8")
    print("BAKE_SELESAI", flush=True)


main()
