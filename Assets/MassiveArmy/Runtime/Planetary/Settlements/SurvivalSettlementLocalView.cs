using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Rendering;

namespace MassiveArmy.Planetary
{
    // The worker builds bounded neighbourhoods from immutable planet data. Unity meshes,
    // colliders and draw submission are owned by the active presentation on the main thread.
    internal sealed class SurvivalSettlementLocalView : IDisposable
    {
        internal const float MiddleRange=1500;
        const int MiddleStride=3,MiddleBlockLimit=144;
        const int DetailedShapeLimit=128;
        const int ParcelLimit=112;
        const int BoundaryMeshLimit=96;
        sealed class Snapshot
        {
            internal int Site;
            internal Vector2Int Centre;
            internal int Lod;
            internal Dictionary<Vector2Int,SettlementBlock> Blocks;
            internal Vector2Int MiddleCentre;
            internal Dictionary<Vector2Int,SettlementBlock> Middle;
        }

        sealed class Shape
        {
            internal PlayerModuleRecord[] Modules;
            internal Mesh Exterior, Collision;
            internal float HalfWidth, HalfDepth;
            internal SettlementPlot Plot;
            internal float Height;
            internal int LastUse;
            internal SurvivalSettlementArchitecture Architecture;
        }

        sealed class Slot
        {
            internal GameObject Object;
            internal MeshCollider Collider;
            internal ulong Id;
            internal int FloorBand=-1;
            internal Mesh TowerInterior,TowerContacts;
            internal MeshCollider BoundaryCollider;
            internal bool BoundaryAssigned;
            internal SettlementPlot TowerPlot;
        }

        readonly PlanetDevelopment world;
        readonly SurvivalSettlementTerrain terrain;
        readonly SurvivalSettlementSettings settings;
        readonly SurvivalSettlementAtlas atlas;
        readonly SurvivalRoadReservation roads;
        readonly Func<ulong,bool> visible;
        readonly float maxRadius, horizon, detail;
        readonly int blockLimit;
        readonly List<int> sites=new List<int>();
        readonly List<SettlementBlock> exactBlocks=new List<SettlementBlock>();
        readonly Dictionary<(int width,int depth,bool upper,int style,int variant,int margin,int towerFloors),Shape> shapes=new();
        readonly Dictionary<(int style,SettlementFootprint footprint,int width,int depth,SettlementRoof roof,int pitch,bool upper,int towerFloors),Mesh> proxies=new();
        readonly Dictionary<(Mesh mesh,bool casts),List<Matrix4x4>> batches=new Dictionary<(Mesh,bool),List<Matrix4x4>>();
        readonly Dictionary<ulong,(Mesh Mesh,int LastFrame)> parcelMeshes=new();
        readonly Dictionary<ulong,Mesh> boundaryMeshes=new();
        readonly Queue<ulong> boundaryOrder=new();
        readonly Dictionary<ulong,Slot> contacts=new Dictionary<ulong,Slot>();
        readonly HashSet<ulong> wantedContacts=new HashSet<ulong>();
        readonly List<ulong> released=new List<ulong>();
        readonly Stack<Slot> freeSlots=new Stack<Slot>();
        readonly Matrix4x4[] matrices=new Matrix4x4[511];
        readonly ModularGeometry geometry=new ModularGeometry();
        int parcelRevision=-1;
        int boundaryRevision=-1;
        readonly CancellationTokenSource lifetime=new CancellationTokenSource();
        readonly List<SettlementPlot> nearPlots=new List<SettlementPlot>();
        readonly HashSet<ulong> submitted=new HashSet<ulong>();
        PlayerModuleProfile[] profiles;
        Material material;
        Mesh liftDoor;
        Snapshot snapshot;
        Task<Snapshot> pending;
        int requestedSite=-1, layoutSite=-1, requestedLod=4;
        float activeHorizon;
        Vector2Int requestedCell;
        SurvivalSettlementLayout layout;
        double nextSurvey;
        Double3 lastEye;
        bool haveEye;
        internal int VisibleBuildings {get;private set;}
        internal int MiddleBuildings {get;private set;}
        internal bool Submitted(ulong id)=>submitted.Contains(id);
        internal int CollisionBuildings => contacts.Count;
        internal float SubmissionRange {get;private set;}

