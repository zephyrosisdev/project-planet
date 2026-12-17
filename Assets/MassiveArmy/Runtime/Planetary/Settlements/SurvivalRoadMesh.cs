using System;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;

namespace MassiveArmy.Planetary
{
    internal sealed partial class SurvivalRoadMesh
    {
        internal readonly List<Vector3> Vertices=new List<Vector3>(),Normals=new List<Vector3>();
        internal const int SurfaceBandCount=4;
        internal readonly List<int>[] Triangles={new List<int>(),new List<int>(),new List<int>(),new List<int>(),new List<int>(),new List<int>()};
        internal readonly List<SurvivalTunnel> Tunnels=new List<SurvivalTunnel>();
        internal readonly Double3 Anchor;
        internal const float BridgeDeckLift=.25f;
        readonly double surfaceLift;
        internal int TileCount {get;private set;}
        internal int StreetCount {get;private set;}
        SurvivalRoadMesh(Double3 anchor,double surfaceLift){Anchor=anchor;this.surfaceLift=surfaceLift;}
        static Double3 Lateral(Double3 up,Double3 side,float offset,float radius)
        {
            var direction=up+side*(offset/radius);
            return direction*(1/direction.Magnitude);
        }
        bool AddPoint(Double3 direction,SurvivalSettlementTerrain terrain,Func<Double3,float,float> modifiers,double liftAdjustment=0,float? deckHeight=null)
        {
            float h=terrain.BaseHeight(direction.Float);
            if(modifiers!=null)h=modifiers(direction,h);
            var point=direction*(terrain.Radius+(double)(deckHeight??h)+surfaceLift+liftAdjustment);
            Vertices.Add((point-Anchor).Float);Normals.Add(direction.Float);
            return deckHeight.HasValue||h>=terrain.OceanHeight;
        }

