using System;
using MassiveArmy.Industrial;
using UnityEngine;

namespace MassiveArmy.Planetary
{
    /// <summary>One end of a wormhole a fold core holds open. It circles a body just as the ship did when it opened, so it
    /// stays beside a ship in orbit as well as one standing still.</summary>
    [Serializable] internal struct HeldEnd
    {
        public int node;
        /// <summary>From the middle of the body, and the turn rate round it in radians a second.</summary>
        public Double3 at, spin;
        /// <summary>Speed away from the body, metres a second.</summary>
        public double climb;

        internal static HeldEnd Beside(int node, Double3 ship, Double3 velocity, Double3 away)
        {
            double r = Math.Max(1, ship.Magnitude);
            return new HeldEnd { node = node, at = ship + away, spin = Double3.Cross(ship, velocity) * (1 / (r * r)), climb = (ship.x * velocity.x + ship.y * velocity.y + ship.z * velocity.z) / r };
        }
        internal Double3 At(double later)
        {
            double rate = spin.Magnitude; var place = at;
            if (rate > 1e-15)
            {
                var axis = spin * (1 / rate); double turn = rate * later, along = axis.x * at.x + axis.y * at.y + axis.z * at.z;
                place = at * Math.Cos(turn) + Double3.Cross(axis, at) * Math.Sin(turn) + axis * (along * (1 - Math.Cos(turn)));
            }
            return place * (1 + climb * later / Math.Max(1, at.Magnitude));
        }
        /// <summary>Moves it on as a ship with its drives off would, falling freely.</summary>
        internal void Coast(Double3 pull, double dt)
        {
            var velocity = Velocity; at += velocity * dt + pull * (dt * dt / 2);
            this = Beside(node, at, velocity + pull * dt, default);
        }
        internal Double3 Velocity => Double3.Cross(spin, at) + at * (climb / Math.Max(1, at.Magnitude));
    }

    /// <summary>The wormhole itself. It travels inside the ship snapshot, beside the fold state.</summary>
    [Serializable] internal struct HeldWormhole
    {
        public bool open;
        public HeldEnd near, far;
        /// <summary>Seconds since it opened, and until it has closed.</summary>
        public float age, left;
        /// <summary>The core was damaged when it opened, so the first crossing is hazardous.</summary>
        public bool rough;
        /// <summary>As the last step ended: whether the ship was close enough to an end for assist to keep still by it, and which.
        /// Judged only then, because during a step the bodies have already moved and the ship has not.</summary>
        public bool beside, beyond;
        /// <summary>Until the first crossing the near end closes on the ship, as any fold's mouth does, so it needs no piloting.</summary>
        public bool taking;
        /// <summary>The ship was coasting when it opened, so the near end coasts too.</summary>
        public bool adrift;
        /// <summary>As the last step ended: from the end nearer the ship to the ship, and how fast that changes. Drawn from these and
        /// never from two places in space, because smoothing can draw a fast ship hundreds of metres from where it is.</summary>
        public Double3 apart, parting;
    }

    public sealed partial class PlanetSpacecraft
    {
        const float HeldClosing = 4;
        /// <summary>How near an end flight assist keeps still beside it, and how near it is drawn, in mouth radii.</summary>
        const double HeldAssist = 40, HeldSight = 1500;
        HeldWormhole held;
        /// <summary>A body to open to as this step ends, or -1.</summary>
        int opening = -1;
        internal HeldWormhole Held => held;
        internal bool HeldClosed => held.left <= HeldClosing;
        /// <summary>Whether the next fold will stay open.</summary>
        internal bool HoldsFolds => fold.hold;

        /// <summary>Chooses whether folds stay open, and closes one that is.</summary>
        internal void HoldFolds(bool hold)
        {
            fold.hold = hold;
            if (!hold) CloseHeld();
        }
        void CloseHeld() { if (held.open) held.left = Mathf.Min(held.left, HeldClosing); }

        void OpenHeld(int target)
        {
            FoldExit(target, out var place, out var orbit);
            FlightReference(out var radial, out var velocity, out _, out _);
            int beside = instrumentPlanet >= 0 ? instrumentPlanet : FlightGalaxy.NodeFor(SimulationDefinition);
            held = new HeldWormhole
            {
                open = true, left = ShipFold.HoldSeconds, rough = fold.strain >= ShipFold.Damaged,
                near = HeldEnd.Beside(beside, radial, velocity, new Double3(pose.rotation * Vector3.forward) * FoldStart),
                far = HeldEnd.Beside(NavigationAnchor(target, true), place, orbit, default),
                taking = true, adrift = !FlightAssistEnabled && !OrbitalVelocityHoldEnabled
            };
            // A held orbit does not climb, whatever trim it is making this moment.
            if (OrbitalVelocityHoldEnabled) held.near.climb = 0;
            fold.target = null; fold.charge = 0; fold.leaving = 0;
            fold.strain = Mathf.Min(1, fold.strain + ShipFold.StrainPerFold);
        }

