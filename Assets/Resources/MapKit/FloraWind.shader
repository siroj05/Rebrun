Shader "RTS/Flora Wind"
{
    // GPU-instanced URP Lit shader for trees with gentle rolling wind sway.
    // All parts of a tree (trunk + crown/canopy) share the exact same instance root position,
    // so primary bending by world height above root keeps trunks and crowns seamlessly attached.
    Properties
    {
        _BaseMap("Base Map", 2D) = "white" {}
        _BaseColor("Base Color", Color) = (1, 1, 1, 1)
        _Smoothness("Smoothness", Range(0.0, 1.0)) = 0.2
        _Cutoff("Alpha Cutoff", Range(0.0, 1.0)) = 0.42
        [ToggleUI] _AlphaClip("Alpha Clipping", Float) = 0.0
        [Enum(UnityEngine.Rendering.CullMode)] _Cull("Cull", Float) = 2.0
        _WindAmp("Wind Amplitude", Range(0.0, 2.0)) = 0.30
        _FlutterAmp("Leaf Flutter Amplitude", Range(0.0, 0.5)) = 0.0
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "RenderType" = "Opaque"
            "UniversalMaterialType" = "Lit"
            "IgnoreProjector" = "True"
        }
        LOD 300

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        TEXTURE2D(_BaseMap);
        SAMPLER(sampler_BaseMap);

        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            half4 _BaseColor;
            half _Smoothness;
            half _Cutoff;
            half _WindAmp;
            half _FlutterAmp;
        CBUFFER_END

        float3 ApplyFloraWind(float3 positionOS)
        {
            float3 posWS = TransformObjectToWorld(positionOS);
            float3 rootWS = TransformObjectToWorld(float3(0.0, 0.0, 0.0));
            float h = max(0.0, posWS.y - rootWS.y);

            // Gentle breeze direction across the map with slow rolling gust swells.
            const float2 windDir = float2(0.841, 0.541);
            const float2 windPerp = float2(-0.541, 0.841);

            float t = _Time.y;
            float gustWave = 0.68 + 0.32 * sin(dot(rootWS.xz, windDir) * 0.032 - t * 0.48);
            float treeJitter = sin(dot(rootWS.xz, float2(0.173, 0.291))) * 1.6;
            float phase = dot(rootWS.xz, windDir) * 0.075 + treeJitter - t * 1.35;

            float sway = gustWave * (0.26 + 0.74 * sin(phase) + 0.22 * sin(phase * 1.91 + 1.1));
            float crossSway = gustWave * 0.32 * sin(phase * 0.73 + 2.1 + dot(rootWS.xz, windPerp) * 0.09);

            // Stiff lower trunk (0 at ground), smooth increasing bend higher up.
            float bend = pow(min(h, 24.0) * 0.1, 1.5) * _WindAmp;
            float2 dispXZ = windDir * (sway * bend) + windPerp * (crossSway * bend);

            posWS.xz += dispXZ;
            // Subtle arc-length drop so bending does not stretch the tree upward.
            posWS.y -= 0.15 * dot(dispXZ, dispXZ) / max(1.5, h);

            // Outer-branch leaf/needle shimmer; masked to 0 near trunk axis so crown stays locked to branches.
            if (_FlutterAmp > 0.0001)
            {
                float r = length(posWS.xz - rootWS.xz);
                float tipMask = smoothstep(0.45, 1.8, r) * smoothstep(0.6, 2.5, h);
                float fPhase = t * 3.4 + dot(posWS, float3(1.7, 2.1, 1.9));
                float3 flutter = float3(sin(fPhase), 0.45 * cos(fPhase * 1.29), cos(fPhase * 0.87));
                posWS += flutter * (_FlutterAmp * tipMask * gustWave);
            }

            return posWS;
        }
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            ZWrite On
            Cull [_Cull]

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag

            #pragma multi_compile_local_fragment _ _ALPHATEST_ON
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _LIGHT_COOKIES
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_fog
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3  normalWS   : TEXCOORD1;
                float2 uv         : TEXCOORD2;
                half   fogCoord   : TEXCOORD3;
            #if defined(_MAIN_LIGHT_SHADOWS_SCREEN)
                float4 screenPos  : TEXCOORD4;
            #endif
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings Vert(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);

                float3 posWS = ApplyFloraWind(input.positionOS.xyz);
                output.positionWS = posWS;
                output.positionCS = TransformWorldToHClip(posWS);
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                output.fogCoord = ComputeFogFactor(output.positionCS.z);
            #if defined(_MAIN_LIGHT_SHADOWS_SCREEN)
                output.screenPos = ComputeScreenPos(output.positionCS);
            #endif
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);

                half4 tex = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv);
                half4 baseCol = tex * _BaseColor;
            #if defined(_ALPHATEST_ON)
                clip(baseCol.a - _Cutoff);
            #endif

                InputData inputData = (InputData)0;
                inputData.positionWS = input.positionWS;
                inputData.normalWS = NormalizeNormalPerPixel(input.normalWS);
                inputData.viewDirectionWS = GetWorldSpaceNormalizeViewDir(input.positionWS);
            #if defined(_MAIN_LIGHT_SHADOWS_SCREEN)
                inputData.shadowCoord = input.screenPos;
            #else
                inputData.shadowCoord = TransformWorldToShadowCoord(input.positionWS);
            #endif
                inputData.fogCoord = input.fogCoord;
                inputData.bakedGI = SampleSH(inputData.normalWS);
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.positionCS);

                BRDFData brdf;
                half alpha = 1.0h;
                InitializeBRDFData(baseCol.rgb, 0.0h, half3(0.0h, 0.0h, 0.0h), _Smoothness, alpha, brdf);

                Light mainLight = GetMainLight(inputData.shadowCoord, inputData.positionWS, half4(1, 1, 1, 1));
                // Guard against unity_LightData.z == 0 outside SRP Batcher (instanced draws in Unity 6.6).
                mainLight.distanceAttenuation = 1.0h;

                MixRealtimeAndBakedGI(mainLight, inputData.normalWS, inputData.bakedGI);
                half3 color = GlobalIllumination(brdf, inputData.bakedGI, 1.0h, inputData.positionWS,
                                                 inputData.normalWS, inputData.viewDirectionWS);
                color += LightingPhysicallyBased(brdf, mainLight, inputData.normalWS, inputData.viewDirectionWS);

            #if defined(_ADDITIONAL_LIGHTS)
                uint pixelLightCount = GetAdditionalLightsCount();
                LIGHT_LOOP_BEGIN(pixelLightCount)
                    Light light = GetAdditionalLight(lightIndex, inputData.positionWS, half4(1, 1, 1, 1));
                    color += LightingPhysicallyBased(brdf, light, inputData.normalWS, inputData.viewDirectionWS);
                LIGHT_LOOP_END
            #endif

                color = MixFog(color, inputData.fogCoord);
                return half4(color, 1.0h);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }

            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull [_Cull]

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex ShadowVert
            #pragma fragment ShadowFrag

            #pragma multi_compile_local _ _ALPHATEST_ON
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;
            float3 _LightPosition;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
            #if defined(_ALPHATEST_ON)
                float2 uv         : TEXCOORD0;
            #endif
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings ShadowVert(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);

            #if defined(_ALPHATEST_ON)
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
            #endif

                float3 posWS = ApplyFloraWind(input.positionOS.xyz);
                float3 normalWS = TransformObjectToWorldNormal(input.normalOS);
            #if _CASTING_PUNCTUAL_LIGHT_SHADOW
                float3 lightDirWS = normalize(_LightPosition - posWS);
            #else
                float3 lightDirWS = _LightDirection;
            #endif

                float4 posCS = TransformWorldToHClip(ApplyShadowBias(posWS, normalWS, lightDirWS));
                output.positionCS = ApplyShadowClamping(posCS);
                return output;
            }

            half4 ShadowFrag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
            #if defined(_ALPHATEST_ON)
                half alpha = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv).a * _BaseColor.a;
                clip(alpha - _Cutoff);
            #endif
                return 0;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }

            ZWrite On
            ColorMask R
            Cull [_Cull]

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex DepthVert
            #pragma fragment DepthFrag

            #pragma multi_compile_local _ _ALPHATEST_ON
            #pragma multi_compile_instancing

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
            #if defined(_ALPHATEST_ON)
                float2 uv         : TEXCOORD0;
            #endif
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings DepthVert(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);

            #if defined(_ALPHATEST_ON)
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
            #endif
                float3 posWS = ApplyFloraWind(input.positionOS.xyz);
                output.positionCS = TransformWorldToHClip(posWS);
                return output;
            }

            half DepthFrag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
            #if defined(_ALPHATEST_ON)
                half alpha = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv).a * _BaseColor.a;
                clip(alpha - _Cutoff);
            #endif
                return input.positionCS.z;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }

            ZWrite On
            Cull [_Cull]

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex DepthNormalsVert
            #pragma fragment DepthNormalsFrag

            #pragma multi_compile_local _ _ALPHATEST_ON
            #pragma multi_compile_instancing

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 normalWS   : TEXCOORD0;
            #if defined(_ALPHATEST_ON)
                float2 uv         : TEXCOORD1;
            #endif
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings DepthNormalsVert(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);

            #if defined(_ALPHATEST_ON)
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
            #endif
                float3 posWS = ApplyFloraWind(input.positionOS.xyz);
                output.positionCS = TransformWorldToHClip(posWS);
                output.normalWS = NormalizeNormalPerVertex(TransformObjectToWorldNormal(input.normalOS));
                return output;
            }

            half4 DepthNormalsFrag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
            #if defined(_ALPHATEST_ON)
                half alpha = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv).a * _BaseColor.a;
                clip(alpha - _Cutoff);
            #endif
                float3 normalWS = NormalizeNormalPerPixel(input.normalWS);
                return half4(normalWS, 0.0h);
            }
            ENDHLSL
        }
    }

    Fallback "Universal Render Pipeline/Lit"
}
