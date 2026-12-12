"""Bake paket-5-ledakan (Blender, mesh + keyframe) into flipbook atlases for CombatEffects.

Run per effect, Blender in background:
  blender -b <blend> --python Tools/bake_paket5_ledakan.py -- <name> <tile> [shock]
Renders 32 frames from an orthographic camera 55 degrees down (the default game RTS pitch) with a
transparent background, packs them 8x4 with Pillow (system python), and writes the placement numbers the
game needs (printed on the BAKE_SELESAI line; copy them into CombatEffects.cs).
"""
from pathlib import Path
import json
import math
import shutil
import subprocess
import sys
import tempfile

import bpy
from mathutils import Vector

ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / "Assets/Resources/CombatFx"
PITCH = math.radians(55)
COLS, ROWS = 8, 4
VIEW, LIFT, RES = 44.0, 6.0, 1536


def main():
    args = sys.argv[sys.argv.index("--") + 1:]
    name, tile = args[0], int(args[1])
    keep_shock = "shock" in args[2:]   # flat shockwave rings widen the crop; keep them only where they matter
    python = shutil.which("python")
    scene = bpy.context.scene
    # Studio floor and the scorch decal stay out: the game terrain and ScarMap draw those.
    for obj in scene.objects:
        if obj.type == "MESH" and (obj.name.startswith("STUDIO_") or "Scorch" in obj.name
                                  or ("Shock" in obj.name and not keep_shock)):
            obj.hide_render = True

    # Generous fixed view first (VIEW m wide, centred LIFT m up the image plane); Pillow crops it afterwards
    # to the union of the visible smoke and fire, ignoring thin sparks.
    toward = Vector((0, -math.cos(PITCH), math.sin(PITCH)))   # from the effect to the camera
    up = Vector((0, math.sin(PITCH), math.cos(PITCH)))
    cam_data = bpy.data.cameras.new("Bake cam")
    cam = bpy.data.objects.new("Bake cam", cam_data)
    scene.collection.objects.link(cam)
    scene.camera = cam
    cam.location = up * LIFT + toward * 40
    cam.rotation_euler = (-toward).to_track_quat("-Z", "Y").to_euler()
    cam_data.type = "ORTHO"
    cam_data.ortho_scale = VIEW
    cam_data.clip_start, cam_data.clip_end = 18, 62   # EEVEE spreads volume samples over this range
    scene.timeline_markers.clear()
    scene.render.film_transparent = True
    scene.render.resolution_x = scene.render.resolution_y = RES
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.render.image_settings.color_mode = "RGBA"

    first, last = scene.frame_start, scene.frame_end
    frames = list(range(first, last + 1, 2))
    output = OUT / f"{name}.png"
    with tempfile.TemporaryDirectory(prefix="rts-bake-paket5-") as folder:
        for f in frames:
            scene.frame_set(f)
            scene.render.filepath = str(Path(folder) / f"{f:04}.png")
            bpy.ops.render.render(write_still=True)
        result = subprocess.run([python, "-c", PACK, folder, str(output), str(COLS), str(ROWS), str(tile)],
                                check=True, capture_output=True, text=True).stdout.strip().split()
    f0, f1, cx, cy, side = map(float, result[-5:])
    metres = VIEW / RES
    image_up = LIFT + (RES / 2 - cy) * metres   # crop centre along the image up axis (m)
    info = {
        "life": (f1 - f0) / scene.render.fps,
        "halfSize": side * metres / 2,
        # Quad centre in the game = origin + world up * height + camera right * right. World up projects onto
        # the image plane by cos(pitch), so the image-plane offset is divided by it.
        "height": image_up / math.cos(PITCH),
        "right": (cx - RES / 2) * metres,
        "frames": COLS * ROWS,
    }
    print("BAKE_SELESAI", output, json.dumps(info), flush=True)


PACK = """
from pathlib import Path
import sys
from PIL import Image, ImageFilter
folder, output = map(Path, sys.argv[1:3])
cols, rows, tile = map(int, sys.argv[3:])
paths = sorted(folder.glob('*.png'))
energy, smalls = [], []
for p in paths:
    with Image.open(p) as im:
        a = im.getchannel('A')
        small = a.resize((a.width // 8, a.height // 8), Image.BOX)   # thin sparks average away
        energy.append(sum(small.getdata()))
        smalls.append(small)
peak = max(energy)
live = [i for i, e in enumerate(energy) if e > .01 * peak]
s, e = live[0], live[-1]
# Crop to the box holding ~99% of the alpha mass of all live frames (flung debris may leave the frame).
w, h = smalls[0].size
cols_sum, rows_sum = [0] * w, [0] * h
for small in smalls[s:e + 1]:
    data = list(small.getdata())
    for y in range(h):
        row = data[y * w:(y + 1) * w]
        rows_sum[y] += sum(row)
        for x, v in enumerate(row):
            cols_sum[x] += v
def span(sums, cut=.005):
    total, acc, lo = sum(sums), 0, 0
    for i, v in enumerate(sums):
        acc += v
        if acc > cut * total: lo = i; break
    acc = 0
    for i in range(len(sums) - 1, -1, -1):
        acc += sums[i]
        if acc > cut * total: return lo, i + 1
x0, x1 = [v * 8 for v in span(cols_sum)]
y0, y1 = [v * 8 for v in span(rows_sum)]
cx, cy = (x0 + x1) / 2, (y0 + y1) / 2
side = max(x1 - x0, y1 - y0) * 1.25
box = (round(cx - side / 2), round(cy - side / 2), round(cx + side / 2), round(cy + side / 2))
count = cols * rows
atlas = Image.new('RGBA', (cols * tile, rows * tile))
for i in range(count):
    k = s + round((e - s) * i / (count - 1))
    with Image.open(paths[k]) as im:
        frame = im.crop(box).resize((tile, tile), Image.LANCZOS)
    remaining = min(1, (count - 1 - i) / 6)
    fade = remaining * remaining * (3 - 2 * remaining)
    frame.putalpha(frame.getchannel('A').point(lambda a: round(a * fade)))
    atlas.paste(frame, ((i % cols) * tile, (i // cols) * tile))
atlas.save(output, optimize=True)
frame_of = lambda i: int(paths[i].stem)
print(frame_of(s), frame_of(e), cx, cy, side)
"""


if __name__ == "__main__":
    main()
