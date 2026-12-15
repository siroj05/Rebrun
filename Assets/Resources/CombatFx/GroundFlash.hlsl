#ifndef RTS_GROUND_FLASH
#define RTS_GROUND_FLASH

// Terrain uses custom sun lighting. Match the pooled impact lights on nearby meshes.
float _GroundFlashCount;
float4 _GroundFlashPositions[8];
float _GroundFlashPowers[8];

half3 GroundFlash(float3 position, half3 normal, half3 albedo)
{
    float power = 0;
    [loop] for (int i = 0; i < (int)_GroundFlashCount; i++)
    {
        float4 source = _GroundFlashPositions[i];
        float3 delta = source.xyz - position;
        float d2 = max(dot(delta, delta), .0001);
        float edge = saturate(1 - d2 * source.w);
        float incidence = saturate(dot(normal, delta * rsqrt(d2)));
        power += _GroundFlashPowers[i] * edge * edge * incidence / d2;
    }
    return albedo * half3(1.0, .45, .12) * (power * .65);
}
#endif
