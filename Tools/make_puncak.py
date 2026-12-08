"""Generate Puncak Hijau: a 1024 x 1024 m 1v1 strategic green-hill skirmish map.

The layout (terrain, creeks, roads, buildings, land cover) lives in puncak_layout.py.

Features:
  - 1024 x 1024 m (exact multiple of 64 m for Recoil), 2 m gameplay height grid (513 x 513).
  - Exact 180-degree rotational symmetry for fair 1v1 play.
  - Home terraces behind meandering dry creeks with three fords each; a twin-summit central hill
    with a pass for the main road; north and south flank ridges with a saddle pass.
  - Seed-based symmetric iron deposits (--seed, 20 deposits = 10 pairs, validated spacing & slope).
  - No buildings (removed 2026-12-08); BUILDING_PAIRS in puncak_layout.py can bring them back.
  - Procedural grass, dirt and rock textures, SurfaceMask and GreenTerrain.shader for Unity.

Usage:
    python Tools/make_puncak.py --seed 20261207
"""
import argparse
import json
import math
import shutil
import struct
import subprocess
import uuid
from pathlib import Path

import numpy as np
from PIL import Image

from test_recoil_paths import ASSETS, PROJECT, WORK
import puncak_layout as layout
from puncak_layout import AWAL, STARTS, building_instances, smoothstep, sym_noise

KEY = "puncak"
TITLE = "Puncak Hijau"
WIDTH, DEPTH, GRID = 1024, 1024, 2
# Exact 2 m mesh split into 8 x 4 = 32 chunks of 64 x 128 quads = 16,384 tris/chunk (<= 17,000 limit, 0.000 m error).
CHUNK_QUADS_X = 64
CHUNK_QUADS_Z = 128
DEFAULT_SEED = 20261207
BLENDER_EXE = Path(r"C:\Program Files\Blender Foundation\Blender 5.2\blender.exe")
TEMPLATE_META_DIR = ASSETS / "wadi"

