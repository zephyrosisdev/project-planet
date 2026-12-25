#ifndef MASSIVE_PLANET_RADIANCE
#define MASSIVE_PLANET_RADIANCE
// Keep invalid lighting and half-float overflow out of the HDR camera buffer.
// Bloom and temporal filtering can spread one bad pixel across the image.
float3 PlanetSafeRadiance(float3 colour,float3 fallback)
{
    return clamp(all(isfinite(colour))?colour:all(isfinite(fallback))?fallback:0,0,4096);
}

float3 PlanetSafeDirection(float3 direction,float3 fallback)
{
    float square=dot(direction,direction);
    return isfinite(square)&&square>1e-12?direction*rsqrt(max(square,1e-12)):fallback;
}
#endif
