using System;
using System.IO;
using MassiveArmy.Industrial;

internal static class DroidChecks
{
    internal static void Run(Action<bool, string> check)
    {
        var world = new IndustrialWorld();
        var launch = new FramePose { body = 1, y = 10006 };
        var owner = world.Register(1, launch);
        world.Register(2, launch);
        owner.inventory.EnableSlots(40);
        var ship = new SurvivalShipState { entity = 123, owner = owner.id, pose = launch };
        var path = Path.GetFullPath("TestResults/Multiplayer/droids-" + Guid.NewGuid().ToString("N") + ".xml");
        var tree = Node(world.nextId, "oak-tree", 35);
        var ore = Node(world.nextId + 1, "iron-node", 55);
        var rabbit = Node(world.nextId + 2, "rabbit", 42);
        var secondOre = Node(world.nextId + 3, "iron-node", 80);

        SurvivalNatureNode Node(long id, string kind, double z)
        {
            var def = SurvivalNatureCatalogue.Definitions[kind];
            var pose = new FramePose { body = 1, y = 10000, z = z };
            return new SurvivalNatureNode { id = id, kind = kind, pose = pose, home = pose, health = def.health, remaining = def.supply };
        }

        using (var authority = new IndustrialAuthority(world, path))
        {
            authority.Save();
            authority.InitializeNatureChunk(new SurvivalNatureChunk { key = "droid-test", nodes = { tree, ore, rabbit, secondOre } });
            authority.EnsureDroids(ship);
            var initial = world.DroidBay(ship.entity);
            authority.EnsureDroids(ship);
            check(initial == world.DroidBay(ship.entity) && initial.droids.Count == 2 && !initial.Deployed,
                "A ship gets two persistent idle droids once");
            check(authority.OrderDroid(2, ship, 0, "wood", launch) != null, "Only the owner can dispatch ship droids");
            ship.landed = false;
            check(authority.OrderDroid(1, ship, 0, "wood", launch) != null, "An airborne ship cannot dispatch droids");
            ship.landed = true;

            void Step(int count)
            {
                for (int i = 0; i < count; i++)
                {
                    authority.Step(5);
                    authority.StepDroids(new[] { ship }, (_, __) => launch, (_, goal, __) => goal,
                        (from, node) => from.Distance(node.pose) <= 7.25);
                }
            }

            check(authority.OrderDroid(1, ship, 0, "wood", launch) == null &&
                authority.OrderDroid(1, ship, 1, "mine", launch) == null &&
                authority.OrderDroid(1, ship, 0, "hunt", launch) != null, "Each droid accepts one live order at a time");
            Step(2);
            var bay = world.DroidBay(ship.entity);
            check(bay.droids[0].inventory.Count("wood") > 0 && bay.droids[1].inventory.Count("iron-ore") > 0 &&
                bay.cargo.Used == 0 && owner.inventory.Count("wood") == 0,
                "Wood and ore travel in separate droid inventories before either reaches the hold");
            Step(6);
            bay = world.DroidBay(ship.entity);
            check(ore.remaining == 0 && bay.droids[1].pose.frame == 0 && bay.cargo.Count("iron-ore") == 0,
                "A droid keeps mining with a partial load after depleting its first node");
            Step(7);
            bay = world.DroidBay(ship.entity);
            check(bay.cargo.Count("wood") == 60 && bay.cargo.Count("iron-ore") == 60 &&
                bay.droids[0].assignment == "wood" && bay.droids[1].assignment == "mine" && secondOre.stage == 2,
                "Two ore deposits fill one cargo load and both droids keep their assignments after unloading");
            var checkpoint = IndustrialAuthority.Restore(IndustrialAuthority.Snapshot(world));
            check(checkpoint.DroidBay(ship.entity).droids[1].assignment == "mine", "A repeated assignment survives a checkpoint");
            check(authority.OrderDroid(1, ship, 0, "return", launch) == null &&
                authority.OrderDroid(1, ship, 1, "return", launch) == null, "Stop cancels repeat work whether at the ship or deployed");
            Step(4);
            check(!world.DroidBay(ship.entity).Deployed, "Stopped droids remain aboard");
            check(authority.OrderDroid(1, ship, 1, "hunt", launch) == null, "Idle droids can accept a hunting job");
            Step(8);
            bay = world.DroidBay(ship.entity);
            check(bay.Deployed && rabbit.stage == 2 && bay.droids[1].inventory.Count("raw-meat") == 2 &&
                bay.cargo.Count("raw-meat") == 0, "A partial hunting load stays in the field while waiting for more wildlife");
            check(authority.OrderDroid(1, ship, 1, "return", launch) == null, "Stop and Recall brings back a partial load");
            Step(4);
            bay = world.DroidBay(ship.entity);
            check(!bay.Deployed && bay.cargo.Count("raw-meat") == 2 && bay.cargo.Count("hide") == 1,
                "Recall unloads the partial load without sending the droid out again");
            int slot = bay.cargo.items.Find(item => item.item == "wood").slot;
            check(authority.TransferDroidCargo(2, ship.entity, slot, "wood", 1, true) != null &&
                authority.TransferDroidCargo(1, ship.entity, slot, "wood", 80, true) != null,
                "Ship hold rejects nonowners and overdraws");
            int oldRevision = owner.inventory.revision;
            check(authority.TransferDroidCargo(1, ship.entity, slot, "wood", 10, true) == null &&
                owner.inventory.Count("wood") == 10 && owner.inventory.revision > oldRevision,
                "Withdrawing cargo atomically advances the player's inventory");
            int backpack = owner.inventory.items.Find(item => item.item == "wood").slot;
            check(authority.TransferDroidCargo(1, ship.entity, backpack, "wood", 3, false) == null,
                "The owner can store resources in the ship hold");
        }
        var recovered = IndustrialAuthority.Load(path);
        var restored = recovered.DroidBay(ship.entity);
        check(restored.droids.Count == 2 && !restored.Deployed && recovered.Nature(tree.id).stage == 2 &&
            recovered.Actor(1).inventory.Count("wood") == 7 && restored.cargo.Count("wood") == 61 &&
            restored.cargo.Count("raw-meat") == 2, "Journal recovery conserves the ship hold, backpack, droids and yields together");
    }
}
