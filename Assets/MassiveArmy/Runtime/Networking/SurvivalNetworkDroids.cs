using System;
using MassiveArmy.Industrial;
using MassiveArmy.Planetary;
using UnityEngine;
using UnityEngine.InputSystem;

namespace MassiveArmy.Networking
{
    public sealed partial class SurvivalNetworkSession
    {
        bool droidMenuOpen;
        Vector2 droidScroll;
        bool showBackpack;
        int droidInventorySlot = -1;
        double nextDroidTick;

        bool DroidBlocked(int body, Double3 from, Double3 to, long ignore) =>
            serverContacts.RayBlocked(body, from, to, ignore);

        void UpdateDroids()
        {
            if (authority.World.tick < nextDroidTick) return;
            nextDroidTick = authority.World.tick + SurvivalDroidFlight.StepTicks;
            var ships = authority.World.multiplayer.ships;
            foreach (var peer in peers.Values)
            {
                var ship = ships.Find(candidate => candidate.owner == peer.record.actor);
                if (ship != null) authority.EnsureDroids(ship);
            }
            authority.StepDroids(ships, SurvivalDroidFlight.Launch,
                (from, to, docking) => SurvivalDroidFlight.Advance(surfaces[from.body], from, to, docking,
                    (a,b,ignore) => DroidBlocked(from.body,a,b,ignore)),
                (from,node) => SurvivalDroidFlight.CanWork(surfaces[from.body], from, node,
                    (a,b,ignore) => DroidBlocked(from.body,a,b,ignore)));
        }

        string DroidAction(Peer peer, SurvivalAction action)
        {
            var ship = authority.World.multiplayer.ships.Find(candidate => candidate.entity == action.entity);
            var actor = authority.World.Actor(peer.record.actor);
            if (ship == null || ship.owner != actor.id) return "Your ship is unavailable";
            authority.EnsureDroids(ship);
            if (action.kind == "droid-order")
            {
                if (!ship.landed || ship.autoFlight) return "Land the ship before commanding droids";
                if (action.slot < 0 || action.slot >= 2) return "Choose one of the two droids";
                var launch = SurvivalDroidFlight.Launch(ship, action.slot);
                string error = authority.OrderDroid(actor.id, ship, action.slot, action.item, launch);
                if (error != null) return error;
                if (IndustrialAuthority.DroidJob(action.item))
                {
                    var surface = surfaces[ship.pose.body];
                    if(TryAuthorityRoadReservation(surface.Definition,out var roads))
                        SurvivalNatureRuntime.GenerateNear(authority, surface, launch, Config.seed, (point, radius) =>
                            ShipPathClear(-1, point.body, SurvivalDroidFlight.Point(point), SurvivalDroidFlight.Point(point), radius), 6,roads);
                }
                return null;
            }

            var layout = authority.World.Ship(ship.owner);
            var hold = SurvivalShipInteriorModel.World(ship, layout != null && layout.Grid ? layout.Deck.hold : ShipModules.P(0, -4, -24));
            if (peer.record.attachedShip != ship.entity || actor.pose.body != ship.pose.body || actor.pose.Distance(hold) > 12)
                return "Walk within 12 m of the hold in the hangar";
            return authority.TransferDroidCargo(actor.id, ship.entity, action.slot, action.item, action.count, action.kind == "hold-withdraw");
        }

        static long DroidEntity(long ship, int slot) => checked(long.MinValue + ship * 2 + slot);
        void PublishDroids()
        {
            foreach (var ship in authority.World.multiplayer.ships)
            {
                var bay = authority.World.DroidBay(ship.entity);
                if (bay == null) continue;
                for (int i = 0; i < bay.droids.Count; i++)
                {
                    var local = bay.droids[i].pose;
                    bool aboard = local.frame != 0;
                    if (aboard) local = IndustrialAuthority.DroidDock(ship, i);
                    var pose = aboard ? SurvivalShipInteriorModel.World(ship, local) : local;
                    long id = DroidEntity(ship.entity, i);
                    AddEntity(id, "droid", pose, aboard ? JsonUtility.ToJson(local) : "");
                    if (aboard)
                    {
                        entities[id].requiredParent = ship.entity * 8 + 5;
                        entities[id].fingerprintPose = local;
                    }
                }
            }
        }

