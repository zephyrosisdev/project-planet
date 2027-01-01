using System;
using UnityEngine;
namespace MassiveArmy.Planetary
{
    public sealed partial class PlanetSpacecraft
    {
        public bool FlightAssistEnabled {get;private set;}=true;
        const float TerrainAssistAltitude=6000;
        double heldClearance=88;bool wasTerrainFlight;
        public double GroundClearance=>pose.position.Magnitude-SimulationDefinition.radius-Math.Max(surface.SampleHeight(Direction),SimulationDefinition.oceanHeight);
        public void SetFlightAssistance(bool enabled){if(AutoFlightActive)return;if(enabled)StopOrbitalVelocityHold();FlightAssistEnabled=enabled;nextInstrumentReference=0;nextLandingRefresh=0;if(enabled){RotationLocked=false;heldClearance=Math.Max(60,GroundClearance);wasTerrainFlight=GroundClearance<TerrainAssistAltitude;}nextOrbitRefresh=0;}
        void IntegrateAssisted(float dt,Vector3 thrust,Vector3 turn,bool brake,bool boost){
            var p=pose.position;var up=PlanetPrecisionPolicy.Direction(p);
            FlightReference(out var referencePosition,out var referenceVelocity,out double referenceRadius,out _);
            bool foreignFrame=FlightGalaxy!=null&&instrumentPlanet!=FlightGalaxy.NodeFor(SimulationDefinition)&&referencePosition.Magnitude<referenceRadius*20;
            var frameVelocity=foreignFrame?pose.linearVelocity-referenceVelocity:new Double3();
            if(BesideHeld(out var mouthVelocity)){foreignFrame=true;frameVelocity=mouthVelocity;}
            bool lowFlight=!foreignFrame&&GroundClearance<TerrainAssistAltitude;if(lowFlight&&!wasTerrainFlight)heldClearance=Math.Max(60,GroundClearance);wasTerrainFlight=lowFlight;
            angularVelocity=Vector3.MoveTowards(angularVelocity,turn*35,90*dt);pose.rotation=(pose.rotation*Quaternion.Euler(angularVelocity*dt)).normalized;
            if(lowFlight&&turn.sqrMagnitude<.001f){var f=pose.rotation*Vector3.forward;var upright=Vector3.ProjectOnPlane(up,f);if(upright.sqrMagnitude>.01f)pose.rotation=Quaternion.Slerp(pose.rotation,Quaternion.LookRotation(f,upright),1-Mathf.Exp(-2*dt));}
            float speed=simulationOnly?(boost?simulationLimits.assistBoost:simulationLimits.assistSpeed):(boost?360:120);Vector3 desired;
            if(lowFlight){var forward=pose.rotation*Vector3.forward;var tangent=Vector3.ProjectOnPlane(forward,up).normalized;var right=Vector3.ProjectOnPlane(pose.rotation*Vector3.right,up).normalized;
                float climb=brake?0:Mathf.Abs(thrust.y)>.001f?thrust.y*(boost?120:60)*(thrust.y>0?1+Mathf.Min(1,ShipLiftScale*.5f):1):Vector3.Dot(forward,up)*thrust.z*speed;
                heldClearance=Math.Max(60,heldClearance+climb*dt);
                desired=brake?Vector3.zero:tangent*thrust.z*speed+right*thrust.x*60;
                var ahead=PlanetPrecisionPolicy.Direction(p+new Double3(desired)*.75);float terrain=Mathf.Max(Mathf.Max(surface.SampleHeight(up),surface.SampleHeight(ahead)),SimulationDefinition.oceanHeight);
                double error=SimulationDefinition.radius+terrain+heldClearance-p.Magnitude;desired+=up*Mathf.Clamp((float)error*2,-100,100*(1+Mathf.Min(1,ShipLiftScale*.5f)));
            }else desired=brake?Vector3.zero:pose.rotation*Vector3.ClampMagnitude(thrust,1)*speed;
            // The frame is taken off in double precision: between star systems it is far too fast for a float to hold a hover.
            if(!foreignFrame&&!lowFlight&&world?.Orbitals!=null){var station=world.Orbitals.Nearest(p,out double range);if(station!=null&&range<20000)desired+=station.Pose.linearVelocity.Float;}
            float reach=(simulationOnly?(brake?simulationLimits.assistBraking:simulationLimits.assistAcceleration):(brake?160:80))*dt;
            var wanted=desired-(foreignFrame?pose.linearVelocity-frameVelocity:pose.linearVelocity).Float;var change=Vector3.ClampMagnitude(wanted,reach*ShipThrustScale);
            // Lift jets take up what is left of a push along the ship's own up.
            var lift=pose.rotation*Vector3.up;change+=lift*Mathf.Clamp(Vector3.Dot(wanted-change,lift),0,reach*ShipLiftScale);
            var velocity=pose.linearVelocity+new Double3(change);var next=p+velocity*dt;var nextUp=PlanetPrecisionPolicy.Direction(next);
            double floor=SimulationDefinition.radius+Math.Max(surface.SampleHeight(nextUp),SimulationDefinition.oceanHeight)+(lowFlight?60:8);
            if(next.Magnitude<floor){next=new Double3(nextUp)*floor;float inward=Vector3.Dot(velocity.Float,nextUp);if(inward<0)velocity-=new Double3(nextUp)*inward;}
            if(lowFlight)pose.rotation=Quaternion.FromToRotation(up,nextUp)*pose.rotation;
            StationCollision(p,ref next,ref velocity);pose.position=next;pose.linearVelocity=velocity;pose.angularVelocity=pose.rotation*(angularVelocity*Mathf.Deg2Rad);shipFrame.Pose=pose;
        }
    }
}
