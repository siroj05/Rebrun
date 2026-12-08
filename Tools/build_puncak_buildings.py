"""Background Blender script to model original tactical buildings for Puncak Hijau.

Run via:
    blender -b --factory-startup --python Tools/build_puncak_buildings.py -- <spec.json> <out.bytes> <report.json>

Creates four distinct original industrial-military building types (8 symmetric instances total),
each within the 600-17,000 triangle budget, with deep concrete foundation plinths so buildings
sit flush on sloped terrain without floating corners.
"""
import array
import json
import math
import struct
import sys
from pathlib import Path

import bmesh
import bpy
from mathutils import Matrix, Vector


# Linear RGB colors + (metallic, smoothness) for URP Lit export.
MATERIALS = {
    "concrete_base": ((0.30, 0.29, 0.27), 0.02, 0.14),
    "concrete_wall": ((0.50, 0.49, 0.45), 0.02, 0.18),
    "cladding_olive": ((0.27, 0.31, 0.25), 0.22, 0.28),
    "cladding_slate": ((0.28, 0.31, 0.34), 0.28, 0.32),
    "steel_dark": ((0.18, 0.19, 0.21), 0.58, 0.38),
    "roof_metal": ((0.36, 0.38, 0.39), 0.35, 0.34),
    "tank_cream": ((0.64, 0.62, 0.55), 0.12, 0.26),
    "accent_ochre": ((0.68, 0.46, 0.16), 0.18, 0.30),
    "accent_rust": ((0.44, 0.23, 0.16), 0.25, 0.22),
    "glass_dark": ((0.10, 0.14, 0.17), 0.20, 0.68),
    "insulator": ((0.58, 0.60, 0.62), 0.05, 0.55),
}


