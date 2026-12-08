"""Layout design for Puncak Hijau (1024 x 1024 m, 1v1, exact 180-degree rotational symmetry).

One module owns the design so the heightfield, Recoil data, Unity masks and the Blender review
all agree. Coordinates: x east, z north, metres, map centre at the origin.

Design (west player; the east side is the same rotated 180 degrees):
  - Home terrace about 4 m above the valley, behind a meandering dry sandy creek.
  - The creek has cut banks too steep for vehicles (>30 deg) on the outside of its bends and
    three graded fords. The fords are the gates into and out of each home side.
  - Middle field: a broad central hill (about 18 m) with gentle west and east faces, rocky scarps
    on the north-east and south-west faces, and tors on the crest.
  - Flank ridges in the north and south (about 14 m) with a saddle pass for the flank road.
  - Roads follow the land: each main road crosses the creek at the middle ford and forks around
    the hill. The flank roads use the outer fords and the ridge passes.
"""
import math

import numpy as np

WIDTH = DEPTH = 1024
GRID = 2
HALF = WIDTH / 2

# Team order. 1v1 uses teams 0 and 1; 2v2 adds teams 2 and 3. Even teams hold the west terrace.
STARTS = [[-384, -96], [384, 96], [-384, 248], [384, -248]]
# Engineer spawn offsets in elmo from the start position (Recoil skenario "awal").
AWAL = [
    {"hadap": 1, "insinyur": [144, -72]},
    {"hadap": 3, "insinyur": [-144, 72]},
    {"hadap": 1, "insinyur": [144, -72]},
    {"hadap": 3, "insinyur": [-144, 72]},
]


# ----------------------------------------------------------------------------- noise helpers
def smoothstep(edge0, edge1, x):
    t = np.clip((x - edge0) / (edge1 - edge0), 0.0, 1.0)
    return t * t * (3.0 - 2.0 * t)


_FIELDS = {}


def world_noise(x, z, scale, seed):
    field = _FIELDS.get(seed)
    if field is None:
        field = _FIELDS[seed] = np.random.default_rng(seed).random((256, 256), dtype=np.float32)
    px, pz = np.asarray(x, np.float32) / scale, np.asarray(z, np.float32) / scale
    ix, iz = np.floor(px).astype(np.int32), np.floor(pz).astype(np.int32)
    fx, fz = px - ix, pz - iz
    fx = fx * fx * (3.0 - 2.0 * fx)
    fz = fz * fz * (3.0 - 2.0 * fz)
    ix, iz = ix % 256, iz % 256
    a = field[iz, ix] * (1.0 - fx) + field[iz, (ix + 1) % 256] * fx
    b = field[(iz + 1) % 256, ix] * (1.0 - fx) + field[(iz + 1) % 256, (ix + 1) % 256] * fx
    return (a * (1.0 - fz) + b * fz).astype(np.float32)


def sym_noise(x, z, scale, seed):
    """Even under 180-degree rotation: f(-x, -z) == f(x, z). Range 0..1."""
    return 0.5 * (world_noise(x, z, scale, seed) + world_noise(-x, -z, scale, seed))


def fbm(x, z, scale, seed, octaves=4):
    total, amp, norm = 0.0, 1.0, 0.0
    for i in range(octaves):
        total = total + amp * world_noise(x, z, scale / 2 ** i, seed + 17 * i)
        norm += amp
        amp *= 0.5
    return total / norm


def sym_fbm(x, z, scale, seed, octaves=4):
    return 0.5 * (fbm(x, z, scale, seed, octaves) + fbm(-x, -z, scale, seed, octaves))


# ----------------------------------------------------------------------------- polylines
def catmull_rom(points, samples=24):
    pts = [np.asarray(p, np.float64) for p in points]
    ext = [pts[0] + (pts[0] - pts[1])] + pts + [pts[-1] + (pts[-1] - pts[-2])]
    out = []
    for i in range(1, len(ext) - 2):
        p0, p1, p2, p3 = ext[i - 1], ext[i], ext[i + 1], ext[i + 2]
        for s in range(samples):
            t = s / samples
            out.append(0.5 * (2 * p1 + (-p0 + p2) * t + (2 * p0 - 5 * p1 + 4 * p2 - p3) * t * t
                              + (-p0 + 3 * p1 - 3 * p2 + p3) * t ** 3))
    out.append(pts[-1])
    return np.asarray(out)


