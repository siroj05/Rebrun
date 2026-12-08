"""Run in Blender after make_desert.py. Builds the source mesh and Unity mesh bundle."""
import array
import json
from pathlib import Path
import struct

import bpy
from mathutils import Vector

project = Path(__file__).resolve().parents[1]
output = project / "Assets/Resources/PathTest/wadi"
source = project.parent / "blender-assets/peta/wadi-merah"
config = json.loads((output / "Map.json").read_text(encoding="utf-8"))
width, depth, step = config["width"], config["depth"], config["grid"]
columns, rows = width // step + 1, depth // step + 1
heights = config["heights"]

scene = bpy.data.scenes.new("Wadi Merah")
bpy.context.window.scene = scene
scene.unit_settings.system = "METRIC"
terrain_collection = bpy.data.collections.new("Medan Gurun")
scene.collection.children.link(terrain_collection)

vertices = [(c * step - width / 2, r * step - depth / 2, heights[r * columns + c])
            for r in range(rows) for c in range(columns)]
faces = []
for r in range(rows - 1):
    for c in range(columns - 1):
        a = r * columns + c
        b = a + columns
        faces.extend(((a, a + 1, b + 1), (a, b + 1, b)))
mesh = bpy.data.meshes.new("Gurun 2 m")
mesh.from_pydata(vertices, [], faces)
mesh.update()
ground = bpy.data.objects.new("Medan Wadi Merah", mesh)
terrain_collection.objects.link(ground)
uv = mesh.uv_layers.new(name="Peta")
for polygon in mesh.polygons:
    polygon.use_smooth = True
    for index in polygon.loop_indices:
        x, y, _ = vertices[mesh.loops[index].vertex_index]
        uv.data[index].uv = (x / width + .5, y / depth + .5)

material = bpy.data.materials.new("Pasir merah dan wadi kering")
nodes, links = material.node_tree.nodes, material.node_tree.links
surface = nodes.get("Principled BSDF")
surface.inputs["Roughness"].default_value = .86
surface.inputs["Metallic"].default_value = 0
albedo = nodes.new("ShaderNodeTexImage")
albedo.label = (source / "texture-source.txt").read_text(encoding="utf-8").strip()
albedo.image = bpy.data.images.load(str(output / "Ground.jpg"))
albedo.image.pack()
links.new(albedo.outputs["Color"], surface.inputs["Base Color"])
coords = nodes.new("ShaderNodeTexCoord")
if config["scannedSurface"]:
    def surface_map(name, coordinates, data=False):
        image = nodes.new("ShaderNodeTexImage")
        image.label = name
        image.image = bpy.data.images.load(str(output / (name + ".png")), check_existing=True)
        if data:
            image.image.colorspace_settings.name = "Non-Color"
        else:
            image.image.alpha_mode = "CHANNEL_PACKED"
        image.image.pack()
        links.new(coordinates, image.inputs["Vector"])
        return image

    def tile_coordinates(size, offset=(0, 0)):
        tile = nodes.new("ShaderNodeVectorMath")
        tile.operation = "MULTIPLY"
        tile.inputs[1].default_value = (width / size, depth / size, 1)
        links.new(coords.outputs["UV"], tile.inputs[0])
        shift = nodes.new("ShaderNodeVectorMath")
        shift.operation = "ADD"
        shift.inputs[1].default_value = (offset[0] - width / (2 * size), offset[1] - depth / (2 * size), 0)
        links.new(tile.outputs["Vector"], shift.inputs[0])
        return shift.outputs["Vector"]

    def mix(a, b, factor, operation="MIX"):
        node = nodes.new("ShaderNodeMixRGB")
        node.blend_type = operation
        for index, value in enumerate((factor, a, b)):
            if isinstance(value, bpy.types.NodeSocket):
                links.new(value, node.inputs[index])
            else:
                node.inputs[index].default_value = value
        return node.outputs["Color"]

    mask = nodes.new("ShaderNodeSeparateColor")
    mask_texture = surface_map("SurfaceMask", coords.outputs["UV"], data=True)
    mask_texture.extension = "EXTEND"
    links.new(mask_texture.outputs["Color"], mask.inputs["Color"])
    mud_weight, tint_weight = mask.outputs["Red"], mask.outputs["Green"]
    sand_uv, mud_uv = tile_coordinates(2.6), tile_coordinates(3.4, (.27, .61))
    sand, mud = surface_map("SandSurface", sand_uv), surface_map("MudSurface", mud_uv)
    color = mix(mix(sand.outputs["Color"], (2.80, 2.55, 1.78, 1), 1, "MULTIPLY"),
                mix(mud.outputs["Color"], (1.06, 1.02, 1.03, 1), 1, "MULTIPLY"), mud_weight)
    coarse = surface_map("MudSurface", tile_coordinates(13.3, (.17, .17)))

    def remap(value, low, high):
        node = nodes.new("ShaderNodeMapRange")
        links.new(value, node.inputs["Value"])
        node.inputs["To Min"].default_value = low
        node.inputs["To Max"].default_value = high
        return node.outputs["Result"]

    coarse_level = nodes.new("ShaderNodeRGBToBW")
    links.new(coarse.outputs["Color"], coarse_level.inputs["Color"])
    color = mix(color, remap(coarse_level.outputs["Val"], .68, 2.38), 1, "MULTIPLY")
    color = mix(color, remap(tint_weight, .80, 1.19), 1, "MULTIPLY")
    color = mix(color, remap(mask.outputs["Blue"], .66, 1.32), 1, "MULTIPLY")
    links.new(color, surface.inputs["Base Color"])
    links.new(mix(sand.outputs["Alpha"], mud.outputs["Alpha"], mud_weight), surface.inputs["Roughness"])

    normal = nodes.new("ShaderNodeNormalMap")
    normal.inputs["Strength"].default_value = .8
    sand_normal = surface_map("SandNormal", sand_uv, data=True)
    mud_normal = surface_map("MudNormal", mud_uv, data=True)
    links.new(mix(sand_normal.outputs["Color"], mud_normal.outputs["Color"], mud_weight), normal.inputs["Color"])
    links.new(normal.outputs["Normal"], surface.inputs["Normal"])
