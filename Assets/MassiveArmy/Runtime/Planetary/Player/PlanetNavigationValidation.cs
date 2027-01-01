#if UNITY_EDITOR
using System;
using System.Diagnostics;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace MassiveArmy.Planetary
{
    internal static class PlanetNavigationValidation
    {
        public static string Run() => RunScale(1);
        public static string RunScaled() => RunScale(100);
        public static string RunBinaryObservation() => RunScale(100, true);
        public static void RunDepartureBatch()
        {
            UnityEngine.Debug.Log(RunScaled());
            RunSiteLandingBatch();
            RunRingBatch();
        }
        /// <summary>The same courses flown by the stock ship, whose warp depends on its distortion ring.</summary>
        public static void RunRingBatch()
        {
            fitted = StockShip();
            try
            {
                UnityEngine.Debug.Log("With a distortion ring · " + Run());
                RunSiteLanding(1, false);
                RunSiteLanding(100, true);
            }
            finally { fitted = null; }
            CheckRing();
            UnityEngine.Debug.Log("Distortion ring navigation passed: fitted courses and landings, charge, no ring, open ring, power loss and held warp.");
        }
        /// <summary>A visitable hole: orbits, falling in, assist and warp limits, and an autopilot visit.</summary>
        public static void RunBlackHoleBatch()
        {
            CheckBlackHole(1);
            CheckBlackHole(100);
            CheckHolePassage(1);
            CheckHolePassage(100);
            UnityEngine.Debug.Log("Black hole passed: stable and unstable orbits, loss, assist, warp limit and autopilot visit at both scales.");
        }
        /// <summary>Down the axis and out of a white hole, as a pilot flies it; and every way of getting it wrong.</summary>
        static void CheckHolePassage(float scale)
        {
            var settings = ScriptableObject.CreateInstance<GalaxyDefinition>(); settings.starSystems = 24;
            var authored = ScriptableObject.CreateInstance<PlanetSystemDefinition>(); authored.galaxy = settings;
            var system = authored.CreateScaledCopy(scale);
            var home = ScriptableObject.CreateInstance<PlanetDefinition>();
            home.radius = 120000 * scale; home.gravitationalParameter = 9.81 * home.radius * home.radius;
            var galaxy = new GalaxyModel(system.galaxy, system, home, out var bodies); int reference = galaxy.NodeFor(home);
            Check(galaxy.WhiteNodes.Length == galaxy.HoleNodes.Length, "Every black hole must have a white hole");
            for (int i = 0; i < galaxy.WhiteNodes.Length; i++)
            {
                var end = galaxy.Nodes[galaxy.WhiteNodes[i]]; var start = galaxy.Nodes[end.passage];
                Check(end.id == galaxy.Nodes.Length - galaxy.WhiteNodes.Length + i && start.Visitable && start.passage == end.id && start.system != end.system, "White holes must come last, each in another system than its black hole");
                foreach (var other in galaxy.Nodes)
                    if (other.id != end.id && other.system == end.system && other.kind != CelestialKind.Barycentre)
                        Check((galaxy.Current[other.id].position - galaxy.Current[end.id].position).Magnitude > end.radius * 25 + other.radius, $"{end.name} is too close to {other.name}");
            }
            var hole = galaxy.Nodes[galaxy.HoleNodes[0]]; var white = galaxy.Nodes[hole.passage]; var axis = new Double3(hole.SpinAxis);
            using var ship = new PlanetSpacecraft(home, StockShip(), (from, to, rotation) => true, galaxy, bodies);
            using var plain = new PlanetSpacecraft(home, null, (from, to, rotation) => true, galaxy, bodies);
            using var client = new PlanetSpacecraft(home, StockShip(), (from, to, rotation) => true, galaxy, bodies);
            Double3 From(PlanetSpacecraft craft, int node) => galaxy.Current[reference].position + craft.Pose.position - galaxy.Current[node].position;
            Double3 Relative(PlanetSpacecraft craft, int node) => galaxy.Current[reference].velocity + craft.Pose.linearVelocity - galaxy.Current[node].velocity;
            void Place(PlanetSpacecraft craft, CelestialBody body, Double3 offset, Double3 velocity, bool assist) => craft.RestoreSimulation(new PlanetShipSimulationSnapshot
            {
                assist = assist, warpCharge = 1, pose = new SpacePose { position = galaxy.Current[body.id].position + offset - galaxy.Current[reference].position,
                    linearVelocity = galaxy.Current[body.id].velocity + velocity - galaxy.Current[reference].velocity, rotation = Quaternion.LookRotation(offset.Float.normalized * -1, hole.plane * Vector3.right) }
            });
            Double3 Polar(double degrees, double radii) => new Double3(Quaternion.AngleAxis((float)degrees, Vector3.Cross(hole.SpinAxis, hole.plane * Vector3.forward).normalized) * hole.SpinAxis) * (hole.radius * radii);
            void Step(PlanetSpacecraft craft, float dt, bool cruise = false) { galaxy.Publish(galaxy.Time + dt, bodies); craft.StepSimulation(dt, default, default, false, false, false, false, false, cruise: cruise, endTime: galaxy.Time); }
            double Warp(double degrees) { Place(ship, hole, Polar(degrees, 30), default, true); for (int i = 0; i < 2000 && (i == 0 || ship.CruiseActive); i++) Step(ship, .05f, true); return From(ship, hole.id).Magnitude / hole.radius; }

            foreach (double off in new[] { 0.0, 12, 168 })
            {
                double stopped = Warp(off);
                Check(Math.Abs(stopped - BlackHole.SafeWarp) < .05, $"Warp must run down the safe path to {BlackHole.SafeWarp} radii, not {stopped:F2} at {off}°: {ship.PassageFault ?? "core ready"}, {ship.WarpFault}, {hole.OffAxis(From(ship, hole.id)):F1}° off");
                Step(ship, .05f);
                Check(Relative(ship, hole.id).Magnitude < 2000 && ship.HoleWarning.Contains("SAFE PATH"), "Out of warp the ship must hang over the pole: " + Relative(ship, hole.id).Magnitude.ToString("F0") + " m/s, " + ship.HoleWarning);
                float fall = 0; while (!ship.Crossing.active && ship.SwallowedBy < 0 && fall < 3000) { Step(ship, .05f); fall += .05f; }
                Check(ship.Crossing.active && ship.SwallowedBy < 0 && ship.Passages == 0, $"{off}° off the axis the ship must be let through");
                double entered = hole.OffAxis(From(ship, hole.id)), last = 0, worst = 0; var bow = ship.Pose.rotation; float trip = 0;
                while (ship.Crossing.active && trip < 60)
                {
                    // A client replays the same steps from a snapshot, so each one must carry everything.
                    client.RestoreSimulation(JsonUtility.FromJson<PlanetShipSimulationSnapshot>(JsonUtility.ToJson(ship.CaptureSimulation())));
                    Step(ship, 1 / 30f); client.StepSimulation(1 / 30f, default, default, false, false, false, false, false, endTime: galaxy.Time); trip += 1 / 30f;
                    worst = Math.Max(worst, (client.Pose.position - ship.Pose.position).Magnitude);
                    if (ship.Passages != 1) continue;
                    double at = From(ship, white.id).Magnitude; Check(at >= last - 1, "The ship must only ever move away from a white hole"); last = at;
                }
                var clear = From(ship, white.id);
                Check(worst < .01 && client.Passages == 1, $"A client's guess came out {worst:F3} m away");
                Check(ship.Passages == 1 && ship.LastMouth == white.id && ship.FlightAssistEnabled && Math.Abs(clear.Magnitude / white.radius - WhiteHole.Thrown) < .01 && Relative(ship, white.id).Magnitude < 50,
                    $"The ship must end at rest {WhiteHole.Thrown} radii out, not {clear.Magnitude / white.radius:F2} at {Relative(ship, white.id).Magnitude:F0} m/s");
                Check(Quaternion.Angle(bow, ship.Pose.rotation) < .1f && Math.Abs(trip - PlanetSpacecraft.PassageInside - PlanetSpacecraft.PassageOut) < .2, "The trip must not turn the ship or take longer than it says");
                for (int i = 0; i < 400; i++) Step(ship, .05f);
                Check((From(ship, white.id) - clear).Magnitude < 2000 && ship.WarpFault == null, "The ship must stay where it was left, free to warp");
                UnityEngine.Debug.Log($"Passage passed ×{scale}: {off}° off, fell {fall:F0} s from the end of warp, entered {entered:F1}° off, out in {trip:F1} s");
            }

            double refused = Warp(60);
            Check(Math.Abs(refused - BlackHole.WarpLimit) < .05, $"Off the path warp must stop at {BlackHole.WarpLimit} radii, not {refused:F2}");
            void Drop(PlanetSpacecraft craft, double degrees, string why) { Place(craft, hole, Polar(degrees, 2), default, false); for (int i = 0; i < 60000 && craft.SwallowedBy < 0 && !craft.Crossing.active; i++) Step(craft, .05f); Check(craft.SwallowedBy == hole.id && craft.Passages == 0, why); }
            Drop(ship, 60, "Off the path the ship must be lost"); Drop(ship, 25, "Just off the path the ship must be lost"); Drop(plain, 0, "Without a fold core the ship must be lost");

            Place(ship, white, axis * (white.radius * 1.5), axis * (-20000 * scale), false); double nearest = double.MaxValue;
            for (int i = 0; i < 4000; i++) { Step(ship, .05f); nearest = Math.Min(nearest, From(ship, white.id).Magnitude / white.radius); }
            Check(nearest > WhiteHole.Shell - .001 && From(ship, white.id).Magnitude / white.radius > nearest, $"Nothing may enter a white hole: {nearest:F3} radii");
            Place(ship, white, axis * (white.radius * 30), default, true); for (int i = 0; i < 2000 && (i == 0 || ship.CruiseActive); i++) Step(ship, .05f, true);
            Check(Math.Abs(From(ship, white.id).Magnitude / white.radius - WhiteHole.WarpLimit) < .05, "Warp must stop short of a white hole");

            Place(ship, hole, Polar(70, 40), default, true); ship.FoldExit(hole.id, out var place, out var orbit);
            Check(hole.OffAxis(place) < .1 && orbit.Magnitude > 1, "A fold to a black hole must come out over its pole");
            ship.FoldExit(white.id, out place, out orbit);
            Check(Math.Abs(place.Magnitude / white.radius - WhiteHole.Thrown) < 4 && orbit.Magnitude == 0, "A fold to a white hole must stop clear of it");
        }
        static void CheckBlackHole(float scale)
        {
            var settings = ScriptableObject.CreateInstance<GalaxyDefinition>();
            settings.starSystems = 3;
            var authored = ScriptableObject.CreateInstance<PlanetSystemDefinition>();
            authored.galaxy = settings;
            var system = authored.CreateScaledCopy(scale);
            var home = ScriptableObject.CreateInstance<PlanetDefinition>();
            home.radius = 120000 * scale;
            home.gravitationalParameter = 9.81 * home.radius * home.radius;
            var galaxy = new GalaxyModel(system.galaxy, system, home, out var bodies);
            using var ship = new PlanetSpacecraft(home, null, (from, to, rotation) => true, galaxy, bodies);
            int first = galaxy.HoleNodes[0], reference = galaxy.NodeFor(home);
            var hole = galaxy.Nodes[first];
            Check(hole.system == 0 && hole.Visitable && !galaxy.Nodes[0].Visitable, "The home system must have the first hole");
            for (int i = 0; i < galaxy.HoleNodes.Length; i++)
                Check(galaxy.HoleNodes[i] == galaxy.Nodes.Length - galaxy.WhiteNodes.Length - galaxy.MouthNodes.Length - galaxy.HoleNodes.Length + i, "Holes must follow every older body");
            foreach (int planet in galaxy.PlanetNodes)
                if (galaxy.Nodes[planet].system == 0)
                    Check((galaxy.Current[planet].position - galaxy.Current[first].position).Magnitude > hole.radius * 160, "A hole's pull must end before the planets");
            foreach (var body in galaxy.Nodes)
                Check(!(body.kind == CelestialKind.Star || body.planet >= 0) || body.radius < hole.radius, $"{body.name} is bigger than the hole");

            Double3 Radial() => galaxy.Current[reference].position + ship.Pose.position - galaxy.Current[first].position;
            Check(Math.Abs(BlackHole.SolarMasses(2953.25) - 1) < .001, "A hole of one Sun must be 2.95 km in radius");
            var axis = new Double3(hole.plane * Vector3.up);
            void Place(double radii, double speed, bool assist)
            {
                var outward = new Double3((hole.plane * new Vector3(.8f, .1f, .6f)).normalized);
                var along = new Double3(Vector3.Cross(axis.Float, outward.Float).normalized);
                ship.RestoreSimulation(new PlanetShipSimulationSnapshot
                {
                    assist = assist,
                    pose = new SpacePose
                    {
                        position = galaxy.Current[first].position + outward * (hole.radius * radii) - galaxy.Current[reference].position,
                        linearVelocity = galaxy.Current[first].velocity + along * speed - galaxy.Current[reference].velocity,
                        rotation = Quaternion.identity
                    }
                });
            }
            void Step(float dt)
            {
                galaxy.Publish(galaxy.Time + dt, bodies);
                ship.Integrate(dt, default, default, simulationEndTime: galaxy.Time);
            }
            double Circular(double radii) => Math.Sqrt(hole.GravityAt(hole.radius * radii) * hole.radius * radii);

            float tick = .05f * Mathf.Sqrt(scale);
            foreach (double radii in new[] { 3.2, 4.0, 6.0, 10.0 })
            {
                double speed = Circular(radii), period = 2 * Math.PI * hole.radius * radii / speed, low = double.MaxValue, high = 0;
                Place(radii, speed, false);
                for (double t = 0; t < period * 3; t += tick)
                {
                    Step(tick);
                    double at = Radial().Magnitude / hole.radius;
                    low = Math.Min(low, at); high = Math.Max(high, at);
                }
                UnityEngine.Debug.Log($"Orbit passed ×{scale}: {radii} radii, {period:F0} s, stayed within {low:F3}–{high:F3}");
                Check(ship.SwallowedBy < 0 && low > radii * .94 && high < radii * 1.06, $"Orbit at {radii} radii wandered {low:F3}–{high:F3}");
            }
            Place(2.8, Circular(2.8) * .999, false);
            for (int i = 0; i < 40000 && ship.SwallowedBy < 0; i++) Step(tick);
            Check(ship.SwallowedBy == first, "A nudged orbit inside three radii must fall in");
            var lost = ship.Pose.position;
            Step(tick);
            Check((ship.Pose.position - lost).Magnitude < 1 && ship.HoleWarning.Contains("LOST"), "A lost ship must stay lost until the world recovers it");
            ship.RecoverAt(new SpacePose { position = new Double3(0, home.radius + 8, 0), rotation = Quaternion.identity }, true);
            Check(ship.SwallowedBy < 0 && ship.Landed && ship.Speed == 0, "A recovered ship must be parked");

            Place(11, 0, true);
            for (int i = 0; i < 200; i++) Step(.05f);
            Check(ship.FlightAssistEnabled && ship.WarpFault == null, "Assist must hold a ship outside the warp limit");
            Place(6.5, 0, true);
            Step(.05f);
            Check(!ship.FlightAssistEnabled, "Assist must give up where gravity beats it");
            Check(ship.HoleWarning != null, "The pilot must be warned near a hole");

            Place(200, 0, true);
            var toward = Radial().Float.normalized * -1;
            var aimed = ship.CaptureSimulation();
            aimed.pose.rotation = Quaternion.LookRotation(toward, Vector3.Cross(toward, axis.Float).normalized);
            ship.RestoreSimulation(aimed);
            for (int i = 0; i < 2000 && (i == 0 || ship.CruiseActive); i++)
            {
                galaxy.Publish(galaxy.Time + .05f, bodies);
                ship.StepSimulation(.05f, default, default, false, false, false, false, false, cruise: true, endTime: galaxy.Time);
            }
            double stopped = Radial().Magnitude / hole.radius;
            Check(!ship.CruiseActive && stopped > 9.9 && stopped < 10.5, $"Held warp must end at ten radii, not {stopped:F2}");

            // Offline and server both fly this course from low orbit round the home planet.
            ship.RestoreSimulation(new PlanetShipSimulationSnapshot { assist = true, pose = new SpacePose { position = new Double3(0, home.radius * 1.6, 0), rotation = Quaternion.identity } });
            Check(ship.EngageNavigation(hole.stableId, false, out var reason), reason);
            double began = galaxy.Time;
            for (int i = 0; i < 400000 && ship.Navigation.Active; i++) Step(.05f);
            double arrived = Radial().Magnitude / hole.radius;
            Check(ship.Navigation.phase == NavigationPhase.Arrived, $"Visit ended in {ship.Navigation.phase}: {ship.Navigation.message} at {arrived:F2} radii");
            for (int i = 0; i < 12000; i++) Step(.05f);
            double held = Radial().Magnitude / hole.radius;
            Check(ship.OrbitalVelocityHoldEnabled && held > 10 && Math.Abs(held - arrived) < .3 && ship.WarpFault == null, $"Parking orbit drifted from {arrived:F2} to {held:F2} radii, hold {ship.OrbitalVelocityHoldEnabled}");
            UnityEngine.Debug.Log($"Visit passed ×{scale}: arrived in {galaxy.Time - began - 600:F0} s at {arrived:F2} radii, {held:F2} after ten minutes");
        }
        /// <summary>Only the held wormholes and their delayed clients, for a quick look.</summary>
        public static void RunHeldFoldBatch() { CheckHeldFold(100); CheckHeldFold(1); CheckDelayedCrossing(1); }
        public static void RunWormholeBatch()
        {
            CheckWormhole(1);
            CheckWormhole(100);
            CheckThroat();
            CheckPilotThroat(false);
            CheckPilotThroat(true);
            CheckDelayedCrossing(1);
            CheckDelayedCrossing(100);
            CheckHeldFold(1);
            CheckHeldFold(100);
            CheckStarFold(1);
            CheckStarFold(100);
            UnityEngine.Debug.Log("Wormholes passed: pairs, crossing, warp limit, autopilot both ways, folds and their hazards at both scales.");
        }
        /// <summary>An online pilot sees a guess, replayed from a snapshot a few steps old. On every step round a crossing the
        /// guess must be on the same side and in the same place as the server, or the mouth would jump to and fro.</summary>
        static void CheckDelayedCrossing(float scale)
        {
            var settings = ScriptableObject.CreateInstance<GalaxyDefinition>(); settings.starSystems = 9;
            var authored = ScriptableObject.CreateInstance<PlanetSystemDefinition>(); authored.galaxy = settings;
            var system = authored.CreateScaledCopy(scale);
            var home = ScriptableObject.CreateInstance<PlanetDefinition>();
            home.radius = 120000 * scale; home.gravitationalParameter = 9.81 * home.radius * home.radius;
            var galaxy = new GalaxyModel(system.galaxy, system, home, out var bodies); int reference = galaxy.NodeFor(home);
            var mouth = galaxy.Nodes[galaxy.MouthNodes[0]]; const float dt = 1 / 30f; const int delay = 6;
            foreach (string way in new[] { "wormhole", "fold", "held" })
            {
                bool folding = way != "wormhole"; var ahead = way == "held" ? Vector3.forward : default;
                using var server = new PlanetSpacecraft(home, StockShip(), (from, to, rotation) => true, galaxy, bodies);
                using var client = new PlanetSpacecraft(home, StockShip(), (from, to, rotation) => true, galaxy, bodies);
                var start = new PlanetShipSimulationSnapshot { assist = true, pose = new SpacePose { position = new Double3(0, home.radius * 4, 0), rotation = Quaternion.identity } };
                if (folding) start.fold = new ShipFoldState { target = Array.Find(galaxy.Nodes, node => node.kind == CelestialKind.Star && node.system == 1).stableId, charge = .995f, hold = way == "held" };
                else
                {
                    var side = new Double3(new Vector3(.5f, .3f, -.8f).normalized);
                    start.assist = false;
                    start.pose.position = galaxy.Current[mouth.id].position + side * (mouth.radius + 150) - galaxy.Current[reference].position;
                    start.pose.linearVelocity = galaxy.Current[mouth.id].velocity - side * 120 - galaxy.Current[reference].velocity;
                }
                server.RestoreSimulation(start);
                var sent = new System.Collections.Generic.Queue<(string state, double time)>(); double worst = 0; int wrongSide = 0, compared = 0, after = 0;
                for (int i = 0; i < 900 && after < 60; i++)
                {
                    galaxy.Publish(galaxy.Time + dt, bodies); server.Integrate(dt, ahead, default, simulationEndTime: galaxy.Time);
                    if (server.Passages > 0) after++;
                    sent.Enqueue((JsonUtility.ToJson(server.CaptureSimulation()), galaxy.Time));
                    if (sent.Count <= delay) continue;
                    var old = sent.Dequeue(); double now = galaxy.Time;
                    client.RestoreSimulation(JsonUtility.FromJson<PlanetShipSimulationSnapshot>(old.state));
                    for (int k = 1; k <= delay; k++) { galaxy.Publish(old.time + (now - old.time) * k / delay, bodies); client.Integrate(dt, ahead, default, simulationEndTime: galaxy.Time); }
                    galaxy.Publish(now, bodies); compared++;
                    if (client.Passages != server.Passages) { wrongSide++; continue; }
                    worst = Math.Max(worst, (client.Pose.position - server.Pose.position).Magnitude);
                    if (folding && server.TryFoldMouth(out var real))
                        Check(client.TryFoldMouth(out var guess) && guess.behind == real.behind && Math.Abs(guess.radius - real.radius) < .1f && guess.position.RelativeTo(real.position).Magnitude < 1, "Both must see the fold's mouth in one place");
                }
                Check(after >= 60 && wrongSide == 0 && worst < .5, $"A delayed client was on the wrong side {wrongSide} times and {worst:F2} m off, after {after} steps");
                UnityEngine.Debug.Log($"Delayed crossing passed ×{scale}: {way}, {compared} steps seen {delay * dt * 1000:F0} ms late, at most {worst * 1000:F1} mm off");
            }
        }
        /// <summary>The pilot sits well ahead of the ship's middle. What they see of the throat has to pass evenly all the same,
        /// with the light from outside gone in the middle, on a real crossing at 60 pictures a second.</summary>
        static void CheckPilotThroat(bool folding)
        {
            var settings = ScriptableObject.CreateInstance<GalaxyDefinition>(); settings.starSystems = 9;
            var authored = ScriptableObject.CreateInstance<PlanetSystemDefinition>(); authored.galaxy = settings;
            var system = authored.CreateScaledCopy(1);
            var home = ScriptableObject.CreateInstance<PlanetDefinition>(); home.radius = 120000; home.gravitationalParameter = 9.81 * home.radius * home.radius;
            var galaxy = new GalaxyModel(system.galaxy, system, home, out var bodies); int reference = galaxy.NodeFor(home);
            var near = galaxy.Nodes[galaxy.MouthNodes[0]]; const float dt = 1 / 60f;
            using var ship = new PlanetSpacecraft(home, StockShip(), (from, to, rotation) => true, galaxy, bodies);
            var start = new PlanetShipSimulationSnapshot { assist = folding, pose = new SpacePose { position = new Double3(0, home.radius * 4, 0), rotation = Quaternion.identity } };
            if (folding) start.fold = new ShipFoldState { target = Array.Find(galaxy.Nodes, node => node.kind == CelestialKind.Star && node.system == 1).stableId, charge = .995f };
            else
            {
                var side = new Double3(new Vector3(.5f, .3f, -.8f).normalized);
                start.pose.position = galaxy.Current[near.id].position + side * (near.radius * 1.5) - galaxy.Current[reference].position;
                start.pose.rotation = Quaternion.LookRotation(-side.Float);
                start.pose.linearVelocity = galaxy.Current[near.id].velocity - side * (near.radius * 1.15) - galaxy.Current[reference].velocity;
            }
            ship.RestoreSimulation(start);
            double before = double.NaN, last = double.NaN, uneven = 0, dark = 1; int seen = 0, after = 0;
            for (int i = 0; i < 1800 && after < 20; i++)
            {
                galaxy.Publish(galaxy.Time + dt, bodies); ship.Integrate(dt, default, default, simulationEndTime: galaxy.Time);
                if (ship.Passages > 0) after++;
                var middle = galaxy.Origin.Add(galaxy.Current[reference].position + ship.Pose.position);
                var eye = middle.Add(Double3.Rotate(ship.Pose.rotation, new Double3(0, 0, 32)));
                UniversePosition mouth; double radius;
                if (folding) { if (!ship.TryFoldMouth(out var open)) continue; mouth = open.position; radius = open.radius; }
                else { mouth = galaxy.Origin.Add(galaxy.Current[ship.Passages > 0 ? near.partner : near.id].position); radius = near.radius; }
                double depth = (after > 0 ? 1 : -1) * Wormhole.Depth(BlackHoleLens.ToMouth(mouth, eye, middle).Magnitude / radius);
                if (depth > -.6 && !double.IsNaN(last))
                {
                    double step = depth - last;
                    if (!double.IsNaN(before)) { uneven = Math.Max(uneven, Math.Max(step / before, before / Math.Max(1e-9, step))); seen++; }
                    before = step; dark = Math.Min(dark, ship.ThroatLight);
                }
                last = depth;
            }
            Check(after >= 20 && seen > 20 && uneven < 2.2, $"The pilot's view of the throat must not stop or jump; one picture moved {uneven:F1} times the one before");
            Check(dark < .02, $"Starlight must be gone in the middle of the throat, not at {dark:F2}");
            UnityEngine.Debug.Log($"Pilot throat passed: {(folding ? "fold" : "wormhole")}, {seen} pictures, at most {uneven:F2} times the one before, light down to {dark:F3}");
        }
        /// <summary>A fold told to stay open must still take the ship through by itself the first time, whatever the ship was
        /// doing, and must stay beside one that is coasting. A ship leaving its star at 200 km/s once had its mouth fall
        /// 23 km behind in a minute, with nobody aboard able to see it.</summary>
        static void CheckHeldFoldCarries(float scale)
        {
            var settings = ScriptableObject.CreateInstance<GalaxyDefinition>(); settings.starSystems = 9;
            var authored = ScriptableObject.CreateInstance<PlanetSystemDefinition>(); authored.galaxy = settings;
            var system = authored.CreateScaledCopy(scale);
            var home = ScriptableObject.CreateInstance<PlanetDefinition>(); home.radius = 120000 * scale; home.gravitationalParameter = 9.81 * home.radius * home.radius;
            var galaxy = new GalaxyModel(system.galaxy, system, home, out var bodies); int reference = galaxy.NodeFor(home); const float dt = 1 / 30f;
            var target = Array.Find(galaxy.Nodes, node => node.planet >= 0 && node.system == 1); double quick = Math.Sqrt(scale) / 10;
            foreach (string way in new[] { "rest", "orbit", "coasting" })
            foreach (bool taken in new[] { true, false })
            {
                using var ship = new PlanetSpacecraft(home, StockShip(), (from, to, rotation) => true, galaxy, bodies);
                string story = $"×{scale} {way}{(taken ? "" : ", left waiting")}"; bool coasting = way == "coasting", orbiting = way == "orbit";
                void Step() { galaxy.Publish(galaxy.Time + dt, bodies); ship.Integrate(dt, default, default, simulationEndTime: galaxy.Time); }
                double Gap() { Check(ship.TryFoldMouth(out var mouth), story + ": the mouth must be in sight; " + ship.HeldStory); return mouth.position.RelativeTo(galaxy.Origin.Add(galaxy.Current[reference].position + ship.Pose.position)).Magnitude; }
                double r = coasting ? 2.7e7 * scale : home.radius * 4;
                var velocity = coasting ? new Double3(155000, 114000, 20000) * quick : new Double3(orbiting ? Math.Sqrt(home.gravitationalParameter / r) : 0, 0, 0);
                ship.RestoreSimulation(new PlanetShipSimulationSnapshot { fold = new ShipFoldState { target = target.stableId, charge = .995f, hold = true }, assist = way == "rest", pose = new SpacePose { position = new Double3(0, r, 0), linearVelocity = velocity, rotation = Quaternion.Euler(20, 50, 0) } });
                if (orbiting) ship.ToggleOrbitalVelocityHold();
                for (int i = 0; i < 600 && !ship.Held.open; i++) Step();
                Check(ship.Held.open && ship.Held.taking && ship.Held.adrift == coasting, story + ": the fold must open and come for the ship; " + ship.HeldStory);
                if (taken)
                {
                    // It opens from nothing, so there is no mouth to measure at first.
                    for (int i = 0; i < 30; i++) Step();
                    double before = Gap(), worst = 0; int steps = 30;
                    for (; steps < 300 && ship.Passages == 0; steps++) { Step(); if (ship.Passages > 0) break; double gap = Gap(); worst = Math.Max(worst, Math.Abs(before - gap - 150 * dt)); before = gap; }
                    Check(ship.Passages == 1 && steps * dt > 4 && steps * dt < 6, $"{story}: the mouth must take the ship in about five seconds, not {steps * dt:F1} s, {ship.Passages} crossings; {ship.HeldStory}");
                    Check(worst < 1, $"{story}: the mouth must close evenly, not jump {worst:F1} m");
                    for (int i = 0; i < 600; i++) Step();
                    double rest = Gap(); Check(ship.Passages == 1 && ship.Held.open && !ship.Held.taking && rest > 130 && rest < 2500, $"{story}: the ship must wait beyond an open mouth, not {rest:F0} m off; {ship.HeldStory}");
                    UnityEngine.Debug.Log($"Carried fold passed {story}: through in {steps * dt:F1} s, evenly to {worst:F2} m, resting {rest:F0} m beyond");
                }
                else
                {
                    var wait = ship.CaptureSimulation(); var hole = wait.held; hole.taking = false; wait.held = hole; ship.RestoreSimulation(wait);
                    for (int i = 0; i < 30; i++) Step();
                    double start = Gap(), worst = 0; for (int i = 0; i < 9000; i++) { Step(); worst = Math.Max(worst, Math.Abs(Gap() - start)); }
                    Check(ship.Passages == 0 && worst < 150, $"{story}: after five minutes the mouth had drifted {worst:F0} m; {ship.HeldStory}");
                    UnityEngine.Debug.Log($"Carried fold passed {story}: stayed within {worst:F1} m for five minutes");
                }
            }
        }
        /// <summary>A fold told to stay open can be flown through and back as often as its pilot likes, from rest or from an
        /// orbit, and leaves the ship somewhere safe when it closes.</summary>
        static void CheckHeldFold(float scale)
        {
            CheckHeldFoldCarries(scale);
            var settings = ScriptableObject.CreateInstance<GalaxyDefinition>(); settings.starSystems = 9;
            var authored = ScriptableObject.CreateInstance<PlanetSystemDefinition>(); authored.galaxy = settings;
            var system = authored.CreateScaledCopy(scale);
            var home = ScriptableObject.CreateInstance<PlanetDefinition>(); home.radius = 120000 * scale; home.gravitationalParameter = 9.81 * home.radius * home.radius;
            var galaxy = new GalaxyModel(system.galaxy, system, home, out var bodies); int reference = galaxy.NodeFor(home); const float dt = 1 / 30f;
            var planet = Array.Find(galaxy.Nodes, node => node.planet >= 0 && node.system == 1); var star = Array.Find(galaxy.Nodes, node => node.kind == CelestialKind.Star && node.system == 1);
            foreach (bool orbiting in new[] { false, true })
            foreach (var target in new[] { planet, star })
            {
                using var ship = new PlanetSpacecraft(home, StockShip(), (from, to, rotation) => true, galaxy, bodies);
                string story = $"×{scale} from {(orbiting ? "orbit" : "rest")} to {target.name}";
                void Step(Vector3 thrust = default) { galaxy.Publish(galaxy.Time + dt, bodies); ship.Integrate(dt, thrust, default, simulationEndTime: galaxy.Time); }
                Double3 Gap(out bool beyond)
                {
                    Check(ship.TryFoldMouth(out var mouth) && mouth.held, $"{story}: the mouth must be in sight after {ship.Passages} crossings; {ship.HeldStory}"); beyond = mouth.behind;
                    return mouth.position.RelativeTo(galaxy.Origin.Add(galaxy.Current[reference].position + ship.Pose.position));
                }
                double r = home.radius * 4; var speed = orbiting ? Math.Sqrt(home.gravitationalParameter / r) : 0;
                ship.RestoreSimulation(new PlanetShipSimulationSnapshot { fold = new ShipFoldState { target = target.stableId, charge = .995f, hold = true }, assist = !orbiting, pose = new SpacePose { position = new Double3(0, r, 0), linearVelocity = new Double3(speed, 0, 0), rotation = Quaternion.Euler(20, 50, 0) } });
                if (orbiting) { ship.ToggleOrbitalVelocityHold(); Check(ship.OrbitalVelocityHoldEnabled, story + ": " + ship.OrbitalVelocityAssistStatus); }
                for (int i = 0; i < 600 && !ship.Held.open; i++) Step();
                Check(ship.Held.open && ship.FoldRefusal(planet.stableId) != null, story + ": the fold must open and stay open");
                var wait = ship.CaptureSimulation(); var hole = wait.held; hole.taking = false; wait.held = hole; ship.RestoreSimulation(wait);
                for (int i = 0; i < 30; i++) Step();
                Check(Math.Abs(Gap(out _).Magnitude - 900) < 5, $"{story}: the mouth must open 900 m ahead, not {Gap(out _).Magnitude:F0}");
                for (int i = 0; i < 1800; i++) Step();
                double wandered = Math.Abs(Gap(out bool far).Magnitude - 900);
                Check(ship.Passages == 0 && !far && wandered < 60, $"{story}: a minute later the mouth is {wandered:F1} m from where it opened, {ship.Passages} crossings");
                double loose = 0;
                for (int pass = 1; pass <= 4; pass++)
                {
                    // Turned to face it, as a pilot would.
                    var facing = ship.CaptureSimulation(); facing.pose.rotation = Quaternion.LookRotation(Gap(out _).Float.normalized); facing.angularVelocity = default; facing.assist = true;
                    ship.RestoreSimulation(JsonUtility.FromJson<PlanetShipSimulationSnapshot>(JsonUtility.ToJson(facing)));
                    for (int i = 0; i < 3000 && ship.Passages < pass; i++) Step(Vector3.forward);
                    Check(ship.Passages == pass, $"{story}: crossing {pass} never happened, {Gap(out _).Magnitude:F0} m off");
                    for (int i = 0; i < 450; i++) Step();
                    var rest = Gap(out far); for (int i = 0; i < 30; i++) Step(); loose = Math.Max(loose, (Gap(out _) - rest).Magnitude);
                    Check(far == (pass % 2 == 1) && ship.Passages == pass && rest.Magnitude > 130 && rest.Magnitude < 2500, $"{story}: crossing {pass} ended {rest.Magnitude:F0} m from the {(far ? "far" : "near")} mouth");
                }
                Check(loose < 1, $"{story}: assist must keep the ship still beside the mouth, not moving {loose:F2} m/s");
                // End on the far side.
                var last = ship.CaptureSimulation(); last.pose.rotation = Quaternion.LookRotation(Gap(out _).Float.normalized); last.angularVelocity = default; ship.RestoreSimulation(last);
                for (int i = 0; i < 3000 && ship.Passages < 5; i++) Step(Vector3.forward);
                for (int i = 0; i < 300; i++) Step();
                int centre = ship.Held.far.node; Double3 Radial() => galaxy.Current[reference].position + ship.Pose.position - galaxy.Current[centre].position;
                bool timed = orbiting; if (!timed) ship.HoldFolds(false);
                int waited = 0; for (; waited < 18600 && ship.Held.open; waited++) Step();
                Check(!ship.Held.open && (timed || waited < 150) && !ship.TryFoldMouth(out _) && ship.FoldRefusal(planet.stableId) != null, $"{story}: the wormhole must close {(timed ? "when its time is up" : "when told to")}, not after {waited * dt:F0} s");
                Check(ship.OrbitalVelocityHoldEnabled, story + ": the ship must be left in an orbit, " + ship.OrbitalVelocityAssistStatus);
                double height = Radial().Magnitude, worst = 0; for (int i = 0; i < 9000; i++) { Step(); worst = Math.Max(worst, Math.Abs(Radial().Magnitude / height - 1)); }
                Check(worst < .02, $"{story}: the orbit wandered {worst:P1}");
                UnityEngine.Debug.Log($"Held fold passed {story}: five crossings, mouth wandered {wandered:F1} m, still to {loose:F3} m/s, closed after {waited * dt:F0} s, orbit within {worst:P2}");
            }
        }
        /// <summary>The view through a mouth must change by the same small amount every step, right through the middle.</summary>
        static void CheckThroat()
        {
            const double step = .02; double before = -Wormhole.Depth(3), most = 0, least = 9;
            for (double at = -2 + step; at <= 2; at += step)
            {
                double depth = Math.Sign(at) * Wormhole.Depth(1 + Math.Abs(at)), moved = depth - before; before = depth;
                most = Math.Max(most, moved / step); least = Math.Min(least, moved / step);
            }
            Check(least > .9 && most < 2.1, $"The throat must pass evenly, not at {least:F2} to {most:F2} of the ship's speed");
            Check(Wormhole.Width(1) == 1 && Math.Abs(Wormhole.Width(8) / 8 - 1) < .02, "A mouth must look its size from afar and be one radius wide in the middle");
        }
        /// <summary>A fold to any star, alone or in a pair, has to end in an orbit that lasts.</summary>
        static void CheckStarFold(float scale)
        {
            var settings = ScriptableObject.CreateInstance<GalaxyDefinition>();
            settings.starSystems = 9;
            var authored = ScriptableObject.CreateInstance<PlanetSystemDefinition>();
            authored.galaxy = settings;
            var system = authored.CreateScaledCopy(scale);
            var home = ScriptableObject.CreateInstance<PlanetDefinition>();
            home.radius = 120000 * scale;
            home.gravitationalParameter = 9.81 * home.radius * home.radius;
            var galaxy = new GalaxyModel(system.galaxy, system, home, out var bodies);
            int reference = galaxy.NodeFor(home); bool lone = false, pair = false;
            foreach (var star in galaxy.Nodes)
            {
                if (star.kind != CelestialKind.Star || star.system == 0) continue;
                bool two = star.semiMajor > 0;
                if (two ? pair : lone) continue;
                if (two) pair = true; else lone = true;
                foreach (float strain in new[] { 0f, .8f })
                {
                    using var ship = new PlanetSpacecraft(home, StockShip(), (from, to, rotation) => true, galaxy, bodies);
                    int centre = two ? star.parent : star.id;
                    Double3 Radial() => galaxy.Current[reference].position + ship.Pose.position - galaxy.Current[centre].position;
                    void Step(float dt) { galaxy.Publish(galaxy.Time + dt, bodies); ship.Integrate(dt, default, default, simulationEndTime: galaxy.Time); }
                    var ready = new PlanetShipSimulationSnapshot { fold = new ShipFoldState { strain = strain }, assist = true, pose = new SpacePose { position = new Double3(0, home.radius * 4, 0), rotation = Quaternion.identity } };
                    ship.RestoreSimulation(ready);
                    Check(ship.EngageFold(star.stableId, out var refused), refused);
                    for (int i = 0; i < 20000 && ship.Fold.Active; i++) Step(.05f);
                    Check(ship.TryFoldMouth(out var astern) && astern.behind && astern.radius > 120, "The mouth must stay open behind the ship");
                    var exit = astern.position.RelativeTo(galaxy.Origin.Add(galaxy.Current[reference].position + ship.Pose.position)); double apart = exit.Magnitude;
                    Check(Math.Abs(apart / astern.radius - 1) < .1 && Vector3.Dot(exit.Float.normalized, ship.Pose.rotation * Vector3.forward) < -.99f, $"The ship must leave the mouth's surface with the mouth astern, not {apart:F0} m off");
                    double start = Radial().Magnitude, low = start, high = start;
                    Check(ship.Passages == 1 && ship.OrbitalVelocityHoldEnabled && ship.FoldOutage == strain > .5f, $"A fold to {star.name} must come out holding an orbit");
                    double g = galaxy.Nodes[centre].EffectiveMu(start) / (start * start), period = 2 * Math.PI * Math.Sqrt(start / g);
                    Step(.05f);
                    Check(ship.OrbitalVelocityHoldEnabled && ship.HoldingStar, "The hold must not let go for a passing planet");
                    ship.RestoreSimulation(JsonUtility.FromJson<PlanetShipSimulationSnapshot>(JsonUtility.ToJson(ship.CaptureSimulation())));
                    var first = Radial() * (1 / Radial().Magnitude); double turned = 0; int steps = (int)(Math.Min(period * 1.1, 3600) / .05);
                    for (int i = 0; i < steps; i++)
                    {
                        Step(.05f); double r = Radial().Magnitude; low = Math.Min(low, r); high = Math.Max(high, r);
                        if (i % 200 == 0) { var now = Radial() * (1 / Radial().Magnitude); turned += Math.Acos(Math.Max(-1, Math.Min(1, first.x * now.x + first.y * now.y + first.z * now.z))); first = now; }
                    }
                    Check(ship.OrbitalVelocityHoldEnabled && low > start * .97 && high < start * 1.03, $"The orbit round {star.name} wandered {low / start:F3}-{high / start:F3}, hold {ship.OrbitalVelocityHoldEnabled}: {ship.OrbitalVelocityAssistStatus}");
                    Check(!ship.TryFoldMouth(out _), "The mouth must close behind the ship");
                    Check(turned > .15, $"The ship must travel round {star.name}, not hang there: {turned:F2} rad");
                    UnityEngine.Debug.Log($"Star fold passed ×{scale}: {(two ? "pair" : "single")}, strain {strain}, {start / star.radius:F0} star radii, pull {g:F0} m/s², period {period / 60:F0} min, went {turned * 57.3:F0}°, radius {low / start:F4}-{high / start:F4}, name {ship.OrbitalVelocityAssistStatus.Split('\n')[0]}");
                }
            }
            Check(lone && pair, "Both kinds of system must be tried");
        }
        static void CheckWormhole(float scale)
        {
            var settings = ScriptableObject.CreateInstance<GalaxyDefinition>();
            settings.starSystems = 9;
            var authored = ScriptableObject.CreateInstance<PlanetSystemDefinition>();
            authored.galaxy = settings;
            var system = authored.CreateScaledCopy(scale);
            var home = ScriptableObject.CreateInstance<PlanetDefinition>();
            home.radius = 120000 * scale;
            home.gravitationalParameter = 9.81 * home.radius * home.radius;
            var galaxy = new GalaxyModel(system.galaxy, system, home, out var bodies);
            int reference = galaxy.NodeFor(home);
            Check(galaxy.MouthNodes.Length == 4, $"Nine systems must have two pairs, not {galaxy.MouthNodes.Length / 2f}");
            for (int i = 0; i < galaxy.MouthNodes.Length; i++)
            {
                var end = galaxy.Nodes[galaxy.MouthNodes[i]];
                Check(end.id == galaxy.Nodes.Length - galaxy.WhiteNodes.Length - galaxy.MouthNodes.Length + i && galaxy.Nodes[end.partner].partner == end.id && galaxy.Nodes[end.partner].system != end.system, "Mouths must come last, in pairs, between systems");
                foreach (int node in galaxy.PlanetNodes) if (galaxy.Nodes[node].system == end.system)
                    Check((galaxy.Current[node].position - galaxy.Current[end.id].position).Magnitude > galaxy.Nodes[node].radius * 20, "A mouth must stay clear of planets");
                foreach (int node in galaxy.HoleNodes) if (galaxy.Nodes[node].system == end.system)
                    Check((galaxy.Current[node].position - galaxy.Current[end.id].position).Magnitude > galaxy.Nodes[node].radius * 60, "A mouth must stay clear of the hole");
            }
            var mouth = galaxy.Nodes[galaxy.MouthNodes[0]]; var far = galaxy.Nodes[mouth.partner];
            Check(mouth.system == 0, "The home system must have a mouth");
            using var ship = new PlanetSpacecraft(home, StockShip(), (from, to, rotation) => true, galaxy, bodies);
            Double3 From(int node) => galaxy.Current[reference].position + ship.Pose.position - galaxy.Current[node].position;
            Double3 Relative(int node) => galaxy.Current[reference].velocity + ship.Pose.linearVelocity - galaxy.Current[node].velocity;
            void Place(int node, Double3 offset, Double3 velocity, Quaternion rotation, bool assist = false) => ship.RestoreSimulation(new PlanetShipSimulationSnapshot
            {
                assist = assist,
                pose = new SpacePose { position = galaxy.Current[node].position + offset - galaxy.Current[reference].position, linearVelocity = galaxy.Current[node].velocity + velocity - galaxy.Current[reference].velocity, rotation = rotation }
            });
            void Step(float dt) { galaxy.Publish(galaxy.Time + dt, bodies); ship.Integrate(dt, default, default, simulationEndTime: galaxy.Time); }

            foreach (double speed in new[] { 3.0, 120, 9000 })
            {
                var side = new Double3(new Vector3(.5f, .3f, -.8f).normalized);
                var velocity = side * -speed + new Double3(0, speed * .02, 0);
                Place(mouth.id, side * (mouth.radius + speed), velocity, Quaternion.LookRotation(-side.Float));
                double entered = 0;
                for (int i = 0; i < 400 && ship.Passages == 0; i++) { entered = Relative(mouth.id).Magnitude; Step(.05f); }
                double apart = From(far.id).Magnitude / far.radius, kept = Relative(far.id).Magnitude;
                Check(ship.Passages == 1 && apart < 1.01 + speed * .06 / far.radius, $"At {speed} m/s the ship must come out at the far mouth, not {apart:F2} radii off, {ship.Passages} crossings");
                Check(Math.Abs(kept - entered) < entered * .001 + .1, $"Speed {entered:F2} became {kept:F2}");
                Check(Vector3.Dot(ship.Pose.rotation * Vector3.forward, From(far.id).Float.normalized) > .9f, "The bow must point away from the far mouth");
                // Slower than the mouth's own pull lets go of, a drifting ship swings back through, as it should.
                if (speed < 1000) continue;
                for (int i = 0; i < 100; i++) Step(.05f);
                Check(ship.Passages == 1, "The ship must not fall straight back");
            }

            var toward = new Double3(new Vector3(.2f, .9f, .4f).normalized);
            Place(mouth.id, toward * (mouth.radius * 400), default, Quaternion.LookRotation(-toward.Float), true);
            for (int i = 0; i < 200; i++) Step(.05f);
            // The mouth has moved on along its orbit while the ring charged.
            var aimed = ship.CaptureSimulation();
            aimed.pose.rotation = Quaternion.LookRotation(-From(mouth.id).Float.normalized);
            ship.RestoreSimulation(aimed);
            for (int i = 0; i < 2000 && (i == 0 || ship.CruiseActive); i++)
            {
                galaxy.Publish(galaxy.Time + .05f, bodies);
                ship.StepSimulation(.05f, default, default, false, false, false, false, false, cruise: true, endTime: galaxy.Time);
            }
            double stopped = From(mouth.id).Magnitude / mouth.radius;
            Check(!ship.CruiseActive && ship.Passages == 0 && stopped > 2.5 && stopped < 3.3, $"Held warp must end at three radii, not {stopped:F2}");

            var parking = new PlanetShipSimulationSnapshot { assist = true, pose = new SpacePose { position = new Double3(0, home.radius * 1.6, 0), rotation = Quaternion.identity } };
            ship.RestoreSimulation(parking);
            foreach (var (from, to) in new[] { (mouth, far), (far, mouth) })
            {
                int already = ship.Passages; double began = galaxy.Time;
                Check(ship.EngageNavigation(from.stableId, false, out var reason), reason);
                for (int i = 0; i < 400000 && ship.Navigation.Active && ship.Passages == already; i++) Step(.05f);
                Check(ship.Passages == already + 1, $"Autopilot to {from.name} ended in {ship.Navigation.phase}: {ship.Navigation.message}, {From(from.id).Magnitude / from.radius:F1} radii off");
                UnityEngine.Debug.Log($"Crossing passed ×{scale}: to {from.name} and through in {galaxy.Time - began:F0} s, out at {Relative(to.id).Magnitude:F0} m/s");
                for (int i = 0; i < 6000; i++) Step(.05f);
                Check(ship.Passages == already + 1 && Relative(to.id).Magnitude < 5 && From(to.id).Magnitude < to.radius * 40, $"Assist must stop the ship by the far mouth: {Relative(to.id).Magnitude:F1} m/s, {From(to.id).Magnitude / to.radius:F1} radii");
            }

            var target = Array.Find(galaxy.Nodes, node => node.planet >= 0 && node.system == far.system);
            var core = ship.FoldCore;
            Check(core.fault == null && core.chargeSeconds < 200, $"The stock core must charge: {core.fault}, {core.chargeSeconds:F0} s");
            Place(mouth.id, toward * (mouth.radius * 60), default, Quaternion.identity, true);
            Check(ship.EngageFold(target.stableId, out var refused), refused);
            Check(!ship.EngageFold(target.stableId, out _), "A charging core must refuse a second fold");
            Check(ship.CancelFold() && ship.Fold.strain == 0 && ship.EngageFold(target.stableId, out _), "Letting a charge go must cost nothing");
            double start = galaxy.Time; bool opened = false; string saved = null;
            for (int i = 0; i < 20000 && ship.Fold.Active; i++)
            {
                Step(.05f); opened |= ship.Fold.open;
                if (ship.Fold.open && saved == null)
                {
                    saved = JsonUtility.ToJson(ship.CaptureSimulation());
                    ship.RestoreSimulation(JsonUtility.FromJson<PlanetShipSimulationSnapshot>(saved));
                    var again = ship.CaptureSimulation(); var kept = JsonUtility.FromJson<PlanetShipSimulationSnapshot>(saved);
                    Check(again.fold.Equals(kept.fold) && again.fold.open && again.passages == kept.passages, "A half-made fold must survive a save");
                }
            }
            double height = From(target.id).Magnitude;
            Check(opened && ship.Passages == 1 && height > ship.NavigationBoundary(target.id, true) && height < target.radius * 3 + 60000, $"The fold must come out above {target.name}, not {height / target.radius:F2} radii off");
            Check(ship.OrbitalVelocityHoldEnabled && ship.Fold.strain > .2f && ship.Fold.strain < MassiveArmy.Industrial.ShipFold.Damaged, "A fresh core must hand over a held orbit");
            UnityEngine.Debug.Log($"Fold passed ×{scale}: {(galaxy.Nodes[mouth.id].system)} to {target.system} in {galaxy.Time - start:F0} s, core fills in {core.chargeSeconds:F0} s");
            for (int i = 0; i < 6000; i++) Step(.05f);
            Check(Math.Abs(From(target.id).Magnitude / height - 1) < .02, $"The orbit must hold: {height:F0} m became {From(target.id).Magnitude:F0}");
            Check(ship.FoldRefusal(target.stableId) == null, "Five minutes must cool the core: " + ship.FoldRefusal(target.stableId));

            // Worn out: the same fold is rough, but the ship is still in a safe orbit when its drives return.
            var worn = ship.CaptureSimulation(); var state = worn.fold; state.strain = .8f; worn.fold = state; ship.RestoreSimulation(worn);
            var back = galaxy.Nodes[reference];
            Check(ship.EngageFold(back.stableId, out refused), refused);
            for (int i = 0; i < 20000 && ship.Fold.Active; i++) Step(.05f);
            Check(ship.Passages == 2 && ship.Fold.surges == 1 && ship.FoldOutage && ship.EnginePower == 0 && ship.WarpCharge == 0, "A damaged core must black out the drives");
            Check(ship.FoldRefusal(target.stableId) != null, "A locked core must refuse");
            double low = double.MaxValue;
            for (int i = 0; i < 12000; i++) { Step(.05f); low = Math.Min(low, From(reference).Magnitude); }
            Check(!ship.FoldOutage && ship.EnginePower > 0 && low > home.radius * 1.02, $"The rough arrival must not fall: lowest {low / home.radius:F3} radii");

            var spilled = ship.CaptureSimulation(); state = default; state.target = target.stableId; state.charge = .9f; spilled.fold = state;
            var bare = StockShip(); bare.blueprint.parts.RemoveAll(part => part.part == "reactor");
            using var dark = new PlanetSpacecraft(home, bare, (from, to, rotation) => true, galaxy, bodies);
            dark.RestoreSimulation(spilled); dark.Integrate(.05f, default, default, simulationEndTime: galaxy.Time);
            Check(!dark.Fold.Active && dark.Fold.strain > .25f && dark.Fold.cooldown > 0, "Losing power part way must strain the core");
        }
        static MassiveArmy.Industrial.ShipAssembly fitted;
        static MassiveArmy.Industrial.ShipAssembly StockShip()
        {
            var ship = new MassiveArmy.Industrial.ShipAssembly { id = 1, owner = 1 };
            ship.Refit();
            return ship;
        }
        static void CheckRing()
        {
            var settings = ScriptableObject.CreateInstance<GalaxyDefinition>();
            settings.starSystems = 3;
            settings.planetsPerSystem = 3;
            var authored = ScriptableObject.CreateInstance<PlanetSystemDefinition>();
            authored.galaxy = settings;
            var system = authored.CreateScaledCopy(1);
            var home = ScriptableObject.CreateInstance<PlanetDefinition>();
            home.radius = 120000;
            home.gravitationalParameter = 9.81 * home.radius * home.radius;
            var galaxy = new GalaxyModel(system.galaxy, system, home, out var bodies);
            var craft = StockShip();
            using var ship = new PlanetSpacecraft(home, craft, (from, to, rotation) => true, galaxy, bodies);
            var start = new PlanetShipSimulationSnapshot { assist = true, pose = new SpacePose { position = new Double3(0, home.radius + 200000, 0), rotation = Quaternion.identity } };
            void Cruise(float seconds) => ship.StepSimulation(seconds, default, default, false, false, false, false, false, cruise: true);
            void Wait(float seconds) => ship.StepSimulation(seconds, default, default, false, false, false, false, false);
            void Cut(string part) { foreach (var fitting in craft.blueprint.parts) if (fitting.part.StartsWith(part)) fitting.off = true; craft.revision++; }
            void Mend() { foreach (var fitting in craft.blueprint.parts) fitting.off = false; craft.revision++; }

            // Lift jets push up, only up, and the same on every machine.
            {
                using var mirror = new PlanetSpacecraft(home, StockShip(), (from, to, rotation) => true, galaxy, bodies);
                foreach (bool assist in new[] { false, true })
                {
                    (double up, double ahead) Gain(PlanetSpacecraft flown, Vector3 thrust)
                    {
                        var at = JsonUtility.FromJson<PlanetShipSimulationSnapshot>(JsonUtility.ToJson(start)); at.assist = assist; flown.RestoreSimulation(at);
                        for (int i = 0; i < 15; i++) flown.StepSimulation(1f / 30, thrust, default, false, false, false, false, false);
                        return (flown.Pose.linearVelocity.y, flown.Pose.linearVelocity.z);
                    }
                    var climb = Gain(ship, Vector3.up); var forward = Gain(ship, Vector3.forward); var copy = Gain(mirror, Vector3.up);
                    Cut("lift"); var bare = Gain(ship, Vector3.up); var plain = Gain(ship, Vector3.forward); Mend();
                    Check(climb.up > bare.up + 5, $"Lift jets must quicken a climb, assist {assist}: {climb.up:F1} against {bare.up:F1} m/s");
                    Check(Math.Abs(forward.ahead - plain.ahead) < .5, $"Lift jets must not push forwards, assist {assist}: {forward.ahead:F1} against {plain.ahead:F1} m/s");
                    Check(climb == copy, "Client and server must climb alike");
                    UnityEngine.Debug.Log($"Lift jets passed, assist {assist}: {climb.up:F1} m/s up after half a second, {bare.up:F1} without");
                }
            }

            // A tap of the warp key with the nose down once dropped an orbiting ship onto the atmosphere.
            foreach (double height in new[] { 200000d, 700000d, PlanetSpacecraft.WarpClearance * .9 })
                foreach (bool assist in new[] { true, false })
                {
                    var low = JsonUtility.FromJson<PlanetShipSimulationSnapshot>(JsonUtility.ToJson(start)); low.warpCharge = 1; low.assist = assist;
                    low.pose.position = new Double3(0, home.radius + height, 0);
                    low.pose.rotation = Quaternion.LookRotation(Vector3.down, Vector3.forward);
                    ship.RestoreSimulation(low);
                    for (int i = 0; i < 20; i++) Cruise(1f / 30);
                    Check(!ship.CruiseActive && (ship.Pose.position - low.pose.position).Magnitude < 1000, $"Warp towards the planet from {height / 1000:F0} km must not move the ship");
                    var level = ship.CaptureSimulation(); level.pose.rotation = Quaternion.identity;
                    ship.RestoreSimulation(level);
                    Cruise(1f / 30);
                    Check(!ship.CruiseActive, "Turning away with the key held must not start a warp");
                    Wait(1f / 30); Cruise(1f / 30);
                    Check(ship.CruiseActive, "Warp must start once the way ahead is clear");
                }
            var afar = JsonUtility.FromJson<PlanetShipSimulationSnapshot>(JsonUtility.ToJson(start)); afar.warpCharge = 1;
            afar.pose.position = new Double3(0, home.radius + PlanetSpacecraft.WarpClearance * 3, 0);
            afar.pose.rotation = Quaternion.LookRotation(Vector3.down, Vector3.forward);
            ship.RestoreSimulation(afar);
            Cruise(1f / 30);
            Check(ship.CruiseActive, "Warp towards a distant planet must still work");
            for (int i = 0; i < 60 && ship.CruiseActive; i++) Cruise(1f / 30);
            Check(!ship.CruiseActive && ship.Pose.position.Magnitude > home.radius + 6000, "Warp must still stop above the planet");

            ship.RestoreSimulation(start);
            Cruise(.1f);
            Check(!ship.CruiseActive, "An empty ring must not engage warp");
            Wait((float)craft.Deck.field.chargeSeconds + .1f);
            Check(ship.WarpReady, "The ring must fill from spare power");
            Cruise(.1f);
            Check(ship.CruiseActive && ship.WarpCharge == 0, "A full ring engages warp and spends its charge");
            Cruise(1);
            Check(ship.CruiseActive, "Held warp must last while the bubble has power");
            var half = ship.CaptureSimulation();
            Cut("coil");
            Cruise(.1f);
            Check(!ship.CruiseActive && ship.Pose.linearVelocity.Magnitude < 1000, "Losing the ring must drop the ship out of warp at its old speed");
            Mend();
            ship.RestoreSimulation(JsonUtility.FromJson<PlanetShipSimulationSnapshot>(JsonUtility.ToJson(half)));
            Wait(1);
            Check(!ship.WarpReady && ship.WarpCharge > 0, "The ring must refill between warps");
            var kept = JsonUtility.FromJson<PlanetShipSimulationSnapshot>(JsonUtility.ToJson(ship.CaptureSimulation()));
            Check(Mathf.Approximately(kept.warpCharge, ship.WarpCharge), "Charge must survive a snapshot");

            string target = null;
            foreach (int index in galaxy.PlanetNodes)
                if (galaxy.Nodes[index].system != 0 && ship.TryPlotNavigation(galaxy.Nodes[index].stableId, false, out var plan, out _) && plan.hybrid) { target = galaxy.Nodes[index].stableId; break; }
            Check(target != null, "The ring must allow a warp course");
            Cut("coil");
            bool plotted = ship.TryPlotNavigation(target, false, out var slow, out var reason);
            Check(plotted ? !slow.hybrid && slow.message.Contains("ring") : reason.Contains("ring"), "A course without the ring must be conventional or refused, and say why");
            Mend();
            ship.RestoreSimulation(start);
            Check(ship.EngageNavigation(target, false, out reason), reason);
            Cut("coil");
            galaxy.Publish(galaxy.Time + .05f, bodies);
            ship.Integrate(.05f, default, default, simulationEndTime: galaxy.Time);
            Check(ship.Navigation.phase == NavigationPhase.Faulted && ship.Navigation.message.Contains("ring"), "The autopilot must stop and say so when the ring fails before a jump");
            Mend();
        }

        public static void RunTableRenderBatch()
        {
            const int size = 384;
            var scene = UnityEditor.SceneManagement.EditorSceneManager.NewPreviewScene();
            var oldTarget = RenderTexture.active;
            var output = new RenderTexture(size,size,24,RenderTextureFormat.ARGBHalf);
            var pixels = new Texture2D(size,size,TextureFormat.RGBA32,false,true);
            var surfaceMaterial = new Material(Resources.Load<Shader>("MassiveArmy/NavigationPlanetPreview"));
            var previewBody = ScriptableObject.CreateInstance<PlanetDefinition>();
            var markerMaterial = new Material(Resources.Load<Shader>("MassiveArmy/NavigationHologram"));
            var settlementMesh = new Mesh();
            var land = new Texture2DArray(4,4,6,TextureFormat.RGBA32,false,true);
            var sea = new Texture2DArray(4,4,6,TextureFormat.RGBA32,false,true);
            try
            {
                ShipNavigationStation.BindGlobeMaterial(surfaceMaterial);
                PlanetDevelopment.BindSurface(surfaceMaterial,previewBody);
                output.Create();
                var cameraObject = new GameObject("Table validation camera");
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(cameraObject,scene);
                var camera = cameraObject.AddComponent<Camera>();
                camera.enabled = false;
                camera.scene = scene;
                camera.targetTexture = output;
                var hd = cameraObject.AddComponent<HDAdditionalCameraData>();
                hd.clearColorMode = HDAdditionalCameraData.ClearColorMode.Color;
                hd.backgroundColorHDR = Color.black;
                var table = new GameObject("Table validation fixture");
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(table,scene);
                table.transform.SetPositionAndRotation(new Vector3(7,3,-11),Quaternion.Euler(4,31,2));
                int CountPixels(Func<Color32,bool> match)
                {
                    RenderPipeline.SubmitRenderRequest(camera,new RenderPipeline.StandardRequest { destination = output });
                    RenderTexture.active = output;
                    pixels.ReadPixels(new Rect(0,0,size,size),0,0);
                    int count = 0;
                    foreach (var pixel in pixels.GetPixels32()) if (match(pixel)) count++;
                    return count;
                }
                using (var lines = new NavigationTableLines(table.transform,1.3f,1.65f))
                {
                    lines.Begin();
                    lines.Add(new Vector3(-1,.25f,-.3f),new Vector3(1,.25f,-.3f),new Color(1,.12f,.7f),5);
                    var centre = new Vector3(0,.25f,.35f);
                    for (int i=0;i<48;i++)
                    {
                        Vector3 Point(int index)
                        {
                            float angle = index * Mathf.PI * 2 / 48;
                            return centre + new Vector3(Mathf.Cos(angle),0,Mathf.Sin(angle)) * .48f;
                        }
                        lines.Add(Point(i),Point(i+1),new Color(.05f,.85f,1),3);
                    }
                    lines.Finish(1);
                    foreach (float eyeHeight in new[] { 2.75f, .82f })
                    {
                        camera.transform.position = table.transform.TransformPoint(new Vector3(0,eyeHeight,-3.2f));
                        camera.transform.LookAt(table.transform.TransformPoint(Vector3.up * .24f));
                        int traces = CountPixels(c => c.r > 95 && c.b > 70 && c.r > c.g * 2);
                        int rings = CountPixels(c => c.b > 95 && c.g > 70 && c.g > c.r * 2);
                        Check(traces > 80 && rings > 80,$"Table lines missing at camera height {eyeHeight}: {traces} route pixels, {rings} orbit pixels");
                        UnityEngine.Debug.Log($"Navigation table at camera height {eyeHeight}: {traces} route pixels, {rings} ring pixels.");
                    }
                }

                var paint = new Color[16];
                void Fill(Texture2DArray texture,float height)
                {
                    Array.Fill(paint,new Color(0,0,0,height));
                    for (int face=0;face<6;face++) texture.SetPixels(paint,face);
                    texture.Apply();
                }
                Fill(land,1);
                Fill(sea,0);
                var globe = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                globe.transform.SetParent(table.transform,false);
                globe.transform.localPosition = Vector3.up * .66f;
                globe.transform.localScale = Vector3.one * 1.12f;
                globe.GetComponent<MeshRenderer>().sharedMaterial = surfaceMaterial;
                camera.transform.position = table.transform.TransformPoint(new Vector3(0,2.75f,-3.2f));
                camera.transform.LookAt(globe.transform.position);
                var globeProperties = new MaterialPropertyBlock();
                globeProperties.SetFloat("_PlanetRadius",120000);
                globeProperties.SetFloat("_PlanetHeight",1000);
                globeProperties.SetFloat("_PlanetOcean",.5f);
                var display = globe.GetComponent<MeshRenderer>();
                globeProperties.SetTexture("_PreviewSurface",land);
                display.SetPropertyBlock(globeProperties);
                int colouredLand = CountPixels(c => c.r > 60 && (c.r > c.b * 1.15f || c.g > c.b * 1.15f));
                var landCentre = pixels.GetPixel(size/2,size/2);
                globeProperties.SetTexture("_PreviewSurface",sea);
                display.SetPropertyBlock(globeProperties);
                int blueOcean = CountPixels(c => c.b > 25 && c.b > c.r + 10 && c.b >= c.g);
                var seaCentre = pixels.GetPixel(size/2,size/2);
                int staleLand = CountPixels(c => c.r > 60 && (c.r > c.b * 1.15f || c.g > c.b * 1.15f));
                Check(colouredLand > 100 && blueOcean > 100 && staleLand < colouredLand * .1f,
                    $"Globe did not switch surface materials: {colouredLand} land, {blueOcean} ocean, {staleLand} stale land pixels. Centre: {landCentre} to {seaCentre}");

                var markers = new GameObject("Navigation settlement marker fixture");
                markers.transform.SetParent(table.transform,false);
                markers.transform.localPosition = globe.transform.localPosition;
                markers.AddComponent<MeshFilter>().sharedMesh = settlementMesh;
                markers.AddComponent<MeshRenderer>().sharedMaterial = markerMaterial;
                markerMaterial.SetMatrix("_ObjectToTable",Matrix4x4.Translate(markers.transform.localPosition));
                markerMaterial.SetVector("_Projection",new Vector4(1.3f,1.65f,1,2.3f));
                markerMaterial.SetColor("_Tint",new Color(1,.58f,.12f,1));
                markerMaterial.SetColor("_Secondary",new Color(1,.58f,.12f,1));
                var facing = table.transform.InverseTransformDirection(camera.transform.position - globe.transform.position).normalized;
                var site = new SurvivalSettlementSite { Direction = facing, IsCapital = true };
                ShipNavigationStation.WriteSettlementMesh(settlementMesh,new[] { site });
                int visible = CountPixels(c => c.r > 45 && c.r > c.b * 1.15f);
                site.Direction = -facing;
                settlementMesh.Clear();
                ShipNavigationStation.WriteSettlementMesh(settlementMesh,new[] { site });
                int hidden = CountPixels(c => c.r > 45 && c.r > c.b * 1.15f);
                Check(visible > 0 && hidden == 0,$"Settlement marker depth failed: {visible} front pixels, {hidden} rear pixels");
                UnityEngine.Debug.Log($"Navigation table render passed. Globe changed from {colouredLand} land pixels to {blueOcean} ocean pixels. Settlement marker: {visible} front pixels, {hidden} rear pixels.");

                var rotation = Quaternion.Euler(15,35,-20);
                var radial = (facing + Vector3.right * .22f).normalized;
                var target = globe.transform.position + table.transform.TransformDirection(radial * .56f);
                var expected = Quaternion.Inverse(rotation) * radial;
                float previousRadius = 0;
                foreach (float zoom in new[] { .85f, 1f, 2.6f })
                {
                    camera.transform.position = table.transform.TransformPoint(ShipNavigationStation.GlobeEyeAtZoom(zoom));
                    camera.transform.LookAt(globe.transform.position);
                    var screen = camera.WorldToScreenPoint(target);
                    var ray = camera.ScreenPointToRay(screen);
                    var origin = table.transform.InverseTransformDirection(ray.origin - globe.transform.position);
                    var forward = table.transform.InverseTransformDirection(ray.direction);
                    Check(ShipNavigationStation.TryPickGlobeSurface(origin,forward,rotation,out var picked) &&
                        Vector3.Distance(picked,expected) < .0001f, $"Globe landing point drifted at zoom {zoom}");
                    float radius = Vector2.Distance(screen,camera.WorldToScreenPoint(globe.transform.position));
                    Check(radius > previousRadius,$"Globe failed to enlarge at zoom {zoom}");
                    previousRadius = radius;
                }
                UnityEngine.Debug.Log("Globe zoom passed at minimum, default and maximum magnification.");

                const float radiusMetres = 12000000, localScale = 1024;
                var nearbySite = Quaternion.AngleAxis(2000 / radiusMetres * Mathf.Rad2Deg,
                    Vector3.Cross(facing,Vector3.right).normalized) * facing;
                var displayed = ShipNavigationStation.MapGlobeDirection(nearbySite,facing,localScale);
                var nearbyScreen = camera.WorldToScreenPoint(globe.transform.position + table.transform.TransformDirection(displayed * .56f));
                var nearbyRay = camera.ScreenPointToRay(nearbyScreen);
                Check(ShipNavigationStation.TryPickGlobeSurface(
                    table.transform.InverseTransformDirection(nearbyRay.origin - globe.transform.position),
                    table.transform.InverseTransformDirection(nearbyRay.direction),Quaternion.identity,out var nearbyPicked,localScale),
                    "A site two kilometres from the settlement stays visible in regional view");
                float missedBy = CubeSphere.ArcDistance(nearbySite,nearbyPicked,radiusMetres);
                Check(missedBy < 5, $"Regional landing picker drifted by {missedBy:F2} m");

                // A close-up must use the actual height function even when the cached face is ocean.
                globeProperties.SetVector("_GlobeProjection",new Vector4(facing.x,facing.y,facing.z,localScale));
                globeProperties.SetFloat("_PlanetRadius",radiusMetres);
                globeProperties.SetFloat("_PlanetHeight",0);
                globeProperties.SetFloat("_PlanetOcean",-1);
                display.SetPropertyBlock(globeProperties);
                int regionalLand = CountPixels(c => c.r > 60 && (c.r > c.b * 1.15f || c.g > c.b * 1.15f));
                Check(regionalLand > 100,$"Regional terrain did not switch to the full height function ({regionalLand} land pixels)");
                UnityEngine.Debug.Log($"Regional globe zoom passed. A site 2 km from a settlement was picked within {missedBy:F2} m.");
            }
            finally
            {
                RenderTexture.active = oldTarget;
                UnityEditor.SceneManagement.EditorSceneManager.ClosePreviewScene(scene);
                UnityEngine.Object.DestroyImmediate(land);
                UnityEngine.Object.DestroyImmediate(sea);
                TerrainSurfaceLibrary.Unbind(surfaceMaterial);
                UnityEngine.Object.DestroyImmediate(surfaceMaterial);
                UnityEngine.Object.DestroyImmediate(previewBody);
                UnityEngine.Object.DestroyImmediate(markerMaterial);
                UnityEngine.Object.DestroyImmediate(settlementMesh);
                UnityEngine.Object.DestroyImmediate(pixels);
                UnityEngine.Object.DestroyImmediate(output);
            }
        }

        public static void RunSiteLandingBatch()
        {
            RunSiteLanding(1, false);
            RunSiteLanding(100, true);
            UnityEngine.Debug.Log("Navigation site landing passed: steady warp heading, early landing leveling, dry touchdown, obstruction abort and ocean hover.");
        }

        static void RunSiteLanding(float scale, bool ocean)
        {
            var settings = ScriptableObject.CreateInstance<GalaxyDefinition>();
            settings.starSystems = 2;
            settings.planetsPerSystem = 1;
            var authored = ScriptableObject.CreateInstance<PlanetSystemDefinition>();
            authored.galaxy = settings;
            var system = authored.CreateScaledCopy(scale);
            var home = ScriptableObject.CreateInstance<PlanetDefinition>();
            home.radius = 120000 * scale;
            home.gravitationalParameter = 9.81 * home.radius * home.radius;
            home.terrainHeight = 0;
            home.stampTerrain = false;
            home.oceanHeight = ocean ? 20 : -20;
            var galaxy = new GalaxyModel(system.galaxy, system, home, out var bodies);
            bool clear = true;
            using var ship = new PlanetSpacecraft(home, fitted, (from, to, rotation) => clear, galaxy, bodies);
            try
            {
                string id = galaxy.Nodes[galaxy.NodeFor(home)].stableId;
                var target = Vector3.up;
                var from = new Double3(new Vector3(300, home.radius, 150).normalized);
                var source = from * ((home.radius + (ocean ? 350.0 : 8.4)) / from.Magnitude);
                var forward = Vector3.ProjectOnPlane(Vector3.forward, from.Float).normalized;
                var initial = new PlanetShipSimulationSnapshot
                {
                    pose = new SpacePose { position = source, rotation = Quaternion.LookRotation(forward, ocean ? -from.Float : from.Float) },
                    assist = true, gear = true, landed = !ocean
                };
                void Complete(bool obstruct)
                {
                    clear = true;
                    ship.RestoreSimulation(initial);
                    Check(ship.EngageSiteLanding(id, target, out var reason), reason);
                    if(initial.landed)Check(ship.AutoFlightActive && !ship.Landed && ship.CaptureSimulation().autoTakeoff,
                        "Choosing a landing site from a parked ship must immediately start automatic takeoff");
                    bool reloaded = false;
                    for (int i = 0; i < 8000 && ship.Navigation.Active; i++)
                    {
                        double end = galaxy.Time + .05;
                        galaxy.Publish(end,bodies);
                        ship.StepSimulation(.05f,default,default,false,false,false,false,false,endTime:end);
                        if (!reloaded && ship.Navigation.phase == NavigationPhase.SurfaceFinal)
                        {
                            Check(Vector3.Dot(ship.Pose.rotation * Vector3.up, ship.Pose.position.Float.normalized) >= .97f,
                                "Final descent must start with the belly facing the planet");
                            var snapshot = JsonUtility.FromJson<PlanetShipSimulationSnapshot>(JsonUtility.ToJson(ship.CaptureSimulation()));
                            Check(snapshot.navigation.landingDirection == target && snapshot.navigation.surfaceWater == ocean && snapshot.autoFlight,
                                "Landing site and final descent must survive save/restore");
                            ship.RestoreSimulation(snapshot);
                            clear = !obstruct;
                            reloaded = true;
                        }
                    }
                    Check(reloaded, $"Final approach not reached: {ship.Navigation.phase}, {ship.Navigation.message}, {ship.Pose.position.Float}");
                    if (obstruct)
                    {
                        Check(ship.Navigation.phase == NavigationPhase.Faulted && !ship.Landed && ship.FlightAssistEnabled,
                            "An obstructed final approach must abort and stabilize");
                        return;
                    }
                    Check(ship.Navigation.phase == NavigationPhase.Arrived && ship.Landed != ocean && ship.FlightAssistEnabled,
                        $"Unexpected landing result: {ship.Navigation.phase}, {ship.Navigation.message}");
                    var position = ship.Pose.position;
                    Check(Math.Sqrt(position.x * position.x + position.z * position.z) < 1, "Arrival missed the selected site");
                    if (ocean)
                    {
                        double clearance = ship.GroundClearance;
                        for (int i = 0; i < 120; i++) ship.Integrate(.05f, default, default);
                        Check(clearance >= 60 && Math.Abs(clearance - ship.GroundClearance) < .1 && !ship.Landed,
                            "Pilot assist did not hold altitude above the ocean");
                    }
                }

                ship.RestoreSimulation(initial);
                Check(!ship.EngageSiteLanding(id, new Vector3(float.NaN,0,0), out _),
                    "Auto land must reject a nonfinite site");
                Complete(false);
                if (ocean) foreach (bool farSide in new[] { false, true })
                {
                    var shortcut = initial;
                    var direction = farSide ? Vector3.down : new Vector3(.012f, 1, 0).normalized;
                    shortcut.pose.position = new Double3(direction) * (home.radius + 30000);
                    shortcut.pose.rotation = Quaternion.LookRotation(Vector3.forward, -direction);
                    ship.RestoreSimulation(shortcut);
                    Check(ship.EngageSiteLanding(id, target, out var reason), reason);
                    bool usedLandingWarp = false, usedOverhead = false;
                    var warpRotation = Quaternion.identity;
                    for (int i = 0; i < 6000 && ship.Navigation.Active; i++)
                    {
                        double end = galaxy.Time + .05;
                        galaxy.Publish(end, bodies);
                        ship.StepSimulation(.05f,default,default,false,false,false,false,false,endTime:end);
                        if (ship.Navigation.phase == NavigationPhase.Warp)
                        {
                            var leg = ship.Navigation;
                            if (leg.warpProgress == 0)
                            {
                                warpRotation = ship.Pose.rotation;
                                var aim = (leg.warpExitOffset - leg.warpEntryOffset).Float.normalized;
                                Check(Vector3.Dot(warpRotation * Vector3.forward, aim) > .99f && leg.smoothWarp && leg.warpDuration >= 3,
                                    "Landing jumps launch facing down the corridor with the eased travel profile");
                            }
                            else Check(Quaternion.Angle(warpRotation, ship.Pose.rotation) < .08f,
                                "Landing jumps must hold their launch attitude through transit");
                        }
                        usedLandingWarp |= ship.Navigation.phase == NavigationPhase.Warp && ship.Navigation.warpLeg == NavigationWarpLeg.Landing;
                        usedOverhead |= ship.Navigation.phase == NavigationPhase.Warp && ship.Navigation.warpLeg == NavigationWarpLeg.LandingOverhead;
                    }
                    Check(usedLandingWarp && usedOverhead == farSide && ship.Navigation.phase == NavigationPhase.Arrived && !ship.Landed &&
                        Math.Sqrt(ship.Pose.position.x * ship.Pose.position.x + ship.Pose.position.z * ship.Pose.position.z) < 1,
                        $"Local approach (far side={farSide}, landing warp={usedLandingWarp}, overhead={usedOverhead}) ended in {ship.Navigation.phase}: {ship.Navigation.message}");
                }
                if (!ocean)
                {
                    Complete(true);
                    clear = true;
                    CheckWarpSiteLanding(ship, galaxy, bodies);
                }
            }
            finally
            {
                foreach (var body in bodies) UnityEngine.Object.DestroyImmediate(body);
                UnityEngine.Object.DestroyImmediate(system.galaxy);
                UnityEngine.Object.DestroyImmediate(system);
                UnityEngine.Object.DestroyImmediate(authored);
                UnityEngine.Object.DestroyImmediate(settings);
            }
        }

        static void CheckWarpSiteLanding(PlanetSpacecraft departingShip, GalaxyModel galaxy, PlanetDefinition[] bodies)
        {
            const float dt = .05f;
            var home = bodies[0];
            var destination = bodies[1];
            destination.stampTerrain = false;
            destination.terrainHeight = 0;
            destination.oceanHeight = -20;
            int from = galaxy.NodeFor(home), to = galaxy.NodeFor(destination);
            galaxy.Publish(0,bodies);
            var parked = new PlanetShipSimulationSnapshot {
                pose = new SpacePose { position = new Double3(0,home.radius+8.4,0), rotation = Quaternion.identity },
                landed = true, gear = true, assist = true
            };
            departingShip.RestoreSimulation(parked);
            Check(departingShip.EngageNavigation(galaxy.Nodes[from].stableId,false,out var launchReason),launchReason);
            Check(departingShip.CaptureSimulation().autoTakeoff && departingShip.AutoFlightActive && departingShip.Navigation.Active,
                "A parked ship must automatically launch when its orbital course is engaged");
            departingShip.RestoreSimulation(new PlanetShipSimulationSnapshot
            {
                pose = new SpacePose
                {
                    position = new Double3(0,home.radius + home.atmosphereHeight + 35000,0),
                    linearVelocity = new Double3(400,-30,120),
                    rotation = Quaternion.identity
                }
            });

            Check(departingShip.IsLocalOrbitReference(from) && !departingShip.IsLocalOrbitReference(to),
                "The globe must show the ship reference only on its departure planet");
            var targetDirection = (galaxy.Current[from].position + departingShip.Pose.position - galaxy.Current[to].position).Float.normalized;
            Check(departingShip.EngageSiteLanding(galaxy.Nodes[to].stableId,targetDirection,out var reason),reason);
            Check(departingShip.Navigation.hybrid,"Expected a warp leg in the site landing plan");
            bool warped = false;
            void Step(PlanetSpacecraft ship)
            {
                galaxy.Publish(galaxy.Time+dt,bodies);
                ship.StepSimulation(dt,default,default,false,false,false,false,false,endTime:galaxy.Time);
            }
            while (departingShip.Navigation.Active && galaxy.Time < 1800)
            {
                Step(departingShip);
                var state = departingShip.Navigation;
                warped |= state.phase == NavigationPhase.Warp;
                var relative = galaxy.Current[from].position + departingShip.Pose.position - galaxy.Current[to].position;
                if (warped && state.phase == NavigationPhase.Approach && relative.Magnitude < state.radius * 1.6) break;
            }
            Check(warped && departingShip.Navigation.phase == NavigationPhase.Approach,
                $"Warp leg ended in {departingShip.Navigation.phase}: {departingShip.Navigation.message}");
            var towardPlanet = (galaxy.Current[to].position - galaxy.Current[from].position - departingShip.Pose.position).Float.normalized;
            Check(Vector3.Dot(departingShip.Pose.rotation * Vector3.forward, towardPlanet) > .99f,
                "The destination must still be ahead as the interplanetary jump ends");

            var transferred = JsonUtility.FromJson<PlanetShipSimulationSnapshot>(JsonUtility.ToJson(departingShip.CaptureSimulation()));
            transferred.pose.position += galaxy.Current[from].position - galaxy.Current[to].position;
            transferred.pose.linearVelocity += galaxy.Current[from].velocity - galaxy.Current[to].velocity;
            using var arrivingShip = new PlanetSpacecraft(destination,fitted,(a,b,rotation)=>true,galaxy,bodies);
            arrivingShip.RestoreSimulation(transferred);
            Check(arrivingShip.IsLocalOrbitReference(to) && !arrivingShip.IsLocalOrbitReference(from),
                "The globe ship reference must move to the arrival planet");
            double limit = galaxy.Time + 1500;
            while (arrivingShip.Navigation.Active && galaxy.Time < limit)
            {
                Step(arrivingShip);
                if (arrivingShip.Navigation.phase == NavigationPhase.SurfaceFinal)
                    Check(Vector3.Dot(arrivingShip.Pose.rotation * Vector3.up, arrivingShip.Pose.position.Float.normalized) >= .97f,
                        "The ship must level before touchdown after an interplanetary jump");
            }
            var relativeSite = arrivingShip.Pose.position - new Double3(targetDirection) * (destination.radius+8.3);
            Check(arrivingShip.Navigation.phase == NavigationPhase.Arrived && arrivingShip.Landed && relativeSite.Magnitude < 1,
                $"Warp landing ended in {arrivingShip.Navigation.phase}: {arrivingShip.Navigation.message}. Distance from selected site {relativeSite.Magnitude:F1} m");
        }

        static string RunScale(float scale, bool binaryObservationOnly = false)
        {
            var settings = ScriptableObject.CreateInstance<GalaxyDefinition>();
            settings.starSystems = 3;
            settings.planetsPerSystem = 3;
            settings.binaryFraction = binaryObservationOnly ? 1 : 0;
            var authored = ScriptableObject.CreateInstance<PlanetSystemDefinition>();
            authored.galaxy = settings;
            var system = authored.CreateScaledCopy(scale);
            var home = ScriptableObject.CreateInstance<PlanetDefinition>();
            double timeScale = Math.Sqrt(scale);
            home.radius = 120000 * scale;
            home.gravitationalParameter = 9.81 * home.radius * home.radius;
            var galaxy = new GalaxyModel(system.galaxy, system, home, out var bodies);
            int reference = galaxy.NodeFor(home);
            bool allowWarpPath = true;
            using var ship = new PlanetSpacecraft(home, fitted, (from, to, rotation) => allowWarpPath, galaxy, bodies);
            var stopwatch = Stopwatch.StartNew();
            try
            {
                SetOrigin();
                int starNode = Array.FindIndex(galaxy.Nodes, node => node.kind == CelestialKind.Star && node.system == 1);
                string star = galaxy.Nodes[starNode].stableId;
                if (binaryObservationOnly)
                    return CheckObservationHold(starNode);
                string homeId = galaxy.Nodes[reference].stableId;
                Check(ship.TryPlotNavigation(homeId, false, out var local, out var reason) && !local.hybrid, reason ?? "Local route should use conventional flight");
                Check(ship.Navigation.phase == NavigationPhase.Idle, "Plotting took flight control");
                Check(ship.EngageNavigation(homeId, false, out reason), reason);
                Finish(600);
                var orbit = ship.Navigation.arrival;
                Check(orbit.Valid && orbit.Bound && orbit.Eccentricity <= .025 && !ship.FlightAssistEnabled && ship.OrbitalVelocityHoldEnabled,
                    "Planetary arrival must verify a bound orbit and enable orbit hold");
                var position = ship.Pose.position;
                var velocity = ship.Pose.linearVelocity;
                for (double coast = 0; coast < orbit.Period * 3; coast += 2)
                    galaxy.Integrate(ref position, ref velocity, reference, galaxy.Time + coast, 2, default);
                var coastOrbit = PlanetOrbit.Calculate(position, velocity, home.gravitationalParameter);
                Check(coastOrbit.Bound && coastOrbit.Periapsis > home.radius + home.atmosphereHeight, "Three unpowered periods remained clear of atmosphere");
                int localMs = (int)stopwatch.ElapsedMilliseconds;
                var idle = Measure(false);
                var guided = Measure(true);

                SetOrigin();
                string target = null;
                foreach (int index in galaxy.PlanetNodes)
                {
                    if (galaxy.Nodes[index].system == 0) continue;
                    string id = galaxy.Nodes[index].stableId;
                    if (ship.TryPlotNavigation(id, false, out var plan, out _) && plan.hybrid) { target = id; break; }
                }
                Check(target != null, "No interstellar route available");
                CheckDepartureClearance(target);
                SetOrigin();
                Check(ship.EngageNavigation(target, false, out reason), reason);
                bool checkpoint = false;
                double highestConventionalSpeed = 0;
                int frames = Finish(1200, () =>
                {
                    highestConventionalSpeed = Math.Max(highestConventionalSpeed, ship.Pose.linearVelocity.Magnitude);
                    if (ship.Navigation.phase == NavigationPhase.Warp && ship.Navigation.warpProgress == 0)
                        Check(PlanetFlightInstrumentMath.Bank(ship.Pose.rotation, ship.Pose.position.Float.normalized, out float bank)
                            && Mathf.Abs(bank) < 6, "Warp must launch with the ship level to the departure planet");
                    if (checkpoint || ship.Navigation.phase != NavigationPhase.Warp || ship.Navigation.warpProgress < .4) return;
                    var serialized = JsonUtility.ToJson(ship.CaptureSimulation());
                    var restored = JsonUtility.FromJson<PlanetShipSimulationSnapshot>(serialized);
                    Check(restored.navigation.phase == NavigationPhase.Warp && restored.navigation.warpProgress > .4, "Warp checkpoint lost progress");
                    ship.RestoreSimulation(restored);
                    checkpoint = true;
                });
                Check(checkpoint && highestConventionalSpeed < 100000 * timeScale, "Warp did not preserve conventional velocity");
                Check(ship.Navigation.arrival.Bound && ship.OrbitalVelocityHoldEnabled, "Interstellar planetary arrival did not enable orbit hold");

                SetOrigin();
                int behindTarget = ship.FindNavigationNode(target);
                var toward = galaxy.Current[behindTarget].position - galaxy.Current[reference].position;
                toward *= 1 / toward.Magnitude;
                var side = Double3.Cross(toward, new Double3(0, 1, 0));
                side *= 1 / side.Magnitude;
                var behind = ship.CaptureSimulation();
                double departureRadius = behind.pose.position.Magnitude;
                behind.pose.position = (toward * -.98 + side * Math.Sqrt(1 - .98 * .98)) * departureRadius;
                behind.pose.linearVelocity = default;
                ship.RestoreSimulation(behind);
                Check(ship.EngageNavigation(target, false, out reason) && ship.Navigation.warpLeg == NavigationWarpLeg.Clearance,
                    reason ?? "A destination behind the departure planet must plot a clearance hop");
                bool clearanceWarp = false, destinationWarp = false, restoredHop = false;
                Finish(3600, () =>
                {
                    var state = ship.Navigation;
                    if (state.phase != NavigationPhase.Warp) return;
                    clearanceWarp |= state.warpLeg == NavigationWarpLeg.Clearance;
                    destinationWarp |= state.warpLeg == NavigationWarpLeg.Destination;
                    if (restoredHop || state.warpLeg != NavigationWarpLeg.Clearance || state.warpProgress < .3) return;
                    var saved = JsonUtility.FromJson<PlanetShipSimulationSnapshot>(JsonUtility.ToJson(ship.CaptureSimulation()));
                    Check(saved.navigation.warpLeg == NavigationWarpLeg.Clearance && saved.navigation.clearanceBody != null,
                        "The clearance hop lost its continuation after saving");
                    ship.RestoreSimulation(saved);
                    restoredHop = true;
                });
                Check(clearanceWarp && destinationWarp && restoredHop && ship.OrbitalVelocityHoldEnabled,
                    $"The two-hop route did not complete orbital handoff: {ship.Navigation.message}");
                MeasureBlockedDeparture(behind, target, false);
                MeasureBlockedDeparture(behind, target, true);
                CheckFurtherHop(behind, target, 1, true);
                CheckFurtherHop(behind, target, 3, false);
                if (scale == 100) CheckAtmosphericDeparture(behind, target);

                SetOrigin();
                var parked = ship.CaptureSimulation();
                parked.pose.position = new Double3(Vector3.up) * (home.radius + Math.Max(
                    new PlanetSurface(home).SampleHeight(Vector3.up),home.oceanHeight) + 8.4);
                parked.pose.linearVelocity = default;
                parked.pose.rotation = Quaternion.identity;
                parked.landed = parked.gear = true;
                ship.RestoreSimulation(parked);
                Check(ship.EngageNavigation(star, false, out reason), reason);
                Check(ship.AutoFlightActive && ship.GearDeployed, "Engaging star autopilot on the ground must start a gear-down takeoff");
                for (int i = 0; i < 100 && ship.AutoFlightActive; i++)
                {
                    galaxy.Publish(galaxy.Time + .05,bodies);
                    ship.StepSimulation(.05f,default,default,false,false,false,false,false,endTime:galaxy.Time);
                }
                Check(!ship.Landed && !ship.AutoFlightActive && !ship.GearDeployed && ship.Navigation.Active,
                    $"Autopilot failed to resume after takeoff: {ship.Navigation.message}");
                Finish(1600);
                Check(ship.Navigation.arrival.Bound, "Single-star arrival did not establish orbit");

                SetOrigin();
                Check(ship.EngageNavigation(target, true, out reason), reason);
                Finish(1200);
                Check(ship.Navigation.arrival.Bound && ship.OrbitalVelocityHoldEnabled && ship.Navigation.message == "Observation orbit established",
                    "A located planet must enter a holding orbit at observation distance");
                int observationTarget = ship.FindNavigationNode(target);
                CheckObservationAttitude();
                var checkpointJson = JsonUtility.ToJson(ship.CaptureSimulation());
                ship.ToggleRotationLock();
                Check(!ship.RotationLocked && ship.OrbitalVelocityHoldEnabled, "L must release attitude without releasing the orbit");
                ship.RestoreSimulation(JsonUtility.FromJson<PlanetShipSimulationSnapshot>(checkpointJson));
                for (int step = 0; step < 240; step++)
                {
                    galaxy.Publish(galaxy.Time + .05, bodies);
                    ship.Integrate(.05f, Vector3.zero, Vector3.one, simulationEndTime:galaxy.Time);
                    CheckObservationAttitude();
                }

                void CheckObservationAttitude()
                {
                    var radial = ship.Pose.position + (galaxy.Current[reference].position - galaxy.Current[observationTarget].position);
                    Check(ship.RotationLocked && Vector3.Dot(ship.Pose.rotation * Vector3.forward, -radial.Float.normalized) > .99999f,
                        "The ship must face the destination planet throughout observation orbit, including before the reference frame changes");
                }

                SetOrigin();
                Check(ship.EngageNavigation(target, false, out reason), reason);
                allowWarpPath = false;
                while (ship.Navigation.Active && galaxy.Time < 1200 * timeScale)
                {
                    galaxy.Publish(galaxy.Time + .05, bodies);
                    ship.Integrate(.05f, Vector3.zero, Vector3.zero, simulationEndTime:galaxy.Time);
                }
                Check(ship.Navigation.phase == NavigationPhase.Faulted && ship.Navigation.warpProgress == 0,
                    "Warp obstruction must stop transit before crossing a protected path");
                allowWarpPath = true;

                SetOrigin();
                Check(ship.EngageNavigation(homeId, false, out reason), reason);
                ship.StepSimulation(.05f, Vector3.forward, Vector3.one, false, true, true, true, true,
                    cruise: true, matchOrbit: true, toggleLock: true, toggleOrbit: true, endTime: .05);
                Check(ship.Navigation.Active && !ship.FlightAssistEnabled && !ship.GearDeployed,
                    "Ordinary cockpit input interrupted autopilot ownership");
                ship.StepSimulation(.05f, Vector3.zero, Vector3.zero, true, false, false, false, false, endTime: .1);
                Check(ship.Navigation.phase == NavigationPhase.Cancelled && ship.FlightAssistEnabled,
                    "Explicit takeover failed to release control with clearance assistance on an unsafe trajectory");
                return $"Navigation passed. Local plus three-period coast {localMs} ms. Interstellar {frames} steps. Peak physical speed {highestConventionalSpeed:F0} m/s. Behind-planet departure, automatic orbit hold, low-orbit departure heading and roll, boundary stop, star orbit, warp checkpoint, obstruction and manual override passed." +
                    $"\n{CheckObservationHold(starNode)}" +
                    $"\nIsolated 800-step fixture: idle {idle.steps:F0} steps/s ({idle.bytes} managed bytes), guided {guided.steps:F0} steps/s ({guided.bytes} managed bytes). Raw ship physics JSON {idle.wire} vs {guided.wire} bytes.";
            }
            finally
            {
                foreach (var body in bodies) UnityEngine.Object.DestroyImmediate(body);
                UnityEngine.Object.DestroyImmediate(system.galaxy);
                UnityEngine.Object.DestroyImmediate(system);
                UnityEngine.Object.DestroyImmediate(authored);
                UnityEngine.Object.DestroyImmediate(settings);
            }

            void SetOrigin()
            {
                galaxy.Publish(0, bodies);
                ship.RestoreSimulation(new PlanetShipSimulationSnapshot {
                    pose = new SpacePose { position = new Double3(0, home.radius + home.atmosphereHeight + 35000 * scale, 0),
                        rotation = Quaternion.identity, linearVelocity = new Double3(400, -30, 120) * timeScale }
                });
            }

            void CheckAtmosphericDeparture(PlanetShipSimulationSnapshot start, string destination)
            {
                const float dt=.05f;
                float previousAtmosphere=home.atmosphereHeight;
                home.atmosphereHeight=126720;
                try
                {
                    galaxy.Publish(0,bodies);
                    var surface=new PlanetSurface(home);
                    var direction=PlanetPrecisionPolicy.Direction(start.pose.position);
                    start.pose.position=surface.GetSurfacePositionPrecise(direction,8.4);
                    start.pose.rotation=Quaternion.LookRotation(Vector3.Cross(Vector3.up,direction),direction);
                    start.landed=start.gear=true;
                    ship.RestoreSimulation(start);
                    Check(ship.EngageNavigation(destination,false,out var reason),reason);
                    bool clearanceLaunched=false;
                    double startedAt=0;
                    while(ship.Navigation.EnRoute&&galaxy.Time<60)
                    {
                        galaxy.Publish(galaxy.Time+dt,bodies);
                        ship.Integrate(dt,default,default,simulationEndTime:galaxy.Time);
                        var plan=ship.Navigation;
                        if(plan.phase!=NavigationPhase.Warp)continue;
                        if(plan.warpLeg==NavigationWarpLeg.Clearance&&!clearanceLaunched)
                        {
                            Check(ship.Pose.position.Magnitude-home.radius<10000,
                                "The clearance hop climbed through the atmosphere before launching");
                            clearanceLaunched=true;
                            startedAt=galaxy.Time;
                        }
                        if(plan.warpLeg==NavigationWarpLeg.Destination)
                        {
                            Check(clearanceLaunched&&ship.Pose.position.Magnitude>home.radius+home.AtmosphereCeiling,
                                "Only the clearance hop can launch from inside the atmosphere");
                            UnityEngine.Debug.Log($"Atmospheric departure PASS: clearance hop at {startedAt:F1}s, destination warp at {galaxy.Time:F1}s from a parked ship.");
                            return;
                        }
                    }
                    throw new InvalidOperationException($"Atmospheric departure never reached destination warp: {ship.Navigation.phase}. {ship.Navigation.message}");
                }
                finally { home.atmosphereHeight=previousAtmosphere; }
            }

            void CheckDepartureClearance(string target)
            {
                const float dt = .05f;
                double terrain = home.radius + Math.Max(home.ReliefBound, home.oceanHeight);
                var outward = new Double3(0, 1, 0);
                var tangent = new Double3(1, 0, 0);
                double radius = terrain + 500;
                double circular = Math.Sqrt(home.gravitationalParameter / radius);
                Check(ship.EngageNavigation(target, false, out var reason), reason);
                var departure = ship.CaptureSimulation();
                var climbOnly=departure.navigation;
                climbOnly.clearanceUsed=true;
                departure.navigation=climbOnly;
                departure.pose.position = outward * radius;
                departure.pose.linearVelocity = tangent * circular;
                departure.pose.rotation = Quaternion.AngleAxis(120, Vector3.forward);
                ship.RestoreSimulation(departure);
                for (int i = 0; i < 160; i++)
                {
                    Step();
                    Check(ship.Pose.position.Magnitude >= radius, "The departure descended toward the planet");
                }
                var orbit = PlanetOrbit.Calculate(ship.Pose.position, ship.Pose.linearVelocity, home.gravitationalParameter);
                Check(ship.Navigation.Active && ship.Pose.position.Magnitude > radius &&
                    orbit.TangentialSpeed * orbit.Radius >= circular * radius * .999, "The clearance climb bled orbital momentum");
                var pose = ship.Pose;
                Check(ship.Navigation.phase == NavigationPhase.Departure &&
                    Vector3.Angle(pose.rotation * Vector3.forward, pose.linearVelocity.Float) < 2 &&
                    PlanetFlightInstrumentMath.Bank(pose.rotation, pose.position.Float.normalized, out float bank) && Mathf.Abs(bank) < 1,
                    $"Departure must face prograde and level out from a sideways bank at {scale:F0}× scale");

                galaxy.Publish(0, bodies);
                var charging = departure.navigation;
                charging.phase = NavigationPhase.Charging;
                departure.navigation = charging;
                departure.pose.position = outward * (terrain + 150);
                departure.pose.linearVelocity = tangent * circular - outward * 2500;
                ship.RestoreSimulation(departure);
                Step();
                Check(ship.Navigation.phase == NavigationPhase.Faulted && ship.Pose.position.Magnitude >= terrain + 99.99 &&
                    Math.Abs(ship.Pose.linearVelocity.y) < 1 && ship.Pose.linearVelocity.x >= circular * .999,
                    "The emergency boundary stop failed to stop inward flight while preserving lateral motion");

                void Step()
                {
                    galaxy.Publish(galaxy.Time + dt, bodies);
                    ship.Integrate(dt, Vector3.zero, Vector3.zero, simulationEndTime: galaxy.Time);
                }
            }

            string CheckObservationHold(int starNode)
            {
                SetOrigin();
                string star = galaxy.Nodes[starNode].stableId;
                Check(ship.EngageNavigation(star, true, out var reason), reason);
                Finish(2400, completion: NavigationPhase.HoldingObservation);
                var saved = ship.CaptureSimulation();
                var restored = JsonUtility.FromJson<PlanetShipSimulationSnapshot>(JsonUtility.ToJson(saved));
                Check(restored.navigation.HoldingObservation && restored.navigation.Active, "Observation hold lost control ownership in the saved snapshot");
                ship.RestoreSimulation(restored);

                int anchor = galaxy.Nodes[starNode].semiMajor > 0 ? galaxy.Nodes[starNode].parent : starNode;
                double arrivalTime = galaxy.Time;
                var coastPosition = saved.pose.position;
                var coastVelocity = saved.pose.linearVelocity;
                double peakHoldError = 0;
                double peakCoastError = 0;
                const float dt = .05f;
                for (int i = 0; i < 2400 / dt; i++)
                {
                    double start = galaxy.Time;
                    galaxy.Publish(start + dt, bodies);
                    ship.Integrate(dt, Vector3.zero, Vector3.zero, simulationEndTime: galaxy.Time);
                    galaxy.Integrate(ref coastPosition, ref coastVelocity, reference, start, dt, default);
                    var origin = galaxy.Current[reference].position - galaxy.Current[anchor].position;
                    peakHoldError = Math.Max(peakHoldError, Math.Abs((origin + ship.Pose.position).Magnitude - saved.navigation.radius));
                    peakCoastError = Math.Max(peakCoastError, Math.Abs((origin + coastPosition).Magnitude - saved.navigation.radius));
                }
                Check(ship.Navigation.HoldingObservation && peakHoldError < 150 && peakCoastError > peakHoldError * 10,
                    $"Observation station keeping failed: {ship.Navigation.message}, hold error {peakHoldError:F1} m, coast error {peakCoastError:F1} m");
                Check(!ship.EngageNavigation("unknown", true, out _) && ship.Navigation.HoldingObservation,
                    "An invalid replacement course released observation hold");
                ship.ReleaseNavigationControl();
                Check(ship.Navigation.phase == NavigationPhase.Cancelled && !ship.Navigation.Active, "Observation hold did not release on cancellation");
                return $"Observation hold at scale {scale:F0} ({(anchor == starNode ? "single star" : "binary barycentre")}): arrived at {arrivalTime:F1}s, " +
                    $"peak radial error over 2400 simulated seconds {peakHoldError:F1} m powered, {peakCoastError:F1} m coasting. Snapshot restore and cancellation passed.";
            }

            // Back in departure after a hop with the destination still behind the planet:
            // the ship hops again until the limit, then skirts it conventionally.
            void CheckFurtherHop(PlanetShipSimulationSnapshot initial, string target, int flown, bool expected)
            {
                SetOrigin();
                ship.RestoreSimulation(initial);
                Check(ship.EngageNavigation(target, false, out var reason), reason);
                var snapshot = ship.CaptureSimulation();
                var state = snapshot.navigation;
                state.clearanceUsed = true;
                state.clearanceHops = flown;
                state.warpLeg = NavigationWarpLeg.Destination;
                state.clearanceBody = null;
                snapshot.navigation = state;
                ship.RestoreSimulation(snapshot);
                const float dt = .05f;
                for (int i = 0; i < 2400 && ship.Navigation.phase == NavigationPhase.Departure; i++)
                {
                    galaxy.Publish(galaxy.Time + dt, bodies);
                    ship.Integrate(dt,default,default,simulationEndTime:galaxy.Time);
                }
                bool hopping = ship.Navigation.EnRoute && ship.Navigation.phase != NavigationPhase.Departure &&
                    ship.Navigation.warpLeg == NavigationWarpLeg.Clearance;
                Check(hopping == expected, $"After {flown} hops expected another hop {expected}: {ship.Navigation.phase}, {ship.Navigation.warpLeg}");
            }

            void MeasureBlockedDeparture(PlanetShipSimulationSnapshot initial, string target, bool conventional)
            {
                SetOrigin();
                ship.RestoreSimulation(initial);
                Check(ship.EngageNavigation(target, false, out var reason), reason);
                if (conventional)
                {
                    var snapshot = ship.CaptureSimulation();
                    var state = snapshot.navigation;
                    state.clearanceUsed = true;
                    state.warpLeg = NavigationWarpLeg.Destination;
                    state.clearanceBody = null;
                    snapshot.navigation = state;
                    ship.RestoreSimulation(snapshot);
                }
                const float dt = .05f;
                var samples = new double[(int)(3600 * timeScale / dt)];
                int count = 0;
                long memory = GC.GetAllocatedBytesForCurrentThread();
                while (count < samples.Length && ship.Navigation.EnRoute &&
                    !(ship.Navigation.phase == NavigationPhase.Warp && ship.Navigation.warpLeg == NavigationWarpLeg.Destination))
                {
                    long start = Stopwatch.GetTimestamp();
                    galaxy.Publish(galaxy.Time + dt, bodies);
                    ship.Integrate(dt,default,default,simulationEndTime:galaxy.Time);
                    samples[count++] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                }
                memory = GC.GetAllocatedBytesForCurrentThread() - memory;
                Check(ship.Navigation.phase == NavigationPhase.Warp && ship.Navigation.warpLeg == NavigationWarpLeg.Destination,
                    $"Blocked departure comparison failed: {ship.Navigation.message}");
                Array.Sort(samples,0,count);
                double milliseconds = 0;
                for (int i = 0; i < count; i++) milliseconds += samples[i];
                int snapshotBytes = Encoding.UTF8.GetByteCount(JsonUtility.ToJson(ship.CaptureSimulation()));
                UnityEngine.Debug.Log($"Blocked departure {scale:F0}× {(conventional ? "conventional" : "clearance hop")}: {galaxy.Time:F1}s to main warp, " +
                    $"median/p95 simulation step {samples[count/2]:F4}/{samples[(int)((count-1)*.95)]:F4} ms, " +
                    $"{count*1000/milliseconds:F0} effective steps/s, {memory} allocated bytes, {snapshotBytes} raw snapshot bytes.");
            }

            (double steps, long bytes, int wire) Measure(bool guided)
            {
                SetOrigin();
                if (guided) Check(ship.EngageNavigation(galaxy.Nodes[reference].stableId, false, out var reason), reason);
                const int samples = 800;
                const float dt = .05f;
                void Step()
                {
                    galaxy.Publish(galaxy.Time + dt, bodies);
                    ship.Integrate(dt, Vector3.zero, Vector3.zero, simulationEndTime: galaxy.Time);
                }
                for (int i = 0; i < 32; i++) Step();
                int wire = Encoding.UTF8.GetByteCount(JsonUtility.ToJson(ship.CaptureSimulation()));
                var timer = Stopwatch.StartNew();
                long start = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < samples; i++) Step();
                long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
                return (samples / timer.Elapsed.TotalSeconds, bytes, wire);
            }

            int Finish(double limit, Action step = null, NavigationPhase completion = NavigationPhase.Arrived)
            {
                int count = 0;
                const float dt = .05f;
                while (ship.Navigation.EnRoute && galaxy.Time < limit * timeScale)
                {
                    galaxy.Publish(galaxy.Time + dt, bodies);
                    ship.Integrate(dt, Vector3.zero, Vector3.zero, simulationEndTime:galaxy.Time);
                    step?.Invoke();
                    count++;
                }
                int target = ship.FindNavigationNode(ship.Navigation.destination);
                var targetState = galaxy.Current[target];
                var relative = galaxy.Current[reference].position + ship.Pose.position - targetState.position;
                var relativeVelocity = galaxy.Current[reference].velocity + ship.Pose.linearVelocity - targetState.velocity;
                var measured = PlanetOrbit.Calculate(relative, relativeVelocity, galaxy.Nodes[target].mu);
                Check(ship.Navigation.phase == completion, $"{ship.Navigation.phase} at {galaxy.Time:F1}s. {ship.Navigation.message} target radius {ship.Navigation.radius:F1}, actual {relative.Magnitude:F1}, ecc {measured.Eccentricity:F4}, radial speed {measured.RadialSpeed:F1}");
                return count;
            }
        }

        static void Check(bool passed, string message)
        {
            if (!passed) throw new InvalidOperationException(message);
        }
    }
}
#endif