        internal SurvivalSettlementLocalView(PlanetDevelopment world, SurvivalSettlementTerrain terrain,
            SurvivalSettlementSettings settings, SurvivalSettlementAtlas atlas, SurvivalRoadReservation roads,Func<ulong,bool> visible=null)
        {
            this.world=world; this.terrain=terrain; this.settings=settings; this.atlas=atlas; this.roads=roads; this.visible=visible;
            var config=settings.demographics??new SurvivalSettlementDemographics();
            detail=config.interiorDistanceMetres;
            horizon=config.proxyDistanceMetres;
            blockLimit=config.maximumStreamedBlocks;
            foreach (var site in atlas.Sites) maxRadius=Math.Max(maxRadius,site.Radius);
        }

        int FindSite(Vector3 direction, float margin)
        {
            atlas.Nearby(direction,maxRadius+margin,sites);
            int best=-1;
            float bestGap=margin;
            foreach(int i in sites)
            {
                var site=atlas.Sites[i];
                float gap=CubeSphere.ArcDistance(direction,site.Direction,terrain.Radius)-site.Radius;
                if (gap<bestGap) { best=i; bestGap=gap; }
            }
            return best;
        }

        SurvivalSettlementLayout Layout(int i)
        {
            if (layoutSite!=i)
            {
                layoutSite=i;
                layout=new SurvivalSettlementLayout(terrain,settings,atlas.Sites[i],roads);
            }
            return layout;
        }

        internal void Invalidate()
        {
            contactSite=-1;
            nextSurvey=0;
            wantedContacts.Clear();
            foreach(var entry in contacts) if(visible?.Invoke(entry.Key)!=false) wantedContacts.Add(entry.Key);
            ReleaseMissing();
        }

        internal void Tick(float cosmeticScale=1,SurvivalSettlementDistantView distant=null)
        {
            VisibleBuildings=0;
            MiddleBuildings=0;
            submitted.Clear();
            SubmissionRange=0;
            if (world.View==null) return;
            requestedLod=Mathf.Clamp(Mathf.RoundToInt(Mathf.Clamp(cosmeticScale,.55f,1)*4),2,4);
            activeHorizon=Math.Max(detail+35,horizon*requestedLod*.25f);
            var eye=world.RenderToBody(world.View.transform.position);
            var direction=PlanetPrecisionPolicy.Direction(eye);
            double travel=haveEye?(eye-lastEye).Magnitude:double.PositiveInfinity;
            if (pending!=null && pending.IsCompleted)
            {
                if (pending.IsCompletedSuccessfully) snapshot=pending.Result;
                else if (pending.IsFaulted) UnityEngine.Debug.LogException(pending.Exception.GetBaseException());
                pending=null;
            }
            // Re-evaluate immediately after a teleport and at a low cadence while stationary.
            if (travel>15 || Time.unscaledTimeAsDouble>=nextSurvey)
            {
                double now=Time.unscaledTimeAsDouble;
                double elapsed=Math.Max(.016,now-(nextSurvey-.2));
                var displacement=eye-lastEye;
                bool predict=haveEye&&travel>=4&&travel/elapsed>=18&&travel<180;
                lastEye=eye; haveEye=true;
                nextSurvey=now+.2;
                requestedSite=FindSite(direction,MiddleRange);
                if (requestedSite>=0)
                {
                    var site=atlas.Sites[requestedSite];
                    if (Math.Abs(eye.Magnitude-terrain.Radius-site.Elevation)>MiddleRange+Math.Min(site.Radius,2500)) requestedSite=-1;
                    else
                    {
                        var local=Layout(requestedSite);
                        requestedCell=local.BlockAt(direction);
                        if(predict)
                        {
                            var ahead=PlanetPrecisionPolicy.Direction(eye+displacement*Math.Min(.4/elapsed,local.Spacing/travel));
                            var offset=local.BlockAt(ahead)-requestedCell;
                            requestedCell+=new Vector2Int(Mathf.Clamp(offset.x,-1,1),Mathf.Clamp(offset.y,-1,1));
                        }
                    }
                }
            }
            if (requestedSite<0)
            {
                if (contacts.Count>0) { wantedContacts.Clear(); ReleaseMissing(); }
                snapshot=null;
                return;
            }
            if (pending==null && (snapshot==null || snapshot.Site!=requestedSite || snapshot.Centre!=requestedCell || snapshot.Lod!=requestedLod))
            {
                int index=requestedSite;
                int lod=requestedLod;
                float distance=activeHorizon;
                var centre=requestedCell;
                var local=Layout(index);
                var previous=snapshot?.Site==index?snapshot:null;
                var token=lifetime.Token;
                pending=Task.Run(()=>Generate(local,index,centre,previous,lod,distance,token),token);
            }

            if (!world.NetworkPresentation||settings.buildingCatalogueVersion>=5) UpdateContacts(eye,direction,travel);
            bool hasSnapshot=snapshot?.Site==requestedSite;
            if(!hasSnapshot&&contacts.Count==0)return;
            Draw(eye,hasSnapshot,distant?.CoversSite(requestedSite)!=true);
        }

