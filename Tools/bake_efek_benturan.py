"""Bake the 4-class unit & building impact VFX (senapan, meriam, roket, artileri) for CombatEffects.

    blender -b --python Tools/bake_efek_benturan.py

Reads (without modifying) the four modular Blender impact scenes in:
    D:/code/GAME DEV/blender-assets/efek/efek-benturan/efek-benturan-{senapan,meriam,roket,artileri}.blend

For each class, bakes straight-RGBA lossless flipbooks from a 55-degree orthographic RTS camera
aligned to face the outward impact normal:
  - benturan-<kind>-api.png       High-contrast blazing orange-gold soot-rimmed fireball (U1, tight crop)
  - benturan-<kind>-asap.png      Dark steel-armour smoke column (U1 unit hit)
  - benturan-<kind>-asap-bgn.png  Warm concrete-masonry dust/smoke column (B1 building hit)
  - benturan.json                 Exact timing, grid dimensions, and pivot/scale metadata per class

Live 3D golden spark sprays, tumbling steel/concrete debris chunks, terrain-hugging artillery
shockwave dust rings, and surface+terrain lighting (GroundFlash.hlsl) run in CombatEffects.cs.
"""
from pathlib import Path
import json
import math
import shutil
import subprocess
import tempfile
import uuid

import bpy
from mathutils import Vector

ROOT = Path(__file__).resolve().parents[1]
SRC_DIR = Path(r"D:/code/GAME DEV/blender-assets/efek/efek-benturan")
OUT = ROOT / "Assets/Resources/CombatFx"
PITCH = math.radians(55.0)
RES = 1024

SPECS = {
    "senapan": {
        "u_hit": 10,
        "b_hit": 38,
        "view_api": 2.4,
        "view_asap": 3.0,
        "api_cols": 4,
        "api_rows": 2,
        "api_tile": 384,
        "api_frames": (10.0, 10.3, 10.65, 11.0, 11.4, 11.85, 12.4),
        "api_life": 0.16,
        "api_gamma": 0.65,
        "include_sparks_in_api": False,
        "asap_cols": 4,
        "asap_rows": 4,
        "asap_tile": 256,
        "asap_span": 14,
        "asap_life": 0.48,
        "asap_gamma": 0.86,
        "smoke_boost": 1.45,
        "fire_emit_mul": 3.6,
        "fire_dens_mul": 0.68,
        "fire_power": 1.30,
        "fire_max": 0.88,
    },
    "meriam": {
        "u_hit": 12,
        "b_hit": 46,
        "view_api": 6.2,
        "view_asap": 10.5,
        "api_cols": 4,
        "api_rows": 3,
        "api_tile": 384,
        "api_frames": (12.0, 12.4, 12.85, 13.3, 13.8, 14.3, 14.85, 15.4, 16.0, 16.65, 17.3),
        "api_life": 0.28,
        "api_gamma": 0.86,
        "include_sparks_in_api": False,
        "asap_cols": 4,
        "asap_rows": 4,
        "asap_tile": 320,
        "asap_span": 46,
        "asap_life": 1.55,
        "asap_gamma": 0.88,
        "smoke_boost": 1.25,
        "fire_emit_mul": 2.9,
        "fire_dens_mul": 0.78,
        "fire_power": 1.48,
        "fire_max": 0.82,
    },
    "roket": {
        "u_hit": 12,
        "b_hit": 52,
        "view_api": 9.2,
        "view_asap": 14.5,
        "api_cols": 4,
        "api_rows": 3,
        "api_tile": 384,
        "api_frames": (12.0, 12.6, 13.25, 13.95, 14.65, 15.4, 16.2, 17.0, 17.85, 18.75, 19.7),
        "api_life": 0.36,
        "api_gamma": 0.86,
        "include_sparks_in_api": False,
        "asap_cols": 4,
        "asap_rows": 4,
        "asap_tile": 320,
        "asap_span": 60,
        "asap_life": 2.00,
        "asap_gamma": 0.88,
        "smoke_boost": 1.22,
        "fire_emit_mul": 3.1,
        "fire_dens_mul": 0.76,
        "fire_power": 1.46,
        "fire_max": 0.82,
    },
    "artileri": {
        "u_hit": 12,
        "b_hit": 62,
        "view_api": 20.5,
        "view_asap": 22.0,
        "api_cols": 4,
        "api_rows": 4,
        "api_tile": 384,
        "api_frames": (12.0, 12.65, 13.35, 14.1, 14.9, 15.75, 16.65, 17.6, 18.6, 19.65, 20.75, 21.9, 23.1, 24.3, 25.5),
        "api_life": 0.56,
        "api_gamma": 0.86,
        "include_sparks_in_api": False,
        "asap_cols": 4,
        "asap_rows": 4,
        "asap_tile": 384,
        "asap_span": 82,
        "asap_life": 2.75,
        "asap_gamma": 0.88,
        "smoke_boost": 1.22,
        "fire_emit_mul": 3.2,
        "fire_dens_mul": 0.74,
        "fire_power": 1.44,
        "fire_max": 0.83,
    },
}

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
cx, cy = (x0_all + x1_all) / 2, (y0_all + y1_all) / 2
side = max(x1_all - x0_all, y1_all - y0_all) * 1.12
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


