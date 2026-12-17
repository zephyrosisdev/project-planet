using System;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;

namespace MassiveArmy.Planetary
{
    // A normalized cubic in body space. All neighbouring tiles evaluate the same parameter
    // at a shared edge, including tiles split between cube faces or streamed in a different order.
    internal readonly struct SurvivalRoadCurve
    {
        readonly Double3 a,b,c,d;
        internal readonly float SpeedBound;
        internal readonly Bounds Bounds;
        static Double3 Unit(Double3 v)=>v*(1/Math.Max(1e-30,v.Magnitude));
        static Double3 Tangent(Double3 center,Double3 from,Double3 to)
        {
            var delta=to-from;
            var along=delta-center*(delta.x*center.x+delta.y*center.y+delta.z*center.z);
            return Unit(along);
        }
        internal SurvivalRoadCurve(Vector3 previous,Vector3 start,Vector3 end,Vector3 next)
        {
            a=Unit(new Double3(start));
            d=Unit(new Double3(end));
            double length=(d-a).Magnitude;
            b=a+Tangent(a,new Double3(previous),d)*(length/3);
            c=d-Tangent(d,a,new Double3(next))*(length/3);
            var axis=Unit(a+d);
            double Dot(Double3 v)=>v.x*axis.x+v.y*axis.y+v.z*axis.z;
            // Projection bounds the norm of every point in the Bezier control hull.
            double minNorm=Math.Min(Math.Min(Dot(a),Dot(b)),Math.Min(Dot(c),Dot(d)));
            double maxSpeed=3*Math.Max((b-a).Magnitude,Math.Max((c-b).Magnitude,(d-c).Magnitude));
            SpeedBound=(float)(maxSpeed/Math.Max(.001,minNorm));
            Bounds=default;
            var middle=Evaluate(.5).Float;
            float cap=Math.Min(2,SpeedBound*.5f)+1e-6f;
            Bounds=new Bounds(middle,Vector3.one*(2*cap));
        }
        internal Double3 Evaluate(double t)
        {
            double u=1-t;
            return Unit(a*(u*u*u)+b*(3*u*u*t)+c*(3*u*t*t)+d*(t*t*t));
        }
        internal Vector3 Forward(double t)
        {
            double u=1-t;
            var velocity=(b-a)*(u*u)+(c-b)*(2*u*t)+(d-c)*(t*t);
            var up=Evaluate(t);
            return Unit(velocity-up*(velocity.x*up.x+velocity.y*up.y+velocity.z*up.z)).Float;
        }
    }

    internal readonly struct SurvivalRoadTile
    {
        internal readonly int Span,Index;
        internal readonly float Distance;
        internal SurvivalRoadTile(int span,int index,float distance){Span=span;Index=index;Distance=distance;}
    }

    internal readonly struct SurvivalTunnel
    {
        internal const float Clearance=5.8f;
        internal readonly Double3 Start,Forward,Right,Up;
        internal readonly float Length,HalfWidth;

        internal SurvivalTunnel(Vector3 from,Vector3 to,Vector2 heights,float radius,float halfWidth)
        {
            var first=new Double3(from);
            var last=new Double3(to);
            Start=first*((radius+(double)heights.x+.075)/first.Magnitude);
            var end=last*((radius+(double)heights.y+.075)/last.Magnitude);
            var delta=end-Start;
            Length=(float)delta.Magnitude;
            Forward=delta*(1/delta.Magnitude);
            Right=Unit(Cross(Forward,Start));
            Up=Unit(Cross(Right,Forward));
            HalfWidth=halfWidth;
        }

        static Double3 Unit(Double3 value)=>value*(1/value.Magnitude);
        static Double3 Cross(Double3 a,Double3 b)=>new Double3(a.y*b.z-a.z*b.y,a.z*b.x-a.x*b.z,a.x*b.y-a.y*b.x);
        static double Dot(Double3 a,Double3 b)=>a.x*b.x+a.y*b.y+a.z*b.z;

        internal Vector3 At(Double3 position)
        {
            var delta=position-Start;
            return new Vector3((float)Dot(Forward,delta),(float)Dot(Up,delta),(float)Dot(Right,delta));
        }

        internal double Floor(Double3 unitDirection)=>Dot(Up,Start)/Dot(Up,unitDirection);

        internal bool Contains(Vector3 p,float step)=>p.x>=0&&p.x<=Length&&Math.Abs(p.z)<=HalfWidth&&p.y>=-step&&p.y<=Clearance+.08f;
    }

