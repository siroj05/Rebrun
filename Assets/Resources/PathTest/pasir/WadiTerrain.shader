Shader "RTS/Pasir Terrain"
{
    Properties
    {
        _SandSurface("Sand color and roughness", 2D) = "white" {}
        _MudSurface("Dry mud color and roughness", 2D) = "white" {}
        [Normal] _SandNormal("Sand normal", 2D) = "bump" {}
        [Normal] _MudNormal("Dry mud normal", 2D) = "bump" {}
        _SurfaceMask("Mud blend, mineral tint, and deposits", 2D) = "gray" {}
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

            TEXTURE2D(_SandSurface); SAMPLER(sampler_SandSurface);
            TEXTURE2D(_MudSurface); SAMPLER(sampler_MudSurface);
            TEXTURE2D(_SandNormal); SAMPLER(sampler_SandNormal);
            TEXTURE2D(_MudNormal); SAMPLER(sampler_MudNormal);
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
                float2 sandUV = world / 2.6;
                float2 mudUV = world / 3.4 + float2(.27, .61);
                half3 mask = SAMPLE_TEXTURE2D(_SurfaceMask, sampler_SurfaceMask, input.uv).rgb;
                float2 sandUV2 = float2(world.x * .819 - world.y * .574, world.x * .574 + world.y * .819) / 3.7 + .43;
                half breakup = smoothstep(.30, .70, mask.y * .6 + mask.z * .4);
                half4 sand = lerp(SAMPLE_TEXTURE2D(_SandSurface, sampler_SandSurface, sandUV),
                    SAMPLE_TEXTURE2D(_SandSurface, sampler_SandSurface, sandUV2), breakup);
                half4 mud = SAMPLE_TEXTURE2D(_MudSurface, sampler_MudSurface, mudUV);
                half3 coarse = SAMPLE_TEXTURE2D(_MudSurface, sampler_MudSurface, world / 13.3 + .17).rgb;
                half3 sandNormal = normalize(lerp(
                    UnpackNormalScale(SAMPLE_TEXTURE2D(_SandNormal, sampler_SandNormal, sandUV), .72),
                    UnpackNormalScale(SAMPLE_TEXTURE2D(_SandNormal, sampler_SandNormal, sandUV2), .72), breakup));
                half3 mudNormal = UnpackNormalScale(SAMPLE_TEXTURE2D(_MudNormal, sampler_MudNormal, mudUV), .85);
                half3 normal = normalize(lerp(sandNormal, mudNormal, mask.x));

                SurfaceData surface = (SurfaceData)0;
                half3 color = lerp(sand.rgb * half3(2.80, 2.55, 1.78), mud.rgb * half3(1.06, 1.02, 1.03), mask.x);
                half coarseDetail = clamp(.68 + dot(coarse, half3(.2126, .7152, .0722)) * 1.7, .78, 1.26);
                surface.albedo = color * coarseDetail * lerp(.80, 1.19, mask.y) * lerp(.66, 1.32, mask.z);
                surface.smoothness = 1 - lerp(sand.a, mud.a, mask.x);
                surface.occlusion = 1;
                surface.alpha = 1;

                InputData scene = (InputData)0;
                half3 bitangent = cross(input.normalWS, input.tangentWS.xyz) * input.tangentWS.w;
                scene.positionWS = input.positionWS;
                scene.normalWS = NormalizeNormalPerPixel(TransformTangentToWorld(normal,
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
