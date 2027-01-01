using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.UIElements;
using Cursor = UnityEngine.Cursor;

namespace MassiveArmy.Planetary
{
    internal sealed partial class ShipNavigationStation : IDisposable
    {
        // A grid deck's table is half size. Keep it even: planets are spheres, and clicks are cast onto them.
        internal const float GridScale = .5f;
        const float Width = 2.6f, Height = 1.65f, MapHeight = .24f;
        const int MarkerLimit = 40, GalaxyMarkerLimit = 97, Samples = 32;
        internal static readonly Vector3 TableCameraEye = new Vector3(0, 2.75f, -3.2f);
        static readonly int Tint = Shader.PropertyToID("_Tint"), Projection = Shader.PropertyToID("_Projection"),
            TableMatrix = Shader.PropertyToID("_ObjectToTable"), Pulse = Shader.PropertyToID("_Pulse"), Grid = Shader.PropertyToID("_Grid");
        static readonly Color Cyan = new Color(.12f, .82f, 1f, .76f), Amber = new Color(1f, .57f, .14f, .85f),
            Green = new Color(.28f, 1, .57f, .85f), Violet = new Color(.79f, .38f, 1, .95f),
            OrbitTint = new Color(.2f, .67f, .92f, .64f);

        readonly PlanetSpacecraft ship;
        readonly Transform table;
        Mesh tableDisc;
        /// <summary>The dressed bridge models the table body and a round rim, so only a round glass
        /// is drawn over it in place of the prefab's solids and square edge bars.</summary>
        internal static void FitDressedBridge(Transform part, MeshRenderer renderer, bool projected, ref Mesh disc)
        {
            if (projected && part.name == "Projection surface")
            {
                part.GetComponent<MeshFilter>().sharedMesh = disc ??= Disc();
                var warm = new MaterialPropertyBlock();
                warm.SetColor(Tint, DressedGlass);
                renderer.SetPropertyBlock(warm);
            }
            else renderer.enabled = false;
        }
        // Amber table glass, like the rest of the ship's instruments; the map keeps its own colours.
        static readonly Color DressedGlass = new Color(.75f, .36f, .05f, .2f);
        // Unit disc, one unit tall, to stand in for the unit cube it replaces.
        static Mesh Disc()
        {
            const int sides = 40;
            var vertices = new Vector3[sides + 1];
            var uv = new Vector2[sides + 1];
            var triangles = new int[sides * 3];
            vertices[0] = new Vector3(0, .5f, 0);
            uv[0] = new Vector2(.5f, .5f);
            for (int i = 0; i < sides; i++)
            {
                float angle = i * Mathf.PI * 2 / sides;
                vertices[i + 1] = new Vector3(Mathf.Cos(angle) * .5f, .5f, Mathf.Sin(angle) * .5f);
                uv[i + 1] = new Vector2(vertices[i + 1].x + .5f, vertices[i + 1].z + .5f);
                triangles[i * 3] = 0;
                triangles[i * 3 + 1] = (i + 1) % sides + 1;
                triangles[i * 3 + 2] = i + 1;
            }
            var mesh = new Mesh { name = "Navigation table glass", vertices = vertices, uv = uv, triangles = triangles };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }
        readonly Material hologram;
        readonly MaterialPropertyBlock properties = new MaterialPropertyBlock();
        readonly Mesh sphere, arrow;
        readonly List<Marker> markers = new List<Marker>(MarkerLimit);
        readonly List<(int node, double distance)> candidates = new List<(int, double)>();
        readonly List<MeshRenderer> fittings = new List<MeshRenderer>();
        readonly NavigationTableLines chartLines;
        readonly Vector3[] line = new Vector3[Samples + 1];
        readonly VisualElement panel;
        readonly Label status, selection, info, announcementText;
        readonly Button scan, scanSystem, plot, engage, cancel, fold, holdFold;
        readonly Toggle pathsToggle, moonsToggle, signalsToggle;
        readonly List<string> survey;
        readonly double galaxyScale;
        readonly Action save;
        readonly Action<string,string> request;
        readonly Camera camera;
        int lastFrame = -1;
        float reveal, refreshAt, zoom = 1, zoomTarget = 1, enteredAt, closedAt = -1, announcementUntil, hoverAt, scanAt, lastClick;
        int selected = -1, hovered = -1, scanning = -1, scanningSystem = -1, focus = -1, clicked = -1, overviewSystem = -1, lastLocalSystem = -1;
        bool showMoons = true, showSignals = true, showPaths = true, dragging, leftHeld;
        string notice;
        Vector2 startPointer, lastPointer;
        Vector3 mapPan, fromEye, closingEye;
        Quaternion mapRotation = Quaternion.identity, fromRotation, closingRotation;
        CursorLockMode oldLock;
        bool oldCursor;
        ShipNavigationState plan;
        Double3 centre;
        double scale;
        NavigationPhase previousPhase;
        AudioSource announcement;
        AudioClip arrivalTone, warpTone, chargeTone;

        sealed class Marker
        {
            internal int node;
            internal MeshRenderer renderer;
        }

        internal bool Open { get; private set; }
        internal Vector3 LocalPoint => table.localPosition + table.localRotation * new Vector3(0, -.06f, 0);

        internal sealed class OpenSession
        {
            internal int Selected, Focus, OverviewSystem, LastLocalSystem, Scanning, ScanningSystem;
            internal float Zoom, ZoomTarget, ScanAt;
            internal bool ShowMoons, ShowSignals, ShowPaths, CursorVisible;
            internal Vector3 Pan;
            internal Quaternion Rotation;
            internal CursorLockMode CursorLock;
            internal NavigationPhase PreviousPhase;
            internal ShipNavigationState Plan;
            internal int GlobeNode;
            internal Quaternion GlobeRotation;
            internal float GlobeZoom = 1, GlobeZoomTarget = 1;
            internal Vector3 LandingDirection;
            internal bool LandingOverWater;
        }

