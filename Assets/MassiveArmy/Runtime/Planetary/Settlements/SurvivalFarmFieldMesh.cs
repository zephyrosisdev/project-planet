using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Rendering;

namespace MassiveArmy.Planetary
{
    internal sealed class SurvivalFarmFieldMesh
    {
        internal readonly Double3 Anchor;
        internal readonly List<Vector3> Vertices=new List<Vector3>();
        readonly List<Vector3> normals=new List<Vector3>();
        readonly List<Vector4> coordinates=new List<Vector4>();
        readonly List<int> triangles=new List<int>();
        internal int Fields { get; private set; }
        internal Bounds Bounds { get; private set; }

        internal SurvivalFarmFieldMesh(Double3 anchor) => Anchor=anchor;

        internal void Add(SettlementField field,SurvivalSettlementLayout layout,SurvivalSettlementTerrain terrain,
            Func<Double3,float,float> modifiers,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            float width=(field.B-field.A).magnitude,depth=(field.D-field.A).magnitude;
            int columns=Mathf.Clamp(Mathf.CeilToInt(width/12),2,36);
            int rows=Mathf.Clamp(Mathf.CeilToInt(depth/12),2,36);
            int start=Vertices.Count,stride=columns+1;
            for(int z=0;z<=rows;z++)
            for(int x=0;x<=columns;x++)
            {
                float u=x/(float)columns,v=z/(float)rows;
                var direction=layout.PreciseDirection(field.At(u,v));
                float height=terrain.BaseHeight(direction.Float);
                if(modifiers!=null)height=modifiers(direction,height);
                var vertex=(direction*(terrain.Radius+(double)height+.105)-Anchor).Float;
                var bounds=Bounds;
                if(Vertices.Count==0)bounds=new Bounds(vertex,Vector3.zero);
                else bounds.Encapsulate(vertex);
                Bounds=bounds;
                Vertices.Add(vertex);
                normals.Add(direction.Float);
                float edge=Math.Min(Math.Min(u,1-u)*width,Math.Min(v,1-v)*depth);
                coordinates.Add(new Vector4(u*width,v*depth,(float)field.Use,edge));
                if(x==0||z==0)continue;
                int d=Vertices.Count-1,c=d-1,b=d-stride,a=c-stride;
                triangles.Add(a);triangles.Add(b);triangles.Add(c);
                triangles.Add(b);triangles.Add(d);triangles.Add(c);
            }
            Fields++;
        }

        internal Mesh Upload()
        {
            var mesh=new Mesh{name="Agricultural fields",indexFormat=Vertices.Count>65535?IndexFormat.UInt32:IndexFormat.UInt16};
            mesh.SetVertices(Vertices);
            mesh.SetNormals(normals);
            mesh.SetUVs(0,coordinates);
            mesh.SetTriangles(triangles,0);
            mesh.RecalculateBounds();
            mesh.UploadMeshData(true);
            return mesh;
        }
    }

    internal sealed class SurvivalFarmFieldView : IDisposable
    {
        const float Range=22000, Prefetch=3500, TileSize=1600;
        sealed class Tile
        {
            internal int Site;
            internal Double3 Anchor;
            internal SurvivalFarmFieldMesh Data;
            internal Mesh Mesh;
            internal int Count;
            internal Bounds Bounds;
            internal Matrix4x4 Transform;
        }

        readonly PlanetDevelopment world;
        readonly SurvivalSettlementGeneration generation;
        readonly CancellationTokenSource lifetime=new CancellationTokenSource();
        readonly List<Tile> visible=new List<Tile>();
        readonly Plane[] planes=new Plane[6];
        List<Tile> tiles=new List<Tile>();
        Task<List<Tile>> pending;
        Material material;
        Vector3 requested;
        int requestedRevision=-1,revision=-1;
        internal int VisibleFields { get; private set; }

        internal SurvivalFarmFieldView(PlanetDevelopment world,SurvivalSettlementGeneration generation)
        { this.world=world;this.generation=generation; }

