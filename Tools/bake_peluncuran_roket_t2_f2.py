"""Bake the Rocket Artillery T2 F2 launch effects (peluncuran-roket-t2-f2.blend) for CombatEffects.

    blender -b "D:/code/GAME DEV/blender-assets/efek/peluncuran-roket-t2-f2/peluncuran-roket-t2-f2.blend" --python Tools/bake_peluncuran_roket_t2_f2.py

Bakes the dedicated 10-rocket F2 T2 MLRS salvo (30 fps, 0.20 s apart = 2.0 s salvo, exact sequential tubes 1..10)
from five azimuths around the vehicle (+Y forward): 0 (behind), 45, 90 (right), 135, 180 (front).
Left-side azimuths (-180..0) are mirrored at runtime in CombatEffects.cs.
Camera: orthographic, 55 degrees down (default RTS pitch), with the F2 T2 vehicle meshes as exact holdout.

Two lossless straight-RGBA atlas sets per azimuth (8 x 6 tiles @ 256 x 256 = 2048 x 1536 px, 1:1 native maxTextureSize):
  roket-t2-f2-api-<az>.png   FX1 muzzle + FX2 backblast (frames 12..74, 47 frames + 1 empty fade tile)
  roket-t2-f2-asap-<az>.png  FX3 dust + FX4 smoke cloud (frames 13..205, 47 frames + 1 empty fade tile)
  roket-t2-f2.json           Exact timing, placement, and tank-space FX1_MuzzleLight & FX2_BackblastLight curves.

FX5 trail and the 10 physical 3D rockets are excluded from the bake: Unity renders live 3D F2 MLRS rockets
(Style 9 "roket_t2_f2"), continuous smoke ribbons, and moving flight lights along Recoil's ballistic trajectories.
"""
from pathlib import Path
import json
import math
import shutil
import subprocess
import tempfile
import uuid

import bpy
from mathutils import Matrix, Vector

ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / "Assets/Resources/CombatFx"
PITCH = math.radians(55.0)
COLS, ROWS, TILE = 8, 6, 256  # 2048 x 1536 native lossless!
VIEW, RES = 34.0, 1024
AZIMUTHS = (0, 45, 90, 135, 180)
SETS = {
    "api": (("FX1 muzzle", "FX2 backblast"), 12.0, 74.0, 0.72),
    "asap": (("FX3 dust", "FX4 smoke cloud"), 13.0, 205.0, 0.88),
}
FX = ("FX1 muzzle", "FX2 backblast", "FX3 dust", "FX4 smoke cloud", "FX5 trail")

BOX = """
from pathlib import Path
import sys
from PIL import Image
thresh = int(sys.argv[1])
folder = Path(sys.argv[2])
w = h = None
x0_all, y0_all, x1_all, y1_all = 10**9, 10**9, 0, 0
for p in sorted(folder.glob('*.png')):
    with Image.open(p) as im:
        w, h = im.size
        mask = im.getchannel('A').point(lambda a: 255 if a > thresh else 0)
        bb = mask.getbbox()
        if bb:
            x0_all = min(x0_all, bb[0])
            y0_all = min(y0_all, bb[1])
            x1_all = max(x1_all, bb[2])
            y1_all = max(y1_all, bb[3])
if x1_all <= x0_all or y1_all <= y0_all:
    x0_all, y0_all, x1_all, y1_all = 0, 0, w, h
cx, cy = (x0_all + x1_all) / 2.0, (y0_all + y1_all) / 2.0
side = max(x1_all - x0_all, y1_all - y0_all) * 1.10
print(round(cx - side / 2), round(cy - side / 2), round(cx + side / 2), round(cy + side / 2), x0_all, y0_all, x1_all, y1_all)
"""

