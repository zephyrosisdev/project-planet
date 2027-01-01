using System;
using System.Collections.Generic;
using MassiveArmy.Industrial;
using MassiveArmy.Planetary;
using UnityEngine;

namespace MassiveArmy.Networking
{
    public sealed partial class SurvivalNetworkSession
    {
        PlanetSpacecraft clientNavigationCraft;
        long clientNavigationShip;
        NavigationHandoff pendingNavigationTable;
        readonly List<string> clientSurvey = new List<string>();
        long clientSurveyTick = -1;
        internal List<string> NavigationSurvey => latest?.vitals?.navigationSurvey;

        void AttachClientNavigation(PlanetSpacecraft craft, long ship)
        {
            if (latest.tick != clientSurveyTick)
            {
                clientSurveyTick = latest.tick;
                clientSurvey.Clear();
                if (NavigationSurvey != null) clientSurvey.AddRange(NavigationSurvey);
            }
            if (craft.HasNavigationTable) return;
            craft.AttachNavigationTable(networkToolkit.Root, clientSurvey, null,
                (kind, id) => Submit(new SurvivalAction { kind = kind, entity = ship, item = id }),
                (id, direction) => Submit(new SurvivalAction { kind = "navigation-land", entity = ship, item = id, landingDirection = direction }));
        }

        bool TryOpenClientNavigation() => clientNavigationCraft != null
            && clientNavigationCraft.NavigationTableAimed(clientWorld.View.transform.position, clientWorld.View.transform.forward, 3.5f)
            && clientNavigationCraft.OpenNavigationTable();

        sealed class NavigationHandoff
        {
            internal readonly int Body;
            internal readonly long Ship;
            internal readonly ShipNavigationStation.OpenSession Table;

            internal NavigationHandoff(int body,long ship,ShipNavigationStation.OpenSession table)
            {
                Body=body;
                Ship=ship;
                Table=table;
            }

            internal bool CanResume(SurvivalSnapshot snapshot) =>
                snapshot?.self?.health>0 && snapshot.vitals?.controlledShip==0 &&
                snapshot.motion is { interior: true, vehicle: null } motion && motion.pose.body==Body &&
                motion.ship?.entity==Ship && motion.ship.pose.body==Body;
        }

        void CaptureClientNavigation(int destination)
        {
            var table=clientNavigationCraft?.CaptureNavigationTable();
            if(table!=null)pendingNavigationTable=new NavigationHandoff(destination,clientNavigationShip,table);
            else if(pendingNavigationTable!=null)
                pendingNavigationTable=new NavigationHandoff(destination,pendingNavigationTable.Ship,pendingNavigationTable.Table);
        }

        bool DismissPendingNavigation()
        {
            if(pendingNavigationTable==null || !Application.isFocused ||
                UnityEngine.InputSystem.Keyboard.current?.escapeKey.wasPressedThisFrame!=true) return false;
            pendingNavigationTable=null;
            return true;
        }

        void PresentClientNavigation()
        {
            if(pendingNavigationTable is NavigationHandoff handoff && latest?.motion?.pose.body==handoff.Body &&
                clientWorld.definition.bodyId==handoff.Body)
            {
                if(!handoff.CanResume(latest))pendingNavigationTable=null;
                else if(clientNavigationCraft?.HasNavigationTable==true && clientNavigationShip==handoff.Ship)
                {
                    pendingNavigationTable=null;
                    clientNavigationCraft.ResumeNavigationTable(handoff.Table);
                }
            }
            if (clientNavigationCraft == null) return;
            if (latest.self.health <= 0) clientNavigationCraft.CloseNavigationTable();
            else if (clientNavigationCraft.TickNavigationCamera()) clientNavigationCraft.Rebase();
        }

