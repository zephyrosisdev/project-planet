using System;
using MassiveArmy.Industrial;
using UnityEngine;
using UnityEngine.InputSystem;

namespace MassiveArmy.Planetary
{
    /// <summary>The cinematic view: from the pilot seat, F5 cuts between cameras around the ship while the
    /// controls keep flying it. Only the picture changes; nothing here reaches the simulation.</summary>
    internal static class ShipCinema
    {
        internal const Key Toggle=Key.F5;
        internal enum Shot{Quarter,Chase,FlyBy,Engines,Flank,Bow,Above,Low,Far}
        internal const int Shots=9;
        internal static bool On{get;private set;}
        internal static float OnFor=>On?Time.unscaledTime-since:0;
        internal static string Hint=>Toggle+" COCKPIT VIEW  ·  LEFT / RIGHT ARROW CHANGE SHOT";
        static float since,clock,lens;static int shot,frame=-1;static float side=1;static bool stale;static Quaternion steady;
        static ShipBlueprint measured;static int measuredParts;static Bounds box;static Camera filming;
        static readonly System.Random dice=new System.Random();

        /// <summary>Reads the keys. Call each frame with whether the player sits at the controls and may use them.</summary>
        internal static void Tick(bool seated,bool may)
        {
            if(!seated){Off();return;}
            var keys=Keyboard.current;if(!may||keys==null)return;
            var bound=Networking.SurvivalNetworkSession.Bindings;
            if(bound.pushToTalk!=Toggle&&bound.pilotAssist!=Toggle&&keys[Toggle].wasPressedThisFrame)
            {
                if(On){Off();return;}
                Begin(Shot.Quarter);return;
            }
            if(!On)return;
            if(keys.rightArrowKey.wasPressedThisFrame)Cut((Shot)((shot+1)%Shots));
            else if(keys.leftArrowKey.wasPressedThisFrame)Cut((Shot)((shot+Shots-1)%Shots));
        }
        internal static void Begin(Shot first){On=stale=true;since=Time.unscaledTime;Cut(first);}
        internal static void Off()
        {
            if(filming!=null&&lens>0)filming.fieldOfView=lens;
            On=false;filming=null;lens=0;
        }
        static void Cut(Shot to){shot=(int)to;clock=0;side=dice.Next(2)==0?-1:1;}

        static float Seconds(Shot s)=>s==Shot.Far||s==Shot.Quarter?9:s==Shot.FlyBy?7:6.5f;
        internal static bool Fits(Shot s,bool landed)=>!landed||s!=Shot.FlyBy&&s!=Shot.Chase;
        /// <summary>Bolted to the hull. The others turn after the ship with a little lag, so a roll can be seen.</summary>
        static bool Mounted(Shot s)=>s==Shot.Engines||s==Shot.Flank;

        internal static Bounds Measure(ShipAssembly ship)
        {
            if(ship==null||!ship.Grid)return new Bounds(Vector3.zero,new Vector3(24,12,48));
            if(ship.blueprint==measured&&ship.blueprint.parts.Count==measuredParts)return box;
            bool first=true;float cell=(float)ShipBlueprint.CellSize;
            foreach(var part in ship.blueprint.parts)
            {
                if(ShipParts.Find(part.part)==null)continue;
                foreach(var c in ShipGrid.Cells(part))
                {
                    var one=new Bounds(new Vector3(c.x,c.y,c.z)*cell,Vector3.one*cell);
                    if(first){box=one;first=false;}else box.Encapsulate(one);
                }
            }
            measured=ship.blueprint;measuredParts=ship.blueprint.parts.Count;return box;
        }

        /// <summary>Where a camera stands and looks in ship axes, <paramref name="u"/> of the way through its shot.</summary>
        internal static void Pose(Shot s,float u,float side,Bounds ship,out Vector3 eye,out Vector3 target,out float fov)
        {
            var c=ship.center;var e=ship.extents;float r=e.magnitude;target=c;fov=40;
            // Degrees round from the bow and up from the deck, at the distance that frames the whole ship.
            Vector3 Around(float round,float up,float lens,float room)
            {
                float a=round*Mathf.Deg2Rad,b=up*Mathf.Deg2Rad;
                return c+new Vector3(Mathf.Sin(a)*Mathf.Cos(b),Mathf.Sin(b),Mathf.Cos(a)*Mathf.Cos(b))*(r*room/Mathf.Tan(lens*.5f*Mathf.Deg2Rad));
            }
            switch(s)
            {
                case Shot.Quarter:fov=38;eye=Around(Mathf.Lerp(28,68,u),13,fov,.72f);target=c-new Vector3(0,e.y*.3f,0);break;
                case Shot.Chase:fov=52;eye=c+new Vector3(e.x*.35f,e.y*.7f+r*.12f,-e.z-r*Mathf.Lerp(1.1f,.75f,u));target=c+new Vector3(0,-e.y*.1f,-e.z*.4f);break;
                case Shot.FlyBy:fov=46;eye=c+new Vector3(e.x+r*.45f,-e.y*.2f,r*Mathf.Lerp(2.6f,-2.4f,u));target=c-new Vector3(0,e.y*.3f,0);break;
                case Shot.Engines:fov=56;eye=c+new Vector3(e.x*.8f+3,e.y*.35f,-e.z-r*Mathf.Lerp(.42f,.55f,u));target=c+new Vector3(0,0,-e.z*.75f);break;
                case Shot.Flank:fov=60;eye=c+new Vector3(e.x+4,e.y*.45f+1,-e.z*Mathf.Lerp(.75f,.5f,u));target=c+new Vector3(e.x*.15f,0,e.z);break;
                case Shot.Bow:fov=42;eye=c+new Vector3(e.x*.6f+2,e.y*.1f,e.z+r*Mathf.Lerp(.35f,.7f,u));target=c+new Vector3(0,0,e.z*.4f);break;
                case Shot.Above:fov=42;eye=Around(Mathf.Lerp(150,115,u),52,fov,.74f);target=c-new Vector3(0,e.y*.3f,0);break;
                case Shot.Low:fov=54;eye=c+new Vector3(e.x+r*.45f,-e.y-r*.3f,Mathf.Lerp(e.z+r*.35f,e.z*.35f,u));target=c+new Vector3(0,e.y*.1f,0);break;
                default:fov=16;eye=Around(Mathf.Lerp(78,96,u),5,fov,.68f);target=c-new Vector3(0,e.y*.2f,0);break;
            }
            eye.x=c.x+(eye.x-c.x)*side;target.x=c.x+(target.x-c.x)*side;
        }