class BuildingBuilder:
    """Builds multi-material procedural meshes using bmesh grouped by material tag."""

    def __init__(self):
        self.parts = {}

    def _bm(self, mat_key):
        bm = self.parts.get(mat_key)
        if bm is None:
            bm = bmesh.new()
            self.parts[mat_key] = bm
        return bm

    def box(self, mat_key, center, size, rot_z=0.0, rot_x=0.0, rot_y=0.0, bevel=0.0):
        bm = self._bm(mat_key)
        xf = (
            Matrix.Translation(center)
            @ Matrix.Rotation(rot_z, 4, "Z")
            @ Matrix.Rotation(rot_y, 4, "Y")
            @ Matrix.Rotation(rot_x, 4, "X")
            @ Matrix.Diagonal((size[0], size[1], size[2], 1.0))
        )
        ret = bmesh.ops.create_cube(bm, size=1.0, matrix=xf)
        if bevel > 0.0:
            verts = ret["verts"]
            edges = list({e for v in verts for e in v.link_edges})
            bmesh.ops.bevel(bm, geom=edges, offset=bevel, segments=2, affect="EDGES", clamp_overlap=True)

    def cylinder(self, mat_key, center, r1, r2, depth, segments=16, rot_x=0.0, rot_y=0.0, rot_z=0.0):
        bm = self._bm(mat_key)
        xf = (
            Matrix.Translation(center)
            @ Matrix.Rotation(rot_z, 4, "Z")
            @ Matrix.Rotation(rot_y, 4, "Y")
            @ Matrix.Rotation(rot_x, 4, "X")
        )
        bmesh.ops.create_cone(
            bm,
            cap_ends=True,
            cap_tris=False,
            segments=segments,
            radius1=r1,
            radius2=r2,
            depth=depth,
            matrix=xf,
        )

    def strut(self, mat_key, p0, p1, radius=0.18, segments=8):
        v0, v1 = Vector(p0), Vector(p1)
        delta = v1 - v0
        length = delta.length
        if length < 1e-4:
            return
        mid = (v0 + v1) * 0.5
        quat = Vector((0.0, 0.0, 1.0)).rotation_difference(delta.normalized())
        bm = self._bm(mat_key)
        xf = Matrix.Translation(mid) @ quat.to_matrix().to_4x4()
        bmesh.ops.create_cone(
            bm,
            cap_ends=True,
            cap_tris=False,
            segments=segments,
            radius1=radius,
            radius2=radius,
            depth=length,
            matrix=xf,
        )

    def gable_prism(self, mat_key, center, width, depth, wall_h, ridge_h):
        """Gable roof prism along X (ridge runs along X, slopes along Y)."""
        bm = self._bm(mat_key)
        hw, hd = width * 0.5, depth * 0.5
        cx, cy, cz = center
        pts = [
            Vector((cx - hw, cy - hd, cz)),
            Vector((cx + hw, cy - hd, cz)),
            Vector((cx + hw, cy + hd, cz)),
            Vector((cx - hw, cy + hd, cz)),
            Vector((cx - hw, cy - hd, cz + wall_h)),
            Vector((cx + hw, cy - hd, cz + wall_h)),
            Vector((cx + hw, cy + hd, cz + wall_h)),
            Vector((cx - hw, cy + hd, cz + wall_h)),
            Vector((cx - hw, cy, cz + wall_h + ridge_h)),
            Vector((cx + hw, cy, cz + wall_h + ridge_h)),
        ]
        vs = [bm.verts.new(p) for p in pts]
        faces = [
            (0, 3, 2, 1),
            (0, 1, 5, 4),
            (2, 3, 7, 6),
            (0, 4, 8, 7, 3),
            (1, 2, 6, 9, 5),
            (4, 5, 9, 8),
            (6, 7, 8, 9),
        ]
        for f in faces:
            bm.faces.new([vs[i] for i in f])

    def sloped_bunker(self, mat_key, center, w_bot, d_bot, w_top, d_top, height):
        bm = self._bm(mat_key)
        cx, cy, cz = center
        pts = [
            Vector((cx - w_bot * 0.5, cy - d_bot * 0.5, cz)),
            Vector((cx + w_bot * 0.5, cy - d_bot * 0.5, cz)),
            Vector((cx + w_bot * 0.5, cy + d_bot * 0.5, cz)),
            Vector((cx - w_bot * 0.5, cy + d_bot * 0.5, cz)),
            Vector((cx - w_top * 0.5, cy - d_top * 0.5, cz + height)),
            Vector((cx + w_top * 0.5, cy - d_top * 0.5, cz + height)),
            Vector((cx + w_top * 0.5, cy + d_top * 0.5, cz + height)),
            Vector((cx - w_top * 0.5, cy + d_top * 0.5, cz + height)),
        ]
        vs = [bm.verts.new(p) for p in pts]
        for f in ((0, 3, 2, 1), (4, 5, 6, 7), (0, 1, 5, 4), (1, 2, 6, 5), (2, 3, 7, 6), (3, 0, 4, 7)):
            bm.faces.new([vs[i] for i in f])

    def finalize_records(self, world_matrix, base_name):
        """Convert each material bmesh into Unity binary mesh records + total triangle count."""
        entries = []
        total_tris = 0
        normals_mat = world_matrix.to_3x3().inverted().transposed()
        for mat_key, bm in self.parts.items():
            bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
            bmesh.ops.triangulate(bm, faces=bm.faces)
            mesh = bpy.data.meshes.new(f"{base_name}_{mat_key}")
            bm.to_mesh(mesh)
            bm.free()
            mesh.calc_loop_triangles()

            records = array.array("f")
            indices = array.array("I")
            lookup = {}
            for tri in mesh.loop_triangles:
                # Blender Z-up right-handed -> Unity Y-up left-handed (same swap as export_galangan.py).
                for loop_idx in (tri.loops[0], tri.loops[2], tri.loops[1]):
                    v_idx = mesh.loops[loop_idx].vertex_index
                    p = world_matrix @ mesh.vertices[v_idx].co
                    n = (normals_mat @ mesh.corner_normals[loop_idx].vector).normalized()
                    key = (v_idx, round(n.x, 4), round(n.y, 4), round(n.z, 4))
                    if key not in lookup:
                        lookup[key] = len(records) // 8
                        records.extend((p.x, p.z, p.y, n.x, n.z, n.y, 0.0, 0.0))
                    indices.append(lookup[key])
            tris = len(indices) // 3
            total_tris += tris
            color, metallic, smoothness = MATERIALS[mat_key]
            entries.append((f"{base_name} [{mat_key}]", color, metallic, smoothness, records, indices))
            bpy.data.meshes.remove(mesh)
        return entries, total_tris