        Snapshot Generate(SurvivalSettlementLayout local,int index,Vector2Int centre,Snapshot previous,int lod,float distance,CancellationToken token)
        {
            var blocks=new Dictionary<Vector2Int,SettlementBlock>();
            int rings=Mathf.CeilToInt(distance/local.Spacing)+1;
            int visited=0;
            for(int radius=0; radius<=rings && visited<blockLimit; radius++)
                for(int z=-radius; z<=radius && visited<blockLimit; z++)
                    for(int x=-radius; x<=radius && visited<blockLimit; x++)
                    {
                        if(Math.Max(Math.Abs(x),Math.Abs(z))!=radius) continue;
                        token.ThrowIfCancellationRequested();
                        var key=centre+new Vector2Int(x,z);
                        visited++;
                        SettlementBlock block=null;
                        if(previous==null || !previous.Blocks.TryGetValue(key,out block)) local.TryBlock(key.x,key.y,out block);
                        // Cache empty cells too. They are bounded by the same neighbourhood.
                        blocks.Add(key,block);
                    }
            var middleCentre=new Vector2Int(Mathf.RoundToInt(centre.x/(float)MiddleStride)*MiddleStride,
                Mathf.RoundToInt(centre.y/(float)MiddleStride)*MiddleStride);
            var middle=previous?.Middle;
            if(middle==null||previous.MiddleCentre!=middleCentre)
            {
                var retained=middle;
                middle=new Dictionary<Vector2Int,SettlementBlock>();
                int middleRings=Mathf.CeilToInt(MiddleRange/(local.Spacing*MiddleStride))+1;
                for(int r=0;r<=middleRings&&middle.Count<MiddleBlockLimit;r++)
                for(int z=-r;z<=r&&middle.Count<MiddleBlockLimit;z++)
                for(int x=-r;x<=r&&middle.Count<MiddleBlockLimit;x++)
                {
                    if(Math.Max(Math.Abs(x),Math.Abs(z))!=r)continue;
                    token.ThrowIfCancellationRequested();
                    var key=middleCentre+new Vector2Int(x*MiddleStride,z*MiddleStride);
                    if(!blocks.TryGetValue(key,out var block) &&
                        (retained==null||!retained.TryGetValue(key,out block)))local.TryBlock(key.x,key.y,out block);
                    middle.Add(key,block);
                }
            }
            return new Snapshot{Site=index,Centre=centre,Lod=lod,Blocks=blocks,MiddleCentre=middleCentre,Middle=middle};
        }

        internal bool TryGetNearbyPlot(Double3 point,out SettlementPlot result)
        {
            result=default;
            var direction=PlanetPrecisionPolicy.Direction(point);
            int index=FindSite(direction,PlayerBuildingProfiles.Reach+20);
            if(index<0) return false;
            return Layout(index).TryGetNearbyPlot(point,exactBlocks,out result,visible);
        }

