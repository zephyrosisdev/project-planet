// Interior dressing. Vertex red is the material slot, green occlusion, blue and alpha the
// baked warm and cool lamp light, so the mood holds without extra realtime lights.
Shader "MassiveArmy/Ship interior" {
 Properties {
  _WarmLight("Lamp light",Color)=(1,.70,.44,1)
  _CoolLight("Screen light",Color)=(.30,.85,.62,1)
  _LampStrength("Baked lamp strength",Range(0,4))=1.5
  _Grime("Grime",Range(0,1))=.7
 }
 SubShader { Tags { "RenderType"="Opaque" } Pass {
  Tags {"LightMode"="SRPDefaultUnlit"} Cull Back ZWrite On ZTest LEqual
  HLSLPROGRAM
  #pragma target 4.5
  #pragma vertex Vert
  #pragma fragment Frag
  #pragma multi_compile_fragment DIRECTIONAL_SHADOW_LOW DIRECTIONAL_SHADOW_MEDIUM DIRECTIONAL_SHADOW_HIGH
  #pragma multi_compile_fragment USE_FPTL_LIGHTLIST USE_CLUSTERED_LIGHTLIST
  #if defined(SHADER_STAGE_VERTEX)
  #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
  #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"
  #else
  #undef USE_FPTL_LIGHTLIST
  #ifndef USE_CLUSTERED_LIGHTLIST
  #define USE_CLUSTERED_LIGHTLIST
  #endif
  #include "../PlanetObjectLighting.hlsl"
  #endif
  CBUFFER_START(UnityPerMaterial)
  float4 _WarmLight,_CoolLight;
  float _LampStrength,_Grime;
  CBUFFER_END
  struct Output {float4 position:SV_POSITION;float3 normal:TEXCOORD0;float3 world:TEXCOORD1;float3 local:TEXCOORD2;float3 localNormal:TEXCOORD3;float4 color:COLOR;};
  #if defined(SHADER_STAGE_VERTEX)
  struct Input {float4 vertex:POSITION;float3 normal:NORMAL;float4 color:COLOR;};
  Output Vert(Input v){Output o;float3 world=TransformObjectToWorld(v.vertex.xyz);o.position=TransformWorldToHClip(world);o.world=GetAbsolutePositionWS(world);o.normal=TransformObjectToWorldNormal(v.normal);o.local=v.vertex.xyz;o.localNormal=v.normal;o.color=v.color;return o;}
  #else
  float Hash(float3 p){p=frac(p*.3183099+float3(.11,.37,.71));p*=17;return frac(p.x*p.y*p.z*(p.x+p.y+p.z));}
  float Noise(float3 p){float3 i=floor(p),f=frac(p);f=f*f*(3-2*f);
   return lerp(lerp(lerp(Hash(i),Hash(i+float3(1,0,0)),f.x),lerp(Hash(i+float3(0,1,0)),Hash(i+float3(1,1,0)),f.x),f.y),
               lerp(lerp(Hash(i+float3(0,0,1)),Hash(i+float3(1,0,1)),f.x),lerp(Hash(i+float3(0,1,1)),Hash(i+float3(1,1,1)),f.x),f.y),f.z);}
  float4 Frag(Output i):SV_Target {
   uint slot=(uint)(i.color.r*255+.5)/16;
   float3 local=i.local,an=abs(normalize(i.localNormal));
   float2 p=an.x>an.y&&an.x>an.z?local.zy:an.z>an.y?local.xy:local.xz;
   float footprint=max(length(fwidth(local)),1e-4);
   float fade=saturate(1.5-footprint*6);
   float3 albedo=float3(.6,.57,.5),emission=0;float smoothness=.3,metallic=0;
   if(slot==1){albedo=float3(.30,.28,.23);smoothness=.35;metallic=.2;}
   else if(slot==2){albedo=float3(.27,.12,.05);smoothness=.45;metallic=.6;}
   else if(slot==3){albedo=float3(.055,.058,.055);smoothness=.4;metallic=.5;}
   else if(slot==4){albedo=float3(.24,.25,.24);smoothness=.55;metallic=.8;}
   else if(slot==5){
    // Open grating: dark gaps between bars, fading to the average when unresolved.
    float2 cell=abs(frac(p*float2(4.5,1.25))-.5);
    float bar=max(step(.22,cell.x),step(.43,cell.y));
    albedo=lerp(float3(.075,.077,.072),lerp(float3(.008,.008,.008),float3(.15,.155,.145),bar),fade);smoothness=.5;metallic=.75;}
   else if(slot==6){albedo=float3(.1,.07,.04);emission=_WarmLight.rgb*1.7+float3(.25,.2,.12);}
   else if(slot==7){
    // Cathode screen: rows of short characters on a dim phosphor field.
    float row=floor(p.y*16),column=floor(p.x*24);
    float text0=step(.42,Hash(float3(column,row,4)))*step(.2,Hash(float3(floor(column/7),row,9)))*step(.35,frac(p.y*16))*step(.2,frac(p.x*24));
    float scan=.82+.18*sin(p.y*260)*fade;
    albedo=float3(.004,.012,.008);smoothness=.85;emission=float3(.08,.8,.35)*(.09+lerp(.22,text0,fade)*.8)*scan;}
   else if(slot==8){float stripe=step(.5,frac((p.x+p.y)*2.2));albedo=lerp(float3(.02,.018,.012),float3(.55,.33,.015),stripe);smoothness=.35;}
   else if(slot==9){albedo=float3(.33,.028,.012);smoothness=.5;metallic=.2;}
   else if(slot==10){albedo=float3(.03,.09,.07);emission=_CoolLight.rgb*.9;}
   else if(slot==11){
    // Switch bank: a grid of keys with a few lit.
    float2 g=p*9;float2 f=abs(frac(g)-.5);float key=step(max(f.x,f.y),.32);
    float pick=Hash(float3(floor(g),2));
    albedo=lerp(float3(.025,.027,.026),float3(.20,.19,.16),key*fade);smoothness=.45;
    float3 lit0=pick>.93?float3(1,.12,.05):pick>.84?float3(1,.66,.12):pick>.74?float3(.2,1,.5):0;
    emission=lit0*key*lerp(.12,1,fade);}
   else {
    // Fine horizontal weave on the wall pads.
    albedo*=1+sin(local.y*90)*.035*fade;smoothness=.38;}
   float ao=i.color.g;
   // Age: blotched yellowing, vertical streaks and dirt held in cavities.
   float blotch=Noise(local*.55),streak=Noise(float3(local.x*3.1,local.y*.35,local.z*3.1)),grain=Noise(local*6);
   float dirt=saturate((1-ao)*1.1+(streak-.56)*1.7*fade+(blotch-.55)*1.2)*_Grime;
   albedo*=lerp(1,.8+blotch*.4,_Grime*.35);
   albedo=lerp(albedo,albedo*float3(.48,.40,.29),dirt);
   smoothness=saturate(smoothness-dirt*.2+(grain-.5)*.18*fade);
   float3 normal=normalize(i.normal);
   float3 lit=PlanetObjectLight(i.position,i.world,normal,albedo,smoothness,0,.12,metallic)*lerp(.4,1,ao);
   float3 baked=_WarmLight.rgb*i.color.b+_CoolLight.rgb*i.color.a;
   lit+=albedo*(baked*_LampStrength*1.6+float3(.035,.038,.04))*lerp(.3,1,ao);
   return float4(lit+emission,1);
  }
  #endif
  ENDHLSL
 } }
}
