"""Shared helpers of the Cinder Reach generator: noise, splines, distance fields, erosion. Metres, x east, z north."""
import math

import numpy as np
from PIL import Image

W, D = 1536, 1280
SEED = 38143


def clip(a, lo=0., hi=1.):
    return np.clip(a, lo, hi)


def smooth(a):
    a = np.clip(a, 0, 1)
    return a * a * (3 - 2 * a)


def step(a, lo, hi):
    return smooth((a - lo) / (hi - lo))


def noise(period, seed, octaves=3, gain=.5, shape=(D * 2, W * 2)):
    """Smooth random field with mean 0 and deviation 1; period = size of the largest blobs in metres."""
    g = np.random.default_rng(SEED * 7 + seed)
    out, a = np.zeros(shape, np.float32), 1.
    for o in range(octaves):
        p = period / 2 ** o
        size = max(4, round(D / p) + 3), max(4, round(W / p) + 3)
        if size[0] > shape[0] or size[1] > shape[1]:
            v = g.standard_normal(shape, dtype=np.float32)
        else:
            v = np.asarray(Image.fromarray(g.standard_normal(size, dtype=np.float32)).resize(shape[::-1], Image.Resampling.BICUBIC))
        out += a * v
        a *= gain
    out -= out.mean()
    out /= out.std()
    return out


def spline(points, step_m=5.):
    """Catmull-Rom through the points, one sample every step_m."""
    p = np.array(points, float)
    p = np.vstack([2 * p[0] - p[1], p, 2 * p[-1] - p[-2]])
    out = []
    for a, b, c, d in zip(p, p[1:], p[2:], p[3:]):
        n = max(2, int(math.hypot(*(c - b)[:2]) / step_m))
        t = np.linspace(0, 1, n, endpoint=False)[:, None]
        out.append(.5 * (2 * b + (c - a) * t + (2 * a - 5 * b + 4 * c - d) * t ** 2 + (3 * b - a - 3 * c + d) * t ** 3))
    out.append(p[-2][None])
    return np.vstack(out)


class Lattice:
    """Sample positions x0 + i * step, z0 + j * step."""
    def __init__(self, x0, z0, pitch, cols, rows):
        self.x0, self.z0, self.pitch, self.cols, self.rows = x0, z0, pitch, cols, rows
        self.x = (x0 + np.arange(cols, dtype=np.float32) * pitch)[None, :]
        self.z = (z0 + np.arange(rows, dtype=np.float32) * pitch)[:, None]
        self.shape = rows, cols

    def window(self, x0, z0, x1, z1):
        i0, i1 = max(0, math.floor((x0 - self.x0) / self.pitch)), min(self.cols, math.ceil((x1 - self.x0) / self.pitch) + 1)
        j0, j1 = max(0, math.floor((z0 - self.z0) / self.pitch)), min(self.rows, math.ceil((z1 - self.z0) / self.pitch) + 1)
        return (None if i0 >= i1 or j0 >= j1 else np.s_[j0:j1, i0:i1]), self.x[:, i0:i1], self.z[j0:j1]

    def at(self, a, x, z):
        """Bilinear sample of an array on this lattice."""
        c = np.clip((np.asarray(x, float) - self.x0) / self.pitch, 0, self.cols - 1.001)
        r = np.clip((np.asarray(z, float) - self.z0) / self.pitch, 0, self.rows - 1.001)
        i, j = c.astype(int), r.astype(int)
        u, v = c - i, r - j
        return (1 - u) * (1 - v) * a[j, i] + u * (1 - v) * a[j, i + 1] + (1 - u) * v * a[j + 1, i] + u * v * a[j + 1, i + 1]