        bool TryNavigationStation(Peer peer, long entity, out SurvivalShipState ship, out ShipAssembly assembly)
        {
            ship = authority.World.multiplayer.ships.Find(candidate => candidate.entity == entity && candidate.owner == peer.record.actor);
            assembly = ship == null ? null : authority.World.Ship(ship.owner);
            var cockpit = assembly?.Cockpit;
            return ship != null && cockpit?.powered == true && peer.record.attachedShip == entity && peer.motion.interior
                && peer.motion.vehicle == null && ship.pilot == 0
                && (SurvivalVehicleSimulation.Position(peer.motion.pose) - new Double3(PlanetSpacecraft.NavigationTablePosition(assembly))).Magnitude <= 5;
        }

        /// <summary>Stopping never depends on where the owner stands or whether the table has power.</summary>
        string CancelAutopilot(Peer peer, long entity)
        {
            var ship = authority.World.multiplayer.ships.Find(candidate => candidate.entity == entity && candidate.owner == peer.record.actor);
            if (ship == null || peer.record.attachedShip != entity) return "Only the owner aboard can cancel the autopilot";
            var simulation = GetShipSimulation(ship, authority.World.Ship(ship.owner), surfaces[ship.pose.body].Definition);
            simulation.ship.ReleaseNavigationControl();
            CaptureShip(ship, simulation);
            return null;
        }

        bool AutopilotCancellable => predicted?.ship?.navigating == true && predicted.ship.owner == ActorId;

        void AutopilotInput()
        {
            if (!AutopilotCancellable || ChatInputCaptured || !Application.isFocused ||
                UnityEngine.InputSystem.Keyboard.current?.bKey.wasPressedThisFrame != true ||
                ClientMenuOpen && clientNavigationCraft?.NavigationTableOpen != true) return;
            Submit(new SurvivalAction { kind = "navigation-cancel", entity = predicted.ship.entity });
        }

        string ApplyNavigationAction(Peer peer, SurvivalAction action)
        {
            if (action.kind == "navigation-cancel") return CancelAutopilot(peer, action.entity);
            if (!TryNavigationStation(peer, action.entity, out var ship, out var assembly))
                return "Use the navigation table aboard your ship";
            var simulation = GetShipSimulation(ship, assembly, surfaces[ship.pose.body].Definition);
            if (action.kind == "navigation-fold-hold")
            {
                if (simulation.ship.FoldCore?.Fitted != true) return "No fold core fitted";
                simulation.ship.HoldFolds(action.item == "on");
                CaptureShip(ship, simulation);
                return null;
            }
            if (action.kind == "navigation-fold-release")
            {
                if (!simulation.ship.CancelFold()) return "The core has nothing to release";
                CaptureShip(ship, simulation);
                return null;
            }

            var galaxy = universe?.Galaxy;
            var survey = peer.record.navigationSurvey;
            if (action.kind == "navigation-system-scan")
            {
                if (peer.scanSignal != null || peer.scanSystem >= 0) return "Scanner is already active";
                if (galaxy == null || simulation.ship.Navigation.phase == NavigationPhase.Warp || simulation.ship.CruiseActive)
                    return "Exit warp before scanning the local system";
                int system = galaxy.LocalNavigationSystem(NavigationShipPosition(ship));
                if (system < 0) return "Enter a star system before scanning";
                if (PlanetNavigationSensors.SystemSurveyed(galaxy, system, survey)) return "This system is already surveyed";
                peer.scanSystem = system;
                peer.scanShip = ship.entity;
                peer.scanReady = StationTime() + galaxy.Settings.navigationScanSeconds;
                return null;
            }

            int target = simulation.ship.FindNavigationNode(action.item);
            if (target < 0 || galaxy == null || galaxy.Nodes[target].mu <= 0 || galaxy.Nodes[target].kind == CelestialKind.BlackHole && !galaxy.Nodes[target].Visitable)
                return "Signal unavailable";
            var node = galaxy.Nodes[target];
            bool known = PlanetNavigationSensors.Known(galaxy, target, survey);
            bool located = survey.Contains(node.LocatedKey);
            if (action.kind == "navigation-scan")
            {
                if (known) return "Signal already identified";
                if (peer.scanSignal != null || peer.scanSystem >= 0) return "Scanner is already active";
                double distance = (NavigationShipPosition(ship) - galaxy.Current[target].position).Magnitude;
                double range = PlanetNavigationSensors.Range(galaxy, target, located);
                if (distance > range) return "Signal is beyond scan range";
                peer.scanSignal = node.stableId;
                peer.scanShip = ship.entity;
                peer.scanReady = StationTime() + galaxy.Settings.navigationScanSeconds * (1 + distance / range);
                return null;
            }

            if (action.kind == "navigation-fold")
            {
                string refusal = FoldAction(simulation.ship, ship, node, known, located);
                if (refusal == null) CaptureShip(ship, simulation);
                return refusal;
            }
            if (!known && !located) return "Locate the signal before plotting a course";
            if (ship.dockedStation != 0) return "Undock before engaging autopilot";
            if (node.planet >= 0 && !universe.Owns(universe.Bodies[node.planet].bodyId, Config.instanceId))
                return "Destination is outside this server's travel region";
            bool landing = action.kind == "navigation-land";
            if (landing && (!known || node.planet < 0)) return "Chart the planet before selecting a landing site";
            bool takingOff = ship.landed;
            if (takingOff && authority.World.DroidBay(ship.entity)?.Deployed == true)
                return "Recall both droids before takeoff";
            if (takingOff && !SealForTakeoff(ship, false)) return "Clear the hatch and ramp before takeoff";
            simulation.queryTime = StationTime();
            simulation.queryElapsed = 0;
            string reason;
            bool engaged = landing
                ? simulation.ship.EngageSiteLanding(node.stableId, action.landingDirection, out reason)
                : simulation.ship.EngageNavigation(node.stableId, !known, out reason);
            if (!engaged) return reason;
            if (takingOff) SealForTakeoff(ship);
            CaptureShip(ship, simulation);
            return null;
        }

