"""Faction 1 grey camo for vehicles and robots (user 2026-12-15: "cukup kendaraan dan robot").

Every F1 camo generator uses the same stripe ramp (sand / green / brown). This recolours a finished tex1 in place
of the original painting: texels whose colour matches the ramp are moved to the matching point of the grey ramp
(the one approved on Rocket Artillery T2), with their shading kept; other paint (detail parts) is darkened a
little. Team colour (tex1 alpha) and emissive (tex2 red) texels are never touched. Infantry keep their colours.

    python Tools/kamuflase_abu_f1.py <tex1.png> <tex2.png> <out.png>
"""
import sys

import numpy as np
from PIL import Image

STEMS = ("tank-ringan", "medium-tank", "medium-tank-destroyer", "heavy-tank", "riot-tank", "artileri-ringan",
         "medium-artileri", "pengintai", "tank-mbt-t2-f1", "robot-infanteri", "robot-insinyur", "robot-roket",
         "robot-anti-swarm", "robot-skirmisher", "robot-artileri", "robot-penyerbu", "robot-raider",
         "robot-assault-t2-f1")
GREEN = [(0,"98896a"),(.042,"9c8e70"),(.077,"4e5d4d"),(.24,"46564a"),(.415,"4d5e4b"),(.449,"9b8c6d"),
         (.529,"9c8d6d"),(.565,"76544a"),(.77,"684a42"),(.915,"76554a"),(.951,"9d8d6f"),(1,"98896a")]
GREY = [(0,"b9bbb8"),(.042,"bbbdba"),(.077,"80858a"),(.24,"7b8085"),(.415,"81868b"),(.449,"babcb9"),
        (.529,"bcbebb"),(.565,"8e9296"),(.77,"868a8e"),(.915,"8e9296"),(.951,"bbbdba"),(1,"b9bbb8")]
DETAIL_DARKEN = .82
LUMA = np.array((.213, .715, .072), np.float32)


def ramp(stops, phase):
    colors = np.array([[int(c[i:i+2], 16) for i in (0, 2, 4)] for _, c in stops], np.float32)
    return np.column_stack([np.interp(phase, [p for p, _ in stops], colors[:, i]) for i in range(3)])


PHASE = np.linspace(0, 1, 512)
SRC, DST = ramp(GREEN, PHASE), ramp(GREY, PHASE)
SRC_CHROMA = SRC / (SRC @ LUMA)[:, None]


_LUT = None


def lookup():
    """Nearest ramp point and chroma distance for every 6-bit-per-channel colour (cached)."""
    global _LUT
    if _LUT is None:
        q = np.arange(64, dtype=np.float32) * 4 + 2
        rgb = np.stack(np.meshgrid(q, q, q, indexing="ij"), -1).reshape(-1, 3)
        chroma = rgb / (rgb @ LUMA)[:, None]
        best = np.empty(len(rgb), np.int32)
        dist = np.empty(len(rgb), np.float32)
        for i in range(0, len(rgb), 1 << 14):
            d = ((chroma[i:i + (1 << 14), None, :] - SRC_CHROMA[None]) ** 2).sum(2)
            best[i:i + (1 << 14)] = d.argmin(1)
            dist[i:i + (1 << 14)] = np.sqrt(d.min(1))
        _LUT = best, dist
    return _LUT


def recolor(tex1, tex2, tolerance=.075):
    """Return (new tex1, camo texel count, darkened texel count)."""
    out = tex1.copy()
    if tex2.shape[:2] != tex1.shape[:2]:
        tex2 = np.asarray(Image.fromarray(tex2).resize(tex1.shape[1::-1], Image.NEAREST))
    keep = (tex1[..., 3] > 127) | (tex2[..., 0] > 127)
    rgb = tex1[..., :3].astype(np.float32)
    luma = rgb @ LUMA
    free = ~keep & (luma > 3)
    pix = rgb[free]
    lum = luma[free]
    best_lut, dist_lut = lookup()
    key = tex1[..., :3][free].astype(np.int32) >> 2
    key = (key[:, 0] << 12) | (key[:, 1] << 6) | key[:, 2]
    best, dist = best_lut[key], dist_lut[key]
    # Very dark texels carry noisy chroma: count them as camo only when they sit close to the ramp.
    camo = (dist < tolerance) & (lum > 18)
    scale = lum / (SRC[best] @ LUMA)
    new = np.where(camo[:, None], DST[best] * scale[:, None], pix * DETAIL_DARKEN)
    out[..., :3][free] = np.clip(np.rint(new), 0, 255).astype(np.uint8)
    return out, int(camo.sum()), int((~camo).sum())


if __name__ == "__main__":
    t1 = np.asarray(Image.open(sys.argv[1]).convert("RGBA"))
    t2 = np.asarray(Image.open(sys.argv[2]).convert("RGBA"))
    result, camo, dark = recolor(t1, t2)
    Image.fromarray(result).save(sys.argv[3])
    print(f"camo {camo}, darkened {dark}")