        internal OpenSession CaptureOpenSession() => !Open ? null : new OpenSession
        {
            Selected=selected, Focus=focus, OverviewSystem=overviewSystem, LastLocalSystem=lastLocalSystem,
            Scanning=scanning, ScanningSystem=scanningSystem, ScanAt=scanAt, Zoom=zoom, ZoomTarget=zoomTarget,
            ShowMoons=showMoons, ShowSignals=showSignals, ShowPaths=showPaths, Pan=mapPan, Rotation=mapRotation,
            CursorVisible=oldCursor, CursorLock=oldLock, PreviousPhase=previousPhase, Plan=plan,
            GlobeNode=globeNode, GlobeRotation=globeRotation, GlobeZoom=globeZoom, GlobeZoomTarget=globeZoomTarget,
            LandingDirection=siteDirection, LandingOverWater=siteWater
        };

        internal void ResumeOpenSession(OpenSession session)
        {
            if (!Begin()) return;
            selected=session.Selected; focus=session.Focus; overviewSystem=session.OverviewSystem;
            lastLocalSystem=session.LastLocalSystem; scanning=session.Scanning; scanningSystem=session.ScanningSystem;
            scanAt=session.ScanAt; zoom=session.Zoom; zoomTarget=session.ZoomTarget;
            showMoons=session.ShowMoons; showSignals=session.ShowSignals; showPaths=session.ShowPaths;
            pathsToggle.SetValueWithoutNotify(showPaths);
            moonsToggle.SetValueWithoutNotify(showMoons);
            signalsToggle.SetValueWithoutNotify(showSignals);
            mapPan=session.Pan; mapRotation=session.Rotation; plan=session.Plan;
            oldCursor=session.CursorVisible; oldLock=session.CursorLock; previousPhase=session.PreviousPhase;
            globeNode=session.GlobeNode; globeRotation=session.GlobeRotation;
            globeZoom=session.GlobeZoom; globeZoomTarget=session.GlobeZoomTarget;
            siteDirection=session.LandingDirection; siteWater=session.LandingOverWater;
            // The camera was already at the table before the reference frame changed.
            enteredAt=Time.unscaledTime-.38f;
        }

        internal ShipNavigationStation(PlanetSpacecraft ship, Transform hull, Camera camera, Material steel,
            VisualElement root, List<string> survey, Action save, Action<string,string> request, Action<string,Vector3> requestLanding)
        {
            this.ship = ship;
            this.camera = camera;
            this.survey = survey;
            var catalogue = ship.NavigationCatalogue;
            foreach (int node in catalogue.SystemNodes)
                galaxyScale = Math.Max(galaxyScale, catalogue.Nodes[node].semiMajor * .4);
            this.save = save;
            this.request = request;
            this.requestLanding = requestLanding;
            var prefab = Resources.Load<GameObject>("MassiveArmy/HolographicNavigationTable");
            table = UnityEngine.Object.Instantiate(prefab, hull, false).transform;
            table.name = "Holographic navigation table";
            Reposition();
            hologram = new Material(Resources.Load<Shader>("MassiveArmy/NavigationHologram"));
            foreach (Transform part in table)
            {
                var renderer = part.GetComponent<MeshRenderer>();
                if (renderer == null) continue;
                bool projected = part.name.StartsWith("Projection ", StringComparison.Ordinal);
                renderer.sharedMaterial = projected ? hologram : steel;
                // The dressed bridge models the table body; only the projection is drawn over it.
                if (ship.HasDressedBridge) FitDressedBridge(part, renderer, projected, ref tableDisc);
                if (projected) fittings.Add(renderer);
            }

            var primitive = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            primitive.SetActive(false);
            sphere = primitive.GetComponent<MeshFilter>().sharedMesh;
            ArmyLifetime.Destroy(primitive);
            arrow = new Mesh { name = "Navigation ship marker" };
            arrow.vertices = new[] { new Vector3(0, 0, .14f), new Vector3(-.08f, -.03f, -.08f), new Vector3(.08f, -.03f, -.08f), new Vector3(0, .055f, -.03f) };
            arrow.triangles = new[] { 0, 1, 3, 0, 3, 2, 0, 2, 1, 1, 2, 3 };
            arrow.RecalculateNormals();
            NewMarker(arrow);
            chartLines = new NavigationTableLines(table, Width * .5f, Height);

            panel = new VisualElement { name = "ship-navigation-station" };
            var lettering = Resources.Load<UnityEngine.TextCore.Text.FontAsset>("MassiveArmy/UI/Fonts/Rajdhani SDF");
            if (lettering != null) panel.style.unityFontDefinition = FontDefinition.FromSDFFont(lettering);
            panel.style.fontSize = 16;
            panel.style.position = Position.Absolute;
            panel.style.top = 24;
            panel.style.right = 24;
            panel.style.width = 300;
            panel.style.paddingTop = panel.style.paddingBottom = 14;
            panel.style.paddingLeft = panel.style.paddingRight = 14;
            panel.style.backgroundColor = new Color(.02f, .018f, .014f, .96f);
            panel.style.color = new Color(1, .93f, .8f);
            panel.style.borderLeftWidth = 2;
            panel.style.borderLeftColor = Cyan;
            var title = AddLabel("FLIGHT NAVIGATION");
            title.style.fontSize = 21;
            title.style.unityFontStyleAndWeight = FontStyle.Bold;
            status = AddLabel("");
            selection = AddLabel("Select a body or signal");
            selection.style.color = Amber;
            info = AddLabel("");
            info.style.opacity = 0;
            scan = AddButton("Scan signal", StartScan);
            scanSystem = AddButton("Scan local system", StartSystemScan);
            plot = AddButton("Plot course", Plot);
            engage = AddButton("Engage autopilot", Engage);
            cancel = AddButton("Cancel autopilot  [B]", () => { if (request == null) ship.ReleaseNavigationControl(); else request("navigation-cancel", null); });
            fold = AddButton("Fold here", Fold);
            fold.style.display = DisplayStyle.None;
            holdFold = AddButton("Keep wormhole open", HoldFold);
            holdFold.style.display = DisplayStyle.None;
            AddButton("Focus selection", () => Focus(selected));
            centreOnShip = AddButton("Centre on ship", CentreOnShip);
            AddButton("System overview", () => { overviewSystem = selected < 0 ? -1 : ship.NavigationCatalogue.Nodes[selected].system; Focus(-1); });
            AddButton("Galaxy overview", () => Focus(-3));
            planetPicker = new DropdownField("Planet");
            planetPicker.RegisterValueChangedCallback(_ => SelectPlanetChoice());
            planetPicker.style.display = DisplayStyle.None;
            panel.Add(planetPicker);
            planetView = AddButton("Planet view", () => ViewSelectedPlanet());
            autoLand = AddButton("Auto land", EngageSelectedSite);
            autoLand.style.display = DisplayStyle.None;
            pathsToggle = AddToggle("Orbital paths", showPaths, value => showPaths = value);
            moonsToggle = AddToggle("Moons", showMoons, value => showMoons = value);
            signalsToggle = AddToggle("Unidentified signals", showSignals, value => showSignals = value);
            mapControls = AddLabel(ChartControls);
            AddButton("Close  [Esc]", Close);
            panel.style.display = DisplayStyle.None;
            root.Add(panel);
            announcementText = new Label { pickingMode = PickingMode.Ignore };
            if (lettering != null) announcementText.style.unityFontDefinition = FontDefinition.FromSDFFont(lettering);
            announcementText.style.fontSize = 17;
            announcementText.style.position = Position.Absolute;
            announcementText.style.alignSelf = Align.Center;
            announcementText.style.bottom = 120;
            announcementText.style.color = Cyan;
            announcementText.style.backgroundColor = new Color(.018f, .043f, .06f, .94f);
            announcementText.style.paddingLeft = announcementText.style.paddingRight = 14;
            announcementText.style.paddingTop = announcementText.style.paddingBottom = 8;
            announcementText.style.display = DisplayStyle.None;
            root.Add(announcementText);

            announcement = table.gameObject.AddComponent<AudioSource>();
            announcement.playOnAwake = false;
            announcement.volume = catalogue.Settings.navigationAudioVolume;
            previousPhase = ship.Navigation.phase;
        }

