// Tracers, shells, rocket flames, the line of a railgun and the thin smoke behind a shell (Beams.cs): one camera-facing strip each, in two instanced
// draws. The glowing ones only add light; they never get thinner than a few pixels, so a rifle round still shows from high up.
Shader "RTS/Beams"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Pass
        {
            Cull Off ZWrite Off ZTest LEqual
            Blend One OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Beam
            {
                float4 head;    // xyz, half width (m)
                float4 tail;    // xyz, half width (m)
                float4 core;    // colour of the hot centre, power (smoke: colour, opacity)
                float4 glow;    // colour around it, kind: 0 streak, 1 ball, 2 smoke (age at head, age at tail, seed; the part after
                                // the point * 1000 = metres of smoke before this piece), 3 even line, 4 line that fades out at its head
            };
            StructuredBuffer<Beam> _Beams;
            float _Haze;

            struct Varyings
            {
                float4 position : SV_POSITION;
                float3 at : TEXCOORD0;      // along (0 tail .. 1 head), across (-1..1), eye depth
                float along : TEXCOORD1;    // metres from the tail
                nointerpolation uint beam : TEXCOORD2;
            };

            Varyings Vert(uint vertex : SV_VertexID, uint instance : SV_InstanceID)
            {
                static const float2 Corners[6] = { float2(0,-1), float2(1,1), float2(1,-1), float2(0,-1), float2(0,1), float2(1,1) };
                Beam beam = _Beams[instance];
                float2 at = Corners[vertex];
                float3 right = UNITY_MATRIX_V[0].xyz, up = UNITY_MATRIX_V[1].xyz;
                float3 way = beam.head.xyz - beam.tail.xyz, here = lerp(beam.tail.xyz, beam.head.xyz, at.x);
                // Metres per pixel at this distance.
                float pixel = 2 * TransformWorldToHClip(here).w / (abs(UNITY_MATRIX_P._m11) * _ScreenParams.y);
                bool ball = beam.glow.w > .5 && beam.glow.w < 1.5, smoke = beam.glow.w > 1.5 && beam.glow.w < 2.9;
                float thick = max(lerp(beam.tail.w, beam.head.w, at.x), pixel * (smoke ? .9 : 1.7));
                float3 world;
                if (ball)
                    world = beam.head.xyz + (right * (at.x * 2 - 1) + up * at.y) * thick;
                else
                {
                    float3 side = cross(way, here - _WorldSpaceCameraPos);
                    side = dot(side, side) < 1e-8 ? right : normalize(side);
                    world = here + side * (at.y * thick);
                }
                Varyings o;
                o.position = TransformWorldToHClip(world);
                float4 pulled = TransformWorldToHClip(world + normalize(_WorldSpaceCameraPos - world) * .4);
                o.position.z = pulled.z / pulled.w * o.position.w;
                o.at = float3(ball ? at.x * 2 - 1 : at.x, at.y, o.position.w);
                o.along = at.x * length(way) + (smoke ? (beam.glow.w - 2) * 1000 : 0);
                o.beam = instance;
                return o;
            }

            float Hash(float2 p) { return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453); }
            float Noise(float2 p)
            {
                float2 i = floor(p), f = smoothstep(0, 1, frac(p));
                return lerp(lerp(Hash(i), Hash(i + float2(1,0)), f.x), lerp(Hash(i + float2(0,1)), Hash(i + 1), f.x), f.y);
            }

            half4 Frag(Varyings i) : SV_Target
            {
                Beam beam = _Beams[i.beam];
                float clear = lerp(1, saturate(i.at.z * unity_FogParams.z + unity_FogParams.w), _Haze);
                float x = i.at.x, y = i.at.y;
                if (beam.glow.w > 1.5 && beam.glow.w < 2.9)
                {
                    float age = lerp(beam.glow.y, beam.glow.x, x);
                    clip(min(age, 1 - age));
                    float2 p = float2(i.along * .9, y * .5 + beam.glow.z);
                    float wave = 1.7 * (.6 * Noise(p) + .4 * Noise(p * 2.3 + 5));
                    float f = min(.9, exp(-5 * y * y) * beam.core.w * pow(1 - age, 1.4) * wave);
                    return half4(lerp(unity_FogColor.rgb, beam.core.rgb, clear) * f, f);
                }
                float side, glow, power = beam.core.w;
                if (beam.glow.w > 2.9)
                {
                    side = exp(-26 * y * y);
                    glow = exp(-3.4 * abs(y)) * (1 - y * y);
                    if (beam.glow.w > 3.5) power *= saturate((1 - x) * 5);
                }
                else if (beam.glow.w > .5)
                {
                    float r2 = x * x + y * y;
                    side = exp(-7 * r2);
                    glow = exp(-3.2 * sqrt(r2)) * saturate(1 - r2);
                }
                else
                {
                    side = exp(-7 * y * y);
                    glow = exp(-3.2 * abs(y)) * (1 - y * y);
                    power *= pow(saturate(x), 1.6) * min((1 - x) * 9, 1);
                }
                return half4((beam.core.rgb * side + beam.glow.rgb * (glow * .22)) * (power * clear), 0);
            }
            ENDHLSL
        }
    }
}
