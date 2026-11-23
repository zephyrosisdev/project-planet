Shader "MassiveArmy/Survival nature" {
 Properties { _BaseColor("Colour",Color)=(1,1,1,1) }
 SubShader { Tags {"RenderType"="Opaque"} Pass {
  Tags {"LightMode"="SRPDefaultUnlit"} Cull Back ZWrite On ZTest LEqual
  HLSLPROGRAM
  #pragma target 4.5
  #pragma vertex Vert
  #pragma fragment Frag
  #pragma multi_compile_instancing
  #include "UnityCG.cginc"
  #include "ArtLighting.hlsl"
  float4 _BaseColor;float4x4 _NatureVP;
  struct Input {float4 vertex:POSITION;float3 normal:NORMAL;UNITY_VERTEX_INPUT_INSTANCE_ID};
  struct Output {float4 position:SV_POSITION;float3 normal:TEXCOORD0;float3 up:TEXCOORD1;};
  Output Vert(Input v){UNITY_SETUP_INSTANCE_ID(v);Output o;o.position=mul(_NatureVP,mul(unity_ObjectToWorld,v.vertex));o.normal=UnityObjectToWorldNormal(v.normal);o.up=normalize(mul((float3x3)unity_ObjectToWorld,float3(0,1,0)));return o;}
  float4 Frag(Output i):SV_Target {float3 n=normalize(i.normal);float daylight=smoothstep(-.06,.12,dot(normalize(i.up),_ArmyLightDirection));float sky=lerp(.12,.35,saturate(dot(n,normalize(i.up))*.5+.5));return float4(_BaseColor.rgb*(_ArmyAmbientLight*sky+_ArmyDirectLight*saturate(dot(n,_ArmyLightDirection))*daylight),1);}
  ENDHLSL
 } }
}
