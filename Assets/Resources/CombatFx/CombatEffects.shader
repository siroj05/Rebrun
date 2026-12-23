Shader "RTS/Combat Effects"
{
    Properties
    {
        _MainTex("Atlas", 2D) = "white" {}
        _Color("Tint", Color) = (1,1,1,1)
        _Mode("0: mesh, 1: cloud, 2: fire, 3: atlas, 4: projectile", Float) = 0
        _Glint("Launch reflection", Float) = 0
        _Grid("Atlas Grid", Vector) = (1,1,0,0)
        _Tile("Atlas Frame", Float) = 0
        _Glow("HDR glow (lets hot effects reach bloom)", Float) = 1
        _TintRgb("Atlas: multiply by the tint colour (0 = alpha only)", Float) = 0
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent" "RenderType"="Transparent" }
        Pass
        {
            Cull Off ZWrite Off
            Blend One OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_TexelSize, _Color, _Grid;
                float _Mode, _Tile, _Glint, _Glow, _TintRgb;
            CBUFFER_END

            struct Attributes
            {
                float4 position : POSITION;
                float3 normal : NORMAL;
                half4 color : COLOR;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Varyings
            {
                float4 position : SV_POSITION;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
                float3 normal : TEXCOORD1;
                float3 world : TEXCOORD2;
            };
            Varyings Vert(Attributes v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                Varyings o;
                o.world = TransformObjectToWorld(v.position.xyz);
                o.position = TransformWorldToHClip(o.world);
                o.normal = TransformObjectToWorldNormal(v.normal);
                o.color = v.color * _Color;
                o.uv = v.uv;
                return o;
            }

            float Hash(float2 p) { return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453); }
            float Noise(float2 p)
            {
                float2 i = floor(p), f = smoothstep(0, 1, frac(p));
                return lerp(lerp(Hash(i), Hash(i + float2(1,0)), f.x),
                    lerp(Hash(i + float2(0,1)), Hash(i + 1), f.x), f.y);
            }
            float Noise3(float3 p)
            {
                float3 i = floor(p), f = smoothstep(0, 1, frac(p));
                return lerp(Noise(i.xy + i.z * 17 + f.xy), Noise(i.xy + (i.z + 1) * 17 + f.xy), f.z);
            }
            half4 Atlas(float tile, float2 uv)
            {
                float2 cell = float2(fmod(tile, _Grid.x), _Grid.y - 1 - floor(tile / _Grid.x));
                float2 inset = _MainTex_TexelSize.xy * .5;
                float2 local = _Grid.y == 8 ? clamp(uv / _Grid.xy, inset, 1 / _Grid.xy - inset)
                                           : inset + uv * (1 / _Grid.xy - 2 * inset);
                half4 rgba = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, cell / _Grid.xy + local);
                return half4(rgba.rgb * rgba.a, rgba.a);
            }
            half4 Frag(Varyings i) : SV_Target
            {
                if (_Mode > 3.5)
                {
                    half3 n = normalize(i.normal);
                    half3 view = GetWorldSpaceNormalizeViewDir(i.world);
                    half facing = dot(n, view);
                    clip(facing);
                    Light sun = GetMainLight();
                    half diffuse = saturate(dot(n, sun.direction));
                    half spec = pow(saturate(dot(reflect(-sun.direction, n), view)), 24) * 2.2;
                    half3 steel = half3(.29, .32, .34) * (.65 + diffuse * .45) + sun.color * spec;
                    half3 flash = half3(1.6, 1.17, .67) * _Glint * pow(facing, 3);
                    return half4(steel + flash, 1);
                }
                if (_Mode > 2.5)
                {
                    float tile = floor(_Tile);
                    half4 sampled = lerp(Atlas(tile, i.uv), Atlas(min(tile + 1, _Grid.x * _Grid.y - 1), i.uv), frac(_Tile))
                        * i.color.a;
                    // Elite Raider F1 red SMG flash (user 2026-12-20): the baked white-hot flash takes the tint colour.
                    sampled.rgb *= lerp(half3(1, 1, 1), i.color.rgb, _TintRgb) * _Glow;
                    return sampled;
                }
                half alpha = i.color.a;
                half3 rgb = i.color.rgb;
                if (_Mode > 1.5)
                {
                    float3 n = normalize(i.normal);
                    float facing = saturate(dot(n, GetWorldSpaceNormalizeViewDir(i.world)));
                    float edge = sqrt(1 - facing * facing);
                    float3 p = n * 4.2 + i.world * .11;
                    float grain = .57 * Noise3(p) + .28 * Noise3(p * 2.03 + 3.1) + .15 * Noise3(p * 4.12 + 7.7);
                    float shape = edge + (grain - .5) * 1.25 * smoothstep(.15, .85, edge) + (1 - alpha) * .42;
                    alpha *= 1 - smoothstep(.55, .99, shape);
                    rgb *= .75 + facing * .45 + grain * .24;
                }
                else if (_Mode > .5)
                {
                    float2 p = i.uv * 2 - 1;
                    float n = Noise(p * 3) * .55 + Noise(p * 7 + 4) * .30 + Noise(p * 15 + 7) * .15;
                    alpha *= (1 - smoothstep(.25, 1, length(p) + (n - .5) * .4)) * (.6 + .4 * n);
                    rgb *= .72 + .4 * n;
                }
                clip(alpha - .004);
                rgb *= _Glow;
                return half4(rgb * alpha, alpha);
            }
            ENDHLSL
        }
    }
}
