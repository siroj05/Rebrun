// Shadows of the smoke cards on terrain, vehicles and buildings: a box per explosion or cannon blast that looks up the scene
// depth and darkens the sunlit part with the shadow recorded from the same simulation (SmokeCards.cs).
Shader "RTS/Smoke Shadows"
{
    Properties
    {
        [NoScaleOffset] _Shades("Shadow page", 2D) = "white" {}
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent-20" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Pass
        {
            Cull Front ZWrite Off ZTest Always
            Blend DstColor Zero
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            struct Shade
            {
                float4 centre;  // xyz, side of the square (m)
                float4 turn;    // cos and sin of the turn around the vertical, strength, half height of the box (m)
                float4 a, b;    // rectangles in the page
                float4 look;    // blend
            };
            StructuredBuffer<Shade> _ShadeList;
            TEXTURE2D(_Shades); SAMPLER(sampler_Shades);
            float4 _SunSlope;       // xz shift toward the sun per metre of height
            float4 _ShadeColour;    // what is left of the ground light without the sun

            struct Varyings
            {
                float4 position : SV_POSITION;
                nointerpolation uint shade : TEXCOORD0;
            };

            Varyings Vert(uint vertex : SV_VertexID, uint instance : SV_InstanceID)
            {
                static const uint Cube[36] = { 0,2,1, 1,2,3, 4,5,6, 5,7,6, 0,1,4, 1,5,4, 2,6,3, 3,6,7, 0,4,2, 2,4,6, 1,3,5, 3,7,5 };
                Shade shade = _ShadeList[instance];
                uint c = Cube[vertex];
                float3 p = float3(c & 1, (c >> 1) & 1, (c >> 2) & 1) * 2 - 1;
                float2 flat = p.xz * shade.centre.w * .5;
                Varyings o;
                o.position = TransformWorldToHClip(shade.centre.xyz + float3(
                    flat.x * shade.turn.x + flat.y * shade.turn.y, p.y * shade.turn.w, flat.y * shade.turn.x - flat.x * shade.turn.y));
                o.shade = instance;
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                Shade shade = _ShadeList[i.shade];
                float2 screen = GetNormalizedScreenSpaceUV(i.position);
                float3 d = ComputeWorldSpacePosition(screen, SampleSceneDepth(screen), UNITY_MATRIX_I_VP) - shade.centre.xyz;
                float2 flat = d.xz - _SunSlope.xy * d.y;
                float2 at = float2(flat.x * shade.turn.x - flat.y * shade.turn.y, flat.x * shade.turn.y + flat.y * shade.turn.x) / shade.centre.w + .5;
                clip(min(min(at.x, at.y), 1 - max(at.x, at.y)));
                float light = lerp(SAMPLE_TEXTURE2D_LOD(_Shades, sampler_Shades, lerp(shade.a.xy, shade.a.zw, at), 0).r,
                    SAMPLE_TEXTURE2D_LOD(_Shades, sampler_Shades, lerp(shade.b.xy, shade.b.zw, at), 0).r, shade.look.x);
                float reach = shade.turn.z * saturate(3 - 3 * abs(d.y) / shade.turn.w);
                return half4(lerp(_ShadeColour.rgb, 1, 1 - (1 - light) * reach), 1);
            }
            ENDHLSL
        }
    }
}