        Double3 contactEye;
        int contactSite=-1;
        void UpdateContacts(Double3 eye, Vector3 direction, double travel)
        {
            // Resolve gameplay range directly on arrival, without waiting for a visual worker.
            var active=Layout(requestedSite);
            if(!world.NetworkPresentation&&boundaryRevision!=world.definition.Edits.Revision)
            {
                ClearBoundaryMeshes();
                boundaryRevision=world.definition.Edits.Revision;
            }
            if(contactSite!=requestedSite || (eye-contactEye).Magnitude>4 || travel>80)
            {
                contactEye=eye; contactSite=requestedSite;
                nearPlots.Clear();
                if(Math.Abs(eye.Magnitude-terrain.Radius-terrain.BaseHeight(direction))<(settings.buildingCatalogueVersion>=5?160:45))
                {
                    active.CollectBlocks(direction,28,exactBlocks);
                    foreach(var block in exactBlocks) foreach(var p in block.Plots)
                        if(p.HasBuilding&&(!world.NetworkPresentation||p.TowerFloors>0)&&
                            SurvivalSettlementLayout.FootprintDistance(p,eye)<(p.TowerFloors>0?12:30))nearPlots.Add(p);
                }
            }
            wantedContacts.Clear();
            foreach(var p in nearPlots)
            {
                if(!p.Available(visible))continue;
                wantedContacts.Add(p.BuildingId);
                if(!contacts.TryGetValue(p.BuildingId,out var slot))
                {
                    slot=freeSlots.Count>0?freeSlots.Pop():NewSlot();
                    slot.Id=p.BuildingId;
                    contacts.Add(slot.Id,slot);
                    slot.Object.SetActive(true);
                    if(p.TowerFloors==0)
                    {
                        var shape=Building(p);
                        if(shape.Collision==null)shape.Collision=BuildMesh(shape,true);
                        slot.Collider.sharedMesh=shape.Collision;
                    }
                }
                slot.Object.transform.SetPositionAndRotation(world.RenderBodyPosition(p.Anchor),p.Rotation);
                if(!world.NetworkPresentation&&p.ImprovedParcel&&p.Yard!=SettlementYard.None&&!slot.BoundaryAssigned)
                {
                    if(!boundaryMeshes.TryGetValue(p.BuildingId,out var mesh))
                    {
                        geometry.Clear();
                        SurvivalSettlementParcel.VisitBoundary(p,active,terrain,world.definition.Edits.CaptureHeightModifier(),
                            (centre,size,rotation)=>geometry.Box(centre,size,Color.white,rotation),collision:true);
                        mesh=geometry.Triangles==0?null:geometry.Build("Settlement fence contacts");
                        boundaryMeshes.Add(p.BuildingId,mesh);
                        boundaryOrder.Enqueue(p.BuildingId);
                    }
                    if(mesh!=null)
                    {
                        if(slot.BoundaryCollider==null)slot.BoundaryCollider=slot.Object.AddComponent<MeshCollider>();
                        slot.BoundaryCollider.sharedMesh=mesh;
                    }
                    slot.BoundaryAssigned=true;
                }
                if(p.TowerFloors>0)
                {
                    int level=SurvivalTowerInterior.LevelAt(p,SurvivalTowerInterior.Local(p,eye).y-1.6f);
                    int band=level/2;
                    int last=SurvivalTowerInterior.LevelCount(p)-1;
                    if(slot.FloorBand<0||level<Math.Max(0,slot.FloorBand*2-1)||
                        level>Math.Min(last,slot.FloorBand*2+2))UploadTowerBand(slot,p,band);
                }
            }
            ReleaseMissing();
            for(int left=boundaryOrder.Count;boundaryMeshes.Count>BoundaryMeshLimit&&left>0;left--)
            {
                ulong id=boundaryOrder.Dequeue();
                if(contacts.ContainsKey(id))boundaryOrder.Enqueue(id);
                else if(boundaryMeshes.Remove(id,out var mesh))ArmyLifetime.Destroy(mesh);
            }
        }

        void ClearBoundaryMeshes()
        {
            foreach(var slot in contacts.Values)
            {
                if(slot.BoundaryCollider!=null)slot.BoundaryCollider.sharedMesh=null;
                slot.BoundaryAssigned=false;
            }
            foreach(var mesh in boundaryMeshes.Values)ArmyLifetime.Destroy(mesh);
            boundaryMeshes.Clear();
            boundaryOrder.Clear();
        }

