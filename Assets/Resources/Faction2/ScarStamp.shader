// Stamps one explosion scar into the map-wide scar texture (ScarMap.cs). Procedural, no source art:
// a ragged scorched blot with radial soot streaks, a smooth crater bowl, a clumpy ring of thrown soil and a
// low rim. Output R soot, G crater depth (0..1 of 1.1 m), B churned soil, A rim height. Blend Max, so marks
// pile up without ever washing each other out. uv = 0..1 over the stamp quad.
// _Stamp = seed x, seed y, crater depth 0..1, soot strength 0..1. _Shape.x = bowl radius (fraction of the stamp).
Shader "Hidden/RTS/Scar Stamp"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Blend One One
            BlendOp Max
            ZWrite Off
            ZTest Always
            Cull Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float4 _Stamp;
                float4 _Shape;
            CBUFFER_END
            struct Attributes { float4 pos:POSITION; float2 uv:TEXCOORD0; };
            struct Varyings { float4 pos:SV_POSITION; float2 uv:TEXCOORD0; };
            Varyings Vert(Attributes v)
            {
                Varyings o;
                o.pos = TransformObjectToHClip(v.pos.xyz);
                o.uv = v.uv;
                return o;
            }
            float Hash(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }
            float Noise(float2 p)
            {
                float2 i = floor(p), f = frac(p);
                f = f * f * (3 - 2 * f);
                return lerp(lerp(Hash(i), Hash(i + float2(1, 0)), f.x),
                            lerp(Hash(i + float2(0, 1)), Hash(i + 1), f.x), f.y);
            }
            float Fbm(float2 p)
            {
                float s = 0, a = .5;
                for (int k = 0; k < 4; k++) { s += a * Noise(p); p = p * 2.03 + 17.1; a *= .5; }
                return s;
            }
            half4 Frag(Varyings v):SV_Target
            {
                float2 q = v.uv * 2 - 1;
                float d = length(q);
                float2 seed = _Stamp.xy;
                float2 dir = q / max(d, 1e-4);
                // Ragged outline: the radius wobbles with direction.
                float rr = d / (.72 + .4 * Fbm(dir * 2.3 + seed));
                float grain = Fbm(q * 7 + seed * 3);
                // Soot streaks thrown out radially (noise around the circle, 9 lobes).
                float angle = atan2(q.y, q.x) / 6.2831853 + .5;
                float lobes = Noise(float2(angle * 9, seed.x * 3.1)) * .6 + Noise(float2(angle * 23, seed.y * 2.7)) * .4;
                float streaks = pow(saturate(lobes * 1.35 - .15), 2.2);
                float bowlR = _Shape.x;
                // Bowl: steep walls, rounded floor.
                float bowl = saturate(1 - pow(saturate(rr / bowlR), 2.4));
                float core = 1 - smoothstep(bowlR * .6, bowlR * 1.9, rr);
                float flare = (1 - smoothstep(bowlR, 1, rr)) * streaks * 1.4;
                float soot = saturate(max(core, flare) * (.55 + .6 * grain)) * _Stamp.w;
                // Thrown soil: clumpy ring just outside the bowl plus a little in it.
                float ring = smoothstep(bowlR * .75, bowlR * 1.1, rr) * (1 - smoothstep(bowlR * 1.15, bowlR * 2.6, rr));
                float clumps = smoothstep(.42, .7, Fbm(q * 11 + seed * 5));
                float soil = saturate(ring * (.35 + .9 * clumps) + bowl * .5) * saturate(_Stamp.z * 4);
                // Lip: a raised bank right at the bowl edge, lumpy, tailing off outwards.
                float lip = exp(-pow((rr - bowlR * 1.08) / (bowlR * .32), 2));
                float tail = exp(-pow((rr - bowlR * 1.4) / (bowlR * .7), 2)) * .35;
                float rim = saturate(max(lip, tail) * (.6 + .5 * clumps)) * saturate(_Stamp.z * 2.5);
                // Keep everything inside the quad.
                float fade = 1 - smoothstep(.86, 1, d);
                return half4(soot, bowl * _Stamp.z, soil, rim) * fade;
            }
            ENDHLSL
        }
    }
}
