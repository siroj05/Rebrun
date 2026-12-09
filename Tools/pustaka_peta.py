"""Blender asset library for building Rebrun maps in Blender: blender-assets/peta/pustaka/.

  "C:/Program Files/Blender Foundation/Blender 5.2/blender.exe" -b --python Tools/pustaka_peta.py

Collects everything a hand-built map needs in one folder, marked as Blender assets (Asset Browser):
  Lapisan   8 ground layers (version 1, as in the game kit) + version 0 archive, each a material, plus one
            terrain material "Tanah Peta | 8 lapisan" that blends them by vertex groups (weight paint),
            turns slopes over ~21 deg into cliff rock and mottles the grass like the game shader.
  Pohon     Spruce A/B/C/F, Alder B/C (collections, pivot at the base).
  Batu      Batu 0-4 with the game's warm grey tint.
  Gameplay  Iron deposit, start markers 1-4 (36 m clear ring).
  Cahaya    Sun + sky calibrated so the layers look like the game (sun 4.5, sky 0.05, AgX, exposure -0.2).
  Template  "Template Peta 512": 512 m terrain on the 2 m game grid with the layer vertex groups, sun, RTS camera.
Sources: blender-assets/peta/kit/kit-peta.blend (layers, flora), blender-assets/enviroment/
mineral-iron-experimental/iron-deposit-konsep.blend (deposit). Textures are copied to pustaka/tekstur and
linked relatively, so the folder can be moved as a whole.
Layer colours are re-calibrated for Blender's light (the kit tints are calibrated for Unity, which renders
about 2x brighter): each layer swatch is rendered and its tint corrected until the average sRGB matches
the colour measured in the game (TARGET_SRGB).
"""
import json
import math
import shutil
import uuid
from pathlib import Path

import bpy

GAME = Path(__file__).resolve().parents[2]
KIT_BLEND = GAME / "blender-assets/peta/kit/kit-peta.blend"
DEPOSIT_BLEND = GAME / "blender-assets/enviroment/mineral-iron-experimental/iron-deposit-konsep.blend"
OUT = GAME / "blender-assets/peta/pustaka"
BLEND = OUT / "pustaka-peta.blend"
TEX = OUT / "tekstur"
WORK = OUT / "_kalibrasi"

# Average sRGB of each layer in the game (Unity, RTS camera at ~120 m), measured 2026-12-09 on the map
# "kalibrasi" (L0-L4, L7) or estimated from the kit target with the same light model (L5, L6).
TARGET_SRGB = {0: (44, 63, 24), 1: (40, 57, 24), 2: (70, 80, 30), 3: (125, 108, 78), 4: (166, 155, 124),
               5: (150, 137, 110), 6: (140, 132, 110), 7: (48, 49, 28)}
ROCK_TINT = (0.35, 0.55, 0.69)
# Average linear colour of each layer photo (from the game kit, Assets/Resources/MapKit/Layers.json "mean").
PHOTO_MEAN = {l["index"]: l["mean"] for l in json.loads(
    (GAME / "experimental/Assets/Resources/MapKit/Layers.json").read_text(encoding="utf-8"))["layers"]}
TEAM_COLORS = [(0.05, 0.22, 1.0), (1.0, 0.05, 0.03), (0.05, 0.65, 0.8), (1.0, 0.35, 0.02)]
START_CLEAR = 36.0
CATALOGS = {"Lapisan": "Peta/Lapisan", "Arsip": "Peta/Lapisan/Arsip versi 0", "Pohon": "Peta/Pohon",
            "Batu": "Peta/Batu", "Gameplay": "Peta/Gameplay", "Cahaya": "Peta/Cahaya", "Template": "Peta/Template"}


def srgb_to_lin(c):
    c = c / 255.0
    return c / 12.92 if c <= 0.04045 else ((c + 0.055) / 1.055) ** 2.4


def lin_to_srgb(c):
    c = max(0.0, min(1.0, c))
    return 255 * (c * 12.92 if c <= 0.0031308 else 1.055 * c ** (1 / 2.4) - 0.055)


def sock(sockets, name):
    for s in sockets:
        if s.enabled and (s.name == name or s.identifier == name):
            return s
    raise KeyError(name)


# ------------------------------------------------------------------ scene, light, catalogs

def fresh_scene():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    scene = bpy.context.scene
    scene.render.engine = "BLENDER_EEVEE"
    scene.eevee.taa_render_samples = 16
    scene.view_settings.view_transform = "AgX"
    try:
        scene.view_settings.look = "AgX - Medium High Contrast"
    except TypeError:
        pass
    scene.view_settings.exposure = -0.2
    scene.unit_settings.system = "METRIC"
    return scene


