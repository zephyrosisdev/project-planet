using System;
using System.Collections.Generic;
using MassiveArmy.Industrial;
using MassiveArmy.Planetary;
using UnityEngine;

namespace MassiveArmy.Networking
{
    public sealed partial class SurvivalNetworkSession
    {
        readonly Dictionary<int,SurvivalSettlementGeneration> settlementAuthority = new Dictionary<int,SurvivalSettlementGeneration>();
        readonly Dictionary<int,long> settlementAccess = new Dictionary<int,long>();
        long settlementAccessClock;
        readonly Dictionary<long,SurvivalSettlementContacts> peerSettlementContacts = new Dictionary<long,SurvivalSettlementContacts>();
        readonly SurvivalSettlementContacts predictedSettlementContacts = new SurvivalSettlementContacts();
        readonly Dictionary<long,SurvivalSettlementClaim> receivedSettlementClaims = new Dictionary<long,SurvivalSettlementClaim>();
        readonly HashSet<ulong> receivedSettlementBuildings = new HashSet<ulong>();
        readonly Dictionary<int,(string json,List<(long id,FramePose pose,string payload)> records)> publishedSettlementClaims
            = new Dictionary<int,(string,List<(long,FramePose,string)>)>();
        readonly List<int> settlementSiteScratch = new List<int>();
        readonly List<SettlementBlock> settlementBlockScratch = new List<SettlementBlock>();

        internal static bool TrySettlementSpawn(PlanetSurface surface,SurvivalSettlementAtlas atlas,
            SurvivalRoadReservation roads,Vector3 preferred,out FramePose spawn)
        {
            spawn=default;
            if(atlas==null||atlas.Sites.Length==0||!surface.Definition.BreathableAt(0))return false;
            var sites=new List<int>();
            atlas.Nearest(preferred,Math.Min(16,atlas.Sites.Length),sites);
            float radius=surface.Definition.radius;
            // Prefer a wide flat berth for the starter ship. If the relief is
            // too rough for a berth, still find a safe pedestrian spawn.
            for(int pass=0;pass<2;pass++)
            foreach(int index in sites)
            {
                var site=atlas.Sites[index];
                var east=Vector3.Cross(Math.Abs(site.Direction.y)>.95f?Vector3.right:Vector3.up,site.Direction).normalized;
                var north=Vector3.Cross(site.Direction,east);
                for(int ring=0;ring<3;ring++)
                for(int spoke=0;spoke<24;spoke++)
                {
                    float angle=spoke*Mathf.PI/12;
                    float offset=(site.Radius+450+ring*325)/radius;
                    var direction=(site.Direction+(east*Mathf.Cos(angle)+north*Mathf.Sin(angle))*offset).normalized;
                    bool clear=true;
                    foreach(var other in atlas.Sites)
                        if(CubeSphere.ArcDistance(direction,other.Direction,radius)<other.Radius+300){clear=false;break;}
                    if(!clear)continue;
                    var point=surface.GetSurfacePositionPrecise(direction,.05);
                    if(!surface.Definition.BreathableAt((float)(point.Magnitude-radius))||
                        roads?.Covers(point,pass==0?210:5)==true)continue;
                    float low=float.PositiveInfinity,high=float.NegativeInfinity;
                    for(int x=-2;x<=2&&clear;x++)
                    for(int z=-2;z<=2;z++)
                    {
                        var sample=(direction+(east*x+north*z)*((pass==0?68:2)/radius)).normalized;
                        float height=surface.SampleHeight(sample);
                        low=Math.Min(low,height);high=Math.Max(high,height);
                        if(low<surface.Definition.oceanHeight+2||high-low>(pass==0?5:1.8f)){clear=false;break;}
                    }
                    if(!clear)continue;
                    spawn=new FramePose{body=surface.Definition.bodyId,x=point.x,y=point.y,z=point.z};
                    return true;
                }
            }
            return false;
        }

#if UNITY_SERVER
        async System.Threading.Tasks.Task PrepareSettlementSpawn(PlanetDefinition home)
        {
            var preferred=new Vector3(1,.12f,1.3f).normalized;
            Vector3 foothill=default,summit=default;
            bool visibleStart=home.terrainGeneration>=PlanetDefinition.FoothillStartTerrainVersion&&
                PlanetStartingRegion.TryVisibleStart(home,preferred,out foothill,out summit);
            if(visibleStart)preferred=foothill;
            var candidates=new List<PlanetDefinition>{home};
            var galaxy=universe.Galaxy;
            int homeNode=galaxy?.NodeFor(home)??-1;
            foreach(var body in universe.Bodies)
            {
                if(body==home||!body.BreathableAt(0)||!universe.Owns(body.bodyId,Config.instanceId))continue;
                int node=galaxy?.NodeFor(body)??-1;
                if(galaxy==null||homeNode>=0&&node>=0&&galaxy.Nodes[homeNode].system==galaxy.Nodes[node].system)
                    candidates.Add(body);
            }
            foreach(var body in candidates)
            {
                var generation=AuthoritySettlements(body);
                if(generation==null)continue;
                var deadline=DateTime.UtcNow.AddSeconds(90);
                while(generation.Atlas==null&&generation.Error==null&&DateTime.UtcNow<deadline)
                {
                    await System.Threading.Tasks.Task.Delay(50);
                    if(closing)return;
                    generation.Poll();
                }
                if(!TrySettlementSpawn(surfaces[body.bodyId],generation.Atlas,generation.Reservation,preferred,out var pose))continue;
                if(visibleStart&&(body!=home||!PlanetStartingRegion.VisibleSummit(home,new Vector3((float)pose.x,(float)pose.y,(float)pose.z).normalized,summit)))continue;
                settlementSpawn=pose;
                Debug.Log($"Settlement spawn ready on {body.displayName} (body {body.bodyId})");
                return;
            }
            if(visibleStart){
                var point=surfaces[home.bodyId].GetSurfacePositionPrecise(foothill,.05);
                spawnPose=new FramePose{body=home.bodyId,x=point.x,y=point.y,z=point.z};
                return;
            }
            var fallback=candidates.Find(body=>body.BreathableAt(0))??home;
            spawnPose=StartingRegion(surfaces[fallback.bodyId]);
            Debug.LogWarning($"No safe settlement spawn in the home system. New survivors will use the starting region on {fallback.displayName}.");
        }
#endif

