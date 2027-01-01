using System;
using MassiveArmy.Industrial;
using UnityEngine;

namespace MassiveArmy.Planetary
{
    /// <summary>What a fold core is doing. It travels inside the ship snapshot.</summary>
    [Serializable] internal struct ShipFoldState
    {
        public string target;
        public float charge, cooldown, strain, outage;
        /// <summary>Opening: seconds since the mouth appeared, metres to its centre and the way it lies.</summary>
        public bool open;
        public float openTime, gap;
        public Vector3 bearing;
        /// <summary>After crossing: seconds until the mouth behind the ship has closed, and where it leads back to in the galaxy.</summary>
        public float leaving;
        public Double3 behind;
        /// <summary>Hazardous folds so far. The world compares it to hurt the crew once each.</summary>
        public int surges;
        /// <summary>Folds stay open at both ends until closed. See HeldWormhole.</summary>
        public bool hold;
        internal bool Charging => !string.IsNullOrEmpty(target) && !open;
        internal bool Active => !string.IsNullOrEmpty(target);
    }

    /// <summary>Flying through wormholes and making them. Server, prediction and offline play share all of it.</summary>
    public sealed partial class PlanetSpacecraft
    {
        const float FoldStart = 900, FoldClosing = 150, FoldMouth = 130, FoldOpenSeconds = 2.5f, FoldLeaveSeconds = 5;
        ShipFoldState fold;
        /// <summary>Crossings so far. Presentation and collision sweeps compare it, because no path joins the two ends.</summary>
        internal int Passages { get; private set; }
        /// <summary>The mouth last left, or -1; the world charts it for everyone aboard.</summary>
        internal int LastMouth { get; private set; } = -1;
        internal ShipFoldState Fold => fold;
        internal ShipFold FoldCore => assembly != null && assembly.Grid ? assembly.Deck.fold : null;
        internal bool FoldOutage => fold.outage > 0;
        internal float FoldRadius => fold.open ? FoldMouth * Mathf.SmoothStep(0, 1, fold.openTime / FoldOpenSeconds) : 0;
        /// <summary>Seconds the drawn ship is behind its last step, so a fold's mouth closes as smoothly as the ship flies.</summary>
        internal float PresentationLag;

        internal bool NearMouth(double radii, out CelestialBody mouth, out Double3 radial)
        {
            mouth = null; radial = default;
            var galaxy = FlightGalaxy; int home = galaxy?.NodeFor(SimulationDefinition) ?? -1;
            if (home < 0) return false;
            var here = galaxy.Current[home].position + pose.position;
            foreach (int node in galaxy.MouthNodes)
            {
                radial = here - galaxy.Current[node].position;
                if (radial.Magnitude > galaxy.Nodes[node].radius * radii) continue;
                mouth = galaxy.Nodes[node];
                return true;
            }
            return false;
        }

        bool NearWhite(double radii, out CelestialBody white)
        {
            white = null; var galaxy = FlightGalaxy; int home = galaxy?.NodeFor(SimulationDefinition) ?? -1;
            if (home < 0 || !galaxy.NearWhite(galaxy.Current[home].position + pose.position, galaxy.Current, radii, out int node, out _)) return false;
            white = galaxy.Nodes[node]; return true;
        }

        void CrossWormholes(Double3 from, float dt)
        {
            if (Landed || Docked || Docking || AutoFlightActive) return;
            var galaxy = FlightGalaxy; int home = galaxy?.NodeFor(SimulationDefinition) ?? -1;
            if (home < 0 || SwallowedBy >= 0) return;
            var frame = galaxy.Current[home];
            foreach (int node in galaxy.MouthNodes)
            {
                var mouth = galaxy.Nodes[node]; var state = galaxy.Current[node];
                var end = frame.position + pose.position - state.position;
                var relative = pose.linearVelocity + frame.velocity - state.velocity;
                // The mouth moved during the step too, so sweep in its own frame.
                var start = CruiseActive ? end - (pose.position - from) : end - relative * dt;
                if (!Wormhole.Touches(start, end, mouth.radius, out var at)) continue;
                var exit = galaxy.Current[mouth.partner]; double sweep = (end - start).Magnitude, left = CruiseActive || sweep < 1e-9 ? 0 : (end - at).Magnitude / sweep * dt;
                Wormhole.Cross(ref at, ref relative, ref pose.rotation, galaxy.Nodes[mouth.partner].radius);
                // The rest of the step is flown on the far side, or the ship would seem to pause in the middle.
                pose.position = exit.position + at + relative * left - frame.position;
                pose.linearVelocity = exit.velocity + relative - frame.velocity;
                LastMouth = mouth.partner;
                bool guided = navigation.Active && navigationNode == node;
                if (guided)
                {
                    navigation.phase = NavigationPhase.Arrived;
                    navigation.message = "Through to " + galaxy.Nodes[mouth.partner].name;
                }
                else CancelNavigation("Course lost in " + mouth.name, true);
                EndPassage();
                // Assist takes the far mouth as its frame, so the ship eases to a stop beside it.
                if (guided) SetFlightAssistance(true);
                return;
            }
            CrossHeld(dt);
        }

