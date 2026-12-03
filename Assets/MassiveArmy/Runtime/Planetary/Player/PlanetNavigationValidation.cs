#if UNITY_EDITOR
using System;
using System.Diagnostics;
using System.Text;
using UnityEngine;

namespace MassiveArmy.Planetary
{
    internal static class PlanetNavigationValidation
    {
        public static string Run() => RunScale(1);
        public static string RunScaled() => RunScale(100);
        public static string RunBinaryObservation() => RunScale(100, true);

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
            using var ship = new PlanetSpacecraft(home, null, (from, to, rotation) => allowWarpPath, galaxy, bodies);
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
                Check(ship.EngageNavigation(target, false, out reason) && ship.Navigation.departureDirection.Magnitude > .5,
                    reason ?? "A destination behind the departure planet must plot a route around it");
                Finish(3600);
                Check(ship.OrbitalVelocityHoldEnabled, "The route around the departure planet did not complete orbital handoff");

                SetOrigin();
                Check(ship.EngageNavigation(star, false, out reason), reason);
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

