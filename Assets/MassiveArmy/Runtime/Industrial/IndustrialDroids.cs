using System;
using System.Collections.Generic;
using System.IO;

namespace MassiveArmy.Industrial
{
    [Serializable]
    public sealed class SurvivalDroid
    {
        public FramePose pose;
        public string job = "idle", status = "Idle aboard";
        public string assignment;
        public long target, searchAfter, blockedTarget, blockedUntil;
        public int blockedSteps;
        public Inventory inventory = new Inventory { capacity = 60, slotLimit = 12 };

        internal SurvivalDroid Copy() => new SurvivalDroid
        {
            pose = pose, job = job, status = status, assignment = assignment, target = target,
            searchAfter = searchAfter, blockedTarget = blockedTarget, blockedUntil = blockedUntil, blockedSteps = blockedSteps,
            inventory = inventory.CloneSlots()
        };
    }

    [Serializable]
    public sealed class SurvivalDroidBay
    {
        public long ship, owner;
        public Inventory cargo = new Inventory { capacity = 1200, slotLimit = 24 };
        public List<SurvivalDroid> droids = new List<SurvivalDroid>();

        internal SurvivalDroidBay Copy()
        {
            var copy = new SurvivalDroidBay { ship = ship, owner = owner, cargo = cargo.CloneSlots() };
            foreach (var droid in droids) copy.droids.Add(droid.Copy());
            return copy;
        }

        public bool Deployed => droids.Exists(droid => droid.pose.frame == 0);
    }

    [Serializable]
    public sealed class SurvivalDroidReceipt
    {
        public List<SurvivalDroidBay> bays = new List<SurvivalDroidBay>();
        public List<SurvivalNatureNode> nodes = new List<SurvivalNatureNode>();
        public long actor;
        public Inventory carried;
    }

    public sealed partial class IndustrialWorld
    {
        public List<SurvivalDroidBay> droidBays = new List<SurvivalDroidBay>();
        public SurvivalDroidBay DroidBay(long ship) => droidBays.Find(bay => bay.ship == ship);

        internal void ValidateDroidBays()
        {
            var ids = new HashSet<long>();
            foreach (var bay in droidBays)
            {
                if (bay == null || bay.ship <= 0 || Actor(bay.owner) == null || !ids.Add(bay.ship) ||
                    bay.droids.Count != 2 || bay.cargo == null)
                    throw new InvalidDataException("Invalid ship droid bay");
                foreach (var droid in bay.droids)
                {
                    if (droid == null || droid.inventory == null || droid.pose.body <= 0 ||
                        !SurvivalServerConfig.Finite(droid.pose.x) || !SurvivalServerConfig.Finite(droid.pose.y) ||
                        !SurvivalServerConfig.Finite(droid.pose.z) || !SurvivalServerConfig.Finite(droid.pose.yaw) ||
                        (droid.pose.frame == 0 ? droid.job != "return" && !IndustrialAuthority.DroidJob(droid.job)
                            : droid.pose.frame != bay.ship || droid.job != "idle"))
                        throw new InvalidDataException("Invalid saved ship droid");
                }
            }
        }

        internal void ApplyDroidReceipt(SurvivalDroidReceipt receipt)
        {
            foreach (var bay in receipt.bays)
            {
                int index = droidBays.FindIndex(current => current.ship == bay.ship);
                if (index < 0) droidBays.Add(bay);
                else droidBays[index] = bay;
            }
            foreach (var state in receipt.nodes)
            {
                var node = Nature(state.id) ?? throw new InvalidDataException("Missing droid harvest target");
                node.health = state.health;
                node.stage = state.stage;
                node.remaining = state.remaining;
                node.readyAt = state.readyAt;
                node.nextAttack = state.nextAttack;
                InvalidateNatureSchedule();
            }
            if (receipt.carried != null)
            {
                var actor = Actor(receipt.actor) ?? throw new InvalidDataException("Missing ship hold owner");
                actor.inventory = receipt.carried;
            }
        }
    }

