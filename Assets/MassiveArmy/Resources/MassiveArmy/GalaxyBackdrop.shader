Shader "MassiveArmy/Galaxy backdrop" {SubShader {Tags {"RenderType"="Transparent"}
 HLSLINCLUDE
 #include "UnityCG.cginc"
 #include "CelestialWarp.hlsl"
 #include "CelestialStarTrail.hlsl"
 float4x4 _SkyVP;float3 _SkyCamera,_SkyRight,_SkyUp;float4 _SkyScreen,_CelestialWarp;
 float _StarBrightness,_NebulaBrightness;uint _SkySeed;
 sampler2D _CloudView;
 struct Varying {float4 position:SV_POSITION;float2 uv:TEXCOORD1;float4 colour:TEXCOORD2;nointerpolation float trail:TEXCOORD3;};
 float FarDepth(){
 #if defined(UNITY_REVERSED_Z)
 return 0;
 #else
 return 1;
 #endif
 }
 uint Hash(uint x){x^=x>>16;x*=0x7feb352du;x^=x>>15;x*=0x846ca68bu;x^=x>>16;return x;}
 float Random(uint x){return (Hash(x)&0xffffffu)/16777216.0;}
 Varying CloudVert(uint id:SV_VertexID){
  Varying o=(Varying)0;o.uv=float2((id<<1)&2,id&2);o.position=float4(o.uv*2-1,FarDepth(),1);return o;
 }
 float4 CloudFrag(Varying i):SV_Target{
  return float4(tex2D(_CloudView,i.uv).rgb*_NebulaBrightness*4,1);
 }
 Varying StarVert(uint vertex:SV_VertexID,uint instance:SV_InstanceID){
  uint key=Hash(instance+_SkySeed);float longitude=Random(key)*6.2831853,y=Random(key+1)*2-1;
  // A mixture of uniform sky and thin galactic-band stars; all points are visual background.
  if(Random(key+2)<.55)y*=.12+.18*Random(key+3);
  float radial=sqrt(max(0,1-y*y));float3 source=float3(radial*cos(longitude),y,radial*sin(longitude));
  float depthScale=CelestialDepthScale(source,_CelestialWarp);
  float3 dir=CelestialSkyDirection(source,_CelestialWarp);
  const float2 corners[6]={float2(-1,-1),float2(-1,1),float2(1,1),float2(-1,-1),float2(1,1),float2(1,-1)};
  float pixelAngle=2*_SkyScreen.y/max(1,_SkyScreen.w);
  float size=lerp(.6,1.5,pow(Random(key+4),5))*pixelAngle/depthScale;
  float brightness=pow(Random(key+6),3);
  float2 trail=CelestialStarTrailOffset(source,dir,_CelestialWarp.w,_SkyRight,_SkyUp,pixelAngle);
  Varying o=(Varying)0;
  float2 corner=CelestialStarTrailCorner(corners[vertex],size,trail,o.uv,o.trail);
  o.position=mul(_SkyVP,float4(_SkyCamera+dir*1000+(_SkyRight*corner.x+_SkyUp*corner.y)*1000,1));o.position.z=FarDepth()*o.position.w;
  float3 colour=lerp(float3(1,.65,.4),float3(.55,.75,1),Random(key+5));
  o.colour=float4(CelestialSkyLight(colour,dir,_CelestialWarp),lerp(.14,.9,brightness)*_StarBrightness);return o;
 }
 float4 StarFrag(Varying i):SV_Target{
  float core=exp(-dot(i.uv,i.uv)*4);
  float trail=(1-core)*CelestialStarTrailGlow(i.uv,i.trail);
  clip((core+trail)*i.colour.a-.008);
  float emission=(core+trail*CelestialStarTrailEmission(_CelestialWarp.w))*i.colour.a*1.8;
  return float4(i.colour.rgb*emission,1);
 }
 ENDHLSL
 Pass {Cull Off ZWrite Off ZTest LEqual Blend One One
 HLSLPROGRAM
 #pragma target 5.0
 #pragma vertex CloudVert
 #pragma fragment CloudFrag
 ENDHLSL
 }
 Pass {Cull Off ZWrite Off ZTest LEqual Blend One One
 HLSLPROGRAM
 #pragma target 5.0
 #pragma vertex StarVert
 #pragma fragment StarFrag
 ENDHLSL
 }
 }}
