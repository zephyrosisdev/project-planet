using System;
using UnityEngine;

namespace MassiveArmy.Planetary
{
    internal enum NavigationPhase { Idle, Departure, Alignment, Charging, Warp, Approach, Verifying, Arrived, Cancelled, Faulted, HoldingObservation, SurfaceApproach, SurfaceFinal }
    internal enum NavigationWarpLeg { Destination, Clearance, Landing, LandingOverhead }

    [Serializable]
    internal struct ShipNavigationState
    {
        internal const double SmoothWarpPeakRate = 1.875, OriginalWarpPeakRate = 1.5;
        public string destination, origin;
        public NavigationPhase phase;
        public bool hybrid, observation;
        public double radius, elapsed, phaseTime, stableTime, warpProgress, warpDuration, estimate, departureRadius;
        public Double3 entry, exit, plane, departureDirection;
        public PlanetOrbit arrival;
        public string message;
        public Vector3 landingDirection;
        public int surfaceStage;
        public double surfaceCruiseRadius;
        public bool surfaceWater;
        public NavigationWarpLeg warpLeg;
        public string clearanceBody;
        public Double3 warpEntryOffset, warpExitOffset;
        public bool clearanceUsed, landingWarpApproach, landingWarpAttempted, landingOverheadUsed, smoothWarp;
        public int clearanceHops;
        internal bool SurfaceLanding => landingDirection.sqrMagnitude > .5f;
        internal double WarpPeakRate => smoothWarp ? SmoothWarpPeakRate : OriginalWarpPeakRate;
        internal double WarpSpeedFraction(double progress)
        {
            double fraction = 4 * progress * (1 - progress);
            return smoothWarp ? fraction * fraction : fraction;
        }
        internal bool HoldingObservation => phase == NavigationPhase.HoldingObservation;
        internal bool EnRoute => phase >= NavigationPhase.Departure && phase <= NavigationPhase.Verifying
            || phase == NavigationPhase.SurfaceApproach || phase == NavigationPhase.SurfaceFinal;
        internal bool Active => EnRoute || HoldingObservation;
    }

    public sealed partial class PlanetSpacecraft
    {
        ShipNavigationState navigation;
        CelestialState[] navigationEphemeris, navigationEndEphemeris;
        int navigationNode = -1;
        internal ShipNavigationState Navigation => navigation;
        internal GalaxyModel NavigationCatalogue => FlightGalaxy;

        double NavigationThrust => (simulationOnly ? simulationLimits.boostAcceleration : 160) * ShipThrustScale;
        double NavigationWarpSpeed => WarpFault != null ? 0 : (simulationOnly ? simulationLimits.warpSpeed : CruiseSpeed) *
            (NavigationSettings.navigationScaleWarpWithWorld ? Math.Max(1, FlightGalaxy.WorldScale) : 1);
        GalaxyDefinition NavigationSettings => FlightGalaxy.Settings;
        static Double3 Unit(Double3 value) => value * (1 / Math.Max(1e-9, value.Magnitude));
        double NavigationSkirtSpeed(double radius) => Math.Min(3000 * Math.Sqrt(Math.Max(1, FlightGalaxy.WorldScale)),
            Math.Sqrt(NavigationThrust * radius * .25));

        // An observation point outside a binary follows the system's centre of
        // mass. Following an individual star would require tracking its rapid orbit.
        int NavigationAnchor(int target, bool observation)
        {
            var node = FlightGalaxy.Nodes[target];
            return observation && node.kind == CelestialKind.Star && node.semiMajor > 0 ? node.parent : target;
        }

        internal int FindNavigationNode(string id)
        {
            var galaxy = FlightGalaxy;
            if (galaxy == null || string.IsNullOrEmpty(id)) return -1;
            for (int i = 0; i < galaxy.Nodes.Length; i++)
                if (galaxy.Nodes[i].stableId == id) return i;
            return -1;
        }

        internal PlanetOrbit MonitorNavigationOrbit(int node)
        {
            var galaxy = FlightGalaxy;
            var target = galaxy.Current[node];
            int reference = galaxy.NodeFor(SimulationDefinition);
            return PlanetOrbit.Calculate(NavigationPosition(reference) - target.position,
                NormalFlightVelocity + galaxy.Current[reference].velocity - target.velocity,
                galaxy.Nodes[node].EffectiveMu((NavigationPosition(reference) - target.position).Magnitude));
        }

        internal double NavigationBoundary(int index, bool warp, bool contactOnly = false)
        {
            var node = FlightGalaxy.Nodes[index];
            if (node.kind == CelestialKind.Barycentre) return 0;
            var bodies = simulationOnly ? simulationBodies : world.SystemRuntime.Bodies;
            if (node.planet >= 0 && bodies != null && node.planet < bodies.Length)
            {
                var body = bodies[node.planet];
                return body.radius + Math.Max(Math.Max(body.ReliefBound, body.oceanHeight), !contactOnly && body.hasAtmosphere ? body.AtmosphereCeiling : 0)
                    + (warp ? NavigationSettings.navigationWarpClearance : 100);
            }
            // The mouth being flown to is not an obstacle; any other is.
            if (node.Mouth) return warp ? node.radius * Wormhole.WarpLimit : index == navigationNode && navigation.Active ? 0 : node.radius * 1.5;
            if (node.White) return node.radius * (warp ? WhiteHole.WarpLimit : 2) + 100;
            if (node.Visitable) return node.radius * (warp ? BlackHole.WarpLimit : BlackHole.AutopilotFloor) + 100;
            return node.radius * (node.kind == CelestialKind.BlackHole ? 3 : 1.15)
                + (warp ? NavigationSettings.navigationWarpClearance : 100);
        }

