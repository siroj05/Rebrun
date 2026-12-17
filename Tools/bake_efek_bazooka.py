"""Bake the Bazooka firing VFX (blender-assets/efek/efek-tembakan/efek-tembakan-bazooka.blend) for CombatEffects.

    blender -b "D:/code/GAME DEV/blender-assets/efek/efek-tembakan/efek-tembakan-bazooka.blend" --python Tools/bake_efek_bazooka.py

Produces camera-facing directional flipbooks from five azimuths around the bazooka tube (+Y forward):
  0 (camera behind trooper looking along tube), 45, 90 (camera on trooper's right), 135, and 180 degrees.
Left-side azimuths (-180..0) are mirrored at runtime in CombatEffects.cs.
Camera: orthographic, 55 degrees down (matches default RTS pitch), centred on the front muzzle (moncong).

Two atlas sets per azimuth (straight RGBA, lossless .meta):
  bazooka-api-<az>.png   4 x 2 tiles (384 x 384 px/tile = 1536 x 768 px):
                         Bazooka_FX1_Moncong (front ignition jet + sparks) +
                         Bazooka_FX2_Backblast (violent rear V-cone flame + 26 backblast sparks),
                         frames 12..16.5 (7 dense frames + 8th empty fade tile).
  bazooka-asap-<az>.png  4 x 4 tiles (320 x 320 px/tile = 1280 x 1280 px):
                         Bazooka_FX3_Asap_Debu (light airy backblast smoke, front/rear tube wisps,
                         and subtle rear boot dust kick), frames 12..58 (15 frames + 16th empty fade tile).

The 3D flying bazooka rocket, tail exhaust, smoke trail, and ALL surface-illuminating ground/point lights
(backblast light, front muzzle light, and moving rocket-motor light) are driven live in CombatEffects.cs.
Output: Assets/Resources/CombatFx/bazooka-{api,asap}-{0,45,90,135,180}.png + bazooka.json.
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
PITCH = math.radians(55)
API_COLS, API_ROWS, API_TILE = 4, 2, 384
ASAP_COLS, ASAP_ROWS, ASAP_TILE = 4, 4, 320
VIEW, RES = 14.8, 1024
AZIMUTHS = (0, 45, 90, 135, 180)
API_FRAMES = (12.0, 12.6, 13.2, 13.9, 14.6, 15.4, 16.2)  # 7 crisp frames + 8th empty
ASAP_START, ASAP_END = 12, 58  # ~1.53 s airy smoke & dust clearing cleanly

BOX = """
from pathlib import Path
import sys
from PIL import Image
thresh = int(sys.argv[1])
folders = [Path(p) for p in sys.argv[2:]]
w = h = None
x0_all, y0_all, x1_all, y1_all = 10**9, 10**9, 0, 0
for folder in folders:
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
cx, cy = (x0_all + x1_all) / 2, (y0_all + y1_all) / 2
side = max(x1_all - x0_all, y1_all - y0_all) * 1.12
print(round(cx - side / 2), round(cy - side / 2), round(cx + side / 2), round(cy + side / 2))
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
        k = round((len(paths) - 1) * i / (count - 2))
        with Image.open(paths[k]) as im:
            # Premultiplied resize -> straight RGBA (CombatEffects.shader premultiplies on sample)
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


