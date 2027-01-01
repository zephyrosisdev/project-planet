using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using MassiveArmy.Industrial;
using MassiveArmy.Planetary;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;
using Cursor = UnityEngine.Cursor;

namespace MassiveArmy
{
    internal sealed class SurvivalConsole : IDisposable
    {
        const int MaxLines = 24;
        internal const int MaxCommandLength = 160;
        static readonly Regex Give = new Regex(
            @"\Agive\s+item\s+(?:""([^""]+)""|([^""\s]+))\s+(?:""([0-9]+)""|([0-9]+))\z",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        static SurvivalConsole active;
        static int closedFrame = -1;
        internal static bool CapturesInput => active != null || closedFrame == Time.frameCount;

        readonly RtsUiController ui;
        readonly Func<string, string> execute;
        readonly bool multiplayer;
        readonly Queue<string> lines = new Queue<string>();
        VisualElement panel;
        ScrollView scroll;
        Label output;
        TextField entry;
        CursorLockMode oldLock;
        bool oldVisibility;
        int openedFrame;

        internal SurvivalConsole(Transform parent, Func<string, string> execute, bool multiplayer = false)
        {
            this.execute = execute;
            this.multiplayer = multiplayer;
            ui = new RtsUiController(parent, Build, () => { }, () => false);
            ui.SetSortOrder(100);
            ui.Attach();
            Write("god  |  give item \"item name\" \"amount\"  |  ship random [role] [size] [style] [seed]  |  ship starter  |  whoami" + (multiplayer ? "  |  whoami copy  |  world save" : ""));
        }

        void Build(VisualElement root)
        {
            root.Clear();
            root.pickingMode = PickingMode.Ignore;
            panel = new VisualElement();
            panel.style.position = Position.Absolute;
            panel.style.left = Length.Percent(12);
            panel.style.right = Length.Percent(12);
            panel.style.top = Length.Percent(12);
            panel.style.height = Length.Percent(44);
            panel.style.backgroundColor = new Color(.025f, .055f, .085f, .97f);
            panel.style.paddingLeft = panel.style.paddingRight = 12;
            panel.style.paddingTop = panel.style.paddingBottom = 8;
            panel.style.display = active == this ? DisplayStyle.Flex : DisplayStyle.None;
            root.Add(panel);
            var title = new Label("Console");
            title.style.color = Color.white;
            var header = new VisualElement();
            header.style.flexDirection = FlexDirection.Row;
            header.style.justifyContent = Justify.SpaceBetween;
            header.Add(title);
            if (multiplayer)
            {
                var copy = new Button(() => { Write(execute("whoami copy")); Focus(); }) { text = "Copy Player ID" };
                copy.style.color = Color.white;
                copy.style.backgroundColor = new Color(.08f, .12f, .17f);
                header.Add(copy);
            }
            panel.Add(header);
            scroll = new ScrollView();
            scroll.style.flexGrow = 1;
            panel.Add(scroll);
            output = new Label { enableRichText = false, focusable = true };
            output.style.color = Color.white;
            output.style.whiteSpace = WhiteSpace.Normal;
            output.selection.isSelectable = true;
            scroll.Add(output);
            entry = new TextField { maxLength = MaxCommandLength };
            entry.style.color = Color.white;
            var input = entry.Q<VisualElement>(className: TextField.inputUssClassName);
            input.style.color = Color.white;
            input.style.backgroundColor = new Color(.08f, .12f, .17f);
            entry.textSelection.cursorColor = Color.white;
            entry.textSelection.selectionColor = new Color(.23f, .43f, .65f);
            panel.Add(entry);
            entry.RegisterCallback<KeyDownEvent>(e =>
            {
                if (e.keyCode != KeyCode.Return && e.keyCode != KeyCode.KeypadEnter) return;
                e.StopImmediatePropagation();
                var command = entry.value.Trim();
                entry.SetValueWithoutNotify("");
                if (command.Length == 0) return;
                Write("> " + command);
                Write(execute(command));
                entry.schedule.Execute(() => entry.Focus());
            }, TrickleDown.TrickleDown);
            RefreshOutput();
            if (active == this) Focus();
        }

        void Focus() => entry?.schedule.Execute(() =>
        {
            if (active == this) entry.Focus();
        });

        internal void Tick(bool canOpen, Keyboard keys)
        {
            ui.Tick();
            if (!Application.isFocused || keys == null) return;
            if (active == this)
            {
                if (Time.frameCount != openedFrame && (keys.backquoteKey.wasPressedThisFrame || keys.escapeKey.wasPressedThisFrame))
                    Close();
                return;
            }
            if (active != null || !canOpen || !keys.backquoteKey.wasPressedThisFrame) return;

            active = this;
            openedFrame = Time.frameCount;
            oldLock = Cursor.lockState;
            oldVisibility = Cursor.visible;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            if (panel != null) panel.style.display = DisplayStyle.Flex;
            Focus();
        }

        void Close()
        {
            if (active != this) return;
            active = null;
            closedFrame = Time.frameCount;
            entry?.Blur();
            entry?.SetValueWithoutNotify("");
            if (panel != null) panel.style.display = DisplayStyle.None;
            Cursor.lockState = oldLock;
            Cursor.visible = oldVisibility;
        }

        internal void Write(string message)
        {
            if (string.IsNullOrEmpty(message)) return;
            lines.Enqueue(message);
            while (lines.Count > MaxLines) lines.Dequeue();
            RefreshOutput();
        }

        void RefreshOutput()
        {
            if (output == null) return;
            output.text = string.Join("\n", lines);
            output.schedule.Execute(() => scroll.ScrollTo(output));
        }

        public void Dispose()
        {
            Close();
            ui.Dispose();
        }

        internal static bool Is(string command, string word) =>
            string.Equals(command, word, StringComparison.OrdinalIgnoreCase);

        internal static bool IsShip(string command) => Is(command, "ship") ||
            command != null && command.StartsWith("ship ", StringComparison.OrdinalIgnoreCase);

        /// <summary>Works out which ship a command asks for and builds it once to prove it can be.</summary>
        internal static string PlanShip(string command, out string brief, out ShipDeck deck, out string feedback)
        {
            const string Usage = "ship random [fighter|scout|explorer|freighter|warship] [small|medium|large] [aerospace|industrial|military|frontier|exotic] [seed]  or  ship starter";
            brief = feedback = null;
            deck = null;
            if (command.Length > MaxCommandLength) return "Invalid command";
            var words = command.Split(new[] { ' ' }, 3, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 2 && Is(words[1], "starter"))
            {
                brief = "starter";
                deck = new ShipDeck(ShipDesigns.Create("explorer"));
                feedback = "Your starting ship is back";
                return null;
            }
            if (words.Length < 2 || !Is(words[1], "random")) return Usage;
            if (!ShipBrief.FromWords(words.Length > 2 ? words[2] : "", Guid.NewGuid().GetHashCode() & int.MaxValue, out var wanted, out var unknown))
                return "Unknown word \"" + unknown + "\". " + Usage;
            ShipBlueprint blueprint;
            try { blueprint = ShipGenerator.Create(wanted); }
            catch (InvalidOperationException) { return "No ship could be built for " + wanted + ". Try another seed."; }
            brief = wanted.ToString();
            deck = new ShipDeck(blueprint);
            feedback = $"{blueprint.name}: {blueprint.parts.Count} parts, {deck.mass / 1000:0} t, {(deck.field.fault == null ? "can warp" : "no warp")}. Repeat it with: ship random {brief.Replace('/', ' ')}";
            return null;
        }

        internal static string Execute(IndustrialAuthority authority, long actorId, PersonalItemCatalogue items,
            string command, out string feedback)
        {
            feedback = null;
            if (string.IsNullOrWhiteSpace(command) || command.Length > MaxCommandLength) return "Invalid command";
            var actor = authority?.World.Actor(actorId);
            if (actor == null || actor.health <= 0) return "Respawn before using cheats";

            if (Is(command, "god"))
            {
                actor.GodMode = !actor.GodMode;
                if (actor.GodMode) actor.health = 100;
                feedback = actor.GodMode ? "God mode enabled" : "God mode disabled";
                return null;
            }

            var match = Give.Match(command);
            if (!match.Success) return "Commands: god | give item \"item name\" \"amount\" | ship random [role] [size] [style] [seed] | ship starter | whoami";
            string requested = (match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Value).Trim();
            string amount = match.Groups[3].Success ? match.Groups[3].Value : match.Groups[4].Value;
            if (!int.TryParse(amount, NumberStyles.None, CultureInfo.InvariantCulture, out int count) || count < 1 || count > 2000)
                return "Amount must be a whole number from 1 to 2000";

            var knownIds = new HashSet<string>(IndustrialCatalog.Items.Keys, StringComparer.Ordinal);
            foreach (var definition in items.items) knownIds.Add(definition.id);
            string item = null;
            foreach (var id in knownIds)
            {
                if (Is(requested, id)) { item = id; break; }
            }
            if (item == null)
            {
                foreach (var id in knownIds)
                {
                    if (!Is(requested, IndustrialCatalog.DisplayItem(id)) && !Is(requested, items.Find(id)?.name)) continue;
                    if (item != null) return "Item name is ambiguous. Use its item ID.";
                    item = id;
                }
            }
            if (item == null) return "Unknown item. Use a catalogue name or item ID.";
            if (!authority.ChangePersonalItem(actorId, item, count, true)) return "Not enough inventory space";
            feedback = $"Added {count} × {items.Find(item)?.name ?? IndustrialCatalog.DisplayItem(item)}";
            return null;
        }
    }
}

namespace MassiveArmy.Planetary
{
    public sealed partial class PlanetDevelopment
    {
        SurvivalConsole offlineConsole;