        void EndPassage()
        {
            EndCruise(); cruiseInhibited = true; StopOrbitalVelocityHold(); RotationLocked = false;
            Passages++; nextInstrumentReference = 0; instrumentPlanet = -1;
            shipFrame.Pose = pose; galaxyPrediction?.Invalidate();
        }

        /// <summary>Why the core cannot fold to a body from here, or null.</summary>
        internal string FoldRefusal(string id)
        {
            var core = FoldCore; var galaxy = FlightGalaxy;
            if (core == null || !core.Fitted) return "No fold core fitted";
            if (core.fault != null) return core.fault;
            if (!CockpitPowered) return "The cockpit has no power";
            int target = FindNavigationNode(id);
            if (galaxy == null || target < 0 || galaxy.Nodes[target].mu <= 0 || galaxy.Nodes[target].kind == CelestialKind.BlackHole && !galaxy.Nodes[target].Visitable) return "Choose a charted body to fold to";
            if (held.open) return "Close the wormhole before folding again";
            if (fold.Active) return "The core is already folding";
            if (fold.strain >= ShipFold.Locked) return "Core locked until its strain falls";
            if (fold.cooldown > 0) return $"Core cooling · {Mathf.CeilToInt(fold.cooldown)} s";
            if (Landed || Docked || Docking || AutoFlightActive) return "Take off before folding";
            if (navigation.Active || CruiseActive) return "Release the autopilot before folding";
            return null;
        }

        internal bool EngageFold(string id, out string reason)
        {
            reason = FoldRefusal(id);
            if (reason != null) return false;
            fold.target = id; fold.charge = 0;
            return true;
        }

        /// <summary>Lets the charge go safely. A mouth that is already open cannot be called back.</summary>
        internal bool CancelFold()
        {
            if (!fold.Charging) return false;
            fold.target = null; fold.charge = 0;
            return true;
        }

        /// <summary>The body whose pull is too strong here for a mouth to hold its shape, or null.</summary>
        string FoldWell()
        {
            var galaxy = FlightGalaxy; int home = galaxy.NodeFor(SimulationDefinition);
            var here = galaxy.Current[home].position + pose.position;
            for (int i = 0; i < galaxy.Nodes.Length; i++)
            {
                double limit = NavigationBoundary(i, true);
                if (limit > 0 && (here - galaxy.Current[i].position).Magnitude < limit) return galaxy.Nodes[i].name;
            }
            return null;
        }

        void StepFold(float dt)
        {
            StepHeld(dt);
            if (fold.outage > 0) fold.outage = Mathf.Max(0, fold.outage - dt);
            if (fold.leaving > 0) { fold.leaving = Mathf.Max(0, fold.leaving - dt); fold.gap += FoldClosing * dt; }
            if (fold.cooldown > 0) fold.cooldown = Mathf.Max(0, fold.cooldown - dt);
            if (!fold.Active)
            {
                if (fold.strain > 0) fold.strain = Mathf.Max(0, fold.strain - dt / ShipFold.RestSeconds);
                return;
            }
            var core = FoldCore; int target = FindNavigationNode(fold.target);
            if (target < 0 || core == null || FlightGalaxy == null) { fold.target = null; fold.open = false; return; }
            if (fold.open) { StepFoldMouth(dt, target); return; }
            if (core.fault != null || !CockpitPowered)
            {
                // Containment fails with the charge half in. The worse the timing, the worse the strain.
                fold.strain = Mathf.Min(1, fold.strain + ShipFold.StrainPerSpill * fold.charge);
                fold.target = null; fold.charge = 0; fold.cooldown = ShipFold.Cooldown;
                return;
            }
            fold.charge = Mathf.Min(1, fold.charge + (float)(dt / core.chargeSeconds));
            if (fold.charge < 1 || Landed || Docked || Docking || AutoFlightActive || navigation.Active || CruiseActive || FoldWell() != null) return;
            if (fold.hold) { opening = target; return; }
            fold.open = true; fold.openTime = 0; fold.gap = FoldStart; fold.leaving = 0; fold.bearing = pose.rotation * Vector3.forward;
        }

