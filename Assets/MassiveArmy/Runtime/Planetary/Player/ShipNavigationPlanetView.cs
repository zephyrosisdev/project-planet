using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UIElements;

namespace MassiveArmy.Planetary
{
    internal sealed partial class ShipNavigationStation
    {
        const string ChartControls = "Drag to pan · Right drag to rotate\nScroll to zoom · Double click to focus";
        internal const float GlobeRadius = .56f;
        const float GlobeDollyLimit = 2.6f, MaxGlobeDetail = 2048;
        internal static readonly Vector3 GlobeCentre = new Vector3(0, .66f, 0);
        static Vector3 GlobeFacing => (TableCameraEye - GlobeCentre).normalized;
        static readonly int PreviewSurface = Shader.PropertyToID("_PreviewSurface"),
            PreviewReveal = Shader.PropertyToID("_PreviewReveal"), GlobeProjection = Shader.PropertyToID("_GlobeProjection");

        readonly System.Action<string,Vector3> requestLanding;
        readonly Button planetView, autoLand, centreOnShip;
        readonly Label mapControls;
        readonly DropdownField planetPicker;
        readonly List<int> planetChoices = new List<int>();
        readonly MaterialPropertyBlock globeProperties = new MaterialPropertyBlock();
        Material globeMaterial;
        PlanetDistantTerrain globeTerrain;
        MeshRenderer globe, landingPin, globeShip;
        MeshRenderer settlementMarkers;
        Mesh settlementMesh;
        PlanetDefinition settlementPlanet;
        SurvivalSettlementAtlas globeSettlements;
        SurvivalSettlementSite hoveredSettlement, lastClickedSettlement;
        float lastSettlementClickTime;
        CancellationTokenSource settlementCancellation;
        Task<SurvivalSettlementAtlas> settlementRequest;
        readonly List<int> nearestGlobeSettlement = new List<int>(1);
        bool settlementRequestFailed;
        Quaternion globeRotation = Quaternion.identity;
        float globeZoom = 1, globeZoomTarget = 1, displayedGlobeScale = 1;
        PlanetDistantTerrain.Preview boundPreview;
        PlanetTerrainEdits boundGlobeEdits;
        int boundBakeCount;
        int globeNode = -1, pickerSystem = -2, pickerSurveyCount = -1;
        Vector3 siteDirection;
        bool siteWater;

        bool ViewSelectedPlanet()
        {
            var galaxy = ship.NavigationCatalogue;
            if (ship.NavigationPlanet(selected) == null || !Known(galaxy, selected)) return false;
            globeNode = selected;
            siteDirection = default;
            hoveredSettlement = lastClickedSettlement = null;
            globeRotation = Quaternion.identity;
            globeZoom = globeZoomTarget = 1;
            if (globe != null) globe.enabled = false;
            if (globeShip != null) globeShip.enabled = false;
            if (settlementMarkers != null) settlementMarkers.enabled = false;
            CentreOnShip();
            hovered = clicked = -1;
            notice = null;
            refreshAt = 0;
            return true;
        }

        internal static Vector3 GlobeEyeAtZoom(float zoom) => GlobeCentre + (TableCameraEye - GlobeCentre) / Mathf.Min(GlobeDollyLimit, zoom);

        void ZoomGlobe(bool closer)
        {
            float step = (closer ? globeZoomTarget >= GlobeDollyLimit : globeZoomTarget > GlobeDollyLimit) ? 1.55f : 1.2f;
            globeZoomTarget = Mathf.Clamp(globeZoomTarget * (closer ? step : 1 / step), .85f, GlobeDollyLimit * MaxGlobeDetail);
        }