        SurvivalSettlementGeneration AuthoritySettlements(PlanetDefinition definition)
        {
            if (definition.settlements?.enabled != true || definition.settlements.settlementCount <= 0 || !definition.BreathableAt(0)) return null;
            if (!settlementAuthority.TryGetValue(definition.bodyId,out var generation))
            {
                if (settlementAuthority.Count >= 8)
                {
                    int oldest = 0;
                    long touched = long.MaxValue;
                    foreach (var entry in settlementAccess)
                        if (entry.Value < touched) { oldest = entry.Key; touched = entry.Value; }
                    settlementAuthority[oldest].Dispose();
                    settlementAuthority.Remove(oldest);
                    settlementAccess.Remove(oldest);
                }
                generation = new SurvivalSettlementGeneration(definition,false);
                settlementAuthority.Add(definition.bodyId,generation);
            }
            settlementAccess[definition.bodyId] = ++settlementAccessClock;
            generation.Poll();
            return generation;
        }

        bool TryAuthorityRoadReservation(PlanetDefinition definition,out SurvivalRoadReservation reservation)
        {
            var source=AuthoritySettlements(definition);
            reservation=source?.Reservation;
            return source==null||reservation!=null||source.Error!=null;
        }

        void PrepareSettlementContacts(long actor, FramePose pose, PlanetSurface surface, bool server, SurvivalContacts contacts)
        {
            if (pose.frame != 0 || surface.Definition.settlements?.enabled != true) return;
            var point = new Double3(pose.x,pose.y,pose.z);
            if (server)
            {
                var source = AuthoritySettlements(surface.Definition);
                if (source?.Atlas == null) return;
                if (!peerSettlementContacts.TryGetValue(actor,out var cache))
                    peerSettlementContacts.Add(actor,cache = new SurvivalSettlementContacts());
                var storage = BuildingAuthority.Storage(pose.body);
                cache.Update(contacts,source,point,storage,storage.HasSettlementClaim,BuildingProfiles,surface.Definition.Edits);
            }
            else
            {
                var source = clientWorld?.SettlementGeneration;
                if (source?.Atlas != null && source.Terrain.BodyId == pose.body)
                    predictedSettlementContacts.Update(contacts,source,point,receivedSettlementClaims,SettlementClaimed,BuildingProfiles,surface.Definition.Edits);
            }
        }