FINE = Lattice(-W / 2 + .25, -D / 2 + .25, .5, W * 2, D * 2)     # texels of the masks
GRID = Lattice(-W / 2, -D / 2, 2., W // 2 + 1, D // 2 + 1)       # corners of the height map
CELL = Lattice(-W / 2 + 1, -D / 2 + 1, 2., W // 2, D // 2)       # middles of the movement squares


def ribbon(lattice, line, half, reach, state=None, tag=0):
    """Distance field of a line. state: dict(edge, centre, along, side, tag), kept where the new line is nearer (by its edge)."""
    if state is None:
        state = dict(edge=np.full(lattice.shape, 999, np.float32), centre=np.full(lattice.shape, 999, np.float32),
                     along=np.zeros(lattice.shape, np.float32), side=np.zeros(lattice.shape, np.float32),
                     tag=np.full(lattice.shape, 255, np.uint8))
    half = np.broadcast_to(np.asarray(half, float), (len(line),))
    run = np.concatenate([[0], np.cumsum(np.hypot(*np.diff(line[:, :2], axis=0).T))])
    for k in range(len(line) - 1):
        (x0, z0), (x1, z1) = line[k, :2], line[k + 1, :2]
        r = reach + max(half[k], half[k + 1])
        sl, X, Z = lattice.window(min(x0, x1) - r, min(z0, z1) - r, max(x0, x1) + r, max(z0, z1) + r)
        if sl is None:
            continue
        dx, dz = x1 - x0, z1 - z0
        l2 = max(dx * dx + dz * dz, 1e-6)
        t = np.clip(((X - x0) * dx + (Z - z0) * dz) / l2, 0, 1)
        ex, ez = X - x0 - t * dx, Z - z0 - t * dz
        d = np.hypot(ex, ez).astype(np.float32)
        e = d - (half[k] + t * (half[k + 1] - half[k]))
        near = e < state["edge"][sl]
        state["edge"][sl] = np.where(near, e, state["edge"][sl])
        state["centre"][sl] = np.where(near, d, state["centre"][sl])
        state["along"][sl] = np.where(near, run[k] + t * (run[k + 1] - run[k]), state["along"][sl])
        state["side"][sl] = np.where(near, np.sign(dx * ez - dz * ex), state["side"][sl])
        state["tag"][sl] = np.where(near, tag, state["tag"][sl])
    return state


def erode(h, drops=60000, steps=44, seed=5, strength=.32):
    """Droplet erosion on a 2 m grid: rain runs down, cuts gullies and drops its load on the flats."""
    g = np.random.default_rng(SEED + seed)
    h = h.astype(np.float64).copy()
    rows, cols = h.shape
    for _ in range(drops // 3000):
        x, z = g.uniform(1, cols - 3, 3000), g.uniform(1, rows - 3, 3000)
        vx = np.zeros(3000)
        vz = np.zeros(3000)
        load, speed, water = np.zeros(3000), np.ones(3000), np.ones(3000)
        for _ in range(steps):
            i, j = x.astype(int), z.astype(int)
            u, v = x - i, z - j
            a, b, c, d = h[j, i], h[j, i + 1], h[j + 1, i], h[j + 1, i + 1]
            gx, gz = (b - a) * (1 - v) + (d - c) * v, (c - a) * (1 - u) + (d - b) * u
            here = a * (1 - u) * (1 - v) + b * u * (1 - v) + c * (1 - u) * v + d * u * v
            vx, vz = vx * .08 - gx * .92, vz * .08 - gz * .92
            n = np.maximum(np.hypot(vx, vz), 1e-9)
            vx, vz = vx / n, vz / n
            x2, z2 = np.clip(x + vx, 1, cols - 3), np.clip(z + vz, 1, rows - 3)
            p, q = x2.astype(int), z2.astype(int)
            s, t = x2 - p, z2 - q
            there = h[q, p] * (1 - s) * (1 - t) + h[q, p + 1] * s * (1 - t) + h[q + 1, p] * (1 - s) * t + h[q + 1, p + 1] * s * t
            dh = there - here
            room = np.maximum(-dh, .01) * speed * water * 6
            give = np.where((load > room) | (dh > 0), np.where(dh > 0, np.minimum(dh, load), (load - room) * .3),
                            -np.minimum((room - load) * strength, np.maximum(-dh, 0)))
            load -= give
            for jj, ii, w in ((j, i, (1 - u) * (1 - v)), (j, i + 1, u * (1 - v)), (j + 1, i, (1 - u) * v), (j + 1, i + 1, u * v)):
                np.add.at(h, (jj, ii), give * w)
            speed = np.sqrt(np.maximum(speed ** 2 - dh * 4, .01))
            water *= .97
            x, z = x2, z2
    return h.astype(np.float32)


def blur(a, radius):
    """Gaussian-like blur in samples (three box passes)."""
    r = max(1, int(round(radius)))
    for axis in (0, 1) * 3:
        pad = [(0, 0), (0, 0)]
        pad[axis] = (r + 1, r)
        c = np.cumsum(np.pad(a, pad, mode="edge"), axis=axis, dtype=np.float64)
        n = 2 * r + 1
        a = ((c[n:] - c[:-n]) if axis == 0 else (c[:, n:] - c[:, :-n])).astype(np.float32) / n
    return a


def box_window(lattice, x, z, w, d, yaw, margin):
    """Window around a turned rectangle and the distance to its edge (negative inside). yaw: counterclockwise from +x, radians."""
    r = math.hypot(w, d) / 2 + margin
    sl, X, Z = lattice.window(x - r, z - r, x + r, z + r)
    if sl is None:
        return None, None
    c, s = math.cos(yaw), math.sin(yaw)
    u, v = (X - x) * c + (Z - z) * s, -(X - x) * s + (Z - z) * c
    qx, qz = np.abs(u) - w / 2, np.abs(v) - d / 2
    return sl, np.hypot(np.maximum(qx, 0), np.maximum(qz, 0)) + np.minimum(np.maximum(qx, qz), 0)
