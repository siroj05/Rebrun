"""Export the Blender trees and rocks of Puncak Hijau for Unity (run in background Blender).

Reads ../blender-assets/peta/puncak-hijau/dataran/puncak-hijau-dataran.blend and writes
Assets/Resources/PathTest/puncak/Flora.bytes plus the textures in .../puncak/Flora/,
and puts every trunk into Map.json "trees" so Recoil blocks the same spots (run it after make_puncak.py).
blender -b --python Tools/export_puncak_flora.py

Flora.bytes (little endian):
  "FLR1", u32 prototypes; per prototype:
    str name, u32 parts; per part: str texture ("" = none), 4f linear colour, u32 flags (1 alpha clip, 2 two-sided),
      f smoothness, u32 vertices, u32 indices, vertices x 8f (position, normal, uv), indices x u32
    u32 instances, instances x 12f (Unity-space 3x4 matrix, row major)
Blender (x, y, z) is Unity (x, z, y); triangle winding flips with the handedness.
"""

import json
import re
import struct
import sys
from pathlib import Path

import bpy
import numpy as np

PROJECT = Path(__file__).resolve().parents[1]
SOURCE = PROJECT.parent / "blender-assets/peta/puncak-hijau/dataran/puncak-hijau-dataran.blend"
OUT = PROJECT / "Assets/Resources/PathTest/puncak"
TEXTURES = OUT / "Flora"
SWAP = [0, 2, 1, 3]
MAX_TEXTURE = 1024


# Unity budget per prototype (the Blender review meshes stay untouched).
TRUNK_TRIS, ROCK_TRIS, LEAF_KEEP, LEAF_GROW = 200, 120, 3, 1.5
# Recoil blocking radius (m) around each trunk: full trees and saplings (scale < 0.6).
TRUNK_BLOCK, SMALL_BLOCK = 2.2, 1.6


def wanted(obj):
    for coll in obj.users_collection:
        if coll.name.startswith(("Spruce Norwegia", "Fab Black Alder")):
            return coll.name
    return None


def upstream(socket, kinds):
    seen, todo = set(), [socket]
    while todo:
        s = todo.pop()
        for link in s.links:
            node = link.from_node
            if node in seen:
                continue
            seen.add(node)
            if node.type in kinds:
                return node
            todo.extend(i for i in node.inputs if i.is_linked)
    return None


def export_texture(image):
    name = re.sub(r"[^A-Za-z0-9_-]+", "_", Path(image.name).stem)[:48]
    target = TEXTURES / (name + ".png")
    if not target.exists():
        copy = image.copy()
        w, h = copy.size
        if max(w, h) > MAX_TEXTURE:
            k = MAX_TEXTURE / max(w, h)
            copy.scale(max(1, int(w * k)), max(1, int(h * k)))
        copy.file_format = "PNG"
        copy.save(filepath=str(target))
        bpy.data.images.remove(copy)
    return name


def material_info(mat):
    info = {"texture": "", "color": (0.3, 0.3, 0.3, 1.0), "flags": 0, "smoothness": 0.15}
    if mat is None or not mat.use_nodes:
        return info
    bsdf = next((n for n in mat.node_tree.nodes if n.type == "BSDF_PRINCIPLED"), None)
    if bsdf is None:
        return info
    base = bsdf.inputs["Base Color"]
    if base.is_linked:
        tex = upstream(base, {"TEX_IMAGE"})
        if tex is not None and tex.image is not None:
            info["texture"] = export_texture(tex.image)
            info["color"] = (1.0, 1.0, 1.0, 1.0)
        else:
            ramp = upstream(base, {"VALTORGB"})
            if ramp is not None:
                cols = np.array([e.color[:] for e in ramp.color_ramp.elements])
                info["color"] = tuple(cols.mean(0))
    else:
        info["color"] = tuple(base.default_value)
    rough = bsdf.inputs["Roughness"]
    if not rough.is_linked:
        info["smoothness"] = 1.0 - float(rough.default_value)
    alpha = bsdf.inputs["Alpha"]
    if alpha.is_linked or getattr(mat, "surface_render_method", "DITHERED") == "BLENDED" and alpha.default_value < 1:
        info["flags"] |= 1 | 2
    return info


def decimated(mesh, target):
    """A copy of `mesh` collapsed to about `target` triangles."""
    tris = sum(len(p.vertices) - 2 for p in mesh.polygons)
    temp = bpy.data.objects.new("_decimate", mesh.copy())
    bpy.context.scene.collection.objects.link(temp)
    if tris > target:
        mod = temp.modifiers.new("d", "DECIMATE")
        mod.ratio = target / tris
    graph = bpy.context.evaluated_depsgraph_get()
    result = bpy.data.meshes.new_from_object(temp.evaluated_get(graph))
    bpy.data.objects.remove(temp)
    return result


def thin_leaves(vertices):
    """Keep every LEAF_KEEP-th folded leaf (4 triangles each) and enlarge it to hold the canopy volume."""
    leaves = vertices.reshape(-1, 12, 8)[::LEAF_KEEP].copy()
    centre = leaves[:, :, :3].mean(1, keepdims=True)
    leaves[:, :, :3] = centre + (leaves[:, :, :3] - centre) * LEAF_GROW
    return leaves.reshape(-1, 8)


