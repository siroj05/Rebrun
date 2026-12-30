// Where an instance of the kit stands (Scenery.compute writes the lists) and how the wind moves it.
#ifndef BATTLEFIELD_ITEMS
#define BATTLEFIELD_ITEMS
#define UNITY_INDIRECT_DRAW_ARGS IndirectDrawIndexedArgs
#include "UnityIndirect.cginc"

struct Item { float3 at; float scale; float4 turn; uint model; float seed; float2 spare; };
struct Tuft { float4 at; float4 look; float4 soil; };
StructuredBuffer<Item> _Items;
StructuredBuffer<uint> _Shown;
StructuredBuffer<uint> _DrawStart;
StructuredBuffer<Tuft> _Tufts;

float3 Turn(float4 q, float3 v) { return v + 2 * cross(q.xyz, cross(q.xyz, v) + q.w * v); }

uint Slot(uint instance)
{
    InitIndirectDrawArgs(0);
    return _DrawStart[GetCommandID(0)] + GetIndirectInstanceID(instance);
}

// A gust rolls over the map; height is metres above the foot of the plant.
float3 Wind(float3 world, float height, float loose, float phase)
{
    float t = _BfWind.w;
    float gust = SAMPLE_TEXTURE2D_LOD(_BfNoise, sampler_linear_repeat, world.xz / 97 - _BfWind.xy * t * .045, 0).r;
    float lean = height * height * .00075 * (.25 + 1.5 * gust * gust) + loose * (.02 + .09 * gust * gust);
    float shiver = loose * (.012 + .03 * gust) * sin(t * 5.3 + phase * 6.28 + dot(world, float3(1.7, 2.3, 1.1)));
    return float3(_BfWind.x, -.12, _BfWind.y) * (lean * _BfWind.z * (1 + .25 * sin(t * 1.7 + phase * 6.28))) + float3(_BfWind.y, .5, -_BfWind.x) * (shiver * _BfWind.z);
}

float3 _LightDirection;
float4 ShadowClip(float3 world, float3 normal)
{
    float4 clip = TransformWorldToHClip(ApplyShadowBias(world, normal, _LightDirection));
#if UNITY_REVERSED_Z
    clip.z = min(clip.z, UNITY_NEAR_CLIP_VALUE);
#else
    clip.z = max(clip.z, UNITY_NEAR_CLIP_VALUE);
#endif
    return clip;
}
#endif
