Shader "RTS/Battlefield Ground"
{
    // Cinder Reach: twelve photo layers in two texture arrays (blender-assets/peta/cinder-reach/tekstur_susun.py), mixed by three
    // splat maps. Where layers meet the higher grain wins, so borders are ragged instead of blurred. Roads carry wheel tracks that
    // follow their curve (Lanes), fields have furrows in their own direction (Rows), low and worn ground is wet (Relief).
    Properties
    {
        _Splat1("Meadow, lush, dry, mud", 2D) = "red" {}
        _Splat2("Ploughed, gravel, bank, litter", 2D) = "black" {}
        _Splat3("Cobbles, rubble, soot, earth", 2D) = "black" {}
        _Relief("Slope x, slope z, hollow, wet", 2D) = "grey" {}
        _Tint("Broad colour", 2D) = "grey" {}
        _Lanes("Road distance, side, along, half width", 2D) = "white" {}
        _Rows("Furrow direction, crop", 2D) = "black" {}
        _Slope("Slope overlay", Vector) = (0, 0.8829, 0, 0)
        _Brush("Brush", Vector) = (0, 0, 10, 0)
        _BrushColor("Brush colour", Color) = (1, 0.85, 0.3, 1)
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Opaque" "Queue" = "Geometry" }
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _LIGHT_COOKIES
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile_fog
            #include "Battlefield.hlsl"

            TEXTURE2D(_Splat1); TEXTURE2D(_Splat2); TEXTURE2D(_Splat3); TEXTURE2D(_Relief); TEXTURE2D(_Tint); TEXTURE2D(_Lanes); TEXTURE2D(_Rows);
            TEXTURE2D_ARRAY(_GroundA); TEXTURE2D_ARRAY(_GroundN); SAMPLER(sampler_GroundA);
            float4 _Tone[16];       // colour x 4, how much of the grain's contrast stays
            float4 _Shape[16];      // 1 / metres per tile, strength of the normals, roughness x, height bias
            float4 _Slope, _Brush, _BrushColor;

            struct Attributes { float4 positionOS : POSITION; half3 normalOS : NORMAL; };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
                half fog : TEXCOORD2;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionWS = TransformObjectToWorld(input.positionOS.xyz);
                output.positionCS = TransformWorldToHClip(output.positionWS);
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.fog = ComputeFogFactor(output.positionCS.z);
                return output;
            }

            // One layer: the photo with two offsets that change every few metres, so its repetition does not show.
            void Layer(int i, float2 at, float2 dx, float2 dy, half pick, out half4 a, out half4 n)
            {
                float k = _Shape[i].x, turn = i * 1.7, s, c;
                sincos(turn, s, c);
                float2x2 m = float2x2(c, -s, s, c) * k;
                float2 uv = mul(m, at);
                dx = mul(m, dx);
                dy = mul(m, dy);
                float l = pick * 7 + i * .37, f = frac(l), id = floor(l) + i * 11;
                float2 o0 = frac(sin(id * float2(12.9898, 78.233)) * 4375.85), o1 = frac(sin((id + 1) * float2(12.9898, 78.233)) * 4375.85);
                half4 a0 = SAMPLE_TEXTURE2D_ARRAY_GRAD(_GroundA, sampler_GroundA, uv + o0, i, dx, dy);
                half4 a1 = SAMPLE_TEXTURE2D_ARRAY_GRAD(_GroundA, sampler_GroundA, uv + o1, i, dx, dy);
                half4 n0 = SAMPLE_TEXTURE2D_ARRAY_GRAD(_GroundN, sampler_GroundA, uv + o0, i, dx, dy);
                half4 n1 = SAMPLE_TEXTURE2D_ARRAY_GRAD(_GroundN, sampler_GroundA, uv + o1, i, dx, dy);
                half t = smoothstep(.3h, .7h, f + (a1.a - a0.a) * .3h);
                a = lerp(a0, a1, t);
                n = lerp(n0, n1, t);
                a.rgb = pow(max(a.rgb * 4, 1e-3), _Tone[i].a) * _Tone[i].rgb;
                half2 b = (n.rg * 2 - 1) * _Shape[i].y;
                n.rg = half2(c * b.x + s * b.y, -s * b.x + c * b.y);
                n.b = saturate(n.b * _Shape[i].z);
            }

            // A photo from the air, its repetition hidden the same way.
            half3 Aerial(int slice, float2 at, float size, half pick)
            {
                float l = pick * 5, f = frac(l), id = floor(l) + slice * 3;
                float2 o0 = frac(sin(id * float2(12.9898, 78.233)) * 4375.85), o1 = frac(sin((id + 1) * float2(12.9898, 78.233)) * 4375.85);
                float2 uv = at / size, dx = ddx(uv), dy = ddy(uv);
                half3 a = SAMPLE_TEXTURE2D_ARRAY_GRAD(_GroundA, sampler_GroundA, uv + o0, slice, dx, dy).rgb;
                half3 b = SAMPLE_TEXTURE2D_ARRAY_GRAD(_GroundA, sampler_GroundA, uv + o1, slice, dx, dy).rgb;
                return lerp(a, b, smoothstep(.2h, .8h, f)) * 4;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float3 p = input.positionWS;
                float2 at = p.xz, uv = BfUv(at);
                float2 dx = ddx(at), dy = ddy(at);
                float pixel = max(length(dx), length(dy));          // metres per pixel
                half3 up = normalize(input.normalWS);

                half4 wide = SAMPLE_TEXTURE2D(_BfNoise, sampler_linear_repeat, at / 233);
                half4 mid = SAMPLE_TEXTURE2D(_BfNoise, sampler_linear_repeat, at.yx / 41 + .37);
                half4 fine = SAMPLE_TEXTURE2D(_BfNoise, sampler_linear_repeat, at / 7.3 + .71);

                // Borders wander by less than a texel of the masks.
                float2 wander = ((mid.ba - .5) * 2.2 + (fine.rg - .5) * 1.5) * _BfMap.zw;
                half4 s1 = SAMPLE_TEXTURE2D(_Splat1, sampler_linear_clamp, uv + wander);
                half4 s2 = SAMPLE_TEXTURE2D(_Splat2, sampler_linear_clamp, uv + wander);
                half4 s3 = SAMPLE_TEXTURE2D(_Splat3, sampler_linear_clamp, uv + wander);
                half w[12] = { s1.r, s1.g, s1.b, s1.a, s2.r, s2.g, s2.b, s2.a, s3.r, s3.g, s3.b, s3.a };
                half4 relief = SAMPLE_TEXTURE2D(_Relief, sampler_linear_clamp, uv);
                half3 tint = SAMPLE_TEXTURE2D(_Tint, sampler_linear_clamp, uv).rgb * 2;
                half4 row = SAMPLE_TEXTURE2D(_Rows, sampler_point_clamp, uv);

                // The strongest four layers of this pixel.
                int id[4] = { 0, 0, 0, 0 };
                half most[4] = { 0, 0, 0, 0 };
                [unroll] for (int i = 0; i < 12; i++)
                {
                    half v = w[i];
                    if (v > most[0]) { most[3] = most[2]; id[3] = id[2]; most[2] = most[1]; id[2] = id[1]; most[1] = most[0]; id[1] = id[0]; most[0] = v; id[0] = i; }
                    else if (v > most[1]) { most[3] = most[2]; id[3] = id[2]; most[2] = most[1]; id[2] = id[1]; most[1] = v; id[1] = i; }
                    else if (v > most[2]) { most[3] = most[2]; id[3] = id[2]; most[2] = v; id[2] = i; }
                    else if (v > most[3]) { most[3] = v; id[3] = i; }
                }
                half4 a[4], n[4];
                half score[4], top = 0, blur = smoothstep(.16, .55, pixel);
                half pick = wide.g * .6h + mid.r * .4h;
                [unroll] for (int j = 0; j < 4; j++)
                {
                    a[j] = n[j] = 0;
                    score[j] = 0;
                    [branch] if (most[j] > .02)
                    {
                        Layer(id[j], at, dx, dy, pick, a[j], n[j]);
                        // Where a whole tile is only a few pixels, its repetition would show as a weave: only its mean colour is left.
                        a[j] = lerp(a[j], half4(_Tone[id[j]].rgb, .5h), blur);
                        n[j] = lerp(n[j], half4(.5h, .5h, .9h, .85h), blur * .8h);
                        score[j] = most[j] + (a[j].a - .5h + _Shape[id[j]].w) * .55h * saturate(most[j] * 4);
                        top = max(top, score[j]);
                    }
                }
                half sum = 0;
                [unroll] for (int k = 0; k < 4; k++) { score[k] = max(score[k] - top + .32h, 0) * step(.02h, most[k]); sum += score[k]; }
                half3 color = 0;
                half2 bump = 0;
                half rough = 0, open = 0, grain = 0;
                half on[12] = { 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 };
                [unroll] for (int q = 0; q < 4; q++)
                {
                    half v = score[q] / max(sum, 1e-4h);
                    color += a[q].rgb * v;
                    grain += a[q].a * v;
                    bump += n[q].rg * v;
                    rough += n[q].b * v;
                    open += n[q].a * v;
                    [unroll] for (int e = 0; e < 12; e++) on[e] += e == id[q] ? v : 0;
                }

                half green = on[0] + on[1] + on[2] + .5h * on[7];
                half earth = on[3] + on[4] + on[11] + on[6] * .5h;
                half soft = saturate(earth + .4h * on[10] + .35h * on[8]);

                // Photos from the air give the middle distance its patches.
                half afar = saturate(pixel * 1.6h - .15h);
                half3 meadow = Aerial(12, at.yx, 23.7, pick), dirt = Aerial(13, at, 31.3, pick);
                color *= lerp(1, clamp(meadow, .4h, 1.8h), (.5h - .25h * afar) * green);
                color *= lerp(1, clamp(dirt, .4h, 1.7h), (.55h - .25h * afar) * earth);
                color *= .86h + .28h * mid.g;
                color *= tint;

                half wet = saturate(relief.a * 1.15h + (mid.b - .5h) * .55h - .06h);
                half3 slope = half3((relief.rg - .5h) * 2, 0);
                half furrow = 0;

                // Furrows, stubble and rows of young plants.
                [branch] if (row.r + row.g > 0 && on[4] + on[2] + on[1] > .05h)
                {
                    float s, c;
                    sincos(row.r * 3.14159265, s, c);
                    float2 across = float2(-s, c);
                    bool stubble = row.g > .35 && row.g < .6;
                    float pitch = stubble ? .46 : .82;
                    float phase = (dot(at, across) + (fine.r - .5) * .16 + (mid.r - .5) * .9 + (wide.b - .5) * 2.4) / pitch;
                    half clear = saturate(1.5h - pixel / pitch * 3.2h) * saturate(on[4] * 1.4h + (stubble ? on[2] : 0));
                    clear *= saturate(.10h + 1.25h * mid.b + .5h * (fine.b - .5h));              // rain and boots have flattened some of it
                    half ridge = saturate(.5h + .5h * cos(phase * 6.2831853) + (grain - .5h) * .55h + (fine.g - .5h) * .4h);
                    furrow = (1 - ridge) * clear;
                    slope.xy += across * (sin(phase * 6.2831853) * clear * (stubble ? .22h : .62h));
                    if (stubble) color = lerp(color, color * lerp(half3(.52h, .47h, .42h), half3(1.32h, 1.28h, 1.15h), smoothstep(.3h, .75h, ridge + (grain - .5h) * .5h)), clear);
                    else color *= lerp(1, lerp(.66h, 1.12h, ridge), clear);
                    open *= 1 - furrow * .35h;
                    wet = saturate(wet + furrow * .22h - .1h);
                }

                // Wheel tracks along the roads. x across, y along the road, in metres.
                float2 texel = 1 / float2(1536, 1280);
                half4 lane = SAMPLE_TEXTURE2D(_Lanes, sampler_linear_clamp, uv);
                float edge = lane.r * 32, halfRoad = lane.a * 16;
                half worn = (on[3] + .75h * on[11] + .3h * on[8]) * (1 - smoothstep(halfRoad - .8, halfRoad + 1.6, edge + (fine.g - .5) * 1.2));
                half track = 0;
                [branch] if (worn > .02h)
                {
                    float4 e = SAMPLE_TEXTURE2D_LOD(_Lanes, sampler_linear_clamp, uv + float2(texel.x, 0), 0), v = SAMPLE_TEXTURE2D_LOD(_Lanes, sampler_linear_clamp, uv - float2(texel.x, 0), 0);
                    float4 f = SAMPLE_TEXTURE2D_LOD(_Lanes, sampler_linear_clamp, uv + float2(0, texel.y), 0), g = SAMPLE_TEXTURE2D_LOD(_Lanes, sampler_linear_clamp, uv - float2(0, texel.y), 0);
                    float2 side = float2(e.g - v.g, f.g - g.g) * 32, ahead = float2(e.b - v.b, f.b - g.b) * 1024;
                    // Where two roads meet the distances jump: no tracks on that seam.
                    half sound = step(length(ahead), 1.7) * step(length(side), 1.7);
                    side = normalize(side + 1e-5);
                    ahead = normalize(ahead + 1e-5);
                    float x = (lane.g - .5) * 64, y = lane.b * 2048;
                    float drift = (SAMPLE_TEXTURE2D_LOD(_BfNoise, sampler_linear_repeat, float2(y / 160, .13), 0).r - .5) * 3.6;
                    float2 t = float2(y, x + drift) / 7.6;
                    float2 tx = float2(dot(dx, ahead), dot(dx, side)) / 7.6, ty = float2(dot(dy, ahead), dot(dy, side)) / 7.6;
                    half4 ta = SAMPLE_TEXTURE2D_ARRAY_GRAD(_GroundA, sampler_GroundA, t, 14, tx, ty);
                    half4 tn = SAMPLE_TEXTURE2D_ARRAY_GRAD(_GroundN, sampler_GroundA, t, 14, tx, ty);
                    half press = sound * worn * saturate(.35h + 1.3h * mid.g + .3h * on[3] - .3h);
                    half near = saturate(1.5h - pixel * 9);           // from high up the ruts are lines of colour, not a relief
                    half2 tb = (tn.rg * 2 - 1) * lerp(.45h, 1, near);
                    slope.xy += (ahead * tb.x + side * tb.y) * press;
                    color *= lerp(1, clamp(ta.rgb * 4, .35h, 1.7h), press * .9h);
                    // The two deep ruts everybody uses, and a shallower pair for whoever had to give way.
                    float u = abs(x + drift * .22 + (fine.b - .5) * .5);
                    float r1 = (u - 1.15) / .36, r2 = (u - 3.5) / .42;
                    half g1 = exp(-r1 * r1), g2 = exp(-r2 * r2) * .6h * step(4.6, halfRoad);
                    track = saturate(g1 + g2) * sound * worn * (.45h + .75h * mid.r);
                    float turn = sign(x + drift * .22) * (g1 * r1 / .36 + g2 * r2 / .42) * 2;
                    slope.xy -= side * (turn * lerp(.07h, .13h, near) * worn * sound);
                    half ridge = exp(-pow((u - 2.3) / .45, 2)) * sound * worn;
                    color *= 1 - .34h * track + .1h * ridge;
                    open *= 1 - .25h * track;
                    wet = saturate(wet + track * .34h + (ta.a < .35h ? .1h * press : 0));
                }

                // Wet soil is darker and shines, water stands in the lowest spots.
                half damp = wet * soft;
                color *= lerp(1, .60h, damp);
                rough = lerp(rough, .34h, damp * .85h);
                half pool = smoothstep(.60h, .70h, wet * .86h + track * .2h + furrow * .08h - (grain - .5h) * .26h + (fine.r - .5h) * .2h - .06h) * soft * smoothstep(.93h, .985h, up.y);
                color = lerp(color, color * .42h + half3(.010h, .009h, .006h), pool);
                rough = lerp(rough, .05h, pool);
                open = lerp(open, 1, pool);

                half hollow = relief.b * 2;
                half detail = saturate(1.35h - pixel * 2.2h);
                half3 bent = half3(slope.x, 0, slope.y) * 1.0h + half3(bump.x, 0, bump.y) * lerp(.55h, 1.15h, detail);
                half3 normal = normalize(up + bent * (1 - pool));

                BfPoint o = (BfPoint)0;
                o.position = p;
                o.normal = normal;
                o.view = GetWorldSpaceNormalizeViewDir(p);
                o.albedo = color * lerp(.72h, 1.12h, saturate(hollow));
                o.smooth = 1 - rough;
                o.occlusion = saturate(open * lerp(.62h, 1.1h, saturate(hollow)));
                o.sun = 1;
                o.screen = GetNormalizedScreenSpaceUV(input.positionCS);
                BfScars(o, grain, detail);

                half3 result = BfFinish(BfLight(o), p, input.fog);
                if (_Slope.x > .5)
                {
                    half over = step(up.y, _Slope.y), near = step(up.y, _Slope.y + .035) * (1 - over);
                    result = lerp(result, half3(.95, .12, .08), over * .55);
                    result = lerp(result, half3(1, .62, .1), near * .4);
                }
                if (_Brush.w > .5)
                {
                    float d = distance(at, _Brush.xy), px = max(fwidth(d), .02);
                    half ring = saturate(1 - abs(d - _Brush.z) / (px * 1.5)), inner = (1 - smoothstep(_Brush.z - px, _Brush.z, d)) * .08;
                    result = lerp(result, _BrushColor.rgb, max(ring, inner));
                }
                return half4(result, 1);
            }
            ENDHLSL
        }
        UsePass "Universal Render Pipeline/Lit/DepthOnly"
        UsePass "Universal Render Pipeline/Lit/DepthNormals"
        UsePass "Universal Render Pipeline/Lit/ShadowCaster"
    }
}
