"""Rebuild the Blender review scene from the Puncak assets used by Unity.

blender -b --python-exit-code 1 --python Tools/view_puncak_blender.py -- <output-dir>
"""

import json
import math
import struct
import sys
from pathlib import Path

import bpy
import numpy as np
from mathutils import Vector


PROJECT = Path(__file__).resolve().parents[1]
RESOURCES = PROJECT / "Assets/Resources/PathTest"
MAP = RESOURCES / "puncak"


def collection(parent, name):
    child = bpy.data.collections.new(name)
    parent.children.link(child)
    return child


def read_meshes(path):
    with path.open("rb") as stream:
        count, = struct.unpack("<I", stream.read(4))
        for _ in range(count):
            length, = struct.unpack("<I", stream.read(4))
            name = stream.read(length).decode("utf-8")
            r, g, b, metal, smoothness, vertices, indices = struct.unpack("<5f2I", stream.read(28))
            data = np.frombuffer(stream.read(vertices * 32), dtype="<f4").reshape(-1, 8)
            faces = np.frombuffer(stream.read(indices * 4), dtype="<i4").reshape(-1, 3)
            yield name, (r, g, b, metal, smoothness), data, faces
        assert not stream.read(1), f"Unexpected trailing data in {path}"


def make_mesh(name, data, faces):
    # The Unity bundle uses X/height/Z and the opposite triangle winding.
    corners = faces[:, (0, 2, 1)].ravel()
    mesh = bpy.data.meshes.new(name)
    mesh.vertices.add(len(data))
    mesh.vertices.foreach_set("co", data[:, (0, 2, 1)].ravel())
    mesh.loops.add(len(corners))
    mesh.loops.foreach_set("vertex_index", corners)
    mesh.polygons.add(len(faces))
    mesh.polygons.foreach_set("loop_start", np.arange(len(faces), dtype=np.int32) * 3)
    mesh.polygons.foreach_set("use_smooth", np.ones(len(faces), dtype=np.bool_))
    mesh.update(calc_edges=True)
    uv = mesh.uv_layers.new(name="UVMap")
    uv.uv.foreach_set("vector", data[corners, 6:8].ravel())
    mesh.normals_split_custom_set_from_vertices(data[:, (3, 5, 4)])
    return mesh


def material(name, color, metallic=0.0, roughness=0.74):
    mat = bpy.data.materials.new(name)
    mat.diffuse_color = (*color, 1)
    mat.use_nodes = True
    bsdf = mat.node_tree.nodes.get("Principled BSDF")
    bsdf.inputs["Base Color"].default_value = (*color, 1)
    bsdf.inputs["Metallic"].default_value = metallic
    bsdf.inputs["Roughness"].default_value = roughness
    return mat, bsdf


def load_image(path, is_data=False):
    image = bpy.data.images.load(str(path), check_existing=True)
    if is_data:
        image.colorspace_settings.name = "Non-Color"
    return image


def image_node(tree, image, coordinates, label, x, y):
    node = tree.nodes.new("ShaderNodeTexImage")
    node.image = image
    node.label = label
    node.location = (x, y)
    tree.links.new(coordinates, node.inputs["Vector"])
    return node


