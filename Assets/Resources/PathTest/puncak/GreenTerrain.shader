Shader "RTS/Puncak Green Terrain"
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

                half4 result = TerrainPBR(scene, surface);
                result.rgb = MixFog(result.rgb, input.fog);
                return result;
            }
            ENDHLSL
        }
        UsePass "Universal Render Pipeline/Lit/DepthOnly"
        UsePass "Universal Render Pipeline/Lit/ShadowCaster"
    }
}