        void UploadTowerBand(Slot slot,SettlementPlot plot,int band)
        {
            int first=Math.Max(0,band*2-2),last=Math.Min(SurvivalTowerInterior.LevelCount(plot)-1,band*2+3);
            geometry.Clear();
            for(int level=first;level<=last;level++)SurvivalTowerInterior.DrawFloor(geometry,plot,level,false);
            ArmyLifetime.Destroy(slot.TowerInterior);
            slot.TowerInterior=geometry.Build("Tower interior floors");
            slot.TowerInterior.UploadMeshData(true);
            if(!world.NetworkPresentation)
            {
                geometry.Clear();
                for(int level=first;level<=last;level++)SurvivalTowerInterior.DrawFloor(geometry,plot,level,true);
                var previous=slot.TowerContacts;
                slot.TowerContacts=geometry.Build("Tower interior contacts");
                slot.Collider.sharedMesh=slot.TowerContacts;
                ArmyLifetime.Destroy(previous);
            }
            slot.FloorBand=band;
            slot.TowerPlot=plot;
        }

        static void ClearTowerBand(Slot slot)
        {
            ArmyLifetime.Destroy(slot.TowerInterior);
            ArmyLifetime.Destroy(slot.TowerContacts);
            slot.TowerInterior=slot.TowerContacts=null;
            slot.FloorBand=-1;
        }

        Slot NewSlot()
        {
            var go=new GameObject("Nearby procedural building contact");
            go.transform.SetParent(world.transform,false);
            return new Slot{Object=go,Collider=go.AddComponent<MeshCollider>()};
        }

        void ReleaseMissing()
        {
            released.Clear();
            foreach(var pair in contacts) if(!wantedContacts.Contains(pair.Key)) released.Add(pair.Key);
            foreach(ulong id in released)
            {
                var slot=contacts[id]; contacts.Remove(id);
                slot.Object.SetActive(false); slot.Collider.sharedMesh=null;
                if(slot.BoundaryCollider!=null)slot.BoundaryCollider.sharedMesh=null;
                slot.BoundaryAssigned=false;
                ClearTowerBand(slot);
                if(freeSlots.Count<8) freeSlots.Push(slot);
                else ArmyLifetime.Destroy(slot.Object);
            }
        }

        Shape Building(SettlementPlot plot)
        {
            var architecture=new SurvivalSettlementArchitecture(plot);
            var key=(plot.WidthCells,plot.DepthCells,plot.HasUpperStorey,SurvivalSettlementArchitecture.Key(plot),
                plot.Design?.Id??0,plot.AddonMargin,plot.TowerFloors);
            if(shapes.TryGetValue(key,out var shape)){shape.LastUse=Time.frameCount;return shape;}
            profiles??=PlayerBuildingProfiles.Create(true);
            shape=new Shape{Modules=plot.TowerFloors>0?Array.Empty<PlayerModuleRecord>():SurvivalSettlementBlueprint.Build(plot,profiles),
                Plot=plot,LastUse=Time.frameCount,
                HalfWidth=plot.WidthCells*PlayerBuildingProfiles.Grid*.5f,
                HalfDepth=plot.DepthCells*PlayerBuildingProfiles.Grid*.5f,Height=plot.WallHeight,Architecture=architecture};
            shapes.Add(key,shape);
            if(shapes.Count>DetailedShapeLimit)
            {
                var evict=key;
                int oldest=Time.frameCount;
                foreach(var item in shapes)
                {
                    if(item.Value.LastUse>=oldest)continue;
                    bool used=false;
                    if(item.Value.Collision!=null)
                        foreach(var contact in contacts.Values)
                            if(contact.Collider.sharedMesh==item.Value.Collision){used=true;break;}
                    if(!used){evict=item.Key;oldest=item.Value.LastUse;}
                }
                if(oldest<Time.frameCount)
                {
                    var stale=shapes[evict];
                    if(stale.Exterior!=null){RemoveBatches(stale.Exterior);ArmyLifetime.Destroy(stale.Exterior);}
                    ArmyLifetime.Destroy(stale.Collision);
                    shapes.Remove(evict);
                }
            }
            return shape;
        }