GREEN_SHADER = """Shader "RTS/Puncak Green Terrain"
{
    Properties
    {
        _GrassSurface("Grass color and roughness", 2D) = "white" {}
        _DirtSurface("Dirt color and roughness", 2D) = "white" {}
        _RockSurface("Rock color and roughness", 2D) = "white" {}
        [Normal] _GrassNormal("Grass normal", 2D) = "bump" {}
        [Normal] _DirtNormal("Dirt normal", 2D) = "bump" {}
        [Normal] _RockNormal("Rock normal", 2D) = "bump" {}
        _SurfaceMask("Dirt (R), grass variation (G), rock cliff (B)", 2D) = "gray" {}
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Opaque" "Queue" = "Geometry" }
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_GrassSurface); SAMPLER(sampler_GrassSurface);
            TEXTURE2D(_DirtSurface); SAMPLER(sampler_DirtSurface);
            TEXTURE2D(_RockSurface); SAMPLER(sampler_RockSurface);
            TEXTURE2D(_GrassNormal); SAMPLER(sampler_GrassNormal);
            TEXTURE2D(_DirtNormal); SAMPLER(sampler_DirtNormal);
            TEXTURE2D(_RockNormal); SAMPLER(sampler_RockNormal);
            TEXTURE2D(_SurfaceMask); SAMPLER(sampler_SurfaceMask);

            struct Attributes
            {
                float4 positionOS : POSITION;
                half3 normalOS : NORMAL;
                float4 tangentOS : TANGENT;
                float2 uv : TEXCOORD0;
            };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
                half4 tangentWS : TEXCOORD2;
                float2 uv : TEXCOORD3;
                half fog : TEXCOORD4;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                VertexPositionInputs p = GetVertexPositionInputs(input.positionOS.xyz);
                VertexNormalInputs n = GetVertexNormalInputs(input.normalOS, input.tangentOS);
                output.positionCS = p.positionCS;
                output.positionWS = p.positionWS;
                output.normalWS = n.normalWS;
                output.tangentWS = half4(n.tangentWS, input.tangentOS.w * GetOddNegativeScale());
                output.uv = input.uv;
                output.fog = ComputeFogFactor(p.positionCS.z);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float2 world = input.positionWS.xz;
                half3 mask = SAMPLE_TEXTURE2D(_SurfaceMask, sampler_SurfaceMask, input.uv).rgb;

                // Dual-scale rotated sampling eliminates visible tiling from both RTS overview and close zoom.
                float2 rotWorld = float2(world.x * 0.81915 - world.y * 0.57358,
                                         world.x * 0.57358 + world.y * 0.81915);
                half breakup = smoothstep(0.28, 0.72, mask.g);

                float2 grassUV1 = world / 9.5;
                float2 grassUV2 = rotWorld / 15.2 + float2(0.37, 0.19);
                half4 grass = lerp(SAMPLE_TEXTURE2D(_GrassSurface, sampler_GrassSurface, grassUV1),
                                   SAMPLE_TEXTURE2D(_GrassSurface, sampler_GrassSurface, grassUV2), breakup);
                half3 grassN = normalize(lerp(
                    UnpackNormalScale(SAMPLE_TEXTURE2D(_GrassNormal, sampler_GrassNormal, grassUV1), 0.65),
                    UnpackNormalScale(SAMPLE_TEXTURE2D(_GrassNormal, sampler_GrassNormal, grassUV2), 0.65), breakup));

                float2 dirtUV1 = world / 7.2 + float2(0.11, 0.43);
                float2 dirtUV2 = rotWorld / 12.6 + float2(0.51, 0.27);
                half4 dirt = lerp(SAMPLE_TEXTURE2D(_DirtSurface, sampler_DirtSurface, dirtUV1),
                                  SAMPLE_TEXTURE2D(_DirtSurface, sampler_DirtSurface, dirtUV2), breakup);
                half3 dirtN = normalize(lerp(
                    UnpackNormalScale(SAMPLE_TEXTURE2D(_DirtNormal, sampler_DirtNormal, dirtUV1), 0.80),
                    UnpackNormalScale(SAMPLE_TEXTURE2D(_DirtNormal, sampler_DirtNormal, dirtUV2), 0.80), breakup));

                float2 rockUV1 = world / 11.0;
                float2 rockUV2 = rotWorld / 17.5 + float2(0.23, 0.67);
                half4 rock = lerp(SAMPLE_TEXTURE2D(_RockSurface, sampler_RockSurface, rockUV1),
                                  SAMPLE_TEXTURE2D(_RockSurface, sampler_RockSurface, rockUV2), breakup);
                half3 rockN = normalize(lerp(
                    UnpackNormalScale(SAMPLE_TEXTURE2D(_RockNormal, sampler_RockNormal, rockUV1), 0.95),
                    UnpackNormalScale(SAMPLE_TEXTURE2D(_RockNormal, sampler_RockNormal, rockUV2), 0.95), breakup));

                // Blend grass -> dirt roads -> steep cliff rock.
                half dirtW = saturate(mask.r);
                half rockW = saturate(mask.b);
                half3 grassTint = lerp(half3(0.86, 0.91, 0.84), half3(1.10, 1.08, 0.96), mask.g);
                half3 macro = SAMPLE_TEXTURE2D(_GrassSurface, sampler_GrassSurface, world / 58.0 + 0.13).rgb;
                half macroFactor = clamp(0.84 + dot(macro, half3(0.2126, 0.7152, 0.0722)) * 0.72, 0.86, 1.14);

                half3 baseCol = lerp(grass.rgb * grassTint * macroFactor, dirt.rgb * (0.92 + 0.16 * mask.g), dirtW);
                baseCol = lerp(baseCol, rock.rgb * (0.90 + 0.18 * mask.g), rockW);

                half rough = lerp(grass.a, dirt.a, dirtW);
                rough = lerp(rough, rock.a, rockW);

                half3 normalTS = normalize(lerp(lerp(grassN, dirtN, dirtW), rockN, rockW));

                SurfaceData surface = (SurfaceData)0;
                surface.albedo = baseCol;
                surface.smoothness = saturate(1.0 - rough);
                surface.occlusion = 1.0;
                surface.alpha = 1.0;

                InputData scene = (InputData)0;
                half3 bitangent = cross(input.normalWS, input.tangentWS.xyz) * input.tangentWS.w;
                scene.positionWS = input.positionWS;
                scene.normalWS = NormalizeNormalPerPixel(TransformTangentToWorld(normalTS,
                    half3x3(input.tangentWS.xyz, bitangent, input.normalWS)));
                scene.viewDirectionWS = GetWorldSpaceNormalizeViewDir(input.positionWS);
                scene.shadowCoord = TransformWorldToShadowCoord(input.positionWS);
                scene.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.positionCS);
                scene.bakedGI = SampleSH(scene.normalWS);

                half4 result = UniversalFragmentPBR(scene, surface);
                result.rgb = MixFog(result.rgb, input.fog);
                return result;
            }
            ENDHLSL
        }
        UsePass "Universal Render Pipeline/Lit/DepthOnly"
        UsePass "Universal Render Pipeline/Lit/ShadowCaster"
    }
}
"""