        Double3 NavigationShipPosition(SurvivalShipState ship)
        {
            var galaxy = universe.Galaxy;
            int reference = galaxy.NodeFor(universe.Definition(ship.pose.body));
            return galaxy.Current[reference].position + SurvivalVehicleSimulation.Position(ship.pose);
        }

        void StepNavigationScans()
        {
            foreach (var peer in peers.Values)
            {
                if ((peer.scanSignal == null && peer.scanSystem < 0) || StationTime() < peer.scanReady) continue;
                string id = peer.scanSignal;
                int system = peer.scanSystem;
                peer.scanSignal = null;
                peer.scanSystem = -1;
                if (!TryNavigationStation(peer, peer.scanShip, out var ship, out var assembly)) continue;
                var galaxy = universe?.Galaxy;
                if (galaxy == null) continue;
                var survey = peer.record.navigationSurvey;
                var position = NavigationShipPosition(ship);
                if (system >= 0)
                {
                    var craft = GetShipSimulation(ship, assembly, surfaces[ship.pose.body].Definition).ship;
                    if (craft.Navigation.phase != NavigationPhase.Warp && !craft.CruiseActive)
                        PlanetNavigationSensors.CompleteSystemScan(galaxy, system, position, survey);
                    continue;
                }
                int target = Array.FindIndex(galaxy.Nodes, node => node.stableId == id);
                if (target < 0 || PlanetNavigationSensors.Known(galaxy, target, survey)) continue;
                var signal = galaxy.Nodes[target];
                bool located = survey.Contains(signal.LocatedKey);
                double range = PlanetNavigationSensors.Range(galaxy, target, located);
                if ((position - galaxy.Current[target].position).Magnitude <= range)
                    survey.Add(located ? signal.IdentifiedKey : signal.LocatedKey);
            }
        }
    }
}
