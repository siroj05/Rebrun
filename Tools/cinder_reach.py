"""Cinder Reach, the 3v3 map: a village and its works on a muddy river front.

python -X utf8 Tools/cinder_reach.py [preview]     (from experimental; preview only draws Logs/cinder-rencana.png)

The plan is in cinder_layout.py, the models come from blender-assets/peta/cinder-reach. Writes to PathTest/cinderreach:
Map.json (heights and blocked ground for Recoil), Splat1/Splat2/Splat3 (12 ground layers), Relief, Tint, Lanes and Rows
(see Battlefield/Ground.shader), Scenery.bytes (every house, tree and prop) and District.json (water, crossings, craters)."""
import json
import math
import random
import struct
import sys

import numpy as np
from PIL import Image, ImageDraw

import cinder_layout as plan
import map_mcp as kit
from cinder_base import (CELL, D, FINE, GRID, SEED, W, Lattice, blur, box_window, clip, erode, noise, ribbon, smooth, spline, step)

rng = random.Random(SEED)
PLOT = Lattice(-W / 2 + .5, -D / 2 + .5, 1., W, D)       # one metre squares: what stands where
WATER = plan.WATER

# name: footprint along its front, depth, how it blocks ("box", a radius in metres, or None), as modelled in Blender.
SIZE = {
    "cottage_a": (11, 8, "box"), "cottage_b": (11, 8, "box"), "cottage_c": (11, 8, "box"),
    "house_a": (12, 9.4, "box"), "house_b": (12, 9.4, "box"), "house_c": (12, 9.4, "box"),
    "brick_a": (10, 10, "box"), "brick_b": (10, 10, "box"), "brick_c": (10, 10, "box"),
    "town_a": (14, 11, "box"), "town_b": (14, 11, "box"), "town_c": (14, 11, "box"),
    "inn_b": (19, 10, "box"), "inn_c": (19, 10, "box"),
    "hall_b": (25, 14, "box"), "church_b": (32, 15, "box"),
    "barn_a": (16, 10, "box"), "barn_c": (16, 10, "box"), "shed_a": (6, 4.2, "box"), "shed_b": (6, 4.2, "box"),
    "factory_b": (42, 22, "box"), "factory_c": (42, 22, "box"), "depot_b": (30, 15, "box"), "depot_c": (30, 15, "box"),
    "chimney_a": (6, 6, "box"), "watertower_a": (8, 8, "box"),
    "birch_a": (0, 0, 1.9), "birch_b": (0, 0, 1.9), "birch_c": (0, 0, 1.9), "oak_a": (0, 0, 2.2), "oak_b": (0, 0, 2.2),
    "poplar_a": (0, 0, 1.9), "poplar_b": (0, 0, 1.9), "willow_a": (0, 0, 2.2), "fir_a": (0, 0, 2.0), "fir_b": (0, 0, 2.0), "fir_c": (0, 0, 2.0),
    "dead_a": (0, 0, 1.7), "dead_b": (0, 0, 1.7), "burnt_a": (0, 0, 1.7), "burnt_b": (0, 0, 1.7), "fruit_a": (0, 0, 1.5), "fruit_b": (0, 0, 1.5),
    "bush_a": (0, 0, None), "bush_b": (0, 0, None), "bush_c": (0, 0, None), "hedge_a": (4, 1.6, None), "reed_a": (0, 0, None),
    "rock_a": (0, 0, None), "rock_b": (0, 0, None), "rock_c": (0, 0, None), "stump_a": (0, 0, None), "log_a": (0, 0, None),
    "plank_a": (3, .2, None), "plank_b": (3, .2, None), "picket_a": (3, .2, None), "picket_b": (3, .2, None), "rail_a": (3, .2, None),
    "wall_a": (4, .5, "box"), "wall_b": (4, .5, "box"), "brickwall_a": (4, .4, "box"), "brickwall_b": (4, .4, "box"),
    "sandbag_a": (4, 1, "box"), "sandbag_b": (4.6, 2, "box"), "hedgehog_a": (0, 0, 1.4), "wire_a": (4, 1, None),
    "pole_a": (0, 0, .8), "pole_b": (0, 0, .8), "lamp_a": (0, 0, None), "well_a": (0, 0, 1.4), "cart_a": (0, 0, None), "wood_a": (0, 0, None),
    "hay_a": (0, 0, 1.6), "hay_b": (0, 0, None), "crates_a": (0, 0, None), "barrels_a": (0, 0, None), "rubble_a": (0, 0, None), "rubble_b": (0, 0, None),
    "pipes_a": (6, 3, "box"), "coal_a": (0, 0, 3.4), "tank_a": (3.4, 6.6, "box"), "truck_a": (2.6, 6.2, "box"), "wagon_a": (3.2, 9.6, "box"),
    "track_a": (3, 6, None), "boat_a": (0, 0, None), "jetty_a": (0, 0, None), "grave_a": (0, 0, None), "bench_a": (0, 0, None),
    "monument_a": (0, 0, 3.2), "bridge_stone": (0, 0, None), "bridge_rail": (0, 0, None), "bridge_ruin": (0, 0, None),
}
TREES = [n for n, s in SIZE.items() if isinstance(s[2], float) and s[2] < 2.3 and not n.startswith(("hay", "hedgehog", "well", "pole"))]


def reserved(a, z, margin_start, margin_ore):
    """True where bases and deposits need free ground (arrays)."""
    out = np.zeros(np.broadcast(a, z).shape, bool)
    for x, y in plan.STARTS:
        out |= (a - x) ** 2 + (z - y) ** 2 < margin_start ** 2
    for x, y in plan.IRON:
        out |= (a - x) ** 2 + (z - y) ** 2 < margin_ore ** 2
    return out


# ------------------------------------------------------------------------------------------------ lines: river, roads
river_line = spline(plan.RIVER, 6)
roads = [(name, half, surface, spline(points, 5)) for name, half, surface, points in plan.ROADS]
road_tags = np.array([surface for _, _, surface, _ in roads] + [9] * (256 - len(roads)), np.uint8)
town_grid = np.vectorize(plan.town)(*np.meshgrid(np.arange(-W / 2, W / 2 + 1, 16), np.arange(-D / 2, D / 2 + 1, 16))).astype(np.float32)
works_grid = np.vectorize(plan.works)(*np.meshgrid(np.arange(-W / 2, W / 2 + 1, 16), np.arange(-D / 2, D / 2 + 1, 16))).astype(np.float32)


def spread(coarse, shape):
    return np.asarray(Image.fromarray(coarse).resize(shape[::-1], Image.Resampling.BICUBIC))


def lines_on(lattice, reach):
    state = None
    for k, (_, half, _, line) in enumerate(roads):
        state = ribbon(lattice, line, half, reach, state, k)
    return state


def river_on(lattice, reach):
    r = ribbon(lattice, river_line[:, :2], river_line[:, 2], reach)
    turn = np.unwrap(np.arctan2(*np.diff(river_line[:, :2], axis=0).T[::-1]))
    bend = np.convolve(np.pad(np.gradient(turn), 6, mode="edge"), np.ones(13) / 13, "valid")
    run = np.concatenate([[0], np.cumsum(np.hypot(*np.diff(river_line[:, :2], axis=0).T))])
    # +1 inside of a bend (flat beach), -1 outside (undercut bank)
    r["inner"] = clip(np.interp(r["along"], (run[1:] + run[:-1]) / 2, bend) * r["side"] * 22, -1, 1)
    return r


def crossing(lattice, c, dx=0., dz=0.):
    """Distance outside the box of a crossing; negative inside."""
    return np.maximum(abs(lattice.x - c["x"]) - c["width"] / 2 - dx, abs(lattice.z - c["z"]) - c["length"] / 2 - dz)


# ------------------------------------------------------------------------------------------------ heights
def make_room(h, bases=True, soft_ore=15):
    """Level ground for bases and deposits. A base keeps a part of the wide shapes, so that it does not lie there like a plate."""
    wide = blur(h, 14) if bases else h
    for x, z, flat, soft in [(x, z, 92, 62) for x, z in plan.STARTS if bases] + [(x, z, 11, soft_ore) for x, z in plan.IRON]:
        sl, X, Z = GRID.window(x - flat - soft, z - flat - soft, x + flat + soft, z + flat + soft)
        r = np.hypot(X - x, Z - z)
        part = h[sl]
        floor = part[r < flat].mean()
        kept_shape = (wide[sl] - floor) * .3 + (part - wide[sl]) * .2 if flat > 50 else (part - floor) * .05
        part += (floor + kept_shape - part) * smooth((flat + soft - r) / soft)