        void FocusSettlement(SurvivalSettlementSite settlement)
        {
            var planet = ship.NavigationPlanet(globeNode);
            globeRotation = Quaternion.FromToRotation(settlement.Direction, GlobeFacing);
            float detail = planet.radius * .4f / Mathf.Max(12000, settlement.Radius * 4);
            globeZoomTarget = GlobeDollyLimit * Mathf.Clamp(detail, 1, MaxGlobeDetail);
            siteDirection = default;
            notice = null;
            refreshAt = 0;
        }

        internal static Vector3 MapGlobeDirection(Vector3 direction, Vector3 centre, float scale)
        {
            if (scale == 1) return direction;
            float axial = Vector3.Dot(centre, direction);
            var tangent = direction - centre * axial;
            float length = tangent.magnitude;
            if (length < 1e-7f) return axial > 0 ? centre : -centre;
            float angle = Mathf.Atan2(length, axial) * scale;
            if (angle >= Mathf.PI) return -centre;
            return centre * Mathf.Cos(angle) + tangent * (Mathf.Sin(angle) / length);
        }

        Double3 GlobeShipOffset(GalaxyModel galaxy) =>
            ship.Position.RelativeTo(galaxy.Origin) - galaxy.Current[globeNode].position;

        bool ShowsGlobeShip => !InWarp && ship.IsLocalOrbitReference(globeNode);

        void CentreOnShip()
        {
            if (globeNode < 0)
            {
                Focus(-2);
                return;
            }
            if (!ShowsGlobeShip) return;
            var position = GlobeShipOffset(ship.NavigationCatalogue);
            globeRotation = Quaternion.FromToRotation(PlanetPrecisionPolicy.Direction(position), GlobeFacing);
            refreshAt = 0;
        }

        void HandleGlobePointer(Vector2 cursor, Vector2 delta, bool overPanel, bool pressed, bool held, bool released)
        {
            if (pressed)
            {
                clicked = !overPanel && TryPickGlobe(cursor, out _) ? globeNode : -1;
                startPointer = cursor;
                dragging = false;
            }
            if (held && clicked == globeNode && (cursor - startPointer).sqrMagnitude > 36)
            {
                dragging = true;
                var screenUp = Vector3.ProjectOnPlane(Vector3.up, GlobeFacing).normalized;
                float sensitivity = .45f / globeZoom;
                globeRotation = (Quaternion.AngleAxis(-delta.y * sensitivity, Vector3.right) *
                    Quaternion.AngleAxis(-delta.x * sensitivity, screenUp) * globeRotation).normalized;
                refreshAt = 0;
            }
            Vector3 direction = default;
            bool onSurface = !overPanel && (!held || !dragging) && TryPickGlobe(cursor, out direction);
            var settlement = onSurface && settlementMarkers != null && settlementMarkers.enabled
                ? FindGlobeSettlement(direction) : null;
            if (settlement != null && CubeSphere.ArcDistance(direction, settlement.Direction, displayedGlobeScale) > .04f)
                settlement = null;
            if (hoveredSettlement != settlement)
            {
                hoveredSettlement = settlement;
                refreshAt = 0;
            }
            if (!released) return;
            if (!dragging && clicked == globeNode && onSurface)
            {
                if (settlement != null && settlement == lastClickedSettlement && Time.unscaledTime - lastSettlementClickTime < .35f)
                {
                    FocusSettlement(settlement);
                    lastClickedSettlement = null;
                }
                else
                {
                    lastClickedSettlement = settlement;
                    lastSettlementClickTime = Time.unscaledTime;
                    siteDirection = direction;
                    var surface = new PlanetSurface(ship.NavigationPlanet(globeNode));
                    siteWater = surface.SampleHeight(direction) <= surface.Definition.oceanHeight;
                    notice = null;
                    refreshAt = 0;
                }
            }
            clicked = -1;
        }

        bool TryPickGlobe(Vector2 cursor, out Vector3 direction)
        {
            direction = default;
            if (globe == null || !globe.enabled) return false;
            var ray = camera.ScreenPointToRay(cursor);
            OntoTable(table, ship.RenderToLocal(ray.origin), Quaternion.Inverse(ship.Rotation) * ray.direction, out var start, out var forward);
            return TryPickGlobeSurface(start, forward, globe.transform.localRotation, out direction, displayedGlobeScale);
        }

