using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace MassiveArmy.Planetary
{
    // One request per active body. The worker owns no Unity objects. Only its owner
    // can publish a result, so a planet switch cannot upload a previous request.
    internal sealed class SurvivalSettlementGeneration : IDisposable
    {
        static readonly SemaphoreSlim Workers = new SemaphoreSlim(2);
        readonly CancellationTokenSource lifetime = new CancellationTokenSource();
        readonly Task work;
        readonly PlanetDefinition definition;
        internal readonly SurvivalSettlementSettings Settings;
        internal readonly SurvivalSettlementTerrain Terrain;
        internal SurvivalSettlementAtlas Atlas { get; private set; }
        internal SurvivalTransportGraph Graph { get; private set; }
        internal SurvivalRoadIndex Roads { get; private set; }
        internal SurvivalRoadReservation Reservation { get; private set; }
        internal Color32[] TakeMask() => Interlocked.Exchange(ref readyMask,null);
        internal double GraphMilliseconds { get; private set; }
        internal double AtlasMilliseconds { get; private set; }
        internal string Error { get; private set; }
        SurvivalSettlementAtlas readyAtlas;
        SurvivalTransportGraph readyGraph;
        SurvivalRoadIndex readyRoads;
        SurvivalRoadReservation readyReservation;
        Color32[] readyMask;
        Task<Color32[]> mapJob;
        const int WildlifeCell=64;
        readonly Dictionary<(long X,long Y,long Z),SettlementPlot[]> wildlifeTowers=new();
        readonly List<int> wildlifeSites=new List<int>();
        readonly List<SettlementBlock> wildlifeBlocks=new List<SettlementBlock>();

        internal float WildlifeTowerDepth(Double3 point)
        {
            if(Atlas==null||Reservation==null||Settings.buildingCatalogueVersion<5)return 0;
            float radius=Terrain.Radius;
            var grounded=point*(radius/Math.Max(1,point.Magnitude));
            var key=((long)Math.Floor(grounded.x/WildlifeCell),(long)Math.Floor(grounded.y/WildlifeCell),
                (long)Math.Floor(grounded.z/WildlifeCell));
            if(!wildlifeTowers.TryGetValue(key,out var plots))
            {
                if(wildlifeTowers.Count>=128)wildlifeTowers.Clear();
                var centre=new Double3((key.Item1+.5)*WildlifeCell,(key.Item2+.5)*WildlifeCell,(key.Item3+.5)*WildlifeCell);
                var direction=PlanetPrecisionPolicy.Direction(centre);
                const float reach=115;
                Atlas.Nearby(direction,Settings.demographics.maximumRadiusMetres+reach,wildlifeSites);
                var towers=new List<SettlementPlot>();
                foreach(int index in wildlifeSites)
                {
                    var site=Atlas.Sites[index];
                    if(site.Size<SettlementSize.LargeTown||CubeSphere.ArcDistance(site.Direction,direction,radius)>site.Radius+reach)continue;
                    var layout=new SurvivalSettlementLayout(Terrain,Settings,site,Reservation);
                    layout.CollectBlocks(direction,reach,wildlifeBlocks);
                    foreach(var block in wildlifeBlocks)
                    foreach(var plot in block.Plots)if(plot.HasBuilding&&plot.TowerFloors>0)towers.Add(plot);
                }
                wildlifeTowers.Add(key,plots=towers.ToArray());
            }
            float depth=0;
            foreach(var plot in plots)depth=Math.Max(depth,SurvivalTowerInterior.WildlifeDepth(plot,point));
            return depth;
        }

        internal bool TryTowerPanel(Double3 point,out SettlementPlot plot,out int level)
        {
            plot=default;
            level=0;
            if(Atlas==null||Settings.buildingCatalogueVersion<5)return false;
            var direction=PlanetPrecisionPolicy.Direction(point);
            var sites=new List<int>(3);
            Atlas.Nearest(direction,3,sites);
            var blocks=new List<SettlementBlock>();
            foreach(int index in sites)
            {
                var site=Atlas.Sites[index];
                if(CubeSphere.ArcDistance(site.Direction,direction,Terrain.Radius)>site.Radius+30)continue;
                var layout=new SurvivalSettlementLayout(Terrain,Settings,site,Reservation);
                layout.CollectBlocks(direction,18,blocks);
                foreach(var block in blocks)
                foreach(var candidate in block.Plots)
                    if(candidate.HasBuilding&&candidate.TowerFloors>0&&SurvivalTowerInterior.AtPanel(candidate,point,out level))
                    { plot=candidate;return true; }
            }
            return false;
        }

        internal SurvivalSettlementGeneration(PlanetDefinition planet, bool presentation = true)
        {
            definition=planet;
            Settings = planet.settlements.Copy();
            Settings.Validate();
            if(Settings.buildingCatalogueVersion>=1)Settings.buildingCatalogue=SettlementSeededCatalogue.Capture();
            Terrain = SurvivalSettlementTerrain.Capture(planet);
            var token = lifetime.Token;
            work = Task.Run(async () =>
            {
                await Workers.WaitAsync(token).ConfigureAwait(false);
                try
                {
                    var timer = Stopwatch.StartNew();
                    var atlas = SurvivalSettlementAtlas.Generate(Terrain,Settings,token);
                    AtlasMilliseconds = timer.Elapsed.TotalMilliseconds;
                    token.ThrowIfCancellationRequested();
                    timer.Restart();
                    var graph = SurvivalTransportGraph.Generate(Terrain,Settings,atlas,token);
                    GraphMilliseconds = timer.Elapsed.TotalMilliseconds;
                    token.ThrowIfCancellationRequested();
                    Volatile.Write(ref readyGraph,graph);
                    var roads=SurvivalRoadIndex.Build(graph,Terrain,token,Settings.roads);
                    Volatile.Write(ref readyRoads,roads);
                    Volatile.Write(ref readyReservation,new SurvivalRoadReservation(roads,atlas,Settings));
                    Volatile.Write(ref readyAtlas,atlas);
                    if (presentation && atlas.Sites.Length > 0)
                    {
                        Volatile.Write(ref readyMask,SurvivalInfrastructureMask.Build(Terrain,Settings,atlas,graph,token));
                    }
                }
                finally { Workers.Release(); }
            },token);
        }

        internal void Poll()
        {
            Atlas = Volatile.Read(ref readyAtlas);
            Graph = Volatile.Read(ref readyGraph);
            Roads = Volatile.Read(ref readyRoads);
            if(Roads!=null&&Settings.buildingCatalogueVersion>=3)definition.transportContacts=Roads;
            Reservation=Volatile.Read(ref readyReservation);
            if (Error == null && work.IsFaulted)
            {
                Error = work.Exception.GetBaseException().Message;
                UnityEngine.Debug.LogError("Planet settlement generation failed: " + Error);
            }
        }

        internal Color32[] RequestMap()
        {
            if (Graph == null) return null;
            if (mapJob == null)
            {
                var token = lifetime.Token;
                var atlas = Atlas;
                var graph = Graph;
                mapJob = Task.Run(() => SurvivalSettlementMap.Raster(atlas,graph,512,256,token),token);
            }
            if (mapJob.IsFaulted && Error == null)
            {
                Error = mapJob.Exception.GetBaseException().Message;
                UnityEngine.Debug.LogError("Planet settlement map failed: " + Error);
            }
            return mapJob.Status == TaskStatus.RanToCompletion ? mapJob.Result : null;
        }

        public void Dispose()
        {
            lifetime.Cancel();
            if(definition!=null&&ReferenceEquals(definition.transportContacts,Roads))definition.transportContacts=null;
            // Let any running sampler exit before disposing cancellation registrations.
            Task pending = mapJob == null ? work : Task.WhenAll(work,mapJob);
            _ = pending.ContinueWith(t => { if (t.IsFaulted) _ = t.Exception; lifetime.Dispose(); },
                CancellationToken.None,TaskContinuationOptions.ExecuteSynchronously,TaskScheduler.Default);
        }
    }

    public sealed partial class PlanetDevelopment
    {
        SurvivalSettlementGeneration settlementGeneration;
        Texture2D settlementMap;
        Texture2D settlementMask;
        SurvivalRoadView settlementRoadView;
        SurvivalRoadMeshView settlementRoadMeshView;
        SurvivalRoadMeshView approachRoadMeshView;
        SurvivalSettlementLocalView localSettlementView;
        SurvivalSettlementDistantView distantSettlementView;
        SurvivalFarmFieldView farmFieldView;
        readonly SurvivalSettlementPerformance settlementPerformance = new SurvivalSettlementPerformance();
        readonly List<int> nearestMapSite = new List<int>(1);
        internal SurvivalSettlementAtlas GeneratedSettlementAtlas => settlementGeneration?.Atlas;
        internal SurvivalSettlementGeneration SettlementGeneration => settlementGeneration;
        internal int VisibleSettlementBuildings => localSettlementView?.VisibleBuildings ?? 0;
        internal int MiddleSettlementBuildings => localSettlementView?.MiddleBuildings ?? 0;
        internal int SettlementCollisionBuildings => localSettlementView?.CollisionBuildings ?? 0;
        internal int DistantSettlementBuildings => distantSettlementView?.VisibleBuildings ?? 0;
        internal bool DistantSettlementRoadsReady => settlementRoadView?.DistantRoadsReady == true;
        internal int VisibleSettlementRoadTiles => settlementRoadView?.VisibleTiles ?? 0;
        internal int VisibleSettlementRoadSections => settlementRoadMeshView?.VisibleRoadSections ?? 0;
        internal int VisibleSettlementStreetMeshes => settlementRoadMeshView?.VisibleStreets ?? 0;
        internal int VisibleApproachRoadSections => approachRoadMeshView?.VisibleRoadSections ?? 0;
        internal int VisibleFarmFields => farmFieldView?.VisibleFields ?? 0;
        internal bool TrySettlementRoadReservation(out SurvivalRoadReservation reservation)
        {
            reservation=null;
            if(!IsSurvival||definition.settlements?.enabled!=true||definition.settlements.settlementCount==0||!definition.BreathableAt(0))
                return true;
            settlementGeneration??=new SurvivalSettlementGeneration(definition);
            settlementGeneration.Poll();
            reservation=settlementGeneration.Reservation;
            return reservation!=null||settlementGeneration.Error!=null;
        }
        internal void InvalidateSettlementView() => localSettlementView?.Invalidate();
        internal void TickSurvivalSettlements()
        {
            if (!IsSurvival || definition.settlements?.enabled != true || definition.settlements.settlementCount == 0 || !definition.BreathableAt(0))
            {
                if (settlementGeneration != null) ReleaseSurvivalSettlements();
                return;
            }
            if (settlementGeneration == null) settlementGeneration = new SurvivalSettlementGeneration(definition);
            settlementGeneration.Poll();
            var timer = Stopwatch.GetTimestamp();
            var generation = settlementGeneration;
            settlementPerformance.Update(generation.Settings);
            if (generation.Atlas?.Sites.Length > 0 && localSettlementView == null)
            {
                localSettlementView = new SurvivalSettlementLocalView(this,generation.Terrain,generation.Settings,generation.Atlas,generation.Reservation,SettlementBuildingVisible);
                distantSettlementView = new SurvivalSettlementDistantView(this,generation);
                if(generation.Settings.buildingCatalogueVersion>=4)farmFieldView=new SurvivalFarmFieldView(this,generation);
            }
            if (generation.Atlas != null && generation.Roads != null && settlementRoadView == null)
            {
                settlementRoadView = new SurvivalRoadView(this,generation.Roads,generation.Settings,generation.Atlas);
                settlementRoadMeshView = new SurvivalRoadMeshView(this,generation);
                approachRoadMeshView = new SurvivalRoadMeshView(this,generation,true);
            }
            var observer = RenderToBody(view.transform.position);
            distantSettlementView?.UpdateSurvey(observer);
            localSettlementView?.Tick(settlementPerformance.Scale,distantSettlementView);
            distantSettlementView?.Present(observer,localSettlementView);
            farmFieldView?.Present(observer);
            settlementRoadMeshView?.Present(observer,settlementPerformance.Scale);
            approachRoadMeshView?.Present(observer,settlementPerformance.Scale);
            if(settlementRoadView!=null)
            {
                var surface=settlementRoadMeshView.Surface;
                settlementRoadView.Present(observer,surface);
                bool close=surface!=null&&settlementRoadView.HasNearCoverage(observer);
                if(close)settlementRoadMeshView.Draw();
                if(approachRoadMeshView.Surface!=null)approachRoadMeshView.Draw(close?settlementRoadMeshView.ActiveRange:0);
            }
            if (settlementMask == null && generation.TakeMask() is Color32[] pixels)
                settlementMask = SurvivalInfrastructureMask.Upload(pixels,generation.Settings.maskResolution);
            settlementPerformance.RecordView((Stopwatch.GetTimestamp()-timer)*1000.0/Stopwatch.Frequency);
        }

        const int VisibleTunnelLimit=8;
        readonly Vector4[] tunnelStarts=new Vector4[VisibleTunnelLimit],tunnelSides=new Vector4[VisibleTunnelLimit],
            tunnelUps=new Vector4[VisibleTunnelLimit];

        void BindSettlementTerrain()
        {
            landProperties.SetFloat("_SurvivalRoadEnabled",settlementRoadView==null?0:1);
            settlementRoadView?.Bind(landProperties);
            int tunnels=0;
            if(settlementRoadMeshView?.Surface is SurvivalRoadMesh mesh)
            {
                foreach(var tunnel in mesh.Tunnels)
                {
                    var start=RenderBodyPosition(tunnel.Start);
                    tunnelStarts[tunnels]=new Vector4(start.x,start.y,start.z,tunnel.Length);
                    tunnelSides[tunnels]=new Vector4((float)tunnel.Right.x,(float)tunnel.Right.y,(float)tunnel.Right.z,tunnel.HalfWidth);
                    tunnelUps[tunnels]=new Vector4((float)tunnel.Up.x,(float)tunnel.Up.y,(float)tunnel.Up.z,SurvivalTunnel.Clearance);
                    if(++tunnels==VisibleTunnelLimit)break;
                }
                if(tunnels>0)
                {
                    landProperties.SetVectorArray("_SurvivalTunnelStart",tunnelStarts);
                    landProperties.SetVectorArray("_SurvivalTunnelRight",tunnelSides);
                    landProperties.SetVectorArray("_SurvivalTunnelUp",tunnelUps);
                }
            }
            landProperties.SetInt("_SurvivalTunnelCount",tunnels);
            float weight = 0;
            if (settlementMask != null)
            {
                double height = RenderToBody(view.transform.position).Magnitude-definition.radius;
                float start = Mathf.Max(1000,settlementGeneration.Settings.roads.viewDistance);
                weight = Mathf.SmoothStep(0,1,(float)((height-start)/start));
                Vector3 sun = lighting == null ? Vector3.up : -lighting.Sun.transform.forward;
                landProperties.SetTexture("_SurvivalInfrastructure",settlementMask);
                landProperties.SetVector("_SurvivalInfrastructureLight",new Vector4(sun.x,sun.y,sun.z,settlementGeneration.Settings.orbitalEmission));
            }
            landProperties.SetFloat("_SurvivalInfrastructureWeight",weight);
        }

        void DrawSurvivalSettlementMap()
        {
            if (!Ready || !ResidentActive || settlementGeneration == null || Event.current.type != EventType.Repaint ||
                !(showTerrainDebug || definition.settlements.showPlanetMap)) return;
            float width = Mathf.Min(480,Screen.width * .46f);
            var area = new Rect(Screen.width-width-12,12,width,width*.5f);
            var atlas = settlementGeneration.Atlas;
            GUI.Box(new Rect(area.x-3,area.y-3,width+6,area.height+77),GUIContent.none);
            if (atlas == null)
            {
                GUI.Label(area,settlementGeneration.Error ?? "Generating settlement atlas…");
                return;
            }
            if (settlementMap == null)
            {
                var pixels = settlementGeneration.RequestMap();
                if (pixels == null)
                {
                    GUI.Label(area,settlementGeneration.Error ?? $"Mapping routes between {atlas.Sites.Length:N0} settlements…");
                    return;
                }
                settlementMap = new Texture2D(512,256,TextureFormat.RGBA32,false) { name = "Survival settlement map" };
                settlementMap.SetPixels32(pixels);
                settlementMap.Apply(false,true);
            }
            GUI.DrawTexture(area,settlementMap);
            var direction = PlanetPrecisionPolicy.Direction(RenderToBody(view.transform.position));
            var uv = SurvivalSettlementMap.Uv(direction);
            var colour = GUI.color;
            GUI.color = Color.cyan;
            GUI.DrawTexture(new Rect(area.x+uv.x*width-2,area.y+(1-uv.y)*area.height-2,5,5),Texture2D.whiteTexture);
            GUI.color = colour;
            atlas.Nearest(direction,1,nearestMapSite);
            string nearest = "";
            if (nearestMapSite.Count > 0)
            {
                var site = atlas.Sites[nearestMapSite[0]];
                nearest = $"{site.Name}  ·  {site.Size}  ·  {site.Population:N0} residents  ·  {CubeSphere.ArcDistance(direction,site.Direction,definition.radius)/1000f:N1} km";
            }
            string budget = $"{settlementPerformance.ViewMilliseconds:F2} ms view  ·  {settlementPerformance.Scale:P0} detail  ·  {settlementRoadView?.VisibleTiles ?? 0} road tiles";
            GUI.Label(new Rect(area.x,area.yMax+2,width,66), $"{definition.displayName}  ·  {atlas.Sites.Length:N0} settlements  ·  {settlementGeneration.Graph.Routes.Length:N0} routes\n{nearest}\n{budget}");
        }

        void ReleaseSurvivalSettlements()
        {
            ReleaseTowerLift();
            settlementRoadView?.Dispose();
            settlementRoadView = null;
            settlementRoadMeshView?.Dispose();
            settlementRoadMeshView = null;
            approachRoadMeshView?.Dispose();
            approachRoadMeshView = null;
            localSettlementView?.Dispose();
            localSettlementView = null;
            distantSettlementView?.Dispose();
            distantSettlementView = null;
            farmFieldView?.Dispose();
            farmFieldView = null;
            settlementGeneration?.Dispose();
            settlementGeneration = null;
            ArmyLifetime.Destroy(settlementMask);
            settlementMask = null;
            ArmyLifetime.Destroy(settlementMap);
            settlementMap = null;
        }
    }
}
