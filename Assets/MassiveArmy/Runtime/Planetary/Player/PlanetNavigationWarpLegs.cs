using System;
using UnityEngine;

namespace MassiveArmy.Planetary
{
    public sealed partial class PlanetSpacecraft
    {
        static readonly double[] ClearanceHopDistances = { .45, 1.2, 2.5 };
        const int MaximumClearanceHops = 3;

        double WarpTravelTime(double distance, bool landing) =>
            Math.Max(landing ? 3 : 1, distance / NavigationWarpSpeed *
                (landing ? ShipNavigationState.SmoothWarpPeakRate : ShipNavigationState.OriginalWarpPeakRate));

        static Double3 WarpPoint(Double3 start, Double3 end, double fraction, bool smooth)
        {
            // Landing jumps ease both velocity and acceleration at the ends.
            // Saved jumps already in transit retain the curve they launched with.
            double progress = smooth ? fraction * fraction * fraction * (10 + fraction * (6 * fraction - 15))
                : fraction * fraction * (3 - 2 * fraction);
            return start + (end - start) * progress;
        }

        bool CommitWarpLeg(Double3 entry, Double3 exit, double start, double duration,
            NavigationWarpLeg leg, int landingBody, ref ShipNavigationState plan, int frame = -1,
            Double3 entryOffset = default, Double3 exitOffset = default)
        {
            // The eased path is checked against every moving body's exclusion
            // sphere here and swept again as the ship actually advances.
            var galaxy = FlightGalaxy;
            bool smooth = plan.SurfaceLanding;
            for (int i = 0; i < 12; i++)
            {
                galaxy.Evaluate(start + duration * i / 12, navigationEphemeris);
                galaxy.Evaluate(start + duration * (i + 1) / 12, navigationEndEphemeris);
                double a = i / 12.0, b = (i + 1) / 12.0;
                var segmentStart = frame < 0 ? WarpPoint(entry, exit, a, smooth) :
                    navigationEphemeris[frame].position + WarpPoint(entryOffset, exitOffset, a, smooth);
                var segmentEnd = frame < 0 ? WarpPoint(entry, exit, b, smooth) :
                    navigationEndEphemeris[frame].position + WarpPoint(entryOffset, exitOffset, b, smooth);
                int contactBody = leg == NavigationWarpLeg.Clearance ? frame : landingBody;
                if (!NavigationSegmentClear(segmentStart, segmentEnd, navigationEphemeris, navigationEndEphemeris, true, contactBody))
                    return false;
            }
            plan.entry = entry;
            plan.exit = exit;
            plan.warpDuration = duration;
            plan.warpProgress = 0;
            plan.warpLeg = leg;
            plan.smoothWarp = smooth;
            plan.warpEntryOffset = entryOffset;
            plan.warpExitOffset = exitOffset;
            return true;
        }

        bool PlanBodyRelativeWarp(int body, Double3 offset, Double3 entry, double start,
            NavigationWarpLeg leg, int landingBody, ref ShipNavigationState plan)
        {
            PrepareNavigationEphemeris();
            var galaxy = FlightGalaxy;
            galaxy.Evaluate(start, navigationEphemeris);
            var launchRadial = entry - navigationEphemeris[body].position;
            if (leg == NavigationWarpLeg.Clearance && CruiseDot(launchRadial, offset - launchRadial) <= 0)
                return false;
            double duration = WarpTravelTime((offset - launchRadial).Magnitude, plan.SurfaceLanding);
            galaxy.Evaluate(start + duration, navigationEndEphemeris);
            var exit = navigationEndEphemeris[body].position + offset;
            return CommitWarpLeg(entry, exit, start, duration, leg, landingBody, ref plan, body, launchRadial, offset);
        }

        Double3 WarpHeading(Double3 here, CelestialState source, CelestialState target) => navigation.warpLeg switch
        {
            NavigationWarpLeg.Clearance => navigation.warpExitOffset - (here - source.position),
            NavigationWarpLeg.Landing or NavigationWarpLeg.LandingOverhead => navigation.warpExitOffset - (here - target.position),
            _ => navigation.exit - here
        };