else:
    grain = nodes.new("ShaderNodeTexNoise")
    grain.inputs["Scale"].default_value = 16
    grain.inputs["Detail"].default_value = 2
    links.new(coords.outputs["Object"], grain.inputs["Vector"])
    bump = nodes.new("ShaderNodeBump")
    bump.inputs["Distance"].default_value = .035
    bump.inputs["Strength"].default_value = .28
    links.new(grain.outputs["Fac"], bump.inputs["Height"])
    links.new(bump.outputs["Normal"], surface.inputs["Normal"])
ground.data.materials.append(material)

with (output / "Terrain.bytes").open("wb") as stream:
    label = ground.name.encode("utf-8")
    stream.write(struct.pack("<II", 1, len(label)))
    stream.write(label)
    stream.write(struct.pack("<5f2I", 1, 1, 1, 0, .14, len(vertices), len(faces)*3))
    records = array.array("f")
    for vertex in mesh.vertices:
        x, y, z = vertex.co
        nx, ny, nz = vertex.normal
        records.extend((x, z, y, nx, nz, ny, x / width + .5, y / depth + .5))
    records.tofile(stream)
    array.array("I", (index for a, b, c in faces for index in (a, c, b))).tofile(stream)

world = bpy.data.worlds.new("Langit gurun")
world.use_nodes = True
background = world.node_tree.nodes.get("Background")
background.inputs["Color"].default_value = (.5, .56, .68, 1)
background.inputs["Strength"].default_value = .5
scene.world = world
source_light = bpy.data.lights.new("Matahari sore", "SUN")
source_light.energy = 2.1
source_light.color = (1, .91, .78)
source_light.angle = .06
sun = bpy.data.objects.new(source_light.name, source_light)
scene.collection.objects.link(sun)
sun.rotation_euler = Vector((.52, .64, -.57)).to_track_quat("-Z", "Y").to_euler()


def camera(name, location, focus, scale):
    data = bpy.data.cameras.new(name)
    data.type = "ORTHO"
    data.ortho_scale = scale
    data.clip_end = 2400
    obj = bpy.data.objects.new(name, data)
    scene.collection.objects.link(obj)
    obj.location = location
    obj.rotation_euler = (Vector(focus) - obj.location).to_track_quat("-Z", "Y").to_euler()
    return obj


overview = camera("Kamera RTS", (0, -660, 950), (0, 0, 2), 865)
close = camera("Lereng Wadi", (94, 135, 24), (85, 152, 4), 19)
scene.camera = overview
scene.render.engine = "BLENDER_EEVEE"
scene.render.resolution_x = 1500
scene.render.resolution_y = 1080
scene.render.resolution_percentage = 100
scene.view_settings.view_transform = "AgX"
scene.view_settings.exposure = .28
scene.render.image_settings.file_format = "PNG"
scene.render.filepath = str(source / "wadi-rts.png")
for other in list(bpy.data.scenes):
    if other != scene and other.name == "Scene":
        bpy.data.scenes.remove(other)
bpy.ops.wm.save_as_mainfile(filepath=str(source / "wadi-merah.blend"))
bpy.ops.render.render(write_still=True)
scene.camera = close
scene.render.filepath = str(source / "wadi-lereng.png")
bpy.ops.render.render(write_still=True)
