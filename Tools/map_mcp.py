"""MCP server that lets an AI build map-editor maps for Rebrun.

  python Tools/map_mcp.py            (stdio; registered in .mcp.json)

It writes exactly what the Unity map editor writes (Assets/Resources/PathTest/<key>/: Map.json,
Splat1.png, Splat2.png, Instances.bytes, Ground.jpg, plus RtsUi/Maps/<key>.jpg), so a generated map
opens in the editor, compiles for Recoil and passes Tools/test_map.py like a hand-made one.
Formats: Assets/Scripts/MapDocument.cs and MapKit.cs. Kit: Assets/Resources/MapKit/Layers.json.

World coordinates are metres, origin at the map centre, +x east, +z north. Heights live on a 2 m grid.
"""
import json
import math
import re
import struct
import subprocess
import sys
import uuid
from collections import deque
from io import BytesIO
from pathlib import Path

import numpy as np
from PIL import Image as PILImage, ImageDraw
from mcp.server.fastmcp import FastMCP, Image

ROOT = Path(__file__).resolve().parent.parent
RES = ROOT / "Assets" / "Resources"
MAPS = RES / "PathTest"
KIT = json.loads((RES / "MapKit" / "Layers.json").read_text(encoding="utf-8"))
LAYERS = [layer["name"] for layer in KIT["layers"]]
FLORA = KIT["flora"]
FLORA_NAMES = [f["name"] for f in FLORA]

GRID = 2
MIN_H, MAX_H = 0.5, 200.0
SIZES = (512, 768, 1024)
SLOPE_LIMIT = 28.0          # Recoil maxslope for vehicles and robots (rts-pc-v3 movedefs)
START_CLEAR, DEPOSIT_CLEAR = 36.0, 12.0
CLIFF_LAYER, ROAD_LAYER, SAND_LAYER = 6, 3, 4
TEAM_COLORS = [(60, 130, 255), (235, 60, 50), (60, 210, 230), (245, 160, 40),
               (250, 214, 55), (158, 102, 250), (252, 114, 183), (237, 240, 245)]
SYMMETRIES = ("none", "rotate", "mirror_x", "mirror_z")

mcp = FastMCP("rebrun-map", instructions=(
    "Builds RTS maps for the Rebrun experiment (Unity + Recoil). Call map_guide first. "
    "Typical flow: new_map -> sculpt -> paint -> set_starts / add_deposits (flatten under them) -> "
    "scatter_flora -> validate -> preview (look at it) -> save -> test_in_recoil. "
    "All positions are metres from the map centre: x east, z north."))


# ----------------------------------------------------------------------------- map state

