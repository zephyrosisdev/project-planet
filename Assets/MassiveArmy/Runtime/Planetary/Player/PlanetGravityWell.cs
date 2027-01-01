using System;
using MassiveArmy.Industrial;
using UnityEngine;

namespace MassiveArmy.Planetary
{
    /// <summary>A ship near a black hole: when assist gives up, when the ship is lost, and what the pilot is
    /// told. Server, prediction and offline play share all of it.</summary>
    public sealed partial class PlanetSpacecraft
    {
        /// <summary>The hole that has taken this ship, or -1. The world moves the ship and clears it.</summary>
        internal int SwallowedBy {get;private set;}=-1;

        internal bool NearHole(double radii,out CelestialBody hole,out Double3 radial)
        {
            hole=null;radial=default;
#if UNITY_EDITOR
            if(reviewHole!=null){hole=reviewHole;radial=reviewRadial;return radial.Magnitude<=hole.radius*radii;}
#endif
            var galaxy=FlightGalaxy;int home=galaxy?.NodeFor(SimulationDefinition)??-1;
            if(home<0||!galaxy.NearHole(galaxy.Current[home].position+pose.position,galaxy.Current,radii,out int node,out radial))return false;
            hole=galaxy.Nodes[node];return true;
        }

#if UNITY_EDITOR
        // Stands in for a galaxy when the instruments are rendered on their own.
        CelestialBody reviewHole;Double3 reviewRadial;
#endif

        // Assist hides gravity by thrusting against it. Past its strength the ship falls like anything else.
        bool AssistOverwhelmed=>NearHole(60,out var hole,out var radial)
            &&hole.GravityAt(radial.Magnitude)>(simulationOnly?simulationLimits.assistAcceleration:80)*ShipThrustScale;

        void CheckHorizon(Double3 from)
        {
            var galaxy=FlightGalaxy;int home=galaxy?.NodeFor(SimulationDefinition)??-1;if(home<0)return;
            foreach(int node in galaxy.HoleNodes)
            {
                var hole=galaxy.Nodes[node];double loss=BlackHole.LossRadius(hole.mu,hole.radius);
                var centre=galaxy.Current[node].position-galaxy.Current[home].position;
                var a=from-centre;var delta=pose.position-from;double length=delta.Magnitude,entry=0;
                if(a.Magnitude>loss&&(length<1e-9||!CruiseSphereEntry(a,delta*(1/length),length,loss,out entry)))continue;
                if(length>1e-9)pose.position=from+delta*(entry/length);
                if(!Landed&&!Docked&&!Docking&&OnSafePath(hole,pose.position-centre)){BeginPassage(node,pose.position-centre);return;}
                pose.linearVelocity=galaxy.Current[node].velocity-galaxy.Current[home].velocity;
                pose.angularVelocity=angularVelocity=Vector3.zero;
                CancelNavigation("Ship lost to "+hole.name,true);EndCruise();StopOrbitalVelocityHold();
                AutoFlightActive=recallActive=false;SwallowedBy=node;shipFrame.Pose=pose;return;
            }
        }

        /// <summary>The most urgent thing to say to a pilot near a hole, or null.</summary>
        internal string HoleWarning
        {
            get
            {
                if(crossing.active)return crossing.time<PassageInside?"INSIDE THE HOLE · HOLD ON":"THROWN CLEAR · CONTROLS BACK IN "+Mathf.CeilToInt(PassageInside+PassageOut-crossing.time)+" S";
                if(!NearHole(BlackHole.WarpLimit*1.5,out var hole,out var radial))return null;
                double distance=radial.Magnitude,pull=hole.GravityAt(distance),radii=distance/hole.radius;
                double engines=NavigationThrust;
                if(SwallowedBy>=0)return "SHIP LOST TO "+hole.name.ToUpperInvariant();
                if(PassageWarning(hole,radial) is string path)return path;
                if(pull>engines)return "PULL EXCEEDS ENGINES";
                if(radii<BlackHole.LastOrbit)return "NO STABLE ORBIT HERE · CLIMB";
                if(pull>engines*.6)return "CLOSE TO ENGINE LIMIT · CLIMB";
                return radii<BlackHole.WarpLimit?"NO WARP INSIDE 10 RADII":null;
            }
        }

