using UnityEngine;
namespace MassiveArmy.Planetary
{
    public sealed partial class PlanetSpacecraft
    {
        public bool RotationLocked {get;private set;}
        Vector3 lockNormal;Quaternion lockOffset;
        bool observationRotationLock;
        static Quaternion OrbitAxes(Double3 position,Vector3 normal){var up=position.Float.normalized;var tangent=Vector3.Cross(normal,up).normalized;if(tangent.sqrMagnitude<.1f)tangent=Vector3.ProjectOnPlane(Mathf.Abs(up.y)>.95f?Vector3.forward:Vector3.up,up).normalized;return Quaternion.LookRotation(tangent,up);}
        Quaternion LockedAttitude(Double3 position)=>(OrbitAxes(position,lockNormal)*lockOffset).normalized;
        void LockObservationAttitude(Double3 radial,Double3 velocity)
        {
            // The orbit axes use local up for the outward radial and local right for the orbit normal.
            LockObservationAttitude(Double3.Cross(radial,velocity).Float.normalized,
                Quaternion.LookRotation(Vector3.down,Vector3.right));
        }
        void LockObservationAttitude(Vector3 normal,Quaternion offset)
        {
            observationRotationLock=RotationLocked=true;
            lockNormal=normal;
            lockOffset=offset;
            angularVelocity=Vector3.zero;
            UpdateLockedAttitude();
            shipFrame.Pose=pose;
            nextOrbitRefresh=0;
        }
        internal void CopyObservationAttitudeFrom(PlanetSpacecraft previous)
        {
            if(previous.RotationLocked&&previous.observationRotationLock)
                LockObservationAttitude(previous.lockNormal,previous.lockOffset);
        }
        void UpdateLockedAttitude()
        {
            var radial=pose.position;
            var velocity=pose.linearVelocity;
            if(observationRotationLock)
            {
                var galaxy=FlightGalaxy;
                if(navigationNode<0)navigationNode=FindNavigationNode(navigation.destination);
                int reference=galaxy?.NodeFor(SimulationDefinition)??-1;
                if(reference>=0&&navigationNode>=0&&reference!=navigationNode)
                {
                    var source=galaxy.Current[reference];
                    var target=galaxy.Current[navigationNode];
                    radial+=source.position-target.position;
                    velocity+=source.velocity-target.velocity;
                }
            }
            pose.rotation=LockedAttitude(radial);
            pose.angularVelocity=Double3.Cross(radial,velocity).Float/(float)(radial.Magnitude*radial.Magnitude);
        }
        public void ToggleRotationLock(){if(Landed||AutoFlightActive)return;RotationLocked=!RotationLocked;observationRotationLock=false;angularVelocity=Vector3.zero;if(RotationLocked){SetFlightAssistance(false);var momentum=Double3.Cross(pose.position,pose.linearVelocity);lockNormal=momentum.Magnitude>1e-6?momentum.Float.normalized:Vector3.Cross(pose.position.Float.normalized,pose.rotation*Vector3.up).normalized;if(lockNormal.sqrMagnitude<.1f)lockNormal=Vector3.Cross(pose.position.Float.normalized,pose.rotation*Vector3.right).normalized;lockOffset=Quaternion.Inverse(OrbitAxes(pose.position,lockNormal))*pose.rotation;}nextOrbitRefresh=0;}
        internal void SetFlightStateForValidation(SpacePose state)=>ResetFlightState(state);
        void ResetFlightState(SpacePose state){StopOrbitalVelocityHold();OrbitalVelocityAssistActive=false;OrbitalVelocityAssistStatus="";EndCruise();cruiseInhibited=false;instrumentPlanet=-1;nextInstrumentReference=0;dockStation=0;dockProgress=0;galaxyPrediction?.Invalidate();AutoFlightActive=false;SwallowedBy=-1;pose=state;pose.rotation=pose.rotation.normalized;angularVelocity=Vector3.zero;observationRotationLock=RotationLocked=false;FlightAssistEnabled=false;Landed=false;nextLandingRefresh=0;GearDeployed=false;shipFrame.Pose=pose;nextArcRefresh=0;nextOrbitRefresh=0;}
    }
}
