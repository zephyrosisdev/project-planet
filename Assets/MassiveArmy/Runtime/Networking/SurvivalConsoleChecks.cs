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