def build_warehouse(w=28.0, d=16.0):
    """Gudang Logistik: industrial depot with buttressed steel bays, skylight monitor & loading canopy."""
    b = BuildingBuilder()
    # Deep foundation plinth (-3.0 m to +0.55 m) so it sits firmly even on slight slopes.
    b.box("concrete_base", (0.0, 0.0, -1.225), (w, d, 3.55), bevel=0.08)
    # Concrete lower wainscot walls
    b.box("concrete_wall", (0.0, 0.0, 1.35), (w - 0.8, d - 1.2, 1.65), bevel=0.06)
    # Main upper hall (olive steel cladding)
    b.gable_prism("cladding_olive", (0.0, 0.0, 2.15), w - 1.0, d - 1.5, 3.85, 2.55)
    # Overhanging corrugated roof plates (two sloped panels)
    slope_angle = math.atan2(2.55, (d - 1.5) * 0.5)
    panel_w = math.hypot((d - 1.5) * 0.5 + 0.7, 2.55 + 0.25)
    for sign in (-1.0, 1.0):
        b.box(
            "roof_metal",
            (0.0, sign * ((d - 1.5) * 0.25 + 0.15), 6.0 + 2.55 * 0.5 + 0.14),
            (w + 0.4, panel_w, 0.26),
            rot_x=-sign * slope_angle,
        )
    # Roof ridge skylight monitor
    b.box("cladding_slate", (0.0, 0.0, 8.95), (w * 0.62, 3.2, 1.05))
    b.box("roof_metal", (0.0, 0.0, 9.60), (w * 0.66, 3.8, 0.24))
    for i in range(-4, 5):
        b.box("glass_dark", (i * 1.9, 1.62, 8.95), (1.35, 0.12, 0.62))
        b.box("glass_dark", (i * 1.9, -1.62, 8.95), (1.35, 0.12, 0.62))
    # Structural vertical I-beam buttresses along both long walls
    for x in (-12.4, -8.3, -4.15, 0.0, 4.15, 8.3, 12.4):
        for sign in (-1.0, 1.0):
            b.box("steel_dark", (x, sign * (d * 0.5 - 0.55), 3.35), (0.55, 0.72, 5.7))
    # Loading bays with recessed dark shutters & awning canopy on front (-Y) side
    for x in (-7.2, 0.0, 7.2):
        b.box("steel_dark", (x, -d * 0.5 + 0.55, 2.35), (4.2, 0.35, 3.5))
        for slat in range(6):
            b.box("cladding_slate", (x, -d * 0.5 + 0.36, 0.95 + slat * 0.52), (3.85, 0.14, 0.34))
        b.box("accent_ochre", (x, -d * 0.5 + 0.45, 4.30), (4.5, 0.28, 0.32))
    # Front loading canopy & angled tie rods
    b.box("roof_metal", (0.0, -d * 0.5 - 0.25, 4.72), (w - 4.0, 2.1, 0.22), rot_x=-0.16)
    for x in (-10.0, -3.5, 3.5, 10.0):
        b.strut("steel_dark", (x, -d * 0.5 + 0.5, 5.8), (x, -d * 0.5 - 1.0, 4.55), radius=0.09, segments=6)
    # Roof HVAC / exhaust turbines
    for x in (-10.2, 10.2):
        b.cylinder("steel_dark", (x, 2.2, 8.3), 0.72, 0.72, 1.25, segments=12)
        b.cylinder("roof_metal", (x, 2.2, 9.05), 0.92, 0.28, 0.45, segments=12)
    # Side ventilation louvers & high clerestory windows on +Y side
    for x in (-10.2, -6.2, -2.0, 2.0, 6.2, 10.2):
        b.box("glass_dark", (x, d * 0.5 - 0.68, 4.65), (2.7, 0.16, 1.1))
        b.box("steel_dark", (x, d * 0.5 - 0.62, 4.65), (2.9, 0.10, 0.16))
    # Corner safety bollards + stacked crates on apron
    for sx in (-1.0, 1.0):
        for sy in (-1.0, 1.0):
            b.cylinder("accent_ochre", (sx * (w * 0.5 - 0.55), sy * (d * 0.5 - 0.55), 1.05), 0.22, 0.20, 1.0, segments=8)
    for cx, cy, sz in ((11.2, -5.8, 1.25), (12.4, -5.9, 0.95), (-11.6, -5.8, 1.15)):
        b.box("accent_rust", (cx, cy, 0.55 + sz * 0.5), (sz, sz * 1.1, sz), bevel=0.04)
    return b