        Mesh BuildMesh(Shape shape, bool collision)
        {
            geometry.Clear();
            if(shape.Plot.TowerFloors>0)
            {
                shape.Architecture.AppendEnterableTower(geometry,shape.Plot);
                var exterior=geometry.Build("Glazed tower shell");
                exterior.UploadMeshData(true);
                return exterior;
            }
            foreach(var module in shape.Modules)
            {
                var rotation=Quaternion.Euler(0,module.yaw,0);
                var profile=profiles[(int)module.kind];
                if(collision)PlayerBuildingWorld.Append(profile,module.open,true,module.position,rotation,geometry);
                else SurvivalSettlementArchitecture.AppendShell(geometry,profile,module,shape.Architecture.Wall);
                if(collision || module.kind!=PlayerModuleKind.Wall ||
                    Mathf.Abs(module.position.x)<shape.HalfWidth-.01f && Mathf.Abs(module.position.z)<shape.HalfDepth-.01f)continue;
                var forward=rotation*Vector3.forward;
                bool lit=(module.id+(int)(shape.HalfWidth+shape.HalfDepth))%3!=0;
                var pane=shape.Architecture.Glass;
                pane.a=lit?.72f:.12f;
                bool broad=shape.Architecture.District==SurvivalDistrict.Commercial||
                    shape.Architecture.District==SurvivalDistrict.Agriculture||shape.Architecture.Wealth==SettlementWealth.Affluent;
                var window=module.position+Vector3.up*1.73f+forward*.061f;
                geometry.Box(window,new Vector3(broad?2.10f:1.22f,broad?1.37f:.81f,.018f),pane,rotation);
                geometry.Box(window-Vector3.up*(broad?.71f:.43f),new Vector3(broad?2.24f:1.35f,.10f,.055f),shape.Architecture.Trim,rotation);
            }
            if(!collision)
            {
                if(shape.Plot.Design!=null&&shape.Plot.TowerFloors==0)shape.Architecture.AddSeededExterior(geometry,shape.Plot);
                else shape.Architecture.AddExterior(geometry,shape.Plot);
            }
            var mesh=geometry.Build(collision?"Settlement modular walkable shell":"Settlement modular building exterior and interior");
            if(!collision) mesh.UploadMeshData(true);
            return mesh;
        }

        void EnsureArt()
        {
            if(material!=null) return;
            material=new Material(Resources.Load<Material>("MassiveArmy/ColonyPrototypes/SettlementInstanced")) {name="Procedural settlement architecture"};
            material.SetFloat("_SettlementNightEmission",1);
        }

        internal Mesh Proxy(SettlementPlot plot,bool distant=false)
        {
            if(distant)plot.Footprint=SettlementFootprint.Rectangle;
            var key=(SurvivalSettlementArchitecture.Key(plot),plot.Footprint,
                distant?0:plot.WidthCells,distant?0:plot.DepthCells,plot.Design?.Roof??SettlementRoof.ByBuildingType,
                distant?0:SurvivalSettlementArchitecture.PitchStep(plot),!distant&&plot.HasUpperStorey,distant?0:plot.TowerFloors);
            if(!proxies.TryGetValue(key,out var mesh))proxies.Add(key,mesh=new SurvivalSettlementArchitecture(plot).BuildProxy(plot,distant));
            return mesh;
        }

