#ifndef PLANET_AIR_SCATTERING
#define PLANET_AIR_SCATTERING
Texture2DArray<float2> _AirColumns;SamplerState sampler_AirColumns;
// enabled, column slice, Rayleigh strength * pressure, aerosol strength * pressure * haze
float4 _AirScattering;
float4 _AirVariation,_AirGravityTide;
struct AirIntegral {float3 light;float3 transmission;};
AirIntegral EmptyAir(){AirIntegral a;a.light=0;a.transmission=1;return a;}
struct SplitAirIntegral {AirIntegral front;AirIntegral back;};
float AirNearFade(){
 // Scale the foreground clarity with the atmosphere, bounded in metres.
 return clamp(_WeatherAtmosphere.x*_WeatherRadius*.025,250,2000)/max(1,_WeatherRadius);
}
float AirSegmentLength(float start,float end,float nearFade){
 // Analytically integrate a density ramp of min(distance / nearFade, 1).
 // This gives quadratic optical depth up close and the usual density beyond
 // the knee. Splitting at a cloud does not change the total integral.
 float a=min(start,nearFade),b=min(end,nearFade);
 return (b-a)*(b+a)*(.5/nearFade)+max(0,end-max(start,nearFade));
}
void AccumulateAir(inout AirIntegral a,float3 extinction,float3 source,float distance){
 if(distance<=0)return;float3 segment=exp(-extinction*distance);
 a.light+=a.transmission*(1-segment)/max(extinction,1e-8)*source;a.transmission*=segment;
}
float AirHeightAlongRay(float3 ray,float t){
 float3 eye=-_WeatherCentre,delta=ray*t;
 return max(0,_WeatherEyeAltitude+(2*dot(eye,delta)+dot(delta,delta))/(length(eye+delta)+length(eye)));
}
float AirTideVariation(float3 up){
 float variation=1;
 float solar=dot(up,_WeatherSun),gravity=dot(up,_AirGravityTide.xyz);
 variation+=_AirVariation.z*(1.5*solar*solar-.5)+_AirVariation.w*_AirGravityTide.w*(1.5*gravity*gravity-.5);
 return clamp(variation,.8,1.2);
}
float3 AirSunTransmission(float3 up,float h,float variation){
 float radius=1+h,mu=dot(up,_WeatherSun),horizon=-sqrt(max(0,h*(2+h)))/radius;
 float visibility=smoothstep(horizon-.004675,horizon+.004675,mu);
 if(visibility<=0)return 0;
 float u=sqrt(saturate((mu-horizon)/max(1e-6,1-horizon))),v=sqrt(saturate(h/max(1e-8,_WeatherAtmosphere.x)));
 float2 grid=float2(u,v)*float2(127,63),f=frac(grid);f=f*f*f*(f*(f*6-15)+10);
 float2 uv=(floor(grid)+f+.5)/float2(128,64);
 float2 columns=_AirColumns.SampleLevel(sampler_AirColumns,float3(uv,_AirScattering.y),0);
 return visibility*exp((-columns.x*float3(.0464,.108,.264)*_AirScattering.z-columns.y*.024*_AirScattering.w)*variation);
}
float3 AirSunTransmission(float3 up,float h){return AirSunTransmission(up,h,AirTideVariation(up));}
float AirSunwardHaze(float mu){
 float sunElevation=dot(normalize(-_WeatherCentre),_WeatherSun);
 return 1-.72*smoothstep(.25,.75,sunElevation)*smoothstep(.78,.998,mu);
}
SplitAirIntegral ScatterAirSplit(float3 ray,float start,float end,int samples,float split){
 SplitAirIntegral a;a.front=EmptyAir();a.back=EmptyAir();if(end<=start)return a;
 float2 scale=max(float2(1e-8,1e-8),_WeatherAtmosphere.x*float2(.125,.01875));
 float3 betaR=float3(.0464,.108,.264)*_AirScattering.z/scale.x;
 float betaM=.024*_AirScattering.w/scale.y;
 float mu=dot(ray,_WeatherSun),phaseR=.0596831*(1+mu*mu),g=.76;
 float phaseM=.0795775*(1-g*g)/pow(max(.01,1+g*g-2*g*mu),1.5)*AirSunwardHaze(mu);
 float step=(end-start)/samples,nearFade=AirNearFade();
 // Broad density fields are coherent through the short column. Sample once at
 // closest approach instead of adding a 3D texture fetch to every march step.
 float closest=clamp(dot(_WeatherCentre,ray),start,end);float3 noiseUp=normalize(ray*closest-_WeatherCentre);
 float noiseOffset=0;if(_AirVariation.x>0)noiseOffset=(WeatherNoiseAt(noiseUp*_AirVariation.y+_WeatherWind.z,1)*2-1)*_AirVariation.x;
 [loop]for(int i=0;i<samples;i++){
  float t=start+(i+.5)*step;float3 p=ray*t-_WeatherCentre;
  float h=AirHeightAlongRay(ray,t);float3 up=normalize(p);float variation=clamp(AirTideVariation(up)+noiseOffset,.8,1.2);
  float top=_WeatherAtmosphere.x*min(1,.98+(variation-1)*.25);
  float2 density=exp(-h/scale)*variation*(1-smoothstep(top*.7,top,h));
  float3 extinction=betaR*density.x+betaM*density.y;
  float cloudLight=AirCloudSunlight(p,mu);
  float3 source=betaR*density.x*phaseR*lerp(.64,1,cloudLight)+betaM*density.y*.9*phaseM*cloudLight;
  // Keep all sample positions fixed. Partition the one straddling segment
  // analytically, so a vanishing cloud cannot change the air quadrature.
  float segmentStart=start+i*step,segmentEnd=segmentStart+step;
  float cut=clamp(split,segmentStart,segmentEnd);
  float3 litSource=source*AirSunTransmission(up,h,variation)*_WeatherSunColour*20;
  AccumulateAir(a.front,extinction,litSource,AirSegmentLength(segmentStart,cut,nearFade));
  AccumulateAir(a.back,extinction,litSource,AirSegmentLength(cut,segmentEnd,nearFade));
 }
 return a;
}
AirIntegral ScatterAir(float3 ray,float start,float end,int samples){SplitAirIntegral a=ScatterAirSplit(ray,start,end,samples,end);return a.front;}
#endif