        // The mouth opens dead ahead and closes on the ship, so a fold needs no piloting once it starts.
        void StepFoldMouth(float dt, int target)
        {
            fold.openTime += dt; fold.gap -= FoldClosing * dt;
            if (fold.gap > FoldRadius) return;
            var galaxy = FlightGalaxy; int centre = NavigationAnchor(target, true); var body = galaxy.Nodes[centre]; var there = galaxy.Current[centre];
            var frame = galaxy.Current[galaxy.NodeFor(SimulationDefinition)];
            FoldExit(target, out var place, out var orbit);
            bool hazard = fold.strain >= ShipFold.Damaged;
            double over = Math.Min(FoldRadius - fold.gap, FoldClosing * dt);
            fold.behind = frame.position + pose.position + new Double3(fold.bearing) * fold.gap; fold.leaving = FoldLeaveSeconds; fold.gap = FoldMouth + (float)over;
            var offset = new Double3(fold.bearing) * -FoldMouth; var velocity = new Double3(fold.bearing) * FoldClosing;
            Wormhole.Cross(ref offset, ref velocity, ref pose.rotation, FoldMouth);
            pose.position = there.position + place + offset - frame.position;
            pose.linearVelocity = there.velocity + orbit + velocity - frame.velocity;
            fold.open = false; fold.target = null; fold.charge = 0; fold.cooldown = ShipFold.Cooldown;
            fold.strain = Mathf.Min(1, fold.strain + ShipFold.StrainPerFold);
            LastMouth = -1;
            EndPassage();
            SetFlightAssistance(false);
            // A hazardous arrival leaves the ship coasting, dark and off its mark, in an orbit that is still safe.
            // The hold trims it once the drives are back.
            if (hazard) { fold.outage = ShipFold.OutageSeconds; fold.surges++; warpCharge = 0; }
            var radial = place + offset;
            if (body.White) { SetFlightAssistance(!hazard); return; }
            BeginOrbitHold(radial, orbit + velocity, body.radius, body.EffectiveMu(radial.Magnitude), centre);
        }

        /// <summary>A roomy orbit round a system's star, or outside both stars of a pair: far enough for the drives to
        /// beat the pull, and well inside the first planet.</summary>
        double StarOrbit(int target, int centre)
        {
            var galaxy = FlightGalaxy; double radius = 0, spread = 0, planets = double.MaxValue;
            foreach (var node in galaxy.Nodes)
            {
                if (node.system != galaxy.Nodes[target].system) continue;
                if (node.kind == CelestialKind.Star) { spread += node.semiMajor; radius = Math.Max(radius, NavigationBoundary(node.id, true) + node.semiMajor + NavigationSettings.navigationOrbitMargin); }
                else if (node.planet >= 0) planets = Math.Min(planets, node.semiMajor * (1 - node.eccentricity));
            }
            radius = Math.Max(radius, spread * 4);
            double reach = Math.Sqrt(galaxy.Nodes[centre].EffectiveMu(radius) / Math.Max(1, NavigationThrust * .38));
            return Math.Max(radius, Math.Min(reach, planets * .5));
        }

        /// <summary>Where a fold comes out, from the middle of what it will orbit, and the circular orbit there.
        /// One star of a pair means an orbit round both.</summary>
        internal void FoldExit(int target, out Double3 place, out Double3 orbit)
        {
            var galaxy = FlightGalaxy; int centre = NavigationAnchor(target, true); var body = galaxy.Nodes[centre];
            double shell = NavigationBoundary(target, true);
            double distance = shell + Math.Max(NavigationSettings.navigationOrbitMargin, body.radius * .06);
            if (body.Visitable) distance = body.radius * BlackHole.ParkingOrbit;
            if (body.White) distance = body.radius * WhiteHole.Thrown;
            // Scatter only ever lands farther out, never lower.
            if (galaxy.Nodes[target].kind == CelestialKind.Star) distance = StarOrbit(target, centre);
            else distance *= 1 + ShipFold.Scatter(fold.strain) * .25;
            // On the side the ship came from, so the body is ahead and lit as it was.
            var from = galaxy.Current[galaxy.NodeFor(SimulationDefinition)].position + pose.position - galaxy.Current[centre].position;
            var outward = Unit(from);
            if (outward.Magnitude < .5) outward = new Double3(1, 0, 0);
            // Over the nearer pole of a black hole, where the safe path starts.
            if (body.Visitable) outward = new Double3(body.SpinAxis) * (CruiseDot(outward, new Double3(body.SpinAxis)) < 0 ? -1 : 1);
            var along = Double3.Cross(new Double3(Math.Abs(outward.y) > .9 ? Vector3.right : Vector3.up), outward);
            place = outward * distance;
            orbit = body.White ? default : Unit(along) * Math.Sqrt(body.EffectiveMu(distance) / distance);
        }

