#ifndef MASSIVE_PLANET_STAMPS
#define MASSIVE_PLANET_STAMPS
Texture2DArray<float> _PlanetStampMaps;SamplerState sampler_PlanetStampMaps;uint _PlanetUseStamps;
uint _PlanetPlateTerrain,_PlanetAirless;
struct PlanetStampCornerData {float4 u,v,appearance;};StructuredBuffer<PlanetStampCornerData> _PlanetStampCorners;
float PlanetStampEdge(float2 uv){
 float edge=saturate((.5-max(abs(uv.x),abs(uv.y)))*10);
 return edge*edge*(3-2*edge);
}
float2 PlanetStampCorner(float3 d,uint face,int2 lattice,float scale){const int points=25;PlanetStampCornerData c=_PlanetStampCorners[(face*points+lattice.y)*points+lattice.x];
 bool sparse=_PlanetPlateTerrain>=2;
 [branch]if(sparse&&c.appearance.y==0&&c.appearance.z==0)return float2(0,c.appearance.w);
 [branch]if(c.appearance.x<0){
  float q=length(d-c.u.xyz)*c.u.w;
  float bowl=max(0,1-q*q),rim=max(0,1-abs(q-1)*4);
  return float2(c.appearance.y*(.24*rim*rim-bowl*bowl),0);
 }
 float2 uv=float2(dot(d,c.u.xyz)+c.u.w,dot(d,c.v.xyz)+c.v.w);
 bool volcano=c.appearance.x>=14;
 bool singleStamp=sparse||volcano;
 if(singleStamp)uv*=_PlanetPlateTerrain>=3?(volcano?min(8,sqrt(scale)):1):scale;
 float edge=PlanetStampEdge(uv);
 [branch]if(edge<=0)return float2(0,c.appearance.w);
 float2 sampleUV=uv+.5;
 if(scale>1&&!singleStamp)sampleUV=1-abs(frac((uv*scale+.5)*.5)*2-1);
 float stamp=_PlanetStampMaps.SampleLevel(sampler_PlanetStampMaps,float3(sampleUV,c.appearance.x),0);
 float summitScale=scale*(_PlanetPlateTerrain>=9?.075:_PlanetPlateTerrain>=6?.21:.24);
 [branch]if(_PlanetPlateTerrain>=5&&!volcano&&summitScale>1){
  float2 summitUV=uv*summitScale;
  float summitEdge=PlanetStampEdge(summitUV);
  [branch]if(summitEdge>0)stamp+=_PlanetStampMaps.SampleLevel(sampler_PlanetStampMaps,float3(summitUV+.5,c.appearance.x),0)*summitEdge*.8;
 }
 return float2((stamp*c.appearance.y+c.appearance.z)*edge,c.appearance.w);
}
float2 PlanetStampedTerrain(float3 d,float scale){const int grid=24;float3 a=abs(d);uint face=a.x>=a.y&&a.x>=a.z?(d.x>=0?0:1):a.y>=a.z?(d.y>=0?2:3):(d.z>=0?4:5);
 float2 uv=float2(dot(d,PlanetU[face]),dot(d,PlanetV[face]))/dot(d,PlanetN[face]);float2 q=(uv+1)*(grid*.5);int2 cell=clamp((int2)floor(q),0,grid-1);float2 f=q-cell;f=f*f*(3-2*f);
 float2 h00=PlanetStampCorner(d,face,cell,scale),h10=PlanetStampCorner(d,face,cell+int2(1,0),scale),h01=PlanetStampCorner(d,face,cell+int2(0,1),scale),h11=PlanetStampCorner(d,face,cell+1,scale);
 return lerp(lerp(h00,h10,f.x),lerp(h01,h11,f.x),f.y);
}
#endif
