#if UNITY_EDITOR || UNITY_SERVER
using System;
using System.IO;
using MassiveArmy.Industrial;
using MassiveArmy.Planetary;
using UnityEngine;

namespace MassiveArmy.Networking
{
    public sealed partial class SurvivalNetworkSession
    {
        static void RunShipConsoleChecks(SurvivalNetworkSession session, IndustrialAuthority store, Peer peer, SurvivalPlayerRecord record, Action<bool, string> check)
        {
            var world = store.World;
            var actor = world.Actor(record.actor);
            world.multiplayer ??= new SurvivalSessionState();
            var assembly = ShipModules.Starter(actor.id);
            assembly.id = 700;
            assembly.Refit();
            world.ships.Add(assembly);
            var ship = new SurvivalShipState { entity = 700, owner = actor.id, landed = true, rotationW = 1, rearOpen = true, pose = new FramePose { body = 1, y = 10000 } };
            world.multiplayer.ships.Add(ship);
            actor.pose = new FramePose { body = 1, x = 90, y = 9992 };
            const string Order = "ship random warship medium military 5";
            long revision = assembly.revision;
            bool Refused(string order) => session.ExecuteConsole(peer, order, out _) != null && assembly.revision == revision;

            var stranger = new Peer { record = new SurvivalPlayerRecord { actor = actor.id, identity = "someone-else" } };
            check(session.ExecuteConsole(stranger, Order, out _) != null && assembly.revision == revision, "Only a listed admin can change a ship from the console");
            check(!AllowedIndustrial.Contains("ship-design"), "A client cannot send the ship design command itself");
            check(Refused("ship random battlestar") && Refused("ship"), "Unknown ship words change nothing");
            ship.landed = false;
            check(Refused(Order), "A flying ship cannot be replaced");
            ship.landed = true;
            ship.pilot = actor.id;
            check(Refused(Order), "A ship with a pilot cannot be replaced");
            ship.pilot = 0;
            var passenger = new SurvivalPlayerRecord { actor = 99, identity = "passenger", attachedShip = 700 };
            world.multiplayer.players.Add(passenger);
            check(Refused(Order), "A ship with someone aboard cannot be replaced");
            world.multiplayer.players.Remove(passenger);
            actor.pose = new FramePose { body = 1, x = 4, y = 9992 };
            check(Refused(Order), "Nobody can be caught inside the new hull");
            actor.pose = new FramePose { body = 1, x = 90, y = 9992 };
            var bag = new RespawnPoint { id = 5, owner = actor.id, pose = new FramePose { body = 1, frame = 700 } };
            world.respawnPoints.Add(bag);
            check(Refused(Order), "A ship holding a respawn point cannot be replaced");
            world.respawnPoints.Remove(bag);
            string error = session.ExecuteConsole(peer, Order, out var feedback);
            check(error == null && assembly.revision > revision && !ship.rearOpen && feedback.Contains("warship medium military 5") && ShipGenerator.Faults(assembly.blueprint).Count == 0,
                "An admin's landed, empty ship becomes the one asked for " + error);
            check(session.ExecuteConsole(peer, "ship starter", out _) == null && assembly.blueprint.stock == ShipDesigns.StockVersion, "The starting ship can be put back from the console");
            // The designer: an owner sends a design code, and the server trusts none of it.
            var guest = new Peer { record = new SurvivalPlayerRecord { actor = actor.id, identity = "someone-else" } };
            string Refit(string code, out string said) { guest.nextRefit = 0; return session.RefitShip(guest, code, out said); }
            var board = new ShipDesigner(ShipGenerator.Create(new ShipBrief(ShipRole.Scout, ShipSize.Medium, ShipStyle.Frontier, 3)));
            board.Rename("Night heron");
            var trim = board.Design.parts.Find(p => p.part == "antenna" || p.part == "light" || p.part == "fin" || p.part == "wing");
            check(trim != null && board.Remove(trim.id) == null, "The test design is changed by hand");
            string order = ShipDesignCode.Write(board.Finished());
            revision = assembly.revision;
            check(Refit(null, out _) != null && Refit("starter", out _) != null && Refit(order.Substring(0, order.Length - 30), out _) != null && assembly.revision == revision, "Only a whole design code changes a ship, not a console brief");
            var hollow = new ShipDesigner(board.Design);
            hollow.Remove(hollow.Design.parts.Find(p => p.part == "cockpit").id);
            check(Refit(ShipDesignCode.Write(hollow.Design), out _)?.Contains("cockpit") == true && assembly.revision == revision, "The server refuses a ship that cannot fly, whatever the client thinks");
            ship.landed = false;
            check(Refit(order, out _) != null && assembly.revision == revision, "A flying ship cannot be redesigned");
            ship.landed = true;
            var neighbour = ShipModules.Starter(77);
            neighbour.id = 701;
            neighbour.Refit();
            world.ships.Add(neighbour);
            var parked = new SurvivalShipState { entity = 701, owner = 77, landed = true, rotationW = 1, pose = new FramePose { body = 1, x = 9, y = 10000 } };
            world.multiplayer.ships.Add(parked);
            check(Refit(order, out _)?.Contains("Another ship") == true, "A new hull cannot grow through a ship parked beside it");
            parked.pose = new FramePose { body = 1, x = 80, y = 10000 };
            error = Refit(order, out feedback);
            check(error == null && assembly.blueprint.name == "Night heron" && feedback.Contains("Night heron") && assembly.blueprint.parts.Count == board.Design.parts.Count, "Any owner can redesign their own ship without being an admin " + error);
            check(session.RefitShip(guest, order, out _) != null, "Redesigns are rate limited");
            check(neighbour.blueprint.stock == ShipDesigns.StockVersion, "Nobody else's ship changes");
            world.multiplayer.ships.Remove(parked);
            world.ships.Remove(neighbour);
            world.multiplayer.ships.Remove(ship);
            world.ships.Remove(assembly);
        }

