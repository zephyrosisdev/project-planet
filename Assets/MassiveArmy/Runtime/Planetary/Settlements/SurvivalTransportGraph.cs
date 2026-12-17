using System;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;

namespace MassiveArmy.Planetary
{
    public enum SurvivalRouteClass { Rural, Regional, Arterial, Motorway, Railway, FreightYard }

    public sealed class SurvivalTransportRoute
    {
        public readonly int A, B;
        public readonly ulong Id;
        public readonly SurvivalRouteClass Class;
        public readonly Vector3[] Directions;
        public readonly bool[] WaterSegments;
        internal readonly Vector2?[] BridgeDecks;
        internal readonly Vector2?[] TunnelFloors;

        internal SurvivalTransportRoute(int a, int b, ulong id, SurvivalRouteClass roadClass, Vector3[] directions, bool[] water,
            Vector2?[] bridgeDecks=null,Vector2?[] tunnelFloors=null)
        {
            A = a;
            B = b;
            Id = id;
            Class = roadClass;
            Directions = directions;
            WaterSegments = water;
            BridgeDecks=bridgeDecks;
            TunnelFloors=tunnelFloors;
        }
        internal Vector2? Deck(int segment)=>BridgeDecks?[segment];
        internal Vector2? Tunnel(int segment)=>TunnelFloors?[segment];
        internal bool IsRail=>Class==SurvivalRouteClass.Railway||Class==SurvivalRouteClass.FreightYard;
        internal bool IsLandConnected=>!Array.Exists(WaterSegments,wet=>wet);
    }

    public sealed class SurvivalTransportGraph
    {
        public readonly SurvivalTransportRoute[] Routes;
        public readonly int CandidateCount, Components;
        SurvivalTransportGraph(List<SurvivalTransportRoute> routes, int candidates, int components)
        {
            Routes = routes.ToArray();
            CandidateCount = candidates;
            Components = components;
        }

        struct Edge
        {
            public int a, b;
            public float cost;
        }

        // Consecutive Morton neighbours guarantee a connected candidate set even on
        // isolated islands and with k=1. Kruskal only retains useful backbone links.
        static uint Spread(uint x)
        {
            x = (x | (x << 16)) & 0x030000FF;
            x = (x | (x << 8)) & 0x0300F00F;
            x = (x | (x << 4)) & 0x030C30C3;
            return (x | (x << 2)) & 0x09249249;
        }

        static uint SpatialOrder(Vector3 d)
        {
            uint Axis(float v) => Spread((uint)Mathf.Clamp((int)((v + 1) * 511.5f), 0, 1023));
            return Axis(d.x) | (Axis(d.y) << 1) | (Axis(d.z) << 2);
        }

        static int Root(int[] roots, int i)
        {
            while (roots[i] != i)
            {
                roots[i] = roots[roots[i]];
                i = roots[i];
            }
            return i;
        }

        internal static Vector3 OnArc(Vector3 a, Vector3 b, float t)
        {
            if (t <= 0) return a;
            if (t >= 1) return b;
            Vector3 plane = Vector3.Cross(a, b);
            float sine = plane.magnitude, cosine = Vector3.Dot(a, b);
            if (sine < 1e-6f && cosine > 0) return Vector3.LerpUnclamped(a,b,t).normalized;
            var normal = sine < 1e-6f ? Vector3.Cross(a, Mathf.Abs(a.y) < .9f ? Vector3.up : Vector3.right).normalized : plane / sine;
            float angle = Mathf.Atan2(sine, cosine) * t;
            return (a * Mathf.Cos(angle) + Vector3.Cross(normal,a) * Mathf.Sin(angle)).normalized;
        }

        static ulong EdgeId(ulong a, ulong b)
        {
            if (a > b) { var swap = a; a = b; b = swap; }
            ulong domain = SurvivalSettlementTerrain.Derive(a, 0x524F4144, (uint)(b >> 32));
            return SurvivalSettlementTerrain.Derive(domain, 0x45444745, (uint)b);
        }

