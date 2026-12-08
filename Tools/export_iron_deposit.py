"""Run on the Iron deposit .blend to bake and export its Unity test assets."""

import array
from pathlib import Path
import struct
import sys

import bpy
import numpy as np


sys.path.insert(0, str(Path(__file__).resolve().parent))
from build_iron_deposit import marker as build_markers

DEST = Path(__file__).resolve().parents[1] / "Assets/Resources/PathTest"
scene = bpy.context.scene
scene.render.engine = "CYCLES"
scene.cycles.samples = 12


def select(obj):
    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj


def project(obj):
    uv = obj.data.uv_layers.new(name="Atlas")
    for loop, item in zip(obj.data.loops, uv.data):
        co = obj.data.vertices[loop.vertex_index].co
        item.uv = co.x / 8 + 0.5, co.y / 8 + 0.5


def unwrap(obj):
    for polygon in obj.data.polygons:
        polygon.select = True
    select(obj)
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.uv.smart_project(angle_limit=1.05, island_margin=0.018, correct_aspect=True)
    bpy.ops.object.mode_set(mode="OBJECT")


def bake(obj, name, resolution, kind, color=False, source=None):
    select(obj)
    material = obj.data.materials[0]
    tree = material.node_tree
    output = next(node for node in tree.nodes if node.type == "OUTPUT_MATERIAL")
    root = output.inputs["Surface"].links[0].from_socket
    image = bpy.data.images.new(name, resolution, resolution, alpha=True, float_buffer=False)
    image.colorspace_settings.name = "sRGB" if color else "Non-Color"
    target = tree.nodes.new("ShaderNodeTexImage")
    target.image = image
    tree.nodes.active = target
    if source is not None:
        emission = tree.nodes.new("ShaderNodeEmission")
        tree.links.new(source, emission.inputs["Color"])
        tree.links.new(emission.outputs[0], output.inputs["Surface"])
    try:
        bpy.ops.object.bake(type=kind, margin=12)
    finally:
        if source is not None:
            tree.nodes.remove(emission)
            tree.links.new(root, output.inputs["Surface"])
        tree.nodes.remove(target)
    return image


def png(image):
    image.filepath_raw = str(DEST / (image.name + ".png"))
    image.file_format = "PNG"
    image.save()


def pack_alpha(base, source, channel):
    size = len(base.pixels)
    source_values, pixels = np.empty(size, np.float32), np.empty(size, np.float32)
    source.pixels.foreach_get(source_values)
    base.pixels.foreach_get(pixels)
    pixels[3::4] = source_values[channel::4]
    base.pixels.foreach_set(pixels)


def write_mesh(stream, name, obj, color):
    mesh = obj.data
    mesh.calc_loop_triangles()
    uvs = mesh.uv_layers.active
    name = name.encode("utf-8")
    lookup, vertices, faces = {}, array.array("f"), array.array("I")
    for triangle in mesh.loop_triangles:
        a, b, c = triangle.loops
        for loop in (a, c, b):
            point = mesh.loops[loop].vertex_index
            p = mesh.vertices[point].co
            n = mesh.corner_normals[loop].vector
            uv = uvs.data[loop].uv if uvs else (0, 0)
            key = point, *n, *uv
            if key not in lookup:
                lookup[key] = len(vertices) // 8
                vertices.extend((p.x, p.z, p.y, n.x, n.z, n.y, *uv))
            faces.append(lookup[key])
    stream.write(struct.pack("<I", len(name)))
    stream.write(name)
    stream.write(struct.pack("<5f2I", *color, 0.0, 0.0, len(lookup), len(faces)))
    vertices.tofile(stream)
    faces.tofile(stream)


ore = next(obj for obj in scene.objects if obj.name.startswith("Bijih |"))
soil = next(obj for obj in scene.objects if obj.name.startswith("Tanah |"))
markers = bpy.data.collections["PENANDA STRATEGIS | opsional"]
for item in list(markers.objects):
    bpy.data.objects.remove(item, do_unlink=True)
build_markers(markers, ore.parent)

unwrap(ore)
project(soil)
ore_shader = next(node for node in ore.data.materials[0].node_tree.nodes if node.type == "BSDF_PRINCIPLED")
soil_shader = next(node for node in soil.data.materials[0].node_tree.nodes if node.type == "BSDF_PRINCIPLED")
png(bake(ore, "IronOre", 1024, "EMIT", color=True, source=ore_shader.inputs["Base Color"].links[0].from_socket))
png(bake(ore, "IronOreNormal", 1024, "NORMAL"))
tree = ore.data.materials[0].node_tree
smoothness = tree.nodes.new("ShaderNodeMath")
smoothness.operation = "SUBTRACT"
smoothness.inputs[0].default_value = 1.0
tree.links.new(ore_shader.inputs["Roughness"].links[0].from_socket, smoothness.inputs[1])
channels = tree.nodes.new("ShaderNodeCombineColor")
tree.links.new(ore_shader.inputs["Metallic"].links[0].from_socket, channels.inputs[0])
tree.links.new(smoothness.outputs[0], channels.inputs[2])
metal = bake(ore, "IronOreMetal", 1024, "EMIT", source=channels.outputs[0])
pack_alpha(metal, metal, 2)
png(metal)
base = bake(soil, "IronSoil", 512, "EMIT", color=True, source=soil_shader.inputs["Base Color"].links[0].from_socket)
alpha = bake(soil, "IronSoilAlpha", 512, "EMIT", source=soil_shader.inputs["Alpha"].links[0].from_socket)
pack_alpha(base, alpha, 0)
png(base)
with (DEST / "IronDeposit.bytes").open("wb") as stream:
    stream.write(struct.pack("<I", 2 + len(markers.objects)))
    write_mesh(stream, "ore", ore, (1, 1, 1))
    write_mesh(stream, "soil", soil, (1, 1, 1))
    for marker in markers.objects:
        material = marker.data.materials[0]
        write_mesh(stream, "marker-" + marker.name, marker, material.diffuse_color[:3])