def terrain_material():
    mat, bsdf = material("Rumput, jalan tanah, dan batu | Puncak Hijau", (.08, .16, .045))
    tree = mat.node_tree
    uv = tree.nodes.new("ShaderNodeTexCoord")
    uv.location = (-1180, 480)
    mask = image_node(tree, load_image(MAP / "SurfaceMask.png", True), uv.outputs["UV"],
                      "R jalan, G variasi, B batu", -980, 630)
    channels = tree.nodes.new("ShaderNodeSeparateColor")
    channels.location = (-690, 630)
    tree.links.new(mask.outputs["Color"], channels.inputs["Color"])
    blend = tree.nodes.new("ShaderNodeMapRange")
    blend.interpolation_type = "SMOOTHSTEP"
    blend.inputs["From Min"].default_value = .28
    blend.inputs["From Max"].default_value = .72
    blend.location = (-450, 620)
    tree.links.new(channels.outputs["Green"], blend.inputs["Value"])

    def mix(first, second, weight, label, x, y):
        node = tree.nodes.new("ShaderNodeMixRGB")
        node.label = label
        node.location = (x, y)
        for output, entry in zip((weight, first, second), node.inputs):
            tree.links.new(output, entry)
        return node.outputs[0]

    def sample(surface, coordinates, suffix, label, x, y):
        node = image_node(tree, load_image(MAP / f"{surface}{suffix}.png", suffix == "Normal"),
                          coordinates, label, x, y)
        return node

    color_layers, roughness_layers, normal_layers = [], [], []
    for i, (name, meter, rotated_meter, offset, strength) in enumerate((
        ("Grass", 9.5, 15.2, (.37, .19), .65),
        ("Dirt", 7.2, 12.6, (.51, .27), .74),
        ("Rock", 11, 17.5, (.23, .67), .95),
    )):
        y = 260 - i * 820
        primary, secondary = [tree.nodes.new("ShaderNodeMapping") for _ in range(2)]
        for index, (mapping, span) in enumerate(((primary, meter), (secondary, rotated_meter))):
            mapping.location = (-980, y - index * 360)
            mapping.inputs["Scale"].default_value = (1024 / span, 1024 / span, 1)
            if index:
                mapping.inputs["Rotation"].default_value[2] = math.radians(35)
                mapping.inputs["Location"].default_value = (*offset, 0)
            tree.links.new(uv.outputs["UV"], mapping.inputs["Vector"])
        first = sample(name, primary.outputs[0], "Surface", name, -730, y)
        second = sample(name, secondary.outputs[0], "Surface", f"{name} | rotasi 35°", -470, y)
        first_normal = sample(name, primary.outputs[0], "Normal", f"{name} | normal", -730, y - 380)
        second_normal = sample(name, secondary.outputs[0], "Normal", f"{name} | normal rotasi", -470, y - 380)
        color_layers.append(mix(first.outputs["Color"], second.outputs["Color"], blend.outputs[0], name, -170, y))
        roughness_layers.append(mix(first.outputs["Alpha"], second.outputs["Alpha"], blend.outputs[0],
                                    f"{name} | kekasaran", 25, y - 110))
        normal_color = mix(first_normal.outputs["Color"], second_normal.outputs["Color"], blend.outputs[0],
                           f"{name} | relief", -170, y - 330)
        normal = tree.nodes.new("ShaderNodeNormalMap")
        normal.location = (45, y - 350)
        normal.inputs["Strength"].default_value = strength
        tree.links.new(normal_color, normal.inputs["Color"])
        normal_layers.append(normal.outputs[0])

    for row, (layers, entry) in enumerate(((color_layers, "Base Color"), (roughness_layers, "Roughness"),
                                           (normal_layers, "Normal"))):
        y = 320 - row * 240
        path = mix(layers[0], layers[1], channels.outputs["Red"], "Jalur tanah", 300, y)
        cliff = mix(path, layers[2], channels.outputs["Blue"], "Batu di tebing", 530, y)
        tree.links.new(cliff, bsdf.inputs[entry])
    bsdf.location = (760, 480)
    tree.nodes.get("Material Output").location = (1080, 480)
    return mat


def link_mesh(parent, mesh, name, mat, position=(0, 0, 0)):
    obj = bpy.data.objects.new(name, mesh)
    parent.objects.link(obj)
    obj.location = position
    if not mesh.materials:
        mesh.materials.append(mat)
    return obj


def ground_height(data, x, y):
    step = data["grid"]
    cols = data["width"] // step + 1
    gx, gy = (x + data["width"] / 2) / step, (y + data["depth"] / 2) / step
    ix, iy = math.floor(gx), math.floor(gy)
    a = iy * cols + ix
    u, v = gx - ix, gy - iy
    h = data["heights"]
    if u >= v:
        return (1 - u) * h[a] + (u - v) * h[a + 1] + v * h[a + cols + 1]
    return (1 - v) * h[a] + (v - u) * h[a + cols] + u * h[a + cols + 1]


def footprint(parent, name, points, color, closed=True, width=.42, render=True):
    curve = bpy.data.curves.new(name, "CURVE")
    curve.dimensions = "3D"
    curve.bevel_depth = width
    curve.bevel_resolution = 0
    spline = curve.splines.new("POLY")
    spline.points.add(len(points) - 1)
    for point, location in zip(spline.points, points):
        point.co = (*location, 1)
    spline.use_cyclic_u = closed
    obj = bpy.data.objects.new(name, curve)
    obj.hide_render = not render
    obj.color = (*color.diffuse_color[:3], 1)
    curve.materials.append(color)
    parent.objects.link(obj)
    return obj