        void TickOfflineConsole()
        {
            if (!IsSurvival) return;
            var keys = Keyboard.current;
            if (offlineConsole == null && keys?.backquoteKey.wasPressedThisFrame == true)
            {
                offlineConsole = new SurvivalConsole(transform, command =>
                {
                    if (SurvivalConsole.Is(command, "whoami")) return "Single Player";
                    if (SurvivalConsole.IsShip(command)) return ChangeOfflineShip(command);
                    string error = SurvivalConsole.Execute(IndustrialAuthority, 1, PersonalItems, command, out string feedback);
                    if (error == null && SurvivalConsole.Is(command, "god"))
                    {
                        PlayerStatus.GodMode = IndustrialAuthority.World.Actor(1).GodMode;
                        if (PlayerStatus.GodMode) PlayerStatus.Health = 100;
                    }
                    return error ?? feedback;
                });
            }
            offlineConsole?.Tick(!(personalHud?.TextFocused ?? false), keys);
        }

        string ChangeOfflineShip(string command)
        {
            string error = SurvivalConsole.PlanShip(command, out var brief, out var deck, out var feedback);
            return error ?? RebuildOfflineShip(brief, deck) ?? feedback;
        }

        /// <summary>Replaces the landed ship with a design that has already been checked. Returns why not.</summary>
        internal string RebuildOfflineShip(string design, ShipDeck deck)
        {
            var craft = spacecraft;
            var data = IndustrialAuthority?.World;
            var assembly = data?.Ship(1);
            if (craft == null || assembly == null) return "Your ship is not here";
            if (!craft.Landed || craft.Docked) return "Land your ship first";
            if (LocalPlayerDead) return "Respawn first";
            var local = craft.BodyToLocal(PlayerForValidation.PreciseBodyPosition);
            if (craft.InteriorContains(local) || deck.Surrounds(local.x, local.y, local.z) || assembly.Deck?.Surrounds(local.x, local.y, local.z) == true)
                return "Step outside and clear of the ship first";
            if (GroundVehicles?.HasParked == true) return "Unload your vehicles first";
            if (data.HoldsAboard(craft.FrameForConsole)) return "Recover respawn points, machinery and loose items from the ship first";
            var actor = data.Actor(1);
            var result = IndustrialAuthority.Execute(1, new IndustrialCommand { kind = "ship-design", item = design, sequence = actor.lastSequence + 1 });
            if (!result.accepted) return result.message;
            craft.SetAssembly(data.Ship(1));
            IndustrialAuthority.Save();
            return null;
        }
    }
}

namespace MassiveArmy.Networking
{
    public sealed partial class SurvivalNetworkSession
    {
        SurvivalConsole networkConsole;
        readonly HashSet<long> consoleRequests = new HashSet<long>();
        HashSet<string> consoleAdmins;

