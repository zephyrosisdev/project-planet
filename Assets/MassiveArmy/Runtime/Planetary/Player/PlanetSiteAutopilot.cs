using System;
using UnityEngine;

namespace MassiveArmy.Planetary
{
    public sealed partial class PlanetSpacecraft
    {
        const double SiteHoldingClearance = 280;
        const double OceanHoverClearance = 70;
        const double LandingLevelStart = 3200, LandingLevelHold = 1200;

        internal int NavigationReferenceBody => SimulationDefinition.bodyId;

        internal PlanetDefinition NavigationPlanet(int node)
        {
            var galaxy = FlightGalaxy;
            var bodies = simulationOnly ? simulationBodies : world?.SystemRuntime?.Bodies;
            int planet = galaxy != null && (uint)node < (uint)galaxy.Nodes.Length ? galaxy.Nodes[node].planet : -1;
            return bodies != null && (uint)planet < (uint)bodies.Length ? bodies[planet] : null;
        }

        internal bool EngageSiteLanding(string destination, Vector3 direction, out string reason)
        {
            reason = "Select a valid site on a charted planet";
            if (!float.IsFinite(direction.sqrMagnitude) || direction.sqrMagnitude < .95f || direction.sqrMagnitude > 1.05f)
                return false;
            int target = FindNavigationNode(destination);
            var planet = NavigationPlanet(target);
            if (planet == null) return false;
            int reference = FlightGalaxy.NodeFor(SimulationDefinition);
            if (reference < 0) return false;
            reason = "Auto land needs powered, available flight controls";
            if (navigation.Active || AutoFlightActive || CruiseActive || Docked || Docking
                || !RecallPowered || ThrusterPower <= 0 || NavigationThrust <= 0) return false;

            ShipNavigationState plan;
            if (target == reference)
            {
                plan = new ShipNavigationState
                {
                    destination = destination,
                    origin = destination,
                    phase = NavigationPhase.SurfaceApproach,
                    radius = planet.radius,
                    entry = NavigationPosition(reference),
                    exit = FlightGalaxy.Current[target].position + new Double3(direction.normalized) * planet.radius
                };
            }
            else if (!TryPlotNavigation(destination, false, out plan, out reason)) return false;

            if (!PrepareNavigationTakeoff(out reason)) return false;
            plan.estimate += 600 + Math.PI * planet.radius / SiteCruiseSpeed(planet);
            plan.landingDirection = direction.normalized;
            plan.message = "Auto land engaged";
            navigation = plan;
            navigationNode = target;
            StopOrbitalVelocityHold();
            if (!AutoFlightActive) SetFlightAssistance(false);
            if (!AutoFlightActive) GearDeployed = false;
            reason = null;
            return true;
        }

        static double SiteCruiseSpeed(PlanetDefinition planet) =>
            Math.Max(180, Math.Min(12000, .7 * Math.Sqrt(planet.gravitationalParameter / planet.radius)));

        static double SiteApproachSpeed(double distance, double braking, double limit) =>
            Math.Min(limit, Math.Min(Math.Abs(distance) / 3, Math.Sqrt(2 * braking * Math.Abs(distance))));

        Quaternion LandingAttitude(Double3 radial, Double3 course = default)
        {
            var up = Unit(radial).Float;
            if (up.sqrMagnitude < .5f) return pose.rotation;
            var forward = Vector3.ProjectOnPlane(Unit(course).Float, up);
            if (forward.sqrMagnitude < .01f)
            {
                // Use the wing line when the nose points into the ground.
                // Its heading stays defined throughout the pitch to level.
                var currentForward = pose.rotation * Vector3.forward;
                forward = Mathf.Abs(Vector3.Dot(currentForward, up)) > .9f
                    ? Vector3.Cross(pose.rotation * Vector3.right, up)
                    : Vector3.ProjectOnPlane(currentForward, up);
            }
            if (forward.sqrMagnitude < .01f)
                forward = Vector3.Cross(pose.rotation * Vector3.right, up);
            return Quaternion.LookRotation(forward, up);
        }