def tune_fire_for_overhead_bake(mat, spec, is_senapan):
    """In-memory tuning so 55-deg overhead transparent bakes keep vivid orange-gold crevices through dark charcoal soot."""
    if not mat or not mat.node_tree:
        return
    for nd in mat.node_tree.nodes:
        if nd.type == "MATH" and nd.operation == "POWER":
            nd.inputs[1].default_value = spec["fire_power"]
        elif nd.type == "MATH" and nd.operation == "MULTIPLY":
            for lk in nd.outputs[0].links:
                if lk.to_node.type == "VOLUME_PRINCIPLED":
                    if lk.to_socket.name == "Emission Strength":
                        nd.inputs[1].default_value *= spec["fire_emit_mul"]
                    elif lk.to_socket.name == "Density":
                        nd.inputs[1].default_value *= spec["fire_dens_mul"]
        elif nd.type == "MAP_RANGE":
            # Widen fire_m (From Min=0.06, From Max=0.74/0.86) so fiery folds shine clearly from 55 deg overhead
            if abs(nd.inputs["From Min"].default_value - 0.06) < 0.02:
                nd.inputs["From Max"].default_value = spec["fire_max"]
        elif nd.type == "VOLUME_PRINCIPLED" and is_senapan:
            # Pure bright incandescent golden-yellow flash for small arms (no peach haze)
            nd.inputs["Color"].default_value = (0.95, 0.72, 0.25, 1.0)


def bake_pass(scene, cam, origin, view_dir_xy, view_size, frames, out_png, cols, rows, tile, gamma, thresh, python):
    horiz = Vector((view_dir_xy.x, view_dir_xy.y, 0.0))
    if horiz.length < 1e-4:
        horiz = Vector((0.0, -1.0, 0.0))
    horiz.normalize()
    toward = (horiz * math.cos(PITCH) + Vector((0.0, 0.0, math.sin(PITCH)))).normalized()
    cam.data.ortho_scale = view_size
    cam.location = origin + toward * 38.0
    cam.rotation_euler = (-toward).to_track_quat("-Z", "Y").to_euler()
    bpy.context.view_layer.update()

    metres = view_size / RES
    with tempfile.TemporaryDirectory(prefix=f"rts-{out_png.stem}-") as tmp:
        tdir = Path(tmp)
        for idx, f_sub in enumerate(frames):
            fi = int(f_sub)
            scene.frame_set(fi, subframe=float(f_sub) - fi)
            scene.render.filepath = str(tdir / f"f_{idx:02d}.png")
            bpy.ops.render.render(write_still=True)

        vals = subprocess.run(
            [python, "-c", BOX, str(thresh), str(tdir)], check=True, capture_output=True, text=True
        ).stdout.split()
        x0, y0, x1, y1, rx0, ry0, rx1, ry1 = map(int, vals)
        if rx0 <= 2 or ry0 <= 2 or rx1 >= RES - 2 or ry1 >= RES - 2:
            print(f"  WARN {out_png.name} raw bbox near edge: ({rx0},{ry0})..({rx1},{ry1}) / {RES}", flush=True)
        subprocess.run(
            [python, "-c", PACK, str(tdir), str(out_png), str(cols), str(rows), str(tile),
             str(x0), str(y0), str(x1), str(y1), str(gamma)],
            check=True,
        )
        ensure_tex_meta(out_png)
        cx, cy, side = (x0 + x1) / 2.0, (y0 + y1) / 2.0, float(x1 - x0)
        place = {
            "halfSize": round(side * metres / 2.0, 4),
            "right": round((cx - RES / 2.0) * metres, 4),
            "up": round((RES / 2.0 - cy) * metres, 4),
        }
        print(f"  ATLAS {out_png.name} raw=({rx0},{ry0})..({rx1},{ry1}) place={place}", flush=True)
        return place


