Shader "RTS/V3 Unit"
{
    Properties
    {
        _BaseMap("Color and team mask", 2D) = "white" {}
        _Mask("Emission and reflectivity", 2D) = "black" {}
        _Team("Team", Color) = (.23,.6,1,1)
        _Char("Charred (death debris)", Range(0, 1)) = 0
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" }
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForward" }
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _LIGHT_COOKIES
            #pragma multi_compile _ _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #define _SPECULAR_SETUP
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            TEXTURE2D(_Mask); SAMPLER(sampler_Mask);
            CBUFFER_START(UnityPerMaterial)
                half4 _Team;
                half _Char;
            CBUFFER_END
            struct Attributes { float4 pos:POSITION; float3 normal:NORMAL; float2 uv:TEXCOORD0; };
            struct Varyings { float4 pos:SV_POSITION; float3 world:TEXCOORD0; half3 normal:TEXCOORD1; float2 uv:TEXCOORD2; };
            Varyings Vert(Attributes v)
            {
                Varyings o;
                VertexPositionInputs p = GetVertexPositionInputs(v.pos.xyz);
                o.pos = p.positionCS; o.world = p.positionWS;
                o.normal = TransformObjectToWorldNormal(v.normal);
                o.uv = v.uv;
                return o;
            }
            half4 Frag(Varyings v):SV_Target
            {
                half4 color = SAMPLE_TEXTURE2D(_BaseMap,sampler_BaseMap,v.uv);
                half4 mask = SAMPLE_TEXTURE2D(_Mask,sampler_Mask,v.uv);
                SurfaceData surface = (SurfaceData)0;
                half3 teamTint = lerp(half3(1, 1, 1), _Team.rgb, .85);
                surface.albedo = lerp(color.rgb, saturate(color.rgb * teamTint * 1.45), color.a);
                surface.emission = color.rgb * mask.r;
                // Death debris (user 2026-12-19: "serpihannya gosong"): soot black with a trace of the paint pattern.
                half paint = dot(color.rgb, half3(.3h, .59h, .11h));
                surface.albedo = lerp(surface.albedo, half3(.022h, .019h, .017h) + paint * .07h, _Char);
                surface.emission *= 1 - _Char;
                // Recoil stores reflection strength in G. Keep diffuse paint and drive the specular highlight.
                surface.specular = lerp(.035h, .14h, mask.g);
                surface.smoothness = lerp(lerp(.32h, .56h, mask.g), .18h, _Char);
                surface.occlusion = 1;
                surface.alpha = 1;
                InputData input = (InputData)0;
                input.positionWS = v.world;
                input.normalWS = normalize(v.normal);
                input.viewDirectionWS = GetWorldSpaceNormalizeViewDir(v.world);
                input.shadowCoord = TransformWorldToShadowCoord(v.world);
                // A neutral sky fill keeps shaded panels legible at RTS zoom without lifting the terrain.
                half sky = input.normalWS.y * .5h + .5h;
                half3 fill = lerp(half3(.27,.27,.28), half3(.68,.69,.72), sky);
                input.bakedGI = max(SampleSH(input.normalWS), fill);
                input.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(v.pos);
                return UniversalFragmentPBR(input, surface);
            }
            ENDHLSL
        }
        UsePass "Universal Render Pipeline/Lit/ShadowCaster"
        UsePass "Universal Render Pipeline/Lit/DepthOnly"
    }
}
