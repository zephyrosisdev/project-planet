Shader "MassiveArmy/Survival nature" {
 Properties {
  _BaseColor("Colour",Color)=(1,1,1,1)
  _NatureMap("Albedo and opacity",2D)="white" {}
  _NatureCutoff("Alpha cutoff",Range(0,1))=0
  [Enum(UnityEngine.Rendering.CullMode)] _NatureCull("Cull",Float)=2
 }
 SubShader { Tags {"RenderType"="Opaque"} Pass {
  Tags {"LightMode"="SRPDefaultUnlit"} Cull [_NatureCull] ZWrite On ZTest LEqual
  HLSLPROGRAM
  #pragma target 4.5
  #pragma vertex Vert
  #pragma fragment Frag
  #pragma multi_compile_instancing
  #pragma multi_compile_fragment DIRECTIONAL_SHADOW_LOW DIRECTIONAL_SHADOW_MEDIUM DIRECTIONAL_SHADOW_HIGH
  #pragma multi_compile_fragment USE_FPTL_LIGHTLIST USE_CLUSTERED_LIGHTLIST
  #if defined(SHADER_STAGE_VERTEX)
  #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
  #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"
  #else
  #include "PlanetObjectLighting.hlsl"
  #endif
  Texture2D<float4> _NatureMap;SamplerState sampler_NatureMap;
  float _NatureCutoff;
  struct Output {float4 position:SV_POSITION;float3 normal:TEXCOORD0;float3 world:TEXCOORD1;float2 uv:TEXCOORD2;};
  #if defined(SHADER_STAGE_VERTEX)
  struct Input {float4 vertex:POSITION;float3 normal:NORMAL;float2 uv:TEXCOORD0;UNITY_VERTEX_INPUT_INSTANCE_ID};
  Output Vert(Input v){UNITY_SETUP_INSTANCE_ID(v);Output o;float3 world=TransformObjectToWorld(v.vertex.xyz);o.position=TransformWorldToHClip(world);o.world=GetAbsolutePositionWS(world);o.normal=TransformObjectToWorldNormal(v.normal);o.uv=v.uv;return o;}
  #else
  float4 Frag(Output i,bool isFront:SV_IsFrontFace):SV_Target {
   float4 albedo=_NatureMap.Sample(sampler_NatureMap,i.uv);
   clip(albedo.a-_NatureCutoff);
   float3 n=normalize(i.normal)*(isFront?1:-1);
   return float4(PlanetObjectLight(i.position,i.world,n,albedo.rgb*_BaseColor.rgb,.15,0),1);
  }
  #endif
  ENDHLSL
 }
 Pass {Name "ShadowCaster" Tags {"LightMode"="ShadowCaster"} Cull [_NatureCull] ZWrite On ColorMask 0
  HLSLPROGRAM
  #pragma target 4.5
  #pragma vertex ShadowVert
  #pragma fragment ShadowFrag
  #pragma multi_compile_instancing
  #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
  #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"
  Texture2D<float4> _NatureMap;SamplerState sampler_NatureMap;
  float _NatureCutoff;
  struct Input {float4 vertex:POSITION;float2 uv:TEXCOORD0;UNITY_VERTEX_INPUT_INSTANCE_ID};
  struct Output {float4 position:SV_POSITION;float2 uv:TEXCOORD0;};
  Output ShadowVert(Input v){UNITY_SETUP_INSTANCE_ID(v);Output o;o.position=TransformObjectToHClip(v.vertex.xyz);o.uv=v.uv;return o;}
  float4 ShadowFrag(Output i):SV_Target{clip(_NatureMap.Sample(sampler_NatureMap,i.uv).a-_NatureCutoff);return 0;}
  ENDHLSL
 } }
}