def tileable_noise(n, freq, seed):
    """Smooth tileable 2D value noise on an n x n grid with `freq` periods across the tile."""
    rng = np.random.default_rng(seed)
    grid = rng.random((freq, freq), dtype=np.float32)
    coords = np.linspace(0.0, freq, n, endpoint=False, dtype=np.float32)
    i0 = np.floor(coords).astype(np.int32)
    i1 = (i0 + 1) % freq
    f = coords - i0
    f = f * f * (3.0 - 2.0 * f)
    fx = f[None, :]
    fz = f[:, None]
    a = grid[i0[:, None], i0[None, :]] * (1.0 - fx) + grid[i0[:, None], i1[None, :]] * fx
    b = grid[i1[:, None], i0[None, :]] * (1.0 - fx) + grid[i1[:, None], i1[None, :]] * fx
    return (a * (1.0 - fz) + b * fz).astype(np.float32)


def slope_deg_grid(heights):
    gz, gx = np.gradient(heights, GRID, GRID)
    return np.degrees(np.arctan(np.hypot(gx, gz)))


def sample_max_slope(slope_grid, px, pz, radius_m=8.0):
    c0 = max(0, int(math.floor((px - radius_m + WIDTH / 2) / GRID)))
    c1 = min(slope_grid.shape[1] - 1, int(math.ceil((px + radius_m + WIDTH / 2) / GRID)))
    r0 = max(0, int(math.floor((pz - radius_m + DEPTH / 2) / GRID)))
    r1 = min(slope_grid.shape[0] - 1, int(math.ceil((pz + radius_m + DEPTH / 2) / GRID)))
    return float(slope_grid[r0 : r1 + 1, c0 : c1 + 1].max())


def generate_iron_deposits(heights, slope_grid, buildings, seed):
    """Generate 30 symmetric iron deposits (15 pairs) deterministically from --seed."""
    rng = np.random.default_rng(seed)
    chosen = []  # stores (x, z) for side 0; mirror is (-x, -z)

    def clear_of_buildings(px, pz, margin=17.0):
        for b in buildings:
            if abs(px - b["x"]) < b["width"] * 0.5 + margin and abs(pz - b["y"]) < b["depth"] * 0.5 + margin:
                return False
        return True

    def clear_of_terrain_features(px, pz):
        # Keep deposits off road bodies and out of the creek beds.
        body, _ = layout.road_field(np.array([px, -px], np.float32), np.array([pz, -pz], np.float32))
        west, east = layout.creek_field(np.array([px, -px]), np.array([pz, -pz]))
        creek = np.minimum(np.abs(west), np.abs(east))
        return float(body.max()) < 0.05 and float(creek.min()) > 22.0

    def valid(px, pz, allow_near_base=False):
        if abs(px) > WIDTH * 0.5 - 52.0 or abs(pz) > DEPTH * 0.5 - 52.0:
            return False
        # Must stay >= 26 m from its own 180-deg mirror (i.e., >= 13 m from origin)
        if math.hypot(px, pz) < 26.0:
            return False
        # Must not collide with HQ start or engineer spawn
        for sx, sz in STARTS:
            if math.hypot(px - sx, pz - sz) < 38.0:
                return False
        engineers = [(sx + a["insinyur"][0] / 8.0, sz + a["insinyur"][1] / 8.0) for (sx, sz), a in zip(STARTS, AWAL)]
        for ex, ez in engineers:
            if math.hypot(px - ex, pz - ez) < 24.0:
                return False
        if not allow_near_base:
            for sx, sz in STARTS:
                if math.hypot(px - sx, pz - sz) < 115.0:
                    return False
        if not clear_of_buildings(px, pz) or not clear_of_buildings(-px, -pz):
            return False
        if not clear_of_terrain_features(px, pz):
            return False
        # Strictly <= 8.0 deg within 8 m radius (< 10 deg spec, guarantees Recoil TestBuildOrder passes)
        if sample_max_slope(slope_grid, px, pz, 8.0) > 8.0 or sample_max_slope(slope_grid, -px, -pz, 8.0) > 8.0:
            return False
        # Minimum 26 m between all deposits (spec: >= 24 m)
        for ox, oz in chosen:
            if math.hypot(px - ox, pz - oz) < 26.0 or math.hypot(px + ox, pz + oz) < 26.0:
                return False
        return True

    def snap(v):
        # Snap to 2 m grid (16 elmos = Recoil Pos2BuildPos alignment for 4x4 extractor)
        return float(int(round(v / 2.0)) * 2)

    def place_in_annulus(cx, cz, r_min, r_max, a_min, a_max, allow_near_base=False, label="zone"):
        for _ in range(400):
            ang = rng.uniform(a_min, a_max)
            rad = rng.uniform(r_min, r_max)
            px, pz = snap(cx + math.cos(ang) * rad), snap(cz + math.sin(ang) * rad)
            if valid(px, pz, allow_near_base=allow_near_base):
                chosen.append((px, pz))
                return (px, pz)
        raise RuntimeError(f"Could not place iron deposit in {label} for seed {seed}")

    def place_in_box(x0, x1, z0, z1, label="box"):
        for _ in range(400):
            px, pz = snap(rng.uniform(x0, x1)), snap(rng.uniform(z0, z1))
            if valid(px, pz, allow_near_base=False):
                chosen.append((px, pz))
                return (px, pz)
        raise RuntimeError(f"Could not place iron deposit in {label} for seed {seed}")

    sx, sz = STARTS[0]
    # 3 safe deposits on the home terrace, in three sectors so they never clump.
    place_in_annulus(sx, sz, 44.0, 74.0, math.radians(100), math.radians(170), True, "base-N")
    place_in_annulus(sx, sz, 44.0, 74.0, math.radians(190), math.radians(260), True, "base-S")
    place_in_annulus(sx, sz, 46.0, 78.0, math.radians(-60), math.radians(10), True, "base-E")

    # Contested: the central pass and the north-west summit (high-ground reward).
    place_in_annulus(0.0, 0.0, 30.0, 70.0, math.radians(60), math.radians(200), False, "pass")
    place_in_annulus(layout.SUMMIT_PAD[0], layout.SUMMIT_PAD[1], 0.0, 4.0, 0.0, math.tau, False, "summit")
    # Beside the bunker over the middle ford and the relay at the foot of the hill.
    place_in_annulus(-178.0, -82.0, 26.0, 52.0, -math.pi, math.pi, False, "ford-bunker")
    place_in_annulus(-132.0, 40.0, 26.0, 50.0, -math.pi, math.pi, False, "relay")
    # 3 safe deposits around the second west base (2v2; an expansion in 1v1).
    bx, bz = STARTS[2]
    place_in_annulus(bx, bz, 44.0, 74.0, math.radians(60), math.radians(150), True, "base2-N")
    place_in_annulus(bx, bz, 44.0, 74.0, math.radians(170), math.radians(250), True, "base2-W")
    place_in_annulus(bx, bz, 46.0, 78.0, math.radians(-80), math.radians(-10), True, "base2-S")
    # Expansions: north field, south-west hinterland and the north edge past the ridge.
    place_in_box(-200.0, -70.0, 170.0, 290.0, "north-field")
    place_in_box(-455.0, -380.0, -340.0, -200.0, "south-west-hinterland")
    # Outer west strip (user 2026-12-08: the left/right map edges were empty).
    place_in_box(-455.0, -370.0, 390.0, 458.0, "north-west-corner")
    place_in_box(-455.0, -370.0, 40.0, 120.0, "west-edge-middle")
    place_in_box(-455.0, -370.0, -458.0, -390.0, "south-west-corner")

    # Pair each deposit with its exact 180-deg rotational mirror
    deposits = [[px, pz] for px, pz in chosen] + [[-px, -pz] for px, pz in chosen]
    return deposits