        internal void Reposition()
        {
            table.localRotation = ship.PilotLocalRotation;
            table.localPosition = ship.NavigationTablePosition();
            table.localScale = ship.Assembly != null && ship.Assembly.Grid ? Vector3.one * GridScale : Vector3.one;
        }

        void NewMarker(Mesh mesh)
        {
            var go = new GameObject(mesh == arrow ? "Ship marker" : "Celestial marker");
            go.transform.SetParent(table, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = hologram;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            markers.Add(new Marker { node = -1, renderer = renderer });
        }

        Label AddLabel(string value)
        {
            var label = new Label(value);
            label.style.whiteSpace = WhiteSpace.Normal;
            label.style.marginBottom = 6;
            panel.Add(label);
            return label;
        }

        Button AddButton(string value, Action action)
        {
            var button = new Button(action) { text = value };
            button.style.height = 26;
            button.style.marginTop = button.style.marginBottom = 2;
            button.style.backgroundColor = new Color(.075f, .15f, .19f);
            button.style.borderTopWidth = button.style.borderBottomWidth = button.style.borderLeftWidth = button.style.borderRightWidth = 1;
            var border = new Color(.18f, .39f, .47f);
            button.style.borderLeftColor = button.style.borderRightColor = button.style.borderTopColor = button.style.borderBottomColor = border;
            button.style.color = new Color(.79f, .93f, .98f);
            button.RegisterCallback<PointerEnterEvent>(e => { if (button.enabledInHierarchy) button.style.backgroundColor = new Color(.11f, .25f, .31f); });
            button.RegisterCallback<PointerLeaveEvent>(e => button.style.backgroundColor = new Color(.075f, .15f, .19f));
            panel.Add(button);
            return button;
        }

        Toggle AddToggle(string value, bool initial, Action<bool> changed)
        {
            var toggle = new Toggle(value) { value = initial };
            toggle.RegisterValueChangedCallback(e => { changed(e.newValue); refreshAt = 0; });
            panel.Add(toggle);
            return toggle;
        }

        internal bool Begin()
        {
            if (Open || !ship.CockpitPowered) return false;
            oldLock = Cursor.lockState;
            oldCursor = Cursor.visible;
            fromEye = ship.RenderToLocal(camera.transform.position);
            fromRotation = Quaternion.Inverse(ship.Rotation) * camera.transform.rotation;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            Open = true;
            enteredAt = Time.unscaledTime;
            clicked = -1;
            var mouse = Mouse.current;
            lastPointer = mouse?.position.ReadValue() ?? Vector2.zero;
            leftHeld = mouse?.leftButton.isPressed == true;
            if (ship.Navigation.Active && ship.Navigation.hybrid && globeNode < 0) Focus(-3);
            panel.style.display = DisplayStyle.Flex;
            panel.BringToFront();
            refreshAt = 0;
            return true;
        }

        internal void Close()
        {
            if (!Open) return;
            Open = false;
            closedAt = Time.unscaledTime;
            closingEye = ship.RenderToLocal(camera.transform.position);
            closingRotation = Quaternion.Inverse(ship.Rotation) * camera.transform.rotation;
            dragging = false;
            hovered = -1;
            HideGlobe();
            panel.style.display = DisplayStyle.None;
            Cursor.lockState = oldLock;
            Cursor.visible = oldCursor;
            refreshAt = 0;
        }

        /// <summary>The camera position over the table, in table units. A grid deck is one cell high, so
        /// the eye comes in along its line of sight until it is under the ceiling.</summary>
        internal static Vector3 InsideDeck(Vector3 tableEye, float height, float scale)
        {
            const float Rise = 1.2f;
            var target = new Vector3(0, height, 0);
            float highest = Rise / scale;
            return tableEye.y <= highest ? tableEye : Vector3.Lerp(target, tableEye, (highest - height) / (tableEye.y - height));
        }

        internal bool TickCamera()
        {
            if (!Open)
            {
                float closing = (Time.unscaledTime - closedAt) / .22f;
                if (closing >= 1) return false;
                var eyeLocal = ship.RenderToLocal(camera.transform.position);
                var playerRotation = Quaternion.Inverse(ship.Rotation) * camera.transform.rotation;
                float blend = Mathf.SmoothStep(0, 1, closing);
                ship.PresentNavigationCamera(Vector3.Lerp(closingEye, eyeLocal, blend),
                    Quaternion.Slerp(closingRotation, playerRotation, blend));
                return true;
            }
            if (Keyboard.current?.escapeKey.wasPressedThisFrame == true || !ship.CockpitPowered) { Close(); return false; }
            bool planetViewOpen = globeNode >= 0;
            if (planetViewOpen && !Mathf.Approximately(globeZoom, globeZoomTarget))
            {
                globeZoom *= Mathf.Pow(globeZoomTarget / globeZoom, 1 - Mathf.Exp(-Time.unscaledDeltaTime * 12));
                refreshAt = 0;
            }
            var tableEye = planetViewOpen ? GlobeEyeAtZoom(globeZoom) : TableCameraEye;
            float height = planetViewOpen ? GlobeCentre.y : MapHeight;
            if (ship.Assembly != null && ship.Assembly.Grid) tableEye = InsideDeck(tableEye, height, table.localScale.y);
            var eye = table.localPosition + table.localRotation * Vector3.Scale(table.localScale, tableEye);
            var look = Quaternion.LookRotation(table.localPosition + table.localRotation * Vector3.up * (height * table.localScale.y) - eye, Vector3.up);
            var t = Mathf.SmoothStep(0, 1, (Time.unscaledTime - enteredAt) / .38f);
            ship.PresentNavigationCamera(Vector3.Lerp(fromEye, eye, t), Quaternion.Slerp(fromRotation, look, t));
            HandlePointer();
            return true;
        }

        void HandlePointer()
        {
            var mouse = Mouse.current;
            if (mouse == null) return;
            var current = mouse.position.ReadValue();
            var left = mouse.leftButton;
            bool held = left.isPressed;
            bool pressed = left.wasPressedThisFrame || held && !leftHeld;
            bool released = left.wasReleasedThisFrame || !held && leftHeld;
            leftHeld = held;
            bool overPanel = panel.panel != null && panel.worldBound.Contains(RuntimePanelUtils.ScreenToPanel(panel.panel, new Vector2(current.x, Screen.height - current.y)));
            var delta = current - lastPointer;
            lastPointer = current;
            float wheel = mouse.scroll.ReadValue().y;
            if (globeNode >= 0)
            {
                if (!overPanel && wheel != 0)
                    ZoomGlobe(wheel > 0);
                HandleGlobePointer(current, delta, overPanel, pressed, held, released);
                return;
            }
            if (pressed)
            {
                clicked = overPanel ? -2 : Pick(current);
                startPointer = current;
                dragging = false;
            }
            if (!overPanel)
            {
                if (held && clicked == -1 && (current - startPointer).sqrMagnitude > 36) dragging = true;
                if (mouse.middleButton.isPressed || dragging && held)
                {
                    mapPan = Vector3.ClampMagnitude(mapPan + new Vector3(delta.x, 0, delta.y) * .0035f, 2);
                    refreshAt = 0;
                }
                if (mouse.rightButton.isPressed)
                {
                    mapRotation = Quaternion.Euler(-delta.y * .35f, delta.x * .35f, 0) * mapRotation;
                    refreshAt = 0;
                }
                if (wheel != 0) zoomTarget = Mathf.Clamp(zoomTarget * (wheel > 0 ? 1.3f : 1 / 1.3f), .35f, 35);
                if (released && !dragging && (current - startPointer).sqrMagnitude <= 36 && clicked >= 0)
                {
                    bool doubleClick = selected == clicked && Time.unscaledTime - lastClick < .32f;
                    if (selected != clicked) plan = default;
                    selected = clicked;
                    lastClick = Time.unscaledTime;
                    refreshAt = 0;
                    if (doubleClick && !ViewSelectedPlanet()) Focus(selected);
                }
            }
            if (released) clicked = -1;
            int picked = overPanel ? -1 : Pick(current);
            if (picked != hovered) { hovered = picked; hoverAt = Time.unscaledTime; refreshAt = 0; }
        }

        int Pick(Vector2 point)
        {
            int best = -1;
            float distance = 22 * 22;
            for (int i = 1; i < markers.Count; i++)
            {
                var marker = markers[i];
                if (!marker.renderer.enabled) continue;
                var local = marker.renderer.transform.localPosition;
                if (local.y > Height * reveal) continue;
                // The navigation camera reanchors the origin before the hull is rebased for rendering.
                var shipLocal = table.localPosition + table.localRotation * Vector3.Scale(table.localScale, local);
                var screen = camera.WorldToScreenPoint(ship.LocalToRender(shipLocal));
                float d = ((Vector2)screen - point).sqrMagnitude;
                if (screen.z > 0 && d < distance) { distance = d; best = marker.node; }
            }
            return best;
        }

        internal bool Known(GalaxyModel galaxy, int node) => PlanetNavigationSensors.Known(galaxy, node, survey);

        bool Located(int node) => survey.Contains(ship.NavigationCatalogue.Nodes[node].LocatedKey);

        string Name(GalaxyModel galaxy, int node) => Known(galaxy, node) ? galaxy.Nodes[node].name :
            galaxy.Nodes[node].kind + " signal " + (node + 1).ToString("D3");

        void StartScan()
        {
            if (selected < 0 || scanning >= 0 || scanningSystem >= 0) return;
            request?.Invoke("navigation-scan", ship.NavigationCatalogue.Nodes[selected].stableId);
            scanning = selected;
            scanAt = Time.unscaledTime;
            notice = null;
            refreshAt = 0;
        }

        void StartSystemScan()
        {
            var galaxy = ship.NavigationCatalogue;
            if (scanning >= 0 || scanningSystem >= 0 || !ship.CockpitPowered || InWarp) return;
            int local = galaxy.LocalNavigationSystem(ship.Position.RelativeTo(galaxy.Origin));
            if (local < 0 || PlanetNavigationSensors.SystemSurveyed(galaxy, local, survey)) return;
            request?.Invoke("navigation-system-scan", null);
            scanningSystem = local;
            scanAt = Time.unscaledTime;
            selected = -1;
            plan = default;
            notice = null;
            overviewSystem = -1;
            Focus(-1);
        }

        bool InWarp => ship.CruiseActive || ship.Navigation.phase == NavigationPhase.Warp;

        void Plot()
        {
            var galaxy = ship.NavigationCatalogue;
            if (selected < 0 || galaxy == null) return;
            if (ship.TryPlotNavigation(galaxy.Nodes[selected].stableId, !Known(galaxy, selected), out plan, out notice))
            {
                notice = plan.warpLeg == NavigationWarpLeg.Clearance ? "Clearance hop before destination warp" :
                    plan.hybrid ? "Conventional departure, warp, conventional approach" : "Conventional flight";
                if (plan.hybrid) Focus(-3);
            }
            else plan = default;
            refreshAt = 0;
        }

        void Fold()
        {
            if (ship.Fold.Charging) { if (request != null) request("navigation-fold-release", null); else ship.CancelFold(); }
            else if (selected >= 0)
            {
                string id = ship.NavigationCatalogue.Nodes[selected].stableId;
                if (request != null) request("navigation-fold", id);
                else if (!ship.EngageFold(id, out notice)) { }
                else notice = null;
            }
            refreshAt = 0;
        }

        void HoldFold()
        {
            bool hold = !ship.HoldsFolds;
            if (request != null) request("navigation-fold-hold", hold ? "on" : "off"); else ship.HoldFolds(hold);
            refreshAt = 0;
        }

        /// <summary>Shows a server's refusal, which is otherwise hidden behind the table.</summary>
        internal void Tell(string message) { if (Open) { notice = message; refreshAt = 0; } }

        void Engage()
        {
            if (request != null) { if (plan.destination != null) request("navigation-engage", plan.destination); return; }
            if (plan.destination != null && !ship.EngageNavigation(plan.destination, plan.observation, out notice))
                plan = default;
            refreshAt = 0;
        }

        void Focus(int node)
        {
            globeNode = -1;
            siteDirection = default;
            focus = node;
            zoomTarget = node == -3 || node == -1 ? 1 : node == -2 ? 4 : 6;
            mapPan = Vector3.zero;
            mapRotation = Quaternion.identity;
            refreshAt = 0;
        }

        internal void Tick()
        {
            if (lastFrame == Time.frameCount || !table.gameObject.activeInHierarchy) return;
            lastFrame = Time.frameCount;
            var galaxy = ship.NavigationCatalogue;
            if (galaxy == null) return;
            float now = Time.unscaledTime;
            reveal = Mathf.MoveTowards(reveal, ship.CockpitPowered ? 1 : 0, Time.unscaledDeltaTime * 1.7f);
            zoom = Mathf.Lerp(zoom, zoomTarget, 1 - Mathf.Exp(-Time.unscaledDeltaTime * 9));
            foreach (var fitting in fittings)
                Style(fitting, fitting.name == "Projection surface" ? (ship.HasDressedBridge ? DressedGlass : new Color(.08f, .48f, .7f, .17f)) : Cyan, 0,
                    fitting.name == "Projection surface" ? 1 : 0);
            var state = ship.Navigation;
            if (state.phase != previousPhase)
            {
                previousPhase = state.phase;
                string update = state.phase switch
                {
                    NavigationPhase.Departure => "Autopilot engaged · departing",
                    NavigationPhase.Charging => "Warp drive charging",
                    NavigationPhase.Warp => state.warpLeg switch
                    {
                        NavigationWarpLeg.Clearance => "Warp clearance hop",
                        NavigationWarpLeg.Landing or NavigationWarpLeg.LandingOverhead => "Warping to landing approach",
                        _ => "Warp transit engaged"
                    },
                    NavigationPhase.SurfaceApproach => "Auto land · approaching selected site",
                    NavigationPhase.SurfaceFinal => state.message,
                    NavigationPhase.Approach when state.hybrid && state.warpProgress >= 1 => "Conventional propulsion restored",
                    NavigationPhase.Arrived or NavigationPhase.HoldingObservation or NavigationPhase.Cancelled or NavigationPhase.Faulted => state.message,
                    _ => null
                };
                if (update != null)
                {
                    announcementText.text = update;
                    announcementUntil = now + 4;
                }
                UpdateWarpAudio(state.phase, galaxy.Settings.navigationChargeSeconds);
                if ((state.phase == NavigationPhase.Arrived || state.HoldingObservation) && table.gameObject.activeInHierarchy)
                {
                    ship.AnnounceNavigationArrival(state.message);
                    PlayArrival();
                }
            }
            if (ship.Landed && state.phase == NavigationPhase.Cancelled) announcementUntil = 0;
            announcementText.style.display = now < announcementUntil && ship.NavigationObserverAboard ? DisplayStyle.Flex : DisplayStyle.None;
            if (now < refreshAt) return;
            refreshAt = now + (Open ? .045f : .35f);
            var here = ship.Position.RelativeTo(galaxy.Origin);
            int local = InWarp ? -1 : galaxy.LocalNavigationSystem(here);
            if (local >= 0 && local != lastLocalSystem)
            {
                if (lastLocalSystem >= 0) overviewSystem = -1;
                lastLocalSystem = local;
            }
            int system = focus == -1 && overviewSystem >= 0 ? overviewSystem : local;
            if (Open && globeNode >= 0)
            {
                UpdateGlobe(galaxy);
                foreach (var marker in markers) marker.renderer.enabled = false;
                chartLines.Finish(0);
                UpdateReadouts(galaxy, here, local, now, state);
                return;
            }
            HideGlobe();
            centre = focus >= 0 ? DisplayPosition(galaxy, focus, here) : focus == -3 ? default : focus == -2 || system < 0 ? here : galaxy.Current[galaxy.SystemNodes[system]].position;
            scale = focus >= 0 ? Math.Max(10000, galaxy.Nodes[focus].radius * 30) :
                focus == -3 ? galaxyScale : focus == -2 || system < 0 ? 500000 : Math.Max(100000, galaxy.NavigationSystemExtent(system) * .4);
            scale /= zoom;
            var preview = state.Active ? state : plan;
            int routeBody = ship.FindNavigationNode(preview.destination), originBody = ship.FindNavigationNode(preview.origin);
            bool routeChart = preview.hybrid && routeBody >= 0 && (focus == -3 || focus == -1 && system < 0);
            if (routeChart)
            {
                var start = originBody >= 0 ? galaxy.Current[originBody].position : preview.entry;
                var end = galaxy.Current[routeBody].position;
                centre = (start + end) * .5;
                scale = Math.Max(100000, (end - start).Magnitude * .18) / zoom;
            }
            candidates.Clear();
            for (int i = 0; i < galaxy.Nodes.Length; i++)
            {
                var body = galaxy.Nodes[i];
                if (body.kind == CelestialKind.Barycentre || body.kind == CelestialKind.BlackHole && !body.Visitable || !showMoons && body.kind == CelestialKind.Moon) continue;
                if (focus == -3 && body.kind != CelestialKind.Star && (!routeChart || i != routeBody && i != originBody)
                    || focus == -1 && system >= 0 && body.system != system) continue;
                if (!Known(galaxy, i) && (!showSignals || focus != -3 && !Located(i)
                    && (galaxy.Current[i].position - here).Magnitude > PlanetNavigationSensors.Range(galaxy, i, false))) continue;
                candidates.Add((i, (galaxy.Current[i].position - centre).Magnitude));
            }
            candidates.Sort(CompareDistance);
            var shipMarker = markers[0].renderer;
            shipMarker.enabled = reveal > 0;
            shipMarker.transform.localPosition = Map(here);
            shipMarker.transform.localRotation = mapRotation * ship.Rotation;
            Style(shipMarker, Green, .25f);
            int count = 1;
            int limit = focus == -3 ? GalaxyMarkerLimit : MarkerLimit;
            foreach (var candidate in candidates)
            {
                int node = candidate.node;
                if (count == limit) break;
                var point = Map(DisplayPosition(galaxy, node, here));
                if (Mathf.Abs(point.x) > Width * .5f || Mathf.Abs(point.z) > Width * .5f || point.y < 0 || point.y > Height) continue;
                if (count == markers.Count) NewMarker(sphere);
                var marker = markers[count++];
                marker.node = node;
                marker.renderer.enabled = reveal > 0;
                marker.renderer.transform.localPosition = point;
                bool known = Known(galaxy, node);
                var body = galaxy.Nodes[node];
                bool active = state.Active && state.destination == body.stableId;
                float size = focus == -3 ? .046f : body.kind == CelestialKind.Star || known && body.Anomaly ? .085f :
                    !known ? .045f : .047f + .025f * Mathf.Clamp01((float)(body.radius / 200000));
                marker.renderer.transform.localScale = Vector3.one * (node == hovered ? size * 1.2f : size);
                var tint = node == hovered ? Color.white : active ? Green : node == selected || !known ? Amber : Cyan;
                Style(marker.renderer, tint, active || !known ? .85f : .15f);
            }
            for (int i = count; i < markers.Count; i++) markers[i].renderer.enabled = false;
            UpdatePaths(galaxy, here, state, system, routeChart);
            if (Open || scanning >= 0 || scanningSystem >= 0) UpdateReadouts(galaxy, here, local, now, state);
        }

        static int CompareDistance((int node, double distance) a, (int node, double distance) b) => a.distance.CompareTo(b.distance);

        Double3 DisplayPosition(GalaxyModel galaxy, int node, Double3 here)
        {
            var real = galaxy.Current[node].position;
            if (Known(galaxy, node)) return real;
            var reference = focus == -1 || focus == -3 ? centre : here;
            var delta = real - reference;
            double distance = delta.Magnitude;
            if (distance < 1) return reference;
            double bin = Located(node) ? 1.03 : focus == -3 ? 1.08 : 1.42;
            return reference + delta * (Math.Pow(bin, Math.Round(Math.Log(distance, bin))) / distance);
        }

        Vector3 Map(Double3 point)
        {
            var delta = point - centre;
            double distance = delta.Magnitude;
            if (distance > 0)
                delta *= Math.Log(1 + distance / scale) / distance * .63;
            var projected = mapRotation * delta.Float;
            projected.y = Mathf.Clamp(projected.y * .21f, -.12f, .38f);
            return new Vector3(0, MapHeight, 0) + projected + mapPan;
        }

        void Style(Renderer renderer, Color colour, float pulse, float grid = 0, Vector4 globeProjection = default)
        {
            var t = renderer.transform;
            properties.SetMatrix(TableMatrix, Matrix4x4.TRS(t.localPosition, t.localRotation, t.localScale));
            properties.SetColor(Tint, colour);
            properties.SetVector(Projection, new Vector4(Width * .5f, Height, reveal, 2.3f));
            properties.SetFloat(Pulse, pulse);
            properties.SetFloat(Grid, grid);
            properties.SetVector(GlobeProjection, globeProjection);
            renderer.SetPropertyBlock(properties);
        }

        void UpdatePaths(GalaxyModel galaxy, Double3 here, ShipNavigationState state, int system, bool routeChart)
        {
            var preview = state.Active ? state : plan;
            chartLines.Begin();
            int destination = ship.FindNavigationNode(preview.destination);
            if (destination >= 0)
            {
                if (routeChart || preview.observation)
                {
                    int origin = ship.FindNavigationNode(preview.origin);
                    var start = routeChart && origin >= 0 ? DisplayPosition(galaxy, origin, here) : here;
                    AddTrack(start, DisplayPosition(galaxy, destination, here), preview.hybrid ? Violet : Amber, 5);
                }
                else if (preview.phase == NavigationPhase.Warp)
                    AddTrack(preview.entry, preview.exit, Violet, 5);
                else if (preview.phase == NavigationPhase.Approach || preview.phase == NavigationPhase.Verifying)
                {
                    var centre = galaxy.Current[destination].position;
                    var radial = here - centre;
                    var insertion = centre + radial * (preview.radius / Math.Max(1, radial.Magnitude));
                    AddTrack(here, state.Active ? insertion : preview.exit, state.Active ? Green : Amber, 4);
                }
                else if (preview.phase <= NavigationPhase.Charging)
                {
                    AddTrack(here, preview.entry, state.Active ? Green : Amber, 4);
                    AddTrack(preview.entry, preview.exit, Violet, 5);
                }
                else if (preview.phase == NavigationPhase.SurfaceApproach || preview.phase == NavigationPhase.SurfaceFinal)
                    AddTrack(here, galaxy.Current[destination].position + new Double3(preview.landingDirection) * galaxy.Nodes[destination].radius, Green, 4);
            }

            if (showPaths && reveal > 0)
            {
                if (Open && focus == -1 && system >= 0)
                {
                    // Candidates already respect the active system and the visibility toggles.
                    foreach (var candidate in candidates)
                        if (Known(galaxy, candidate.node))
                            AddOrbit(galaxy, candidate.node);
                }
                else if (selected >= 0 && Known(galaxy, selected) &&
                    (showMoons || galaxy.Nodes[selected].kind != CelestialKind.Moon))
                    AddOrbit(galaxy, selected);
            }

            if (hovered >= 0)
            {
                var p = Map(DisplayPosition(galaxy, hovered, here));
                for (int i = 0; i <= Samples; i++)
                {
                    float a = i * Mathf.PI * 2 / Samples;
                    line[i] = p + new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a)) * .112f;
                }
                AddPolyline(Color.white, 2);
            }
            chartLines.Finish(reveal);
        }

