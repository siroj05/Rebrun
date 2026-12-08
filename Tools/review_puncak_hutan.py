"""Add photographed terrain materials and forest clusters to the Blender review scene."""

import json
import math
import random
import sys
from pathlib import Path

import bpy
import numpy as np
from mathutils import Vector

sys.path.insert(0, str(Path(__file__).resolve().parent))
from view_puncak_blender import MAP, PROJECT, RESOURCES, collection, ground_height, load_image, make_camera, material


LIBRARY = PROJECT.parent / "blender-assets"
OUTPUT = LIBRARY / "peta/puncak-hijau"
SOURCES = OUTPUT / "sumber-medan"
# Forest layout and density come from puncak_layout.py (GROVES and forest_density).


class TerrainNodes:
    def __init__(self, mat):
        self.tree = mat.node_tree
        self.tree.nodes.clear()
        self.coords = self.node("ShaderNodeTexCoord", "UV dari peta", -1300, 550)
        self.geometry = self.node("ShaderNodeNewGeometry", "Posisi dunia", -1300, 320)

    def node(self, kind, name, x, y):
        node = self.tree.nodes.new(kind)
        node.label = name
        node.location = (x, y)
        return node

    def set(self, target, value):
        if isinstance(value, bpy.types.NodeSocket):
            self.tree.links.new(value, target)
        else:
            target.default_value = value

    def image(self, path, coord, label, x, y, raw=False, box=False):
        node = self.node("ShaderNodeTexImage", label, x, y)
        node.image = load_image(path, raw)
        self.set(node.inputs["Vector"], coord)
        if box:
            node.projection = "BOX"
            node.projection_blend = .24
        return node

    def mapping(self, scale, angle, offset, x, y):
        node = self.node("ShaderNodeMapping", "Ubin permukaan dalam meter", x, y)
        self.set(node.inputs["Vector"], self.geometry.outputs["Position"])
        node.inputs["Scale"].default_value = (1 / scale,) * 3
        node.inputs["Rotation"].default_value[2] = math.radians(angle)
        node.inputs["Location"].default_value = (*offset, 0)
        return node.outputs[0]

    def mix(self, factor, a, b, text, x, y, blend="MIX"):
        node = self.node("ShaderNodeMixRGB", text, x, y)
        node.blend_type = blend
        for socket, value in zip(node.inputs, (factor, a, b)):
            self.set(socket, value)
        return node.outputs[0]

    def noise(self, scale, x, y):
        node = self.node("ShaderNodeTexNoise", "Variasi permukaan", x, y)
        self.set(node.inputs["Vector"], self.geometry.outputs["Position"])
        node.inputs["Scale"].default_value = scale
        node.inputs["Detail"].default_value = 3.5
        return node.outputs["Fac"]

    def ramp(self, value, start, end, x, y):
        node = self.node("ShaderNodeMapRange", "Baurkan batas", x, y)
        node.interpolation_type = "SMOOTHSTEP"
        self.set(node.inputs["Value"], value)
        node.inputs["From Min"].default_value = start
        node.inputs["From Max"].default_value = end
        return node.outputs[0]

    def normal(self, texture, strength, x, y):
        node = self.node("ShaderNodeNormalMap", "Relief mikro", x, y)
        node.inputs["Strength"].default_value = strength
        self.set(node.inputs["Color"], texture)
        return node.outputs[0]


def surface_set(nodes, names, scale, angle, row, *, box=False):
    base, normal, rough = names
    coords = nodes.mapping(scale, angle, (.18, .36), -1140, row)
    color = nodes.image(base, coords, base.stem, -895, row, box=box)
    detail = nodes.image(normal, coords, normal.stem, -650, row, raw=True, box=box) if normal else None
    if rough == base:
        roughness = color.outputs["Alpha"]
    elif rough:
        roughness = nodes.image(rough, coords, rough.stem, -410, row, raw=True, box=box).outputs[0]
    else:
        roughness = color.outputs[0]
    return color.outputs[0], detail.outputs[0] if detail else None, roughness