def build_water_tower(w=14.0, d=14.0):
    """Menara Air & Pompa: tall landmark with octagonal pump house, braced steel legs & riveted tank."""
    b = BuildingBuilder()
    # Deep foundation pad
    b.box("concrete_base", (0.0, 0.0, -1.25), (w, d, 3.5), bevel=0.10)
    # Concrete pump house centered at base
    b.cylinder("concrete_wall", (0.0, 0.0, 2.25), 4.2, 3.9, 3.5, segments=8)
    b.cylinder("roof_metal", (0.0, 0.0, 4.18), 4.1, 3.7, 0.36, segments=8)
    # Pump house door & intake pipes
    b.box("steel_dark", (0.0, -3.75, 1.75), (1.8, 0.45, 2.5))
    b.box("accent_ochre", (0.0, -3.95, 3.15), (2.1, 0.25, 0.28))
    # Central vertical riser pipe
    b.cylinder("steel_dark", (0.0, 0.0, 8.2), 0.72, 0.72, 9.2, segments=14)
    for z in (5.2, 7.6, 10.0):
        b.cylinder("accent_rust", (0.0, 0.0, z), 0.88, 0.88, 0.24, segments=14)
    # Four concrete leg footings + angled steel legs up to tank ring (z=11.6 m)
    base_r, top_r = 4.9, 3.45
    leg_angles = [math.radians(45 + 90 * k) for k in range(4)]
    bot_pts = []
    mid_pts = []
    top_pts = []
    for ang in leg_angles:
        bx, by = math.cos(ang) * base_r, math.sin(ang) * base_r
        tx, ty = math.cos(ang) * top_r, math.sin(ang) * top_r
        mx, my = (bx + tx) * 0.5, (by + ty) * 0.5
        b.box("concrete_wall", (bx, by, 0.95), (1.45, 1.45, 1.3), rot_z=ang, bevel=0.05)
        b.strut("steel_dark", (bx, by, 1.5), (tx, ty, 11.6), radius=0.28, segments=8)
        bot_pts.append((bx, by, 1.9))
        mid_pts.append((mx, my, 6.6))
        top_pts.append((tx, ty, 11.3))
    # Horizontal girts & X-bracing between all 4 legs
    for i in range(4):
        j = (i + 1) % 4
        b.strut("steel_dark", mid_pts[i], mid_pts[j], radius=0.14, segments=6)
        b.strut("steel_dark", top_pts[i], top_pts[j], radius=0.18, segments=6)
        b.strut("steel_dark", bot_pts[i], mid_pts[j], radius=0.10, segments=6)
        b.strut("steel_dark", bot_pts[j], mid_pts[i], radius=0.10, segments=6)
        b.strut("steel_dark", mid_pts[i], top_pts[j], radius=0.10, segments=6)
        b.strut("steel_dark", mid_pts[j], top_pts[i], radius=0.10, segments=6)
    # Circular catwalk gallery & safety handrail at z=11.6 m
    b.cylinder("steel_dark", (0.0, 0.0, 11.65), 5.35, 5.35, 0.28, segments=20)
    for k in range(20):
        a0 = 2.0 * math.pi * k / 20
        a1 = 2.0 * math.pi * (k + 1) / 20
        r = 5.18
        p0 = (math.cos(a0) * r, math.sin(a0) * r, 11.8)
        p0t = (math.cos(a0) * r, math.sin(a0) * r, 12.85)
        p1t = (math.cos(a1) * r, math.sin(a1) * r, 12.85)
        b.strut("steel_dark", p0, p0t, radius=0.06, segments=6)
        b.strut("accent_ochre", p0t, p1t, radius=0.06, segments=6)
    # Main cylindrical water tank + steel hoops + conical roof + finial
    b.cylinder("tank_cream", (0.0, 0.0, 14.3), 4.35, 4.35, 5.1, segments=24)
    for z in (12.3, 13.5, 14.9, 16.2):
        b.cylinder("accent_rust", (0.0, 0.0, z), 4.44, 4.44, 0.16, segments=24)
    b.cylinder("accent_ochre", (0.0, 0.0, 14.2), 4.41, 4.41, 0.55, segments=24)
    b.cylinder("roof_metal", (0.0, 0.0, 18.0), 4.75, 0.35, 2.35, segments=24)
    b.cylinder("steel_dark", (0.0, 0.0, 20.1), 0.14, 0.06, 2.2, segments=8)
    # External access ladder along one face
    for side in (-0.32, 0.32):
        b.strut("steel_dark", (side, -4.65, 1.2), (side, -3.65, 11.8), radius=0.05, segments=6)
    for rung in range(14):
        t = rung / 13.0
        y = -4.65 + t * 1.0
        z = 1.6 + t * 10.0
        b.strut("steel_dark", (-0.32, y, z), (0.32, y, z), radius=0.04, segments=6)
    return b


