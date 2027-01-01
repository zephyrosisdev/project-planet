using System;
using System.Collections.Generic;
using MassiveArmy.Industrial;
using MassiveArmy.Planetary;
using UnityEngine;

namespace MassiveArmy.Networking
{
    // What crossing a wormhole or folding means to the world. The crossing itself is ordinary shared ship flight,
    // so everyone and everything aboard is already where it should be: in the ship's own frame.
    public sealed partial class SurvivalNetworkSession
    {
        const double PassageHold = 20;
        readonly Dictionary<long, double> passageHolds = new Dictionary<long, double>();
        /// <summary>Just after a crossing, whether to keep flying in the old region's frame. Double precision reaches across
        /// the galaxy, so nothing is lost by waiting until everyone aboard has the new planet loaded.</summary>
        bool HoldRegion(SurvivalShipState ship, int target)
        {
            if (!passageHolds.TryGetValue(ship.entity, out double until)) return false;
            var definition = universe.Definition(target); var galaxy = universe.Galaxy;
            var place = galaxy.Current[galaxy.NodeFor(universe.Definition(ship.pose.body))].position + SurvivalVehicleSimulation.Position(ship.pose) - galaxy.Current[galaxy.NodeFor(definition)].position;
            // Contact with the ground needs the right region, ready or not.
            bool near = place.Magnitude - definition.radius < Math.Max(definition.ReliefBound, definition.atmosphereHeight) + 20000;
            // Changing region rebuilds the scene, so it also waits until the mouth has closed behind the ship.
            bool waiting = authority.World.multiplayer.simulationSeconds < until - (PassageHold - 6) * Config.testTimeScale;
            foreach (var peer in peers.Values) waiting |= peer.record.attachedShip == ship.entity && peer.regionBody != 0 && peer.readyBody != target;
            if (!near && waiting && authority.World.multiplayer.simulationSeconds < until) return true;
            passageHolds.Remove(ship.entity);
            return false;
        }

        /// <summary>The planet ahead in warp, or waiting on the far side of a fold being charged or a mouth close by, or null.</summary>
        PlanetDefinition FarSide(SurvivalShipState ship, in PlanetShipSimulationSnapshot flight, PlanetDefinition current)
        {
            var galaxy = universe.Galaxy;
            string wanted = flight.fold.target;
            if (!string.IsNullOrEmpty(wanted))
            {
                int node = Array.FindIndex(galaxy.Nodes, body => body.stableId == wanted);
                if (node >= 0 && galaxy.Nodes[node].planet >= 0 && (flight.fold.open || flight.fold.charge > .4f)) return Loadable(universe.Bodies[galaxy.Nodes[node].planet], current);
                return null;
            }
            var here = galaxy.Current[galaxy.NodeFor(current)].position + SurvivalVehicleSimulation.Position(ship.pose);
            if (flight.crossing.active) return Loadable(PlanetBeside(galaxy.Current[galaxy.Nodes[flight.crossing.hole].passage].position), current);
            if (galaxy.NearHole(here, galaxy.Current, 4, out int falling, out _) && galaxy.Nodes[falling].passage >= 0) return Loadable(PlanetBeside(galaxy.Current[galaxy.Nodes[falling].passage].position), current);
            if (flight.cruiseActive)
                return Loadable(WarpCourse(here, Double3.Rotate(flight.pose.rotation, new Double3(0, 0, 1))), current);
            if (PlanetSpacecraft.HeldBeyond(flight.held, galaxy, here, out var beyond)) return Loadable(PlanetBeside(beyond), current);
            foreach (int mouth in galaxy.MouthNodes)
            {
                if ((here - galaxy.Current[mouth].position).Magnitude > galaxy.Nodes[mouth].radius * 60) continue;
                return Loadable(PlanetBeside(galaxy.Current[galaxy.Nodes[mouth].partner].position), current);
            }
            return null;
        }
        /// <summary>The nearest planet to a point, if it looks big enough from there to be worth loading.</summary>
        PlanetDefinition PlanetBeside(Double3 point)
        {
            PlanetDefinition nearest = null; double closest = double.MaxValue;
            foreach (var body in universe.Bodies)
            {
                double distance = (point - universe.Galaxy.Current[universe.Galaxy.NodeFor(body)].position).Magnitude;
                if (distance - body.radius >= closest) continue;
                closest = distance - body.radius;
                nearest = PlanetSystemDefinition.MeetsScreenFraction(body.radius, distance, PlanetRtsCamera.VerticalFieldOfView, PlanetSystemDefinition.PreparationScreenFraction) ? body : null;
            }
            return nearest;
        }
        /// <summary>The first planet that lies near the line of a warp. Warp covers the distance at which planets otherwise
        /// start to load in a fraction of a second, so this one is loaded from as far out as the ship is pointed at it.</summary>
        PlanetDefinition WarpCourse(Double3 from, Double3 ahead)
        {
            var galaxy = universe.Galaxy; PlanetDefinition first = null; double nearest = double.MaxValue;
            foreach (var body in universe.Bodies)
            {
                var way = galaxy.Current[galaxy.NodeFor(body)].position - from; double along = way.x * ahead.x + way.y * ahead.y + way.z * ahead.z;
                if (along <= 0 || along >= nearest || (way - ahead * along).Magnitude > PlanetSpacecraft.WarpArrivalReach(body.radius)) continue;
                nearest = along; first = body;
            }
            return first;
        }
        PlanetDefinition Loadable(PlanetDefinition body, PlanetDefinition current) =>
            body != null && body.bodyId != current.bodyId && universe.Owns(body.bodyId, Config.instanceId) ? body : null;