        readonly struct Band
        {
            internal readonly float End;
            internal readonly int Material;
            internal readonly bool Dashed;
            internal Band(float end,int material,bool dashed=false){End=end;Material=material;Dashed=dashed;}
        }
        // Each band owns its area. Markings and medians share vertices with the paved surface.
        static void CrossSection(SurvivalRoadProfile profile,List<Band> bands)
        {
            bands.Clear();
            float start=-profile.RoadWidth*.5f,x=start;
            bands.Add(new Band(start-profile.shoulderWidth-profile.pavementWidth,0));
            if(profile.pavementWidth>0)bands.Add(new Band(start-profile.shoulderWidth,3));
            if(profile.shoulderWidth>0)bands.Add(new Band(start,1));
            for(int i=0;i<profile.reverseLanes+profile.forwardLanes;i++){
                x+=profile.laneWidth;
                bool divider=i+1==profile.reverseLanes&&profile.forwardLanes>0;
                if(divider&&profile.medianWidth>0){
                    bands.Add(new Band(x,0));x+=profile.medianWidth;bands.Add(new Band(x,1));continue;
                }
                if(profile.laneMarkings&&i+1<profile.forwardLanes+profile.reverseLanes){
                    bands.Add(new Band(x-.085f,0));bands.Add(new Band(x+.085f,2,!divider));
                }
                else bands.Add(new Band(x,0));
            }
            if(profile.shoulderWidth>0)bands.Add(new Band(x+profile.shoulderWidth,1));
            if(profile.pavementWidth>0)bands.Add(new Band(x+profile.shoulderWidth+profile.pavementWidth,3));
        }
        static void RailSection(List<Band> bands,float siding=0)
        {
            bands.Clear();
            bands.Add(new Band(-3,0));
            bands.Add(new Band(-.80f,1));
            bands.Add(new Band(-.69f,3));
            bands.Add(new Band(.69f,1));
            bands.Add(new Band(.80f,3));
            if(siding>0)
            {
                bands.Add(new Band(.8f+siding*.42f,1));
                bands.Add(new Band(.8f+siding*.45f,3));
                bands.Add(new Band(.8f+siding*.89f,1));
                bands.Add(new Band(.8f+siding*.92f,3));
            }
            bands.Add(new Band(3+siding,1));
            if(siding>0)bands.Add(new Band(3.05f+siding,3));
        }
        internal static SurvivalRoadMesh Build(SurvivalRoadIndex index,SurvivalRoadSettings settings,Double3 observer,
            Func<Double3,float,float> modifiers,CancellationToken token,double surfaceLift=.075,float maximumJunctionRadius=160,
            bool simplified=false)
        {
            var terrain=index.Terrain;
            var focus=observer*(1/Math.Max(1,observer.Magnitude));
            var mesh=new SurvivalRoadMesh(focus*terrain.Radius,surfaceLift);
            var tiles=new List<SurvivalRoadTile>(settings.visibleTileLimit);
            index.Query(focus.Float,settings.viewDistance,settings.visibleTileLimit,tiles,token);
            var bands=new List<Band>(40);
            var junctions=new Dictionary<SurvivalRoadIndex.Junction,JunctionSurface>();
            var stations=new HashSet<int>();
            void Station(SurvivalRoadIndex.Span span,bool start,int site)
            {
                if(!stations.Add(site))return;
                const int rows=8;
                double reach=Math.Min(1,48/Math.Max(1,span.Curve.SpeedBound*terrain.Radius));
                int first=mesh.Vertices.Count;
                bool before=false;
                for(int i=0;i<=rows;i++)
                {
                    double t=reach*i/rows;
                    if(!start)t=1-t;
                    var up=span.Curve.Evaluate(t);
                    var side=new Double3(Vector3.Cross(up.Float,span.Curve.Forward(t)).normalized);
                    bool left=mesh.AddPoint(Lateral(up,side,3.3f,terrain.Radius),terrain,modifiers,.18);
                    bool right=mesh.AddPoint(Lateral(up,side,7.2f,terrain.Radius),terrain,modifiers,.18);
                    if(before&&left&&right)
                    {
                        int a=first+(i-1)*2,b=a+1,c=a+2,d=a+3;
                        if(start)mesh.Triangles[3].AddRange(new[]{a,c,b,b,c,d});
                        else mesh.Triangles[3].AddRange(new[]{a,b,c,b,d,c});
                    }
                    before=left&&right;
                }
            }
            void Fascia(SurvivalRoadIndex.Span span,double from,double to,float width,Vector2 heights)
            {
                const int rows=16;
                for(int side=-1;side<=1;side+=2)
                {
                    int first=mesh.Vertices.Count;
                    for(int i=0;i<=rows;i++)
                    {
                        double t=from+(to-from)*i/rows;
                        var up=span.Curve.Evaluate(t);
                        var lateral=new Double3(Vector3.Cross(up.Float,span.Curve.Forward(t)).normalized);
                        var edge=Lateral(up,lateral,side*width,terrain.Radius);
                        float height=Mathf.Lerp(heights.x,heights.y,(float)t);
                        mesh.AddPoint(edge,terrain,null,BridgeDeckLift-surfaceLift,height);
                        mesh.AddPoint(edge,terrain,null,BridgeDeckLift-surfaceLift-.7,height);
                        if(i==0)continue;
                        int a=first+(i-1)*2,b=a+1,c=a+2,d=a+3;
                        if(side==1)mesh.Triangles[3].AddRange(new[]{a,c,b,b,c,d});
                        else mesh.Triangles[3].AddRange(new[]{a,b,c,b,d,c});
                    }
                }
            }
            void TunnelSurface(SurvivalTunnel tunnel,SurvivalRoadProfile profile)
            {
                void Strip(float horizontalA,float verticalA,float horizontalB,float verticalB,Double3 normal,int material)
                {
                    int first=mesh.Vertices.Count;
                    void Point(double t,float x,float y)
                    {
                        var point=tunnel.Start+tunnel.Forward*(t*tunnel.Length)+tunnel.Right*x+tunnel.Up*y;
                        mesh.Vertices.Add((point-mesh.Anchor).Float);
                        mesh.Normals.Add(normal.Float);
                    }
                    Point(0,horizontalA,verticalA);
                    Point(0,horizontalB,verticalB);
                    Point(1,horizontalA,verticalA);
                    Point(1,horizontalB,verticalB);
                    mesh.Triangles[material].AddRange(new[]{first,first+2,first+1,first+2,first+3,first+1});
                }
                float width=tunnel.HalfWidth,roof=SurvivalTunnel.Clearance;
                float asphalt=profile.RoadWidth*.5f;
                Strip(asphalt,0,-asphalt,0,tunnel.Up,4);
                Strip(width,0,asphalt,0,tunnel.Up,5);
                Strip(-asphalt,0,-width,0,tunnel.Up,5);
                Strip(width,roof,width,0,tunnel.Right*(-1),5);
                Strip(-width,0,-width,roof,tunnel.Right,5);
                Strip(-width,roof,width,roof,tunnel.Up*(-1),5);
                // Both ends need exterior faces beside the portal cut.
                Strip(width,0,width,roof,tunnel.Right,5);
                Strip(-width,roof,-width,0,tunnel.Right*(-1),5);
                Strip(width,roof,-width,roof,tunnel.Up,5);
            }
            JunctionSurface Junction(SurvivalRoadIndex.Junction node)
            {
                if(node==null||node.Approaches.Count<2||
                    (node.Direction-focus.Float).magnitude*terrain.Radius>settings.viewDistance+SurvivalRoadIndex.TileLength*2)return null;
                if(!junctions.TryGetValue(node,out var surface)){
                    surface=JunctionSurface.Create(index,node,settings,maximumJunctionRadius);
                    junctions.Add(node,surface);
                }
                return surface;
            }
            var tunnelSpans=new HashSet<int>();
            foreach(var tile in tiles){
                token.ThrowIfCancellationRequested();
                var span=index.Spans[tile.Span];var route=index.Routes[span.Route];
                var profile=settings.Profile(route.Class);
                bool rail=route.IsRail;
                bool freight=route.Class==SurvivalRouteClass.FreightYard;
                if(simplified)
                {
                    float width=profile.RoadWidth*.5f+profile.shoulderWidth+profile.pavementWidth;
                    bands.Clear();
                    bands.Add(new Band(-width,0));
                    bands.Add(new Band(width,rail?1:0));
                }
                else if(rail)RailSection(bands,freight?.001f:0);
                else CrossSection(profile,bands);
                if(!simplified&&rail&&!freight&&span.Segment==0&&tile.Index==0)Station(span,true,route.A);
                if(!simplified&&rail&&!freight&&span.Segment==route.Directions.Length-2&&tile.Index==span.Tiles-1)Station(span,false,route.B);
                var deck=route.Deck(span.Segment);
                bool near=tile.Distance*terrain.Radius<=settings.markingDistance;
                int steps=simplified?12:near?48:16;
                var start=Junction(span.Start);var end=Junction(span.End);
                bool openStart=span.Start!=null&&start==null,openEnd=span.End!=null&&end==null;
                double spanLength=(openStart||openEnd)?(span.Curve.Evaluate(1)-span.Curve.Evaluate(0)).Magnitude*terrain.Radius:0;
                double from=Math.Max(tile.Index/(double)span.Tiles,start?.Cuts[tile.Span]??0);
                double to=Math.Min((tile.Index+1)/(double)span.Tiles,end?.Cuts[tile.Span]??1);
                if(to<=from)continue;
                if(span.Tunnel.HasValue)
                {
                    if(!simplified&&tunnelSpans.Add(tile.Span))
                    {
                        var tunnel=span.Tunnel.Value;
                        TunnelSurface(tunnel,profile);
                        mesh.Tunnels.Add(tunnel);
                        mesh.TileCount++;
                    }
                    continue;
                }
                if(deck.HasValue)Fascia(span,from,to,bands[bands.Count-1].End,deck.Value);
                int first=mesh.Vertices.Count;
                bool previousDry=true;
                for(int row=0;row<=steps;row++){
                    double t=row==steps?to:from+(to-from)*row/steps;
                    var up=span.Curve.Evaluate(t);
                    var side=new Double3(Vector3.Cross(up.Float,span.Curve.Forward(t)).normalized);
                    bool submerged=false;
                    if(freight&&!simplified)RailSection(bands,Mathf.SmoothStep(.001f,3.6f,(span.Segment+(float)t)/2));
                    for(int j=0;j<bands.Count;j++){
                        double lift=rail&&(bands[j].Material==3||j+1<bands.Count&&bands[j+1].Material==3)?.07:0;
                        float? elevation=deck.HasValue?Mathf.Lerp(deck.Value.x,deck.Value.y,(float)t):null;
                        if(deck.HasValue)lift+=BridgeDeckLift-surfaceLift-(simplified?.065:0);
                        submerged|=!mesh.AddPoint(Lateral(up,side,bands[j].End,terrain.Radius),terrain,modifiers,lift,elevation);
                    }
                    if(row==0){previousDry=!submerged;continue;}
                    if(previousDry&&!submerged){
                        int current=first+row*bands.Count;
                        bool merged=(openStart&&spanLength*t<18)||(openEnd&&spanLength*(1-t)<18);
                        for(int j=1;j<bands.Count;j++){
                            var band=bands[j];
                            int material=band.Material==2&&(!near||merged||(band.Dashed&&(row/2)%3!=0))?0:band.Material;
                            var triangles=mesh.Triangles[material];
                            int a=current+j-1-bands.Count,b=a+1,c=current+j-1,d=c+1;
                            triangles.Add(a);triangles.Add(c);triangles.Add(b);
                            triangles.Add(b);triangles.Add(c);triangles.Add(d);
                        }
                    }
                    previousDry=!submerged;
                }
                mesh.TileCount++;
            }
            foreach(var junction in junctions.Values)junction?.Append(mesh,terrain,modifiers);
            return mesh;
        }