        public static SurvivalTransportGraph Generate(SurvivalSettlementTerrain terrain, SurvivalSettlementSettings settings,
            SurvivalSettlementAtlas atlas, CancellationToken token)
        {
            var sites = atlas.Sites;
            int count = sites.Length;
            var routes = new List<SurvivalTransportRoute>(count);
            var candidates = new List<Edge>();
            var seen = new HashSet<ulong>();
            var nearest = new List<int>();
            var order = new int[count];
            var keys = new uint[count];
            var roots = new int[count];
            var ranks = new byte[count];
            for (int i = 0; i < count; i++)
            {
                keys[i] = SpatialOrder(sites[i].Direction);
                order[i] = roots[i] = i;
            }
            Array.Sort(order, (i, j) => keys[i] == keys[j] ? i.CompareTo(j) : keys[i].CompareTo(keys[j]));
            void Add(int i, int j)
            {
                if (i == j) return;
                int a = Math.Min(i,j), b = Math.Max(i,j);
                if (!seen.Add(((ulong)(uint)a << 32) | (uint)b)) return;
                var start = sites[a]; var end = sites[b];
                float length = CubeSphere.ArcDistance(start.Direction,end.Direction,terrain.Radius);
                float last = start.Elevation, relief = 0;
                int wet = 0;
                for (int p = 1; p <= 4; p++)
                {
                    float h = p == 4 ? end.Elevation : terrain.BaseHeight(OnArc(start.Direction,end.Direction,p * .25f));
                    if (h < terrain.OceanHeight) wet++;
                    relief += Mathf.Abs(last - h);
                    last = h;
                }
                float demand = Mathf.Clamp01(Mathf.Log10(1 + (float)Math.Min(start.Population,end.Population)) / 6);
                candidates.Add(new Edge { a = a, b = b, cost = (length * (1 + wet * .25f * settings.waterCrossingCost) + relief * settings.gradeCost) / (1 + demand * .35f) });
            }
            int k = Mathf.Clamp(settings.candidateNeighbours, 1, 32);
            for (int i = 0; i < count; i++)
            {
                token.ThrowIfCancellationRequested();
                if (i > 0) Add(order[i-1],order[i]);
                atlas.Nearest(sites[i].Direction,k+1,nearest);
                foreach (int j in nearest) Add(i,j);
            }
            candidates.Sort((x,y) =>
            {
                int byCost = x.cost.CompareTo(y.cost);
                if (byCost != 0) return byCost;
                return x.a == y.a ? x.b.CompareTo(y.b) : x.a.CompareTo(y.a);
            });
            int components = count;
            var loops = new List<Edge>();
            var pathfinder = new Corridor(terrain,settings);
            SurvivalTransportRoute Plan(Edge edge,bool landOnly=false)
            {
                var a = sites[edge.a]; var b = sites[edge.b];
                int demand = Math.Min(a.Population,b.Population);
                var classification = demand >= 100000 ? SurvivalRouteClass.Motorway : demand >= 12000 ? SurvivalRouteClass.Arterial :
                    demand >= 1000 ? SurvivalRouteClass.Regional : SurvivalRouteClass.Rural;
                return pathfinder.Plan(edge.a,edge.b,EdgeId(a.Id,b.Id),classification,a.Direction,b.Direction,token,landOnly);
            }
            foreach (var edge in candidates)
            {
                token.ThrowIfCancellationRequested();
                int a = Root(roots,edge.a), b = Root(roots,edge.b);
                if (a == b) { loops.Add(edge); continue; }
                var route = Plan(edge);
                if (route == null) continue;
                routes.Add(route);
                if (ranks[a] < ranks[b]) roots[a] = b;
                else { roots[b] = a; if (ranks[a] == ranks[b]) ranks[a]++; }
                components--;
            }
            int extras = Mathf.RoundToInt(routes.Count * Mathf.Clamp01(settings.extraConnections));
            foreach (var edge in loops)
            {
                if (extras == 0) break;
                token.ThrowIfCancellationRequested();
                var route = Plan(edge);
                if (route != null) { routes.Add(route); extras--; }
            }
            if(settings.allowFerries)
            {
                var connected=new bool[count];
                var retries=new byte[count];
                var roadSlots=new Dictionary<ulong,int>();
                for(int i=0;i<routes.Count;i++)
                {
                    var route=routes[i];
                    roadSlots.Add(route.Id,i);
                    if(route.IsLandConnected)connected[route.A]=connected[route.B]=true;
                }
                // Ferry edges provide regional links but cannot give a town a drivable exit.
                // Spend a bounded number of alternate searches on towns with only ferry links.
                foreach(var edge in candidates)
                {
                    bool tryA=!connected[edge.a]&&retries[edge.a]<4;
                    bool tryB=!connected[edge.b]&&retries[edge.b]<4;
                    if(!tryA&&!tryB)continue;
                    if(tryA)retries[edge.a]++;
                    if(tryB)retries[edge.b]++;
                    var route=Plan(edge,landOnly:true);
                    if(route==null)continue;
                    if(roadSlots.TryGetValue(route.Id,out int slot))routes[slot]=route;
                    else routes.Add(route);
                    connected[edge.a]=connected[edge.b]=true;
                }
            }
            if(settings.buildingCatalogueVersion>=3)
            {
                // The railway connects regional centres and industrial destinations
                // through its own graded corridors and station approaches.
                var railRoots=new int[count];
                var yards=new HashSet<int>();
                for(int i=0;i<count;i++)railRoots[i]=i;
                bool Eligible(int i)=>sites[i].IsRegionalCentre||sites[i].Industry==SettlementIndustry.Industrial;
                foreach(var edge in candidates)
                {
                    token.ThrowIfCancellationRequested();
                    if(!Eligible(edge.a)||!Eligible(edge.b))continue;
                    int a=Root(railRoots,edge.a),b=Root(railRoots,edge.b);
                    if(a==b)continue;
                    var first=sites[edge.a];var second=sites[edge.b];
                    Vector3 Station(SurvivalSettlementSite site)
                    {
                        var axis=Mathf.Abs(site.Direction.y)>.93f?Vector3.forward:Vector3.up;
                        var side=Vector3.Cross(site.Direction,axis).normalized;
                        return (site.Direction+side*(Math.Min(700,site.Radius*.55f)/terrain.Radius)).normalized;
                    }
                    var rail=pathfinder.Plan(edge.a,edge.b,SurvivalSettlementTerrain.Derive(EdgeId(first.Id,second.Id),0x5241494c,0),
                        SurvivalRouteClass.Railway,Station(first),Station(second),token);
                    if(rail==null)continue;
                    routes.Add(rail);
                    railRoots[a]=b;
                    AddYard(edge.a,rail,true);
                    AddYard(edge.b,rail,false);
                }
                void AddYard(int site,SurvivalTransportRoute main,bool start)
                {
                    if(sites[site].Industry!=SettlementIndustry.Industrial||yards.Contains(site))return;
                    var points=main.Directions;
                    var hub=start?points[0]:points[points.Length-1];
                    var towards=start?points[1]:points[points.Length-2];
                    var along=-Vector3.ProjectOnPlane(towards,hub).normalized;
                    var side=Vector3.Cross(hub,along).normalized;
                    Vector3 At(float metres,float lateral)=>(hub+(along*metres+side*lateral)/terrain.Radius).normalized;
                    foreach(int hand in new[]{1,-1})
                    {
                        var siding=new[]{hub,At(32,0),At(73,6*hand),At(121,9*hand),At(169,9*hand)};
                        bool usable=true;
                        for(int i=0;i+1<siding.Length&&usable;i++)
                        {
                            var curve=new SurvivalRoadCurve(siding[Math.Max(0,i-1)],siding[i],siding[i+1],siding[Math.Min(i+2,siding.Length-1)]);
                            float height=terrain.BaseHeight(siding[i]);
                            var previous=curve.Evaluate(0);
                            for(int j=1;j<=8;j++)
                            {
                                var at=curve.Evaluate(j/8.0);
                                float next=terrain.BaseHeight(at.Float);
                                if(next<terrain.OceanHeight+1||Math.Abs(next-height)>(at-previous).Magnitude*terrain.Radius*.036)
                                {usable=false;break;}
                                previous=at;
                                height=next;
                            }
                        }
                        if(!usable)continue;
                        ulong id=SurvivalSettlementTerrain.Derive(sites[site].Id,0x59415244,0);
                        routes.Add(new SurvivalTransportRoute(site,site,id,SurvivalRouteClass.FreightYard,siding,new bool[siding.Length-1]));
                        yards.Add(site);
                        return;
                    }
                }
            }
            return new SurvivalTransportGraph(routes,candidates.Count,components);
        }

