// Builder lasers (ConstructionEffects): additive camera-facing strips and glow sprites, HDR so bloom picks
// them up. uv.x = metres along the beam, uv.y = 0..1 across; uv2.x = 0 beam, 1 glow sprite (uv = 0..1 square),
// 2 scanner fan (uv.x = 0 apex .. 1 scan line, uv.y = 0..1 across).
Shader "RTS/Build Beam"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Transparent" "Queue"="Transparent+10" "IgnoreProjector"="True" }
        Pass
        {
            Name "BuildBeam"
            Tags { "LightMode"="SRPDefaultUnlit" }
            Blend One One
            ZWrite Off
            ZTest LEqual
            Cull Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float _Unused;
            CBUFFER_END
            struct Attributes { float4 pos:POSITION; float2 uv:TEXCOORD0; float2 mode:TEXCOORD1; half4 color:COLOR; };
            struct Varyings { float4 pos:SV_POSITION; float2 uv:TEXCOORD0; float mode:TEXCOORD1; half4 color:COLOR; };
            Varyings Vert(Attributes v)
            {
                Varyings o;
                o.pos = TransformObjectToHClip(v.pos.xyz);
                o.uv = v.uv;
                o.mode = v.mode.x;
                o.color = v.color;
                return o;
            }
            half4 Frag(Varyings v):SV_Target
            {
                half flicker = .86h + .14h * sin(_Time.y * 53 + v.uv.x * 2.1);
                if (v.mode > 1.5)
                {
                    // Scanner fan: bright at the emitter, fading into a translucent wedge, brighter edges,
                    // a crisp scan line where it meets the work and faint bands running outwards.
                    float along = v.uv.x, across = v.uv.y;
                    half edges = exp(-pow(across * 12, 2)) + exp(-pow((1 - across) * 12, 2));
                    half body = lerp(.55h, .14h, smoothstep(0, 1, along));
                    half apex = exp(-along * 10) * 1.6h;
                    half scanLine = exp(-pow((1 - along) * 28, 2)) * 1.6h;
                    half bands = smoothstep(.75h, 1, frac(along * 5 - _Time.y * 2.2)) * .12h;
                    half a = body + apex + edges * .45h * (1 - along * .5h) + scanLine + bands;
                    return half4(v.color.rgb * a * flicker * v.color.a, 0);
                }
                if (v.mode > .5)
                {
                    float2 d = v.uv * 2 - 1;
                    float r2 = dot(d, d);
                    half glow = exp(-r2 * 5) * .55h + exp(-r2 * 38) * 2.2h;
                    return half4(v.color.rgb * glow * flicker * v.color.a, 0);
                }
                float across = abs(v.uv.y * 2 - 1);
                half core = exp(-across * across * 30);
                half halo = exp(-across * across * 3.5h) * .3h;
                // Energy pulses running from the builder to the building.
                half pulse = pow(saturate(sin(v.uv.x * 1.6 - _Time.y * 14) * .5h + .5h), 8);
                half3 rgb = v.color.rgb * (core * (1 + pulse * 1.6h) + halo * (1 + pulse * .8h)) * flicker;
                return half4(rgb * v.color.a, 0);
            }
            ENDHLSL
        }
    }
}
