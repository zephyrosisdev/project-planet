#ifndef CELESTIAL_WARP_INCLUDED
#define CELESTIAL_WARP_INCLUDED

// A fixed cone around prograde. Inside it every ray moves inward as strength
// increases. The two quadratics meet smoothly and return to identity at the rim.
static const float CelestialCompressionCone = .625;
static const float CelestialAngularStrength = .20;
static const float CelestialDepthEdge = .81096312; // cos(.625)

float CelestialDepthScale(float3 direction, float4 warp)
{
    if (warp.w <= 0) return 1;
    float forward = smoothstep(CelestialDepthEdge, 1, dot(direction, warp.xyz));
    return 1 - .65 * warp.w * forward;
}

float3 CelestialDepthShift(float3 centre, float radius, float4 warp)
{
    if (warp.w <= 0) return 0;
    float distance = length(centre);
    float clearance = distance - 2 * radius;
    if (clearance <= 0 || distance < 1e-5) return 0;
    // Leave nearby terrain in place, with a smooth, monotonic transition in range.
    float range = clearance * (clearance / (clearance + .5 * radius));
    float3 direction = centre / distance;
    return direction * (range * (1 - CelestialDepthScale(direction, warp)));
}

// Use a bounded optical speed for the sky when the game drive goes FTL.
float CelestialSkyBeta(float4 warp)
{
    return min(.94, warp.w * (.94 / .80));
}

float3 CelestialAberration(float3 ray, float3 axis, float beta)
{
    float mu = clamp(dot(ray, axis), -1, 1);
    float3 lateral = ray - mu * axis;
    return (axis * (mu + beta) + lateral * sqrt(1 - beta * beta)) / (1 + beta * mu);
}

float3 CelestialSkyDirection(float3 ray, float4 warp)
{
    return warp.w > 0 ? CelestialAberration(ray, warp.xyz, CelestialSkyBeta(warp)) : ray;
}

float3 CelestialSkySourceDirection(float3 ray, float4 warp)
{
    return warp.w > 0 ? CelestialAberration(ray, warp.xyz, -CelestialSkyBeta(warp)) : ray;
}

float3 CelestialSkyLight(float3 colour, float3 displayRay, float4 warp)
{
    if (warp.w <= 0) return colour;
    float beta = CelestialSkyBeta(warp);
    float mu = clamp(dot(displayRay, warp.xyz), -1, 1);
    float doppler = sqrt(1 - beta * beta) / (1 - beta * mu);
    // Approximate spectral shift in linear RGB. Limit the exposure boost so
    // bright star cores retain the colour rather than tonemapping toward white.
    float shift = log2(doppler);
    float tintAmount = .95 * (1 - exp(-1.8 * abs(shift)));
    float3 tint = shift > 0 ? float3(.15, .61, 1) : float3(1, .19, .06);
    float luminance = dot(colour, float3(.2126, .7152, .0722));
    return lerp(colour, luminance * tint, tintAmount) * clamp(doppler * doppler, .35, 1.85);
}

float CelestialCompressedAngle(float x, float strength)
{
    if (x < .7) return x * (1 - strength + (17.0 / 14.0) * strength * x);
    float tail = 1 - x;
    return x - (7.0 / 6.0) * strength * tail * tail;
}

float CelestialUncompressedAngle(float x, float strength)
{
    if (x < .7 - .105 * strength)
    {
        float slope = 1 - strength;
        return 2 * x / (slope + sqrt(slope * slope + (34.0 / 7.0) * strength * x));
    }
    float tail = 1 - x;
    return 1 - 2 * tail / (1 + sqrt(1 + (14.0 / 3.0) * strength * tail));
}

float3 CelestialMapDirection(float3 ray, float4 warp, bool inverse)
{
    if (warp.w <= 0) return ray;
    float axisLength = length(warp.xyz);
    if (axisLength < 1e-5) return ray;
    float3 axis = warp.xyz / axisLength;
    float mu = clamp(dot(ray, axis), -1, 1);
    float3 lateral = ray - mu * axis;
    float lateralLength = length(lateral);
    float x = atan2(lateralLength, mu) / CelestialCompressionCone;
    if (x >= 1) return ray;
    float strength = warp.w * CelestialAngularStrength;
    float mapped = inverse ? CelestialUncompressedAngle(x, strength) : CelestialCompressedAngle(x, strength);
    float sine, cosine;
    sincos(CelestialCompressionCone * mapped, sine, cosine);
    return lateral * (sine / max(lateralLength, 1e-7)) + cosine * axis;
}

float3 CelestialWarpDirection(float3 ray, float4 warp)
{
    return CelestialMapDirection(ray, warp, false);
}

float3 CelestialUnwarpDirection(float3 ray, float4 warp)
{
    return CelestialMapDirection(ray, warp, true);
}

float3 CelestialWarpPosition(float3 offset, float4 warp)
{
    if (warp.w <= 0) return offset;
    float distance = length(offset);
    return CelestialWarpDirection(offset / max(distance, 1e-7), warp) * distance;
}

#endif