        Double3 NavigationPosition(int reference) => FlightGalaxy.Current[reference].position + pose.position;

        // The segment is evaluated in each hazard's moving frame. Entry and exit are
        // in galaxy coordinates so the same plan survives a reference-body change.
        bool NavigationSegmentClear(Double3 start, Double3 end, CelestialState[] from, CelestialState[] to, bool warp, int contactBody = -1)
        {
            for (int i = 0; i < from.Length; i++)
            {
                double radius = i == contactBody ? NavigationBoundary(i, false, true) : NavigationBoundary(i, warp);
                if (radius <= 0) continue;
                var a = start - from[i].position;
                var b = end - to[i].position;
                var delta = b - a;
                double squared = CruiseDot(delta, delta);
                double fraction = squared > 0 ? Math.Max(0, Math.Min(1, -CruiseDot(a, delta) / squared)) : 0;
                if ((a + delta * fraction).Magnitude < radius &&
                    (warp || a.Magnitude >= radius || fraction > 0 || b.Magnitude <= a.Magnitude))
                    return false;
            }
            return true;
        }

        // Keep the ship's lateral momentum during a clearance climb. Removing
        // orbital velocity to point at a warp entry can put the ship on an impact trajectory.
        bool TryNavigationClearance(Double3 here, Double3 velocity, Double3 gravity, double capability,
            bool departing, int reference, out Double3 desired, out Double3 desiredAcceleration)
        {
            desired = desiredAcceleration = default;
            double lowestMargin = 0;
            double earliestContact = double.PositiveInfinity;
            for (int i = 0; i < navigationEphemeris.Length; i++)
            {
                bool landingClearance = departing && navigation.landingWarpApproach && i == navigationNode;
                bool departureHop = departing && i == reference && !navigation.clearanceUsed &&
                    !navigation.landingWarpApproach && navigation.hybrid;
                double boundary = landingClearance || departureHop ? NavigationBoundary(i, false, true) : NavigationBoundary(i, departing);
                if (boundary <= 0) continue;
                var body = navigationEphemeris[i];
                var radial = here - body.position;
                double radius = radial.Magnitude;
                if (radius < 1) continue;
                var outward = radial * (1 / radius);
                var relativeVelocity = velocity - body.velocity;
                double radialSpeed = CruiseDot(relativeVelocity, outward);
                var tangent = relativeVelocity - outward * radialSpeed;
                double centripetal = CruiseDot(tangent, tangent) / radius;
                double radialAcceleration = CruiseDot(gravity - body.acceleration, outward) + centripetal;
                double braking = Math.Max(1, capability + radialAcceleration);
                double closing = Math.Max(0, -radialSpeed);
                double safetyRadius = boundary + (landingClearance ? 800 : 2000);
                double margin = radius - safetyRadius - closing * closing / braking;
                if (margin >= 0) continue;
                double contactTime = 0;
                if (radius > safetyRadius)
                {
                    double speed = relativeVelocity.Magnitude;
                    if (!CruiseSphereEntry(radial, relativeVelocity * (1 / speed), speed * (2 * closing / braking),
                        safetyRadius, out double entry)) continue;
                    contactTime = entry / speed;
                }
                if (contactTime > earliestContact || (contactTime == earliestContact && margin >= lowestMargin)) continue;
                earliestContact = contactTime;
                lowestMargin = margin;
                double climb = Math.Min(450, Math.Sqrt(braking * Math.Max(10, 200 - margin)));
                desired = velocity + outward * Math.Max(0, climb - radialSpeed);
                desiredAcceleration = body.acceleration - outward * centripetal;
            }
            return lowestMargin < 0;
        }

        // Sweep the actual integrated displacement in the moving body's frame,
        // including steps that only coast while aligning or charging.
        void GuardNavigationContact(Double3 from, ref Double3 to, ref Double3 velocity, int reference)
        {
            var start = navigationEphemeris[reference].position + from;
            var end = navigationEndEphemeris[reference].position + to;
            double first = 1;
            int obstacle = -1;
            Double3 normal = default;
            for (int i = 0; i < navigationEphemeris.Length; i++)
            {
                if (i == reference && i == navigationNode && navigation.phase == NavigationPhase.SurfaceApproach) continue;
                double radius = NavigationBoundary(i, false, true);
                if (radius <= 0) continue;
                var a = start - navigationEphemeris[i].position;
                var b = end - navigationEndEphemeris[i].position;
                var delta = b - a;
                if (CruiseDot(a, delta) >= 0) continue;
                double fraction = 0;
                if (CruiseDot(a, a) > radius * radius)
                {
                    double length = delta.Magnitude;
                    if (!CruiseSphereEntry(a, delta * (1 / length), length, radius, out double entry)) continue;
                    fraction = entry / length;
                }
                if (fraction >= first) continue;
                first = fraction;
                obstacle = i;
                normal = Unit(a + delta * fraction);
            }
            if (obstacle < 0) return;
            var contact = start + (end - start) * first;
            var body = navigationEndEphemeris[obstacle];
            contact += (body.position - navigationEphemeris[obstacle].position) * (1 - first);
            to = contact - navigationEndEphemeris[reference].position;
            var bodyVelocity = body.velocity - navigationEndEphemeris[reference].velocity;
            double inward = CruiseDot(velocity - bodyVelocity, normal);
            if (inward < 0) velocity -= normal * inward;
            CancelNavigation("Autopilot stopped at a protected body boundary", true);
        }

