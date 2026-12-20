Shader "MassiveArmy/Planet weather" {
 SubShader {Tags {"RenderType"="Transparent"}
 HLSLINCLUDE
 #pragma multi_compile _ PLANET_GPU_DOUBLE
 #include "UnityCG.cginc"
 #include "CelestialWarp.hlsl"
 float4 _CelestialWarp;
 // HDRP can allocate camera depth as an array even for a non-XR camera.
 #if defined(WEATHER_DEPTH_ARRAY)
 Texture2DArray<float> _WeatherSceneDepth;
 float SceneDepth(int2 pixel){return _WeatherSceneDepth.Load(int4(pixel,0,0));}
 #else
 Texture2D<float> _WeatherSceneDepth;
 float SceneDepth(int2 pixel){return _WeatherSceneDepth.Load(int3(pixel,0));}
 #endif
 Texture2D<float> _WeatherLocalDepth;
 Texture2D<float4> _WeatherIntegrated,_WeatherTransmission;Texture3D<float> _WeatherNoise;SamplerState sampler_WeatherNoise;
 float4 _WeatherFullSize,_WeatherHalfSize,_WeatherView,_WeatherBounds,_WeatherAtmosphere,_WeatherCloud,_WeatherWind,_WeatherDepthProjection;
 float3 _WeatherRight,_WeatherUp,_WeatherForward,_WeatherCentre,_WeatherSun,_WeatherAirColour,_WeatherCloudColour;
 float4 _WeatherAdaptiveDetail,_WeatherLocalAnchor,_WeatherLocalRotation;
 float _WeatherDiagnosticStage,_WeatherDiagnosticCloudAlpha;float3 _WeatherNoiseProbePoint;
 float _WeatherRadius,_WeatherLocal,_WeatherNoiseLod,_WeatherEyeAltitude;
 Texture3D<float> _WeatherLightCache;SamplerState sampler_WeatherLightCache;
 Texture2D<float> _WeatherGroundShadow;SamplerState sampler_WeatherGroundShadow;
 float4 _WeatherGroundShadowSize;
 float4 _WeatherLighting,_WeatherCloudLod,_WeatherLightEffects,_WeatherLightSize;float _WeatherPrecisionEnabled;float3 _WeatherSunColour;
 float4 _WeatherCabinEye;float4x4 _WeatherWorldToCabin;
 float3 _WeatherAftMin,_WeatherAftMax,_WeatherBridgeMin,_WeatherBridgeMax;
 struct V {float4 position:SV_POSITION;float2 ndc:TEXCOORD0;};
 V Full(uint id:SV_VertexID){V o;float2 uv=float2((id<<1)&2,id&2);o.ndc=uv*2-1;o.position=float4(o.ndc,0,1);return o;}
 // Bounds are computed in camera view coordinates. HDRP's render-target projection
 // can invert Y; both the rasterized quad and its ray coordinates must use that flip.
 V Body(uint id:SV_VertexID){const float2 c[6]={float2(0,0),float2(1,0),float2(1,1),float2(0,0),float2(1,1),float2(0,1)};V o;o.ndc=lerp(_WeatherBounds.xy,_WeatherBounds.zw,c[id]);o.ndc.y*=_WeatherView.z;o.position=float4(o.ndc,0,1);return o;}
 bool HasDepth(float d){
 #if defined(UNITY_REVERSED_Z)
 return d>0;
 #else
 return d<1;
 #endif
 }
 // Decode using the same projection that wrote the procedural scene depth.
 // UnityCG's legacy camera constant buffer is not HDRP's ShaderVariablesGlobal buffer.
 float Eye(float d){
  if(!isfinite(d)||!HasDepth(d))return 1e20;
  float denominator=d*_WeatherDepthProjection.z+_WeatherDepthProjection.w+_WeatherDepthProjection.x;
  if(abs(denominator)<1e-12)return 1e20;
  float depth=abs(_WeatherDepthProjection.y/denominator);
  return isfinite(depth)?min(depth,1e20):1e20;
 }
 // The low-resolution integration represents a full-resolution depth footprint.
 // Comparing only its nearest corner against a steep planet face can reject all
 // four upsample taps and abruptly remove both cloud light and air extinction.
 void DepthFootprint(int2 halfPixel,out float nearest,out float farthest){
  float2 ratio=_WeatherFullSize.xy/max(1,_WeatherHalfSize.xy);int2 p=(int2)floor(halfPixel*ratio),last=(int2)ceil((halfPixel+1)*ratio)-1,limit=int2(_WeatherFullSize.xy)-1;
  nearest=1e20;farthest=0;
  [unroll]for(int y=0;y<2;y++)[unroll]for(int x=0;x<2;x++){float d=Eye(_WeatherLocalDepth.Load(int3(min(p+int2(x,y)*max(int2(0,0),last-p),limit),0)));nearest=min(nearest,d);farthest=max(farthest,d);}
 }
 float NearDepth(int2 halfPixel){float nearest,farthest;DepthFootprint(halfPixel,nearest,farthest);return nearest;}
 float DepthWeight(int2 halfPixel,float current){
  float nearest,farthest;DepthFootprint(halfPixel,nearest,farthest);
  float difference=max(nearest-current,current-farthest);
  return exp(-max(0,difference)/max(.5,current*.01));
 }
 float CopyDepth(V i):SV_Target{return SceneDepth(int2(i.position.xy));}
 float2 RoomRange(float3 inverseRay,float3 low,float3 high){
  float3 a=(low-_WeatherCabinEye.xyz)*inverseRay,b=(high-_WeatherCabinEye.xyz)*inverseRay;
  float3 enter=min(a,b),leave=max(a,b);return float2(max(enter.x,max(enter.y,enter.z)),min(leave.x,min(leave.y,leave.z)));
 }
 float CabinExit(float3 ray){
  [branch]if(_WeatherCabinEye.w<.5)return 0;
  float3 direction=mul((float3x3)_WeatherWorldToCabin,ray);
  float3 inverseRay=rcp(lerp(-1,1,step(0,direction))*max(abs(direction),1e-6));
  float2 aft=RoomRange(inverseRay,_WeatherAftMin,_WeatherAftMax),bridge=RoomRange(inverseRay,_WeatherBridgeMin,_WeatherBridgeMax);
  if(aft.x<=0&&aft.y>0)return bridge.x<=aft.y+.001&&bridge.y>0?max(aft.y,bridge.y):aft.y;
  if(bridge.x<=0&&bridge.y>0)return aft.x<=bridge.y+.001&&aft.y>0?max(bridge.y,aft.y):bridge.y;
  return 0;
 }
 bool Sphere(float3 ray,float radius,out float2 range){float along=dot(ray,_WeatherCentre);float3 side=_WeatherCentre-ray*along;float disc=radius*radius-dot(side,side);range=0;if(disc<0)return false;float root=sqrt(disc);range=float2(along-root,along+root);return range.y>0;}
 #include "PlanetWeatherDensity.hlsl"
 #include "PlanetAirScattering.hlsl"
 float Day(float3 p){float r=length(p),horizon=-sqrt(saturate(1-1/(r*r)));return smoothstep(horizon-.025,horizon+.055,dot(p/r,_WeatherSun));}
 bool SphereAltitude(float3 ray,float altitude,out float2 range){return _WeatherPrecisionEnabled>.5?WeatherRayShell(_WeatherCentre,_WeatherEyeAltitude,ray,altitude,range):Sphere(ray,1+altitude,range);}
 float CloudLayerAlongRay(float3 ray,float t){
  #ifdef PLANET_GPU_DOUBLE
  if(_WeatherNativeDouble>.5){double3 e=-(double3)_WeatherCentre,changeRay=(double3)ray*(double)t;double a=e.x*e.x+e.y*e.y+e.z*e.z;double3 next=e+changeRay;double b=next.x*next.x+next.y*next.y+next.z*next.z;double ia=(double)rsqrt((float)a),ib=(double)rsqrt((float)b);ia*=1.5-.5*a*ia*ia;ia*=1.5-.5*a*ia*ia;ib*=1.5-.5*b*ib*ib;ib*=1.5-.5*b*ib*ib;double numerator=2*(e.x*changeRay.x+e.y*changeRay.y+e.z*changeRay.z)+changeRay.x*changeRay.x+changeRay.y*changeRay.y+changeRay.z*changeRay.z;return saturate((float)(((double)_WeatherEyeAltitude+numerator/(a*ia+b*ib)-(double)_WeatherAtmosphere.z)/(double)_WeatherAtmosphere.w));}
  #endif
  float3 eye=-_WeatherCentre,delta=ray*t;
  float change=(2*dot(eye,delta)+dot(delta,delta))/(length(eye+delta)+length(eye));
  return saturate((_WeatherEyeAltitude+change-_WeatherAtmosphere.z)/_WeatherAtmosphere.w);
 }
 float2 CloudCacheUv(float3 up){return float2(atan2(up.z,up.x)/6.283185307+.5,asin(clamp(up.y,-1,1))/3.141592654+.5);}
 float CloudOpticalDepthAt(float3 p,float layer){
  float radius=length(p);float3 up=p/radius;
  [branch]if(_WeatherLighting.z>.5){float3 uv=float3(CloudCacheUv(up),(layer*max(1,_WeatherLightSize.z-1)+.5)/max(1,_WeatherLightSize.z));return _WeatherLightCache.SampleLevel(sampler_WeatherLightCache,uv,0);}
  float3 shape=CloudShape(up);float remaining=max(0,shape.z-max(layer,shape.y));
  return shape.x*.58*.575*_WeatherCloud.y*_WeatherAtmosphere.w*remaining/max(.12,dot(up,_WeatherSun));
 }
 float CloudOpticalDepth(float3 p){return CloudOpticalDepthAt(p,saturate(WeatherLayer(p)));}
 float3 CloudLight(float3 p,float layer,float3 ray){
  float day=Day(p),sun=day*(.16+.84*saturate(dot(normalize(p),_WeatherSun))),mu=dot(ray,_WeatherSun);
  float3 simple=_WeatherCloudColour*(.018+sun*(.35+1.25*saturate(layer)))*(1+pow(saturate(mu),12)*.55);
  [branch]if(_WeatherLighting.x<=0)return simple;
  float contrast=_WeatherCloudLod.y>0?max(.5,_WeatherCloudLod.y):1.65;
  float tau=CloudOpticalDepthAt(p,layer),direct=exp(-tau*contrast);
  // Forward scattering plus a broad, attenuated multiple-scattering approximation.
  float anisotropy=clamp(_WeatherLightEffects.x,0,.85);
  float phase=(1-anisotropy*anisotropy)/pow(max(.02,1+anisotropy*anisotropy-2*anisotropy*mu),1.5);
  float interior=1-exp(-tau*.7);
  phase=lerp(phase,1,interior*.6);
  float multiple=saturate(_WeatherLightEffects.y)*interior*exp(-tau*.32);
  float energy=direct*(.45+.55*min(4,phase))+multiple;
  // Contrast belongs in the shadow response, not an overall exposure reduction:
  // most daylight cloud surfaces stay white, with dense pockets dropping to grey.
  float ambient=clamp(_WeatherLightEffects.z,.02,.6)*lerp(.66,1,smoothstep(.13,.68,layer));
  float shade=lerp(ambient,1.12,smoothstep(.02,.38,energy));
  float3 sunlight=_WeatherSunColour;
  [branch]if(_AirScattering.x>.5)sunlight*=AirSunTransmission(normalize(p),max(0,length(p)-1));
  float3 scattered=_WeatherCloudColour*(.012+sunlight*day*shade);
  return lerp(simple,scattered,_WeatherLighting.x)*max(.25,_WeatherLightEffects.w);
 }
 float GroundShadowOpticalDepth(float3 up){
  // Cubic reconstruction using four bilinear taps. The periodic longitude
  // sampler keeps the shadow continuous across the wrap.
  float2 grid=CloudCacheUv(up)*_WeatherGroundShadowSize.xy-.5;
  float2 cell=floor(grid),f=frac(grid),g=1-f;
  float2 w0=g*g*g/6,w1=(4+f*f*(3*f-6))/6;
  float2 w2=(4+g*g*(3*g-6))/6,w3=f*f*f/6;
  float2 a=w0+w1,b=w2+w3;
  float2 lo=(cell-.5+w1/a)*_WeatherGroundShadowSize.zw;
  float2 hi=(cell+1.5+w3/b)*_WeatherGroundShadowSize.zw;
  return _WeatherGroundShadow.SampleLevel(sampler_WeatherGroundShadow,lo,0)*a.x*a.y
       + _WeatherGroundShadow.SampleLevel(sampler_WeatherGroundShadow,float2(hi.x,lo.y),0)*b.x*a.y
       + _WeatherGroundShadow.SampleLevel(sampler_WeatherGroundShadow,float2(lo.x,hi.y),0)*a.x*b.y
       + _WeatherGroundShadow.SampleLevel(sampler_WeatherGroundShadow,hi,0)*b.x*b.y;
 }
 float GroundCloudShadow(float3 ray,float stop){
  [branch]if(_WeatherLighting.y<=0||_WeatherCloud.w<.5||stop>1e15)return 0;
  // Exclude sealed cabin walls, preserving exterior shadows through its windows.
  if(_WeatherCabinEye.w>.5&&stop<=CabinExit(ray)+.1)return 0;
  float3 p=ray*(stop/_WeatherRadius)-_WeatherCentre;float radius=length(p),bottom=1+_WeatherAtmosphere.z;
  if(radius<.98||radius>=bottom+_WeatherAtmosphere.w)return 0;
  float day=saturate(dot(p/radius,_WeatherSun)*5);if(day<=0)return 0;
  bool below=radius<=bottom;
  if(below){float2 enter;if(!WeatherSphereFrom(p,_WeatherSun,bottom,enter))return 0;p+=_WeatherSun*max(0,enter.y);}
  // Optical depth integrates the varying cloud column: thin wisps transmit
  // sunlight, while thick banks approach the configured maximum shadow.
  float contrast=_WeatherCloudLod.y>0?max(.5,_WeatherCloudLod.y):1.65;
  float strength=min(.75,_WeatherLighting.y*(5.0/3.0));
  float tau;
  [branch]if(below&&_WeatherLighting.z>.5)tau=GroundShadowOpticalDepth(normalize(p));
  else tau=CloudOpticalDepth(p);
  return saturate(strength*day*(1-exp(-tau*contrast)));
 }
 float4 Air(float3 ray,float start,float end,int samples){
  if(end<=start)return 0;
  float step=(end-start)/samples,transmission=1;float3 colour=0;float scale=max(.00001,_WeatherAtmosphere.x*.18);
  [loop]for(int i=0;i<samples;i++){float3 p=ray*(start+(i+.5)*step)-_WeatherCentre;float altitude=max(0,length(p)-1);float density=exp(-altitude/scale);float a=1-exp(-density*step/scale*_WeatherAtmosphere.y*.32);
   float day=Day(p),mu=dot(ray,_WeatherSun);float3 lit=_WeatherAirColour*(.018+day*(.65+.35*mu*mu))+float3(1,.73,.42)*day*pow(saturate(mu),24)*.35;
   colour+=transmission*a*lit*3;transmission*=1-a;
  }return float4(colour,1-transmission);
 }
 AirIntegral Atmosphere(float3 ray,float start,float end,int samples){
  [branch]if(_AirScattering.x>.5)return ScatterAir(ray,start,end,samples);
  float4 legacy=Air(ray,start,end,samples);AirIntegral a;a.light=legacy.rgb;a.transmission=1-legacy.a;return a;
 }
 // Keep a small amount of night-time transmission for city lights. This
 // affects cloud extinction only; existing opaque depth still bounds the ray.
 float4 NightCloud(float4 cloud,float3 p){float cap=lerp(1,.88,1-Day(p));float scale=min(1,cap/max(.00001,cloud.a));return cloud*scale;}
 float4 Clouds(float3 ray,float begin,float stop,float jitter){
  if(_WeatherCloud.w<.5)return 0;float bottom=1+_WeatherAtmosphere.z,top=bottom+_WeatherAtmosphere.w;float2 outer,inner;
  if(!SphereAltitude(ray,_WeatherAtmosphere.z+_WeatherAtmosphere.w,outer))return 0;float start=max(begin,outer.x),end=min(stop,outer.y);
  if(end<=start)return 0;
  // A ray can cross cloud, empty space below its base, then cloud again.
  // Keep both cloud intervals: dropping the second creates a circular cutoff
  // at the inner sphere's silhouette when the camera enters the cloud base.
  float gapStart=end,gapEnd=end;
  if(SphereAltitude(ray,_WeatherAtmosphere.z,inner)){gapStart=clamp(inner.x,start,end);gapEnd=clamp(inner.y,start,end);}
  float first=gapStart-start,gap=gapEnd-gapStart,distance=end-start-gap;
  if(distance<=0)return 0;
  // All detail levels share shell geometry, lighting and shadow evaluation.
  float middlePath=distance*.5,middle=start+middlePath+(middlePath>=first?gap:0);
  float3 middlePoint=ray*middle-_WeatherCentre,up=normalize(middlePoint),shape=CloudShape(up);float mask=shape.x;
  float farAlpha=1-exp(-mask*_WeatherCloud.y*distance*.58*.575*(shape.z-shape.y)*(1+CloudInterior(1,mask)*_WeatherDetailMotion.w));float4 farCloud=float4(CloudLight(middlePoint,.65,ray)*farAlpha,farAlpha);
  [branch]if(_WeatherCloud.z<=.001)return NightCloud(farCloud,middlePoint);
  // Reduce marching and noise bandwidth when a body occupies less of the view.
  int maximum=_WeatherCloudLod.x>0?(int)_WeatherCloudLod.x:12;
  int samples=_WeatherCloud.z>.66?maximum:_WeatherCloud.z>.33?max(4,maximum*2/3):4;
  if(_WeatherCloudLod.x>0)samples=min(samples,(int)_WeatherCloudLod.x);
  float transmission=1,step=distance/samples;float3 colour=0;
  [loop]for(int i=0;i<samples;i++){
   float path=(i+jitter)*step,t=start+path+(path>=first?gap:0);float3 p=ray*t-_WeatherCentre;float layer=CloudLayerAlongRay(ray,t);
   float3 localShape=CloudShape(normalize(p));
   float halfWidth=abs(dot(normalize(p),ray))*step*.5/max(1e-8,_WeatherAtmosphere.w);
   float vertical=CloudVerticalFiltered(layer,localShape,halfWidth);
   float cover=localShape.x;if(cover<.001||vertical<.001)continue;// Use the existing mip chain to integrate sub-pixel/sub-step detail.
   // A large on-screen planet must not force metre-scale erosion to mip zero.
   float footprint=max(step*_WeatherRadius,2*t*_WeatherRadius*_WeatherView.y/max(1,_WeatherHalfSize.y));
   float density=CloudSampleDensity(p,layer,vertical,cover,_WeatherCloud.z,CloudFootprintLod(footprint,2*halfWidth));
   [branch]if(_WeatherAdaptiveDetail.x>0){
    float3 relative=ray*(t*_WeatherRadius);float sn=_WeatherLocalRotation.x,cs=_WeatherLocalRotation.y;
    float3 rotated=float3(relative.x*cs-relative.z*sn,relative.y,relative.x*sn+relative.z*cs);
    float3 local=(_WeatherLocalAnchor.xyz+rotated)/max(1,_WeatherAdaptiveDetail.y);
    float localLod=max(0,log2(max(1e-6,footprint/max(1,_WeatherAdaptiveDetail.y)))),localSecondLod=localLod+1;
    #ifdef WEATHER_POINT_NOISE
    localLod=localSecondLod=0;
    #endif
    float erosion=WeatherNoiseAt(local,localLod)*.6+WeatherNoiseAt(local*2+17.3,localSecondLod)*.4;
    float localDensity=saturate(cover-erosion*saturate(_WeatherNoiseTuning.x))*vertical*(1+CloudInterior(vertical,cover)*_WeatherDetailMotion.w);
    density=lerp(density,localDensity,_WeatherAdaptiveDetail.x);
   }
   float a=1-exp(-density*_WeatherCloud.y*step);colour+=transmission*a*CloudLight(p,layer,ray);transmission*=1-a;if(transmission<.015)break;
  }
  return NightCloud(lerp(farCloud,float4(colour,1-transmission),_WeatherCloud.z),middlePoint);
 }
 SplitAirIntegral AtmosphereSplit(float3 ray,float start,float end,int samples,float split){
  if(_AirScattering.x>.5)return ScatterAirSplit(ray,start,end,samples,split);
  SplitAirIntegral a;a.front=EmptyAir();a.back=EmptyAir();if(end<=start)return a;
  float step=(end-start)/samples,scale=max(.00001,_WeatherAtmosphere.x*.18);
  [loop]for(int i=0;i<samples;i++){float3 p=ray*(start+(i+.5)*step)-_WeatherCentre;float altitude=max(0,length(p)-1),density=exp(-altitude/scale);
   float day=Day(p),mu=dot(ray,_WeatherSun);float3 lit=_WeatherAirColour*(.018+day*(.65+.35*mu*mu))+float3(1,.73,.42)*day*pow(saturate(mu),24)*.35;
   float extinction=density/scale*_WeatherAtmosphere.y*.32,frontLength=clamp(split-(start+i*step),0,step);
   AccumulateAir(a.front,extinction,extinction*lit*3,frontLength);AccumulateAir(a.back,extinction,extinction*lit*3,step-frontLength);
  }return a;
 }
 struct WeatherIntegral {float4 light:SV_Target0;float4 transmission:SV_Target1;};
 WeatherIntegral WeatherOutput(float3 light,float3 transmission){WeatherIntegral result;result.light=float4(max(0,light),1-dot(saturate(transmission),float3(.2126,.7152,.0722)));result.transmission=float4(saturate(transmission),1);return result;}
 WeatherIntegral Integrate(V i){
  #ifdef WEATHER_DIAGNOSTIC
  if(_WeatherDiagnosticStage==1)return WeatherOutput(float3(1,0,0),.5);
  if(_WeatherDiagnosticStage==3)return WeatherOutput(WeatherNoiseAt(_WeatherNoiseProbePoint,_WeatherDetailNoiseLod).xxx,.5);
  #endif
  // Derive the ray from its pixel, not interpolated bounds-quad coordinates.
  // Moving/changing the quad must not perturb the ray or the cloud noise phase.
  float2 integrationSize=_WeatherHalfSize.x>0?_WeatherHalfSize.xy:_WeatherFullSize.xy;
  float2 ndc=i.position.xy/max(1,integrationSize)*2-1;
  #if UNITY_UV_STARTS_AT_TOP
  ndc.y=-ndc.y;
  #endif
  float3 displayRay=normalize(_WeatherForward+_WeatherRight*(ndc.x*_WeatherView.x*_WeatherView.y)+_WeatherUp*(ndc.y*_WeatherView.y*_WeatherView.z));
  float3 ray=CelestialUnwarpDirection(displayRay,_CelestialWarp);
  float2 atmosphere;if(!SphereAltitude(ray,max(_WeatherAtmosphere.x,_WeatherAtmosphere.z+_WeatherAtmosphere.w),atmosphere))return WeatherOutput(0,1);float start=max(CabinExit(displayRay)/_WeatherRadius,max(0,atmosphere.x)),end=atmosphere.y;
  // Use the actual integration-to-camera ratio: Ultra is full resolution,
  // High is 3/4 and overrides can vary. A fixed x2 samples unrelated depth.
  float2 depthRatio=_WeatherFullSize.xy/max(1,_WeatherHalfSize.xy);
  int2 pixel=clamp(int2(i.position.xy*depthRatio),int2(0,0),int2(_WeatherFullSize.xy)-1);float forward=max(.001,dot(displayRay,_WeatherForward));
  float rawLocal=_WeatherLocalDepth.Load(int3(pixel,0));float stop=NearDepth(int2(i.position.xy))/forward;
  {float raw=SceneDepth(pixel);if(HasDepth(raw)&&abs(raw-rawLocal)>1e-10){float scaled=Eye(raw)/forward;float physical=scaled<10000?10000*scaled/max(.0001,10000-scaled):1e20;stop=min(stop,physical);}}
  float shadow=GroundCloudShadow(ray,stop);
  end=min(end,stop/_WeatherRadius);float2 ground;if(SphereAltitude(ray,0,ground)&&ground.x>0)end=min(end,ground.x);
  #ifdef WEATHER_DIAGNOSTIC
  if(_WeatherDiagnosticStage==2)return WeatherOutput(float3(start,end,stop/_WeatherRadius),.5);
  #endif
  if(end<=start)return WeatherOutput(0,1-shadow);
  uint key=(uint)pixel.x*1973u+(uint)pixel.y*9277u+89173u;key^=key>>16;key*=0x7feb352du;key^=key>>15;float jitter=(key&65535u)/65536.0;
  float4 cloud=Clouds(ray,start,end,jitter);AirIntegral result;float2 cloudRange;
  #ifdef WEATHER_DIAGNOSTIC
  if(_WeatherDiagnosticStage==4)cloud=float4(0,0,0,_WeatherDiagnosticCloudAlpha);
  #endif
  #ifdef WEATHER_POINT_NOISE
  // Diagnostic baseline: the previous opacity-dependent sample layout.
  // Air between the eye and a cloud must composite in front of that cloud.
  // The former cloud-over-all-air blend reversed this order. Split the same
  // six air samples around the first cloud entry; retain twelve cloud samples.
  if(cloud.a>0&&SphereAltitude(ray,_WeatherAtmosphere.z+_WeatherAtmosphere.w,cloudRange)){
   float split=clamp(cloudRange.x,start,end);int frontSamples=split>start?3:0;
   AirIntegral front=EmptyAir();if(frontSamples>0)front=Atmosphere(ray,start,split,frontSamples);
   AirIntegral back=Atmosphere(ray,split,end,6-frontSamples);
   result.light=front.light+front.transmission*(cloud.rgb+back.light*(1-cloud.a));
   result.transmission=front.transmission*back.transmission*(1-cloud.a);
  }else result=Atmosphere(ray,start,end,6);
  #else
  // Cloud composition may partition optical depth, never the sample locations.
  float split=end;if(cloud.a>0&&SphereAltitude(ray,_WeatherAtmosphere.z+_WeatherAtmosphere.w,cloudRange))split=clamp(cloudRange.x,start,end);
  SplitAirIntegral air=AtmosphereSplit(ray,start,end,6,split);
  result.light=air.front.light+air.front.transmission*(cloud.rgb+air.back.light*(1-cloud.a));
  result.transmission=air.front.transmission*air.back.transmission*(1-cloud.a);
  #endif
  // The soft shadow attenuates the opaque scene before atmospheric scattering.
  result.transmission*=1-shadow;
  // Invalid reconstruction must leave the opaque scene intact. A single NaN
  // reaching HDRP exposure/bloom can contaminate the entire zoomed-out view.
  if(!all(isfinite(result.light))||!all(isfinite(result.transmission)))return WeatherOutput(0,1);
  return WeatherOutput(result.light,result.transmission);
 }
 float4 Composite(V i):SV_Target{
  int2 pixel=int2(i.position.xy);float current=Eye(_WeatherLocalDepth.Load(int3(pixel,0)));float2 hp=(pixel+.5)*_WeatherHalfSize.xy/_WeatherFullSize.xy-.5;int2 base=(int2)floor(hp);float2 f=frac(hp);float4 colour=0;float total=0;
  [unroll]for(int y=0;y<2;y++)[unroll]for(int x=0;x<2;x++){int2 at=clamp(base+int2(x,y),int2(0,0),int2(_WeatherHalfSize.xy)-1);
   float weight=(x?f.x:1-f.x)*(y?f.y:1-f.y)*DepthWeight(at,current);colour+=_WeatherIntegrated.Load(int3(at,0))*weight;total+=weight;
  // Never fall back to a background-cloud sample on a thin foreground silhouette.
  }if(total<=1e-5||!isfinite(total)||!all(isfinite(colour)))return 0;
  return float4(max(0,colour.rgb/total),saturate(colour.a/total));
 }
 float4 CompositeTransmission(V i):SV_Target{
  int2 pixel=int2(i.position.xy);float current=Eye(_WeatherLocalDepth.Load(int3(pixel,0)));float2 hp=(pixel+.5)*_WeatherHalfSize.xy/_WeatherFullSize.xy-.5;int2 base=(int2)floor(hp);float2 f=frac(hp);float3 transmission=0;float total=0;
  [unroll]for(int y=0;y<2;y++)[unroll]for(int x=0;x<2;x++){int2 at=clamp(base+int2(x,y),int2(0,0),int2(_WeatherHalfSize.xy)-1);
   float weight=(x?f.x:1-f.x)*(y?f.y:1-f.y)*DepthWeight(at,current);transmission+=_WeatherTransmission.Load(int3(at,0)).rgb*weight;total+=weight;
  }if(total<=1e-5||!isfinite(total)||!all(isfinite(transmission)))return 1;
  return float4(saturate(transmission/total),1);
 }
 float4 TraceGrid(V i):SV_Target{
  int2 at=min(int2(i.position.xy*(_WeatherHalfSize.xy/float2(64,36))),int2(_WeatherHalfSize.xy)-1);
  int2 depthAt=min(int2(i.position.xy*(_WeatherFullSize.xy/float2(64,36))),int2(_WeatherFullSize.xy)-1);
  float4 weather=_WeatherIntegrated.Load(int3(at,0));return float4(weather.a,HasDepth(_WeatherLocalDepth.Load(int3(depthAt,0)))?1:0,dot(weather.rgb,float3(.2126,.7152,.0722)),1);
 }
 float4 TraceRay(V i):SV_Target{
  float2 ndc=(floor(_WeatherHalfSize.xy*.5)+.5)/_WeatherHalfSize.xy*2-1;
  #if UNITY_UV_STARTS_AT_TOP
  ndc.y=-ndc.y;
  #endif
  float3 ray=normalize(_WeatherForward+_WeatherRight*(ndc.x*_WeatherView.x*_WeatherView.y)+_WeatherUp*(ndc.y*_WeatherView.y*_WeatherView.z));
  int2 pixel=int2(_WeatherFullSize.xy*.5);float stop=NearDepth(int2(_WeatherHalfSize.xy*.5))/max(.001,dot(ray,_WeatherForward));
  float rawLocal=_WeatherLocalDepth.Load(int3(pixel,0)),raw=SceneDepth(pixel);
  if(HasDepth(raw)&&abs(raw-rawLocal)>1e-10){float scaled=Eye(raw)/max(.001,dot(ray,_WeatherForward));stop=min(stop,scaled<10000?10000*scaled/max(.0001,10000-scaled):1e20);}
  float2 range;if(!SphereAltitude(ray,max(_WeatherAtmosphere.x,_WeatherAtmosphere.z+_WeatherAtmosphere.w),range))return -1;
  float start=max(CabinExit(ray)/_WeatherRadius,max(0,range.x)),end=min(range.y,stop/_WeatherRadius);float2 ground;if(SphereAltitude(ray,0,ground)&&ground.x>0)end=min(end,ground.x);
  return float4(start,end,stop/_WeatherRadius,CabinExit(ray)/_WeatherRadius);
 }
 ENDHLSL
 Pass {Cull Off ZWrite Off ZTest Always
 HLSLPROGRAM
 #pragma target 5.0
 #pragma vertex Full
 #pragma fragment CopyDepth
 #pragma multi_compile_local _ WEATHER_DEPTH_ARRAY
 ENDHLSL
 }
 Pass {Cull Off ZWrite Off ZTest Always Blend 0 One OneMinusSrcAlpha Blend 1 Zero SrcColor
 HLSLPROGRAM
 #pragma target 5.0
 #pragma vertex Body
 #pragma fragment Integrate
 #pragma multi_compile_local _ WEATHER_DIAGNOSTIC
 #pragma multi_compile_local _ WEATHER_POINT_NOISE
 #pragma multi_compile_local _ WEATHER_DEPTH_ARRAY
 ENDHLSL
 }
 Pass {Cull Off ZWrite Off ZTest Always Blend One OneMinusSrcAlpha
 HLSLPROGRAM
 #pragma target 5.0
 #pragma vertex Full
 #pragma fragment Composite
 ENDHLSL
 }
 // Spectral extinction cannot fit a scalar alpha. Multiply opaque RGB first,
 // then add the same depth-aware upsampled in-scattering, without a scene-colour copy.
 Pass {Cull Off ZWrite Off ZTest Always Blend DstColor Zero
 HLSLPROGRAM
 #pragma target 5.0
 #pragma vertex Full
 #pragma fragment CompositeTransmission
 ENDHLSL
 }
 Pass {Cull Off ZWrite Off ZTest Always Blend One One ColorMask RGB
 HLSLPROGRAM
 #pragma target 5.0
 #pragma vertex Full
 #pragma fragment Composite
 ENDHLSL
 }
 Pass {Cull Off ZWrite Off ZTest Always
 HLSLPROGRAM
 #pragma target 5.0
 #pragma vertex Full
 #pragma fragment TraceGrid
 ENDHLSL
 }
 Pass {Cull Off ZWrite Off ZTest Always
 HLSLPROGRAM
 #pragma target 5.0
 #pragma vertex Full
 #pragma fragment TraceRay
 #pragma multi_compile_local _ WEATHER_DEPTH_ARRAY
 ENDHLSL
 }
 }}