def mesh_parts(mesh, materials, kind):
    mesh.calc_loop_triangles()
    co = np.array([v.co[:] for v in mesh.vertices], np.float32)
    normals = np.array([n.vector[:] for n in mesh.corner_normals], np.float32)
    uv_layer = mesh.uv_layers.active
    uvs = np.array([d.uv[:] for d in uv_layer.data], np.float32) if uv_layer else None
    groups = {}
    for tri in mesh.loop_triangles:
        groups.setdefault(tri.material_index, []).append(tri)
    parts = []
    for index, tris in sorted(groups.items()):
        loops = np.array([t.loops[:] for t in tris], np.int64)[:, (0, 2, 1)].ravel()
        verts = np.array([t.vertices[:] for t in tris], np.int64)[:, (0, 2, 1)].ravel()
        pos = co[verts][:, (0, 2, 1)]
        nor = normals[loops][:, (0, 2, 1)]
        if uvs is not None:
            uv = uvs[loops]
        else:  # box projection for the procedural rocks
            axis = np.abs(nor).argmax(1)
            uv = np.where(axis[:, None] == 1, pos[:, (0, 2)], np.where(axis[:, None] == 0, pos[:, (2, 1)], pos[:, (0, 1)])) / 1.6
        mat = materials[index] if index < len(materials) else None
        info = material_info(mat)
        vertices = np.concatenate([pos, nor, uv], 1).astype("<f4")
        if kind == "canopy":
            vertices = thin_leaves(vertices)
        parts.append((info, vertices, np.arange(len(vertices), dtype="<u4")))
    return parts


def prototype_mesh(key, source):
    """(mesh, materials, kind) for Unity: trees from collection instances, rocks from geometry-node instances."""
    if key.startswith("Pecahan singkapan"):
        mesh = bpy.data.meshes[key]
        return decimated(mesh, ROCK_TRIS), list(mesh.materials), "rock"
    materials = [slot.material for slot in source.material_slots]
    mesh = bpy.data.meshes.new_from_object(source.evaluated_get(bpy.context.evaluated_depsgraph_get()))
    if key.startswith("Batang dan cabang"):
        return decimated(mesh, TRUNK_TRIS), materials, "trunk"
    if key.startswith("Tajuk hasil rekonstruksi"):
        return mesh, materials, "canopy"
    return mesh, materials, "tree"


def wstr(stream, text):
    data = text.encode("utf-8")
    stream.write(struct.pack("<I", len(data)) + data)


def main():
    bpy.ops.wm.open_mainfile(filepath=str(SOURCE))
    TEXTURES.mkdir(parents=True, exist_ok=True)
    for stale in TEXTURES.glob("*.png"):
        stale.unlink()
    depsgraph = bpy.context.evaluated_depsgraph_get()
    groups = {}
    for inst in depsgraph.object_instances:
        if not inst.is_instance:
            continue
        holder = inst.instance_object.original
        if holder.name.startswith("Batu lereng") and inst.object.type == "MESH":
            key, source, group = inst.object.data.original.name, None, "Batu"
        elif holder.type == "MESH" and wanted(holder) is not None:
            key, source, group = holder.name, holder, wanted(holder)
        else:
            continue
        m = np.array(inst.matrix_world, np.float32)[np.ix_(SWAP, SWAP)]
        groups.setdefault(key, (source, group, []))[2].append(m[:3].ravel())
    report = {"prototypes": {}, "instances": 0, "triangles_all_instances": 0}
    with (OUT / "Flora.bytes").open("wb") as stream:
        stream.write(b"FLR1" + struct.pack("<I", len(groups)))
        for name, (source, group, matrices) in sorted(groups.items()):
            mesh, materials, kind = prototype_mesh(name, source)
            parts = mesh_parts(mesh, materials, kind)
            wstr(stream, f"{group} | {name}")
            stream.write(struct.pack("<I", len(parts)))
            tris = 0
            for info, vertices, indices in parts:
                wstr(stream, info["texture"])
                stream.write(struct.pack("<4fIf2I", *info["color"], info["flags"], info["smoothness"],
                                         len(vertices), len(indices)))
                stream.write(vertices.tobytes())
                stream.write(indices.tobytes())
                tris += len(indices) // 3
            stream.write(struct.pack("<I", len(matrices)))
            stream.write(np.asarray(matrices, "<f4").tobytes())
            report["prototypes"][name] = {"group": group, "triangles": tris, "instances": len(matrices),
                                          "parts": [(p[0]["texture"], p[0]["flags"]) for p in parts]}
            report["instances"] += len(matrices)
            report["triangles_all_instances"] += tris * len(matrices)
    # Recoil blockers: one per trunk, at the same spot Unity draws it (see raster_mask in test_recoil_paths.py).
    trees = {}
    for name, (source, group, matrices) in groups.items():
        if group == "Batu" or not name.startswith("Batang"):
            continue
        for row in matrices:
            m = np.asarray(row).reshape(3, 4)
            scale = float(np.linalg.norm(m[:, 0]))
            x, z = round(float(m[0, 3]), 2), round(float(m[2, 3]), 2)
            trees[(x, z)] = [x, z, TRUNK_BLOCK if scale >= 0.6 else SMALL_BLOCK]
    map_path = OUT / "Map.json"
    config = json.loads(map_path.read_text(encoding="utf-8"))
    config["trees"] = sorted(trees.values())
    map_path.write_text(json.dumps(config, separators=(",", ":")), encoding="utf-8")
    report["recoil_trees"] = len(trees)
    (PROJECT / "Logs/Pathfinding/puncak-flora.json").write_text(json.dumps(report, indent=1), encoding="utf-8")
    print(json.dumps(report, indent=1))


if __name__ == "__main__":
    main()
    sys.exit(0)