    public sealed partial class IndustrialAuthority
    {
        public void EnsureDroids(SurvivalShipState ship)
        {
            if (World.DroidBay(ship.entity) != null) return;
            var bay = new SurvivalDroidBay { ship = ship.entity, owner = ship.owner };
            for (int slot = 0; slot < 2; slot++)
                bay.droids.Add(new SurvivalDroid { pose = DroidDock(ship, slot) });
            CommitDroids(new SurvivalDroidReceipt { bays = { bay } });
        }

        internal static FramePose DroidDock(SurvivalShipState ship, int slot) => new FramePose
        {
            frame = ship.entity, body = ship.pose.body, x = slot == 0 ? -8 : 8, y = -1.5, z = -39.75
        };

        internal static bool DroidJob(string job) => job == "wood" || job == "mine" || job == "hunt";

        internal string OrderDroid(long actor, SurvivalShipState ship, int slot, string job, FramePose launch)
        {
            var bay = World.DroidBay(ship.entity);
            if (bay == null || ship.owner != actor || bay.owner != actor || slot < 0 || slot >= bay.droids.Count)
                return "Droid unavailable";
            if (!ship.landed || ship.autoFlight) return "Land the ship before sending droids out";
            var next = bay.Copy();
            var droid = next.droids[slot];
            if (job == "return")
            {
                if (droid.pose.frame != 0 && !DroidJob(droid.assignment)) return "Droid is already aboard";
                droid.assignment = null;
                if (droid.pose.frame == 0) ReturnDroid(droid, "Stopping · returning to ship");
            }
            else
            {
                if (!DroidJob(job)) return "Choose wood, mining or hunting";
                if (droid.pose.frame == 0) return "Stop this droid before assigning a new job";
                if (launch.body != ship.pose.body || launch.frame != 0) return "Droid launch point unavailable";
                droid.assignment = job;
                if (droid.inventory.Used == 0 && bay.cargo.Free > 0) LaunchDroid(droid, launch);
                else droid.status = "Aboard · waiting for hold space";
            }
            CommitDroids(new SurvivalDroidReceipt { bays = { next } });
            return null;
        }

        internal string TransferDroidCargo(long actorId, long shipId, int slot, string item, long count, bool withdraw)
        {
            var actor = World.Actor(actorId);
            var bay = World.DroidBay(shipId);
            if (actor == null || actor.health <= 0 || bay == null || bay.owner != actorId) return "Ship hold unavailable";
            var source = withdraw ? bay.cargo : actor.inventory;
            var stack = source.AtSlot(slot);
            if (stack == null || stack.item != item || count <= 0 || count > stack.count) return "Cargo stack changed";
            var next = bay.Copy();
            var carried = actor.inventory.CloneSlots();
            var from = withdraw ? next.cargo : carried;
            var to = withdraw ? carried : next.cargo;
            if (!to.CanAdd(item, count)) return "Destination has no room";
            if (!to.Add(item, count, from.ExtractAt(slot, count))) throw new InvalidOperationException("Cargo transfer changed capacity");
            CommitDroids(new SurvivalDroidReceipt { bays = { next }, actor = actorId, carried = carried });
            return null;
        }