class Map:
    def __init__(self, key, title, width, depth, base, symmetry, seed):
        self.key, self.title, self.width, self.depth = key, title, width, depth
        self.symmetry, self.seed = symmetry, seed
        self.ppm = 2 if width * depth > 768 * 768 else 4
        self.heights = np.full((depth // GRID + 1, width // GRID + 1), float(base), np.float32)  # [row=z, col=x]
        self.splat = np.zeros((depth * self.ppm, width * self.ppm, 8), np.uint8)  # [row=z (0 = south), x, layer]
        self.splat[..., 0] = 255
        self.starts = [None] * 8
        self.obstacles = []   # rectangular footprints, including buildings and water
        self.iron = []
        self.flora = []   # dicts: type, x, z, lift, rot (x, y, z, w), scale, sy, sz
        self.loaded_from_disk = False

    # grid helpers ---------------------------------------------------------
    def grid_xz(self):
        rows, cols = self.heights.shape
        xs = np.arange(cols, dtype=np.float32) * GRID - self.width / 2
        zs = np.arange(rows, dtype=np.float32) * GRID - self.depth / 2
        return np.meshgrid(xs, zs)

    def splat_xz(self, y0, y1, x0, x1):
        xs = (np.arange(x0, x1, dtype=np.float32) + .5) / self.ppm - self.width / 2
        zs = (np.arange(y0, y1, dtype=np.float32) + .5) / self.ppm - self.depth / 2
        return np.meshgrid(xs, zs)

    def sample(self, field, x, z):
        """Bilinear sample of a 2 m grid field at world positions (arrays)."""
        rows, cols = field.shape
        c = np.clip((np.asarray(x) + self.width / 2) / GRID, 0, cols - 1.001)
        r = np.clip((np.asarray(z) + self.depth / 2) / GRID, 0, rows - 1.001)
        c0, r0 = c.astype(int), r.astype(int)
        u, v = c - c0, r - r0
        return ((1 - u) * (1 - v) * field[r0, c0] + u * (1 - v) * field[r0, c0 + 1]
                + (1 - u) * v * field[r0 + 1, c0] + u * v * field[r0 + 1, c0 + 1])

    def height_at(self, x, z):
        return float(self.sample(self.heights, np.float32(x), np.float32(z)))

    def slope_grid(self):
        gz, gx = np.gradient(self.heights.astype(np.float64), GRID)
        return np.degrees(np.arctan(np.hypot(gx, gz))).astype(np.float32)

    def max_slope(self, x, z, radius):
        xs, zs = self.grid_xz()
        inside = (xs - x) ** 2 + (zs - z) ** 2 <= radius * radius
        s = self.slope_grid()[inside]
        return float(s.max()) if s.size else 0.0

    # symmetry --------------------------------------------------------------
    def mirror(self, x, z):
        return {"rotate": (-x, -z), "mirror_x": (-x, z), "mirror_z": (x, -z)}.get(self.symmetry, (x, z))

    def flip(self, a):
        """The array mirrored the same way (works for heights and splat: both are centred lattices)."""
        if self.symmetry == "rotate":
            return a[::-1, ::-1]
        if self.symmetry == "mirror_x":
            return a[:, ::-1]
        if self.symmetry == "mirror_z":
            return a[::-1, :]
        return a

    def symmetrize(self):
        if self.symmetry == "none":
            return
        self.heights = ((self.heights + self.flip(self.heights)) * .5).astype(np.float32)
        flipped, out = self.flip(self.splat), np.empty_like(self.splat)
        for y in range(0, self.splat.shape[0], 256):   # row chunks: a 3072 px splat is 75 MB as uint8
            a = self.splat[y:y + 256].astype(np.float32)
            out[y:y + 256] = normalize_splat((a + flipped[y:y + 256]) * .5)
        self.splat = out

    def blockers(self):
        for f in self.flora:
            info = FLORA[f["type"]]
            if info["block"] <= 0:
                continue
            if info["kind"] == "rock":
                yield f["x"], f["z"], info["block"] * max(f["scale"], f["sz"])
            else:
                yield f["x"], f["z"], info["block"] if f["scale"] >= .6 else info["block"] * .73

    def start_count(self):
        return next((i for i in (2, 4, 6) if i >= len(self.starts) or not all(self.starts[i:i+2])), 8)


STATE = {"map": None, "undo": []}


def current():
    if STATE["map"] is None:
        raise ValueError("No map open. Call new_map or load_map first.")
    return STATE["map"]


def checkpoint():
    m = current()
    STATE["undo"].append((m.heights.copy(), m.splat.copy(), list(m.starts), list(m.iron), [dict(f) for f in m.flora]))
    del STATE["undo"][:-4]


# ----------------------------------------------------------------------------- math helpers

def falloff(d, radius, hardness=0.0):
    """1 inside radius*hardness, smooth (cosine) to 0 at radius."""
    inner = radius * min(max(hardness, 0.0), .99)
    t = np.clip((d - inner) / max(radius - inner, 1e-6), 0, 1)
    return (.5 + .5 * np.cos(t * np.pi)).astype(np.float32)


def seg_distance(px, pz, points):
    """Distance from each (px, pz) to a polyline, and the 0..1 position along it."""
    pts = np.asarray(points, np.float64)
    best = np.full(px.shape, np.inf)
    along = np.zeros(px.shape)
    lengths = np.hypot(*(pts[1:] - pts[:-1]).T)
    total = lengths.sum() or 1.0
    start = 0.0
    for (ax, az), (bx, bz), length in zip(pts[:-1], pts[1:], lengths):
        dx, dz = bx - ax, bz - az
        t = np.clip(((px - ax) * dx + (pz - az) * dz) / max(dx * dx + dz * dz, 1e-9), 0, 1)
        d = np.hypot(px - (ax + t * dx), pz - (az + t * dz))
        closer = d < best
        best = np.where(closer, d, best)
        along = np.where(closer, (start + t * length) / total, along)
        start += length
    return best.astype(np.float32), along.astype(np.float32)


def fbm(xs, zs, scale, octaves, seed, ridged=False):
    """Gradient-free value noise (smoothstep lattice), -1..1, feature size ~scale metres."""
    rng = np.random.default_rng(seed)
    total = np.zeros(xs.shape, np.float32)
    amp, norm, freq = 1.0, 0.0, 1.0 / max(scale, 1.0)
    for _ in range(max(1, octaves)):
        size = 257
        lattice = rng.uniform(-1, 1, (size, size)).astype(np.float32)
        ox, oz = rng.uniform(0, 64, 2)
        u, v = xs * freq + ox, zs * freq + oz
        i, j = np.floor(u).astype(int), np.floor(v).astype(int)
        fu, fv = u - i, v - j
        fu, fv = fu * fu * (3 - 2 * fu), fv * fv * (3 - 2 * fv)
        i, j = i % (size - 1), j % (size - 1)
        n = ((1 - fu) * (1 - fv) * lattice[j, i] + fu * (1 - fv) * lattice[j, i + 1]
             + (1 - fu) * fv * lattice[j + 1, i] + fu * fv * lattice[j + 1, i + 1])
        if ridged:
            n = 1 - 2 * np.abs(n)
        total += amp * n
        norm += amp
        amp *= .5
        freq *= 2.0
    return total / norm


def region_mask(m, xs, zs, region):
    """0..1 mask for a region: None (whole map), {"circle": [x, z, r], "soft": m}, {"rect": [x0, z0, x1, z1]},
    {"polygon": [[x, z], ...]}."""
    if not region:
        return np.ones(xs.shape, np.float32)
    soft = float(region.get("soft", 0))
    if "circle" in region:
        x, z, r = region["circle"]
        d = np.hypot(xs - x, zs - z)
        if soft <= 0:
            return (d <= r).astype(np.float32)
        return np.clip((r - d) / soft + .5, 0, 1).astype(np.float32)
    if "rect" in region:
        x0, z0, x1, z1 = region["rect"]
        x0, x1, z0, z1 = min(x0, x1), max(x0, x1), min(z0, z1), max(z0, z1)
        inside = np.minimum.reduce([xs - x0, x1 - xs, zs - z0, z1 - zs])
        return (inside >= 0).astype(np.float32) if soft <= 0 else np.clip(inside / soft + .5, 0, 1).astype(np.float32)
    if "polygon" in region:
        poly = np.asarray(region["polygon"], np.float64)
        inside = np.zeros(xs.shape, bool)
        j = len(poly) - 1
        for i in range(len(poly)):
            xi, zi = poly[i]
            xj, zj = poly[j]
            cross = ((zi > zs) != (zj > zs)) & (xs < (xj - xi) * (zs - zi) / ((zj - zi) or 1e-9) + xi)
            inside ^= cross
            j = i
        mask = inside.astype(np.float32)
        if soft > 0:
            ring = list(map(tuple, poly)) + [tuple(poly[0])]
            d, _ = seg_distance(xs, zs, ring)
            mask = np.where(inside, np.clip(d / soft + .5, 0, 1), np.clip(.5 - d / soft, 0, 1)).astype(np.float32)
        return mask
    raise ValueError(f"Unknown region {region}")


def normalize_splat(f):
    """Float weights (any scale) -> uint8 with every pixel summing to 255."""
    total = f.sum(axis=-1, keepdims=True)
    f = np.where(total > 0, f / np.maximum(total, 1e-6), np.eye(8, dtype=np.float32)[0]) * 255
    out = np.floor(f + .5)
    diff = 255 - out.sum(axis=-1)
    idx = np.argmax(out, axis=-1)
    np.put_along_axis(out, idx[..., None], (np.take_along_axis(out, idx[..., None], -1)[..., 0] + diff)[..., None], -1)
    return np.clip(out, 0, 255).astype(np.uint8)


def layer_index(name):
    if isinstance(name, int) or (isinstance(name, str) and name.isdigit()):
        i = int(name)
    else:
        lowered = [n.lower() for n in LAYERS]
        # Layer names may carry a version number ("Rumput hijau 1"); the bare name works too.
        bare = [re.sub(r"\s+\d+$", "", n) for n in lowered]
        key = name.lower().strip()
        if key in lowered:
            i = lowered.index(key)
        elif key in bare:
            i = bare.index(key)
        else:
            raise ValueError(f"Unknown layer '{name}'. Layers: {LAYERS}")
    if not 0 <= i < 8:
        raise ValueError(f"Layer index {i} out of 0..7")
    return i


def quat_euler(x, y, z):
    """Unity Quaternion.Euler (degrees): z, then x, then y."""
    def axis(ax, deg):
        h = math.radians(deg) / 2
        s = math.sin(h)
        return (s * ax[0], s * ax[1], s * ax[2], math.cos(h))

    def mul(a, b):
        ax, ay, az, aw = a
        bx, by, bz, bw = b
        return (aw * bx + ax * bw + ay * bz - az * by, aw * by - ax * bz + ay * bw + az * bx,
                aw * bz + ax * by - ay * bx + az * bw, aw * bw - ax * bx - ay * by - az * bz)
    return mul(mul(axis((0, 1, 0), y), axis((1, 0, 0), x)), axis((0, 0, 1), z))


def mirror_quat(m, q):
    x, y, z, w = q
    if m.symmetry == "rotate":
        s = (0.0, 1.0, 0.0, 0.0)  # Euler(0, 180, 0)
        return (s[3] * x + s[1] * z, s[3] * y + s[1] * w, s[3] * z - s[1] * x, s[3] * w - s[1] * y)
    if m.symmetry == "mirror_x":
        return (x, -y, -z, w)
    if m.symmetry == "mirror_z":
        return (-x, -y, z, w)
    return q


def srgb(linear):
    linear = np.clip(linear, 0, 1)
    return np.where(linear <= .0031308, linear * 12.92, 1.055 * np.power(linear, 1 / 2.4) - .055)


# ----------------------------------------------------------------------------- tools: info

@mcp.tool()
def map_guide() -> str:
    """Rules, coordinates, layers, flora kit and design targets. Read this before building a map."""
    flora = "\n".join(f"  - {f['name']}: {f['kind']}, scale {f['scaleMin']}-{f['scaleMax']}, spacing {f['spacing']} m, "
                      f"blocks units {f['block']} m" for f in FLORA)
    layers = "\n".join(f"  {i}: {n}" for i, n in enumerate(LAYERS))
    return f"""REBRUN MAP GUIDE
Coordinates: metres, origin at map centre, +x east (right in previews), +z north (up in previews).
Sizes: width/depth each one of {SIZES} m (Recoil needs multiples of 64). Heights {MIN_H}-{MAX_H} m on a 2 m grid.
Symmetry: none | rotate (180 deg, default for 1v1/2v2) | mirror_x | mirror_z. With symmetry on, every edit is
copied to the mirrored side (starts 1<->2 and 3<->4, deposits, flora, terrain, paint) and the map is kept exact.

Ground layers (paint by name or index):
{layers}
  - Layer 6 (cliff rock) also appears automatically in the shader on slopes > ~21 deg.
  - Flora scattering avoids roads (layer 3) and keeps trees off sand (layer 4).

Flora kit (scatter_flora types; trees and rocks block units in Recoil):
{flora}

Gameplay rules (validate checks these):
  - Units cannot climb slopes > {SLOPE_LIMIT} deg. Keep wide passable routes between bases and to every deposit.
  - Starts: 1 and 2 required (team 0 west, team 1 east), add a consecutive pair per side up to 4v4; >= 40 m from the edge,
    flat (< 10 deg within 24 m), no trees within {START_CLEAR:.0f} m, >= 3 deposits within 160 m, starts 1-2 >= 250 m apart.
  - Iron deposits: slope <= 8 deg within 8 m (flatten under them), >= 24 m apart, >= 30 m from starts,
    no trees within {DEPOSIT_CLEAR:.0f} m, mirrored pair when symmetric. Extractors snap to deposits.
Reference map 'puncakedit' (Green Peak, 1024 m, 2v2): 30 deposits, ~7 per player near base + contested middle,
base-to-base drive 100-124 s for a light tank.

Steepness: a raise/ridge rising `amount` m over a half-width R with hardness k has max slope about
atan(1.57*amount/(R*(1-k))). Keep it under 28 deg where units must pass (amount <= ~0.33*R*(1-k)).

Design advice (genre conventions, our own maps only): readable chokepoints and 2-4 lanes, high ground near
the middle, safe deposits near each base and richer contested ones in the middle, forests as soft walls,
roads (layer 3) along main lanes, cliffs only where you want a hard wall.

Workflow: new_map -> sculpt (noise first, then hills/ridges/valleys, then flatten pads) -> paint (rules by
slope/height, then roads) -> set_starts / add_deposits (flatten=True) -> scatter_flora -> validate -> preview ->
save -> test_in_recoil. Use undo if a step looks wrong. Look at preview images often.
"""


@mcp.tool()
def list_maps() -> str:
    """Map-editor maps on disk (folders in Assets/Resources/PathTest with Map.json) and the in-game menu list."""
    rows = []
    menu = {m["key"] for m in json.loads((RES / "RtsUi" / "Maps.json").read_text(encoding="utf-8"))["maps"]}
    for folder in sorted(MAPS.iterdir()):
        cfg = folder / "Map.json"
        if not folder.is_dir() or not cfg.is_file():
            continue
        head = cfg.read_text(encoding="utf-8")[:600]
        editor = '"editor":true' in head.replace(" ", "")
        title = re.search(r'"title"\s*:\s*"([^"]*)"', head)
        size = re.search(r'"width"\s*:\s*(\d+).*?"depth"\s*:\s*(\d+)', head)
        rows.append(f"{folder.name}: {title.group(1) if title else '?'}, "
                    f"{size.group(1)}x{size.group(2) if size else '?'} m, "
                    f"{'editor map' if editor else 'not an editor map (read-only here)'}"
                    f"{', in menu' if folder.name in menu else ''}")
    return "\n".join(rows)


# ----------------------------------------------------------------------------- tools: create / load

@mcp.tool()
def new_map(key: str, title: str, width: int = 1024, depth: int = 1024, base_height: float = 20.0,
            symmetry: str = "rotate", seed: int = 1) -> str:
    """Start a new map in memory (nothing is written until save).
    key: folder name, lowercase letters/digits, 2-24 chars, starts with a letter. title: English menu title.
    width/depth: 512, 768 or 1024 m. symmetry: none | rotate | mirror_x | mirror_z."""
    if not re.fullmatch(r"[a-z][a-z0-9]{1,23}", key):
        raise ValueError("key must be lowercase letters/digits, 2-24 chars, starting with a letter")
    if width not in SIZES or depth not in SIZES:
        raise ValueError(f"width and depth must be one of {SIZES}")
    if symmetry not in SYMMETRIES:
        raise ValueError(f"symmetry must be one of {SYMMETRIES}")
    STATE["map"] = Map(key, title, width, depth, min(max(base_height, MIN_H), MAX_H), symmetry, seed)
    STATE["undo"].clear()
    exists = (MAPS / key / "Map.json").is_file()
    return (f"New map '{key}' ({title}) {width}x{depth} m, base {base_height} m, symmetry {symmetry}, seed {seed}. "
            f"Heights grid {width // GRID + 1}x{depth // GRID + 1}, splat {width * STATE['map'].ppm}px."
            + (" WARNING: a map with this key exists on disk; save needs overwrite=True." if exists else ""))


@mcp.tool()
def load_map(key: str, symmetry: str = "rotate") -> str:
    """Open an existing map-editor map from disk to edit it. symmetry: how further edits are mirrored."""
    folder = MAPS / key
    cfg = json.loads((folder / "Map.json").read_text(encoding="utf-8"))
    if not cfg.get("editor") or cfg.get("grid") != GRID:
        raise ValueError(f"{key} is not a map-editor map")
    m = Map(key, cfg.get("title") or key, cfg["width"], cfg["depth"], 0, symmetry, cfg.get("seed", 1))
    m.ppm = cfg.get("splatPerMeter", 4)
    m.heights = np.asarray(cfg["heights"], np.float32).reshape(m.depth // GRID + 1, m.width // GRID + 1)
    s1 = np.asarray(PILImage.open(folder / "Splat1.png").convert("RGBA"))[::-1]
    s2p = folder / "Splat2.png"
    s2 = np.asarray(PILImage.open(s2p).convert("RGBA"))[::-1] if s2p.is_file() else np.zeros_like(s1)
    m.splat = np.ascontiguousarray(np.concatenate([s1, s2], axis=-1))
    m.obstacles = cfg.get("blockers", [])
    for i, p in enumerate(cfg.get("starts", [])[:8]):
        m.starts[i] = (float(p[0]), float(p[1]))
    m.iron = [(float(p[0]), float(p[1])) for p in cfg.get("iron", [])]
    inst = folder / "Instances.bytes"
    if inst.is_file():
        m.flora = read_instances(inst.read_bytes())
    m.loaded_from_disk = True
    STATE["map"] = m
    STATE["undo"].clear()
    return f"Loaded '{key}' ({m.title}) {m.width}x{m.depth} m: {len(m.iron)} deposits, {len(m.flora)} flora, " \
           f"starts {[s for s in m.starts if s]}."


@mcp.tool()
def undo() -> str:
    """Revert the last terrain/paint/flora/starts/deposits change (keeps 4 steps)."""
    m = current()
    if not STATE["undo"]:
        return "Nothing to undo."
    m.heights, m.splat, starts, m.iron, m.flora = STATE["undo"].pop()
    m.starts = list(starts)
    return f"Undone. {len(STATE['undo'])} more step(s) available."


# ----------------------------------------------------------------------------- tools: sculpt

SCULPT_HELP = """Each op is an object with "op" and its fields (positions in metres from the centre):
  noise   {amplitude, scale=120, octaves=5, ridged=false, seed, region}   add fractal noise (+-amplitude m)
  raise   {x, z, radius, amount, hardness=0}        hill (amount>0) or pit (amount<0); hardness 0.6+ = plateau
  plateau {x, z, radius, height, hardness=0.7}      set a flat top/basin to an absolute height with soft rim
  flatten {x, z, radius, height=null, strength=1}   flatten toward height (default: current height at x,z)
  ridge   {points:[[x,z],...], width, amount, hardness=0.2, noise=0}   raise (or lower with amount<0) along a line
  ramp    {from:[x,z], to:[x,z], width, height_from=null, height_to=null}  smooth graded slope between two points
  road    {points:[[x,z],...], width=12, smooth=40}  cut/fill a drivable bed that follows the ground along the line
  smooth  {iterations=2, region}                    blur heights
  terrace {step, sharpness=0.6, region}             stepped terraces
  offset  {amount, region}  |  scale {factor, pivot=null, region}  |  clamp {min, max}
"region" (optional): {"circle":[x,z,r]} | {"rect":[x0,z0,x1,z1]} | {"polygon":[[x,z],...]}, plus "soft": metres.
Local ops (raise, plateau, flatten, ridge, ramp, road) are also applied at the mirrored position when symmetry is on
(set "mirror": false to skip). The whole heightfield is then made exactly symmetric."""


def _local(m, op, fn):
    fn(op)
    if m.symmetry == "none" or op.get("mirror") is False:
        return
    mirrored = dict(op)
    if "x" in op and "z" in op:
        mx, mz = m.mirror(op["x"], op["z"])
        if math.hypot(mx - op["x"], mz - op["z"]) < 1:
            return
        mirrored["x"], mirrored["z"] = mx, mz
    for k in ("points",):
        if k in op:
            mirrored[k] = [list(m.mirror(*p)) for p in op[k]]
    for k in ("from", "to"):
        if k in op:
            mirrored[k] = list(m.mirror(*op[k]))
    fn(mirrored)


def _sculpt_one(m, op):
    kind = op.get("op")
    xs, zs = m.grid_xz()
    h = m.heights

    def reg():
        return region_mask(m, xs, zs, op.get("region"))

    if kind == "noise":
        n = fbm(xs, zs, float(op.get("scale", 120)), int(op.get("octaves", 5)), int(op.get("seed", m.seed)),
                bool(op.get("ridged", False)))
        if m.symmetry != "none":
            n = (n + m.flip(n)) / math.sqrt(2)
        h += n * float(op["amplitude"]) * reg()
    elif kind == "raise":
        def f(o):
            d = np.hypot(xs - o["x"], zs - o["z"])
            h[...] += float(o["amount"]) * falloff(d, float(o["radius"]), float(o.get("hardness", 0)))
        _local(m, op, f)
    elif kind == "plateau":
        def f(o):
            d = np.hypot(xs - o["x"], zs - o["z"])
            w = falloff(d, float(o["radius"]), float(o.get("hardness", .7)))
            h[...] = h * (1 - w) + float(o["height"]) * w
        _local(m, op, f)
    elif kind == "flatten":
        def f(o):
            target = o.get("height")
            target = m.height_at(o["x"], o["z"]) if target is None else float(target)
            d = np.hypot(xs - o["x"], zs - o["z"])
            w = falloff(d, float(o["radius"]), float(o.get("hardness", .5))) * float(o.get("strength", 1))
            h[...] = h * (1 - w) + target * w
        _local(m, op, f)
    elif kind == "ridge":
        def f(o):
            d, along = seg_distance(xs, zs, o["points"])
            w = falloff(d, float(o["width"]) / 2, float(o.get("hardness", 0)))
            amp = float(o["amount"])
            if o.get("noise"):
                amp = amp * (1 + float(o["noise"]) * fbm(xs, zs, 60, 3, m.seed + 7))
            h[...] += amp * w
        _local(m, op, f)
    elif kind == "ramp":
        def f(o):
            a, b = o["from"], o["to"]
            ha = m.height_at(*a) if o.get("height_from") is None else float(o["height_from"])
            hb = m.height_at(*b) if o.get("height_to") is None else float(o["height_to"])
            d, along = seg_distance(xs, zs, [a, b])
            t = along * along * (3 - 2 * along)
            w = falloff(d, float(o["width"]) / 2, .55)
            h[...] = h * (1 - w) + (ha + (hb - ha) * t) * w
        _local(m, op, f)
    elif kind == "road":
        def f(o):
            pts = np.asarray(o["points"], np.float64)
            # Resample the line every 2 m, read the ground, smooth it along the line.
            seg = np.hypot(*(pts[1:] - pts[:-1]).T)
            total = seg.sum()
            n = max(2, int(total / 2))
            cum = np.concatenate([[0], np.cumsum(seg)])
            t = np.linspace(0, total, n)
            px, pz = np.interp(t, cum, pts[:, 0]), np.interp(t, cum, pts[:, 1])
            prof = m.sample(h, px, pz).astype(np.float64)
            k = max(1, int(float(o.get("smooth", 40)) / 2))
            for _ in range(3):
                padded = np.pad(prof, k, mode="edge")
                prof = np.convolve(padded, np.ones(2 * k + 1) / (2 * k + 1), mode="valid")
            d, along = seg_distance(xs, zs, pts)
            target = np.interp(along * total, t, prof)
            w = falloff(d, float(o.get("width", 12)) / 2 + 6, .45)
            h[...] = h * (1 - w) + target * w
        _local(m, op, f)
    elif kind == "smooth":
        r = reg()
        for _ in range(int(op.get("iterations", 2))):
            p = np.pad(h, 1, mode="edge")
            blur = (p[:-2, 1:-1] + p[2:, 1:-1] + p[1:-1, :-2] + p[1:-1, 2:] + 4 * p[1:-1, 1:-1]) / 8
            h[...] = h * (1 - r) + blur * r
    elif kind == "terrace":
        step, sharp = float(op["step"]), float(op.get("sharpness", .6))
        q = h / step
        base = np.floor(q)
        frac = q - base
        shaped = np.clip((frac - .5) * (1 + sharp * 8) + .5, 0, 1)
        h[...] = h + ((base + shaped) * step - h) * reg()
    elif kind == "offset":
        h += float(op["amount"]) * reg()
    elif kind == "scale":
        pivot = op.get("pivot")
        pivot = float(h.mean()) if pivot is None else float(pivot)
        r = reg()
        h[...] = h + ((h - pivot) * float(op["factor"]) + pivot - h) * r
    elif kind == "clamp":
        np.clip(h, float(op.get("min", MIN_H)), float(op.get("max", MAX_H)), out=h)
    else:
        raise ValueError(f"Unknown sculpt op '{kind}'.\n{SCULPT_HELP}")


@mcp.tool()
def sculpt(ops: list[dict]) -> str:
    """Change the heightfield with a list of ops, applied in order.
    noise {amplitude, scale=120, octaves=5, ridged, seed, region} | raise {x,z,radius,amount,hardness} |
    plateau {x,z,radius,height,hardness=0.7} | flatten {x,z,radius,height?,strength} |
    ridge {points,width,amount,hardness,noise} | ramp {from,to,width,height_from?,height_to?} |
    road {points,width=12,smooth=40} | smooth {iterations,region} | terrace {step,sharpness,region} |
    offset {amount,region} | scale {factor,pivot?,region} | clamp {min,max}.
    region: {"circle":[x,z,r]} | {"rect":[x0,z0,x1,z1]} | {"polygon":[[x,z],...]} (+ "soft": m).
    Local ops are mirrored automatically when symmetry is on ("mirror": false to skip).
    Steepness rule of thumb (cosine profiles): max slope ~ atan(1.57 * amount / (half_width * (1 - hardness))).
    Units stop at 28 deg, so keep amount <= ~0.33 * half_width * (1 - hardness) where units must pass;
    steeper only for deliberate cliffs/walls. Check with preview(mode="slope")."""
    m = current()
    checkpoint()
    for op in ops:
        _sculpt_one(m, op)
    np.clip(m.heights, MIN_H, MAX_H, out=m.heights)
    m.symmetrize()
    s = m.slope_grid()
    return (f"Applied {len(ops)} op(s). Height {m.heights.min():.1f}-{m.heights.max():.1f} m (mean {m.heights.mean():.1f}); "
            f"{(s > SLOPE_LIMIT).mean() * 100:.1f}% of the map is too steep for units (> {SLOPE_LIMIT:.0f} deg).")


# ----------------------------------------------------------------------------- tools: paint

def _paint_mask(m, op, y0, y1, x0, x1):
    xs, zs = m.splat_xz(y0, y1, x0, x1)
    kind = op.get("op")
    strength = float(op.get("strength", 1))
    if kind == "fill":
        w = region_mask(m, xs, zs, op.get("region"))
    elif kind == "circle":
        d = np.hypot(xs - op["x"], zs - op["z"])
        w = falloff(d, float(op["radius"]), float(op.get("hardness", .5)))
        if m.symmetry != "none" and op.get("mirror") is not False:
            mx, mz = m.mirror(op["x"], op["z"])
            w = np.maximum(w, falloff(np.hypot(xs - mx, zs - mz), float(op["radius"]), float(op.get("hardness", .5))))
    elif kind == "path":
        d, _ = seg_distance(xs, zs, op["points"])
        width = float(op.get("width", 10))
        w = falloff(d, width / 2, float(op.get("hardness", .6)))
        if m.symmetry != "none" and op.get("mirror") is not False:
            d2, _ = seg_distance(xs, zs, [m.mirror(*p) for p in op["points"]])
            w = np.maximum(w, falloff(d2, width / 2, float(op.get("hardness", .6))))
        if op.get("noise"):
            w = w * np.clip(1 + float(op["noise"]) * fbm(xs, zs, 6, 2, m.seed + 3), 0, 1)
    elif kind == "rule":
        w = region_mask(m, xs, zs, op.get("region"))
        edge = float(op.get("edge", 3))
        if "min_slope" in op or "max_slope" in op:
            s = m.sample(m.slope_cache, xs, zs)
            if "min_slope" in op:
                w = w * np.clip((s - float(op["min_slope"])) / edge + .5, 0, 1)
            if "max_slope" in op:
                w = w * np.clip((float(op["max_slope"]) - s) / edge + .5, 0, 1)
        if "min_height" in op or "max_height" in op:
            hh = m.sample(m.heights, xs, zs)
            if "min_height" in op:
                w = w * np.clip((hh - float(op["min_height"])) / edge + .5, 0, 1)
            if "max_height" in op:
                w = w * np.clip((float(op["max_height"]) - hh) / edge + .5, 0, 1)
        if "noise" in op:
            nz = op["noise"]
            n = fbm(xs, zs, float(nz.get("scale", 40)), int(nz.get("octaves", 3)), int(nz.get("seed", m.seed + 11)))
            th = float(nz.get("threshold", 0))
            w = w * np.clip((n - th) / float(nz.get("softness", .15)) + .5, 0, 1)
    else:
        raise ValueError(f"Unknown paint op '{kind}'")
    return np.clip(w * strength, 0, 1).astype(np.float32)


def _paint_bbox(m, op):
    """Pixel bounds an op can touch, so big maps are not reprocessed for small strokes."""
    H, W = m.splat.shape[:2]
    pts = []
    if op.get("op") == "circle":
        r = float(op["radius"])
        for cx, cz in [(op["x"], op["z"]), m.mirror(op["x"], op["z"])]:
            pts += [(cx - r, cz - r), (cx + r, cz + r)]
    elif op.get("op") == "path":
        r = float(op.get("width", 10)) / 2
        for p in op["points"]:
            for cx, cz in [p, m.mirror(*p)]:
                pts += [(cx - r, cz - r), (cx + r, cz + r)]
    else:
        return 0, H, 0, W
    xs = [p[0] for p in pts]
    zs = [p[1] for p in pts]
    x0 = max(0, int((min(xs) + m.width / 2) * m.ppm) - 1)
    x1 = min(W, int((max(xs) + m.width / 2) * m.ppm) + 2)
    y0 = max(0, int((min(zs) + m.depth / 2) * m.ppm) - 1)
    y1 = min(H, int((max(zs) + m.depth / 2) * m.ppm) + 2)
    return y0, max(y0, y1), x0, max(x0, x1)


@mcp.tool()
def paint(ops: list[dict]) -> str:
    """Paint ground layers (name or index 0-7, see map_guide). Ops, applied in order:
    fill {layer, region?, strength=1} |
    circle {x, z, radius, layer, hardness=0.5, strength=1} |
    path {points:[[x,z],...], width=10, layer, hardness=0.6, noise=0, strength=1}   (roads: layer "Tanah jalan") |
    rule {layer, min_slope?, max_slope?, min_height?, max_height?, edge=3,
          noise?: {scale=40, threshold=0, softness=0.15, octaves=3, seed}, region?, strength=1}
    Mirrored automatically when symmetry is on."""
    m = current()
    checkpoint()
    m.slope_cache = m.slope_grid()
    for op in ops:
        layer = layer_index(op["layer"])
        y0, y1, x0, x1 = _paint_bbox(m, op)
        if y0 >= y1 or x0 >= x1:
            continue
        for ys in range(y0, y1, 512):   # row chunks keep memory small on 4096 px splats
            ye = min(y1, ys + 512)
            w = _paint_mask(m, op, ys, ye, x0, x1)[..., None]
            old = m.splat[ys:ye, x0:x1].astype(np.float32)
            target = np.zeros(8, np.float32)
            target[layer] = 255
            m.splat[ys:ye, x0:x1] = normalize_splat(old * (1 - w) + target * w)
    m.symmetrize()
    share = m.splat.reshape(-1, 8).astype(np.float64).mean(axis=0) / 255 * 100
    return "Painted. Coverage: " + ", ".join(f"{LAYERS[i]} {share[i]:.0f}%" for i in range(8) if share[i] >= .5)


# ----------------------------------------------------------------------------- tools: starts, deposits

@mcp.tool()
def set_starts(points: list[list[float]], flatten: bool = True, flatten_radius: float = 48) -> str:
    """Set start positions. With symmetry on give one to four west starts in team order.
    Mirrored east starts are added automatically. With symmetry none give
    2, 4, 6 or 8 points in team order (even = west alliance). flatten: level a base pad under each start."""
    m = current()
    checkpoint()
    starts = [None] * 8
    if m.symmetry == "none":
        if len(points) not in (2, 4, 6, 8):
            raise ValueError("Give 2, 4, 6 or 8 starts without symmetry")
        for i, p in enumerate(points):
            starts[i] = (float(p[0]), float(p[1]))
    else:
        if len(points) not in (1, 2, 3, 4):
            raise ValueError("Give 1 to 4 starts; mirrored partners are added")
        for i, p in enumerate(points):
            starts[2 * i] = (float(p[0]), float(p[1]))
            starts[2 * i + 1] = m.mirror(float(p[0]), float(p[1]))
    m.starts = starts
    if flatten:
        for s in starts:
            if s:
                _sculpt_one(m, {"op": "flatten", "x": s[0], "z": s[1], "radius": flatten_radius, "mirror": False})
        m.symmetrize()
    removed = _clear_flora_near([s for s in starts if s], START_CLEAR)
    return f"Starts: {[(round(s[0]), round(s[1])) for s in starts if s]}" + (f"; removed {removed} flora" if removed else "")


@mcp.tool()
def add_deposits(points: list[list[float]], flatten: bool = True) -> str:
    """Add iron deposits at [[x,z],...]. Mirrored copies are added when symmetry is on (a point on the
    mirror line is added once). flatten: level 12 m under each deposit so the extractor can be built."""
    m = current()
    checkpoint()
    added = []
    for p in points:
        for q in [(float(p[0]), float(p[1])), m.mirror(float(p[0]), float(p[1]))]:
            if any(math.hypot(q[0] - r[0], q[1] - r[1]) < 3 for r in m.iron + added):
                continue
            added.append(q)
    m.iron += added
    if flatten:
        for q in added:
            _sculpt_one(m, {"op": "flatten", "x": q[0], "z": q[1], "radius": 22, "hardness": .55, "mirror": False})
        m.symmetrize()
    removed = _clear_flora_near(added, DEPOSIT_CLEAR)
    return f"Added {len(added)} deposit(s); total {len(m.iron)}." + (f" Removed {removed} flora." if removed else "")


@mcp.tool()
def remove_deposits(points: list[list[float]] | None = None, radius: float = 10, clear_all: bool = False) -> str:
    """Remove deposits within radius of the given points (and their mirrors), or all of them."""
    m = current()
    checkpoint()
    before = len(m.iron)
    if clear_all:
        m.iron = []
    else:
        targets = [tuple(p) for p in points or []]
        targets += [m.mirror(*p) for p in targets]
        m.iron = [q for q in m.iron if all_far(q, targets, radius)]
    return f"Removed {before - len(m.iron)}; {len(m.iron)} left."


def all_far(q, targets, radius):
    return all(math.hypot(q[0] - t[0], q[1] - t[1]) >= radius for t in targets)


# ----------------------------------------------------------------------------- tools: flora

def _flora_types(spec):
    if not spec:
        return list(range(len(FLORA)))
    out = []
    for s in spec:
        s_l = s.lower()
        if s_l in ("trees", "tree"):
            out += [i for i, f in enumerate(FLORA) if f["kind"] == "tree"]
        elif s_l in ("rocks", "rock"):
            out += [i for i, f in enumerate(FLORA) if f["kind"] == "rock"]
        else:
            hits = [i for i, n in enumerate(FLORA_NAMES) if n.lower() == s_l or n.lower().startswith(s_l + " ")]
            if not hits:
                raise ValueError(f"Unknown flora '{s}'. Use trees, rocks, or names: {FLORA_NAMES}")
            out += hits
    return sorted(set(out))


def _clear_flora_near(points, radius):
    m = current()
    before = len(m.flora)
    m.flora = [f for f in m.flora if all_far((f["x"], f["z"]), points, radius)]
    return before - len(m.flora)


@mcp.tool()
def scatter_flora(types: list[str] | None = None, density: float = 0.6, region: dict | None = None,
                  max_slope: float | None = None, min_height: float | None = None, max_height: float | None = None,
                  clumping: float = 0.0, clump_scale: float = 60.0, seed: int | None = None) -> str:
    """Scatter trees/rocks. types: ["trees"], ["rocks"], ["spruce"], ["alder"] or exact names (default: all).
    density 0..1 (1 = as tight as the kit spacing). region as in sculpt (default whole map).
    clumping 0..1 makes natural patches/forests from noise (0 = even). Roads, sand (trees), starts,
    deposits, the map edge and slopes over 26 deg (trees) / 42 deg (rocks) are kept clear.
    Mirrored when symmetry is on."""
    m = current()
    checkpoint()
    kinds = _flora_types(types)
    rng = np.random.default_rng(m.seed * 31 + len(m.flora) if seed is None else seed)
    spacing = float(np.mean([FLORA[i]["spacing"] for i in kinds]))
    gap = spacing / max(.25, math.sqrt(max(density, .01)))
    n = int(m.width * m.depth / (gap * gap) * 1.6)
    xs = rng.uniform(-m.width / 2 + 4, m.width / 2 - 4, n).astype(np.float32)
    zs = rng.uniform(-m.depth / 2 + 4, m.depth / 2 - 4, n).astype(np.float32)
    if m.symmetry in ("rotate", "mirror_x"):
        keep = xs < 0
    elif m.symmetry == "mirror_z":
        keep = zs < 0
    else:
        keep = np.ones(n, bool)
    keep &= region_mask(m, xs, zs, region) >= rng.uniform(0, 1, n)
    if clumping > 0:
        c = fbm(xs, zs, clump_scale, 3, (m.seed if seed is None else seed) + 21)
        keep &= np.clip((c + .6 - clumping * 1.2) * 3, 0, 1) >= rng.uniform(0, 1, n)
    slope = m.sample(m.slope_grid(), xs, zs)
    hh = m.sample(m.heights, xs, zs)
    if min_height is not None:
        keep &= hh >= min_height
    if max_height is not None:
        keep &= hh <= max_height
    px = np.clip(((xs + m.width / 2) * m.ppm).astype(int), 0, m.splat.shape[1] - 1)
    pz = np.clip(((zs + m.depth / 2) * m.ppm).astype(int), 0, m.splat.shape[0] - 1)
    road = m.splat[pz, px, ROAD_LAYER] / 255.0
    sand = m.splat[pz, px, SAND_LAYER] / 255.0
    types_pick = rng.choice(kinds, n)
    is_tree = np.array([FLORA[t]["kind"] == "tree" for t in types_pick])
    keep &= slope <= np.where(is_tree, 26.0, 42.0)
    if max_slope is not None:
        keep &= slope <= max_slope
    keep &= road <= .3
    keep &= ~(is_tree & (sand > .5))
    clear = [(s, START_CLEAR) for s in m.starts if s] + [(d, DEPOSIT_CLEAR) for d in m.iron]
    for (cx, cz), r in clear:
        keep &= (xs - cx) ** 2 + (zs - cz) ** 2 >= r * r
    # Spacing check against existing and new flora on an 8 m hash grid.
    cell = 8.0
    grid = {}
    for f in m.flora:
        grid.setdefault((int(f["x"] // cell), int(f["z"] // cell)), []).append((f["x"], f["z"], FLORA[f["type"]]["spacing"]))
    added = 0
    for i in np.nonzero(keep)[0]:
        x, z, t = float(xs[i]), float(zs[i]), int(types_pick[i])
        info = FLORA[t]
        need = info["spacing"] / max(.25, math.sqrt(max(density, .01)))
        crowded = False
        gx, gz = int(x // cell), int(z // cell)
        reach = int(math.ceil(need / cell))
        for ax in range(gx - reach, gx + reach + 1):
            for az in range(gz - reach, gz + reach + 1):
                for ox, oz, osp in grid.get((ax, az), ()):
                    d = min(need, osp / max(.25, math.sqrt(max(density, .01))))
                    if (ox - x) ** 2 + (oz - z) ** 2 < d * d:
                        crowded = True
                        break
                if crowded:
                    break
            if crowded:
                break
        if crowded:
            continue
        s = float(rng.uniform(info["scaleMin"], info["scaleMax"]))
        yaw = float(rng.uniform(0, 360))
        rot = quat_euler(float(rng.uniform(-12, 12)), yaw, float(rng.uniform(-12, 12))) if info["kind"] == "rock" \
            else quat_euler(0, yaw, 0)
        item = {"type": t, "x": x, "z": z, "lift": -info["sink"] * s, "rot": rot, "scale": s,
                "sy": s * float(rng.uniform(.9, 1.12)),
                "sz": s * float(rng.uniform(.7, 1.3)) if info["kind"] == "rock" else s}
        m.flora.append(item)
        grid.setdefault((gx, gz), []).append((x, z, info["spacing"]))
        added += 1
        if m.symmetry != "none":
            mx, mz = m.mirror(x, z)
            if math.hypot(mx - x, mz - z) >= need:
                twin = dict(item, x=mx, z=mz, rot=mirror_quat(m, rot))
                m.flora.append(twin)
                grid.setdefault((int(mx // cell), int(mz // cell)), []).append((mx, mz, info["spacing"]))
                added += 1
    trees = sum(FLORA[f["type"]]["kind"] == "tree" for f in m.flora)
    return f"Added {added} flora. Total {len(m.flora)} ({trees} trees, {len(m.flora) - trees} rocks)."


@mcp.tool()
def clear_flora(region: dict | None = None, types: list[str] | None = None) -> str:
    """Remove flora in a region (default whole map), optionally only some types. Mirrored when symmetry is on."""
    m = current()
    checkpoint()
    kinds = set(_flora_types(types))
    before = len(m.flora)
    if not m.flora:
        return "No flora."
    xs = np.array([f["x"] for f in m.flora], np.float32)
    zs = np.array([f["z"] for f in m.flora], np.float32)
    inside = region_mask(m, xs, zs, region) >= .5
    if m.symmetry != "none" and region:
        mx, mz = np.array([m.mirror(x, z) for x, z in zip(xs, zs)], np.float32).T
        inside |= region_mask(m, mx, mz, region) >= .5
    m.flora = [f for f, hit in zip(m.flora, inside) if not (hit and f["type"] in kinds)]
    return f"Removed {before - len(m.flora)} flora; {len(m.flora)} left."


# ----------------------------------------------------------------------------- tools: validate

def _reachability(m):
    """Connected passable areas on a 4 m grid (slope <= limit, outside tree blockers)."""
    cell = 4
    cols, rows = m.width // cell, m.depth // cell
    slope = m.slope_grid()
    # max slope of the 2 m vertices inside each 4 m cell
    s = np.maximum.reduce([slope[0:-1:2, 0:-1:2], slope[1::2, 0:-1:2], slope[0:-1:2, 1::2], slope[1::2, 1::2]])
    s = s[:rows, :cols]
    passable = s <= SLOPE_LIMIT
    cx = (np.arange(cols) + .5) * cell - m.width / 2
    cz = (np.arange(rows) + .5) * cell - m.depth / 2
    for x, z, r in m.blockers():
        c0, c1 = int((x - r + m.width / 2) // cell), int((x + r + m.width / 2) // cell)
        r0, r1 = int((z - r + m.depth / 2) // cell), int((z + r + m.depth / 2) // cell)
        for rr in range(max(0, r0), min(rows, r1 + 1)):
            for cc in range(max(0, c0), min(cols, c1 + 1)):
                if (cx[cc] - x) ** 2 + (cz[rr] - z) ** 2 <= r * r:
                    passable[rr, cc] = False
    # A 4 m cell touching any static span is unavailable in this conservative preview.
    for b in m.obstacles:
        x, z = b["x"] + m.width / 2, b["y"] + m.depth / 2
        w, d = b["width"] / 2, b["depth"] / 2
        r0, r1 = max(0, math.floor((z-d)/cell)), max(0, math.ceil((z+d)/cell))
        c0, c1 = max(0, math.floor((x-w)/cell)), max(0, math.ceil((x+w)/cell))
        passable[r0:r1, c0:c1] = False
    label = np.full((rows, cols), -1, np.int32)
    sizes = []
    for r0 in range(rows):
        for c0 in range(cols):
            if not passable[r0, c0] or label[r0, c0] >= 0:
                continue
            n = len(sizes)
            q = deque([(r0, c0)])
            label[r0, c0] = n
            count = 0
            while q:
                r, c = q.popleft()
                count += 1
                for rr, cc in ((r + 1, c), (r - 1, c), (r, c + 1), (r, c - 1)):
                    if 0 <= rr < rows and 0 <= cc < cols and passable[rr, cc] and label[rr, cc] < 0:
                        label[rr, cc] = n
                        q.append((rr, cc))
            sizes.append(count)

    def comp(x, z, search=10):
        best = None
        for dz in range(-search, search + 1, cell):
            for dx in range(-search, search + 1, cell):
                c, r = int((x + dx + m.width / 2) // cell), int((z + dz + m.depth / 2) // cell)
                if 0 <= r < rows and 0 <= c < cols and label[r, c] >= 0:
                    if best is None or sizes[label[r, c]] > sizes[best]:
                        best = label[r, c]
        return best
    return passable, comp


@mcp.tool()
def validate() -> str:
    """Check the map like the editor's Cek button, plus a quick reachability test (4 m grid, slope and trees)
    from start 1 to every start and deposit. Errors must be fixed before save; warnings are advice."""
    m = current()
    errors, warns = [], []
    blk = list(m.blockers())
    if not (m.starts[0] and m.starts[1]):
        errors.append("Start 1 and 2 are required.")
    if any(m.starts[m.start_count():]):
        errors.append("Place consecutive pairs of starts.")
    if not m.iron:
        errors.append("No iron deposits.")
    for i, p in enumerate(m.starts):
        if not p:
            continue
        name = f"Start {i + 1} ({p[0]:.0f},{p[1]:.0f})"
        slope = m.max_slope(p[0], p[1], 24)
        if slope > 10:
            warns.append(f"{name}: slope {slope:.0f} deg within 24 m (bases need flat ground).")
        if abs(p[0]) > m.width / 2 - 40 or abs(p[1]) > m.depth / 2 - 40:
            errors.append(f"{name}: closer than 40 m to the edge.")
        trees = sum(math.hypot(b[0] - p[0], b[1] - p[1]) < START_CLEAR for b in blk)
        if trees:
            warns.append(f"{name}: {trees} trees within {START_CLEAR:.0f} m.")
        near = sum(math.hypot(q[0] - p[0], q[1] - p[1]) < 160 for q in m.iron)
        if near < 3:
            warns.append(f"{name}: only {near} deposits within 160 m.")
    if m.starts[0] and m.starts[1] and math.dist(m.starts[0], m.starts[1]) < 250:
        warns.append("Starts 1 and 2 are closer than 250 m.")
    for j, p in enumerate(m.iron):
        name = f"Deposit {j + 1} ({p[0]:.0f},{p[1]:.0f})"
        slope = m.max_slope(p[0], p[1], 8)
        if slope > 8:
            (errors if slope > 14 else warns).append(f"{name}: slope {slope:.0f} deg (> 8, extractor may fail).")
        if abs(p[0]) > m.width / 2 - 8 or abs(p[1]) > m.depth / 2 - 8:
            errors.append(f"{name}: too close to the edge.")
        if any(math.hypot(b[0] - p[0], b[1] - p[1]) < b[2] + 5 for b in blk):
            errors.append(f"{name}: covered by trees.")
        for k in range(j + 1, len(m.iron)):
            if math.dist(m.iron[k], p) < 24:
                warns.append(f"Deposits {j + 1} and {k + 1} are closer than 24 m.")
        if any(s and math.dist(s, p) < 30 for s in m.starts):
            warns.append(f"{name}: closer than 30 m to a start.")
        if m.symmetry != "none":
            mp = m.mirror(*p)
            if math.dist(mp, p) > 8 and not any(math.dist(q, mp) < 3 for q in m.iron):
                warns.append(f"{name}: no mirrored partner.")
    passable, comp = _reachability(m)
    if m.starts[0]:
        home = comp(*m.starts[0])
        if home is None:
            errors.append("Start 1 sits on impassable ground.")
        else:
            for i, p in enumerate(m.starts[1:], 2):
                if p and comp(*p) != home:
                    errors.append(f"Start {i} cannot be reached from start 1 (slope/trees).")
            for j, p in enumerate(m.iron, 1):
                if comp(*p) != home:
                    errors.append(f"Deposit {j} ({p[0]:.0f},{p[1]:.0f}) cannot be reached from start 1.")
    per_start = []
    for p in m.starts:
        if p:
            per_start.append(sum(math.dist(q, p) < 160 for q in m.iron))
    stats = (f"Stats: {m.width}x{m.depth} m, height {m.heights.min():.0f}-{m.heights.max():.0f} m, "
             f"{(~passable).mean() * 100:.0f}% impassable, {len(m.iron)} deposits "
             f"(within 160 m of each start: {per_start}), {len(m.flora)} flora.")
    lines = [stats]
    lines += [f"ERROR {e}" for e in errors] + [f"warn  {w}" for w in warns]
    lines.append("PASS (no errors)." if not errors else f"{len(errors)} error(s), {len(warns)} warning(s).")
    return "\n".join(lines)


# ----------------------------------------------------------------------------- tools: preview

LAYER_LIN = np.array([layer["target"] for layer in KIT["layers"]], np.float32)


def _composite(m, w, h, shaded):
    px = np.clip(((np.arange(w) + .5) / w * m.splat.shape[1]).astype(int), 0, m.splat.shape[1] - 1)
    pz = np.clip(((np.arange(h) + .5) / h * m.splat.shape[0]).astype(int), 0, m.splat.shape[0] - 1)
    s = m.splat[pz][:, px].astype(np.float32)          # [h (0 = south), w, 8]
    total = s.sum(-1, keepdims=True)
    col = np.where(total > 0, (s @ LAYER_LIN) / np.maximum(total, 1), LAYER_LIN[0])
    if shaded:
        wx = (np.arange(w) + .5) / w * m.width - m.width / 2
        wz = (np.arange(h) + .5) / h * m.depth - m.depth / 2
        X, Z = np.meshgrid(wx, wz)
        e = GRID
        dx = (m.sample(m.heights, X + e, Z) - m.sample(m.heights, X - e, Z)) / (2 * e)
        dz = (m.sample(m.heights, X, Z + e) - m.sample(m.heights, X, Z - e)) / (2 * e)
        n = np.stack([-dx, np.ones_like(dx), -dz], -1)
        n /= np.linalg.norm(n, axis=-1, keepdims=True)
        cliff = np.clip((.93 - n[..., 1]) / (.93 - .85), 0, 1)[..., None]
        col = col * (1 - cliff) + LAYER_LIN[CLIFF_LAYER] * cliff
        light = np.array([-.45, .75, .5])
        light /= np.linalg.norm(light)
        lit = np.clip(n @ light, 0, 1)
        col = col * (.55 + (1.25 - .55) * lit)[..., None]
    img = (srgb(col) * 255 + .5).astype(np.uint8)
    if shaded:
        for f in m.flora:
            if FLORA[f["type"]]["kind"] != "tree":
                continue
            x, y = int((f["x"] / m.width + .5) * w), int((f["z"] / m.depth + .5) * h)
            if 0 <= x < w and 0 <= y < h:
                p = img[y, x].astype(np.float32)
                img[y, x] = (p * [.55, .62, .5]).astype(np.uint8)
    return img[::-1]   # image top = north


@mcp.tool()
def preview(mode: str = "color", size: int = 640, overlay: bool = True) -> Image:
    """Top-down image of the map (north up, east right). mode: color (shaded ground + trees) | height
    (grey + 10 m contours) | slope (green ok, yellow near the 28 deg limit, red impassable).
    overlay: starts (team-coloured, numbered), deposits (orange), 128 m grid."""
    m = current()
    size = int(min(max(size, 256), 1024))
    w, h = size, max(1, round(size * m.depth / m.width))
    if mode == "color":
        img = _composite(m, w, h, True)
        img = img.copy()
        for f in m.flora:   # trees as dark 2 px dots, rocks as faint grey pixels
            x, y = int((f["x"] / m.width + .5) * w), int((.5 - f["z"] / m.depth) * h)
            if not (0 <= x < w - 1 and 0 <= y < h - 1):
                continue
            if FLORA[f["type"]]["kind"] == "tree":
                img[y:y + 2, x:x + 2] = (img[y:y + 2, x:x + 2] * [.35, .45, .3]).astype(np.uint8)
            else:
                img[y, x] = (img[y, x] * .6 + 60).astype(np.uint8)
    else:
        X, Z = np.meshgrid((np.arange(w) + .5) / w * m.width - m.width / 2,
                           (np.arange(h) + .5) / h * m.depth - m.depth / 2)
        if mode == "height":
            hh = m.sample(m.heights, X, Z)
            lo, hi = float(m.heights.min()), float(m.heights.max())
            g = (hh - lo) / max(hi - lo, 1e-3)
            img = np.repeat((40 + g * 200)[..., None], 3, -1)
            band = np.floor(hh / 10)
            edge = (np.diff(band, axis=0, prepend=band[:1]) != 0) | (np.diff(band, axis=1, prepend=band[:, :1]) != 0)
            img[edge] = (200, 120, 40)
            img = img.astype(np.uint8)
        elif mode == "slope":
            s = m.sample(m.slope_grid(), X, Z)
            img = np.zeros((h, w, 3), np.uint8)
            img[:] = (70, 150, 70)
            img[s > SLOPE_LIMIT - 6] = (220, 200, 60)
            img[s > SLOPE_LIMIT] = (210, 50, 40)
            for x, z, r in m.blockers():
                c, rr = int((x / m.width + .5) * w), int((z / m.depth + .5) * h)
                if 0 <= c < w and 0 <= rr < h:
                    img[rr, c] = (20, 60, 20)
        else:
            raise ValueError("mode: color | height | slope")
        img = img[::-1].copy()
    pil = PILImage.fromarray(img, "RGB")
    if overlay:
        d = ImageDraw.Draw(pil)
        sx, sz = w / m.width, h / m.depth

        def to_px(x, z):
            return (x + m.width / 2) * sx, (m.depth / 2 - z) * sz
        for g in range(-m.width // 2 + 128, m.width // 2, 128):
            d.line([to_px(g, -m.depth / 2), to_px(g, m.depth / 2)], fill=(150, 150, 150), width=1)
        for g in range(-m.depth // 2 + 128, m.depth // 2, 128):
            d.line([to_px(-m.width / 2, g), to_px(m.width / 2, g)], fill=(150, 150, 150), width=1)
        for q in m.iron:
            x, y = to_px(*q)
            d.ellipse([x - 3, y - 3, x + 3, y + 3], fill=(255, 150, 30), outline=(0, 0, 0))
        for i, p in enumerate(m.starts):
            if p:
                x, y = to_px(*p)
                r = START_CLEAR * sx
                d.ellipse([x - r, y - r, x + r, y + r], outline=TEAM_COLORS[i], width=2)
                d.text((x - 3, y - 6), str(i + 1), fill=(255, 255, 255))
    buf = BytesIO()
    pil.save(buf, "PNG")
    return Image(data=buf.getvalue(), format="png")


# ----------------------------------------------------------------------------- save / files

def read_instances(data):
    if data[:4] != b"FLI1":
        raise ValueError("Instances.bytes")
    o = 4
    (names,) = struct.unpack_from("<i", data, o)
    o += 4
    index = []
    for _ in range(names):
        (n,) = struct.unpack_from("<i", data, o)
        o += 4
        name = data[o:o + n].decode("utf-8")
        o += n
        index.append(FLORA_NAMES.index(name) if name in FLORA_NAMES else -1)
    (count,) = struct.unpack_from("<i", data, o)
    o += 4
    out = []
    for _ in range(count):
        t, x, z, lift, qx, qy, qz, qw, s, sy, sz = struct.unpack_from("<i10f", data, o)
        o += 44
        if 0 <= t < names and index[t] >= 0:
            out.append({"type": index[t], "x": x, "z": z, "lift": lift, "rot": (qx, qy, qz, qw),
                        "scale": s, "sy": sy, "sz": sz})
    return out


def write_instances(flora):
    out = bytearray(b"FLI1")
    out += struct.pack("<i", len(FLORA_NAMES))
    for name in FLORA_NAMES:
        b = name.encode("utf-8")
        out += struct.pack("<i", len(b)) + b
    out += struct.pack("<i", len(flora))
    for f in flora:
        out += struct.pack("<i10f", f["type"], f["x"], f["z"], f["lift"], *f["rot"], f["scale"], f["sy"], f["sz"])
    return bytes(out)


def fnum(v, digits=3):
    s = f"{v:.{digits}f}".rstrip("0").rstrip(".")
    return "0" if s in ("-0", "") else s


def write_meta(path, template, max_size=0):
    meta = Path(str(path) + ".meta")
    if meta.exists():
        return
    if template is None:
        text = ("fileFormatVersion: 2\nguid: 0\nfolderAsset: yes\nDefaultImporter:\n  externalObjects: {}\n"
                "  userData: \n  assetBundleName: \n  assetBundleVariant: \n")
    else:
        text = (RES / template).read_text(encoding="utf-8")
    text = re.sub(r"(?m)^guid: \w+", "guid: " + uuid.uuid4().hex, text)
    if max_size:
        text = re.sub(r"maxTextureSize: \d+", f"maxTextureSize: {min(8192, 1 << (max_size - 1).bit_length())}", text)
    meta.write_bytes(text.encode("utf-8"))


def map_json(m):
    count = m.start_count()
    starts = [m.starts[i] or (0.0, 0.0) for i in range(count)]
    parts = [f'{{"width":{m.width},"depth":{m.depth},"grid":{GRID},"seed":{m.seed},"hasGate":false,'
             f'"scannedSurface":true,"editor":true,"splatPerMeter":{m.ppm},'
             f'"title":"{m.title.replace(chr(92), "").replace(chr(34), "")}"']
    parts.append(',"starts":[' + ",".join(f"[{fnum(s[0])},{fnum(s[1])}]" for s in starts) + "]")
    awal = []
    for s in starts:
        west = s[0] < 0
        awal.append(f'{{"hadap":{1 if west else 3},"insinyur":[{144 if west else -144},{72 if s[1] < 0 else -72}]}}')
    parts.append(',"awal":[' + ",".join(awal) + "]")
    parts.append(',"iron":[' + ",".join(f"[{fnum(q[0])},{fnum(q[1])}]" for q in m.iron) + "]")
    parts.append(',"blockers":' + json.dumps(m.obstacles, separators=(",", ":")) + ',"trees":[' + ",".join(f"[{fnum(x)},{fnum(z)},{fnum(r)}]" for x, z, r in m.blockers()) + "]")
    parts.append(',"heights":[' + ",".join(fnum(float(v), 4) for v in m.heights.ravel()) + "]}")
    return "".join(parts)


def card(m, p):
    return {"x": round((p[0] + m.width / 2) / m.width, 6), "y": round(.5 - p[1] / m.depth, 6)}


@mcp.tool()
def save(overwrite: bool = False, add_to_menu: bool = False) -> str:
    """Write the map to Assets/Resources/PathTest/<key>/ (same files as the Unity editor) and the menu
    preview RtsUi/Maps/<key>.jpg. Refuses to overwrite an existing folder unless overwrite=True (a map opened
    with load_map may be saved over itself). add_to_menu: also list it in the skirmish menu (RtsUi/Maps.json)
    -- only when the user asked for that; the menu currently holds only Green Peak on purpose.
    Unity picks the files up when its window gets focus. Run validate first."""
    m = current()
    folder = MAPS / m.key
    if (folder / "Map.json").exists() and not overwrite and not m.loaded_from_disk:
        raise ValueError(f"{folder} exists. Pass overwrite=True to replace it.")
    if m.key in ("puncak", "galangan", "wadi", "pasir"):
        raise ValueError("Refusing to overwrite a hand-built reference map.")
    folder.mkdir(parents=True, exist_ok=True)
    write_meta(folder, None)
    (folder / "Map.json").write_bytes(map_json(m).encode("utf-8"))
    write_meta(folder / "Map.json", "PathTest/puncak/Map.json.meta")
    for name, chans in (("Splat1.png", slice(0, 4)), ("Splat2.png", slice(4, 8))):
        PILImage.fromarray(np.ascontiguousarray(m.splat[::-1, :, chans]), "RGBA").save(folder / name, optimize=False)
        write_meta(folder / name, "PathTest/wadi/SurfaceMask.png.meta", max(m.splat.shape[:2]))
    (folder / "Instances.bytes").write_bytes(write_instances(m.flora))
    write_meta(folder / "Instances.bytes", "PathTest/puncak/Flora.bytes.meta")
    gw = min(2048, m.width * 2)
    PILImage.fromarray(_composite(m, gw, max(1, round(gw * m.depth / m.width)), False), "RGB") \
        .save(folder / "Ground.jpg", quality=90)
    write_meta(folder / "Ground.jpg", "PathTest/puncak/Ground.jpg.meta")
    prev = RES / "RtsUi" / "Maps" / f"{m.key}.jpg"
    if not prev.exists() or not (folder / "District.json").is_file():
        PILImage.fromarray(_composite(m, 768, max(1, round(768 * m.depth / m.width)), True), "RGB").save(prev, quality=88)
    write_meta(prev, "RtsUi/Maps/pasir.jpg.meta")
    msg = f"Saved {folder.relative_to(ROOT)} and {prev.relative_to(ROOT)}."
    if add_to_menu:
        path = RES / "RtsUi" / "Maps.json"
        catalog = json.loads(path.read_text(encoding="utf-8"))
        catalog["maps"] = [x for x in catalog["maps"] if x["key"] != m.key]
        order = [i for side in (0, 1) for i in range(side, m.start_count(), 2)]
        catalog["maps"].append({
            "key": m.key, "title": m.title, "aspect": m.width / m.depth, "widthMeters": m.width,
            "heightMeters": m.depth, "starts": [card(m, m.starts[i] or (0, 0)) for i in order],
            "iron": [card(m, q) for q in m.iron], "editor": True})
        path.write_bytes((json.dumps(catalog, indent=4) + "\n").encode("utf-8"))
        msg += " Added to the skirmish menu."
    m.loaded_from_disk = True
    return msg


@mcp.tool()
def test_in_recoil(key: str | None = None) -> str:
    """Run Tools/test_map.py in headless Recoil on a saved map (deposits buildable and reachable, tanks drive
    base to base, engineers reach every deposit). Takes a few minutes. Save first."""
    key = key or current().key
    if not (MAPS / key / "Map.json").is_file():
        raise ValueError(f"{key} is not saved yet")
    p = subprocess.run([sys.executable, str(ROOT / "Tools" / "test_map.py"), key], cwd=ROOT,
                       capture_output=True, text=True, timeout=1500)
    lines = [l for l in (p.stdout + p.stderr).splitlines() if "MAPTEST" in l or "Error" in l or "Traceback" in l]
    return f"exit {p.returncode}\n" + "\n".join(lines[-60:])


if __name__ == "__main__":
    mcp.run()
