#if UNITY_EDITOR || UNITY_SERVER
using System;
using System.Collections.Generic;
using MassiveArmy.Industrial;
using MassiveArmy.Planetary;
using UnityEngine;

namespace MassiveArmy.Networking
{
    // A whole fold as someone aboard sees it: a server, a client a tenth of a second away in each direction, and the
    // picture that client draws sixty times a second, from before the mouth opens until well into the new orbit.
    public sealed partial class SurvivalNetworkSession
    {
        internal static void RunFoldPresentationChecks(Action<bool, string> check)
        {
            bool multiple = DiagnosticMultipleSessions; DiagnosticMultipleSessions = true;
            try
            {
                foreach (bool star in new[] { false, true })
                {
                    CheckFoldPresentation("standing", star, false, Vector2.zero, check);
                    CheckFoldPresentation("walking", star, false, new Vector2(.35f, 0), check);
                    CheckFoldPresentation("piloting", star, true, Vector2.zero, check);
                }
                // Kept open, from rest and from a fast coast out of a system, which is where a mouth was once drawn kilometres off.
                foreach (bool coast in new[] { false, true })
                {
                    CheckFoldPresentation(coast ? "piloting a coast, kept open" : "piloting, kept open", false, true, Vector2.zero, check, false, true, coast);
                    CheckFoldPresentation(coast ? "standing in a coast, kept open" : "standing, kept open", false, false, Vector2.zero, check, false, true, coast);
                }
                CheckFoldPresentation("touring", false, false, Vector2.zero, check, true);
            }
            finally { DiagnosticMultipleSessions = multiple; }
        }