        void Draw(Double3 eye,bool hasSnapshot,bool useMiddle)
        {
            EnsureArt();
            foreach(var group in batches.Values) group.Clear();
            bool uploaded=false;
            int parcelUploads=0;
            SubmissionRange=hasSnapshot?(useMiddle?MiddleRange:activeHorizon):0;
            var claims=world.SettlementClaims();
            var isVisible=claims.Count==0?null:visible;
            foreach(var slot in contacts.Values)
            {
                if(slot.TowerInterior==null)continue;
                var plot=slot.TowerPlot;
                double distance=(eye-plot.Anchor).Magnitude;
                SubmissionRange=Math.Max(SubmissionRange,(float)distance);
                var shape=Building(plot);
                if(shape.Exterior==null){shape.Exterior=BuildMesh(shape,false);uploaded=true;}
                var transform=slot.Object.transform.localToWorldMatrix;
                // An occupied tower always has a hollow shell and its interior, even on a LOD transition.
                if(submitted.Add(plot.BuildingId))
                {
                    Add(shape.Exterior,transform);
                    VisibleBuildings++;
                }
                Add(slot.TowerInterior,transform);
                DrawTowerDoors(slot,transform);
            }
            if(hasSnapshot)
            {
                var local=Layout(snapshot.Site);
                if(parcelRevision!=world.definition.Edits.Revision)
                {
                    ClearParcels();
                    parcelRevision=world.definition.Edits.Revision;
                }
                Func<Double3,float,float> edits=null;
            foreach(var block in snapshot.Blocks.Values)
            {
                if(block==null) continue;
                foreach(var plot in block.Plots)
                {
                    if(!plot.HasBuilding&&!plot.HasPublicSpace||!plot.Available(isVisible))continue;
                    double distance=(eye-plot.Anchor).Magnitude;
                    if(plot.ImprovedParcel&&distance<(plot.HasPublicSpace?280:115))
                    {
                        if(!parcelMeshes.TryGetValue(plot.Id,out var parcel)&&parcelUploads<2)
                        {
                            edits??=world.definition.Edits.CaptureHeightModifier();
                            parcel=(BuildParcel(plot,local,edits),Time.frameCount);
                            parcelUploads++;
                        }
                        if(parcel.Mesh!=null)
                        {
                            parcelMeshes[plot.Id]=(parcel.Mesh,Time.frameCount);
                            Add(parcel.Mesh,Matrix4x4.TRS(world.RenderBodyPosition(plot.Anchor),plot.Rotation,Vector3.one),false);
                        }
                    }
                    if(!plot.HasBuilding||submitted.Contains(plot.BuildingId))continue;
                    if(distance>activeHorizon) continue;
                    VisibleBuildings++;
                    submitted.Add(plot.BuildingId);
                    var render=world.RenderBodyPosition(plot.Anchor);
                    if(plot.TowerFloors==0&&distance<detail)
                    {
                        var shape=Building(plot);
                        if(shape.Exterior==null && !uploaded) { shape.Exterior=BuildMesh(shape,false); uploaded=true; }
                        if(shape.Exterior!=null)
                        {
                            Add(shape.Exterior,Matrix4x4.TRS(render,plot.Rotation,Vector3.one));
                            continue;
                        }
                    }
                    DrawProxy(plot,render);
                }
            }
            }
            if(hasSnapshot&&useMiddle)
            foreach(var block in snapshot.Middle.Values)
            {
                if(block==null)continue;
                foreach(var plot in block.Plots)
                {
                    if(!plot.HasBuilding||!plot.Available(isVisible)||
                        (eye-plot.Anchor).Magnitude>MiddleRange||!submitted.Add(plot.BuildingId))continue;
                    DrawProxy(plot,world.RenderBodyPosition(plot.Anchor));
                    MiddleBuildings++;
                }
            }
            var parameters=new RenderParams(material) { camera=world.View,receiveShadows=true,
                worldBounds=new Bounds(world.View.transform.position,Vector3.one*(MiddleRange*2+100)) };
            foreach(var pair in batches)
            {
                parameters.shadowCastingMode=pair.Key.casts?ShadowCastingMode.On:ShadowCastingMode.Off;
                var instances=pair.Value;
                for(int offset=0;offset<instances.Count;offset+=matrices.Length)
                {
                    int count=Math.Min(matrices.Length,instances.Count-offset);
                    instances.CopyTo(offset,matrices,0,count);
                    Graphics.RenderMeshInstanced(parameters,pair.Key.mesh,0,matrices,count);
                }
            }
        }

        Mesh BuildParcel(SettlementPlot plot,SurvivalSettlementLayout local,Func<Double3,float,float> edits)
        {
            if(parcelMeshes.Count>=ParcelLimit)
            {
                ulong oldest=0;
                int frame=Time.frameCount;
                foreach(var parcel in parcelMeshes)
                {
                    if(parcel.Value.LastFrame>=frame)continue;
                    oldest=parcel.Key;
                    frame=parcel.Value.LastFrame;
                }
                if(frame==Time.frameCount)return null;
                var stale=parcelMeshes[oldest].Mesh;
                RemoveBatches(stale);
                ArmyLifetime.Destroy(stale);
                parcelMeshes.Remove(oldest);
            }
            geometry.Clear();
            SurvivalSettlementParcel.Append(geometry,plot,local,terrain,edits);
            var mesh=geometry.Build("Settlement parcel and street access");
            mesh.UploadMeshData(true);
            return mesh;
        }

