using System;
using UnityEngine;
namespace MassiveArmy.Planetary
{
    public sealed partial class PlanetSpacecraft
    {
        public const double CruiseSpeed=100000000;
        public static string CruiseSpeedReadout=>FormatFlightSpeed(CruiseSpeed);
        public string SpeedReadout=>FormatFlightSpeed(pose.linearVelocity.Magnitude);
        internal static string FormatFlightSpeed(double metresPerSecond)=>Math.Abs(metresPerSecond)>=1000?$"{metresPerSecond/1000:#,##0.##} km/s":$"{metresPerSecond:0.0} m/s";
        public bool CruiseActive {get;private set;}
        Double3 cruiseReturnVelocity;bool cruiseInhibited;
        internal bool CruiseInhibited=>cruiseInhibited;
        internal void MatchWarpArrivalFrame(Double3 velocity){EndCruise(false);pose.linearVelocity+=velocity;shipFrame.Pose=pose;cruiseInhibited=true;}
        internal Double3 NormalFlightVelocity=>CruiseActive?cruiseReturnVelocity:pose.linearVelocity;
        static double CruiseDot(Double3 a,Double3 b)=>a.x*b.x+a.y*b.y+a.z*b.z;
        internal static bool CruiseSphereEntry(Double3 from,Double3 direction,double length,double radius,out double entry){double along=-CruiseDot(from,direction);var side=from+direction*along;double disc=radius*radius-CruiseDot(side,side);entry=disc>=0?along-Math.Sqrt(disc):double.PositiveInfinity;return entry>=0&&entry<=length;}
        double CruiseBoundary=>SimulationDefinition.radius+Math.Max(SimulationDefinition.ReliefBound+6000,SimulationDefinition.hasAtmosphere?SimulationDefinition.AtmosphereCeiling:0);
        internal bool CruiseAvailable=>!cruiseInhibited&&!Landed&&!Docked&&!Docking&&!AutoFlightActive&&(CruiseActive?WarpFault==null:WarpReady)&&pose.position.Magnitude>CruiseBoundary+2;
        // Warp is swept analytically, so its travel time need not use the normal
        // physics step cap. At 10 FPS a 50 ms cap would halve actual travel speed.
        internal float FlightStepDuration(float elapsed,bool cruise,bool brake)=>cruise&&!brake&&CruiseAvailable?elapsed:VehicleMotor.LocalStepDuration(elapsed);
        /// <summary>Nearer than this, a warp would be over in a single step: a jump to the atmosphere, not a flight.</summary>
        internal const double WarpClearance=5000000;
        /// <summary>Whether a planet, moon or star lies close ahead of the nose. Warp will not start towards one.</summary>
        internal bool WarpCourseBlocked{get{
            var from=pose.position;var ahead=Double3.Rotate(pose.rotation,new Double3(0,0,1));
            if(CruiseSphereEntry(from,ahead,WarpClearance,CruiseBoundary,out _))return true;
            if(simulationCelestialSweep!=null)return simulationCelestialSweep(from,from+ahead*WarpClearance,.05f)<1;
            var runtime=world?.SystemRuntime;
            if(runtime!=null)foreach(var body in runtime.Bodies){
                if(body==SimulationDefinition)continue;
                var relative=SimulationDefinition.position.Add(from).RelativeTo(body.position);
                if(CruiseSphereEntry(relative,ahead,WarpClearance,body.radius+Math.Max(body.ReliefBound+6000,body.hasAtmosphere?body.AtmosphereCeiling:0),out _))return true;
            }
            return false;
        }}
        /// <summary>A planet this near is where a warp was going. Warp covers 100,000 km a second, so letting go beside a small one
        /// still leaves the ship many of its radii away.</summary>
        internal static double WarpArrivalReach(double radius)=>Math.Max(radius*30,20000000);
        /// <summary>The speed a ship leaves warp with. Planets move at up to hundreds of kilometres a second, so one that kept its
        /// speed from the world it left would be flung past the one it came to. Beside a planet it is set at rest with that
        /// planet, unless it already moves slowly enough to be in orbit there. All in the frame of the home node.</summary>
        internal static Double3 WarpArrivalVelocity(GalaxyModel galaxy,int home,Double3 position,Double3 velocity){
            if(galaxy==null||home<0)return velocity;
            int beside=-1;double closest=double.MaxValue;
            foreach(int node in galaxy.PlanetNodes){
                double distance=(position+galaxy.Current[home].position-galaxy.Current[node].position).Magnitude,altitude=distance-galaxy.Nodes[node].radius;
                if(distance<WarpArrivalReach(galaxy.Nodes[node].radius)&&altitude<closest){closest=altitude;beside=node;}
            }
            if(beside<0)return velocity;
            var frame=galaxy.Current[beside].velocity-galaxy.Current[home].velocity;
            double escape=Math.Sqrt(2*galaxy.Nodes[beside].mu/Math.Max(1,closest+galaxy.Nodes[beside].radius));
            // A hop beside the same planet keeps whatever speed the ship had there, short of one brought from another planet.
            return (velocity-frame).Magnitude<=(beside==home?Math.Max(escape,10000):escape)?velocity:frame;
        }
        // Offline, a warp stopped by another planet's edge is matched to it by InterceptArrival instead.
        void EndCruise(bool match=true){if(!CruiseActive)return;pose.linearVelocity=match?WarpArrivalVelocity(FlightGalaxy,FlightGalaxy?.NodeFor(SimulationDefinition)??-1,pose.position,cruiseReturnVelocity):cruiseReturnVelocity;CruiseActive=false;shipFrame.Pose=pose;nextOrbitRefresh=0;nextArcRefresh=0;}
        bool IntegrateCruise(float dt,Vector3 turn){
            // Transit is a held speed override, not permanent orbital acceleration.
            // A conservative sphere prevents a long step cutting through the atmosphere
            // or terrain. Existing station hull sweeps still protect orbital structures.
            double boundary=CruiseBoundary;
            if(pose.position.Magnitude<=boundary+2)return false;
            // Inhibited until the key is released, so turning away with it held cannot fling the ship off.
            if(!CruiseActive&&WarpCourseBlocked){cruiseInhibited=true;return false;}
            if(!CruiseActive){cruiseReturnVelocity=pose.linearVelocity;CruiseActive=true;nextOrbitRefresh=0;nextArcRefresh=0;}
            if(RotationLocked){angularVelocity=Vector3.zero;if(!observationRotationLock)pose.rotation=LockedAttitude(pose.position);}
            else {angularVelocity=Vector3.MoveTowards(angularVelocity,turn*35,(FlightAssistEnabled?90:70)*dt);pose.rotation=(pose.rotation*Quaternion.Euler(angularVelocity*dt)).normalized;}
            var velocity=Double3.Rotate(pose.rotation,new Double3(0,0,simulationOnly?simulationLimits.warpSpeed:CruiseSpeed));var delta=velocity*dt;var from=pose.position;
            double length=delta.Magnitude;var direction=delta*(1/length);double along=-CruiseDot(from,direction);
            var side=from+direction*along;double disc=boundary*boundary-CruiseDot(side,side);
            bool stopped=false;var next=from+delta;
            if(disc>=0){double entry=along-Math.Sqrt(disc);if(entry>=0&&entry<=length){next=from+direction*Math.Max(0,entry-1);stopped=true;}}
            // Sweep all destination atmospheres, including worlds not loaded yet.
            // Point-distance activation alone can miss an entire planet at warp speed.
            int destination=-1;bool startedInside=false;double nearest=(next-from).Magnitude;var runtime=world?.SystemRuntime;
            if(runtime!=null)for(int i=0;i<runtime.Bodies.Length;i++){var body=runtime.Bodies[i];if(body==SimulationDefinition)continue;var relative=SimulationDefinition.position.Add(from).RelativeTo(body.position);double shell=body.radius+Math.Max(body.ReliefBound+6000,body.hasAtmosphere?body.AtmosphereCeiling:0);
                if(relative.Magnitude<=shell+2){nearest=0;destination=i;startedInside=true;break;}
                if(CruiseSphereEntry(relative,direction,nearest,shell,out double entry)){nearest=Math.Max(0,entry-1);destination=i;}}
            if(destination>=0){next=from+direction*nearest;stopped=true;}
            if(simulationCelestialSweep!=null){double fraction=simulationCelestialSweep(from,next,dt);if(fraction<1){next=from+(next-from)*Math.Max(0,fraction);stopped=true;}}
            // A warp field collapses at a black hole's edge, offline and on servers alike.
            if(FlightGalaxy!=null){int home=FlightGalaxy.NodeFor(SimulationDefinition);double reach=(next-from).Magnitude;
                void Collapse(int node,double radii){
                    if(CruiseSphereEntry(FlightGalaxy.Current[home].position+from-FlightGalaxy.Current[node].position,direction,reach,FlightGalaxy.Nodes[node].radius*radii,out double edge)){reach=Math.Max(0,edge-1);next=from+direction*reach;stopped=true;destination=-1;}
                }
                if(home>=0){foreach(int hole in FlightGalaxy.HoleNodes)Collapse(hole,HoleWarpLimit(FlightGalaxy.Nodes[hole],FlightGalaxy.Current[home].position+from-FlightGalaxy.Current[hole].position,direction,reach));foreach(int white in FlightGalaxy.WhiteNodes)Collapse(white,WhiteHole.WarpLimit);foreach(int mouth in FlightGalaxy.MouthNodes)Collapse(mouth,Wormhole.WarpLimit);}
            }
            var intended=next;StationCollision(from,ref next,ref velocity);
            if((next-intended).Magnitude>.001){CruiseActive=false;}
            pose.position=next;pose.linearVelocity=velocity;
            if(RotationLocked)UpdateLockedAttitude();else pose.angularVelocity=pose.rotation*(angularVelocity*Mathf.Deg2Rad);shipFrame.Pose=pose;
            if(stopped){EndCruise(destination<0);cruiseInhibited=true;}if(destination>=0)runtime.InterceptArrival(destination,SimulationDefinition.position.Add(next),!startedInside);return true;
        }
    }
}