        internal static void RunConsoleChecks(Action<bool, string> check)
        {
            var defaults = ReadServerConfig("{}");
            check(defaults.hungerEnabled && defaults.thirstEnabled, "Legacy server configuration keeps food and water needs enabled");
            check(defaults.adminPlayerIds.Length == 0, "Legacy server configuration starts with an empty admin list");
            check(!ReadServerConfig("{\"hungerEnabled\":false}").hungerEnabled, "Hunger can be disabled in server configuration");

            var world = new IndustrialWorld();
            var actor = world.Register(1, default);
            var record = new SurvivalPlayerRecord { actor = actor.id, identity = "console-fixture", hunger = 0, thirst = 100 };
            StepFoodAndWater(record, actor, false, true, 1);
            check(record.hunger == 100 && actor.health == 100 && record.thirst < 100, "Disabled hunger restores food and leaves thirst active");
            record.thirst = 0;
            StepFoodAndWater(record, actor, false, true, 1);
            check(actor.health == 99.5, "Disabled hunger still permits dehydration damage");

            actor.health = 100;
            record.hunger = record.thirst = 0;
            StepFoodAndWater(record, actor, false, false, 1);
            check(record.hunger == 100 && record.thirst == 100 && actor.health == 100,
                "Disabling both needs fills depleted meters and prevents deprivation damage");
            record.hunger = record.thirst = 0;
            StepFoodAndWater(record, actor, true, false, 1);
            check(record.thirst == 100 && actor.health == 99.5, "Thirst can be disabled independently of starvation");
            check(!ReadServerConfig("{\"thirstEnabled\":false}").thirstEnabled, "Server config can disable thirst");

            string folder = Path.Combine(Path.GetTempPath(), "survival-console-" + Guid.NewGuid().ToString("N"));
            string checkpoint = Path.Combine(folder, "world.xml");
            using var store = new IndustrialAuthority(world, checkpoint);
            var host = new GameObject("Console authority fixture");
            var session = host.AddComponent<SurvivalNetworkSession>();
            session.authority = store;
            session.Config = ReadServerConfig("{\"adminPlayerIds\":[\" console-fixture \", \"second-admin\", \"\"]}");
            try
            {
                store.Save();
                var peer = new Peer { record = new SurvivalPlayerRecord { actor = actor.id, identity = "Console-fixture" } };
                long wood = actor.inventory.Count("wood");
                const string GiveWood = "give item \"wood\" \"5\"";
                check(session.ExecuteConsole(peer, GiveWood, out _) != null && actor.inventory.Count("wood") == wood,
                    "An authenticated but unlisted player cannot grant items");
                check(session.ExecuteConsole(peer, "world save", out _) != null && !File.Exists(checkpoint + ".bak"),
                    "An authenticated but unlisted player cannot trigger a world checkpoint");
                check(session.PublicConfig().adminPlayerIds.Length == 0 && session.Config.adminPlayerIds.Length == 3,
                    "The welcome configuration excludes admin IDs without changing the server allowlist");
                peer.record = record;
                check(session.ExecuteConsole(peer, GiveWood, out _) == null && actor.inventory.Count("wood") == wood + 5,
                    "A player listed in server.json grants a bounded quantity into their own inventory");
                check(session.ExecuteConsole(peer, "give item wood -1", out _) != null && actor.inventory.Count("wood") == wood + 5,
                    "Malformed grant quantities leave inventory unchanged");
                check(session.ExecuteConsole(peer, "god", out _) == null && actor.GodMode && actor.health == 100,
                    "God mode heals and protects the authorized character");
                record.thirst = 0;
                StepFoodAndWater(record, actor, true, true, 1);
                check(actor.health == 100, "God mode prevents deprivation damage");
                check(session.ExecuteConsole(peer, "god", out _) == null && !actor.GodMode,
                    "Repeating god restores vulnerability");
                check(session.ExecuteConsole(peer, "world save", out var feedback) == null && feedback.Contains("queued"),
                    "An allowlisted player can queue a world checkpoint");
                check(System.Threading.SpinWait.SpinUntil(store.CompleteCheckpoint, TimeSpan.FromSeconds(10)), "The first checkpoint finishes");
                RunShipConsoleChecks(session, store, peer, record, check);
                System.Threading.SpinWait.SpinUntil(store.CompleteCheckpoint, TimeSpan.FromSeconds(10));
                session.nextWorldSaveAt = 0;
                session.ExecuteConsole(peer, "world save", out _);
                double hourly = session.nextWorldSaveAt;
                check(hourly >= 3600 && session.ExecuteConsole(peer, "world save", out _) != null,
                    "A manual checkpoint schedules the next hourly save and rejects concurrent requests");
                check(System.Threading.SpinWait.SpinUntil(store.CompleteCheckpoint, TimeSpan.FromSeconds(10)),
                    "The queued checkpoint reaches disk");
                session.UpdateWorldSave(hourly - .01);
                check(session.nextWorldSaveAt == hourly, "The autosave waits until the one-hour deadline");
                session.UpdateWorldSave(hourly);
                check(session.nextWorldSaveAt == hourly + 3600 &&
                    System.Threading.SpinWait.SpinUntil(store.CompleteCheckpoint, TimeSpan.FromSeconds(10)),
                    "The deadline queues one checkpoint and schedules the next real-time hour");
                store.PersistSurvivorState(actor.id);
                store.JournalCheckpointBytes = 1;
                session.UpdateWorldSave(hourly + 1);
                check(session.nextWorldSaveAt == hourly + 3601 &&
                    System.Threading.SpinWait.SpinUntil(store.CompleteCheckpoint, TimeSpan.FromSeconds(10)),
                    "A journal past its size limit is checkpointed before the hourly deadline");
            }
            finally
            {
                session.authority = null;
                DestroyImmediate(host);
                store.Dispose();
                Directory.Delete(folder, true);
            }
        }
    }
}
#endif