        int WarpLegFrame(int reference) => navigation.warpLeg switch
        {
            NavigationWarpLeg.Clearance => FlightGalaxy.Nodes[reference].stableId == navigation.clearanceBody
                ? reference : FindNavigationNode(navigation.clearanceBody),
            NavigationWarpLeg.Landing or NavigationWarpLeg.LandingOverhead => navigationNode,
            _ => -1
        };

        double LandingWarpExitRadius(int target, ShipNavigationState plan)
        {
            double height = Math.Max(surface.SampleHeight(plan.landingDirection), SimulationDefinition.oceanHeight);
            return Math.Max(SimulationDefinition.radius + height + SiteHoldingClearance, NavigationBoundary(target, false, true) + 180);
        }

        bool PlanWarpDestination(int target, Double3 entry, double start, ref ShipNavigationState plan)
        {
            if (!plan.landingWarpApproach) return PlanWarp(target, entry, start, ref plan);
            if (!plan.SurfaceLanding || target != FlightGalaxy.NodeFor(SimulationDefinition)) return false;
            var direction = Unit(new Double3(plan.landingDirection));
            var offset = direction * LandingWarpExitRadius(target, plan);
            if (PlanBodyRelativeWarp(target, offset, entry, start, NavigationWarpLeg.Landing, target, ref plan)) return true;
            // Opposite surface points may have no common view of a low exit. From
            // the clearance waypoint, cross above the site before descending.
            if (!plan.clearanceUsed || plan.landingOverheadUsed) return false;
            var overhead = direction * (NavigationBoundary(target, true) * 2.15);
            return PlanBodyRelativeWarp(target, overhead, entry, start, NavigationWarpLeg.LandingOverhead, target, ref plan);
        }

        bool PlanNextWarp(Double3 entry, double start, ref ShipNavigationState plan, bool preserveClearance = false)
        {
            if (preserveClearance && plan.warpLeg == NavigationWarpLeg.Clearance)
            {
                int body = FindNavigationNode(plan.clearanceBody);
                return body >= 0 && PlanBodyRelativeWarp(body, plan.warpExitOffset, entry, start,
                    NavigationWarpLeg.Clearance, plan.landingWarpApproach ? navigationNode : -1, ref plan);
            }
            return PlanWarpDestination(navigationNode, entry, start, ref plan);
        }

        bool TryPlanClearanceHop(int target, int reference, Double3 entry, double start,
            ref ShipNavigationState plan, out double onwardTime)
        {
            onwardTime = 0;
            // A further hop is allowed once one has been flown, rather than skirting the planet.
            if (plan.clearanceUsed && (plan.clearanceHops == 0 || plan.clearanceHops >= MaximumClearanceHops) ||
                NavigationWarpSpeed <= 0) return false;
            var galaxy = FlightGalaxy;
            int landingBody = plan.landingWarpApproach ? target : -1;
            double contactBoundary = NavigationBoundary(reference, false, true);
            double warpBoundary = NavigationBoundary(reference, true);
            double boundary = landingBody == reference ? contactBoundary : warpBoundary;
            PrepareNavigationEphemeris();
            galaxy.Evaluate(start, navigationEphemeris);
            var centre = navigationEphemeris[reference].position;
            var radial = entry - centre;
            if (radial.Magnitude < contactBoundary || radial.Magnitude > boundary * 4) return false;
            var up = Unit(radial);
            var aim = landingBody == reference ? new Double3(plan.landingDirection) :
                Unit(navigationEphemeris[NavigationAnchor(target, plan.observation)].position - centre);
            var lateral = aim - up * CruiseDot(up, aim);
            if (lateral.Magnitude < .01)
                lateral = Double3.Cross(up, new Double3(Math.Abs(up.y) > .9 ? Vector3.right : Vector3.up));
            lateral = Unit(lateral);

            foreach (double distance in ClearanceHopDistances)
            for (int side = 0; side < 3; side++)
            {
                double rise = Math.Max(3000, boundary * distance * (side == 0 ? 1 : .4));
                if (landingBody != reference)
                    rise = Math.Max(rise, warpBoundary + 6000 - radial.Magnitude);
                var offset = radial + up * rise;
                if (side != 0) offset += lateral * (boundary * distance * (side == 1 ? 1 : -1));
                var hop = plan;
                if (!PlanBodyRelativeWarp(reference, offset, entry, start, NavigationWarpLeg.Clearance, landingBody, ref hop))
                    continue;
                var onward = plan;
                onward.clearanceUsed = true;
                double nextStart = start + hop.warpDuration + NavigationSettings.navigationChargeSeconds + 4;
                galaxy.Evaluate(nextStart, navigationEndEphemeris);
                if (!PlanWarpDestination(target, navigationEndEphemeris[reference].position + offset, nextStart, ref onward)) continue;
                hop.clearanceBody = galaxy.Nodes[reference].stableId;
                hop.departureDirection = default;
                hop.departureRadius = 0;
                plan = hop;
                onwardTime = NavigationSettings.navigationChargeSeconds + 4 + onward.warpDuration;
                return true;
            }
            return false;
        }

