#if UNITY_EDITOR
using System;
using System.Diagnostics;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace MassiveArmy.Planetary
{
    internal static class PlanetNavigationValidation
    {
        public static string Run() => RunScale(1);
        public static string RunScaled() => RunScale(100);
        public static string RunBinaryObservation() => RunScale(100, true);
        public static void RunDepartureBatch()
        {
            UnityEngine.Debug.Log(RunScaled());
            RunSiteLandingBatch();
        }

        public static void RunTableRenderBatch()
        {
            const int size = 384;
            var scene = UnityEditor.SceneManagement.EditorSceneManager.NewPreviewScene();
            var oldTarget = RenderTexture.active;
            var output = new RenderTexture(size,size,24,RenderTextureFormat.ARGBHalf);
            var pixels = new Texture2D(size,size,TextureFormat.RGBA32,false,true);
            var surfaceMaterial = new Material(Resources.Load<Shader>("MassiveArmy/NavigationPlanetPreview"));
            var previewBody = ScriptableObject.CreateInstance<PlanetDefinition>();
            var markerMaterial = new Material(Resources.Load<Shader>("MassiveArmy/NavigationHologram"));
            var settlementMesh = new Mesh();
            var land = new Texture2DArray(4,4,6,TextureFormat.RGBA32,false,true);
            var sea = new Texture2DArray(4,4,6,TextureFormat.RGBA32,false,true);
            try
            {
                ShipNavigationStation.BindGlobeMaterial(surfaceMaterial);
                PlanetDevelopment.BindSurface(surfaceMaterial,previewBody);
                output.Create();
                var cameraObject = new GameObject("Table validation camera");
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(cameraObject,scene);
                var camera = cameraObject.AddComponent<Camera>();
                camera.enabled = false;
                camera.scene = scene;
                camera.targetTexture = output;
                var hd = cameraObject.AddComponent<HDAdditionalCameraData>();
                hd.clearColorMode = HDAdditionalCameraData.ClearColorMode.Color;
                hd.backgroundColorHDR = Color.black;
                var table = new GameObject("Table validation fixture");
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(table,scene);
                table.transform.SetPositionAndRotation(new Vector3(7,3,-11),Quaternion.Euler(4,31,2));
                int CountPixels(Func<Color32,bool> match)
                {
                    RenderPipeline.SubmitRenderRequest(camera,new RenderPipeline.StandardRequest { destination = output });
                    RenderTexture.active = output;
                    pixels.ReadPixels(new Rect(0,0,size,size),0,0);
                    int count = 0;
                    foreach (var pixel in pixels.GetPixels32()) if (match(pixel)) count++;
                    return count;
                }
                using (var lines = new NavigationTableLines(table.transform,1.3f,1.65f))
                {
                    lines.Begin();
                    lines.Add(new Vector3(-1,.25f,-.3f),new Vector3(1,.25f,-.3f),new Color(1,.12f,.7f),5);
                    var centre = new Vector3(0,.25f,.35f);
                    for (int i=0;i<48;i++)
                    {
                        Vector3 Point(int index)
                        {
                            float angle = index * Mathf.PI * 2 / 48;
                            return centre + new Vector3(Mathf.Cos(angle),0,Mathf.Sin(angle)) * .48f;
                        }
                        lines.Add(Point(i),Point(i+1),new Color(.05f,.85f,1),3);
                    }
                    lines.Finish(1);
                    foreach (float eyeHeight in new[] { 2.75f, .82f })
                    {
                        camera.transform.position = table.transform.TransformPoint(new Vector3(0,eyeHeight,-3.2f));
                        camera.transform.LookAt(table.transform.TransformPoint(Vector3.up * .24f));
                        int traces = CountPixels(c => c.r > 95 && c.b > 70 && c.r > c.g * 2);
                        int rings = CountPixels(c => c.b > 95 && c.g > 70 && c.g > c.r * 2);
                        Check(traces > 80 && rings > 80,$"Table lines missing at camera height {eyeHeight}: {traces} route pixels, {rings} orbit pixels");
                        UnityEngine.Debug.Log($"Navigation table at camera height {eyeHeight}: {traces} route pixels, {rings} ring pixels.");
                    }
                }

                var paint = new Color[16];
                void Fill(Texture2DArray texture,float height)
                {
                    Array.Fill(paint,new Color(0,0,0,height));
                    for (int face=0;face<6;face++) texture.SetPixels(paint,face);
                    texture.Apply();
                }
                Fill(land,1);
                Fill(sea,0);
                var globe = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                globe.transform.SetParent(table.transform,false);
                globe.transform.localPosition = Vector3.up * .66f;
                globe.transform.localScale = Vector3.one * 1.12f;
                globe.GetComponent<MeshRenderer>().sharedMaterial = surfaceMaterial;
                camera.transform.position = table.transform.TransformPoint(new Vector3(0,2.75f,-3.2f));
                camera.transform.LookAt(globe.transform.position);
                var globeProperties = new MaterialPropertyBlock();
                globeProperties.SetFloat("_PlanetRadius",120000);
                globeProperties.SetFloat("_PlanetHeight",1000);
                globeProperties.SetFloat("_PlanetOcean",.5f);
                var display = globe.GetComponent<MeshRenderer>();
                globeProperties.SetTexture("_PreviewSurface",land);
                display.SetPropertyBlock(globeProperties);
                int colouredLand = CountPixels(c => c.r > 60 && (c.r > c.b * 1.15f || c.g > c.b * 1.15f));
                var landCentre = pixels.GetPixel(size/2,size/2);
                globeProperties.SetTexture("_PreviewSurface",sea);
                display.SetPropertyBlock(globeProperties);
                int blueOcean = CountPixels(c => c.b > 25 && c.b > c.r + 10 && c.b >= c.g);
                var seaCentre = pixels.GetPixel(size/2,size/2);
                int staleLand = CountPixels(c => c.r > 60 && (c.r > c.b * 1.15f || c.g > c.b * 1.15f));
                Check(colouredLand > 100 && blueOcean > 100 && staleLand < colouredLand * .1f,
                    $"Globe did not switch surface materials: {colouredLand} land, {blueOcean} ocean, {staleLand} stale land pixels. Centre: {landCentre} to {seaCentre}");

                var markers = new GameObject("Navigation settlement marker fixture");
                markers.transform.SetParent(table.transform,false);
                markers.transform.localPosition = globe.transform.localPosition;
                markers.AddComponent<MeshFilter>().sharedMesh = settlementMesh;
                markers.AddComponent<MeshRenderer>().sharedMaterial = markerMaterial;
                markerMaterial.SetMatrix("_ObjectToTable",Matrix4x4.Translate(markers.transform.localPosition));
                markerMaterial.SetVector("_Projection",new Vector4(1.3f,1.65f,1,2.3f));
                markerMaterial.SetColor("_Tint",new Color(1,.58f,.12f,1));
                markerMaterial.SetColor("_Secondary",new Color(1,.58f,.12f,1));
                var facing = table.transform.InverseTransformDirection(camera.transform.position - globe.transform.position).normalized;
                var site = new SurvivalSettlementSite { Direction = facing, IsCapital = true };
                ShipNavigationStation.WriteSettlementMesh(settlementMesh,new[] { site });
                int visible = CountPixels(c => c.r > 45 && c.r > c.b * 1.15f);
                site.Direction = -facing;
                settlementMesh.Clear();
                ShipNavigationStation.WriteSettlementMesh(settlementMesh,new[] { site });
                int hidden = CountPixels(c => c.r > 45 && c.r > c.b * 1.15f);
                Check(visible > 0 && hidden == 0,$"Settlement marker depth failed: {visible} front pixels, {hidden} rear pixels");
                UnityEngine.Debug.Log($"Navigation table render passed. Globe changed from {colouredLand} land pixels to {blueOcean} ocean pixels. Settlement marker: {visible} front pixels, {hidden} rear pixels.");

                var rotation = Quaternion.Euler(15,35,-20);
                var radial = (facing + Vector3.right * .22f).normalized;
                var target = globe.transform.position + table.transform.TransformDirection(radial * .56f);
                var expected = Quaternion.Inverse(rotation) * radial;
                float previousRadius = 0;
                foreach (float zoom in new[] { .85f, 1f, 2.6f })
                {
                    camera.transform.position = table.transform.TransformPoint(ShipNavigationStation.GlobeEyeAtZoom(zoom));
                    camera.transform.LookAt(globe.transform.position);
                    var screen = camera.WorldToScreenPoint(target);
                    var ray = camera.ScreenPointToRay(screen);
                    var origin = table.transform.InverseTransformDirection(ray.origin - globe.transform.position);
                    var forward = table.transform.InverseTransformDirection(ray.direction);
                    Check(ShipNavigationStation.TryPickGlobeSurface(origin,forward,rotation,out var picked) &&
                        Vector3.Distance(picked,expected) < .0001f, $"Globe landing point drifted at zoom {zoom}");
                    float radius = Vector2.Distance(screen,camera.WorldToScreenPoint(globe.transform.position));
                    Check(radius > previousRadius,$"Globe failed to enlarge at zoom {zoom}");
                    previousRadius = radius;
                }
                UnityEngine.Debug.Log("Globe zoom passed at minimum, default and maximum magnification.");

                const float radiusMetres = 12000000, localScale = 1024;
                var nearbySite = Quaternion.AngleAxis(2000 / radiusMetres * Mathf.Rad2Deg,
                    Vector3.Cross(facing,Vector3.right).normalized) * facing;
                var displayed = ShipNavigationStation.MapGlobeDirection(nearbySite,facing,localScale);
                var nearbyScreen = camera.WorldToScreenPoint(globe.transform.position + table.transform.TransformDirection(displayed * .56f));
                var nearbyRay = camera.ScreenPointToRay(nearbyScreen);
                Check(ShipNavigationStation.TryPickGlobeSurface(
                    table.transform.InverseTransformDirection(nearbyRay.origin - globe.transform.position),
                    table.transform.InverseTransformDirection(nearbyRay.direction),Quaternion.identity,out var nearbyPicked,localScale),
                    "A site two kilometres from the settlement stays visible in regional view");
                float missedBy = CubeSphere.ArcDistance(nearbySite,nearbyPicked,radiusMetres);
                Check(missedBy < 5, $"Regional landing picker drifted by {missedBy:F2} m");

                // A close-up must use the actual height function even when the cached face is ocean.
                globeProperties.SetVector("_GlobeProjection",new Vector4(facing.x,facing.y,facing.z,localScale));
                globeProperties.SetFloat("_PlanetRadius",radiusMetres);
                globeProperties.SetFloat("_PlanetHeight",0);
                globeProperties.SetFloat("_PlanetOcean",-1);
                display.SetPropertyBlock(globeProperties);
                int regionalLand = CountPixels(c => c.r > 60 && (c.r > c.b * 1.15f || c.g > c.b * 1.15f));
                Check(regionalLand > 100,$"Regional terrain did not switch to the full height function ({regionalLand} land pixels)");
                UnityEngine.Debug.Log($"Regional globe zoom passed. A site 2 km from a settlement was picked within {missedBy:F2} m.");
            }
            finally
            {
                RenderTexture.active = oldTarget;
                UnityEditor.SceneManagement.EditorSceneManager.ClosePreviewScene(scene);
                UnityEngine.Object.DestroyImmediate(land);
                UnityEngine.Object.DestroyImmediate(sea);
                TerrainSurfaceLibrary.Unbind(surfaceMaterial);
                UnityEngine.Object.DestroyImmediate(surfaceMaterial);
                UnityEngine.Object.DestroyImmediate(previewBody);
                UnityEngine.Object.DestroyImmediate(markerMaterial);
                UnityEngine.Object.DestroyImmediate(settlementMesh);
                UnityEngine.Object.DestroyImmediate(pixels);
                UnityEngine.Object.DestroyImmediate(output);
            }
        }

        public static void RunSiteLandingBatch()
        {
            RunSiteLanding(1, false);
            RunSiteLanding(100, true);
            UnityEngine.Debug.Log("Navigation site landing passed: steady warp heading, early landing leveling, dry touchdown, obstruction abort and ocean hover.");
        }

        static void RunSiteLanding(float scale, bool ocean)
        {
            var settings = ScriptableObject.CreateInstance<GalaxyDefinition>();
            settings.starSystems = 2;
            settings.planetsPerSystem = 1;
            var authored = ScriptableObject.CreateInstance<PlanetSystemDefinition>();
            authored.galaxy = settings;
            var system = authored.CreateScaledCopy(scale);
            var home = ScriptableObject.CreateInstance<PlanetDefinition>();
            home.radius = 120000 * scale;
            home.gravitationalParameter = 9.81 * home.radius * home.radius;
            home.terrainHeight = 0;
            home.stampTerrain = false;
            home.oceanHeight = ocean ? 20 : -20;
            var galaxy = new GalaxyModel(system.galaxy, system, home, out var bodies);
            bool clear = true;
            using var ship = new PlanetSpacecraft(home, null, (from, to, rotation) => clear, galaxy, bodies);
            try
            {
                string id = galaxy.Nodes[galaxy.NodeFor(home)].stableId;
                var target = Vector3.up;
                var from = new Double3(new Vector3(300, home.radius, 150).normalized);
                var source = from * ((home.radius + (ocean ? 350.0 : 8.4)) / from.Magnitude);
                var forward = Vector3.ProjectOnPlane(Vector3.forward, from.Float).normalized;
                var initial = new PlanetShipSimulationSnapshot
                {
                    pose = new SpacePose { position = source, rotation = Quaternion.LookRotation(forward, ocean ? -from.Float : from.Float) },
                    assist = true, gear = true, landed = !ocean
                };
                void Complete(bool obstruct)
                {
                    clear = true;
                    ship.RestoreSimulation(initial);
                    Check(ship.EngageSiteLanding(id, target, out var reason), reason);
                    if(initial.landed)Check(ship.AutoFlightActive && !ship.Landed && ship.CaptureSimulation().autoTakeoff,
                        "Choosing a landing site from a parked ship must immediately start automatic takeoff");
                    bool reloaded = false;
                    for (int i = 0; i < 8000 && ship.Navigation.Active; i++)
                    {
                        double end = galaxy.Time + .05;
                        galaxy.Publish(end,bodies);
                        ship.StepSimulation(.05f,default,default,false,false,false,false,false,endTime:end);
                        if (!reloaded && ship.Navigation.phase == NavigationPhase.SurfaceFinal)
                        {
                            Check(Vector3.Dot(ship.Pose.rotation * Vector3.up, ship.Pose.position.Float.normalized) >= .97f,
                                "Final descent must start with the belly facing the planet");
                            var snapshot = JsonUtility.FromJson<PlanetShipSimulationSnapshot>(JsonUtility.ToJson(ship.CaptureSimulation()));
                            Check(snapshot.navigation.landingDirection == target && snapshot.navigation.surfaceWater == ocean && snapshot.autoFlight,
                                "Landing site and final descent must survive save/restore");
                            ship.RestoreSimulation(snapshot);
                            clear = !obstruct;
                            reloaded = true;
                        }
                    }
                    Check(reloaded, $"Final approach not reached: {ship.Navigation.phase}, {ship.Navigation.message}, {ship.Pose.position.Float}");
                    if (obstruct)
                    {
                        Check(ship.Navigation.phase == NavigationPhase.Faulted && !ship.Landed && ship.FlightAssistEnabled,
                            "An obstructed final approach must abort and stabilize");
                        return;
                    }
                    Check(ship.Navigation.phase == NavigationPhase.Arrived && ship.Landed != ocean && ship.FlightAssistEnabled,
                        $"Unexpected landing result: {ship.Navigation.phase}, {ship.Navigation.message}");
                    var position = ship.Pose.position;
                    Check(Math.Sqrt(position.x * position.x + position.z * position.z) < 1, "Arrival missed the selected site");
                    if (ocean)
                    {
                        double clearance = ship.GroundClearance;
                        for (int i = 0; i < 120; i++) ship.Integrate(.05f, default, default);
                        Check(clearance >= 60 && Math.Abs(clearance - ship.GroundClearance) < .1 && !ship.Landed,
                            "Pilot assist did not hold altitude above the ocean");
                    }
                }

                ship.RestoreSimulation(initial);
                Check(!ship.EngageSiteLanding(id, new Vector3(float.NaN,0,0), out _),
                    "Auto land must reject a nonfinite site");
                Complete(false);
                if (ocean) foreach (bool farSide in new[] { false, true })
                {
                    var shortcut = initial;
                    var direction = farSide ? Vector3.down : new Vector3(.012f, 1, 0).normalized;
                    shortcut.pose.position = new Double3(direction) * (home.radius + 30000);
                    shortcut.pose.rotation = Quaternion.LookRotation(Vector3.forward, -direction);
                    ship.RestoreSimulation(shortcut);
                    Check(ship.EngageSiteLanding(id, target, out var reason), reason);
                    bool usedLandingWarp = false, usedOverhead = false;
                    var warpRotation = Quaternion.identity;
                    for (int i = 0; i < 6000 && ship.Navigation.Active; i++)
                    {
                        double end = galaxy.Time + .05;
                        galaxy.Publish(end, bodies);
                        ship.StepSimulation(.05f,default,default,false,false,false,false,false,endTime:end);
                        if (ship.Navigation.phase == NavigationPhase.Warp)
                        {
                            var leg = ship.Navigation;
                            if (leg.warpProgress == 0)
                            {
                                warpRotation = ship.Pose.rotation;
                                var aim = (leg.warpExitOffset - leg.warpEntryOffset).Float.normalized;
                                Check(Vector3.Dot(warpRotation * Vector3.forward, aim) > .99f && leg.smoothWarp && leg.warpDuration >= 3,
                                    "Landing jumps launch facing down the corridor with the eased travel profile");
                            }
                            else Check(Quaternion.Angle(warpRotation, ship.Pose.rotation) < .08f,
                                "Landing jumps must hold their launch attitude through transit");
                        }
                        usedLandingWarp |= ship.Navigation.phase == NavigationPhase.Warp && ship.Navigation.warpLeg == NavigationWarpLeg.Landing;
                        usedOverhead |= ship.Navigation.phase == NavigationPhase.Warp && ship.Navigation.warpLeg == NavigationWarpLeg.LandingOverhead;
                    }
                    Check(usedLandingWarp && usedOverhead == farSide && ship.Navigation.phase == NavigationPhase.Arrived && !ship.Landed &&
                        Math.Sqrt(ship.Pose.position.x * ship.Pose.position.x + ship.Pose.position.z * ship.Pose.position.z) < 1,
                        $"Local approach (far side={farSide}, landing warp={usedLandingWarp}, overhead={usedOverhead}) ended in {ship.Navigation.phase}: {ship.Navigation.message}");
                }
                if (!ocean)
                {
                    Complete(true);
                    clear = true;
                    CheckWarpSiteLanding(ship, galaxy, bodies);
                }
            }
            finally
            {
                foreach (var body in bodies) UnityEngine.Object.DestroyImmediate(body);
                UnityEngine.Object.DestroyImmediate(system.galaxy);
                UnityEngine.Object.DestroyImmediate(system);
                UnityEngine.Object.DestroyImmediate(authored);
                UnityEngine.Object.DestroyImmediate(settings);
            }
        }

        static void CheckWarpSiteLanding(PlanetSpacecraft departingShip, GalaxyModel galaxy, PlanetDefinition[] bodies)
        {
            const float dt = .05f;
            var home = bodies[0];
            var destination = bodies[1];
            destination.stampTerrain = false;
            destination.terrainHeight = 0;
            destination.oceanHeight = -20;
            int from = galaxy.NodeFor(home), to = galaxy.NodeFor(destination);
            galaxy.Publish(0,bodies);
            var parked = new PlanetShipSimulationSnapshot {
                pose = new SpacePose { position = new Double3(0,home.radius+8.4,0), rotation = Quaternion.identity },
                landed = true, gear = true, assist = true
            };
            departingShip.RestoreSimulation(parked);
            Check(departingShip.EngageNavigation(galaxy.Nodes[from].stableId,false,out var launchReason),launchReason);
            Check(departingShip.CaptureSimulation().autoTakeoff && departingShip.AutoFlightActive && departingShip.Navigation.Active,
                "A parked ship must automatically launch when its orbital course is engaged");
            departingShip.RestoreSimulation(new PlanetShipSimulationSnapshot
            {
                pose = new SpacePose
                {
                    position = new Double3(0,home.radius + home.atmosphereHeight + 35000,0),
                    linearVelocity = new Double3(400,-30,120),
                    rotation = Quaternion.identity
                }
            });

            Check(departingShip.IsLocalOrbitReference(from) && !departingShip.IsLocalOrbitReference(to),
                "The globe must show the ship reference only on its departure planet");
            var targetDirection = (galaxy.Current[from].position + departingShip.Pose.position - galaxy.Current[to].position).Float.normalized;
            Check(departingShip.EngageSiteLanding(galaxy.Nodes[to].stableId,targetDirection,out var reason),reason);
            Check(departingShip.Navigation.hybrid,"Expected a warp leg in the site landing plan");
            bool warped = false;
            void Step(PlanetSpacecraft ship)
            {
                galaxy.Publish(galaxy.Time+dt,bodies);
                ship.StepSimulation(dt,default,default,false,false,false,false,false,endTime:galaxy.Time);
            }
            while (departingShip.Navigation.Active && galaxy.Time < 1800)
            {
                Step(departingShip);
                var state = departingShip.Navigation;
                warped |= state.phase == NavigationPhase.Warp;
                var relative = galaxy.Current[from].position + departingShip.Pose.position - galaxy.Current[to].position;
                if (warped && state.phase == NavigationPhase.Approach && relative.Magnitude < state.radius * 1.6) break;
            }
            Check(warped && departingShip.Navigation.phase == NavigationPhase.Approach,
                $"Warp leg ended in {departingShip.Navigation.phase}: {departingShip.Navigation.message}");
            var towardPlanet = (galaxy.Current[to].position - galaxy.Current[from].position - departingShip.Pose.position).Float.normalized;
            Check(Vector3.Dot(departingShip.Pose.rotation * Vector3.forward, towardPlanet) > .99f,
                "The destination must still be ahead as the interplanetary jump ends");

            var transferred = JsonUtility.FromJson<PlanetShipSimulationSnapshot>(JsonUtility.ToJson(departingShip.CaptureSimulation()));
            transferred.pose.position += galaxy.Current[from].position - galaxy.Current[to].position;
            transferred.pose.linearVelocity += galaxy.Current[from].velocity - galaxy.Current[to].velocity;
            using var arrivingShip = new PlanetSpacecraft(destination,null,(a,b,rotation)=>true,galaxy,bodies);
            arrivingShip.RestoreSimulation(transferred);
            Check(arrivingShip.IsLocalOrbitReference(to) && !arrivingShip.IsLocalOrbitReference(from),
                "The globe ship reference must move to the arrival planet");
            double limit = galaxy.Time + 1500;
            while (arrivingShip.Navigation.Active && galaxy.Time < limit)
            {
                Step(arrivingShip);
                if (arrivingShip.Navigation.phase == NavigationPhase.SurfaceFinal)
                    Check(Vector3.Dot(arrivingShip.Pose.rotation * Vector3.up, arrivingShip.Pose.position.Float.normalized) >= .97f,
                        "The ship must level before touchdown after an interplanetary jump");
            }
            var relativeSite = arrivingShip.Pose.position - new Double3(targetDirection) * (destination.radius+8.3);
            Check(arrivingShip.Navigation.phase == NavigationPhase.Arrived && arrivingShip.Landed && relativeSite.Magnitude < 1,
                $"Warp landing ended in {arrivingShip.Navigation.phase}: {arrivingShip.Navigation.message}. Distance from selected site {relativeSite.Magnitude:F1} m");
        }

        static string RunScale(float scale, bool binaryObservationOnly = false)
        {
            var settings = ScriptableObject.CreateInstance<GalaxyDefinition>();
            settings.starSystems = 3;
            settings.planetsPerSystem = 3;
            settings.binaryFraction = binaryObservationOnly ? 1 : 0;
            var authored = ScriptableObject.CreateInstance<PlanetSystemDefinition>();
            authored.galaxy = settings;
            var system = authored.CreateScaledCopy(scale);
            var home = ScriptableObject.CreateInstance<PlanetDefinition>();
            double timeScale = Math.Sqrt(scale);
            home.radius = 120000 * scale;
            home.gravitationalParameter = 9.81 * home.radius * home.radius;
            var galaxy = new GalaxyModel(system.galaxy, system, home, out var bodies);
            int reference = galaxy.NodeFor(home);
            bool allowWarpPath = true;
            using var ship = new PlanetSpacecraft(home, null, (from, to, rotation) => allowWarpPath, galaxy, bodies);
            var stopwatch = Stopwatch.StartNew();
            try
            {
                SetOrigin();
                int starNode = Array.FindIndex(galaxy.Nodes, node => node.kind == CelestialKind.Star && node.system == 1);
                string star = galaxy.Nodes[starNode].stableId;
                if (binaryObservationOnly)
                    return CheckObservationHold(starNode);
                string homeId = galaxy.Nodes[reference].stableId;
                Check(ship.TryPlotNavigation(homeId, false, out var local, out var reason) && !local.hybrid, reason ?? "Local route should use conventional flight");
                Check(ship.Navigation.phase == NavigationPhase.Idle, "Plotting took flight control");
                Check(ship.EngageNavigation(homeId, false, out reason), reason);
                Finish(600);
                var orbit = ship.Navigation.arrival;
                Check(orbit.Valid && orbit.Bound && orbit.Eccentricity <= .025 && !ship.FlightAssistEnabled && ship.OrbitalVelocityHoldEnabled,
                    "Planetary arrival must verify a bound orbit and enable orbit hold");
                var position = ship.Pose.position;
                var velocity = ship.Pose.linearVelocity;
                for (double coast = 0; coast < orbit.Period * 3; coast += 2)
                    galaxy.Integrate(ref position, ref velocity, reference, galaxy.Time + coast, 2, default);
                var coastOrbit = PlanetOrbit.Calculate(position, velocity, home.gravitationalParameter);
                Check(coastOrbit.Bound && coastOrbit.Periapsis > home.radius + home.atmosphereHeight, "Three unpowered periods remained clear of atmosphere");
                int localMs = (int)stopwatch.ElapsedMilliseconds;
                var idle = Measure(false);
                var guided = Measure(true);

                SetOrigin();
                string target = null;
                foreach (int index in galaxy.PlanetNodes)
                {
                    if (galaxy.Nodes[index].system == 0) continue;
                    string id = galaxy.Nodes[index].stableId;
                    if (ship.TryPlotNavigation(id, false, out var plan, out _) && plan.hybrid) { target = id; break; }
                }
                Check(target != null, "No interstellar route available");
                CheckDepartureClearance(target);
                SetOrigin();
                Check(ship.EngageNavigation(target, false, out reason), reason);
                bool checkpoint = false;
                double highestConventionalSpeed = 0;
                int frames = Finish(1200, () =>
                {
                    highestConventionalSpeed = Math.Max(highestConventionalSpeed, ship.Pose.linearVelocity.Magnitude);
                    if (ship.Navigation.phase == NavigationPhase.Warp && ship.Navigation.warpProgress == 0)
                        Check(PlanetFlightInstrumentMath.Bank(ship.Pose.rotation, ship.Pose.position.Float.normalized, out float bank)
                            && Mathf.Abs(bank) < 6, "Warp must launch with the ship level to the departure planet");
                    if (checkpoint || ship.Navigation.phase != NavigationPhase.Warp || ship.Navigation.warpProgress < .4) return;
                    var serialized = JsonUtility.ToJson(ship.CaptureSimulation());
                    var restored = JsonUtility.FromJson<PlanetShipSimulationSnapshot>(serialized);
                    Check(restored.navigation.phase == NavigationPhase.Warp && restored.navigation.warpProgress > .4, "Warp checkpoint lost progress");
                    ship.RestoreSimulation(restored);
                    checkpoint = true;
                });
                Check(checkpoint && highestConventionalSpeed < 100000 * timeScale, "Warp did not preserve conventional velocity");
                Check(ship.Navigation.arrival.Bound && ship.OrbitalVelocityHoldEnabled, "Interstellar planetary arrival did not enable orbit hold");

                SetOrigin();
                int behindTarget = ship.FindNavigationNode(target);
                var toward = galaxy.Current[behindTarget].position - galaxy.Current[reference].position;
                toward *= 1 / toward.Magnitude;
                var side = Double3.Cross(toward, new Double3(0, 1, 0));
                side *= 1 / side.Magnitude;
                var behind = ship.CaptureSimulation();
                double departureRadius = behind.pose.position.Magnitude;
                behind.pose.position = (toward * -.98 + side * Math.Sqrt(1 - .98 * .98)) * departureRadius;
                behind.pose.linearVelocity = default;
                ship.RestoreSimulation(behind);
                Check(ship.EngageNavigation(target, false, out reason) && ship.Navigation.warpLeg == NavigationWarpLeg.Clearance,
                    reason ?? "A destination behind the departure planet must plot a clearance hop");
                bool clearanceWarp = false, destinationWarp = false, restoredHop = false;
                Finish(3600, () =>
                {
                    var state = ship.Navigation;
                    if (state.phase != NavigationPhase.Warp) return;
                    clearanceWarp |= state.warpLeg == NavigationWarpLeg.Clearance;
                    destinationWarp |= state.warpLeg == NavigationWarpLeg.Destination;
                    if (restoredHop || state.warpLeg != NavigationWarpLeg.Clearance || state.warpProgress < .3) return;
                    var saved = JsonUtility.FromJson<PlanetShipSimulationSnapshot>(JsonUtility.ToJson(ship.CaptureSimulation()));
                    Check(saved.navigation.warpLeg == NavigationWarpLeg.Clearance && saved.navigation.clearanceBody != null,
                        "The clearance hop lost its continuation after saving");
                    ship.RestoreSimulation(saved);
                    restoredHop = true;
                });
                Check(clearanceWarp && destinationWarp && restoredHop && ship.OrbitalVelocityHoldEnabled,
                    $"The two-hop route did not complete orbital handoff: {ship.Navigation.message}");
                MeasureBlockedDeparture(behind, target, false);
                MeasureBlockedDeparture(behind, target, true);
                if (scale == 100) CheckAtmosphericDeparture(behind, target);

                SetOrigin();
                var parked = ship.CaptureSimulation();
                parked.pose.position = new Double3(Vector3.up) * (home.radius + Math.Max(
                    new PlanetSurface(home).SampleHeight(Vector3.up),home.oceanHeight) + 8.4);
                parked.pose.linearVelocity = default;
                parked.pose.rotation = Quaternion.identity;
                parked.landed = parked.gear = true;
                ship.RestoreSimulation(parked);
                Check(ship.EngageNavigation(star, false, out reason), reason);
                Check(ship.AutoFlightActive && ship.GearDeployed, "Engaging star autopilot on the ground must start a gear-down takeoff");
                for (int i = 0; i < 100 && ship.AutoFlightActive; i++)
                {
                    galaxy.Publish(galaxy.Time + .05,bodies);
                    ship.StepSimulation(.05f,default,default,false,false,false,false,false,endTime:galaxy.Time);
                }
                Check(!ship.Landed && !ship.AutoFlightActive && !ship.GearDeployed && ship.Navigation.Active,
                    $"Autopilot failed to resume after takeoff: {ship.Navigation.message}");
                Finish(1600);
                Check(ship.Navigation.arrival.Bound, "Single-star arrival did not establish orbit");

                SetOrigin();
                Check(ship.EngageNavigation(target, true, out reason), reason);
                Finish(1200);
                Check(ship.Navigation.arrival.Bound && ship.OrbitalVelocityHoldEnabled && ship.Navigation.message == "Observation orbit established",
                    "A located planet must enter a holding orbit at observation distance");
                int observationTarget = ship.FindNavigationNode(target);
                CheckObservationAttitude();
                var checkpointJson = JsonUtility.ToJson(ship.CaptureSimulation());
                ship.ToggleRotationLock();
                Check(!ship.RotationLocked && ship.OrbitalVelocityHoldEnabled, "L must release attitude without releasing the orbit");
                ship.RestoreSimulation(JsonUtility.FromJson<PlanetShipSimulationSnapshot>(checkpointJson));
                for (int step = 0; step < 240; step++)
                {
                    galaxy.Publish(galaxy.Time + .05, bodies);
                    ship.Integrate(.05f, Vector3.zero, Vector3.one, simulationEndTime:galaxy.Time);
                    CheckObservationAttitude();
                }

                void CheckObservationAttitude()
                {
                    var radial = ship.Pose.position + (galaxy.Current[reference].position - galaxy.Current[observationTarget].position);
                    Check(ship.RotationLocked && Vector3.Dot(ship.Pose.rotation * Vector3.forward, -radial.Float.normalized) > .99999f,
                        "The ship must face the destination planet throughout observation orbit, including before the reference frame changes");
                }

                SetOrigin();
                Check(ship.EngageNavigation(target, false, out reason), reason);
                allowWarpPath = false;
                while (ship.Navigation.Active && galaxy.Time < 1200 * timeScale)
                {
                    galaxy.Publish(galaxy.Time + .05, bodies);
                    ship.Integrate(.05f, Vector3.zero, Vector3.zero, simulationEndTime:galaxy.Time);
                }
                Check(ship.Navigation.phase == NavigationPhase.Faulted && ship.Navigation.warpProgress == 0,
                    "Warp obstruction must stop transit before crossing a protected path");
                allowWarpPath = true;

                SetOrigin();
                Check(ship.EngageNavigation(homeId, false, out reason), reason);
                ship.StepSimulation(.05f, Vector3.forward, Vector3.one, false, true, true, true, true,
                    cruise: true, matchOrbit: true, toggleLock: true, toggleOrbit: true, endTime: .05);
                Check(ship.Navigation.Active && !ship.FlightAssistEnabled && !ship.GearDeployed,
                    "Ordinary cockpit input interrupted autopilot ownership");
                ship.StepSimulation(.05f, Vector3.zero, Vector3.zero, true, false, false, false, false, endTime: .1);
                Check(ship.Navigation.phase == NavigationPhase.Cancelled && ship.FlightAssistEnabled,
                    "Explicit takeover failed to release control with clearance assistance on an unsafe trajectory");
                return $"Navigation passed. Local plus three-period coast {localMs} ms. Interstellar {frames} steps. Peak physical speed {highestConventionalSpeed:F0} m/s. Behind-planet departure, automatic orbit hold, low-orbit departure heading and roll, boundary stop, star orbit, warp checkpoint, obstruction and manual override passed." +
                    $"\n{CheckObservationHold(starNode)}" +
                    $"\nIsolated 800-step fixture: idle {idle.steps:F0} steps/s ({idle.bytes} managed bytes), guided {guided.steps:F0} steps/s ({guided.bytes} managed bytes). Raw ship physics JSON {idle.wire} vs {guided.wire} bytes.";
            }
            finally
            {
                foreach (var body in bodies) UnityEngine.Object.DestroyImmediate(body);
                UnityEngine.Object.DestroyImmediate(system.galaxy);
                UnityEngine.Object.DestroyImmediate(system);
                UnityEngine.Object.DestroyImmediate(authored);
                UnityEngine.Object.DestroyImmediate(settings);
            }

            void SetOrigin()
            {
                galaxy.Publish(0, bodies);
                ship.RestoreSimulation(new PlanetShipSimulationSnapshot {
                    pose = new SpacePose { position = new Double3(0, home.radius + home.atmosphereHeight + 35000 * scale, 0),
                        rotation = Quaternion.identity, linearVelocity = new Double3(400, -30, 120) * timeScale }
                });
            }

            void CheckAtmosphericDeparture(PlanetShipSimulationSnapshot start, string destination)
            {
                const float dt=.05f;
                float previousAtmosphere=home.atmosphereHeight;
                home.atmosphereHeight=126720;
                try
                {
                    galaxy.Publish(0,bodies);
                    var surface=new PlanetSurface(home);
                    var direction=PlanetPrecisionPolicy.Direction(start.pose.position);
                    start.pose.position=surface.GetSurfacePositionPrecise(direction,8.4);
                    start.pose.rotation=Quaternion.LookRotation(Vector3.Cross(Vector3.up,direction),direction);
                    start.landed=start.gear=true;
                    ship.RestoreSimulation(start);
                    Check(ship.EngageNavigation(destination,false,out var reason),reason);
                    bool clearanceLaunched=false;
                    double startedAt=0;
                    while(ship.Navigation.EnRoute&&galaxy.Time<60)
                    {
                        galaxy.Publish(galaxy.Time+dt,bodies);
                        ship.Integrate(dt,default,default,simulationEndTime:galaxy.Time);
                        var plan=ship.Navigation;
                        if(plan.phase!=NavigationPhase.Warp)continue;
                        if(plan.warpLeg==NavigationWarpLeg.Clearance&&!clearanceLaunched)
                        {
                            Check(ship.Pose.position.Magnitude-home.radius<10000,
                                "The clearance hop climbed through the atmosphere before launching");
                            clearanceLaunched=true;
                            startedAt=galaxy.Time;
                        }
                        if(plan.warpLeg==NavigationWarpLeg.Destination)
                        {
                            Check(clearanceLaunched&&ship.Pose.position.Magnitude>home.radius+home.AtmosphereCeiling,
                                "Only the clearance hop can launch from inside the atmosphere");
                            UnityEngine.Debug.Log($"Atmospheric departure PASS: clearance hop at {startedAt:F1}s, destination warp at {galaxy.Time:F1}s from a parked ship.");
                            return;
                        }
                    }
                    throw new InvalidOperationException($"Atmospheric departure never reached destination warp: {ship.Navigation.phase}. {ship.Navigation.message}");
                }
                finally { home.atmosphereHeight=previousAtmosphere; }
            }

            void CheckDepartureClearance(string target)
            {
                const float dt = .05f;
                double terrain = home.radius + Math.Max(home.ReliefBound, home.oceanHeight);
                var outward = new Double3(0, 1, 0);
                var tangent = new Double3(1, 0, 0);
                double radius = terrain + 500;
                double circular = Math.Sqrt(home.gravitationalParameter / radius);
                Check(ship.EngageNavigation(target, false, out var reason), reason);
                var departure = ship.CaptureSimulation();
                var climbOnly=departure.navigation;
                climbOnly.clearanceUsed=true;
                departure.navigation=climbOnly;
                departure.pose.position = outward * radius;
                departure.pose.linearVelocity = tangent * circular;
                departure.pose.rotation = Quaternion.AngleAxis(120, Vector3.forward);
                ship.RestoreSimulation(departure);
                for (int i = 0; i < 160; i++)
                {
                    Step();
                    Check(ship.Pose.position.Magnitude >= radius, "The departure descended toward the planet");
                }
                var orbit = PlanetOrbit.Calculate(ship.Pose.position, ship.Pose.linearVelocity, home.gravitationalParameter);
                Check(ship.Navigation.Active && ship.Pose.position.Magnitude > radius &&
                    orbit.TangentialSpeed * orbit.Radius >= circular * radius * .999, "The clearance climb bled orbital momentum");
                var pose = ship.Pose;
                Check(ship.Navigation.phase == NavigationPhase.Departure &&
                    Vector3.Angle(pose.rotation * Vector3.forward, pose.linearVelocity.Float) < 2 &&
                    PlanetFlightInstrumentMath.Bank(pose.rotation, pose.position.Float.normalized, out float bank) && Mathf.Abs(bank) < 1,
                    $"Departure must face prograde and level out from a sideways bank at {scale:F0}× scale");

                galaxy.Publish(0, bodies);
                var charging = departure.navigation;
                charging.phase = NavigationPhase.Charging;
                departure.navigation = charging;
                departure.pose.position = outward * (terrain + 150);
                departure.pose.linearVelocity = tangent * circular - outward * 2500;
                ship.RestoreSimulation(departure);
                Step();
                Check(ship.Navigation.phase == NavigationPhase.Faulted && ship.Pose.position.Magnitude >= terrain + 99.99 &&
                    Math.Abs(ship.Pose.linearVelocity.y) < 1 && ship.Pose.linearVelocity.x >= circular * .999,
                    "The emergency boundary stop failed to stop inward flight while preserving lateral motion");

                void Step()
                {
                    galaxy.Publish(galaxy.Time + dt, bodies);
                    ship.Integrate(dt, Vector3.zero, Vector3.zero, simulationEndTime: galaxy.Time);
                }
            }

            string CheckObservationHold(int starNode)
            {
                SetOrigin();
                string star = galaxy.Nodes[starNode].stableId;
                Check(ship.EngageNavigation(star, true, out var reason), reason);
                Finish(2400, completion: NavigationPhase.HoldingObservation);
                var saved = ship.CaptureSimulation();
                var restored = JsonUtility.FromJson<PlanetShipSimulationSnapshot>(JsonUtility.ToJson(saved));
                Check(restored.navigation.HoldingObservation && restored.navigation.Active, "Observation hold lost control ownership in the saved snapshot");
                ship.RestoreSimulation(restored);

                int anchor = galaxy.Nodes[starNode].semiMajor > 0 ? galaxy.Nodes[starNode].parent : starNode;
                double arrivalTime = galaxy.Time;
                var coastPosition = saved.pose.position;
                var coastVelocity = saved.pose.linearVelocity;
                double peakHoldError = 0;
                double peakCoastError = 0;
                const float dt = .05f;
                for (int i = 0; i < 2400 / dt; i++)
                {
                    double start = galaxy.Time;
                    galaxy.Publish(start + dt, bodies);
                    ship.Integrate(dt, Vector3.zero, Vector3.zero, simulationEndTime: galaxy.Time);
                    galaxy.Integrate(ref coastPosition, ref coastVelocity, reference, start, dt, default);
                    var origin = galaxy.Current[reference].position - galaxy.Current[anchor].position;
                    peakHoldError = Math.Max(peakHoldError, Math.Abs((origin + ship.Pose.position).Magnitude - saved.navigation.radius));
                    peakCoastError = Math.Max(peakCoastError, Math.Abs((origin + coastPosition).Magnitude - saved.navigation.radius));
                }
                Check(ship.Navigation.HoldingObservation && peakHoldError < 150 && peakCoastError > peakHoldError * 10,
                    $"Observation station keeping failed: {ship.Navigation.message}, hold error {peakHoldError:F1} m, coast error {peakCoastError:F1} m");
                Check(!ship.EngageNavigation("unknown", true, out _) && ship.Navigation.HoldingObservation,
                    "An invalid replacement course released observation hold");
                ship.ReleaseNavigationControl();
                Check(ship.Navigation.phase == NavigationPhase.Cancelled && !ship.Navigation.Active, "Observation hold did not release on cancellation");
                return $"Observation hold at scale {scale:F0} ({(anchor == starNode ? "single star" : "binary barycentre")}): arrived at {arrivalTime:F1}s, " +
                    $"peak radial error over 2400 simulated seconds {peakHoldError:F1} m powered, {peakCoastError:F1} m coasting. Snapshot restore and cancellation passed.";
            }

            void MeasureBlockedDeparture(PlanetShipSimulationSnapshot initial, string target, bool conventional)
            {
                SetOrigin();
                ship.RestoreSimulation(initial);
                Check(ship.EngageNavigation(target, false, out var reason), reason);
                if (conventional)
                {
                    var snapshot = ship.CaptureSimulation();
                    var state = snapshot.navigation;
                    state.clearanceUsed = true;
                    state.warpLeg = NavigationWarpLeg.Destination;
                    state.clearanceBody = null;
                    snapshot.navigation = state;
                    ship.RestoreSimulation(snapshot);
                }
                const float dt = .05f;
                var samples = new double[(int)(3600 * timeScale / dt)];
                int count = 0;
                long memory = GC.GetAllocatedBytesForCurrentThread();
                while (count < samples.Length && ship.Navigation.EnRoute &&
                    !(ship.Navigation.phase == NavigationPhase.Warp && ship.Navigation.warpLeg == NavigationWarpLeg.Destination))
                {
                    long start = Stopwatch.GetTimestamp();
                    galaxy.Publish(galaxy.Time + dt, bodies);
                    ship.Integrate(dt,default,default,simulationEndTime:galaxy.Time);
                    samples[count++] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                }
                memory = GC.GetAllocatedBytesForCurrentThread() - memory;
                Check(ship.Navigation.phase == NavigationPhase.Warp && ship.Navigation.warpLeg == NavigationWarpLeg.Destination,
                    $"Blocked departure comparison failed: {ship.Navigation.message}");
                Array.Sort(samples,0,count);
                double milliseconds = 0;
                for (int i = 0; i < count; i++) milliseconds += samples[i];
                int snapshotBytes = Encoding.UTF8.GetByteCount(JsonUtility.ToJson(ship.CaptureSimulation()));
                UnityEngine.Debug.Log($"Blocked departure {scale:F0}× {(conventional ? "conventional" : "clearance hop")}: {galaxy.Time:F1}s to main warp, " +
                    $"median/p95 simulation step {samples[count/2]:F4}/{samples[(int)((count-1)*.95)]:F4} ms, " +
                    $"{count*1000/milliseconds:F0} effective steps/s, {memory} allocated bytes, {snapshotBytes} raw snapshot bytes.");
            }

            (double steps, long bytes, int wire) Measure(bool guided)
            {
                SetOrigin();
                if (guided) Check(ship.EngageNavigation(galaxy.Nodes[reference].stableId, false, out var reason), reason);
                const int samples = 800;
                const float dt = .05f;
                void Step()
                {
                    galaxy.Publish(galaxy.Time + dt, bodies);
                    ship.Integrate(dt, Vector3.zero, Vector3.zero, simulationEndTime: galaxy.Time);
                }
                for (int i = 0; i < 32; i++) Step();
                int wire = Encoding.UTF8.GetByteCount(JsonUtility.ToJson(ship.CaptureSimulation()));
                var timer = Stopwatch.StartNew();
                long start = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < samples; i++) Step();
                long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
                return (samples / timer.Elapsed.TotalSeconds, bytes, wire);
            }

            int Finish(double limit, Action step = null, NavigationPhase completion = NavigationPhase.Arrived)
            {
                int count = 0;
                const float dt = .05f;
                while (ship.Navigation.EnRoute && galaxy.Time < limit * timeScale)
                {
                    galaxy.Publish(galaxy.Time + dt, bodies);
                    ship.Integrate(dt, Vector3.zero, Vector3.zero, simulationEndTime:galaxy.Time);
                    step?.Invoke();
                    count++;
                }
                int target = ship.FindNavigationNode(ship.Navigation.destination);
                var targetState = galaxy.Current[target];
                var relative = galaxy.Current[reference].position + ship.Pose.position - targetState.position;
                var relativeVelocity = galaxy.Current[reference].velocity + ship.Pose.linearVelocity - targetState.velocity;
                var measured = PlanetOrbit.Calculate(relative, relativeVelocity, galaxy.Nodes[target].mu);
                Check(ship.Navigation.phase == completion, $"{ship.Navigation.phase} at {galaxy.Time:F1}s. {ship.Navigation.message} target radius {ship.Navigation.radius:F1}, actual {relative.Magnitude:F1}, ecc {measured.Eccentricity:F4}, radial speed {measured.RadialSpeed:F1}");
                return count;
            }
        }

        static void Check(bool passed, string message)
        {
            if (!passed) throw new InvalidOperationException(message);
        }
    }
}
#endif