        /// <summary>Sets the ship down after a loss, engines cold.</summary>
        internal void RecoverAt(SpacePose place,bool landed)
        {
            ResetFlightState(place);GearDeployed=true;Landed=landed;warpCharge=0;fold=default;crossing=default;
            if(!landed)SetFlightAssistance(true);
            shipFrame.Pose=pose;
        }

        // The scope that replaces the terrain radar near a hole, seen side on with the spin axis upright. Rings are spaced by the logarithm of distance.
        void WellScope(Panel p,CelestialBody hole,Double3 radial)
        {
            float radius=Mathf.Min(p.width*.34f,p.height*.385f),x=-p.width/2+radius+.03f,y=.014f;
            double distance=radial.Magnitude,far=60;double engines=NavigationThrust,pull=hole.GravityAt(distance);
            float At(double radii)=>radius*Mathf.Clamp01((float)(Math.Log(Math.Max(.5,radii)/.5)/Math.Log(far/.5)));
            // The disc of the hole itself, then the limits a pilot flies by.
            for(int i=1;i<=4;i++)Ring(p,x,y,At(1)*i/4,0,360,At(1)/4,new Color(.002f,.002f,.002f),24);
            Ring(p,x,y,At(1),0,360,.004f,ScreenAmber,32);
            Ring(p,x,y,At(BlackHole.LastOrbit),0,360,.0032f,ScreenRed,36);
            double hold=BlackHole.HoldLimit(hole.mu,hole.radius,engines)/hole.radius;
            if(hold<far)for(int i=0;i<18;i++)Ring(p,x,y,At(hold),i*20,i*20+11,.0032f,ScreenAmber,3);
            Ring(p,x,y,At(BlackHole.WarpLimit),0,360,.0024f,ScreenGreen,36);
            Ring(p,x,y,radius,0,360,.004f,ScreenRule,40);
            // The gas lies flat across it. The safe path is the cone over each pole.
            foreach(int side in new[]{90,270})Stroke(p,Around(x,y,At(3),side),Around(x,y,At(8),side),.006f,new Color(ScreenAmber.r*.7f,ScreenAmber.g*.7f,ScreenAmber.b*.7f));
            bool open=hole.passage>=0&&PassageFault==null,onPath=OnSafePath(hole,radial);var path=open?ScreenGreen:ScreenDim;
            if(hole.passage>=0)foreach(float pole in new[]{0f,180f})foreach(float edge in new[]{-1f,1f})Stroke(p,Around(x,y,At(1),pole+edge*(float)BlackHole.SafeAngle),Around(x,y,radius,pole+edge*(float)BlackHole.SafeAngle),onPath?.0048f:.003f,path);
            var axis=hole.SpinAxis;float above=Vector3.Dot(radial.Float.normalized,axis);
            float bearing=Mathf.Acos(Mathf.Clamp(above,-1,1))*Mathf.Rad2Deg;var outward=Vector3.ProjectOnPlane(radial.Float.normalized,axis).normalized;var ship=Around(x,y,At(distance/hole.radius),bearing);
            Box(p,ship.x,ship.y,.014f,.014f,Ink,.024f);
            var galaxy=FlightGalaxy;var relative=pose.linearVelocity;
            if(galaxy!=null)relative+=galaxy.Current[galaxy.NodeFor(SimulationDefinition)].velocity-galaxy.Current[hole.id].velocity;
            var drift=relative.Float;var heading=new Vector2(Vector3.Dot(drift,outward),Vector3.Dot(drift,axis));
            if(heading.sqrMagnitude>1)Stroke(p,ship,ship+heading.normalized*.03f,.004f,ScreenGreen,.024f);

            float text=x+radius+.028f,top=p.height/2-.024f,end=p.width/2-.008f;
            void Row(float down,string title,string value,Color colour){Label(p,text,top-down,title,.011f,ScreenAmber,-1);Label(p,end,top-down-.024f,value,.0135f,colour,1);}
            Label(p,text,top,Plain(hole.name),.012f,ScreenGreen,-1);
            Row(.036f,"RADII",Number(distance/hole.radius,"0.00"),distance<hole.radius*BlackHole.LastOrbit?ScreenRed:Ink);
            Row(.086f,"PULL/ENG",Number(pull)+"/"+Number(engines),pull>engines?ScreenRed:pull>engines*.6?ScreenAmber:Ink);
            if(hole.passage>=0)Row(.136f,"OFF AXIS",Number(hole.OffAxis(radial),"0")+"/"+Number(BlackHole.SafeAngle,"0"),onPath?ScreenGreen:ScreenAmber);else Row(.136f,"TIDE",Number(BlackHole.Tide(hole.mu,hole.radius,distance),"0.0"),Ink);
            if(onPath)Row(.186f,"LEADS TO",Worldline.Code(Worldline.Leads(hole.OffAxis(radial),above>=0),Worldline.Crossings(TravellerWorldline)+1),new Color(.3f,1.1f,1));
            else Row(.186f,"CLOCK",Number(BlackHole.ClockRate(hole.radius,distance),"0.000"),Ink);
            var warning=HoleWarning;if(warning!=null)Label(p,0,-p.height/2+.014f,Plain(warning),.0125f,onPath?ScreenGreen:pull>engines||distance<hole.radius*BlackHole.LastOrbit?ScreenRed:ScreenAmber);
        }
    }