        /// <summary>The mouth the core is holding open, ahead or closing behind, for the sky.</summary>
        internal bool TryFoldMouth(out FoldMouth mouth)
        {
            if (held.open) return TryHeldMouth(out mouth);
            mouth = default;
            if (fold.leaving > 0 && !fold.open && FlightGalaxy != null)
            {
                float left = Mathf.Min(FoldLeaveSeconds, fold.leaving + PresentationLag), width = FoldMouth * Mathf.SmoothStep(0, 1, left / (FoldLeaveSeconds - 1));
                int frame = FlightGalaxy.NodeFor(SimulationDefinition); if (frame < 0 || width < 1) return false;
                double apart = Math.Max(FoldMouth, fold.gap - FoldClosing * PresentationLag);
                mouth = new FoldMouth { position = FlightGalaxy.Origin.Add(FlightGalaxy.Current[frame].position + pose.position - new Double3(fold.bearing) * apart), far = FlightGalaxy.Origin.Add(fold.behind), radius = width, behind = true };
                return true;
            }
            float radius = FoldMouth * Mathf.SmoothStep(0, 1, Mathf.Max(0, fold.openTime - PresentationLag) / FoldOpenSeconds);
            if (!fold.open || radius < 1) return false;
            int target = FindNavigationNode(fold.target), home = FlightGalaxy?.NodeFor(SimulationDefinition) ?? -1;
            if (target < 0 || home < 0) return false;
            var galaxy = FlightGalaxy; FoldExit(target, out var place, out _);
            var here = galaxy.Current[home].position + pose.position;
            mouth = new FoldMouth
            {
                position = galaxy.Origin.Add(here + new Double3(fold.bearing) * (fold.gap + FoldClosing * PresentationLag)),
                far = galaxy.Origin.Add(galaxy.Current[NavigationAnchor(target, true)].position + place), radius = radius
            };
            return true;
        }

        /// <summary>How deep in a throat the ship is, in mouth radii from its middle, or infinity with no mouth near.</summary>
        internal double ThroatDepth
        {
            get
            {
                var galaxy = FlightGalaxy; if (galaxy == null) return double.PositiveInfinity;
                if (TryFoldMouth(out var mouth) && mouth.radius > 1) return Wormhole.Depth(mouth.position.RelativeTo(galaxy.Origin.Add(galaxy.Current[galaxy.NodeFor(SimulationDefinition)].position + pose.position)).Magnitude / mouth.radius);
                return NearMouth(4, out var body, out var radial) ? Wormhole.Depth(radial.Magnitude / body.radius) : double.PositiveInfinity;
            }
        }

        /// <summary>Fades to nothing in the middle of a throat. Whatever belongs to one side only, such as its star's light and
        /// the orbits drawn over the view, is scaled by this so that it is never seen to change over.</summary>
        internal float ThroatLight => Mathf.SmoothStep(0, 1, (float)Math.Min(1, ThroatDepth / 1.2)) * PassageLight;

        /// <summary>One line on what the core is doing, for the console and the chart.</summary>
        internal string FoldStatus
        {
            get
            {
                var core = FoldCore; if (core == null || !core.Fitted) return null;
                if (fold.outage > 0) return $"SURGE · DRIVES BACK IN {Mathf.CeilToInt(fold.outage)} S";
                if (held.open) return HeldStatus;
                if (fold.open) return "MOUTH OPEN · BRACE";
                if (fold.Charging)
                {
                    if (fold.charge < 1) return $"CHARGING {Mathf.FloorToInt(fold.charge * 100)}%";
                    var well = FlightGalaxy == null ? null : FoldWell();
                    return well != null ? "READY · CLIMB CLEAR OF " + well.ToUpperInvariant() : "READY · FREE THE CONTROLS";
                }
                if (core.fault != null) return core.fault.ToUpperInvariant();
                if (fold.strain >= ShipFold.Locked) return "LOCKED · STRAIN TOO HIGH";
                if (fold.cooldown > 0) return $"COOLING {Mathf.CeilToInt(fold.cooldown)} S";
                return fold.strain >= ShipFold.Damaged ? "DAMAGED · FOLDS ARE HAZARDOUS" : "READY";
            }
        }

