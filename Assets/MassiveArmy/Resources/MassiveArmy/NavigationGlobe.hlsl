#ifndef MASSIVE_NAVIGATION_GLOBE
#define MASSIVE_NAVIGATION_GLOBE

float3 RemapGlobeDirection(float3 direction, float3 centre, float scale)
{
    float axial = dot(centre,direction);
    float3 tangent = direction-centre*axial;
    float tangentLength = length(tangent);
    if (tangentLength < 1e-7) return axial > 0 ? centre : -centre;
    float angle = min(UNITY_PI,atan2(tangentLength,axial)*scale);
    return centre*cos(angle)+tangent*(sin(angle)/tangentLength);
}

#endif