        void PrepareNavigationEphemeris()
        {
            int count = FlightGalaxy.Nodes.Length;
            if (navigationEphemeris?.Length == count) return;
            navigationEphemeris = new CelestialState[count];
            navigationEndEphemeris = new CelestialState[count];
        }

        internal bool TryPlotNavigation(string id, bool observation, out ShipNavigationState plan, out string reason)
        {
            plan = default;
            reason = "Destination unavailable";
            var galaxy = FlightGalaxy;
            int target = FindNavigationNode(id);
            if (target < 0 || galaxy.Nodes[target].mu <= 0 || galaxy.Nodes[target].kind == CelestialKind.BlackHole && !galaxy.Nodes[target].Visitable) return false;
            int reference = galaxy.NodeFor(SimulationDefinition);
            if (reference < 0) return false;
            reason = "Undock before engaging navigation";
            if (Docked || Docking) return false;
            reason = "Flight controls are occupied";
            if (AutoFlightActive || recallActive || CruiseActive) return false;
            reason = "Navigation needs powered engines and attitude thrusters";
            if (!CockpitPowered || EnginePower <= 0 || ThrusterPower <= 0 || NavigationThrust <= 0) return false;

            var here = NavigationPosition(reference);
            int anchor = NavigationAnchor(target, observation);
            var destination = galaxy.Current[anchor].position;
            double distance = (here - destination).Magnitude;
            double shell = NavigationBoundary(target, true);
            double gravityParameter = galaxy.Nodes[target].mu;
            if (anchor != target)
            {
                gravityParameter = 0;
                for (int i = 0; i < galaxy.Nodes.Length; i++)
                {
                    var member = galaxy.Nodes[i];
                    if (member.parent != anchor || member.kind != CelestialKind.Star) continue;
                    shell = Math.Max(shell, NavigationBoundary(i, true) + member.semiMajor);
                    gravityParameter += member.mu;
                }
            }
            double radius = shell + Math.Max(NavigationSettings.navigationOrbitMargin, galaxy.Nodes[target].radius * .06);
            radius = Math.Max(radius, Math.Sqrt(gravityParameter / (NavigationThrust * .38)));
            if (galaxy.Nodes[target].Visitable)
                radius = galaxy.Nodes[target].radius + Math.Max(galaxy.Nodes[target].radius * (BlackHole.ParkingOrbit - 1), Math.Sqrt(gravityParameter / (NavigationThrust * .38)));
            if (galaxy.Nodes[target].Mouth) { radius = galaxy.Nodes[target].radius * Wormhole.Approach; observation = false; }
            if (galaxy.Nodes[target].White) { radius = galaxy.Nodes[target].radius * WhiteHole.Thrown; observation = true; }
            if (observation) radius += Math.Max(10000, galaxy.Nodes[target].radius * .25);
            var targetRadial = Unit(here - destination);
            if (!galaxy.Nodes[target].Mouth && (!observation || galaxy.Nodes[target].planet >= 0 || galaxy.Nodes[target].Visitable) && (galaxy.Strongest(destination + targetRadial * radius, galaxy.Current, out double tidalShare, out _) != target
                || tidalShare < .9))
            {
                reason = "No stable orbit within the ship's current thrust envelope";
                return false;
            }
            double conventional = 2 * Math.Sqrt(Math.Abs(distance - radius) / (NavigationThrust * .5));
            bool hybrid = NavigationWarpSpeed > 0 && distance > radius * 2
                && distance >= NavigationSettings.navigationWarpDistance * (double)Mathf.Max(1, galaxy.WorldScale)
                && conventional > NavigationSettings.navigationChargeSeconds + distance / NavigationWarpSpeed * 1.5 + 45;

            if (WarpFault != null && conventional > 7200)
            {
                reason = "Too far without warp · " + WarpFault;
                return false;
            }
            plan = new ShipNavigationState {
                destination = id, origin = galaxy.Nodes[reference].stableId, observation = observation, hybrid = hybrid, radius = radius,
                phase = hybrid ? NavigationPhase.Departure : NavigationPhase.Approach,
                estimate = conventional, entry = here,
                message = !hybrid && WarpFault != null ? "Conventional flight · " + WarpFault : null
            };
            if (hybrid)
            {
                double skirtSeconds = 0;
                var departure = here - galaxy.Current[reference].position;
                double safe = NavigationBoundary(reference, true) + 1500;
                double hopEntry = NavigationBoundary(reference, false, true) + 3000;
                if (departure.Magnitude < hopEntry) plan.entry = galaxy.Current[reference].position + Unit(departure) * hopEntry;
                if (!PlanWarp(target, plan.entry, galaxy.Time, ref plan)
                    && !TryPlanClearanceHop(target, reference, plan.entry, galaxy.Time, ref plan, out skirtSeconds))
                {
                    // When the destination is behind the departure planet, climb
                    // to a clear shell and fly around it under conventional thrust.
                    var toward = Unit(destination - galaxy.Current[reference].position);
                    double departureRadius = Math.Max(departure.Magnitude, safe + 2500);
                    if (departure.Magnitude > safe * 4 || !PlanWarp(target, galaxy.Current[reference].position + toward * departureRadius,
                        galaxy.Time, ref plan))
                    {
                        reason = "No clear warp corridor";
                        return false;
                    }
                    plan.departureDirection = toward;
                    plan.departureRadius = departureRadius;
                    double angle = Math.Acos(Math.Max(-1, Math.Min(1, CruiseDot(Unit(departure), toward))));
                    skirtSeconds = Math.Max(0, angle - Math.Acos(.94)) * departureRadius / Math.Max(1, NavigationSkirtSpeed(departureRadius));
                }
                double approach = plan.warpLeg == NavigationWarpLeg.Clearance ? Math.Max(2000, radius * .02) :
                    Math.Max(0, (plan.exit - destination).Magnitude - radius);
                plan.estimate = skirtSeconds + NavigationSettings.navigationChargeSeconds + plan.warpDuration
                    + 2 * Math.Sqrt(((plan.entry - here).Magnitude + approach + 1) / (NavigationThrust * .5));
                if (double.IsNaN(plan.estimate)) plan.estimate = skirtSeconds + NavigationSettings.navigationChargeSeconds + plan.warpDuration + 45;
            }
            else
            {
                PrepareNavigationEphemeris();
                galaxy.Evaluate(galaxy.Time + conventional, navigationEndEphemeris);
                var predicted = navigationEndEphemeris[anchor].position;
                var radial = Unit(here - (distance < radius * 3 ? destination : predicted));
                if (radial.Magnitude < .5) radial = Unit(here - destination);
                plan.exit = predicted + radial * radius;
                // A parked ship first lifts away from the terrain. Test the
                // onward route from above the frame's conventional boundary.
                var launch = here;
                if (Landed)
                {
                    var centre = galaxy.Current[reference].position;
                    var local = here - centre;
                    launch = centre + Unit(local) * Math.Max(local.Magnitude, NavigationBoundary(reference, false) + 2500);
                }
                if (!NavigationSegmentClear(launch, plan.exit, galaxy.Current, navigationEndEphemeris, false))
                {
                    if (!Landed)
                    {
                        reason = "Conventional approach crosses a protected region";
                        return false;
                    }
                    // Climb and skirt the departure planet before testing the
                    // onward corridor again with the current body positions.
                    plan.phase = NavigationPhase.Departure;
                    plan.departureDirection = Unit(destination - galaxy.Current[reference].position);
                    plan.departureRadius = NavigationBoundary(reference, false) + 4000;
                    plan.estimate += plan.departureRadius / 450 + Math.PI * plan.departureRadius /
                        Math.Max(1, NavigationSkirtSpeed(plan.departureRadius));
                }
            }

            reason = null;
            return true;
        }