        // Layered corridor search. Each sample may move one lane sideways. Both
        // endpoints collapse to the actual site direction and all lanes use base relief.
        sealed class Corridor
        {
            const int Lanes = 5, Middle = 2;
            readonly SurvivalSettlementTerrain terrain;
            readonly SurvivalSettlementSettings settings;
            readonly float engineeringSpanLimit;
            readonly int steps;
            readonly Vector3[] dirs;
            readonly float[] heights, costs;
            readonly int[] parent;
            readonly bool[] crossedWater;

            internal Corridor(SurvivalSettlementTerrain terrain, SurvivalSettlementSettings settings)
            {
                this.terrain = terrain;
                this.settings = settings;
                // Keep the straight liner's chord close to the planet surface.
                engineeringSpanLimit=Mathf.Clamp(Mathf.Sqrt(terrain.Radius*12),250,12000);
                steps = Mathf.Clamp(settings.corridorSteps,4,64);
                int size = (steps + 1) * Lanes;
                dirs = new Vector3[size]; heights = new float[size]; costs = new float[size];
                parent = new int[size]; crossedWater = new bool[size];
            }

            bool FindEngineeringSpan(Vector3 start,Vector3 end,float length,out Vector3 entrance,out Vector3 exit)
            {
                entrance=exit=default;
                if(length<2400)return false;
                int probes=Mathf.Clamp(Mathf.CeilToInt(length/3400),4,32);
                float halfSpan=Mathf.Min(engineeringSpanLimit*.46f,length*.22f);
                for(int i=0;i<probes;i++)
                {
                    float centre=Mathf.Lerp(halfSpan+40,length-halfSpan-40,(i+.5f)/probes);
                    var first=OnArc(start,end,(centre-halfSpan)/length);
                    var last=OnArc(start,end,(centre+halfSpan)/length);
                    float y0=terrain.BaseHeight(first),y1=terrain.BaseHeight(last);
                    if(Math.Min(y0,y1)<terrain.OceanHeight+1.4f||Math.Abs(y0-y1)>halfSpan*.13f)continue;
                    float middle=terrain.BaseHeight(OnArc(start,end,centre/length));
                    if(Math.Abs(middle-(y0+y1)*.5f)<8)continue;
                    entrance=first;
                    exit=last;
                    return true;
                }
                return false;
            }