def terrain():
    shape = GRID.shape
    n = lambda period, seed, octaves=3: noise(period, seed, octaves, shape=shape)
    bend_x, bend_z = GRID.x + 26 * n(150, 1), GRID.z + 22 * n(150, 2)
    h = 20 + 1.7 * n(330, 3, 2) + .85 * n(120, 4, 2)          # flats to build on, the shapes come from hills, banks and hollows
    for x, z, rx, rz, top in plan.HILLS:
        r = np.sqrt(((bend_x - x) / rx) ** 2 + ((bend_z - z) / rz) ** 2)
        h += top * smooth(1.45 - r) * (1 + .1 * n(46, 5))
    edge = np.minimum(W / 2 - abs(GRID.x), D / 2 - abs(GRID.z))
    h += 3.2 * smooth((80 - edge) / 90) * (.8 + .4 * n(140, 6))
    print("erosion", flush=True)
    worn = erode(h * 2.2, 54000, strength=.26) / 2.2 - h
    h += .85 * blur(worn, 2) + .25 * (blur(worn, 1) - blur(worn, 2))      # gullies, not the scratches of single drops
    built = np.maximum(spread(town_grid, shape), spread(works_grid, shape))
    mean = blur(h, 22)
    h = mean + (h - mean) * (1 - .66 * smooth(built * 1.6))
    h += .13 * n(26, 7, 2) * (1 - .6 * built) + .06 * n(9, 8, 1)
    x, z, rx, rz, top = plan.RISE
    h += top * smooth(1.35 - np.sqrt(((bend_x - x) / rx) ** 2 + ((bend_z - z) / rz) ** 2))
    calm = 1 - .75 * smooth(built * 2.2)
    for half, depth, points in plan.HOLLOWS:
        line = spline(points, 6)
        dist = ribbon(GRID, line, 0, half + 26)["centre"] + 7 * n(60, 44, 2) + 2.4 * n(17, 45, 1)
        h -= depth * smooth((half - dist) / (half * .82)) * calm

    river = river_on(GRID, 230)
    shore = river["edge"] + 1.9 * n(26, 9, 2) + .7 * n(8, 10, 1)
    h -= 1.3 * smooth((110 - river["edge"]) / 110)
    # The river once ran wider: an old bank stands back from the water, steep here, worn down to a slope there.
    south = GRID.z < np.interp(GRID.x, river_line[:, 0], river_line[:, 1])
    worn = smooth((n(150, 42, 2) + .30) / .55)
    back = np.where(south, 66, 82) + 26 * n(170, 41, 2) + 7 * n(44, 46, 2) + 1.6 * n(12, 47, 1)
    back = back - .5 * np.where(south, 11, 13) * (1 - worn)
    h += np.where(south, 2.8, 3.3) * (.62 + .38 * worn) * smooth((river["edge"] - back) / (9 + 46 * (1 - worn)))
    h = np.maximum(h, WATER + 1.7 + .5 * n(40, 11))

    make_room(h)

    # Roads are graded along their length and get a crown and ditches in the open country.
    lanes = lines_on(GRID, 26)
    streets = None                                        # every road but the railway
    for k, (_, half, surface, line) in enumerate(roads):
        if surface != 2:
            streets = ribbon(GRID, line, half, 60, streets, k)
    target = h.copy()
    for k, (_, half, surface, line) in enumerate(roads):
        profile = GRID.at(h, line[:, 0], line[:, 1])
        width = 9 if surface == 2 else 6
        profile = np.convolve(np.pad(profile, width, mode="edge"), np.hanning(2 * width + 3)[1:-1] / np.hanning(2 * width + 3)[1:-1].sum(), "valid")
        run = np.concatenate([[0], np.cumsum(np.hypot(*np.diff(line, axis=0).T))])
        mine = lanes["tag"] == k
        target[mine] = np.interp(lanes["along"][mine], run, profile)
    h += (target - h) * smooth((9 - lanes["edge"]) / 9)
    graded = lanes["edge"] < 12
    h = np.where(graded, blur(h, 1), h)
    surface = road_tags[lanes["tag"]]
    ground = ~reserved(GRID.x, GRID.z, 128, 20)
    open_road = smooth((.34 - built) / .2) * ground * np.isin(surface, (0, 3)) * smooth((shore - 22) / 16)
    h += np.where(lanes["edge"] < 60, -.52 * open_road * np.exp(-((lanes["edge"] - 2.7) / 1.35) ** 2), 0)
    # Farm tracks have cut themselves into the higher ground.
    deep = smooth((n(130, 43, 2) - .02) / .4) * np.isin(surface, (3,)) * open_road
    h -= .85 * deep * smooth((4.2 - lanes["edge"]) / 5.5)
    dam = .42 + .75 * smooth((.3 - built) / .2) * ground * smooth((streets["edge"] - 16) / 34)
    h += np.where(surface == 2, dam * smooth((3.4 - lanes["edge"]) / (4 + 2 * dam)) * smooth((shore - 4) / 20), 0)

    # The river: undercut banks outside its bends, beaches inside.
    bank = 17 + 12 * river["inner"] + 2.5 * n(60, 12)
    ford = np.min([crossing(GRID, f, 0, 200) for f in plan.FORDS], axis=0)
    bank = bank + (34 - bank) * smooth((16 - ford) / 18)
    land = h
    h = np.where(shore > 0, WATER - .12 + (land - WATER + .12) * smooth(np.maximum(shore, 0) / np.maximum(bank, 5)), WATER - .12 - 2.6 * smooth(-shore / 13))
    shallow = WATER - .33 + .11 * n(18, 13)
    ragged = ford + 5.5 * n(44, 31, 2) + 2.6 * n(13, 32, 2)
    h = np.maximum(h, shallow + (h - shallow) * smooth((ragged + 5) / 13))
    for b in plan.BRIDGES:
        out = crossing(GRID, b, 1, 5)
        approach = np.maximum(abs(GRID.x - b["x"]) - b["width"] / 2 - 1, abs(GRID.z - b["z"]) - b["length"] / 2 - 5)
        on_land = np.abs(GRID.z - b["z"]) > b["length"] / 2 - 14
        w = np.where(on_land, smooth((30 - approach) / 30), smooth((1.2 - out) / 2.4))
        h = h + (20 - h) * w
    return h.astype(np.float32), dict(shore=shore, built=built, lanes=lanes, river=river)


# ------------------------------------------------------------------------------------------------ what stands where
items = []                                            # (name, x, z, lift, yaw, pitch, roll, scale)
solid = np.zeros(CELL.shape, bool)                    # squares no unit can enter
trunks = []                                           # x, z, radius
smokes = []                                           # x, z, size: ruins that still burn
occupied = np.zeros(PLOT.shape, bool)


def ground_at(x, z):
    return float(GRID.at(heights, x, z))


def free(x, z, w, d, turn, margin=0., road=1., allow=0.):
    """No house, road, river or base in this box. turn: Unity yaw in radians."""
    sl, dist = box_window(PLOT, x, z, w, d, -turn, margin + 2)
    if sl is None or abs(x) > W / 2 - 12 or abs(z) > D / 2 - 12:
        return False
    inside = dist < margin
    if (occupied[sl] & inside).sum() > allow or (kept[sl] & inside).any() or (wet[sl][inside] < 9).any():
        return False
    return road is None or not (road_edge[sl][dist < 0] < road).any()


def block_box(x, z, w, d, turn, margin=1.):
    sl, dist = box_window(CELL, x, z, w, d, -turn, margin + 2)
    if sl is not None:
        solid[sl] |= dist < margin


def put(name, x, z, yaw=0., lift=0., scale=1., follow=0., pitch=0., roll=0., claim=None, block=True):
    """yaw in radians (Unity: clockwise seen from above). follow: length in metres along its front that lies on the slope."""
    w, d, how = SIZE[name]
    if follow:
        ex, ez = math.cos(yaw), -math.sin(yaw)
        roll += math.atan2(ground_at(x + ex * follow / 2, z + ez * follow / 2) - ground_at(x - ex * follow / 2, z - ez * follow / 2), follow)
    items.append((name, x, z, lift, yaw, pitch, roll, scale))
    if how == "box" and block:
        block_box(x, z, w * scale, d * scale, yaw, .6 if min(w, d) < 3 else 1.)
    elif isinstance(how, float) and block:
        trunks.append((x, z, how * (scale if how > 2.5 else 1)))
    size = claim if claim is not None else 1.2
    if size > 0:
        sl, dist = box_window(PLOT, x, z, w * scale, d * scale, -yaw, size + 2)
        if sl is not None:
            occupied[sl] |= dist < size
    return x, z


def along(line, s):
    seg = np.hypot(*np.diff(line, axis=0).T)
    run = np.concatenate([[0], np.cumsum(seg)])
    k = min(max(int(np.searchsorted(run, s)) - 1, 0), len(seg) - 1)
    t = (line[k + 1] - line[k]) / seg[k]
    p = line[k] + t * (s - run[k])
    return p[0], p[1], t[0], t[1], run[-1]


def battered(x, z):
    """How much the fighting hit this place, 0 to 1."""
    return max(max(0, 1 - math.hypot(x - a, z - b) / (r * 1.5)) for a, b, r, _ in plan.FIGHTS)


def state_of(x, z, choice="abc"):
    hurt = .38 + .75 * battered(x, z) + rng.uniform(-.34, .34)
    want = "a" if hurt < .4 else "b" if hurt < .8 else "c"
    if want in choice:
        return want
    return choice[0] if want < choice[0] else choice[-1]


houses = []


def level(x, z, w, d, turn):
    """Houses stand on a level floor; the ground around it slopes back within 7 m."""
    sl, dist = box_window(GRID, x, z, w, d, -turn, 8)
    if sl is not None:
        part = heights[sl]
        floor = part[dist < 1].mean()
        part += (floor - part) * smooth((7.5 - dist) / 6.5) * .94


def build(kind, x, z, face, claim=1.):
    """face: direction (x, z) its front looks."""
    turn = math.atan2(*face)
    states = "".join(s for s in "abc" if f"{kind}_{s}" in SIZE)
    state = state_of(x, z, states)
    name = f"{kind}_{state}"
    level(x, z, *SIZE[name][:2], turn)
    put(name, x, z, turn, claim=claim)
    houses.append(dict(name=name, x=x, z=z, turn=turn, w=SIZE[name][0], d=SIZE[name][1], state=state))
    if state == "c" and rng.random() < .16:
        smokes.append((x, z, rng.uniform(.7, 1.25)))
    return houses[-1]


def pick(t, s, room):
    if s > .3 and s > t:
        return rng.choice(["depot", "factory", "depot", "brick", "brick"]) if room > 30 else "brick"
    if t > .66:
        return rng.choice(["town", "town", "house", "brick", "inn", "house"])
    if t > .36:
        return rng.choice(["house", "house", "brick", "cottage", "town", "inn"])
    return rng.choice(["cottage", "cottage", "house", "barn", "cottage"])


def street_fronts():
    for name, half, surface, line in roads:
        if surface == 2:
            continue
        length = along(line, 0)[4]
        for side in (-1, 1):
            s, row = rng.uniform(3, 14), 0
            while s < length - 5:
                x, z, tx, tz, _ = along(line, s)
                t, w = plan.town(x, z), plan.works(x, z)
                if max(t, w) < .10:
                    s += 10
                    continue
                kind = pick(t, w, length - s)
                size = SIZE[kind + "_c"][:2] if kind + "_c" in SIZE else SIZE[kind + "_b"][:2]
                core = t > .6
                back = rng.uniform(1.8, 3.2) if core else rng.uniform(3, 6.5) if t > .34 else rng.uniform(6, 13)
                x, z, tx, tz, _ = along(line, s + size[0] / 2)
                nx, nz = -tz * side, tx * side
                off = half + back + size[1] / 2
                hx, hz = x + nx * off, z + nz * off
                joined = core and 0 < row < 3
                turn = math.atan2(-nx, -nz)
                if free(hx, hz, *size, turn, -.3 if joined else 5., 1.4, allow=9 if joined else 0):
                    build(kind, hx, hz, (-nx, -nz))
                    row = row + 1 if core else 0
                    if row == 3 or (row and rng.random() < .25):
                        row = 0
                    s += size[0] + (.2 if row else rng.uniform(10, 17) if core else rng.uniform(13, 30) if t > .34 else rng.uniform(24, 64))
                else:
                    s, row = s + 4, 0