def densify(poly, step=1.0):
    out = [poly[0]]
    for a, b in zip(poly[:-1], poly[1:]):
        n = max(1, int(math.ceil(np.linalg.norm(b - a) / step)))
        for i in range(1, n + 1):
            out.append(a + (b - a) * i / n)
    return np.asarray(out)


def rotate(poly):
    return -np.asarray(poly)[::-1]


# ----------------------------------------------------------------------------- creeks
_CREEK_WAVES = ((34.0, 97.0, 0.55), (15.0, 46.0, 1.9), (4.0, 23.0, 0.3))


def creek_x(z):
    """Centre line of the west creek. The east creek is its rotation."""
    z = np.asarray(z, np.float64)
    return -236.0 + sum(a * np.sin(z / p + f) for a, p, f in _CREEK_WAVES)


def creek_curvature(z):
    z = np.asarray(z, np.float64)
    return -sum(a / p ** 2 * np.sin(z / p + f) for a, p, f in _CREEK_WAVES[:2])


FORDS_Z = (262.0, -62.0, -338.0)  # west creek; the east creek has the rotated set
FORDS = [(float(creek_x(z)), z) for z in FORDS_Z]


def _creek_polyline():
    z = np.arange(-HALF - 20, HALF + 21, 1.0)
    return np.stack([creek_x(z), z], -1)


CREEK_W = _creek_polyline()
CREEKS = [CREEK_W, rotate(CREEK_W)]


# ----------------------------------------------------------------------------- roads
# West-half segments; each is drawn together with its 180-degree rotation.
_N, _M, _S = FORDS
ROAD_MAIN = catmull_rom([(-384, -96), (-322, -88), _M, (-182, -52), (-118, -38), (-58, -16), (0, 0)])
ROAD_SOUTH = catmull_rom([(-384, -96), (-352, -168), (-318, -246), (-284, -306), _S, (-196, -342)])
# A light track from the south ford that peters out at the foot of the south ridge (no ring road).
TRACK_SOUTH = catmull_rom([(-196, -342), (-164, -326), (-136, -300), (-118, -268)], 14)
ROAD_NORTH = catmull_rom([(-384, -96), (-364, -12), (-336, 84), (-304, 176), (-276, 236), _N,
                          (-150, 286), (-60, 326), (20, 352), (66, 410), (92, 470), (104, 530)])
# The second west base (2v2): a farm track down to the north road and a short road to the north ford.
ROAD_FARM = catmull_rom([(-326, 116), (-350, 162), (-370, 206), (-384, 248)])
ROAD_BASE2 = catmull_rom([(-384, 248), (-340, 254), (-300, 246), (-276, 236)])
ROAD_HILL = catmull_rom([(-118, -38), (-96, 20), (-70, 66), (-44, 96)], 16)


def _segments():
    out = []
    for poly, half, wear in ((ROAD_MAIN, 6.5, 1.0), (ROAD_SOUTH, 5.0, 0.85), (ROAD_NORTH, 5.0, 0.85),
                             (ROAD_FARM, 3.8, 0.7), (ROAD_BASE2, 4.6, 0.8), (ROAD_HILL, 3.4, 0.6),
                             (TRACK_SOUTH, 3.2, 0.5)):
        out += [(poly, half, wear), (rotate(poly), half, wear)]
    return out


ROADS = _segments()


# ----------------------------------------------------------------------------- buildings
# User 2026-12-08: no buildings on Puncak Hijau. Pairs would go here as
# dict(base, side=(name0, name1), kind, x, y, width, depth); building_instances() mirrors them.
BUILDING_PAIRS = []


