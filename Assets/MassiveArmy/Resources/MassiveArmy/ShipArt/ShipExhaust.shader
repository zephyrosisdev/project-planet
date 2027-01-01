// Engine exhaust: a short ray march through each plume, and particles that ride it. Built by
// ShipExhaust.cs as one mesh per ship; every nozzle has its own output in _Levels.
// Fuel: 0 attitude jet, 1 chemical rocket, 2 ion, 3 fusion. Distances are in nozzle radii.
Shader "MassiveArmy/Ship exhaust" {
 Properties { _Clock("Clock",Float)=0 _Air("Air",Range(0,1))=0 }
 SubShader { Tags { "Queue"="Transparent+15" "RenderType"="Transparent" } Pass {
  Tags {"LightMode"="SRPDefaultUnlit"} Cull Off ZWrite Off ZTest LEqual Blend One One
  HLSLPROGRAM
  #pragma target 4.5
  #pragma vertex Vert
  #pragma fragment Frag
  #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
  #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"
  CBUFFER_START(UnityPerMaterial)
  float _Clock,_Air;
  CBUFFER_END
  float4 _Levels[32];
  struct Input {float4 vertex:POSITION;float3 dir:NORMAL;float4 what:TEXCOORD0;float4 where:TEXCOORD1;};
  struct Output {
   float4 position:SV_POSITION;float3 world:TEXCOORD0;
   nointerpolation float3 origin:TEXCOORD1;nointerpolation float3 axis:TEXCOORD2;nointerpolation float3 side:TEXCOORD3;
   nointerpolation float4 what:TEXCOORD4; // radius, fuel, output, kind
   nointerpolation float2 drum:TEXCOORD5; // length in radii, camera inside
   float3 mote:TEXCOORD6;                 // particle quad position, brightness
  };
  float Hash(float n){return frac(sin(n*127.1+3.7)*43758.5453);}
  // Length keeps growing to the very top, and boost adds a last kick of its own.
  float Kick(float t){return smoothstep(.7,1,t);}
  float Reach(float fuel,float t){float g=pow(t,1.25);return fuel<.5?3+11*t:fuel<1.5?lerp(3,26,g)+Kick(t)*9:fuel<2.5?lerp(5,30,g)+Kick(t)*12:lerp(3,16,g)+Kick(t)*6;}
  // Half-width of the lit gas. Without air to hold it, a rocket's flame opens out.
  float Width(float fuel,float z){
   if(fuel<.5)return .75+z*lerp(.34,.2,_Air);
   if(fuel<1.5)return .9+z*lerp(.15,.035,_Air);
   if(fuel<2.5)return .82+z*.032;
   return .62+z*.07;
  }
  Output Vert(Input v){
   Output o=(Output)0;float fuel=v.what.y,radius=v.what.x;uint n=(uint)(v.what.z+.5);
   float t=_Levels[n>>2][n&3];
   o.position=float4(2,2,2,1);if(t<.004)return o;
   float3 d=v.dir,u=normalize(cross(d,abs(d.y)>.9?float3(1,0,0):float3(0,1,0)));
   o.origin=TransformObjectToWorld(v.vertex.xyz);
   o.axis=TransformObjectToWorldDir(d);o.side=TransformObjectToWorldDir(u);
   float3 other=cross(o.axis,o.side);
   float reach=Reach(fuel,t);o.drum.x=reach;o.what=float4(radius,fuel,t,v.what.w);
   float3 eye=GetPrimaryCameraPosition()-o.origin;
   if(v.what.w<.5){
    float z=lerp(-.45,reach,v.where.z*v.where.z);
    float wide=(Width(fuel,max(z,0))*1.75+.12)*1.05;
    o.world=o.origin+(o.side*v.where.x+other*v.where.y)*(v.where.w*wide*radius)+o.axis*(z*radius);
    float along=dot(eye,o.axis)/radius,out0=length(eye-o.axis*(along*radius))/radius;
    o.drum.y=along>-1&&along<reach+1&&out0<Width(fuel,max(along,0))*1.9+.6/radius+.2;
   }else{
    float seed=v.where.z*97+v.where.w*31,a=Hash(seed),b=Hash(seed+1.3),c=Hash(seed+2.9),e=Hash(seed+4.1);
    // More of them as the output climbs; all of them at full power.
    if(e>t*t*.6+t*.1+Kick(t)*.32)return o;
    float rate=fuel<1.5?lerp(1.1,2.1,b):fuel<2.5?lerp(.5,1.3,b):lerp(1.2,2.4,b);
    float life=frac(_Clock*rate+a),z=life*reach*(fuel<1.5?1.35:fuel<2.5?1.1:1.2);
    float round=c*6.2831853+(fuel>2.5?z*.55-_Clock*5:0);
    float off=sqrt(Hash(seed+6.7))*Width(fuel,z)*(fuel<1.5?1.15:.9);
    if(fuel<1.5)round+=sin(z*.5+a*20)*.35;
    float3 at=o.origin+(o.side*cos(round)+other*sin(round))*(off*radius)+o.axis*(z*radius);
    float3 view=normalize(GetPrimaryCameraPosition()-at),across=cross(o.axis,view);
    across/=max(length(across),.05);
    float length0=radius*(fuel<1.5?.34:fuel<2.5?.30:.42)*(.5+Hash(seed+8))*(.6+t);
    float width=max(radius,.45)*(fuel<1.5?.026:fuel<2.5?.017:.022)*(.6+Hash(seed+9.1));
    // Never thinner than a pixel; fade instead, so they do not crawl.
    float dist=length(GetPrimaryCameraPosition()-at),least=dist*1.1/(_ScreenParams.y*UNITY_MATRIX_P._m11*sign(UNITY_MATRIX_P._m11));
    float shown=max(width,least);
    o.world=at+across*(v.where.x*shown)+o.axis*(v.where.y*max(length0,shown));
    float fade=smoothstep(0,.08,life)*(1-life)*(fuel<1.5?(.55+.45*sin(_Clock*30*(1+b)+a*9)):1);
    o.mote=float3(v.where.xy,fade*width/shown*(.5+t)*(fuel<1.5?9:fuel<2.5?5:3.2));
   }
   o.position=TransformWorldToHClip(o.world);return o;
  }
  // Cheap flowing turbulence, two octaves.
  float Churn(float3 p){
   float a=dot(sin(p),cos(p.zxy*1.27+1.7));p=p.yzx*2.13+a*.6;
   return a*.34+dot(sin(p),cos(p.zxy*1.31+.4))*.17;
  }
  float3 Glow(float fuel,float t,float reach,float3 p){
   float z=p.z,r=length(p.xy);if(z>reach)return 0;
   float w=Width(fuel,max(z,0)),tail=saturate(1-max(z,0)/reach),mouth=smoothstep(-.45,.05,z);
   if(fuel<.5){
    float puff=.75+.5*Churn(float3(p.xy*2.4,z*1.1-_Clock*26));
    return float3(.62,.80,1)*exp(-3.2*r*r/(w*w))*tail*tail*exp(-z*.16)*puff*mouth*(.25+.75*t)*.62;
   }
   if(fuel<1.5){
    float flow=Churn(float3(p.xy*1.5/max(w,.5),z*.62-_Clock*(13+9*t)));
    float rough=smoothstep(.3,6,z);
    float q=r*(1+flow*.55*rough)/w,body=exp(-2.7*q*q)*pow(tail,1.35)/(.55+.45*w);
    float core=exp(-10*q*q)*exp(-z*.17/(.35+t))*smoothstep(0,.35,tail);
    // Shock diamonds: standing cells where the air squeezes a hard-driven jet.
    float cell=frac(z/2.35)-.55,waist=r*(2.6+5*abs(cell));
    float shock=exp(-cell*cell*46)*exp(-waist*waist*1.5)*exp(-z*.10)*smoothstep(.35,.85,t)*_Air*step(.6,z);
    float far=saturate(z/reach);
    float3 flame=lerp(lerp(float3(1,.36,.07),float3(1,.52,.17),t),float3(.85,.13,.02),far)*(1+flow*.75*rough);
    float3 blue=float3(.16,.34,1)*exp(-pow((r-w*.92)*4.5,2))*exp(-z*.75)*.55;
    return ((flame*body*.62+float3(1,.76,.44)*core*1.25)*(.10+.42*t*t+.62*Kick(t))+float3(1,.84,.62)*shock*(1.6+2.6*Kick(t))+blue*(.3+.7*t))*mouth;
   }
   if(fuel<2.5){
    float pulse=.86+.14*sin(z*2.1-_Clock*22),q=r/w;
    float beam=exp(-3.4*q*q)*pow(tail,1.6),core=exp(-15*q*q)*pow(tail,2.2);
    float3 tint=lerp(float3(.16,.40,1),float3(.34,.22,1),saturate(z/reach*1.4));
    return (tint*beam*.34+float3(.62,.84,1)*core*.62)*pulse*(.10+.55*t*t+.75*Kick(t))*mouth*1.35;
   }
   float q=r/w,wind=atan2(p.y,p.x)-z*.62+_Clock*7;
   float strands=pow(.5+.5*cos(wind*3+Churn(float3(p.xy*2,z-_Clock*9))*1.6),5)*exp(-pow((q-.62)*4.6,2));
   float mantle=exp(-2.4*q*q)*pow(tail,1.5),core=exp(-13*q*q)*exp(-z*.10/(.3+t))*smoothstep(0,.4,tail);
   return (float3(.40,.17,1)*mantle*.42+float3(.86,.55,1)*strands*pow(tail,1.6)*1.5+float3(.95,.88,1)*core*1.9)*(.10+.42*t*t+.5*Kick(t))*mouth;
  }
  float4 Frag(Output i,bool front:SV_IsFrontFace):SV_Target {
   float radius=i.what.x,fuel=i.what.y,t=i.what.z;
   if(i.what.w>.5){
    float soft=saturate(1-i.mote.x*i.mote.x)*saturate(1-i.mote.y*i.mote.y);
    float3 tint=fuel<1.5?float3(1,.46,.13):fuel<2.5?float3(.45,.68,1):float3(.80,.55,1);
    return float4(tint*soft*soft*i.mote.z,0);
   }
   // From outside the near wall is drawn, so hulls hide the plume; from inside, the far one.
   if(front==(i.drum.y>.5))discard;
   float3 eye=GetPrimaryCameraPosition(),ray=i.world-eye;float hit=length(ray);ray/=hit;
   float3 other=cross(i.axis,i.side),from=eye-i.origin;
   float3 o=float3(dot(from,i.side),dot(from,other),dot(from,i.axis))/radius,d=float3(dot(ray,i.side),dot(ray,other),dot(ray,i.axis));
   float reach=i.drum.x,wide=Width(fuel,reach)*1.75;
   float2 span=float2(0,1e5);
   float a=dot(d.xy,d.xy),b=dot(o.xy,d.xy),c=dot(o.xy,o.xy)-wide*wide;
   if(a>1e-6){float disc=b*b-a*c;if(disc<=0)discard;disc=sqrt(disc);span=float2(max(0,(-b-disc)/a),(-b+disc)/a);}
   float inv=1/(abs(d.z)<1e-5?1e-5:d.z);float2 cap=float2(-.45-o.z,reach-o.z)*inv;
   span=float2(max(span.x,min(cap.x,cap.y)),min(span.y,max(cap.x,cap.y)));
   // Ground and hulls behind stop the ray.
   float depth=LinearEyeDepth(LoadCameraDepth(i.position.xy),_ZBufferParams)/max(.05,dot(ray,-UNITY_MATRIX_V[2].xyz));
   span.y=min(span.y,depth/radius);
   if(span.y<=span.x)discard;
   const int steps=12;float step0=(span.y-span.x)/steps;
   float jitter=frac(52.9829189*frac(dot(floor(i.position.xy),float2(.06711056,.00583715)))+_FrameCount%8*.618034);
   float3 light=0;
   for(int k=0;k<steps;k++)light+=Glow(fuel,t,reach,o+d*(span.x+(k+jitter)*step0));
   // Looking up the bore adds a great deal of gas; keep it bright without flattening to a disc.
   light*=step0;light=light/(1+max(light.r,max(light.g,light.b))*.07);
   return float4(light*1.35,0);
  }
  ENDHLSL
 } }
}