def farm(x, z, face):
    """A farmstead away from the village: house, barn and shed around a yard."""
    f = np.array(face, float) / math.hypot(*face)
    n = np.array([-f[1], f[0]])
    c = np.array([x, z])
    spots = [("cottage", c - f * 10, f), ("barn", c + n * 15 + f * 3, -n), ("shed", c - n * 13 + f * 4, n)]
    if not all(free(p[0], p[1], *SIZE[k + "_a"][:2], math.atan2(*g), 3, 2) for k, p, g in spots):
        return False
    for k, p, g in spots:
        build(k, p[0], p[1], g)
    return True


def fence(points, module, broken=.2, gap=.12, closed=False, step_len=None):
    """Modules along a polyline. Leaves out what would stand on a road, in the river or in a house."""
    a, b = module
    size = step_len or SIZE[a][0]
    pts = list(points) + ([points[0]] if closed else [])
    for p, q in zip(pts, pts[1:]):
        p, q = np.array(p, float), np.array(q, float)
        dist = math.hypot(*(q - p))
        n = max(1, round(dist / size))
        t = (q - p) / max(dist, 1e-6)
        for i in range(n):
            m = p + t * (i + .5) * dist / n
            if rng.random() < gap:
                continue
            i0, j0 = int(m[0] + W / 2), int(m[1] + D / 2)
            if not (4 < i0 < W - 4 and 4 < j0 < D - 4) or road_edge[j0, i0] < 1.6 or wet[j0, i0] < 6 or kept[j0, i0] or occupied[j0, i0]:
                continue
            put(b if rng.random() < broken else a, m[0], m[1], math.atan2(-t[1], t[0]), follow=size, scale=dist / n / size if .8 < dist / n / size < 1.2 else 1, claim=0)


def yards():
    """Gardens behind the houses with fences, sheds and what people left behind."""
    for h in list(houses):
        t = plan.town(h["x"], h["z"])
        if h["name"].split("_")[0] not in ("cottage", "house", "brick", "barn") or t > .8:
            continue
        f = np.array([math.sin(h["turn"]), math.cos(h["turn"])])
        r = np.array([f[1], -f[0]])
        c = np.array([h["x"], h["z"]])
        w, back = h["w"] + rng.uniform(5, 13), rng.uniform(11, 19)
        shift = r * rng.uniform(-2.5, 2.5)
        near, far = c - f * (h["d"] / 2 - 3) + shift, c - f * (h["d"] / 2 + back) + shift
        middle = (near + far) / 2
        sl, dist = box_window(PLOT, middle[0], middle[1], w, back, -h["turn"], 2)
        if sl is None or (kept[sl] & (dist < 0)).any() or (road_edge[sl][dist < 0] < 2.4).mean() > .06 or (wet[sl][dist < 0] < 8).any():
            continue
        gardens.append((middle[0], middle[1], w, back, h["turn"]))
        style = rng.choice([("plank_a", "plank_b"), ("picket_a", "picket_b"), ("rail_a", "rail_a"), ("picket_a", "picket_b")])
        fence([near - r * w / 2, far - r * w / 2, far + r * w / 2, near + r * w / 2], style, broken=.22 + .3 * battered(*c), gap=.1 + .25 * battered(*c))
        spots = [middle + r * rng.uniform(-.4, .4) * w - f * rng.uniform(-.3, .36) * back for _ in range(9)]
        things = ["shed", rng.choice(["wood_a", "hay_b", "cart_a", "well_a"]), rng.choice(["wood_a", "crates_a", "barrels_a", "bush_a"]),
                  rng.choice(["fruit_a", "fruit_b", "bush_b"]), rng.choice(["fruit_a", "bush_c", "fruit_b"]), "bush_b"]
        for thing, p in zip(things, spots):
            if thing == "shed":
                turn = h["turn"] + rng.choice([0, math.pi / 2, -math.pi / 2])
                if rng.random() < .5 and free(p[0], p[1], 6, 4.2, turn, 1.4, 2):
                    put("shed_b" if h["state"] == "c" else "shed_a", p[0], p[1], turn)
            elif rng.random() < .72 and free(p[0], p[1], 2, 2, 0, 1.4, 2):
                put(thing, p[0], p[1], rng.uniform(0, 6.28), scale=rng.uniform(.85, 1.15))


