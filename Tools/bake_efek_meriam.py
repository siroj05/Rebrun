"""Bake all 4 Tank Cannon Firing VFX tiers from buat_efek_meriam_bertingkat.py for Unity CombatEffects.

    blender -b --python Tools/bake_efek_meriam.py

Bakes each tier (T1 Ringan, T2 Medium, T3 Berat, T4 MBT Tech 2) cleanly in isolation from a single shot at
frame 10 across five RTS azimuths around the barrel (+Y forward):
  0 (camera behind tank looking along barrel), 45, 90 (camera on tank's right), 135, and 180 degrees.
Left-side azimuths (-180..0) are mirrored at runtime in CombatEffects.cs.
Camera: orthographic, 55 degrees down (matches default RTS pitch), centred on the tier's muzzle anchor.

Two atlas sets per tier & azimuth (straight RGBA, lossless .meta):
  meriam-t{1..4}-api-<az>.png   4 x 2 tiles (320 x 320 px/tile = 1280 x 640 px):
                                7 dense subframes of organic fire + asymmetric brake plumes + golden embers, 8th empty.
  meriam-t{1..4}-asap-<az>.png  4 x 4 tiles (256 x 256 px/tile = 1024 x 1024 px):
                                15 frames of light, airy sunlit post-fire gunsmoke + lingering barrel wisp
                                (+ subtle ground overpressure dust on T3 & T4), 16th empty.

Outputs:
  Assets/Resources/CombatFx/meriam-t{1..4}-{api,asap}-{0,45,90,135,180}.png (+ lossless .meta)
  Assets/Resources/CombatFx/meriam.json
"""
from pathlib import Path
import json
import math
import shutil
import subprocess
import sys
import tempfile
import uuid

import bpy
from mathutils import Matrix, Vector

VFX_SCRIPT_DIR = Path(r"D:\code\GAME DEV\blender-assets\efek\efek-tembakan")
if str(VFX_SCRIPT_DIR) not in sys.path:
    sys.path.insert(0, str(VFX_SCRIPT_DIR))
import buat_efek_meriam_bertingkat as meriam_gen

ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / "Assets/Resources/CombatFx"

PITCH = math.radians(55)
AZIMUTHS = (0, 45, 90, 135, 180)
API_COLS, API_ROWS, API_TILE = 4, 2, 320
ASAP_COLS, ASAP_ROWS, ASAP_TILE = 4, 4, 256
RES = 768
FIRE_F0 = 10

TIER_SPECS = {
    1: dict(
        name="t1",
        anchor_z=2.72,
        view_api=5.4,
        view_asap=7.4,
        api_dur_frames=3.5,
        api_life=0.14,
        asap_end_offset=46,
        asap_life=1.45,
        smoke_gamma=0.82,
    ),
    2: dict(
        name="t2",
        anchor_z=2.07,
        view_api=7.4,
        view_asap=10.2,
        api_dur_frames=4.5,
        api_life=0.17,
        asap_end_offset=56,
        asap_life=1.78,
        smoke_gamma=0.84,
    ),
    3: dict(
        name="t3",
        anchor_z=2.53,
        view_api=10.2,
        view_asap=13.4,
        api_dur_frames=6.0,
        api_life=0.21,
        asap_end_offset=64,
        asap_life=2.05,
        smoke_gamma=0.86,
    ),
    4: dict(
        name="t4",
        anchor_z=3.08,
        view_api=13.4,
        view_asap=16.8,
        api_dur_frames=7.5,
        api_life=0.26,
        asap_end_offset=74,
        asap_life=2.38,
        smoke_gamma=0.88,
    ),
}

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


def find_layer(col, lc=None):
    lc = lc or bpy.context.view_layer.layer_collection
    if lc.collection == col:
        return lc
    for ch in lc.children:
        hit = find_layer(col, ch)
        if hit:
            return hit
    return None


