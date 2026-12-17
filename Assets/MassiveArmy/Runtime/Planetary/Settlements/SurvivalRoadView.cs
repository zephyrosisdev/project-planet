using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace MassiveArmy.Planetary
{
    // Observer-centred road splats share the planet's terrain pass. Each layer has
    // a separate update cadence so a ground tile never triggers a 100 km rebake.
    internal sealed class SurvivalRoadView : IDisposable
    {
        internal const float DistantRange=100000;
        const int Resolution=512;
        static readonly float[] Ranges={512,8192,112000};
        static readonly int[] Textures={
            Shader.PropertyToID("_SurvivalRoadNear"),Shader.PropertyToID("_SurvivalRoadMiddle"),Shader.PropertyToID("_SurvivalRoadFar")};
        static readonly int Origins=Shader.PropertyToID("_SurvivalRoadOrigins");
        static readonly int Rights=Shader.PropertyToID("_SurvivalRoadRights");
        static readonly int Forwards=Shader.PropertyToID("_SurvivalRoadForwards");
        static readonly int Eye=Shader.PropertyToID("_SurvivalRoadEye");

        readonly struct Tile
        {
            internal readonly Vector3 Up,Right,Forward;
            internal readonly Double3 Anchor;
            internal readonly float Half,Radius;

            internal Tile(Vector3 up,float half,float radius)
            {
                Up=up;
                Radius=radius;
                Half=half;
                Right=Vector3.Cross(Mathf.Abs(up.y)>.9f?Vector3.forward:Vector3.up,up).normalized;
                Forward=Vector3.Cross(up,Right);
                var centre=new Double3(up);
                Anchor=centre*(radius/centre.Magnitude);
            }

            internal Vector2 Pixel(Double3 direction)
            {
                var delta=direction*Radius-Anchor;
                float scale=Resolution/(2*Half);
                return new Vector2((float)(delta.x*Right.x+delta.y*Right.y+delta.z*Right.z)*scale+Resolution*.5f,
                    (float)(delta.x*Forward.x+delta.y*Forward.y+delta.z*Forward.z)*scale+Resolution*.5f);
            }
        }

        sealed class Layer
        {
            internal Tile Requested,Current;
            internal Texture2D Texture;
            internal Task<(byte[] pixels,bool hasRoad)> Pending;
            internal SurvivalRoadMesh RequestedSurface,CurrentSurface;
            internal float Next;
            internal bool Valid,HasRoad;
        }

        readonly PlanetDevelopment world;
        readonly SurvivalRoadIndex index;
        readonly SurvivalSettlementAtlas atlas;
        readonly SurvivalSettlementSettings settings;
        readonly Layer[] layers={new Layer(),new Layer(),new Layer()};
        readonly CancellationTokenSource lifetime=new CancellationTokenSource();
        readonly Vector4[] origins=new Vector4[Ranges.Length],rights=new Vector4[Ranges.Length],forwards=new Vector4[Ranges.Length];

        internal int VisibleTiles {get;private set;}
        internal bool DistantRoadsReady => layers[2].Valid&&layers[2].HasRoad;
        internal bool HasNearCoverage(Double3 eye)
        {
            var layer=layers[0];
            return layer.Valid&&(layer.Current.Up-PlanetPrecisionPolicy.Direction(eye)).magnitude*index.Terrain.Radius<layer.Current.Half*.52f;
        }

        internal SurvivalRoadView(PlanetDevelopment world,SurvivalRoadIndex index,SurvivalSettlementSettings settings,SurvivalSettlementAtlas atlas)
        {
            this.world=world;
            this.index=index;
            this.settings=settings;
            this.atlas=atlas;
        }

        internal void Present(Double3 observer,SurvivalRoadMesh closeSurface)
        {
            double altitude=observer.Magnitude-index.Terrain.Radius-world.definition.ReliefBound;
            var direction=PlanetPrecisionPolicy.Direction(observer);
            VisibleTiles=0;
            float lastHalf=0;
            for(int i=0;i<layers.Length;i++)
            {
                var layer=layers[i];
                var surface=i==0?closeSurface:null;
                float half=Math.Min(Ranges[i],index.Terrain.Radius*.68f);
                bool enabled=half>lastHalf&&altitude<=108000&&altitude<half*3;
                lastHalf=half;
                if(layer.Pending?.IsCompleted==true)
                {
                    if(layer.Pending.IsCompletedSuccessfully && enabled &&
                        (layer.Requested.Up-direction).magnitude*index.Terrain.Radius<half*.8f)
                    {
                        if(layer.Texture==null)
                        {
                            layer.Texture=new Texture2D(Resolution,Resolution,TextureFormat.R8,true,true)
                                {name="Settlement road splat "+i,filterMode=FilterMode.Trilinear,wrapMode=TextureWrapMode.Clamp};
                        }
                        var result=layer.Pending.Result;
                        layer.Texture.SetPixelData(result.pixels,0);
                        layer.Texture.Apply(true,false);
                        layer.Current=layer.Requested;
                        layer.CurrentSurface=layer.RequestedSurface;
                        layer.Valid=true;
                        layer.HasRoad=result.hasRoad;
                    }
                    else if(layer.Pending.IsFaulted)Debug.LogException(layer.Pending.Exception.GetBaseException());
                    layer.Pending=null;
                }
                if(!enabled)continue;
                if(layer.Valid)VisibleTiles++;
                if(layer.Pending!=null||Time.unscaledTime<layer.Next||
                    layer.Valid&&layer.CurrentSurface==surface&&
                    (layer.Current.Up-direction).magnitude*index.Terrain.Radius<half*.28f)continue;
                layer.Next=Time.unscaledTime+.2f;
                var tile=new Tile(direction,half,index.Terrain.Radius);
                layer.Requested=tile;
                layer.RequestedSurface=surface;
                var token=lifetime.Token;
                layer.Pending=Task.Run(()=>Bake(tile,surface,token),token);
            }
        }

        (byte[] pixels,bool hasRoad) Bake(Tile tile,SurvivalRoadMesh surface,CancellationToken token)
        {
            var pixels=new byte[Resolution*Resolution];
            var spans=new List<int>();
            float search=tile.Half*1.53f;
            index.CollectSpans(tile.Up,search,spans,token);
            float metresPerPixel=tile.Half*2/Resolution;
            foreach(int entry in spans)
            {
                var span=index.Spans[entry];
                if(span.Tunnel.HasValue)continue;
                var curve=span.Curve;
                var profile=settings.roads.Profile(index.Routes[span.Route].Class);
                float width=profile.RoadWidth+2*(profile.shoulderWidth+profile.pavementWidth);
                double lengthBound=curve.SpeedBound*tile.Radius;
                void Paint(double from,double to,Double3 a,Double3 b)
                {
                    token.ThrowIfCancellationRequested();
                    double middle=(from+to)*.5;
                    var point=curve.Evaluate(middle);
                    double reach=(to-from)*lengthBound*.5;
                    if((point*tile.Radius-tile.Anchor).Magnitude>search+reach+width) return;
                    if(reach>Math.Max(1,metresPerPixel)*.75)
                    {
                        Paint(from,middle,a,point);
                        Paint(middle,to,point,b);
                        return;
                    }
                    Stroke(pixels,tile.Pixel(a),tile.Pixel(b),width/metresPerPixel);
                }
                Paint(0,1,curve.Evaluate(0),curve.Evaluate(1));
            }
            // At the widest level arterial approaches remain legible. Denser
            // district streets are resolved by the closer layers.
            if(metresPerPixel<=40)
            {
                var sites=new List<int>();
                atlas.Nearby(tile.Up,search+settings.demographics.maximumRadiusMetres,sites);
                foreach(int i in sites)
                {
                    token.ThrowIfCancellationRequested();
                    var layout=new SurvivalSettlementLayout(index.Terrain,settings,atlas.Sites[i]);
                    layout.VisitStreets(tile.Up,search,metresPerPixel,street=>
                    {
                        int segments=street.Curved?street.Segments(Math.Max(3,metresPerPixel)):1;
                        var previous=tile.Pixel(street.Point(0));
                        for(int step=1;step<=segments;step++)
                        {
                            var current=tile.Pixel(street.Point(step/(float)segments));
                            Stroke(pixels,previous,current,street.Width/metresPerPixel);
                            previous=current;
                        }
                    });
                }
            }
            if(surface!=null)PaintMeshFootprint(pixels,tile,surface,token);
            return (pixels,Array.Exists(pixels,pixel=>pixel>0));
        }

        static void PaintMeshFootprint(byte[] pixels,Tile tile,SurvivalRoadMesh surface,CancellationToken token)
        {
            // Project the submitted triangles onto the same radial chart the terrain uses.
            // Merge four subsample bits across triangles to avoid cracks between lanes.
            var coverage=new byte[pixels.Length];
            var points=new Vector2[surface.Vertices.Count];
            for(int i=0;i<points.Length;i++)
            {
                if((i&255)==0)token.ThrowIfCancellationRequested();
                var position=surface.Anchor+new Double3(surface.Vertices[i]);
                points[i]=tile.Pixel(position*(1/position.Magnitude));
            }
            for(int section=0;section<SurvivalRoadMesh.SurfaceBandCount;section++)
            {
                var band=surface.Triangles[section];
                for(int i=0;i<band.Count;i+=3)
                {
                    if((i&255)==0)token.ThrowIfCancellationRequested();
                    PaintTriangle(coverage,points[band[i]],points[band[i+1]],points[band[i+2]]);
                }
            }
            var centre=tile.Pixel(surface.Anchor*(1/surface.Anchor.Magnitude));
            float metresPerPixel=tile.Half*2/Resolution;
            float radius=405/metresPerPixel;
            int x0=Math.Max(0,Mathf.FloorToInt(centre.x-radius)),x1=Math.Min(Resolution-1,Mathf.CeilToInt(centre.x+radius));
            int y0=Math.Max(0,Mathf.FloorToInt(centre.y-radius)),y1=Math.Min(Resolution-1,Mathf.CeilToInt(centre.y+radius));
            for(int y=y0;y<=y1;y++)
            {
                token.ThrowIfCancellationRequested();
                for(int x=x0;x<=x1;x++)
                {
                    float distance=(new Vector2(x+.5f,y+.5f)-centre).magnitude*metresPerPixel;
                    float weight=1-Mathf.SmoothStep(0,1,(distance-335)/70);
                    int at=y*Resolution+x;
                    int samples=coverage[at];
                    int hits=(samples&1)+((samples>>1)&1)+((samples>>2)&1)+((samples>>3)&1);
                    pixels[at]=(byte)Mathf.RoundToInt(Mathf.Lerp(pixels[at],hits*63.75f,weight));
                }
            }
        }

        static void PaintTriangle(byte[] pixels,Vector2 a,Vector2 b,Vector2 c)
        {
            float Edge(Vector2 from,Vector2 to,Vector2 point)=>
                (to.x-from.x)*(point.y-from.y)-(to.y-from.y)*(point.x-from.x);
            float area=Edge(a,b,c);
            if(Mathf.Abs(area)<.00001f)return;
            float sign=Mathf.Sign(area);
            int x0=Math.Max(0,Mathf.FloorToInt(Math.Min(a.x,Math.Min(b.x,c.x))));
            int y0=Math.Max(0,Mathf.FloorToInt(Math.Min(a.y,Math.Min(b.y,c.y))));
            int x1=Math.Min(Resolution-1,Mathf.FloorToInt(Math.Max(a.x,Math.Max(b.x,c.x))));
            int y1=Math.Min(Resolution-1,Mathf.FloorToInt(Math.Max(a.y,Math.Max(b.y,c.y))));
            for(int y=y0;y<=y1;y++)
            for(int x=x0;x<=x1;x++)
            {
                int at=y*Resolution+x;
                for(int i=0;i<4;i++)
                {
                    int bit=1<<i;
                    if((pixels[at]&bit)!=0)continue;
                    var point=new Vector2(x+.25f+.5f*(i&1),y+.25f+.5f*(i>>1));
                    if(Edge(a,b,point)*sign>=0&&Edge(b,c,point)*sign>=0&&Edge(c,a,point)*sign>=0)
                        pixels[at]|=(byte)bit;
                }
            }
        }

        static void Stroke(byte[] pixels,Vector2 a,Vector2 b,float width)
        {
            float radius=Math.Max(.66f,width*.5f);
            float extent=radius+.7f;
            int x0=Math.Max(0,Mathf.FloorToInt(Math.Min(a.x,b.x)-extent));
            int z0=Math.Max(0,Mathf.FloorToInt(Math.Min(a.y,b.y)-extent));
            int x1=Math.Min(Resolution-1,Mathf.CeilToInt(Math.Max(a.x,b.x)+extent));
            int z1=Math.Min(Resolution-1,Mathf.CeilToInt(Math.Max(a.y,b.y)+extent));
            var delta=b-a;
            float inverseLength=1/Math.Max(.0001f,delta.sqrMagnitude);
            for(int z=z0;z<=z1;z++)
            for(int x=x0;x<=x1;x++)
            {
                var offset=new Vector2(x+.5f-a.x,z+.5f-a.y);
                var nearest=offset-delta*Mathf.Clamp01(Vector2.Dot(offset,delta)*inverseLength);
                float coverage=Mathf.Clamp01((extent-nearest.magnitude)/1.2f);
                int pixel=z*Resolution+x;
                pixels[pixel]=Math.Max(pixels[pixel],(byte)(coverage*255));
            }
        }

        internal void Bind(MaterialPropertyBlock block)
        {
            for(int i=0;i<layers.Length;i++)
            {
                var layer=layers[i];
                if(!layer.Valid)
                {
                    origins[i]=Vector4.zero;
                    block.SetTexture(Textures[i],Texture2D.blackTexture);
                    continue;
                }
                var tile=layer.Current;
                var p=world.RenderBodyPosition(tile.Anchor);
                origins[i]=new Vector4(p.x,p.y,p.z,1/(2*tile.Half));
                rights[i]=tile.Right;
                forwards[i]=tile.Forward;
                block.SetTexture(Textures[i],layer.Texture);
            }
            block.SetVectorArray(Origins,origins);
            block.SetVectorArray(Rights,rights);
            block.SetVectorArray(Forwards,forwards);
            block.SetVector(Eye,world.View.transform.position);
        }

        public void Dispose()
        {
            lifetime.Cancel();
            var pending=new List<Task>();
            foreach(var layer in layers)
            {
                ArmyLifetime.Destroy(layer.Texture);
                if(layer.Pending!=null)pending.Add(layer.Pending);
            }
            Task.WhenAll(pending).ContinueWith(done=>{_=done.Exception;lifetime.Dispose();},TaskScheduler.Default);
        }
    }
}