        /// <summary>Replaces the pilot's eye with the current camera. Positions are from the centre of the body.
        /// Call before the origin moves, so the colliders tested still stand where they were drawn.</summary>
        internal static bool Film(ShipAssembly assembly,Double3 ship,Quaternion rotation,bool landed,PlanetSurface surface,FloatingOrigin origin,Camera camera,ref Double3 eye,ref Quaternion view)
        {
            if(!On)return false;
            if(filming!=camera){if(filming!=null&&lens>0)filming.fieldOfView=lens;filming=camera;lens=camera.fieldOfView;}
            var bounds=Measure(assembly);
            if(stale||Quaternion.Angle(steady,rotation)>70){steady=rotation;stale=false;}
            if(frame!=Time.frameCount)
            {
                frame=Time.frameCount;float dt=Mathf.Min(Time.unscaledDeltaTime,.1f);clock+=dt;
                steady=Quaternion.Slerp(steady,rotation,1-Mathf.Exp(-2.2f*dt));
                if(clock>=Seconds((Shot)shot))Next(landed);
            }
            // Skip cameras with a hill or a building in the way. If every one is blocked, keep the last.
            for(int tries=0;tries<Shots*2;tries++)
            {
                bool fits=Fits((Shot)shot,landed);
                Place(bounds,ship,rotation,surface,out eye,out var target,out float fov);
                if(fits&&Clear(bounds,ship,rotation,surface,origin,eye)||tries==Shots*2-1)
                {
                    var up=Mounted((Shot)shot)?rotation*Vector3.up:steady*Vector3.up;
                    view=Quaternion.LookRotation((target-eye).Float.normalized,up);
                    // A held camera is never quite still.
                    float t=Time.unscaledTime*.35f,shake=fov*.009f;
                    view*=Quaternion.Euler((Mathf.PerlinNoise(t,3)-.5f)*shake,(Mathf.PerlinNoise(7,t)-.5f)*shake,(Mathf.PerlinNoise(t,11)-.5f)*shake*.6f);
                    camera.fieldOfView=fov;return true;
                }
                Next(landed);
            }
            return false;
        }
        static void Next(bool landed)
        {
            int to;do to=dice.Next(Shots);while(to==shot||!Fits((Shot)to,landed));Cut((Shot)to);
        }
        static void Place(Bounds bounds,Double3 ship,Quaternion rotation,PlanetSurface surface,out Double3 eye,out Double3 target,out float fov)
        {
            var s=(Shot)shot;Pose(s,Mathf.Clamp01(clock/Seconds(s)),side,bounds,out var from,out var to,out fov);
            var turn=Mounted(s)?rotation:steady;
            // Everything swings about the middle of the ship, which stays in the frame.
            var middle=ship+Double3.Rotate(rotation,new Double3(bounds.center));
            eye=middle+Double3.Rotate(turn,new Double3(from-bounds.center));target=middle+Double3.Rotate(turn,new Double3(to-bounds.center));
            double height=eye.Magnitude,floor=Ground(surface,eye)+1.7;
            if(height>1&&height<floor)eye=eye*(floor/height);
        }
        static double Ground(PlanetSurface surface,Double3 at)=>surface.Definition.radius+Math.Max(surface.SampleHeight(at.Float.normalized),surface.Definition.oceanHeight);
        static bool Clear(Bounds bounds,Double3 ship,Quaternion rotation,PlanetSurface surface,FloatingOrigin origin,Double3 eye)
        {
            var middle=ship+Double3.Rotate(rotation,new Double3(bounds.center));var way=middle-eye;double length=way.Magnitude;
            float reach=bounds.extents.magnitude;if(length<=reach)return true;
            if(middle.Magnitude-Ground(surface,middle)<length+2000)
                for(int i=1;i<6;i++){var at=eye+way*((length-reach)/length*i/6);if(at.Magnitude<Ground(surface,at)+.5)return false;}
            var start=origin.RenderPosition(surface.Definition.position.Add(eye));
            return !Physics.Raycast(start,way.Float.normalized,(float)length-reach,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore);
        }
    }
}