        internal void Present(Double3 eye)
        {
            visible.Clear();
            VisibleFields=0;
            int edits=world.definition.Edits.Revision;
            if(pending?.IsCompleted==true)
            {
                if(pending.IsCompletedSuccessfully&&requestedRevision==edits)
                {
                    var next=pending.Result;
                    var keep=new HashSet<Tile>(next);
                    foreach(var tile in tiles)if(!keep.Contains(tile))ArmyLifetime.Destroy(tile.Mesh);
                    tiles=next;
                    revision=requestedRevision;
                }
                else
                {
                    if(pending.IsFaulted)Debug.LogException(pending.Exception.GetBaseException());
                    requestedRevision=-1;
                }
                pending=null;
            }
            float radius=generation.Terrain.Radius;
            if(eye.Magnitude-radius>Range+world.definition.ReliefBound)return;
            var direction=PlanetPrecisionPolicy.Direction(eye);
            if(pending==null&&(requestedRevision!=edits||(requested-direction).sqrMagnitude*radius*radius>Prefetch*Prefetch*.49f))
            {
                requested=direction;
                requestedRevision=edits;
                var previous=revision==edits?tiles:null;
                var modifiers=world.definition.Edits.CaptureHeightModifier();
                var token=lifetime.Token;
                pending=Task.Run(()=>Survey(direction,previous,modifiers,token),token);
            }
            if(tiles.Count==0||edits!=revision)return;
            GeometryUtility.CalculateFrustumPlanes(world.View,planes);
            int uploads=0;
            foreach(var tile in tiles)
            {
                if(tile.Count==0)continue;
                var position=world.RenderBodyPosition(tile.Anchor);
                var bounds=tile.Bounds;
                bounds.center+=position;
                if(!GeometryUtility.TestPlanesAABB(planes,bounds))continue;
                if(tile.Mesh==null)
                {
                    if(uploads>=2)continue;
                    tile.Mesh=tile.Data.Upload();
                    tile.Data=null;
                    uploads++;
                }
                tile.Transform=Matrix4x4.Translate(position);
                visible.Add(tile);
                VisibleFields+=tile.Count;
            }
        }

        List<Tile> Survey(Vector3 direction,List<Tile> previous,Func<Double3,float,float> modifiers,CancellationToken token)
        {
            var terrain=generation.Terrain;
            var atlas=generation.Atlas;
            var settings=generation.Settings;
            var sites=new List<int>();
            atlas.Nearby(direction,Range+Prefetch+settings.demographics.maximumRadiusMetres,sites);
            var cached=new Dictionary<int,List<Tile>>();
            if(previous!=null)foreach(var tile in previous)
            {
                if(!cached.TryGetValue(tile.Site,out var group))cached.Add(tile.Site,group=new List<Tile>());
                group.Add(tile);
            }
            var result=new List<Tile>(sites.Count);
            foreach(int index in sites)
            {
                token.ThrowIfCancellationRequested();
                if(cached.TryGetValue(index,out var group)){result.AddRange(group);continue;}
                var site=atlas.Sites[index];
                var layout=new SurvivalSettlementLayout(terrain,settings,site,generation.Reservation);
                var anchor=new Double3(site.Direction)*(terrain.Radius+(double)site.Elevation);
                var chunks=new Dictionary<Vector2Int,SurvivalFarmFieldMesh>();
                layout.VisitFields(field=>
                {
                    var centre=field.At(.5f,.5f);
                    var key=new Vector2Int(Mathf.FloorToInt(centre.x/TileSize),Mathf.FloorToInt(centre.y/TileSize));
                    if(!chunks.TryGetValue(key,out var data))chunks.Add(key,data=new SurvivalFarmFieldMesh(anchor));
                    data.Add(field,layout,terrain,modifiers,token);
                });
                foreach(var data in chunks.Values)
                    result.Add(new Tile{Site=index,Anchor=anchor,Count=data.Fields,Data=data,Bounds=data.Bounds});
            }
            return result;
        }

        internal void Draw(CommandBuffer commands)
        {
            if(visible.Count==0)return;
            if(material==null)
                material=new Material(Resources.Load<Shader>("MassiveArmy/SurvivalFarmFields")){name="Settlement crop and pasture"};
            foreach(var tile in visible)commands.DrawMesh(tile.Mesh,tile.Transform,material,0,0);
        }

        public void Dispose()
        {
            lifetime.Cancel();
            if(pending==null)lifetime.Dispose();
            else pending.ContinueWith(done=>{_=done.Exception;lifetime.Dispose();},TaskScheduler.Default);
            foreach(var tile in tiles)ArmyLifetime.Destroy(tile.Mesh);
            ArmyLifetime.Destroy(material);
        }
    }
}