        bool PlanWarp(int target, Double3 entry, double start, ref ShipNavigationState plan)
        {
            var galaxy = FlightGalaxy;
            int anchor = NavigationAnchor(target, plan.observation);
            PrepareNavigationEphemeris();
            galaxy.Evaluate(start, navigationEphemeris);
            double duration = WarpTravelTime((entry - navigationEphemeris[anchor].position).Magnitude, plan.SurfaceLanding);
            Double3 exit = default;
            for (int i = 0; i < 4; i++)
            {
                galaxy.Evaluate(start + duration, navigationEndEphemeris);
                var centre = navigationEndEphemeris[anchor].position;
                double approach = Math.Max(2000, plan.radius * .02);
                exit = centre + Unit(entry - centre) * (plan.radius + approach);
                duration = WarpTravelTime((exit - entry).Magnitude, plan.SurfaceLanding);
            }
            int departureBody = galaxy.NodeFor(SimulationDefinition);
            if (departureBody >= 0)
            {
                var departure = entry - navigationEphemeris[departureBody].position;
                // A corridor can miss the collision sphere and still dive steeply
                // toward the planet. Leave the near-body region above the horizon.
                double keepOut = NavigationBoundary(departureBody, true) * 2;
                var heading = Unit(exit - entry);
                if (departure.Magnitude < keepOut && CruiseDot(Unit(departure), heading) < .04) return false;
                // AdvanceNavigationWarp aborts a jump that descends inside this shell,
                // including one that starts outside it, so refuse it here too.
                double closing = -CruiseDot(departure, heading);
                if (closing > 0 && CruiseDot(departure, departure) - closing * closing < keepOut * keepOut) return false;
            }
            return CommitWarpLeg(entry, exit, start, duration, NavigationWarpLeg.Destination, -1, ref plan);
        }