        string ClaimSettlement(long id)
        {
            var actor = authority.World.Actor(id);
            if (actor == null || !surfaces.TryGetValue(actor.pose.body,out var surface)) return "Surface is unavailable";
            var source = AuthoritySettlements(surface.Definition);
            if (source?.Atlas == null) return "Settlement data is unavailable";
            var storage = BuildingAuthority.Storage(actor.pose.body);
            var point = new Double3(actor.pose.x,actor.pose.y,actor.pose.z);
            source.Atlas.Nearest(PlanetPrecisionPolicy.Direction(point),3,settlementSiteScratch);
            foreach (int index in settlementSiteScratch)
            {
                var site = source.Atlas.Sites[index];
                if (CubeSphere.ArcDistance(PlanetPrecisionPolicy.Direction(point),site.Direction,source.Terrain.Radius) > site.Radius+20) continue;
                var layout = new SurvivalSettlementLayout(source.Terrain,source.Settings,site,source.Reservation);
                if (!layout.TryGetNearbyPlot(point,settlementBlockScratch,out var plot,b => !storage.HasSettlementClaim(b))) continue;
                string error = SurvivalSettlementConstruction.Claim(authority,id,actor.pose.body,storage,plot,BuildingProfiles,out _);
                if (error == null) UpdateServerContacts();
                return error;
            }
            return "Move within construction reach of an unclaimed settlement building";
        }

        bool IntersectsGeneratedSettlement(int body, Double3 origin, Quaternion rotation, BuildSolid[] solids)
        {
            if (!surfaces.TryGetValue(body,out var surface)) return false;
            var source = AuthoritySettlements(surface.Definition);
            if (source?.Atlas == null) return false;
            var storage = BuildingAuthority.Storage(body);
            bool Visible(ulong id)=>!storage.HasSettlementClaim(id);
            var direction = PlanetPrecisionPolicy.Direction(origin);
            source.Atlas.Nearest(direction,4,settlementSiteScratch);
            foreach (int index in settlementSiteScratch)
            {
                var site = source.Atlas.Sites[index];
                if (CubeSphere.ArcDistance(direction,site.Direction,source.Terrain.Radius) > site.Radius+32) continue;
                var layout = new SurvivalSettlementLayout(source.Terrain,source.Settings,site,source.Reservation);
                layout.CollectBlocks(direction,32,settlementBlockScratch);
                foreach (var block in settlementBlockScratch)
                    foreach (var plot in block.Plots)
                    {
                        if (!plot.HasBuilding || !plot.Available(Visible) ||
                            SurvivalSettlementLayout.FootprintDistance(plot,origin) > 20) continue;
                        Quaternion inverse = Quaternion.Inverse(plot.Rotation);
                        var relative = Double3.Rotate(inverse,origin-plot.Anchor).Float;
                        if(plot.TowerFloors>0)
                        {
                            int floor=SurvivalTowerInterior.LevelAt(plot,relative.y);
                            for(int level=Math.Max(0,floor-1);level<=Math.Min(SurvivalTowerInterior.LevelCount(plot)-1,floor+1);level++)
                            {
                                var offset=Vector3.up*SurvivalTowerInterior.LevelY(plot,level);
                                foreach(var box in SurvivalTowerInterior.Build(plot,level,solidShell:true).Collision())
                                foreach(var solid in solids)
                                    if(PlayerBuildingProfiles.Overlap(solid,relative,inverse*rotation,SurvivalTowerInterior.Solid(box),offset,Quaternion.identity))return true;
                            }
                            continue;
                        }
                        foreach (var module in SurvivalSettlementBlueprint.Build(plot,BuildingProfiles))
                            foreach (var placed in BuildingProfiles[(int)module.kind].Shape(module.open))
                                foreach (var solid in solids)
                                    if (PlayerBuildingProfiles.Overlap(solid,relative,inverse*rotation,placed,module.position,
                                        Quaternion.Euler(0,module.yaw,0))) return true;
                    }
            }
            return false;
        }

