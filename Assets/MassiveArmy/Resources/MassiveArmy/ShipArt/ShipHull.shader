// Exterior ship hull. One material and one draw per ship: the material slot comes from
// vertex red, baked occlusion from vertex green, and panel detail is generated from
// ship-local position so no textures or UVs are needed.
Shader "MassiveArmy/Ship hull" {
 Properties {
  _PrimaryColor("Primary hull",Color)=(.56,.60,.64,1)
  _SecondaryColor("Secondary hull",Color)=(.17,.21,.27,1)
  _AccentColor("Accent",Color)=(.02,.24,.30,1)
  _ArmourColor("Armour",Color)=(.095,.105,.12,1)
  _HullLightColor("Lighting",Color)=(.05,.75,1,1)
  _Wear("Surface wear",Range(0,1))=.45
  _DriveGlow("Drive output",Range(0,1))=0
  _FieldGlow("Distortion ring",Range(0,1))=0
  [NoScaleOffset] _Detail("Surface detail (generated)",2D)="gray" {}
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
  // Drawn forward after the opaque depth tiles are built, as the module shell is.
  #undef USE_FPTL_LIGHTLIST
  #ifndef USE_CLUSTERED_LIGHTLIST
  #define USE_CLUSTERED_LIGHTLIST
  #endif
  #include "../PlanetObjectLighting.hlsl"
  #endif
  CBUFFER_START(UnityPerMaterial)
  float4 _PrimaryColor,_SecondaryColor,_AccentColor,_ArmourColor,_HullLightColor;
  float _Night,_Wear,_DriveGlow,_FieldGlow,_HeatCount,_MarkCount,_Registry;
  CBUFFER_END
  // Set per ship by MarkGridHull: drive positions and where its number is painted, in grid space.
  // Light thrown back on the hull by the exhaust: place and reach, then colour. Set by PresentExhaust.
  float4 _Plume[4],_PlumeLight[4];
  float4 _Heat[16];float4 _Mark[8],_MarkAxis[8];
  Texture2D _Detail;SamplerState sampler_Detail;
  struct Output {float4 position:SV_POSITION;float3 normal:TEXCOORD0;float3 world:TEXCOORD1;float3 local:TEXCOORD2;float3 localNormal:TEXCOORD3;float4 color:COLOR;};
  #if defined(SHADER_STAGE_VERTEX)
  struct Input {float4 vertex:POSITION;float3 normal:NORMAL;float4 color:COLOR;};
  Output Vert(Input v){Output o;float3 world=TransformObjectToWorld(v.vertex.xyz);o.position=TransformWorldToHClip(world);o.world=GetAbsolutePositionWS(world);o.normal=TransformObjectToWorldNormal(v.normal);o.local=v.vertex.xyz;o.localNormal=v.normal;o.color=v.color;return o;}
  #else
  float Hash(float3 p){p=frac(p*.3183099+float3(.11,.37,.71));p*=17;return frac(p.x*p.y*p.z*(p.x+p.y+p.z));}
  float Noise(float3 p){float3 i=floor(p),f=frac(p);f=f*f*(3-2*f);
   return lerp(lerp(lerp(Hash(i),Hash(i+float3(1,0,0)),f.x),lerp(Hash(i+float3(0,1,0)),Hash(i+float3(1,1,0)),f.x),f.y),
               lerp(lerp(Hash(i+float3(0,0,1)),Hash(i+float3(1,0,1)),f.x),lerp(Hash(i+float3(0,1,1)),Hash(i+float3(1,1,1)),f.x),f.y),f.z);}
  // A stencilled seven segment digit in a box .6 wide and 1 high.
  float Digit(float2 p,uint value){
   static const uint masks[10]={0x3F,0x06,0x5B,0x4F,0x66,0x6D,0x7D,0x07,0x7F,0x6F};
   uint mask=masks[value%10];float on=0;
   #define BAR(bit,cx,cy,hx,hy) if(mask&(1u<<bit))on=max(on,step(abs(p.x-(cx)),hx)*step(abs(p.y-(cy)),hy));
   BAR(0,.3,.93,.2,.065) BAR(1,.53,.72,.065,.17) BAR(2,.53,.28,.065,.17) BAR(3,.3,.07,.2,.065)
   BAR(4,.07,.28,.065,.17) BAR(5,.07,.72,.065,.17) BAR(6,.3,.5,.2,.065)
   #undef BAR
   return on;
  }
  float4 Frag(Output i):SV_Target {
   uint slot=(uint)(i.color.r*255+.5)/16;
   // rgb, smoothness, metallic
   float3 albedo=_PrimaryColor.rgb;float smoothness=.52,metallic=.45,panels=1;float3 emission=0;
   if(slot==1){albedo=_SecondaryColor.rgb;smoothness=.55;}
   else if(slot==2){albedo=_AccentColor.rgb;smoothness=.62;metallic=.6;panels=0;}
   else if(slot==3){albedo=_ArmourColor.rgb;smoothness=.42;metallic=.6;panels=.7;}
   else if(slot==4){albedo=float3(.33,.33,.325);smoothness=.66;metallic=.85;panels=0;}
   else if(slot==5){albedo=float3(.10,.085,.075);smoothness=.3;metallic=.35;panels=.5;}
   else if(slot==6){albedo=float3(.02,.05,.07);panels=0;emission=_HullLightColor.rgb*.85;}
   else if(slot==7){albedo=float3(.05,.035,.02);panels=0;emission=float3(1,.70,.38)*1.7;}
   else if(slot==8){albedo=float3(.015,.03,.045);smoothness=.92;metallic=.2;panels=0;}
   else if(slot==9){albedo=float3(.12,.045,.03);smoothness=.45;metallic=.7;panels=0;}
   else if(slot==10){albedo=float3(.85,.30,.02);smoothness=.4;metallic=.1;panels=0;}
   else if(slot==13){albedo=float3(.50,.47,.39);smoothness=.45;metallic=.15;panels=.5;}
   else if(slot==14){albedo=float3(.20,.20,.175);smoothness=.4;metallic=.25;panels=.6;}
   else if(slot==15){albedo=float3(.135,.128,.108);smoothness=.56;metallic=.25;panels=.8;}
   else if(slot==11){albedo=float3(.02,.04,.07);panels=0;
    // Exhaust colour travels in vertex blue: chemical, ion or fusion; none is the attitude jets.
    uint fuel=(uint)(i.color.b*255+.5)/64;
    emission=(fuel==1?float3(1,.52,.2):fuel==2?float3(.42,.6,1):fuel==3?float3(.82,.5,1):float3(.35,.62,1))*(.02+(fuel==0?0:_DriveGlow*(fuel>1?1.8:4)));}
   float ao=i.color.g;
   float3 normal=normalize(i.normal);
   // Forged plates carry their own number, so tone follows real plate edges and no seams are drawn on
   // them. Vertex alpha is zero on a chamfer: that is where paint goes first.
   // A distortion ring's core: amber while it fills, cold white once the bubble is up.
   if(slot==11&&i.color.b>.84)emission=lerp(float3(1,.5,.14),float3(.62,.78,1),smoothstep(.45,1,_FieldGlow))*(.05+_FieldGlow*3.6);
   uint plate=slot==11?0:(uint)(i.color.b*255+.5);
   float rim=plate>0?saturate(1-i.color.a):0;
   if(plate>0){
    float batch=Hash(float3(plate*.37,slot,3)),sheen=Hash(float3(plate*.71,5,slot));
    float amount=slot<=1||slot==3||slot>=13?1:.4;
    albedo*=1+(batch-.5)*.2*amount;
    if(slot<=1||slot==13)albedo*=lerp(float3(.94,.98,1.03),float3(1.05,1,.92),sheen);
    smoothness+=(sheen-.5)*.18*amount;panels=0;
   }
   // Two-tone scheme: undersides are painted dark, which gives every hull a belly and a waterline.
   if(slot==0&&plate<128)albedo=lerp(albedo,_SecondaryColor.rgb*.8,smoothstep(.22,.34,-normalize(i.localNormal).y));
   float3 local=i.local,an=abs(normalize(i.localNormal));
   // Panel plane from the dominant ship-local axis.
   float3 axisU=float3(1,0,0),axisV=float3(0,0,1);
   if(an.x>an.y&&an.x>an.z){axisU=float3(0,0,1);axisV=float3(0,1,0);}
   else if(an.z>an.y){axisV=float3(0,1,0);}
   float2 p=float2(dot(local,axisU),dot(local,axisV));
   float footprint=max(length(fwidth(local)),1e-4);
   if(panels>0){
    // Large plates in staggered columns; some are split, so no brickwork rhythm appears.
    float2 size=float2(5.6,4.2);
    float column=floor(p.x/size.x);
    float2 q=float2(p.x/size.x,p.y/size.y+Hash(float3(column,3,7)));
    float2 cell=floor(q),f=frac(q);
    float split=Hash(float3(cell,11));
    if(split>.62){size.y*=.5;f.y=frac(f.y*2);cell.y=cell.y*2+step(.5,frac(q.y));}
    else if(split<.2){size.x*=.5;f.x=frac(f.x*2);cell.x=cell.x*2+step(.5,frac(q.x));}
    float2 edge=min(f,1-f)*size;
    float id=Hash(float3(cell,dot(axisU,float3(1,2,3))));
    float near=saturate(1.4-footprint*9);
    float width=max(.016,footprint*.6);
    float2 seam=1-smoothstep(width*.5,width*1.5,edge);
    float line0=max(seam.x,seam.y)*saturate(.03/width)*panels;
    albedo*=1+(id-.5)*.11*panels;
    // Painted plates were never quite the same batch: a drift between warm and cool.
    albedo*=lerp(1,lerp(float3(.93,.97,1.02),float3(1.04,1,.93),Hash(float3(id,2,7))),step(slot,1.5));
    smoothness+=(Hash(float3(id,5,9))-.5)*.16*panels;
    albedo*=1-line0*.34;
    // Chamfered groove: tilt the normal across each seam while it is resolvable.
    float2 tilt=(1-smoothstep(width,width*3,edge))*sign(f-.5)*near*panels;
    normal=normalize(normal+TransformObjectToWorldDir(axisU*tilt.x+axisV*tilt.y,false)*.2);
    // Fasteners just inside each corner, close range only.
    float2 rivet=edge-.17;
    float dots=(1-smoothstep(.028,.05,length(rivet)))*saturate(1-footprint*30)*panels;
    albedo*=1-dots*.45;smoothness+=dots*.2;
    // Inset service hatches on a few panels.
    if(id>.86){
     float2 inner=abs(f-.5)*size-size*float2(.22,.2);
     float frame=(1-smoothstep(width*.5,width*1.6,abs(max(inner.x,inner.y))))*near;
     albedo*=1-frame*.4;
    }
   }
   // Surface detail from the shared tiling texture, projected along the panel plane. Gradients come
   // from position, so the mip level does not jump where the projection axis changes.
   if(slot<=5||slot==9||slot==10||(slot>=13&&slot<=15)){
    float3 dx=ddx(local),dy=ddy(local);
    float2 gx=float2(dot(dx,axisU),dot(dx,axisV)),gy=float2(dot(dy,axisU),dot(dy,axisV));
    float4 fine=_Detail.SampleGrad(sampler_Detail,p/2.3,gx/2.3,gy/2.3);
    float4 broad0=_Detail.SampleGrad(sampler_Detail,p/10.7+float2(.37,.61),gx/10.7,gy/10.7);
    bool metal=slot==3||slot==4||slot==5||slot==9;
    bool inside=slot>=13;
    float2 slope=fine.rg*2-1;
    normal=normalize(normal-TransformObjectToWorldDir(axisU*slope.x+axisV*slope.y,false)*(metal?.022:inside?.018:.05));
    // Mottled coats and oily blotches, heavier where the broad and fine grime agree.
    float mottle=(broad0.b-.5)*1.3+(fine.b-.5)*.7;
    albedo*=1+mottle*(inside?.22:.3)*saturate(_Wear*2);
    smoothness-=mottle*.22;
    float stain=smoothstep(.62,.9,broad0.b*.55+fine.b*.45+(1-ao)*.25)*saturate(_Wear*1.8);
    albedo=lerp(albedo,albedo*float3(.55,.47,.36),stain*(inside?.6:.8));
    smoothness-=stain*.18;
    if(metal){
     // Brushing: the same noise pulled out along one axis.
     float brush=_Detail.SampleGrad(sampler_Detail,p*float2(.08,2.4),gx*float2(.08,2.4),gy*float2(.08,2.4)).r-.5;
     albedo*=1+brush*.1;smoothness+=brush*.16+fine.a*.12;
    } else {
     // Scratches polish the paint; where grime patches gather they cut through to the metal.
     float nick=fine.a;
     float bare=nick*smoothstep(.52,.72,broad0.b+(1-ao)*.3)*saturate(_Wear*2)*(slot==10?0:1);
     albedo*=1+nick*(slot==15?.16:.2);smoothness+=nick*.18;
     albedo=lerp(albedo,float3(.30,.28,.25),bare*(inside?.55:.85));
     metallic=lerp(metallic,.85,bare);
    }
    smoothness=saturate(smoothness);
   }
   // Wear: broad tonal drift, streaks toward the stern and grime held in cavities.
   float fade=saturate(1.6-footprint*.6);
   float broad=Noise(local*.16),streak=Noise(float3(local.x*2.3,local.y*2.3,local.z*.12)),grain=Noise(local*3.1);
   float dirt=saturate((1-ao)*1.4+(streak-.55)*1.5*fade)*_Wear;
   albedo*=lerp(1,.88+broad*.24,_Wear);
   albedo=lerp(albedo,albedo*float3(.55,.50,.43),dirt);
   smoothness=saturate(smoothness-dirt*.25+(grain-.5)*.12*fade*_Wear);
   if(rim>0&&(slot<=3||slot==10||slot>=13)){
    float worn=rim*smoothstep(.62,.28,Noise(local*2.1)*.6+Noise(local*13)*.4)*saturate(_Wear*1.9);
    albedo=lerp(albedo,float3(.36,.335,.29),worn*(slot>=13?.55:.8));metallic=lerp(metallic,.85,worn);smoothness=lerp(smoothness,.62,worn);
   }
   // Heat tint on the exhaust surfaces.
   if(slot==5)albedo=lerp(albedo,float3(.13,.07,.10),Noise(local*.7)*.8);
   float3 localNormal=normalize(i.localNormal);
   bool painted=slot<=1||slot==3||slot==4;
   // Stencils: a block of serial lettering and an access tab on a few hull plates.
   if(slot==0){
    float2 size=float2(2.8,2.1),cell=floor(p/size),f=(p/size-cell)*size;
    float pick=Hash(float3(cell,dot(axisU,float3(3,5,7))));
    float near=saturate(1.3-footprint*22);
    if(pick>.72){
     float2 q=f-float2(.3,.35);
     float row=floor(q.y/.085);
     float text0=step(0,q.x)*step(q.x,.62-Hash(float3(row,cell))*.25)*step(0,q.y)*step(q.y,.25)*step(frac(q.y/.085),.55)*step(.28,frac(q.x/.05+Hash(float3(floor(q.x/.15),row,pick))));
     float tab=step(abs(f.x-.2),.045)*step(abs(f.y-.475),.125);
     albedo=lerp(albedo,float3(.035,.032,.028),text0*near);
     albedo=lerp(albedo,_AccentColor.rgb,tab*saturate(1.3-footprint*8));
    }
   }
   // The ship's number, painted across its wings and fins.
   for(int m=0;m<(int)_MarkCount&&m<8;m++){
    float3 d=local-_Mark[m].xyz,axis=_MarkAxis[m].xyz;float height=_Mark[m].w;
    if(abs(dot(d,axis))>.5||dot(localNormal,axis)<.7||slot>1)continue;
    float2 q=abs(axis.y)>.5?float2(d.x,d.z):float2(d.z*sign(axis.x),d.y);
    q=q/height+float2(.7,.5);
    if(q.y<-.2||q.y>1.2||q.x<-.45||q.x>1.85)continue;
    float ink=Digit(q,(uint)_Registry/10)+Digit(q-float2(.8,0),(uint)_Registry);
    // A flash bar trails the number.
    float flash=step(abs(q.x+.25),.09)*step(abs(q.y-.5),.5);
    float chip=step(.09,Noise(local*7));
    albedo=lerp(albedo,float3(.04,.036,.03),saturate(ink)*chip);
    albedo=lerp(albedo,_AccentColor.rgb,flash*chip);
   }
   // The house livery: rust, orange and ochre bands at one height on every deck, inside and out,
   // so hulls a player assembles still read as one family.
   float deck=frac((local.y+1.5)/3)*3;
   if((slot==0||slot==13||slot==14)&&abs(localNormal.y)<.74){
    float soft=max(fwidth(deck),.002);
    #define BAND(lo,hi) (smoothstep((lo)-soft,(lo)+soft,deck)*(1-smoothstep((hi)-soft,(hi)+soft,deck)))
    float chipped=lerp(1,.8+.2*step(.2,Noise(local*9)),_Wear);
    albedo=lerp(albedo,float3(.20,.036,.014),BAND(.60,.76)*chipped);
    albedo=lerp(albedo,float3(.66,.215,.018),BAND(.80,.91)*chipped);
    albedo=lerp(albedo,float3(.72,.44,.055),BAND(.95,1.01)*chipped);
    #undef BAND
   }
   // Floor wear: traffic polish down the walkways, grime in patches and bright scratches.
   float level=frac((local.y+1.25)/3)*3;
   if(localNormal.y>.8&&(level<.14||level>2.9)&&painted){
    float lane=1-saturate(abs(frac(local.x/3+.5)-.5)*3/1.1);
    float patchy=Noise(float3(local.x*1.7,3,local.z*.9));
    float scuff=smoothstep(.66,.86,Noise(float3(local.x*11,9,local.z*1.4)))*saturate(1.5-footprint*14);
    float cross0=smoothstep(.74,.9,Noise(float3(local.x*1.8,17,local.z*13)))*saturate(1.5-footprint*14);
    albedo*=1-smoothstep(.4,.8,patchy)*.45*(.4+lane*.6);
    float mark0=saturate(scuff*(.35+lane*.65)+cross0*.5*lane);
    albedo=lerp(albedo,albedo*1.3+.012,mark0*.5);
    smoothness=saturate(smoothness+mark0*.2+(lane-.5)*.14-patchy*.12);
   }
   // Heat: straw, bronze, plum and soot spreading out from each drive, streaked aft.
   float heat=0;
   for(int h=0;h<(int)_HeatCount&&h<16;h++){
    float3 d=local-_Heat[h].xyz;d.z*=.75;
    heat=max(heat,saturate(1-length(d)/_Heat[h].w));
   }
   if(heat>0&&emission.r+emission.g+emission.b<.01){
    float t=saturate(heat*1.1+(Noise(float3(local.x*3,local.y*3,local.z*.45))-.5)*.45);
    albedo=lerp(albedo,albedo*float3(.86,.66,.38),smoothstep(.08,.3,t));
    albedo=lerp(albedo,float3(.2,.11,.055),smoothstep(.3,.5,t)*.65);
    albedo=lerp(albedo,float3(.11,.07,.11),smoothstep(.52,.72,t)*.5);
    albedo=lerp(albedo,float3(.022,.019,.018),smoothstep(.72,1,t)*.8);
    metallic=lerp(metallic,.75,smoothstep(.3,.5,t));
   }
   bool cabin=plate>=128||(slot>=13&&slot<=15);
   float3 lit=PlanetObjectLight(i.position,i.world,normal,albedo,smoothness,0,lerp(.35,1,ao)*(plate>=128?.34:cabin?.6:1),metallic);
   if(cabin){lit*=(plate>=128?1.12:1)*lerp(float3(1.14,1,.8),float3(1.16,1,.80),saturate(metallic*1.4-.35))*lerp(1,.8,_Night);
    // Dark-adapted eyes: a faint warm floor so the deck keeps its shape at night.
    lit+=albedo*float3(.075,.055,.038)*lerp(.6,1,ao)*_Night;}
   lit*=lerp(.45,1,ao);
   // What polished metal and paint pick up: ceiling lamps in a cabin, the sky outside.
   if(emission.r+emission.g+emission.b<.01){
    float3 toEye=normalize(-GetCameraRelativePositionWS(i.world));
    // The paint's fine grain blurs a reflection rather than hammering it.
    float3 calm=normalize(lerp(normalize(i.normal),normal,.3));
    float3 bounce=reflect(-toEye,calm);
    float3 f0=lerp(.04,albedo,metallic);
    float3 fresnel=f0+(max(smoothness,f0)-f0)*pow(1-saturate(dot(calm,toEye)),5);
    float rough=1-smoothness;
    if(cabin){
     float3 ray=TransformWorldToObjectDir(bounce,true);
     float rise=2.74-frac((local.y+1.5)/3)*3;
     if(ray.y>.05&&rise>.02){
      // Every room's lamps hang in the same place, so the ray is met with that pattern.
      float reach=rise/ray.y;float2 hit=abs(frac((local.xz+ray.xz*reach)/3+.5)*3-1.5);
      float soft=.03+rough*rough*reach*.9;
      float strip=smoothstep(-soft,soft,.05-abs(hit.x-.36))*smoothstep(-soft,soft,.45-hit.y);
      lit+=fresnel*float3(1,.66,.34)*strip*(.05/(.05+soft))*7*saturate(1.6-reach*.22)*lerp(1,.6,_Night)*ao;
     }
     // The rest of the room, seen dimly: warm overhead, dark at the deck.
     lit+=fresnel*lerp(float3(.03,.026,.022),float3(.30,.23,.15),saturate(ray.y*.5+.5))*smoothness*ao*lerp(1,.35,_Night);
    } else lit+=PlanetSkyFill(fresnel,bounce)*GetCurrentExposureMultiplier()*smoothness*ao*1.6;
   }
   // Baked spill from the lamps beside this surface.
   if(plate>0&&slot!=6&&slot!=7){
    float spill=saturate((i.color.r*255-slot*16.0-1)/14);
    lit+=(albedo+.03)*float3(1,.62,.28)*spill*spill*2.3;
   }
   // The exhaust lights the outside of the ship. Cabins are shut off from it, which real lamps could not know.
   if(!cabin)for(int e=0;e<4;e++){
    if(_PlumeLight[e].r+_PlumeLight[e].b<=0)continue;
    float3 away=_Plume[e].xyz-local;float far2=dot(away,away),reach=_Plume[e].w;
    float facing=saturate(dot(normalize(i.localNormal),away/max(sqrt(far2),.01))*.8+.2);
    lit+=(albedo+.02)*_PlumeLight[e].rgb*facing*saturate(1-far2/(reach*reach))/(1+far2*8/(reach*reach));
   }
   return float4(lit+emission,1);
  }
  #endif
  ENDHLSL
 }
 Pass {Name "ShadowCaster" Tags {"LightMode"="ShadowCaster"} Cull Back ZWrite On ColorMask 0
  HLSLPROGRAM
  #pragma target 4.5
  #pragma vertex ShadowVert
  #pragma fragment ShadowFrag
  #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
  #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"
  struct Input {float4 vertex:POSITION;float4 color:COLOR;};
  float4 ShadowVert(Input v):SV_POSITION{
   // Dark glass lets the sun through: its triangles collapse to one point and cast nothing.
   if((int)(v.color.r*255+.5)/16==8)return float4(2,2,2,1);
   return TransformObjectToHClip(v.vertex.xyz);
  }
  float4 ShadowFrag():SV_Target{return 0;}
  ENDHLSL
 } }
}
