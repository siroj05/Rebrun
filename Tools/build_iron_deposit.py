"""Build the Iron deposit concept, separate marker, and review renders in Blender."""

import json
import math
from pathlib import Path
import random

import bpy
from mathutils import Vector


PROJECT = Path(__file__).resolve().parents[1]
OUTPUT = PROJECT.parent / "blender-assets" / "enviroment" / "mineral-iron-experimental"
OUTPUT.mkdir(parents=True, exist_ok=True)


def linear(hex_color):
    channels = (int(hex_color[i:i + 2], 16) / 255 for i in (0, 2, 4))
    return tuple(v / 12.92 if v < 0.04045 else ((v + 0.055) / 1.055) ** 2.4 for v in channels) + (1,)


class Surface:
    def __init__(self, name, sample):
        self.material = bpy.data.materials.new(name)
        self.material.diffuse_color = linear(sample)
        self.material.use_nodes = True
        self.nodes = self.material.node_tree.nodes
        self.links = self.material.node_tree.links
        self.nodes.clear()
        self.output = self.nodes.new("ShaderNodeOutputMaterial")
        self.output.location = (940, 145)
        self.shader = self.nodes.new("ShaderNodeBsdfPrincipled")
        self.shader.location = (670, 160)
        self.links.new(self.shader.outputs["BSDF"], self.output.inputs["Surface"])
        coords = self.nodes.new("ShaderNodeTexCoord")
        coords.location = (-1000, 100)
        self.coords = coords.outputs["Object"]

    def set(self, socket, value):
        if isinstance(value, bpy.types.NodeSocket):
            self.links.new(value, socket)
        else:
            socket.default_value = value

    def noise(self, name, scale, detail, x, y):
        node = self.nodes.new("ShaderNodeTexNoise")
        node.label, node.location = name, (x, y)
        self.set(node.inputs["Vector"], self.coords)
        node.inputs["Scale"].default_value = scale
        node.inputs["Detail"].default_value = detail
        node.inputs["Roughness"].default_value = 0.63
        return node.outputs[0]

    def ramp(self, source, stops, x, y):
        node = self.nodes.new("ShaderNodeValToRGB")
        node.location = (x, y)
        ramp = node.color_ramp
        ramp.interpolation = "EASE"
        for index, (position, value) in enumerate(stops):
            item = ramp.elements[index] if index < 2 else ramp.elements.new(position)
            item.position = position
            item.color = linear(value) if isinstance(value, str) else (value, value, value, 1)
        self.set(node.inputs[0], source)
        return node.outputs[0]

    def math(self, operation, a, b, x, y):
        node = self.nodes.new("ShaderNodeMath")
        node.operation, node.location = operation, (x, y)
        self.set(node.inputs[0], a)
        self.set(node.inputs[1], b)
        return node.outputs[0]

    def bump(self, height, previous, strength, distance, x, y):
        node = self.nodes.new("ShaderNodeBump")
        node.location = (x, y)
        node.inputs["Strength"].default_value = strength
        node.inputs["Distance"].default_value = distance
        self.set(node.inputs["Height"], height)
        if previous is not None:
            self.set(node.inputs["Normal"], previous)
        return node.outputs[0]


