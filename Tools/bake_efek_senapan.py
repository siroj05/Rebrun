"""Bake the Faction 1 Rifle firing VFX (blender-assets/efek/efek-tembakan/efek-tembakan-senapan.blend) for CombatEffects.

    blender -b "D:/code/GAME DEV/blender-assets/efek/efek-tembakan/efek-tembakan-senapan.blend" --python Tools/bake_efek_senapan.py

Produces camera-facing directional flipbooks from five azimuths around the rifle barrel (+Y forward):
  0 (camera behind shooter, looking along the barrel), 45, 90 (camera on shooter's right), 135, and 180 degrees.
Left-side azimuths (-180..0) are mirrored at runtime in CombatEffects.cs.
Camera: orthographic, 55 degrees down (matches default RTS camera pitch), centred on the rifle muzzle (moncong).

Two atlas sets per azimuth (4 x 4 tiles, 256 x 256 px/tile = 1024 x 1024 px, straight RGBA):
  senapan-api-<az>.png   4 randomized sculpted star-prong muzzle flash + spark variations (1 row per variation:
                         col 0 = peak star flash, col 1 = snapping ember + sparks, col 2 = flying sparks, col 3 = empty)
  senapan-asap-<az>.png  1 clean single-shot volumetric gunsmoke puff drifting from the muzzle (15 frames + 16th empty)

3D metallic brass shell casings and bullet tracers are rendered live in 3D inside CombatEffects.cs.
Output: Assets/Resources/CombatFx/senapan-{api,asap}-{0,45,90,135,180}.png + senapan.json (and lossless .meta files).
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
COLS, ROWS, TILE = 4, 4, 256
VIEW, RES = 4.8, 768
AZIMUTHS = (0, 45, 90, 135, 180)
# 4 distinct star-flash variations (rows 0..3) corresponding to shots 1, 2, 3, 4 (all 4 MESH_STARS meshes).
# Baked WITHOUT FX1_RifleSparks (Unity renders real 3D sparks via ParticleSystem) so the bounding box wraps tightly
# around the sculpted star flash at 3x higher texel density!
API_VARS = (
    (1, 12),
    (2, 16),
    (3, 20),
    (4, 55),
)
SMOKE_START, SMOKE_END = 12, 42  # 1.0 s crisp sunlit puff from FX2_ShotSmoke_01 + FX2_ShotSmoke_02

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
side = max(x1_all - x0_all, y1_all - y0_all) * 1.14
print(round(cx - side / 2), round(cy - side / 2), round(cx + side / 2), round(cy + side / 2))
"""

PACK_API = """
from pathlib import Path
import sys
from PIL import Image
output = Path(sys.argv[1])
cols, rows, tile = map(int, sys.argv[2:5])
box = tuple(map(int, sys.argv[5:9]))
var_folders = [Path(p) for p in sys.argv[9:]]
atlas = Image.new('RGBA', (cols * tile, rows * tile))
# Gentle alpha lift (gamma 0.68) so translucent fiery prong tips stay vivid against bright daylight terrain!
alut = [min(255, round(255 * ((v / 255.0) ** 0.68))) for v in range(256)]
for r, folder in enumerate(var_folders):
    paths = sorted(folder.glob('*.png'))
    # Col 0: full blazing star peak (f+0), Col 1: hot pulsing mid-flash (f+0 slightly tighter or f+1 boosted),
    # Col 2: fiery shrinking ember (f+1), Col 3: empty transparent tile for clean fade-out
    for c in range(cols - 1):
        k = min(c, len(paths) - 1)
        with Image.open(paths[k]) as im:
            frame = im.convert('RGBa').crop(box).resize((tile, tile), Image.LANCZOS).convert('RGBA')
            r_ch, g_ch, b_ch, a_ch = frame.split()
            frame = Image.merge('RGBA', (r_ch, g_ch, b_ch, a_ch.point(alut)))
        atlas.paste(frame, (c * tile, r * tile))
atlas.save(output, optimize=True)
"""