def make_light(scene):
    world = bpy.data.worlds.new("Langit Peta")
    world.use_nodes = True
    nodes = world.node_tree.nodes
    sky = nodes.new("ShaderNodeTexSky")
    try:
        sky.sky_type = "MULTIPLE_SCATTERING"
    except TypeError:
        pass
    if hasattr(sky, "sun_disc"):
        sky.sun_disc = False
    sky.sun_elevation = math.radians(50)
    bg = next(n for n in nodes if n.type == "BACKGROUND")
    world.node_tree.links.new(sky.outputs[0], bg.inputs[0])
    bg.inputs["Strength"].default_value = 0.05   # Blender 5.2 sky is far brighter than a 4.5 sun
    world["catatan"] = "Matahari Peta 4.5 + langit 0.05, AgX Medium High Contrast, exposure -0.2"
    scene.world = world
    sun_data = bpy.data.lights.new("Matahari Peta", "SUN")
    sun_data.energy = 4.5
    sun_data.color = (1.0, 0.96, 0.9)
    sun_data.angle = math.radians(1.5)
    sun = bpy.data.objects.new("Matahari Peta", sun_data)
    sun.rotation_euler = (math.radians(40), math.radians(10), math.radians(-35))
    scene.collection.objects.link(sun)   # the calibration renders need the sun; unlinked before saving
    return world, sun


def write_catalogs():
    ids = {k: str(uuid.uuid5(uuid.NAMESPACE_URL, "rebrun-pustaka-peta/" + v)) for k, v in CATALOGS.items()}
    lines = ["# Blender asset catalogs (pustaka peta Rebrun)", "VERSION 1", ""]
    seen = set()
    for key, path in CATALOGS.items():
        parts = path.split("/")
        for i in range(1, len(parts)):      # parent catalogs
            parent = "/".join(parts[:i])
            if parent not in seen and parent not in CATALOGS.values():
                lines.append(f"{uuid.uuid5(uuid.NAMESPACE_URL, 'rebrun-pustaka-peta/' + parent)}:{parent}:{parent.replace('/', '-')}")
                seen.add(parent)
        lines.append(f"{ids[key]}:{path}:{path.replace('/', '-')}")
        seen.add(path)
    (OUT / "blender_assets.cats.txt").write_text("\n".join(lines) + "\n", encoding="utf-8")
    return ids


def mark(idblock, catalog_ids, catalog, description, tags=()):
    idblock.asset_mark()
    idblock.asset_data.catalog_id = catalog_ids[catalog]
    idblock.asset_data.description = description
    for t in tags:
        idblock.asset_data.tags.new(t, skip_if_exists=True)


# ------------------------------------------------------------------ append sources

def append(path, kind, names):
    with bpy.data.libraries.load(str(path), link=False) as (src, dst):
        setattr(dst, kind, [n for n in getattr(src, kind) if names(n)])
    return getattr(dst, kind)


LAYER_IMAGES = set()


def copy_images():
    """Copy every external image into pustaka/tekstur/<group> and point to it relatively."""
    for img in bpy.data.images:
        if img.source != "FILE" or not img.filepath or img.packed_file:
            continue
        src = Path(bpy.path.abspath(img.filepath, library=img.library))
        if not src.is_file():
            same = list(TEX.glob("*/" + Path(img.filepath).name))
            if same:
                img.filepath = str(same[0])
                continue
            print("MISSING", img.name, src)
            continue
        sub = "lapisan" if img in LAYER_IMAGES else "flora"
        dest_dir = TEX / sub
        dest_dir.mkdir(parents=True, exist_ok=True)
        dest = dest_dir / src.name
        if not dest.exists():
            shutil.copy2(src, dest)
        img.filepath = str(dest)


# ------------------------------------------------------------------ layer materials

def layer_material(src_mat, name, tint, index):
    """Single-layer material: kit photo x Blender-calibrated tint, kit normal, roughness."""
    mat = src_mat.copy()
    mat.name = name
    for k in list(mat.keys()):
        if k.startswith("kit_") and k not in ("kit_index", "kit_target", "kit_size", "kit_angle", "kit_rough",
                                              "kit_normal", "kit_triplanar", "kit_contrast"):
            del mat[k]
    if "kit_index" in mat:
        mat["peta_index"] = int(mat["kit_index"])
        del mat["kit_index"]          # keep the library out of the game kit export
    rgb = next(n for n in mat.node_tree.nodes if n.type == "RGB")
    rgb.label = "Tint (kalibrasi Blender)"
    rgb.outputs[0].default_value = (*tint, 1)
    mat["peta_tint_blender"] = list(tint)
    return mat