def height_to_normal(height_map, strength=2.2):
    """Convert a tileable scalar height map [0..1] into an RGB tangent-space normal map."""
    dx = (np.roll(height_map, -1, axis=1) - np.roll(height_map, 1, axis=1)) * 0.5 * strength
    dy = (np.roll(height_map, -1, axis=0) - np.roll(height_map, 1, axis=0)) * 0.5 * strength
    nx, ny, nz = -dx, -dy, np.ones_like(height_map)
    length = np.sqrt(nx * nx + ny * ny + nz * nz)
    rgb = np.stack([(nx / length) * 0.5 + 0.5, (ny / length) * 0.5 + 0.5, (nz / length) * 0.5 + 0.5], axis=-1)
    return Image.fromarray(np.clip(np.rint(rgb * 255.0), 0, 255).astype(np.uint8), mode="RGB")


def generate_procedural_surfaces(output, seed):
    """Generate 100% original procedural seamless 1024x1024 PBR textures for Grass, Dirt, and Rock."""
    n = 1024

    def fbm(base_seed, freqs_weights):
        acc = np.zeros((n, n), dtype=np.float32)
        total = 0.0
        for idx, (freq, weight) in enumerate(freqs_weights):
            acc += weight * tileable_noise(n, freq, base_seed + idx * 31)
            total += weight
        return acc / total

    # 1. Rich Dark Green Grass (clean daylight readable, not neon, not murky black)
    g_macro = fbm(seed + 1000, [(4, 0.45), (8, 0.35), (16, 0.20)])
    g_tuft = fbm(seed + 1200, [(32, 0.45), (64, 0.35), (128, 0.20)])
    g_blade = fbm(seed + 1400, [(128, 0.45), (256, 0.55)])
    g_dry = smoothstep(0.60, 0.85, fbm(seed + 1600, [(12, 0.6), (32, 0.4)]))
    # Mid-dark olive-meadow green (sRGB ~58..92, 86..122, 46..68) — units pop crisply against it!
    r = 0.24 + 0.10 * g_macro + 0.06 * g_tuft + 0.04 * g_blade + 0.09 * g_dry
    g = 0.36 + 0.11 * g_macro + 0.07 * g_tuft + 0.04 * g_blade + 0.03 * g_dry
    b = 0.18 + 0.06 * g_macro + 0.04 * g_tuft + 0.03 * g_blade + 0.02 * g_dry
    g_rough = np.clip(0.84 - 0.08 * g_blade + 0.06 * g_dry, 0.72, 0.96)
    grass_rgba = np.stack([r, g, b, g_rough], axis=-1)
    Image.fromarray(np.clip(np.rint(grass_rgba * 255.0), 0, 255).astype(np.uint8), mode="RGBA").save(
        output / "GrassSurface.png"
    )
    height_to_normal(0.55 * g_tuft + 0.45 * g_blade, strength=3.4).save(output / "GrassNormal.png")

    # 2. Compacted Warm Earth / Dirt Road
    d_macro = fbm(seed + 2000, [(4, 0.45), (10, 0.35), (20, 0.20)])
    d_gravel = fbm(seed + 2200, [(32, 0.35), (64, 0.35), (128, 0.30)])
    d_pebble = smoothstep(0.68, 0.86, tileable_noise(n, 96, seed + 2400))
    dr = 0.46 + 0.11 * d_macro + 0.07 * d_gravel + 0.06 * d_pebble
    dg = 0.39 + 0.09 * d_macro + 0.06 * d_gravel + 0.05 * d_pebble
    db = 0.29 + 0.07 * d_macro + 0.05 * d_gravel + 0.04 * d_pebble
    d_rough = np.clip(0.88 - 0.10 * d_pebble + 0.05 * (1.0 - d_gravel), 0.74, 0.97)
    dirt_rgba = np.stack([dr, dg, db, d_rough], axis=-1)
    Image.fromarray(np.clip(np.rint(dirt_rgba * 255.0), 0, 255).astype(np.uint8), mode="RGBA").save(
        output / "DirtSurface.png"
    )
    height_to_normal(0.45 * d_gravel + 0.35 * d_pebble + 0.20 * d_macro, strength=4.2).save(output / "DirtNormal.png")

    # 3. Stratified Grey-Warm Cliff Rock
    r_strata_y = np.linspace(0.0, 2.0 * math.pi * 14.0, n, endpoint=False, dtype=np.float32)[:, None]
    r_warp = fbm(seed + 3000, [(4, 0.6), (8, 0.4)])
    strata = 0.5 + 0.5 * np.sin(r_strata_y + 4.5 * r_warp)
    r_cracks = fbm(seed + 3200, [(16, 0.4), (32, 0.35), (64, 0.25)])
    r_grit = fbm(seed + 3400, [(64, 0.5), (128, 0.5)])
    rr = 0.34 + 0.12 * strata + 0.08 * r_cracks + 0.04 * r_grit
    rg = 0.34 + 0.11 * strata + 0.08 * r_cracks + 0.04 * r_grit
    rb = 0.31 + 0.10 * strata + 0.07 * r_cracks + 0.04 * r_grit
    r_rough = np.clip(0.80 - 0.12 * strata + 0.10 * r_cracks, 0.62, 0.94)
    rock_rgba = np.stack([rr, rg, rb, r_rough], axis=-1)
    Image.fromarray(np.clip(np.rint(rock_rgba * 255.0), 0, 255).astype(np.uint8), mode="RGBA").save(
        output / "RockSurface.png"
    )
    height_to_normal(0.50 * strata + 0.35 * r_cracks + 0.15 * r_grit, strength=5.8).save(output / "RockNormal.png")