        static void CheckFoldPresentation(string who, bool star, bool pilot, Vector2 walk, Action<bool, string> check, bool tour = false, bool keep = false, bool coast = false)
        {
            const int seed = 73129, delay = 3; const double step = 1.0 / 30; const float dt = 1 / 30f;
            var hosts = new[] { new GameObject("Fold server"), new GameObject("Fold client") };
            var server = hosts[0].AddComponent<SurvivalNetworkSession>(); var client = hosts[1].AddComponent<SurvivalNetworkSession>();
            IndustrialAuthority store = null;
            try
            {
                foreach (var session in new[] { server, client })
                {
                    session.Config = new SurvivalServerConfig { worldId = "fold-view", instanceId = "native-owner" };
                    session.universe = SurvivalUniverse.Create("fold-view", "native-owner", seed, ServerDefinition(seed));
                }
                var galaxy = server.universe.Galaxy; var home = server.universe.Definition(1); int reference = galaxy.NodeFor(home);
                server.surfaces.Add(1, server.universe.Surface(1));
                var target = Array.Find(galaxy.Nodes, node => node.system != galaxy.Nodes[reference].system && (star ? node.kind == CelestialKind.Star : node.planet >= 0));

                var world = new IndustrialWorld { multiplayer = new SurvivalSessionState { worldId = "fold-view", instanceId = "native-owner", simulationSeconds = 500 } };
                server.authority = store = new IndustrialAuthority(world); server.universe.Advance(500);
                var place = new Double3(0, home.radius * (coast ? 200 : 4), 0); var speed = coast ? new Double3(155000, 114000, 20000) * Math.Sqrt(home.radius / 1.2e7) : default; var turn = Quaternion.Euler(20, 35, 10);
                var actor = world.Register(77, new FramePose { body = 1, y = place.y });
                var layout = ShipModules.Starter(77); layout.id = 997; world.ships.Add(layout); layout.Refit();
                var physics = new PlanetShipSimulationSnapshot { assist = !coast, pose = new SpacePose { position = place, linearVelocity = speed, rotation = turn }, fold = tour ? default : new ShipFoldState { target = target.stableId, charge = .985f, hold = keep } };
                var ship = new SurvivalShipState { entity = 997, owner = 77, pilot = pilot ? 77 : 0, pose = actor.pose, landed = false, rotationX = turn.x, rotationY = turn.y, rotationZ = turn.z, rotationW = turn.w, physics = JsonUtility.ToJson(physics) };
                world.multiplayer.ships.Add(ship);
                var feet = PilotExitLocal(layout); feet.body = 1; feet.frame = ship.entity;
                var record = new SurvivalPlayerRecord { actor = 77, attachedShip = ship.entity, controlledShip = pilot ? ship.entity : 0, interiorWalking = !pilot, interiorPose = feet };
                world.multiplayer.players.Add(record);
                if (tour) { record.navigationSurvey.Add(target.LocatedKey); record.navigationSurvey.Add(target.stableId); }
                // On foot from the seat to the navigation table, a fold and a course asked for there, then back to the seat.
                int leg = 0; string asked = null; var stops = new[] { new Vector2(0, 9), new Vector2(0, 1.5f), new Vector2(0, 9), new Vector2((float)layout.Deck.pilotExit.x, (float)layout.Deck.pilotExit.z) };
                // Looking off to one side, as anyone reading a console is.
                var glance = Quaternion.Euler(0, 40, 0) * Vector3.forward;
                var peer = new Peer { record = record, motion = new SurvivalMotion { actor = 77, ship = ship, interior = !pilot, epoch = 1, pose = pilot ? ship.pose : feet, grounded = true, forwardX = glance.x, forwardY = glance.y, forwardZ = glance.z } };
                server.peers.Add(1, peer);

                client.welcome = new SurvivalWelcome { actor = 77 }; client.HeadlessProbeClient = client.DrawsHeadless = true;
                client.headlessDefinition = Instantiate(client.universe.Definition(1)); client.clientShipAssemblies[ship.entity] = layout;

                // What the client draws of the mouth, from the middle of the ship it draws.
                using var drawn = new PlanetSpacecraft(client.universe.Definition(1), layout, (from, to, rotation) => true, client.universe.Galaxy, client.universe.Bodies);
                Double3 mouthWas = default, mouthPace = default; int mouthSeen = 0, mouthAhead = 0; double mouthJump = 0, mouthFirst = 0; var mouthNotes = new List<string>(); int mouthFrames = 0;
                var downlink = new Queue<(int due, string packet)>(); var uplink = new Queue<(int due, string packet)>(); int refused = 0; double astray = 0;
                int settleMouth = 0; double shifted = 0; SurvivalMotion shown = null; Double3 was = default, pace = default; int frames = 0, settle = 0, crossedAt = -1, flips = 0, resets = 0; long tick = 0;
                var worstNotes = new List<string>(); double jitter = 0, twist = 0, swing = 0, slide = 0; int jitterAt = 0;
                for (int i = 0; i < 1500 && (crossedAt < 0 || i < crossedAt + 240); i++)
                {
                    // The server's step, in the order ServerSimulationStep takes it.
                    tick++; world.multiplayer.serverTick++; world.multiplayer.simulationSeconds += step; server.universe.Advance(world.multiplayer.simulationSeconds);
                    // Through the packet format and the queue that admits it, as in play. Handing inputs over directly hid a refusal.
                    while (uplink.Count > 0 && uplink.Peek().due <= i)
                        if (!peer.input.Enqueue(JsonUtility.FromJson<SurvivalInput>(uplink.Dequeue().packet), tick, 30, peer.motion.epoch)) refused++;
                    var held = peer.input.Next();
                    if (pilot) server.DriveServerShip(peer, held, dt); else server.StepInterior(peer, ship, held, dt);
                    peer.motion.sequence = held.sequence; peer.motion.tick = tick;
                    server.StepServerShips(dt);
                    if (tick % 3 == 0) downlink.Enqueue((i + delay, JsonUtility.ToJson(new SurvivalSnapshot { tick = tick, simulationSeconds = world.multiplayer.simulationSeconds, motion = peer.motion.Copy(), self = actor, vitals = record })));
                    while (downlink.Count > 0 && downlink.Peek().due <= i)
                    {
                        var packet = JsonUtility.FromJson<SurvivalSnapshot>(downlink.Dequeue().packet); packet.pilotedShip = layout;
                        client.Receive(packet);
                    }
                    if (client.predicted == null) continue;
                    if (tour)
                    {
                        var stop = stops[leg]; var ahead = SurvivalMovement.Forward(client.predicted);
                        var way = new Vector3((float)(stop.x - client.predicted.pose.x), 0, (float)(stop.y - client.predicted.pose.z)).normalized;
                        walk = new Vector2(Vector3.Dot(way, Vector3.Cross(Vector3.up, ahead).normalized), Vector3.Dot(way, ahead));
                        if (new Vector2((float)(stop.x - peer.motion.pose.x), (float)(stop.y - peer.motion.pose.z)).magnitude < .3)
                        {
                            if (++leg == 2)
                            {
                                asked = server.ApplyNavigationAction(peer, new SurvivalAction { kind = "navigation-fold", entity = ship.entity, item = target.stableId }) ?? "folded";
                                asked += " · " + (server.ApplyNavigationAction(peer, new SurvivalAction { kind = "navigation-fold-release", entity = ship.entity }) ?? "released");
                                foreach (string hold in new[] { "on", "off" })
                                {
                                    string denied = server.ApplyNavigationAction(peer, new SurvivalAction { kind = "navigation-fold-hold", entity = ship.entity, item = hold });
                                    bool kept = JsonUtility.FromJson<PlanetShipSimulationSnapshot>(ship.physics).fold.hold;
                                    check(denied == null && kept == (hold == "on"), "The table must switch holding a fold " + hold + ": " + denied);
                                }
                                asked += " · " + (server.ApplyNavigationAction(peer, new SurvivalAction { kind = "navigation-engage", entity = ship.entity, item = target.stableId }) ?? "course set");
                                server.CancelAutopilot(peer, ship.entity);
                            }
                            else if (leg == 4) { asked += " · " + (server.EnterPilot(peer, ship.entity) ?? "seated"); break; }
                        }
                    }
                    if (!pilot && i > 30) astray = Math.Max(astray, peer.motion.pose.Distance(client.predicted.pose));
                    for (int k = 0; k < 2; k++)
                    {
                        client.clientAccumulator += dt / 2;
                        if (client.clientAccumulator >= dt - 1e-6f)
                        {
                            client.clientAccumulator = Mathf.Max(0, client.clientAccumulator - dt);
                            uplink.Enqueue((i + delay, JsonUtility.ToJson(client.StepPrediction(new SurvivalInput { sequence = ++client.inputSequence, epoch = client.predicted.epoch, x = walk.x, y = walk.y, lookX = tour ? 1.5f : 0 }, dt, Vector2.zero))));
                        }
                        client.PresentClientFrame(true, dt / 2, Vector2.zero, walk);
                        var view = client.visualMotion.Copy(); var galaxyNow = client.universe.Galaxy;
                        // Against what the ship is flying round, because that is what fills the window.
                        var at = galaxyNow.Current[galaxyNow.NodeFor(client.universe.Definition(view.ship.pose.body))].position + SurvivalVehicleSimulation.Position(view.ship.pose) - galaxyNow.Current[view.ship.passages > 0 ? target.id : reference].position;
                        var look = JsonUtility.FromJson<PlanetShipSimulationSnapshot>(view.ship.physics);
                        look.pose.position = SurvivalVehicleSimulation.Position(view.ship.pose); look.pose.rotation = SurvivalShipInteriorModel.Rotation(view.ship);
                        drawn.PresentationLag = (float)client.presentationLag; drawn.RestoreSimulation(look);
                        if (drawn.TryFoldMouth(out var mouth))
                        {
                            var off = mouth.position.RelativeTo(galaxyNow.Origin.Add(galaxyNow.Current[galaxyNow.NodeFor(client.universe.Definition(view.ship.pose.body))].position + look.pose.position));
                            bool same = shown != null && view.ship.passages == shown.ship.passages;
                            if (mouthSeen++ == 0) mouthFirst = off.Magnitude;
                            if (view.ship.passages == 0) { mouthFrames++; if (Vector3.Angle(look.pose.rotation * Vector3.forward, off.Float) < 5) mouthAhead++; }
                            if (!same) mouthFrames = Math.Min(mouthFrames, 1000); var moved = off - mouthWas; settleMouth = same && mouthSeen > 1 ? settleMouth + 1 : 0; 
                            if (settleMouth > 1) { double jump = (moved - mouthPace).Magnitude; if (jump > 1 && mouthNotes.Count < 14) mouthNotes.Add($"{(crossedAt < 0 ? -1 : i - crossedAt)}@{i}.{k}:{jump:0.0} at {off.Magnitude:0}"); mouthJump = Math.Max(mouthJump, jump); }
                            mouthPace = moved; mouthWas = off;
                        }
                        shifted = Math.Max(shifted, client.visualShipCorrection.Magnitude);
                        if (++frames > 60 && shown != null)
                        {
                            bool through = view.ship.passages != shown.ship.passages; var moved = at - was;
                            if (through) { flips++; crossedAt = crossedAt < 0 ? i : crossedAt; settle = 0; }
                            else
                            {
                                if (++settle > 1) { if ((moved - pace).Magnitude > .5 && worstNotes.Count < 12) worstNotes.Add($"{(crossedAt < 0 ? -1 : i - crossedAt)}.{k}:{(moved - pace).Magnitude:0.0}"); double off = (moved - pace).Magnitude; if (off > jitter) { jitter = off; jitterAt = crossedAt < 0 ? -1 : i - crossedAt; } }
                                twist = Math.Max(twist, Quaternion.Angle(SurvivalShipInteriorModel.Rotation(view.ship), SurvivalShipInteriorModel.Rotation(shown.ship)));
                            }
                            pace = moved;
                            if (!pilot)
                            {
                                swing = Math.Max(swing, Vector3.Angle(SurvivalMovement.Forward(view), SurvivalMovement.Forward(shown)));
                                slide = Math.Max(slide, view.pose.Distance(shown.pose));
                            }
                        }
                        shown = view; was = at;
                    }
                }
                if (tour)
                {
                    string told = $"touring: {asked ?? "never reached the table"}, stopped at {peer.motion.pose.x:0.0} {peer.motion.pose.z:0.0} on leg {leg}, {refused} inputs refused, server and client {astray:0.00} m apart";
                    Debug.Log("Fold view · " + told);
                    check(refused == 0 && astray < 1.2 && asked == "folded · released · course set · seated", "Someone aboard can walk to the table, fold or set a course there, and walk back to fly · " + told);
                    return;
                }
                string story = $"{who}, fold to a {(star ? "star" : "planet")}: {jitter:0.000} m of jitter ({jitterAt} steps after), ship turned {twist:0.00}, view swung {swing:0.00} degrees, feet moved {slide:0.000} m, {flips} crossings, {refused} inputs refused, server and client {astray:0.00} m apart" + (worstNotes.Count > 0 ? " · uneven at " + string.Join(" ", worstNotes) : "");
                Debug.Log("Fold view · " + story);
                check(refused == 0 && astray < walk.magnitude * server.Config.walkSpeed * .4 + .05, "The server takes every step someone aboard makes · " + story);
                string portal = $"{who}: mouth drawn in {mouthSeen} pictures from {mouthFirst:0} m, dead ahead in {mouthAhead} of {mouthFrames} before crossing, jumped {mouthJump:0.00} m, ship smoothed by up to {shifted:0.0} m" + (mouthNotes.Count > 0 ? " · " + string.Join(", ", mouthNotes) : "");
                Debug.Log("Fold view · " + portal);
                check(mouthFrames > 200 && mouthAhead == mouthFrames && mouthFirst > 500, "The mouth is drawn ahead of the ship from opening to crossing · " + portal);
                // Beside the rim the mouth is held one radius off, which costs one picture half a tick of its approach.
                check(mouthJump < 3, "The mouth is drawn moving evenly · " + portal);
                check(shifted <= client.Config.shipSnap + .01, "Smoothing never draws a ship far from where it is · " + portal);
                check(flips == 1 && ship.passages == 1, "The view goes through a fold once and stays through · " + story);
                check(swing < .5 && slide < walk.magnitude * server.Config.walkSpeed * dt / 2 + .03, "A fold leaves people facing and standing as they were in the ship · " + story);
                check(jitter < .5 && twist < .1, "The ship flies on evenly after a fold · " + story);
            }
            finally
            {
                server.authority = null; store?.Dispose();
                foreach (var session in new[] { server, client }) { session.DisposeShipSimulations(); session.DisposeUniverse(); }
                client.welcome = null; if (client.headlessDefinition != null) DestroyImmediate(client.headlessDefinition); client.headlessDefinition = null;
                foreach (var host in hosts) DestroyImmediate(host);
            }
        }
    }

    /// <summary>Runs only the fold replay and warp arrivals (-warpArrivalOnly for just those): -executeMethod MassiveArmy.Networking.SurvivalFoldPresentationBatch.Run</summary>
    public static class SurvivalFoldPresentationBatch
    {
        public static void Run()
        {
            int failed = 0;
            void Check(bool passed, string message) { if (passed) return; failed++; Debug.LogError("Fold view FAIL · " + message); }
            SurvivalNetworkSession.RunWarpArrivalChecks(Check);
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "-warpArrivalOnly") < 0) SurvivalNetworkSession.RunFoldPresentationChecks(Check);
            Debug.Log(failed == 0 ? "Fold view PASS" : "Fold view FAIL · " + failed);
#if UNITY_EDITOR
            if (Application.isBatchMode) UnityEditor.EditorApplication.Exit(failed == 0 ? 0 : 1);
#endif
        }
    }
}
#endif