def calibrate(scene, materials):
    """Render each layer on an ortho swatch and correct its tint toward TARGET_SRGB (3 passes)."""
    WORK.mkdir(parents=True, exist_ok=True)
    bpy.ops.mesh.primitive_plane_add(size=40)
    swatch = bpy.context.object
    cam_data = bpy.data.cameras.new("kal")
    cam_data.type = "ORTHO"
    cam_data.ortho_scale = 30
    cam = bpy.data.objects.new("kal", cam_data)
    cam.location = (0, 0, 50)
    scene.collection.objects.link(cam)
    scene.camera = cam
    scene.render.resolution_x = scene.render.resolution_y = 96
    for index, mat in materials.items():
        swatch.data.materials.clear()
        swatch.data.materials.append(mat)
        rgb = next(n for n in mat.node_tree.nodes if n.type == "RGB")
        target = [srgb_to_lin(v) for v in TARGET_SRGB[index]]
        # start where the average albedo equals the target (Blender's light keeps 18% grey near mid grey)
        mean = PHOTO_MEAN[index]
        rgb.outputs[0].default_value = (*[t / max(m, 1e-4) for t, m in zip(target, mean)], 1)
        last = 7
        for step in range(last + 1):
            path = WORK / f"L{index}-{step}.png"
            scene.render.filepath = str(path)
            bpy.ops.render.render(write_still=True)
            img = bpy.data.images.load(str(path))
            px = list(img.pixels)
            n = len(px) // 4
            mean = [sum(px[c::4]) / n for c in range(3)]   # loaded PNG pixels are sRGB 0..1 floats
            bpy.data.images.remove(img)
            got = [srgb_to_lin(m * 255) for m in mean]
            tint = list(rgb.outputs[0].default_value)[:3]
            print(f"KAL L{index} pass {step}: sRGB {[round(m * 255) for m in mean]} target {TARGET_SRGB[index]}")
            if step == last:
                break
            # damped and clamped: very dark greens under AgX overshoot with a full correction
            tint = [max(1e-4, t * min(2.0, max(0.5, (max(tt, 2e-3) / max(g, 2e-3)) ** 0.7)))
                    for t, tt, g in zip(tint, target, got)]
            rgb.outputs[0].default_value = (*tint, 1)
        mat["peta_tint_blender"] = list(rgb.outputs[0].default_value)[:3]
    bpy.data.objects.remove(swatch)
    bpy.data.objects.remove(cam)
    shutil.rmtree(WORK, ignore_errors=True)


