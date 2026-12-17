using System;
using MassiveArmy.Industrial;
using MassiveArmy.Networking;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace MassiveArmy.Planetary
{
    public sealed partial class PlanetDevelopment
    {
        internal bool OfflineDroidsDeployed => industry?.Authority.World.DroidBay(1)?.Deployed == true;
    }

    internal sealed partial class PlanetIndustry
    {
        readonly GameObject[] droidViews = new GameObject[2];
        readonly RaycastHit[] droidHits = new RaycastHit[32];
        ScrollView offlineDroidPanel;
        string lastDroidMenuState;
        double nextOfflineDroidTick;

        SurvivalShipState OfflineDroidShip()
        {
            var ship = world.ShipForValidation;
            if (ship == null || !world.HasRespawnCarrier) return null;
            var pose = ship.Pose;
            return new SurvivalShipState
            {
                entity = 1, owner = actor.id, pose = Pose(pose.position),
                rotationX = pose.rotation.x, rotationY = pose.rotation.y, rotationZ = pose.rotation.z, rotationW = pose.rotation.w,
                landed = ship.Landed, autoFlight = ship.AutoFlightActive
            };
        }

        bool OfflineDroidBlocked(Double3 from, Double3 to, long ignore = 0)
        {
            var start = world.RenderBodyPosition(from);
            var delta = world.RenderBodyPosition(to) - start;
            float distance = delta.magnitude;
            if (distance < .001f) return false;
            int count = Physics.RaycastNonAlloc(start, delta / distance, droidHits, distance,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                var collider = droidHits[i].collider;
                if (collider != null && !world.PlayerForValidation.OwnsCollider(collider) &&
                    (ignore == 0 || collider != natureCollider)) return true;
            }
            return count == droidHits.Length;
        }

        void UpdateOfflineDroids()
        {
            var ship = OfflineDroidShip();
            if (ship == null) return;
            Authority.EnsureDroids(ship);
            if (!world.Paused && Authority.World.tick >= nextOfflineDroidTick)
            {
                nextOfflineDroidTick = Authority.World.tick + SurvivalDroidFlight.StepTicks;
                Authority.StepDroids(new[] { ship }, SurvivalDroidFlight.Launch,
                    (from, to, docking) => SurvivalDroidFlight.Advance(surface, from, to, docking, OfflineDroidBlocked),
                    (from, node) => SurvivalDroidFlight.CanWork(surface, from, node, OfflineDroidBlocked));
            }

            var bay = Authority.World.DroidBay(ship.entity);
            for (int i = 0; i < bay.droids.Count; i++)
            {
                var pose = bay.droids[i].pose;
                bool aboard = pose.frame != 0;
                if (aboard) pose = SurvivalDroidFlight.Launch(ship, i);
                bool visible = pose.body == world.definition.bodyId && pose.Distance(actor.pose) <= 500;
                if (visible && droidViews[i] == null) droidViews[i] = SurvivalDroidArt.Create(world.transform);
                if (droidViews[i] == null) continue;
                droidViews[i].SetActive(visible);
                if (visible)
                    droidViews[i].GetComponent<SurvivalDroidArt>().Present(world, pose.body, Body(pose),
                        aboard ? world.ShipForValidation.Rotation : Rotation(pose),
                        aboard, world.Paused ? 0 : Time.deltaTime, 1);
            }
        }

        bool DroidPanelInput(Keyboard keys)
        {
            if (!keys.f8Key.wasPressedThisFrame ||
                SurvivalNetworkSession.Bindings.pushToTalk == Key.F8 || SurvivalNetworkSession.Bindings.pilotAssist == Key.F8)
                return false;
            if (MenuOpen && uiMode == "droids") CloseMenu();
            else OpenMenu("droids");
            return true;
        }

        void BuildOfflineDroidMenu()
        {
            offlineDroidPanel = new ScrollView();
            offlineDroidPanel.style.flexGrow = 1;
            menu.Add(offlineDroidPanel);
            lastDroidMenuState = null;
        }

        static bool OfflineDroidCanOrder(SurvivalShipState ship) => ship.landed && !ship.autoFlight;

        bool OfflineDroidCanTransfer(SurvivalShipState ship) => world.PlayerForValidation.AttachedToShip &&
            actor.pose.Distance(SurvivalShipInteriorModel.World(ship, ShipModules.P(0, -4, -24))) <= 12;

        void RefreshOfflineDroidMenu()
        {
            if (offlineDroidPanel == null) return;
            var ship = OfflineDroidShip();
            var bay = ship == null ? null : Authority.World.DroidBay(ship.entity);
            bool canOrder = bay != null && OfflineDroidCanOrder(ship);
            bool canTransfer = bay != null && OfflineDroidCanTransfer(ship);
            string state = bay == null ? "" : $"{canOrder}:{canTransfer}:{actor.inventory.revision}:{bay.cargo.revision}";
            if (bay != null)
                foreach (var droid in bay.droids) state += $"|{droid.status}:{droid.assignment}:{droid.inventory.revision}";
            if (state == lastDroidMenuState) return;
            lastDroidMenuState = state;

            var scroll = offlineDroidPanel;
            var offset = scroll.scrollOffset;
            scroll.Clear();
            if (bay == null) { UiText(scroll, "Your ship is unavailable"); return; }
            UiText(scroll, "Command droids remotely. Access the hold from the hangar.");
            for (int i = 0; i < bay.droids.Count; i++)
            {
                int slot = i;
                var droid = bay.droids[i];
                UiText(scroll, $"DROID {i + 1} · {droid.status} · {droid.inventory.Used} / {droid.inventory.capacity}", "industry-section");
                foreach (var stack in droid.inventory.items) UiText(scroll, $"{Nice(stack.item)} ×{stack.count}");
                var row = UiBox(scroll, "industry-row");
                if (droid.pose.frame == 0 || IndustrialAuthority.DroidJob(droid.assignment))
                    UiButton(row, droid.pose.frame == 0 ? "STOP AND RECALL" : "STOP JOB", () => OrderOfflineDroid(slot, "return")).SetEnabled(canOrder);
                if (droid.pose.frame != 0)
                {
                    UiButton(row, "HARVEST WOOD", () => OrderOfflineDroid(slot, "wood")).SetEnabled(canOrder);
                    UiButton(row, "MINE", () => OrderOfflineDroid(slot, "mine")).SetEnabled(canOrder);
                    UiButton(row, "HUNT", () => OrderOfflineDroid(slot, "hunt")).SetEnabled(canOrder);
                }
            }
            UiText(scroll, $"SHIP HOLD · {bay.cargo.Used} / {bay.cargo.capacity}", "industry-section");
            foreach (var stack in bay.cargo.items) OfflineDroidStack(scroll, stack, true, canTransfer);
            UiText(scroll, "BACKPACK", "industry-section");
            foreach (var stack in actor.inventory.items) OfflineDroidStack(scroll, stack, false, canTransfer);
            scroll.scrollOffset = offset;
        }

        void OrderOfflineDroid(int slot, string job)
        {
            var ship = OfflineDroidShip();
            if (ship == null || !OfflineDroidCanOrder(ship)) { message = "Land your ship before giving orders"; return; }
            var launch = SurvivalDroidFlight.Launch(ship, slot);
            string error = Authority.OrderDroid(actor.id, ship, slot, job, launch);
            if (error != null) { message = error; return; }
            if (IndustrialAuthority.DroidJob(job)&&world.TrySettlementRoadReservation(out var roads))
                SurvivalNatureRuntime.GenerateNear(Authority, surface, launch, world.terrainSeed,
                    (point, radius) => point.Distance(ship.pose) > 70 &&
                        !OfflineDroidBlocked(Body(point) + new Double3(PlanetPrecisionPolicy.Direction(Body(point))) * 8,
                            Body(point) + new Double3(PlanetPrecisionPolicy.Direction(Body(point))) * .5), 6,roads);
            message = "Order received";
            RefreshOfflineDroidMenu();
        }

        void OfflineDroidStack(VisualElement scroll, ItemStack stack, bool withdraw, bool enabled)
        {
            var row = UiBox(scroll, "industry-row");
            UiText(row, $"{Nice(stack.item)} ×{stack.count}");
            int slot = stack.slot;
            string item = stack.item;
            void Transfer(long count)
            {
                var ship = OfflineDroidShip();
                if (ship == null || !OfflineDroidCanTransfer(ship)) { message = "Walk to the ship hold in the hangar"; return; }
                message = Authority.TransferDroidCargo(actor.id, ship.entity, slot, item, count, withdraw) ?? "Cargo moved";
                RefreshOfflineDroidMenu();
            }
            UiButton(row, withdraw ? "TAKE 1" : "STORE 1", () => Transfer(1)).SetEnabled(enabled);
            if (stack.count > 1)
            {
                long count = stack.count;
                UiButton(row, withdraw ? "TAKE STACK" : "STORE STACK", () => Transfer(count)).SetEnabled(enabled);
            }
        }

        void DisposeOfflineDroids()
        {
            foreach (var view in droidViews) ArmyLifetime.Destroy(view);
        }
    }
}
