// Shared by the ground, houses, plants and water of Cinder Reach (Battlefield.cs): fog of war, shell holes and light.
// These shaders are drawn outside the SRP Batcher, where Unity 6.6 leaves unity_LightData.z at 0: the sun is switched on by hand.
#ifndef BATTLEFIELD_INCLUDED
#define BATTLEFIELD_INCLUDED
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
#include "Assets/Resources/CombatFx/GroundFlash.hlsl"

TEXTURE2D(_FogOfWar); SAMPLER(sampler_FogOfWar);
float4 _FogOfWarRect;       // south-west corner x, z and 1 / width, 1 / depth of the grid (m)
float _FogOfWarOn;

float4 _BfMap;              // half width, half depth, 1 / width, 1 / depth
half4 _BfSky, _BfHorizon, _BfGround, _BfHaze;   // the look's sky fill and haze (linear)
float4 _BfWind;             // direction x, z, strength, seconds
float _BfSnow;
half _BfSun;                 // the landscape takes the sun this much stronger than units do (Daylight.LandSun)
TEXTURE2D(_BfNoise);        // four tileable noises, mean .5
SAMPLER(sampler_linear_repeat);
SAMPLER(sampler_linear_clamp);
SAMPLER(sampler_point_clamp);

half3 BfSun() { return _MainLightColor.rgb * _BfSun; }

half3 BfFill(half3 n)
{
    return n.y > 0 ? lerp(_BfHorizon.rgb, _BfSky.rgb, n.y) : lerp(_BfHorizon.rgb, _BfGround.rgb, -n.y);
}

// What wet ground, water and glass mirror: a bright overcast sky with a glow around the sun.
half3 BfMirror(half3 dir, half rough)
{
    half up = saturate(dir.y);
    half near = saturate(dot(dir, _MainLightPosition.xyz));
    half3 sky = lerp(_BfHaze.rgb * 1.1h, _BfSky.rgb * .95h, sqrt(up)) + BfSun() * (.09h * near * near * near);
    float2 across = dir.xz / (up + .22) * .13 + _BfWind.zw.y * .0011;
    half cloud = SAMPLE_TEXTURE2D_LOD(_BfNoise, sampler_linear_repeat, across, 1 + rough * 5).r;
    sky *= lerp(1, .52h + .96h * cloud, (1 - rough) * saturate(up * 3));
    return lerp(sky, BfFill(dir), rough * rough);
}

struct BfPoint
{
    float3 position;
    half3 normal, view, albedo;
    half smooth, metal, occlusion, sun, through, sheen;     // sheen: standing water mirrors more than mud
    float2 screen;
};

half3 BfLight(BfPoint p)
{
    BRDFData brdf;
    half alpha = 1;
    InitializeBRDFData(p.albedo, p.metal, half3(0, 0, 0), p.smooth, alpha, brdf);
    brdf.specular = max(brdf.specular, p.sheen);
    Light sun = GetMainLight(TransformWorldToShadowCoord(p.position), p.position, half4(1, 1, 1, 1));
    sun.color *= _BfSun;
    half lit = sun.shadowAttenuation * p.sun;
    half open = p.occlusion;
#if defined(_SCREEN_SPACE_OCCLUSION)
    AmbientOcclusionFactor screen = GetScreenSpaceAmbientOcclusion(p.screen);
    open = min(open, screen.indirectAmbientOcclusion);
    lit *= screen.directAmbientOcclusion;
#endif
    half facing = saturate(dot(p.normal, p.view));
    half3 mirror = BfMirror(reflect(-p.view, p.normal), brdf.perceptualRoughness);
    half dim = saturate(facing + open) ;
    dim = saturate(dim * dim - 1 + open);          // crevices do not mirror the sky
    half3 color = EnvironmentBRDF(brdf, BfFill(p.normal) * open, mirror * dim, Pow4(1 - facing));
    // The sun's reflection is kept in bounds: thousands of wet crumbs would otherwise glitter white from far above.
    half3 diffuse = brdf.diffuse * sun.color * (lit * saturate(dot(p.normal, sun.direction)));
    half3 shine = LightingPhysicallyBased(brdf, sun.color, sun.direction, lit, p.normal, p.view) - diffuse;
    color += diffuse + shine / (1 + shine * 1.6h);
    // Leaves and grass glow when the sun is behind them.
    half back = saturate(-dot(p.normal, sun.direction)) * .65h + .35h * pow(saturate(dot(-p.view, sun.direction)), 3);
    color += p.albedo * sun.color * (p.through * back * lit);
    color += GroundFlash(p.position, p.normal, p.albedo);
    return color;
}