        // ---- instruments ---------------------------------------------------------------------
        /// <summary>The fold core's own console: the caged core, its charge and what it has been through.</summary>
        void FoldConsole(Panel p)
        {
            var core = FoldCore; if (core == null || !core.Fitted) return;
            float radius = p.height * .3f, x = -p.width / 2 + radius + .05f, y = -.01f, left = -p.width / 2 + .03f, top = p.height / 2 - .035f;
            bool damaged = fold.strain >= ShipFold.Damaged; var colour = damaged || core.fault != null ? ScreenRed : ScreenGreen;
            Label(p, left, top, "FOLD CORE", .03f, ScreenAmber, -1);
            // Three rings on their own axes, drawn edge on as ellipses would need more lines than they are worth.
            float spin = Time.unscaledTime * (fold.open || held.open ? 220 : 12 + 90 * fold.charge);
            for (int i = 0; i < 3; i++)
            {
                float r = radius * (1 - i * .2f), at = (i % 2 == 0 ? spin : -spin) + i * 47;
                Ring(p, x, y, r, at, at + 250, .006f, core.powered > 0 ? colour : ScreenDim, 30);
                Ring(p, x, y, r, at + 262, at + 340, .003f, ScreenRule, 10);
            }
            Ring(p, x, y, radius * .24f, 0, 360, .012f, fold.open || held.open ? Ink : ScreenAmber, 24);
            float text = x + radius + .05f, end = p.width / 2 - .03f, row = top - .055f; int columns = Mathf.Max(8, Mathf.FloorToInt((end - text) / (.025f * 6 / 7)));
            row = Lines(p, text, row, Plain(FoldStatus), .025f, damaged || FoldOutage || core.fault != null ? ScreenRed : fold.Active ? ScreenAmber : ScreenGreen, columns) - .01f;
            void Bar(string title, float value, Color lit)
            {
                Label(p, text, row, title, .022f, ScreenAmber, -1); row -= .034f;
                const int cells = 14; float wide = (end - text) / cells;
                for (int i = 0; i < cells; i++) Box(p, text + (i + .5f) * wide, row, wide * .74f, .022f, i < Mathf.CeilToInt(value * cells - .001f) ? lit : ScreenDim);
                row -= .042f;
            }
            Bar("CHARGE", fold.charge, fold.charge >= 1 ? ScreenGreen : ScreenAmber);
            Bar("STRAIN", fold.strain, damaged ? ScreenRed : ScreenAmber);
            int node = fold.Active ? FindNavigationNode(fold.target) : -1;
            Label(p, text, row, node >= 0 ? "TO " + Plain(FlightGalaxy.Nodes[node].name) : "FILLS IN " + (double.IsInfinity(core.chargeSeconds) ? "--" : Number(core.chargeSeconds)) + " S", .022f, Ink, -1);
        }
    }

    public sealed partial class PlanetDevelopment
    {
        int seenPassages, seenSurges; bool watchingPassages;
        /// <summary>Offline: charts the far mouth and applies a hazardous fold to whoever is aboard.</summary>
        void ResolvePassage()
        {
            if (spacecraft == null) return;
            if (!watchingPassages) { watchingPassages = true; seenPassages = spacecraft.Passages; seenSurges = spacecraft.Fold.surges; return; }
            if (seenPassages != spacecraft.Passages)
            {
                seenPassages = spacecraft.Passages;
                if (spacecraft.LastMouth >= 0)
                {
                    PlanetNavigationSensors.ChartMouth(SystemRuntime.Galaxy, spacecraft.LastMouth, IndustrialAuthority.World.navigationSurvey);
                    SurvivalNotice = "Through to " + SystemRuntime.Galaxy.Nodes[spacecraft.LastMouth].name;
                    if (spacecraft.Crossing.active && (IsPiloting || player.AttachedToShip))
                    {
                        var world = IndustrialAuthority.World; world.worldline = spacecraft.CrossedWorldline(world.worldline);
                        SurvivalNotice += " · now in " + Worldline.Title(world.worldline);
                    }
                }
            }
            if (seenSurges == spacecraft.Fold.surges) return;
            seenSurges = spacecraft.Fold.surges;
            if ((IsPiloting || player.AttachedToShip) && !PlayerStatus.GodMode && PlayerStatus.Health > 0)
                PlayerStatus.Health = Math.Max(Math.Min(PlayerStatus.Health, ShipFold.CrewFloor), PlayerStatus.Health - ShipFold.CrewHarm);
            SurvivalNotice = "Fold core surge · drives out for " + (int)ShipFold.OutageSeconds + " s";
        }
    }
}
