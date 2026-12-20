#ifndef CELESTIAL_STAR_TRAIL_INCLUDED
#define CELESTIAL_STAR_TRAIL_INCLUDED

// Stretch back toward the star's unwarped bearing, with a length set by
// current travel speed. The bright point stays on the aberrated bearing.
float2 CelestialStarTrailOffset(float3 source, float3 current, float strength,
                                float3 right, float3 up, float pixelAngle)
{
    if (strength <= 0) return 0;
    float3 forward = cross(right, up);
    float currentDepth = dot(current, forward);
    if (currentDepth <= 0) return 0;
    float sourceDepth = dot(source, forward);
    float3 offset = source * currentDepth - current * sourceDepth;
    float2 plane = float2(dot(offset, right), dot(offset, up));
    float lengthInPlane = length(plane);
    float maxSpan = max(42 * pixelAngle, .046) * currentDepth * saturate(strength / .80);
    float span = min(lengthInPlane / max(.1, sourceDepth), maxSpan);
    return plane * (span / max(lengthInPlane, 1e-7));
}

float2 CelestialStarTrailCorner(float2 corner, float size, float2 trail, out float2 local, out float extent)
{
    float span = length(trail);
    extent = span / size;
    local = corner;
    if (span <= 0) return corner * size;
    float2 axis = trail / span;
    local.x += (corner.x + 1) * .5 * extent;
    local.y *= 1.65;
    return size * (axis * local.x + float2(-axis.y, axis.x) * local.y);
}

float CelestialStarTrailGlow(float2 local, float extent)
{
    if (extent <= 0) return 0;
    float pixelWidth = fwidth(local.y);
    if (local.x <= 0 || local.x >= extent) return 0;
    float progress = local.x / extent;
    float width = max(lerp(.38, .16, progress), .85 * pixelWidth);
    float side = local.y / width;
    float sideSquared = side * side;
    float glow = exp(-sideSquared) + .24 * exp(-.28 * sideSquared);
    float edge = 1 - smoothstep(1, 1.65, abs(local.y));
    return .76 * saturate(extent) * smoothstep(0, .25, local.x)
        * (1 - smoothstep(0, 1, progress)) * glow * edge;
}

// Feed the existing HDR bloom with the bright part of each streak. The soft
// tail still falls off to zero, and the unstretched star keeps its exposure.
float CelestialStarTrailEmission(float warpStrength)
{
    return 1 + 7 * smoothstep(0, .80, warpStrength);
}

#endif