        /// <summary>Takes a ray in ship space into the table's own units, about the middle of the globe.</summary>
        internal static void OntoTable(Transform table, Vector3 origin, Vector3 direction, out Vector3 start, out Vector3 forward)
        {
            var toTable = Quaternion.Inverse(table.localRotation);
            float scale = table.localScale.x;
            start = toTable * (origin - table.localPosition) / scale - GlobeCentre;
            forward = toTable * direction;
        }

        internal static bool TryPickGlobeSurface(Vector3 start, Vector3 forward, Quaternion rotation, out Vector3 direction, float detailScale = 1)
        {
            direction = default;
            float along = -Vector3.Dot(start, forward);
            float separation = (start + forward * along).sqrMagnitude;
            if (along <= 0 || separation >= GlobeRadius * GlobeRadius) return false;
            float distance = along - Mathf.Sqrt(GlobeRadius * GlobeRadius - separation);
            var projected = (start + forward * distance).normalized;
            direction = Quaternion.Inverse(rotation) * MapGlobeDirection(projected, GlobeFacing, 1 / detailScale);
            return true;
        }

        void UpdateGlobe(GalaxyModel galaxy)
        {
            var planet = ship.NavigationPlanet(globeNode);
            if (planet == null || !Known(galaxy, globeNode))
            {
                Focus(-1);
                return;
            }
            if (globe == null)
            {
                globeMaterial = new Material(Resources.Load<Shader>("MassiveArmy/NavigationPlanetPreview"));
                BindGlobeMaterial(globeMaterial);
                // Keep the selected bake alive outside the distant renderer's rotating cache.
                globeTerrain = new PlanetDistantTerrain { MaximumCount = 1 };
                globe = GlobePart("Planet surface preview", globeMaterial, GlobeRadius * 2);
                landingPin = GlobePart("Selected landing site", hologram, .055f);
                globeShip = GlobePart("Ship on planet view", hologram, .55f, arrow);
            }

            globe.enabled = reveal > .02f;
            globe.transform.SetLocalPositionAndRotation(GlobeCentre, globeRotation);
            var preview = globeTerrain.Get(planet);
            if (boundPreview != preview || boundBakeCount != preview.BakeCount)
            {
                boundGlobeEdits?.Unbind(globeMaterial);
                boundGlobeEdits = preview.Definition.Edits;
                PlanetDevelopment.BindSurface(globeMaterial, preview.Definition);
                boundPreview = preview;
                boundBakeCount = preview.BakeCount;
            }
            displayedGlobeScale = Mathf.Max(1, globeZoom / GlobeDollyLimit);
            var centre = Quaternion.Inverse(globeRotation) * GlobeFacing;
            var projection = new Vector4(centre.x, centre.y, centre.z, displayedGlobeScale);
            globeProperties.SetTexture(PreviewSurface, preview.Surface);
            globeProperties.SetVector(GlobeProjection, projection);
            globeProperties.SetFloat(PreviewReveal, reveal);
            globe.SetPropertyBlock(globeProperties);
            UpdateGlobeSettlements(planet, projection);

            globeShip.enabled = globe.enabled && ShowsGlobeShip;
            if (globeShip.enabled)
            {
                var shipDirection = MapGlobeDirection(globeRotation * PlanetPrecisionPolicy.Direction(GlobeShipOffset(galaxy)), GlobeFacing, displayedGlobeScale);
                var shipHeading = Vector3.ProjectOnPlane(globeRotation * (ship.Rotation * Vector3.forward), shipDirection);
                if (shipHeading.sqrMagnitude < .01f)
                    shipHeading = Vector3.Cross(Mathf.Abs(shipDirection.y) > .9f ? Vector3.right : Vector3.up, shipDirection);
                globeShip.transform.SetLocalPositionAndRotation(GlobeCentre + shipDirection * (GlobeRadius + .043f),
                    Quaternion.LookRotation(shipHeading, shipDirection));
                Style(globeShip, Green, .2f);
            }
            landingPin.enabled = globe.enabled && siteDirection.sqrMagnitude > .5f;
            if (!landingPin.enabled) return;
            var landingDirection = MapGlobeDirection(globeRotation * siteDirection, GlobeFacing, displayedGlobeScale);
            landingPin.transform.localPosition = GlobeCentre + landingDirection * (GlobeRadius + .015f);
            Style(landingPin, siteWater ? Cyan : Amber, .25f);
        }

