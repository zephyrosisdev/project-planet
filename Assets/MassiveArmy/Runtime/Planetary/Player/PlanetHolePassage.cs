using System;
using MassiveArmy.Industrial;
using UnityEngine;

namespace MassiveArmy.Planetary
{
    /// <summary>A trip through a black hole. It travels inside the ship snapshot, as text and only while it lasts.</summary>
    [Serializable] internal struct ShipHolePassage
    {
        public bool active;
        /// <summary>The black hole's node.</summary>
        public int hole;
        public float time;
        /// <summary>The way the ship was falling, and so the way it is thrown out.</summary>
        public Vector3 heading;
    }

    /// <summary>The safe way through a spinning black hole: down its axis, where the ring at its heart has a middle to pass
    /// through, with a fold core to hold the way open. The ship is then thrown out of a white hole in another system.
    /// Server, prediction and offline play share all of it.</summary>
    public sealed partial class PlanetSpacecraft
    {
        /// <summary>Seconds in the dark, of which the far half is spent at the white hole, then seconds of being thrown clear.</summary>
        internal const float PassageInside = 6, PassageOut = 16;
        ShipHolePassage crossing;
        internal ShipHolePassage Crossing => crossing;

        /// <summary>Why this ship cannot take the safe path, or null.</summary>
        internal string PassageFault
        {
            get
            {
                var core = FoldCore;
                return core == null || !core.Fitted ? "NO FOLD CORE" : core.fault != null || !CockpitPowered ? "FOLD CORE HAS NO POWER"
                    : fold.strain >= ShipFold.Locked ? "FOLD CORE LOCKED" : null;
            }
        }

        bool OnSafePath(CelestialBody hole, Double3 radial) => hole.passage >= 0 && hole.OffAxis(radial) <= BlackHole.SafeAngle && PassageFault == null;

        /// <summary>How close warp may come to a hole on this course, in its radii. The field holds along the safe path only.</summary>
        double HoleWarpLimit(CelestialBody hole, Double3 from, Double3 direction, double reach)
        {
            double start = from.Magnitude / hole.radius;
            var at = from;
            if (start > BlackHole.WarpLimit)
            {
                if (!CruiseSphereEntry(from, direction, reach, hole.radius * BlackHole.WarpLimit, out double entry)) return BlackHole.WarpLimit;
                at = from + direction * entry;
            }
            if (!OnSafePath(hole, at)) return BlackHole.WarpLimit;
            // The far end of the run has to be on the path as well, or warp would carry the ship out through its side.
            double along = -CruiseDot(from, direction), miss = (from + direction * along).Magnitude, deep = hole.radius * BlackHole.SafeWarp;
            if (miss >= deep) return BlackHole.WarpLimit;
            return OnSafePath(hole, from + direction * (along - Math.Sqrt(deep * deep - miss * miss))) ? BlackHole.SafeWarp : BlackHole.WarpLimit;
        }

        /// <summary>The traveller's address after this passage, from the way the ship went in.</summary>
        internal string CrossedWorldline(string line)
        {
            var hole = FlightGalaxy.Nodes[crossing.hole]; var radial = new Double3(crossing.heading) * -1;
            return Worldline.Cross(line, hole.OffAxis(radial), Vector3.Dot(radial.Float, hole.SpinAxis) >= 0);
        }

        void BeginPassage(int node, Double3 radial)
        {
            CancelNavigation("Into " + FlightGalaxy.Nodes[node].name, true);
            EndCruise(); StopOrbitalVelocityHold(); RotationLocked = false; AutoFlightActive = recallActive = false;
            // The core can hold one way open, so a wormhole it was holding closes.
            held = default; fold.target = null; fold.open = false; fold.charge = fold.leaving = 0;
            angularVelocity = Vector3.zero;
            crossing = new ShipHolePassage { active = true, hole = node, heading = Unit(radial * -1).Float };
            PlacePassage();
        }

        void StepPassage(float dt)
        {
            bool inside = crossing.time < PassageInside * .5f;
            crossing.time += dt;
            if (inside && crossing.time >= PassageInside * .5f) { LastMouth = FlightGalaxy.Nodes[crossing.hole].passage; EndPassage(); }
            PlacePassage();
            if (crossing.time < PassageInside + PassageOut) return;
            crossing = default;
            SetFlightAssistance(true);
        }