PACK_ASAP = """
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
    if i == count - 1:
        frame = Image.new('RGBA', (tile, tile))
    else:
        k = round((len(paths) - 1) * i / (count - 2))
        with Image.open(paths[k]) as im:
            frame = im.convert('RGBa').crop(box).resize((tile, tile), Image.LANCZOS).convert('RGBA')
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
    print(f"Rifle muzzle origin = {tuple(round(v, 3) for v in origin)}", flush=True)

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

    col_hidden = bpy.data.collections.new("Bake_Hidden")
    scene.collection.children.link(col_hidden)
    col_vars = []
    for vi in range(len(API_VARS)):
        c = bpy.data.collections.new(f"Bake_ApiVar_{vi}")
        scene.collection.children.link(c)
        col_vars.append(c)
    col_smoke = bpy.data.collections.new("Bake_SmokeSingle")
    scene.collection.children.link(col_smoke)

    # Sort objects into isolated bake collections (keeps lights in root scene collection)
    # Bake ONLY FX1_RifleFlash_01..04 (Unity renders 3D sparks live!) so star muzzle flash fills each tile crisply!
    var_names = {}
    for vi, (shot_idx, _) in enumerate(API_VARS):
        var_names[f"FX1_RifleFlash_{shot_idx:02d}"] = col_vars[vi]
    smoke_names = {"FX2_ShotSmoke_01", "FX2_ShotSmoke_02"}

    # Boost in-memory bake density of rifle gunsmoke slightly (3.2 -> 5.4) so wispy puffs stay readable in daylight RTS
    # without ever touching efek-tembakan-senapan.blend on disk!
    mat_wisp = bpy.data.materials.get("Mat_Senapan_SmokeWisp")
    if mat_wisp and mat_wisp.use_nodes:
        for nd in mat_wisp.node_tree.nodes:
            if nd.type == "MATH" and nd.operation == "MULTIPLY" and abs(nd.inputs[1].default_value - 3.2) < 0.05:
                nd.inputs[1].default_value = 5.4

    # Boost star flash core/blade warmth slightly in memory so flames stay blazing gold-orange under Unity ACES/URP
    mat_star = bpy.data.materials.get("Mat_Senapan_StarFlash")
    if mat_star and mat_star.use_nodes:
        for nd in mat_star.node_tree.nodes:
            if nd.type == "MATH" and nd.operation == "MULTIPLY" and abs(nd.inputs[1].default_value - 13.5) < 0.5:
                nd.inputs[1].default_value = 18.0

    for obj in list(scene.objects):
        if obj.type == "LIGHT":
            move_only(obj, scene.collection)
        elif obj.name in var_names:
            move_only(obj, var_names[obj.name])
        elif obj.name in smoke_names:
            move_only(obj, col_smoke)
        else:
            move_only(obj, col_hidden)

    find_layer(col_hidden).exclude = True

    cam_data = bpy.data.cameras.new("Bake_Senapan_Cam")
    cam = bpy.data.objects.new("Bake_Senapan_Cam", cam_data)
    scene.collection.objects.link(cam)
    scene.camera = cam
    cam_data.type = "ORTHO"
    cam_data.ortho_scale = VIEW
    cam_data.clip_start, cam_data.clip_end = 1.0, 60.0

    scene.render.film_transparent = True
    scene.eevee.taa_render_samples = 32
    scene.eevee.volumetric_samples = 80
    scene.eevee.volumetric_start = 1.0
    scene.eevee.volumetric_end = 35.0
    scene.render.resolution_x = scene.render.resolution_y = RES
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.render.image_settings.color_mode = "RGBA"

    metres = VIEW / RES
    OUT.mkdir(parents=True, exist_ok=True)
    api_az = []
    asap_az = []

    for az in AZIMUTHS:
        turn = Matrix.Rotation(math.radians(az), 3, "Z")
        toward = turn @ Vector((0, -math.cos(PITCH), math.sin(PITCH)))
        up = turn @ Vector((0, math.sin(PITCH), math.cos(PITCH)))
        cam.location = origin + toward * 14.0
        cam.rotation_euler = (-toward).to_track_quat("-Z", "Y").to_euler()

        with tempfile.TemporaryDirectory(prefix=f"rts-senapan-{az}-") as tmp:
            tmp_path = Path(tmp)

            # 1) Render 4 variations of API (3 frames: sf+0 blazing peak, sf+0.45 mid-pulse, sf+1 fiery snap decay)
            find_layer(col_smoke).exclude = True
            var_folders = []
            for vi, (_, sf) in enumerate(API_VARS):
                for j, cv in enumerate(col_vars):
                    find_layer(cv).exclude = (j != vi)
                vdir = tmp_path / f"api_{vi}"
                vdir.mkdir()
                for idx_f, f_sub in enumerate((sf, sf + 0.45, sf + 1.0)):
                    scene.frame_set(int(f_sub), subframe=f_sub - int(f_sub))
                    scene.render.filepath = str(vdir / f"f_{idx_f:02d}.png")
                    bpy.ops.render.render(write_still=True)
                var_folders.append(vdir)

            box_api = subprocess.run(
                [python, "-c", BOX, "6", *[str(p) for p in var_folders]],
                check=True, capture_output=True, text=True,
            ).stdout.split()
            x0, y0, x1, y1 = map(int, box_api)
            out_api = OUT / f"senapan-api-{az}.png"
            subprocess.run(
                [python, "-c", PACK_API, str(out_api), str(COLS), str(ROWS), str(TILE),
                 str(x0), str(y0), str(x1), str(y1), *[str(p) for p in var_folders]],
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

            # 2) Render single-shot ASAP (15 sampled frames from SMOKE_START..SMOKE_END)
            for cv in col_vars:
                find_layer(cv).exclude = True
            find_layer(col_smoke).exclude = False
            sdir = tmp_path / "asap"
            sdir.mkdir()
            smoke_frames = [round(SMOKE_START + (SMOKE_END - SMOKE_START) * k / 14) for k in range(15)]
            for idx, f in enumerate(smoke_frames):
                scene.frame_set(f)
                scene.render.filepath = str(sdir / f"f_{idx:02d}.png")
                bpy.ops.render.render(write_still=True)

            box_asap = subprocess.run(
                [python, "-c", BOX, "4", str(sdir)],
                check=True, capture_output=True, text=True,
            ).stdout.split()
            x0, y0, x1, y1 = map(int, box_asap)
            out_asap = OUT / f"senapan-asap-{az}.png"
            subprocess.run(
                [python, "-c", PACK_ASAP, str(sdir), str(out_asap), str(COLS), str(ROWS), str(TILE),
                 str(x0), str(y0), str(x1), str(y1)],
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
        "cols": COLS,
        "rows": ROWS,
        "step": 45,
        "apiLife": round(4.5 / scene.render.fps, 4),  # punchy 0.15 s (blazing peak -> hot pulse -> fiery snap -> fade)
        "asapLife": round((SMOKE_END - SMOKE_START) / scene.render.fps, 4),
        "api": api_az,
        "asap": asap_az,
    }
    (OUT / "senapan.json").write_text(json.dumps(meta, separators=(",", ":")), encoding="utf-8")
    print("BAKE_SENAPAN_SELESAI", flush=True)


if __name__ == "__main__":
    main()