def building_instances():
    items = []
    for pair in BUILDING_PAIRS:
        for i, sign in enumerate((1.0, -1.0)):
            items.append({"name": f"{pair['base']} {pair['side'][i]}", "kind": pair["kind"],
                          "x": float(sign * pair["x"]), "y": float(sign * pair["y"]),
                          "width": float(pair["width"]), "depth": float(pair["depth"]),
                          "yaw": 0.0 if sign > 0 else 180.0})
    return items


# ----------------------------------------------------------------------------- distance fields
_DIST_CACHE = {}


def _segment_distance_grid(polys, step=2.0):
    """Exact distance (m) to the polylines on a 2 m grid covering the map, computed once per set."""
    key = tuple(id(p) for p in polys)
    if key in _DIST_CACHE:
        return _DIST_CACHE[key]
    seg = [densify(p, 4.0) for p in polys]
    a = np.concatenate([q[:-1] for q in seg]).astype(np.float32)
    b = np.concatenate([q[1:] for q in seg]).astype(np.float32)
    ab = b - a
    ab2 = np.maximum((ab ** 2).sum(-1), 1e-6)
    axis = np.arange(-HALF, HALF + step, step, dtype=np.float32)
    gx, gz = np.meshgrid(axis, axis)
    q = np.stack([gx.ravel(), gz.ravel()], -1)
    out = np.empty(len(q), np.float32)
    for i in range(0, len(q), 4096):
        p = q[i:i + 4096, None, :]
        t = np.clip(((p - a) * ab).sum(-1) / ab2, 0, 1)
        d = p - (a + t[..., None] * ab)
        out[i:i + 4096] = np.sqrt((d ** 2).sum(-1).min(1))
    grid = out.reshape(gx.shape)
    _DIST_CACHE[key] = grid
    return grid


def polyline_distance(x, z, polys):
    """Distance from each (x, z) to the nearest of the polylines (bilinear from the 2 m grid)."""
    grid = _segment_distance_grid(polys)
    fx = np.clip((np.asarray(x, np.float32) + HALF) / 2.0, 0, grid.shape[1] - 1.001)
    fz = np.clip((np.asarray(z, np.float32) + HALF) / 2.0, 0, grid.shape[0] - 1.001)
    c, r = fx.astype(np.int32), fz.astype(np.int32)
    tx, tz = fx - c, fz - r
    return (grid[r, c] * (1 - tx) * (1 - tz) + grid[r, c + 1] * tx * (1 - tz)
            + grid[r + 1, c] * (1 - tx) * tz + grid[r + 1, c + 1] * tx * tz)


def gaussian_blur(a, sigma):
    radius = int(3 * sigma)
    k = np.exp(-0.5 * (np.arange(-radius, radius + 1) / sigma) ** 2)
    k /= k.sum()
    out = a.astype(np.float32)
    for axis in (0, 1):
        pad = [(0, 0), (0, 0)]
        pad[axis] = (radius, radius)
        src = np.pad(out, pad, mode="edge")
        acc = np.zeros_like(out)
        for i, w in enumerate(k):
            acc += w * (src[i:i + out.shape[0], :] if axis == 0 else src[:, i:i + out.shape[1]])
        out = acc
    return out


def road_field(x, z):
    """Road coverage 0..1 (body) and distance to the nearest road centre line."""
    body = np.zeros(np.broadcast(x, z).shape, np.float32)
    nearest = np.full(body.shape, 1e6, np.float32)
    for poly, half, wear in ROADS:
        d = polyline_distance(x, z, [poly])
        nearest = np.minimum(nearest, d)
        body = np.maximum(body, wear * (1 - smoothstep(half - 1.5, half + 2.5, d)))
    return body, nearest


def creek_field(x, z):
    """Signed offset from each creek centre line (negative = west/home bank for the west creek)."""
    x = np.asarray(x, np.float64)
    z = np.asarray(z, np.float64)
    west = x - creek_x(z)
    east = -(-x - creek_x(-z))  # rotation of the west creek: positive = home bank of the east player
    return west.astype(np.float32), east.astype(np.float32)


