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
  #include "UnityCG.cginc"
  #include "ArtLighting.hlsl"
  sampler2D _NatureMap;
  float4 _BaseColor;
  float _NatureCutoff;
  float4x4 _NatureVP;
  struct Input {float4 vertex:POSITION;float3 normal:NORMAL;float2 uv:TEXCOORD0;UNITY_VERTEX_INPUT_INSTANCE_ID};
  struct Output {float4 position:SV_POSITION;float3 normal:TEXCOORD0;float3 up:TEXCOORD1;float2 uv:TEXCOORD2;};
  Output Vert(Input v){UNITY_SETUP_INSTANCE_ID(v);Output o;o.position=mul(_NatureVP,mul(unity_ObjectToWorld,v.vertex));o.normal=UnityObjectToWorldNormal(v.normal);o.up=normalize(mul((float3x3)unity_ObjectToWorld,float3(0,1,0)));o.uv=v.uv;return o;}
  float4 Frag(Output i,bool isFront:SV_IsFrontFace):SV_Target {
   float4 albedo=tex2D(_NatureMap,i.uv);
   clip(albedo.a-_NatureCutoff);
   float3 n=normalize(i.normal)*(isFront?1:-1);
   float daylight=smoothstep(-.06,.12,dot(i.up,_ArmyLightDirection));
   float sky=lerp(.12,.35,saturate(dot(n,i.up)*.5+.5));
   return float4(albedo.rgb*_BaseColor.rgb*(_ArmyAmbientLight*sky+_ArmyDirectLight*saturate(dot(n,_ArmyLightDirection))*daylight),1);
  }
  ENDHLSL
 } }
}