def add_deposits(parent, map_data):
    deposits = []
    for name, params, data, faces in read_meshes(RESOURCES / "IronDeposit.bytes"):
        if name not in ("ore", "soil"):
            continue
        mat, bsdf = material("Bijih besi" if name == "ore" else "Tanah di bawah bijih", params[:3])
        tree = mat.node_tree
        uv = tree.nodes.new("ShaderNodeTexCoord").outputs["UV"]
        atlas = RESOURCES / ("IronOre.png" if name == "ore" else "IronSoil.png")
        tex = image_node(tree, load_image(atlas), uv, name, -390, 180)
        tree.links.new(tex.outputs["Color"], bsdf.inputs["Base Color"])
        if name == "ore":
            normal = tree.nodes.new("ShaderNodeNormalMap")
            bump = image_node(tree, load_image(RESOURCES / "IronOreNormal.png", True), uv, "Relief bijih", -390, -150)
            tree.links.new(bump.outputs["Color"], normal.inputs["Color"])
            tree.links.new(normal.outputs[0], bsdf.inputs["Normal"])
            bsdf.inputs["Metallic"].default_value = .22
        deposits.append((name, mat, data, faces))
    amber, bsdf = material("Kuning | Penanda deposit", (.95, .53, .041))
    bsdf.inputs["Emission Color"].default_value = (1, .56, .045, 1)
    bsdf.inputs["Emission Strength"].default_value = .35
    for index, (x, y) in enumerate(map_data["iron"], 1):
        site = collection(parent, f"Deposit {index:02d}")
        height = ground_height(map_data, x, y)
        for name, mat, data, faces in deposits:
            vertices = data.copy()
            if name == "soil":
                vertices[:, 1] += [ground_height(map_data, x + dx, y + dy) - height for dx, dy in vertices[:, (0, 2)]]
            mesh = make_mesh(f"Deposit {index:02d} | {name}", vertices, faces)
            link_mesh(site, mesh, mesh.name, mat, (x, y, height))
        # Four separated corners make the site readable in the map-wide view.
        for dx, dy in ((-1, -1), (-1, 1), (1, -1), (1, 1)):
            marker = [(x + dx * a, y + dy * b) for a, b in ((3.3, 6.5), (6.5, 6.5), (6.5, 3.3))]
            points = [(mx, my, ground_height(map_data, mx, my) + .4) for mx, my in marker]
            footprint(site, "Penanda deposit", points, amber, False, .52)


def make_camera(parent, name, center, scale, pitch, yaw=0):
    data = bpy.data.cameras.new(name)
    data.type = "ORTHO"
    data.ortho_scale = scale
    data.clip_end = 4000
    cam = bpy.data.objects.new(name, data)
    parent.objects.link(cam)
    up, azimuth = math.radians(pitch), math.radians(yaw)
    offset = Vector((math.cos(up) * math.sin(azimuth), -math.cos(up) * math.cos(azimuth), math.sin(up)))
    cam.location = Vector(center) + max(105, scale) * offset
    cam.rotation_euler = (-offset).to_track_quat("-Z", "Y").to_euler()
    if pitch >= 89.9:
        # Straight down the "up" axis is ambiguous; keep north (+Y, Unity +Z) at the top like the Unity camera.
        cam.rotation_euler = (0.0, 0.0, azimuth)
    return cam


