Shader "MassiveArmy/Scaled celestial body"
{
 Properties {
  [NoScaleOffset] _SurfaceAlbedo ("Biome albedo array", 2DArray) = "" {}
  [NoScaleOffset] _SurfaceData ("Normal height roughness array", 2DArray) = "" {}
  [HideInInspector] [NoScaleOffset] _OrbitalGlobeSurface ("Orbital normals", 2D) = "black" {}
  [HideInInspector] [NoScaleOffset] _OrbitalGlobeColour ("Orbital colour", 2D) = "black" {}
  [HideInInspector] [NoScaleOffset] _OrbitalTiles ("Orbital colour tiles", 2DArray) = "" {}
 }
 SubShader {Tags {"RenderType"="Opaque" "Queue"="Geometry-10"}
 Pass {Tags {"LightMode"="SRPDefaultUnlit"} Cull Off ZWrite On
 HLSLPROGRAM
 #pragma multi_compile _ PLANET_TERRAIN_EDITS PLANET_SINGLE_CRATER
 #define PLANET_SPECIALIZE_TERRAIN 1
 #pragma target 5.0
 #pragma vertex Vert
 #pragma fragment Frag
 #define SCREEN_SPACE_SHADOWS_OFF
 #define PUNCTUAL_SHADOW_LOW
 #pragma multi_compile_fragment DIRECTIONAL_SHADOW_LOW DIRECTIONAL_SHADOW_MEDIUM DIRECTIONAL_SHADOW_HIGH
 #define AREA_SHADOW_MEDIUM
 #pragma multi_compile_fragment USE_FPTL_LIGHTLIST USE_CLUSTERED_LIGHTLIST
 #if defined(SHADER_STAGE_VERTEX)
 #include "UnityCG.cginc"
 #else
            #define _DISABLE_DECALS
            #define _DISABLE_SSR
            #define SHADERPASS SHADERPASS_FORWARD
            #define HAS_LIGHTLOOP
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/RenderPipeline/ShaderPass/FragInputs.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/RenderPipeline/ShaderPass/ShaderPass.cs.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/Material/Lit/LitProperties.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/Material/Material.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/Lighting/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/Lighting/LightLoop/LightLoopDef.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/Material/Lit/Lit.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/Lighting/LightLoop/LightLoop.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/Material/BuiltinUtilities.hlsl"
            #define UNITY_DECLARE_TEX2DARRAY(tex) TEXTURE2D_ARRAY(tex);SAMPLER(sampler##tex)
 #endif
 #include "PlanetTopology.hlsl"
 #include "PlanetSurface.hlsl"
 #include "CelestialWarp.hlsl"
 #include "PlanetRadiance.hlsl"
 float4 _CelestialWarp;
 float4x4 _PlanetVP,_BodyRayProjection;float4 _BodyBounds;
 float3 _ScaledCentre,_CameraPosition;float _ScaledRadius,_ScaledFactor,_BodyOuterRadius,_BodyFlipY;
 float4 _ForegroundSphere,_PhysicalBody;
 float3 _BodyObserver;float _BodyRadius,_BodyOcean,_BodySeed,_BodyHeight,_OrbitalBlend,_BodyPhysicalSceneDepth;uint _BodyAirless,_BodyPlateTerrain;int _BodyDebug;
#include "PlanetSatelliteSampling.hlsl"
 float _OrbitalNormalStrength,_OrbitalSurfaceResolution;
 float3 _ArmyLightDirection;
 StructuredBuffer<float4> _BiomeColours;
 float RidgeVisibility(float3 up,float height){
  float vertical=dot(up,_ArmyLightDirection);
  // The fine height map can cast visible shadows at low sun angles. A
  // short, expanding horizon search covers nearby peaks and wider ranges.
  [branch]if(_OrbitalSurfaceResolution<200||height<_BodyOcean||vertical<=0||vertical>.45)return 1;
  float3 tangent=normalize(_ArmyLightDirection-up*vertical);
  float spacing=1.25/_OrbitalSurfaceResolution;
  float slope=vertical*rsqrt(max(.001,1-vertical*vertical));
  float obstruction=0;
  [unroll]for(int i=0;i<5;i++){
   float3 direction=normalize(up+tangent*spacing);
   float sampleHeight=SampleOrbitalSurface(direction).w;
   float travel=spacing*(_BodyRadius+height);
   float clearance=sampleHeight-height-travel*(slope+spacing*.5);
   obstruction=max(obstruction,smoothstep(.006,.032,clearance/max(1,travel)));
   spacing*=1.65;
  }
  return 1-obstruction*(1-smoothstep(.28,.45,vertical));
 }
 // Reuse the same material layers, climate, triplanar coordinates and height blending as local terrain.
 // Foreground occlusion keeps its independent surface parameters and stamp descriptors.
 #if !defined(SHADER_STAGE_VERTEX)
 #define _PlanetRadius _BodyRadius
 #define _PlanetOcean _BodyOcean
 #define _PlanetSeed _BodySeed
 #define _PlanetHeight _BodyHeight
 #define _PlanetPlateTerrain _BodyPlateTerrain
 #define PlanetClimate(d) PlanetClimateAt(d,_BodySeed)
 #include "PlanetTerrainSurface.hlsl"
 #undef PlanetClimate
 #undef _PlanetRadius
 #undef _PlanetOcean
 #undef _PlanetSeed
 #undef _PlanetHeight
 #undef _PlanetPlateTerrain
 #endif
 struct V {float4 position:SV_POSITION;float3 displayRay:TEXCOORD0;};
 V Vert(uint id:SV_VertexID){
  const float2 corners[6]={float2(0,0),float2(1,0),float2(1,1),float2(0,0),float2(1,1),float2(0,1)};
  float2 ndc=lerp(_BodyBounds.xy,_BodyBounds.zw,corners[id]);
  ndc.y*=_BodyFlipY;
  V o;o.position=float4(ndc,0,1);o.displayRay=mul(_BodyRayProjection,float4(ndc,.5,1)).xyz;return o;
 }
 float SphereHit(float3 ray,float3 centre,float radius){float along=dot(ray,centre);float3 side=centre-ray*along;float discriminant=radius*radius-dot(side,side);if(discriminant<0)return -1;
  float root=sqrt(discriminant),near=along-root;return near>=0?near:along+root>=0?0:-1;}
 struct Output {float4 colour:SV_Target0;float distance:SV_Target1;float depth:SV_Depth;};
 #if !defined(SHADER_STAGE_VERTEX)
 Output Frag(V i){
  float3 displayRay=normalize(i.displayRay);
  float3 ray=CelestialUnwarpDirection(displayRay,_CelestialWarp);
  float3 centre=_ScaledCentre-_CameraPosition;
  if(SphereHit(ray,centre,_BodyOuterRadius)<0)discard;
  // Cube faces only address textures. Coverage, surface direction and depth
  // all come from the same continuous ray, including at a three-face corner.
  float hit=SphereHit(ray,centre,_ScaledRadius+_BodyOcean*_ScaledFactor);
  float3 d=normalize(ray*(hit>0?hit:dot(ray,centre))-centre);
  float4 surface=SampleOrbitalSurface(d);
  [unroll]for(int iteration=0;iteration<2;iteration++){
   hit=SphereHit(ray,centre,_ScaledRadius+max(surface.w,_BodyOcean)*_ScaledFactor);
   if(hit<=0)discard;
   d=normalize(ray*hit-centre);surface=SampleOrbitalSurface(d);
  }
  float bodyHit=hit/max(_ScaledFactor,1e-20);
  // Preserve real depth for the active world's orbital surface. Local
  // objects must still depth-test at their true distances.
  float depthDistance=_BodyPhysicalSceneDepth>.5?bodyHit:10000*bodyHit/(10000+bodyHit);
  float4 depthClip=mul(_PlanetVP,float4(_CameraPosition+displayRay*depthDistance,1));
  if(!all(isfinite(depthClip))||depthClip.w<=0)discard;
  if(_BodyDebug==1){Output debug;debug.colour=1;debug.distance=bodyHit;debug.depth=depthClip.z/depthClip.w;return debug;}
  if(_ForegroundSphere.w>0){float near=SphereHit(ray,_ForegroundSphere.xyz,_ForegroundSphere.w-_PlanetReliefBound);
   if(near>=0&&near<bodyHit)discard;
   float outer=SphereHit(ray,_ForegroundSphere.xyz,_ForegroundSphere.w+_PlanetReliefBound);
   if(outer>=0&&outer<bodyHit){float t=max(0,dot(ray,_ForegroundSphere.xyz));
    [unroll]for(int k=0;k<3;k++){float3 d=normalize(ray*t-_ForegroundSphere.xyz);float next=SphereHit(ray,_ForegroundSphere.xyz,_ForegroundSphere.w+max(PlanetHeight(d),_PlanetOcean));if(next<0){t=-1;break;}t=next;}
    if(t>=0&&t<bodyHit)discard;
   }
  }
  // A failed/incomplete preview bake can contain zero normals. Normalizing
  // those poisons HDRP lighting and bloom when that planet enters the view.
  float3 bakedNormal=dot(surface.xyz,surface.xyz)>1e-8&&all(isfinite(surface.xyz))?normalize(surface.xyz):d;
  float3 normal=bakedNormal,albedo;float roughness=1;
  if(surface.w<_BodyOcean){normal=d;albedo=_BiomeColours[0].rgb;}
  else if(_OrbitalBlend<1){
   float3 surfacePoint=d*(_BodyRadius+surface.w)-_BodyObserver;
   float textureHeight;
   if(_BodyAirless!=0)albedo=EvaluateRegolith(d,surface.w,bakedNormal,surfacePoint,normal,roughness,textureHeight);
   else albedo=EvaluatePlanetTerrain(d,surface.w,bakedNormal,surfacePoint,normal,roughness);
  }
  else albedo=0;
  if(_OrbitalBlend>0){
   albedo=lerp(albedo,SamplePlanetSatellite(d).rgb,_OrbitalBlend);
   float3 orbitalNormal=PlanetSafeDirection(d+(bakedNormal-d)*_OrbitalNormalStrength,d);
   normal=PlanetSafeDirection(lerp(normal,orbitalNormal,_OrbitalBlend*.88),d);
  }
  if(_BodyDebug==2){Output debug;debug.colour=float4(albedo,1);debug.distance=bodyHit;debug.depth=depthClip.z/depthClip.w;return debug;}
  float3 geometric=bakedNormal;if(surface.w<_BodyOcean)geometric=d;
  float3 rws=GetCameraRelativePositionWS(ray*hit+_CameraPosition),V=GetWorldSpaceNormalizeViewDir(rws);
  PositionInputs position=GetPositionInput(i.position.xy,_ScreenSize.zw,depthClip.z/depthClip.w,depthClip.w,rws,uint2(i.position.xy)/GetTileSize());
  SurfaceData lit;ZERO_INITIALIZE(SurfaceData,lit);lit.materialFeatures=MATERIALFEATUREFLAGS_LIT_STANDARD;lit.baseColor=albedo;lit.normalWS=normal;lit.geomNormalWS=geometric;
  lit.tangentWS=normalize(cross(abs(geometric.y)>.95?float3(1,0,0):float3(0,1,0),geometric));lit.perceptualSmoothness=surface.w<_BodyOcean?.78:1-saturate(roughness);lit.ambientOcclusion=1;lit.specularOcclusion=1;
  BuiltinData builtin;InitBuiltinData(position,1,normal,-geometric,0,0,builtin);builtin.renderingLayers=1u;PostInitBuiltinData(V,position,lit,builtin);
  BSDFData bsdf=ConvertSurfaceDataToBSDFData(i.position.xy,lit);PreLightData prelight=GetPreLightData(V,position,bsdf);
  // Orbit sees stars and sky. Local tiled lights and reflection probes use
  // camera-space depth that does not describe compressed celestial bodies.
  LightLoopOutput lighting;LightLoop(V,position,prelight,bsdf,builtin,LIGHTFEATUREFLAGS_DIRECTIONAL|LIGHTFEATUREFLAGS_SKY,lighting);
  float ridge=RidgeVisibility(d,surface.w);
  float3 exposed=(lighting.diffuseLighting*lerp(.42,1,ridge)+lighting.specularLighting*ridge)*GetCurrentExposureMultiplier();
  float daylight=saturate(dot(normal,_ArmyLightDirection));
  Output o;o.colour=float4(PlanetSafeRadiance(exposed,albedo*(.018+.36*daylight)*lerp(.42,1,ridge)),1);o.distance=bodyHit;
  o.depth=depthClip.z/depthClip.w;return o;
 }
 #endif
 ENDHLSL
 }
 }
}