half BfVeil(float2 at)
{
    half veil = 1;
    if (_FogOfWarOn > .5) veil = SAMPLE_TEXTURE2D_LOD(_FogOfWar, sampler_FogOfWar, (at - _FogOfWarRect.xy) * _FogOfWarRect.zw, 0).r;
    return veil;
}

// Out of sight it is darker and a third of the colour is gone, so the shadow that a house throws on the view is seen at a glance.
half3 BfUnseen(half3 color, half veil)
{
    half grey = dot(color, half3(.30h, .59h, .11h));
    return lerp(color, grey * half3(.93h, .98h, 1.07h), saturate((1 - veil) * 3) * .32h) * veil;
}

// The last step of every surface: fog of war, then the land beyond the border, which is only there to look at and sinks into mist.
half3 BfFinish(half3 color, float3 world, half fog)
{
    float2 out2 = max(abs(world.xz) - _BfMap.xy, 0);
    float out_ = length(out2);
    color = BfUnseen(color, BfVeil(world.xz)) * lerp(1, .60h, smoothstep(0, 7, out_));
    half mist = SAMPLE_TEXTURE2D_LOD(_BfNoise, sampler_linear_repeat, world.xz / 610, 0).r;
    color = lerp(color, _BfHaze.rgb * (.20h + .16h * mist), smoothstep(10, 330, out_ + (mist - .5) * 150));
    return MixFog(color, fog);
}

// The map repeats itself mirrored beyond its border.
float2 BfUv(float2 at)
{
    float2 uv = at * _BfMap.zw + .5;
    return 1 - abs(1 - 2 * frac(uv * .5));
}

float BfHash(float2 p)
{
    p = frac(p * float2(233.34, 851.73));
    p += dot(p, p + 23.45);
    return frac(p.x * p.y);
}

// ------------------------------------------------------------------------------------------ shell holes (ScarMap.cs)
// R soot, G depth, B churned soil, A rim. A height field on top of the terrain: bent normals and the sun's own shadow in the bowl.
TEXTURE2D(_ScarMap); SAMPLER(sampler_ScarMap);
float4 _ScarRect;           // south-west corner x, z and 1 / width, 1 / depth of the map (m)
float4 _ScarStep;           // one texel in uv (x, z) and in metres (x, z)
float _ScarOn;

// The scar map is coarse (texels of half a metre and more): a smooth curve through its texels, or crater rims show teeth.
half4 BfScarSmooth(float2 uv)
{
    float2 at = uv / _ScarStep.xy - .5, id = floor(at), f = at - id, g = 1 - f;
    float2 a = g * g * g / 6, b = (4 - 6 * f * f + 3 * f * f * f) / 6, d = f * f * f / 6, c = 1 - a - b - d;
    float2 l = a + b, r = c + d, x = (id - .5 + b / l) * _ScarStep.xy, y = (id + 1.5 + d / r) * _ScarStep.xy;
    return (SAMPLE_TEXTURE2D_LOD(_ScarMap, sampler_ScarMap, float2(x.x, x.y), 0) * l.x + SAMPLE_TEXTURE2D_LOD(_ScarMap, sampler_ScarMap, float2(y.x, x.y), 0) * r.x) * l.y
         + (SAMPLE_TEXTURE2D_LOD(_ScarMap, sampler_ScarMap, float2(x.x, y.y), 0) * l.x + SAMPLE_TEXTURE2D_LOD(_ScarMap, sampler_ScarMap, float2(y.x, y.y), 0) * r.x) * r.y;
}

float BfScarRise(float2 uv)
{
    half4 s = BfScarSmooth(uv);
    return s.a * .34 - s.g * 1.25;
}

float BfScarHeight(float2 uv)
{
    half4 s = SAMPLE_TEXTURE2D_LOD(_ScarMap, sampler_ScarMap, uv, 0);
    return s.a * .34 - s.g * 1.25;
}