        bool PrepareWarpAlignment(Double3 here, Double3 velocity, double start, CelestialState source, CelestialState target, int reference)
        {
            if (navigation.phase != NavigationPhase.Departure) return true;
            if (navigation.departureDirection.Magnitude > .5 && navigation.phaseTime < 2) return false;
            double charge = NavigationSettings.navigationChargeSeconds;
            var launch = here + velocity * charge;
            if (PlanNextWarp(launch, start + charge, ref navigation) ||
                TryPlanClearanceHop(navigationNode, reference, launch, start + charge, ref navigation, out _))
            {
                SetNavigationPhase(NavigationPhase.Alignment);
                return true;
            }
            if (navigation.landingWarpApproach)
            {
                navigation.landingWarpApproach = false;
                SetNavigationPhase(NavigationPhase.SurfaceApproach);
                return false;
            }
            navigation.phaseTime = 0;
            if (navigation.departureDirection.Magnitude <= .5)
            {
                navigation.departureDirection = Unit(target.position - source.position);
                navigation.departureRadius = Math.Max(pose.position.Magnitude, NavigationBoundary(reference, true) + 4000);
            }
            return false;
        }

        internal bool EngageNavigation(string id, bool observation, out string reason)
        {
            reason = "Autopilot already owns flight controls";
            if (navigation.EnRoute || !TryPlotNavigation(id, observation, out var plan, out reason)) return false;
            if (!PrepareNavigationTakeoff(out reason)) return false;
            EndCruise();
            StopOrbitalVelocityHold();
            if (!AutoFlightActive) SetFlightAssistance(false);
            observationRotationLock = RotationLocked = false;
            if (!AutoFlightActive) GearDeployed = false;
            navigation = plan;
            navigationNode = FindNavigationNode(id);
            return true;
        }

        internal void CancelNavigation(string reason = "Autopilot cancelled", bool fault = false)
        {
            if (!navigation.Active) return;
            navigation.phase = fault ? NavigationPhase.Faulted : NavigationPhase.Cancelled;
            navigation.message = reason;
        }

        internal void ReleaseNavigationControl()
        {
            if (!navigation.Active) return;
            if (AutoFlightActive && autoTakeoff)
            {
                CancelNavigation("Autopilot cancelled · completing takeoff");
                return;
            }
            if (navigation.SurfaceLanding)
            {
                bool inWarp = navigation.phase == NavigationPhase.Warp;
                if (AutoFlightActive && !autoTakeoff) CancelRecall("Auto land cancelled");
                CancelNavigation(inWarp ? "Auto land cancelled · manual control" : "Auto land cancelled · pilot assist");
                if (!inWarp) SetFlightAssistance(true);
                return;
            }
            bool stabilize = false;
            if (navigation.phase != NavigationPhase.Warp && FlightGalaxy != null)
            {
                int reference = FlightGalaxy.NodeFor(SimulationDefinition);
                if (reference >= 0)
                {
                    double boundary = NavigationBoundary(reference, false);
                    var orbit = MonitorNavigationOrbit(reference);
                    stabilize = pose.position.Magnitude <= boundary || orbit.SurfaceThreatAhead(boundary)
                        || !orbit.Valid && (orbit.RadialSpeed <= 0 || orbit.Speed < orbit.EscapeSpeed);
                }
            }
            CancelNavigation(stabilize ? "Autopilot cancelled · flight assist holding clearance" : "Autopilot cancelled · manual control");
            if (stabilize) SetFlightAssistance(true);
        }

        internal void RestoreNavigation(ShipNavigationState state)
        {
            // Node indices are transient and will be resolved against the current manifest.
            if (!string.Equals(navigation.destination, state.destination, StringComparison.Ordinal)) navigationNode = -1;
            navigation = state;
            if (navigation.Active && (!double.IsFinite(navigation.radius) || navigation.radius <= 0
                || !double.IsFinite(navigation.departureRadius) || navigation.departureRadius < 0
                || !double.IsFinite(navigation.warpEntryOffset.Magnitude) || !double.IsFinite(navigation.warpExitOffset.Magnitude)
                || (int)navigation.warpLeg < 0 || navigation.warpLeg > NavigationWarpLeg.LandingOverhead
                || navigation.warpLeg == NavigationWarpLeg.Clearance && string.IsNullOrEmpty(navigation.clearanceBody)
                || navigation.warpLeg >= NavigationWarpLeg.Landing && !navigation.SurfaceLanding
                || navigation.landingWarpApproach && !navigation.SurfaceLanding
                || !double.IsFinite(navigation.warpProgress) || navigation.warpProgress < 0 || navigation.warpProgress > 1
                || !double.IsFinite(navigation.entry.Magnitude) || !double.IsFinite(navigation.exit.Magnitude)
                || !float.IsFinite(navigation.landingDirection.sqrMagnitude) || !double.IsFinite(navigation.surfaceCruiseRadius)
                || (navigation.phase == NavigationPhase.SurfaceApproach || navigation.phase == NavigationPhase.SurfaceFinal) && !navigation.SurfaceLanding))
                CancelNavigation("Saved flight plan is invalid", true);
        }

