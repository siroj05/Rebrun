"""Run in Blender with Galangan Runtuh open. Exports the Unity test assets."""
import array
import json
from pathlib import Path
import struct

import bpy
from mathutils import Matrix, Vector

project = Path(__file__).resolve().parents[1]
source = Path(bpy.data.filepath)
target = project / "Assets/Resources/PathTest"
scratch = project / "Logs/Pathfinding"
terrain = bpy.context.scene.objects["Medan kontinu 2 m"]
world_objects = [o for o in bpy.context.scene.objects if o.type == "MESH"]
config = json.loads((source.parent / "data-peta.json").read_text())
unit_path = source.parent / "unit-test/riot-tank-f2.blend"

# Approximate the solid prop paints in URP. Terrain uses its original node graph.
palette = {
    "Beton gelap": (.24, .23, .19), "Beton tua": (.47, .44, .35), "Baja": (.29, .20, .14),
    "Seng tua": (.25, .31, .22), "Bata rusak": (.39, .24, .17), "Cat jalur": (.67, .52, .26),
    "Batu": (.36, .39, .28), "Batang": (.27, .19, .12), "Jarum pinus | 1": (.17, .26, .14),
    "Jarum pinus | 2": (.22, .32, .16), "Jarum pinus | 3": (.26, .36, .19),
    "Penanda awal biru": (.20, .48, .73), "Penanda awal merah": (.70, .27, .21),
    "Bijih besi": (.48, .28, .14),
}


def mesh_record(obj, matrix, graph):
    evaluated = obj.evaluated_get(graph)
    mesh = evaluated.to_mesh()
    normals = matrix.to_3x3().inverted().transposed()
    mesh.calc_loop_triangles()
    # Use corner normals to preserve Blender's sharp edges.
    records, indices, lookup = array.array("f"), array.array("I"), {}
    for tri in mesh.loop_triangles:
        for loop in (tri.loops[0], tri.loops[2], tri.loops[1]):
            index = mesh.loops[loop].vertex_index
            p = matrix @ mesh.vertices[index].co
            n = (normals @ mesh.corner_normals[loop].vector).normalized()
            key = (index, *n)
            if key not in lookup:
                lookup[key] = len(records) // 8
                records.extend((p.x, p.z, p.y, n.x, n.z, n.y, (p.x+192)/384, (p.y+160)/320))
            indices.append(lookup[key])
    evaluated.to_mesh_clear()
    return records, indices