void BfScars(inout BfPoint p, half grain, half detail)
{
    if (_ScarOn < .5) return;
    float2 uv = (p.position.xz - _ScarRect.xy) * _ScarRect.zw;
    half4 s = SAMPLE_TEXTURE2D_LOD(_ScarMap, sampler_ScarMap, uv, 0);
    if (s.r + s.g + s.b + s.a < .004) return;
    s = lerp(s, BfScarSmooth(uv), .75h);
    float h = s.a * .34 - s.g * 1.25;
    float2 off = _ScarStep.xy * .6;
    float hx = BfScarRise(uv + float2(off.x, 0)) - BfScarRise(uv - float2(off.x, 0)), hz = BfScarRise(uv + float2(0, off.y)) - BfScarRise(uv - float2(0, off.y));
    p.normal = normalize(p.normal + half3(-hx / _ScarStep.z, 0, -hz / _ScarStep.w) * 1.35h);
    half lit = 1;
    float3 to = _MainLightPosition.xyz;
    float flat_ = max(length(to.xz), 1e-3);
    if (s.g > .01)
    {
        float2 across = to.xz / flat_ * .2 * _ScarRect.zw;
        float rise = to.y / flat_ * .2;
        [unroll] for (int i = 1; i <= 10; i++) lit = min(lit, saturate(1 - (BfScarHeight(uv + across * i) - (h + rise * i)) * 8));
    }
    p.sun *= lit;
    // Thrown earth on the rim, dark wet soil in the bowl, soot over both. The grain of the ground breaks up the edges.
    half thrown = saturate(s.a * 1.7h + s.b * .5h) * (1 - saturate(s.g * 2.2h));
    half turned = saturate((s.b * 1.25h + s.g * .9h + thrown * .4h) * 1.35h + (grain - .5h) * .7h - .16h);
    half3 soil = lerp(half3(.060h, .044h, .030h), half3(.128h, .097h, .064h), saturate(thrown * 1.1h + (grain - .5h) * .8h));
    p.albedo = lerp(p.albedo, soil * (.55h + .9h * grain), turned * .92h);
    half black = saturate(s.r * 1.2h + (grain - .55h) * .6h * s.r);
    p.albedo *= lerp(1, .17h, black * (1 - .5h * s.a));
    p.albedo *= 1 - .3h * s.g;
    float2 at = p.position.xz;
    half clod = 0;
    [unroll] for (int k = 0; k < 2; k++)
    {
        float scale = k == 0 ? 3.7 : 8.3;
        float2 c = at * scale + k * 17.3, id = floor(c), f = frac(c) - .5;
        float a = BfHash(id), b = BfHash(id + 41.7), size = .16 + .2 * BfHash(id + 7.1);
        clod = max(clod, smoothstep(size, size * .6, length(f - (float2(a, b) - .5) * .5)) * step(1 - thrown * .62, a));
    }
    p.albedo = lerp(p.albedo, half3(.085h, .062h, .041h) * (.7h + .6h * grain), clod * detail * .85h);
    p.occlusion *= (1 - s.g * .5h) * (1 - clod * detail * .25h);
    // Ground water gathers at the bottom of the deep ones, in some places higher than in others; the wall above it is soaked.
    half sea = lerp(.36h, .74h, saturate((SAMPLE_TEXTURE2D_LOD(_BfNoise, sampler_linear_repeat, at / 53 + .31, 3).g - .36h) * 3.6h));
    half level = s.g + (grain - .5h) * .05h;
    half soaked = smoothstep(sea - .16h, sea, level) * smoothstep(.2h, .32h, s.g), pool = smoothstep(sea, sea + .05h, level);
    p.smooth = lerp(lerp(p.smooth, .30h + .25h * s.g + .2h * soaked, turned), .95h, pool);
    p.albedo = lerp(p.albedo * (1 - .45h * soaked), half3(.046h, .040h, .031h), pool * .85h);
    p.sheen = max(p.sheen, pool * .085h);
    p.normal = normalize(lerp(p.normal, half3(0, 1, 0), pool * .96h));
    p.sun = lerp(p.sun, 1, pool * .5h);
}
#endif