        void ClearParcels()
        {
            foreach(var parcel in parcelMeshes.Values)
            {
                RemoveBatches(parcel.Mesh);
                ArmyLifetime.Destroy(parcel.Mesh);
            }
            parcelMeshes.Clear();
        }

        void DrawTowerDoors(Slot slot,Matrix4x4 building)
        {
            if(liftDoor==null)
            {
                geometry.Clear();
                geometry.Box(Vector3.zero,Vector3.one,new Color(.30f,.43f,.46f));
                liftDoor=geometry.Build("Tower lift door panel");
                liftDoor.UploadMeshData(true);
            }
            var plot=slot.TowerPlot;
            var lift=world.PresentedTowerLift;
            int first=Math.Max(0,slot.FloorBand*2-2);
            int last=Math.Min(SurvivalTowerInterior.LevelCount(plot)-1,slot.FloorBand*2+3);
            for(int level=first;level<=last;level++)
            {
                float y=SurvivalTowerInterior.LevelY(plot,level);
                float open=lift.tower==plot.BuildingId?lift.DoorOpening(level):0;
                for(int side=-1;side<=1;side+=2)
                {
                    float width=.82f-open*.76f;
                    var centre=new Vector3(SurvivalTowerInterior.CabX+side*(.83f-width*.5f),y+1.12f,SurvivalTowerInterior.DoorZ);
                    Add(liftDoor,building*Matrix4x4.TRS(centre,Quaternion.identity,new Vector3(width,2.24f,.13f)));
                }
                var header=new Vector3(SurvivalTowerInterior.CabX,y+2.69f,SurvivalTowerInterior.DoorZ);
                Add(liftDoor,building*Matrix4x4.TRS(header,Quaternion.identity,new Vector3(2.23f,.9f,.14f)));
                for(int side=-1;side<=1;side+=2)
                {
                    var jamb=new Vector3(SurvivalTowerInterior.CabX+side*.97f,y+1.12f,SurvivalTowerInterior.DoorZ);
                    Add(liftDoor,building*Matrix4x4.TRS(jamb,Quaternion.identity,new Vector3(.29f,2.24f,.14f)));
                }
            }
        }

        void DrawProxy(SettlementPlot plot,Vector3 render)
        {
            Add(Proxy(plot),Matrix4x4.TRS(render+plot.Rotation*(Vector3.up*3),plot.Rotation,Vector3.one));
        }

        void Add(Mesh mesh,Matrix4x4 matrix,bool casts=true)
        {
            var key=(mesh,casts&&((Vector3)matrix.GetColumn(3)-world.View.transform.position).sqrMagnitude<160*160);
            if(!batches.TryGetValue(key,out var batch)) batches.Add(key,batch=new List<Matrix4x4>());
            batch.Add(matrix);
        }
        void RemoveBatches(Mesh mesh){batches.Remove((mesh,true));batches.Remove((mesh,false));}

        public void Dispose()
        {
            lifetime.Cancel();
            if(pending==null) lifetime.Dispose();
            else _=pending.ContinueWith(t=>{if(t.IsFaulted)_=t.Exception; lifetime.Dispose();},CancellationToken.None,TaskContinuationOptions.ExecuteSynchronously,TaskScheduler.Default);
            ClearBoundaryMeshes();
            foreach(var slot in contacts.Values) { ClearTowerBand(slot); ArmyLifetime.Destroy(slot.Object); }
            foreach(var slot in freeSlots) ArmyLifetime.Destroy(slot.Object);
            foreach(var shape in shapes.Values) { ArmyLifetime.Destroy(shape.Exterior); ArmyLifetime.Destroy(shape.Collision); }
            foreach(var proxy in proxies.Values)ArmyLifetime.Destroy(proxy);
            ClearParcels();
            ArmyLifetime.Destroy(liftDoor);
            ArmyLifetime.Destroy(material);
        }
    }
}
