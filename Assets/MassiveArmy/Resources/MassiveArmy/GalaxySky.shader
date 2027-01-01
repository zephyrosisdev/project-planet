Shader "MassiveArmy/Generated galaxy sky" {SubShader {Tags {"RenderType"="Transparent"}
 // Stars live behind the atmosphere and all planetary geometry. Their
 // compressed visual distance must never enter the local weather depth.
 Pass {Cull Off ZWrite Off ZTest LEqual Blend SrcAlpha OneMinusSrcAlpha
 HLSLPROGRAM
 #pragma target 5.0
 #pragma vertex Vert
 #pragma fragment Frag
 #include "UnityCG.cginc"
 #include "CelestialWarp.hlsl"
 #include "CelestialStarTrail.hlsl"
 #include "PlanetRadiance.hlsl"
 struct Star {float4 position,colour,properties;};StructuredBuffer<Star> _GalaxyStars;
 float4x4 _GalaxyVP;float3 _GalaxyObserverDelta,_GalaxyCamera,_GalaxyRight,_GalaxyUp;float4 _GalaxyScreen,_GalaxyForeground,_GalaxySunOverride,_GalaxyPreviewSun,_CelestialWarp;
 float _GalaxyBackgroundVisibility;
 struct Varying {float4 position:SV_POSITION;float2 uv:TEXCOORD0;float4 colour:TEXCOORD1;float4 data:TEXCOORD2;float4 sphere:TEXCOORD3;float3 ray:TEXCOORD4;nointerpolation float trail:TEXCOORD5;};
 Varying Vert(uint vertex:SV_VertexID,uint instance:SV_InstanceID){
  Star star=_GalaxyStars[instance];
  // The lens draws this hole instead.
  if(star.properties.z>.5){Varying none=(Varying)0;none.position=float4(0,0,-1,-1);return none;}
  float3 delta=star.position.xyz-(star.properties.w>.5?0:_GalaxyObserverDelta);
  if(_GalaxyPreviewSun.w>.5&&abs((float)instance-_GalaxySunOverride.x)<.5)delta=normalize(_GalaxyPreviewSun.xyz)*max(1,length(delta));
  delta-=CelestialDepthShift(delta,star.position.w,_CelestialWarp);
  float distance=max(1,length(delta));
  float3 source=delta/distance;
  float3 heading=CelestialSkyDirection(source,_CelestialWarp);
  delta=heading*distance;
  float physical=star.position.w/distance;
  float pixel=2*_GalaxyScreen.z/max(1,_GalaxyScreen.y),disc=max(physical,pixel*.65),width=disc*4;
  const float2 corners[6]={float2(-1,-1),float2(-1,1),float2(1,1),float2(-1,-1),float2(1,1),float2(1,-1)};
  float shell=10000*distance/(10000+distance);
  float2 trail=star.properties.x>.5?0:CelestialStarTrailOffset(source,heading,_CelestialWarp.w,_GalaxyRight,_GalaxyUp,pixel);
  Varying o;
  float2 corner=CelestialStarTrailCorner(corners[vertex],width,trail,o.uv,o.trail);
  float3 offset=heading*shell+(_GalaxyRight*corner.x+_GalaxyUp*corner.y)*shell;
  o.position=mul(_GalaxyVP,float4(_GalaxyCamera+offset,1));o.ray=offset;o.sphere=float4(delta,star.position.w);
  float4 colour=_GalaxySunOverride.y>.5&&abs((float)instance-_GalaxySunOverride.x)<.5?float4(1,1,1,1):star.colour;
  o.uv*=4;o.colour=float4(CelestialSkyLight(colour.rgb,heading,_CelestialWarp),colour.a);
  o.data=float4(physical/disc,star.properties.x,star.properties.y,instance);return o;
 }
 struct Output {float4 colour:SV_Target;float depth:SV_Depth;};
 Output Frag(Varying i){
  float r=length(i.uv),disc=max(.65,i.data.x);float core=1-smoothstep(disc*.85,disc,r);
  float glow=exp(-r*r*1.8)*.42,trail=(1-core)*CelestialStarTrailGlow(i.uv*.25,i.trail);
  float granules=.92+.08*sin(i.uv.x*57+i.data.w)*sin(i.uv.y*43-i.data.w);
  float3 colour=i.colour.rgb*(core*granules+glow+trail*CelestialStarTrailEmission(_CelestialWarp.w));
  float alpha=saturate(core+glow+.7*sqrt(trail));
  if(i.data.y>.5){float edge=(r-1.5)*6;float ring=exp(-edge*edge);colour=(i.data.y>1.5?float3(.45,.75,1):float3(1,.5,.12))*ring;alpha=saturate(core+ring);}
  if(abs(i.data.w-_GalaxySunOverride.x)>=.5)alpha*=_GalaxyBackgroundVisibility;
  if(!isfinite(alpha))discard;
  clip(alpha-.006);float3 ray=normalize(i.ray);float b=-dot(i.sphere.xyz,ray),c=dot(i.sphere.xyz,i.sphere.xyz)-i.sphere.w*i.sphere.w;
  float hit=max(1,-b-sqrt(max(0,b*b-c)));
  if(_GalaxyForeground.w>0){
   float3 terrainRay=CelestialUnwarpDirection(ray,_CelestialWarp);
   float fb=-dot(_GalaxyForeground.xyz,terrainRay),fc=dot(_GalaxyForeground.xyz,_GalaxyForeground.xyz)-_GalaxyForeground.w*_GalaxyForeground.w,fd=fb*fb-fc;
   if(fd>0){float front=-fb-sqrt(fd);if(front>0&&front<hit)discard;}
  }
  float distance=10000*hit/(10000+hit);float4 clipPosition=mul(_GalaxyVP,float4(_GalaxyCamera+ray*distance,1));
  if(!all(isfinite(clipPosition))||clipPosition.w<=0)discard;
  Output o;o.colour=float4(PlanetSafeRadiance(colour,0),alpha);o.depth=clipPosition.z/clipPosition.w;
  if(core<.01){
  #if defined(UNITY_REVERSED_Z)
   o.depth=0;
  #else
   o.depth=1;
  #endif
  }
  return o;
 }
 ENDHLSL
 }}}