        bool GuideNavigation(float dt, double endTime, ref Vector3 thrust, ref Vector3 turn)
        {
            var galaxy = FlightGalaxy;
            if (navigationNode < 0) navigationNode = FindNavigationNode(navigation.destination);
            int reference = galaxy?.NodeFor(SimulationDefinition) ?? -1;
            if (navigationNode < 0 || reference < 0 || !CockpitPowered || EnginePower <= 0 || ThrusterPower <= 0
                || Landed || Docked || Docking || AutoFlightActive || NavigationThrust <= 0)
            {
                CancelNavigation("Autopilot lost its destination or flight controls", true);
                return false;
            }
            if (double.IsNaN(endTime)) endTime = galaxy.Time;
            FlightAssistEnabled = false;
            RotationLocked = false;
            StopOrbitalVelocityHold();
            if (navigation.EnRoute)
            {
                navigation.elapsed += dt;
                navigation.phaseTime += dt;
                if (navigation.elapsed > Math.Max(1800, navigation.estimate * 4))
                {
                    CancelNavigation("The approach did not converge", true);
                    return false;
                }
            }

            PrepareNavigationEphemeris();
            galaxy.Evaluate(Math.Max(0, endTime - dt), navigationEphemeris);
            var referenceState = navigationEphemeris[reference];
            var targetState = navigationEphemeris[NavigationAnchor(navigationNode, navigation.observation)];
            var here = referenceState.position + pose.position;
            var velocity = referenceState.velocity + pose.linearVelocity;

            if (navigation.phase == NavigationPhase.Warp)
            {
                AdvanceNavigationWarp(dt, endTime, reference, here, referenceState);
                return true;
            }

            if (navigation.phase <= NavigationPhase.Charging && (navigation.hybrid || navigation.landingWarpApproach) && WarpFault != null)
            {
                CancelNavigation("Autopilot stopped · " + WarpFault, true);
                return false;
            }
            double capability = NavigationThrust;
            var radial = here - targetState.position;
            double distance = radial.Magnitude;
            var outward = Unit(radial);
            var relativeVelocity = velocity - targetState.velocity;
            var desired = targetState.velocity;
            var gravity = galaxy.Acceleration(here, navigationEphemeris);
            if (navigation.SurfaceLanding && navigation.phase >= NavigationPhase.Approach && reference == navigationNode)
            {
                if (TryStartLandingWarp(radial, velocity, Math.Max(0, endTime - dt))) return false;
                return GuideSiteApproach(radial, relativeVelocity, gravity - targetState.acceleration, capability, ref thrust, ref turn);
            }
            var desiredAcceleration = targetState.acceleration;
            bool departing = navigation.phase <= NavigationPhase.Charging;
            bool conventionalDeparture = departing && !navigation.hybrid && !navigation.landingWarpApproach;
            if (conventionalDeparture && distance > .01 &&
                NavigationSegmentClear(here, targetState.position + outward * navigation.radius,
                    navigationEphemeris, navigationEphemeris, false))
            {
                SetNavigationPhase(NavigationPhase.Approach);
                departing = conventionalDeparture = false;
            }
            if (TryNavigationClearance(here, velocity, gravity, capability, departing && !conventionalDeparture, reference,
                out var clearanceVelocity, out var clearanceAcceleration))
            {
                if (!navigation.HoldingObservation)
                    SetNavigationPhase(departing ? NavigationPhase.Departure : NavigationPhase.Approach);
                navigation.stableTime = 0;
                desired = clearanceVelocity;
                desiredAcceleration = clearanceAcceleration;
            }
            else if (departing)
            {
                if (conventionalDeparture || !PrepareWarpAlignment(here, velocity, Math.Max(0, endTime - dt), referenceState, targetState, reference))
                {
                    if (navigation.phase == NavigationPhase.SurfaceApproach) return false;
                    var up = Unit(pose.position);
                    var along = navigation.departureDirection - up * CruiseDot(up, navigation.departureDirection);
                    if (along.Magnitude < .01) along = Double3.Cross(up, new Double3(Math.Abs(up.y) > .8 ? Vector3.right : Vector3.up));
                    double safe = Math.Max(navigation.departureRadius, NavigationBoundary(reference, !conventionalDeparture) + 4000);
                    double correction = Math.Max(-350, Math.Min(350, (safe - pose.position.Magnitude) / 4));
                    double speed = NavigationSkirtSpeed(safe);
                    desired = referenceState.velocity + Unit(along) * speed + up * correction;
                    desiredAcceleration = referenceState.acceleration - up * (speed * speed / pose.position.Magnitude);
                }
                else
                {
                    var attitude = NavigationWarpAttitude(here, referenceState, targetState);
                    turn = NavigationAlignment(attitude, navigation.SurfaceLanding);
                    float alignmentError = Quaternion.Angle(pose.rotation, attitude);
                    if (navigation.phase == NavigationPhase.Alignment && alignmentError < 2.6f &&
                        (!navigation.SurfaceLanding || angularVelocity.sqrMagnitude <= 16))
                        SetNavigationPhase(NavigationPhase.Charging);
                    else if (navigation.phase == NavigationPhase.Charging && alignmentError > 5.7f)
                        SetNavigationPhase(NavigationPhase.Alignment);
                    if (navigation.phase == NavigationPhase.Charging && navigation.phaseTime >= NavigationSettings.navigationChargeSeconds && WarpReady)
                    {
                        if (!PlanNextWarp(here, Math.Max(0, endTime - dt), ref navigation, preserveClearance: true))
                        {
                            SetNavigationPhase(NavigationPhase.Departure);
                            return false;
                        }
                        if (Quaternion.Angle(pose.rotation, NavigationWarpAttitude(here, referenceState, targetState)) < 5.7f &&
                            (!navigation.SurfaceLanding || angularVelocity.sqrMagnitude <= 16))
                        {
                            SetNavigationPhase(NavigationPhase.Warp);
                            return true;
                        }
                        SetNavigationPhase(NavigationPhase.Alignment);
                    }
                    // Hold the descent entry while aligning, so the ship
                    // cannot fall below the checked corridor during the charge.
                    thrust = navigation.landingWarpApproach
                        ? NavigationControlThrust((referenceState.velocity - velocity) * .55 + referenceState.acceleration - gravity, capability)
                        : Vector3.zero;
                    return false;
                }
            }
            else
            {
                var node = galaxy.Nodes[navigationNode];
                double offset = distance - navigation.radius;
                double radialSpeed = Math.Min(NavigationSettings.navigationApproachSpeed,
                    Math.Min(Math.Sqrt(capability * .7 * Math.Abs(offset)), Math.Abs(offset) / 3));
                if (node.Mouth)
                {
                    // Straight at the middle and through. CrossWormholes ends the course on the other side.
                    double run = Math.Max(0, distance - node.radius);
                    desired -= outward * Math.Min(NavigationSettings.navigationApproachSpeed, 150 + Math.Sqrt(capability * .7 * run));
                }
                else desired -= outward * (Math.Sign(offset) * radialSpeed);
                if (node.Mouth) { }
                else if (!navigation.observation || node.planet >= 0 || node.Visitable)
                {
                    if (navigation.plane.Magnitude < .5)
                    {
                        var plane = Double3.Cross(outward, relativeVelocity);
                        if (plane.Magnitude < 10) plane = Double3.Cross(outward, new Double3(pose.rotation * Vector3.forward));
                        if (plane.Magnitude < .01) plane = Double3.Cross(outward, new Double3(Math.Abs(outward.y) > .9 ? Vector3.right : Vector3.up));
                        navigation.plane = Unit(plane);
                    }
                    var tangent = Unit(Double3.Cross(navigation.plane, outward));
                    double circularSpeed = Math.Sqrt(node.EffectiveMu(distance) / Math.Max(1, distance));
                    double blend = Math.Max(0, 1 - Math.Abs(offset) / (navigation.radius * .18));
                    desired += tangent * (circularSpeed * blend);
                    desiredAcceleration -= outward * (circularSpeed * circularSpeed * blend * blend / Math.Max(1, distance));
                    var orbit = PlanetOrbit.Calculate(radial, relativeVelocity, node.EffectiveMu(distance));
                    bool stable = orbit.Valid && orbit.Bound && orbit.Eccentricity <= .025
                        && orbit.Periapsis > NavigationBoundary(navigationNode, false) + 100
                        && Math.Abs(offset) < navigation.radius * .025
                        && galaxy.Strongest(here, navigationEphemeris, out var share, out _) == navigationNode && share >= .9;
                    bool arrived = VerifyNavigation(stable, dt, orbit, navigation.observation ? "Observation orbit established" : "Stable orbit established");
                    if (arrived && (node.planet >= 0 || node.Visitable))
                    {
                        BeginOrbitHold(radial, relativeVelocity, node.radius, node.EffectiveMu(distance), navigationNode);
                        if (navigation.observation)
                            LockObservationAttitude(radial, relativeVelocity);
                    }
                    if (arrived || stable)
                    {
                        thrust = Vector3.zero;
                        return false;
                    }
                }
                else if (!navigation.HoldingObservation)
                {
                    // Matching the anchor's velocity still leaves the ship under
                    // its gravity. Keep applying the approach controller at arrival.
                    VerifyNavigation(Math.Abs(offset) < 100 && relativeVelocity.Magnitude < 12,
                        dt, default, "Observation point reached · autopilot holding position", NavigationPhase.HoldingObservation);
                }
            }

            if (departing)
            {
                // Follow the planet-relative motion around the body. When barely
                // moving, use the planned departure track to pick a heading.
                var heading = pose.linearVelocity.Magnitude > 10 ? pose.linearVelocity : desired - referenceState.velocity;
                turn = NavigationAlignment(DepartureAttitude(heading), navigation.SurfaceLanding);
            }
            thrust = NavigationControlThrust((desired - velocity) * .55 + desiredAcceleration - gravity, capability);
            return false;
        }

