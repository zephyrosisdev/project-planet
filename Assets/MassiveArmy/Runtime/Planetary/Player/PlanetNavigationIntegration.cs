using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace MassiveArmy.Planetary
{
    internal static class PlanetNavigationSensors
    {
        internal static double Range(GalaxyModel galaxy, int node, bool identify) =>
            galaxy.Settings.navigationSensorRange * (double)Mathf.Max(1, galaxy.WorldScale) * (galaxy.Nodes[node].kind == CelestialKind.Star || galaxy.Nodes[node].Anomaly ? 32 : 1) * (identify ? .65 : 1);

        /// <summary>Everyone aboard learns where a wormhole came out.</summary>
        internal static bool ChartMouth(GalaxyModel galaxy, int node, List<string> survey)
        {
            var body = galaxy.Nodes[node];
            if (survey.Contains(body.IdentifiedKey)) return false;
            if (!survey.Contains(body.LocatedKey)) survey.Add(body.LocatedKey);
            survey.Add(body.IdentifiedKey);
            return true;
        }

        internal static bool SystemSurveyed(GalaxyModel galaxy, int system, List<string> survey) =>
            system >= 0 && survey?.Contains(galaxy.Nodes[galaxy.SystemNodes[system]].SystemSurveyKey) == true;

        internal static bool Known(GalaxyModel galaxy, int node, List<string> survey)
        {
            var body = galaxy.Nodes[node];
            return node == galaxy.PlanetNodes[0] || body.system == 0 && (body.kind == CelestialKind.Star || body.Anomaly) ||
                survey?.Contains(body.IdentifiedKey) == true ||
                (body.planet >= 0 || body.kind == CelestialKind.Star || body.Anomaly) && SystemSurveyed(galaxy, body.system, survey);
        }

        internal static bool CompleteSystemScan(GalaxyModel galaxy, int system, Double3 position, List<string> survey)
        {
            if (system < 0 || galaxy.LocalNavigationSystem(position) != system || SystemSurveyed(galaxy, system, survey)) return false;
            survey.Add(galaxy.Nodes[galaxy.SystemNodes[system]].SystemSurveyKey);
            return true;
        }
    }

    public sealed partial class PlanetSpacecraft
    {
        internal const int NavigationTableInteraction = 100;
        ShipNavigationStation navigationStation;
        internal bool NavigationTableOpen => navigationStation?.Open == true;
        internal bool HasNavigationTable => navigationStation != null;
        internal bool HasDressedBridge => hullMaterial != null && assembly != null && (assembly.Grid ? assembly.blueprint.parts.Exists(p => p.part == "navroom") : dressingMaterial != null);
        internal static readonly Vector3 NavigationTabletop = new Vector3(2.6f, .25f, 2.6f);
        internal static readonly Vector3 NavigationSupport = new Vector3(.78f, 1.17f, .85f);
        internal static Vector3 NavigationTablePosition(MassiveArmy.Industrial.ShipModuleRecord cockpit)
        {
            var rotation = cockpit == null ? Quaternion.identity : Quaternion.Euler(0, cockpit.pose.yaw, 0);
            return Local(PilotInteractionPoint(cockpit)) + rotation * new Vector3(0,.06f,-4.2f);
        }
        internal static Vector3 NavigationTablePosition(MassiveArmy.Industrial.ShipAssembly layout)
        {
            if (layout == null || !layout.Grid) return NavigationTablePosition(layout?.Cockpit);
            var table = layout.Deck.navigationTable;
            return new Vector3((float)table.x, (float)table.y, (float)table.z);
        }
        internal Vector3 NavigationTablePosition() => assembly != null && assembly.Grid ? NavigationTablePosition(assembly) : NavigationTablePosition(PilotModule);

        internal void AttachNavigationTable(VisualElement root, List<string> survey, Action save,
            Action<string,string> request = null, Action<string,Vector3> requestLanding = null)
        {
            if (FlightGalaxy == null || assembly != null && PilotModule == null) return;
            navigationStation ??= new ShipNavigationStation(this, hull.transform, camera, steel, root, survey, save, request, requestLanding);
        }

        internal bool HasNavigationSettlements(PlanetDefinition planet) =>
            world.IsSurvival && planet.settlements?.enabled == true &&
            planet.settlements.settlementCount > 0 && planet.BreathableAt(0);

        internal SurvivalSettlementAtlas ResidentNavigationSettlements(PlanetDefinition planet) =>
            world.definition.bodyId == planet.bodyId ? world.GeneratedSettlementAtlas : null;

        internal bool NavigationTableAimed(Vector3 eye, Vector3 look, float reach)
        {
            if (navigationStation == null) return false;
            var direction = LocalToRender(navigationStation.LocalPoint) - eye;
            float distance = direction.magnitude;
            if (distance < .05f || distance > reach || Vector3.Dot(look, direction / distance) < .8f) return false;
            return !Physics.Raycast(eye, direction / distance, distance - .3f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        }

        internal bool NavigationKnown(GalaxyModel model, int node)
        {
            var body = model.Nodes[node];
            return simulationOnly || !world.IsSurvival || body.kind == CelestialKind.Barycentre ||
                node == model.NodeFor(SimulationDefinition) || node == model.PlanetNodes[0] ||
                body.system == 0 && (body.kind == CelestialKind.Star || body.Anomaly) || navigationStation?.Known(model, node) == true;
        }

        internal void AnnounceNavigationArrival(string message) => world.SurvivalNotice = message;
        internal bool OpenNavigationTable() => navigationStation?.Begin() == true;
        internal ShipNavigationStation.OpenSession CaptureNavigationTable() => navigationStation?.CaptureOpenSession();
        internal void ResumeNavigationTable(ShipNavigationStation.OpenSession session) => navigationStation?.ResumeOpenSession(session);
        internal void TellNavigationTable(string message) => navigationStation?.Tell(message);
        internal void CloseNavigationTable() => navigationStation?.Close();
        internal bool TickNavigationCamera() => navigationStation?.TickCamera() == true;
        internal bool NavigationObserverAboard => world.NetworkPresentation ? ReferenceEquals(world.ShipForValidation, this) :
            ReferenceEquals(world.ShipForValidation, this) && (world.IsPiloting || world.PlayerForValidation?.AttachedToShip == true);

        internal void PresentNavigationCamera(Vector3 local, Quaternion rotation)
        {
            FollowCelestialFrame();
            var eye = ResolvePlayer(local, rotation);
            origin.Anchor(eye.position);
            camera.transform.SetPositionAndRotation(Vector3.zero, eye.rotation);
            camera.nearClipPlane = .05f;
            camera.farClipPlane = PlanetCameraClipping.FarPlane(pose.position.Magnitude);
        }
    }

    [Serializable]
    sealed class OfflineNavigationCheckpoint
    {
        public int body;
        public double time;
        public PlanetShipSimulationSnapshot ship;
        public bool aboard;
        public Vector3 feet, facing;
        public float pitch;
    }

    public sealed partial class PlanetDevelopment
    {
        VisualElement navigationUiRoot;
        bool navigationLoaded;
        internal bool NavigationTableOpen => spacecraft?.NavigationTableOpen == true;

        void UpdateNavigationStation()
        {
            if (!IsSurvival || spacecraft == null || navigationUiRoot == null || IndustrialAuthority == null) return;
            var catalogue = spacecraft.NavigationCatalogue;
            if (catalogue == null) return;
            if (!navigationLoaded)
            {
                navigationLoaded = true;
                if (SystemRuntime.Bodies[0].bodyId == definition.bodyId)
                {
                    var json = IndustrialAuthority.World.navigationCheckpoint;
                    if (!string.IsNullOrEmpty(json))
                    {
                        OfflineNavigationCheckpoint checkpoint = null;
                        try { checkpoint = JsonUtility.FromJson<OfflineNavigationCheckpoint>(json); }
                        catch (ArgumentException) { SurvivalNotice = "Navigation checkpoint could not be read"; }
                        int saved = checkpoint == null ? -1 : Array.FindIndex(SystemRuntime.Bodies, body => body.bodyId == checkpoint.body);
                        if (saved >= 0 && checkpoint.ship != null && double.IsFinite(checkpoint.time) && checkpoint.time >= 0
                            && double.IsFinite(checkpoint.ship.pose.position.Magnitude)
                            && double.IsFinite(checkpoint.ship.pose.linearVelocity.Magnitude))
                        {
                            catalogue.Publish(checkpoint.time, SystemRuntime.Bodies);
                            var source = SystemRuntime.Bodies[saved];
                            bool aboard = checkpoint.aboard && !LocalPlayerDead && spacecraft.NearDeck(checkpoint.feet);
                            bool restoreSiteRegion = saved != 0 && aboard && checkpoint.ship.navigation.SurfaceLanding;
                            var originalPose = checkpoint.ship.pose;
                            bool autoFlight = checkpoint.ship.autoFlight, landed = checkpoint.ship.landed, assist = checkpoint.ship.assist;
                            checkpoint.ship.pose.position += source.position.RelativeTo(definition.position);
                            checkpoint.ship.pose.linearVelocity += source.velocity - definition.velocity;
                            if (restoreSiteRegion)
                            {
                                checkpoint.ship.autoFlight = checkpoint.ship.landed = false;
                                checkpoint.ship.assist = true;
                            }
                            spacecraft.RestoreSimulation(checkpoint.ship);
                            if (aboard)
                            {
                                SetFirstPerson(true);
                                player.RestoreShipView(spacecraft, checkpoint.feet, checkpoint.facing, checkpoint.pitch);
                            }
                            if (restoreSiteRegion)
                            {
                                checkpoint.ship.pose = originalPose;
                                checkpoint.ship.autoFlight = autoFlight;
                                checkpoint.ship.landed = landed;
                                checkpoint.ship.assist = assist;
                                SystemRuntime.PrepareSiteCheckpoint(saved, checkpoint.ship);
                            }
                            if (spacecraft.FindNavigationNode(spacecraft.Navigation.destination) < 0)
                                spacecraft.CancelNavigation("Saved destination is unavailable", true);
                        }
                    }
                }
                spacecraft.AttachNavigationTable(navigationUiRoot, IndustrialAuthority.World.navigationSurvey, SaveNavigationWorld);
            }
            if (NavigationTableOpen && (!IsFirstPerson || !player.AttachedToShip || LocalPlayerDead || RemoteView))
                spacecraft.CloseNavigationTable();
        }

        internal void SaveNavigationWorld()
        {
            RecordNavigationCheckpoint();
            IndustrialAuthority.Save();
        }

        internal void RecordNavigationCheckpoint()
        {
            if (NetworkPresentation || !navigationLoaded || SystemRuntime?.ActiveWorld != this || SystemRuntime.RestoringSiteCheckpoint || IndustrialAuthority == null ||
                spacecraft?.NavigationCatalogue == null || spacecraft.Navigation.phase == NavigationPhase.Idle) return;
            var state = spacecraft.CaptureSimulation();
            if (state.cruiseActive)
            {
                state.cruiseActive = false;
                state.pose.linearVelocity = state.cruiseReturnVelocity;
            }
            IndustrialAuthority.World.navigationCheckpoint = JsonUtility.ToJson(new OfflineNavigationCheckpoint {
                body = definition.bodyId, time = spacecraft.NavigationCatalogue.Time, ship = state,
                aboard = IsPiloting || player.AttachedToShip,
                feet = IsPiloting ? spacecraft.PilotExitPoint : player.ShipLocalPosition,
                facing = IsPiloting ? spacecraft.PilotLocalRotation * Vector3.forward : player.ShipFacing,
                pitch = IsPiloting ? 0 : player.ShipPitch
            });
        }
    }
}