        bool GuideSiteApproach(Double3 radial, Double3 velocity, Double3 gravity, double thrustLimit,
            ref Vector3 thrust, ref Vector3 turn)
        {
            double radius = radial.Magnitude;
            var up = Unit(radial);
            var site = new Double3(navigation.landingDirection);
            var across = site - up * CruiseDot(site, up);
            double sideDistance = radius * Math.Atan2(across.Magnitude, CruiseDot(site, up));
            var tangent = Unit(across);
            if (tangent.Magnitude < .5)
                tangent = Unit(Double3.Cross(up, new Double3(Math.Abs(up.y) > .9 ? Vector3.right : Vector3.up)));

            if (navigation.surfaceCruiseRadius <= 0)
            {
                SetNavigationPhase(NavigationPhase.SurfaceApproach);
                navigation.surfaceCruiseRadius = Math.Max(radius, SimulationDefinition.radius
                    + Math.Max(SimulationDefinition.ReliefBound, SimulationDefinition.oceanHeight) + 1800);
                if (sideDistance < 18) navigation.surfaceStage = 2;
            }

            double radialSpeed = CruiseDot(velocity, up);
            double transverseSpeed = (velocity - up * radialSpeed).Magnitude;
            double radialTarget = navigation.surfaceCruiseRadius;
            double braking = Math.Max(1, thrustLimit * .28);
            double sideSpeed = 0;
            double radialLimit = 3500;
            if (navigation.surfaceStage == 0 && Math.Abs(radius - radialTarget) < 100 && Math.Abs(radialSpeed) < 70)
                navigation.surfaceStage = 1;
            if (navigation.surfaceStage == 1 && sideDistance < 15 && transverseSpeed < 15)
                navigation.surfaceStage = 2;

            bool level = Vector3.Dot(pose.rotation * Vector3.up, up.Float) >= .97f;
            bool leveling = false;
            double minimumDescentRadius = radius;
            if (navigation.surfaceStage < 2)
            {
                bool crossing = navigation.surfaceStage == 1 && sideDistance > 60;
                turn = NavigationAlignment(LandingAttitude(radial, crossing ? tangent : default), gentle: true);
            }
            if (navigation.surfaceStage == 1)
            {
                double speedLimit = SiteCruiseSpeed(SimulationDefinition);
                sideSpeed = SiteApproachSpeed(sideDistance, braking, speedLimit);
                // Capture the clearance shell before resuming the cross-planet burn.
                sideSpeed *= Math.Clamp(1 - Math.Abs(radialTarget - radius) / 1800, 0, 1);
            }
            else if (navigation.surfaceStage == 2)
            {
                double height = Math.Max(surface.SampleHeight(navigation.landingDirection), SimulationDefinition.oceanHeight);
                double overSite = SimulationDefinition.radius + height + SiteHoldingClearance;
                float blend = Mathf.SmoothStep(0, 1, (float)((LandingLevelStart - (radius - overSite)) /
                    (LandingLevelStart - LandingLevelHold)));
                turn = NavigationAlignment(LandingAttitude(radial), gentle: true) * blend;
                leveling = !level && blend > 0;
                minimumDescentRadius = overSite + Mathf.SmoothStep(0, (float)LandingLevelHold,
                    Mathf.InverseLerp(.97f, .6f, Vector3.Dot(pose.rotation * Vector3.up, up.Float)));
                radialTarget = sideDistance < 55 ? overSite : Math.Max(radius, overSite);
                sideSpeed = SiteApproachSpeed(sideDistance, braking, 160);
                radialLimit = Math.Clamp(Math.Abs(radius - overSite) * .12, 24, 1800);
                if (level && angularVelocity.sqrMagnitude <= 9 && sideDistance < 12 &&
                    Math.Abs(radius - overSite) < 22 && velocity.Magnitude < 12)
                    return StartSiteFinal();
            }

            if (!level) radialTarget = Math.Max(Math.Min(radius, minimumDescentRadius), radialTarget);
            double error = radialTarget - radius;
            var desired = up * (Math.Sign(error) * SiteApproachSpeed(error, braking, radialLimit)) + tangent * sideSpeed;
            var acceleration = (desired - velocity) * .7 - gravity - up * (transverseSpeed * transverseSpeed / radius);
            thrust = Quaternion.Inverse(pose.rotation) * Vector3.ClampMagnitude((acceleration * (1 / thrustLimit)).Float, 1);
            navigation.message = leveling ? "Leveling with planet horizon" :
                navigation.surfaceStage == 0 ? "Climbing to approach clearance" :
                navigation.surfaceStage == 1 ? "Flying to selected landing site" : "Descending above selected site";
            return false;
        }

        bool StartSiteFinal()
        {
            var direction = navigation.landingDirection;
            var heading = Vector3.ProjectOnPlane(pose.rotation * Vector3.forward, direction).normalized;
            if (heading.sqrMagnitude < .5f)
                heading = Vector3.Cross(direction, Mathf.Abs(direction.y) > .9f ? Vector3.right : Vector3.up).normalized;
            bool water = surface.SampleHeight(direction) <= SimulationDefinition.oceanHeight;
            Double3 position;
            Quaternion rotation;
            if (water)
            {
                position = new Double3(direction) * (SimulationDefinition.radius + SimulationDefinition.oceanHeight + OceanHoverClearance);
                rotation = Quaternion.LookRotation(heading, direction);
            }
            else if (!SurveyLandingFootprint(direction, heading, out position, out rotation, out var reason))
            {
                CancelNavigation("Auto land stopped · " + reason, true);
                SetFlightAssistance(true);
                return true;
            }

            if (!simulationOnly) Physics.SyncTransforms();
            if (!CheckApproach(position, rotation))
            {
                CancelNavigation("Auto land stopped · final approach obstructed", true);
                SetFlightAssistance(true);
                return true;
            }
            navigation.surfaceWater = water;
            SetNavigationPhase(NavigationPhase.SurfaceFinal);
            navigation.message = water ? "Descending to pilot-assist hover" : "Landing at selected site";
            BeginAutoFlight(position, rotation, false);
            return true;
        }

        bool CheckSiteFlightStep(Double3 from, Double3 to)
        {
            if (Math.Min(from.Magnitude, to.Magnitude) > SimulationDefinition.radius
                + Math.Max(SimulationDefinition.ReliefBound, SimulationDefinition.oceanHeight) + 1200) return true;
            if (Math.Min(FootClearance(from), FootClearance(to)) > 1200) return true;
            if (!simulationOnly) Physics.SyncTransforms();
            return HullSweep(from, to, pose.rotation) &&
                LandingFeetClear(from, pose.rotation, to, pose.rotation, to.Magnitude > from.Magnitude);
        }
    }
}