# ----------------------------------------------------------------------------- heightfield
RIDGE = catmull_rom([(-222, 300), (-160, 338), (-92, 372), (-20, 392), (50, 388), (122, 366), (176, 334)], 20)
RIDGES = [RIDGE, rotate(RIDGE)]
PEAK = (-46.0, 118.0)  # north-west summit of the central hill; the other summit is its rotation
SUMMIT_PAD = (-40.0, 100.0)  # small level shelf below the summit for a contested deposit


def ridged(x, z, scale, seed, octaves=4):
    """Ridged multifractal (even under rotation): sharp crests like eroded spurs. Range ~0..1."""
    total, amp, norm = 0.0, 1.0, 0.0
    for i in range(octaves):
        n = 0.5 * (world_noise(x, z, scale / 2 ** i, seed + 13 * i) + world_noise(-x, -z, scale / 2 ** i, seed + 13 * i))
        total = total + amp * (1 - np.abs(2 * n - 1)) ** 2
        norm += amp
        amp *= 0.5
    return total / norm


def warp(x, z, scale, amount, seed):
    """Odd (rotation-consistent) domain warp."""
    wx = amount * (world_noise(x, z, scale, seed) - world_noise(-x, -z, scale, seed))
    wz = amount * (world_noise(x, z, scale, seed + 3) - world_noise(-x, -z, scale, seed + 3))
    return x + wx, z + wz


def raw_heights(x, z, seed):
    x = np.asarray(x, np.float32)
    z = np.asarray(z, np.float32)
    wx, wz = warp(x, z, 160.0, 60.0, seed + 5)
    rolling = (3.2 * (sym_fbm(wx, wz, 200.0, seed + 11, 3) - 0.5)
               + 1.8 * (sym_fbm(wx, wz, 60.0, seed + 23, 3) - 0.5)
               + 0.35 * (sym_noise(x, z, 14.0, seed + 29) - 0.5))
    h = 3.2 + rolling

    # Home terraces: about 4 m above the valley, rising gently from the creek bank.
    west, east = creek_field(x, z)
    edge = 18.0 * (sym_noise(x, z, 70.0, seed + 31) - 0.5)
    terrace = smoothstep(12.0, 95.0, -west + edge) + smoothstep(12.0, 95.0, -east + edge)
    h += 4.0 * terrace

    # Hinterland hills behind each home terrace, with eroded spurs.
    spurs = ridged(wx, wz, 90.0, seed + 33)
    for sx, sz, rx, rz, top in ((-470, 420, 150, 170, 11.0), (-500, -430, 120, 120, 6.0)):
        for s in (1, -1):
            r = np.hypot((wx - s * sx) / rx, (wz - s * sz) / rz)
            bump = 0.5 * (1 + np.cos(np.pi * np.clip(r, 0, 1)))
            h += top * bump * (0.75 + 0.5 * spurs)

    # Central hill: two summits flanking a pass at the map centre. Each summit has a gentle
    # inner face toward the pass and a rocky scarp on its outer face.
    hx, hz = warp(x, z, 70.0, 30.0, seed + 41)
    hill = np.zeros_like(x)
    for s in (1, -1):
        px, pz = s * PEAK[0], s * PEAK[1]
        dx, dz = hx - px, hz - pz
        outward = (dx * px + dz * pz) / math.hypot(px, pz)  # >0 on the outer side
        r = np.hypot(dx / 110.0, dz / 86.0) * (1 + 0.38 * smoothstep(0.0, 70.0, outward))
        dome = 0.5 * (1 + np.cos(np.pi * np.clip(r, 0, 1)))
        hill = np.maximum(hill, 17.5 * dome ** 1.15)
    saddle = 8.5 * np.exp(-((x * 0.94 + z * 0.34) / 70.0) ** 2 - ((-x * 0.34 + z * 0.94) / 120.0) ** 2)
    hill = np.maximum(hill, saddle)
    rough = ridged(hx, hz, 40.0, seed + 49)
    hill += 2.0 * (rough - 0.45) * smoothstep(3.0, 12.0, hill)
    # Small crags on the summits and outer scarps.
    crag = smoothstep(0.66, 0.9, ridged(hx, hz, 22.0, seed + 51)) * smoothstep(12.0, 16.0, hill)
    h += hill + 1.3 * crag

    # North and south flank ridges with a saddle pass for the flank road.
    d = polyline_distance(x, z, RIDGES)
    along = np.where(z > 0, x, -x)
    saddle = 1 - 0.62 * np.exp(-((along - 18.0) / 34.0) ** 2)
    taper = smoothstep(-160.0, -100.0, along) * smoothstep(150.0, 95.0, along)
    rw = 70.0 + 18.0 * (sym_noise(x, z, 80.0, seed + 57) - 0.5)
    profile = 0.5 * (1 + np.cos(np.pi * np.clip(d / rw, 0, 1)))
    ridge_h = 14.0 * saddle * taper * profile
    ridge_h *= 0.8 + 0.45 * ridged(wx, wz, 60.0, seed + 61)
    h += ridge_h

    # Creek channels: steep cut banks on the outside of bends, gentle inside, graded fords.
    for offset, zz in ((west, z), (east, -z)):
        dist = np.abs(offset)
        side = np.sign(offset)
        outer = smoothstep(0.0, 0.003, -side * creek_curvature(zz))
        ford = np.zeros_like(dist)
        for fz in FORDS_Z:
            ford = np.maximum(ford, np.exp(-((zz - fz) / 28.0) ** 2))
        bed = 5.5 + 6.0 * sym_noise(x, z, 75.0, seed + 71)
        bank = (12.0 - 8.5 * outer) * (1 - ford) + 26.0 * ford
        depth = (2.6 + 0.8 * outer) * (1 - ford) + 1.3 * ford
        channel = 1 - smoothstep(bed, bed + bank, dist)
        h -= depth * channel
    return h.astype(np.float32)