def copy_meta(template_name, target_path):
    meta = Path(str(target_path) + ".meta")
    if not meta.exists():
        text = (TEMPLATE_META_DIR / template_name).read_text(encoding="utf-8")
        old = next(line for line in text.splitlines() if line.startswith("guid: "))
        meta.write_text(text.replace(old, "guid: " + uuid.uuid4().hex), encoding="utf-8")


def build_surface_mask_and_atlas(heights, buildings, seed, output):
    """Build 2048x2048 SurfaceMask.png + 4096x4096 Ground.jpg + 1200x1200 menu preview."""
    # Compute on 2048 x 2048 grid (top-down north-up image: row 0 = +DEPTH/2, row -1 = -DEPTH/2)
    res = 2048
    xs = np.linspace(-WIDTH / 2, WIDTH / 2, res, dtype=np.float32)[None, :]
    zs = np.linspace(DEPTH / 2, -DEPTH / 2, res, dtype=np.float32)[:, None]

    # Bilinearly sample heights onto the 2048 grid so road/rock masks align identically with the 2 m gameplay grid.
    fx = (xs + WIDTH / 2) / GRID
    fz = (zs + DEPTH / 2) / GRID
    c0 = np.clip(np.floor(fx).astype(np.int32), 0, heights.shape[1] - 2)
    r0 = np.clip(np.floor(fz).astype(np.int32), 0, heights.shape[0] - 2)
    tx, tz = fx - c0, fz - r0
    h_hi = (
        heights[r0, c0] * (1.0 - tx) * (1.0 - tz)
        + heights[r0, c0 + 1] * tx * (1.0 - tz)
        + heights[r0 + 1, c0] * (1.0 - tx) * tz
        + heights[r0 + 1, c0 + 1] * tx * tz
    )

    step_hi = WIDTH / (res - 1)
    dz_hi, dx_hi = np.gradient(h_hi, -step_hi, step_hi)
    cover = layout.land_cover(np.broadcast_to(xs, h_hi.shape), np.broadcast_to(zs, h_hi.shape), heights, seed, buildings)
    rock = cover["rock"]
    road = np.clip(np.maximum.reduce([cover["road"], 0.85 * cover["sand"], 0.6 * cover["gravel"],
                                      0.45 * cover["shoulder"]]), 0, 1)
    grass_var = np.clip(0.55 * cover["dry"] + 0.25 * sym_noise(xs, zs, 28.0, seed + 229) + 0.2 * (1 - cover["wet"]), 0, 1)

    # Note: Unity UV (0,0) is bottom-left (-WIDTH/2, -DEPTH/2) and PNG row 0 is top (v=1 -> +DEPTH/2).
    # Our zs goes from +DEPTH/2 (row 0) down to -DEPTH/2 (row -1), matching Unity Texture2D UV layout!
    mask_rgb = np.stack([road, grass_var, rock], axis=-1)
    Image.fromarray(np.clip(np.rint(mask_rgb * 255.0), 0, 255).astype(np.uint8), mode="RGB").save(
        output / "SurfaceMask.png"
    )
    copy_meta("SurfaceMask.png.meta", output / "SurfaceMask.png")

    # Bake top-down 4096x4096 Ground.jpg for Recoil compilation & minimap preview.
    def layer(col, w, rgb):
        return col * (1.0 - w[..., None]) + np.array(rgb, np.float32) * w[..., None]

    col = np.array([58.0, 92.0, 42.0], np.float32) * (0.86 + 0.26 * grass_var[..., None])
    col = layer(col, cover["dry"] * 0.6, [104.0, 112.0, 60.0])
    col = layer(col, cover["forest"] * 0.8, [34.0, 58.0, 30.0])
    col = layer(col, cover["gravel"], [138.0, 130.0, 112.0])
    col = layer(col, cover["sand"], [184.0, 168.0, 130.0])
    col = layer(col, cover["road"], [128.0, 104.0, 76.0])
    col = layer(col, rock, [112.0, 110.0, 102.0])
    # Directional sunlight relief shading from NW/top-left for crisp readability on minimap
    relief = np.clip((-dx_hi * 0.72 + dz_hi * 0.58) * 95.0, -34.0, 34.0)
    col += relief[..., None]
    # Subtle building roof footprints on the minimap/atlas so tactical cover reads on the map chart!
    for b in buildings:
        bx, bz, bw, bd = b["x"], b["y"], b["width"], b["depth"]
        inside = (np.abs(xs - bx) <= bw * 0.5) & (np.abs(zs - bz) <= bd * 0.5)
        col[inside] = np.array([92.0, 96.0, 94.0], np.float32)

    atlas_img = Image.fromarray(np.clip(np.rint(col), 0, 255).astype(np.uint8), mode="RGB")
    atlas_4k = atlas_img.resize((4096, 4096), Image.Resampling.LANCZOS)
    atlas_4k.save(output / "Ground.jpg", quality=93, subsampling=0)
    atlas_img.resize((1200, 1200), Image.Resampling.LANCZOS).save(
        PROJECT / f"Assets/Resources/RtsUi/Maps/{KEY}.jpg", quality=92
    )


