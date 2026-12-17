"""Bake the Faction 2 Rocket Artillery Walker firing VFX (efek-tembakan-artileri-roket-f2.blend) for CombatEffects.

    blender -b "D:/code/GAME DEV/blender-assets/efek/efek-tembakan/efek-tembakan-artileri-roket-f2.blend" --python Tools/bake_efek_artileri_roket_f2.py

Bakes Shot S01 (42-degree elevated tube launch + downward -42-degree backblast + ground fire splash + rolling dust)
from five azimuths around the launcher (+Y forward):
  0 (camera behind robot looking along firing axis), 45, 90 (camera on robot's right), 135, and 180 degrees.
Left-side azimuths (-180..0) are mirrored at runtime in CombatEffects.cs.
Camera: orthographic, 55 degrees down (matches default RTS pitch), centred on moncong (frame 1 rest elevation).

Two atlas sets per azimuth (straight RGBA, lossless .meta):
  artileri-f2-api-<az>.png   4 x 2 tiles (384 x 384 px/tile = 1536 x 768 px):
                             FX1_FwdIgn_S01 (42-deg front ignition), FX1_Backblast_S01 (-42-deg downward backblast),
                             FX1_GndSplash_S01 (ground-deflected fire splash), FX1_SparksFwd_S01, FX1_SparksRear_S01,
                             frames 10..14 (7 dense frames + 8th empty fade tile).
  artileri-f2-asap-<az>.png  4 x 4 tiles (320 x 320 px/tile = 1280 x 1280 px):
                             FX2_FwdSmoke_S01_*, FX2_RearSmoke_S01_*, FX2_GroundDust_S01_*
                             (airy pod smoke + ground-slam backblast smoke & rolling earthen dust),
                             frames 10..64 (15 frames + 16th empty fade tile).

The 3D F2 artillery barrage rockets, blazing tail flames, continuous smoke ribbons, 3D sparks, and ALL surface-illuminating
lights (pod roof flash, ground backblast bounce, and moving rocket-motor lights) are driven live in CombatEffects.cs.
Output: Assets/Resources/CombatFx/artileri-f2-{api,asap}-{0,45,90,135,180}.png + artileri-f2.json.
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
VIEW, RES = 15.5, 1024
AZIMUTHS = (0, 45, 90, 135, 180)
API_FRAMES = (10.0, 10.6, 11.2, 11.9, 12.6, 13.3, 14.0)  # 7 crisp frames + 8th empty
ASAP_START, ASAP_END = 10, 64  # 1.80 s airy smoke + rolling ground dust clearing cleanly

API_NAMES = {
    "FX1_FwdIgn_S01",
    "FX1_Backblast_S01",
    "FX1_GndSplash_S01",
    "FX1_SparksFwd_S01",
    "FX1_SparksRear_S01",
}
ASAP_NAMES = {
    "FX2_FwdSmoke_S01_0",
    "FX2_FwdSmoke_S01_1",
    "FX2_RearSmoke_S01_0",
    "FX2_RearSmoke_S01_1",
    "FX2_GroundDust_S01_0",
    "FX2_GroundDust_S01_1",
    "FX2_GroundDust_S01_2",
}
KEEP_LIGHTS = {"Sun_Battlefield", "Sun_SkyFill", "FX1_LightPod_S01", "FX1_LightGround_S01"}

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
    origin = moncong.matrix_world.translation.copy()
    print(f"Artileri F2 S01 muzzle origin (f=1) = {tuple(round(v, 3) for v in origin)}", flush=True)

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

    col_api = bpy.data.collections.new("Bake_ArtF2_Api")
    col_asap = bpy.data.collections.new("Bake_ArtF2_Asap")
    col_hidden = bpy.data.collections.new("Bake_ArtF2_Hidden")
    for c in (col_api, col_asap, col_hidden):
        scene.collection.children.link(c)

    for obj in list(scene.objects):
        if obj.name in KEEP_LIGHTS:
            move_only(obj, scene.collection)
        elif obj.name in API_NAMES:
            move_only(obj, col_api)
        elif obj.name in ASAP_NAMES:
            move_only(obj, col_asap)
        else:
            move_only(obj, col_hidden)

    find_layer(col_hidden).exclude = True

    # Lift in-memory smoke & dust density slightly so sunlit puffs & rolling dirt read clearly in Unity daylight
    for mat_name, old_val, new_val in (("Mat_ArtF2_Smoke", 2.2, 3.4), ("Mat_ArtF2_Dust", 2.5, 3.6)):
        mat = bpy.data.materials.get(mat_name)
        if mat and mat.node_tree:
            for nd in mat.node_tree.nodes:
                if nd.type == "MATH" and nd.operation == "MULTIPLY" and abs(nd.inputs[1].default_value - old_val) < 0.05:
                    nd.inputs[1].default_value = new_val
                    print(f"Boosted {mat.name}.{nd.name} density {old_val} -> {new_val}", flush=True)

    cam_data = bpy.data.cameras.new("Bake_ArtF2_Cam")
    cam = bpy.data.objects.new("Bake_ArtF2_Cam", cam_data)
    scene.collection.objects.link(cam)
    scene.camera = cam
    cam_data.type = "ORTHO"
    cam_data.ortho_scale = VIEW
    cam_data.clip_start, cam_data.clip_end = 1.0, 95.0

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
        cam.location = origin + toward * 26.0
        cam.rotation_euler = (-toward).to_track_quat("-Z", "Y").to_euler()

        with tempfile.TemporaryDirectory(prefix=f"rts-artf2-{az}-") as tmp:
            tmp_path = Path(tmp)

            # 1) API (42-deg front ignition + -42-deg downward backblast + ground fire splash + sparks)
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
            out_api = OUT / f"artileri-f2-api-{az}.png"
            subprocess.run(
                [python, "-c", PACK, str(adir), str(out_api), str(API_COLS), str(API_ROWS), str(API_TILE),
                 str(x0), str(y0), str(x1), str(y1), "0.60"],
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

            # 2) ASAP & DEBU (front pod smoke + rear backblast smoke + rolling ground dust behind feet)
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
            out_asap = OUT / f"artileri-f2-asap-{az}.png"
            subprocess.run(
                [python, "-c", PACK, str(sdir), str(out_asap), str(ASAP_COLS), str(ASAP_ROWS), str(ASAP_TILE),
                 str(x0), str(y0), str(x1), str(y1), "0.88"],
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
        "apiCols": API_COLS,
        "apiRows": API_ROWS,
        "apiLife": round(5.5 / scene.render.fps, 4),   # punchy ~0.183 s front + downward backblast + ground splash
        "asapCols": ASAP_COLS,
        "asapRows": ASAP_ROWS,
        "asapLife": round((ASAP_END - ASAP_START) / scene.render.fps, 4),  # 1.80 s airy smoke + rolling ground dust
        "api": api_az,
        "asap": asap_az,
    }
    (OUT / "artileri-f2.json").write_text(json.dumps(meta, separators=(",", ":")), encoding="utf-8")
    print("BAKE_ARTILERI_F2_SELESAI", flush=True)


if __name__ == "__main__":
    main()