            bool EntirelyDrivable(SurvivalTransportRoute route,CancellationToken token)
            {
                if(!route.IsLandConnected)return false;
                var points=route.Directions;
                for(int i=0;i<route.WaterSegments.Length;i++)
                {
                    token.ThrowIfCancellationRequested();
                    if(route.Deck(i).HasValue||route.Tunnel(i).HasValue)continue;
                    var curve=new SurvivalRoadCurve(points[Math.Max(0,i-1)],points[i],points[i+1],points[Math.Min(points.Length-1,i+2)]);
                    int probes=Mathf.Clamp(Mathf.CeilToInt(curve.SpeedBound*terrain.Radius/1500),8,96);
                    for(int j=0;j<=probes;j++)
                        if(terrain.BaseHeight(curve.Evaluate(j/(double)probes).Float)<terrain.OceanHeight)return false;
                }
                return true;
            }

            internal SurvivalTransportRoute Plan(int a, int b, ulong id, SurvivalRouteClass roadClass, Vector3 start, Vector3 end,
                CancellationToken token,bool landOnly=false)
            {
                float arc = CubeSphere.ArcDistance(start,end,1);
                var side = Vector3.Cross(start,OnArc(start,end,.5f)).normalized;
                for (int row = 0; row <= steps; row++)
                {
                    token.ThrowIfCancellationRequested();
                    float t = (float)row / steps;
                    var centre = OnArc(start,end,t);
                    float spread = Mathf.Min(.16f,arc * .18f) * Mathf.Sin(Mathf.PI*t) / Middle;
                    for (int lane = 0; lane < Lanes; lane++)
                    {
                        int i = row * Lanes + lane;
                        costs[i] = float.PositiveInfinity;
                        if ((row == 0 || row == steps) && lane != Middle) continue;
                        var d = lane == Middle ? centre : (centre + side * ((lane - Middle)*spread)).normalized;
                        dirs[i] = d;
                        float h = heights[i] = terrain.BaseHeight(d);
                        if (row == 0) { costs[i] = 0; continue; }
                        for (int p = Math.Max(0,lane-1); p <= Math.Min(Lanes-1,lane+1); p++)
                        {
                            int previous = (row - 1)*Lanes + p;
                            if (float.IsInfinity(costs[previous])) continue;
                            float length = CubeSphere.ArcDistance(d,dirs[previous],terrain.Radius);
                            float midpoint = terrain.BaseHeight(OnArc(d,dirs[previous],.5f));
                            bool wet = Mathf.Min(h, Mathf.Min(midpoint,heights[previous])) < terrain.OceanHeight;
                            bool railway=roadClass==SurvivalRouteClass.Railway;
                            if(railway&&(wet||Mathf.Max(Mathf.Abs(h-midpoint),Mathf.Abs(midpoint-heights[previous]))>length*.018f))continue;
                            if (wet && (landOnly||!settings.allowFerries)) continue;
                            float rise = Mathf.Abs(h-midpoint) + Mathf.Abs(midpoint-heights[previous]);
                            float cost = costs[previous] + length*(1 + (wet ? settings.waterCrossingCost : 0)) + rise*settings.gradeCost*(railway?5:1);
                            if (cost >= costs[i]) continue;
                            costs[i] = cost; parent[i] = previous; crossedWater[i] = wet;
                        }
                    }
                }
                int at = steps * Lanes + Middle;
                if (float.IsInfinity(costs[at])) return null;
                var directions = new Vector3[steps+1];
                var water = new bool[steps];
                for (int row = steps; row > 0; row--)
                {
                    directions[row] = dirs[at];
                    water[row-1] = crossedWater[at];
                    at = parent[at];
                }
                directions[0] = start;
                Vector2?[] decks=null,tunnels=null;
                if(settings.buildingCatalogueVersion>=3&&roadClass!=SurvivalRouteClass.Railway)
                {
                    var refined=new List<Vector3>(directions.Length+8){directions[0]};
                    var wetSpans=new List<bool>(water.Length+8);
                    void AppendApproach(Vector3 direction)
                    {
                        var previous=refined[refined.Count-1];
                        float low=Mathf.Min(terrain.BaseHeight(previous),terrain.BaseHeight(direction));
                        wetSpans.Add(Mathf.Min(low,terrain.BaseHeight(OnArc(previous,direction,.5f)))<terrain.OceanHeight);
                        refined.Add(direction);
                    }
                    for(int i=0;i<water.Length;i++)
                    {
                        var from=directions[i];
                        var to=directions[i+1];
                        float length=CubeSphere.ArcDistance(from,to,terrain.Radius);
                        if(length>3100&&i==0)
                        {
                            foreach(float distance in new[]{125f,250f,500f,1000f})AppendApproach(OnArc(from,to,distance/length));
                            AppendApproach(to);
                        }
                        else if(length>3100&&i==water.Length-1)
                        {
                            foreach(float distance in new[]{1000f,500f,250f,125f})AppendApproach(OnArc(from,to,1-distance/length));
                            AppendApproach(to);
                        }
                        else if(FindEngineeringSpan(from,to,length,out var entrance,out var exit))
                        {
                            AppendApproach(entrance);
                            AppendApproach(exit);
                            AppendApproach(to);
                        }
                        else
                        {
                            refined.Add(to);
                            wetSpans.Add(water[i]);
                        }
                    }
                    directions=refined.ToArray();
                    water=wetSpans.ToArray();
                    for(int i=1;i+1<water.Length;i++)
                    {
                        var from=directions[i];var to=directions[i+1];
                        float length=CubeSphere.ArcDistance(from,to,terrain.Radius);
                        if(length<12||length>engineeringSpanLimit)continue;
                        float y0=terrain.BaseHeight(from),y1=terrain.BaseHeight(to);
                        if(Math.Min(y0,y1)<terrain.OceanHeight+1.4f||Math.Abs(y1-y0)>length*.065f)continue;
                        if(!water[i]&&length>=40)
                        {
                            var tunnel=new SurvivalTunnel(from,to,new Vector2(y0,y1),terrain.Radius,8);
                            bool covered=false,usable=true;
                            int ridgeSamples=Mathf.Clamp(Mathf.CeilToInt(length/4),10,420);
                            for(int j=1;j<ridgeSamples;j++)
                            {
                                var direction=OnArc(from,to,j/(float)ridgeSamples);
                                double cover=terrain.Radius+(double)terrain.BaseHeight(direction)-tunnel.Floor(new Double3(direction));
                                if(cover< -1||cover<5&&(j==ridgeSamples/3||j==2*ridgeSamples/3)){usable=false;break;}
                                covered|=cover>=7;
                            }
                            if(usable&&covered)
                            {
                                tunnels??=new Vector2?[water.Length];
                                tunnels[i]=new Vector2(y0,y1);
                                continue;
                            }
                        }
                        var curve=new SurvivalRoadCurve(directions[i-1],from,to,directions[i+2]);
                        if(!water[i]&&terrain.BaseHeight(curve.Evaluate(.5).Float)>(y0+y1)*.5f-7)continue;
                        int samples=Mathf.Clamp(Mathf.CeilToInt(length/5),4,420);
                        bool clear=true;
                        for(int j=1;j<samples;j++)
                        {
                            double t=j/(double)samples;
                            if(terrain.BaseHeight(curve.Evaluate(t).Float)>y0+(y1-y0)*t+.2){clear=false;break;}
                        }
                        if(!clear)continue;
                        decks??=new Vector2?[water.Length];
                        decks[i]=new Vector2(y0,y1);
                        water[i]=false;
                    }
                    if(!settings.allowFerries&&Array.Exists(water,segment=>segment))return null;
                }
                var route=new SurvivalTransportRoute(a,b,id,roadClass,directions,water,decks,tunnels);
                return landOnly&&!EntirelyDrivable(route,token)?null:route;
            }
        }
    }
}