    internal sealed class SurvivalRoadIndex
    {
        internal const float TileLength=192;
        internal readonly struct Approach
        {
            internal readonly int Span;
            internal readonly bool FromStart;
            internal Approach(int span,bool fromStart){Span=span;FromStart=fromStart;}
        }
        internal sealed class Junction
        {
            internal readonly int Site;
            internal readonly Vector3 Direction;
            internal readonly List<Approach> Approaches=new List<Approach>(4);
            internal Junction(int site,Vector3 direction){Site=site;Direction=direction;}
        }
        internal readonly struct Span
        {
            internal readonly SurvivalRoadCurve Curve;
            internal readonly int Route,Segment,Tiles;
            internal readonly Junction Start,End;
            internal readonly SurvivalTunnel? Tunnel;
            internal Span(SurvivalRoadCurve curve,int route,int segment,float radius,Junction start,Junction end,SurvivalTunnel? tunnel)
            {
                Curve=curve;Route=route;Segment=segment;Start=start;End=end;Tunnel=tunnel;
                Tiles=(int)Math.Min(int.MaxValue/2,Math.Max(1,Math.Ceiling((double)curve.SpeedBound*radius/TileLength)));
            }
        }
        struct Branch {internal Bounds bounds;internal int left,right,start,end;}
        sealed class AxisComparer:IComparer<int>
        {
            readonly Span[] spans;
            readonly int axis;
            internal AxisComparer(Span[] spans,int axis){this.spans=spans;this.axis=axis;}
            public int Compare(int x,int y)
            {
                int compare=spans[x].Curve.Bounds.center[axis].CompareTo(spans[y].Curve.Bounds.center[axis]);
                return compare!=0?compare:x.CompareTo(y);
            }
        }
        internal readonly Span[] Spans;
        internal readonly SurvivalTransportRoute[] Routes;
        internal readonly SurvivalSettlementTerrain Terrain;
        readonly int[] order;
        readonly Branch[] branches;
        readonly AxisComparer[] comparers;
        readonly Span[] bridges;
        internal readonly SurvivalTunnel[] Tunnels;
        int branchCount;
        SurvivalRoadIndex(SurvivalTransportRoute[] routes,SurvivalSettlementTerrain terrain,List<Span> spans,CancellationToken token)
        {
            Routes=routes;Terrain=terrain;Spans=spans.ToArray();order=new int[Spans.Length];
            bridges=Array.FindAll(Spans,span=>routes[span.Route].Deck(span.Segment).HasValue);
            var tunnels=new List<SurvivalTunnel>();
            foreach(var span in Spans)if(span.Tunnel.HasValue)tunnels.Add(span.Tunnel.Value);
            Tunnels=tunnels.ToArray();
            for(int i=0;i<order.Length;i++)order[i]=i;
            // Median splits down to at most eight entries, with at least four in non-root leaves.
            branches=new Branch[Math.Max(1,Spans.Length/2+2)];
            comparers=new[]{new AxisComparer(Spans,0),new AxisComparer(Spans,1),new AxisComparer(Spans,2)};
            if(Spans.Length>0)Partition(0,Spans.Length,token);
        }

        internal bool TunnelContact(Double3 point,float above,out VehicleGroundContact contact)
        {
            foreach(var tunnel in Tunnels)
            {
                if((point-tunnel.Start).Magnitude>tunnel.Length+20)continue;
                var local=tunnel.At(point);
                if(!tunnel.Contains(local,above))continue;
                var direction=point*(1/point.Magnitude);
                contact=new VehicleGroundContact{position=direction*tunnel.Floor(direction),normal=tunnel.Up.Float};
                return true;
            }
            contact=default;
            return false;
        }

        internal Double3 ConstrainTunnel(Double3 from,Double3 to,float radius,float height,out Vector3 normal)
        {
            normal=Vector3.zero;
            foreach(var tunnel in Tunnels)
            {
                if((from-tunnel.Start).Magnitude>tunnel.Length+20)continue;
                if(!tunnel.Contains(tunnel.At(from),.5f))continue;
                var next=tunnel.At(to);
                if(next.x<0||next.x>tunnel.Length)continue;
                float width=Math.Max(0,tunnel.HalfWidth-radius);
                float sideways=Mathf.Clamp(next.z,-width,width)-next.z;
                float vertical=Math.Min(0,SurvivalTunnel.Clearance-height-next.y);
                if(sideways!=0||vertical!=0)
                    normal=(tunnel.Right.Float*sideways+tunnel.Up.Float*vertical).normalized;
                return to+tunnel.Right*sideways+tunnel.Up*vertical;
            }
            return to;
        }