        void AddOrbit(GalaxyModel galaxy, int index)
        {
            var node = galaxy.Nodes[index];
            if (node.parent < 0 || node.semiMajor <= 0) return;
            var parent = galaxy.Current[node.parent].position;
            double minor = node.semiMajor * Math.Sqrt(1 - node.eccentricity * node.eccentricity);
            for (int i = 0; i < Samples; i++)
            {
                double angle = i * Math.PI * 2 / Samples;
                var offset = new Double3(node.semiMajor * (Math.Cos(angle) - node.eccentricity), 0, minor * Math.Sin(angle));
                line[i] = Map(parent + Double3.Rotate(node.plane, offset));
            }
            line[Samples] = line[0];
            AddPolyline(index == selected ? Cyan : OrbitTint, index == selected ? 4 : 3);
        }

        void AddTrack(Double3 start, Double3 end, Color colour, float width)
        {
            for (int i = 0; i <= Samples; i++) line[i] = Map(start + (end - start) * (i / (double)Samples));
            AddPolyline(colour, width);
        }

        void AddPolyline(Color32 colour, float width)
        {
            for (int i = 1; i < line.Length; i++) chartLines.Add(line[i-1], line[i], colour, width);
        }

        void UpdateReadouts(GalaxyModel galaxy, Double3 here, int localSystem, float now, ShipNavigationState state)
        {
            double Distance(int node) => (galaxy.Current[node].position - here).Magnitude;
            if (scanning >= 0)
            {
                double distance = Distance(scanning);
                double range = PlanetNavigationSensors.Range(galaxy, scanning, Located(scanning));
                if (!ship.CockpitPowered || distance > range)
                {
                    notice = "Signal is beyond scan range";
                    scanning = -1;
                }
                else if (now - scanAt >= galaxy.Settings.navigationScanSeconds * (1 + distance / range))
                {
                    bool located = Located(scanning);
                    if (request != null)
                    {
                        notice = null;
                        scanning = -1;
                        return;
                    }
                    var body = galaxy.Nodes[scanning];
                    survey.Add(located ? body.IdentifiedKey : body.LocatedKey);
                    save?.Invoke();
                    notice = located ? "Signal identified" : "Signal located";
                    scanning = -1;
                    plan = default;
                }
            }

            if (scanningSystem >= 0)
            {
                bool surveyed = PlanetNavigationSensors.SystemSurveyed(galaxy, scanningSystem, survey);
                if (request == null && localSystem == scanningSystem && ship.CockpitPowered &&
                    now - scanAt >= galaxy.Settings.navigationScanSeconds &&
                    PlanetNavigationSensors.CompleteSystemScan(galaxy, scanningSystem, here, survey))
                {
                    save?.Invoke();
                    surveyed = true;
                }
                if (surveyed || localSystem != scanningSystem || !ship.CockpitPowered ||
                    now - scanAt > galaxy.Settings.navigationScanSeconds + 5)
                {
                    notice = surveyed ? "System surveyed · planets charted" : "System scan interrupted";
                    scanningSystem = -1;
                }
            }

            string phase = state.phase switch
            {
                NavigationPhase.Idle => "Manual flight",
                NavigationPhase.HoldingObservation => "Holding observation point",
                NavigationPhase.SurfaceApproach => "Site approach",
                NavigationPhase.SurfaceFinal => "Final descent",
                _ => state.phase.ToString()
            };
            string timing = state.EnRoute ? $"\nElapsed {state.elapsed:0}s · ETA ~{Math.Max(0, state.estimate - state.elapsed):0}s" : "";
            if (state.phase == NavigationPhase.Warp) timing += $"\nWarp transit {state.warpProgress:P0}";
            status.text = $"{phase} · {ship.SpeedReadout}{timing}";
            if (scanningSystem >= 0) status.text += "\nScanning local system…";
            else if (localSystem >= 0 && !PlanetNavigationSensors.SystemSurveyed(galaxy, localSystem, survey))
                status.text += "\nLocal system uncharted";
            int destination = ship.FindNavigationNode(state.destination);
            if (destination >= 0)
            {
                double kilometres = Known(galaxy, destination) ? Distance(destination) / 1000 : Math.Round(Distance(destination) / 10000) * 10;
                status.text += $"\n{Name(galaxy, destination)} · {kilometres:N0} km";
            }
            if (!string.IsNullOrEmpty(state.message)) status.text += "\n" + state.message;
            if (state.arrival.Valid && destination >= 0)
            {
                var orbit = ship.MonitorNavigationOrbit(destination);
                if (orbit.Valid && orbit.Bound)
                    status.text += $"\n{(ship.OrbitalVelocityHoldEnabled ? "Orbit hold" : "Passive orbit")} · Periapsis {orbit.Periapsis / 1000:N1} km · Apoapsis {orbit.Apoapsis / 1000:N1} km";
                else status.text += "\nShip has left the arrival orbit";
            }
            selection.text = "Select a body or signal";
            if (selected >= 0)
            {
                selection.text = Describe(galaxy, selected, Distance(selected));
                if (plan.destination != null && !state.EnRoute) selection.text += $"\nPlanned duration ~{plan.estimate:0}s";
                if (scanning == selected) selection.text += "\nScanning signal…";
            }
            if (notice != null) selection.text += "\n" + notice;
            info.style.opacity = hovered >= 0 ? Mathf.Clamp01((now - hoverAt - .28f) / .18f) : 0;
            info.text = hovered >= 0 && hovered != selected ? Describe(galaxy, hovered, Distance(hovered)) : "";
            bool scannerFree = scanning < 0 && scanningSystem < 0 && ship.CockpitPowered && !InWarp;
            scan.SetEnabled(scannerFree && selected >= 0 && !Known(galaxy, selected));
            scanSystem.SetEnabled(scannerFree && localSystem >= 0 && !PlanetNavigationSensors.SystemSurveyed(galaxy, localSystem, survey));
            plot.SetEnabled(selected >= 0 && (Known(galaxy, selected) || Located(selected)) && !state.EnRoute);
            engage.SetEnabled(plan.destination != null && !state.EnRoute);
            cancel.SetEnabled(state.Active);
            var core = ship.FoldCore;
            fold.style.display = core != null && core.Fitted ? DisplayStyle.Flex : DisplayStyle.None;
            holdFold.style.display = fold.style.display;
            holdFold.text = ship.Held.open ? "Close wormhole" : ship.HoldsFolds ? "Keep wormhole open: on" : "Keep wormhole open: off";
            holdFold.SetEnabled(!ship.Fold.open && !(ship.Held.open && ship.HeldClosed));
            fold.text = ship.Fold.Charging ? "Release fold charge" : "Fold here";
            fold.SetEnabled(ship.Fold.Charging || !ship.Fold.Active && selected >= 0 && (Known(galaxy, selected) || Located(selected)) &&
                ship.FoldRefusal(galaxy.Nodes[selected].stableId) == null);
            if (core != null && core.Fitted) status.text += "\nFold core · " + ship.FoldStatus;
            UpdatePlanetControls(galaxy, state, localSystem);
        }

