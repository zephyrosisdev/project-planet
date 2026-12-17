using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.Rendering;

namespace MassiveArmy.Planetary
{
    // Standalone-only, opt-in. Both variants use the same new-world seed and observer poses.
    [DefaultExecutionOrder(900)]
    internal sealed class SurvivalSettlementBenchmark : MonoBehaviour
    {
        [Serializable]
        sealed class Scenario
        {
            public string name;
            public int frames;
            public int peakBuildings, peakCollisionBuildings, peakRoadTiles;
            public int peakDistantBuildings;
            public int peakFarmFields;
            public int peakApproachRoadSections;
            public int peakMiddleBuildings,peakRoadSections,peakStreetMeshes,minimumTotalBuildings=int.MaxValue,framesWithoutRoadCoverage;
            public bool distantRoadsReady;
            public double medianMs, p95Ms, p99Ms;
            public long peakManagedBytes, peakUnityAllocatedBytes, peakUnityReservedBytes, graphicsDriverBytes;
        }

        [Serializable]
        sealed class Report
        {
            public string status, error, gpu, gpuApi, targetSite, saveSlot;
            public double atlasMilliseconds, graphMilliseconds, millisecondsToRoadIndex;
            public string scope = "Offline survival client. 2560x1440 HDRP and one-pixel completion fence. Server simulation and network traffic are outside this run.";
            public bool enabled;
            public int seed, requested, sites;
            public int plotsClearedForRoads;
            public int seededBuildingTypes, seededBuildingDesigns;
            public int curvedStreetSamples;
            public int regionalRailRoutes, freightYards, bridgeSpans, tunnelSpans;
            public int skylineTowers;
            public float tallestRoofMetres;
            public int stairArrivalFloor, liftArrivalFloor, liftReturnFloor;
            public Vector3 direction;
            public List<Scenario> scenarios = new List<Scenario>();
        }

        readonly Report report = new Report();
        string output;
        PlanetDevelopment world;
        RenderTexture target;
        SurvivalWorldPreset preset;
        PlanetDefinition home;
        RenderPipeline.StandardRequest render;
        bool distanceValidation,lodValidation,farmValidation,skylineValidation,towerValidation;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Install()
        {
            if (Application.isEditor || Application.isBatchMode && SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) return;
            var args = Environment.GetCommandLineArgs();
            int index = Array.IndexOf(args, "-survival-settlement-benchmark");
            if (index < 0) return;
            if (index + 3 >= args.Length) { Debug.LogError("Expected a report path, on/off and settlement count"); Application.Quit(2); return; }
            var probe = new GameObject("Survival settlement benchmark").AddComponent<SurvivalSettlementBenchmark>();
            probe.distanceValidation = Array.IndexOf(args, "-survival-distance-validation") >= 0;
            probe.lodValidation = Array.IndexOf(args, "-survival-lod-validation") >= 0;
            probe.farmValidation = Array.IndexOf(args, "-survival-farm-validation") >= 0;
            probe.skylineValidation = Array.IndexOf(args, "-survival-skyline-validation") >= 0;
            probe.towerValidation = Array.IndexOf(args, "-survival-tower-validation") >= 0;
            probe.output = Path.GetFullPath(args[index + 1]);
            probe.report.enabled = args[index + 2] == "on";
            if ((args[index + 2] != "off" && !probe.report.enabled) || !int.TryParse(args[index + 3], out probe.report.requested) || probe.report.requested < 1 || probe.report.requested > 100000 || Array.IndexOf(args, "-survival-world") >= 0 || Array.IndexOf(args, "-world-preset") >= 0)
                probe.Finish(new ArgumentException("Expected on/off and a positive site count. The benchmark owns its isolated preset and slot."));
        }

        IEnumerator Start()
        {
            var steps = Drive();
            while (true)
            {
                object step;
                try { if (!steps.MoveNext()) break; step = steps.Current; }
                catch (Exception failure) { Finish(failure); yield break; }
                yield return step;
            }
            Finish(null);
        }

