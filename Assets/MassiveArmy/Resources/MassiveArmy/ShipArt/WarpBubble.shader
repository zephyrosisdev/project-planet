// The wall of a warp bubble: light gathered at the rim, streaks sliding aft along it and a front that
// sweeps back as the drive engages. Drawn on a unit sphere whose +Z is the way the ship is going.
Shader "MassiveArmy/Warp bubble" {
 Properties { _Strength("Strength",Range(0,1))=0 _Front("Engage front",Range(0,1))=1 }
 SubShader { Tags { "Queue"="Transparent+20" "RenderType"="Transparent" } Pass {
  Tags {"LightMode"="SRPDefaultUnlit"} Cull Off ZWrite Off ZTest LEqual Blend One One
  HLSLPROGRAM
  #pragma target 4.5
  #pragma vertex Vert
  #pragma fragment Frag
  #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
  #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"
  CBUFFER_START(UnityPerMaterial)
  float _Strength,_Front;
  CBUFFER_END
  struct Input {float4 vertex:POSITION;};
  struct Output {float4 position:SV_POSITION;float3 local:TEXCOORD0;float3 world:TEXCOORD1;};
  Output Vert(Input v){Output o;o.world=TransformObjectToWorld(v.vertex.xyz);o.position=TransformWorldToHClip(o.world);o.local=v.vertex.xyz;return o;}
  float Hash(float2 p){return frac(sin(dot(p,float2(127.1,311.7)))*43758.5453);}
  float4 Frag(Output i):SV_Target {
   float3 d=normalize(i.local);
   float facing=abs(dot(normalize(TransformObjectToWorldDir(d)),normalize(GetPrimaryCameraPosition()-i.world)));
   float rim=pow(saturate(1-facing),3.5);
   // Streaks in lanes about the travel axis, each with its own pace.
   float around=atan2(d.y,d.x)/6.2831853+.5,lanes=72,lane=floor(around*lanes),across=abs(frac(around*lanes)-.5)*2;
   float pace=Hash(float2(lane,3)),run=frac(d.z*.8+_Time.y*(.6+pace)+pace*7);
   float streak=smoothstep(.72,1,run)*(1-smoothstep(.1,.5,across))*step(.45,Hash(float2(lane,9)))*saturate(1-d.z*d.z*1.05);
   float front=exp(-abs(d.z-lerp(1.1,-1.1,_Front))*9)*step(_Front,.999);
   float3 cold=float3(.42,.62,1),warm=float3(1,.62,.28);
   float3 light=lerp(warm,cold,saturate(d.z*.5+.5));
   return float4(light*(rim*.9+streak*.22+front*1.6)*_Strength,0);
  }
  ENDHLSL
 } }
}