        void HideGlobe()
        {
            if (globe == null) return;
            globe.enabled = landingPin.enabled = globeShip.enabled = false;
            if (settlementMarkers != null) settlementMarkers.enabled = false;
            hoveredSettlement = null;
            if (settlementRequest != null)
            {
                CancelGlobeSettlementRequest();
                settlementPlanet = null;
            }
        }

        internal static void BindGlobeMaterial(Material material)
        {
            Resources.Load<TerrainSurfaceLibrary>("MassiveArmy/TerrainArt/SurfaceLibrary").Bind(material);
            material.SetVector("_PreviewOceanColour", Biomes.Colours[0]);
        }

        void UpdateGlobeSettlements(PlanetDefinition planet, Vector4 projection)
        {
            if (settlementPlanet != planet)
            {
                CancelGlobeSettlementRequest();
                settlementPlanet = planet;
                settlementRequestFailed = false;
                SetGlobeSettlements(null);
            }
            if (ship.HasNavigationSettlements(planet))
            {
                var resident = ship.ResidentNavigationSettlements(planet);
                if (resident != null && resident != globeSettlements)
                {
                    CancelGlobeSettlementRequest();
                    SetGlobeSettlements(resident);
                }
                else if (settlementRequest != null && settlementRequest.IsCompleted)
                {
                    if (settlementRequest.IsCompletedSuccessfully) SetGlobeSettlements(settlementRequest.Result);
                    else
                    {
                        settlementRequestFailed = true;
                        if (settlementRequest.Exception != null) Debug.LogException(settlementRequest.Exception.GetBaseException());
                    }
                    CancelGlobeSettlementRequest();
                }
                else if (globeSettlements == null && settlementRequest == null && !settlementRequestFailed)
                {
                    var terrain = SurvivalSettlementTerrain.Capture(planet);
                    var settings = planet.settlements.Copy();
                    settlementCancellation = new CancellationTokenSource();
                    var token = settlementCancellation.Token;
                    settlementRequest = Task.Run(() => SurvivalSettlementAtlas.Generate(terrain, settings, token), token);
                }
            }
            if (settlementMarkers == null) return;
            settlementMarkers.enabled = globe.enabled && globeSettlements?.Sites.Length > 0;
            if (!settlementMarkers.enabled) return;
            settlementMarkers.transform.SetLocalPositionAndRotation(GlobeCentre, globeRotation);
            Style(settlementMarkers, Amber, 0, globeProjection: projection);
        }

