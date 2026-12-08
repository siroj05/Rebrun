// Track marks (TrackMarks.cs): ground-hugging ribbons that darken the terrain by multiplication, so they keep
// the terrain's own lighting and colour. uv.x = metres along the ribbon, uv.y = 0..1 across,
// uv2.x = time the point was laid (fades over _TrackLife against the global _TrackNow).
Shader "RTS/Track Mark"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Transparent" "Queue"="Transparent-50" "IgnoreProjector"="True" }
        Pass
        {
            Name "TrackMark"
            Tags { "LightMode"="SRPDefaultUnlit" }
            Blend DstColor Zero
            ZWrite Off
            ZTest LEqual
            Cull Off
            Offset -2, -2
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float _Unused;
            CBUFFER_END
            float _TrackNow, _TrackLife;
            struct Attributes { float4 pos:POSITION; float2 uv:TEXCOORD0; float2 born:TEXCOORD1; half4 color:COLOR; };
            struct Varyings { float4 pos:SV_POSITION; float2 uv:TEXCOORD0; float born:TEXCOORD1; half4 color:COLOR; };
            Varyings Vert(Attributes v)
            {
                Varyings o;
                o.pos = TransformObjectToHClip(v.pos.xyz);
                o.uv = v.uv;
                o.born = v.born.x;
                o.color = v.color;
                return o;
            }
            half4 Frag(Varyings v):SV_Target
            {
                // Fade: full for the first quarter of the life, then out.
                half age = saturate((_TrackNow - v.born) / max(_TrackLife, 1));
                half life = 1 - smoothstep(.25h, 1, age);
                // Soft edges, a slightly deeper rut at each side of the belt, and tread bars across.
                half across = v.uv.y;
                half edge = smoothstep(0, .18h, across) * smoothstep(1, .82h, across);
                half rut = .75h + .25h * (1 - abs(across * 2 - 1));
                half bars = .55h + .45h * smoothstep(.35h, .5h, abs(frac(v.uv.x / .42) - .5h));
                half strength = v.color.a * life * edge * rut * bars;
                // Multiply: 1 leaves the ground, the tint darkens it like pressed, slightly wet soil.
                return half4(lerp(half3(1, 1, 1), v.color.rgb, strength), 1);
            }
            ENDHLSL
        }
    }
}