        bool TryStartLandingWarp(Double3 radial, Double3 velocity, double start)
        {
            if (navigation.landingWarpAttempted || NavigationWarpSpeed <= 0) return false;
            double boundary = NavigationBoundary(navigationNode, false, true);
            if (radial.Magnitude < boundary + 950) return false;
            navigation.landingWarpAttempted = true;
            var destination = Unit(new Double3(navigation.landingDirection)) * LandingWarpExitRadius(navigationNode, navigation);
            if ((destination - radial).Magnitude < 12000) return false;
            var plan = navigation;
            plan.landingWarpApproach = true;
            plan.clearanceUsed = false;
            plan.clearanceHops = 0;
            plan.landingOverheadUsed = false;
            var centre = navigationEphemeris[navigationNode].position;
            var launch = centre + radial + velocity * NavigationSettings.navigationChargeSeconds;
            double launchTime = start + NavigationSettings.navigationChargeSeconds;
            if (!PlanWarpDestination(navigationNode, launch, launchTime, ref plan) &&
                !TryPlanClearanceHop(navigationNode, navigationNode, launch, launchTime, ref plan, out _)) return false;
            plan.hybrid = true;
            plan.message = "Warp to landing approach";
            navigation = plan;
            SetNavigationPhase(NavigationPhase.Alignment);
            return true;
        }

        void CompleteWarpLeg(CelestialState endReference)
        {
            int frame = navigation.warpLeg == NavigationWarpLeg.Clearance
                ? FindNavigationNode(navigation.clearanceBody)
                : NavigationAnchor(navigationNode, navigation.observation);
            if (frame >= 0) pose.linearVelocity = navigationEndEphemeris[frame].velocity - endReference.velocity;

            switch (navigation.warpLeg)
            {
                case NavigationWarpLeg.Clearance:
                    navigation.clearanceUsed = true;
                    navigation.clearanceHops++;
                    navigation.warpProgress = 0;
                    navigation.message = "Clear of departure boundary · aligning for the next warp";
                    SetNavigationPhase(NavigationPhase.Departure);
                    break;
                case NavigationWarpLeg.LandingOverhead:
                    navigation.landingOverheadUsed = true;
                    navigation.warpProgress = 0;
                    SetNavigationPhase(NavigationPhase.Departure);
                    break;
                case NavigationWarpLeg.Landing:
                    navigation.landingWarpApproach = false;
                    navigation.surfaceCruiseRadius = pose.position.Magnitude;
                    navigation.surfaceStage = 2;
                    SetNavigationPhase(NavigationPhase.SurfaceApproach);
                    break;
                default:
                    SetNavigationPhase(NavigationPhase.Approach);
                    break;
            }
            navigation.warpLeg = NavigationWarpLeg.Destination;
            navigation.smoothWarp = false;
            navigation.clearanceBody = null;
            navigation.warpEntryOffset = navigation.warpExitOffset = default;
        }
    }
}