def terrain_material(layers):
    """Blend the 8 layer materials by attributes lap0..lap7 (from vertex groups), cliffs on slopes."""
    mat = bpy.data.materials.new("Tanah Peta | 8 lapisan")
    mat.use_nodes = True
    nt = mat.node_tree
    nodes, links = nt.nodes, nt.links
    nodes.clear()
    out = nodes.new("ShaderNodeOutputMaterial")
    out.location = (2600, 0)
    bsdf = nodes.new("ShaderNodeBsdfPrincipled")
    bsdf.location = (2300, 0)
    links.new(bsdf.outputs[0], out.inputs[0])
    geo = nodes.new("ShaderNodeNewGeometry")
    geo.location = (-1600, 600)
    # world-space position for tiling (same as the game: textures tile in world metres)
    pos = sock(geo.outputs, "Position")
    sep = nodes.new("ShaderNodeSeparateXYZ")
    sep.location = (-1400, 800)
    links.new(sock(geo.outputs, "Normal"), sep.inputs[0])
    steep = nodes.new("ShaderNodeMapRange")       # 1 where normal.z < 0.85, 0 above 0.93 (game _Cliff)
    steep.location = (-1200, 800)
    links.new(sep.outputs[2], steep.inputs[0])
    steep.inputs[1].default_value, steep.inputs[2].default_value = 0.93, 0.85
    steep.label = "Lereng -> batu tebing"

    weights, colors, normals, roughs = [], [], [], []
    for i, src in sorted(layers.items()):
        y = 400 - 420 * i
        attr = nodes.new("ShaderNodeAttribute")
        attr.attribute_name = f"lap{i}"
        attr.location = (-1200, y)
        w = sock(attr.outputs, "Fac")
        # cliffs: w_i * (1 - steep), layer 6 gets + steep
        inv = nodes.new("ShaderNodeMath")
        inv.operation = "SUBTRACT"
        inv.inputs[0].default_value = 1.0
        links.new(steep.outputs[0], inv.inputs[1])
        inv.location = (-1000, y + 120)
        wm = nodes.new("ShaderNodeMath")
        wm.operation = "MULTIPLY"
        links.new(w, wm.inputs[0])
        links.new(inv.outputs[0], wm.inputs[1])
        wm.location = (-850, y)
        w = wm.outputs[0]
        if i == 6:
            add = nodes.new("ShaderNodeMath")
            add.operation = "ADD"
            links.new(w, add.inputs[0])
            links.new(steep.outputs[0], add.inputs[1])
            add.location = (-700, y)
            w = add.outputs[0]
        weights.append(w)
        # layer sampling copied from the single-layer material, but in world space
        sn = src.node_tree.nodes
        mapping = nodes.new("ShaderNodeMapping")
        mapping.location = (-700, y - 150)
        mapping.inputs["Scale"].default_value = (1 / src["kit_size"],) * 3
        mapping.inputs["Rotation"].default_value = (0, 0, math.radians(src["kit_angle"]))
        links.new(pos, mapping.inputs["Vector"])
        cimg = nodes.new("ShaderNodeTexImage")
        cimg.image = sn["Warna"].image
        cimg.location = (-500, y)
        nimg = nodes.new("ShaderNodeTexImage")
        nimg.image = sn["Normal"].image
        nimg.location = (-500, y - 280)
        if src["kit_triplanar"]:
            cimg.projection = nimg.projection = "BOX"
            cimg.projection_blend = nimg.projection_blend = 0.3
        for img_node in (cimg, nimg):
            links.new(mapping.outputs[0], img_node.inputs[0])
        tint = nodes.new("ShaderNodeRGB")
        tint.outputs[0].default_value = (*src["peta_tint_blender"], 1)
        tint.label = f"Tint L{i}"
        tint.location = (-250, y + 120)
        mul = nodes.new("ShaderNodeMix")
        mul.data_type, mul.blend_type = "RGBA", "MULTIPLY"
        mul.inputs[0].default_value = 1.0
        links.new(cimg.outputs[0], mul.inputs[6])
        links.new(tint.outputs[0], mul.inputs[7])
        mul.location = (-50, y)
        colors.append(mul.outputs[2])
        nmap = nodes.new("ShaderNodeNormalMap")
        nmap.inputs["Strength"].default_value = src["kit_normal"]
        links.new(nimg.outputs[0], nmap.inputs["Color"])
        nmap.location = (-250, y - 280)
        normals.append(nmap.outputs[0])
        roughs.append(src["kit_rough"])

    def weighted_sum(items, scalar=False, x=300):
        acc = None
        for k, (w, v) in enumerate(zip(weights, items)):
            if scalar:
                m = nodes.new("ShaderNodeMath")
                m.operation = "MULTIPLY"
                links.new(w, m.inputs[0])
                m.inputs[1].default_value = v
            else:
                m = nodes.new("ShaderNodeVectorMath")
                m.operation = "SCALE"
                links.new(v, m.inputs[0])
                links.new(w, sock(m.inputs, "Scale"))
            m.location = (x, 400 - 420 * k)
            if acc is None:
                acc = m.outputs[0]
            else:
                a = nodes.new("ShaderNodeMath" if scalar else "ShaderNodeVectorMath")
                a.operation = "ADD"
                links.new(acc, a.inputs[0])
                links.new(m.outputs[0], a.inputs[1])
                a.location = (x + 200, 400 - 420 * k)
                acc = a.outputs[0]
        return acc

    total = weighted_sum([1.0] * 8, scalar=True, x=300)
    safe = nodes.new("ShaderNodeMath")
    safe.operation = "MAXIMUM"
    links.new(total, safe.inputs[0])
    safe.inputs[1].default_value = 1e-4
    safe.location = (800, 900)
    color_sum = weighted_sum(colors, x=900)
    color = nodes.new("ShaderNodeVectorMath")
    color.operation = "DIVIDE"
    links.new(color_sum, color.inputs[0])
    comb = nodes.new("ShaderNodeCombineXYZ")
    for c in range(3):
        links.new(safe.outputs[0], comb.inputs[c])
    links.new(comb.outputs[0], color.inputs[1])
    color.location = (1500, 300)
    comb.location = (1300, 900)

    # grass mottle (layers 0-2), like the game shader: darker lush and lighter dry blotches
    grass = nodes.new("ShaderNodeMath")
    grass.operation = "ADD"
    links.new(weights[0], grass.inputs[0])
    links.new(weights[1], grass.inputs[1])
    grass2 = nodes.new("ShaderNodeMath")
    grass2.operation = "ADD"
    links.new(grass.outputs[0], grass2.inputs[0])
    links.new(weights[2], grass2.inputs[1])
    gdiv = nodes.new("ShaderNodeMath")
    gdiv.operation = "DIVIDE"
    links.new(grass2.outputs[0], gdiv.inputs[0])
    links.new(safe.outputs[0], gdiv.inputs[1])
    for k, n in enumerate((grass, grass2, gdiv)):
        n.location = (1300 + 150 * k, 1200)
    noise = nodes.new("ShaderNodeTexNoise")
    noise.inputs["Scale"].default_value = 0.034 * 2
    noise.inputs["Detail"].default_value = 3
    links.new(pos, noise.inputs["Vector"])
    noise.location = (1300, 1500)
    ramp = nodes.new("ShaderNodeValToRGB")
    els = ramp.color_ramp.elements
    els[0].position, els[0].color = 0.40, (0.62, 0.70, 0.72, 1)
    els[1].position, els[1].color = 0.60, (1.18, 1.10, 0.90, 1)
    links.new(sock(noise.outputs, "Fac"), ramp.inputs[0])
    ramp.location = (1500, 1500)
    mot = nodes.new("ShaderNodeMix")
    mot.data_type, mot.blend_type = "RGBA", "MULTIPLY"
    links.new(gdiv.outputs[0], mot.inputs[0])
    links.new(color.outputs[0], mot.inputs[6])
    links.new(ramp.outputs[0], mot.inputs[7])
    mot.location = (1900, 300)
    mot.label = "Belang rumput (seperti shader game)"
    links.new(mot.outputs[2], sock(bsdf.inputs, "Base Color"))

    normal_sum = weighted_sum(normals, x=900 + 0)
    nnorm = nodes.new("ShaderNodeVectorMath")
    nnorm.operation = "NORMALIZE"
    links.new(normal_sum, nnorm.inputs[0])
    nnorm.location = (1900, -300)
    links.new(nnorm.outputs[0], sock(bsdf.inputs, "Normal"))
    rough_sum = weighted_sum(roughs, scalar=True, x=1500)
    rdiv = nodes.new("ShaderNodeMath")
    rdiv.operation = "DIVIDE"
    links.new(rough_sum, rdiv.inputs[0])
    links.new(safe.outputs[0], rdiv.inputs[1])
    rdiv.location = (2000, -600)
    links.new(rdiv.outputs[0], sock(bsdf.inputs, "Roughness"))
    mat["catatan"] = ("Bobot dari atribut lap0..lap7 (modifier 'Lapisan ke atribut' membaca vertex group). "
                      "Lereng > ~21 derajat otomatis jadi L6 Batu tebing, seperti di game.")
    return mat