def bake_kind(kind, spec, python):
    blend_path = SRC_DIR / f"efek-benturan-{kind}.blend"
    bpy.ops.wm.open_mainfile(filepath=str(blend_path))
    scene = bpy.context.scene
    scene.frame_set(spec["u_hit"])
    bpy.context.view_layer.update()

    sp_u = bpy.data.objects["FX3_Sparks_U1"]
    lt_u = bpy.data.objects["FX1_Light_U1"]
    origin_u = sp_u.location.copy()
    dir_u = lt_u.location - origin_u
    if Vector((dir_u.x, dir_u.y, 0.0)).length < 0.08:
        dir_u = Vector((0.35, -0.94, 0.0))

    sp_b = bpy.data.objects["FX3_Sparks_B1"]
    lt_b = bpy.data.objects["FX1_Light_B1"]
    origin_b = sp_b.location.copy()
    dir_b = lt_b.location - origin_b
    if Vector((dir_b.x, dir_b.y, 0.0)).length < 0.08:
        dir_b = Vector((-0.35, -0.94, 0.0))

    print(f"[{kind}] U1 origin={tuple(round(v,2) for v in origin_u)} | B1 origin={tuple(round(v,2) for v in origin_b)}", flush=True)

    # In-memory material tuning for crisp overhead transparent bakes (never saved back to .blend)
    tune_fire_for_overhead_bake(bpy.data.materials.get(f"Mat_Fire_{kind}"), spec, is_senapan=(kind == "senapan"))
    boost = spec["smoke_boost"]
    for mat_name in (f"Mat_SmokeSteel_{kind}", f"Mat_SmokeConcrete_{kind}"):
        mat = bpy.data.materials.get(mat_name)
        if mat and mat.node_tree:
            for nd in mat.node_tree.nodes:
                if nd.type == "MATH" and nd.operation == "MULTIPLY":
                    for lk in nd.outputs[0].links:
                        if lk.to_node.type == "VOLUME_PRINCIPLED" and lk.to_socket.name == "Density":
                            nd.inputs[1].default_value *= boost

    col_api = bpy.data.collections.new("Bake_Api_U1")
    col_asap_u = bpy.data.collections.new("Bake_Asap_U1")
    col_asap_b = bpy.data.collections.new("Bake_Asap_B1")
    col_hidden = bpy.data.collections.new("Bake_Hidden")
    for c in (col_api, col_asap_u, col_asap_b, col_hidden):
        scene.collection.children.link(c)

    keep_lights = {"Sun_Battlefield", "Sun_SkyFill", "FX1_Light_U1", "FX1_Light_B1"}
    inc_sparks = spec["include_sparks_in_api"]
    for obj in list(scene.objects):
        nm = obj.name
        if nm in keep_lights:
            move_only(obj, scene.collection)
        elif ("_U1" in nm) and (
            nm.startswith("FX1_Glint_") or nm.startswith("FX1_Blast_") or nm.startswith("FX1_Fireball_")
            or (inc_sparks and nm.startswith("FX3_Sparks_"))
        ):
            move_only(obj, col_api)
        elif ("_U1" in nm) and nm.startswith("FX2_") and not nm.startswith("FX2_GroundSkirt_"):
            move_only(obj, col_asap_u)
        elif ("_B1" in nm) and nm.startswith("FX2_") and not nm.startswith("FX2_GroundSkirt_"):
            move_only(obj, col_asap_b)
        else:
            move_only(obj, col_hidden)

    find_layer(col_hidden).exclude = True

    cam_data = bpy.data.cameras.new(f"Bake_Cam_{kind}")
    cam_data.type = "ORTHO"
    cam_data.clip_start, cam_data.clip_end = 1.0, 140.0
    cam = bpy.data.objects.new(f"Bake_Cam_{kind}", cam_data)
    scene.collection.objects.link(cam)
    scene.camera = cam

    scene.render.film_transparent = True
    scene.eevee.taa_render_samples = 32
    scene.eevee.volumetric_samples = 96
    scene.eevee.volumetric_start = 1.0
    scene.eevee.volumetric_end = 90.0
    scene.render.resolution_x = scene.render.resolution_y = RES
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.render.image_settings.color_mode = "RGBA"

    # 1) API pass (roaring fire + soot rims, tight crop)
    find_layer(col_api).exclude = False
    find_layer(col_asap_u).exclude = True
    find_layer(col_asap_b).exclude = True
    place_api = bake_pass(
        scene, cam, origin_u, dir_u, spec["view_api"], spec["api_frames"],
        OUT / f"benturan-{kind}-api.png",
        spec["api_cols"], spec["api_rows"], spec["api_tile"], spec["api_gamma"], 6, python,
    )

    # 2) ASAP Steel (unit hit smoke column)
    find_layer(col_api).exclude = True
    find_layer(col_asap_u).exclude = False
    find_layer(col_asap_b).exclude = True
    asap_u_frames = [round(spec["u_hit"] + spec["asap_span"] * k / 14.0) for k in range(15)]
    place_asap_u = bake_pass(
        scene, cam, origin_u, dir_u, spec["view_asap"], asap_u_frames,
        OUT / f"benturan-{kind}-asap.png",
        spec["asap_cols"], spec["asap_rows"], spec["asap_tile"], spec["asap_gamma"], 4, python,
    )

    # 3) ASAP Concrete (building hit dust/smoke column)
    find_layer(col_api).exclude = True
    find_layer(col_asap_u).exclude = True
    find_layer(col_asap_b).exclude = False
    asap_b_frames = [round(spec["b_hit"] + spec["asap_span"] * k / 14.0) for k in range(15)]
    place_asap_b = bake_pass(
        scene, cam, origin_b, dir_b, spec["view_asap"], asap_b_frames,
        OUT / f"benturan-{kind}-asap-bgn.png",
        spec["asap_cols"], spec["asap_rows"], spec["asap_tile"], spec["asap_gamma"], 4, python,
    )

    return {
        "name": kind,
        "apiCols": spec["api_cols"],
        "apiRows": spec["api_rows"],
        "apiLife": spec["api_life"],
        "asapCols": spec["asap_cols"],
        "asapRows": spec["asap_rows"],
        "asapLife": spec["asap_life"],
        "api": place_api,
        "asap": place_asap_u,
        "asapBgn": place_asap_b,
    }


def main():
    import sys
    python = shutil.which("python")
    OUT.mkdir(parents=True, exist_ok=True)
    only = None
    if "--only" in sys.argv:
        only = set(sys.argv[sys.argv.index("--only") + 1].split(","))
    meta_path = OUT / "benturan.json"
    existing = {}
    if only and meta_path.exists():
        for entry in json.loads(meta_path.read_text(encoding="utf-8")).get("classes", []):
            existing[entry["name"]] = entry
    classes = []
    for kind in ("senapan", "meriam", "roket", "artileri"):
        if only and kind not in only and kind in existing:
            classes.append(existing[kind])
        else:
            classes.append(bake_kind(kind, SPECS[kind], python))
    meta = {"fps": 30, "pitch": 55, "classes": classes}
    meta_path.write_text(json.dumps(meta, separators=(",", ":")), encoding="utf-8")
    print("BAKE_4_BENTURAN_SELESAI", flush=True)


if __name__ == "__main__":
    main()