def write_chunked_terrain_and_buildings(path, heights, buildings_bytes_path):
    """Write 32 exact 2 m terrain chunks (16,384 tris each, <= 17k) + Blender building meshes."""
    rows, cols = heights.shape
    gz, gx = np.gradient(heights, GRID, GRID)
    normals = np.stack([-gx, np.ones_like(heights), -gz], axis=-1)
    normals /= np.linalg.norm(normals, axis=-1, keepdims=True)

    xs_all = np.arange(cols, dtype=np.float32) * GRID - WIDTH / 2.0
    zs_all = np.arange(rows, dtype=np.float32) * GRID - DEPTH / 2.0

    # Read pre-built building entries from background Blender export (none when the map has no buildings)
    b_count, b_payload = 0, b""
    if buildings_bytes_path is not None:
        b_raw = buildings_bytes_path.read_bytes()
        b_count, = struct.unpack_from("<I", b_raw, 0)
        b_payload = b_raw[4:]

    nx_chunks = (cols - 1) // CHUNK_QUADS_X
    nz_chunks = (rows - 1) // CHUNK_QUADS_Z
    total_chunks = nx_chunks * nz_chunks
    assert (cols - 1) % CHUNK_QUADS_X == 0 and (rows - 1) % CHUNK_QUADS_Z == 0

    chunk_tris = 2 * CHUNK_QUADS_X * CHUNK_QUADS_Z
    assert chunk_tris <= 17000, f"Chunk has {chunk_tris} tris > 17000"

    with path.open("wb") as stream:
        stream.write(struct.pack("<I", total_chunks + b_count))
        for cz in range(nz_chunks):
            r0 = cz * CHUNK_QUADS_Z
            r1 = r0 + CHUNK_QUADS_Z + 1
            for cx in range(nx_chunks):
                c0 = cx * CHUNK_QUADS_X
                c1 = c0 + CHUNK_QUADS_X + 1
                sub_h = heights[r0:r1, c0:c1]
                sub_n = normals[r0:r1, c0:c1]
                X, Z = np.meshgrid(xs_all[c0:c1], zs_all[r0:r1])
                records = np.stack(
                    [
                        X,
                        sub_h,
                        Z,
                        sub_n[..., 0],
                        sub_n[..., 1],
                        sub_n[..., 2],
                        X / WIDTH + 0.5,
                        Z / DEPTH + 0.5,
                    ],
                    axis=-1,
                ).astype("<f4")
                sr, sc = sub_h.shape
                a = (np.arange(sr - 1)[:, None] * sc + np.arange(sc - 1)).ravel()
                b = a + sc
                # Same SW-to-NE diagonal split and winding as GalanganPathTest.HeightAt & make_pasir.py
                indices = np.stack([a, b + 1, a + 1, a, b, b + 1], axis=-1).astype("<u4")
                label = f"Medan Puncak {cx}_{cz}".encode("utf-8")
                stream.write(struct.pack("<I", len(label)) + label)
                stream.write(struct.pack("<5f2I", 1.0, 1.0, 1.0, 0.0, 0.14, sr * sc, indices.size))
                stream.write(records.tobytes())
                stream.write(indices.tobytes())
        stream.write(b_payload)

    return total_chunks, chunk_tris