        internal void AppendStreet(SettlementStreet street,SurvivalSettlementTerrain terrain,Func<Double3,float,float> modifiers,float spacing=3)
        {
            int rows=street.Segments(spacing);
            int first=Vertices.Count;
            bool lastDry=false,hasSurface=false;
            for(int row=0;row<=rows;row++)
            {
                float t=row/(float)rows;
                var up=street.Point(t);
                var tangent=t<1?street.Point(Math.Min(1,t+.005f))-up:up-street.Point(t-.005f);
                var across=Double3.Cross(up,tangent);
                var side=across*(1/across.Magnitude);
                // District asphalt goes under the regional surface and its markings at joins.
                bool dry=AddPoint(Lateral(up,side,-street.Width*.5f,terrain.Radius),terrain,modifiers,-.08);
                dry=AddPoint(Lateral(up,side,street.Width*.5f,terrain.Radius),terrain,modifiers,-.08)&&dry;
                if(lastDry&&dry)
                {
                    int a=first+(row-1)*2,b=a+1,c=a+2,d=a+3;
                    var triangles=Triangles[0];
                    triangles.Add(a);triangles.Add(c);triangles.Add(b);
                    triangles.Add(b);triangles.Add(c);triangles.Add(d);
                    hasSurface=true;
                }
                lastDry=dry;
            }
            if(hasSurface)StreetCount++;
        }
    }
}
