Shader "RTS/Battlefield Wire"
{
    // Telegraph wires: a ribbon that always faces the camera and never gets thinner than a pixel, it only fades.
    Properties { [NoScaleOffset] _Dummy("", 2D) = "white" {} }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Transparent" "Queue" = "Transparent-200" }
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha, Zero One
            ZWrite Off
            Cull Off
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fog
            #include "Battlefield.hlsl"
            struct Attributes { float3 position : POSITION; float4 along : TANGENT; float2 swing : TEXCOORD0; };      // direction and side; how freely it swings, seed
            struct Varyings { float4 positionCS : SV_POSITION; float3 world : TEXCOORD0; half2 look : TEXCOORD1; };

            Varyings Vert(Attributes v)
            {
                float3 p = v.position;
                float sway = sin(_BfWind.w * 1.3 + v.swing.y * 6.28) * .5 + sin(_BfWind.w * 2.9 + v.swing.y * 11) * .3;
                p.xz += _BfWind.xy * (v.swing.x * (.06 + .07 * sway));
                float3 to = _WorldSpaceCameraPos - p;
                float pixel = length(to) * 2 / (abs(UNITY_MATRIX_P[1][1]) * _ScreenParams.y), half_ = .013;
                float wide = max(half_, pixel * .62);
                p += normalize(cross(v.along.xyz, to)) * (v.along.w * wide);
                Varyings o;
                o.world = p;
                o.positionCS = TransformWorldToHClip(p);
                o.look = half2(saturate(half_ / wide * 2.6), ComputeFogFactor(o.positionCS.z));
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                half3 color = half3(.020h, .019h, .018h) * (BfFill(half3(0, 1, 0)) + BfSun() * .5h);
                return half4(BfFinish(color, i.world, i.look.y), i.look.x);
            }
            ENDHLSL
        }
    }
}
