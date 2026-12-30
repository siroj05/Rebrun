Shader "RTS/Battlefield Scenery"
{
    // Houses, walls, wrecks, trunks and props of Cinder Reach. Photo layers in a texture array; every vertex says which layer and
    // which paint, how much plaster has come off (another layer shows underneath) and how sooty the place is.
    Properties { [NoScaleOffset] _Dummy("", 2D) = "white" {} }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Opaque" "Queue" = "Geometry" }
        HLSLINCLUDE
        #pragma target 4.5
        #include "Battlefield.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"
        #include "Items.hlsl"

        struct Attributes
        {
            float3 position : POSITION;
            float4 normal : NORMAL;
            float4 tangent : TANGENT;
            float4 paint : COLOR;           // occlusion, lost plaster, soot, random per piece
            float2 uv : TEXCOORD0;
            float4 info : TEXCOORD1;        // layer, paint, layer underneath, kind (1 glass, 2 embers, 3 wood of a tree) / 255
        };
        struct Placed { float3 world; float3 normal; float3 tangent; float seed; };

        Placed Place(Attributes v, uint instance)
        {
            Item o = _Items[_Shown[Slot(instance)]];
            Placed p;
            p.world = o.at + Turn(o.turn, v.position * o.scale);
            p.normal = Turn(o.turn, v.normal.xyz);
            p.tangent = Turn(o.turn, v.tangent.xyz);
            p.seed = o.seed;
            if (v.info.w * 255 > 2.5) p.world += Wind(p.world, v.position.y * o.scale, 0, o.seed);
            return p;
        }
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _LIGHT_COOKIES
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile_fog

            TEXTURE2D_ARRAY(_KitA); TEXTURE2D_ARRAY(_KitN); SAMPLER(sampler_KitA);
            float4 _KitTone[20];        // the natural colour of a layer
            float4 _KitPaint[48];       // eight choices for each paint: 1 walls, 2 wood, 3 roofs, 4 metal, 5 cloth

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 world : TEXCOORD0;
                half3 normal : TEXCOORD1;
                half3 tangent : TEXCOORD2;
                float4 uv : TEXCOORD3;          // uv, height above the foot, fog
                half4 paint : TEXCOORD4;
                nointerpolation half4 info : TEXCOORD5;
                nointerpolation half seed : TEXCOORD6;
            };

            Varyings Vert(Attributes v, uint instance : SV_InstanceID)
            {
                Placed p = Place(v, instance);
                Varyings o;
                o.world = p.world;
                o.positionCS = TransformWorldToHClip(p.world);
                o.normal = p.normal;
                o.tangent = p.tangent;
                o.uv = float4(v.uv, v.position.y, ComputeFogFactor(o.positionCS.z));
                o.paint = v.paint;
                o.info = round(v.info * 255);
                o.seed = p.seed;
                return o;
            }

            half4 Frag(Varyings i, bool front : SV_IsFrontFace) : SV_Target
            {
                int layer = (int)i.info.x, paint = (int)i.info.y, under = (int)i.info.z, kind = (int)i.info.w;
                half3 up = normalize(i.normal) * (front ? 1 : -1);
                half3 t = normalize(i.tangent - up * dot(i.tangent, up));
                half3 b = cross(t, up);         // v runs up a wall
                half4 a = SAMPLE_TEXTURE2D_ARRAY(_KitA, sampler_KitA, i.uv.xy, layer);
                half4 n = SAMPLE_TEXTURE2D_ARRAY(_KitN, sampler_KitA, i.uv.xy, layer);
                half4 noise = SAMPLE_TEXTURE2D(_BfNoise, sampler_linear_repeat, i.uv.xy * float2(.083, .087) + i.seed * 7);
                half4 grain = SAMPLE_TEXTURE2D(_BfNoise, sampler_linear_repeat, i.uv.xy * .41 + .3);
                half3 tone = _KitTone[layer].rgb;
                half gloss = _KitTone[layer].a;
                if (paint > 0) tone = _KitPaint[(paint - 1) * 8 + (int)(frac(i.seed * 5.37 + (paint == 1 ? 0 : i.paint.a * .37)) * 7.999)].rgb;
                tone *= .86h + .28h * i.paint.a;
                half3 color = a.rgb * 4 * tone;
                half2 bump = n.rg * 2 - 1;
                half rough = n.b, open = n.a;
                // Rain and dirt leave long streaks and dull patches.
                color *= .80h + .40h * noise.r;

                [branch] if (i.paint.g > .01h)
                {
                    // Lost plaster: ragged patches, their rim a little raised, the wall underneath.
                    half off = i.paint.g * 1.34h + (noise.b - .5h) * .95h + (grain.r - .5h) * .22h + (a.a - .5h) * .12h - .67h;
                    half bare = smoothstep(0, .025h, off);
                    half4 ua = SAMPLE_TEXTURE2D_ARRAY(_KitA, sampler_KitA, i.uv.xy, under);
                    half4 un = SAMPLE_TEXTURE2D_ARRAY(_KitN, sampler_KitA, i.uv.xy, under);
                    half rim = smoothstep(-.07h, 0, off) * (1 - bare), foot = bare * (1 - smoothstep(.0h, .10h, off));
                    color = lerp(color * (1 + .22h * rim), ua.rgb * 4 * _KitTone[under].rgb * (1 - .42h * foot), bare);
                    bump = lerp(bump, un.rg * 2 - 1, bare);
                    rough = lerp(rough, un.b, bare);
                    open = lerp(open, un.a * (1 - .4h * foot), bare);
                }
                half soot = saturate(i.paint.b * 1.35h + (noise.g - .5h) * .8h * i.paint.b + (grain.g - .5h) * .3h * i.paint.b);
                color *= lerp(1, .13h, soot * soot * (3 - 2 * soot));
                // Mud splashed up from the ground, green at the foot of walls that stay wet.
                half splash = smoothstep(1.15h, .05h, i.uv.z + (noise.a - .5h) * 1.1h) * (kind == 0 ? .74h : .4h) * saturate(1 - abs(up.y));
                color = lerp(color, half3(.082h, .064h, .044h) * (.7h + .6h * grain.b), splash);

                half3 normal = normalize(t * bump.x + b * bump.y + up);
                half metal = 0, smooth = (1 - rough) * gloss, through = 0;
                half3 glow = 0;
                if (kind == 1)
                {
                    color = half3(.018h, .021h, .022h) * (.6h + noise.r);
                    smooth = .93h;
                    normal = normalize(up + (t * (grain.r - .5h) + b * (grain.g - .5h)) * .035h);
                }
                else if (kind == 2)
                {
                    half heat = smoothstep(.58h, .92h, noise.b * .6h + grain.r * .45h) * (.75h + .25h * sin(_BfWind.w * 2.1 + noise.r * 20));
                    glow = half3(4.2h, .95h, .12h) * heat * heat;
                }
                // Roofs and ledges are damp and hold some snow in winter.
                smooth = saturate(smooth + .10h * saturate(up.y) * (noise.g > .5h ? 1 : .4h));
                half white = _BfSnow * smoothstep(.35h, .62h, normal.y + (grain.r - .5h) * .3h);
                color = lerp(color, half3(.72h, .75h, .80h), white);

                BfPoint p = (BfPoint)0;
                p.position = i.world;
                p.normal = normal;
                p.view = GetWorldSpaceNormalizeViewDir(i.world);
                p.albedo = color;
                p.smooth = lerp(smooth, .25h, white);
                p.metal = metal;
                p.occlusion = open * i.paint.r;
                p.sun = 1;
                p.screen = GetNormalizedScreenSpaceUV(i.positionCS);
                return half4(BfFinish(BfLight(p) + glow, i.world, i.uv.w), 1);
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
            float4 Vert(Attributes v, uint instance : SV_InstanceID) : SV_POSITION
            {
                Placed p = Place(v, instance);
                return ShadowClip(p.world, p.normal);
            }
            half4 Frag() : SV_Target { return 0; }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ColorMask R
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            float4 Vert(Attributes v, uint instance : SV_InstanceID) : SV_POSITION { return TransformWorldToHClip(Place(v, instance).world); }
            half Frag(float4 position : SV_POSITION) : SV_Target { return position.z; }
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            struct Varyings { float4 positionCS : SV_POSITION; half3 normal : TEXCOORD0; };
            Varyings Vert(Attributes v, uint instance : SV_InstanceID)
            {
                Placed p = Place(v, instance);
                Varyings o;
                o.positionCS = TransformWorldToHClip(p.world);
                o.normal = p.normal;
                return o;
            }
            half4 Frag(Varyings i, bool front : SV_IsFrontFace) : SV_Target { return half4(normalize(i.normal) * (front ? 1 : -1), 0); }
            ENDHLSL
        }
    }
}
