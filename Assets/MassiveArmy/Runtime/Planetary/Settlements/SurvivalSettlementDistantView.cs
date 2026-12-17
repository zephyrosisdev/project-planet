using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Rendering;

namespace MassiveArmy.Planetary
{
    // Chunk culling changes submission work rather than the set of buildings represented.
    internal sealed class SurvivalSettlementDistantView : IDisposable
    {
        const int ChunkCells=16;
        const float Range=250000;
        const float Prefetch=18000;

        sealed class Chunk
        {
            internal Double3 Centre;
            internal Quaternion Rotation;
            internal float Radius;
            internal SettlementPlot[] Buildings;
            internal Mesh[] Proxies;
            internal Matrix4x4[] Transforms;
            internal Mesh Mesh;
            internal int MeshBuildings;
            internal int ClaimRevision=-1;
            internal bool Far;
        }

        sealed class Group
        {
            internal int Site;
            internal Chunk[] Chunks;
        }

        readonly PlanetDevelopment world;
        readonly SurvivalSettlementGeneration generation;
        readonly CancellationTokenSource lifetime=new CancellationTokenSource();
        readonly Matrix4x4[] matrices=new Matrix4x4[511];
        readonly Plane[] planes=new Plane[6];
        readonly Dictionary<Mesh,List<Matrix4x4>> batches=new Dictionary<Mesh,List<Matrix4x4>>();
        readonly List<(Mesh Mesh,Matrix4x4 Transform)> chunksToDraw=new List<(Mesh,Matrix4x4)>();
        readonly HashSet<int> coveredSites=new HashSet<int>();
        readonly Func<ulong,bool> visible;
        Task<List<Group>> pending;
        List<Group> groups=new List<Group>();
        Vector3 requested;
        double nextSurvey;
        (object Owner,int Count) claims;
        int claimRevision;
        Material material;
        internal int VisibleBuildings {get;private set;}

        internal SurvivalSettlementDistantView(PlanetDevelopment world,SurvivalSettlementGeneration generation)
        {
            this.world=world;
            this.generation=generation;
            visible=world.SettlementBuildingVisible;
        }

        internal bool CoversSite(int site)=>coveredSites.Contains(site);

        internal void UpdateSurvey(Double3 eye)
        {
            float radius=generation.Terrain.Radius;
            if(pending?.IsCompleted==true)
            {
                if(pending.IsCompletedSuccessfully)
                {
                    var next=pending.Result;
                    var keep=new HashSet<Group>(next);
                    foreach(var group in groups)if(!keep.Contains(group))Destroy(group);
                    groups=next;
                    coveredSites.Clear();
                    foreach(var group in groups)coveredSites.Add(group.Site);
                }
                else if(pending.IsFaulted)Debug.LogException(pending.Exception.GetBaseException());
                pending=null;
            }
            if(eye.Magnitude-radius>Range+world.definition.ReliefBound)return;
            var direction=PlanetPrecisionPolicy.Direction(eye);
            double now=Time.unscaledTimeAsDouble;
            if(pending==null&&now>=nextSurvey&&
                (groups.Count==0||(direction-requested).magnitude*radius>=8000))
            {
                requested=direction;
                nextSurvey=now+1;
                var token=lifetime.Token;
                var atlas=generation.Atlas;
                var previous=groups;
                pending=Task.Run(()=>Survey(atlas,direction,previous,token),token);
            }
        }

        internal void Present(Double3 eye,SurvivalSettlementLocalView local)
        {
            VisibleBuildings=0;
            chunksToDraw.Clear();
            foreach(var batch in batches.Values)batch.Clear();
            if(eye.Magnitude-generation.Terrain.Radius>Range+world.definition.ReliefBound)return;
            if(groups.Count==0)return;
            if(material==null)
            {
                material=new Material(Resources.Load<Material>("MassiveArmy/ColonyPrototypes/SettlementInstanced"))
                    {name="Distant settlement roofs"};
            }
            GeometryUtility.CalculateFrustumPlanes(world.View,planes);
            var currentClaims=world.SettlementClaims();
            if(!claims.Equals(currentClaims)){claims=currentClaims;claimRevision++;}
            var isVisible=claims.Count==0?null:visible;
            int uploads=0;
            foreach(var group in groups)
            foreach(var chunk in group.Chunks)
            {
                double distance=(chunk.Centre-eye).Magnitude;
                if(distance>Range+chunk.Radius)continue;
                var centre=world.RenderBodyPosition(chunk.Centre);
                var bounds=new Bounds(centre,Vector3.one*(chunk.Radius*2));
                if(!GeometryUtility.TestPlanesAABB(planes,bounds))continue;
                bool completelyInRange=distance+chunk.Radius<=Range;
                if(distance-chunk.Radius>local.SubmissionRange&&completelyInRange)
                {
                    bool far=distance>=(chunk.Far?1800:2400);
                    if((chunk.ClaimRevision!=claimRevision||chunk.Far!=far)&&uploads<12)
                    {
                        BuildChunk(chunk,isVisible,far);
                        uploads++;
                    }
                    if(chunk.ClaimRevision==claimRevision)
                    {
                        if(chunk.Mesh!=null)
                        {
                            chunksToDraw.Add((chunk.Mesh,Matrix4x4.TRS(centre,chunk.Rotation,Vector3.one)));
                            VisibleBuildings+=chunk.MeshBuildings;
                        }
                        continue;
                    }
                }
                if(chunk.Proxies==null)
                {
                    chunk.Proxies=new Mesh[chunk.Buildings.Length];
                    chunk.Transforms=new Matrix4x4[chunk.Buildings.Length];
                }
                for(int i=0;i<chunk.Buildings.Length;i++)
                {
                    var plot=chunk.Buildings[i];
                    if(!completelyInRange&&(eye-plot.Anchor).Magnitude>Range||local.Submitted(plot.BuildingId)||!plot.Available(isVisible))continue;
                    var mesh=chunk.Proxies[i];
                    if(mesh==null)
                    {
                        chunk.Proxies[i]=mesh=local.Proxy(plot);
                        var localOffset=(plot.Anchor-chunk.Centre).Float+plot.Rotation*(Vector3.up*3);
                        chunk.Transforms[i]=Matrix4x4.TRS(localOffset,plot.Rotation,Vector3.one);
                    }
                    if(!batches.TryGetValue(mesh,out var batch))batches.Add(mesh,batch=new List<Matrix4x4>());
                    var transform=chunk.Transforms[i];
                    transform.m03+=centre.x;
                    transform.m13+=centre.y;
                    transform.m23+=centre.z;
                    batch.Add(transform);
                    VisibleBuildings++;
                }
            }
        }