        internal bool BridgeContact(Double3 point,float above,SurvivalRoadSettings settings,out VehicleGroundContact contact)
        {
            contact=default;
            if(bridges.Length==0)return false;
            double length=point.Magnitude;
            if(length<1)return false;
            var unit=point*(1/length);
            float radius=Terrain.Radius;
            double best=double.NegativeInfinity;
            foreach(var span in bridges)
            {
                var route=Routes[span.Route];
                var profile=settings.Profile(route.Class);
                float width=profile.RoadWidth*.5f+profile.shoulderWidth+profile.pavementWidth;
                if(BoxDistance(span.Curve.Bounds,unit.Float)>width*width/(radius*radius))continue;
                double lo=0,hi=1;
                for(int i=0;i<18;i++)
                {
                    double a=lo+(hi-lo)/3,b=hi-(hi-lo)/3;
                    if((span.Curve.Evaluate(a)-unit).Magnitude<(span.Curve.Evaluate(b)-unit).Magnitude)hi=b;
                    else lo=a;
                }
                double t=(lo+hi)*.5;
                if((span.Curve.Evaluate(t)-unit).Magnitude*radius>width)continue;
                var heights=route.Deck(span.Segment).Value;
                double floor=radius+(double)Mathf.Lerp(heights.x,heights.y,(float)t)+SurvivalRoadMesh.BridgeDeckLift;
                if(floor>length+above||floor<=best)continue;
                float grade=(heights.y-heights.x)/Mathf.Max(1,(float)((span.Curve.Evaluate(1)-span.Curve.Evaluate(0)).Magnitude*radius));
                contact=new VehicleGroundContact{position=unit*floor,normal=(unit.Float-span.Curve.Forward(t)*grade).normalized};
                best=floor;
            }
            return double.IsFinite(best);
        }
        internal static SurvivalRoadIndex Build(SurvivalTransportGraph graph,SurvivalSettlementTerrain terrain,CancellationToken token,SurvivalRoadSettings settings=null)
        {
            return Build(graph.Routes,terrain,token,settings);
        }
        internal static SurvivalRoadIndex Build(SurvivalTransportRoute[] routes,SurvivalSettlementTerrain terrain,CancellationToken token,SurvivalRoadSettings settings=null)
        {
            settings??=new SurvivalRoadSettings();
            var spans=new List<Span>();
            var nodes=new Dictionary<int,Junction>();
            Junction Endpoint(int site,Vector3 direction,bool fromStart)
            {
                if(!nodes.TryGetValue(site,out var junction)){junction=new Junction(site,direction);nodes.Add(site,junction);}
                junction.Approaches.Add(new Approach(spans.Count,fromStart));return junction;
            }
            for(int r=0;r<routes.Length;r++){
                token.ThrowIfCancellationRequested();
                var road=routes[r];var points=road.Directions;
                for(int i=0;i+1<points.Length;i++){
                    if(road.WaterSegments[i]||(points[i]-points[i+1]).sqrMagnitude<1e-20f)continue;
                    var floor=road.Tunnel(i);
                    var curve=floor.HasValue?new SurvivalRoadCurve(points[i],points[i],points[i+1],points[i+1]):
                        new SurvivalRoadCurve(points[Math.Max(0,i-1)],points[i],points[i+1],points[Math.Min(points.Length-1,i+2)]);
                    bool rail=road.IsRail;
                    var start=i==0&&!rail?Endpoint(road.A,points[i],true):null;
                    var end=i+2==points.Length&&!rail?Endpoint(road.B,points[i+1],false):null;
                    SurvivalTunnel? tunnel=null;
                    if(floor.HasValue)
                    {
                        var profile=settings.Profile(road.Class);
                        tunnel=new SurvivalTunnel(points[i],points[i+1],floor.Value,terrain.Radius,
                            profile.RoadWidth*.5f+profile.shoulderWidth+profile.pavementWidth);
                    }
                    spans.Add(new Span(curve,r,i,terrain.Radius,start,end,tunnel));
                }
            }
            return new SurvivalRoadIndex(routes,terrain,spans,token);
        }
        int Partition(int start,int end,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var bounds=Spans[order[start]].Curve.Bounds;
            for(int i=start+1;i<end;i++)bounds.Encapsulate(Spans[order[i]].Curve.Bounds);
            int index=branchCount++;
            var node=new Branch{bounds=bounds,start=start,end=end,left=-1,right=-1};
            if(end-start>8){
                var size=bounds.size;int axis=size.x>=size.y&&size.x>=size.z?0:size.y>=size.z?1:2;
                Array.Sort(order,start,end-start,comparers[axis]);int mid=start+(end-start)/2;
                node.left=Partition(start,mid,token);node.right=Partition(mid,end,token);
            }
            branches[index]=node;
            return index;
        }
        static float BoxDistance(Bounds box,Vector3 point)
        {
            var d=point-box.center;var e=box.extents;
            float x=Math.Max(0,Math.Abs(d.x)-e.x),y=Math.Max(0,Math.Abs(d.y)-e.y),z=Math.Max(0,Math.Abs(d.z)-e.z);
            return x*x+y*y+z*z;
        }
        internal void CollectSpans(Vector3 direction,float metres,List<int> output,CancellationToken token)
        {
            output.Clear();
            if(Spans.Length==0)return;
            float range=metres/Terrain.Radius,limit=range*range;
            void Visit(int index)
            {
                token.ThrowIfCancellationRequested();
                var node=branches[index];
                if(BoxDistance(node.bounds,direction)>limit)return;
                if(node.left>=0){Visit(node.left);Visit(node.right);return;}
                for(int i=node.start;i<node.end;i++){
                    int span=order[i];
                    if(BoxDistance(Spans[span].Curve.Bounds,direction)<=limit)output.Add(span);
                }
            }
            Visit(0);
        }