        void CancelGlobeSettlementRequest()
        {
            if (settlementRequest == null) return;
            var cancellation = settlementCancellation;
            cancellation.Cancel();
            _ = settlementRequest.ContinueWith(task => { _ = task.Exception; cancellation.Dispose(); },
                CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            settlementRequest = null;
            settlementCancellation = null;
        }

        void SetGlobeSettlements(SurvivalSettlementAtlas atlas)
        {
            globeSettlements = atlas;
            hoveredSettlement = null;
            if (settlementMesh != null) settlementMesh.Clear();
            if (atlas == null || atlas.Sites.Length == 0) return;
            if (settlementMesh == null)
            {
                settlementMesh = new Mesh { name = "Navigation globe settlements", indexFormat = IndexFormat.UInt32 };
                settlementMarkers = GlobePart("Settlement locations", hologram, 1, settlementMesh);
            }
            WriteSettlementMesh(settlementMesh, atlas.Sites);
        }

        internal static void WriteSettlementMesh(Mesh mesh, SurvivalSettlementSite[] sites)
        {
            // A single draw with surface-facing diamonds. The globe depth hides the far side.
            var vertices = new Vector3[sites.Length * 4];
            var normals = new Vector3[vertices.Length];
            var triangles = new int[sites.Length * 6];
            for (int i = 0; i < sites.Length; i++)
            {
                var site = sites[i];
                var up = site.Direction;
                var axis = Mathf.Abs(up.y) > .9f ? Vector3.right : Vector3.up;
                float size = site.IsCapital ? .022f : .013f;
                var right = Vector3.Cross(axis, up).normalized * size;
                var tip = Vector3.Cross(up, right);
                var position = up * (GlobeRadius + .004f);
                int v = i * 4;
                vertices[v] = position + tip;
                vertices[v + 1] = position + right;
                vertices[v + 2] = position - tip;
                vertices[v + 3] = position - right;
                for (int j = 0; j < 4; j++) normals[v + j] = up;
                int t = i * 6;
                triangles[t] = triangles[t + 3] = v;
                triangles[t + 1] = v + 1;
                triangles[t + 2] = triangles[t + 4] = v + 2;
                triangles[t + 5] = v + 3;
            }
            mesh.vertices = vertices;
            mesh.normals = normals;
            mesh.triangles = triangles;
        }

        SurvivalSettlementSite FindGlobeSettlement(Vector3 direction)
        {
            if (globeSettlements == null) return null;
            globeSettlements.Nearest(direction, 1, nearestGlobeSettlement);
            if (nearestGlobeSettlement.Count == 0) return null;
            return globeSettlements.Sites[nearestGlobeSettlement[0]];
        }

        MeshRenderer GlobePart(string name, Material material, float scale, Mesh mesh = null)
        {
            var part = new GameObject(name);
            part.transform.SetParent(table, false);
            part.transform.localScale = Vector3.one * scale;
            part.AddComponent<MeshFilter>().sharedMesh = mesh ?? sphere;
            var renderer = part.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.receiveShadows = false;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            return renderer;
        }

        void RefreshPlanetChoices(GalaxyModel galaxy, int system)
        {
            if (pickerSystem != system || pickerSurveyCount != survey.Count)
            {
                pickerSystem = system;
                pickerSurveyCount = survey.Count;
                planetChoices.Clear();
                planetChoices.Add(-1);
                var choices = new List<string> { "Select planet" };
                if (system >= 0)
                {
                    foreach (int node in galaxy.PlanetNodes)
                    {
                        if (galaxy.Nodes[node].system != system || !Known(galaxy, node)) continue;
                        var planet = ship.NavigationPlanet(node);
                        if (planet == null) continue;
                        planetChoices.Add(node);
                        choices.Add(planet.displayName);
                    }
                }
                planetPicker.choices = choices;
            }
            int selectedIndex = planetChoices.IndexOf(selected);
            planetPicker.SetValueWithoutNotify(planetPicker.choices[Math.Max(0, selectedIndex)]);
            planetPicker.style.display = planetChoices.Count > 1 ? DisplayStyle.Flex : DisplayStyle.None;
        }

        void SelectPlanetChoice()
        {
            int index = planetPicker.index;
            if (index <= 0 || index >= planetChoices.Count) return;
            int chosen = planetChoices[index];
            if (chosen == selected) return;
            selected = chosen;
            clicked = -1;
            plan = default;
            notice = null;
            if (globeNode >= 0) ViewSelectedPlanet();
            refreshAt = 0;
        }

        static string GlobeDistance(double metres) =>
            metres < 1000 ? $"{metres:N0} m" : $"{metres/1000:N1} km";

        void UpdatePlanetControls(GalaxyModel galaxy, ShipNavigationState state, int localSystem)
        {
            bool viewing = globeNode >= 0;
            bool local = viewing && ShowsGlobeShip;
            centreOnShip.SetEnabled(!viewing || local);
            int focused = viewing ? globeNode : selected;
            int system = focused >= 0 ? galaxy.Nodes[focused].system : overviewSystem >= 0 ? overviewSystem : localSystem;
            RefreshPlanetChoices(galaxy, system);
            planetView.SetEnabled(globeNode != selected && ship.NavigationPlanet(selected) != null && Known(galaxy, selected));
            autoLand.style.display = viewing ? DisplayStyle.Flex : DisplayStyle.None;
            autoLand.SetEnabled(viewing && siteDirection.sqrMagnitude > .5f && !state.Active && !ship.AutoFlightActive &&
                !ship.Docked && !ship.Docking && !InWarp);
            if (!viewing)
            {
                mapControls.text = ChartControls;
                return;
            }
            var planet = ship.NavigationPlanet(globeNode);
            if (planet == null) return;
            var offset = GlobeShipOffset(galaxy);
            var direction = PlanetPrecisionPolicy.Direction(offset);
            selection.text = planet.displayName + (notice == null ? "" : "\n" + notice);
            mapControls.text = "Scroll to zoom · Drag to rotate\nClick to select a site" + (local ? "\nGreen marker: ship" : "");
            if (globeSettlements?.Sites.Length > 0) mapControls.text += "\nDouble-click an amber marker to zoom in";
            else if (settlementRequest != null) mapControls.text += "\nLoading settlements…";
            else if (settlementRequestFailed) mapControls.text += "\nSettlement locations unavailable";
            info.style.opacity = 1;
            double height = Math.Max(0, offset.Magnitude - planet.radius);
            double altitude = local && planet.bodyId == ship.NavigationReferenceBody
                ? Math.Max(0, ship.GroundClearance) : height;
            info.text = local ? $"Ship altitude · {GlobeDistance(altitude)}" :
                $"Distance to planet · {GlobeDistance(height)}";
            if (hoveredSettlement != null) info.text += "\n" + hoveredSettlement.Name;
            if (siteDirection.sqrMagnitude > .5f)
            {
                float latitude = Mathf.Asin(siteDirection.y) * Mathf.Rad2Deg;
                float longitude = Mathf.Atan2(siteDirection.z, siteDirection.x) * Mathf.Rad2Deg;
                double range = local ? CubeSphere.ArcDistance(direction, siteDirection, planet.radius) :
                    (offset - new Double3(siteDirection) * planet.radius).Magnitude;
                info.text += $"\n{latitude:0.00}°, {longitude:0.00}° · {(siteWater ? "Ocean hover" : "Land approach")}" +
                    $"\n{GlobeDistance(range)} to site{(local ? " along surface" : "")}";
                var nearest = FindGlobeSettlement(siteDirection);
                if (nearest != null)
                    info.text += $"\nSite is {GlobeDistance(CubeSphere.ArcDistance(siteDirection, nearest.Direction, planet.radius))} from {nearest.Name}";
            }
        }

        void EngageSelectedSite()
        {
            var galaxy = ship.NavigationCatalogue;
            if (globeNode < 0 || siteDirection.sqrMagnitude < .5f || !Known(galaxy, globeNode)) return;
            string destination = galaxy.Nodes[globeNode].stableId;
            if (requestLanding != null)
            {
                requestLanding(destination, siteDirection);
                Focus(-1);
                Close();
                return;
            }
            if (ship.EngageSiteLanding(destination, siteDirection, out notice))
            {
                plan = default;
                save?.Invoke();
                Focus(-1);
                Close();
            }
            refreshAt = 0;
        }
    }
}