def make_shared_mats():
    return {
        "fire_t1": meriam_gen.make_natural_fire_mat("Mat_Meriam_T1_Api", noise_scale=5.0, core_boost=26.0, tip_cool=0.26, density_mul=2.2),
        "outer_fire_t1": meriam_gen.make_natural_fire_mat("Mat_Meriam_T1_OutApi", noise_scale=4.4, core_boost=12.0, tip_cool=0.45, density_mul=1.4),
        "side_fire_t1": meriam_gen.make_natural_fire_mat("Mat_Meriam_T1_SideApi", noise_scale=4.8, core_boost=20.0, density_mul=1.8),

        "fire_t2": meriam_gen.make_natural_fire_mat("Mat_Meriam_T2_Api", noise_scale=4.0, core_boost=30.0, tip_cool=0.30, density_mul=2.5),
        "outer_fire_t2": meriam_gen.make_natural_fire_mat("Mat_Meriam_T2_OutApi", noise_scale=3.6, core_boost=14.0, tip_cool=0.46, density_mul=1.6),
        "side_fire_t2": meriam_gen.make_natural_fire_mat("Mat_Meriam_T2_SideApi", noise_scale=4.2, core_boost=26.0, tip_cool=0.28, density_mul=2.3),

        "fire_t3": meriam_gen.make_natural_fire_mat("Mat_Meriam_T3_Api", noise_scale=3.4, core_boost=35.0, tip_cool=0.32, density_mul=2.8),
        "outer_fire_t3": meriam_gen.make_natural_fire_mat("Mat_Meriam_T3_OutApi", noise_scale=3.0, core_boost=16.0, tip_cool=0.48, density_mul=1.8),
        "side_fire_t3": meriam_gen.make_natural_fire_mat("Mat_Meriam_T3_SideApi", noise_scale=3.6, core_boost=29.0, tip_cool=0.30, density_mul=2.5),

        "fire_t4": meriam_gen.make_natural_fire_mat("Mat_Meriam_T4_Api", noise_scale=2.9, core_boost=42.0, tip_cool=0.28, density_mul=3.0),
        "outer_fire_t4": meriam_gen.make_natural_fire_mat("Mat_Meriam_T4_OutApi", noise_scale=2.6, core_boost=19.0, tip_cool=0.45, density_mul=2.0),
        "side_fire_t4": meriam_gen.make_natural_fire_mat("Mat_Meriam_T4_SideApi", noise_scale=3.2, core_boost=33.0, tip_cool=0.30, density_mul=2.7),

        "core_plasma": meriam_gen.make_volumetric_core_mat("Mat_Meriam_CorePlasma", strength=42.0),
        "mach_node": meriam_gen.make_volumetric_core_mat("Mat_Meriam_MachNode", strength=34.0,
                                                         col_inner=(1.0, 0.99, 0.92, 1.0), col_outer=(1.0, 0.58, 0.10, 1.0)),

        "ember": meriam_gen.make_ember_mat("Mat_Meriam_Ember", strength=34.0, col=(1.0, 0.54, 0.10, 1.0)),
        "ember_hot": meriam_gen.make_ember_mat("Mat_Meriam_EmberHot", strength=46.0, col=(1.0, 0.84, 0.36, 1.0)),
        "tracer": meriam_gen.make_ember_mat("Mat_Meriam_Tracer", strength=32.0, col=(1.0, 0.78, 0.30, 1.0)),

        # Slightly lifted for transparent-alpha baking so airy sunlit gunsmoke reads naturally in Unity daylight
        # without ever looking thick or opaque!
        "smoke_t1": meriam_gen.make_natural_smoke_mat("Mat_Meriam_T1_Asap", base_color=(0.84, 0.83, 0.80, 1.0), peak_density=2.20, noise_scale=2.6, warmth_glow=2.4),
        "smoke_t2": meriam_gen.make_natural_smoke_mat("Mat_Meriam_T2_Asap", base_color=(0.80, 0.79, 0.76, 1.0), peak_density=2.35, noise_scale=2.3, warmth_glow=2.8),
        "smoke_t3": meriam_gen.make_natural_smoke_mat("Mat_Meriam_T3_Asap", base_color=(0.76, 0.75, 0.72, 1.0), peak_density=2.45, noise_scale=2.1, warmth_glow=3.2),
        "smoke_t4": meriam_gen.make_natural_smoke_mat("Mat_Meriam_T4_Asap", base_color=(0.73, 0.72, 0.69, 1.0), peak_density=2.55, noise_scale=1.9, warmth_glow=3.6),
        "barrel_wisp": meriam_gen.make_natural_smoke_mat("Mat_Meriam_BarrelWisp", base_color=(0.88, 0.87, 0.84, 1.0), peak_density=2.25, noise_scale=3.2, warmth_glow=0.0),
        "dust": meriam_gen.make_natural_smoke_mat("Mat_Meriam_GroundDust", base_color=(0.62, 0.54, 0.42, 1.0), peak_density=1.45, noise_scale=2.0, warmth_glow=1.4),
    }