def flatten_pads(h, x, z, buildings, starts):
    """Level building pads and home bases so foundations sit flush."""
    h = h.copy()
    sites = [(b["x"], b["y"], b["width"] * 0.5 + 4, b["depth"] * 0.5 + 4, 16.0) for b in buildings]
    sites += [(sx, sz, 30.0, 30.0, 40.0) for sx, sz in starts]
    sites += [(s * SUMMIT_PAD[0], s * SUMMIT_PAD[1], 9.0, 9.0, 12.0) for s in (1, -1)]
    col = lambda v: int(round((v + HALF) / GRID))
    for i, (bx, bz, hw, hd, fall) in enumerate(sites):
        target = float(h[col(bz), col(bx)])
        twin = float(h[col(-bz), col(-bx)])
        target = 0.5 * (target + twin)
        dx = np.maximum(np.abs(x - bx) - hw, 0.0)
        dz = np.maximum(np.abs(z - bz) - hd, 0.0)
        w = 1 - smoothstep(0.0, fall, np.hypot(dx, dz))
        h = h * (1 - w) + target * w
        if i < len(buildings):
            buildings[i]["height"] = target
    return h


def heights_grid(seed):
    xs = np.arange(-HALF, HALF + 1, GRID, dtype=np.float32)
    X, Z = np.meshgrid(xs, xs)
    buildings = building_instances()
    h = raw_heights(X, Z, seed)
    # Roads: cut and fill to a smoothed surface so tracks run level across their width.
    body, _ = road_field(X, Z)
    smooth = gaussian_blur(h, 3.0)
    h = h * (1 - 0.9 * body) + smooth * 0.9 * body
    h = flatten_pads(h, X, Z, buildings, STARTS)
    h = 0.5 * (h + h[::-1, ::-1])  # exact rotational symmetry
    h -= float(h.min()) - 0.6
    h = h.astype(np.float32)
    for b in buildings:  # foundations sit on the final, symmetric surface
        b["height"] = float(sample_heights(h, np.float32(b["x"]), np.float32(b["y"])))
    return X, Z, h, buildings


def sample_heights(h, x, z):
    """Bilinear sample of the 2 m grid at world coordinates."""
    fx = np.clip((np.asarray(x) + HALF) / GRID, 0, h.shape[1] - 1.0001)
    fz = np.clip((np.asarray(z) + HALF) / GRID, 0, h.shape[0] - 1.0001)
    c, r = fx.astype(np.int32), fz.astype(np.int32)
    tx, tz = fx - c, fz - r
    return (h[r, c] * (1 - tx) * (1 - tz) + h[r, c + 1] * tx * (1 - tz)
            + h[r + 1, c] * (1 - tx) * tz + h[r + 1, c + 1] * tx * tz)


