// The coils of the Heavy Tank's railgun (RailShots.cs), as in its Blender demo: light runs from the breech to the muzzle while the
// gun charges, flares up at the shot and dies away. uv: place along the barrel 0..1, how brightly this face glows.
Shader "RTS/Coil Glow"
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

            float4 _Charge; // x: 0 empty .. 1 charged, y: what is left of the last shot
            float _Haze;    // 1 = the match has fog

            struct Varyings { float4 position : SV_POSITION; float3 glow : TEXCOORD0; };

            Varyings Vert(float4 at : POSITION, float2 glow : TEXCOORD0)
            {
                Varyings o;
                o.position = TransformObjectToHClip(at.xyz);
                o.glow = float3(glow, o.position.w);
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                float run = saturate((1.3 * _Charge.x - i.glow.x) * 4) * (.8 * _Charge.x + .2);
                float shine = (run + _Charge.y) * i.glow.y;
                float cover = saturate(1.5 * shine);
                float clear = lerp(1, saturate(i.glow.z * unity_FogParams.z + unity_FogParams.w), _Haze);
                return half4(lerp(unity_FogColor.rgb, float3(.13, .80, .95) * (4.6 * shine), clear) * cover, cover);
            }
            ENDHLSL
        }
    }
}