def setup_bake_scene():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    scene = bpy.context.scene
    scene.render.engine = "BLENDER_EEVEE"
    scene.render.fps = 30
    scene.frame_start = 1
    scene.frame_end = 120

    scene.view_settings.view_transform = "AgX"
    try:
        scene.view_settings.look = "AgX - Punchy"
    except Exception:
        pass
    scene.view_settings.exposure = 0.0

    eevee = scene.eevee
    eevee.taa_render_samples = 24
    eevee.volumetric_tile_size = "2"
    eevee.volumetric_samples = 64
    eevee.volumetric_start = 1.0
    eevee.volumetric_end = 60.0
    if hasattr(eevee, "use_volumetric_shadows"):
        eevee.use_volumetric_shadows = True

    world = bpy.data.worlds.new("World_Bake")
    scene.world = world
    bg = world.node_tree.nodes.get("Background")
    bg.inputs["Color"].default_value = (0.14, 0.16, 0.19, 1.0)
    bg.inputs["Strength"].default_value = 0.90

    # Daylight key + cool sky fill so baked gunsmoke has clean sunlit top-down shading in Unity
    sun_d = bpy.data.lights.new("Sun_RTS", type="SUN")
    sun_d.energy = 3.2
    sun_d.color = (1.0, 0.95, 0.86)
    sun_d.angle = math.radians(2.0)
    sun = bpy.data.objects.new("Sun_RTS", sun_d)
    scene.collection.objects.link(sun)
    sun.rotation_euler = (math.radians(52), math.radians(15), math.radians(-38))

    fill_d = bpy.data.lights.new("Rim_Fill", type="SUN")
    fill_d.energy = 0.75
    fill_d.color = (0.72, 0.82, 1.0)
    fill = bpy.data.objects.new("Rim_Fill", fill_d)
    scene.collection.objects.link(fill)
    fill.rotation_euler = (math.radians(40), math.radians(-20), math.radians(145))

    cam_data = bpy.data.cameras.new("Bake_Meriam_Cam")
    cam = bpy.data.objects.new("Bake_Meriam_Cam", cam_data)
    scene.collection.objects.link(cam)
    scene.camera = cam
    cam_data.type = "ORTHO"
    cam_data.clip_start, cam_data.clip_end = 1.0, 90.0

    scene.render.film_transparent = True
    scene.render.resolution_x = scene.render.resolution_y = RES
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.render.image_settings.color_mode = "RGBA"
    return scene, cam, cam_data


