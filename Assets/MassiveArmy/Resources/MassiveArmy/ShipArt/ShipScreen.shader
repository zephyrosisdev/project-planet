// Unlit lettering and gauges drawn on the bridge panels. Vertex colour is the light.
Shader "MassiveArmy/Ship screen" {
 Properties { [NoScaleOffset] _Lettering("Lettering distance field",2D)="black" {} }
 SubShader { Tags { "RenderType"="Opaque" } Pass {
  Tags {"LightMode"="SRPDefaultUnlit"} Cull Off ZWrite On ZTest LEqual Blend SrcAlpha OneMinusSrcAlpha, Zero One
  HLSLPROGRAM
  #pragma target 4.5
  #pragma vertex Vert
  #pragma fragment Frag
  #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
  #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"
  struct Input {float4 vertex:POSITION;float4 color:COLOR;float2 uv:TEXCOORD0;};
  struct Output {float4 position:SV_POSITION;float4 color:COLOR;float2 uv:TEXCOORD0;};
  Texture2D _Lettering;SamplerState sampler_Lettering;
  Output Vert(Input v){Output o;o.position=TransformWorldToHClip(TransformObjectToWorld(v.vertex.xyz));o.color=v.color;o.uv=v.uv;return o;}
  float4 Frag(Output i):SV_Target {
   // Lettering keeps its texture page past one; everything else is a plain lit plate.
   float field=_Lettering.Sample(sampler_Lettering,i.uv-float2(2,0)).r;
   float ink=i.uv.x<1.5?1:saturate((field-.5)/max(fwidth(field),1e-4)+.5);
   clip(ink-.02);
   return float4(i.color.rgb,ink);
  }
  ENDHLSL
 } }
}