def main():
    python = shutil.which("python")
    scene = bpy.context.scene
    scene.frame_set(1)
    bpy.context.view_layer.update()

    moncong = bpy.data.objects["moncong"]
    moncong_belakang = bpy.data.objects["moncong_belakang"]
    origin = moncong.matrix_world.translation.copy()
    back_offset = moncong_belakang.matrix_world.translation - origin
    tube_len = back_offset.length
    print(f"Bazooka muzzle origin = {tuple(round(v, 3) for v in origin)}, tube_len = {tube_len:.3f} m", flush=True)

    def move_only(obj, target_col):
        for c in list(obj.users_collection):
            c.objects.unlink(obj)
        target_col.objects.link(obj)

    def find_layer(col, lc=None):
        lc = lc or bpy.context.view_layer.layer_collection
        if lc.collection == col:
            return lc
        for ch in lc.children:
            hit = find_layer(col, ch)
            if hit:
                return hit
        return None

    col_api = bpy.data.collections.new("Bake_Bazooka_Api")
    col_asap = bpy.data.collections.new("Bake_Bazooka_Asap")
    col_hidden = bpy.data.collections.new("Bake_Bazooka_Hidden")
    for c in (col_api, col_asap, col_hidden):
        scene.collection.children.link(c)

    fx1_objs = set(bpy.data.collections["Bazooka_FX1_Moncong"].all_objects)
    fx2_objs = set(bpy.data.collections["Bazooka_FX2_Backblast"].all_objects)
    fx3_objs = set(bpy.data.collections["Bazooka_FX3_Asap_Debu"].all_objects)

    for obj in list(scene.objects):
        if obj.type == "LIGHT":
            if obj.name == "FX4_RocketMotorLight":
                move_only(obj, col_hidden)
            else:
                move_only(obj, scene.collection)
        elif obj in fx1_objs or obj in fx2_objs:
            move_only(obj, col_api)
        elif obj in fx3_objs:
            move_only(obj, col_asap)
        else:
            move_only(obj, col_hidden)

    find_layer(col_hidden).exclude = True

    # Lift in-memory smoke density slightly (2.2 -> 3.6) so delicate sunlit puffs read clearly in Unity daylight
    for mat_name in ("Mat_Bazooka_BackSmoke", "Mat_Bazooka_Dust"):
        mat = bpy.data.materials.get(mat_name)
        if mat and mat.node_tree:
            for nd in mat.node_tree.nodes:
                if nd.type == "MATH" and nd.operation == "MULTIPLY" and abs(nd.inputs[1].default_value - 2.2) < 0.05:
                    nd.inputs[1].default_value = 3.6

    cam_data = bpy.data.cameras.new("Bake_Bazooka_Cam")
    cam = bpy.data.objects.new("Bake_Bazooka_Cam", cam_data)
    scene.collection.objects.link(cam)
    scene.camera = cam
    cam_data.type = "ORTHO"
    cam_data.ortho_scale = VIEW
    cam_data.clip_start, cam_data.clip_end = 1.0, 90.0

    scene.render.film_transparent = True
    scene.eevee.taa_render_samples = 32
    scene.eevee.volumetric_samples = 80
    scene.eevee.volumetric_start = 1.0
    scene.eevee.volumetric_end = 55.0
    scene.render.resolution_x = scene.render.resolution_y = RES
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.render.image_settings.color_mode = "RGBA"

    metres = VIEW / RES
    OUT.mkdir(parents=True, exist_ok=True)
    api_az, asap_az = [], []

    for az in AZIMUTHS:
        turn = Matrix.Rotation(math.radians(az), 3, "Z")
        toward = turn @ Vector((0, -math.cos(PITCH), math.sin(PITCH)))
        cam.location = origin + toward * 24.0
        cam.rotation_euler = (-toward).to_track_quat("-Z", "Y").to_euler()

        with tempfile.TemporaryDirectory(prefix=f"rts-bazooka-{az}-") as tmp:
            tmp_path = Path(tmp)

            # 1) API (front ignition jet + violent fiery backblast cone + sparks)
            find_layer(col_api).exclude = False
            find_layer(col_asap).exclude = True
            adir = tmp_path / "api"
            adir.mkdir()
            for idx, f_sub in enumerate(API_FRAMES):
                scene.frame_set(int(f_sub), subframe=f_sub - int(f_sub))
                scene.render.filepath = str(adir / f"f_{idx:02d}.png")
                bpy.ops.render.render(write_still=True)

            box_api = subprocess.run(
                [python, "-c", BOX, "6", str(adir)], check=True, capture_output=True, text=True
            ).stdout.split()
            x0, y0, x1, y1 = map(int, box_api)
            out_api = OUT / f"bazooka-api-{az}.png"
            subprocess.run(
                [python, "-c", PACK, str(adir), str(out_api), str(API_COLS), str(API_ROWS), str(API_TILE),
                 str(x0), str(y0), str(x1), str(y1), "0.58"],
                check=True,
            )
            ensure_tex_meta(out_api)
            cx, cy, side = (x0 + x1) / 2, (y0 + y1) / 2, x1 - x0
            place_api = {
                "halfSize": round(side * metres / 2, 4),
                "right": round((cx - RES / 2) * metres, 4),
                "up": round((RES / 2 - cy) * metres, 4),
            }
            api_az.append(place_api)
            print("ATLAS", out_api.name, place_api, flush=True)

            # 2) ASAP (light airy backblast smoke, tube wisps, rear boot dust)
            find_layer(col_api).exclude = True
            find_layer(col_asap).exclude = False
            sdir = tmp_path / "asap"
            sdir.mkdir()
            smoke_frames = [round(ASAP_START + (ASAP_END - ASAP_START) * k / 14) for k in range(15)]
            for idx, f in enumerate(smoke_frames):
                scene.frame_set(f)
                scene.render.filepath = str(sdir / f"f_{idx:02d}.png")
                bpy.ops.render.render(write_still=True)

            box_asap = subprocess.run(
                [python, "-c", BOX, "4", str(sdir)], check=True, capture_output=True, text=True
            ).stdout.split()
            x0, y0, x1, y1 = map(int, box_asap)
            out_asap = OUT / f"bazooka-asap-{az}.png"
            subprocess.run(
                [python, "-c", PACK, str(sdir), str(out_asap), str(ASAP_COLS), str(ASAP_ROWS), str(ASAP_TILE),
                 str(x0), str(y0), str(x1), str(y1), "0.90"],
                check=True,
            )
            ensure_tex_meta(out_asap)
            cx, cy, side = (x0 + x1) / 2, (y0 + y1) / 2, x1 - x0
            place_asap = {
                "halfSize": round(side * metres / 2, 4),
                "right": round((cx - RES / 2) * metres, 4),
                "up": round((RES / 2 - cy) * metres, 4),
            }
            asap_az.append(place_asap)
            print("ATLAS", out_asap.name, place_asap, flush=True)

    meta = {
        "fps": scene.render.fps,
        "pitch": 55,
        "step": 45,
        "tubeLength": round(tube_len, 3),
        "apiCols": API_COLS,
        "apiRows": API_ROWS,
        "apiLife": round(6.5 / scene.render.fps, 4),   # punchy ~0.217 s fiery ignition + backblast
        "asapCols": ASAP_COLS,
        "asapRows": ASAP_ROWS,
        "asapLife": round((ASAP_END - ASAP_START) / scene.render.fps, 4),  # ~1.53 s airy smoke clearing
        "api": api_az,
        "asap": asap_az,
    }
    (OUT / "bazooka.json").write_text(json.dumps(meta, separators=(",", ":")), encoding="utf-8")
    print("BAKE_BAZOOKA_SELESAI", flush=True)


if __name__ == "__main__":
    main()
