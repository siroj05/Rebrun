"""Map editor kit: surface layers, trees and rocks prepared in Blender, exported for the Unity map editor.

  python Tools/kit_peta.py build    makes blender-assets/peta/kit/kit-peta.blend (+ kit-peta-preview.png)
  python Tools/kit_peta.py export   reads kit-peta.blend and writes Assets/Resources/MapKit/

The .blend is the source: edit it in Blender, save, then run export.
  Layers  collection "Kit Lapisan": one swatch per layer, material "L<i> <name>". Image node "Warna" is the
          colour photo, image node "Normal" the OpenGL normal map. Custom properties on the material:
          kit_target   wanted average colour (linear RGB) under the game light; the tint is target / photo mean
          kit_size     tile size in metres, kit_angle  tile rotation in degrees
          kit_rough    roughness, kit_normal  normal strength, kit_triplanar  1 = box projection (cliffs)
          kit_contrast photo contrast around kit_target (1 = photo as is; grass 1.5-1.6 so tufts read from afar)
  Flora   collection "Kit Flora": one child collection per prototype ("Flora | Spruce A"), objects at the
          origin with the pivot at the base. Custom properties on the child collection:
          kit_kind  "tree" or "rock", kit_block  Recoil blocking radius (m, 0 = passable),
          kit_scale_min / kit_scale_max, kit_sink (m below ground), kit_spacing (m between neighbours)
Plain Python drives Blender (-b) for the .blend parts and PIL for the textures.
"""

import json
import re
import struct
import subprocess
import sys
import uuid
from pathlib import Path

PROJECT = Path(__file__).resolve().parents[1]
LIBRARY = PROJECT.parent / "blender-assets"
KIT_DIR = LIBRARY / "peta/kit"
KIT_BLEND = KIT_DIR / "kit-peta.blend"
DATARAN = LIBRARY / "peta/puncak-hijau/dataran/puncak-hijau-dataran.blend"
SOURCES = LIBRARY / "peta/puncak-hijau/sumber-medan"
CRAG = LIBRARY / "peta/lembah-karang/polyhaven"
WADI = PROJECT / "Assets/Resources/PathTest/wadi"
OUT = PROJECT / "Assets/Resources/MapKit"
WORK = PROJECT / "Logs/MapKit"
BLENDER = Path("C:/Program Files/Blender Foundation/Blender 5.2/blender.exe")
COLOR_SIZE, NORMAL_SIZE = 2048, 1024

# index, name, colour, normal, tile size, angle, target (linear), roughness, normal strength, triplanar
LAYERS = [
    # Versions: "<name> 1" replaced "<name> 0" on 2026-12-09 (vivid green grass and pale sand, colour study
    # blender-assets/peta/kit/studi-warna-bar.blend). Version 0 stays in kit-peta.blend, collection
    # "Kit Lapisan | arsip". Version 0 targets: L0 (0.105, 0.172, 0.072), L1 (0.082, 0.142, 0.060),
    # L2 (0.150, 0.180, 0.088), L3 (0.271, 0.190, 0.104), L4 (0.329, 0.271, 0.160), L7 (0.088, 0.083, 0.036). Version 1 targets are
    # calibrated in Unity on the map "kalibrasi" (MapEditorCheck stage game, "map": "kalibrasi").
    (0, "Rumput hijau 1", SOURCES / "grass_ground_diff_4k.jpg", SOURCES / "grass_ground_nor_gl_4k.jpg",
     3.6, 7, (0.0030, 0.0185, 0.0004), 0.88, 1.5, 0),
    (1, "Rumput lembap 1", SOURCES / "grass_ground_diff_4k.jpg", SOURCES / "grass_ground_nor_gl_4k.jpg",
     4.3, -23, (0.0004, 0.0135, 0.0003), 0.84, 1.5, 0),
    (2, "Rumput kering 1", SOURCES / "leafy_grass_diff_2k.jpg", SOURCES / "leafy_grass_nor_gl_2k.jpg",
     5.2, -39, (0.0205, 0.032, 0.0004), 0.9, 1.5, 0),
    (3, "Tanah jalan 1", WADI / "MudSurface.png", WADI / "MudNormal.png",
     4.4, 18, (0.081, 0.061, 0.031), 0.8, 1.0, 0),
    (4, "Pasir 1", SOURCES / "coast_sand_02_diff_4k.jpg", SOURCES / "coast_sand_02_nor_gl_4k.jpg",
     4.0, -11, (0.1561, 0.1400, 0.0886), 0.92, 0.8, 0),
    (5, "Kerikil", CRAG / "dry_ground_rocks_diff_2k.jpg", CRAG / "dry_ground_rocks_nor_gl_2k.jpg",
     4.6, 31, (0.214, 0.174, 0.120), 0.85, 1.0, 0),
    (6, "Batu tebing", CRAG / "rock_face_03_diff_2k.jpg", CRAG / "rock_face_03_nor_gl_2k.jpg",
     9.0, -19, (0.176, 0.158, 0.112), 0.86, 0.6, 1),
    (7, "Lantai hutan 1", SOURCES / "leafy_grass_diff_2k.jpg", SOURCES / "leafy_grass_nor_gl_2k.jpg",
     3.9, 52, (0.0072, 0.0089, 0.0003), 0.92, 1.0, 0),
]