def layer_attributes_group(names):
    """Geometry nodes: vertex group 'L<i> ...' -> point attribute 'lap<i>' for the terrain material."""
    ng = bpy.data.node_groups.new("Lapisan ke atribut", "GeometryNodeTree")
    ng.interface.new_socket("Geometry", in_out="INPUT", socket_type="NodeSocketGeometry")
    ng.interface.new_socket("Geometry", in_out="OUTPUT", socket_type="NodeSocketGeometry")
    gin = ng.nodes.new("NodeGroupInput")
    gout = ng.nodes.new("NodeGroupOutput")
    geom = gin.outputs[0]
    for i, name in enumerate(names):
        read = ng.nodes.new("GeometryNodeInputNamedAttribute")
        read.data_type = "FLOAT"
        sock(read.inputs, "Name").default_value = name
        read.location = (200 * i, -250)
        store = ng.nodes.new("GeometryNodeStoreNamedAttribute")
        store.data_type = "FLOAT"
        store.domain = "POINT"
        sock(store.inputs, "Name").default_value = f"lap{i}"
        ng.links.new(geom, store.inputs[0])
        ng.links.new(sock(read.outputs, "Attribute"), sock(store.inputs, "Value"))
        store.location = (200 * i, 0)
        geom = store.outputs[0]
    ng.links.new(geom, gout.inputs[0])
    gout.location = (200 * len(names), 0)
    return ng


# ------------------------------------------------------------------ gameplay markers

def start_marker(i, coll):
    mat = bpy.data.materials.new(f"Penanda Start {i + 1}")
    mat.use_nodes = True
    p = next(n for n in mat.node_tree.nodes if n.type == "BSDF_PRINCIPLED")
    sock(p.inputs, "Base Color").default_value = (*TEAM_COLORS[i], 1)
    sock(p.inputs, "Emission Color").default_value = (*TEAM_COLORS[i], 1)
    sock(p.inputs, "Emission Strength").default_value = 0.6
    root = bpy.data.objects.new(f"Start {i + 1}", None)
    root.empty_display_type = "SINGLE_ARROW"
    root.empty_display_size = 8
    root["peta_start"] = i + 1
    root["catatan"] = f"Start tim {i}. Genap = aliansi barat. Area {START_CLEAR:.0f} m dijaga bebas pohon dan rata."
    coll.objects.link(root)
    bpy.ops.mesh.primitive_torus_add(major_radius=START_CLEAR, minor_radius=0.6, major_segments=96, minor_segments=8)
    ring = bpy.context.object
    ring.name = f"Start {i + 1} | cincin {START_CLEAR:.0f} m"
    bpy.ops.mesh.primitive_cylinder_add(radius=0.5, depth=10, location=(0, 0, 5))
    pole = bpy.context.object
    pole.name = f"Start {i + 1} | tiang"
    for o in (ring, pole):
        o.data.materials.append(mat)
        for c in o.users_collection:
            c.objects.unlink(o)
        coll.objects.link(o)
        o.parent = root
    return root