def ore_material():
    mat = Surface("Iron | hematit, oksida dan permukaan patah", "59626a")
    coarse = mat.noise("Sebaran hematit", 2.5, 4, -790, 460)
    medium = mat.noise("Retakan", 18, 4, -790, 95)
    micro = mat.noise("Pori mineral", 89, 2.4, -790, -305)
    attr = mat.nodes.new("ShaderNodeAttribute")
    attr.attribute_name, attr.location = "rnd", (-1000, -325)
    variation = mat.math("MULTIPLY", attr.outputs["Fac"], 0.17, -550, 520)
    mottling = mat.math("MULTIPLY", medium, 0.13, -550, 315)
    pattern = mat.math("ADD", coarse, variation, -350, 505)
    pattern = mat.math("ADD", pattern, mottling, -175, 505)
    color = mat.ramp(pattern, [(0.36, "422a23"), (0.48, "774636"), (0.565, "a16b4a"),
                              (0.62, "484342"), (0.70, "585857"), (0.84, "979790")], 30, 630)
    roughness = mat.ramp(pattern, [(0.43, 0.86), (0.63, 0.65), (0.85, 0.34)], 30, 355)
    metal = mat.ramp(pattern, [(0.44, 0.04), (0.61, 0.16), (0.79, 0.61)], 30, 90)
    fracture = mat.nodes.new("ShaderNodeTexVoronoi")
    fracture.label = "Celah lapisan"
    fracture.feature = "DISTANCE_TO_EDGE"
    fracture.location = (-550, -315)
    fracture.inputs["Scale"].default_value = 13
    mat.set(fracture.inputs["Vector"], mat.coords)
    pits = mat.ramp(fracture.outputs["Distance"], [(0.01, 0.22), (0.08, 1)], -320, -250)
    broken = mat.math("MULTIPLY", medium, pits, -25, -200)
    color_mix = mat.nodes.new("ShaderNodeMixRGB")
    color_mix.blend_type, color_mix.location = "MULTIPLY", (370, 485)
    color_mix.inputs[0].default_value = 0.36
    mat.set(color_mix.inputs[1], color)
    mat.set(color_mix.inputs[2], pits)
    mat.set(mat.shader.inputs["Base Color"], color_mix.outputs[0])
    mat.set(mat.shader.inputs["Roughness"], roughness)
    mat.set(mat.shader.inputs["Metallic"], metal)
    normal = mat.bump(broken, None, 0.41, 0.035, 220, -195)
    normal = mat.bump(micro, normal, 0.35, 0.006, 450, -135)
    mat.set(mat.shader.inputs["Normal"], normal)
    return mat.material


def soil_material():
    mat = Surface("Iron | tanah terganggu, tepi menyatu", "654335")
    mat.material.surface_render_method = "DITHERED"
    regions = mat.noise("Noda tanah dan endapan oksida", 1.4, 4, -780, 305)
    grit = mat.noise("Butir tanah", 42, 3, -780, -90)
    mat.set(mat.shader.inputs["Base Color"], mat.ramp(
        regions, [(0.21, "292625"), (0.45, "4c362c"), (0.63, "85583e"), (0.8, "a17b55")], -460, 370))
    mat.shader.inputs["Roughness"].default_value = 0.94
    feather = mat.nodes.new("ShaderNodeAttribute")
    feather.attribute_type = "GEOMETRY"
    feather.attribute_name, feather.location = "Cakupan", (-660, -460)
    edge = mat.ramp(regions, [(0.21, 0.35), (0.67, 1)], -460, 57)
    mat.set(mat.shader.inputs["Alpha"], mat.math("MULTIPLY", feather.outputs["Fac"], edge, -60, 20))
    normal = mat.bump(regions, None, 0.33, 0.046, -330, -250)
    mat.set(mat.shader.inputs["Normal"], mat.bump(grit, normal, 0.41, 0.011, -75, -220))
    return mat.material


def preview_ground():
    mat = Surface("Galangan Runtuh | tanah untuk pratinjau", "687246")
    image = mat.nodes.new("ShaderNodeTexImage")
    image.location = (-770, 490)
    image.image = bpy.data.images.load(str(PROJECT / "Assets/Resources/PathTest/Ground.png"))
    image.image.pack()
    uv = mat.nodes.new("ShaderNodeUVMap")
    uv.uv_map = "Peta"
    uv.location = (-980, 490)
    mat.set(image.inputs["Vector"], uv.outputs["UV"])
    mat.shader.inputs["Roughness"].default_value = 0.96
    grain = mat.noise("Rumput dan tanah dekat", 21, 4, -500, -250)
    grains = mat.ramp(grain, [(0.23, 0.64), (0.74, 1.0)], -200, 120)
    color = mat.nodes.new("ShaderNodeMixRGB")
    color.blend_type, color.location = "MULTIPLY", (330, 410)
    color.inputs[0].default_value = 0.45
    mat.set(color.inputs[1], image.outputs["Color"])
    mat.set(color.inputs[2], grains)
    mat.set(mat.shader.inputs["Base Color"], color.outputs[0])
    mat.set(mat.shader.inputs["Normal"], mat.bump(grain, None, 0.4, 0.031, 250, -150))
    return mat.material