def slope_degrees(h, x, z, step=1.0):
    gx = (sample_heights(h, x + step, z) - sample_heights(h, x - step, z)) / (2 * step)
    gz = (sample_heights(h, x, z + step) - sample_heights(h, x, z - step)) / (2 * step)
    return np.degrees(np.arctan(np.hypot(gx, gz)))


# ----------------------------------------------------------------------------- land cover
def land_cover(x, z, h, seed, buildings):
    """Land-cover weights 0..1 at world coordinates.

    Returns a dict: road, shoulder, sand, gravel, rock, dry, forest, wet.
    """
    x = np.asarray(x, np.float32)
    z = np.asarray(z, np.float32)
    height = sample_heights(h, x, z)
    slope = slope_degrees(h, x, z)
    n_big = sym_fbm(x, z, 140.0, seed + 301, 3)
    n_mid = sym_fbm(x, z, 34.0, seed + 307, 3)
    n_fine = sym_fbm(x, z, 7.0, seed + 311, 3)
    grain = sym_noise(x, z, 1.6, seed + 313)

    body, road_d = road_field(x, z)
    edge = 2.2 * (n_fine - 0.5) + 1.0 * (grain - 0.5)
    road = np.clip(body * smoothstep(0.30, 0.55, body + 0.25 * (n_mid - 0.5) + 0.12 * (grain - 0.5)), 0, 1)
    # Wheel ruts and a grassy crown on narrower tracks are drawn by the material from road_d.
    shoulder = (1 - smoothstep(0.0, 4.5, np.maximum(road_d - 6.5, 0) + edge)) * (1 - road) * 0.8

    west, east = creek_field(x, z)
    creek_d = np.minimum(np.abs(west), np.abs(east))
    bed = 5.5 + 6.0 * sym_noise(x, z, 75.0, seed + 71)
    sand = 1 - smoothstep(bed - 1.5, bed + 3.0 + 3.0 * n_mid, creek_d + 3.0 * (n_fine - 0.5))
    # Point bars: sand spills onto the low inside bank of each bend.
    for offset, zz in ((west, z), (east, -z)):
        side = np.sign(offset)
        inner = smoothstep(0.0, 0.0035, side * creek_curvature(zz))
        bar = inner * (1 - smoothstep(bed + 2, bed + 15 + 6 * n_mid, np.abs(offset)))
        sand = np.maximum(sand, bar * smoothstep(0.35, 0.6, n_mid + 0.3))
    gravel = np.clip((1 - smoothstep(bed + 1, bed + 9, creek_d + 4 * (n_fine - 0.5))) * (1 - sand) * 1.4, 0, 1)
    gravel = np.maximum(gravel, smoothstep(0.62, 0.8, n_fine) * smoothstep(12, 22, slope) * 0.8)

    rock = smoothstep(24.0, 31.0, slope + 4.0 * (n_fine - 0.5))
    # Tors and crests show bare stone.
    rock = np.maximum(rock, smoothstep(0.74, 0.88, n_fine) * smoothstep(15.0, 19.0, height) * smoothstep(8, 15, slope))

    # Dry, short grass on sunny exposed crests and well-drained slopes; lush grass in hollows.
    dry = smoothstep(0.56, 0.70, n_big + 0.010 * height + 0.12 * (n_mid - 0.5))
    wet = smoothstep(0.40, 0.52, (1 - n_big) * 0.75 + 0.25 * (1 - smoothstep(2.0, 6.0, height)))
    wet *= 1 - sand

    forest = forest_density(x, z, height, slope, road_d, creek_d, seed, buildings)

    road = np.clip(road * (1 - rock), 0, 1)
    sand = np.clip(sand * (1 - road), 0, 1)
    gravel = np.clip(gravel * (1 - road) * (1 - rock * 0.6), 0, 1)
    return dict(road=road, shoulder=np.clip(shoulder, 0, 1), sand=sand, gravel=gravel, rock=rock,
                dry=dry * (1 - wet), forest=forest, wet=wet, road_d=road_d, creek_d=creek_d)


