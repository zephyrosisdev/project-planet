// The ship designer's own picture: studio lighting, no scene, no HDRP pass. Reads the same vertex data as ShipHull.
Shader "MassiveArmy/ShipDesignView" {
 SubShader {
  HLSLINCLUDE
  #pragma target 4.5
  float4x4 _DesignViewProjection,_DesignModel;float4 _DesignEye,_DesignTint;float _DesignGrow;
  struct A{float3 p:POSITION;float3 n:NORMAL;float4 c:COLOR;};
  struct V{float4 p:SV_POSITION;float3 w:TEXCOORD0;float3 n:TEXCOORD1;float4 c:COLOR;};
  V Vert(A a){V o;o.w=mul(_DesignModel,float4(a.p+a.n*_DesignGrow,1)).xyz;o.p=mul(_DesignViewProjection,float4(o.w,1));o.n=mul((float3x3)_DesignModel,a.n);o.c=a.c;return o;}
  float3 Slot(uint s,out float glow){
   glow=0;
   if(s==1)return float3(.36,.35,.32);if(s==2)return float3(.60,.20,.022);if(s==3)return float3(.13,.133,.14);
   if(s==4)return float3(.37,.345,.30);if(s==5)return float3(.10,.085,.075);if(s==6){glow=1;return float3(1,.60,.22);}
   if(s==7){glow=1;return float3(1,.62,.28);}if(s==8)return float3(.015,.03,.045);if(s==9)return float3(.12,.045,.03);
   if(s==10)return float3(.85,.30,.02);if(s==11){glow=.35;return float3(.25,.35,.5);}if(s==12)return float3(.16,.26,.32);
   if(s==13)return float3(.50,.47,.39);if(s==14)return float3(.20,.20,.175);if(s==15)return float3(.135,.128,.108);
   return float3(.66,.63,.555);
  }
  float3 Shade(V i,bool front){
   float glow;float3 albedo=Slot((uint)(i.c.r*255+.5)/16,glow);float3 n=normalize(i.n)*(front?1:-1),v=normalize(_DesignEye.xyz-i.w);
   if(dot(n,v)<0)n=-n;
   float3 key=normalize(float3(.45,.8,.5)),fill=normalize(float3(-.7,.25,-.3));
   float3 light=float3(1.35,1.24,1.06)*saturate(dot(n,key))+float3(.2,.26,.34)*saturate(dot(n,fill))+lerp(float3(.13,.12,.11),float3(.34,.36,.38),n.y*.5+.5)*lerp(.35,1,i.c.g);
   float gloss=pow(saturate(dot(n,normalize(key+v))),40)*.22;
   return lerp(albedo*light+gloss,albedo*1.3,glow);
  }
  ENDHLSL
  Pass { Name "Solid" Cull Off ZWrite On ZTest LEqual
   HLSLPROGRAM
   #pragma vertex Vert
   #pragma fragment Frag
   float4 Frag(V i,bool front:SV_IsFrontFace):SV_Target{return float4(Shade(i,front),1);}
   ENDHLSL }
  Pass { Name "Ghost" Cull Off ZWrite Off ZTest LEqual Blend SrcAlpha OneMinusSrcAlpha
   HLSLPROGRAM
   #pragma vertex Vert
   #pragma fragment Frag
   float4 Frag(V i,bool front:SV_IsFrontFace):SV_Target{return float4(lerp(Shade(i,front),_DesignTint.rgb,.6),_DesignTint.a);}
   ENDHLSL }
  Pass { Name "Lines" Cull Off ZWrite Off ZTest LEqual Blend SrcAlpha OneMinusSrcAlpha
   HLSLPROGRAM
   #pragma vertex Vert
   #pragma fragment Frag
   float4 Frag(V i):SV_Target{return i.c;}
   ENDHLSL }
  // Conduits seen through the hull. The mesh is swelled with distance so a thin run never vanishes.
  Pass { Name "Glow" Cull Off ZWrite Off ZTest Always
   HLSLPROGRAM
   #pragma vertex Vert
   #pragma fragment Frag
   float4 Frag(V i,bool front:SV_IsFrontFace):SV_Target{return float4(_DesignTint.rgb*(.75+.25*saturate(normalize(i.n).y)),1);}
   ENDHLSL }
  Pass { Name "Lines on top" Cull Off ZWrite Off ZTest Always Blend SrcAlpha OneMinusSrcAlpha
   HLSLPROGRAM
   #pragma vertex Vert
   #pragma fragment Frag
   float4 Frag(V i):SV_Target{return i.c;}
   ENDHLSL }
 }
}