        float HeldRadius(float earlier = 0) => FoldMouth * Mathf.SmoothStep(0, 1, Mathf.Max(0, held.age - earlier) / FoldOpenSeconds) * Mathf.SmoothStep(0, 1, (held.left + earlier) / HeldClosing);

        /// <summary>From an end to the ship, in metres.</summary>
        Double3 FromHeld(in HeldEnd end, double later = 0)
        {
            var galaxy = FlightGalaxy;
            return galaxy.Current[galaxy.NodeFor(SimulationDefinition)].position + pose.position - galaxy.Current[end.node].position - end.At(later);
        }
        bool BeyondHeld(double later = 0) => FromHeld(held.far, later).Magnitude < FromHeld(held.near, later).Magnitude;

        /// <summary>Whether assist should keep still beside an end, and how that end moves in the ship's own frame.</summary>
        bool BesideHeld(out Double3 velocity)
        {
            velocity = default;
            if (!held.open || !held.beside || FlightGalaxy == null) return false;
            var end = held.beyond ? held.far : held.near;
            var galaxy = FlightGalaxy;
            velocity = galaxy.Current[end.node].velocity + end.Velocity - galaxy.Current[galaxy.NodeFor(SimulationDefinition)].velocity;
            return true;
        }

        void StepHeld(float dt)
        {
            if (!held.open || FlightGalaxy == null) return;
            if (!held.adrift) Move(ref held.near, dt);
            else
            {
                var galaxy = FlightGalaxy; var state = galaxy.Current[held.near.node];
                held.near.Coast(galaxy.Acceleration(state.position + held.near.at, galaxy.Current) - state.acceleration, dt);
                if (held.near.at.Magnitude < NavigationBoundary(held.near.node, true)) { held.adrift = false; held.near.climb = 0; }
            }
            Move(ref held.far, dt);
            held.age += dt; held.left -= dt;
            if (FoldCore == null || FoldCore.fault != null || !CockpitPowered) CloseHeld();
        }
        /// <summary>Ends the step: notes where the ship is, and clears away a wormhole that has closed.</summary>
        void SettleHeld()
        {
            if (opening >= 0) OpenHeld(opening);
            opening = -1;
            if (!held.open || FlightGalaxy == null) return;
            bool was = held.beside, over = held.left <= 0;
            held.beyond = BeyondHeld(); var end = held.beyond ? held.far : held.near;
            held.beside = FromHeld(end).Magnitude <= FoldMouth * HeldAssist;
            if (HeldClosed || held.beyond || !held.beside || Landed || Docked || Docking || AutoFlightActive) held.taking = false;
            // Without the mouth to keep still by, assist would stop the ship against the planet and lose it its orbit.
            if (was && FlightAssistEnabled && (!held.beside || over)) OrbitFromHeld(end);
            if (over) { held = default; fold.cooldown = ShipFold.Cooldown; return; }
            var nearer = held.beyond ? held.far : held.near; var galaxy = FlightGalaxy;
            held.apart = FromHeld(nearer);
            held.parting = galaxy.Current[galaxy.NodeFor(SimulationDefinition)].velocity + pose.linearVelocity - galaxy.Current[nearer.node].velocity - nearer.Velocity;
            if (!held.beyond) held.parting -= TakingVelocity();
        }
        /// <summary>How the near end closes on the ship, on top of its own motion.</summary>
        Double3 TakingVelocity(double later = 0) => held.taking ? Unit(FromHeld(held.near, later)) * FoldClosing : default;
        void Move(ref HeldEnd end, double dt)
        {
            end.at = end.At(dt);
            if (end.climb < 0 && end.at.Magnitude < NavigationBoundary(end.node, true)) end.climb = 0;
        }
        void OrbitFromHeld(in HeldEnd end)
        {
            if (Landed || Docked || Docking || AutoFlightActive || CruiseActive || navigation.Active) return;
            var galaxy = FlightGalaxy; var body = galaxy.Nodes[end.node]; var state = galaxy.Current[end.node]; var frame = galaxy.Current[galaxy.NodeFor(SimulationDefinition)];
            double r = end.at.Magnitude, mu = body.EffectiveMu(r);
            if (mu <= 0 || end.Velocity.Magnitude < .5 * Math.Sqrt(mu / r)) return;
            BeginOrbitHold(frame.position + pose.position - state.position, pose.linearVelocity + frame.velocity - state.velocity, body.radius, mu, end.node);
        }

