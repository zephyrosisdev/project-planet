using System;
using MassiveArmy.Industrial;
using MassiveArmy.Planetary;
using UnityEngine;

namespace MassiveArmy.Networking
{
    // What a black hole does to ships and swimmers. The fall itself is ordinary shared ship flight.
    public sealed partial class SurvivalNetworkSession
    {
        /// <summary>Everyone connected and aboard dies; the ship, its cargo and what they carried are found
        /// at the owner's spawn point, so a fall costs the trip and never the ship.</summary>
        void RecoverSwallowedShip(SurvivalShipState ship, ShipSimulation simulation)
        {
            string hole = universe.Galaxy.Nodes[simulation.ship.SwallowedBy].name;
            var owner = authority.World.multiplayer.players.Find(p => p.actor == ship.owner);
            var home = owner?.spawn ?? default;
            if (home.frame != 0 || !surfaces.ContainsKey(home.body) || SurvivalVehicleSimulation.Position(home).Magnitude < 1)
            {
                int body = surfaces.ContainsKey(universe.State.homeBody) ? universe.State.homeBody : ship.pose.body;
                var top = surfaces[body].ProjectToSurface(new Double3(0, surfaces[body].Definition.radius, 0), 0);
                home = new FramePose { body = body, x = top.x, y = top.y, z = top.z };
            }
            bool landed = FindShipBerth(home, ship.collisionRadius, ship.entity, out var place, out var rotation);
            if (!landed)
            {
                var definition = surfaces[home.body].Definition;
                var up = PlanetPrecisionPolicy.Direction(SurvivalVehicleSimulation.Position(home));
                place = new Double3(up) * (definition.radius + Math.Max(surfaces[home.body].SampleHeight(up), definition.oceanHeight) + 1500);
                rotation = Quaternion.FromToRotation(Vector3.up, up);
            }
            var snapshot = new PlanetShipSimulationSnapshot
            {
                pose = new SpacePose { position = place, rotation = rotation },
                gear = true, landed = landed, assist = true, heldClearance = landed ? 88 : 1500
            };
            ship.rearOpen = ship.innerOpen = ship.bayOpen = ship.stairOpen = false;
            interiorModels.Remove(ship.entity);
            ClearCampReservation(ship);
            PlaceShip(ship, home.body, snapshot);
            CaptureShip(ship, GetShipSimulation(ship, authority.World.Ship(ship.owner), surfaces[home.body].Definition));
            foreach (var player in authority.World.multiplayer.players)
            {
                if (player.attachedShip != ship.entity) continue;
                var actor = authority.World.Actor(player.actor);
                actor.pose = AttachedActorPose(player, ship);
                // Survivors who had already disconnected wake up aboard the recovered ship.
                if (!actor.GodMode && !actor.networkAbsent) actor.health = 0;
            }
            Debug.Log("Ship " + ship.entity + " fell into " + hole + "; recovered on body " + home.body);
        }

        void StepBlackHoles()
        {
            if (universe?.Galaxy == null) return;
            foreach (var ship in authority.World.multiplayer.ships)
                if (shipSimulations.TryGetValue(ship.entity, out var simulation) && simulation.ship.SwallowedBy >= 0)
                    RecoverSwallowedShip(ship, simulation);
            foreach (var peer in peers.Values)
            {
                if (!peer.motion.eva || peer.record.attachedShip != 0) continue;
                var actor = authority.World.Actor(peer.record.actor);
                if (actor.GodMode || !NearHole(peer.motion.pose, BlackHole.Capture, out _, out _) && !NearWhite(peer.motion.pose)) continue;
                actor.health = 0;
            }
        }

        bool NearHole(FramePose pose, double radii, out CelestialBody hole, out Double3 radial)
        {
            hole = null; radial = default;
            var galaxy = universe?.Galaxy;
            var definition = galaxy == null ? null : universe.Definition(pose.body);
            if (definition == null) return false;
            var here = galaxy.Current[galaxy.NodeFor(definition)].position + SurvivalVehicleSimulation.Position(pose);
            if (!galaxy.NearHole(here, galaxy.Current, radii, out int node, out radial)) return false;
            hole = galaxy.Nodes[node];
            return true;
        }

        /// <summary>A suit is no protection at the edge of a white hole.</summary>
        bool NearWhite(FramePose pose)
        {
            var galaxy = universe?.Galaxy; var definition = galaxy == null ? null : universe.Definition(pose.body);
            return definition != null && galaxy.NearWhite(galaxy.Current[galaxy.NodeFor(definition)].position + SurvivalVehicleSimulation.Position(pose), galaxy.Current, WhiteHole.Shell, out _, out _);
        }

        /// <summary>A suited survivor falls with the ship they stepped out of.</summary>
        Double3 HolePull(FramePose pose)
        {
            if (!NearHole(pose, 60, out var hole, out var radial)) return default;
            double distance = Math.Max(1, radial.Magnitude);
            return radial * (-hole.GravityAt(distance) / distance);
        }
    }
}