def group(scene, name):
    collection = bpy.data.collections.new(name)
    scene.collection.children.link(collection)
    return collection


def mesh_object(collection, name, verts, faces, mat, parent=None):
    mesh = bpy.data.meshes.new(name)
    mesh.from_pydata(verts, [], faces)
    mesh.update()
    mesh.validate()
    obj = bpy.data.objects.new(name, mesh)
    collection.objects.link(obj)
    obj.parent = parent
    if mat:
        mesh.materials.append(mat)
    return obj


def ground_z(x, y):
    return 0.035 * math.sin(x * 0.64) * math.cos(y * 0.41) + 0.025 * math.sin(y * 0.58)


def terrain(collection, material):
    size = 32
    stride = 97
    verts = []
    for j in range(stride):
        for i in range(stride):
            x, y = -size + 2 * size * i / (stride - 1), -size + 2 * size * j / (stride - 1)
            verts.append((x, y, ground_z(x, y) - 0.01))
    faces = [(n, n + 1, n + 1 + stride, n + stride) for n in range(len(verts) - stride) if (n + 1) % stride]
    obj = mesh_object(collection, "Tanah Galangan | hanya pratinjau", verts, faces, material)
    uvs = obj.data.uv_layers.new(name="Peta")
    for polygon in obj.data.polygons:
        polygon.use_smooth = True
        for loop in polygon.loop_indices:
            x, y, _ = verts[obj.data.loops[loop].vertex_index]
            uvs.data[loop].uv = (0.30 + x / 185, 0.69 + y / 150)


def soil(collection, parent, mat):
    count, rings = 52, (0.12, 0.30, 0.50, 0.67, 0.81, 0.93, 1.0)
    randomizer = random.Random(211)
    vert, mask, faces = [(0, 0, 0.041)], [1], []

    for ri, radius in enumerate(rings):
        for i in range(count):
            a = i * math.tau / count + (ri % 2) * math.pi / count
            r = radius * (1 + 0.09 * math.sin(5 * a + 0.5) + 0.055 * math.cos(8 * a + 2))
            u, v = 3.42 * r * math.cos(a), 2.72 * r * math.sin(a)
            x, y = 0.88 * u - 0.47 * v, 0.47 * u + 0.88 * v
            z = ground_z(x, y) + 0.017 + 0.022 * (1 - radius) + randomizer.uniform(-0.009, 0.009)
            vert.append((x, y, z))
            mask.append((1, 1, 0.97, 0.88, 0.55, 0.16, 0)[ri])
            a0, a1 = 1 + ri * count + i, 1 + ri * count + (i + 1) % count
            if ri:
                faces.append((a0 - count, a0, a1, a1 - count))
            else:
                faces.append((0, a0, a1))
    obj = mesh_object(collection, "Tanah | endapan oksida", vert, faces, mat, parent)
    coverage = obj.data.attributes.new("Cakupan", "FLOAT", "POINT")
    coverage.data.foreach_set("value", mask)
    for p in obj.data.polygons:
        p.use_smooth = True
    return obj


