using System;
using UnityEngine;
namespace MassiveArmy.Planetary {
    public struct OrbitHoldForecast {
        public bool enabled;public int node;public double radius,acceleration;public Vector3 heading,right;public Double3 planeNormal;
    }
    public sealed partial class PlanetSpacecraft {
        public bool OrbitalVelocityHoldEnabled {get;private set;}
        public double OrbitalVelocityHoldRadius {get;private set;}
        int orbitHoldNode=-1;bool orbitHoldBoost;double orbitHoldBodyRadius;Double3 orbitHoldNormal;
        public bool OrbitalVelocityAssistActive {get;private set;}
        public string OrbitalVelocityAssistStatus {get;private set;}="";
        public double OrbitalVelocityTargetSpeed {get;private set;}
        public const double OrbitalVelocityAssistAcceleration=40;
        public const double OrbitalVelocityAssistBoostAcceleration=160;
        internal static double MinimumOrbitHoldAltitude(PlanetDefinition body)=>Math.Max(body.ReliefBound+20,body.hasAtmosphere?Math.Min(body.AtmosphereCeiling,30000):0);
        public void ToggleOrbitalVelocityHold(){
            if(OrbitalVelocityHoldEnabled){StopOrbitalVelocityHold();return;}
            if(CruiseActive){OrbitalVelocityAssistStatus="Release warp before enabling orbit hold";return;}
            if(!OrbitReference(out var radial,out var velocity,out double bodyRadius,out double mu,out _))return;
            BeginOrbitHold(radial,velocity,bodyRadius,mu,instrumentPlanet);
        }
        void BeginOrbitHold(Double3 radial,Double3 velocity,double bodyRadius,double mu,int node){
            var tangent=CircularVelocityTarget(radial,velocity,pose.rotation*Vector3.forward,pose.rotation*Vector3.right,mu);orbitHoldNormal=Double3.Cross(radial,tangent);orbitHoldNormal*=1/Math.Max(1e-12,orbitHoldNormal.Magnitude);
            OrbitalVelocityHoldRadius=radial.Magnitude;orbitHoldBodyRadius=bodyRadius;orbitHoldNode=node;if(node>=0)instrumentPlanet=node;OrbitalVelocityHoldEnabled=true;
            SetFlightAssistance(false);nextOrbitRefresh=0;galaxyPrediction?.Invalidate();
        }
        /// <summary>Holding an orbit round a star, or round the balance point of a pair of them.</summary>
        internal bool HoldingStar{get{
            var model=FlightGalaxy;if(!OrbitalVelocityHoldEnabled||model==null||orbitHoldNode<0||orbitHoldNode>=model.Nodes.Length)return false;
            var kind=model.Nodes[orbitHoldNode].kind;return kind==CelestialKind.Star||kind==CelestialKind.Barycentre;
        }}
        /// <summary>Keeps a held orbit when the ship passes to another planet's frame. Bodies keep their places in the catalogue.</summary>
        internal void CopyOrbitHoldFrom(PlanetSpacecraft other){
            if(!other.OrbitalVelocityHoldEnabled)return;
            SetFlightAssistance(false);
            OrbitalVelocityHoldEnabled=true;OrbitalVelocityHoldRadius=other.OrbitalVelocityHoldRadius;orbitHoldBodyRadius=other.orbitHoldBodyRadius;orbitHoldNode=other.orbitHoldNode;orbitHoldNormal=other.orbitHoldNormal;orbitHoldBoost=other.orbitHoldBoost;
            if(orbitHoldNode>=0)instrumentPlanet=orbitHoldNode;nextInstrumentReference=0;nextOrbitRefresh=0;galaxyPrediction?.Invalidate();
        }
        void StopOrbitalVelocityHold(){if(!OrbitalVelocityHoldEnabled)return;OrbitalVelocityHoldEnabled=false;OrbitalVelocityAssistActive=false;OrbitalVelocityHoldRadius=0;nextOrbitRefresh=0;galaxyPrediction?.Invalidate();}
        internal OrbitHoldForecast OrbitHoldPrediction=>new OrbitHoldForecast{enabled=OrbitalVelocityHoldEnabled&&OrbitalVelocityAssistActive,node=orbitHoldNode,radius=OrbitalVelocityHoldRadius,acceleration=(orbitHoldBoost?OrbitalVelocityAssistBoostAcceleration:OrbitalVelocityAssistAcceleration)*ShipThrustScale,heading=pose.rotation*Vector3.forward,right=pose.rotation*Vector3.right,planeNormal=orbitHoldNormal};
        // Planet-relative circular velocity: preserve the current orbital plane and
        // direction, removing radial motion. From rest/radial flight use hull heading.
        internal static Double3 CircularVelocityTarget(Double3 radial,Double3 velocity,Vector3 heading,Vector3 right,double mu){
            double radius=radial.Magnitude;if(radius<=0||mu<=0)return new Double3();
            var up=radial*(1/radius);var tangent=velocity-up*CruiseDot(velocity,up);
            if(tangent.Magnitude<.1){tangent=new Double3(heading)-up*CruiseDot(new Double3(heading),up);if(tangent.Magnitude<.1)tangent=new Double3(right)-up*CruiseDot(new Double3(right),up);}
            return tangent*(Math.Sqrt(mu/radius)/Math.Max(1e-12,tangent.Magnitude));
        }
        internal static Double3 OrbitHoldTarget(Double3 radial,Double3 velocity,Vector3 heading,Vector3 right,double mu,double heldRadius,Double3 planeNormal=default){
            var target=CircularVelocityTarget(radial,velocity,heading,right,mu);
            if(planeNormal.Magnitude>.5){var tangent=Double3.Cross(planeNormal,radial);target=tangent*(Math.Sqrt(mu/radial.Magnitude)/Math.Max(1e-12,tangent.Magnitude));target-=planeNormal*Math.Max(-100,Math.Min(100,CruiseDot(radial,planeNormal)*.1));}
            if(heldRadius>0){double r=radial.Magnitude;double climb=Math.Max(-100,Math.Min(100,(heldRadius-r)*.1));target+=radial*(climb/Math.Max(1,r));}
            return target;
        }
        internal static Double3 OrbitVelocityImpulse(Double3 radial,Double3 target,Double3 velocity,double acceleration,double dt){
            var error=target-velocity;
            double budget=acceleration*dt;
            double length=error.Magnitude;
            if(length<=budget)return error;

            // During acquisition the orbital speed deficit can be many km/s.
            // Spend thrust on radial control first so the ship can arrest a fall.
            var up=radial*(1/radial.Magnitude);
            double radialError=CruiseDot(error,up);
            double radialImpulse=Math.Max(-budget,Math.Min(budget,radialError));
            double remaining=Math.Sqrt(Math.Max(0,budget*budget-radialImpulse*radialImpulse));
            var lateralError=error-up*radialError;
            return up*radialImpulse+lateralError*Math.Min(1,remaining/Math.Max(1e-12,lateralError.Magnitude));
        }
        bool OrbitReference(out Double3 radial,out Double3 relativeVelocity,out double radius,out double mu,out string name){
            radial=relativeVelocity=new Double3();radius=mu=0;name="";
            if(Landed||Docked||Docking||AutoFlightActive){OrbitalVelocityAssistStatus="Unavailable while landed, docking or in automatic flight";return false;}
            FlightReference(out radial,out relativeVelocity,out radius,out name);
            bool hole=false;var body=SimulationDefinition;mu=body.gravitationalParameter;var model=FlightGalaxy;var bodies=simulationOnly?simulationBodies:world?.SystemRuntime?.Bodies;
            if(model!=null&&instrumentPlanet>=0){var node=model.Nodes[instrumentPlanet];mu=node.EffectiveMu(radial.Magnitude);hole=node.Visitable;if(node.planet>=0&&bodies!=null&&node.planet<bodies.Length)body=bodies[node.planet];}
            double altitude=radial.Magnitude-radius;
            if(HoldingStar){if(altitude>radius*.15&&mu>0)return true;OrbitalVelocityAssistStatus="Too close to "+name;return false;}
            // Acquisition can briefly lose altitude while building tangential speed.
            // Keep an engaged hold running down to terrain clearance so crossing
            // the engagement altitude by centimetres does not switch it off.
            double minimum=OrbitalVelocityHoldEnabled?Math.Max(body.ReliefBound+20,0):MinimumOrbitHoldAltitude(body);
            // Below the last stable orbit there is nothing to hold.
            if(hole)minimum=radius*(BlackHole.LastOrbit-1);
            if(altitude<minimum||radial.Magnitude>radius*(hole?60:21)||mu<=0){OrbitalVelocityAssistStatus=altitude<minimum?$"Climb to {Distance(minimum)} around {name}":"Move into planetary orbital range";return false;}return true;
        }
        void ApplyOrbitalVelocityAssist(float dt,bool boost,ref Vector3 thrust){
            EndCruise();if(!OrbitReference(out var radial,out var relativeVelocity,out _,out double mu,out string name)){StopOrbitalVelocityHold();return;}
            if(OrbitalVelocityHoldEnabled&&instrumentPlanet!=orbitHoldNode){StopOrbitalVelocityHold();OrbitalVelocityAssistStatus="Orbit reference changed · press N to acquire this planet";return;}
            var target=OrbitHoldTarget(radial,relativeVelocity,pose.rotation*Vector3.forward,pose.rotation*Vector3.right,mu,OrbitalVelocityHoldEnabled?OrbitalVelocityHoldRadius:0,OrbitalVelocityHoldEnabled?orbitHoldNormal:default);
            var error=target-relativeVelocity;double remaining=error.Magnitude;
            if(FlightAssistEnabled)SetFlightAssistance(false);
            // Ordinary bounded thruster impulse; no teleport or instantaneous speed set.
            double acceleration=(simulationOnly?(boost?simulationLimits.boostAcceleration:simulationLimits.acceleration):(boost?OrbitalVelocityAssistBoostAcceleration:OrbitalVelocityAssistAcceleration))*ShipThrustScale;
            pose.linearVelocity+=OrbitVelocityImpulse(radial,target,relativeVelocity,acceleration,dt);orbitHoldBoost=boost;
            thrust=Vector3.zero;OrbitalVelocityAssistActive=true;OrbitalVelocityTargetSpeed=target.Magnitude;
            bool acquiring=OrbitalVelocityHoldEnabled&&(remaining>5||Math.Abs(radial.Magnitude-OrbitalVelocityHoldRadius)>15);
            string phase=OrbitalVelocityHoldEnabled?(acquiring?"ACQUIRING · ":"HOLDING · "):"";
            OrbitalVelocityAssistStatus=$"{name} · {phase}{(boost?"BOOST · ":"")}target {FormatFlightSpeed(OrbitalVelocityTargetSpeed)} · Δv {FormatFlightSpeed(remaining)}"+(OrbitalVelocityHoldEnabled?$"\nHOLD ALT {Distance(OrbitalVelocityHoldRadius-orbitHoldBodyRadius)}":"");
        }
    }
}
