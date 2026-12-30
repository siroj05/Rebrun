Shader "RTS/Battlefield Plants"
{
    // Crowns, bushes, reeds and grass of Cinder Reach: cards with pictures of real plants (blender-assets/peta/cinder-reach/kartu.py).
    // _GRASS: tufts placed by Scenery.compute around the view.
    Properties
    {
        [NoScaleOffset] _PlantsA("Colour and shape", 2D) = "white" {}
        [NoScaleOffset] _PlantsN("Normal, hollow, shape", 2D) = "bump" {}
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "TransparentCutout" "Queue" = "AlphaTest" }
        Cull Off
        HLSLINCLUDE
        #pragma target 4.5
        #pragma multi_compile_local _ _GRASS
        #include "Battlefield.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"
        #include "Items.hlsl"
        TEXTURE2D(_PlantsA); TEXTURE2D(_PlantsN); SAMPLER(sampler_PlantsA);
        TEXTURE2D(_Tint);

        struct Attributes
        {
            float3 position : POSITION;
            float4 normal : NORMAL;
            float4 tangent : TANGENT;
            float4 paint : COLOR;           // occlusion, brightness, hue, random per card
            float2 uv : TEXCOORD0;
            float4 info : TEXCOORD1;        // how loose it hangs, phase, light let through, unused
        };
        struct Placed { float3 world; float3 normal; float3 tangent; float seed, shade; float4 soil; };

        Placed Place(Attributes v, uint instance)
        {
            Placed p;
        #if defined(_GRASS)
            Tuft o = _Tufts[Slot(instance)];
            float2x2 m = float2x2(o.look.x, o.look.y, -o.look.y, o.look.x);
            float3 q = v.position * o.at.w;
            q.xz = mul(m, q.xz);
            p.world = o.at.xyz + q;
            p.normal = float3(v.normal.x, v.normal.y, v.normal.z);
            p.normal.xz = mul(m, p.normal.xz);
            p.tangent = float3(mul(m, v.tangent.xz), 0).xzy;
            p.seed = o.look.z;
            p.shade = o.look.w;
            p.soil = o.soil;
            p.world += Wind(o.at.xyz, 0, v.info.x * o.at.w * 1.6, o.look.z);
        #else
            Item o = _Items[_Shown[Slot(instance)]];
            p.world = o.at + Turn(o.turn, v.position * o.scale);
            p.normal = Turn(o.turn, v.normal.xyz);
            p.tangent = Turn(o.turn, v.tangent.xyz);
            p.seed = o.seed;
            p.shade = 1;
            p.soil = 0;
            p.world += Wind(p.world, v.position.y * o.scale, v.info.x * o.scale, o.seed + v.info.y);
        #endif
            return p;
        }
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            AlphaToMask On
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _LIGHT_COOKIES
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile_fog

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 world : TEXCOORD0;
                half3 normal : TEXCOORD1;
                half3 tangent : TEXCOORD2;
                float3 uv : TEXCOORD3;
                half4 paint : TEXCOORD4;
                nointerpolation half3 look : TEXCOORD5;      // seed, shade, light let through
                nointerpolation half4 soil : TEXCOORD6;      // grass: colour of the ground below, how much of it shows
            };

            Varyings Vert(Attributes v, uint instance : SV_InstanceID)
            {
                Placed p = Place(v, instance);
                Varyings o;
                o.world = p.world;
                o.positionCS = TransformWorldToHClip(p.world);
                o.normal = p.normal;
                o.tangent = p.tangent;
                o.uv = float3(v.uv, ComputeFogFactor(o.positionCS.z));
                o.paint = v.paint;
                o.look = half3(p.seed, p.shade, v.info.z);
                o.soil = p.soil;
                return o;
            }

            half4 Frag(Varyings i, bool front : SV_IsFrontFace) : SV_Target
            {
                half4 a = SAMPLE_TEXTURE2D(_PlantsA, sampler_PlantsA, i.uv.xy);
                half shape = saturate((a.a - .42h) / max(fwidth(a.a), .04h) + .5h);
                clip(shape - .05h);
                half4 n = SAMPLE_TEXTURE2D(_PlantsN, sampler_PlantsA, i.uv.xy);
                // The crown's round shape carries the light, the picture only roughens it.
                half3 up = normalize(i.normal), t = normalize(i.tangent - up * dot(i.tangent, up)), b = cross(t, up);
                half2 bump = n.rg * 2 - 1;
                half3 normal = normalize(up + (t * bump.x + b * bump.y) * .62h);
                half3 color = a.rgb;
            #if defined(_GRASS)
                // Grass wears the colour of the meadow it stands in: the same picture around another mean (paint.gba: the card's own mean x 2).
                half3 tint = SAMPLE_TEXTURE2D_LOD(_Tint, sampler_linear_clamp, BfUv(i.world.xz), 1).rgb * 2;
                half3 own = color * lerp(1, tint, .8h) * lerp(half3(1.0h, .98h, .96h), half3(1.12h, .97h, .88h), i.look.x);
                own = lerp(dot(own, half3(.3h, .59h, .11h)).xxx, own, .84h);
                half3 like = clamp(color / max(i.paint.gba * .5h, .004h), .3h, 2.2h) * i.soil.rgb * 1.12h;
                color = lerp(own, like, i.soil.a) * i.look.y;
            #else
                // Every tree has its own shade of autumn.
                half3 warm = lerp(half3(.80h, 1.04h, .92h), half3(1.16h, .92h, .78h), i.look.x);
                color *= warm * (.76h + .38h * frac(i.look.x * 7.3h)) * (.55h + .9h * i.paint.g) * (.86h + .28h * i.paint.a);
                color = lerp(dot(color, half3(.3h, .59h, .11h)).xxx, color, .86h);
            #endif
                half white = _BfSnow * smoothstep(.1h, .8h, normal.y + bump.y * .5h) * .8h;
                color = lerp(color, half3(.7h, .73h, .78h), white);
                BfPoint p = (BfPoint)0;
                p.position = i.world;
                p.normal = normal;
                p.view = GetWorldSpaceNormalizeViewDir(i.world);
                p.albedo = color;
                p.smooth = .16h;
            #if defined(_GRASS)
                p.occlusion = (.45h + .55h * i.paint.r) * lerp(.8h, 1, n.b);      // the meadow around a tuft is not dark either
            #else
                p.occlusion = i.paint.r * lerp(.55h, 1, n.b);
            #endif
                p.sun = 1;
                p.through = i.look.z * .85h;
                p.screen = GetNormalizedScreenSpaceUV(i.positionCS);
                return half4(BfFinish(BfLight(p), i.world, i.uv.z), shape);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ColorMask 0
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; };
            Varyings Vert(Attributes v, uint instance : SV_InstanceID)
            {
                Placed p = Place(v, instance);
                Varyings o;
                o.positionCS = ShadowClip(p.world, p.normal * .2);
                o.uv = v.uv;
                return o;
            }
            half4 Frag(Varyings i) : SV_Target
            {
                clip(SAMPLE_TEXTURE2D(_PlantsA, sampler_PlantsA, i.uv).a - .42h);
                return 0;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; half3 normal : TEXCOORD1; };
            Varyings Vert(Attributes v, uint instance : SV_InstanceID)
            {
                Placed p = Place(v, instance);
                Varyings o;
                o.positionCS = TransformWorldToHClip(p.world);
                o.uv = v.uv;
                o.normal = p.normal;
                return o;
            }
            half4 Frag(Varyings i) : SV_Target
            {
                clip(SAMPLE_TEXTURE2D(_PlantsA, sampler_PlantsA, i.uv).a - .42h);
                return half4(normalize(i.normal), 0);
            }
            ENDHLSL
        }
    }
}