        string Describe(GalaxyModel galaxy, int node, double distance)
        {
            if (!Known(galaxy, node))
                return Name(galaxy, node) + (Located(node) ? $"\nLocated · ~{Math.Round(distance / 10000) * 10:N0} km" : "\nUnidentified · scan to locate");
            var body = galaxy.Nodes[node];
            string type = body.kind == CelestialKind.Star ? body.stellarClass.ToString() : body.Visitable ? "Black hole" : body.Mouth ? "Wormhole" : body.White ? "White hole" : body.kind.ToString();
            string description = $"{body.name} · {type}\n{distance / 1000:N0} km away · radius {body.radius / 1000:N1} km" +
                (body.Mouth ? "\nLeads to " + (Known(galaxy, body.partner) ? galaxy.Nodes[body.partner].name + " · " + galaxy.Nodes[galaxy.Nodes[body.partner].parent].name : "an uncharted system") + $"\nCrossing keeps your speed · no warp inside {body.radius * Wormhole.WarpLimit / 1000:N0} km" :
                body.White ? "\nThrows out what falls into " + (Known(galaxy, body.passage) ? galaxy.Nodes[body.passage].name : "a black hole") + "\nNothing can enter it" :
                body.Visitable ? (body.passage < 0 ? "" : "\nWay through: over either pole, with a fold core\nLeads to " + (Known(galaxy, body.passage) ? galaxy.Nodes[galaxy.Nodes[body.passage].parent].name : "an uncharted system")) + $"\nMass of {BlackHole.SolarMasses(body.radius):N0} Suns · last stable orbit {body.radius * BlackHole.LastOrbit / 1000:N0} km\nNo warp inside {body.radius * BlackHole.WarpLimit / 1000:N0} km" :
                $"\nMass {body.Mass:E2} kg · gravity {body.SurfaceGravity:0.00} m/s²");
            if (body.parent >= 0 && body.meanMotion > 0)
            {
                double speed = (galaxy.Current[node].velocity - galaxy.Current[body.parent].velocity).Magnitude;
                description += $"\nOrbital speed {speed / 1000:N2} km/s · period {2 * Math.PI / body.meanMotion / 60:N0} min";
                if (Known(galaxy, body.parent)) description += $"\nParent {galaxy.Nodes[body.parent].name}";
            }
            return description;
        }

