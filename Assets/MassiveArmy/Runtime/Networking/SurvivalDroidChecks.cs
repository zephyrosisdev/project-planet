#if UNITY_EDITOR || UNITY_SERVER
using System;
using MassiveArmy.Industrial;
using MassiveArmy.Planetary;
using UnityEngine;

namespace MassiveArmy.Networking
{
    public sealed partial class SurvivalNetworkSession
    {
        internal static void RunDroidChecks(Action<bool, string> check)
        {
            var definition = ServerDefinition(73129);
            definition.radius = 12000000;
            definition.terrainHeight = 0;
            definition.stampTerrain = false;
            definition.oceanHeight = -35;
            var surface = new PlanetSurface(definition);
            var go = new GameObject("Headless droid flight fixture");
            var session = go.AddComponent<SurvivalNetworkSession>();
            var world = new IndustrialWorld { multiplayer = new SurvivalSessionState() };
            using var store = new IndustrialAuthority(world);
            try
            {
                session.authority = store;
                session.Config = new SurvivalServerConfig();
                session.surfaces.Add(1, surface);
                var ship = new SurvivalShipState { entity = 21, owner = 1, pose = new FramePose { body = 1, y = definition.radius + 8 } };
                world.multiplayer.ships.Add(ship);
                var hold = SurvivalShipInteriorModel.World(ship, ShipModules.P(0, -4, -24));
                var owner = world.Register(1, hold);
                var guest = world.Register(2, hold);
                owner.inventory.EnableSlots(40);
                var ownerRecord = new SurvivalPlayerRecord { actor = 1, attachedShip = ship.entity };
                var guestRecord = new SurvivalPlayerRecord { actor = 2, attachedShip = ship.entity };
                world.multiplayer.players.Add(ownerRecord);
                world.multiplayer.players.Add(guestRecord);
                var peer = new Peer { record = ownerRecord };
                session.peers.Add(1, peer);
                session.peers.Add(2, new Peer { record = guestRecord });
                // Keep this region deterministic and put the target on dry ground astern.
                var launch = SurvivalDroidFlight.Launch(ship, 0);
                var tilted = ship.Copy();
                var tilt = Quaternion.Euler(9, 42, -7);
                tilted.rotationX = tilt.x; tilted.rotationY = tilt.y; tilted.rotationZ = tilt.z; tilted.rotationW = tilt.w;
                check(SurvivalDroidFlight.Launch(tilted, 0).Distance(
                    SurvivalShipInteriorModel.World(tilted, IndustrialAuthority.DroidDock(tilted, 0))) < 1e-8,
                    "A tilted ship releases the droid at its actual stern berth");
                int gx = (int)Math.Floor(launch.x / SurvivalNatureRuntime.Cell);
                int gy = (int)Math.Floor(launch.y / SurvivalNatureRuntime.Cell);
                int gz = (int)Math.Floor(launch.z / SurvivalNatureRuntime.Cell);
                for (int x = -3; x <= 3; x++)
                    for (int y = -3; y <= 3; y++)
                        for (int z = -3; z <= 3; z++) world.natureChunks.Add($"1:{gx+x}:{gy+y}:{gz+z}");
                var ground = surface.ProjectToSurface(new Double3(-18, definition.radius, -109), .05);
                var tree = new SurvivalNatureNode { id = world.nextId, kind = "oak-tree", health = 100, remaining = 60,
                    pose = SurvivalDroidFlight.Pose(1, ground), home = SurvivalDroidFlight.Pose(1, ground) };
                store.InitializeNatureChunk(new SurvivalNatureChunk { key = "droid-tree", nodes = { tree } });
                session.serverContacts.Put(NatureContact(tree));
                int meshes = Resources.FindObjectsOfTypeAll<Mesh>().Length;
                int cameras = Resources.FindObjectsOfTypeAll<Camera>().Length;

                session.UpdateDroids();
                ownerRecord.attachedShip = 0;
                owner.pose = new FramePose { body = 2, y = definition.radius, z = 5000 };
                var order = new SurvivalAction { kind = "droid-order", entity = ship.entity, slot = 0, item = "wood" };
                check(session.DroidAction(session.peers[2], order) != null && session.DroidAction(peer, order) == null,
                    "The authenticated owner can dispatch droids on another planet, while guests cannot dispatch them");
                ownerRecord.attachedShip=ship.entity;
                ownerRecord.controlledShip=ship.entity;
                ship.pilot=owner.id;
                peer.motion=new SurvivalMotion{actor=owner.id,ship=ship,pose=ship.pose};
                string denied=session.RequestShipTakeoff(peer,ship.entity);
                check(denied?.Contains("F8")==true&&ship.landed&&!ship.autoFlight&&
                    peer.motion.notice==denied&&peer.takeoffNoticeUntil>session.clock.Tick,
                    "Takeoff blocked by deployed droids leaves the ship parked and retains the reason for subsequent snapshots");
                check(session.RequestShipTakeoff(session.peers[2],ship.entity)!=null,
                    "Only the controlling owner can request takeoff");
                ship.pilot=ownerRecord.controlledShip=ownerRecord.attachedShip=0;
                session.PublishDroids();
                check(session.entities[DroidEntity(ship.entity, 0)].data == "" &&
                    session.entities[DroidEntity(ship.entity, 1)].requiredParent == ship.entity * 8 + 5,
                    "Public droid updates contain only presentation state and identify necessary ship parents");

                bool flew = false, carried = false, speedBounded = true;
                var previous = launch;
                double dockingGap = double.PositiveInfinity;
                for (int step = 0; step < 100 && world.DroidBay(ship.entity).Deployed; step++)
                {
                    store.Step(5);
                    session.UpdateDroids();
                    var droid = world.DroidBay(ship.entity).droids[0];
                    flew |= droid.pose.frame == 0 && droid.pose.Distance(launch) > 1;
                    carried |= droid.inventory.Count("wood") > 0;
                    if (droid.pose.frame == 0)
                        speedBounded &= droid.pose.Distance(previous) <= 2.501;
                    if (droid.pose.frame != 0)
                        dockingGap = previous.Distance(SurvivalShipInteriorModel.World(ship, droid.pose));
                    previous = droid.pose;
                }
                var bay = world.DroidBay(ship.entity);
                check(flew && carried && speedBounded && !bay.Deployed && bay.cargo.Count("wood") == 60 && tree.stage == 1,
                    "Headless surface sampling flies a droid to an actual tree, harvests it and returns its cargo at large-world scale");
                check(dockingGap <= .15, "The flight arrives at the stern berth before the droid attaches");
                int slot = bay.cargo.items.Find(stack => stack.item == "wood").slot;
                var take = new SurvivalAction { kind = "hold-withdraw", entity = ship.entity, slot = slot, item = "wood", count = 5 };
                check(session.DroidAction(peer, take) != null, "Ship cargo cannot be withdrawn remotely");
                ownerRecord.attachedShip = ship.entity;
                owner.pose = hold;
                owner.pose.z += 20;
                check(session.DroidAction(peer, take) != null, "The hold rejects remote transfers even from the ship owner");
                owner.pose = hold;
                check(session.DroidAction(peer, take) == null && owner.inventory.Count("wood") == 5,
                    "The owner can take droid resources while within hangar hold reach");
                store.Step(5);
                session.UpdateDroids();
                check(world.DroidBay(ship.entity).Deployed, "Unloading a full load automatically starts the same job again");
                ownerRecord.attachedShip = 0;
                owner.pose = new FramePose { body = 2, y = definition.radius, z = 5000 };
                var stop = new SurvivalAction { kind = "droid-order", entity = ship.entity, item = "return" };
                check(session.DroidAction(session.peers[2], stop) != null && session.DroidAction(peer, stop) == null,
                    "A respawned owner can stop and recall from another planet, while guests cannot cancel the job");
                store.Step(5);
                session.UpdateDroids();
                check(session.SealForTakeoff(ship) && Resources.FindObjectsOfTypeAll<Mesh>().Length == meshes &&
                    Resources.FindObjectsOfTypeAll<Camera>().Length == cameras,
                    "Droid return clears the takeoff interlock without creating headless render resources");
                var layout=ShipModules.Starter(owner.id);
                world.ships.Add(layout);
                ownerRecord.attachedShip=ownerRecord.controlledShip=ship.entity;
                ship.pilot=owner.id;
                ship.physics=JsonUtility.ToJson(new PlanetShipSimulationSnapshot{
                    pose=new SpacePose{position=SurvivalVehicleSimulation.Position(ship.pose),rotation=Quaternion.identity},
                    landed=true,gear=true});
                check(session.RequestShipTakeoff(peer,ship.entity)==null&&ship.autoFlight&&!ship.landed&&
                    JsonUtility.FromJson<PlanetShipSimulationSnapshot>(ship.physics).autoElapsed==0,
                    "Cleared takeoff starts the authoritative lift plan without advancing simulation from the request");
            }
            finally
            {
                session.DisposeShipSimulations();
                session.authority = null;
                DestroyImmediate(go);
                DestroyImmediate(definition);
            }
        }
    }
}
#endif
