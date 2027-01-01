// The sky seen past a black hole. Each pixel follows its photon orbit, u'' = 1.5u^2 - u with u = Rs / r,
// back to a captured sky. The accretion disc is met on the way. Lengths are in horizon radii.
Shader "MassiveArmy/Black hole lens" {SubShader {Tags {"RenderType"="Transparent"}
 HLSLINCLUDE
 #include "UnityCG.cginc"
 #include "CelestialWarp.hlsl"
 #include "PlanetRadiance.hlsl"
 float4x4 _LensVP;float4 _LensCamera,_LensRight,_LensUp,_LensForward,_LensHole,_LensNormal,_LensView,_CelestialWarp;
 // The mouth, and the largest hole beyond it. _LensOrder: 1 = hole seen past the mouth, 2 = mouth seen past the hole; whether there is a far hole; whether each hole is a white one.
 float4 _MouthHole,_MouthView,_FarHole,_FarNormal,_LensShared,_LensOrder,_Passage;float _PassageInside;
 TextureCube<float4> _LensSky,_LensFar;SamplerState sampler_LensSky;
 struct Varying {float4 position:SV_POSITION;float3 ray:TEXCOORD0;};
 float FarDepth(){
 #if defined(UNITY_REVERSED_Z)
 return 0;
 #else
 return 1;
 #endif
 }
 // _LensHole, _MouthHole: direction, distance. _LensView, _MouthView: cap angle, half-width of the quad (0 = full screen), mouth radius.
 // _LensShared: sky visibility, seconds.
 Varying Quad(uint id,float width,float3 n){
  Varying o;
  if(width<=0){float2 c=float2((id<<1)&2,id&2)*2-1;if(id>2)c=float2(-1,-1);o.ray=_LensForward.xyz+_LensRight.xyz*c.x+_LensUp.xyz*c.y;}
  else {
   const float2 corners[6]={float2(-1,-1),float2(-1,1),float2(1,1),float2(-1,-1),float2(1,1),float2(1,-1)};
   float3 side=normalize(cross(abs(n.y)>.9?float3(1,0,0):float3(0,1,0),n)),top=cross(n,side);
   o.ray=n+(side*corners[id].x+top*corners[id].y)*width;
  }
  o.position=mul(_LensVP,float4(_LensCamera.xyz+o.ray*100,1));o.position.z=FarDepth()*o.position.w;return o;
 }
 Varying Vert(uint id:SV_VertexID){return Quad(id,_LensView.y,_LensHole.xyz);}
 Varying MouthVert(uint id:SV_VertexID){return Quad(id,_MouthView.y,_MouthHole.xyz);}

 float Hash(float3 p){p=frac(p*.1031);p+=dot(p,p.zyx+31.32);return frac((p.x+p.y)*p.z);}
 float Noise(float3 p){
  float3 i=floor(p),f=frac(p);f=f*f*(3-2*f);
  return lerp(lerp(lerp(Hash(i),Hash(i+float3(1,0,0)),f.x),lerp(Hash(i+float3(0,1,0)),Hash(i+float3(1,1,0)),f.x),f.y),
   lerp(lerp(Hash(i+float3(0,0,1)),Hash(i+float3(1,0,1)),f.x),lerp(Hash(i+float3(0,1,1)),Hash(i+1),f.x),f.y),f.z);
 }
 float Streaks(float r,float3 p,float3 a,float3 b,float seconds){
  float turn=.32*pow(3/r,1.5)*seconds,s,c;sincos(turn,s,c);float2 q=float2(dot(p,a),dot(p,b));q=float2(c*q.x+s*q.y,c*q.y-s*q.x);
  return Noise(float3(q*2.2,r*5))*.5+Noise(float3(q*4.7+9,r*13))*.32+Noise(float3(q*9+4,r*31))*.18;
 }
 // Gas from the last stable orbit outward: whiter and brighter inward and on the approaching side.
 float4 Disc(float r,float3 p,float3 photon,float3 n){
  float body=smoothstep(3,3.35,r)*(1-smoothstep(5.2,8,r));if(body<=0)return 0;
  float3 a=normalize(cross(abs(n.y)>.9?float3(1,0,0):float3(0,1,0),n)),b=cross(n,a);
  // Shear would wind the streaks up for ever, so two copies take turns starting afresh.
  float phase=frac(_LensShared.y/40),other=frac(phase+.5);
  float gas=lerp(Streaks(r,p,a,b,phase*40),Streaks(r,p+n*3,b,-a,other*40),abs(phase*2-1));
  gas=saturate((gas-.2)*1.7);
  float beta=sqrt(.5/(r-1)),toward=dot(cross(n,p),photon);
  float shift=sqrt(1-beta*beta)/(1-beta*toward)*sqrt(1-1/r),heat=pow(3/r,.9)*shift;
  float3 colour=lerp(float3(1,.2,.035),float3(1,.52,.17),smoothstep(.25,.7,heat));colour=lerp(colour,float3(1,.87,.7),smoothstep(.65,1.25,heat));
  float power=min(shift*shift*shift,3.2)*pow(3/r,2.2)*(.25+1.5*gas);
  return float4(colour*power*3.4,body*(.45+.55*gas));
 }

 // Where a ray ends up after a hole: the way it leaves, the gas it met, and how much of what lies beyond still shows.
 struct Bent {float3 ray,light;float through,angle;};
 // A white hole bends light just the same, but its face shines and it has no gas.
 Bent PastHole(float3 ray,float3 n,float D,float3 normal,bool white){
  float cap=6*sqrt(2/D),mu=dot(ray,n),sine=length(cross(ray,n)),angle=atan2(sine,mu);
  Bent o;o.ray=ray;o.light=0;o.through=1;o.angle=angle;
  [branch] if(angle>=cap)return o;
  float3 e2=(ray-n*mu)/max(sine,1e-6),e1=-n;
  float impact=sine*D/sqrt(1-1/D),fade=1-smoothstep(.7*cap,cap,angle);
  // Rays that pass well clear need only the weak-field angle, for an observer at finite distance.
  float weak=(1+mu)*(1/max(impact,1e-3)+1.47/max(impact*impact,1e-6))*fade,s,c;
  sincos(min(weak,3),s,c);float3 bent=ray*c+(n*sine-e2*mu)*s;
  float3 light=0;float through=1;
  if(impact<12){
   float u=1/D,w=sqrt(max(0,1/max(impact*impact,1e-8)-u*u*(1-u)))*(mu>0?1:-1),phi=0;const float h=.1;float sh,ch;sincos(h,sh,ch);
   float cross0=atan2(-dot(e1,normal),dot(e2,normal));if(cross0<=0)cross0+=UNITY_PI;
   bool lost=false;
   [loop] for(int k=0;k<72;k++){
    w+=.75*h*u*u;
    if(cross0<=phi+h){
     float sd,cd;sincos(cross0-phi,sd,cd);float at=u*cd+w*sd;
     if(!white&&at>.125&&at<.3334&&through>.01){
      float sp,cp;sincos(cross0,sp,cp);float3 p=e1*cp+e2*sp;float slope=w*cd-u*sd;
      float3 travel=normalize((e2*cp-e1*sp)*at-p*slope);
      float4 gas=Disc(1/at,p,-travel,normal);light+=through*gas.a*gas.rgb;through*=1-gas.a;
     }
     cross0+=UNITY_PI;
    }
    float next=u*ch+w*sh;w=w*ch-u*sh;u=next;phi+=h;
    if(u<=.004&&w<0)break;
    w+=.75*h*u*u;
    if(u>=1){lost=true;break;}
   }
   if(!lost){
    // From here the path is straight, so the direction it leaves in is exact.
    phi+=atan2(u,-w);float se,ce;sincos(phi,se,ce);float3 away=e1*ce+e2*se;
    bent=normalize(lerp(away,bent,smoothstep(9,12,impact)));
   }else {through=0;if(white){float edge=saturate(impact/2.598);light=float3(.8,.9,1)*(5+4*sqrt(1-edge*edge));}}
  }
  // Light pours out past the edge as well.
  if(white&&through>0)light+=float3(.5,.72,1)*fade*smoothstep(-.6,.2,mu)*(2.6*exp(-max(0,impact-2.598)*2.2)+.35*exp(-max(0,impact-2.598)*.35));
  o.ray=bent;o.light=light;o.through=through;return o;
 }
 // The shadow hides what is behind it. Only the depth of the dark disc is written.
 Varying ShadowVert(uint id:SV_VertexID){return Quad(id,_LensView.y<=0?0:min(_LensView.y,6/_LensHole.w),_LensHole.xyz);}
 float ShadowDepth(Varying i):SV_Depth{
  float3 ray=normalize(i.ray),source=CelestialSkySourceDirection(ray,_CelestialWarp);
  float mu=dot(source,_LensHole.xyz),D=_LensHole.w;
  clip(2.598*sqrt(1-1/D)-length(cross(source,_LensHole.xyz))*D);clip(D<1.5?1:mu);
  float hit=max(1,(D-1)*_LensNormal.w),shell=10000*hit/(10000+hit);
  float4 p=mul(_LensVP,float4(_LensCamera.xyz+ray*shell,1));return p.z/p.w;
 }
 // ---- wormhole ----------------------------------------------------------------------------
 // An Ellis throat, r^2 = l^2 + 1 in mouth radii. The angle a ray turns through is an elliptic integral, so
 // there is no path to step along. Rays aimed inside the mouth come out under the other sky.
 float Elliptic(float s,float k){// F(asin s, k), by Carlson's symmetric form
  float x=max(0,1-s*s),y=max(1e-7,1-k*k*s*s),z=1;
  [unroll] for(int i=0;i<7;i++){float sx=sqrt(x),sy=sqrt(y),sz=sqrt(z),l=sx*sy+sy*sz+sz*sx;x=(x+l)*.25;y=(y+l)*.25;z=(z+l)*.25;}
  return s*rsqrt((x+y+z)/3);
 }
 struct Passed {float3 ray,glow;float angle;bool through;};
 Passed PastMouth(float3 ray){
  float3 n=_MouthHole.xyz;float D=_MouthHole.w,cap=_MouthView.x,mu=dot(ray,n),sine=length(cross(ray,n)),angle=atan2(sine,mu);
  float3 e2=(ray-n*mu)/max(sine,1e-6),e1=-n;float b=max(sine*D,1e-4);
  bool inward=mu>0,through=inward&&b<1;float phi;
  if(b<1){
   b=min(b,.99995);float l=sqrt(max(0,D*D-1)),c=sqrt(1-b*b);
   phi=b*(Elliptic(1,b)+(inward?1:-1)*Elliptic(l/sqrt(l*l+c*c),b));
  }else{
   float k=1/max(b,1.00005),from=Elliptic(saturate(b/D),k);phi=inward?2*Elliptic(1,k)-from:from;
  }
  float s,c;sincos(phi,s,c);float3 away=e1*c+e2*s;
  Passed o;o.angle=angle;o.through=through;
  o.ray=through?-away:normalize(lerp(ray,away,1-smoothstep(.6*cap,cap,angle)));
  // Light that nearly circles the throat piles up at its edge.
  float edge=abs(b-1);o.glow=saturate((D-1.01)*6)*smoothstep(0,.35,mu)*float3(.36,.62,1)*(.5*exp(-edge*42)+.06*exp(-edge*7));
  return o;
 }
 float3 SkyAt(float3 ray,bool far){return far?_LensFar.SampleLevel(sampler_LensSky,ray,0).rgb:_LensSky.SampleLevel(sampler_LensSky,ray,0).rgb;}
 float4 Frag(Varying i):SV_Target{
  float3 shown=normalize(i.ray),ray=CelestialSkySourceDirection(shown,_CelestialWarp);
  // The mouth, drawn next, traces the hole again here and covers this completely.
  if(_LensOrder.x==1&&_LensShared.x>.999&&atan2(length(cross(ray,_MouthHole.xyz)),dot(ray,_MouthHole.xyz))<.49*_MouthView.x)discard;
  Bent hole=PastHole(ray,_LensHole.xyz,_LensHole.w,_LensNormal.xyz,_LensOrder.z>0);
  clip(_LensView.x-hole.angle);
  float3 light=hole.light;
  if(hole.through>0){
   [branch] if(_LensOrder.x==2){Passed mouth=PastMouth(hole.ray);light+=hole.through*(mouth.glow+SkyAt(mouth.ray,mouth.through));}
   else light+=hole.through*SkyAt(hole.ray,false);
  }
  light=CelestialSkyLight(light,shown,_CelestialWarp);
  if(!all(isfinite(light)))light=0;
  return float4(PlanetSafeRadiance(light*_LensShared.x,0),_LensShared.x*(1-smoothstep(.75*_LensView.x,_LensView.x,hole.angle)));
 }
 float4 MouthFrag(Varying i):SV_Target{
  float3 shown=normalize(i.ray);Passed mouth=PastMouth(CelestialSkySourceDirection(shown,_CelestialWarp));
  clip(_MouthView.x-mouth.angle);
  float3 light;
  [branch] if(mouth.through?_LensOrder.y>0:_LensOrder.x==1){
   Bent hole=PastHole(mouth.ray,mouth.through?_FarHole.xyz:_LensHole.xyz,mouth.through?_FarHole.w:_LensHole.w,mouth.through?_FarNormal.xyz:_LensNormal.xyz,mouth.through?_LensOrder.w>0:_LensOrder.z>0);
   light=hole.light+hole.through*SkyAt(hole.ray,mouth.through);
  }else light=SkyAt(mouth.ray,mouth.through);
  light=CelestialSkyLight(light+mouth.glow,shown,_CelestialWarp);
  if(!all(isfinite(light)))light=0;
  // The captured sky is a shade off the one drawn directly, so the edge between them has to be soft.
  return float4(PlanetSafeRadiance(light*_LensShared.x,0),_LensShared.x*(mouth.through?1:1-smoothstep(.5*_MouthView.x,_MouthView.x,mouth.angle)));
 }
 // ---- through a black hole ---------------------------------------------------------------
 // Dark first, with the last of the outside light shrinking astern. The ring at the heart of a spinning hole grows ahead and
 // passes by; beyond it the far light comes up until nothing else can be seen, then clears to show the other sky.
 Varying PassageVert(uint id:SV_VertexID){return Quad(id,0,_Passage.xyz);}
 float4 PassageFrag(Varying i):SV_Target{
  float3 ray=normalize(i.ray),n=normalize(_Passage.xyz);float t=_Passage.w,half_=_PassageInside*.5,after=t-_PassageInside;
  float mu=dot(ray,n),sine=length(cross(ray,n)),angle=atan2(sine,mu);
  float3 a=normalize(cross(abs(n.y)>.9?float3(1,0,0):float3(0,1,0),n)),b=cross(n,a),around=ray-n*mu;around/=max(sine,1e-4);float2 turn=float2(dot(around,a),dot(around,b));
  // Streaks lie along a tunnel wall one unit away and rush astern.
  float down=mu/max(sine,.02),rush=pow(saturate(t/_PassageInside),2)*60;float swirl=down*.12,sw,cw;sincos(swirl,sw,cw);float2 wall=float2(turn.x*cw-turn.y*sw,turn.x*sw+turn.y*cw);
  float streak=pow(saturate(Noise(float3(wall*7,down*.22+rush*.12))*.65+Noise(float3(wall*19,down*.5+rush*.3))*.5-.25),3)*exp(-abs(down)*.07);
  float beyond=smoothstep(half_-.3,_PassageInside,t);
  float3 light=streak*lerp(float3(1,.42,.12)*.5,float3(.6,.82,1)*3.5,beyond)*smoothstep(.3,1.6,t);
  light+=float3(.55,.68,1)*.8*exp(-pow((UNITY_PI-angle)/max(.02,.5*exp(-t*1.4)),2))*saturate(1-t/2.5);
  float ahead=(half_-t)*(1+2*saturate(half_-t)),ring=atan2(1,ahead),off=abs(angle-ring),width=.012+.05*exp(-abs(ahead)*1.5);
  light+=float3(1,.66,.32)*(5*exp(-off*off/(width*width))+.5*exp(-off*7))*smoothstep(.4,1.5,t)*(1-smoothstep(half_+.6,half_+1.6,t));
  light+=float3(.84,.93,1)*(exp(-angle*angle/max(.0004,pow(beyond,2)*7))*beyond*6+6*smoothstep(_PassageInside-.9,_PassageInside,t));
  if(!all(isfinite(light)))light=0;
  return float4(PlanetSafeRadiance(light,0),smoothstep(0,.7,t)*(1-smoothstep(0,3.5,after)));
 }
 Varying MouthDepthVert(uint id:SV_VertexID){return Quad(id,_MouthView.y<=0?0:min(_MouthView.y,2/_MouthHole.w),_MouthHole.xyz);}
 float MouthDepth(Varying i):SV_Depth{
  float3 ray=normalize(i.ray),source=CelestialSkySourceDirection(ray,_CelestialWarp);
  float mu=dot(source,_MouthHole.xyz),D=_MouthHole.w,off=length(cross(source,_MouthHole.xyz))*D;
  clip(1-off);clip(mu);
  /* never nearer than the ship itself */ float hit=max(200,(D*mu-sqrt(1-off*off))*_MouthView.z),shell=10000*hit/(10000+hit);
  float4 p=mul(_LensVP,float4(_LensCamera.xyz+ray*shell,1));return p.z/p.w;
 }
 ENDHLSL
 Pass {Cull Off ZWrite Off ZTest LEqual Blend SrcAlpha OneMinusSrcAlpha
 HLSLPROGRAM
 #pragma target 5.0
 #pragma vertex Vert
 #pragma fragment Frag
 ENDHLSL
 }
 Pass {Cull Off ZWrite On ZTest LEqual ColorMask 0
 HLSLPROGRAM
 #pragma target 5.0
 #pragma vertex ShadowVert
 #pragma fragment ShadowDepth
 ENDHLSL
 }
 Pass {Cull Off ZWrite Off ZTest LEqual Blend SrcAlpha OneMinusSrcAlpha
 HLSLPROGRAM
 #pragma target 5.0
 #pragma vertex MouthVert
 #pragma fragment MouthFrag
 ENDHLSL
 }
 Pass {Cull Off ZWrite On ZTest LEqual ColorMask 0
 HLSLPROGRAM
 #pragma target 5.0
 #pragma vertex MouthDepthVert
 #pragma fragment MouthDepth
 ENDHLSL
 }
 Pass {Cull Off ZWrite Off ZTest LEqual Blend SrcAlpha OneMinusSrcAlpha
 HLSLPROGRAM
 #pragma target 5.0
 #pragma vertex PassageVert
 #pragma fragment PassageFrag
 ENDHLSL
 }
}}