def paint_terrain(mat, forest_mask, mats):
    nodes = TerrainNodes(mat)
    uv = nodes.coords.outputs["UV"]
    mask = nodes.image(MAP / "SurfaceMask.png", uv, "R jalan, G variasi, B lereng batu", -1080, 660, raw=True)
    separate = nodes.node("ShaderNodeSeparateColor", "Jalan dan tebing", -800, 680)
    nodes.set(separate.inputs[0], mask.outputs[0])
    under = nodes.image(forest_mask, uv, "Tanah di bawah hutan", -1080, -2900, raw=True).outputs[0]
    grass_a, grass_b, soil, rock, sand = mats
    grass, grass_n, grass_r = surface_set(nodes, grass_a, 4.1, 14, 250)
    meadow, meadow_n, meadow_r = surface_set(nodes, grass_b, 7, -33, -200)
    dirt, dirt_n, dirt_r = surface_set(nodes, soil, 6.0, 57, -660)
    stone, _, _ = surface_set(nodes, rock, 6.3, 6, -1120, box=True)
    stone_b, _, _ = surface_set(nodes, rock, 15, -36, -1580, box=True)
    grit, _, _ = surface_set(nodes, sand, 4.6, -19, -3290)
    patches = nodes.ramp(nodes.noise(.042, -1080, -2020), .31, .64, -850, -2020)
    field_tint = nodes.ramp(nodes.noise(.014, -1080, -2410), .31, .66, -850, -2410)
    green_grass = nodes.mix(1, grass, (.58, 1.28, .91, 1), "Padang hijau", -440, 500, "MULTIPLY")
    green_meadow = nodes.mix(1, meadow, (.39, .83, .61, 1), "Rona rumput lembap", -440, 275, "MULTIPLY")
    vegetation = nodes.mix(patches, green_grass, green_meadow, "Padang dan rumput lembap", -180, 300)
    tint = nodes.mix(field_tint, (.82, .89, .83, 1), (1.13, 1.00, .86, 1), "Variasi hijau skala besar", -390, -2000)
    vegetation = nodes.mix(.80, vegetation, tint, "Warna padang", 50, 300, "MULTIPLY")
    woodland = nodes.mix(.58, meadow, dirt, "Serasah berpasir di bawah pohon", -150, -450)
    woodland = nodes.mix(1, woodland, (.54, .58, .40, 1), "Nada lantai hutan", 75, -470, "MULTIPLY")
    grass_and_woodland = nodes.mix(under, vegetation, woodland, "Batas hutan", 300, 320)
    road_trim = nodes.mix(patches, (.74, .74, .69, 1), (.99, .93, .81, 1), "Tanah basah dan kering", -160, -830)
    loose_grit = nodes.mix(.35, dirt, grit, "Pasir halus di bahu jalan", 60, -2950)
    worn_ground = nodes.mix(patches, dirt, loose_grit, "Tanah padat dan pasir halus", 290, -2950)
    road = nodes.mix(.68, worn_ground, road_trim, "Warna badan jalan", 60, -850, "MULTIPLY")
    path = nodes.mix(separate.outputs["Red"], grass_and_woodland, road, "Jalur tanah", 525, 320)
    rock_color = nodes.mix(patches, stone, stone_b, "Batu tanpa regangan lereng", 300, -900)
    rock_color = nodes.mix(1, rock_color, (.76, .87, .97, 1), "Rona batu abu", 530, -930, "MULTIPLY")
    color = nodes.mix(separate.outputs["Blue"], path, rock_color, "Rumput, jalan, tebing", 755, 320)
    map_normal = nodes.mix(patches, grass_n, meadow_n, "Campuran normal rumput", 15, -1280)
    core_normal = nodes.normal(map_normal, .55, 265, -1200)
    ground_normal = nodes.normal(dirt_n, .60, 265, -1420)
    land_normal = nodes.mix(separate.outputs["Red"], core_normal, ground_normal, "Normal jalur", 510, -1240)
    bump = nodes.node("ShaderNodeBump", "Relief batu triplanar", 510, -705)
    bump.inputs["Strength"].default_value = .42
    bump.inputs["Distance"].default_value = .28
    nodes.set(bump.inputs["Height"], rock_color)
    normal = nodes.mix(separate.outputs["Blue"], land_normal, bump.outputs[0], "Relief lereng", 755, -405)
    rough = nodes.mix(patches, grass_r, meadow_r, "Kekasaran padang", 280, -270)
    rough = nodes.mix(separate.outputs["Red"], rough, dirt_r, "Kekasaran jalur", 515, -180)
    rough = nodes.mix(separate.outputs["Blue"], rough, (.80, .80, .80, 1), "Kekasaran tebing", 755, -60)
    bsdf = nodes.node("ShaderNodeBsdfPrincipled", "Medan foto PBR", 1000, 300)
    nodes.set(bsdf.inputs["Base Color"], color)
    nodes.set(bsdf.inputs["Normal"], normal)
    nodes.set(bsdf.inputs["Roughness"], rough)
    out = nodes.node("ShaderNodeOutputMaterial", "Permukaan", 1320, 300)
    nodes.set(out.inputs["Surface"], bsdf.outputs[0])


