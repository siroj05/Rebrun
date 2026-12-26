// Lines on the ground under selected units (GroundMarks.cs): vertex colour with a soft edge and a dark rim. TEXCOORD0 is the
// distance from the middle of the line, 1 at the outer end of the rim; its y leaves 0 only beyond the ends, which rounds them;
// its z counts dashes along a dashed line and is 0 on all others.
Shader "Rts/GroundMark"
{
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent-40" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }
        Pass
        {
            Name "GroundMark"
            Tags { "LightMode" = "SRPDefaultUnlit" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Offset -1, -1
            Cull Off

            HLSLPROGRAM
            #pragma vertex Vertex
            #pragma fragment Fragment
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes { float4 positionOS : POSITION; float4 color : COLOR; float3 strip : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; half4 color : COLOR; float3 strip : TEXCOORD0; };

            Varyings Vertex(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.color = input.color;
                output.strip = input.strip;
                return output;
            }

            half4 Fragment(Varyings input) : SV_Target
            {
                float away = length(input.strip.xy);
                float pixel = max(fwidth(away), 1e-4);
                half core = saturate((.38 - away) / pixel + .5);        // .38: GroundMarks.Core
                half rim = smoothstep(1, .38, away) * .5;
                // Dashes: three fifths line, two fifths gap.
                float beat = abs(frac(input.strip.z) - .5);
                half dash = input.strip.z == 0 ? 1 : saturate((.3 - beat) / max(fwidth(input.strip.z), 1e-4) + .5);
                return half4(lerp(half3(.006, .012, .006), input.color.rgb, core), max(core, rim) * input.color.a * dash);
            }
            ENDHLSL
        }
    }
}