        void DroidMenuInput(Keyboard keys)
        {
            if (!keys.f8Key.wasPressedThisFrame || Bindings.pushToTalk == Key.F8 || Bindings.pilotAssist == Key.F8) return;
            droidMenuOpen = !droidMenuOpen;
            inventoryOpen = industryOpen = networkMenu = campMenuOpen = false;
            UpdateNetworkCursor();
        }

        void DroidGUI()
        {
            if (!droidMenuOpen) return;
            var rect = new Rect(networkUi.ViewWidth*.5f-300, networkUi.ViewHeight*.15f, 600, networkUi.ViewHeight*.7f);
            networkUi.Box(rect, "SHIP DROIDS AND HOLD");
            networkUi.BeginArea(new Rect(rect.x+12,rect.y+34,rect.width-24,rect.height-46));
            droidScroll = networkUi.BeginScrollView(droidScroll);
            var bay = latest.DroidBay;
            if (bay == null || bay.ship == 0) networkUi.Label("Your ship is unavailable");
            else
            {
                networkUi.Label("Command droids remotely. Access the hold from the hangar.");
                networkUi.Label($"Hold: {bay.cargo.Used} / {bay.cargo.capacity}");
                for (int i = 0; i < bay.droids.Count; i++)
                {
                    var droid = bay.droids[i];
                    networkUi.Label($"Droid {i+1} · {droid.status} · carrying {droid.inventory.Used} / {droid.inventory.capacity}");
                    if (droid.inventory.Used > 0)
                        foreach (var item in droid.inventory.items)
                            networkUi.Label($"{IndustrialCatalog.DisplayItem(item.item)} ×{item.count}");
                    networkUi.BeginHorizontal();
                    if (droid.pose.frame != 0)
                    {
                        if (networkUi.Button("HARVEST WOOD")) SubmitDroid(i, "wood");
                        if (networkUi.Button("MINE")) SubmitDroid(i, "mine");
                        if (networkUi.Button("HUNT")) SubmitDroid(i, "hunt");
                    }
                    if ((droid.pose.frame == 0 || IndustrialAuthority.DroidJob(droid.assignment)) &&
                        networkUi.Button(droid.pose.frame == 0 ? "STOP AND RECALL" : "STOP JOB")) SubmitDroid(i, "return");
                    networkUi.EndHorizontal();
                }
                networkUi.BeginHorizontal();
                if (networkUi.Button(showBackpack ? "SHOW SHIP HOLD" : "SHOW BACKPACK"))
                {
                    showBackpack = !showBackpack;
                    droidInventorySlot = -1;
                }
                networkUi.EndHorizontal();
                var source = showBackpack ? latest.self.inventory : bay.cargo;
                foreach (var item in source.items)
                {
                    networkUi.BeginHorizontal();
                    if (networkUi.Button($"{IndustrialCatalog.DisplayItem(item.item)} ×{item.count}"))
                        droidInventorySlot = item.slot;
                    if (droidInventorySlot == item.slot)
                    {
                        if (networkUi.Button(showBackpack ? "STORE 1" : "TAKE 1")) MoveHold(bay, item, 1);
                        if (item.count > 1 && networkUi.Button(showBackpack ? "STORE STACK" : "TAKE STACK")) MoveHold(bay, item, item.count);
                    }
                    networkUi.EndHorizontal();
                }
            }
            if (networkUi.Button("CLOSE [F8 / ESC]")) { droidMenuOpen = false; UpdateNetworkCursor(); }
            networkUi.EndScrollView();
            networkUi.EndArea();
        }

        void SubmitDroid(int slot, string job) =>
            Submit(new SurvivalAction { kind = "droid-order", entity = latest.ownedShip, slot = slot, item = job });

        void MoveHold(SurvivalDroidBay bay, ItemStack item, long count) =>
            Submit(new SurvivalAction { kind = showBackpack ? "hold-deposit" : "hold-withdraw",
                entity = bay.ship, slot = item.slot, item = item.item, count = count });
    }
}
