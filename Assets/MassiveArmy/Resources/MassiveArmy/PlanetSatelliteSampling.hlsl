#ifndef MASSIVE_PLANET_SATELLITE_SAMPLING
#define MASSIVE_PLANET_SATELLITE_SAMPLING
Texture2D<float4> _OrbitalGlobeColour,_OrbitalGlobeSurface;
// Both globe maps repeat longitude and clamp latitude. The surface lookup
// reads mip zero, so it can share the colour sampler even without its own mips.
SamplerState sampler_OrbitalGlobeColour;
Texture2DArray<float4> _OrbitalTiles;
SamplerState sampler_OrbitalTiles;
StructuredBuffer<uint> _OrbitalTilePages;
float _OrbitalColourResolution,_OrbitalTileEnabled;
float4 _OrbitalTileLayout,_OrbitalDetailPages;

float4 SampleOrbitalPage(float4 prior,float2 faceUV,uint face,float footprint,float faceWeight,uint grid,uint start)
{
    float weight=faceWeight*(1-smoothstep(.8,1.8,footprint*grid*_OrbitalTileLayout.y));
    [branch]if(weight<=0)return prior;
    float2 pageUV=faceUV*grid;
    uint2 cell=min((uint2)pageUV,grid-1);
    uint slot=_OrbitalTilePages[start+(face*grid+cell.y)*grid+cell.x];
    [branch]if(slot==0)return prior;
    float2 local=pageUV-cell;
    // A resident tile and its fallback must meet without a rectangular seam.
    float edge=min(min(local.x,local.y),min(1-local.x,1-local.y));
    weight*=smoothstep(0,max(2/_OrbitalTileLayout.y,2*footprint*grid),edge);
    float2 uv=(local*_OrbitalTileLayout.y+_OrbitalTileLayout.z)/_OrbitalTileLayout.w;
    return lerp(prior,_OrbitalTiles.SampleLevel(sampler_OrbitalTiles,float3(uv,slot-1),0),weight);
}

float2 OrbitalGlobeUV(float3 direction)
{
    float longitude=dot(direction.xz,direction.xz)>1e-12?atan2(direction.z,direction.x)/6.283185307:0;
    return float2(longitude+.5,asin(clamp(direction.y,-1,1))/3.141592654+.5);
}

float4 SampleOrbitalSurface(float3 direction)
{
    return _OrbitalGlobeSurface.SampleLevel(sampler_OrbitalGlobeColour,OrbitalGlobeUV(direction),0);
}

float4 RefinePlanetSatellite(float3 direction,float4 colour)
{
    [branch]if(_OrbitalTileEnabled<=.5)return colour;
    float2 encoded=PlanetEncode(direction);
    uint face=(uint)floor(encoded.x);
    float2 faceUV=float2(encoded.x-face,encoded.y);
    float3 dx=ddx(direction),dy=ddy(direction);
    float footprint=PlanetCubeFootprint(direction,face,faceUV,dx,dy);
    float3 axes=abs(direction);
    float dominant=max(axes.x,max(axes.y,axes.z));
    float angularPixel=max(length(dx),length(dy));
    float mipSpan=clamp(4*angularPixel,.012,.035);
    float nextAxis=axes.x+axes.y+axes.z-dominant-min(axes.x,min(axes.y,axes.z));
    float faceWeight=smoothstep(mipSpan*.5,mipSpan,dominant-nextAxis);
    colour=SampleOrbitalPage(colour,faceUV,face,footprint,faceWeight,(uint)_OrbitalTileLayout.x,0);
    colour=SampleOrbitalPage(colour,faceUV,face,footprint,faceWeight,(uint)_OrbitalDetailPages.x,(uint)_OrbitalDetailPages.y);
    return SampleOrbitalPage(colour,faceUV,face,footprint,faceWeight,(uint)_OrbitalDetailPages.z,(uint)_OrbitalDetailPages.w);
}

float4 SamplePlanetSatellite(float3 direction)
{
    float angularPixel=max(length(ddx(direction)),length(ddy(direction)));
    float latitudeScale=max(.15,sqrt(saturate(1-direction.y*direction.y)));
    float lod=log2(max(1,angularPixel*_OrbitalColourResolution/(6.283185307*latitudeScale)));
    float4 colour=_OrbitalGlobeColour.SampleLevel(sampler_OrbitalGlobeColour,OrbitalGlobeUV(direction),lod);
    return RefinePlanetSatellite(direction,colour);
}
#endif