        void PublishSettlementClaims()
        {
            foreach (var saved in authority.World.buildStates)
            {
                if (!publishedSettlementClaims.TryGetValue(saved.body,out var cache) || cache.json != saved.json)
                {
                    var records = new List<(long,FramePose,string)>();
                    foreach (var claim in BuildingAuthority.Storage(saved.body).settlementClaims ?? EmptyClaims)
                        records.Add((checked(-claim.site*8-3),new FramePose
                        { body=saved.body,x=claim.anchor.x,y=claim.anchor.y,z=claim.anchor.z },JsonUtility.ToJson(claim)));
                    publishedSettlementClaims[saved.body] = cache = (saved.json,records);
                }
                foreach (var record in cache.records)
                    AddEntity(record.id,"settlement-claim",record.pose,record.payload,2000);
            }
        }

        static readonly List<SurvivalSettlementClaim> EmptyClaims = new List<SurvivalSettlementClaim>();
        internal bool SettlementClaimed(ulong id) => receivedSettlementBuildings.Contains(id);
        internal int SettlementClaimCount => receivedSettlementBuildings.Count;

        void ReceiveSettlementClaims(SurvivalSnapshot snapshot)
        {
            bool changed = false;
            foreach (long id in snapshot.removed) changed |= receivedSettlementClaims.Remove(id);
            foreach (var entity in snapshot.changed)
                if (entity.kind == "settlement-claim")
                {
                    receivedSettlementClaims[entity.id] = JsonUtility.FromJson<SurvivalSettlementClaim>(entity.data);
                    changed = true;
                }
            if (changed)
            {
                receivedSettlementBuildings.Clear();
                foreach (var claim in receivedSettlementClaims.Values) receivedSettlementBuildings.Add(claim.building);
                clientWorld?.InvalidateSettlementView();
                predictedSettlementContacts.Invalidate();
            }
        }

        void ClearSettlementContacts()
        {
            foreach (var source in settlementAuthority.Values) source.Dispose();
            settlementAuthority.Clear();
            settlementAccess.Clear();
            peerSettlementContacts.Clear();
            receivedSettlementClaims.Clear();
            receivedSettlementBuildings.Clear();
            publishedSettlementClaims.Clear();
            predictedSettlementContacts.Invalidate();
        }

        internal sealed class SettlementContactPool
        {
            const int Capacity=256;
            readonly Dictionary<(ulong Building,int Part),SurvivalContacts.Shape[]> cached=new();
            readonly HashSet<(ulong Building,int Part)> active=new(), wanted=new();
            readonly List<(ulong Building,int Part)> removed=new();
            readonly Queue<(ulong Building,int Part)> order=new();
            internal readonly SurvivalContacts Index=new SurvivalContacts();

            internal void Begin()=>wanted.Clear();

            internal bool Reuse((ulong Building,int Part) key)
            {
                if(!cached.TryGetValue(key,out var shapes))return false;
                Activate(key,shapes);
                return true;
            }

            internal void Add((ulong Building,int Part) key,SurvivalContacts.Shape[] shapes)
            {
                cached.Add(key,shapes);
                order.Enqueue(key);
                Activate(key,shapes);
            }