        /// <summary>Compares a ship before and after a step on the server.</summary>
        void NoteShipPassage(SurvivalShipState ship, PlanetSpacecraft craft, in PlanetShipSimulationSnapshot before, in PlanetShipSimulationSnapshot after)
        {
            if (after.passages != before.passages) passageHolds[ship.entity] = authority.World.multiplayer.simulationSeconds + PassageHold * Config.testTimeScale;
            // Out of warp the scene is ready to change at once, but still waits a moment for a planet that is loading.
            else if (before.cruiseActive && !after.cruiseActive) passageHolds[ship.entity] = authority.World.multiplayer.simulationSeconds + (PassageHold - 6) * Config.testTimeScale;
            if (after.passages != before.passages && craft.LastMouth >= 0)
                foreach (var peer in peers.Values)
                {
                    if (peer.record.attachedShip != ship.entity) continue;
                    PlanetNavigationSensors.ChartMouth(universe.Galaxy, craft.LastMouth, peer.record.navigationSurvey);
                    if (!craft.Crossing.active) continue;
                    peer.record.worldline = craft.CrossedWorldline(peer.record.worldline);
                    peer.motion.notice = "Through to " + universe.Galaxy.Nodes[craft.LastMouth].name + " · now in " + Worldline.Title(peer.record.worldline);
                    peer.takeoffNoticeUntil = clock.Tick + 12 * Config.tickRate;
                }
            if (after.fold.surges == before.fold.surges) return;
            foreach (var peer in peers.Values)
            {
                if (peer.record.attachedShip != ship.entity) continue;
                var actor = authority.World.Actor(peer.record.actor);
                if (actor.GodMode || actor.health <= 0) continue;
                actor.health = Math.Max(Math.Min(actor.health, ShipFold.CrewFloor), actor.health - ShipFold.CrewHarm);
            }
        }

        /// <summary>Suited survivors cross too, on their own.</summary>
        void StepWormholeSwimmers(float dt)
        {
            var galaxy = universe?.Galaxy;
            if (galaxy == null) return;
            foreach (var peer in peers.Values)
            {
                var motion = peer.motion;
                if (!motion.eva || peer.record.attachedShip != 0) continue;
                var definition = universe.Definition(motion.pose.body);
                if (definition == null) continue;
                var frame = galaxy.Current[galaxy.NodeFor(definition)];
                foreach (int node in galaxy.MouthNodes)
                {
                    var mouth = galaxy.Current[node];
                    var end = frame.position + SurvivalVehicleSimulation.Position(motion.pose) - mouth.position;
                    var velocity = EvaVelocity(motion) + frame.velocity - mouth.velocity;
                    if (!Wormhole.Touches(end - velocity * dt, end, galaxy.Nodes[node].radius, out var at)) continue;
                    int partner = galaxy.Nodes[node].partner;
                    var facing = Quaternion.LookRotation(new Vector3((float)motion.forwardX, (float)motion.forwardY, (float)motion.forwardZ).sqrMagnitude > .01f ? new Vector3((float)motion.forwardX, (float)motion.forwardY, (float)motion.forwardZ) : Vector3.forward);
                    Wormhole.Cross(ref at, ref velocity, ref facing, galaxy.Nodes[partner].radius);
                    var place = galaxy.Current[partner].position + at - frame.position;
                    velocity = velocity + galaxy.Current[partner].velocity - frame.velocity;
                    motion.pose.x = place.x; motion.pose.y = place.y; motion.pose.z = place.z;
                    motion.evaVelocityX = velocity.x; motion.evaVelocityY = velocity.y; motion.evaVelocityZ = velocity.z;
                    motion.evaSuitX = motion.evaSuitY = motion.evaSuitZ = 0;
                    var ahead = facing * Vector3.forward;
                    motion.forwardX = ahead.x; motion.forwardY = ahead.y; motion.forwardZ = ahead.z;
                    motion.epoch++; peer.input.Clear();
                    StoreEva(motion, peer.record);
                    authority.World.Actor(peer.record.actor).pose = ActorPose(motion);
                    PlanetNavigationSensors.ChartMouth(galaxy, partner, peer.record.navigationSurvey);
                    break;
                }
            }
        }

        string FoldAction(PlanetSpacecraft craft, SurvivalShipState ship, CelestialBody node, bool known, bool located)
        {
            if (!known && !located) return "Locate the signal before folding to it";
            if (ship.dockedStation != 0) return "Undock before folding";
            if (node.planet >= 0 && !universe.Owns(universe.Bodies[node.planet].bodyId, Config.instanceId))
                return "Destination is outside this server's travel region";
            return craft.EngageFold(node.stableId, out var reason) ? null : reason;
        }
    }
}
