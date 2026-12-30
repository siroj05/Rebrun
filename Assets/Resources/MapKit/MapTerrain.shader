Shader "RTS/Map Terrain"
{
    // Generic map-editor ground: 8 kit layers (Tools/kit_peta.py) mixed by two RGBA splat maps.
    // Splat1 = layers 0-3, Splat2 = layers 4-7. Each layer: colour photo, OpenGL normal map,
    // P = (tile size m, angle deg, normal strength, triplanar), T = (linear tint rgb, smoothness).
    Properties
    {
        _Splat1("Splat layers 0-3", 2D) = "red" {}
        _Splat2("Splat layers 4-7", 2D) = "black" {}
        _L0("L0", 2D) = "white" {}
        [Normal] _L0N("L0 normal", 2D) = "bump" {}
        _L1("L1", 2D) = "white" {}
        [Normal] _L1N("L1 normal", 2D) = "bump" {}
        _L2("L2", 2D) = "white" {}
        [Normal] _L2N("L2 normal", 2D) = "bump" {}
        _L3("L3", 2D) = "white" {}
        [Normal] _L3N("L3 normal", 2D) = "bump" {}
        _L4("L4", 2D) = "white" {}
        [Normal] _L4N("L4 normal", 2D) = "bump" {}
        _L5("L5", 2D) = "white" {}
        [Normal] _L5N("L5 normal", 2D) = "bump" {}
        _L6("L6", 2D) = "white" {}
        [Normal] _L6N("L6 normal", 2D) = "bump" {}
        _L7("L7", 2D) = "white" {}
        [Normal] _L7N("L7 normal", 2D) = "bump" {}
        _L0P("L0 params", Vector) = (4, 0, 1, 0)
        _L0T("L0 tint", Vector) = (1, 1, 1, 0.1)
        _L1P("L1 params", Vector) = (4, 0, 1, 0)
        _L1T("L1 tint", Vector) = (1, 1, 1, 0.1)
        _L2P("L2 params", Vector) = (4, 0, 1, 0)
        _L2T("L2 tint", Vector) = (1, 1, 1, 0.1)
        _L3P("L3 params", Vector) = (4, 0, 1, 0)
        _L3T("L3 tint", Vector) = (1, 1, 1, 0.1)
        _L4P("L4 params", Vector) = (4, 0, 1, 0)
        _L4T("L4 tint", Vector) = (1, 1, 1, 0.1)
        _L5P("L5 params", Vector) = (4, 0, 1, 0)
        _L5T("L5 tint", Vector) = (1, 1, 1, 0.1)
        _L6P("L6 params", Vector) = (4, 0, 1, 1)
        _L6T("L6 tint", Vector) = (1, 1, 1, 0.1)
        _L7P("L7 params", Vector) = (4, 0, 1, 0)
        _L7T("L7 tint", Vector) = (1, 1, 1, 0.1)
        // x: auto cliff layer on/off, y: layer index, z/w: up.y where it starts / is complete.
        _SunderingSand("Sundering Pass sand", Float) = 0
        _Cliff("Auto cliff", Vector) = (1, 6, 0.93, 0.85)
        // Editor overlays. _Slope: x on, y cos(limit). _Brush: x, z, radius, on.
        _Slope("Slope overlay", Vector) = (0, 0.8829, 0, 0)
        _Brush("Brush", Vector) = (0, 0, 10, 0)
        _BrushColor("Brush colour", Color) = (1, 0.85, 0.3, 1)
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Opaque" "Queue" = "Geometry" }
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _LIGHT_COOKIES
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            // Unity 6.6 leaves unity_LightData.z at 0 for shaders outside the SRP Batcher, so GetMainLight()
            // returns the sun with distanceAttenuation 0 and the ground only gets ambient light. Same
            // result as UniversalFragmentPBR (no metallic, no emission) with the sun switched back on.
            // Fog of war of the Faction II match (globals; off unless _FogOfWarOn is 1): brightness per
            // map cell, 1 in sight, darker under radar only and unseen. Same look as the v3 / BAR LOS view.
            TEXTURE2D(_FogOfWar); SAMPLER(sampler_FogOfWar);
            float4 _FogOfWarRect; // south-west corner x, z and 1 / width, 1 / depth of the grid (m)
            float _FogOfWarOn;

            // Permanent battle scars (ScarMap.cs; globals, off unless _ScarOn is 1): one map-wide texture,
            // R soot, G crater depth, B churned soil, A rim height. The crater is a height field on top of the
            // terrain: bent normals, the sun's shadow marched across the bowl, a raised rim, and sand / clod
            // speckles drawn per pixel in world space (sharp even close up). Never fades.
            TEXTURE2D(_ScarMap); SAMPLER(sampler_ScarMap);
            float4 _ScarRect; // south-west corner x, z and 1 / width, 1 / depth of the map (m)
            float4 _ScarStep; // one texel in uv (x, z) and in metres (x, z)
            float _ScarOn;

            float ScarHeight(float2 uv)
            {
                half4 s = SAMPLE_TEXTURE2D_LOD(_ScarMap, sampler_ScarMap, uv, 0);
                return s.a * .3 - s.g * 1.1;
            }

            float ScarHash(float2 p)
            {
                p = frac(p * float2(233.34, 851.73));
                p += dot(p, p + 23.45);
                return frac(p.x * p.y);
            }

            // Returns the sun visibility inside craters (1 = lit).
            half ApplyScars(inout InputData inputData, inout SurfaceData surface)
            {
                if (_ScarOn < 0.5) return 1;
                float2 uv = (inputData.positionWS.xz - _ScarRect.xy) * _ScarRect.zw;
                half4 s = SAMPLE_TEXTURE2D_LOD(_ScarMap, sampler_ScarMap, uv, 0);
                if (s.r + s.g + s.b + s.a < .004) return 1;
                float h0 = s.a * .3 - s.g * 1.1;
                float hx = ScarHeight(uv + float2(_ScarStep.x, 0));
                float hz = ScarHeight(uv + float2(0, _ScarStep.y));
                float3 bend = float3(-(hx - h0) / _ScarStep.z, 0, -(hz - h0) / _ScarStep.w);
                inputData.normalWS = normalize(inputData.normalWS + bend * 1.4);

                // Sun shadow across the bowl: march 12 steps of 0.18 m toward the sun over the height field.
                half lit = 1;
                float3 toSun = _MainLightPosition.xyz;
                float flat = max(length(toSun.xz), 1e-3);
                if (s.g > .01 && flat > .01)
                {
                    float2 stepUV = toSun.xz / flat * .18 * _ScarRect.zw;
                    float rise = toSun.y / flat * .18;
                    [unroll] for (int i = 1; i <= 12; i++)
                    {
                        float over = ScarHeight(uv + stepUV * i) - (h0 + rise * i);
                        lit = min(lit, saturate(1 - over * 9));
                    }
                }

                // Soot, churned soil, darker floor.
                half3 soil = half3(.13h, .085h, .05h);
                surface.albedo = lerp(surface.albedo, soil * (.8h + .5h * s.a), s.b * .8h);
                surface.albedo *= lerp(1.0h, .08h, s.r * (1 - .55h * s.a));
                surface.albedo *= 1 - s.g * .3h;

                // Speckles: pale sand and dust dots plus dark clods, densest on the rim, sparse farther out.
                float2 p = inputData.positionWS.xz;
                half thrown = saturate(s.a * 1.8h + s.b * .45h) * (1 - saturate(s.g * 2.5h));
                half sand = 0, clod = 0;
                [unroll] for (int k = 0; k < 2; k++)
                {
                    float scale = k == 0 ? 7 : 15;
                    float2 c = p * scale + k * 17.3;
                    float2 id = floor(c), f = frac(c) - .5;
                    float r = ScarHash(id), r2 = ScarHash(id + 41.7);
                    float2 off = (float2(r, r2) - .5) * .5;
                    float size = .14 + .2 * ScarHash(id + 7.1);
                    half dotMask = smoothstep(size, size * .55, length(f - off)) * step(1 - thrown * (k == 0 ? .55 : .8), r);
                    if (r2 > .62) clod = max(clod, dotMask); else sand = max(sand, dotMask);
                }
                // Fine dust haze over the rim.
                surface.albedo = lerp(surface.albedo, half3(.30h, .25h, .17h), thrown * .22h * (1 - s.r * .6h));
                surface.albedo = lerp(surface.albedo, half3(.36h, .30h, .20h), sand * .85h);
                surface.albedo = lerp(surface.albedo, half3(.035h, .025h, .018h), clod * .9h);
                surface.smoothness *= 1 - .7h * max(s.r, thrown);
                surface.occlusion *= (1 - s.g * .45h) * (1 - clod * .3h);
                return lit;
            }

            #include "Assets/Resources/CombatFx/GroundFlash.hlsl"

            half4 TerrainPBR(InputData inputData, SurfaceData surface)
            {
                half scarLight = ApplyScars(inputData, surface);
                BRDFData brdf;
                half alpha = 1;
                InitializeBRDFData(surface.albedo, 0, half3(0, 0, 0), surface.smoothness, alpha, brdf);
                Light sun = GetMainLight(inputData.shadowCoord, inputData.positionWS, half4(1, 1, 1, 1));
                sun.distanceAttenuation = 1;
                sun.shadowAttenuation *= scarLight;
                MixRealtimeAndBakedGI(sun, inputData.normalWS, inputData.bakedGI);
                half3 color = GlobalIllumination(brdf, inputData.bakedGI, surface.occlusion, inputData.positionWS,
                                                 inputData.normalWS, inputData.viewDirectionWS);
                color += LightingPhysicallyBased(brdf, sun, inputData.normalWS, inputData.viewDirectionWS);
                color += GroundFlash(inputData.positionWS, inputData.normalWS, surface.albedo);
                if (_FogOfWarOn > 0.5)
                {
                    float2 fogUV = (inputData.positionWS.xz - _FogOfWarRect.xy) * _FogOfWarRect.zw;
                    half veil = SAMPLE_TEXTURE2D_LOD(_FogOfWar, sampler_FogOfWar, fogUV, 0).r;
                    // Out of sight: darker, and a third of the colour is gone (the same in Battlefield.hlsl).
                    half grey = dot(color, half3(.30, .59, .11));
                    color = lerp(color, grey * half3(.93, .98, 1.07), saturate((1 - veil) * 3) * .32) * veil;
                }
                return half4(color, 1);
            }

            TEXTURE2D(_Splat1); TEXTURE2D(_Splat2);
            TEXTURE2D(_L0); TEXTURE2D(_L0N); TEXTURE2D(_L1); TEXTURE2D(_L1N);
            TEXTURE2D(_L2); TEXTURE2D(_L2N); TEXTURE2D(_L3); TEXTURE2D(_L3N);
            TEXTURE2D(_L4); TEXTURE2D(_L4N); TEXTURE2D(_L5); TEXTURE2D(_L5N);
            TEXTURE2D(_L6); TEXTURE2D(_L6N); TEXTURE2D(_L7); TEXTURE2D(_L7N);
            SAMPLER(sampler_linear_repeat);
            SAMPLER(sampler_linear_clamp);
            float4 _L0P, _L1P, _L2P, _L3P, _L4P, _L5P, _L6P, _L7P;
            float4 _L0T, _L1T, _L2T, _L3T, _L4T, _L5T, _L6T, _L7T;
            // Layer target colour (linear) and photo contrast around it (1 = photo as is).
            float4 _L0C, _L1C, _L2C, _L3C, _L4C, _L5C, _L6C, _L7C;
            float _SunderingSand;
            float4 _Cliff, _Slope, _Brush, _BrushColor;

            struct Attributes { float4 positionOS : POSITION; half3 normalOS : NORMAL; float2 uv : TEXCOORD0; };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
                float2 uv : TEXCOORD2;
                half fog : TEXCOORD3;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                VertexPositionInputs p = GetVertexPositionInputs(input.positionOS.xyz);
                output.positionCS = p.positionCS;
                output.positionWS = p.positionWS;
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.uv = input.uv;
                output.fog = ComputeFogFactor(p.positionCS.z);
                return output;
            }

            float2 Hash2(float2 p)
            {
                p = float2(dot(p, float2(127.1, 311.7)), dot(p, float2(269.5, 183.3)));
                return frac(sin(p) * 43758.5453) * 2.0 - 1.0;
            }
            float Gradient(float2 p)
            {
                float2 i = floor(p), f = frac(p);
                float2 u = f * f * (3.0 - 2.0 * f);
                float a = dot(Hash2(i), f), b = dot(Hash2(i + float2(1, 0)), f - float2(1, 0));
                float c = dot(Hash2(i + float2(0, 1)), f - float2(0, 1)), d = dot(Hash2(i + 1), f - 1);
                return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
            }
            float Noise(float2 world, float scale)
            {
                float2 p = world * scale;
                float n = Gradient(p) + 0.5 * Gradient(p * 2.03 + 17.1) + 0.25 * Gradient(p * 4.11 + 41.7)
                        + 0.125 * Gradient(p * 8.07 + 7.3);
                return saturate(0.5 + 0.62 * n);
            }
            float Ramp(float v, float a, float b) { return smoothstep(a, b, v); }
            float RampDown(float v, float a, float b) { float t = saturate((v - a) / (b - a)); return t * t * (3 - 2 * t); }

            float2 Tile(float2 world, float size, float degrees)
            {
                float s, c;
                sincos(radians(degrees), s, c);
                float2 q = world / size;
                return float2(c * q.x - s * q.y, s * q.x + c * q.y) + float2(0.18, 0.36);
            }

            // Tile() is linear in the world position, so its screen derivatives follow from ddx/ddy of the
            // position. Sampling with explicit gradients keeps texture reads legal inside [branch].
            float2 TileGrad(float2 d, float size, float degrees)
            {
                float s, c;
                sincos(radians(degrees), s, c);
                float2 q = d / size;
                return float2(c * q.x - s * q.y, s * q.x + c * q.y);
            }
            #define SAMPLE_TILE(tex, smp, plane, dx, dy, size, degrees)                 SAMPLE_TEXTURE2D_GRAD(tex, smp, Tile(plane, size, degrees), TileGrad(dx, size, degrees), TileGrad(dy, size, degrees))

            // Offsets are keyed to the vertices of a triangular grid. Neighbouring triangles
            // share offsets at the edge, and the same samples drive both albedo and normals.
            void SunderingSediment(TEXTURE2D_PARAM(col, smp), TEXTURE2D(nor), float4 prm,
                                   float2 world, float2 dx, float2 dy, out half3 color, out half3 normal)
            {
                float2 uv = Tile(world, prm.x, prm.y);
                float2 gx = TileGrad(dx, prm.x, prm.y);
                float2 gy = TileGrad(dy, prm.x, prm.y);
                float2 st = float2(uv.x - uv.y * 0.57735027, uv.y * 1.15470054);
                float2 cell = floor(st), f = frac(st);
                float z = 1.0 - f.x - f.y;
                float2 corner = cell + (z < 0 ? 1.0 : 0.0);
                float3 w = z < 0 ? float3(-z, 1 - f.y, 1 - f.x) : float3(z, f.x, f.y);
                w *= w;
                w /= dot(w, float3(1, 1, 1));
                float2 a = uv + Hash2(corner);
                float2 b = uv + Hash2(cell + float2(1, 0));
                float2 c = uv + Hash2(cell + float2(0, 1));
                color = SAMPLE_TEXTURE2D_GRAD(col, smp, a, gx, gy).rgb * w.x
                      + SAMPLE_TEXTURE2D_GRAD(col, smp, b, gx, gy).rgb * w.y
                      + SAMPLE_TEXTURE2D_GRAD(col, smp, c, gx, gy).rgb * w.z;
                normal = normalize(UnpackNormalScale(SAMPLE_TEXTURE2D_GRAD(nor, smp, a, gx, gy), prm.z) * w.x
                                 + UnpackNormalScale(SAMPLE_TEXTURE2D_GRAD(nor, smp, b, gx, gy), prm.z) * w.y
                                 + UnpackNormalScale(SAMPLE_TEXTURE2D_GRAD(nor, smp, c, gx, gy), prm.z) * w.z);

                // Broad bands of windblown sediment remain visible beyond the detail texture's mip range.
                float2 drift = float2(world.x + 0.37 * world.y, world.y - 0.37 * world.x);
                drift.y += 74.0 * Gradient(world * 0.0035 + 18.1);
                float ridge = Noise(drift * float2(0.46, 1.05) + 41.3, 0.011);
                float silt = Noise(drift * float2(0.4, 1.7) + ridge * 23, 0.025);
                float wash = smoothstep(0.19, 0.81, ridge * 0.71 + silt * 0.29);
                color *= lerp(half3(0.84, 0.74, 0.64), half3(1.26, 1.23, 1.17), wash);
            }

            // One kit layer: the photo at two scales and rotations (no visible tiling), or box projection.
            void SampleLayer(int layer, TEXTURE2D_PARAM(col, smp), TEXTURE2D(nor), float4 prm, float3 p, float3 dx, float3 dy,
                             half3 up, float blend, out half3 color, out half3 normal)
            {
                [branch] if ((layer == 4 || layer == 5) && _SunderingSand > 0.5)
                {
                    SunderingSediment(TEXTURE2D_ARGS(col, smp), nor, prm, p.xz, dx.xz, dy.xz, color, normal);
                }
                else if (prm.w > 0.5)
                {
                    half3 w = pow(abs(up), 4.0);
                    w /= (w.x + w.y + w.z);
                    color = SAMPLE_TILE(col, smp, p.xz, dx.xz, dy.xz, prm.x, prm.y).rgb * w.y
                          + SAMPLE_TILE(col, smp, p.zy, dx.zy, dy.zy, prm.x, prm.y).rgb * w.x
                          + SAMPLE_TILE(col, smp, p.xy, dx.xy, dy.xy, prm.x, prm.y).rgb * w.z;
                    half3 n = UnpackNormalScale(SAMPLE_TILE(nor, smp, p.xz, dx.xz, dy.xz, prm.x, prm.y), prm.z);
                    normal = normalize(half3(n.xy * w.y, n.z));
                }
                else
                {
                    float size2 = prm.x * 2.7, angle2 = prm.y - 61;
                    color = lerp(SAMPLE_TILE(col, smp, p.xz, dx.xz, dy.xz, prm.x, prm.y).rgb,
                                 SAMPLE_TILE(col, smp, p.xz, dx.xz, dy.xz, size2, angle2).rgb, blend);
                    normal = normalize(lerp(UnpackNormalScale(SAMPLE_TILE(nor, smp, p.xz, dx.xz, dy.xz, prm.x, prm.y), prm.z),
                                            UnpackNormalScale(SAMPLE_TILE(nor, smp, p.xz, dx.xz, dy.xz, size2, angle2), prm.z), blend));
                }
            }

            #define LAYER(i, weight) \
                [branch] if (weight > 0.004) \
                { \
                    half3 c, n; \
                    SampleLayer(i, TEXTURE2D_ARGS(_L##i, sampler_linear_repeat), _L##i##N, _L##i##P, p, dpx, dpy, up, blend, c, n); \
                    half3 lc = c * _L##i##T.rgb; \
                    lc = _L##i##C.rgb * pow(max(lc / max(_L##i##C.rgb, 1e-3), 0), _L##i##C.w); \
                    albedo += lc * weight; \
                    tangentNormal += n * weight; \
                    smooth += _L##i##T.w * weight; \
                }

            half4 Frag(Varyings input) : SV_Target
            {
                float3 p = input.positionWS;
                float2 world = p.xz;
                half3 up = normalize(input.normalWS);
                half4 s1 = SAMPLE_TEXTURE2D(_Splat1, sampler_linear_clamp, input.uv);
                half4 s2 = SAMPLE_TEXTURE2D(_Splat2, sampler_linear_clamp, input.uv);
                float w[8] = { s1.r, s1.g, s1.b, s1.a, s2.r, s2.g, s2.b, s2.a };

                // Organic borders: each layer's weight wobbles with its own slow noise phase.
                float breakup = Noise(world, 0.11);
                float total = 0;
                [unroll] for (int i = 0; i < 8; i++)
                {
                    w[i] *= 1.0 + 0.55 * sin(breakup * 9.0 + i * 2.17);
                    total += w[i];
                }
                if (total < 1e-3) { w[0] = 1; total = 1; }
                // Steep ground turns into the cliff layer.
                if (_Cliff.x > 0.5)
                {
                    half steep = RampDown(up.y, _Cliff.z, _Cliff.w);
                    int cliff = (int)_Cliff.y;
                    [unroll] for (int k = 0; k < 8; k++) w[k] = k == cliff ? lerp(w[k], total, steep) : w[k] * (1 - steep);
                }
                total = 0;
                [unroll] for (int j = 0; j < 8; j++) total += w[j];
                [unroll] for (int m = 0; m < 8; m++) w[m] /= total;

                float blend = Ramp(Noise(world, 0.021), 0.32, 0.68);
                float3 dpx = ddx(p), dpy = ddy(p);
                half3 albedo = 0, tangentNormal = 0;
                half smooth = 0;
                LAYER(0, w[0]) LAYER(1, w[1]) LAYER(2, w[2]) LAYER(3, w[3])
                LAYER(4, w[4]) LAYER(5, w[5]) LAYER(6, w[6]) LAYER(7, w[7])

                // Broad tone drift so large fields of one layer do not look printed.
                half3 tone = lerp(half3(0.93, 0.95, 0.93), half3(1.06, 1.04, 1.0), Ramp(Noise(world, 0.0045), 0.3, 0.7));
                albedo = lerp(albedo, albedo * tone, 0.55);

                // Meadow mottling: darker lush patches and lighter dry ones, a few to tens of metres
                // across, so open grass reads as a field from the RTS camera instead of a flat colour.
                half grass = w[0] + w[1] + w[2];
                half patch = Ramp(Noise(world + 311.0, 0.034), 0.36, 0.64);   // 0.22-0.78 before 2026-12-09: crisper blotches
                half fleck = Noise(world - 97.0, 0.19);
                // Clumps about 2 m across: darker tufts and lighter gaps, visible when zoomed in.
                half clump = Noise(world + 53.0, 0.55);
                half3 mottle = lerp(half3(0.62, 0.70, 0.72), half3(1.18, 1.10, 0.90), patch)
                             * (0.9 + 0.2 * fleck) * (0.84 + 0.32 * clump);
                albedo = lerp(albedo, albedo * mottle, grass);

                half3 n = normalize(tangentNormal);
                half3 t = normalize(cross(half3(0, 0, 1), up));
                half3 b = cross(up, t);
                SurfaceData surface = (SurfaceData)0;
                surface.albedo = albedo;
                surface.smoothness = saturate(smooth);
                surface.occlusion = 1.0;
                surface.alpha = 1.0;
                InputData scene = (InputData)0;
                scene.positionWS = p;
                scene.normalWS = normalize(n.x * t + n.y * b + n.z * up);
                scene.viewDirectionWS = GetWorldSpaceNormalizeViewDir(p);
                scene.shadowCoord = TransformWorldToShadowCoord(p);
                scene.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.positionCS);
                scene.bakedGI = SampleSH(scene.normalWS);
                half4 result = TerrainPBR(scene, surface);

                if (_Slope.x > 0.5)
                {
                    // Red where vehicles struggle, amber close to the limit.
                    half over = step(up.y, _Slope.y);
                    half near = step(up.y, _Slope.y + 0.035) * (1 - over);
                    result.rgb = lerp(result.rgb, half3(0.95, 0.12, 0.08), over * 0.55);
                    result.rgb = lerp(result.rgb, half3(1.0, 0.62, 0.1), near * 0.4);
                }
                if (_Brush.w > 0.5)
                {
                    float d = distance(world, _Brush.xy);
                    float px = max(fwidth(d), 0.02);
                    half ring = saturate(1 - abs(d - _Brush.z) / (px * 1.5));
                    half inner = (1 - smoothstep(_Brush.z - px, _Brush.z, d)) * 0.08;
                    result.rgb = lerp(result.rgb, _BrushColor.rgb, max(ring, inner));
                }
                result.rgb = MixFog(result.rgb, input.fog);
                return result;
            }
            ENDHLSL
        }
        UsePass "Universal Render Pipeline/Lit/DepthOnly"
        UsePass "Universal Render Pipeline/Lit/DepthNormals"
        UsePass "Universal Render Pipeline/Lit/ShadowCaster"
    }
}
