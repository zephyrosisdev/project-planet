#ifndef PLANET_WEATHER_DENSITY
#define PLANET_WEATHER_DENSITY
float _WeatherNativeDouble;float _WeatherDetailNoiseLod,_WeatherNoiseSizeScale;float4 _WeatherDetailMotion,_WeatherNoiseTuning,_WeatherOctaves;float _WeatherNoiseFrequency;
float4 _WeatherStormNorth,_WeatherStormSouth;
// Remap within existing texture cells before hardware trilinear filtering.
// Quintic interpolation removes the visible grid/derivative breaks when a cell
// spans kilometres, without adding texture fetches or increasing the volume.
float WeatherNoiseAt(float3 p,float lod){
 #ifdef WEATHER_POINT_NOISE
 float mip=exp2(floor(lod));float3 grid=p/mip-.5,cell=floor(grid),f=frac(grid);
 f=f*f*f*(f*(f*6-15)+10);
 return _WeatherNoise.SampleLevel(sampler_WeatherNoise,(cell+f+.5)*mip/64,lod);
 #else
 // Preserve close-up quintic detail, then fade its coordinate warp continuously
 // into the mip-filtered field. Changing floor(lod) must not jump the noise phase.
 float3 grid=p-.5,cell=floor(grid),f=frac(grid);f=f*f*f*(f*(f*6-15)+10);
 float3 filtered=lerp(cell+f+.5,p,saturate(lod));
 return _WeatherNoise.SampleLevel(sampler_WeatherNoise,filtered/64,lod);
 #endif
}
float Noise(float3 p){return WeatherNoiseAt(p,_WeatherNoiseLod);}
float3 WeatherPoint(float3 p){return float3(p.x*_WeatherWind.y-p.z*_WeatherWind.x,p.y,p.x*_WeatherWind.x+p.z*_WeatherWind.y);}
float CloudBandNoise(float3 p,float lod){
 // Rotate the lattice out of the band's axes. Linear reconstruction avoids
 // the flat cell interiors produced by the erosion noise's quintic remap.
 float3 rotated=.8*p+.51231*p.yzx-.31231*p.zxy;
 return _WeatherNoise.SampleLevel(sampler_WeatherNoise,rotated/64,lod);
}
float3 SynopticCloudShape(float3 p,float3 offset,float footprint){
 // Twist the fronts in opposite directions on each hemisphere. Rotating the
 // tangent around a spherical centre keeps the field continuous at the poles.
 float north=dot(p,_WeatherStormNorth.xyz),south=dot(p,_WeatherStormSouth.xyz);
 float4 system=north>south?_WeatherStormNorth:_WeatherStormSouth;
 float alignment=max(north,south);
 float circulation=smoothstep(.961,.999,alignment);
 float3 undistorted=p;
 [branch]if(circulation>0){
  float sn,cs;sincos(system.w*circulation*.68,sn,cs);
  float3 tangent=p-system.xyz*alignment;
  p=system.xyz*alignment+tangent*cs+cross(system.xyz,tangent)*sn;
 }
 // Broad pressure systems feed elongated fronts and narrower filament bands.
 float broad=Noise(lerp(undistorted,p,.55)*float3(7.2,12.2,7.2)+offset);
 float front=Noise(lerp(undistorted,p,.85)*float3(16.6,29.2,16.6)+offset+float3(13,21,-8)+broad*float3(2.4,-3.8,1.6));
 float3 cellPoint=lerp(undistorted,p,.44)*float3(102,146,102)+offset+float3(-16,9,29);
 cellPoint+=front*float3(5,-9,7)+broad*float3(-11,6,8);
 float cells=CloudBandNoise(cellPoint,
  max(_WeatherNoiseLod,log2(max(1,footprint*146))));
 // Keep a finer cloud fringe without letting the stretched fibres dominate
 // the rounded convective cells. Fade the fringe as it becomes subpixel.
 float fringeFootprint=footprint*690;
 float fringe=0;
 [branch]if(fringeFootprint<2.5&&_WeatherNoiseLod<2){
  float3 fringePoint=lerp(undistorted,p,.46)*float3(440,690,440);
  fringePoint+=offset+float3(37,-11,53)+cells*float3(3,-4,2);
  fringe=(CloudBandNoise(fringePoint,max(_WeatherNoiseLod,log2(max(1,fringeFootprint))))-.5)
   *(1-smoothstep(1,2.5,fringeFootprint));
 }
 float latitude=(abs(p.y+.14*(broad-.5))-.45)*7;
 float belt=exp2(-latitude*latitude);
 float ring=smoothstep(.985,.998,alignment)*(1-smoothstep(.998,.99985,alignment));
 float eye=smoothstep(.9988,.9999,alignment);
 float waterVapour=broad*.51+front*.31+cells*.18+fringe*.075+.065*(belt-.4)+ring*.042-eye*.10;
 float threshold=lerp(.78,.26,_WeatherCloud.x);
 float cover=smoothstep(threshold-.060,threshold+.12,waterVapour);
 float core=smoothstep(threshold+.005,threshold+.155,waterVapour);
 float tower=core*lerp(.63,1,smoothstep(.22,.8,cells));
 // Low banks coexist with deep convective columns and feathered high edges.
 float base=lerp(.28,.065,core)+.045*(cells-.5);
 float thickness=lerp(.18,.93,tower)*lerp(.65,1,sqrt(cover));
 return float3(cover,base,min(.98,base+thickness));
}
// Coverage and vertical shape reuse the same filtered fields. The base and
// roof remain inside the conservative shell used by every ray/LOD/shadow pass.
float3 CloudShape(float3 up,float footprint){float3 p=WeatherPoint(up);float3 offset=float3(_WeatherWind.z,_WeatherWind.w,11.3);
 [branch]if(_WeatherStormNorth.w>0)return SynopticCloudShape(p,offset,footprint);
 float broad=Noise(p*8.2+offset),medium=Noise(p*18.1+offset),small=Noise(p*41.7+offset);
 float n=broad*.5+medium*.3+small*.2,threshold=lerp(.76,.24,_WeatherCloud.x);
 float cover=smoothstep(threshold-.055,threshold+.055,n);
 // A relatively flat condensation base under rounded towers of varying height.
 float base=.10+.09*(1-small)+.035*medium;
 float thickness=.31+.60*smoothstep(.2,.78,broad*.42+medium*.34+small*.24);
 // Thin the column toward horizontal coverage edges, forming sloped banks.
 thickness*=lerp(.3,1,sqrt(cover));
 float top=min(.96,base+thickness);
 return float3(cover,base,top);
}
float3 CloudShape(float3 up){return CloudShape(up,0);}
float Coverage(float3 up){return CloudShape(up).x;}
// Analytic averaging across a ray step avoids visible sheets when a large
// planet's thin cloud layer is crossed by only a handful of marching samples.
float CloudVerticalIntegral(float x){
 x=saturate(x);
 float base=x/.25,top=(1-x)/.6;
 return x<.25?.25*base*base*base*(1-.5*base):x<.4?x-.125:.575-.6*top*top*top*(1-.5*top);
}
float CloudVerticalFiltered(float layer,float3 shape,float halfWidth){
 float span=max(.01,shape.z-shape.y),local=(layer-shape.y)/span,w=max(.00001,halfWidth/span);
 return saturate((CloudVerticalIntegral(local+w)-CloudVerticalIntegral(local-w))/(2*w));
}
float CloudErosion(float3 detail,float footprintLod){
 float lod=max(max(_WeatherNoiseLod,_WeatherDetailNoiseLod),max(0,footprintLod));
 #ifdef WEATHER_POINT_NOISE
 lod=max(_WeatherNoiseLod,_WeatherDetailNoiseLod);
 #endif
 float erosion=WeatherNoiseAt(detail,lod)*.65+WeatherNoiseAt(detail*2.1,lod)*.35;
 // Optional fine octave bank. Fade count and amplitude before dropping distant
 // samples. The optical-depth caches use the two footprint-filtered base octaves.
 #if !defined(WEATHER_LIGHT_CACHE)
 int requested=clamp((int)_WeatherOctaves.x,2,16);
 [branch]if(_WeatherDetailNoiseLod<1&&_WeatherNoiseTuning.y>0&&requested>2){
  float available=(requested-2)*(1-_WeatherDetailNoiseLod);
  float frequency=max(2,_WeatherNoiseTuning.z),amplitude=1,total=0,fine=0;
  [loop]for(int octave=0;octave<14;octave++){
   if(octave>=available||amplitude<.001)break;
   float coordinateMagnitude=max(1,max(abs(detail.x),max(abs(detail.y),abs(detail.z))));
   if(frequency*coordinateMagnitude>1048576)break; // Avoid meaningless float sub-texel octaves.
   float weight=amplitude*saturate(available-octave);
   float octaveLod=max(lod,footprintLod+log2(max(1,frequency)));
   #ifdef WEATHER_POINT_NOISE
   octaveLod=lod;
   #endif
   fine+=WeatherNoiseAt(detail*frequency+float3(17.1,3.7,29.3)*(octave+1),octaveLod)*weight;total+=weight;
   amplitude*=clamp(_WeatherOctaves.y,.1,.85);frequency*=clamp(_WeatherOctaves.z,1.2,4);
  }
  erosion=lerp(erosion,fine/max(.00001,total),saturate(_WeatherNoiseTuning.y)*(1-_WeatherDetailNoiseLod));
 }
 #endif
 return lerp(erosion,smoothstep(.2,.8,erosion),saturate(_WeatherNoiseTuning.w));
}
float CloudDetailMetres(){
 float metres=350*max(.05,_WeatherNoiseSizeScale)/max(.1,_WeatherNoiseFrequency);
 // World scaling should expand the weather systems without inflating their
 // embedded billows to continental sizes.
 if(_WeatherStormNorth.w>0)metres=min(metres,max(350,_WeatherRadius*.0014));
 return metres;
}
// These are ray-marched density lobes, not particle meshes. Larger, softer
// interior lobes reuse the same two detail fetches at a lower spatial frequency.
float3 CloudDetailPoint(float3 p,float layer,float interior){
 float3 moving=WeatherPoint(p);
 float sn=_WeatherDetailMotion.x,cs=_WeatherDetailMotion.y;
 moving=float3(moving.x*cs-moving.z*sn,moving.y,moving.x*sn+moving.z*cs);
 // Keep vertical erosion visible even when planet scaling makes horizontal
 // noise cells much larger than the entire physical cloud layer.
 return moving*(_WeatherRadius/CloudDetailMetres())*(1-saturate(interior)*_WeatherDetailMotion.z)
     +float3(_WeatherWind.z,_WeatherWind.w,0)+layer*float3(1.3,3.25,2.2);
}
float CloudInterior(float vertical,float cover){return saturate(vertical)*smoothstep(.35,.85,cover);}
float CloudDensityFromErosion(float vertical,float cover,float interior,float erosion,float detailWeight){
 float edgeErosion=_WeatherStormNorth.w>0?lerp(.52,1,smoothstep(.14,.58,cover)):1;
 return saturate(cover-erosion*saturate(_WeatherNoiseTuning.x)*detailWeight*edgeErosion)*vertical*(1+interior*_WeatherDetailMotion.w);
}
float CloudSampleDensity(float3 p,float layer,float vertical,float cover,float detailWeight,float footprintLod){
 float interior=CloudInterior(vertical,cover);
 float erosion=CloudErosion(CloudDetailPoint(p,layer,interior),footprintLod);
 return CloudDensityFromErosion(vertical,cover,interior,erosion,detailWeight);
}
float CloudFootprintLod(float metres,float layerSpan){
 float horizontal=metres/CloudDetailMetres();
 return log2(max(1e-6,max(horizontal,4.1*layerSpan)));
}
float WeatherLayer(float3 p){
 #ifdef PLANET_GPU_DOUBLE
 if(_WeatherNativeDouble>.5){double square=dot((double3)p,(double3)p),inverse=(double)rsqrt((float)square);inverse*=1.5-.5*square*inverse*inverse;inverse*=1.5-.5*square*inverse*inverse;return (float)((square*inverse-1-(double)_WeatherAtmosphere.z)/(double)_WeatherAtmosphere.w);}
 #endif
 return (length(p)-1-_WeatherAtmosphere.z)/_WeatherAtmosphere.w;
}
bool WeatherRayShell(float3 centre,float eyeAltitude,float3 ray,float shellAltitude,out float2 range){
 #ifdef PLANET_GPU_DOUBLE
 if(_WeatherNativeDouble>.5){double alongD=dot((double3)ray,(double3)centre),cD=((double)eyeAltitude-shellAltitude)*(2+(double)eyeAltitude+shellAltitude),disc=alongD*alongD-cD;range=0;if(disc<0)return false;double inverse=(double)rsqrt(max(1e-30,(float)disc));inverse*=1.5-.5*disc*inverse*inverse;inverse*=1.5-.5*disc*inverse*inverse;double root=disc*inverse;range=float2((float)(alongD-root),(float)(alongD+root));return range.y>0;}
 #endif
 float along=dot(ray,centre);
 float c=(eyeAltitude-shellAltitude)*(2+eyeAltitude+shellAltitude);
 float discriminant=along*along-c;range=0;if(discriminant<0)return false;
 float root=sqrt(discriminant),q=along+(along<0?-root:root);
 if(abs(q)<1e-20){range=along;return range.y>0;}
 float other=c/q;range=float2(min(q,other),max(q,other));return range.y>0;
}
bool WeatherSphereFrom(float3 p,float3 ray,float radius,out float2 range){
 float along=-dot(ray,p);float3 side=p+ray*along;float disc=radius*radius-dot(side,side);range=0;
 if(disc<0)return false;float root=sqrt(disc);range=float2(along-root,along+root);return range.y>0;
}
#endif
