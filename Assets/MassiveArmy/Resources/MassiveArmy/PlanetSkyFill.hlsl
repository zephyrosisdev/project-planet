#ifndef MASSIVE_PLANET_SKY_FILL
#define MASSIVE_PLANET_SKY_FILL
// Ambient skylight in the same units as the sun, set by PlanetLighting.
// HDRP supplies no usable ambient probe to these procedural draws.
float3 _PlanetSkyAmbient,_PlanetSkyUp;
float3 PlanetSkyFill(float3 albedo,float3 normal)
{
    return albedo*_PlanetSkyAmbient*(lerp(.55,1,saturate(dot(normal,_PlanetSkyUp)*.5+.5))/3.14159265);
}
#endif