class OreMesh:
    def __init__(self):
        self.verts, self.faces, self.variations = [], [], []
        self.randomizer = random.Random(181)

    def rock(self, cx, cy, width, depth, height, angle, sides):
        rng = self.randomizer
        angle += rng.uniform(-0.28, 0.28)
        co, si = math.cos(angle), math.sin(angle)
        root = len(self.verts)
        shape = [rng.uniform(0.70, 1.23) for _ in range(sides)]
        phase = rng.uniform(-0.25, 0.25)
        shift_x, shift_y = rng.uniform(-0.26, 0.22), rng.uniform(-0.27, 0.22)
        rnd = rng.uniform(0.04, 0.91)
        for ri, (radial, level) in enumerate(((0.78, 0), (1, 0.23), (0.93, 0.72), (0.67, 1))):
            for side in range(sides):
                a = side * math.tau / sides + phase + 0.08 * ri
                u = width * (radial * shape[side] * math.cos(a) + shift_x * level)
                v = depth * (radial * shape[side] * math.sin(a) + shift_y * level)
                x, y = cx + co * u - si * v, cy + si * u + co * v
                z = ground_z(x, y) - 0.018 + height * (level + rng.uniform(-0.11, 0.12) * level)
                self.verts.append((x, y, z))
        for ri in range(3):
            for side in range(sides):
                a, b = root + ri * sides + side, root + ri * sides + (side + 1) % sides
                self.faces.append((a, b, b + sides, a + sides))
                self.variations.append(rnd)
        self.faces.append(tuple(reversed(range(root, root + sides))))
        self.variations.append(rnd)
        # Bend a few facets across each broken plate without giving it a cone tip.
        self.verts.append((cx + width * shift_x * 0.35, cy + depth * shift_y * 0.35,
                           ground_z(cx, cy) + height * rng.uniform(0.83, 1.02)))
        top = root + 3 * sides
        for side in range(sides):
            self.faces.append((top + side, top + (side + 1) % sides, len(self.verts) - 1))
            self.variations.append(rnd)

    def build(self, collection, parent, mat):
        obj = mesh_object(collection, "Bijih | singkapan berlapis dan serpihan", self.verts, self.faces, mat, parent)
        obj.data.attributes.new("rnd", "FLOAT", "FACE").data.foreach_set("value", self.variations)
        return obj


def vein(collection, parent, mat):
    mesh = OreMesh()
    rng = random.Random(673)
    # Three interrupted bands make an oblique seam. The short band is offset from the main seam.
    for i in range(10):
        x = -2.16 + i * 0.44
        y = x * 0.43 + 0.12 * math.sin(2.3 * x)
        mesh.rock(x, y, rng.uniform(0.38, 0.65), rng.uniform(0.34, 0.51),
                  rng.uniform(0.31, 0.62) * (1 - 0.14 * abs(x)), 0.56, 7)
    for i in range(7):
        x = -1.91 + i * 0.48
        y = x * 0.44 - 0.70 + rng.uniform(-0.14, 0.17)
        mesh.rock(x, y, rng.uniform(0.31, 0.46), rng.uniform(0.26, 0.39),
                  rng.uniform(0.15, 0.31), 0.56, 6)
    for i in range(6):
        x = -1.58 + i * 0.47
        y = x * 0.46 + 0.74 + rng.uniform(-0.19, 0.18)
        mesh.rock(x, y, rng.uniform(0.26, 0.44), rng.uniform(0.23, 0.39),
                  rng.uniform(0.21, 0.40), 0.52, 6)
    for _ in range(46):
        theta = rng.uniform(0, math.tau)
        r = rng.uniform(0.34, 0.95)
        u, v = math.cos(theta) * r * 3.32, math.sin(theta) * r * 2.37
        x, y = 0.88 * u - 0.47 * v, 0.47 * u + 0.88 * v
        size = rng.uniform(0.05, 0.20) * (1.05 - 0.26 * r)
        mesh.rock(x, y, size, size * rng.uniform(0.56, 0.94), size * rng.uniform(0.50, 0.86),
                  rng.uniform(0, math.tau), 4 if size < 0.1 else 5)
    return mesh.build(collection, parent, mat)


