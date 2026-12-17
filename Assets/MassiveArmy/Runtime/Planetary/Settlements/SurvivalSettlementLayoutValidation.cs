#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using MassiveArmy.Industrial;
using MassiveArmy.Networking;
using UnityEngine;

namespace MassiveArmy.Planetary
{
    public static class SurvivalSettlementLayoutValidation
    {
        public static void Run()
        {
            const string output = "TestResults/Planetary/ProceduralSettlements/layout.json";
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            var definition = ScriptableObject.CreateInstance<PlanetDefinition>();
            int checks = 0, buildings = 0;
            void Check(bool condition, string reason)
            {
                if (!condition) throw new InvalidOperationException(reason);
                checks++;
            }
            try
            {
                definition.radius = 120000;
                definition.terrainHeight = 0;
                definition.oceanHeight = -30;
                var terrain = SurvivalSettlementTerrain.Capture(definition);
                var settings = definition.settlements.Copy();
                var tower=new SettlementPlot{BuildingId=41,HasBuilding=true,WidthCells=8,DepthCells=8,TowerFloors=24,
                    UpperStorey=true,Footprint=SettlementFootprint.Rectangle,StyleVariant=1,Anchor=new Double3(0,120000,0),Rotation=Quaternion.identity};
                int upper=SurvivalTowerInterior.LevelCount(tower)-1;
                var contacts=new SurvivalContacts();
                for(int floor=0;floor<=2;floor++)contacts.Put(SurvivalNetworkSession.TowerFloorShape(1,tower,floor,floor+1));
                var towerEntry=SurvivalTowerInterior.World(tower,new Vector3(0,3.07f,12));
                Check(contacts.ClearAt(1,towerEntry,Vector3.up),"Tower entrance admits a walking capsule");
                var start=SurvivalTowerInterior.World(tower,SurvivalTowerInterior.LandingPoint(tower,0));
                Check(SurvivalTowerInterior.AtPanel(tower,start,out var at)&&at==0,"The lobby panel resolves its landing");
                var ride=SurvivalTowerRide.Start(tower,start,0,upper);
                var motion=new SurvivalMotion{pose=new FramePose{body=1,x=start.x,y=start.y,z=start.z},
                    towerLift=new List<SurvivalTowerRide>{ride},forwardZ=1};
                var prediction=motion.Copy();
                bool moving=false;
                for(uint tick=1;tick<=1800&&motion.ActiveTowerLift.tower!=0;tick++)
                {
                    var input=new SurvivalInput{sequence=tick};
                    SurvivalNetworkSession.StepTowerLift(motion,input,1f/30);
                    SurvivalNetworkSession.StepTowerLift(prediction,input,1f/30);
                    moving|=motion.ActiveTowerLift.InShaft;
                }
                var end=new Double3(motion.pose.x,motion.pose.y,motion.pose.z);
                Check(moving&&motion.ActiveTowerLift.tower==0&&SurvivalTowerInterior.AtPanel(tower,end,out at)&&at==upper,
                    "A full-height authority trip exits at the top landing");
                Check(prediction.pose.Distance(motion.pose)<1e-6,"Lift prediction reproduces the authority trip");
                var towerStairs=SurvivalTowerInterior.Build(tower,0).Stairs;
                Check(towerStairs.Count==2&&towerStairs[0].BackY==towerStairs[1].BackY&&
                    Math.Abs(towerStairs[1].FrontY+3-SurvivalTowerInterior.LevelY(tower,1))<.001f,
                    "Stair ramps share a half landing and terminate at the next slab");
                FramePose AtTower(float z)
                {
                    var point=SurvivalTowerInterior.World(tower,new Vector3(0,3.05f,z));
                    return new FramePose{body=1,x=point.x,y=point.y,z=point.z};
                }
                var wildlife=new IndustrialWorld();
                var actor=new IndustrialActor{id=1,pose=AtTower(11.45f),health=100};
                var wolf=new SurvivalNatureNode{id=2,kind="wolf",pose=AtTower(12.55f),home=AtTower(12.55f),health=100};
                wildlife.actors.Add(actor);
                wildlife.natureNodes.Add(wolf);
                var wildlifeSurface=new PlanetSurface(definition);
                SurvivalNatureRuntime.Bind(wildlife,_=>wildlifeSurface,towerDepth:(_,point)=>SurvivalTowerInterior.WildlifeDepth(tower,point));
                Check(wildlife.PrepareNatureFrames(1)[0].moves[0].victim==0,"A wolf outside cannot damage a player inside a tower");
                wolf.pose=AtTower(10.35f);
                wolf.home=wolf.pose;
                Check(wildlife.PrepareNatureFrames(1)[0].moves[0].victim==0,"A wolf restored inside a tower cannot damage its occupants");
                wolf.pose=AtTower(15);
                wolf.home=wolf.pose;
                actor.pose=AtTower(16);
                Check(wildlife.PrepareNatureFrames(1)[0].moves[0].victim==actor.id,"Predator damage remains active outdoors");
                var atlas = SurvivalSettlementAtlas.Generate(terrain,settings,CancellationToken.None);
                using(var homeUniverse=SurvivalUniverse.CreateFromPreset("spawn-validation","local",73129,SurvivalWorldPreset.Load(),100))
                {
                    var home=homeUniverse.Definition(1);
                    SurvivalUniverse.ScaleRelief(home,6.6f);
                    var spawnTerrain=SurvivalSettlementTerrain.Capture(home);
                    var spawnAtlas=SurvivalSettlementAtlas.Generate(spawnTerrain,home.settlements,CancellationToken.None);
                    var spawnGraph=SurvivalTransportGraph.Generate(spawnTerrain,home.settlements,spawnAtlas,CancellationToken.None);
                    var spawnRoads=SurvivalRoadIndex.Build(spawnGraph,spawnTerrain,CancellationToken.None,home.settlements.roads);
                    var spawnReservation=new SurvivalRoadReservation(spawnRoads,spawnAtlas,home.settlements);
                    Check(SurvivalNetworkSession.TrySettlementSpawn(new PlanetSurface(home),spawnAtlas,spawnReservation,
                        new Vector3(1,.12f,1.3f).normalized,out var spawn),
                        "The standard 100x raised-relief playtest planet has a safe settlement spawn");
                    var direction=PlanetPrecisionPolicy.Direction(new Double3(spawn.x,spawn.y,spawn.z));
                    float nearest=float.PositiveInfinity;
                    foreach(var site in spawnAtlas.Sites)
                        nearest=Math.Min(nearest,CubeSphere.ArcDistance(direction,site.Direction,home.radius)-site.Radius);
                    Check(nearest>=300&&nearest<=1110,$"The playtest spawn is {nearest:F0} m from the nearest settlement edge");
                    Debug.Log($"Settlement spawn test found a dry site {nearest:F0} m from the nearest settlement edge");
                }
                var organic=settings.Copy();
                organic.buildingCatalogueVersion=2;
                bool verifiedBend=false;
                foreach(var site in atlas.Sites)
                {
                    var curved=new SurvivalSettlementLayout(terrain,organic,site);
                    if(!curved.TryBlock(0,0,out var first)||!curved.TryBlock(1,0,out var adjacent))continue;
                    var street=first.Streets[1];
                    var shared=adjacent.Streets[3];
                    Check(street.Id==shared.Id&&street.A==shared.A&&street.B==shared.B&&street.C==shared.C&&street.D==shared.D,
                        "Adjacent blocks share the entire canonical street curve");
                    for(int i=1;i<street.Segments(3);i++)
                    {
                        float t=i/(float)street.Segments(3);
                        verifiedBend|=(street.At(t)-Vector2.Lerp(street.A,street.D,t)).magnitude>.35f;
                        Check(curved.StreetCovers(street.Point(t).Float,0),"Road reservations cover each rendered curve sample");
                    }
                    if(verifiedBend)break;
                }
                Check(verifiedBend,"An organic street deviates visibly from a straight segment");
                var straight=settings.Copy();
                straight.buildingCatalogueVersion=SurvivalSettlementSettings.StraightStreetVersion;
                int straightLinks=0;
                foreach(var site in atlas.Sites)
                {
                    var grid=new SurvivalSettlementLayout(terrain,straight,site);
                    grid.VisitStreets(site.Direction,grid.Spacing*4,1,street=>
                    {
                        Check(!street.Curved&&(street.A.x==street.D.x||street.A.y==street.D.y),
                            "New city streets and collectors follow straight grid alignments");
                        straightLinks++;
                    });
                }
                Check(straightLinks>0,"New cities contain straight, connected street links");
                var city=new SurvivalSettlementSite
                {
                    Id=813,Direction=Vector3.up,Radius=1000,Size=SettlementSize.LargeCity,IsRegionalCentre=true
                };
                var oldCity=new SurvivalSettlementLayout(terrain,straight,city);
                var expanded=straight.Copy();
                expanded.buildingCatalogueVersion=SurvivalSettlementSettings.RoadFrontageVersion;
                expanded.buildingCatalogue=SettlementSeededCatalogue.Capture();
                var improvedCity=new SurvivalSettlementLayout(terrain,expanded,city);
                Check(SurvivalSettlementLayout.RoadFrontage(new[]{new SettlementStreet{Width=3.4f},
                    new SettlementStreet{Width=7},new SettlementStreet{Width=5},new SettlementStreet{Width=0}})==1,
                    "A main road takes precedence over a smaller street on either axis");
                var publicPlaces=new HashSet<SettlementPublicUse>();
                var fenceRoute=new List<SettlementPlot>();
                int oldTowers=0,newTowers=0;
                bool checkedGround=false,checkedTowerMesh=false;
                for(int z=-18;z<=18;z++)
                for(int x=-18;x<=18;x++)
                {
                    if(oldCity.TryBlock(x,z,out var previous))
                        foreach(var plot in previous.Plots)if(plot.TowerFloors>0)oldTowers++;
                    if(!improvedCity.TryBlock(x,z,out var improved))continue;
                    foreach(var plot in improved.Plots)
                    {
                        if(plot.HasBuilding&&plot.ImprovedParcel&&plot.Yard!=SettlementYard.None&&fenceRoute.Count<36)
                            fenceRoute.Add(plot);
                        if(plot.HasBuilding)
                        {
                            var frontage=improved.Streets[SurvivalSettlementLayout.RoadFrontage(improved.Streets)];
                            Vector3 along=(frontage.Point(1)-frontage.Point(0)).Float.normalized;
                            Check(Math.Abs(Vector3.Dot(plot.Rotation*Vector3.forward,along))<.01f,
                                "A building faces perpendicular to its highest-priority road");
                        }
                        if(plot.PublicUse!=SettlementPublicUse.None)
                        {
                            publicPlaces.Add(plot.PublicUse);
                            Check(plot.ImprovedParcel&&Array.Exists(improved.Streets,street=>street.Width>=5),
                                "Public facilities and open spaces front a collector road");
                        }
                        if(plot.TowerFloors>0)
                        {
                            newTowers++;
                            if(!checkedTowerMesh)
                            {
                                var original=plot;
                                original.ImprovedParcel=false;
                                var towerGeometry=new ModularGeometry();
                                new SurvivalSettlementArchitecture(original).AppendEnterableTower(towerGeometry,original);
                                int originalTriangles=towerGeometry.Triangles;
                                towerGeometry.Clear();
                                new SurvivalSettlementArchitecture(plot).AppendEnterableTower(towerGeometry,plot);
                                Check(towerGeometry.Triangles>0&&towerGeometry.Triangles<originalTriangles,
                                    "Larger tower facade modules reduce the geometry of the same tower");
                                checkedTowerMesh=true;
                            }
                        }
                        if(!checkedGround&&plot.HasBuilding&&plot.Yard!=SettlementYard.None&&
                            (plot.B-plot.A).magnitude>14&&(plot.D-plot.A).magnitude>14)
                        {
                            var parcel=new ModularGeometry();
                            SurvivalSettlementParcel.Append(parcel,plot,improvedCity,terrain,null);
                            Check(parcel.Triangles>0,"A yard produces its own ground, approach and boundary geometry");
                            int fullBoundary=parcel.Triangles;
                            var front=(plot.A+plot.B)*.5f;
                            var back=(plot.D+plot.C)*.5f;
                            var route=new SurvivalTransportRoute(0,1,1,SurvivalRouteClass.Railway,
                                new[]{improvedCity.ToDirection(front+(front-back)*2),improvedCity.ToDirection(back+(back-front)*2)},
                                new[]{false},new Vector2?[]{null});
                            var index=SurvivalRoadIndex.Build(new[]{route},terrain,CancellationToken.None);
                            var reservation=new SurvivalRoadReservation(index,atlas,expanded);
                            var reserved=new SurvivalSettlementLayout(terrain,expanded,city,reservation);
                            parcel.Clear();
                            SurvivalSettlementParcel.Append(parcel,plot,reserved,terrain,null);
                            int trimmed=parcel.Triangles;
                            var open=plot;
                            open.Yard=SettlementYard.None;
                            parcel.Clear();
                            SurvivalSettlementParcel.Append(parcel,open,reserved,terrain,null);
                            Check(trimmed<fullBoundary&&trimmed>parcel.Triangles,
                                "A regional railway removes crossing fence sections and preserves clear sections");
                            var boundary=SurvivalNetworkSession.SettlementBoundaryShape(1,plot,reserved,terrain,null,71);
                            Check(boundary!=null&&boundary.solids.Length>0,"The surviving fence has canonical collision geometry");
                            var boundaryContacts=new SurvivalContacts();
                            boundaryContacts.Put(boundary);
                            var prism=boundary.solids[0];
                            var spot=(prism.polygon[0]+prism.polygon[2])*.5f;
                            Check(boundaryContacts.RayBlocked(1,SurvivalTowerInterior.World(plot,new Vector3(spot.x,prism.bottom-.2f,spot.y)),
                                SurvivalTowerInterior.World(plot,new Vector3(spot.x,prism.top+.2f,spot.y))),
                                "Authoritative movement queries hit the surviving fence");
                            var pool=new SurvivalNetworkSession.SettlementContactPool();
                            var key=(plot.BuildingId,-2);
                            var rayStart=SurvivalTowerInterior.World(plot,new Vector3(spot.x,prism.bottom-.2f,spot.y));
                            var rayEnd=SurvivalTowerInterior.World(plot,new Vector3(spot.x,prism.top+.2f,spot.y));
                            pool.Begin();pool.Add(key,new[]{boundary});pool.End();
                            pool.Begin();pool.End();
                            Check(!pool.Index.RayBlocked(1,rayStart,rayEnd),"Leaving a parcel drops its active collision");
                            pool.Begin();bool reused=pool.Reuse(key);pool.End();
                            Check(reused&&pool.Index.RayBlocked(1,rayStart,rayEnd),"Re-entering a parcel restores the cached fence collision");
                            var stableId=SurvivalNetworkSession.SettlementContactPool.Id(plot.BuildingId,-2);
                            var firstPeer=SurvivalNetworkSession.SettlementBoundaryShape(1,plot,reserved,terrain,null,stableId);
                            var secondPeer=SurvivalNetworkSession.SettlementBoundaryShape(1,plot,reserved,terrain,null,stableId);
                            Check(firstPeer.id==secondPeer.id&&firstPeer.solids.Length==secondPeer.solids.Length,
                                "Independent prediction and authority generation agree on the fence identity and shape count");
                            for(int i=0;i<firstPeer.solids.Length;i++)
                            {
                                var a=firstPeer.solids[i];var b=secondPeer.solids[i];
                                Check(a.bottom==b.bottom&&a.top==b.top&&a.polygon.AsSpan().SequenceEqual(b.polygon),
                                    "Independent fence generation produces matching collision vertices");
                            }
                            var home=atlas.Sites[0].Direction;
                            var animalPoint=new Double3(home)*terrain.Radius;
                            var animal=new SurvivalNatureNode{id=73,kind="deer",home=new FramePose{body=1,
                                x=animalPoint.x,y=animalPoint.y,z=animalPoint.z}};
                            Check(reservation.WithinSettlement(animalPoint)&&!new SurvivalNatureRuntime.RoadNodeVisibility().Allows(animal,reservation),
                                "Saved wildlife with a home in a settlement is excluded");
                            checkedGround=true;
                        }
                    }
                }
                Check(publicPlaces.Count==6&&newTowers>oldTowers&&checkedGround&&checkedTowerMesh,
                    $"The new city distributes six public uses and expands its skyline ({publicPlaces.Count} uses, {oldTowers} to {newTowers} towers)");
                MeasureFenceContacts(fenceRoute,improvedCity,terrain);
                var farmSettings=settings.Copy();
                farmSettings.buildingCatalogueVersion=4;
                var fieldUses=new HashSet<SettlementFieldUse>();
                int farmyards=0,largeFields=0;
                foreach(var candidateSite in atlas.Sites)
                {
                    var layout=new SurvivalSettlementLayout(terrain,farmSettings,candidateSite);
                    layout.VisitFields(field=>
                    {
                        var centre=field.At(.5f,.5f);
                        Check(centre.magnitude>candidateSite.Radius*.45f,"Crop fields stay outside the built-up core");
                        var direction=layout.ToDirection(centre);
                        Check(layout.FieldCovers(direction,0),"Planted land reserves resources at "+centre);
                        Check(!layout.StreetCovers(direction,0),"Planted land excludes streets at "+centre);
                        fieldUses.Add(field.Use);
                        if((field.B-field.A).magnitude*(field.D-field.A).magnitude>2500)largeFields++;
                    });
                    if(candidateSite.Size<SettlementSize.Village||farmyards>6)continue;
                    var blocks=new List<SettlementBlock>();
                    layout.CollectBlocks(candidateSite.Direction,candidateSite.Radius+layout.Spacing,blocks);
                    foreach(var block in blocks)
                    {
                        if(block.Zoning!=SurvivalDistrict.Agriculture)continue;
                        Check(Array.Exists(block.Streets,street=>street.Exists),"Farmyards retain road frontage");
                        if(block.Plots.Length==2&&block.Plots[0].HasBuilding&&block.Plots[1].HasBuilding)
                        {
                            Check(block.Plots[0].Use==SettlementBuildingUse.Farmhouse,"An outbuilding shares the farmhouse yard");
                            farmyards++;
                        }
                    }
                }
                Check(largeFields>0&&fieldUses.Count==5&&farmyards>0,"The farm belt has large varied fields and occupied farmyards");
                var districtSettings=settings.Copy();
                districtSettings.buildingCatalogueVersion=3;
                var districtAtlas=SurvivalSettlementAtlas.Generate(terrain,districtSettings,CancellationToken.None);
                var districtGraph=SurvivalTransportGraph.Generate(terrain,districtSettings,districtAtlas,CancellationToken.None);
                Check(Array.Exists(districtGraph.Routes,route=>route.Class==SurvivalRouteClass.Railway),"Graded regional rail appears on the dry planet");
                Check(Array.Exists(districtGraph.Routes,route=>route.Class==SurvivalRouteClass.FreightYard),"Connected industrial sidings appear on the dry planet");
                var from=Vector3.up;
                var to=new Vector3(.001f,1,0).normalized;
                var bridgeRoute=new SurvivalTransportRoute(0,1,1,SurvivalRouteClass.Arterial,
                    new[]{from,to},new[]{false},new Vector2?[]{new Vector2(20,22)});
                var bridgeIndex=SurvivalRoadIndex.Build(new[]{bridgeRoute},terrain,CancellationToken.None);
                var bridgeDirection=bridgeIndex.Spans[0].Curve.Evaluate(.5);
                var bridgeSettings=new SurvivalRoadSettings();
                Check(bridgeIndex.BridgeContact(bridgeDirection*(terrain.Radius+21.6),.6f,bridgeSettings,out var deck)&&
                    Math.Abs(deck.position.Magnitude-terrain.Radius-21.25)<.02,"Headless contact finds the graded bridge deck");
                Check(!bridgeIndex.BridgeContact(bridgeDirection*(terrain.Radius+18),.6f,bridgeSettings,out _),
                    "A player under a bridge stays below the deck");
                var tunnelRoute=new SurvivalTransportRoute(0,1,2,SurvivalRouteClass.Arterial,
                    new[]{from,to},new[]{false},tunnelFloors:new Vector2?[]{new Vector2(-12,-10)});
                var tunnelIndex=SurvivalRoadIndex.Build(new[]{tunnelRoute},terrain,CancellationToken.None);
                Check(tunnelIndex.Tunnels.Length==1,"The route index retains the portal and collision volume");
                var tunnel=tunnelIndex.Tunnels[0];
                definition.transportContacts=tunnelIndex;
                var surface=new PlanetSurface(definition);
                var tunnelFeet=tunnel.Start+tunnel.Forward*(tunnel.Length*.5)+tunnel.Up*.08;
                var tunnelMesh=SurvivalRoadMesh.Build(tunnelIndex,bridgeSettings,tunnelFeet,null,CancellationToken.None);
                Check(tunnelMesh.Tunnels.Count==1&&tunnelMesh.Triangles[SurvivalRoadMesh.SurfaceBandCount].Count==6,
                    "The complete tunnel floor is uploaded with its terrain opening");
                Check(surface.TryTunnelFloor(tunnelFeet,.6f,out var interior)&&
                    Math.Abs(surface.WalkingFloor(tunnelFeet)-interior.position.Magnitude)<.001,"Walking uses the tunnel floor below the terrain");
                var outside=tunnelFeet+tunnel.Up*14;
                Check(!surface.TryTunnelFloor(outside,.6f,out _)&&
                    Math.Abs(surface.WalkingFloor(outside)-terrain.Radius)<.001,"Walking above a tunnel keeps the natural ground");
                var wall=tunnelFeet+tunnel.Right*(tunnel.HalfWidth+1);
                var stopped=surface.ConstrainTunnel(tunnelFeet,wall,.32f,1.8f,out var wallNormal);
                Check(tunnel.At(stopped).z<tunnel.HalfWidth&&Vector3.Dot(wallNormal,tunnel.Right.Float)<-.98f,
                    "Walkers and vehicles inside the liner cannot move through the walls");
                definition.transportContacts=null;
                var profiles = PlayerBuildingProfiles.Create(true);
                SettlementPlot candidate = default;
                var zones=new HashSet<SurvivalDistrict>();
                var wealths=new HashSet<SettlementWealth>();
                int multiple=0;
                foreach (var site in atlas.Sites)
                {
                    var layout = new SurvivalSettlementLayout(terrain,settings,site);
                    if(site.IsCapital)
                    {
                        int extent=Mathf.Min(120,Mathf.CeilToInt(site.Radius/layout.Spacing));
                        for(int z=-extent;z<=extent;z+=4)
                        for(int x=-extent;x<=extent;x+=4)
                        {
                            if(!layout.TryBlock(x,z,out var district))continue;
                            int occupiedPlots=0;
                            foreach(var lot in district.Plots)
                            {
                                if(!lot.HasBuilding)continue;
                                occupiedPlots++;
                                zones.Add(district.Zoning);
                                if(district.Zoning==SurvivalDistrict.Residential)wealths.Add(lot.Wealth);
                            }
                            if(occupiedPlots>1)multiple++;
                        }
                    }
                    if (!layout.TryBlock(0,0,out var block)) continue;
                    Check(block.Plots.Length>=1&&block.Plots.Length<=2,"Blocks have up to two street-facing lots");
                    if(block.Plots.Length==2)
                    {
                        var first=block.Plots[0];
                        var second=block.Plots[1];
                        Check(first.BuildingId!=second.BuildingId&&second.Available(id=>id!=first.BuildingId),
                            "Separate new lots can be claimed independently");
                        Check(first.WidthCells>=4&&first.DepthCells>=4&&second.WidthCells>=4&&second.DepthCells>=4,
                            "Split lots fit substantial buildings");
                    }
                    Check(layout.TryBlock(0,0,out var again) && block.Id == again.Id, "Stable layout address");
                    if (layout.TryBlock(1,0,out var east))
                        Check(block.Streets[1].Id == east.Streets[3].Id && block.Streets[1].From == east.Streets[3].From && block.Streets[1].To == east.Streets[3].To, "Shared street endpoints");
                    foreach (var plot in block.Plots)
                    {
                        if (!plot.HasBuilding) continue;
                        candidate = plot;
                        buildings++;
                        Check(plot.BuildingId!=plot.FormerBuildingId(0),"New lots are distinct from original plot identities");
                        Check(!plot.Available(id=>id!=plot.FormerBuildingId(3)),
                            "A claimed former quadrant reserves the unified plot");
                        var modules = SurvivalSettlementBlueprint.Build(plot,profiles);
                        var seen = new Dictionary<long,PlayerModuleRecord>();
                        var occupied = new HashSet<(long,int)>();
                        int entrance = 0;
                        foreach (var module in modules)
                        {
                            var profile = profiles[(int)module.kind];
                            if (profile.Door && module.open) entrance++;
                            if (module.parent == 0) Check(module.id == 1 && profile.Foundation,"One root foundation");
                            else
                            {
                                Check(seen.TryGetValue(module.parent,out var parent),"Parent exists before child");
                                Check(occupied.Add((module.parent,module.parentSocket)),"Unique structural socket");
                                var socket = profiles[(int)parent.kind].outputs[module.parentSocket];
                                var anchor = parent.position + Quaternion.Euler(0,parent.yaw,0)*socket.point;
                                bool joint = false;
                                foreach (var input in profile.inputs)
                                    joint |= socket.kind == input.kind && (module.position+Quaternion.Euler(0,module.yaw,0)*input.point-anchor).sqrMagnitude < .00001f;
                                Check(joint,"Modules attach to compatible socket positions");
                            }
                            seen.Add(module.id,module);
                        }
                        Check(entrance >= 1,"Walk-in building has an open door");
                    }
                }
                Check(buildings > 20,"Fixture includes a variety of occupied plots");
                Check(zones.Contains(SurvivalDistrict.Residential)&&zones.Contains(SurvivalDistrict.Commercial)&&
                    zones.Contains(SurvivalDistrict.Industrial)&&zones.Contains(SurvivalDistrict.OilAndGas)&&
                    zones.Contains(SurvivalDistrict.Agriculture),"The capital has all requested building districts");
                Check(wealths.Count==3,"Residential neighbourhoods include all three income levels");
                Check(multiple>0,"The capital includes blocks with two occupied lots");
                var draft=ScriptableObject.CreateInstance<SettlementBuildingDesign>();
                try
                {
                    var groups=new HashSet<SettlementBuildingGroup>();
                    var generatedLayouts=new HashSet<SettlementFootprint>();
                    var generatedParts=new HashSet<SettlementModuleKind>();
                    foreach(SettlementBuildingUse use in Enum.GetValues(typeof(SettlementBuildingUse)))
                    {
                        groups.Add(SettlementBuildingCatalog.GroupOf(use));
                        draft.Generate(use,425);
                        string generated=JsonUtility.ToJson(draft);
                        draft.Generate(use,425);
                        Check(JsonUtility.ToJson(draft)==generated,"A building type and seed reproduce the entire draft");
                        var mesh=draft.BuildPreviewMesh();
                        Check(mesh.vertexCount>0&&mesh.bounds.size.x>=9,"Designer previews every building type at full scale");
                        UnityEngine.Object.DestroyImmediate(mesh);
                        for(int seed=0;seed<20;seed++)
                        {
                            draft.Generate(use,seed);
                            generatedLayouts.Add(draft.footprint);
                            bool districtPart=false;
                            foreach(var module in draft.modules)
                                if(SettlementBuildingDesign.ModuleGroup(module.kind)==SettlementBuildingCatalog.GroupOf(use))
                                {
                                    generatedParts.Add(module.kind);
                                    districtPart=true;
                                }
                            Check(districtPart,"Each building type gets a generated district module");
                        }
                    }
                    Check(groups.Count==7&&generatedLayouts.Count==13,"Every district and footprint participates in random generation");
                    Check(generatedParts.Count==28,"Every district module participates in seeded generation");
                    var distinct=new HashSet<string>();
                    foreach(SettlementFootprint shape in Enum.GetValues(typeof(SettlementFootprint)))
                    {
                        draft.footprint=shape; draft.width=8; draft.depth=9; draft.upperStorey=true;
                        var plot=draft.Plot();
                        int occupied=0;
                        string signature="";
                        for(int z=0;z<plot.DepthCells;z++)
                            for(int x=0;x<plot.WidthCells;x++)
                            {
                                bool cell=plot.ContainsCell(x,z);
                                signature+=cell?"1":"0";
                                if(cell)occupied++;
                            }
                        var shell=SurvivalSettlementBlueprint.Build(plot,profiles);
                        Check(distinct.Add(signature),"Every footprint changes the structural silhouette");
                        Check(Array.FindAll(shell,module=>module.kind==PlayerModuleKind.FoundationSquare).Length==occupied,
                            "Every occupied footprint tile belongs to the structural shell");
                        Check(Array.Exists(shell,module=>profiles[(int)module.kind].Door),"Every footprint has a street-facing entrance");
                        if(plot.HasUpperStorey)
                            Check(Array.FindAll(shell,module=>module.kind==PlayerModuleKind.CeilingSquare).Length==occupied*2-1,
                                "The upper level stays connected around the stair opening");
                        foreach(SettlementRoof roofStyle in Enum.GetValues(typeof(SettlementRoof)))
                        {
                            draft.roof=roofStyle;
                            var roofMesh=draft.BuildPreviewMesh();
                            Check(roofMesh.vertexCount>0&&roofMesh.bounds.size.y>1,"Each roof renders on every footprint");
                            UnityEngine.Object.DestroyImmediate(roofMesh);
                        }
                    }
                    draft.Generate(SettlementBuildingUse.Villa,521);
                    var lockedLayout=draft.footprint;
                    var lockedRoof=draft.roof;
                    string previous=JsonUtility.ToJson(draft);
                    draft.Generate(SettlementBuildingUse.Villa,917,SettlementGenerationLocks.Layout|SettlementGenerationLocks.Roof);
                    Check(draft.footprint==lockedLayout&&draft.roof==lockedRoof&&JsonUtility.ToJson(draft)!=previous,
                        "Rerolling preserves locked layout and roof while varying other settings");
                    foreach(SettlementModuleKind kind in Enum.GetValues(typeof(SettlementModuleKind)))
                    {
                        if(kind==SettlementModuleKind.CustomMesh)continue;
                        var meshGeometry=new ModularGeometry();
                        SurvivalSettlementArchitecture.DrawModule(meshGeometry,new SettlementDesignModule
                            {kind=kind,size=SettlementBuildingDesign.ModuleDefaultSize(kind),colour=Color.white});
                        Check(meshGeometry.Triangles>=4,"Each built-in module produces visible mesh geometry");
                    }
                }
                finally { UnityEngine.Object.DestroyImmediate(draft); }
                var courtyard=new SettlementPlot { HasBuilding=true, WidthCells=6, DepthCells=6, UpperStorey=true,
                    District=SurvivalDistrict.Residential,Footprint=SettlementFootprint.Courtyard };
                var court=SurvivalSettlementBlueprint.Build(courtyard,profiles);
                Check(Array.FindAll(court,module=>module.kind==PlayerModuleKind.FoundationSquare).Length==30,
                    "A courtyard leaves six ground cells open");
                Check(Array.Exists(court,module=>module.kind==PlayerModuleKind.StairsStraight),
                    "An upper courtyard loop keeps its stair access");
                var twoStorey = candidate;
                twoStorey.WidthCells = twoStorey.DepthCells = 3;
                twoStorey.Footprint=SettlementFootprint.Rectangle;
                twoStorey.UpperStorey = true;
                var upstairs = SurvivalSettlementBlueprint.Build(twoStorey,profiles);
                var stair = Array.Find(upstairs,module=>module.kind==PlayerModuleKind.StairsStraight);
                Check(stair!=null && Math.Abs(stair.position.y-3)<.001f,"Two-storey blueprint places a stair on the ground floor");
                bool opening=true, landing=false, roof=false;
                foreach (var module in upstairs)
                {
                    if(module.kind!=PlayerModuleKind.CeilingSquare)continue;
                    var offset=module.position-stair.position;
                    if(Math.Abs(offset.y-3)<.001f)
                    {
                        opening &= Math.Abs(offset.x)>.001f || Math.Abs(offset.z)>.001f;
                        landing |= Math.Abs(offset.x)<.001f && Math.Abs(offset.z-3)<.001f;
                    }
                    if(offset.y>6)roof=true;
                }
                Check(opening&&landing&&roof,"Stair headroom, upper landing and roof remain connected");
                var world = new IndustrialWorld();
                var feet = candidate.Anchor + Double3.Rotate(candidate.Rotation,new Double3(0,3,candidate.DepthCells*1.5+1));
                world.Register(1,new FramePose{body=1,x=feet.x,y=feet.y,z=feet.z});
                string journal = Path.Combine(Path.GetDirectoryName(output),"claim-"+Guid.NewGuid().ToString("N")+".xml");
                using (var authority = new IndustrialAuthority(world,journal))
                {
                    authority.Save();
                    var storage = new PlayerBuildStorage();
                    Check(SurvivalSettlementConstruction.Claim(authority,1,1,storage,candidate,profiles,out var claimed)==null,"A nearby survival player claims a generated building");
                    Check(claimed.HasSettlementClaim(candidate.BuildingId) && claimed.playerBuildSites.Count==1,"The same operation records claim and editable modules");
                    Check(SurvivalSettlementConstruction.Claim(authority,1,1,claimed,candidate,profiles,out _)!=null,"The generated building cannot be claimed twice");
                    // Simulate removal of the last claimed module through the same projection.
                    claimed.playerBuildSites.Clear();
                    PlayerBuildProjection.Commit(authority,1,1,claimed,new List<ItemStack>(),false);
                }
                using (var reloaded = new IndustrialAuthority(IndustrialAuthority.Load(journal),journal))
                {
                    var store = new PlayerBuildAuthority(reloaded,_ => new PlanetSurface(definition)).Storage(1);
                    Check(store.HasSettlementClaim(candidate.BuildingId)&&store.playerBuildSites.Count==0,"Journal replay preserves a destroyed-building tombstone");
                }
                File.WriteAllText(output,$"{{\"status\":\"PASS\",\"assertions\":{checks},\"buildings\":{buildings}}}");
                Debug.Log($"Settlement layouts passed {checks} checks across {buildings} buildings");
            }
            finally { UnityEngine.Object.DestroyImmediate(definition); }
        }