        // Only the live adapter computes flight and sight. The resulting state and
        // depleted targets are replayed together, with no terrain queries on recovery.
        internal void StepDroids(IEnumerable<SurvivalShipState> ships,
            Func<SurvivalShipState, int, FramePose> launchPoint,
            Func<FramePose, FramePose, bool, FramePose?> advance,
            Func<FramePose, SurvivalNatureNode, bool> canWork)
        {
            var receipt = new SurvivalDroidReceipt();
            var changedNodes = new Dictionary<long, SurvivalNatureNode>();
            foreach (var ship in ships)
            {
                var bay = World.DroidBay(ship.entity);
                if (bay == null || !ship.landed || ship.autoFlight) continue;
                if (!bay.droids.Exists(droid => droid.pose.frame == 0 ? droid.searchAfter <= World.tick :
                    bay.cargo.Free > 0 && (droid.inventory.Used > 0 || DroidJob(droid.assignment)))) continue;

                var next = bay.Copy();
                bool changed = false;
                for (int slot = 0; slot < next.droids.Count; slot++)
                {
                    var droid = next.droids[slot];
                    if (droid.pose.frame != 0)
                    {
                        if (Unload(droid, next.cargo)) changed = true;
                        if (droid.inventory.Used == 0 && next.cargo.Free > 0 && DroidJob(droid.assignment))
                        {
                            LaunchDroid(droid, launchPoint(ship, slot));
                            changed = true;
                        }
                        continue;
                    }
                    if (droid.searchAfter > World.tick || droid.pose.body != ship.pose.body) continue;
                    var launch = launchPoint(ship, slot);
                    changed = true;

                    if (droid.job == "return")
                    {
                        if (droid.pose.Distance(launch) > .15)
                        {
                            FlyDroid(droid, launch, advance, false);
                            continue;
                        }
                        droid.pose = DroidDock(ship, slot);
                        droid.job = "idle";
                        droid.target = 0;
                        droid.blockedSteps = 0;
                        Unload(droid, next.cargo);
                        droid.status = droid.inventory.Used > 0 || DroidJob(droid.assignment) && next.cargo.Free == 0
                            ? "Aboard · waiting for hold space" : "Aboard";
                        continue;
                    }

                    // A saved one-trip droid already out gathering inherits its current job.
                    if (!DroidJob(droid.assignment)) droid.assignment = droid.job;
                    if (droid.inventory.Free == 0)
                    {
                        ReturnDroid(droid, "Cargo full · returning");
                        continue;
                    }
                    SurvivalNatureNode Effective(SurvivalNatureNode source) =>
                        changedNodes.TryGetValue(source.id, out var state) ? state : source;

                    bool Matches(SurvivalNatureNode node)
                    {
                        if (node == null || node.stage == 2 || node.pose.Distance(launch) > 320) return false;
                        var definition = SurvivalNatureCatalogue.Definitions[node.kind];
                        return droid.job == "hunt" ? definition.animal : droid.job == "mine" ? definition.tool == "pick"
                            : droid.job == "wood" && (definition.tool == "axe" || node.kind == "kindling-bush");
                    }

                    var existing = World.Nature(droid.target);
                    var target = existing == null ? null : Effective(existing);
                    bool cargoLimited = false;
                    bool CanTarget(SurvivalNatureNode node)
                    {
                        if (!Matches(node)||!World.NatureAllowed(node)) return false;
                        if (!World.CanFitNatureUnit(SurvivalNatureCatalogue.Definitions[node.kind], droid.inventory))
                        {
                            cargoLimited = true;
                            return false;
                        }
                        return node.id != droid.blockedTarget || World.tick >= droid.blockedUntil;
                    }
                    if (!CanTarget(target))
                    {
                        target = null;
                        double best = double.PositiveInfinity;
                        foreach (var node in World.natureNodes)
                        {
                            var candidate = Effective(node);
                            double distance = droid.pose.Distance(candidate.pose);
                            if (distance >= best || !CanTarget(candidate)) continue;
                            if (next.droids.Exists(other => other != droid && other.target == candidate.id)) continue;
                            target = candidate;
                            best = distance;
                        }
                    }

                    if (target == null)
                    {
                        droid.target = 0;
                        if (cargoLimited && droid.inventory.Used > 0) ReturnDroid(droid, "Cargo limit reached · returning");
                        else
                        {
                            droid.status = "Waiting for reachable resources within 320 m";
                            droid.searchAfter = World.tick + 20;
                        }
                        continue;
                    }
                    if (droid.target != target.id) droid.blockedSteps = 0;
                    droid.target = target.id;
                    if (!canWork(droid.pose, target))
                    {
                        FlyDroid(droid, target.pose, advance, true);
                        continue;
                    }
                    droid.blockedSteps = 0;
                    var definition = SurvivalNatureCatalogue.Definitions[target.kind];
                    var updated = target.Copy();
                    if (definition.animal && updated.stage == 0)
                    {
                        updated.health = Math.Max(0, updated.health - 45);
                        if (updated.health == 0)
                        {
                            updated.stage = 1;
                            updated.nextAttack = 0;
                            updated.readyAt = World.tick + definition.regrow;
                        }
                        changedNodes[updated.id] = updated;
                        droid.status = "Hunting " + updated.kind;
                        continue;
                    }

                    var error = World.PrepareNatureYield(updated, definition, droid.inventory, out var apply, allowPartial: true);
                    if (error != null)
                    {
                        droid.target = 0;
                        droid.searchAfter = World.tick + 20;
                        continue;
                    }
                    apply();
                    changedNodes[updated.id] = updated;
                    if (updated.stage == 2) droid.target = 0;
                    if (droid.inventory.Free == 0) ReturnDroid(droid, "Cargo full · returning");
                    else droid.status = "Gathering " + updated.kind.Replace('-', ' ');
                }
                if (changed) receipt.bays.Add(next);
            }
            receipt.nodes.AddRange(changedNodes.Values);
            CommitDroids(receipt);
        }