        IEnumerator Drive()
        {
            double startup = Time.realtimeSinceStartupAsDouble;
            var app = FindAnyObjectByType<BattleApp>();
            if (app == null) throw new InvalidOperationException("Survival menu is missing");
            app.StartSurvivalGame();
            world = FindAnyObjectByType<PlanetDevelopment>();
            world.terrainSeed = 73129;
            report.seed = world.terrainSeed;
            world.offlineWorldId = report.saveSlot = "SettlementBenchmark-" + Guid.NewGuid().ToString("N");
            preset = Instantiate(world.worldPreset);
            home = Instantiate(preset.homePlanet);
            preset.homePlanet = home;
            world.worldPreset = preset;
            home.settlements.enabled = report.enabled;
            home.settlements.settlementCount = report.requested;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            report.gpu = SystemInfo.graphicsDeviceName;
            report.gpuApi = SystemInfo.graphicsDeviceType.ToString();
            double deadline = Time.realtimeSinceStartupAsDouble + 180;
            bool WaitingForSettlements()
            {
                if(!report.enabled)return false;
                var generation=world.SettlementGeneration;
                if(generation?.Error!=null)throw new InvalidOperationException(generation.Error);
                return generation?.Graph==null || generation.Atlas.Sites.Length>0 && generation.Roads==null;
            }
            while (!world.Ready || world.PlayerForValidation == null || WaitingForSettlements())
            {
                if (Time.realtimeSinceStartupAsDouble > deadline) throw new TimeoutException("Survival terrain or requested settlement atlas did not initialise");
                yield return null;
            }
            var atlas = world.GeneratedSettlementAtlas;
            report.sites = atlas?.Sites.Length ?? 0;
            if (report.enabled)
            {
                report.atlasMilliseconds=world.SettlementGeneration.AtlasMilliseconds;
                report.graphMilliseconds=world.SettlementGeneration.GraphMilliseconds;
                report.millisecondsToRoadIndex=(Time.realtimeSinceStartupAsDouble-startup)*1000;
                foreach(var route in world.SettlementGeneration.Graph.Routes)
                {
                    if(route.Class==SurvivalRouteClass.Railway)report.regionalRailRoutes++;
                    if(route.Class==SurvivalRouteClass.FreightYard)report.freightYards++;
                    for(int span=0;span<route.WaterSegments.Length;span++)
                    {
                        if(route.Deck(span).HasValue)report.bridgeSpans++;
                        if(route.Tunnel(span).HasValue)report.tunnelSpans++;
                    }
                }
            }
            if (atlas == null)
            {
                var terrain = SurvivalSettlementTerrain.Capture(world.definition);
                var settings = world.definition.settlements.Copy();
                settings.enabled = true;
                var reference = Task.Run(() => SurvivalSettlementAtlas.Generate(terrain, settings, CancellationToken.None));
                while (!reference.IsCompleted) yield return null;
                atlas = reference.GetAwaiter().GetResult();
            }
            if (atlas.Sites.Length == 0) throw new InvalidOperationException("The fixture planet contains no eligible site");
            var capital = atlas.Sites[0];
            foreach (var site in atlas.Sites) if (site.IsCapital) { capital = site; break; }
            if(lodValidation&&report.enabled)
            {
                var generation=world.SettlementGeneration;
                var unreserved=new SurvivalSettlementLayout(generation.Terrain,generation.Settings,capital);
                var reserved=new SurvivalSettlementLayout(generation.Terrain,generation.Settings,capital,generation.Reservation);
                var blocks=new List<SettlementBlock>();
                var types=new HashSet<SettlementBuildingUse>();
                var designs=new HashSet<int>();
                unreserved.CollectBlocks(capital.Direction,400,blocks);
                foreach(var original in blocks)
                {
                    if(!reserved.TryBlock(original.X,original.Z,out var cleared))
                        throw new InvalidOperationException("Road clearance changed a settlement block address");
                    foreach(var street in cleared.Streets)
                        if(street.Curved&&(street.At(.5f)-(street.A+street.D)*.5f).magnitude>.40f)report.curvedStreetSamples++;
                    for(int i=0;i<cleared.Plots.Length;i++)
                    {
                        var plot=cleared.Plots[i];
                        if(plot.BuildingId!=original.Plots[i].BuildingId)
                            throw new InvalidOperationException("Road clearance changed a procedural building identity");
                        if(original.Plots[i].HasBuilding&&!plot.HasBuilding)report.plotsClearedForRoads++;
                        if(!plot.HasBuilding)continue;
                        if(plot.Design!=null){types.Add(plot.Design.Use);designs.Add(plot.Design.Id);}
                        float footprint=PlayerBuildingProfiles.Grid*.5f*Mathf.Sqrt(plot.WidthCells*plot.WidthCells+plot.DepthCells*plot.DepthCells);
                        if(generation.Reservation.RegionalCovers(plot.Anchor,footprint))
                            throw new InvalidOperationException("A settlement building remains inside the road footprint");
                    }
                }
                if(report.plotsClearedForRoads==0)throw new InvalidOperationException("The settlement fixture did not exercise road clearance");
                report.seededBuildingTypes=types.Count;
                report.seededBuildingDesigns=designs.Count;
                if(generation.Settings.buildingCatalogueVersion>=1&&types.Count<3)
                    throw new InvalidOperationException("The new-world test did not find a variety of seeded buildings");
                int catalogueVersion=generation.Settings.buildingCatalogueVersion;
                if(catalogueVersion>=2&&catalogueVersion<SurvivalSettlementSettings.StraightStreetVersion&&report.curvedStreetSamples==0)
                    throw new InvalidOperationException("The new-world test did not exercise curved settlement roads");
                if(catalogueVersion>=SurvivalSettlementSettings.StraightStreetVersion&&report.curvedStreetSamples!=0)
                    throw new InvalidOperationException("The new-world test found a curved local street");
            }
            report.direction = capital.Direction;
            report.targetSite = capital.Id.ToString("X16");
            Vector3 focus=capital.Direction;
            SettlementPlot testTower=default;
            if(skylineValidation||towerValidation)
            {
                var generation=world.SettlementGeneration;
                var layout=new SurvivalSettlementLayout(generation.Terrain,generation.Settings,capital,generation.Reservation);
                var blocks=new List<SettlementBlock>();
                layout.CollectBlocks(capital.Direction,capital.Radius*.6f,blocks);
                foreach(var block in blocks)
                foreach(var plot in block.Plots)
                {
                    if(!plot.HasBuilding||plot.TowerFloors==0)continue;
                    report.skylineTowers++;
                    if(plot.RoofHeight<=report.tallestRoofMetres)continue;
                    report.tallestRoofMetres=plot.RoofHeight;
                    focus=plot.Direction;
                    testTower=plot;
                }
                if(report.skylineTowers==0||report.tallestRoofMetres<30)throw new InvalidOperationException("No tall buildings in the capital");
                report.direction=focus;
            }
            if(farmValidation)
            {
                var generation=world.SettlementGeneration;
                var layout=new SurvivalSettlementLayout(generation.Terrain,generation.Settings,capital,generation.Reservation);
                float area=0;
                layout.VisitFields(field=>
                {
                    float candidate=(field.B-field.A).magnitude*(field.D-field.A).magnitude;
                    if(candidate<=area)return;
                    area=candidate;
                    focus=layout.ToDirection(field.At(.5f,.5f));
                });
                if(area<2500)throw new InvalidOperationException("No large field on the capital outskirts");
                report.direction=focus;
            }
            world.SetFirstPerson(true);
            world.AutomaticPlayerStep = false;
            world.PlayerForValidation.CaptureCursor = false;
            var facing = Vector3.ProjectOnPlane(CubeSphere.Up[(int)PlanetStreamedTerrain.Patch.At(focus, 0).face], focus).normalized;
            target = new RenderTexture(2560, 1440, 24, RenderTextureFormat.ARGBHalf);
            if (!target.Create()) throw new InvalidOperationException("Cannot allocate benchmark render target");
            render = new RenderPipeline.StandardRequest { destination = target };
            world.View.enabled = false;
            world.View.targetTexture = target;
            if(towerValidation)
            {
                var traversal=TraverseTower(testTower);
                while(traversal.MoveNext())yield return traversal.Current;
                yield break;
            }
            var scenarios = skylineValidation
                ? new[] { (name:"High approach",altitude:2700d,pitch:-640), (name:"City skyline",altitude:115d,pitch:-110) }
                : farmValidation
                ? new[] { (name:"Farm outskirts",altitude:580d,pitch:-670), (name:"Field rows",altitude:36d,pitch:-605) }
                : distanceValidation
                ? new[] { (name: "249 km approach", altitude: 249000d, pitch: -700),
                    (name: "99 km road coverage", altitude: 99000d, pitch: -700) }
                : lodValidation
                ? new[] { (name: "Outer approach", altitude: 9500d, pitch: -640),
                    (name: "Distant", altitude: 2200d, pitch: -640), (name: "Mid-distance", altitude: 900d, pitch: -640),
                    (name: "Above detail limit", altitude: 470d, pitch: -640), (name: "Within detail limit", altitude: 260d, pitch: -640),
                    (name: "Road approach", altitude: 90d, pitch: -640), (name: "Street level", altitude: 14d, pitch: -350) }
                : new[] { (name: "Orbit", altitude: world.definition.radius * .6, pitch: -700), (name: "City centre", altitude: 4d, pitch: -35) };
            double lastAltitude=scenarios[0].altitude;
            if(lodValidation&&report.enabled)
            {
                world.PlayerForValidation.EnterBodyPosition(world.Surface.GetSurfacePositionPrecise(capital.Direction,lastAltitude),facing);
                world.PlayerForValidation.Step(0,Vector2.zero,new Vector2(0,scenarios[0].pitch));
                double warmupDeadline=Time.realtimeSinceStartupAsDouble+15;
                while(world.DistantSettlementBuildings==0||!world.DistantSettlementRoadsReady)
                {
                    if(Time.realtimeSinceStartupAsDouble>warmupDeadline)
                        throw new InvalidOperationException("The distant settlement did not initialise before the approach");
                    yield return null;
                    RenderPipeline.SubmitRenderRequest(world.View,render);
                }
            }
            foreach (var scenario in scenarios)
            {
                var phase = new Scenario { name = scenario.name };
                void Place(double altitude)
                {
                    var position=world.Surface.GetSurfacePositionPrecise(focus,altitude);
                    world.PlayerForValidation.EnterBodyPosition(position,facing);
                    world.PlayerForValidation.Step(0,Vector2.zero,new Vector2(0,scenario.pitch));
                }
                Place(lodValidation?lastAltitude:scenario.altitude);
                bool moving=lodValidation&&lastAltitude!=scenario.altitude;
                double begin = Time.realtimeSinceStartupAsDouble, previous = begin;
                var samples = new List<double>(2048);
                while (Time.realtimeSinceStartupAsDouble - begin < (lodValidation?5:15))
                {
                    if(moving)
                    {
                        double fraction=Math.Min(1,(Time.realtimeSinceStartupAsDouble-begin)/1.5);
                        Place(lastAltitude+(scenario.altitude-lastAltitude)*fraction);
                        moving=fraction<1;
                    }
                    yield return null;
                    RenderPipeline.SubmitRenderRequest(world.View, render);
                    var fence = AsyncGPUReadback.Request(target, 0, 0, 1, 0, 1, 0, 1);
                    fence.WaitForCompletion();
                    if (fence.hasError) throw new InvalidOperationException("GPU completion readback failed");
                    double now = Time.realtimeSinceStartupAsDouble;
                    int buildings=world.VisibleSettlementBuildings+world.MiddleSettlementBuildings+world.DistantSettlementBuildings;
                    if(lodValidation)
                    {
                        phase.minimumTotalBuildings=Math.Min(phase.minimumTotalBuildings,buildings);
                        if(!world.DistantSettlementRoadsReady&&world.VisibleApproachRoadSections==0&&world.VisibleSettlementRoadSections==0)
                            phase.framesWithoutRoadCoverage++;
                    }
                    if (previous - begin >= (lodValidation?2:5))
                    {
                        samples.Add((now - previous) * 1000);
                        phase.peakBuildings=Math.Max(phase.peakBuildings,world.VisibleSettlementBuildings);
                        phase.peakDistantBuildings=Math.Max(phase.peakDistantBuildings,world.DistantSettlementBuildings);
                        phase.peakFarmFields=Math.Max(phase.peakFarmFields,world.VisibleFarmFields);
                        phase.peakApproachRoadSections=Math.Max(phase.peakApproachRoadSections,world.VisibleApproachRoadSections);
                        phase.peakMiddleBuildings=Math.Max(phase.peakMiddleBuildings,world.MiddleSettlementBuildings);
                        phase.peakRoadSections=Math.Max(phase.peakRoadSections,world.VisibleSettlementRoadSections);
                        phase.peakStreetMeshes=Math.Max(phase.peakStreetMeshes,world.VisibleSettlementStreetMeshes);
                        phase.minimumTotalBuildings=Math.Min(phase.minimumTotalBuildings,buildings);
                        phase.distantRoadsReady|=world.DistantSettlementRoadsReady;
                        phase.peakCollisionBuildings=Math.Max(phase.peakCollisionBuildings,world.SettlementCollisionBuildings);
                        phase.peakRoadTiles=Math.Max(phase.peakRoadTiles,world.VisibleSettlementRoadTiles);
                        phase.peakManagedBytes = Math.Max(phase.peakManagedBytes, GC.GetTotalMemory(false));
                        phase.peakUnityAllocatedBytes = Math.Max(phase.peakUnityAllocatedBytes, Profiler.GetTotalAllocatedMemoryLong());
                        phase.peakUnityReservedBytes = Math.Max(phase.peakUnityReservedBytes, Profiler.GetTotalReservedMemoryLong());
                        phase.graphicsDriverBytes = Math.Max(phase.graphicsDriverBytes, Profiler.GetAllocatedMemoryForGraphicsDriver());
                    }
                    previous = now;
                }
                lastAltitude=scenario.altitude;
                samples.Sort();
                if (samples.Count < 2) throw new InvalidOperationException("Too few frames to measure");
                phase.frames = samples.Count;
                double Percentile(double fraction) => samples[(int)Math.Ceiling(samples.Count * fraction) - 1];
                phase.medianMs = Percentile(.5); phase.p95Ms = Percentile(.95); phase.p99Ms = Percentile(.99);
                report.scenarios.Add(phase);
                if(distanceValidation && report.enabled && (phase.peakDistantBuildings==0||scenario.altitude<100000&&!phase.distantRoadsReady))
                    throw new InvalidOperationException("Missing distant building or road coverage at "+scenario.name);
                if(lodValidation&&report.enabled)
                {
                    if(phase.minimumTotalBuildings==0 || phase.framesWithoutRoadCoverage!=0 ||
                        (scenario.altitude<=90&&(phase.peakStreetMeshes==0||phase.peakRoadSections==0)))
                        throw new InvalidOperationException($"Missing settlement LOD or road geometry during {scenario.name}");
                }
                if(farmValidation&&phase.peakFarmFields==0)throw new InvalidOperationException("Farm field meshes did not stream into the view");
                if(skylineValidation&&phase.peakApproachRoadSections==0)throw new InvalidOperationException("Approach road meshes did not stream into the view");
                if(skylineValidation || farmValidation || distanceValidation || lodValidation&&scenario.altitude<=90)
                {
                    var png=AsyncGPUReadback.Request(target,0,TextureFormat.RGBA32);
                    png.WaitForCompletion();
                    if(png.hasError)throw new InvalidOperationException("Approach image readback failed");
                    var pixels=png.GetData<byte>();
                    using var data=ImageConversion.EncodeNativeArrayToPNG(pixels,UnityEngine.Experimental.Rendering.GraphicsFormat.R8G8B8A8_UNorm,
                        (uint)target.width,(uint)target.height);
                    string suffix="-"+scenario.name.ToLowerInvariant().Replace(' ','-')+".png";
                    File.WriteAllBytes(Path.ChangeExtension(output,suffix),data.ToArray());
                }
            }
        }

