using System;
using UnityEngine;

namespace MassiveArmy.Planetary
{
    /// <summary>The rules for black holes a ship can visit. Gravity is the Paczynski-Wiita form,
    /// mu / (r - Rs)^2, which has no stable circular orbit inside three radii.</summary>
    public static class BlackHole
    {
        /// <summary>Distances in horizon radii: where a warp field will not form, the lowest approach the
        /// autopilot accepts, the last stable orbit, and where a ship counts as gone.</summary>
        public const double WarpLimit = 10, AutopilotFloor = 4, LastOrbit = 3, Capture = 1.05;
        /// <summary>The autopilot parks outside the warp limit, so it can also leave.</summary>
        public const double ParkingOrbit = 11;
        /// <summary>Degrees from the spin axis within which a hole can be passed through, over either pole.</summary>
        public const double SafeAngle = 20;
        /// <summary>Radii to which a warp field holds along that path. Everywhere else it fails at WarpLimit.</summary>
        public const double SafeWarp = 2;
        /// <summary>Stretch across the hull, in m/s², that pulls a ship apart.</summary>
        public const double BreakupTide = 400, HullLength = 60;

        /// <summary>What a real hole of this horizon radius weighs, in Suns: Rs = 2GM / c². The game's own pull is millions of
        /// times weaker, so that a ship can orbit one and leave.</summary>
        public static double SolarMasses(double radius) => radius * 299792458.0 * 299792458.0 / (2 * 1.32712440018e20);
        /// <summary>Share of a hole's pull left at a distance: all of it to 80 radii, none beyond 160.</summary>
        internal static double Reach(double radius, double distance)
        {
            double left = Math.Max(0, Math.Min(1, 2 - distance / (radius * 80)));
            return left * left * (3 - 2 * left);
        }
        static double Gap(double radius, double distance) => Math.Max(radius * .05, distance - radius);
        public static double Gravity(double mu, double radius, double distance)
        {
            double gap = Gap(radius, distance);
            return mu / (gap * gap);
        }
        public static double Tide(double mu, double radius, double distance)
        {
            double gap = Gap(radius, distance);
            return 2 * mu * HullLength / (gap * gap * gap);
        }
        /// <summary>How fast a held clock runs against one far away. Shown on the instruments only.</summary>
        public static double ClockRate(double radius, double distance) => Math.Sqrt(Math.Max(0, 1 - radius / Math.Max(radius, distance)));
        /// <summary>Distance at which engines of the given acceleration can only just hold the ship.</summary>
        public static double HoldLimit(double mu, double radius, double acceleration) =>
            acceleration > 0 ? radius + Math.Sqrt(mu / acceleration) : double.PositiveInfinity;
        /// <summary>The hull is lost at the horizon, or sooner where tides tear it apart.</summary>
        public static double LossRadius(double mu, double radius) =>
            Math.Max(radius * Capture, radius + Math.Pow(2 * mu * HullLength / BreakupTide, 1.0 / 3));
    }

    /// <summary>The far end of a black hole: it throws out whatever went in, and nothing can enter it.</summary>
    public static class WhiteHole
    {
        /// <summary>Distances in its own radii: its edge, where a warp field will not form, and how far it throws a ship.</summary>
        public const double Shell = 1.05, WarpLimit = 4, Thrown = 12;
        /// <summary>Push at its surface, m/s². It fades out between 6 and 12 radii.</summary>
        internal const double Push = 20;
        internal static double Outward(double radius, double distance)
        {
            double left = Math.Max(0, Math.Min(1, 2 - distance / (radius * 6))), near = radius / Math.Max(radius, distance);
            return Push * near * near * left * left * (3 - 2 * left);
        }
    }

    public sealed partial class CelestialBody
    {
        /// <summary>For a black hole the node of its white hole, for a white hole the node of its black hole, otherwise -1.</summary>
        public int passage = -1;
        public bool White => kind == CelestialKind.WhiteHole;
        /// <summary>The axis a hole spins about. Its gas circles square to this, well out of the plane the hole travels in.</summary>
        internal Vector3 SpinAxis => plane * Quaternion.Euler(23, 0, 9) * Vector3.up;
        /// <summary>Degrees between an offset from the middle and the nearer pole.</summary>
        internal double OffAxis(Double3 radial)
        {
            var axis = new Double3(SpinAxis); double along = Math.Abs(radial.x * axis.x + radial.y * axis.y + radial.z * axis.z) / Math.Max(1e-9, axis.Magnitude);
            return Math.Atan2(Math.Sqrt(Math.Max(0, radial.Magnitude * radial.Magnitude - along * along)), along) * 180 / Math.PI;
        }
        /// <summary>A black hole that belongs to a star system, unlike the one the galaxy turns about.</summary>
        public bool Visitable => kind == CelestialKind.BlackHole && parent >= 0;
        double Clamped(double distance) => Math.Max(Math.Max(1, radius), distance);
        public double GravityAt(double distance) => Visitable ? BlackHole.Gravity(mu, radius, distance) : mu / (Clamped(distance) * Clamped(distance));
        /// <summary>The Newtonian mass that would pull equally hard here, for two-body orbit readouts.</summary>
        public double EffectiveMu(double distance) => Visitable ? GravityAt(distance) * distance * distance : kind == CelestialKind.Barycentre ? starMu : mu;
        /// <summary>Distance that sets the local dynamical timescale, mu / d³.</summary>
        internal double TimescaleDistance(double distance) => Visitable ? Math.Max(radius * .05, distance - radius) : Math.Max(radius, distance);
    }
}