GROVES = [  # (x, z, radius x, radius z, density) on one half; rotated for the other
    (-300, 420, 120, 70, 1.0),   # hinterland wood behind the hamlet
    (-470, 210, 40, 120, 0.9),   # west map edge
    (-150, 350, 90, 45, 0.95),   # north ridge west slope
    (60, 330, 80, 40, 0.85),     # north ridge east slope (pass edge)
    (-290, -260, 60, 50, 0.8),   # creek riparian wood south
    (-250, 120, 30, 70, 0.75),   # creek riparian wood north of main ford
    (-90, -290, 70, 45, 0.7),    # copse between hill and south ridge
    (-470, -300, 50, 80, 0.85),  # south-west corner
    (110, 205, 45, 30, 0.6),     # copse on the north side of the hill
    (-30, 470, 150, 40, 0.9),    # north edge belt
]


def forest_density(x, z, height, slope, road_d, creek_d, seed, buildings):
    n = sym_fbm(x, z, 40.0, seed + 401, 3)
    edge = sym_noise(x, z, 12.0, seed + 409)
    dens = np.zeros_like(x, dtype=np.float32)
    for gx, gz, rx, rz, w in GROVES:
        for s in (1, -1):
            r = np.hypot((x - s * gx) / rx, (z - s * gz) / rz) + 0.35 * (n - 0.5) + 0.25 * (edge - 0.5)
            dens = np.maximum(dens, w * (1 - smoothstep(0.55, 1.05, r)))
    # Scattered single trees and small clumps elsewhere in the meadows.
    dens = np.maximum(dens, 0.35 * smoothstep(0.70, 0.86, n))
    # Keep play space clear.
    dens *= smoothstep(9.0, 20.0, road_d)
    dens *= smoothstep(9.0, 16.0, creek_d)
    dens *= 1 - smoothstep(27.0, 33.0, slope)
    for sx, sz in STARTS:
        dens *= smoothstep(95.0, 135.0, np.hypot(x - sx, z - sz))
    for b in buildings:
        dx = np.maximum(np.abs(x - b["x"]) - b["width"] / 2, 0)
        dz = np.maximum(np.abs(z - b["y"]) - b["depth"] / 2, 0)
        dens *= smoothstep(10.0, 22.0, np.hypot(dx, dz))
    # Keep both summits and the pass open as contested, visible objectives.
    for s in (1, -1):
        dens *= smoothstep(45.0, 75.0, np.hypot(x - s * PEAK[0], z - s * PEAK[1]))
    dens *= smoothstep(50.0, 80.0, np.hypot(x, z))
    return np.clip(dens, 0, 1)


def tree_points(h, seed, buildings, deposits, spacing=6.5):
    """Tree positions (x, z) for the west half plus their rotations, from the forest density."""
    rng = np.random.default_rng(seed + 501)
    cand = rng.uniform(-HALF + 12, HALF - 12, (120000, 2)).astype(np.float32)
    cand = cand[cand[:, 0] < 0]
    cover = land_cover(cand[:, 0], cand[:, 1], h, seed, buildings)
    pts = cand[rng.random(len(cand)) < cover["forest"] ** 1.3]
    for dx, dz in deposits:
        pts = pts[np.hypot(pts[:, 0] - dx, pts[:, 1] - dz) > 16]
    cells = {}
    chosen = []
    for x, z in pts:
        cx, cz = int((x + HALF) // spacing), int((z + HALF) // spacing)
        near = [q for i in (-1, 0, 1) for j in (-1, 0, 1) for q in cells.get((cx + i, cz + j), ())]
        if any((x - qx) ** 2 + (z - qz) ** 2 < spacing ** 2 for qx, qz in near):
            continue
        cells.setdefault((cx, cz), []).append((x, z))
        chosen.append((x, z))
    chosen = np.asarray(chosen, np.float32)
    return np.concatenate([chosen, -chosen])
