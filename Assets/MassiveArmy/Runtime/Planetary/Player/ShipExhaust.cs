using System;
using System.Collections.Generic;
using MassiveArmy.Industrial;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace MassiveArmy.Planetary
{
    // What the engines are doing, and what that looks like: plumes, particles and light.
    public sealed partial class PlanetSpacecraft
    {
        // ---- How hard each axis is being driven. Simulated with the flight, so it reaches every player.
        // Ship axes, -1 to 1: +z is the main engines ahead. Turn follows Unity's local Euler rates.
        Vector3 burnMove,burnTurn,burnCommand;
        /// <summary>Main engine output, 0 to 1. Full only on boost, autopilot burns and warp.</summary>
        internal float Throttle=>Landed||Docked?0:Mathf.Clamp01(burnMove.z);

        void RecordBurn(float dt,Double3 speedBefore,Vector3 spinBefore,bool brake)
        {
            burnMove=burnTurn=Vector3.zero;
            if(Docked||Landed)return;
            if(Warping){burnMove.z=1;return;}
            if(AutoFlightActive){
                float t=autoDuration>0?Mathf.Clamp01(autoElapsed/autoDuration):0;
                burnMove=new Vector3(0,autoTakeoff?Mathf.Lerp(1,.4f,t):Mathf.Lerp(.4f,.95f,t),autoTakeoff?.45f:.2f);return;
            }
            var move=burnCommand;var local=Quaternion.Inverse(pose.rotation);
            if(FlightAssistEnabled){
                // The assist fires jets the pilot did not ask for: to stop, to hold a line, to hover.
                float full=(simulationOnly?simulationLimits.boostAcceleration:160)*Mathf.Max(.01f,ShipThrustScale);
                var spent=local*((pose.linearVelocity-speedBefore).Float/(dt*full));
                for(int i=0;i<3;i++)if(Mathf.Abs(spent[i])>.05f&&Mathf.Abs(spent[i])>Mathf.Abs(move[i]))move[i]=spent[i];
                if(wasTerrainFlight)move.y=Mathf.Max(move.y,.4f);
            }
            else if(brake&&pose.linearVelocity.Magnitude>2)move-=local*pose.linearVelocity.Float.normalized*.8f;
            var turn=(angularVelocity-spinBefore)/(90*dt);
            for(int i=0;i<3;i++){burnMove[i]=Mathf.Clamp(move[i],-1,1);burnTurn[i]=Mathf.Clamp(turn[i],-1,1);}
        }
        /// <summary>Six signed values in fifteenths, five bits each: small enough to send with every snapshot.</summary>
        internal static int PackBurn(Vector3 move,Vector3 turn)
        {
            int packed=0;
            for(int i=0;i<6;i++){float v=i<3?move[i]:turn[i-3];packed|=(Mathf.RoundToInt(Mathf.Clamp(v,-1,1)*15)&31)<<(i*5);}
            return packed;
        }
        internal static void UnpackBurn(int packed,out Vector3 move,out Vector3 turn)
        {
            move=turn=Vector3.zero;
            for(int i=0;i<6;i++){int v=packed>>(i*5)&31;if(v>15)v-=32;float f=Mathf.Clamp(v/15f,-1,1);if(i<3)move[i]=f;else turn[i-3]=f;}
        }

        // ---- What it looks like. One mesh and one draw per ship, whatever it is built from.
        internal struct Exhaust {public Vector3 at,dir,lever;public float radius,level;public int fuel,part,light;/// <summary>A vertical thruster: it only burns when it is wanted.</summary>
            public bool lift;}
        sealed class ExhaustLight {public Vector3 at,dir;public float weight,level;public int fuel;public Light lamp;}
        internal const int MaxExhausts=128;
        readonly List<Exhaust> exhausts=new List<Exhaust>();readonly List<ExhaustLight> exhaustLights=new List<ExhaustLight>();
        Material exhaustMaterial;Mesh exhaustMesh;Renderer exhaustRenderer;float exhaustClock;float[] lightSums;
        readonly Vector4[] exhaustLevels=new Vector4[MaxExhausts/4],plumePlaces=new Vector4[4],plumeColours=new Vector4[4];
        static readonly int LevelsId=Shader.PropertyToID("_Levels"),ClockId=Shader.PropertyToID("_Clock"),AirId=Shader.PropertyToID("_Air"),
            PlumeId=Shader.PropertyToID("_Plume"),PlumeLightId=Shader.PropertyToID("_PlumeLight");
        /// <summary>Set by the art review, which has no planet to read the air from.</summary>
        internal float? reviewAir;

        /// <summary>Every nozzle on a ship, engines first. Fuel: 0 attitude jet, 1 chemical, 2 ion, 3 fusion.</summary>
        internal static List<Exhaust> Exhausts(ShipGrid grid)
        {
            var found=new List<Exhaust>();float reach=1;
            Vector3 V(GridCell c)=>new Vector3(c.x,c.y,c.z);
            foreach(var part in grid.blueprint.parts)reach=Mathf.Max(reach,(V(part.cell)*ShipBlueprint.CellSize).magnitude);
            for(int pass=0;pass<3;pass++)foreach(var part in grid.blueprint.parts){
                if(grid.Part(part.id)!=part)continue;
                bool lift=ShipLift.Jet(part.part);int fuel=lift||part.part=="engine"||part.part=="engine-heavy"?1:part.part=="ion"?2:part.part=="fusion"?3:part.part=="thruster"?0:-1;
                if(fuel<0||(fuel==0?2:lift?1:0)!=pass)continue;
                var mouths=fuel==0?new[]{new Vector4(0,.44f,-.55f,.33f),new Vector4(0,-.44f,-.55f,.33f)}:lift?new[]{ShipForgeHull.LiftMouth(part.part)}:ShipForgeDrives.Mouths(part.part,ShipParts.Chambers(part));
                foreach(var m in mouths){
                    if(found.Count>=MaxExhausts)return found;
                    var at=V(part.cell)*ShipBlueprint.CellSize+V(GridTurn.Right(part.turn))*(part.mirror?-m.x:m.x)+V(GridTurn.Up(part.turn))*m.y+V(GridTurn.Forward(part.turn))*m.z;
                    var dir=V(GridTurn.Apply(part.turn,part.mirror,ShipParts.Find(part.part).exhaust));
                    // How well a push here turns the ship, about each axis.
                    found.Add(new Exhaust{at=at,dir=dir,radius=m.w,fuel=fuel,lift=lift,part=part.id,light=-1,lever=Vector3.ClampMagnitude(Vector3.Cross(at,-dir)/(reach*.35f),1)});
                }
            }
            return found;
        }

        internal void BuildExhaust(Transform root,ShipGrid grid)
        {
            ArmyLifetime.Destroy(exhaustMesh);exhaustMesh=null;exhaustRenderer=null;exhausts.Clear();exhaustLights.Clear();
            var shader=Resources.Load<Shader>("MassiveArmy/ShipArt/ShipExhaust");if(shader==null)return;
            exhausts.AddRange(Exhausts(grid));if(exhausts.Count==0)return;
            if(exhaustMaterial==null)exhaustMaterial=new Material(shader){name="Ship exhaust"};
            exhaustMesh=ExhaustMesh(exhausts);
            var go=new GameObject("Ship exhaust");go.transform.SetParent(root,false);go.transform.localPosition=new Vector3(0,(float)ShipDeck.OriginY,0);
            go.AddComponent<MeshFilter>().sharedMesh=exhaustMesh;var renderer=go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial=exhaustMaterial;renderer.shadowCastingMode=ShadowCastingMode.Off;renderer.receiveShadows=false;renderer.enabled=false;exhaustRenderer=renderer;
            // Neighbouring drives share a light; four at most, however many engines there are.
            for(int i=0;i<exhausts.Count;i++){
                var e=exhausts[i];if(e.fuel==0)continue;
                int best=-1;float near=float.MaxValue;
                for(int k=0;k<exhaustLights.Count;k++){var l=exhaustLights[k];float gap=(l.at-e.at).magnitude+(l.dir==e.dir&&l.fuel==e.fuel?0:1000);if(gap<near){near=gap;best=k;}}
                if(near>=1000&&exhaustLights.Count>=4)continue;
                if(best<0||near>6&&exhaustLights.Count<4){best=exhaustLights.Count;exhaustLights.Add(new ExhaustLight{at=e.at,dir=e.dir,fuel=e.fuel});}
                var light=exhaustLights[best];float w=e.radius*e.radius;
                light.at=(light.at*light.weight+e.at*w)/(light.weight+w);light.weight+=w;e.light=best;exhausts[i]=e;
            }
            foreach(var light in exhaustLights){
                var lamp=new GameObject("Exhaust light");lamp.transform.SetParent(go.transform,false);
                float size=Mathf.Sqrt(light.weight);lamp.transform.localPosition=light.at+light.dir*(size*1.2f+.5f);
                lamp.transform.localRotation=Quaternion.LookRotation(light.dir,Mathf.Abs(light.dir.y)>.9f?Vector3.forward:Vector3.up);
                // A spot facing astern: it lights the ground and whatever is behind, never the cabin through the hull.
                var l=lamp.AddComponent<Light>();l.type=LightType.Spot;lamp.AddComponent<HDAdditionalLightData>();l.spotAngle=165;l.innerSpotAngle=70;
                l.color=ExhaustColour(light.fuel);l.lightUnit=LightUnit.Candela;l.range=60+size*35;l.shadows=LightShadows.None;l.enabled=false;light.lamp=l;
            }
            lightSums=new float[exhaustLights.Count];
        }
        static Color ExhaustColour(int fuel)=>fuel==1?new Color(1,.56f,.22f):fuel==2?new Color(.38f,.56f,1):fuel==3?new Color(.74f,.50f,1):new Color(.7f,.85f,1);

        const int DrumSides=12,Segments=4;
        static readonly int[] Particles={0,64,48,90};
        static Mesh ExhaustMesh(List<Exhaust> list)
        {
            var at=new List<Vector3>();var dir=new List<Vector3>();var what=new List<Vector4>();var where=new List<Vector4>();var index=new List<int>();
            for(int n=0;n<list.Count;n++){
                var e=list[n];int first=at.Count;
                void Add(float x,float y,float z,float w,int kind){at.Add(e.at);dir.Add(e.dir);what.Add(new Vector4(e.radius,e.fuel,n,kind));where.Add(new Vector4(x,y,z,w));}
                // A tapered drum round the plume; the shader sets its length and flare.
                for(int s=0;s<=Segments;s++)for(int k=0;k<DrumSides;k++){float a=k*Mathf.PI*2/DrumSides;Add(Mathf.Cos(a),Mathf.Sin(a),s/(float)Segments,1,0);}
                int near=at.Count;Add(0,0,0,0,0);int far=at.Count;Add(0,0,1,0,0);
                // Same axes as the shader, so the winding can be settled here.
                var u=Vector3.Cross(e.dir,Mathf.Abs(e.dir.y)>.9f?Vector3.right:Vector3.up).normalized;var v=Vector3.Cross(e.dir,u);
                Vector3 Point(int i)=>u*(where[i].x*where[i].w)+v*(where[i].y*where[i].w)+e.dir*(where[i].z*4);
                void Face(int a,int b,int c){
                    Vector3 pa=Point(a),pb=Point(b),pc=Point(c);bool good=Vector3.Dot(Vector3.Cross(pb-pa,pc-pa),(pa+pb+pc)/3-e.dir*2)>0;
                    index.Add(a);index.Add(good?b:c);index.Add(good?c:b);
                }
                for(int k=0;k<DrumSides;k++){
                    int next=(k+1)%DrumSides;
                    for(int s=0;s<Segments;s++){int p=first+s*DrumSides;Face(p+k,p+next,p+DrumSides+k);Face(p+next,p+DrumSides+next,p+DrumSides+k);}
                    Face(near,first+k,first+next);int last=first+Segments*DrumSides;Face(far,last+k,last+next);
                }
                int count=Particles[e.fuel];
                for(int p=0;p<count;p++){
                    int q=at.Count;float seed=(p+.5f)/count;
                    Add(-1,-1,seed,n*.137f%1,1);Add(1,-1,seed,n*.137f%1,1);Add(1,1,seed,n*.137f%1,1);Add(-1,1,seed,n*.137f%1,1);
                    index.Add(q);index.Add(q+1);index.Add(q+2);index.Add(q);index.Add(q+2);index.Add(q+3);
                }
            }
            var mesh=new Mesh{name="Ship exhaust",indexFormat=IndexFormat.UInt32};
            mesh.SetVertices(at);mesh.SetNormals(dir);mesh.SetUVs(0,what);mesh.SetUVs(1,where);mesh.SetTriangles(index,0);
            mesh.RecalculateBounds();var bounds=mesh.bounds;bounds.Expand(180);mesh.bounds=bounds;return mesh;
        }

        /// <summary>Output wanted from one nozzle: engines push along their axis, jets push and turn.</summary>
        internal static float ExhaustDemand(in Exhaust e,Vector3 move,Vector3 turn)
        {
            float push=Mathf.Max(0,Vector3.Dot(move,-e.dir));
            if(e.fuel!=0)return Mathf.Clamp01(push);
            float twist=Mathf.Max(0,Vector3.Dot(e.lever,turn));
            return Mathf.Clamp01(push+twist)<.06f?0:Mathf.Clamp01(push+twist);
        }

        /// <summary>Settles every nozzle towards what the flight asks of it and returns the brightest engine.</summary>
        float PresentExhaust(float seconds)
        {
            bool flying=!Landed&&!Docked,dead=FoldOutage;
            if(assembly==null||!assembly.Grid||exhaustRenderer==null)return !flying||EnginePower<=0?0:Mathf.Max(.15f,Throttle);
            var power=assembly.Deck.power;exhaustClock+=seconds;float brightest=0;bool any=false;
            Array.Clear(lightSums,0,lightSums.Length);
            for(int i=0;i<exhausts.Count;i++){
                var e=exhausts[i];float wanted=0;
                if(flying&&!dead&&power.powered.Contains(e.part)){wanted=ExhaustDemand(e,burnMove,burnTurn);if(e.fuel!=0&&!e.lift)wanted=Mathf.Max(.08f,wanted);}
                // Turbines spool; ion grids and jets answer at once.
                float rate=e.lift?3.5f:e.fuel==0?wanted>e.level?14:7:e.fuel==1?wanted>e.level?1.6f:2.2f:e.fuel==2?4:1.1f;
                e.level=Mathf.MoveTowards(e.level,wanted,seconds*rate);exhausts[i]=e;
                exhaustLevels[i>>2][i&3]=e.level;any|=e.level>.004f;
                if(e.fuel!=0){if(!e.lift)brightest=Mathf.Max(brightest,e.level);if(e.light>=0)lightSums[e.light]+=e.level*e.radius*e.radius;}
            }
            if(exhaustRenderer.enabled!=any)exhaustRenderer.enabled=any;
            for(int k=0;k<4;k++){
                plumeColours[k]=Vector4.zero;if(k>=exhaustLights.Count)continue;
                var light=exhaustLights[k];float level=lightSums[k]/Mathf.Max(.01f,light.weight);bool on=level>.02f;
                if(light.lamp!=null){
                    if(light.lamp.enabled!=on)light.lamp.enabled=on;
                    float flicker=light.fuel==1?1+.10f*(Mathf.PerlinNoise(exhaustClock*13,k*7.3f)-.5f)*2:1;float size=Mathf.Sqrt(light.weight);
                    float output=(level*level*.6f+Mathf.SmoothStep(0,1,(level-.7f)/.3f)*.4f)*flicker;
                    if(on)light.lamp.intensity=output*Mathf.Min(6,light.weight)*(light.fuel==2?500000:1400000);
                    if(on){
                        var place=light.at+light.dir*(size*1.4f);plumePlaces[k]=new Vector4(place.x,place.y,place.z,3+size*5);
                        var c=ExhaustColour(light.fuel);float strength=output*(light.fuel==2?2.2f:4);plumeColours[k]=new Vector4(c.r*strength,c.g*strength,c.b*strength,0);
                    }
                }
            }
            hullMaterial.SetVectorArray(PlumeId,plumePlaces);hullMaterial.SetVectorArray(PlumeLightId,plumeColours);
            if(any){exhaustMaterial.SetVectorArray(LevelsId,exhaustLevels);exhaustMaterial.SetFloat(ClockId,exhaustClock);exhaustMaterial.SetFloat(AirId,ExhaustAir());}
            return brightest;
        }
        /// <summary>Air round the ship, 1 at the surface: it squeezes a rocket plume and lights its shock diamonds.</summary>
        float ExhaustAir()
        {
            if(reviewAir.HasValue)return reviewAir.Value;
            var body=SimulationDefinition;if(body==null||!body.hasAtmosphere||body.surfacePressure<=0)return 0;
            double height=Math.Max(0,pose.position.Magnitude-body.radius),ceiling=body.AtmosphereCeiling;
            return height>=ceiling?0:Mathf.Clamp01(body.surfacePressure)*Mathf.Exp(-(float)(height/Math.Max(1,ceiling*.2)));
        }
        void DisposeExhaust(){ArmyLifetime.Destroy(exhaustMesh);ArmyLifetime.Destroy(exhaustMaterial);exhaustMesh=null;exhaustMaterial=null;exhaustRenderer=null;exhausts.Clear();exhaustLights.Clear();}
        internal void ReviewBurn(Vector3 move,Vector3 turn,float air){reviewAir=air;Landed=false;burnMove=move;burnTurn=turn;for(int i=0;i<120;i++)driveGlow=PresentExhaust(.05f);hullMaterial.SetFloat("_DriveGlow",driveGlow);}
    }
}