def build_bunker(w=18.0, d=14.0):
    """Pos Pengawas & Bunker Beton: sloped brutalist casemate, comms dish & perimeter barriers."""
    b = BuildingBuilder()
    # Deep foundation plinth
    b.box("concrete_base", (0.0, 0.0, -1.25), (w, d, 3.5), bevel=0.10)
    # Sloped main armored casemate
    b.sloped_bunker("concrete_wall", (0.0, 0.4, 0.5), w - 2.4, d - 2.8, w - 4.4, d - 4.6, 4.2)
    # Upper observation cupola
    b.sloped_bunker("concrete_wall", (-1.5, 0.6, 4.7), 8.2, 6.2, 7.2, 5.4, 2.15)
    b.box("roof_metal", (-1.5, 0.6, 7.0), (7.6, 5.8, 0.32), bevel=0.05)
    # Recessed armored viewports (front & sides)
    for x in (-4.4, -1.5, 1.4):
        b.box("glass_dark", (x, -2.15, 5.65), (2.1, 0.28, 0.72))
        b.box("steel_dark", (x, -2.25, 6.12), (2.4, 0.55, 0.20))
    for x in (-5.2, 0.0, 5.2):
        b.box("glass_dark", (x, -4.32, 3.25), (3.1, 0.35, 0.75))
        b.box("steel_dark", (x, -4.45, 3.75), (3.5, 0.65, 0.22))
    # Rear armored blast door + stairwell bulkhead
    b.box("concrete_wall", (4.5, 2.8, 2.2), (4.2, 3.6, 3.4), bevel=0.06)
    b.box("steel_dark", (4.5, 4.62, 1.95), (2.2, 0.25, 2.8))
    b.box("accent_ochre", (4.5, 4.74, 3.52), (2.6, 0.20, 0.28))
    # Rooftop comms mast & radar dish assembly
    b.box("steel_dark", (4.4, 0.6, 5.45), (2.6, 2.6, 1.5))
    b.cylinder("steel_dark", (4.4, 0.6, 8.6), 0.22, 0.14, 5.2, segments=10)
    b.cylinder("tank_cream", (4.4, -0.35, 9.6), 1.35, 0.32, 0.55, segments=16, rot_x=math.radians(68))
    b.cylinder("accent_ochre", (4.4, -0.95, 9.85), 0.18, 0.08, 0.75, segments=8, rot_x=math.radians(68))
    # Stacked concrete Jersey blast barriers guarding the apron
    for x in (-6.2, -2.1, 2.1, 6.2):
        b.sloped_bunker("concrete_base", (x, -5.85, 0.5), 3.3, 1.35, 3.1, 0.55, 1.35)
        b.box("accent_ochre", (x, -6.15, 1.52), (2.9, 0.16, 0.18))
    for y in (-3.6, 0.4, 4.4):
        for sx in (-1.0, 1.0):
            b.sloped_bunker("concrete_base", (sx * (w * 0.5 - 0.85), y, 0.5), 1.25, 3.1, 0.55, 2.9, 1.25)
    # Sandbag / vent boxes on roof
    for x in (-4.2, -2.6, -1.0):
        b.box("cladding_olive", (x, 2.3, 7.45), (1.15, 1.3, 0.65), bevel=0.04)
    return b


