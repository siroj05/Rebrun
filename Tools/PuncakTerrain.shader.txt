Shader "RTS/Puncak Terrain"
{
    // Unity port of the Blender ground material in review_puncak_dataran.py (surface()).
    // Same CC0 photo sets, same 25 cm land-cover masks, same layer order and tints.
    Properties
    {
        _GrassA("Grass ground", 2D) = "white" {}
        [Normal] _GrassAN("Grass ground normal", 2D) = "bump" {}
        _GrassAR("Grass ground roughness", 2D) = "white" {}
        _GrassB("Leafy grass", 2D) = "white" {}
        [Normal] _GrassBN("Leafy grass normal", 2D) = "bump" {}
        _GrassBR("Leafy grass roughness", 2D) = "white" {}
        _Soil("Packed soil (A roughness)", 2D) = "white" {}
        [Normal] _SoilN("Packed soil normal", 2D) = "bump" {}
        _Sand("Creek sand", 2D) = "white" {}
        [Normal] _SandN("Creek sand normal", 2D) = "bump" {}
        _Stones("Gravel", 2D) = "white" {}
        _Rocks("Rock outcrop", 2D) = "white" {}
        _Ledge("Rock ledge", 2D) = "white" {}
        _Mask1("R sand, G gravel, B dry grass, A road", 2D) = "black" {}
        _Mask2("R rock, G ruts, B forest floor, A damp grass", 2D) = "black" {}
        // Linear multipliers calibrated so each layer averages to the tuned daylight palette of the
        // old GreenTerrain (Blender's tints assume AgX at -0.4 EV and read olive under URP Neutral).
        // Grass tints recalibrated 2026-12-08 for the sun-lit Daylight.Sanctuary look (olive, like puncakedit).
        _GrassTint("Meadow tint", Vector) = (0.41, 0.92, 0.76, 1)
        _LushTint("Damp hollow tint", Vector) = (0.31, 0.77, 0.64, 1)
        _DryTint("Short dry grass tint", Vector) = (0.47, 0.76, 0.74, 1)
        _RoadTint("Dirt road tint", Vector) = (1.00, 1.11, 0.99, 1)
        _SandTint("Creek sand tint", Vector) = (1.49, 1.60, 1.52, 1)
        _GravelTint("Gravel tint", Vector) = (0.70, 0.98, 1.50, 1)
        _RockTint("Rock tint", Vector) = (0.88, 1.20, 1.70, 1)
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
                    color *= SAMPLE_TEXTURE2D_LOD(_FogOfWar, sampler_FogOfWar, fogUV, 0).r;
                }
                return half4(color, 1);
            }

            TEXTURE2D(_GrassA); TEXTURE2D(_GrassAN); TEXTURE2D(_GrassAR);
            TEXTURE2D(_GrassB); TEXTURE2D(_GrassBN); TEXTURE2D(_GrassBR);
            TEXTURE2D(_Soil); TEXTURE2D(_SoilN);
            TEXTURE2D(_Sand); TEXTURE2D(_SandN);
            TEXTURE2D(_Stones); TEXTURE2D(_Rocks); TEXTURE2D(_Ledge);
            TEXTURE2D(_Mask1); TEXTURE2D(_Mask2);
            // Shared samplers keep the shader under the 16-sampler limit.
            SAMPLER(sampler_linear_repeat);
            SAMPLER(sampler_linear_clamp);
            float4 _GrassTint, _LushTint, _DryTint, _RoadTint, _SandTint, _GravelTint, _RockTint;

            struct Attributes
            {
                float4 positionOS : POSITION;
                half3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
            };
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

            // Gradient noise with a few octaves, about 0.5 +- 0.2 like Blender's Noise Texture factor.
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

            // Blender Mapping node: scale 1/s, rotate about the up axis, offset (.18, .36).
            float2 Tile(float2 world, float size, float degrees)
            {
                float s, c;
                sincos(radians(degrees), s, c);
                float2 q = world / size;
                return float2(c * q.x - s * q.y, s * q.x + c * q.y) + float2(0.18, 0.36);
            }
            half4 Sample(TEXTURE2D_PARAM(tex, smp), float2 uv) { return SAMPLE_TEXTURE2D(tex, smp, uv); }

            // detiled(): the same photo at two scales and rotations, blended by world noise.
            struct Layer { half3 color; half3 normal; half rough; };
            Layer Detiled(TEXTURE2D_PARAM(col, smp), TEXTURE2D(nor), TEXTURE2D(rgh), int roughMode,
                          float2 world, float size, float degrees, float blend, half normalScale)
            {
                float2 a = Tile(world, size, degrees), b = Tile(world, size * 2.7, degrees - 61);
                half4 ca = SAMPLE_TEXTURE2D(col, smp, a), cb = SAMPLE_TEXTURE2D(col, smp, b);
                Layer l;
                l.color = lerp(ca.rgb, cb.rgb, blend);
                l.normal = normalize(lerp(UnpackNormalScale(SAMPLE_TEXTURE2D(nor, smp, a), normalScale),
                                          UnpackNormalScale(SAMPLE_TEXTURE2D(nor, smp, b), normalScale), blend));
                // roughMode 0: separate map, 1: colour alpha.
                l.rough = roughMode == 0 ? lerp(SAMPLE_TEXTURE2D(rgh, smp, a).r, SAMPLE_TEXTURE2D(rgh, smp, b).r, blend)
                                         : lerp(ca.a, cb.a, blend);
                return l;
            }
            half3 DetiledColor(TEXTURE2D_PARAM(col, smp), float2 world, float size, float degrees, float blend)
            {
                return lerp(SAMPLE_TEXTURE2D(col, smp, Tile(world, size, degrees)).rgb,
                            SAMPLE_TEXTURE2D(col, smp, Tile(world, size * 2.7, degrees - 61)).rgb, blend);
            }
            // Box projection for the rock photos, as on Blender's rock image nodes.
            half3 Triplanar(TEXTURE2D_PARAM(col, smp), float3 p, half3 n, float size, float degrees)
            {
                half3 w = pow(abs(n), 4.0);
                w /= (w.x + w.y + w.z);
                return SAMPLE_TEXTURE2D(col, smp, Tile(p.xz, size, degrees)).rgb * w.y
                     + SAMPLE_TEXTURE2D(col, smp, Tile(p.zy, size, degrees)).rgb * w.x
                     + SAMPLE_TEXTURE2D(col, smp, Tile(p.xy, size, degrees)).rgb * w.z;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float3 p = input.positionWS;
                float2 world = p.xz;
                half3 up = normalize(input.normalWS);
                half4 m1 = SAMPLE_TEXTURE2D(_Mask1, sampler_linear_clamp, input.uv);
                half4 m2 = SAMPLE_TEXTURE2D(_Mask2, sampler_linear_clamp, input.uv);
                half sandW = m1.r, gravelW = m1.g, dryW = m1.b, roadW = m1.a;
                half rockMap = m2.r, rutW = m2.g, woodW = m2.b, wetW = m2.a;

                float blend = Ramp(Noise(world, 0.021), 0.32, 0.68);
                Layer grass = Detiled(TEXTURE2D_ARGS(_GrassA, sampler_linear_repeat), _GrassAN, _GrassAR, 0, world, 3.6, 7, blend, 1);
                Layer meadow = Detiled(TEXTURE2D_ARGS(_GrassB, sampler_linear_repeat), _GrassBN, _GrassBR, 0, world, 5.2, -39, blend, 1);
                Layer soil = Detiled(TEXTURE2D_ARGS(_Soil, sampler_linear_repeat), _SoilN, _SoilN, 1, world, 4.4, 18, blend, 1);
                Layer sand = Detiled(TEXTURE2D_ARGS(_Sand, sampler_linear_repeat), _SandN, _SandN, 1, world, 4.0, -11, blend, 1);
                half3 stones = DetiledColor(TEXTURE2D_ARGS(_Stones, sampler_linear_repeat), world, 4.6, 31, blend);
                half3 rocks = Triplanar(TEXTURE2D_ARGS(_Rocks, sampler_linear_repeat), p, up, 12, -19);
                half3 ledge = Triplanar(TEXTURE2D_ARGS(_Ledge, sampler_linear_repeat), p, up, 7.5, 11);

                // Grass: 60% an even blend of the two photos, 40% slow variation (no camo blotches).
                half3 even = lerp(grass.color, meadow.color, 0.5);
                half3 swap = lerp(grass.color, meadow.color, Ramp(Noise(world, 0.033), 0.36, 0.64));
                half3 sward = lerp(even, swap, 0.4);
                half3 grassy = lerp(sward * _GrassTint.rgb, sward * _LushTint.rgb, wetW);
                grassy = lerp(grassy, meadow.color * _DryTint.rgb, dryW);
                half3 tone = lerp(half3(0.93, 0.95, 0.93), half3(1.06, 1.04, 1.0), Ramp(Noise(world, 0.0045), 0.3, 0.7));
                grassy = lerp(grassy, grassy * tone, 0.55);
                half3 ground = lerp(grassy, lerp(meadow.color, soil.color, 0.6) * half3(0.45, 0.55, 0.40), woodW);
                ground = lerp(ground, stones * _GravelTint.rgb, gravelW);
                ground = lerp(ground, sand.color * _SandTint.rgb, sandW);
                half3 road = lerp(soil.color, stones, 0.22) * _RoadTint.rgb;
                road = lerp(road, road * half3(0.62, 0.58, 0.54), rutW);
                ground = lerp(ground, road, roadW);
                half steep = RampDown(up.y, 0.93, 0.85);
                half rockW = max(rockMap, steep);
                half3 rock = lerp(rocks, ledge, Ramp(Noise(world, 0.05), 0.3, 0.7)) * _RockTint.rgb;
                ground = lerp(ground, rock, rockW);

                half3 n = lerp(grass.normal, meadow.normal, dryW);
                n = lerp(n, sand.normal, sandW);
                n = lerp(n, soil.normal, roadW);
                n = normalize(half3(n.xy * lerp(0.6, 0.35, rockW), n.z));
                half rough = lerp(lerp(grass.rough, meadow.rough, dryW), soil.rough, roadW);
                rough = lerp(rough, 0.9, sandW);
                rough = lerp(rough, 0.72, rutW * roadW);
                rough = lerp(rough, 0.86, rockW);

                // Tangent frame follows world X/Z on the ground; good enough for terrain relief.
                half3 t = normalize(cross(half3(0, 0, 1), up));
                half3 b = cross(up, t);
                SurfaceData surface = (SurfaceData)0;
                surface.albedo = ground;
                surface.smoothness = saturate(1.0 - rough);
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