# photo contrast around the target per layer index (kit_contrast), 1 when missing
CONTRAST = {0: 2.0, 1: 2.0, 2: 1.9, 7: 1.3}   # grass 1.6/1.6/1.5 before 2026-12-09

# kit name, source collection or mesh, kind, block radius, scale min/max, sink, spacing
# (rock block = footprint radius at scale 1; Recoil multiplies it by the rock's own scale)
FLORA = [
    ("Spruce A", "Spruce Norwegia A", "tree", 2.2, 0.75, 1.25, 0.15, 5.0),
    ("Spruce B", "Spruce Norwegia B", "tree", 2.2, 0.75, 1.25, 0.15, 5.0),
    ("Spruce C", "Spruce Norwegia C", "tree", 2.2, 0.75, 1.25, 0.15, 5.0),
    ("Spruce F", "Spruce Norwegia F", "tree", 2.2, 0.75, 1.25, 0.15, 5.0),
    ("Alder B", "Fab Black Alder B", "tree", 2.2, 0.8, 1.2, 0.15, 6.0),
    ("Alder C", "Fab Black Alder C", "tree", 2.2, 0.8, 1.2, 0.15, 6.0),
    ("Batu 0", "Pecahan singkapan 0", "rock", 1.0, 0.6, 1.6, 0.25, 3.0),
    ("Batu 1", "Pecahan singkapan 1", "rock", 1.0, 0.6, 1.6, 0.25, 3.0),
    ("Batu 2", "Pecahan singkapan 2", "rock", 1.0, 0.6, 1.6, 0.25, 3.0),
    ("Batu 3", "Pecahan singkapan 3", "rock", 1.0, 0.6, 1.6, 0.25, 3.0),
    ("Batu 4", "Pecahan singkapan 4", "rock", 1.0, 0.6, 1.6, 0.25, 3.0),
]
# Linear multiplier on the rock photo (kit_tint on the rock prototypes): warm grey instead of the pink-orange
# photo, to sit with the dark green grass (2026-12-09). Exported as the part colour (_BaseColor in Unity).
ROCK_TINT = (0.35, 0.55, 0.69)


# ---------------------------------------------------------------- plain Python (PIL)

def srgb_to_linear(c):
    import numpy as np
    return np.where(c <= 0.04045, c / 12.92, ((c + 0.055) / 1.055) ** 2.4)


def photo_mean(path):
    """Average linear colour of a photo, as the GPU sees it after sRGB decoding."""
    import numpy as np
    from PIL import Image
    image = Image.open(path).convert("RGB")
    image.thumbnail((512, 512))
    pixels = np.asarray(image, np.float32) / 255.0
    return [float(v) for v in srgb_to_linear(pixels).reshape(-1, 3).mean(0)]


def run_blender(*args, blend=None):
    command = [str(BLENDER), "-b"] + ([str(blend)] if blend else []) + [
        "--python-exit-code", "1", "--python", str(Path(__file__).resolve()), "--", *map(str, args)]
    WORK.mkdir(parents=True, exist_ok=True)
    log = WORK / f"blender-{args[0]}.txt"
    with log.open("wb") as stream:
        result = subprocess.run(command, stdout=stream, stderr=subprocess.STDOUT)
    if result.returncode != 0:
        tail = log.read_text(encoding="utf-8", errors="replace").splitlines()[-25:]
        raise SystemExit("Blender failed, see " + str(log) + "\n" + "\n".join(tail))