def bake_tier(python, tier, spec):
    scene, cam, cam_data = setup_bake_scene()
    shared_mats = make_shared_mats()
    vfx_col = meriam_gen.new_collection(f"Bake_T{tier}")
    origin = Vector((0.0, 0.0, spec["anchor_z"]))
    meriam_gen.build_tier_vfx(tier, origin, [FIRE_F0], vfx_col, shared_mats)

    col_api = next(c for c in vfx_col.children if c.name.endswith("_Api"))
    col_asap = next(c for c in vfx_col.children if c.name.endswith("_Asap"))
    col_trc = next(c for c in vfx_col.children if c.name.endswith("_Peluru"))
    find_layer(col_trc).exclude = True

    # Keep the tier's MuzzleLight in root scene collection so Asap pass catches warm ignition scatter!
    for o in list(col_api.objects):
        if o.type == "LIGHT":
            col_api.objects.unlink(o)
            scene.collection.objects.link(o)

    api_frames = [FIRE_F0 + spec["api_dur_frames"] * k / 6.0 for k in range(7)]
    asap_frames = [round(FIRE_F0 + spec["asap_end_offset"] * k / 14.0) for k in range(15)]

    api_az, asap_az = [], []
    tag = spec["name"]
    print(f"=== Baking Meriam {tag.upper()} (anchor_z={spec['anchor_z']}, view_api={spec['view_api']}, view_asap={spec['view_asap']}) ===", flush=True)

    for az in AZIMUTHS:
        turn = Matrix.Rotation(math.radians(az), 3, "Z")
        toward = turn @ Vector((0, -math.cos(PITCH), math.sin(PITCH)))
        cam.location = origin + toward * 24.0
        cam.rotation_euler = (-toward).to_track_quat("-Z", "Y").to_euler()

        with tempfile.TemporaryDirectory(prefix=f"rts-meriam-{tag}-{az}-") as tmp:
            tmp_path = Path(tmp)

            # 1) API pass (natural organic fire + asymmetric brake plumes + golden embers)
            find_layer(col_api).exclude = False
            find_layer(col_asap).exclude = True
            cam_data.ortho_scale = spec["view_api"]
            metres_api = spec["view_api"] / RES
            adir = tmp_path / "api"
            adir.mkdir()
            for idx, f_sub in enumerate(api_frames):
                scene.frame_set(int(f_sub), subframe=f_sub - int(f_sub))
                scene.render.filepath = str(adir / f"f_{idx:02d}.png")
                bpy.ops.render.render(write_still=True)

            box_api = subprocess.run(
                [python, "-c", BOX, "6", str(adir)], check=True, capture_output=True, text=True
            ).stdout.split()
            x0, y0, x1, y1 = map(int, box_api)
            out_api = OUT / f"meriam-{tag}-api-{az}.png"
            subprocess.run(
                [python, "-c", PACK, str(adir), str(out_api), str(API_COLS), str(API_ROWS), str(API_TILE),
                 str(x0), str(y0), str(x1), str(y1), "0.62"],
                check=True,
            )
            ensure_tex_meta(out_api)
            cx, cy, side = (x0 + x1) / 2, (y0 + y1) / 2, x1 - x0
            place_api = {
                "halfSize": round(side * metres_api / 2, 4),
                "right": round((cx - RES / 2) * metres_api, 4),
                "up": round((RES / 2 - cy) * metres_api, 4),
            }
            api_az.append(place_api)
            print(f"  ATLAS {out_api.name} {place_api}", flush=True)

            # 2) ASAP pass (airy post-fire sunlit gunsmoke + barrel wisp + subtle ground dust on T3/T4)
            find_layer(col_api).exclude = True
            find_layer(col_asap).exclude = False
            cam_data.ortho_scale = spec["view_asap"]
            metres_asap = spec["view_asap"] / RES
            sdir = tmp_path / "asap"
            sdir.mkdir()
            for idx, f in enumerate(asap_frames):
                scene.frame_set(f)
                scene.render.filepath = str(sdir / f"f_{idx:02d}.png")
                bpy.ops.render.render(write_still=True)

            box_asap = subprocess.run(
                [python, "-c", BOX, "4", str(sdir)], check=True, capture_output=True, text=True
            ).stdout.split()
            x0, y0, x1, y1 = map(int, box_asap)
            out_asap = OUT / f"meriam-{tag}-asap-{az}.png"
            subprocess.run(
                [python, "-c", PACK, str(sdir), str(out_asap), str(ASAP_COLS), str(ASAP_ROWS), str(ASAP_TILE),
                 str(x0), str(y0), str(x1), str(y1), str(spec["smoke_gamma"])],
                check=True,
            )
            ensure_tex_meta(out_asap)
            cx, cy, side = (x0 + x1) / 2, (y0 + y1) / 2, x1 - x0
            place_asap = {
                "halfSize": round(side * metres_asap / 2, 4),
                "right": round((cx - RES / 2) * metres_asap, 4),
                "up": round((RES / 2 - cy) * metres_asap, 4),
            }
            asap_az.append(place_asap)
            print(f"  ATLAS {out_asap.name} {place_asap}", flush=True)

    return {
        "name": tag,
        "apiLife": spec["api_life"],
        "asapLife": spec["asap_life"],
        "api": api_az,
        "asap": asap_az,
    }


def main():
    python = shutil.which("python")
    assert python, "python not found on PATH"
    OUT.mkdir(parents=True, exist_ok=True)
    tiers_meta = []
    for tier in (1, 2, 3, 4):
        tiers_meta.append(bake_tier(python, tier, TIER_SPECS[tier]))

    meta = {
        "fps": 30,
        "pitch": 55,
        "step": 45,
        "apiCols": API_COLS,
        "apiRows": API_ROWS,
        "asapCols": ASAP_COLS,
        "asapRows": ASAP_ROWS,
        "tiers": tiers_meta,
    }
    json_path = OUT / "meriam.json"
    json_path.write_text(json.dumps(meta, separators=(",", ":")), encoding="utf-8")
    print(f"WROTE {json_path} ({len(tiers_meta)} tiers, {len(tiers_meta) * len(AZIMUTHS) * 2} atlases)", flush=True)


if __name__ == "__main__":
    main()