def marker_material(name, color, strength):
    mat = Surface(name, color)
    mat.shader.inputs["Base Color"].default_value = linear(color)
    mat.shader.inputs["Emission Color"].default_value = linear(color)
    mat.shader.inputs["Emission Strength"].default_value = strength
    mat.shader.inputs["Roughness"].default_value = 0.92
    return mat.material


def marker(collection, root):
    # Original strategic glyph: three staggered ingots, in a four-notch angular sight.
    dark = marker_material("Penanda | grafit", "211d16", 0.11)
    light = marker_material("Penanda | kuning terang", "fff04f", 1.5)
    def patch(name, outlines, height, material):
        verts, faces = [], []
        for outline in outlines:
            for x, y in outline:
                verts.append((x, y, height if height > 0.5 else ground_z(x, y) + height))
            faces.append(tuple(range(len(verts) - len(outline), len(verts))))
        return mesh_object(collection, name, verts, faces, material, root)

    backing = [(-0.90, -1.05), (0.90, -1.05), (1.05, -0.90), (1.05, 0.90), (0.90, 1.05),
               (-0.90, 1.05), (-1.05, 0.90), (-1.05, -0.90)]
    patch("Penanda | bidang belakang", [backing], 0.78, dark)
    ingots = []
    for x, y in [(-0.53, -0.12), (-0.13, -0.15), (0.27, -0.19)]:
        outline = [(x, y - 0.14), (x + 0.28, y - 0.14), (x + 0.48, y + 0.26), (x + 0.20, y + 0.26)]
        ingots.append([((u - 0.11) * 1.35, (v + 0.095) * 1.35) for u, v in outline])
    patch("Penanda | tiga batang besi", ingots, 0.792, light)

    def four_corners(edge, arm, width):
        tip, inset = edge - arm, edge - width
        xy = [(tip, edge), (edge, edge), (edge, tip), (inset, tip), (inset, inset), (tip, inset)]
        for sx, sy in ((1, 1), (-1, 1), (-1, -1), (1, -1)):
            outline = reversed(xy) if sx * sy > 0 else xy
            yield [(x * sx, y * sy) for x, y in outline]

    patch("Penanda | garis tepi", four_corners(2.80, 1.21, 0.58), 0.063, dark)
    patch("Penanda | empat siku", four_corners(2.68, 0.97, 0.34), 0.077, light)


def camera(collection, location, target, lens, name):
    data = bpy.data.cameras.new(name)
    obj = bpy.data.objects.new(name, data)
    collection.objects.link(obj)
    obj.location = location
    obj.rotation_euler = (Vector(target) - obj.location).to_track_quat("-Z", "Y").to_euler()
    data.type, data.ortho_scale, data.clip_start = "ORTHO", lens, 0.1
    return obj


def light(scene, collection):
    world = bpy.data.worlds.new("Langit siang")
    scene.world = world
    world.use_nodes = True
    bg = world.node_tree.nodes.get("Background")
    sky = world.node_tree.nodes.new("ShaderNodeTexSky")
    sky.sky_type = "MULTIPLE_SCATTERING"
    sky.sun_disc = False
    sky.sun_elevation = math.radians(40)
    sky.sun_rotation = math.radians(135)
    fill = world.node_tree.nodes.new("ShaderNodeMixRGB")
    fill.blend_type = "MULTIPLY"
    fill.inputs[0].default_value = 1
    fill.inputs[2].default_value = (0.96, 0.88, 0.74, 1)
    world.node_tree.links.new(sky.outputs["Color"], fill.inputs[1])
    world.node_tree.links.new(fill.outputs[0], bg.inputs["Color"])
    bg.inputs["Strength"].default_value = 0.28
    sun = bpy.data.lights.new("Matahari | Galangan", "SUN")
    sun.energy, sun.angle = 3.2, math.radians(10)
    sun.color = (1, 0.94, 0.84)
    obj = bpy.data.objects.new(sun.name, sun)
    collection.objects.link(obj)
    obj.rotation_euler = Vector((0.60, 0.65, -1)).to_track_quat("-Z", "Y").to_euler()