        IEnumerator TraverseTower(SettlementPlot plot)
        {
            const float dt=1f/60;
            var player=world.PlayerForValidation;
            var up=plot.Rotation*Vector3.up;
            float front=plot.DepthCells*PlayerBuildingProfiles.Grid*.5f;
            float ground=SurvivalTowerInterior.LevelY(plot,0)+.055f;
            float first=SurvivalTowerInterior.LevelY(plot,1)+.055f;
            player.EnterBodyPosition(SurvivalTowerInterior.World(plot,new Vector3(0,ground,front+1.5f)),plot.Rotation*Vector3.back);
            for(int warmup=0;warmup<25;warmup++)yield return null;
            var stairs=SurvivalTowerInterior.Build(plot,0).Stairs;
            float left=(stairs[0].Left+stairs[0].Right)*.5f,right=(stairs[1].Left+stairs[1].Right)*.5f;
            float turn=ground+stairs[0].BackY;
            var lobby=SurvivalTowerInterior.LandingPoint(plot,1);
            var route=new[]{new Vector3(0,ground,front-1.3f),new Vector3(left,ground,2.32f),
                new Vector3(left,turn,-2.12f),new Vector3(right,turn,-2.12f),new Vector3(right,first,2.35f),
                new Vector3(lobby.x,first,2.35f),lobby};
            foreach(var waypoint in route)
            {
                bool reached=false;
                for(int step=0;step<420;step++)
                {
                    var local=SurvivalTowerInterior.Local(plot,player.PreciseBodyPosition);
                    var delta=waypoint-local;
                    if(new Vector2(delta.x,delta.z).magnitude<.16f&&Mathf.Abs(delta.y)<.28f){reached=true;break;}
                    var desired=plot.Rotation*Vector3.ClampMagnitude(new Vector3(delta.x,0,delta.z)*1.45f,1);
                    var forward=Vector3.ProjectOnPlane(world.View.transform.forward,up).normalized;
                    var side=Vector3.Cross(up,forward);
                    Physics.SyncTransforms();
                    player.Step(dt,new Vector2(Vector3.Dot(desired,side),Vector3.Dot(desired,forward)),Vector2.zero);
                    yield return null;
                }
                if(!reached)throw new InvalidOperationException($"Tower stair walk stalled at {SurvivalTowerInterior.Local(plot,player.PreciseBodyPosition)} going to {waypoint}");
            }
            if(!world.SettlementGeneration.TryTowerPanel(player.PreciseBodyPosition,out var found,out int level)||
                plot.BuildingId!=found.BuildingId||level!=1)throw new InvalidOperationException("The first-floor elevator panel was unreachable");
            report.stairArrivalFloor=level;
            foreach(int targetLevel in new[]{Math.Min(7,SurvivalTowerInterior.LevelCount(plot)-1),0})
            {
                var trip=SurvivalTowerRide.Start(plot,player.PreciseBodyPosition,level,targetLevel);
                player.StartTowerLift(trip);
                bool rode=false;
                for(int tick=0;tick<1800&&player.RidingTowerLift;tick++)
                {
                    player.Step(dt,Vector2.zero,Vector2.zero);
                    rode|=player.TowerLift.InShaft;
                    yield return null;
                }
                if(!rode||player.RidingTowerLift||!world.SettlementGeneration.TryTowerPanel(player.PreciseBodyPosition,out _,out level)||
                    level!=targetLevel)throw new InvalidOperationException("The lift did not exit onto its requested landing");
                if(targetLevel==0)report.liftReturnFloor=level;
                else report.liftArrivalFloor=level;
                RenderPipeline.SubmitRenderRequest(world.View,render);
                var png=AsyncGPUReadback.Request(target,0,TextureFormat.RGBA32);
                png.WaitForCompletion();
                if(!png.hasError)
                {
                    var pixels=png.GetData<byte>();
                    using var data=ImageConversion.EncodeNativeArrayToPNG(pixels,UnityEngine.Experimental.Rendering.GraphicsFormat.R8G8B8A8_UNorm,
                        (uint)target.width,(uint)target.height);
                    File.WriteAllBytes(Path.ChangeExtension(output,$"floor-{level}.png"),data.ToArray());
                }
            }
        }

        void Finish(Exception error)
        {
            enabled = false;
            report.status = error == null ? "PASS" : "FAIL";
            report.error = error?.ToString();
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            File.WriteAllText(output, JsonUtility.ToJson(report, true));
            if (error != null) Debug.LogException(error);
            if (target != null) { world.View.targetTexture = null; target.Release(); Destroy(target); }
            if (preset != null) Destroy(preset);
            if (home != null) Destroy(home);
            Application.Quit(error == null ? 0 : 1);
        }
    }
}