def grow(name, x, z, scale, road=2.6, gap=0., base=112, sink=.12):
    """A plant, if nothing else is there."""
    i, j = int(x + W / 2), int(z + D / 2)
    if not (3 < i < W - 3 and 3 < j < D - 3) or occupied[j, i] or road_edge[j, i] < road or wet[j, i] < (1.5 if name.startswith(("reed", "willow")) else 5):
        return False
    blocks = isinstance(SIZE[name][2], float)
    if (kept_trees if blocks else kept_low)[j, i]:
        return False
    if gap:
        key = int(x // gap), int(z // gap)
        for a in (-1, 0, 1):
            for b in (-1, 0, 1):
                for u, v in near_plants.get((gap, key[0] + a, key[1] + b), ()):
                    if (u - x) ** 2 + (v - z) ** 2 < gap * gap:
                        return False
        near_plants.setdefault((gap, *key), []).append((x, z))
    put(name, x, z, rng.uniform(0, 6.283), -sink, scale, claim=.8 if blocks else 0, pitch=rng.gauss(0, .025), roll=rng.gauss(0, .025))
    return True


near_plants = {}


def leafy(conifers, hurt=0.):
    if rng.random() < hurt:
        return rng.choice(["burnt_a", "burnt_b", "dead_a", "dead_b"])
    if rng.random() < conifers:
        return rng.choice(["fir_a", "fir_b", "fir_c", "fir_a", "fir_b"])
    return rng.choice(["birch_a", "birch_b", "birch_c", "birch_a", "oak_a", "oak_b", "poplar_b"])


def woods():
    for x, z, rx, rz, conifers in plan.WOODS:
        for _ in range(int(rx * rz / 4.2)):
            r, a = math.sqrt(rng.random()), rng.uniform(0, 6.283)
            r *= 1.06 + .16 * math.sin(a * 3 + x) + .1 * math.sin(a * 5 + z)
            px, pz = x + r * rx * math.cos(a), z + r * rz * math.sin(a)
            if rng.random() < r - .42:
                grow(rng.choice(["bush_a", "bush_b", "bush_c", "stump_a"]), px, pz, rng.uniform(.8, 1.35), gap=2.6)
            else:
                grow(leafy(conifers, .05 + .5 * battered(px, pz)), px, pz, rng.uniform(.8, 1.22), road=5, gap=4.9)
        for _ in range(int(rx * rz / 60)):
            r, a = math.sqrt(rng.random()), rng.uniform(0, 6.283)
            grow(rng.choice(["stump_a", "log_a", "rock_a", "bush_c"]), x + r * rx * math.cos(a), z + r * rz * math.sin(a), rng.uniform(.8, 1.3), gap=3)
    for x, z, w, d, turn in plan.ORCHARDS:
        c, s = math.cos(math.radians(turn)), math.sin(math.radians(turn))
        for i in np.arange(-w / 2, w / 2 + .1, 7.4):
            for j in np.arange(-d / 2, d / 2 + .1, 7.4):
                u, v = i + rng.gauss(0, .4), j + rng.gauss(0, .4)
                if rng.random() < .84:
                    grow(rng.choice(["fruit_a", "fruit_b"]), x + u * c - v * s, z + u * s + v * c, rng.uniform(.85, 1.15), road=3.4, gap=4.5)
        orchard = [(x + u * c - v * s, z + u * s + v * c) for u, v in ((-w / 2 - 5, -d / 2 - 5), (w / 2 + 5, -d / 2 - 5), (w / 2 + 5, d / 2 + 5), (-w / 2 - 5, d / 2 + 5))]
        fence(orchard, ("rail_a", "rail_a"), 0, .16, closed=True)


def roadsides():
    for name, half, surface, line in roads:
        length = along(line, 0)[4]
        for side in (-1, 1):
            s = rng.uniform(0, 12)
            kind = rng.choice(["poplar_a", "birch_a"]) if surface == 0 else None
            while s < length:
                x, z, tx, tz, _ = along(line, s)
                t = max(plan.town(x, z), plan.works(x, z))
                px, pz = x - tz * side * (half + 5.2), z + tx * side * (half + 5.2)
                avenue = math.sin(s / 61 + half * 9 + side) > -.15
                if kind and t < .16 and avenue and rng.random() < .84:
                    hurt = battered(px, pz)
                    grow(rng.choice(["burnt_a", "dead_a", "stump_a"]) if rng.random() < hurt * .8 else kind, px, pz, rng.uniform(.85, 1.15), road=3.6, gap=6)
                elif surface in (0, 3) and t < .5 and rng.random() < .5:
                    grow(rng.choice(["bush_a", "bush_b", "bush_c", "rock_a"]), px + rng.gauss(0, 1.4), pz + rng.gauss(0, 1.4), rng.uniform(.6, 1.1), road=2.6, gap=2.5)
                s += rng.uniform(10.5, 13.5) if kind and t < .16 else rng.uniform(9, 20)
        if name in ("jalan raya", "poros", "jalan selatan", "arung barat", "arung timur"):
            s, last = 9., None
            while s < length:
                x, z, tx, tz, _ = along(line, s)
                px, pz = x - tz * (half + 2.7), z + tx * (half + 2.7)
                i, j = int(px + W / 2), int(pz + D / 2)
                here = None
                if 6 < i < W - 6 and 6 < j < D - 6 and not occupied[j, i] and wet[j, i] > 10 and road_edge[j, i] > 1.4 and not reserved(px, pz, 60, 9):
                    tilted = rng.random() < .1 + .3 * battered(px, pz)
                    put("pole_b" if tilted else "pole_a", px, pz, math.atan2(tx, tz), claim=.6)      # its arms lie across the road
                    here = len(items) - 1
                    if last is not None and rng.random() > .12:
                        wires.append((last, here))
                last = here
                s += rng.uniform(33, 38)


def countryside():
    """Field borders, hay, hedges and trees between the fields."""
    for x, z, length, width, angle, strips in plan.FIELDS:
        c, s = math.cos(math.radians(angle)), math.sin(math.radians(angle))
        at = lambda u, v: (x + u * c - v * s, z + u * s + v * c)
        w = width / len(strips)
        borders = [((-length / 2, -width / 2 + k * w), (length / 2, -width / 2 + k * w)) for k in range(len(strips) + 1)]
        borders += [((-length / 2, -width / 2), (-length / 2, width / 2)), ((length / 2, -width / 2), (length / 2, width / 2))]
        for (a, b), (p, q) in borders:
            style = rng.choice(["hedge", "hedge", "rail", "trees", "wall", "none", "bushes"])
            ends = [at(a, b), at(p, q)]
            if style == "hedge":
                fence(ends, ("hedge_a", "hedge_a"), 0, .2, step_len=4)
            elif style == "rail":
                fence(ends, ("rail_a", "rail_a"), 0, .25)
            elif style == "wall":
                fence(ends, ("wall_a", "wall_b"), .4, .3)
            elif style in ("trees", "bushes"):
                n = int(math.hypot(ends[1][0] - ends[0][0], ends[1][1] - ends[0][1]) / (8.5 if style == "trees" else 4.5))
                for i in range(n):
                    t = (i + rng.random()) / n
                    px, pz = ends[0][0] + (ends[1][0] - ends[0][0]) * t + rng.gauss(0, .7), ends[0][1] + (ends[1][1] - ends[0][1]) * t + rng.gauss(0, .7)
                    if rng.random() < .7:
                        grow(leafy(.05, .08) if style == "trees" and rng.random() < .62 else rng.choice(["bush_a", "bush_b", "bush_c"]), px, pz, rng.uniform(.75, 1.1), road=3.2, gap=3.4)
        for k, kind in enumerate(strips):
            v0 = -width / 2 + (k + .5) * w
            if kind in "jr":
                for _ in range(int(length * w / (330 if kind == "r" else 430))):
                    px, pz = at(rng.uniform(-.42, .42) * length, v0 + rng.uniform(-.36, .36) * w)
                    if free(px, pz, 3, 3, 0, 1, 3):
                        put("hay_a" if kind == "r" else "hay_b", px, pz, rng.uniform(0, 6.28), scale=rng.uniform(.85, 1.15), claim=1)


def riverside():
    for sx, sz, half in river_line:
        k = int(np.argmin(np.hypot(river_line[:, 0] - sx, river_line[:, 1] - sz)))
        t = river_line[min(k + 1, len(river_line) - 1), :2] - river_line[max(k - 1, 0), :2]
        t = t / math.hypot(*t)
        for side in (-1, 1):
            for _ in range(7):
                out = half + rng.uniform(-1.5, 10)
                px, pz = sx - t[1] * side * out + t[0] * rng.uniform(-3, 3), sz + t[0] * side * out + t[1] * rng.uniform(-3, 3)
                i, j = int(px + W / 2), int(pz + D / 2)
                if not (2 < i < W - 2 and 2 < j < D - 2) or not (-1.2 < wet[j, i] < 12) or occupied[j, i] or road_edge[j, i] < 2:
                    continue
                what = "reed_a" if wet[j, i] < 2.4 else rng.choice(["reed_a", "rock_a", "rock_b", "bush_b", "bush_a", "rock_c"])
                put(what, px, pz, rng.uniform(0, 6.28), -.12, rng.uniform(.7, 1.3), claim=0)
            if rng.random() < .3:
                out = half + rng.uniform(9, 20)
                grow(rng.choice(["willow_a", "birch_b", "willow_a", "poplar_b", "dead_b"]), sx - t[1] * side * out, sz + t[0] * side * out, rng.uniform(.85, 1.2), road=4, gap=7)
    for x, z, turn in [(-180, -250, .3), (206, -222, -.5), (-566, -96, .2), (648, -52, 2.2), (330, -178, .1), (-300, -290, 1.4)]:
        near = min(((x + a, z + b) for a in range(-16, 17, 2) for b in range(-16, 17, 2)), key=lambda p: abs(wet[int(p[1] + D / 2), int(p[0] + W / 2)] - 1.4))
        put("boat_a", *near, turn, claim=0)
    for f in plan.FORDS:                       # what is left of the old bridges beside the fords
        put("bridge_ruin", f["x"] + math.copysign(42, f["x"]), f["z"] + 17, 0 if f["x"] < 0 else math.pi, claim=8)
        for _ in range(64):                    # stones along both sides of the shallows
            px, pz = f["x"] + rng.choice((-1, 1)) * rng.uniform(24, 37), f["z"] + rng.uniform(-46, 46)
            if ground_at(px, pz) < WATER + .5:
                put(rng.choice(["rock_a", "rock_b", "rock_c"]), px, pz, rng.uniform(0, 6.28), rng.uniform(-.1, .12), rng.uniform(.7, 1.5), claim=0)


def meadows():
    """Thickets, single trees and scrub, so that no open land is bare."""
    for _ in range(640):
        x, z = rng.uniform(-W / 2 + 14, W / 2 - 14), rng.uniform(-D / 2 + 14, D / 2 - 14)
        i, j = int(x + W / 2), int(z + D / 2)
        t = plan.town(x, z)
        if kept_low[j, i] or t > .7 or plan.works(x, z) > .5 or on_field[j, i] or wet[j, i] < 8:
            continue
        kind = rng.choice(["thicket", "thicket", "thicket", "lone", "group", "line", "line", "stones"])
        a = rng.uniform(0, 6.283)
        if kind == "thicket":
            r = rng.uniform(3.5, 9)
            for _ in range(int(3 + r * 1.5)):
                b, q = rng.uniform(0, 6.283), r * math.sqrt(rng.random())
                grow(rng.choice(["bush_a", "bush_b", "bush_a", "bush_c"]), x + q * math.cos(b), z + q * math.sin(b), rng.uniform(.7, 1.35), gap=2.)
            if rng.random() < .55:
                grow(leafy(.05, .1), x, z, rng.uniform(.6, .95), road=4, gap=5.6)
        elif kind == "lone":
            grow(rng.choice(["oak_a", "oak_b", "birch_b", "willow_a", "dead_a"]), x, z, rng.uniform(.85, 1.2), road=5, gap=5.6)
            for _ in range(rng.choice([1, 3, 4])):
                grow(rng.choice(["bush_b", "bush_c"]), x + rng.gauss(0, 3.4), z + rng.gauss(0, 3.4), rng.uniform(.6, 1.1), gap=2.)
        elif kind == "group":
            what = rng.choice([("birch_a", "birch_b", "birch_c"), ("fir_b", "fir_c", "fir_c"), ("poplar_b", "birch_b", "oak_b")])
            for _ in range(rng.choice([3, 4, 6])):
                grow(rng.choice(what), x + rng.gauss(0, 5.5), z + rng.gauss(0, 5.5), rng.uniform(.7, 1.1), road=4, gap=4.6)
            for _ in range(5):
                grow(rng.choice(["bush_a", "bush_b"]), x + rng.gauss(0, 6), z + rng.gauss(0, 6), rng.uniform(.6, 1.), gap=2.)
        elif kind == "line":
            for k in range(rng.choice([5, 8, 11])):
                a += rng.gauss(0, .16)
                x, z = x + 2.7 * math.cos(a), z + 2.7 * math.sin(a)
                if rng.random() < .85:
                    grow(rng.choice(["bush_a", "bush_a", "bush_b", "bush_c"]), x + rng.gauss(0, .5), z + rng.gauss(0, .5), rng.uniform(.75, 1.25), gap=2.)
        else:
            for _ in range(rng.choice([3, 5])):
                grow(rng.choice(["rock_a", "rock_b", "rock_c", "bush_b"]), x + rng.gauss(0, 2.4), z + rng.gauss(0, 2.4), rng.uniform(.6, 1.3), gap=1.6)


def banks():
    """Scrub holds on where the ground is too steep for the plough: along the old river banks, in the hollows, on the hillsides."""
    gz, gx = np.gradient(blur(heights, 1), 2.)
    tilt = np.hypot(gx, gz)
    for _ in range(9000):
        x, z = rng.uniform(-W / 2 + 14, W / 2 - 14), rng.uniform(-D / 2 + 14, D / 2 - 14)
        i, j = int(x + W / 2), int(z + D / 2)
        if kept_low[j, i] or plan.town(x, z) > .6 or plan.works(x, z) > .5 or on_field[j, i] or wet[j, i] < 9:
            continue
        steep = tilt[int(round((z + D / 2) / 2)), int(round((x + W / 2) / 2))]
        if steep < .13 or rng.random() > (steep - .10) * 4.2:
            continue
        a = rng.uniform(0, 6.283)
        for _ in range(rng.choice([1, 2, 3])):
            grow(rng.choice(["bush_a", "bush_a", "bush_b", "bush_c"]), x + rng.gauss(0, 2.2), z + rng.gauss(0, 2.2), rng.uniform(.65, 1.3), gap=2.)
        if rng.random() < .10:
            grow(leafy(.05, .15), x + 2 * math.cos(a), z + 2 * math.sin(a), rng.uniform(.6, .95), road=4, gap=5.6)
        elif rng.random() < .12:
            grow(rng.choice(["rock_a", "rock_b", "rock_c"]), x + 2 * math.cos(a), z + 2 * math.sin(a), rng.uniform(.6, 1.2), gap=1.6)


def lane_hedges():
    """Hedges beside the roads outside the village, in stretches."""
    for name, half, surface, line in roads:
        if surface not in (0, 3):
            continue
        length = along(line, 0)[4]
        for side in (-1, 1):
            s = rng.uniform(10, 120)
            while s < length - 30:
                run = rng.uniform(24, 76)
                x, z, _, _, _ = along(line, s + run / 2)
                if plan.town(x, z) < .4 and plan.works(x, z) < .4 and battered(x, z) < .55:
                    points = []
                    for q in np.arange(s, min(s + run, length - 2), 8):
                        px, pz, tx, tz, _ = along(line, q)
                        points.append((px - tz * side * (half + 3.6), pz + tx * side * (half + 3.6)))
                    if len(points) > 1:
                        fence(points, ("hedge_a", "hedge_a"), 0, .1, step_len=4)
                s += run + rng.uniform(60, 220)


def town_green():
    """Trees and shrubs between the houses."""
    for h in houses:
        f = np.array([math.sin(h["turn"]), math.cos(h["turn"])])
        r = np.array([f[1], -f[0]])
        c = np.array([h["x"], h["z"]])
        hurt = battered(*c)
        for _ in range(3):
            p = c - f * (h["d"] / 2 + rng.uniform(3.5, 13)) + r * rng.uniform(-.75, .75) * (h["w"] + 6)
            kind = rng.choice(["burnt_a", "dead_b", "burnt_b"]) if rng.random() < hurt * .5 else rng.choice(["birch_a", "oak_b", "fruit_a", "birch_b", "fruit_b", "poplar_b"])
            if rng.random() < .62:
                grow(kind, p[0], p[1], rng.uniform(.7, 1.), road=3.4, gap=5.6)
        for _ in range(5):                      # along the walls and the fences
            u, v = rng.uniform(-.6, .6) * h["w"], rng.choice((-1, 1)) * (h["d"] / 2 + rng.uniform(1.7, 2.6))
            if rng.random() < .5:
                u, v = rng.choice((-1, 1)) * (h["w"] / 2 + rng.uniform(1.7, 2.6)), rng.uniform(-.5, .5) * h["d"]
            p = c + r * u + f * v
            if rng.random() < .6:
                grow(rng.choice(["bush_b", "bush_a", "bush_c", "bush_b"]), p[0], p[1], rng.uniform(.5, .85), road=.6, gap=1.8)


def market_square():
    """The memorial in the middle, old limes along two sides, and a last stand of sandbags and wrecks."""
    q = plan.SQUARE
    c, s = math.cos(q["yaw"]), math.sin(q["yaw"])
    at = lambda u, v: (q["x"] + u * c - v * s, q["z"] + u * s + v * c)
    clear = lambda x, z, room: road_edge[int(z + D / 2), int(x + W / 2)] > room
    put("monument_a", *at(5, 1), q["yaw"])
    for v in (-q["d"] / 2 + 3.4, q["d"] / 2 - 3.4):
        for u in np.arange(-q["w"] / 2 + 5, q["w"] / 2 - 3, 9.2):
            x, z = at(u + rng.gauss(0, .4), v + rng.gauss(0, .3))
            if clear(x, z, 2.2):
                put(rng.choice(["oak_b", "oak_b", "oak_a", "dead_a", "burnt_b"]), x, z, rng.uniform(0, 6.28), -.1, rng.uniform(.72, .9), claim=1)
    for u, v, turn, n in ((-17, 13, .5, 3), (22, -13, -.35, 3), (30, 12, 1.5, 2), (-26, -14, 1.25, 2)):
        for k in range(n):
            d = (k - (n - 1) / 2) * 4.05
            x, z = at(u + d * math.cos(turn), v - d * math.sin(turn))
            if clear(x, z, 1.):
                put("sandbag_b" if k == 1 else "sandbag_a", x, z, turn - q["yaw"], follow=4, claim=1.2)
        x, z = at(u + 2.6 * math.sin(turn), v + 2.6 * math.cos(turn))
        put(rng.choice(["crates_a", "barrels_a"]), x, z, rng.uniform(0, 6.28))
    for what, u, v, turn, burns in (("truck_a", -9, -15, .9, .8), ("tank_a", 28, -1, 2.3, 1.05), ("cart_a", 13, 17, .4, 0), ("cart_a", -29, 3, 2.1, 0)):
        x, z = at(u, v)
        put(what, x, z, turn, claim=1.5)
        if burns:
            smokes.append((x, z, burns))
            wrecks.append((x, z))
    for u, v in ((-3, 19), (17, -20), (-20, -4), (9, 9), (33, 21), (-34, 17), (-12, 5), (12, -8)):
        put(rng.choice(["rubble_a", "rubble_b"]), *at(u, v), rng.uniform(0, 6.28), -.05, rng.uniform(.7, 1.2), claim=0)


def front_line():
    """Barricades, wrecks and wire where the fighting was."""
    for x, z, r, n in plan.FIGHTS:
        craters = 0
        for _ in range(n * 9):
            if craters >= n * 1.7:
                break
            a, q = rng.uniform(0, 6.283), rng.gauss(0, .62)
            px, pz = x + q * r * math.cos(a), z + q * r * math.sin(a)
            size = min(5.2, .9 + rng.expovariate(1 / 1.15))
            i, j = int(px + W / 2), int(pz + D / 2)
            if not (4 < i < W - 4 and 4 < j < D - 4) or occupied[j, i] or wet[j, i] < size + 3 or reserved(px, pz, 100, 10 + size):
                continue
            if any(math.hypot(px - c["x"], pz - c["z"]) < (size + c["r"]) * 1.1 for c in scars):
                continue
            scars.append(dict(x=round(px, 2), z=round(pz, 2), r=round(size, 2)))
            craters += 1
        for _ in range(3):
            a, q = rng.uniform(0, 6.283), rng.uniform(.35, 1.1) * r
            px, pz = x + q * math.cos(a), z + q * math.sin(a)
            turn = rng.uniform(0, 6.28)
            if free(px, pz, 12, 7, turn, 1, 2.6):
                for k in range(rng.choice([2, 3])):
                    u = (k - 1) * 4.05
                    put("sandbag_b" if k == 1 and rng.random() < .3 else "sandbag_a", px + u * math.cos(turn), pz - u * math.sin(turn), turn, follow=4, claim=1.4)
                put(rng.choice(["crates_a", "barrels_a"]), px - 3 * math.sin(turn), pz - 3 * math.cos(turn), turn + rng.uniform(-.5, .5))
        if rng.random() < .62:
            what = rng.choice(["tank_a", "truck_a", "tank_a", "truck_a"])
            a = rng.uniform(0, 6.283)
            px, pz, turn = x + .7 * r * math.cos(a), z + .7 * r * math.sin(a), rng.uniform(0, 6.28)
            if free(px, pz, 4, 8, turn, 1.5, .4):
                put(what, px, pz, turn, claim=2)
                wrecks.append((px, pz))
                if rng.random() < .45:
                    smokes.append((px, pz, .55))
        for _ in range(rng.choice([0, 2, 3])):
            a, q = rng.uniform(0, 6.283), rng.uniform(.4, 1.2) * r
            px, pz = x + q * math.cos(a), z + q * math.sin(a)
            for k in range(3):
                u, v = px + k * 3.6 + rng.uniform(-.6, .6), pz + rng.uniform(-1.2, 1.2)
                if free(u, v, 2, 2, 0, .8, 3):
                    put("hedgehog_a", u, v, rng.uniform(0, 6.28), claim=1)
    for x, z in [(-300, -160, ), (-250, -168), (240, -146), (300, -150), (-330, -306), (-250, -352), (270, -330), (330, -296), (-90, -170), (110, -200)]:
        turn = rng.uniform(-.4, .4)
        for k in range(rng.choice([3, 4, 5])):
            u, v = x + k * 4 * math.cos(turn), z - k * 4 * math.sin(turn)
            if free(u, v, 4, 1.2, turn, .4, 3):
                put("wire_a", u, v, turn + rng.uniform(-.1, .1), follow=4, claim=0)


def works_yard():
    for x, z, w, d, turn in ((y["x"], y["z"], y["w"], y["d"], y["yaw"]) for y in plan.YARDS):
        c, s = math.cos(turn), math.sin(turn)
        for _ in range(34):
            u, v = rng.uniform(-.48, .48) * w, rng.uniform(-.46, .46) * d
            px, pz = x + u * c - v * s, z + u * s + v * c
            what = rng.choice(["pipes_a", "coal_a", "crates_a", "barrels_a", "rubble_a", "crates_a", "barrels_a"])
            if free(px, pz, max(4, SIZE[what][0]), max(4, SIZE[what][1]), turn, 1.6, 2.4):
                put(what, px, pz, turn + rng.choice([0, math.pi / 2]) + rng.uniform(-.1, .1))
    line = roads[[r[0] for r in roads].index("rel")][3]
    length = along(line, 0)[4]
    for s in np.arange(3, length, 6):
        x, z, tx, tz, _ = along(line, s)
        if abs(x) < W / 2 - 3 and abs(z) < D / 2 - 3 and abs(z + 286) > 58:
            slope = math.atan2(ground_at(x + tx * 3, z + tz * 3) - ground_at(x - tx * 3, z - tz * 3), 6)
            put("track_a", x, z, math.atan2(tx, tz), pitch=-slope, claim=0)
    run = np.concatenate([[0], np.cumsum(np.hypot(*np.diff(line, axis=0).T))])
    for z0, off in ((-606, 0), (-596, 0), (-586, 0), (74, .02), (84, .16), (560, 0)):
        x, z, tx, tz, _ = along(line, float(np.interp(z0, line[:, 1], run)))
        if not reserved(x, z, 40, 9):
            put("wagon_a", x + off * 9, z, math.atan2(tx, tz) + off, claim=1.5, roll=-off * .5)


def streets():
    """Lamps, benches, rubble and small things in the village."""
    q = plan.SQUARE
    c, s = math.cos(q["yaw"]), math.sin(q["yaw"])
    for u in np.linspace(-.44, .44, 5):
        for v in (-.46, .46):
            px, pz = q["x"] + u * q["w"] * c - v * q["d"] * s, q["z"] + u * q["w"] * s + v * q["d"] * c
            if free(px, pz, 1, 1, 0, .5, None):
                put("lamp_a", px, pz, 0, claim=.5)
                if free(px + 3, pz, 2, 1, 0, .4, None):
                    put("bench_a", px + 3, pz, q["yaw"] + (math.pi if v > 0 else 0), claim=.6)
    for name, half, surface, line in roads:
        length = along(line, 0)[4]
        s = 12.
        while s < length:
            x, z, tx, tz, _ = along(line, s)
            t = plan.town(x, z)
            side = rng.choice([-1, 1])
            if t > .62 and surface != 2:
                px, pz = x - tz * side * (half + 1), z + tx * side * (half + 1)
                if free(px, pz, .6, .6, 0, .2, .7):
                    put("lamp_a", px, pz, math.atan2(tz * side, -tx * side), claim=.4)
            s += rng.uniform(24, 31)
    for h in houses:
        if h["state"] == "a" or rng.random() < .35:
            continue
        a = h["turn"] + rng.choice([0, 0, math.pi / 2, -math.pi / 2])
        off = (h["d"] if abs(a - h["turn"]) < .1 else h["w"]) / 2 + 2.4
        px, pz = h["x"] + off * math.sin(a), h["z"] + off * math.cos(a)
        i, j = int(px + W / 2), int(pz + D / 2)
        if not occupied[j, i] and road_edge[j, i] > -1.5 and not kept[j, i]:
            put(rng.choice(["rubble_a", "rubble_b"]), px, pz, rng.uniform(0, 6.28), -.05, rng.uniform(.8, 1.3), claim=1)
    church = next(h for h in houses if h["name"].startswith("church"))
    f = np.array([math.sin(church["turn"]), math.cos(church["turn"])])
    r = np.array([f[1], -f[0]])
    for i in range(7):
        for j in range(3):
            p = np.array([church["x"], church["z"]]) - f * (12.5 + j * 3.4) + r * ((i - 3) * 3.2 + rng.gauss(0, .3))
            if rng.random() < .85 and free(p[0], p[1], 1, 1, 0, .5, 2):
                put("grave_a", p[0], p[1], church["turn"] + rng.gauss(0, .1), pitch=rng.gauss(0, .06), roll=rng.gauss(0, .07), claim=.5)


# ------------------------------------------------------------------------------------------------ ground paint
def paint(shore, built, lanes):
    """The twelve layers and the other maps, in strips of rows."""
    river = river_on(FINE, 60)
    edge, centre, tag = lanes["edge"], lanes["centre"], lanes["tag"]
    surface = road_tags[tag]
    works = spread(works_grid, FINE.shape)
    town = spread(town_grid, FINE.shape)
    big, mid, small, tiny = noise(130, 21), noise(38, 22), noise(11, 23, 2), noise(2.6, 24, 2)
    dry, damp = noise(210, 25), noise(74, 26)
    print("masks", flush=True)
    relief = .055 * small + .02 * tiny            # metres
    dirt, rubble, soot, litter, soil, straw, yards_map = (np.zeros(FINE.shape, np.float32) for _ in range(7))
    rows = np.zeros((*FINE.shape, 2), np.uint8)   # direction of the furrows, kind of crop
    green = np.zeros(FINE.shape, np.float32)

    for x, z, length, width, angle, strips in plan.FIELDS:
        t = math.radians(angle)
        c, s = math.cos(t), math.sin(t)
        r = math.hypot(length, width) / 2 + 6
        sl, X, Z = FINE.window(x - r, z - r, x + r, z + r)
        X, Z = X + 1.1 * small[sl] + 2.2 * mid[sl], Z + 1.1 * small[sl] - 1.6 * mid[sl]
        u, v = (X - x) * c + (Z - z) * s, -(X - x) * s + (Z - z) * c
        w = width / len(strips)
        k = np.clip(((v + width / 2) // w).astype(int), 0, len(strips) - 1)
        inside = np.minimum(length / 2 - abs(u), w / 2 - abs(v - (-width / 2 + (k + .5) * w)))
        a = smooth((inside - 1.2) / 2.6) * smooth((edge[sl] - 2.6) / 2) * smooth((river["edge"][sl] - 9) / 6) * smooth((keep_fields[sl] - .02) / .3)
        kind = np.array([list("bjrkg").index(q) for q in strips])[k]
        soil[sl] = np.maximum(soil[sl], a * np.array([1, .28, 0, .82, .6])[kind])
        straw[sl] = np.maximum(straw[sl], a * np.array([0, .92, .6, 0, .1])[kind])
        green[sl] = np.maximum(green[sl], a * np.array([0, 0, .35, .7, .75])[kind])
        mark = a > .02
        rows[sl][mark, 0] = np.uint8(round((angle % 180) / 180 * 255) % 256)
        rows[sl][..., 1] = np.where(mark, np.array([60, 120, 0, 180, 240], np.uint8)[kind], rows[sl][..., 1])
        relief[sl] += .16 * np.exp(-((inside - .4) / 1.1) ** 2) * smooth((edge[sl] - 2) / 2)

    for x, z, w, d, turn in gardens:
        sl, dist = box_window(FINE, x, z, w - 2, d - 2, -turn, 3)
        bed = smooth((-dist + 1.2 * small[sl]) / 1.4)
        dirt[sl] = np.maximum(dirt[sl], bed * (.35 + .3 * (mid[sl] > .2)))
    for h in houses:
        sl, dist = box_window(FINE, h["x"], h["z"], h["w"], h["d"], -h["turn"], 17)
        worn = {"a": .3, "b": .75, "c": 1.}[h["state"]]
        dirt[sl] = np.maximum(dirt[sl], smooth((4.6 + 3 * small[sl] + 2 * mid[sl] - dist) / 5) * .92)
        rubble[sl] = np.maximum(rubble[sl], smooth((1.4 + 4.6 * worn + 3.4 * small[sl] + 1.6 * mid[sl] - dist) / (2.2 + 3.4 * worn)) * worn * .92)
        soot[sl] = np.maximum(soot[sl], smooth((7 + 2.4 * small[sl] - dist) / 8) * {"a": 0, "b": .32, "c": .8}[h["state"]])
        relief[sl] += .1 * smooth((3 - dist) / 3)
    for q in [plan.SQUARE]:
        sl, dist = box_window(FINE, q["x"], q["z"], q["w"], q["d"], q["yaw"], 8)
        square[sl] = np.maximum(square[sl], smooth((1.5 - dist) / 2.5))
    for q in plan.YARDS:
        sl, dist = box_window(FINE, q["x"], q["z"], q["w"], q["d"], q["yaw"], 12)
        dirt[sl] = np.maximum(dirt[sl], smooth((4 + 3 * small[sl] - dist) / 7))
        np.maximum(yards_map[sl], smooth((3 + 5 * mid[sl] + 2 * small[sl] - dist) / 5), out=yards_map[sl])
    for name, x, z, _, _, _, _, scale in items:
        if name in TREES or name.startswith("bush"):
            r = (8.2 if name in TREES else 2.8) * scale
            sl, X, Z = FINE.window(x - r, z - r, x + r, z + r)
            if sl is not None:
                np.maximum(litter[sl], clip(1.25 - np.hypot(X - x, Z - z) / r * 1.25) * (1 if name in TREES else .6), out=litter[sl])
        elif name.startswith(("sandbag", "hedgehog", "crates", "barrels", "cart", "well", "coal", "hay", "wagon", "rubble")):
            r = 4.2 * scale
            sl, X, Z = FINE.window(x - r, z - r, x + r, z + r)
            np.maximum(dirt[sl], clip(1.3 - np.hypot(X - x, Z - z) / r * 1.3), out=dirt[sl])
            if name.startswith("coal"):
                np.maximum(soot[sl], clip(1.3 - np.hypot(X - x, Z - z) / r * 1.3), out=soot[sl])
    for x, z in wrecks:
        sl, X, Z = FINE.window(x - 9, z - 9, x + 9, z + 9)
        np.maximum(soot[sl], smooth((6.4 + 1.6 * small[sl] - np.hypot(X - x, Z - z)) / 5), out=soot[sl])
    for c in scars:
        r = c["r"] * 3.2 + 2
        sl, X, Z = FINE.window(c["x"] - r, c["z"] - r, c["x"] + r, c["z"] + r)
        q = np.hypot(X - c["x"], Z - c["z"]) / c["r"] + .16 * small[sl]
        np.maximum(dirt[sl], smooth((2.5 - q) / 1.3), out=dirt[sl])
        np.maximum(soot[sl], .62 * smooth((1.9 - q) / 1.2), out=soot[sl])

    # Tracks of vehicles that left the road: two ruts across the fields.
    ruts = np.full(FINE.shape, 9, np.float32)
    for line in tracks:
        for side in (-1.25, 1.25):
            t = np.gradient(line, axis=0)
            t /= np.maximum(np.hypot(*t.T), 1e-6)[:, None]
            both = line + np.stack([-t[:, 1], t[:, 0]], 1) * side
            np.minimum(ruts, ribbon(FINE, both, 0, 3)["centre"], out=ruts)
    rut = smooth((1.05 - ruts) / .75) * (reserved(FINE.x, FINE.z, 50, 8) == 0)
    relief -= .13 * rut
    for line in trenches:
        dist = ribbon(FINE, line, .8, 7)["edge"]
        relief += np.where(dist < 6, -1.15 * smooth((.9 - dist) / 1.4) + .42 * np.exp(-((dist - 2.1) / 1.) ** 2), 0)
        np.maximum(dirt, smooth((4.4 + small - dist) / 3), out=dirt)

    slope_z, slope_x = np.gradient(blur(np.asarray(Image.fromarray(heights).resize((W * 2 + 1, D * 2 + 1), Image.Resampling.BICUBIC))[:-1, :-1], 1), .5)
    tilt = np.hypot(slope_x, slope_z)
    bank = river["edge"] + 1.9 * spread(noise(26, 9, 2, shape=GRID.shape), FINE.shape) + .7 * spread(noise(8, 10, 1, shape=GRID.shape), FINE.shape)
    base = np.minimum.reduce([np.hypot(FINE.x - x, FINE.z - z) for x, z in plan.STARTS])
    low = spread((blur(heights, 16) - blur(heights, 2)).astype(np.float32), FINE.shape)         # metres under the land around it
    coming = np.full(FINE.shape, 9, np.float32)                                                # tracks between the bases and the roads
    for line in base_tracks:
        np.minimum(coming, ribbon(FINE, line, 1.9, 7)["edge"], out=coming)

    out = np.empty((*FINE.shape, 12), np.uint8)
    wetness = np.empty(FINE.shape, np.float32)
    tint = np.empty((*FINE.shape, 3), np.float32)
    for j in range(0, D * 2, 256):
        sl = np.s_[j:j + 256]
        s = np.zeros((*edge[sl].shape, 12), np.float32)

        def over(layer, amount):
            a = np.clip(amount, 0, 1)
            s[:] *= 1 - a[..., None]
            s[..., layer] += a

        b, m, f, g = big[sl], mid[sl], small[sl], tiny[sl]
        rough_edge = .9 * f + .35 * g
        s[..., 0] = 1                                                                             # meadow
        over(1, smooth((damp[sl] + .5 * m - .15) / 1.2) * .85 + .3 * green[sl])                 # lush
        over(2, smooth((dry[sl] + .45 * m + .2 * f - .35) / 1.1) * .8)                           # dry
        over(2, smooth((tilt[sl] + .03 * m - .10) / .12) * .55)                                    # thin dry grass on the slopes
        over(1, smooth((low[sl] + .25 * m - .35) / .8) * .75)                                      # rich grass in the hollows
        over(1, green[sl])
        over(2, straw[sl] * (.86 + .1 * f))
        over(4, soil[sl] * (.96 + .1 * f))
        over(7, litter[sl] * (.86 + .22 * f))
        worn = np.maximum(town[sl], works[sl])
        over(11, smooth((worn + .16 * m + .06 * f - .26) / .34) * .8)                              # trodden earth of the village
        over(11, dirt[sl] * (.88 + .22 * f))
        over(11, smooth((25 + 17 * m + 9 * b + 7 * f - base[sl]) / 26) * (.5 + .16 * f))
        over(11, smooth((1.6 + f + .5 * g - coming[sl]) / 2.6) * .8)
        over(3, smooth((-.4 + .8 * f + .4 * g - coming[sl]) / 1.6) * .8)
        over(3, smooth((.3 + .34 * m + .2 * f + worn - .92) / .5) * .5)
        yard = yards_map[sl]                                                                      # setts between the works, broken up
        over(8, yard * smooth((.62 + .55 * m + .35 * b + .16 * f - .5 * battered_map[sl]) / .3))
        over(10, yard * smooth((.5 * b - .55 * m + .3 * f - .22) / .3) * .7)
        over(3, yard * smooth((.45 * f - .35 * m + .25 * g - .12) / .35) * .6)
        k, e, c = surface[sl], edge[sl] + rough_edge * .75, centre[sl]
        over(11, smooth((3.1 - e) / 2.6) * np.where(k == 3, .75, .92))
        over(3, smooth((.9 - e) / 1.5) * np.where(k == 0, 1, np.where(k == 3, .72 + .22 * f, 0)))
        ballast = smooth((1.4 - e) / 1.2) * (k == 2)
        over(5, ballast)
        paved = np.maximum(smooth((.5 - edge[sl] - .3 * f) / .8) * np.where(k == 1, 1, np.where(k == 0, smooth((town[sl] - .42) / .24), 0)), square[sl])
        over(8, paved * smooth((1.12 + .3 * m + .2 * f - .55 * battered_map[sl]) / .55))
        over(3, paved * smooth((.42 * f + .35 * m + .5 * battered_map[sl] - .46) / .55) * .72)         # mud carried onto the cobbles
        over(3, rut[sl] * .85)
        over(9, rubble[sl] * smooth((rubble[sl] * 1.5 + .4 * f + .25 * g - .32) / .5))
        over(10, soot[sl] * smooth((soot[sl] * 1.3 + .4 * f + .2 * g - .3) / .55))
        shoreline = bank[sl] + 1.2 * f
        over(3, smooth((8 - shoreline) / 6) * .9)
        gravel = smooth((river["inner"][sl] + .25 * m + .1) / .5) * smooth((17 - shoreline) / 8)
        ford = np.min([crossing(FINE, q, 2, 14) for q in plan.FORDS], axis=0)[sl]
        over(5, np.maximum(gravel * .9, smooth((1 - ford - 6 * m - 3 * f) / 11) * smooth((24 - shoreline + 7 * m) / 16) * .92))
        over(6, smooth((tilt[sl] + .06 * m + .05 * f - .24) / .12) * smooth((tilt[sl] - .13) / .08) * .85)
        over(6, smooth((tilt[sl] + .05 * f - .36) / .16))
        deck = crossing(FINE, plan.BRIDGES[0], .5, 1.5)[sl]            # the stone bridge is paved from wall to wall
        over(8, smooth((1 - deck) / 2))
        over(3, smooth((.5 - deck) / 2) * smooth((3.6 - e) / 5 + .35 * m + .2 * f) * .75)
        over(9, smooth((.5 - deck) / 2) * smooth((.8 * f + .5 * m + .4 * g - 1.35) / .3) * .3)
        s /= s.sum(axis=2, keepdims=True)
        out[sl] = s * 255 + .5
        wetness[sl] = clip(.45 * smooth((damp[sl] + .5 * m + .3 * f - .4) / 1.3) + .35 * smooth((low[sl] + .2 * f - .7) / .9) + .5 * smooth((13 - shoreline) / 12) + .25 * s[..., 3] + .2 * (f < -.6)
                           - .3 * smooth((dry[sl] - .5) / 1.2))
        # Broad colour: patches of thriving and tired ground, darker along woods and hedges, traffic dust.
        warm, light = .055 * b + .04 * m, .085 * m + .06 * b + .045 * f + .03 * g
        light = light - .2 * litter[sl] - .1 * smooth((6 - e) / 5) * (k == 0)
        tint[sl] = np.stack([1 + light + warm, 1 + light + .25 * warm, 1 + light - 1.2 * warm], 2)

    gz, gx = np.gradient(relief, .5)
    cave = clip(.5 - 2.2 * (blur(relief, 5) - relief) - .1 * litter - .3 * smooth((1.2 - np.maximum(0, houses_edge)) / 1.2))
    packed = np.stack([clip(.5 - gx * .5) * 255, clip(.5 - gz * .5) * 255, cave * 255, wetness * 255], 2).astype(np.uint8)
    return out, packed, np.clip(tint * 127.5, 0, 255).astype(np.uint8), rows, dict(litter=litter, soil=soil, straw=straw, green=green)


# ------------------------------------------------------------------------------------------------ files
def runs(mask):
    """Blocked squares as rectangles of one row."""
    out = []
    for j, row in enumerate(mask):
        edges = np.flatnonzero(np.diff(np.concatenate([[0], row.view(np.int8), [0]])))
        for a, b in zip(edges[::2], edges[1::2]):
            out.append(dict(x=float(-W / 2 + a + b), y=float(-D / 2 + 1 + 2 * j), width=float(2 * (b - a)), depth=2.))
    return out


def scenery_bytes():
    names = sorted({i[0] for i in items})
    index = {n: k for k, n in enumerate(names)}
    out = bytearray(b"SCN1" + struct.pack("<i", len(names)))
    for n in names:
        out += struct.pack("<i", len(n)) + n.encode()
    out += struct.pack("<i", len(items))
    for name, x, z, lift, yaw, pitch, roll, scale in items:
        out += struct.pack("<HH7f", index[name], rng.randrange(65536), x, z, lift, yaw, pitch, roll, scale)
    out += struct.pack("<i", len(wires))
    for a, b in wires:
        out += struct.pack("<ii", a, b)
    return bytes(out)


def reach(start, blocked):
    """Squares a vehicle can drive to from here."""
    seen = np.zeros(blocked.shape, bool)
    j, i = int((start[1] + D / 2) // 2), int((start[0] + W / 2) // 2)
    front = np.zeros(blocked.shape, bool)
    front[j - 3:j + 4, i - 3:i + 4] = ~blocked[j - 3:j + 4, i - 3:i + 4]
    while front.any():
        seen |= front
        grown = front.copy()
        grown[1:] |= front[:-1]
        grown[:-1] |= front[1:]
        grown[:, 1:] |= front[:, :-1]
        grown[:, :-1] |= front[:, 1:]
        front = grown & ~blocked & ~seen
    return seen


def sketch(size=1):
    """A map to look at while planning."""
    palette = np.array([(92, 98, 58), (72, 86, 46), (150, 134, 88), (74, 60, 46), (98, 74, 54), (128, 120, 106), (120, 98, 74), (82, 68, 44),
                        (118, 114, 108), (134, 112, 98), (44, 40, 38), (116, 98, 74)], np.float32)
    a = np.einsum("jik,kc->jic", layers[::4, ::4].astype(np.float32) / 255, palette) * tints[::4, ::4] / 127.5
    h = heights[:-1, :-1]
    gz, gx = np.gradient(h, 2)
    light = clip(.82 + 1.5 * (gx * .6 - gz * .5) + (packed[::4, ::4, 0] / 255. - .5) * -.7, .3, 1.5)
    a = a * light[..., None]
    water = river_on(CELL, 60)["edge"] < 0
    a[(h < WATER) & water] = (58, 72, 68)
    im = Image.fromarray(np.clip(a, 0, 255).astype(np.uint8)[::-1]).resize((W, D), Image.Resampling.BICUBIC)
    d = ImageDraw.Draw(im)
    p = lambda x, z: (W / 2 + x, D / 2 - z)
    colour = {"box": (196, 92, 60)}
    for name, x, z, _, yaw, _, _, scale in items:
        w, l, how = SIZE[name]
        if how == "box" or w:
            c, s = math.cos(yaw), math.sin(yaw)
            q = [p(x + u * w / 2 * c + v * l / 2 * s, z - u * w / 2 * s + v * l / 2 * c) for u, v in ((-1, -1), (1, -1), (1, 1), (-1, 1))]
            fill = {"a": (206, 120, 78), "b": (164, 84, 62), "c": (92, 60, 54)}.get(name[-1], (180, 170, 150)) if max(w, l) > 5 else (214, 204, 170)
            d.polygon(q, fill=fill)
        elif name in TREES:
            r = 3.4 * scale
            d.ellipse((*p(x - r, z + r), *p(x + r, z - r)), fill=(38, 54, 34) if name.startswith("fir") else (112, 104, 40) if name.startswith("birch") else (70, 78, 36))
        else:
            d.point(p(x, z), fill=(60, 70, 36))
    for x, z in plan.IRON:
        d.ellipse((*p(x - 5, z + 5), *p(x + 5, z - 5)), fill=(255, 190, 60))
    for x, z in plan.STARTS:
        d.ellipse((*p(x - 14, z + 14), *p(x + 14, z - 14)), outline=(80, 190, 255), width=4)
    for c in scars:
        r = c["r"]
        d.ellipse((*p(c["x"] - r, c["z"] + r), *p(c["x"] + r, c["z"] - r)), outline=(30, 24, 20))
    return im


if __name__ == "__main__":
    heights, info = terrain()
    print("heights", heights.min().round(1), heights.max().round(1), flush=True)
    fine_lanes = lines_on(FINE, 40)
    road_edge = lines_on(PLOT, 30)["edge"]
    wet = spread(info["shore"].astype(np.float32), PLOT.shape)
    kept = reserved(PLOT.x, PLOT.z, 134, 15)
    kept_trees, kept_low = reserved(PLOT.x, PLOT.z, 112, 13), reserved(PLOT.x, PLOT.z, 66, 9)
    keep_fields = smooth((np.minimum.reduce([np.hypot(FINE.x - x, FINE.z - z) for x, z in plan.STARTS]) - 96) / 30)
    battered_map = np.zeros(FINE.shape, np.float32)
    for x, z, r, _ in plan.FIGHTS:
        np.maximum(battered_map, clip(1 - np.hypot(FINE.x - x, FINE.z - z) / (r * 1.5)), out=battered_map)
    square = np.zeros(FINE.shape, np.float32)
    gardens, scars, wrecks, wires = [], [], [], []

    # Landmarks first, then the street fronts.
    build("church", 16, 350, (0, -1), claim=4)
    build("hall", -64, 212, (-.42, 1))
    build("watertower", 196, -556, (0, 1))
    build("chimney", -146, -536, (0, 1))
    build("chimney", 74, -548, (0, 1))
    build("factory", -96, -462, (0, 1))
    build("factory", 158, -492, (-.1, 1))
    sl, dist = box_window(PLOT, plan.SQUARE["x"], plan.SQUARE["z"], plan.SQUARE["w"], plan.SQUARE["d"], plan.SQUARE["yaw"], 2)
    occupied[sl] |= dist < 0
    street_fronts()
    for x, z, face in [(-452, 146, (0, -1)), (-556, 60, (0, 1)), (-356, 480, (.4, -1)), (-470, -420, (.2, 1)), (-330, -368, (0, -1)), (-600, 610, (0, -1)),
                       (446, 160, (0, -1)), (552, 50, (0, 1)), (360, 470, (-.4, -1)), (474, -410, (-.2, 1)), (336, -368, (0, -1)), (590, 604, (0, -1))]:
        for _ in range(14):
            if farm(x + rng.uniform(-16, 16), z + rng.uniform(-16, 16), face):
                break
    yards()
    works_yard()
    tracks, trenches, base_tracks = [], [], []
    for x, z in plan.STARTS:                                  # what drives out of a base has worn its way to the roads around it
        ends = []
        for _, half, surface, line in roads:
            if surface in (0, 3):
                d = np.hypot(line[:, 0] - x, line[:, 1] - z)
                k = int(np.argmin(d))
                if d[k] < 170 and all(math.hypot(line[k, 0] - a, line[k, 1] - b) > 70 for a, b in ends):
                    ends.append((line[k, 0], line[k, 1]))
        for a, b in ends:
            u, v, s = a - x, b - z, rng.uniform(-.22, .22)
            base_tracks.append(spline([(x + rng.uniform(-9, 9), z + rng.uniform(-9, 9)), (x + u * .36 - v * s, z + v * .36 + u * s),
                                       (x + u * .7 - v * s * .6, z + v * .7 + u * s * .6), (a, b)], 4))
    for _ in range(46):
        x, z, r, _ = rng.choice(plan.FIGHTS)
        a = rng.uniform(0, 6.283)
        p = [(x + rng.uniform(-r, r), z + rng.uniform(-r, r))]
        for _ in range(rng.choice([4, 5, 6])):
            a += rng.gauss(0, .5)
            p.append((p[-1][0] + 24 * math.cos(a), p[-1][1] + 24 * math.sin(a)))
        tracks.append(spline(p, 3))
    for x, z, a, n in [(-372, -120, .15, 6), (-300, -128, -.1, 5), (372, -118, -.2, 6), (286, -140, .1, 5), (-350, -300, .1, 5), (344, -300, -.1, 5),
                       (-140, -196, -.05, 4), (150, -190, .1, 4)]:
        q = []
        for k in range(n * 2 + 1):
            u, v = (k - n) * 6.5, (-1) ** k * 2.6
            q.append((x + u * math.cos(a) - v * math.sin(a), z + u * math.sin(a) + v * math.cos(a)))
        q = [w for w in q if GRID.at(info["shore"], *w) > 8 and road_edge[int(w[1] + D / 2), int(w[0] + W / 2)] > 5]
        if len(q) > 2:
            trenches.append(np.array(q))
    on_field = np.zeros(PLOT.shape, bool)
    for x, z, length, width, angle, strips in plan.FIELDS:
        sl, dist = box_window(PLOT, x, z, length, width, math.radians(angle), 4)
        on_field[sl] |= dist < 2
    front_line()
    market_square()
    streets()
    town_green()
    woods()
    roadsides()
    countryside()
    lane_hedges()
    banks()
    meadows()
    riverside()
    put("bridge_stone", -34, -286, 0, claim=0)
    put("bridge_rail", 34, -286, 0, claim=0)

    for c in scars:
        if c["r"] > 2.3:                                      # smaller ones fall between the 2 m corners: ScarMap draws them
            sl, X, Z = GRID.window(c["x"] - 12, c["z"] - 12, c["x"] + 12, c["z"] + 12)
            q = np.hypot(X - c["x"], Z - c["z"]) / c["r"]
            heights[sl] += np.where(q < 2.2, .13 * c["r"] * (.42 * np.exp(-((q - 1.15) / .3) ** 2) - smooth(1.12 - q)), 0)

    make_room(heights, False, 9)

    # Nothing drives through deep water. The decks and the fords stay open between their parapets.
    shore_cells = river_on(CELL, 60)["edge"]
    deep = (heights[:-1, :-1] + heights[1:, 1:]) / 2 < WATER - .62
    for b in plan.BRIDGES:
        inside = crossing(CELL, b)
        deep = np.where(inside < -2.6, False, np.where((inside < 1.4) & (shore_cells < 14), True, deep))
    solid |= deep
    solid[[0, -1]] = solid[:, [0, -1]] = True
    blocked = solid.copy()
    for x, z, r in trunks:
        sl, X, Z = CELL.window(x - r, z - r, x + r, z + r)
        blocked[sl] |= np.hypot(X - x, Z - z) < r
    room = blocked.copy()                                     # a heavy tank needs 4 m to each side
    for _ in range(1):
        room[1:] |= room[:-1].copy()
        room[:-1] |= room[1:].copy()
        room[:, 1:] |= room[:, :-1].copy()
        room[:, :-1] |= room[:, 1:].copy()
    seen = reach(plan.STARTS[0], room)
    far = [p for p in plan.IRON + plan.STARTS if not seen[int((p[1] + D / 2) // 2) - 2:int((p[1] + D / 2) // 2) + 3, int((p[0] + W / 2) // 2) - 2:int((p[0] + W / 2) // 2) + 3].any()]
    houses_edge = np.full(FINE.shape, 30, np.float32)
    for h in houses:
        sl, dist = box_window(FINE, h["x"], h["z"], h["w"], h["d"], -h["turn"], 12)
        np.minimum(houses_edge[sl], dist, out=houses_edge[sl])
    layers, packed, tints, rows, cover = paint(info["shore"], info["built"], fine_lanes)
    count = {}
    for i in items:
        count[i[0]] = count.get(i[0], 0) + 1
    print(f"{len(houses)} houses, {sum(count.get(t, 0) for t in TREES)} trees, {len(items)} items, {len(scars)} craters, {len(smokes)} fires, blocked {solid.mean():.1%}")
    print("cut off:", far or "nothing", flush=True)
    sketch().save(kit.ROOT / "Logs/cinder-rencana.png")
    if "preview" in sys.argv:
        sys.exit()

    m = kit.Map("cinderreach", "Cinder Reach", W, D, 20, "none", SEED)
    m.starts, m.iron, m.heights = plan.STARTS, plan.IRON, heights
    m.obstacles, m.splat = runs(solid), layers[..., :8].copy()
    m.blockers = lambda: iter(trunks)
    for p in m.iron:
        assert m.max_slope(*p, 8) < 8, (p, m.max_slope(*p, 8))
    for p in m.starts:
        assert m.max_slope(*p, 24) < 10, (p, m.max_slope(*p, 24))
    folder = kit.MAPS / m.key
    kit.STATE["map"] = m
    print(kit.save(overwrite=True), flush=True)

    def picture(name, array, big=True):
        Image.fromarray(np.ascontiguousarray(array[::-1])).save(folder / name)
        kit.write_meta(folder / name, "PathTest/wadi/SurfaceMask.png.meta", W * 2)

    picture("Splat3.png", layers[..., 8:12])
    picture("Relief.png", packed)
    grass = np.stack([clip(cover["straw"] * .5 + .55 * (layers[..., 2] / 255.)), clip(layers[..., 0] / 255. + layers[..., 1] / 255.), clip(cover["green"]),
                      clip(cover["litter"])], 2)
    picture("Cover.png", (grass[::2, ::2] * 255).astype(np.uint8))
    Image.fromarray(tints[::-1]).save(folder / "Tint.png")
    kit.write_meta(folder / "Tint.png", "PathTest/wadi/SurfaceMask.png.meta", W * 2)
    # Raw maps on a 1 m grid, read by Battlefield.cs. Lanes: distance to the middle of the nearest road, the same with its side,
    # metres along it, half its width. Rows: direction of the furrows and kind of crop.
    near = lines_on(PLOT, 40)
    far = near["edge"] > 30
    lane = np.stack([np.where(far, 32, clip(near["centre"], 0, 32)) / 32, np.where(far, 32, clip(near["centre"] * near["side"], -32, 32)) / 64 + .5,
                     near["along"] / 2048, np.array([half for _, half, _, _ in roads] + [0] * (256 - len(roads)))[near["tag"]] / 16], 2)
    (folder / "Lanes.bytes").write_bytes((lane * 65535).astype("<u2").tobytes())
    (folder / "Rows.bytes").write_bytes(rows[::2, ::2].tobytes())
    (folder / "Scenery.bytes").write_bytes(scenery_bytes())
    for name in ("Lanes.bytes", "Rows.bytes", "Scenery.bytes"):
        kit.write_meta(folder / name, "PathTest/puncak/Flora.bytes.meta")
    data = dict(waterY=WATER, bridges=plan.BRIDGES + plan.FORDS, scars=scars, smokes=[dict(x=round(x, 1), z=round(z, 1), size=round(s, 2)) for x, z, s in smokes],
                river=[dict(x=round(float(x), 2), z=round(float(z), 2), half=round(float(r), 2)) for x, z, r in river_line])
    (folder / "District.json").write_bytes(json.dumps(data, separators=(",", ":")).encode())
    for old in ("Wear.png", "Wear.png.meta"):
        (folder / old).unlink(missing_ok=True)
    path = kit.RES / "RtsUi/Maps.json"
    cat = json.loads(path.read_text(encoding="utf-8"))
    for a in cat["maps"]:
        if a["key"] == m.key:
            a.update(starts=[kit.card(m, p) for p in m.starts[::2] + m.starts[1::2]], iron=[kit.card(m, p) for p in m.iron])
    path.write_bytes((json.dumps(cat, indent=2) + "\n").encode())
    print("saved", flush=True)