        internal bool Covers(Double3 unit,float margin,SurvivalRoadSettings settings)
        {
            if(Spans.Length==0)return false;
            float radius=Terrain.Radius;
            var query=unit.Float;
            // Valid lane profiles are at most 65 metres from the centreline.
            float range=(margin+66)/radius;
            float limit=range*range;
            bool NearCurve(Span span,double lo,double hi,double allowance)
            {
                double middle=(lo+hi)*.5;
                double gap=(span.Curve.Evaluate(middle)-unit).Magnitude*radius;
                double variation=(hi-lo)*.5*span.Curve.SpeedBound*radius;
                if(gap>allowance+variation)return false;
                if(gap<=allowance||variation<.25)return true;
                return NearCurve(span,lo,middle,allowance)||NearCurve(span,middle,hi,allowance);
            }
            bool NearJunction(Junction junction)
            {
                if(junction==null||junction.Approaches.Count<2)return false;
                var centre=new Double3(junction.Direction);
                return (centre*(1/centre.Magnitude)-unit).Magnitude*radius<=32+margin;
            }
            bool Visit(int index)
            {
                var node=branches[index];
                if(BoxDistance(node.bounds,query)>limit)return false;
                if(node.left>=0)return Visit(node.left)||Visit(node.right);
                for(int i=node.start;i<node.end;i++)
                {
                    var span=Spans[order[i]];
                    if(BoxDistance(span.Curve.Bounds,query)>limit)continue;
                    var profile=settings.Profile(Routes[span.Route].Class);
                    double edge=profile.RoadWidth*.5+profile.shoulderWidth+profile.pavementWidth+margin;
                    if(NearJunction(span.Start)||NearJunction(span.End)||NearCurve(span,0,1,edge))return true;
                }
                return false;
            }
            return Visit(0);
        }
        internal void Query(Vector3 direction,float distanceMetres,int maximum,List<SurvivalRoadTile> output,CancellationToken token)
        {
            output.Clear();
            if(Spans.Length==0||maximum<=0)return;
            Vector3 point=direction.normalized;
            float range=distanceMetres/Terrain.Radius;
            void TileRange(int span,int lo,int hi)
            {
                if(token.IsCancellationRequested)token.ThrowIfCancellationRequested();
                var item=Spans[span];
                double middle=(lo+(hi-lo)*.5)/item.Tiles;
                float distance=(item.Curve.Evaluate(middle).Float-point).magnitude;
                float bound=(float)((hi-lo)*.5/item.Tiles*item.Curve.SpeedBound)+1e-6f;
                if(distance>range+bound)return;
                if(hi-lo>1){
                    int mid=lo+(hi-lo)/2;TileRange(span,lo,mid);TileRange(span,mid,hi);return;
                }
                var tile=new SurvivalRoadTile(span,lo,distance);
                // Keep the nearest bounded set; exact ties follow deterministic BVH traversal.
                int at=output.Count;
                if(at==maximum){if(output[at-1].Distance<=distance)return;output.RemoveAt(--at);}
                while(at>0&&output[at-1].Distance>distance)at--;
                output.Insert(at,tile);
            }
            void Visit(int index)
            {
                var node=branches[index];if(BoxDistance(node.bounds,point)>range*range)return;
                if(node.left>=0){Visit(node.left);Visit(node.right);return;}
                for(int i=node.start;i<node.end;i++){
                    int span=order[i];if(BoxDistance(Spans[span].Curve.Bounds,point)<=range*range)
                        TileRange(span,0,Spans[span].Tiles);
                }
            }
            Visit(0);
        }
    }
}