PACK = """
from pathlib import Path
import sys
from PIL import Image
folder, output = map(Path, sys.argv[1:3])
cols, rows, tile = map(int, sys.argv[3:6])
box = tuple(map(int, sys.argv[6:10]))
gamma = float(sys.argv[10])
paths = sorted(folder.glob('*.png'))
count = cols * rows
alut = [min(255, round(255 * ((v / 255.0) ** gamma))) for v in range(256)]
atlas = Image.new('RGBA', (cols * tile, rows * tile))
for i in range(count):
    if i == count - 1:
        frame = Image.new('RGBA', (tile, tile))
    else:
        k = min(len(paths) - 1, round((len(paths) - 1) * i / max(1, count - 2)))
        with Image.open(paths[k]) as im:
            frame = im.convert('RGBa').crop(box).resize((tile, tile), Image.LANCZOS).convert('RGBA')
            if abs(gamma - 1.0) > 1e-3:
                r_ch, g_ch, b_ch, a_ch = frame.split()
                frame = Image.merge('RGBA', (r_ch, g_ch, b_ch, a_ch.point(alut)))
    atlas.paste(frame, ((i % cols) * tile, (i // cols) * tile))
atlas.save(output, optimize=True)
"""

TEX_META = """fileFormatVersion: 2
guid: {guid}
TextureImporter:
  internalIDToNameTable: []
  externalObjects: {{}}
  serializedVersion: 13
  mipmaps:
    mipMapMode: 0
    enableMipMap: 0
    sRGBTexture: 1
    linearTexture: 0
    fadeOut: 0
    borderMipMap: 0
    mipMapsPreserveCoverage: 0
    alphaTestReferenceValue: 0.5
    mipMapFadeDistanceStart: 1
    mipMapFadeDistanceEnd: 3
  bumpmap:
    convertToNormalMap: 0
    externalNormalMap: 0
    heightScale: 0.25
    normalMapFilter: 0
    flipGreenChannel: 0
  isReadable: 0
  streamingMipmaps: 0
  streamingMipmapsPriority: 0
  vTOnly: 0
  ignoreMipmapLimit: 0
  grayScaleToAlpha: 0
  generateCubemap: 6
  cubemapConvolution: 0
  seamlessCubemap: 0
  textureFormat: 1
  maxTextureSize: 2048
  textureSettings:
    serializedVersion: 2
    filterMode: 1
    aniso: 1
    mipBias: 0
    wrapU: 1
    wrapV: 1
    wrapW: 1
  nPOTScale: 1
  lightmap: 0
  compressionQuality: 50
  spriteMode: 0
  spriteExtrude: 1
  spriteMeshType: 1
  alignment: 0
  spritePivot: {{x: 0.5, y: 0.5}}
  spritePixelsToUnits: 100
  spriteBorder: {{x: 0, y: 0, z: 0, w: 0}}
  spriteGenerateFallbackPhysicsShape: 1
  alphaUsage: 1
  alphaIsTransparency: 0
  spriteTessellationMethod: 0
  spriteTessellationDetail: -1
  spriteGeometrySubdivision: -1
  textureType: 0
  textureShape: 1
  singleChannelComponent: 0
  flipbookRows: 1
  flipbookColumns: 1
  maxTextureSizeSet: 0
  compressionQualitySet: 0
  textureFormatSet: 0
  ignorePngGamma: 0
  applyGammaDecoding: 0
  swizzle: 50462976
  cookieLightType: 0
  platformSettings:
  - serializedVersion: 4
    buildTarget: DefaultTexturePlatform
    maxTextureSize: 2048
    resizeAlgorithm: 0
    textureFormat: -1
    textureCompression: 0
    compressionQuality: 50
    crunchedCompression: 0
    allowsAlphaSplitting: 0
    overridden: 0
    ignorePlatformSupport: 0
    androidETC2FallbackOverride: 0
    forceMaximumCompressionQuality_BC6H_BC7: 0
  - serializedVersion: 4
    buildTarget: Standalone
    maxTextureSize: 2048
    resizeAlgorithm: 0
    textureFormat: -1
    textureCompression: 0
    compressionQuality: 50
    crunchedCompression: 0
    allowsAlphaSplitting: 0
    overridden: 0
    ignorePlatformSupport: 0
    androidETC2FallbackOverride: 0
    forceMaximumCompressionQuality_BC6H_BC7: 0
  - serializedVersion: 4
    buildTarget: WebGL
    maxTextureSize: 2048
    resizeAlgorithm: 0
    textureFormat: -1
    textureCompression: 0
    compressionQuality: 50
    crunchedCompression: 0
    allowsAlphaSplitting: 0
    overridden: 0
    ignorePlatformSupport: 0
    androidETC2FallbackOverride: 0
    forceMaximumCompressionQuality_BC6H_BC7: 0
  spriteSheet:
    serializedVersion: 2
    sprites: []
    outline: []
    customData: 
    physicsShape: []
    bones: []
    spriteID: 
    internalID: 0
    vertices: []
    indices: 
    edges: []
    weights: []
    secondaryTextures: []
    spriteCustomMetadata:
      entries: []
    nameFileIdTable: {{}}
  pSDRemoveMatte: 0
  userData: 
  assetBundleName: 
  assetBundleVariant: 
"""