def build():
    layers = []
    for index, name, color, normal, size, angle, target, rough, strength, triplanar in LAYERS:
        mean = photo_mean(color)
        layers.append({"index": index, "name": name, "color": str(color), "normal": str(normal), "size": size,
                       "angle": angle, "target": target, "rough": rough, "normalScale": strength,
                       "triplanar": triplanar, "contrast": CONTRAST.get(index, 1.0),
                       "tint": [t / max(m, 1e-4) for t, m in zip(target, mean)]})
    spec = WORK / "kit-build.json"
    WORK.mkdir(parents=True, exist_ok=True)
    spec.write_text(json.dumps({"layers": layers, "flora": FLORA, "source": str(DATARAN),
                                "blend": str(KIT_BLEND), "preview": str(KIT_DIR / "kit-peta-preview.png")}, indent=1),
                    encoding="utf-8")
    KIT_DIR.mkdir(parents=True, exist_ok=True)
    run_blender("build", spec)
    print("kit", KIT_BLEND)
    print("preview", KIT_DIR / "kit-peta-preview.png")


META_TEMPLATES = {"color": WADI / "SandSurface.png.meta", "normal": WADI / "SandNormal.png.meta",
                  "text": PROJECT / "Assets/Resources/PathTest/puncak/Flora.bytes.meta"}


def write_meta(target, kind, size=None):
    meta = Path(str(target) + ".meta")
    text = META_TEMPLATES[kind].read_text(encoding="utf-8")
    guid = None
    if meta.exists():
        found = re.search(r"^guid: (\w+)", meta.read_text(encoding="utf-8"), re.M)
        guid = found.group(1) if found else None
    text = re.sub(r"^guid: \w+", "guid: " + (guid or uuid.uuid4().hex), text, flags=re.M)
    if size:
        text = re.sub(r"maxTextureSize: \d+", f"maxTextureSize: {size}", text)
    meta.write_text(text, encoding="utf-8")


def folder_meta(folder):
    meta = Path(str(folder) + ".meta")
    if not meta.exists():
        meta.write_text(f"fileFormatVersion: 2\nguid: {uuid.uuid4().hex}\nfolderAsset: yes\nDefaultImporter:\n"
                        "  externalObjects: {}\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n",
                        encoding="utf-8")


def export():
    from PIL import Image
    if not KIT_BLEND.exists():
        raise SystemExit("Run `python Tools/kit_peta.py build` first.")
    OUT.mkdir(parents=True, exist_ok=True)
    folder_meta(OUT)
    manifest = WORK / "kit-manifest.json"
    run_blender("export", manifest, OUT, blend=KIT_BLEND)
    data = json.loads(manifest.read_text(encoding="utf-8"))
    textures = OUT / "Layers"
    textures.mkdir(exist_ok=True)
    folder_meta(textures)
    done, total = {}, 0
    for layer in data["layers"]:
        for role, size, kind in (("color", COLOR_SIZE, "color"), ("normal", NORMAL_SIZE, "normal")):
            source = Path(layer[role])
            stem = re.sub(r"[^A-Za-z0-9_-]+", "_", source.stem)[:48]
            if stem not in done:
                image = Image.open(source).convert("RGB")
                if max(image.size) > size:
                    image = image.resize((size, size), Image.LANCZOS)
                target = textures / (stem + (".jpg" if kind == "color" else ".png"))
                if kind == "color":
                    image.save(target, quality=93)
                else:
                    image.save(target)
                write_meta(target, kind, size)
                total += target.stat().st_size
                done[stem] = target.stem
            layer[role] = done[stem]
        mean = photo_mean(Path(data["sources"][str(layer["index"])]))
        layer["mean"] = mean
        layer["tint"] = [t / max(m, 1e-4) for t, m in zip(layer["target"], mean)]
    for name in ("Layers.json",):
        (OUT / name).write_text(json.dumps({"layers": data["layers"], "flora": data["flora"]}, indent=1),
                                encoding="utf-8")
        write_meta(OUT / name, "text")
    write_meta(OUT / "FloraKit.bytes", "text")
    flora_textures = OUT / "Flora"
    folder_meta(flora_textures)
    for png in flora_textures.glob("*.png"):
        write_meta(png, "color", 1024)
    shader = OUT / "MapTerrain.shader"
    shader.write_text((PROJECT / "Tools/MapTerrain.shader.txt").read_text(encoding="utf-8"), encoding="utf-8")
    meta = Path(str(shader) + ".meta")
    if not meta.exists():
        text = (WADI / "WadiTerrain.shader.meta").read_text(encoding="utf-8")
        meta.write_text(re.sub(r"^guid: \w+", "guid: " + uuid.uuid4().hex, text, flags=re.M), encoding="utf-8")
    print(f"layers {len(data['layers'])}, textures {total / 1e6:.1f} MB, flora {len(data['flora'])} prototypes")
    for f in data["flora"]:
        print(f"  {f['name']:10s} {f['kind']:4s} {f['triangles']:5d} tris  block {f['block']}")


