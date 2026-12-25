Shader "MassiveArmy/Colony prototypes" {
 Properties { _Preview("Placement preview",Float)=0 _PreviewTint("Preview tint",Color)=(.2,1,.5,.5) _ZWrite("Depth writing",Float)=1 _ZTest("Depth test",Float)=4 _SettlementNightEmission("Night-only emission",Float)=0 _OpaqueVertexAlpha("Opaque vertex alpha",Float)=0 _SkyAmbientScale("Sky ambient scale",Float)=1 }
 SubShader { Tags { "RenderType"="Opaque" } Pass {
  Tags {"LightMode"="SRPDefaultUnlit"} Cull Back ZWrite [_ZWrite] ZTest [_ZTest] Blend SrcAlpha OneMinusSrcAlpha
  HLSLPROGRAM
  #pragma target 4.5
  #pragma vertex Vert
  #pragma fragment Frag
  #pragma multi_compile_instancing
  #pragma multi_compile_fragment DIRECTIONAL_SHADOW_LOW DIRECTIONAL_SHADOW_MEDIUM DIRECTIONAL_SHADOW_HIGH
  #pragma multi_compile_fragment USE_FPTL_LIGHTLIST USE_CLUSTERED_LIGHTLIST
  #pragma multi_compile_local_fragment _ COLONY_CLUSTERED_LIGHTS
  #if defined(SHADER_STAGE_VERTEX)
  #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
  #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"
  #else
  // A ship shell is drawn forward after HDRP builds the opaque depth tiles.
  // Use the depth-sliced list so cabin lights do not depend on nearby furniture depth.
  #if defined(COLONY_CLUSTERED_LIGHTS)
  #undef USE_FPTL_LIGHTLIST
  #ifndef USE_CLUSTERED_LIGHTLIST
  #define USE_CLUSTERED_LIGHTLIST
  #endif
  #endif
  #include "../PlanetObjectLighting.hlsl"
  #endif
  #include "../ArtLighting.hlsl"
  float _Preview,_SettlementNightEmission,_OpaqueVertexAlpha,_SkyAmbientScale;float4 _PreviewTint;
  struct Output {float4 position:SV_POSITION;float3 normal:TEXCOORD0;float3 up:TEXCOORD1;float3 world:TEXCOORD2;float4 color:COLOR;};
  #if defined(SHADER_STAGE_VERTEX)
  struct Input {float4 vertex:POSITION;float3 normal:NORMAL;float4 color:COLOR;UNITY_VERTEX_INPUT_INSTANCE_ID};
  Output Vert(Input v){UNITY_SETUP_INSTANCE_ID(v);Output o;float3 world=TransformObjectToWorld(v.vertex.xyz);o.position=TransformWorldToHClip(world);o.world=GetAbsolutePositionWS(world);o.normal=TransformObjectToWorldNormal(v.normal);o.up=TransformObjectToWorldDir(float3(0,1,0));o.color=v.color;return o;}
  #else
  float4 Frag(Output i):SV_Target {
   if(_Preview>.5)return float4(lerp(i.color.rgb,_PreviewTint.rgb,.75),_PreviewTint.a);
   float daylight=smoothstep(-.06,.12,dot(normalize(i.up),_ArmyLightDirection));
   float3 lit=PlanetObjectLight(i.position,i.world,normalize(i.normal),i.color.rgb,.26,0,_SkyAmbientScale);
   float emission=i.color.a*(1-step(.995,i.color.a)*saturate(_OpaqueVertexAlpha+_SettlementNightEmission));
   lit+=i.color.rgb*emission*1.3*(1-daylight*_SettlementNightEmission);
   return float4(lit,1);
  }
  #endif
  ENDHLSL
 }
 Pass {Name "ShadowCaster" Tags {"LightMode"="ShadowCaster"} Cull Back ZWrite On ColorMask 0
  HLSLPROGRAM
  #pragma target 4.5
  #pragma vertex ShadowVert
  #pragma fragment ShadowFrag
  #pragma multi_compile_instancing
  #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
  #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"
  struct Input {float4 vertex:POSITION;UNITY_VERTEX_INPUT_INSTANCE_ID};
  float4 ShadowVert(Input v):SV_POSITION{UNITY_SETUP_INSTANCE_ID(v);return TransformObjectToHClip(v.vertex.xyz);}
  float4 ShadowFrag():SV_Target{return 0;}
  ENDHLSL
 } }
}
