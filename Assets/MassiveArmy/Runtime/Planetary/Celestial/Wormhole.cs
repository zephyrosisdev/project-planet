using System;
using UnityEngine;

namespace MassiveArmy.Planetary
{
    /// <summary>The rules for passing between two mouths. A mouth is a sphere, and touching it is crossing
    /// it: you leave the partner's far side still heading the way you were, rolled half a turn about the
    /// line through the middle. That roll is what makes the view through the mouth match the view after.</summary>
    public static class Wormhole
    {
        /// <summary>Distances in mouth radii: where a warp field collapses, and where autopilot leaves warp.</summary>
        public const double WarpLimit = 3, Approach = 4;
        /// <summary>Just clear of the surface, so nobody falls straight back.</summary>
        const double Clear = 1.002;

        /// <summary>How far through the throat a point is, in mouth radii: 0 in the middle and nearly the flat distance
        /// well away. Space is stretched here, so the width of the throat hardly changes near its middle; flying
        /// this length at a steady speed is what stops the view rushing through in an instant.</summary>
        internal static double Depth(double distance) { distance = Math.Max(1, distance); return distance - 1 / distance; }
        /// <summary>Width of the throat there, which is what bends the light.</summary>
        internal static double Width(double distance) { double depth = Depth(distance); return Math.Sqrt(1 + depth * depth); }

        /// <summary>Whether a step touches the mouth from outside, and where. Offsets are from its centre.</summary>
        public static bool Touches(Double3 from, Double3 to, double radius, out Double3 at)
        {
            at = from;
            var delta = to - from;
            double length = delta.Magnitude, distance = from.Magnitude;
            if (distance <= radius)
                return from.x * delta.x + from.y * delta.y + from.z * delta.z < 0;
            if (length < 1e-9 || !PlanetSpacecraft.CruiseSphereEntry(from, delta * (1 / length), length, radius, out double entry)) return false;
            at = from + delta * (entry / length);
            return true;
        }

        /// <summary>Carries an offset, a velocity relative to the mouth and an attitude to the partner.</summary>
        public static void Cross(ref Double3 offset, ref Double3 velocity, ref Quaternion rotation, double exitRadius)
        {
            var inward = offset * (-1 / Math.Max(1e-9, offset.Magnitude));
            offset = inward * (exitRadius * Clear);
            double along = velocity.x * inward.x + velocity.y * inward.y + velocity.z * inward.z;
            velocity = inward * (2 * along) - velocity;
            rotation = (Quaternion.AngleAxis(180, inward.Float) * rotation).normalized;
        }
    }

    public sealed partial class CelestialBody
    {
        /// <summary>Node of the other mouth, or -1 for anything that is not a wormhole.</summary>
        public int partner = -1;
        public bool Mouth => partner >= 0;
        /// <summary>Worth charting and flying to, though not a planet or a star.</summary>
        internal bool Anomaly => Visitable || Mouth || White;
    }
}