def main():
    destination = Path(sys.argv[sys.argv.index("--") + 1]).resolve()
    destination.mkdir(parents=True, exist_ok=True)
    data = json.loads((MAP / "Map.json").read_text(encoding="utf-8"))
    bpy.ops.wm.read_factory_settings(use_empty=True)
    scene = bpy.context.scene
    scene.name = "Puncak Hijau | Skirmish 1v1"
    scene.unit_settings.system = "METRIC"
    scene["seed"] = data["seed"]
    scene["ukuran_m"] = (data["width"], data["depth"])
    scene["grid_m"] = data["grid"]
    terrain = collection(scene.collection, "Medan | 32 potongan, grid 2 m")
    structures = collection(scene.collection, "Bangunan | kosong (dihapus 2026-12-08)")
    buildings = {item["name"]: collection(structures, item["name"]) for item in data["blockers"]}
    resources = collection(scene.collection, f"Deposit besi | {len(data['iron'])} lokasi")
    tactical = collection(scene.collection, "Titik awal dan tapak penghalang")
    studio = collection(scene.collection, "Kamera dan pencahayaan")

    ground_mat = terrain_material()
    paints = {}
    for name, params, vertices, faces in read_meshes(MAP / "Terrain.bytes"):
        mesh = make_mesh(name, vertices, faces)
        if name.startswith("Medan "):
            link_mesh(terrain, mesh, name, ground_mat)
        else:
            building, tag = name.removesuffix("]").rsplit(" [", 1)
            if tag not in paints:
                paints[tag], _ = material(tag, params[:3], params[3], 1 - params[4])
            link_mesh(buildings[building], mesh, name, paints[tag])

    add_deposits(resources, data)
    for index, (x, y) in enumerate(data["starts"]):
        # Team order: 0 west, 1 east (1v1); 2 west-north, 3 east-south (2v2).
        label = ("Markas Barat | Biru", "Markas Timur | Merah", "Markas Barat Utara | Toska 2v2",
                 "Markas Timur Selatan | Jingga 2v2")[index]
        tint = ((.028, .28, .82), (.83, .068, .035), (.01, .60, .47), (1.0, .27, .02))[index]
        paint, bsdf = material(label, tint)
        bsdf.inputs["Emission Color"].default_value = (*tint, 1)
        bsdf.inputs["Emission Strength"].default_value = .55
        coords = [(x + dx, y + dy) for dx, dy in ((-11, -11), (11, -11), (11, 11), (-11, 11))]
        footprint(tactical, label, [(a, b, ground_height(data, a, b) + .32) for a, b in coords], paint, width=.85)
    blocker_paint, _ = material("Jingga | Tapak penghalang", (.9, .21, .055))
    for item in data["blockers"]:
        x, y, w, d = (item[key] for key in ("x", "y", "width", "depth"))
        coords = [(x + dx * w / 2, y + dy * d / 2) for dx, dy in ((-1, -1), (1, -1), (1, 1), (-1, 1))]
        obj = footprint(tactical, f"Blocker | {item['name']}",
                        [(a, b, ground_height(data, a, b) + .28) for a, b in coords], blocker_paint, render=False)
        obj.hide_set(True)

    sun_data = bpy.data.lights.new("Matahari hangat", "SUN")
    sun_data.energy = 2.0
    sun_data.color = (1, .96, .89)
    sun_data.angle = math.radians(6)
    sun = bpy.data.objects.new(sun_data.name, sun_data)
    studio.objects.link(sun)
    sun.rotation_euler = Vector((.55, .32, -.77)).to_track_quat("-Z", "Y").to_euler()
    scene.world = bpy.data.worlds.new("Langit siang")
    scene.world.use_nodes = True
    sky = scene.world.node_tree.nodes.get("Background")
    sky.inputs["Color"].default_value = (.42, .53, .62, 1)
    sky.inputs["Strength"].default_value = .35
    scene.render.engine = "CYCLES"
    scene.cycles.samples = 12
    scene.cycles.use_denoising = True
    scene.view_settings.view_transform = "AgX"
    scene.view_settings.look = "AgX - Medium High Contrast"
    scene.view_settings.exposure = -.3
    scene.render.resolution_x, scene.render.resolution_y = 1600, 900

    overview = make_camera(studio, "01 | Seluruh medan", (0, 0, 6), 1700, 55)
    hill = make_camera(studio, "02 | Bukit tengah dan ramp", (0, 0, 10), 420, 51, -15)
    start = make_camera(studio, "03 | Markas barat dan deposit", (-384, -96, 3), 185, 47, -18)
    warehouse = make_camera(studio, "04 | Tepi barat dan deposit", (-410, 150, 4), 420, 50, -10)
    scene.camera = overview
    overview_path = destination / "puncak-hijau-overview.png"
    for screen in bpy.data.screens:
        for area in screen.areas:
            if area.type != "VIEW_3D":
                continue
            view = area.spaces.active
            view.clip_end = 4000
            view.overlay.show_overlays = False
            view.shading.type = "MATERIAL"
            view.shading.use_scene_world = True
            view.shading.use_scene_lights = True
            view.region_3d.view_location = (0, 0, 8)
            view.region_3d.view_rotation = overview.rotation_euler.to_quaternion()
            view.region_3d.view_distance = 1500
            view.region_3d.view_perspective = "CAMERA"
    note = bpy.data.texts.new("Puncak Hijau | Cara melihat")
    note.write("Peta 1v1 untuk Experimental, 1024 x 1024 m.\n"
               "Mesh terrain dan bangunan berasal dari Terrain.bytes yang digunakan Unity.\n"
               "Kamera 01 melihat seluruh peta. Pilih kamera 02, 03, atau 04 lalu tekan Ctrl+Numpad 0 untuk sudut lain.\n"
               "Kotak biru dan merah menandai markas. Siku kuning adalah deposit besi.\n"
               "Tapak penghalang disembunyikan. Tampilkan dari Outliner bila ingin mengecek footprint.\n")
    bpy.ops.file.pack_all()
    scene.render.filepath = f"//{overview_path.name}"
    bpy.ops.wm.save_as_mainfile(filepath=str(destination / "puncak-hijau.blend"))
    for camera, filename in ((overview, overview_path), (hill, destination / "puncak-hijau-bukit.png"),
                             (warehouse, destination / "puncak-hijau-tepi-barat.png")):
        scene.camera = camera
        scene.render.filepath = str(filename)
        bpy.ops.render.render(write_still=True)


if __name__ == "__main__":
    main()