# ---------------------------------------------------------------- Blender (-b)

def blender_build(spec_path):
    import bpy
    from math import radians
    spec = json.loads(Path(spec_path).read_text(encoding="utf-8"))
    bpy.ops.wm.read_factory_settings(use_empty=True)
    scene = bpy.context.scene

    layers_coll = bpy.data.collections.new("Kit Lapisan")
    scene.collection.children.link(layers_coll)
    for layer in spec["layers"]:
        mat = bpy.data.materials.new(f"L{layer['index']} {layer['name']}")
        mat.use_nodes = True
        nodes, links = mat.node_tree.nodes, mat.node_tree.links
        bsdf = next(n for n in nodes if n.type == "BSDF_PRINCIPLED")
        coord = nodes.new("ShaderNodeTexCoord")
        mapping = nodes.new("ShaderNodeMapping")
        mapping.inputs["Scale"].default_value = (1 / layer["size"],) * 3
        mapping.inputs["Rotation"].default_value = (0, 0, radians(layer["angle"]))
        links.new(coord.outputs["Object"], mapping.inputs["Vector"])
        color = nodes.new("ShaderNodeTexImage")
        color.name = color.label = "Warna"
        color.image = bpy.data.images.load(layer["color"], check_existing=True)
        normal = nodes.new("ShaderNodeTexImage")
        normal.name = normal.label = "Normal"
        normal.image = bpy.data.images.load(layer["normal"], check_existing=True)
        normal.image.colorspace_settings.name = "Non-Color"
        for node in (color, normal):
            links.new(mapping.outputs["Vector"], node.inputs["Vector"])
        tint = nodes.new("ShaderNodeRGB")
        tint.name = tint.label = "Tint (dihitung dari kit_target)"
        tint.outputs[0].default_value = (*layer["tint"], 1)
        mix = nodes.new("ShaderNodeMix")
        mix.data_type = "RGBA"
        mix.blend_type = "MULTIPLY"
        mix.inputs[0].default_value = 1.0
        links.new(color.outputs["Color"], mix.inputs[6])
        links.new(tint.outputs[0], mix.inputs[7])
        links.new(mix.outputs[2], bsdf.inputs["Base Color"])
        normal_map = nodes.new("ShaderNodeNormalMap")
        normal_map.inputs["Strength"].default_value = layer["normalScale"]
        links.new(normal.outputs["Color"], normal_map.inputs["Color"])
        links.new(normal_map.outputs["Normal"], bsdf.inputs["Normal"])
        bsdf.inputs["Roughness"].default_value = layer["rough"]
        for i, node in enumerate((coord, mapping, color, normal, tint, mix, normal_map)):
            node.location = (-1100 + 220 * (i % 4), 300 - 300 * (i // 4))
        mat["kit_index"] = layer["index"]
        mat["kit_target"] = list(layer["target"])
        mat["kit_size"] = layer["size"]
        mat["kit_angle"] = float(layer["angle"])
        mat["kit_rough"] = layer["rough"]
        mat["kit_normal"] = layer["normalScale"]
        mat["kit_triplanar"] = layer["triplanar"]
        mat["kit_contrast"] = layer["contrast"]
        bpy.ops.mesh.primitive_plane_add(size=8, location=(-35 + 10 * layer["index"], -14, 0))
        swatch = bpy.context.object
        swatch.name = f"Contoh L{layer['index']} {layer['name']}"
        swatch.data.materials.append(mat)
        for coll in swatch.users_collection:
            coll.objects.unlink(swatch)
        layers_coll.objects.link(swatch)

    # Flora prototypes copied from the Puncak Hijau review scene.
    tree_sources = {f[1] for f in spec["flora"] if f[2] == "tree"}
    rock_sources = {f[1] for f in spec["flora"] if f[2] == "rock"}
    with bpy.data.libraries.load(spec["source"], link=False) as (src, dst):
        dst.collections = [n for n in src.collections if n in tree_sources]
        dst.meshes = [n for n in src.meshes if n in rock_sources]
    flora_coll = bpy.data.collections.new("Kit Flora")
    scene.collection.children.link(flora_coll)
    show_coll = bpy.data.collections.new("Kit Flora | pratinjau")
    scene.collection.children.link(show_coll)
    by_name = {c.name: c for c in bpy.data.collections}
    for i, (kit_name, source, kind, block, smin, smax, sink, spacing) in enumerate(spec["flora"]):
        proto = bpy.data.collections.new("Flora | " + kit_name)
        flora_coll.children.link(proto)
        if kind == "tree":
            for obj in by_name[source].all_objects:
                proto.objects.link(obj)
            bpy.data.collections.remove(by_name[source])
        else:
            obj = bpy.data.objects.new(kit_name, bpy.data.meshes[source])
            proto.objects.link(obj)
        proto["kit_kind"] = kind
        proto["kit_block"] = block
        proto["kit_scale_min"] = smin
        proto["kit_scale_max"] = smax
        proto["kit_sink"] = sink
        proto["kit_spacing"] = spacing
        if kind == "rock":
            proto["kit_tint"] = list(spec.get("rock_tint", ROCK_TINT))
        holder = bpy.data.objects.new("Pratinjau " + kit_name, None)
        holder.instance_type = "COLLECTION"
        holder.instance_collection = proto
        holder.location = (-38 + 7 * i, 6 if kind == "tree" else 0, 0)
        show_coll.objects.link(holder)
    bpy.context.view_layer.layer_collection.children["Kit Flora"].exclude = True

    # Preview: ground plane, sun + sky, the kit row.
    bpy.ops.mesh.primitive_plane_add(size=140, location=(0, 0, -0.02))
    ground = bpy.context.object
    ground.name = "Lantai pratinjau"
    gm = bpy.data.materials.new("Lantai pratinjau")
    gm.use_nodes = True
    next(n for n in gm.node_tree.nodes if n.type == "BSDF_PRINCIPLED").inputs["Base Color"].default_value = (.06, .07, .05, 1)
    ground.data.materials.append(gm)
    sun_data = bpy.data.lights.new("Matahari", "SUN")
    sun_data.energy = 4.0
    sun_data.color = (1.0, 0.96, 0.9)
    sun = bpy.data.objects.new("Matahari", sun_data)
    sun.rotation_euler = (radians(42), radians(8), radians(35))
    scene.collection.objects.link(sun)
    world = bpy.data.worlds.new("Langit")
    scene.world = world
    world.use_nodes = True
    sky = world.node_tree.nodes.new("ShaderNodeTexSky")
    try:
        sky.sky_type = "MULTIPLE_SCATTERING"
    except TypeError:
        pass
    if hasattr(sky, "sun_disc"):
        sky.sun_disc = False
    background = next(n for n in world.node_tree.nodes if n.type == "BACKGROUND")
    world.node_tree.links.new(sky.outputs[0], background.inputs[0])
    background.inputs[1].default_value = 0.35
    cam_data = bpy.data.cameras.new("Kamera kit")
    cam_data.clip_start = 0.1
    cam_data.lens = 24
    cam = bpy.data.objects.new("Kamera kit", cam_data)
    cam.location = (0, -66, 38)
    cam.rotation_euler = (radians(62), 0, 0)
    scene.collection.objects.link(cam)
    scene.camera = cam
    try:
        scene.render.engine = "BLENDER_EEVEE"
    except TypeError:
        scene.render.engine = "BLENDER_EEVEE_NEXT"
    scene.eevee.taa_render_samples = 32
    if hasattr(scene.eevee, "use_raytracing"):
        scene.eevee.use_raytracing = True
    try:
        scene.view_settings.view_transform = "Khronos PBR Neutral"
    except TypeError:
        scene.view_settings.view_transform = "AgX"
    scene.render.resolution_x, scene.render.resolution_y = 960, 540
    scene.render.filepath = spec["preview"]
    bpy.ops.wm.save_as_mainfile(filepath=spec["blend"], relative_remap=True)
    bpy.ops.render.render(write_still=True)


def blender_export(manifest_path, out_dir):
    import bpy
    import numpy as np
    sys.path.insert(0, str(Path(__file__).resolve().parent))
    import export_puncak_flora as flora_tools
    out_dir = Path(out_dir)
    flora_tools.TEXTURES = out_dir / "Flora"
    flora_tools.TEXTURES.mkdir(parents=True, exist_ok=True)
    for stale in flora_tools.TEXTURES.glob("*.png"):
        stale.unlink()

    # Evaluate the prototypes (their collection is excluded from the view layer for the preview).
    bpy.context.view_layer.layer_collection.children["Kit Flora"].exclude = False
    bpy.context.view_layer.update()
    layers, sources = [], {}
    for mat in bpy.data.materials:
        if "kit_index" not in mat:
            continue
        nodes = mat.node_tree.nodes
        color, normal = nodes.get("Warna"), nodes.get("Normal")
        if color is None or normal is None or color.image is None or normal.image is None:
            raise RuntimeError(f"{mat.name}: image nodes 'Warna' and 'Normal' are required")
        name = re.sub(r"^L\d+\s*", "", mat.name)
        index = int(mat["kit_index"])
        sources[str(index)] = bpy.path.abspath(color.image.filepath)
        layers.append({"index": index, "name": name,
                       "color": bpy.path.abspath(color.image.filepath),
                       "normal": bpy.path.abspath(normal.image.filepath),
                       "size": float(mat["kit_size"]), "angle": float(mat["kit_angle"]),
                       "target": [float(v) for v in mat["kit_target"]], "rough": float(mat["kit_rough"]),
                       "normalScale": float(mat["kit_normal"]), "triplanar": int(mat["kit_triplanar"]),
                       "contrast": float(mat.get("kit_contrast", 1.0))})
    layers.sort(key=lambda l: l["index"])
    if [l["index"] for l in layers] != list(range(8)):
        raise RuntimeError("The kit needs exactly 8 layers, kit_index 0..7")

    flora = []
    root = bpy.data.collections["Kit Flora"]
    with (out_dir / "FloraKit.bytes").open("wb") as stream:
        protos = sorted(root.children, key=lambda c: c.name)
        stream.write(b"FKT1" + struct.pack("<I", len(protos)))
        for proto in protos:
            name = proto.name.split("|", 1)[-1].strip()
            parts = []
            for obj in sorted(proto.all_objects, key=lambda o: o.name):
                if obj.type != "MESH":
                    continue
                if proto["kit_kind"] == "rock":
                    mesh = flora_tools.decimated(obj.data, flora_tools.ROCK_TRIS)
                    mats, kind = list(obj.data.materials), "rock"
                else:
                    mesh, mats, kind = flora_tools.prototype_mesh(obj.name, obj)
                mesh.transform(obj.matrix_world)
                new_parts = flora_tools.mesh_parts(mesh, mats, kind)
                if "kit_tint" in proto:
                    for info, _, _ in new_parts:
                        info["color"] = tuple(float(c) * float(t) for c, t in zip(info["color"][:3], proto["kit_tint"])) + (1.0,)
                parts += new_parts
            flora_tools.wstr(stream, name)
            stream.write(struct.pack("<I", len(parts)))
            tris = 0
            for info, vertices, indices in parts:
                flora_tools.wstr(stream, info["texture"])
                stream.write(struct.pack("<4fIf2I", *info["color"], info["flags"], info["smoothness"],
                                         len(vertices), len(indices)))
                stream.write(vertices.tobytes())
                stream.write(indices.tobytes())
                tris += len(indices) // 3
            flora.append({"name": name, "kind": proto["kit_kind"], "block": float(proto["kit_block"]),
                          "scaleMin": float(proto["kit_scale_min"]), "scaleMax": float(proto["kit_scale_max"]),
                          "sink": float(proto["kit_sink"]), "spacing": float(proto["kit_spacing"]),
                          "triangles": tris})
    Path(manifest_path).write_text(json.dumps({"layers": layers, "flora": flora, "sources": sources}, indent=1),
                                   encoding="utf-8")


if __name__ == "__main__":
    if "--" in sys.argv:  # inside Blender
        args = sys.argv[sys.argv.index("--") + 1:]
        if args[0] == "build":
            blender_build(args[1])
        elif args[0] == "export":
            blender_export(args[1], args[2])
    elif len(sys.argv) > 1 and sys.argv[1] == "build":
        build()
    elif len(sys.argv) > 1 and sys.argv[1] == "export":
        export()
    else:
        raise SystemExit(__doc__)