        /// <summary>Distance from the white hole in its radii, and how fast that grows, a time after leaving the dark.</summary>
        internal static void Thrown(float seconds, out double radii, out double rate)
        {
            double left = 1 - Math.Max(0, Math.Min(1, seconds / PassageOut)), run = WhiteHole.Thrown - WhiteHole.Shell;
            radii = WhiteHole.Shell + run * (1 - left * left * left);
            rate = seconds <= 0 ? 0 : run * 3 * left * left / PassageOut;
        }

        void PlacePassage()
        {
            var galaxy = FlightGalaxy; var hole = galaxy.Nodes[crossing.hole]; var home = galaxy.Current[galaxy.NodeFor(SimulationDefinition)];
            var heading = new Double3(crossing.heading); var body = galaxy.Current[hole.id]; var place = heading * -BlackHole.LossRadius(hole.mu, hole.radius); var speed = default(Double3);
            if (crossing.time >= PassageInside * .5f)
            {
                var exit = galaxy.Nodes[hole.passage]; body = galaxy.Current[exit.id];
                Thrown(crossing.time - PassageInside, out double radii, out double rate);
                place = heading * (radii * exit.radius); speed = heading * (rate * exit.radius);
            }
            pose.position = body.position + place - home.position;
            pose.linearVelocity = body.velocity + speed - home.velocity;
            pose.angularVelocity = angularVelocity = Vector3.zero;
            shipFrame.Pose = pose;
        }

        /// <summary>Nothing goes into a white hole. Its outflow stops a ship at the edge.</summary>
        void RepelFromWhiteHoles()
        {
            var galaxy = FlightGalaxy; int home = galaxy?.NodeFor(SimulationDefinition) ?? -1; if (home < 0) return;
            foreach (int node in galaxy.WhiteNodes)
            {
                double edge = galaxy.Nodes[node].radius * WhiteHole.Shell;
                var radial = galaxy.Current[home].position + pose.position - galaxy.Current[node].position;
                if (radial.Magnitude >= edge) continue;
                var out_ = Unit(radial); if (out_.Magnitude < .5) out_ = new Double3(0, 1, 0);
                pose.position = pose.position + out_ * (edge - radial.Magnitude);
                var relative = pose.linearVelocity + galaxy.Current[home].velocity - galaxy.Current[node].velocity;
                double inward = CruiseDot(relative, out_);
                if (inward < 0) pose.linearVelocity = pose.linearVelocity - out_ * inward;
                shipFrame.Pose = pose;
            }
        }

        /// <summary>The way the ship is going and the seconds since it went in, for the sky. False outside a passage.</summary>
        internal bool TryPassageView(out Vector4 view)
        {
            view = default;
            if (!crossing.active) return false;
            view = new Vector4(crossing.heading.x, crossing.heading.y, crossing.heading.z, Mathf.Max(.001f, crossing.time - PresentationLag));
            return true;
        }

        /// <summary>Starlight and guides are off in the dark and come back with the far sky.</summary>
        float PassageLight => !crossing.active ? 1 : Mathf.SmoothStep(0, 1, (crossing.time - PassageInside - .5f) / 2.5f);

        string PassageWarning(CelestialBody hole, Double3 radial)
        {
            double radii = radial.Magnitude / hole.radius, off = hole.OffAxis(radial);
            if (hole.passage < 0 || radii > BlackHole.WarpLimit * 1.5 || off > BlackHole.SafeAngle * (radii < BlackHole.LastOrbit ? 90 : 1)) return null;
            if (PassageFault is string fault) return off <= BlackHole.SafeAngle ? "NO WAY THROUGH · " + fault : null;
            if (off > BlackHole.SafeAngle) return "OFF THE SAFE PATH · STEER FOR THE AXIS";
            return off > BlackHole.SafeAngle * .7 ? "DRIFTING OFF THE SAFE PATH" : "ON THE SAFE PATH · HOLD COURSE";
        }
    }
}
