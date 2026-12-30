Shader "RTS/Battlefield Flame"
{
    // Low flames in the ruins and wrecks that still burn. Shape and flicker come from the shared noise, no picture of their own.
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Transparent" "Queue" = "Transparent+18" }
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Blend One OneMinusSrcAlpha, Zero One
            ZWrite Off
            Cull Off
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fog
            #include "Battlefield.hlsl"

            struct Attributes { float3 foot : POSITION; float4 card : TEXCOORD0; float2 fire : TEXCOORD1; };    // corner x, y; height, seed; -
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 world : TEXCOORD0;
                float2 uv : TEXCOORD1;
                nointerpolation half2 seed : TEXCOORD2;
                half fog : TEXCOORD3;
            };

            Varyings Vert(Attributes v)
            {
                float t = _BfWind.w, seed = v.card.w;
                float tall = v.card.z * (.82 + .22 * sin(t * 2.3 + seed * 40) + .14 * sin(t * 5.9 + seed * 71));
                float3 right = normalize(UNITY_MATRIX_V[0].xyz);
                // Upright, but never thinner than a third when seen from above.
                float3 up = normalize(float3(0, 1, 0) + UNITY_MATRIX_V[1].xyz * .55);
                Varyings o;
                o.world = v.foot + right * v.card.x * v.card.z * .46 + up * v.card.y * tall;
                o.world.xz += _BfWind.xy * v.card.y * v.card.y * tall * .28;
                o.positionCS = TransformWorldToHClip(o.world);
                o.uv = v.card.xy;
                o.seed = half2(seed, v.fire.x);
                o.fog = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                float t = _BfWind.w;
                float2 at = float2(i.uv.x * .11 + i.seed.x * 7.3, i.uv.y * .17 - t * .21);
                half4 a = SAMPLE_TEXTURE2D(_BfNoise, sampler_linear_repeat, at);
                half4 b = SAMPLE_TEXTURE2D(_BfNoise, sampler_linear_repeat, at * 2.3 + float2(.37, -t * .19));
                half y = i.uv.y, x = i.uv.x + ((a.g - .5h) * 1.5h + (b.r - .5h) * .6h) * y;
                half wide = .80h * sqrt(saturate(1 - y)) * (.55h + .45h * smoothstep(0, .16h, y));
                half body = 1 - smoothstep(wide * .25h, wide, abs(x));
                half heat = body * (1.32h - .95h * y) + (a.r - .5h) * 1.5h + (b.g - .5h) * .9h - .34h;
                half shown = smoothstep(.02h, .62h, heat) * smoothstep(0, .12h, y);
                shown *= shown * (1.7h - .7h * shown);
                clip(shown - .01h);
                half3 color = lerp(half3(.80h, .11h, .012h), half3(1.45h, .50h, .07h), smoothstep(.10h, .60h, heat));
                color = lerp(color, half3(1.8h, 1.02h, .34h), smoothstep(.62h, 1.10h, heat));
                color = BfFinish(color, i.world, i.fog);
                return half4(color * shown, shown * .45h);
            }
            ENDHLSL
        }
    }
}