def grove_points(data, rng):
    """Tree positions from puncak_layout (Tools/puncak_surface_masks.py), in rotation pairs."""
    trees = json.loads((OUTPUT / "dataran/pohon.json").read_text(encoding="utf-8"))
    return [tuple(p) for p in trees["pairs"]]


def paint_forest_floor(points, path):
    size = 1024
    floor = np.zeros((size, size), np.float32)
    for x, y in points:
        u, v = round(x + 512), round(y + 512)
        reach = 15
        r0, r1 = max(0, v - reach), min(size, v + reach + 1)
        c0, c1 = max(0, u - reach), min(size, u + reach + 1)
        yy, xx = np.ogrid[r0:r1, c0:c1]
        strength = np.maximum(0, 1 - np.hypot(xx - u, yy - v) / reach)
        floor[r0:r1, c0:c1] += strength ** 1.7 * .72
    image = bpy.data.images.new("Lantai hutan | Mask", size, size, alpha=False)
    image.colorspace_settings.name = "Non-Color"
    pixels = np.ones((size, size, 4), np.float32)
    pixels[:, :, :3] = np.clip(floor[..., None], 0, .98)
    image.pixels.foreach_set(pixels.ravel())
    image.file_format = "PNG"
    image.filepath_raw = str(path)
    image.save()


def spruce_variant(letter):
    src = LIBRARY / f"enviroment/spruce-norwegia/unity/{letter}.glb"
    before = set(bpy.data.objects)
    bpy.ops.import_scene.gltf(filepath=str(src))
    bpy.context.view_layer.update()
    objects = set(bpy.data.objects) - before
    prototype = bpy.data.collections.new(f"Spruce Norwegia {letter}")
    for obj in tuple(objects):
        if obj.type == "MESH":
            w = obj.matrix_world.copy()
            obj.parent = None
            obj.matrix_world = w
            for coll in list(obj.users_collection):
                coll.objects.unlink(obj)
            prototype.objects.link(obj)
    bpy.data.batch_remove([obj for obj in objects if obj.type != "MESH"])
    return prototype


