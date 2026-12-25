// The slots of a railgun's barrel housing and its bore (RailShots.cs): dark until it charges, then deep red to white-hot.
Shader "RTS/Hot Slots"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent-20" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Pass
        {
            Cull Off ZWrite Off ZTest LEqual
            Offset -1, -1
            Blend One OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            float _Heat;    // 0 cold .. 1 charged
            float _Haze;    // 1 = the match has fog

            struct Varyings { float4 position : SV_POSITION; float depth : TEXCOORD0; };

            Varyings Vert(float4 at : POSITION)
            {
                Varyings o;
                o.position = TransformObjectToHClip(at.xyz);
                o.depth = o.position.w;
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                float cover = saturate(_Heat * 2.2);
                float3 hot = float3(1, .09 + .34 * pow(max(_Heat, 1e-4), 1.2), .012 + .075 * _Heat * _Heat) * (1.2 + 8 * _Heat * _Heat);
                float clear = lerp(1, saturate(i.depth * unity_FogParams.z + unity_FogParams.w), _Haze);
                return half4(lerp(unity_FogColor.rgb, hot, clear) * cover, cover);
            }
            ENDHLSL
        }
    }
}