def bounds(objects):
    coordinates = [obj.matrix_world @ v.co for obj in objects for v in obj.data.vertices]
    return [round(max(v[i] for v in coordinates) - min(v[i] for v in coordinates), 3) for i in range(3)]


def triangles(obj):
    obj.data.calc_loop_triangles()
    return len(obj.data.loop_triangles)


def main():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.context.preferences.filepaths.save_version = 0
    scene = bpy.context.scene
    scene.name = "Iron Deposit | review"
    scene.unit_settings.system = "METRIC"
    assets = group(scene, "MINERAL IRON")
    markers = group(scene, "PENANDA STRATEGIS | opsional")
    preview = group(scene, "PRATINJAU GALANGAN")
    root = bpy.data.objects.new("Iron_Deposit", None)
    assets.objects.link(root)
    root.empty_display_size = 0.35
    root["tahap"] = "Konsep visual"
    root["kategori"] = "Dekorasi titik mineral"
    ore = vein(assets, root, ore_material())
    ground = soil(assets, root, soil_material())
    terrain(preview, preview_ground())
    marker(markers, root)
    light(scene, preview)
    close = camera(preview, (6.4, -8.6, 7.4), (0, 0, 0.08), 10.3, "Kamera | dekat")
    rts = camera(preview, (7.9, -11.7, 20.3), (0, 0, 0.01), 22, "Kamera | RTS 55°")

    scene.render.engine = "CYCLES"
    scene.cycles.samples = 24
    scene.cycles.use_denoising = True
    scene.cycles.max_bounces = 6
    scene.view_settings.view_transform = "AgX"
    scene.view_settings.look = "AgX - Medium High Contrast"
    scene.view_settings.exposure = -0.4
    scene.render.resolution_x, scene.render.resolution_y = 1220, 840
    scene.render.image_settings.file_format = "PNG"
    scene.render.image_settings.color_mode = "RGB"
    scene.camera = close
    markers.hide_render = True
    for obj in markers.objects:
        obj.hide_set(True)
    bpy.context.view_layer.update()
    bpy.context.view_layer.objects.active = ore
    ore.select_set(True)
    for screen in bpy.data.screens:
        for area in screen.areas:
            if area.type == "VIEW_3D":
                space = area.spaces.active
                space.clip_start = 0.1
                space.region_3d.view_distance = 13
                space.region_3d.view_rotation = close.rotation_euler.to_quaternion()
                space.region_3d.view_location = (0, 0, 0)
                space.shading.color_type = "MATERIAL"
                space.overlay.show_floor = False
                space.overlay.show_axis_x = space.overlay.show_axis_y = False
                space.overlay.show_extras = False
    scene.render.filepath = str(OUTPUT / "iron-dekat.png")
    bpy.ops.wm.save_as_mainfile(filepath=str(OUTPUT / "iron-deposit-konsep.blend"))
    report = {
        "dimensi_bijih_xyz_m": bounds([ore]),
        "dimensi_dengan_tapak_xyz_m": bounds([ore, ground]),
        "segitiga_bijih": triangles(ore), "segitiga_tapak": triangles(ground),
        "segitiga_penanda": sum(map(triangles, markers.objects)),
    }
    (OUTPUT / "ukuran.json").write_text(json.dumps(report, ensure_ascii=False, indent=2), encoding="utf-8")
    print(report, flush=True)
    bpy.ops.render.render(write_still=True)
    scene.camera = rts
    for label, show_marker in (("iron-rts", False), ("iron-rts-penanda", True)):
        markers.hide_render = not show_marker
        for obj in markers.objects:
            obj.hide_set(not show_marker)
        scene.render.filepath = str(OUTPUT / f"{label}.png")
        bpy.ops.render.render(write_still=True)


if __name__ == "__main__":
    main()