def write_bundle(path, entries, graph):
    with path.open("wb") as stream:
        stream.write(struct.pack("<I", len(entries)))
        for obj, matrix, color, metal, smoothness in entries:
            records, indices = mesh_record(obj, matrix, graph)
            name = obj.name.encode("utf-8")
            stream.write(struct.pack("<I", len(name)))
            stream.write(name)
            stream.write(struct.pack("<5f2I", *color, metal, smoothness, len(records)//8, len(indices)))
            records.tofile(stream)
            indices.tofile(stream)


def export_units():
    with bpy.data.libraries.load(str(unit_path)) as (src, dst):
        names = [name for name in src.objects if name not in {"Camera", "Light"}]
        dst.objects = names
    root = bpy.data.collections.new("Unity temporary unit export")
    bpy.context.scene.collection.children.link(root)
    objects = [obj for obj in dst.objects if obj and obj.type == "MESH"]
    try:
        for obj in objects:
            root.objects.link(obj)
        graph = bpy.context.evaluated_depsgraph_get()
        graph.update()
        print("UNIT", [(o.name, tuple(o.dimensions), tuple(o.location)) for o in objects])
        corners = [obj.matrix_world @ Vector(v) for obj in objects for v in obj.bound_box]
        # This blockout's muzzle (Cylinder.001) faces Blender -Y.
        hull = max(objects, key=lambda item: item.dimensions.x * item.dimensions.y * item.dimensions.z)
        center = sum((hull.matrix_world @ Vector(v) for v in hull.bound_box), Vector()) / 8
        minimum = min(p.z for p in corners)
        rotation = Matrix.Rotation(3.14159265, 4, "Z")
        origin = rotation @ Matrix.Translation((-center.x, -center.y, -minimum))
        shades = [(.28,.32,.24), (.19,.21,.18), (.31,.34,.27), (.20,.23,.19)]
        entries = [(o, origin @ o.matrix_world, shades[i % len(shades)], .48, .35) for i,o in enumerate(objects)]
        write_bundle(target / "RiotTankF2.bytes", entries, graph)
    finally:
        bpy.data.collections.remove(root)
        for obj in objects:
            bpy.data.objects.remove(obj, do_unlink=True)


def render_ground():
    original = bpy.context.scene
    temporary = bpy.data.scenes.new("Unity terrain base color export")
    copy = terrain.copy()
    copy.data = terrain.data.copy()
    material = terrain.data.materials[0].copy()
    copy.data.materials[0] = material
    temporary.collection.objects.link(copy)
    camera_data = bpy.data.cameras.new("Top down export")
    camera = bpy.data.objects.new("Top down export", camera_data)
    temporary.collection.objects.link(camera)
    camera.location.z = 100
    camera_data.type = "ORTHO"
    camera_data.ortho_scale = 384
    camera_data.clip_end = 200
    temporary.camera = camera
    nodes, links = material.node_tree.nodes, material.node_tree.links
    surface = next(n for n in nodes if n.type == "OUTPUT_MATERIAL")
    base = next(n for n in nodes if n.type == "BSDF_PRINCIPLED").inputs["Base Color"]
    emission = nodes.new("ShaderNodeEmission")
    if base.is_linked:
        links.new(base.links[0].from_socket, emission.inputs["Color"])
    else:
        emission.inputs["Color"].default_value = base.default_value
    links.new(emission.outputs[0], surface.inputs["Surface"])
    temporary.render.engine = "BLENDER_EEVEE"
    temporary.render.resolution_x, temporary.render.resolution_y = 2304, 1920
    temporary.render.resolution_percentage = 100
    temporary.render.image_settings.file_format = "PNG"
    temporary.render.image_settings.color_mode = "RGB"
    temporary.view_settings.view_transform = "Standard"
    temporary.render.filepath = str(target / "Ground.png")
    try:
        bpy.ops.render.render(write_still=True, scene=temporary.name)
    finally:
        bpy.data.scenes.remove(temporary)
        bpy.data.objects.remove(camera, do_unlink=True)
        bpy.data.cameras.remove(camera_data)
        mesh = copy.data
        bpy.data.objects.remove(copy, do_unlink=True)
        bpy.data.meshes.remove(mesh)
        bpy.data.materials.remove(material)
        assert bpy.context.scene == original


graph = bpy.context.evaluated_depsgraph_get()
entries = [(terrain, terrain.matrix_world, (1.,1.,1.), 0., .09)]
for obj in world_objects:
    if obj == terrain or obj.hide_render:
        continue
    color = next((value for name, value in palette.items() if obj.name.startswith(name)), (.35,.35,.33))
    entries.append((obj, obj.matrix_world, color, 0.2 if obj.name.startswith(("Baja", "Seng")) else 0., .19))
write_bundle(target / "Galangan.bytes", entries, graph)
grid = {(round(v.co.x), round(v.co.y)): v.co.z for v in terrain.data.vertices}
config["heights"] = [grid[x, y] for y in range(-160, 161, 2) for x in range(-192, 193, 2)]
trunks = bpy.context.scene.objects["Batang pinus"].data
# Ground-level connected components reproduce the forest blockers.
adjacent = [[] for _ in trunks.vertices]
for edge in trunks.edges:
    a, b = edge.vertices
    adjacent[a].append(b)
    adjacent[b].append(a)
remaining = set(range(len(adjacent)))
trees = []
while remaining:
    queue = [remaining.pop()]
    for i in queue:
        for j in adjacent[i]:
            if j in remaining:
                remaining.remove(j)
                queue.append(j)
    points = [trunks.vertices[i].co for i in queue]
    if max(p.z for p in points) - min(p.z for p in points) > 2.5:
        bottom = sorted(points, key=lambda p: p.z)[:5]
        trees.append([sum(p.x for p in bottom)/len(bottom), sum(p.y for p in bottom)/len(bottom)])
config["trees"] = trees
(scratch / "map-source.json").write_text(json.dumps(config))
export_units()
render_ground()