    public sealed partial class PlanetDevelopment
    {
        /// <summary>Offline: whoever was aboard is dead, and the empty ship is found near the default respawn point.</summary>
        void ResolveSwallowedShip()
        {
            if(spacecraft==null||spacecraft.SwallowedBy<0)return;
            string name=SystemRuntime?.Galaxy?.Nodes[spacecraft.SwallowedBy].name??"a black hole";
            bool aboard=IsPiloting||player.AttachedToShip;
            var focus=rig.FocusDirection;var side=Vector3.Cross(Mathf.Abs(focus.y)>.9f?Vector3.right:Vector3.up,focus).normalized;
            SpacePose place=default;bool found=false;
            for(int i=0;i<200&&!found;i++)
            {
                var up=(focus+Quaternion.AngleAxis(i*137.5f,focus)*side*((240+60*(i/8))/definition.radius)).normalized;
                var ahead=Vector3.Cross(up,side).normalized;float low=float.MaxValue,high=float.MinValue;
                for(int x=-1;x<=1;x++)for(int z=-1;z<=1;z++)
                {
                    var foot=(up+(Vector3.Cross(ahead,up)*(x*26)+ahead*(z*50))/definition.radius).normalized;
                    float height=surface.SampleHeight(foot);low=Mathf.Min(low,height);high=Mathf.Max(high,height);
                }
                if(high-low>5||low<definition.oceanHeight+.2f)continue;
                place=new SpacePose{position=new Double3(up)*(definition.radius+(double)high+8),rotation=Quaternion.LookRotation(ahead,up)};found=true;
            }
            // No level ground: leave it hovering rather than inside a hillside.
            if(!found)place=new SpacePose{position=new Double3(focus)*(definition.radius+Math.Max(surface.SampleHeight(focus),definition.oceanHeight)+1500),rotation=Quaternion.LookRotation(Vector3.Cross(focus,side),focus)};
            spacecraft.RecoverAt(place,found);spacecraft.Rebase();
            if(aboard&&!PlayerStatus.GodMode)PlayerStatus.Health=0;
            SurvivalNotice="Lost to "+name+" · your ship was recovered near your landing point";
        }
    }
}
