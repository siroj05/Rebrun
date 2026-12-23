// Unit or building under construction (ConstructionEffects swaps it in while Recoil's build progress < 1).
// The model is "printed" from the ground up: everything above the cut is clipped and shown as a faint
// teal hologram, a hot weld line runs along the cut and the fresh layers just below it still glow.
// _Build: x = cut height (world y), y = model bottom, z = model top, w = completion flash 0..1.
Shader "RTS/V3 Unit Build"
{
    Properties
    {
        _BaseMap("Color and team mask", 2D) = "white" {}
        _Mask("Emission and reflectivity", 2D) = "black" {}
        _Team("Team", Color) = (.23,.6,1,1)
        _Pbr("Mask G = roughness, B = metallic", Range(0, 1)) = 0
        _Build("Build cut, bottom, top, flash", Vector) = (0,0,1,0)
    }
    HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
        TEXTURE2D(_Mask); SAMPLER(sampler_Mask);
        CBUFFER_START(UnityPerMaterial)
            half4 _Team;
            float4 _Build;
            half _Pbr;
        CBUFFER_END
        static const half3 BuildColor = half3(.30h, 1.0h, .80h);   // green-teal, as the scanner fan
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
        // Thin bright lines every 0.4 m, like layers of a printer, drifting slowly upwards.
        half PrintLines(float y) { return smoothstep(.86h, .97h, frac(y * 2.5 - _Time.y * .15)); }
    ENDHLSL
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
            #define _SPECULAR_SETUP
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            half4 Frag(Varyings v):SV_Target
            {
                float below = _Build.x - v.world.y;
                clip(below);
                half4 color = SAMPLE_TEXTURE2D(_BaseMap,sampler_BaseMap,v.uv);
                half4 mask = SAMPLE_TEXTURE2D(_Mask,sampler_Mask,v.uv);
                SurfaceData surface = (SurfaceData)0;
                half3 teamTint = lerp(half3(1, 1, 1), _Team.rgb, .85);
                surface.albedo = lerp(color.rgb, saturate(color.rgb * teamTint * 1.45), color.a);
                // Same look as RTS/V3 Unit, plus the build glow.
                half weld = saturate(1 - below / .28); weld *= weld;
                half fresh = saturate(1 - below / 1.6);
                half sparkle = .75h + .25h * sin(_Time.y * 37 + v.world.x * 9 + v.world.z * 7);
                surface.emission = color.rgb * mask.r
                    + BuildColor * (weld * 7 * sparkle + fresh * fresh * (.12h + .9h * PrintLines(v.world.y)))
                    + BuildColor * _Build.w * 1.4h;
                surface.specular = lerp(.035h, .14h, mask.g);
                surface.smoothness = lerp(.32h, .56h, mask.g);
                // Blender's roughness and metallic (Medium Tank F2, "1:1 sama yang di blender").
                half3 metalTint = lerp(.04h, surface.albedo, mask.b);
                surface.specular = lerp(surface.specular, metalTint, _Pbr);
                surface.albedo *= 1 - mask.b * _Pbr;
                surface.smoothness = lerp(surface.smoothness, 1 - mask.g, _Pbr);
                surface.occlusion = 1;
                surface.alpha = 1;
                InputData input = (InputData)0;
                input.positionWS = v.world;
                input.normalWS = normalize(v.normal);
                input.viewDirectionWS = GetWorldSpaceNormalizeViewDir(v.world);
                input.shadowCoord = TransformWorldToShadowCoord(v.world);
                half sky = input.normalWS.y * .5h + .5h;
                half3 fill = lerp(half3(.27,.27,.28), half3(.68,.69,.72), sky);
                input.bakedGI = max(SampleSH(input.normalWS), fill);
                input.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(v.pos);
                return UniversalFragmentPBR(input, surface);
            }
            ENDHLSL
        }
        // The part not built yet: additive teal hologram with a bright rim and scan lines.
        Pass
        {
            Name "BuildGhost"
            Tags { "LightMode"="SRPDefaultUnlit" }
            Blend One One
            // Writes depth so stacked inner layers (roof over floors) do not all add up to white.
            ZWrite On
            Cull Back
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Ghost
            half4 Ghost(Varyings v):SV_Target
            {
                float above = v.world.y - _Build.x;
                clip(above);
                half3 n = normalize(v.normal);
                half facing = saturate(dot(n, GetWorldSpaceNormalizeViewDir(v.world)));
                half rim = pow(1 - facing, 2.5h);
                half scan = smoothstep(.93h, 1, frac(v.world.y * 1.5 - _Time.y * .8));
                half nearCut = saturate(1 - above / 1.2);
                // Blueprint grid every metre on the not-yet-built shell.
                half grid = smoothstep(.93h, .99h, max(frac(v.world.x), max(frac(v.world.z), frac(v.world.y))));
                half3 glow = BuildColor * (.05h + rim * 1.0h + scan * .3h + nearCut * .35h + grid * .4h);
                return half4(glow * (.9h + .1h * sin(_Time.y * 23)), 1);
            }
            ENDHLSL
        }
    }
}