        static bool Unload(SurvivalDroid droid, Inventory hold)
        {
            bool moved = false;
            for (int index = droid.inventory.items.Count - 1; index >= 0; index--)
            {
                var stack = droid.inventory.items[index];
                long count = Math.Min(stack.count, hold.Free);
                while (count > 0 && !hold.CanAdd(stack.item, count)) count--;
                if (count == 0) continue;
                string item = stack.item;
                if (!hold.Add(item, count, droid.inventory.ExtractAt(stack.slot, count)))
                    throw new InvalidOperationException("Droid unload changed capacity");
                moved = true;
            }
            if (moved) droid.status = droid.inventory.Used == 0 ? "Idle aboard" : "Aboard · waiting for hold space";
            return moved;
        }

        static void LaunchDroid(SurvivalDroid droid, FramePose launch)
        {
            droid.pose = launch;
            droid.job = droid.assignment;
            droid.status = "Searching for resources";
            droid.target = droid.searchAfter = droid.blockedTarget = droid.blockedUntil = 0;
            droid.blockedSteps = 0;
        }

        static void ReturnDroid(SurvivalDroid droid, string status)
        {
            droid.job = "return";
            droid.target = droid.searchAfter = 0;
            droid.blockedSteps = 0;
            droid.status = status;
        }

        void FlyDroid(SurvivalDroid droid, FramePose target,
            Func<FramePose, FramePose, bool, FramePose?> advance, bool gathering)
        {
            var next = advance(droid.pose, target, !gathering);
            if (next.HasValue && next.Value.Distance(droid.pose) > .02)
            {
                droid.pose = next.Value;
                droid.blockedSteps = 0;
                droid.status = gathering ? "Flying to resource" : "Returning to ship";
                return;
            }
            if (droid.blockedSteps < 8) droid.blockedSteps++;
            droid.status = "Flight path blocked";
            if (droid.blockedSteps == 8 && gathering)
            {
                droid.blockedTarget = droid.target;
                droid.blockedUntil = World.tick + 100;
                droid.target = 0;
                droid.blockedSteps = 0;
            }
            else if (!gathering) droid.searchAfter = World.tick + 10;
        }

        void CommitDroids(SurvivalDroidReceipt receipt)
        {
            if (receipt.bays.Count == 0 && receipt.nodes.Count == 0 && receipt.carried == null) return;
            lock (gate)
            {
                Append(new IndustrialJournalEntry { droidReceipt = receipt });
                World.ApplyDroidReceipt(receipt);
            }
        }
    }
}