def build_substation(w=20.0, d=14.0):
    """Gardu & Menara Relai: concrete switch-house, twin finned transformers, gantry & perimeter wall."""
    b = BuildingBuilder()
    # Deep foundation pad
    b.box("concrete_base", (0.0, 0.0, -1.25), (w, d, 3.5), bevel=0.10)
    # Concrete switch-house on the left (-X) half
    b.box("concrete_wall", (-4.8, 0.0, 2.75), (8.2, 9.6, 4.5), bevel=0.08)
    b.box("roof_metal", (-4.8, 0.0, 5.20), (8.8, 10.2, 0.40), bevel=0.04)
    b.box("cladding_slate", (-4.8, 0.0, 5.85), (5.4, 6.4, 0.90))
    # Louvered intake vents & access door on switch-house
    for y in (-2.6, 0.0, 2.6):
        b.box("steel_dark", (-8.95, y, 2.9), (0.28, 1.85, 2.2))
        for z in (2.1, 2.55, 3.0, 3.45):
            b.box("cladding_slate", (-9.06, y, z), (0.16, 1.65, 0.16))
    b.box("steel_dark", (-4.8, -4.85, 1.9), (2.2, 0.25, 2.8))
    b.box("accent_ochre", (-4.8, -4.96, 3.45), (2.5, 0.18, 0.26))
    # Twin industrial transformers on the right (+X) yard
    for y in (-2.7, 2.7):
        b.box("concrete_base", (3.6, y, 0.80), (5.2, 3.6, 0.60))
        b.box("cladding_slate", (3.6, y, 2.65), (3.8, 2.5, 3.1), bevel=0.06)
        # Radiator cooling fins
        for fx in (-1.3, -0.65, 0.0, 0.65, 1.3):
            for sy in (-1.0, 1.0):
                b.box("steel_dark", (3.6 + fx, y + sy * 1.48, 2.6), (0.24, 0.48, 2.35))
        # Cylindrical conservator drum on top
        b.cylinder("accent_rust", (3.6, y, 4.75), 0.58, 0.58, 3.1, segments=12, rot_y=math.pi * 0.5)
        # Ceramic HV bushing insulators
        for bx in (2.5, 3.6, 4.7):
            b.cylinder("insulator", (bx, y, 5.35), 0.22, 0.14, 1.65, segments=10)
            for ring_z in (4.9, 5.3, 5.7):
                b.cylinder("insulator", (bx, y, ring_z), 0.30, 0.30, 0.10, segments=10)
    # Steel high-voltage gantry frame spanning the transformer yard
    for gx in (1.0, 7.6):
        for gy in (-5.4, 5.4):
            b.box("steel_dark", (gx, gy, 4.8), (0.42, 0.42, 8.6))
        b.box("steel_dark", (gx, 0.0, 8.8), (0.44, 11.4, 0.46))
        for k in range(-4, 5):
            b.strut("steel_dark", (gx, k * 1.2, 8.55), (gx, k * 1.2 + 0.6, 7.75), radius=0.07, segments=6)
        b.box("steel_dark", (gx, 0.0, 7.75), (0.34, 11.2, 0.28))
    # Overhead busbars connecting gantry bays
    for by in (-3.2, 0.0, 3.2):
        b.strut("insulator", (1.0, by, 8.3), (7.6, by, 8.3), radius=0.08, segments=8)
    # Perimeter concrete knee-wall & corner posts
    for sy in (-1.0, 1.0):
        b.box("concrete_wall", (3.8, sy * (d * 0.5 - 0.45), 1.35), (11.2, 0.55, 1.7))
    b.box("concrete_wall", (w * 0.5 - 0.45, 0.0, 1.35), (0.55, d - 0.9, 1.7))
    for px, py in ((w * 0.5 - 0.45, -d * 0.5 + 0.45), (w * 0.5 - 0.45, d * 0.5 - 0.45),
                   (-1.6, -d * 0.5 + 0.45), (-1.6, d * 0.5 - 0.45)):
        b.box("accent_ochre", (px, py, 2.35), (0.72, 0.72, 0.36))
    return b


