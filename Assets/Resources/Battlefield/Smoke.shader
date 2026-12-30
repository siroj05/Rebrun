Shader "RTS/Battlefield Smoke"
{
    // Smoke of the burning ruins: puffs lit from six sides (blender-assets/peta/cinder-reach/asap.py), always drawn youngest first.
    Properties
    {
        [NoScaleOffset] _SmokeA("Light from right, left, above; thickness", 2D) = "black" {}
        [NoScaleOffset] _SmokeB("Light from below, front, behind", 2D) = "black" {}
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Transparent" "Queue" = "Transparent+20" }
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
            TEXTURE2D(_SmokeA); TEXTURE2D(_SmokeB); SAMPLER(sampler_SmokeA);

            struct Attributes { float3 foot : POSITION; float4 puff : TEXCOORD0; float2 fire : TEXCOORD1; };    // corner x, y, number, puffs; size, seed
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 world : TEXCOORD0;
                float2 uv : TEXCOORD1;
                nointerpolation half4 look : TEXCOORD2;         // age, thickness, cosine, sine
                half2 low : TEXCOORD3;                          // metres above the ground, fog
                nointerpolation float2 cell : TEXCOORD4;
            };

            Varyings Vert(Attributes v)
            {
                float size = v.fire.x, life = 17 + 7 * size, step = _BfWind.w / life * v.puff.w + v.fire.y * 31;
                float age = (v.puff.z + frac(step)) / v.puff.w, born = floor(step) - v.puff.z;
                float4 dice = frac(sin(float4(born, born + 17.3, born + 41.9, born + 73.1) * 12.9898 + v.fire.y * 97) * 43758.5453);
                // Up at first, then more and more with the wind.
                float t = age * life;
                float3 at = v.foot;
                at.y += size * (.6 + 26 * (1 - exp(-t * .075)) + t * .35);
                float drift = size * (.05 * t * t * .5 + .35 * t) * (.8 + .4 * dice.x);
                float sway = sin(t * .45 + v.fire.y * 20 + _BfWind.w * .11) * .05 * t;
                at.xz += _BfWind.xy * drift + float2(-_BfWind.y, _BfWind.x) * sway;
                at.xz += (dice.yz - .5) * size * (1.1 + .22 * t);
                float wide = size * (1.1 + 7.2 * pow(age, .8)) * (.8 + .45 * dice.w);
                float3 right = UNITY_MATRIX_V[0].xyz, up = UNITY_MATRIX_V[1].xyz;
                Varyings o;
                o.world = at + (right * v.puff.x + up * v.puff.y) * wide;
                o.positionCS = TransformWorldToHClip(o.world);
                float2 cell = float2(floor(dice.x * 4), floor(dice.y * 4));
                float fade = smoothstep(0, .05, age) * (1 - smoothstep(.35, 1, age));
                float turn = (dice.z - .5) * 2.4 + t * (dice.w - .5) * .09, s, c;
                sincos(turn, s, c);
                o.uv = float2(c * v.puff.x - s * v.puff.y, s * v.puff.x + c * v.puff.y);        // the picture turns inside its card
                o.cell = cell;
                o.look = half4(age, fade * lerp(.72, .22, sqrt(age)), c, s);
                o.low = half2(o.world.y - v.foot.y, ComputeFogFactor(o.positionCS.z));
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                clip(.99 - max(abs(i.uv.x), abs(i.uv.y)));
                float2 uv = (i.cell + i.uv * .5 + .5) * .25;
                half4 a = SAMPLE_TEXTURE2D(_SmokeA, sampler_SmokeA, uv), b = SAMPLE_TEXTURE2D(_SmokeB, sampler_SmokeA, uv);
                half age = i.look.x;
                half thick = saturate(a.a * 1.15h - age * .22h) * i.look.y * smoothstep(0, 1.6h, i.low.x + .5h);
                thick *= saturate((1 - dot(i.uv, i.uv)) * 4);           // a turned picture must not end at the edge of its card
                clip(thick - .004h);
                // The sun in the frame of the picture.
                float3 sun = _MainLightPosition.xyz;
                half3 l = half3(dot(sun, UNITY_MATRIX_V[0].xyz), dot(sun, UNITY_MATRIX_V[1].xyz), dot(sun, UNITY_MATRIX_V[2].xyz));
                l.xy = half2(i.look.z * l.x - i.look.w * l.y, i.look.w * l.x + i.look.z * l.y);
                half3 q = l * l;
                half lit = q.x * (l.x > 0 ? a.r : a.g) + q.y * (l.y > 0 ? a.b : b.r) + q.z * (l.z > 0 ? b.g : b.b);
                half sky = .45h * a.b + .35h * b.g + .10h * (a.r + a.g);
                half3 soot = lerp(half3(.022h, .020h, .018h), half3(.105h, .102h, .098h), saturate(age * 1.3h));
                half3 color = soot * (BfSun() * lit * 1.25h + BfFill(half3(0, 1, 0)) * sky * 1.2h);
                color += half3(1.5h, .42h, .07h) * b.r * saturate(1 - age * 16) * .55h;          // the fire below
                color = BfFinish(color, i.world, i.low.y);
                return half4(color * thick, thick);
            }
            ENDHLSL
        }
    }
}