def update_catalog(iron):
    catalog_path = PROJECT / "Assets/Resources/RtsUi/Maps.json"
    catalog = json.loads(catalog_path.read_text(encoding="utf-8-sig"))
    entry = {
        "key": KEY,
        "title": TITLE,
        "aspect": WIDTH / DEPTH,
        "widthMeters": WIDTH,
        "heightMeters": DEPTH,
        "starts": [
            {"x": round((sx + WIDTH / 2) / WIDTH, 6), "y": round(0.5 - sz / DEPTH, 6)}
            for sx, sz in (STARTS[i] for i in (0, 2, 1, 3))
        ],
        "iron": [
            {"x": round((ix + WIDTH / 2) / WIDTH, 6), "y": round(0.5 - iz / DEPTH, 6)}
            for ix, iz in iron
        ],
    }
    catalog["maps"] = [m for m in catalog["maps"] if m["key"] != KEY] + [entry]
    catalog_path.write_text(json.dumps(catalog, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--seed", type=int, default=DEFAULT_SEED)
    args = parser.parse_args()

    output = ASSETS / KEY
    output.mkdir(parents=True, exist_ok=True)
    WORK.mkdir(parents=True, exist_ok=True)

    X, Z, heights, buildings = layout.heights_grid(args.seed)

    # Verify exact 180-deg symmetry of heightfield
    sym_err = float(np.max(np.abs(heights - heights[::-1, ::-1])))
    assert sym_err < 1e-3, f"Heightfield asymmetry: {sym_err}"

    slopes = slope_deg_grid(heights)
    # Measure max slope on the 3 main corridors/ramps vs intentional cliffs
    road_w, _ = layout.road_field(X, Z)
    road_slope_max = float(slopes[road_w > 0.55].max())
    hill_track = np.zeros_like(road_w)
    for poly in (layout.ROAD_HILL, layout.rotate(layout.ROAD_HILL)):
        hill_track = np.maximum(hill_track, 1 - smoothstep(2.0, 4.0, layout.polyline_distance(X, Z, [poly])))
    ramp_slope_max = float(slopes[hill_track > 0.5].max())
    cliff_slope_max = float(slopes.max())

    iron = generate_iron_deposits(heights, slopes, buildings, args.seed)
    # Verify deposit constraints
    min_pair_dist = min(
        math.hypot(a[0] - b[0], a[1] - b[1])
        for i, a in enumerate(iron)
        for b in iron[i + 1 :]
    )
    max_deposit_slope = max(sample_max_slope(slopes, ix, iz, 8.0) for ix, iz in iron)
    assert len(iron) == 30 and min_pair_dist >= 24.0 and max_deposit_slope <= 10.0

    # Generate procedural PBR surface textures + shader + metas
    generate_procedural_surfaces(output, args.seed)
    for base in ("Grass", "Dirt", "Rock"):
        copy_meta("SandSurface.png.meta", output / f"{base}Surface.png")
        copy_meta("SandNormal.png.meta", output / f"{base}Normal.png")
    (output / "GreenTerrain.shader").write_text(GREEN_SHADER, encoding="utf-8")
    copy_meta("WadiTerrain.shader.meta", output / "GreenTerrain.shader")

    build_surface_mask_and_atlas(heights, buildings, args.seed, output)

    building_report, b_bytes_path = [], None
    if buildings:
        # Model original buildings via fresh background Blender 5.2 instance (never touches live Blender UI)
        spec_path = WORK / "puncak-buildings-spec.json"
        b_bytes_path = WORK / "puncak-buildings.bytes"
        b_report_path = WORK / "puncak-buildings-report.json"
        spec_path.write_text(json.dumps({"seed": args.seed, "buildings": buildings}, indent=2), encoding="utf-8")
        cmd = [
            str(BLENDER_EXE),
            "-b",
            "--factory-startup",
            "--python",
            str(PROJECT / "Tools/build_puncak_buildings.py"),
            "--",
            str(spec_path),
            str(b_bytes_path),
            str(b_report_path),
        ]
        proc = subprocess.run(cmd, capture_output=True, text=True, timeout=180)
        if proc.returncode != 0:
            raise RuntimeError(f"Blender building export failed:\n{proc.stdout}\n{proc.stderr}")
        building_report = json.loads(b_report_path.read_text(encoding="utf-8"))

    # Write chunked terrain + buildings into Terrain.bytes
    chunks, tris_per_chunk = write_chunked_terrain_and_buildings(output / "Terrain.bytes", heights, b_bytes_path)

    # Write Map.json (exact format read by Unity GalanganPathTest and Recoil prepare_recoil_live/compile_map)
    blockers = [
        {"name": b["name"], "x": b["x"], "y": b["y"], "width": b["width"], "depth": b["depth"]}
        for b in buildings
    ]
    config = {
        "width": WIDTH,
        "depth": DEPTH,
        "grid": GRID,
        "seed": args.seed,
        "hasGate": False,
        "scannedSurface": True,
        "title": TITLE,
        "starts": STARTS,
        "awal": AWAL,
        "iron": iron,
        "blockers": blockers,
        "trees": [],
        "heights": heights.ravel().round(4).tolist(),
    }
    (output / "Map.json").write_text(json.dumps(config, separators=(",", ":")), encoding="utf-8")
    update_catalog(iron)

    summary = {
        "key": KEY,
        "title": TITLE,
        "seed": args.seed,
        "size_m": [WIDTH, DEPTH],
        "grid_m": GRID,
        "height_min_m": round(float(heights.min()), 2),
        "height_max_m": round(float(heights.max()), 2),
        "symmetry_max_diff_m": round(sym_err, 6),
        "max_slope_roads_deg": round(road_slope_max, 2),
        "max_slope_ramps_deg": round(ramp_slope_max, 2),
        "max_slope_cliffs_deg": round(cliff_slope_max, 2),
        "iron_total": len(iron),
        "iron_per_side": len(iron) // 2,
        "iron_min_distance_m": round(min_pair_dist, 2),
        "iron_max_local_slope_deg": round(max_deposit_slope, 2),
        "terrain_chunks": chunks,
        "terrain_tris_per_chunk": tris_per_chunk,
        "terrain_tris_total": chunks * tris_per_chunk,
        "buildings": building_report,
    }
    (WORK / "puncak-summary.json").write_text(json.dumps(summary, indent=2), encoding="utf-8")
    print(json.dumps(summary, indent=2))


if __name__ == "__main__":
    main()