        void UpdateWarpAudio(NavigationPhase phase, float chargeSeconds)
        {
            if (!table.gameObject.activeInHierarchy || announcement.volume <= 0) return;
            announcement.Stop();
            announcement.loop = phase == NavigationPhase.Warp;
            if (phase == NavigationPhase.Warp)
                announcement.clip = warpTone ??= DriveTone("Warp field", 1, true);
            else if (phase == NavigationPhase.Charging)
                announcement.clip = chargeTone ??= DriveTone("Warp charge", Mathf.Clamp(chargeSeconds, .25f, 6), false);
            else return;
            announcement.Play();
        }

        static AudioClip DriveTone(string name, float duration, bool repeating)
        {
            const int rate = 22050;
            var samples = new float[Mathf.RoundToInt(rate * duration)];
            for (int i = 0; i < samples.Length; i++)
            {
                float time = i / (float)rate;
                float envelope = repeating ? .12f : .23f * Mathf.Min(1, time * 9) * Mathf.Min(1, (duration - time) * 9);
                float cycles = repeating ? 58 * time : 75 * time + 19 * time * time;
                samples[i] = (Mathf.Sin(cycles * 2 * Mathf.PI) + .32f * Mathf.Sin(cycles * 6 * Mathf.PI)) * envelope;
            }
            var clip = AudioClip.Create(name, samples.Length, 1, rate, false);
            clip.SetData(samples, 0);
            return clip;
        }