        /// <summary>Flying into either end comes out of the other.</summary>
        void CrossHeld(float dt)
        {
            // Before looking for a crossing, so that the ship is through the moment the mouth reaches it.
            if (held.open && held.taking) held.near.at += TakingVelocity() * dt;
            if (!held.open || held.age < FoldOpenSeconds || HeldClosed || CruiseActive) return;
            var galaxy = FlightGalaxy; var frame = galaxy.Current[galaxy.NodeFor(SimulationDefinition)];
            bool back = BeyondHeld(); var entry = back ? held.far : held.near; var exit = back ? held.near : held.far;
            var end = FromHeld(entry); var relative = pose.linearVelocity + frame.velocity - galaxy.Current[entry.node].velocity - entry.Velocity;
            if (!back) relative -= TakingVelocity();
            var start = end - relative * dt;
            if (!Wormhole.Touches(start, end, FoldMouth, out var at)) return;
            double sweep = (end - start).Magnitude, left = sweep < 1e-9 ? 0 : (end - at).Magnitude / sweep * dt;
            Wormhole.Cross(ref at, ref relative, ref pose.rotation, FoldMouth);
            var beyond = galaxy.Current[exit.node];
            pose.position = beyond.position + exit.at + at + relative * left - frame.position;
            pose.linearVelocity = beyond.velocity + exit.Velocity + relative - frame.velocity;
            LastMouth = -1; held.taking = false;
            if (navigation.Active) CancelNavigation("Course lost in the fold", true);
            EndPassage();
            // Assist stops the ship just beyond, ready to turn round and go back.
            SetFlightAssistance(true);
            if (!held.rough) return;
            held.rough = false; fold.outage = ShipFold.OutageSeconds; fold.surges++; warpCharge = 0;
        }

        bool TryHeldMouth(out FoldMouth mouth)
        {
            mouth = default;
            if (!held.open || FlightGalaxy == null || FlightGalaxy.NodeFor(SimulationDefinition) < 0) return false;
            float radius = HeldRadius(PresentationLag);
            if (radius < 1) return false;
            bool beyond = held.beyond; var there = beyond ? held.near : held.far;
            var apart = held.apart - held.parting * PresentationLag; double distance = apart.Magnitude;
            if (distance < 1 || distance > FoldMouth * HeldSight) return false;
            // The ship is never inside a mouth: it is on one side or the other.
            if (distance < FoldMouth) apart *= FoldMouth / distance;
            var galaxy = FlightGalaxy;
            mouth = new FoldMouth
            {
                position = galaxy.Origin.Add(galaxy.Current[galaxy.NodeFor(SimulationDefinition)].position + pose.position - apart),
                far = galaxy.Origin.Add(galaxy.Current[there.node].position + there.At(-PresentationLag)), radius = radius, behind = beyond, held = true
            };
            return true;
        }

        /// <summary>Where the end away from the ship is in the galaxy, once the ship is close enough to go through soon.</summary>
        internal static bool HeldBeyond(in HeldWormhole held, GalaxyModel galaxy, Double3 ship, out Double3 beyond)
        {
            beyond = default; if (!held.open) return false;
            var near = galaxy.Current[held.near.node].position + held.near.at; var far = galaxy.Current[held.far.node].position + held.far.at;
            double a = (ship - near).Magnitude, b = (ship - far).Magnitude; beyond = a < b ? far : near;
            return Math.Min(a, b) < FoldMouth * 60;
        }

        /// <summary>For checks that fail.</summary>
        internal string HeldStory => !held.open ? "nothing held" : $"open {held.age:0} s, {held.left:0} left, near {FlightGalaxy.Nodes[held.near.node].name} {FromHeld(held.near).Magnitude:0} m off going {held.near.Velocity.Magnitude:0.0} m/s, far {FlightGalaxy.Nodes[held.far.node].name} {FromHeld(held.far).Magnitude:0} m off going {held.far.Velocity.Magnitude:0.0} m/s, beside {held.beside}, assist {FlightAssistEnabled}, hold {OrbitalVelocityHoldEnabled}, core {FoldCore?.fault ?? "well"}";
        string HeldStatus => held.taking ? "MOUTH OPEN · BRACE" : HeldClosed ? "MOUTH CLOSING" : $"HELD OPEN · {Mathf.FloorToInt((held.left - HeldClosing) / 60)}:{Mathf.FloorToInt((held.left - HeldClosing) % 60):00} LEFT";
    }
}