        Vector3 NavigationControlThrust(Double3 acceleration, double capability)
        {
            double requested = acceleration.Magnitude;
            if (requested > capability) acceleration *= capability / requested;
            return Quaternion.Inverse(pose.rotation) * (acceleration * (1 / capability)).Float;
        }

        Quaternion NavigationWarpAttitude(Double3 here, CelestialState source, CelestialState target)
        {
            var heading = WarpHeading(here, source, target);
            if (!navigation.SurfaceLanding || heading.Magnitude <= .01) return DepartureAttitude(heading);
            return Quaternion.FromToRotation(pose.rotation * Vector3.forward, Unit(heading).Float) * pose.rotation;
        }

        Quaternion DepartureAttitude(Double3 heading)
        {
            var forward = heading.Magnitude > .01 ? heading.Float.normalized : pose.rotation * Vector3.forward;
            var up = Vector3.ProjectOnPlane(pose.position.Float.normalized, forward);
            // A vertical path has no local horizon. Preserve roll continuity
            // using the ship's current up axis until the horizon is defined again.
            if (up.sqrMagnitude < .0001f)
            {
                up = Vector3.ProjectOnPlane(pose.rotation * Vector3.up, forward);
                if (up.sqrMagnitude < .0001f)
                    up = Vector3.Cross(forward, pose.rotation * Vector3.right);
            }
            return Quaternion.LookRotation(forward, up);
        }