        void TickNetworkConsole()
        {
            if (!Online || closing || HeadlessProbeClient || clientWorld?.Ready != true) return;
            var keys = Keyboard.current;
            if (networkConsole == null && keys?.backquoteKey.wasPressedThisFrame == true)
                networkConsole = new SurvivalConsole(transform, SubmitConsole, multiplayer: true);
            networkConsole?.Tick(!(chat?.BlockGameplay ?? false) && !CraftingTextCaptured, keys);
        }

        string SubmitConsole(string command)
        {
            bool copyId = SurvivalConsole.Is(command, "whoami copy");
            if (copyId || SurvivalConsole.Is(command, "whoami"))
            {
                string id = services?.ConsolePlayerId;
                if (string.IsNullOrEmpty(id)) return "Player ID is unavailable";
                if (!copyId) return "Player ID: " + id;
                GUIUtility.systemCopyBuffer = id;
                return "Player ID copied";
            }
            if (latest?.self?.health <= 0 && !SurvivalConsole.Is(command, "world save")) return "Respawn before using cheats";
            if (consoleRequests.Count >= 16) return "Waiting for server replies";
            var action = new SurvivalAction { kind = "console", item = command };
            Submit(action);
            if (action.sequence == 0) return "Server unavailable";
            consoleRequests.Add(action.sequence);
            return null;
        }

