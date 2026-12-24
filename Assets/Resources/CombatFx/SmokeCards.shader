// Smoke, dust and fire cards recorded from our own gas simulations (blender-assets/efek/efek-tempur-3: kartu.py, halaman.py).
// One instanced draw for every explosion, muzzle blast, hit and rocket tail on screen (SmokeCards.cs), sorted back to front there.
// The pages hold the finished light (game sun, sky, fire) multiplied by the coverage, divided by the peak of each tile.
// Between the cards lie the halos: the light of a fire on the dust in the air around it.
Shader "RTS/Smoke Cards"
{
    Properties
    {
        [NoScaleOffset] _Page0("Page 0", 2D) = "black" {}
        [NoScaleOffset] _Page1("Page 1", 2D) = "black" {}
        [NoScaleOffset] _Page2("Page 2", 2D) = "black" {}
        [NoScaleOffset] _Page3("Page 3", 2D) = "black" {}
        [NoScaleOffset] _Page4("Page 4", 2D) = "black" {}
        [NoScaleOffset] _Page5("Page 5", 2D) = "black" {}
        [NoScaleOffset] _Page6("Page 6", 2D) = "black" {}
        [NoScaleOffset] _Page7("Page 7", 2D) = "black" {}
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent-10" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Pass
        {
            Cull Off ZWrite Off ZTest LEqual
            Blend One OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            struct Tile
            {
                float4 rect;    // left, bottom, right, top on the card (m), measured from the contact point or the muzzle
                float4 uv;      // the same corners in the page
                float4 page;    // page, brightest value of the tile
            };
            struct Card
            {
                float4 anchor;  // xyz, scale (halo: radius in m)
                float4 turn;    // cos and sin of the turn in the card plane, mirror (1 / -1), pull toward the camera (m)
                float4 look;    // tile A (-1 = halo), tile B, blend, opacity
                float4 tint;    // flame tint, strength of the tint (halo: its light)
                float4 more;    // softness against the scene (m)
            };
            StructuredBuffer<Tile> _Tiles;
            StructuredBuffer<Card> _Cards;
            float _Haze;

            TEXTURE2D(_Page0); TEXTURE2D(_Page1); TEXTURE2D(_Page2); TEXTURE2D(_Page3);
            TEXTURE2D(_Page4); TEXTURE2D(_Page5); TEXTURE2D(_Page6); TEXTURE2D(_Page7);
            SAMPLER(sampler_Page0);

            struct Varyings
            {
                float4 position : SV_POSITION;
                float4 at : TEXCOORD0;      // place inside tile A (xy) and tile B (zw), 0..1; halo: -1..1 in xy
                float2 depth : TEXCOORD1;   // eye depth of the card, softness (m)
                nointerpolation uint card : TEXCOORD2;
            };

            Varyings Vert(uint vertex : SV_VertexID, uint instance : SV_InstanceID)
            {
                static const float2 Corners[6] = { float2(0,0), float2(1,1), float2(1,0), float2(0,0), float2(0,1), float2(1,1) };
                Card card = _Cards[instance];
                Varyings o;
                float2 at = Corners[vertex];
                if (card.look.x < 0)
                {
                    at = at * 2 - 1;
                    o.at = at.xyxy;
                }
                else
                {
                    float4 a = _Tiles[(uint)card.look.x].rect, b = _Tiles[(uint)card.look.y].rect;
                    at = lerp(min(a.xy, b.xy), max(a.zw, b.zw), at);
                    o.at = float4((at - a.xy) / max(a.zw - a.xy, 1e-4), (at - b.xy) / max(b.zw - b.xy, 1e-4));
                }
                at = float2(at.x * card.turn.x - at.y * card.turn.y, at.x * card.turn.y + at.y * card.turn.x) * card.anchor.w;
                at.x *= card.turn.z;
                float3 world = card.anchor.xyz + UNITY_MATRIX_V[0].xyz * at.x + UNITY_MATRIX_V[1].xyz * at.y;
                o.position = TransformWorldToHClip(world);
                // Only the depth moves toward the camera: the card keeps its exact place and size on the screen, but the
                // ground in front of the contact point no longer cuts its lower half.
                float4 pulled = TransformWorldToHClip(world + normalize(_WorldSpaceCameraPos - world) * card.turn.w);
                o.position.z = pulled.z / pulled.w * o.position.w;
                o.depth = float2(pulled.w, card.more.x);
                o.card = instance;
                return o;
            }

            half4 Page(float page, float2 uv, float2 dx, float2 dy)
            {
                half4 c = 0;
                [branch] if (page < .5) c = SAMPLE_TEXTURE2D_GRAD(_Page0, sampler_Page0, uv, dx, dy);
                else if (page < 1.5) c = SAMPLE_TEXTURE2D_GRAD(_Page1, sampler_Page0, uv, dx, dy);
                else if (page < 2.5) c = SAMPLE_TEXTURE2D_GRAD(_Page2, sampler_Page0, uv, dx, dy);
                else if (page < 3.5) c = SAMPLE_TEXTURE2D_GRAD(_Page3, sampler_Page0, uv, dx, dy);
                else if (page < 4.5) c = SAMPLE_TEXTURE2D_GRAD(_Page4, sampler_Page0, uv, dx, dy);
                else if (page < 5.5) c = SAMPLE_TEXTURE2D_GRAD(_Page5, sampler_Page0, uv, dx, dy);
                else if (page < 6.5) c = SAMPLE_TEXTURE2D_GRAD(_Page6, sampler_Page0, uv, dx, dy);
                else c = SAMPLE_TEXTURE2D_GRAD(_Page7, sampler_Page0, uv, dx, dy);
                return c;
            }

            half4 Read(Tile tile, float2 at, float2 across, float2 down, float4 tint)
            {
                float2 size = tile.uv.zw - tile.uv.xy;
                if (any(at <= 0) || any(at >= 1) || tile.page.y <= 0) return 0;
                half4 c = Page(tile.page.x, tile.uv.xy + at * size, across * size * .8, down * size * .8);
                c.rgb *= tile.page.y;
                // Coloured flames (red SMG): only what glows brighter than smoke can be takes the tint.
                float glow = max(c.r, max(c.g, c.b));
                return half4(lerp(c.rgb, glow * tint.rgb, tint.a * saturate(glow * 1.5 - .6)), c.a);
            }

            half4 Frag(Varyings i) : SV_Target
            {
                Card card = _Cards[i.card];
                float4 across = ddx(i.at), down = ddy(i.at);
                half4 c;
                [branch] if (card.look.x < 0)
                {
                    float r2 = dot(i.at.xy, i.at.xy), f = max(0, 1 - sqrt(r2));
                    c = half4(card.tint.rgb * (f * f / (1 + 14 * r2)), 0);
                }
                else
                    c = lerp(Read(_Tiles[(uint)card.look.x], i.at.xy, across.xy, down.xy, card.tint),
                        Read(_Tiles[(uint)card.look.y], i.at.zw, across.zw, down.zw, card.tint), card.look.z);
                float2 screen = GetNormalizedScreenSpaceUV(i.position);
                float scene = LinearEyeDepth(SampleSceneDepth(screen), _ZBufferParams);
                c *= card.look.w * saturate((scene - i.depth.x) / i.depth.y);
                clip(c.a + c.r + c.b - .002);
                float clear = lerp(1, saturate(i.depth.x * unity_FogParams.z + unity_FogParams.w), _Haze);
                c.rgb = lerp(unity_FogColor.rgb * c.a, c.rgb, clear);
                return c;
            }
            ENDHLSL
        }
    }
}
