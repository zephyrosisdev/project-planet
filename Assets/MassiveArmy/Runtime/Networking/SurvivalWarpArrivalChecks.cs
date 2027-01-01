#if UNITY_EDITOR || UNITY_SERVER
using System;
using MassiveArmy.Industrial;
using MassiveArmy.Planetary;
using UnityEngine;

namespace MassiveArmy.Networking
{
    // Planets move at up to hundreds of kilometres a second. A pilot who warps to one by hand on a server must be left
    // beside it, not sliding past it at the speed of the world they came from.
    public sealed partial class SurvivalNetworkSession
    {
        internal static void RunWarpArrivalChecks(Action<bool, string> check)
        {
            var go = new GameObject("Warp arrival fixture"); var session = go.AddComponent<SurvivalNetworkSession>(); IndustrialAuthority store = null;
            try
            {
                session.Config = new SurvivalServerConfig { worldId = "warp-arrival", instanceId = "native-owner" };
                var universe = session.universe = SurvivalUniverse.Create("warp-arrival", "native-owner", 73129, ServerDefinition(73129)); universe.Advance(500);
                foreach (var body in universe.Bodies) session.surfaces.Add(body.bodyId, universe.Surface(body.bodyId));
                var galaxy = universe.Galaxy; int home = galaxy.NodeFor(universe.Definition(1));
                // The planet of the home system that moves fastest past home.
                PlanetDefinition target = null; double fastest = 0;
                foreach (var body in universe.Bodies)
                {
                    int node = galaxy.NodeFor(body); if (body.bodyId == 1 || galaxy.Nodes[node].system != galaxy.Nodes[home].system) continue;
                    double speed = (galaxy.Current[node].velocity - galaxy.Current[home].velocity).Magnitude; if (speed > fastest) { fastest = speed; target = body; }
                }
                var world = new IndustrialWorld { multiplayer = new SurvivalSessionState { worldId = "warp-arrival", instanceId = "native-owner", simulationSeconds = 500 } };
                session.authority = store = new IndustrialAuthority(world);
                var actor = world.Register(77, new FramePose { body = 1 }); var layout = ShipModules.Starter(77); layout.id = 997; world.ships.Add(layout); layout.Refit();
                var ship = new SurvivalShipState { entity = 997, owner = 77, pilot = 77, rotationW = 1 }; world.multiplayer.ships.Add(ship);
                var record = new SurvivalPlayerRecord { actor = 77, attachedShip = 997, controlledShip = 997 }; world.multiplayer.players.Add(record);
                var peer = new Peer { record = record, motion = new SurvivalMotion { actor = 77, ship = ship, epoch = 1 } }; session.peers.Add(1, peer);
                int aim = galaxy.NodeFor(target);

                Double3 Beside(int node, out Double3 velocity)
                {
                    var frame = galaxy.Current[galaxy.NodeFor(universe.Definition(ship.pose.body))];
                    velocity = new Double3(ship.velocityX, ship.velocityY, ship.velocityZ) + frame.velocity - galaxy.Current[node].velocity;
                    return SurvivalVehicleSimulation.Position(ship.pose) + frame.position - galaxy.Current[node].position;
                }
                void Put(Double3 local, Double3 velocity, Vector3 facing)
                {
                    session.DisposeShipSimulations(); var turn = Quaternion.LookRotation(facing);
                    ship.pose = new FramePose { body = 1, x = local.x, y = local.y, z = local.z }; actor.pose = ship.pose; ship.rotationX = turn.x; ship.rotationY = turn.y; ship.rotationZ = turn.z; ship.rotationW = turn.w;
                    ship.velocityX = velocity.x; ship.velocityY = velocity.y; ship.velocityZ = velocity.z;
                    ship.physics = JsonUtility.ToJson(new PlanetShipSimulationSnapshot { warpCharge = 1, pose = new SpacePose { position = local, linearVelocity = velocity, rotation = turn } });
                }
                uint sequence = 0;
                void Step(bool warp)
                {
                    session.simulationStep++; world.multiplayer.simulationSeconds += 1 / 30.0; universe.Advance(world.multiplayer.simulationSeconds);
                    session.DriveServerShip(peer, new SurvivalInput { sequence = ++sequence, epoch = peer.motion.epoch, cruise = warp }, 1 / 30f); session.StepServerShips(1 / 30f);
                }
                PlanetShipSimulationSnapshot Now() => JsonUtility.FromJson<PlanetShipSimulationSnapshot>(ship.physics);

                foreach (bool released in new[] { false, true })
                {
                    // Out of the way of other worlds, at rest beside home's path as a pilot leaves home, nose on the target.
                    var side = new Double3(galaxy.Current[aim].position.Magnitude > 0 ? new Vector3(.2f, .95f, .1f).normalized : Vector3.up);
                    double off = target.radius * 60 + 2e7; var local = galaxy.Current[aim].position + side * off - galaxy.Current[home].position;
                    Put(local, default, (side * -1).Float); double stop = target.radius * 2.5; int steps = 0, cuts = 0, early = -1; bool warped = false, hold = true, before = false;
                    for (; steps < 400; steps++)
                    {
                        // Losing warp on the way means letting go of the key and pressing it again.
                        var state = Now(); warped |= state.cruiseActive; if (state.cruiseInhibited) hold = false;
                        double far = Beside(aim, out _).Magnitude; if (before && !state.cruiseActive && far > Math.Max(target.radius * 4, 2e7)) cuts++; before = state.cruiseActive;
                        if (early < 0 && state.cruiseActive && session.FarSide(ship, state, universe.Definition(ship.pose.body)) == target) early = steps;
                        if (warped && !state.cruiseActive && far < Math.Max(target.radius * 20, 2e7)) break;
                        // Someone letting go close by, short of the point where the field stops by itself.
                        if (released && far < stop + 7e6) hold = false;
                        Step(hold); hold = true;
                    }
                    Step(false); var there = Beside(aim, out var slide); double height = there.Magnitude - target.radius, escape = Math.Sqrt(2 * galaxy.Nodes[aim].mu / there.Magnitude);
                    for (int i = 0; i < 300; i++) Step(false);
                    var later = Beside(aim, out _); var fall = later - there; double drift = (fall - there * ((fall.x * there.x + fall.y * there.y + fall.z * there.z) / (there.Magnitude * there.Magnitude))).Magnitude;
                    string story = $"{(released ? "key let go nearby" : "held until it stops")}: {fastest:0} m/s between the planets, {height / 1000:0} km up after {steps} steps, sliding by at {slide.Magnitude:0.0} m/s (escape {escape:0}), {drift / 1000:0.0} km sideways and {(later.Magnitude - there.Magnitude) / 1000:0.0} km up in ten seconds, region {ship.pose.body}/{target.bodyId}, warp cut {cuts} times, loading from step {early}";
                    Debug.Log("Warp arrival · " + story);
                    check(cuts == 0 && early >= 0 && early <= 2 && (released || ship.pose.body == target.bodyId), "Warp runs on to the planet, which starts loading as soon as the ship heads for it · " + story);
                    check(warped && slide.Magnitude <= escape && drift < 100 && later.Magnitude <= there.Magnitude + 1, "A pilot who warps to a planet stays beside it instead of falling away · " + story);
                }

                // A hop that starts and ends in the same orbit must not cost the ship that orbit.
                var origin = universe.Definition(1); double radius = origin.radius * 6, speed1 = Math.Sqrt(galaxy.Nodes[home].mu / radius);
                Put(new Double3(0, radius, 0), new Double3(speed1, 0, 0), Vector3.up); Step(true); Step(false); Beside(home, out var kept);
                check(Math.Abs(kept.Magnitude - speed1) < speed1 * .05 + 2, $"A short hop near a planet keeps the ship's orbit: {speed1:0.0} m/s before, {kept.Magnitude:0.0} after");

                // A ship already flung past a planet, saved that way by an older server, is caught by its next warp there.
                Put(new Double3(0, radius, 0), new Double3(187500, 0, 0), Vector3.up); Step(true); Step(false); Beside(home, out var caught);
                check(caught.Magnitude < 100, $"A ship already sliding past a planet at 187500 m/s is caught when it warps beside it: {caught.Magnitude:0.0} m/s after");
            }
            finally { session.authority = null; store?.Dispose(); session.DisposeShipSimulations(); session.DisposeUniverse(); DestroyImmediate(go); }
        }
    }
}
#endif
