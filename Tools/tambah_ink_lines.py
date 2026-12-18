"""Ink lines on a finished Recoil tex1 (user 2026-12-18: "medium artillery tambahin ink lines juga").

Same panel lines as the Medium Tank F1 (blender-assets/fraksi-1/medium-tank-f1-t1/susun_tekstur_medium_f1.py,
panel_distance): every sharp crease of the GLB (faces meeting at more than ~40 degrees, edges longer than 7.5 cm) is
drawn in UV space as a dark line about 2.8 texels wide (WIDTH) at 2x the texture size. tex1 is upscaled 2x like the Medium
Tank's (4096 for a 2048 atlas) so the lines stay thin. Team colour (alpha) and emissive (tex2 red) texels are left
alone; wheels and tracks get no lines.

    python Tools/tambah_ink_lines.py <unit.glb> <tex1.png> <tex2.png> <out tex1.png> [--ukuran-asli]

--ukuran-asli keeps tex1's size (lines drawn at 2x and averaged down); used for the batch in Tools/ink_semua_f1.py.
"""
import json
import struct
import sys
from pathlib import Path

import numpy as np
from PIL import Image

PIGMENT = np.array((.036, .045, .057), np.float32)
SKIP = ("roda", "track", "rantai")
# Line edge in texels at 4096 (solid up to the first value, fades out by the second). Medium Tank F1: (.45, 1.44);
# user 2026-12-18 "tebelin lagi": about twice as wide.
WIDTH = (1.2, 2.8)


def smooth(a, b, x):
    t = np.clip((x - a) / (b - a), 0, 1)
    return t * t * (3 - 2 * t)


def panel_distance(path, size):
    """Distance in texels to physical creases on both sides of each UV seam (welded by position first)."""
    glb = Path(path).read_bytes()
    length, = struct.unpack_from("<I", glb, 12)
    doc = json.loads(glb[20:20 + length])
    blob = memoryview(glb)[28 + length:]

    def read(index, dtype, width):
        acc = doc["accessors"][index]
        view = doc["bufferViews"][acc["bufferView"]]
        return np.frombuffer(blob, dtype, acc["count"] * width, view.get("byteOffset", 0)).reshape(-1, width)

    distance = np.full((size, size), 6., np.float32)
    for node in doc["nodes"]:
        if "mesh" not in node or node["name"].startswith(SKIP):
            continue
        for prim in doc["meshes"][node["mesh"]]["primitives"]:
            attrs = prim["attributes"]
            xyz = read(attrs["POSITION"], "<f4", 3) / 8
            uv = read(attrs["TEXCOORD_0"], "<f4", 2) * size - .5
            faces = read(prim["indices"], "<u4", 1).reshape(-1, 3)
            a, b, c = xyz[faces].transpose(1, 0, 2)
            normals = np.cross(b - a, c - a)
            normals /= np.maximum(np.linalg.norm(normals, axis=1, keepdims=True), 1e-8)
            vertex = np.unique(xyz, axis=0, return_inverse=True)[1].ravel()
            edges = {}
            for fi, tri in enumerate(faces):
                for u, v in zip(tri, (tri[1], tri[2], tri[0])):
                    edges.setdefault(tuple(sorted((vertex[u], vertex[v]))), []).append((fi, u, v))
            for pair in edges.values():
                if len(pair) != 2:
                    continue
                (i, u, v), (j, _, _) = pair
                if normals[i] @ normals[j] > .77 or np.linalg.norm(xyz[u] - xyz[v]) < .075:
                    continue
                for _, u, v in pair:
                    start, end = uv[u], uv[v]
                    dx, dy = end - start
                    x0, y0 = np.maximum(0, np.minimum(start, end).astype(int) - 4)
                    x1, y1 = np.minimum(size, np.maximum(start, end).astype(int) + 6)
                    yy, xx = np.ogrid[y0:y1, x0:x1]
                    x, y = xx - start[0], yy - start[1]
                    t = np.clip((x * dx + y * dy) / max(dx * dx + dy * dy, 1e-6), 0., 1.)
                    d = np.hypot(x - t * dx, y - t * dy)
                    patch = distance[y0:y1, x0:x1]
                    np.minimum(patch, d, out=patch)
    return distance


def ink(glb, tex1, tex2, keep_size=False):
    """keep_size: draw the lines at 2x, then average them down to tex1's own size (soft edges, no bigger file)."""
    t1 = Image.open(tex1).convert("RGBA")
    assert t1.size[0] == t1.size[1], "square tex1 only"
    size = t1.size[0] * 2
    glow = Image.open(tex2).convert("RGBA").getchannel("R").resize(t1.size, Image.NEAREST)   # tex2 may be smaller
    keep = (np.asarray(t1)[..., 3] > 127) | (np.asarray(glow) > 127)
    amount = (1 - smooth(WIDTH[0], WIDTH[1], panel_distance(glb, size))) * .94
    if keep_size:
        half = t1.size[0]
        amount = amount.reshape(half, 2, half, 2).mean(axis=(1, 3)) * ~keep
        rgb = np.asarray(t1.convert("RGB")).astype(np.float32) / 255
        alpha = np.asarray(t1.getchannel("A"))
    else:
        keep = np.asarray(Image.fromarray(keep.astype(np.uint8) * 255).resize((size, size), Image.NEAREST)) > 127
        amount = amount * ~keep
        rgb = np.asarray(t1.convert("RGB").resize((size, size), Image.BICUBIC)).astype(np.float32) / 255
        alpha = np.asarray(t1.getchannel("A").resize((size, size), Image.NEAREST))
    rgb += (PIGMENT - rgb) * amount[..., None]
    out = np.dstack([np.rint(np.clip(rgb * 255, 0, 255)).astype(np.uint8), alpha])
    return Image.fromarray(out, "RGBA"), float((amount > .3).mean())


if __name__ == "__main__":
    args = [a for a in sys.argv[1:] if a != "--ukuran-asli"]
    image, cover = ink(*args[:3], keep_size="--ukuran-asli" in sys.argv)
    image.save(args[3])
    print(f"ink lines on {cover * 100:.1f}% of texels, {image.size[0]}px")