        static void MeasureFenceContacts(List<SettlementPlot> route,SurvivalSettlementLayout layout,SurvivalSettlementTerrain terrain)
        {
            (double median,double p95,long bytes,int builds) Run(bool reuse)
            {
                var pool=new SurvivalNetworkSession.SettlementContactPool();
                var previousIndex=new SurvivalContacts();
                var samples=new double[route.Count*2];
                int builds=0;
                long allocated=GC.GetAllocatedBytesForCurrentThread();
                for(int step=0;step<samples.Length;step++)
                {
                    long start=System.Diagnostics.Stopwatch.GetTimestamp();
                    int centre=step<route.Count?step:samples.Length-step-1;
                    if(reuse)pool.Begin();
                    else previousIndex.Clear();
                    for(int i=Math.Max(0,centre-3);i<=Math.Min(route.Count-1,centre+3);i++)
                    {
                        var plot=route[i];
                        var key=(plot.BuildingId,-2);
                        if(reuse&&pool.Reuse(key))continue;
                        var shape=SurvivalNetworkSession.SettlementBoundaryShape(terrain.BodyId,plot,layout,terrain,null,
                            SurvivalNetworkSession.SettlementContactPool.Id(plot.BuildingId,-2));
                        builds++;
                        if(reuse)pool.Add(key,shape==null?Array.Empty<SurvivalContacts.Shape>():new[]{shape});
                        else if(shape!=null)previousIndex.Put(shape);
                    }
                    if(reuse)pool.End();
                    samples[step]=(System.Diagnostics.Stopwatch.GetTimestamp()-start)*1000.0/System.Diagnostics.Stopwatch.Frequency;
                }
                long bytes=GC.GetAllocatedBytesForCurrentThread()-allocated;
                Array.Sort(samples);
                return (samples[samples.Length/2],samples[(int)Math.Ceiling(samples.Length*.95)-1],bytes,builds);
            }
            Run(false);
            Run(true);
            var before=Run(false);
            var after=Run(true);
            if(after.builds!=route.Count||after.builds>=before.builds)
                throw new InvalidOperationException("The movement fixture did not reuse contact geometry");
            Debug.Log($"City fence movement fixture, {route.Count} parcels. Before median/p95 {before.median:F3}/{before.p95:F3} ms, {before.bytes} bytes, {before.builds} builds. After {after.median:F3}/{after.p95:F3} ms, {after.bytes} bytes, {after.builds} builds.");
        }
    }
}
#endif