        void ReceiveConsoleReply(SurvivalActionReply reply)
        {
            if (consoleRequests.Remove(reply.sequence)) networkConsole?.Write(reply.message);
        }

        string ExecuteConsole(Peer peer, string command, out string feedback)
        {
            feedback = null;
            if (consoleAdmins == null)
            {
                consoleAdmins = new HashSet<string>(StringComparer.Ordinal);
                foreach (var id in Config?.adminPlayerIds ?? Array.Empty<string>())
                    if (!string.IsNullOrWhiteSpace(id)) consoleAdmins.Add(id.Trim());
                var configured = Environment.GetEnvironmentVariable("SURVIVAL_CONSOLE_ADMINS") ?? "";
                foreach (var id in configured.Split(','))
                    if (!string.IsNullOrWhiteSpace(id)) consoleAdmins.Add(id.Trim());
            }

            if (!consoleAdmins.Contains(peer.record.identity)) return "Server console permission required. Use whoami to get your Player ID.";
            if (SurvivalConsole.Is(command, "world save"))
            {
                var error = QueueWorldSave(Time.realtimeSinceStartupAsDouble);
                if (error == null) feedback = "World save queued. The server log confirms completion.";
                return error;
            }
            if (SurvivalConsole.IsShip(command)) return ChangeShip(peer, command, out feedback);
            serverItems ??= PersonalItemCatalogue.Load();
            return SurvivalConsole.Execute(authority, peer.record.actor, serverItems, command, out feedback);
        }

        string ChangeShip(Peer peer, string command, out string feedback)
        {
            feedback = null;
            string error = SurvivalConsole.PlanShip(command, out var brief, out var deck, out var planned);
            if (error != null) return error;
            error = RebuildShip(peer, brief, deck);
            if (error != null) return error;
            // The journal holds only the brief, so store the finished ship soon.
            QueueWorldSave(Time.realtimeSinceStartupAsDouble);
            feedback = planned;
            return null;
        }

        /// <summary>Replaces a landed, empty ship with a design that has already been checked. Returns why not.</summary>
        string RebuildShip(Peer peer, string design, ShipDeck deck)
        {
            var world = authority.World;
            var actor = world.Actor(peer.record.actor);
            if (actor == null || actor.health <= 0) return "Respawn first";
            var ship = world.multiplayer.ships.Find(s => s.owner == actor.id);
            var assembly = world.Ship(actor.id);
            if (ship == null || assembly == null) return "Your ship is not here";
            if (!ship.landed || ship.autoFlight || ship.navigating || ship.folding || ship.recalling || ship.pilot != 0 || ship.dockedStation != 0)
                return "Land your ship and leave the pilot seat first";
            if (world.multiplayer.players.Exists(p => p.attachedShip == ship.entity)) return "Everyone must leave the ship first";
            if (world.HoldsAboard(ship.entity) || world.multiplayer.vehicles.Exists(v => v.pose.frame == ship.entity))
                return "Recover vehicles, respawn points, machinery and loose items from the ship first";
            bool InTheWay(FramePose pose)
            {
                if (pose.body != ship.pose.body || pose.frame != 0) return false;
                var local = ShipLocal(ship, pose);
                return deck.Surrounds(local.x, local.y, local.z) || assembly.Deck?.Surrounds(local.x, local.y, local.z) == true;
            }
            foreach (var person in world.actors)
                if (!person.networkAbsent && person.health > 0 && InTheWay(person.pose)) return "Everyone must stand clear of the ship first";
            foreach (var vehicle in world.multiplayer.vehicles)
                if (InTheWay(vehicle.pose)) return "Move vehicles clear of the ship first";
            foreach (var machine in world.machines)
                if (InTheWay(machine.pose)) return "Machinery is in the way of that ship";
            foreach (var other in world.multiplayer.ships)
                if (other != ship && other.pose.body == ship.pose.body && ShipsOverlap(ship, deck, other, world.Ship(other.owner)?.Deck)) return "Another ship is in the way of that ship";
            if (BuildingInTheWay(ship, deck)) return "A building is in the way of that ship";
            var result = authority.Execute(actor.id, new IndustrialCommand { kind = "ship-design", item = design, sequence = actor.lastSequence + 1 });
            if (!result.accepted) return result.message;
            ship.rearOpen = ship.innerOpen = ship.bayOpen = ship.stairOpen = false;
            interiorModels.Remove(ship.entity);
            RefreshShipConstruction(actor.id);
            return null;
        }
    }
}
