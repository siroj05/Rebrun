Shader "RTS/Battlefield Water"
{
    // The river of Cinder Reach: slow, full of silt, clear only at the very edge. Depth and current come with the mesh (Battlefield.cs).
    Properties { [NoScaleOffset] _Dummy("", 2D) = "white" {} }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Transparent" "Queue" = "Transparent-300" }
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha, Zero One
            ZWrite Off
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _LIGHT_COOKIES
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fog
            #include "Battlefield.hlsl"

            struct Attributes { float3 position : POSITION; float4 flow : TEXCOORD0; };     // depth, current x, z, speed
            struct Varyings { float4 positionCS : SV_POSITION; float3 world : TEXCOORD0; float4 flow : TEXCOORD1; half fog : TEXCOORD2; };

            Varyings Vert(Attributes v)
            {
                Varyings o;
                o.world = v.position;
                o.positionCS = TransformWorldToHClip(v.position);
                o.flow = v.flow;
                o.fog = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            // Ripples carried along by the current: two copies that take turns, so they never stretch.
            half4 Ripples(float2 at, float2 current, float size, float period)
            {
                float t = _BfWind.w / period, f0 = frac(t), f1 = frac(t + .5);
                half4 a = SAMPLE_TEXTURE2D(_BfNoise, sampler_linear_repeat, (at - current * (f0 * period)) / size + floor(t) * .37);
                half4 b = SAMPLE_TEXTURE2D(_BfNoise, sampler_linear_repeat, (at - current * (f1 * period)) / size + floor(t + .5) * .37 + .5);
                return lerp(a, b, abs(1 - 2 * f0));
            }

            half4 Frag(Varyings i) : SV_Target
            {
                float2 at = i.world.xz;
                float depth = i.flow.x;
                float2 current = normalize(i.flow.yz + 1e-4) * i.flow.w;
                half4 r0 = Ripples(at, current, 27, 9), r1 = Ripples(at.yx, current.yx, 7.7, 5), r2 = Ripples(at, current * 1.2, 2.3, 2.4);
                float pixel = length(fwidth(at));
                half2 slope = (r0.rg - .5h) * .16h + (r1.gr - .5h) * .20h + (r2.rg - .5h) * .22h * saturate(1.3h - pixel * 2.4h);
                slope *= (.5h + .6h * saturate(i.flow.w)) * lerp(1, .35h, saturate(pixel * 1.1h - .1h));
                half3 normal = normalize(half3(slope.x, 1, slope.y));
                half3 view = GetWorldSpaceNormalizeViewDir(i.world);
                half facing = saturate(dot(normal, view));
                half fresnel = .05h + .95h * pow(1 - facing, 4);       // a little more sky than real water: the camera looks down steeply

                Light sun = GetMainLight(TransformWorldToShadowCoord(i.world), i.world, half4(1, 1, 1, 1));
                sun.color *= _BfSun;
                half lit = sun.shadowAttenuation;
                half silt = r0.b * .6h + r1.b * .4h;
                half3 body = lerp(half3(.030h, .034h, .026h), half3(.066h, .064h, .044h), silt * silt * 1.3h);
                half3 color = body * (BfFill(half3(0, 1, 0)) + sun.color * (lit * saturate(sun.direction.y)) * .75h);
                half3 bounced = reflect(-view, normal);
                bounced.y = abs(bounced.y);
                color = lerp(color, BfMirror(bounced, .08h), fresnel * .92h);
                half glint = pow(saturate(dot(normal, normalize(view + sun.direction))), 240) * 1.1h;
                color += sun.color * (glint * lit);

                // Foam where the water runs thin, along the banks and over the fords.
                half edge = 1 - smoothstep(.02, .30, depth);
                half rush = (1 - smoothstep(.25, .75, depth)) * saturate(i.flow.w - .5h);
                half foam = smoothstep(.62h, .84h, r2.a * .45h + r1.a * .40h + r0.a * .30h + edge * .05h - .04h) * saturate(edge * .5h + rush * .8h);
                color = lerp(color, half3(.36h, .36h, .33h) * (BfFill(half3(0, 1, 0)) + sun.color * lit * .5h), foam * .55h);

                half alpha = saturate(1 - exp(-max(depth, 0) * 3.1));
                alpha = saturate(max(alpha, foam * .7h) * smoothstep(0, .05, depth) + fresnel * .3h * smoothstep(0, .05, depth));
                return half4(BfFinish(color, i.world, i.fog), alpha);
            }
            ENDHLSL
        }
    }
}