            void Activate((ulong Building,int Part) key,SurvivalContacts.Shape[] shapes)
            {
                wanted.Add(key);
                if(active.Add(key))
                    foreach(var shape in shapes)Index.Put(shape);
            }

            internal void End()
            {
                removed.Clear();
                foreach(var key in active)if(!wanted.Contains(key))removed.Add(key);
                foreach(var key in removed)
                {
                    foreach(var shape in cached[key])Index.Remove(shape.id);
                    active.Remove(key);
                }
                for(int left=order.Count;cached.Count>Capacity&&left>0;left--)
                {
                    var key=order.Dequeue();
                    if(active.Contains(key))order.Enqueue(key);
                    else cached.Remove(key);
                }
            }

            internal void Clear()
            {
                Index.Clear(); cached.Clear(); active.Clear(); wanted.Clear(); removed.Clear(); order.Clear();
            }

            internal static long Id(ulong building,int part,int module=0)=>
                unchecked((long)(SurvivalSettlementTerrain.Derive(building,unchecked((uint)part),(uint)module)|0x8000000000000000UL));
        }

        // Per-peer neighbourhoods, copied into the current CPU query only. They do not
        // share the persisted/network entity-ID namespace or outlive their player.
        sealed class SurvivalSettlementContacts
        {
            readonly List<int> indices = new List<int>(4);
            readonly List<SettlementBlock> blocks = new List<SettlementBlock>();
            readonly SettlementContactPool pool = new SettlementContactPool();
            readonly Dictionary<int,SurvivalSettlementLayout> layouts=new();
            SurvivalSettlementGeneration generation;
            Double3 anchor;
            object revision;
            int body;
            int terrainRevision;
            bool ready;
            internal void Invalidate() => ready = false;

            internal void Update(SurvivalContacts contacts, SurvivalSettlementGeneration source, Double3 point,
                object state, Func<ulong,bool> claimed, PlayerModuleProfile[] profiles,PlanetTerrainEdits edits)
            {
                bool Visible(ulong id)=>!claimed(id);
                int planet = source.Terrain.BodyId;
                if (!ready || body != planet || !ReferenceEquals(generation,source) || !ReferenceEquals(revision,state) || (point-anchor).Magnitude > 12||terrainRevision!=edits.Revision)
                {
                    if(!ReferenceEquals(generation,source))
                    {
                        generation=source;
                        layouts.Clear();
                        pool.Clear();
                    }
                    else if(terrainRevision!=edits.Revision)pool.Clear();
                    ready = true; body = planet; anchor = point; revision = state;
                    terrainRevision=edits.Revision;
                    var elevation=edits.CaptureHeightModifier();
                    pool.Begin();
                    var direction = PlanetPrecisionPolicy.Direction(point);
                    if (point.Magnitude <= source.Terrain.Radius + source.Terrain.BaseHeight(direction) + 450)
                    {
                        source.Atlas.Nearest(direction,4,indices);
                        foreach (int i in indices)
                        {
                            var settlement = source.Atlas.Sites[i];
                            if (CubeSphere.ArcDistance(direction,settlement.Direction,source.Terrain.Radius) > settlement.Radius+96) continue;
                            if(!layouts.TryGetValue(i,out var layout))
                            {
                                if(layouts.Count>=16)layouts.Clear();
                                layouts.Add(i,layout=new SurvivalSettlementLayout(source.Terrain,source.Settings,settlement,source.Reservation));
                            }
                            layout.CollectBlocks(direction,72,blocks);
                            foreach (var block in blocks)
                                foreach (var plot in block.Plots)
                                {
                                    if (!plot.HasBuilding || !plot.Available(Visible)) continue;
                                    double distance=SurvivalSettlementLayout.FootprintDistance(plot,point);
                                    if(distance>80)continue;
                                    ulong building=plot.BuildingId;
                                    if(plot.ImprovedParcel&&plot.Yard!=SettlementYard.None&&distance<42&&!pool.Reuse((building,-2)))
                                    {
                                        var boundary=SettlementBoundaryShape(planet,plot,layout,source.Terrain,elevation,
                                            SettlementContactPool.Id(building,-2));
                                        pool.Add((building,-2),boundary==null?Array.Empty<SurvivalContacts.Shape>():new[]{boundary});
                                    }
                                    if(plot.TowerFloors>0)
                                    {
                                        if(distance<30)
                                        {
                                            int floor=SurvivalTowerInterior.LevelAt(plot,SurvivalTowerInterior.Local(plot,point).y);
                                            for(int level=Math.Max(0,floor-5);level<=Math.Min(SurvivalTowerInterior.LevelCount(plot)-1,floor+5);level++)
                                                if(!pool.Reuse((building,level)))
                                                    pool.Add((building,level),new[]{TowerFloorShape(planet,plot,level,SettlementContactPool.Id(building,level))});
                                        }
                                        continue;
                                    }
                                    if(pool.Reuse((building,-1)))continue;
                                    var site = new PlayerBuildSite { anchor=plot.Anchor,rotation=plot.Rotation };
                                    var modules=SurvivalSettlementBlueprint.Build(plot,profiles);
                                    var shell=new SurvivalContacts.Shape[modules.Length];
                                    for(int module=0;module<shell.Length;module++)
                                    {
                                        shell[module]=BuildingShape(body,site,modules[module],profiles[(int)modules[module].kind]);
                                        shell[module].id=SettlementContactPool.Id(building,-1,module);
                                    }
                                    pool.Add((building,-1),shell);
                                }
                        }
                    }
                    pool.End();
                }
                contacts.UseProceduralShapes(pool.Index);
            }
        }