BUILDERS = {
    "warehouse": build_warehouse,
    "water_tower": build_water_tower,
    "bunker": build_bunker,
    "substation": build_substation,
}


def main():
    argv = sys.argv[sys.argv.index("--") + 1 :]
    spec_path, out_bytes, report_path = Path(argv[0]), Path(argv[1]), Path(argv[2])
    spec = json.loads(spec_path.read_text(encoding="utf-8"))

    bpy.ops.wm.read_factory_settings(use_empty=True)
    all_entries = []
    report = []
    for item in spec["buildings"]:
        kind = item["kind"]
        name = item["name"]
        x, y, z = item["x"], item["y"], item["height"]
        yaw = math.radians(item.get("yaw", 0.0))
        builder = BUILDERS[kind](item["width"], item["depth"])
        world_mat = Matrix.Translation((x, y, z)) @ Matrix.Rotation(yaw, 4, "Z")
        entries, tris = builder.finalize_records(world_mat, name)
        assert 600 <= tris <= 17000, f"{name} has {tris} tris (must be 600-17000)"
        all_entries.extend(entries)
        report.append({
            "name": name,
            "kind": kind,
            "x": x,
            "y": y,
            "height": round(z, 3),
            "width": item["width"],
            "depth": item["depth"],
            "yaw": item.get("yaw", 0.0),
            "triangles": tris,
            "submeshes": len(entries),
        })
        print(f"Built {name} ({kind}): {tris} triangles ({len(entries)} materials)")

    with out_bytes.open("wb") as stream:
        stream.write(struct.pack("<I", len(all_entries)))
        for name, color, metallic, smoothness, records, indices in all_entries:
            encoded = name.encode("utf-8")
            stream.write(struct.pack("<I", len(encoded)))
            stream.write(encoded)
            stream.write(struct.pack("<5f2I", *color, metallic, smoothness, len(records) // 8, len(indices)))
            records.tofile(stream)
            indices.tofile(stream)

    report_path.write_text(json.dumps(report, indent=2), encoding="utf-8")
    print(f"Wrote {len(all_entries)} submeshes ({sum(r['triangles'] for r in report)} total building tris) -> {out_bytes}")


if __name__ == "__main__":
    main()
