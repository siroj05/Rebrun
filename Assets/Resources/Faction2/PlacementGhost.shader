// Building placement silhouette: the build hologram (V3Build "BuildGhost" pass) as a whole model, tinted per
// state (teal = can build here, red = blocked; queued sites are dimmer). Additive, so it never hides the ground.
Shader "Hidden/RTS/Placement Ghost"
{
    Properties
    {
        _Color("Color", Color) = (.30,1,.80,1)
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Transparent" "Queue"="Transparent" }
        Pass
        {
            Name "Ghost"
            Tags { "LightMode"="SRPDefaultUnlit" }
            Blend One One
            ZWrite On
            Cull Back
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
            CBUFFER_END
            struct Attributes { float4 pos:POSITION; float3 normal:NORMAL; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 pos:SV_POSITION; float3 world:TEXCOORD0; half3 normal:TEXCOORD1; };
            Varyings Vert(Attributes v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                Varyings o;
                VertexPositionInputs p = GetVertexPositionInputs(v.pos.xyz);
                o.pos = p.positionCS; o.world = p.positionWS;
                o.normal = TransformObjectToWorldNormal(v.normal);
                return o;
            }
            half4 Frag(Varyings v):SV_Target
            {
                half3 n = normalize(v.normal);
                half facing = saturate(dot(n, GetWorldSpaceNormalizeViewDir(v.world)));
                half rim = pow(1 - facing, 2.5h);
                half scan = smoothstep(.93h, 1, frac(v.world.y * 1.5 - _Time.y * .8));
                half grid = smoothstep(.93h, .99h, max(frac(v.world.x), max(frac(v.world.z), frac(v.world.y))));
                half3 glow = _Color.rgb * (.16h + rim * 1.0h + scan * .3h + grid * .4h);
                return half4(glow * _Color.a * (.9h + .1h * sin(_Time.y * 23)), 1);
            }
            ENDHLSL
        }
    }
}