        Vector3 NavigationAlignment(Quaternion attitude, bool gentle = false)
        {
            var error = Quaternion.Inverse(pose.rotation) * attitude;
            error.ToAngleAxis(out float angle, out Vector3 axis);
            if (angle > 180) angle -= 360;
            return axis * Mathf.Clamp(angle / (gentle ? 32 : 18), gentle ? -.65f : -1, gentle ? .65f : 1) * ThrusterPower;
        }

        void SetNavigationPhase(NavigationPhase phase)
        {
            if (navigation.phase == phase) return;
            navigation.phase = phase;
            navigation.phaseTime = 0;
        }

        bool VerifyNavigation(bool stable, float dt, PlanetOrbit orbit, string message, NavigationPhase completed = NavigationPhase.Arrived)
        {
            navigation.stableTime = stable ? navigation.stableTime + dt : 0;
            SetNavigationPhase(stable ? NavigationPhase.Verifying : NavigationPhase.Approach);
            if (navigation.stableTime < 3) return false;
            SetNavigationPhase(completed);
            navigation.arrival = orbit;
            navigation.message = message;
            return true;
        }

        void HoldNavigationWarpAbort(Double3 here, CelestialState start, CelestialState end)
        {
            pose.position = here - end.position;
            pose.linearVelocity += start.velocity - end.velocity;
            shipFrame.Pose = pose;
        }

        void AdvanceNavigationWarp(float dt, double endTime, int reference, Double3 here, CelestialState referenceState)
        {
            var galaxy = FlightGalaxy;
            double progress = Math.Min(1, navigation.warpProgress + dt / Math.Max(1, navigation.warpDuration));
            galaxy.Evaluate(endTime, navigationEndEphemeris);
            var endReference = navigationEndEphemeris[reference];
            int warpFrame = WarpLegFrame(reference);
            var next = warpFrame >= 0
                ? navigationEndEphemeris[warpFrame].position + WarpPoint(navigation.warpEntryOffset, navigation.warpExitOffset, progress, navigation.smoothWarp)
                : WarpPoint(navigation.entry, navigation.exit, progress, navigation.smoothWarp);
            var local = next - endReference.position;
            double departureDistance = pose.position.Magnitude;
            if (navigation.warpLeg < NavigationWarpLeg.Landing &&
                departureDistance < NavigationBoundary(reference, true) * 2 && local.Magnitude < departureDistance - 1)
            {
                // Applies to resumed plans as well as corridors replanned at launch.
                HoldNavigationWarpAbort(here, referenceState, endReference);
                navigation.warpProgress = 0;
                SetNavigationPhase(NavigationPhase.Departure);
                return;
            }
            int contactBody = navigation.warpLeg == NavigationWarpLeg.Clearance ? warpFrame :
                navigation.landingWarpApproach ? navigationNode : -1;
            bool clear = NavigationSegmentClear(here, next, navigationEphemeris, navigationEndEphemeris, true, contactBody);
            bool nearLanding = navigation.landingWarpApproach && reference == navigationNode &&
                Math.Min(departureDistance, local.Magnitude) < NavigationBoundary(reference, false, true) + 1200;
            if (clear && (simulationHullSweep != null || nearLanding))
            {
                if (simulationHullSweep == null) Physics.SyncTransforms();
                clear = HullSweep(pose.position, local, pose.rotation);
            }
            if (!clear)
            {
                HoldNavigationWarpAbort(here, referenceState, endReference);
                CancelNavigation("Warp aborted at a protected boundary", true);
                return;
            }
            var conventional = pose.linearVelocity + referenceState.velocity;
            var intended = local;
            if (simulationHullSweep == null) StationCollision(pose.position, ref local, ref conventional);
            if ((local - intended).Magnitude > .001)
            {
                HoldNavigationWarpAbort(here, referenceState, endReference);
                CancelNavigation("Warp aborted by a ship or station", true);
                return;
            }
            pose.position = local;
            pose.linearVelocity = conventional - endReference.velocity;
            angularVelocity = pose.angularVelocity = Vector3.zero;
            navigation.warpProgress = progress;
            if (progress >= 1)
            {
                // Warp exits matching the destination's translational frame. Warp
                // displacement is never represented as physical linear velocity.
                CompleteWarpLeg(endReference);
                nextOrbitRefresh = nextArcRefresh = 0;
            }
            shipFrame.Pose = pose;
        }
    }
}