        internal void Draw(CommandBuffer commands)
        {
            if(material==null)return;
            foreach(var chunk in chunksToDraw)commands.DrawMesh(chunk.Mesh,chunk.Transform,material,0,0);
            foreach(var batch in batches)
            for(int at=0;at<batch.Value.Count;at+=matrices.Length)
            {
                int count=Math.Min(matrices.Length,batch.Value.Count-at);
                batch.Value.CopyTo(at,matrices,0,count);
                commands.DrawMeshInstanced(batch.Key,0,material,0,matrices,count);
            }
        }

        void BuildChunk(Chunk chunk,Func<ulong,bool> isVisible,bool far)
        {
            var geometry=new ModularGeometry();
            var rotation=Quaternion.Inverse(chunk.Rotation);
            chunk.MeshBuildings=0;
            foreach(var plot in chunk.Buildings)
            {
                if(!plot.Available(isVisible))continue;
                int first=geometry.VertexCount;
                new SurvivalSettlementArchitecture(plot).AppendProxy(geometry,plot,includeWindows:!far);
                var offset=(plot.Anchor-chunk.Centre).Float+plot.Rotation*(Vector3.up*3);
                geometry.TransformVertices(first,rotation*offset,rotation*plot.Rotation);
                chunk.MeshBuildings++;
            }
            ArmyLifetime.Destroy(chunk.Mesh);
            chunk.Mesh=geometry.Triangles==0?null:geometry.Build("Settlement building cluster");
            chunk.Mesh?.UploadMeshData(true);
            chunk.ClaimRevision=claimRevision;
            chunk.Far=far;
        }

        static void Destroy(Group group)
        {
            foreach(var chunk in group.Chunks)ArmyLifetime.Destroy(chunk.Mesh);
        }
        List<Group> Survey(SurvivalSettlementAtlas atlas,Vector3 direction,List<Group> previous,CancellationToken token)
        {
            var candidates=new List<int>();
            atlas.Nearby(direction,Range+Prefetch+generation.Settings.demographics.maximumRadiusMetres,candidates);
            var result=new List<Group>(candidates.Count);
            var cachedSites=new Dictionary<int,Group>(previous.Count);
            foreach(var group in previous)cachedSites.Add(group.Site,group);
            foreach(int index in candidates)
            {
                token.ThrowIfCancellationRequested();
                if(cachedSites.TryGetValue(index,out var cached)){result.Add(cached);continue;}
                var site=atlas.Sites[index];
                var layout=new SurvivalSettlementLayout(generation.Terrain,generation.Settings,site,generation.Reservation);
                int limit=Mathf.CeilToInt(site.Radius/layout.Spacing)+1;
                var chunks=new List<Chunk>();
                for(int z=-limit;z<=limit;z+=ChunkCells)
                for(int x=-limit;x<=limit;x+=ChunkCells)
                {
                    token.ThrowIfCancellationRequested();
                    var buildings=new List<SettlementPlot>();
                    for(int row=z;row<z+ChunkCells&&row<=limit;row++)
                    for(int column=x;column<x+ChunkCells&&column<=limit;column++)
                        if(layout.TryBlock(column,row,out var block))
                            foreach(var plot in block.Plots)
                                if(plot.HasBuilding)buildings.Add(plot);
                    if(buildings.Count==0)continue;
                    var origin=buildings[0].Anchor;
                    var offset=default(Double3);
                    foreach(var plot in buildings)offset+=plot.Anchor-origin;
                    var centre=origin+offset*(1d/buildings.Count);
                    double extent=0;
                    foreach(var plot in buildings)extent=Math.Max(extent,(plot.Anchor-centre).Magnitude+Math.Max(65,plot.RoofHeight+3));
                    chunks.Add(new Chunk{Centre=centre,Rotation=buildings[0].Rotation,Radius=(float)extent,Buildings=buildings.ToArray()});
                }
                result.Add(new Group{Site=index,Chunks=chunks.ToArray()});
            }
            return result;
        }

        public void Dispose()
        {
            lifetime.Cancel();
            if(pending==null)lifetime.Dispose();
            else pending.ContinueWith(done=>{_=done.Exception;lifetime.Dispose();},TaskScheduler.Default);
            foreach(var group in groups)Destroy(group);
            ArmyLifetime.Destroy(material);
        }
    }
}