def alder_variant(letter):
    src = LIBRARY / f"enviroment/tree/Tree_Black_Alder_01_{letter}.usd"
    before = set(bpy.data.objects)
    bpy.ops.wm.usd_import(filepath=str(src), import_skeletons=False)
    bpy.context.view_layer.update()
    objects = set(bpy.data.objects) - before
    trunk = next(obj for obj in objects if obj.type == "MESH" and obj.name.startswith("Tree_Black_Alder"))
    canopy = next(obj for obj in objects if obj.type == "POINTCLOUD")
    points = [canopy.matrix_world @ p.co for p in canopy.data.points]
    prototype = bpy.data.collections.new(f"Fab Black Alder {letter}")
    wood = trunk.data.copy()
    wood.transform(trunk.matrix_world)
    wood.materials.clear()
    bark, shader = material("Alder | Kulit batang", (.083, .062, .040), roughness=.87)
    nodes = bark.node_tree
    local = nodes.nodes.new("ShaderNodeTexCoord")
    noise = nodes.nodes.new("ShaderNodeTexNoise")
    noise.inputs["Scale"].default_value = 18
    nodes.links.new(local.outputs["Object"], noise.inputs["Vector"])
    ramp = nodes.nodes.new("ShaderNodeValToRGB")
    ramp.color_ramp.elements[0].color = (.037, .029, .024, 1)
    ramp.color_ramp.elements[1].color = (.147, .12, .083, 1)
    nodes.links.new(noise.outputs["Fac"], ramp.inputs[0])
    nodes.links.new(ramp.outputs[0], shader.inputs["Base Color"])
    display = bpy.data.objects.new("Batang dan cabang | Megaplants", wood)
    wood.materials.append(bark)
    bpy.context.scene.collection.objects.link(display)
    merge = display.modifiers.new("Satukan seam batang", "WELD")
    merge.merge_threshold = .002
    simplify = display.modifiers.new("Silinder dan cabang ringan", "DECIMATE")
    simplify.ratio = min(.25, 1900 / len(wood.polygons))
    bpy.context.view_layer.objects.active = display
    bpy.ops.object.modifier_apply(modifier=merge.name)
    bpy.ops.object.modifier_apply(modifier=simplify.name)
    bpy.context.scene.collection.objects.unlink(display)
    prototype.objects.link(display)

    # Use the authored twig locations from USD. Build a light folded-leaf canopy,
    # since the USD bundle has individual high-poly twigs and no image textures.
    leaves = bpy.data.meshes.new(f"Daun alder {letter}")
    vertices, triangles = [], []
    rng = random.Random(ord(letter) * 145)
    for point in rng.sample(points, min(len(points), 360)):
        if point.z < 4.7:
            continue
        for _ in range(5):
            origin = point + Vector(tuple(rng.uniform(-.48, .48) for _ in range(3)))
            a = rng.uniform(0, math.tau)
            axis = Vector((math.cos(a), math.sin(a), rng.uniform(-.53, .53))).normalized()
            side = Vector((-math.sin(a), math.cos(a), rng.uniform(-.9, .9))).normalized()
            l = rng.uniform(.19, .37)
            size = len(vertices)
            vertices.extend((origin + axis * l, origin + side * l * .48,
                             origin - axis * l, origin - side * l * .48, origin + Vector((0, 0, l * .18))))
            triangles.extend(((size, size+1, size+4), (size+1, size+2, size+4),
                              (size+2, size+3, size+4), (size+3, size, size+4)))
    leaves.from_pydata(vertices, [], triangles)
    for idx, color in enumerate(((.10, .23, .043), (.07, .16, .038), (.15, .25, .057), (.2, .31, .079))):
        foliage, _ = material(f"Alder | Daun {idx + 1}", color, roughness=.81)
        leaves.materials.append(foliage)
    for face in leaves.polygons:
        face.material_index = (face.index // 4) % 4
    canopy_mesh = bpy.data.objects.new("Tajuk hasil rekonstruksi", leaves)
    prototype.objects.link(canopy_mesh)
    bpy.data.batch_remove(list(objects))
    return prototype


def scatter_trees(parent, data, points, rng):
    spruce = [spruce_variant(letter) for letter in "ABCF"]
    alder = [alder_variant(letter) for letter in "BC"]
    all_count = {prototype.name: 0 for prototype in spruce + alder}
    for index in range(0, len(points), 2):
        prototype = rng.choice(alder if rng.random() < .19 else spruce)
        yaw = rng.uniform(0, math.tau)
        scale = rng.uniform(.70, 1.13)
        for i in range(2):
            x, y = points[index + i]
            instance = bpy.data.objects.new(f"{prototype.name} | {index + i + 1:03d}", None)
            instance.instance_type = "COLLECTION"
            instance.instance_collection = prototype
            instance.empty_display_size = .5
            instance.location = (x, y, ground_height(data, x, y) - .15)
            instance.rotation_euler[2] = yaw + i * math.pi
            instance.scale = (scale,) * 3
            parent.objects.link(instance)
            all_count[prototype.name] += 1
    return all_count


def main():
    bpy.ops.wm.open_mainfile(filepath=str(OUTPUT / "puncak-hijau.blend"))
    scene = bpy.context.scene
    data = json.loads((MAP / "Map.json").read_text())
    rng = random.Random(data["seed"] + 18)
    points = grove_points(data, rng)
    print(f"Puncak: {len(points)} pohon", flush=True)
    layers = collection(scene.collection, "Rumpun hutan | Spruce dan Black Alder")
    tree_counts = scatter_trees(layers, data, points, rng)

    forest = SOURCES / "LantaiHutan.png"
    paint_forest_floor(points, forest)

    def poly(name):
        return tuple(SOURCES / f"{name}_{ch}_2k.jpg" for ch in ("diff", "nor_gl", "rough"))

    def fab(name, fallback):
        bundle = tuple(SOURCES / f"{name}_{channel}.png" for channel in ("BaseColor", "Normal", "Roughness"))
        return bundle if all(p.is_file() for p in bundle) else fallback

    wadi = RESOURCES / "wadi"
    meadow = fab("FabMossyGrass", poly("leafy_grass"))
    soil = fab("FabForestPath", (wadi / "MudSurface.png", wadi / "MudNormal.png", wadi / "MudSurface.png"))
    rock = (LIBRARY / "peta/lembah-karang/polyhaven/rock_face_03_diff_2k.jpg", None, None)
    sand = (wadi / "SandSurface.png", None, None)
    chosen = (poly("grass_ground"), meadow, soil, rock, sand)
    terrain_mat = bpy.data.materials.get("Rumput, jalan tanah, dan batu | Puncak Hijau")
    paint_terrain(terrain_mat, forest, chosen)

    scene.view_settings.exposure = .08
    bpy.data.lights["Matahari hangat"].energy = 2.35
    scene.world.node_tree.nodes.get("Background").inputs["Strength"].default_value = .45
    scene.cycles.samples = 16
    scene.render.resolution_x, scene.render.resolution_y = 1600, 900
    for screen in bpy.data.screens:
        for area in screen.areas:
            if area.type == "VIEW_3D":
                area.spaces.active.region_3d.view_camera_zoom = 25
    note = bpy.data.texts.get("Puncak Hijau | Cara melihat")
    if note:
        note.write("\nRevisi hutan memakai foto PBR dan pohon yang diinstansikan.\n"
                   "Model Black Alder memakai cabang dari USD Fab dan tajuk ringan yang dibuat ulang.\n")

    grove_camera = make_camera(bpy.data.collections["Kamera dan pencahayaan"], "05 | Rumpun hutan",
                               (-300, 420, 6), 175, 44, -18)
    scene.camera = bpy.data.objects["01 | Seluruh medan"]
    bpy.ops.file.pack_all()
    bpy.context.preferences.filepaths.save_version = 0
    scene.render.filepath = "//puncak-hijau-hutan-overview.png"
    bpy.ops.wm.save_as_mainfile(filepath=str(OUTPUT / "puncak-hijau-hutan.blend"))
    (OUTPUT / "puncak-hijau-hutan-data.json").write_text(json.dumps({
        "trees": tree_counts,
        "materials": [[str(path) for path in maps if path] for maps in chosen],
        "seed": data["seed"] + 18,
    }, indent=2), encoding="utf-8")
    for camera, suffix in (("01 | Seluruh medan", "overview"), ("02 | Bukit tengah dan ramp", "bukit"),
                           ("04 | Tepi barat dan deposit", "tepi-barat"), (grove_camera.name, "pepohonan")):
        scene.camera = bpy.data.objects[camera]
        scene.render.filepath = str(OUTPUT / f"puncak-hijau-hutan-{suffix}.png")
        bpy.ops.render.render(write_still=True)


if __name__ == "__main__":
    main()