        internal static SurvivalContacts.Shape SettlementBoundaryShape(int planet,SettlementPlot plot,
            SurvivalSettlementLayout layout,SurvivalSettlementTerrain terrain,Func<Double3,float,float> elevation,long id)
        {
            var solids=new List<BuildSolid>();
            float radius=0;
            SurvivalSettlementParcel.VisitBoundary(plot,layout,terrain,elevation,(centre,size,rotation)=>
            {
                var half=size*.5f;
                Vector2 Corner(float x,float z)
                {
                    var point=centre+rotation*new Vector3(x,0,z);
                    return new Vector2(point.x,point.z);
                }
                solids.Add(new BuildSolid(new[]{Corner(-half.x,-half.z),Corner(half.x,-half.z),
                    Corner(half.x,half.z),Corner(-half.x,half.z)},centre.y-half.y,centre.y+half.y));
                radius=Math.Max(radius,centre.magnitude+half.magnitude);
            },collision:true);
            return solids.Count==0?null:new SurvivalContacts.Shape{id=id,body=planet,origin=plot.Anchor,
                rotation=plot.Rotation,solids=solids.ToArray(),radius=radius};
        }

        internal static SurvivalContacts.Shape TowerFloorShape(int planet,SettlementPlot plot,int level,long id)
        {
            var floor=SurvivalTowerInterior.Build(plot,level,solidShell:true);
            var solids=new List<BuildSolid>();
            foreach(var box in floor.Collision())solids.Add(SurvivalTowerInterior.Solid(box));
            var ramps=new SurvivalContacts.Ramp[floor.Stairs.Count];
            for(int i=0;i<ramps.Length;i++)
            {
                var stair=floor.Stairs[i];
                ramps[i]=new SurvivalContacts.Ramp(stair.Left,stair.Right,SurvivalTowerInterior.Ramp.BackZ,
                    SurvivalTowerInterior.Ramp.FrontZ,stair.BackY,stair.FrontY);
            }
            float radius=PlayerBuildingProfiles.Grid*.5f*Mathf.Sqrt(plot.WidthCells*plot.WidthCells+plot.DepthCells*plot.DepthCells)+4;
            return new SurvivalContacts.Shape{id=id,body=planet,origin=SurvivalTowerInterior.World(plot,Vector3.up*SurvivalTowerInterior.LevelY(plot,level)),
                rotation=plot.Rotation,solids=solids.ToArray(),ramps=ramps,radius=radius};
        }
    }
}