def ensure_tex_meta(png_path: Path):
    meta_path = Path(str(png_path) + ".meta")
    guid = uuid.uuid4().hex
    if meta_path.exists():
        for line in meta_path.read_text(encoding="utf-8").splitlines():
            if line.startswith("guid:"):
                guid = line.split(":", 1)[1].strip()
                break
    meta_path.write_text(TEX_META.format(guid=guid), encoding="utf-8")


def flat(info):
    sets = [
        {"name": name, "start": data["start"], "life": data["life"],
         "azimuths": [data["azimuths"][str(az)] for az in AZIMUTHS]}
        for name, data in info["sets"].items()
    ]
    lights = [
        {"name": name, "color": data["color"], "radius": data["radius"],
         "x": [s[0] for s in data["samples"]], "y": [s[1] for s in data["samples"]],
         "z": [s[2] for s in data["samples"]], "watt": [s[3] for s in data["samples"]]}
        for name, data in info["lights"].items()
    ]
    return {
        "fps": info["fps"], "pitch": info["pitch"], "cols": info["cols"], "rows": info["rows"],
        "step": 45, "sets": sets, "lights": lights,
    }


def main():
    python = shutil.which("python")
    scene = bpy.context.scene
    scene.frame_set(1)
    bpy.context.view_layer.update()

    # Vehicle origin on ground (matches artileri-roket-t2-f2.glb badan=[0,0,0])
    origin = Vector((0.0, 0.0, 0.0))

    fx_objects = {name: set(bpy.data.collections[name].all_objects) for name in FX}
    every_fx = set().union(*fx_objects.values())

    def layer(collection, lc=None):
        lc = lc or bpy.context.view_layer.layer_collection
        if lc.collection == collection:
            return lc
        for child in lc.children:
            found = layer(collection, child)
            if found:
                return found
        return None

    hidden = bpy.data.collections.new("Bake_Hidden")
    scene.collection.children.link(hidden)

    for obj in list(scene.objects):
        if obj in every_fx or obj.type in {"LIGHT", "CAMERA"}:
            continue
        if obj.name == "Medan_Tanah" or obj.name.startswith("Salvo_F2_"):
            for c in list(obj.users_collection):
                c.objects.unlink(obj)
            hidden.objects.link(obj)
        elif obj.type == "MESH":
            obj.is_holdout = True

    layer(hidden).exclude = True
    layer(bpy.data.collections["Salvo | 10 Roket F2"]).exclude = True
    layer(bpy.data.collections["FX5 trail"]).exclude = True

    # Keep both dynamic launch point lights ON in both passes (they illuminate FX3 dust & FX4 smoke!)
    for name in ("FX1_MuzzleLight", "FX2_BackblastLight"):
        obj = bpy.data.objects[name]
        for c in list(obj.users_collection):
            c.objects.unlink(obj)
        scene.collection.objects.link(obj)

    # Sample per-frame tank-space dynamic light curves for Unity (drives PointLights + GroundFlash.hlsl!)
    lights = {}
    to_tank = Matrix.Translation(-origin)
    for name in ("FX1_MuzzleLight", "FX2_BackblastLight"):
        obj = bpy.data.objects[name]
        samples = []
        for f in range(scene.frame_start, scene.frame_end + 1):
            scene.frame_set(f)
            p = to_tank @ obj.matrix_world.translation
            samples.append([round(p.x, 3), round(p.y, 3), round(p.z, 3), round(obj.data.energy, 1)])
        lights[name] = {
            "color": [round(c, 3) for c in obj.data.color],
            "radius": round(obj.data.shadow_soft_size, 3),
            "samples": samples,
        }

    cam_data = bpy.data.cameras.new("Bake_F2T2_Cam")
    cam = bpy.data.objects.new("Bake_F2T2_Cam", cam_data)
    scene.collection.objects.link(cam)
    scene.camera = cam
    cam_data.type = "ORTHO"
    cam_data.ortho_scale = VIEW
    cam_data.clip_start, cam_data.clip_end = 5.0, 120.0

    scene.render.film_transparent = True
    scene.eevee.taa_render_samples = 24
    scene.eevee.volumetric_samples = 72
    scene.eevee.volumetric_start = 1.0
    scene.eevee.volumetric_end = 90.0
    scene.render.resolution_x = scene.render.resolution_y = RES
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.render.image_settings.color_mode = "RGBA"

    # Center camera slightly back along -Y so rear backblast + ground dust + front muzzles stay centered!
    focus_offset = Vector((0.0, -3.5, 1.5))
    metres = VIEW / RES
    OUT.mkdir(parents=True, exist_ok=True)

    info = {"fps": scene.render.fps, "pitch": 55, "cols": COLS, "rows": ROWS, "lights": lights, "sets": {}}
    for set_name, (_, first, last, _) in SETS.items():
        info["sets"][set_name] = {
            "start": round((first - 1.0) / scene.render.fps, 4),
            "life": round((last - first) / scene.render.fps, 4),
            "azimuths": {},
        }

    n_samples = COLS * ROWS - 1  # 47 dense frames + 1 empty fade tile
    for az in AZIMUTHS:
        turn = Matrix.Rotation(math.radians(az), 3, "Z")
        toward = turn @ Vector((0.0, -math.cos(PITCH), math.sin(PITCH)))
        up = turn @ Vector((0.0, math.sin(PITCH), math.cos(PITCH)))
        right = up.cross(toward)

        cam_center = origin + focus_offset
        cam.location = cam_center + toward * 56.0
        cam.rotation_euler = (-toward).to_track_quat("-Z", "Y").to_euler()
        # Offset of cam_center relative to vehicle origin in camera (right, up) plane
        delta_origin = cam_center - origin
        base_right = delta_origin.dot(right)
        base_up = delta_origin.dot(up)

        with tempfile.TemporaryDirectory(prefix=f"rts-roket-t2-f2-{az}-") as tmp:
            for set_name, (collections, first, last, gamma) in SETS.items():
                for name in FX[:4]:
                    layer(bpy.data.collections[name]).exclude = name not in collections
                folder = Path(tmp) / set_name
                folder.mkdir()
                for idx in range(n_samples):
                    f_sub = first + (last - first) * idx / max(1, n_samples - 1)
                    fi = int(f_sub)
                    scene.frame_set(fi, subframe=f_sub - fi)
                    scene.render.filepath = str(folder / f"f_{idx:03d}.png")
                    bpy.ops.render.render(write_still=True)

                thresh = 6 if set_name == "api" else 4
                vals = subprocess.run(
                    [python, "-c", BOX, str(thresh), str(folder)], check=True, capture_output=True, text=True
                ).stdout.split()
                x0, y0, x1, y1, rx0, ry0, rx1, ry1 = map(int, vals)
                if rx0 <= 2 or ry0 <= 2 or rx1 >= RES - 2 or ry1 >= RES - 2:
                    print(f"  WARN roket-t2-f2-{set_name}-{az} raw bbox near edge: ({rx0},{ry0})..({rx1},{ry1})", flush=True)
                out_png = OUT / f"roket-t2-f2-{set_name}-{az}.png"
                subprocess.run(
                    [python, "-c", PACK, str(folder), str(out_png), str(COLS), str(ROWS), str(TILE),
                     str(x0), str(y0), str(x1), str(y1), str(gamma)],
                    check=True,
                )
                ensure_tex_meta(out_png)
                cx, cy, side = (x0 + x1) / 2.0, (y0 + y1) / 2.0, float(x1 - x0)
                place = {
                    "halfSize": round(side * metres / 2.0, 4),
                    "right": round(base_right + (cx - RES / 2.0) * metres, 4),
                    "up": round(base_up + (RES / 2.0 - cy) * metres, 4),
                }
                info["sets"][set_name]["azimuths"][str(az)] = place
                print(f"  ATLAS {out_png.name} raw=({rx0},{ry0})..({rx1},{ry1}) place={place}", flush=True)

    (OUT / "roket-t2-f2.json").write_text(json.dumps(flat(info), separators=(",", ":")), encoding="utf-8")
    print("BAKE_ROKET_T2_F2_SELESAI", flush=True)


if __name__ == "__main__":
    main()