# ------------------------------------------------------------------ template terrain

def template_terrain(coll, mat, group, size=512):
    bpy.ops.mesh.primitive_grid_add(x_subdivisions=size // 2, y_subdivisions=size // 2, size=size)
    terrain = bpy.context.object
    terrain.name = f"Tanah Peta {size} m"
    for c in terrain.users_collection:
        c.objects.unlink(terrain)
    coll.objects.link(terrain)
    terrain.location.z = 20.0
    terrain.data.materials.append(mat)
    names = []
    for i in range(8):
        vg = terrain.vertex_groups.new(name=LAYER_NAMES[i])
        names.append(vg.name)
        if i == 0:
            vg.add(list(range(len(terrain.data.vertices))), 1.0, "REPLACE")
    mod = terrain.modifiers.new("Lapisan ke atribut", "NODES")
    mod.node_group = group
    terrain["catatan"] = (f"Grid 2 m seperti peta game, {size} x {size} m, tinggi dasar 20 m. Bentuk tanah: Sculpt. "
                          "Cat lapisan: Weight Paint per vertex group L0..L7.")
    for poly in terrain.data.polygons:
        poly.use_smooth = True
    return terrain


LAYER_NAMES = {}


def build():
    OUT.mkdir(parents=True, exist_ok=True)
    shutil.rmtree(TEX, ignore_errors=True)     # copies are remade from the sources every build
    scene = fresh_scene()
    catalog_ids = write_catalogs()
    world, sun = make_light(scene)

    # layers (version 1 + archive version 0) from the kit
    kit_mats = append(KIT_BLEND, "materials", lambda n: n.startswith(("L", "Arsip L")) and n[1:2].isdigit() or n.startswith("Arsip L"))
    by_index, archive = {}, {}
    for m in kit_mats:
        if m.name.startswith("Arsip"):
            archive[int(m.get("kit_arsip_index", m.name.split()[1][1:]))] = m
        elif "kit_index" in m:
            by_index[int(m["kit_index"])] = m
    lib_layers = {}
    for i, src in sorted(by_index.items()):
        name = src.name[len(f"L{i} "):]
        LAYER_NAMES[i] = f"L{i} {name}"
        lib_layers[i] = layer_material(src, f"Peta | L{i} {name}",
                                       list(next(n for n in src.node_tree.nodes if n.type == "RGB").outputs[0].default_value)[:3], i)
    calibrate(scene, lib_layers)
    for i, m in lib_layers.items():
        mark(m, catalog_ids, "Lapisan", f"Lapisan {i} kit peta game, warna dikalibrasi ke cahaya Pustaka Peta.",
             ("lapisan", "tanah"))
    arch_layers = {}
    for i, src in sorted(archive.items()):
        name = src.name.replace("Arsip ", "")
        m = layer_material(src, f"Peta | Arsip {name}", list(next(n for n in src.node_tree.nodes if n.type == "RGB").outputs[0].default_value)[:3], i)
        m["catatan"] = "Versi 0 sebelum 2026-12-09. Tint masih kalibrasi Unity (terlihat lebih gelap di Blender)."
        mark(m, catalog_ids, "Arsip", "Versi lama lapisan (arsip).", ("arsip",))
        arch_layers[i] = m
    for m in kit_mats:
        bpy.data.materials.remove(m)
    for m in list(lib_layers.values()) + list(arch_layers.values()):
        for n in m.node_tree.nodes:
            if n.type == "TEX_IMAGE" and n.image:
                LAYER_IMAGES.add(n.image)

    terrain_mat = terrain_material(lib_layers)
    mark(terrain_mat, catalog_ids, "Lapisan", "Material tanah peta: 8 lapisan dicampur lewat vertex group, "
         "lereng otomatis jadi batu tebing.", ("tanah", "terrain"))
    group = layer_attributes_group([LAYER_NAMES[i] for i in range(8)])
    mark(group, catalog_ids, "Lapisan", "Modifier geometry nodes: vertex group L0..L7 -> atribut lap0..lap7.")

    # flora
    flora = append(KIT_BLEND, "collections", lambda n: n.startswith("Flora | "))
    rock_mats = set()
    for c in flora:
        kind = c.get("kit_kind", "tree")
        c.name = c.name.replace("Flora | ", ("Pohon | " if kind == "tree" else "Batu | "))
        for o in c.all_objects:
            if kind == "rock":
                for slot in o.material_slots:
                    if slot.material:
                        rock_mats.add(slot.material)
        desc = (f"{'Pohon' if kind == 'tree' else 'Batu'} kit peta. Menghalangi unit {c.get('kit_block', 0)} m, "
                f"skala {c.get('kit_scale_min')}-{c.get('kit_scale_max')}, jarak antar {c.get('kit_spacing')} m, "
                f"benam {c.get('kit_sink')} m.")
        mark(c, catalog_ids, "Pohon" if kind == "tree" else "Batu", desc, (kind,))
    for mat in rock_mats:   # bake the game's rock tint into the Blender material
        nodes, links = mat.node_tree.nodes, mat.node_tree.links
        bsdf = next(n for n in nodes if n.type == "BSDF_PRINCIPLED")
        base = sock(bsdf.inputs, "Base Color")
        if base.is_linked and not any(n.label == "Tint batu game" for n in nodes):
            src = base.links[0].from_socket
            mul = nodes.new("ShaderNodeMix")
            mul.data_type, mul.blend_type = "RGBA", "MULTIPLY"
            mul.inputs[0].default_value = 1.0
            mul.label = "Tint batu game"
            links.new(src, mul.inputs[6])
            mul.inputs[7].default_value = (*ROCK_TINT, 1)
            links.new(mul.outputs[2], base)
            mul.location = (bsdf.location.x - 200, bsdf.location.y + 200)

    # iron deposit
    dep = append(DEPOSIT_BLEND, "collections", lambda n: n == "MINERAL IRON")
    for c in dep:
        c.name = "Deposit Besi"
        c["catatan"] = "Deposit besi (singkapan bijih + tanah oksida). Pusat di titik asal. Lereng <= 8 derajat dalam 8 m."
        mark(c, catalog_ids, "Gameplay", "Deposit besi: ekstraktor menempel di sini.", ("deposit", "besi"))

    starts = bpy.data.collections.new("Penanda Start")
    roots = []
    for i in range(4):
        sub = bpy.data.collections.new(f"Start {i + 1}")
        starts.children.link(sub)
        roots.append(start_marker(i, sub))
        mark(sub, catalog_ids, "Gameplay", f"Penanda start {i + 1} (cincin {START_CLEAR:.0f} m area bebas).", ("start",))

    mark(world, catalog_ids, "Cahaya", "Langit peta: Sky multiple scattering, kekuatan 0.05, tanpa piringan matahari.")
    sun_coll = bpy.data.collections.new("Cahaya Peta")
    sun_coll.objects.link(sun)
    mark(sun_coll, catalog_ids, "Cahaya", "Matahari peta 4.5, sedikit hangat. Pakai bersama Langit Peta, AgX, exposure -0.2.")

    # template scene
    tmpl = bpy.data.collections.new("Template Peta 512")
    scene.collection.children.link(tmpl)
    terrain = template_terrain(tmpl, terrain_mat, group)
    tmpl.objects.link(sun)
    scene.collection.objects.unlink(sun)
    cam_data = bpy.data.cameras.new("Kamera RTS")
    cam_data.clip_start, cam_data.clip_end = 0.1, 3000
    cam = bpy.data.objects.new("Kamera RTS", cam_data)
    cam.location = (0, -260, 300)
    cam.rotation_euler = (math.radians(42), 0, 0)
    tmpl.objects.link(cam)
    scene.camera = cam
    mark(tmpl, catalog_ids, "Template", "Peta kosong 512 m: tanah grid 2 m dengan vertex group lapisan, matahari, kamera RTS.",
         ("template",))

    # showcase collection (not an asset) for the overview render
    show = bpy.data.collections.new("Pratinjau Pustaka")
    scene.collection.children.link(show)
    for c in flora + dep + [starts]:
        scene.collection.children.link(c)
        bpy.context.view_layer.layer_collection.children[c.name].exclude = True
    return scene, terrain, flora, dep, roots, show, tmpl


def paint_showcase(terrain, flora, dep, roots, show):
    """A small painted demo on the template terrain so the render shows every asset together."""
    me = terrain.data
    vgs = terrain.vertex_groups
    import random
    rnd = random.Random(4)

    def ground(x, y):
        hill = 18 * max(0.0, 1 - math.hypot(x + 20, y - 150) / 90) ** 2
        return hill + 1.5 * math.sin(x / 37) * math.cos(y / 29)

    for v in me.vertices:
        x, y = v.co.x, v.co.y
        sand = max(0.0, 1 - math.hypot(x - 60, y + 20) / 45) + max(0.0, 1 - math.hypot(x + 80, y - 60) / 30)
        road = max(0.0, 1 - abs(y - 0.35 * x) / 6) if -200 < x < 200 else 0
        dry = max(0.0, 1 - math.hypot(x + 120, y + 110) / 70)
        forest = max(0.0, 1 - math.hypot(x - 140, y - 120) / 55)
        v.co.z = ground(x, y)
        for name, w in ((LAYER_NAMES[4], sand), (LAYER_NAMES[3], road), (LAYER_NAMES[2], dry), (LAYER_NAMES[7], forest)):
            if w > 0:
                vgs[name].add([v.index], min(1.0, w * 1.6), "REPLACE")
    for i, name in enumerate(("Pohon | Spruce A", "Pohon | Spruce B", "Pohon | Spruce C", "Pohon | Alder B")):
        coll = bpy.data.collections[name]
        for k in range(26):
            a = rnd.uniform(0, math.tau)
            r = rnd.uniform(0, 50)
            inst = bpy.data.objects.new(f"{name} {k}", None)
            inst.instance_type = "COLLECTION"
            inst.instance_collection = coll
            x, y = 140 + r * math.cos(a), 120 + r * math.sin(a)
            inst.location = (x, y, 20 + ground(x, y) - 0.15)
            inst.rotation_euler.z = rnd.uniform(0, math.tau)
            s = rnd.uniform(0.8, 1.2)
            inst.scale = (s, s, s)
            show.objects.link(inst)
    for k in range(30):
        coll = bpy.data.collections[f"Batu | Batu {k % 5}"]
        inst = bpy.data.objects.new(f"batu {k}", None)
        inst.instance_type = "COLLECTION"
        inst.instance_collection = coll
        x, y = -20 + rnd.uniform(-60, 60), 150 + rnd.uniform(-60, 60)
        inst.location = (x, y, 20 + ground(x, y) - 0.25)
        inst.rotation_euler.z = rnd.uniform(0, math.tau)
        s = rnd.uniform(0.8, 2.2)
        inst.scale = (s, s, s)
        show.objects.link(inst)
    for pos in ((-60, -40), (90, 60)):
        inst = bpy.data.objects.new("deposit", None)
        inst.instance_type = "COLLECTION"
        inst.instance_collection = dep[0]
        inst.location = (*pos, 20 + ground(*pos))
        show.objects.link(inst)
    for i, pos in enumerate(((-190, -60), (190, 60))):
        inst = bpy.data.objects.new(f"start {i}", None)
        inst.instance_type = "COLLECTION"
        inst.instance_collection = bpy.data.collections[f"Start {i + 1}"]
        inst.location = (*pos, 20.3 + ground(*pos))
        show.objects.link(inst)


def main():
    scene, terrain, flora, dep, roots, show, tmpl = build()
    # demo render on a copy of the template terrain, then restore the clean template
    demo = terrain.copy()
    demo.data = terrain.data.copy()
    demo.name = "Tanah Pratinjau"
    show.objects.link(demo)
    terrain.hide_render = True
    paint_showcase(demo, flora, dep, roots, show)
    scene.render.resolution_x, scene.render.resolution_y = 1280, 720
    scene.eevee.taa_render_samples = 32
    for name, loc, rot in (("overview", (40, -150, 210), (45, 0, 0)), ("dekat", (95, -25, 62), (52, 0, 12))):
        cam = bpy.data.objects["Kamera RTS"]
        cam.location, cam.rotation_euler = loc, [math.radians(a) for a in rot]
        scene.render.filepath = str(OUT / f"pratinjau-{name}.png")
        bpy.ops.render.render(write_still=True)
    cam.location, cam.rotation_euler = (0, -260, 300), (math.radians(42), 0, 0)
    terrain.hide_render = False
    bpy.data.objects.remove(demo)
    for o in list(show.objects):
        bpy.data.objects.remove(o)
    bpy.data.collections.remove(show)
    copy_images()
    copy_images()   # second pass: images that share a file name with one copied later
    bpy.ops.wm.save_as_mainfile(filepath=str(BLEND))
    bpy.ops.file.make_paths_relative()
    bpy.ops.wm.save_mainfile()
    Path(str(BLEND) + "1").unlink(missing_ok=True)
    report = {"images": sorted(f"{i.name}: {i.filepath}" for i in bpy.data.images if i.source == "FILE"),
              "layers_target_srgb": {LAYER_NAMES[i]: TARGET_SRGB[i] for i in range(8)},
              "layers": {LAYER_NAMES[i]: bpy.data.materials[f"Peta | {LAYER_NAMES[i]}"]["peta_tint_blender"][:]
                         for i in range(8)},"layers": {LAYER_NAMES[i]: bpy.data.materials[f"Peta | {LAYER_NAMES[i]}"]["peta_tint_blender"][:]
                         for i in range(8)},
              "assets": sorted(f"{type(i).__name__}:{i.name}" for i in
                               list(bpy.data.materials) + list(bpy.data.collections) + list(bpy.data.worlds) +
                               list(bpy.data.node_groups) if i.asset_data)}
    (OUT / "isi-pustaka.json").write_text(json.dumps(report, indent=1, ensure_ascii=False), encoding="utf-8")
    print("DONE", BLEND, len(report["assets"]), "assets")


main()