        void PlayArrival()
        {
            if (arrivalTone == null)
            {
                const int rate = 22050;
                var samples = new float[rate];
                for (int i = 0; i < samples.Length; i++)
                {
                    float time = i / (float)rate;
                    float noteTime = time % .25f;
                    float frequency = time < .25f ? 440 : time < .5f ? 554.37f : 659.25f;
                    samples[i] = Mathf.Sin(time * frequency * Mathf.PI * 2) *
                        Mathf.Min(1, noteTime * 55) * Mathf.Exp(-noteTime * 14) * .5f;
                }
                arrivalTone = AudioClip.Create("Navigation arrival", rate, 1, rate, false);
                arrivalTone.SetData(samples, 0);
            }
            announcement.PlayOneShot(arrivalTone);
        }

        public void Dispose()
        {
            Close();
            panel.RemoveFromHierarchy();
            announcementText.RemoveFromHierarchy();
            ArmyLifetime.Destroy(arrivalTone);
            ArmyLifetime.Destroy(warpTone);
            ArmyLifetime.Destroy(chargeTone);
            ArmyLifetime.Destroy(arrow);
            ArmyLifetime.Destroy(hologram);
            CancelGlobeSettlementRequest();
            ArmyLifetime.Destroy(settlementMesh);
            boundGlobeEdits?.Unbind(globeMaterial);
            globeTerrain?.Dispose();
            TerrainSurfaceLibrary.Unbind(globeMaterial);
            ArmyLifetime.Destroy(globeMaterial);
            chartLines.Dispose();
            ArmyLifetime.Destroy(table.gameObject);
            ArmyLifetime.Destroy(tableDisc);
        }
    }
}

