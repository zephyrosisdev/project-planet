#if UNITY_EDITOR || UNITY_SERVER
using System;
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

            using var store = new IndustrialAuthority(world);
            var host = new GameObject("Console authority fixture");
            var session = host.AddComponent<SurvivalNetworkSession>();
            session.authority = store;
            session.consoleAdmins = new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);
            try
            {
                var peer = new Peer { record = record };
                long wood = actor.inventory.Count("wood");
                const string GiveWood = "give item \"wood\" \"5\"";
                check(session.ExecuteConsole(peer, GiveWood, out _) != null && actor.inventory.Count("wood") == wood,
                    "An authenticated but unlisted player cannot grant items");
                session.consoleAdmins.Add(record.identity);
                check(session.ExecuteConsole(peer, GiveWood, out _) == null && actor.inventory.Count("wood") == wood + 5,
                    "An allowlisted player grants a bounded quantity into their own inventory");
                check(session.ExecuteConsole(peer, "give item wood -1", out _) != null && actor.inventory.Count("wood") == wood + 5,
                    "Malformed grant quantities leave inventory unchanged");
                check(session.ExecuteConsole(peer, "god", out _) == null && actor.GodMode && actor.health == 100,
                    "God mode heals and protects the authorized character");
                record.thirst = 0;
                StepFoodAndWater(record, actor, true, true, 1);
                check(actor.health == 100, "God mode prevents deprivation damage");
                check(session.ExecuteConsole(peer, "god", out _) == null && !actor.GodMode,
                    "Repeating god restores vulnerability");
            }
            finally
            {
                session.authority = null;
                DestroyImmediate(host);
            }
        }
    }
}
#endif
