using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Rendering;

namespace MassiveArmy.Planetary
{
    // Keep the terrain splat underneath this short-range visual mesh. The
    // splat is visible while the next mesh is being generated and during its fade.
    internal sealed class SurvivalRoadMeshView : IDisposable
    {
        const float CloseRange=280,ApproachRange=5500;
        static readonly int RoadView=Shader.PropertyToID("_RoadView");
        static readonly int RoadFade=Shader.PropertyToID("_RoadFade");
        static readonly int RoadNearFade=Shader.PropertyToID("_RoadNearFade");
        static readonly Color[] Colours={new Color(.112f,.116f,.125f),new Color(.29f,.25f,.20f),
            new Color(.79f,.74f,.61f),new Color(.33f,.34f,.34f),new Color(.112f,.116f,.125f),new Color(.33f,.34f,.34f)};
        readonly PlanetDevelopment world;
        readonly SurvivalSettlementGeneration generation;
        readonly bool approach;
        readonly Material[] materials=new Material[Colours.Length];
        readonly MaterialPropertyBlock properties=new MaterialPropertyBlock();
        readonly CancellationTokenSource lifetime=new CancellationTokenSource();
        Task<SurvivalRoadMesh> pending;
        Mesh mesh;
        Double3 requestedAt,uploadedAt,meshAnchor;
        SurvivalRoadMesh uploaded;
        int requestedRevision=-1,uploadedRevision=-1;
        float nextRequest;
        float drawRange;
        internal SurvivalRoadMesh Surface {get;private set;}
        internal int VisibleRoadSections {get;private set;}
        internal int VisibleStreets {get;private set;}
        int uploadedSections,uploadedStreets;

        internal SurvivalRoadMeshView(PlanetDevelopment world,SurvivalSettlementGeneration generation,bool approach=false)
        {
            this.world=world;
            this.generation=generation;
            this.approach=approach;
        }

        internal void Present(Double3 eye,float cosmeticScale)
        {
            VisibleRoadSections=0;
            VisibleStreets=0;
            Surface=null;
            var roadIndex=generation.Roads;
            var def=world.definition;
            double altitude=eye.Magnitude-def.radius;
            float scale=Mathf.Clamp(cosmeticScale,.65f,1);
            float range=(approach?ApproachRange:Math.Min(CloseRange,generation.Settings.roads.viewDistance))*scale;
            float prefetch=approach?1100:110;
            float refreshDistance=approach?640:45;
            bool near=altitude<range+prefetch+def.ReliefBound&&altitude-world.CampSurface.SampleHeight(eye)<range+prefetch;
            int revision=def.Edits.Revision;
            if(pending?.IsCompleted==true)
            {
                if(pending.IsCompletedSuccessfully&&near&&requestedRevision==revision&&
                    GroundDistance(requestedAt,eye,def.radius)<refreshDistance*2.15f)Upload(pending.Result,revision);
                else
                {
                    requestedRevision=-1;
                    if(pending.IsFaulted)Debug.LogException(pending.Exception.GetBaseException());
                }
                pending=null;
            }
            if(!near)return;
            if(uploadedRevision==revision&&uploadedSections>0&&GroundDistance(uploadedAt,eye,def.radius)<refreshDistance*(approach?2.65f:2))
            {
                Surface=uploaded;
                drawRange=range;
            }
            if(pending!=null||Time.unscaledTime<nextRequest||
                revision==requestedRevision&&GroundDistance(eye,requestedAt,def.radius)<refreshDistance) return;
            var terrain=generation.Terrain;
            var atlas=generation.Atlas;
            var settings=generation.Settings;
            var roads=settings.roads.Copy();
            roads.viewDistance=(approach?ApproachRange:CloseRange)+2*refreshDistance;
            roads.visibleTileLimit=approach?96:Math.Min(roads.visibleTileLimit,24);
            roads.markingDistance=approach?0:Math.Min(roads.markingDistance,CloseRange);
            var modifiers=def.Edits.CaptureHeightModifier();
            var token=lifetime.Token;
            requestedAt=eye;
            requestedRevision=revision;
            nextRequest=Time.unscaledTime+(approach?.75f:.16f);
            pending=Task.Run(()=>
            {
                var result=SurvivalRoadMesh.Build(roadIndex,roads,eye,modifiers,token,surfaceLift:approach?.18:.25,
                    maximumJunctionRadius:32,simplified:approach);
                var direction=PlanetPrecisionPolicy.Direction(eye);
                var sites=new List<int>();
                float streetRange=approach?4200:roads.viewDistance;
                atlas.Nearby(direction,streetRange+settings.demographics.maximumRadiusMetres,sites);
                foreach(int site in sites)
                {
                    token.ThrowIfCancellationRequested();
                    var layout=new SurvivalSettlementLayout(terrain,settings,atlas.Sites[site]);
                    layout.VisitStreets(direction,streetRange,1,street=>
                    {
                        token.ThrowIfCancellationRequested();
                        result.AppendStreet(street,terrain,modifiers,approach?18:3);
                    },collectorsOnly:approach);
                }
                return result;
            },token);
        }

        static float GroundDistance(Double3 from,Double3 to,float radius) =>
            (PlanetPrecisionPolicy.Direction(from)-PlanetPrecisionPolicy.Direction(to)).magnitude*radius;

        internal void Draw(float closeMeshRange=0)
        {
            properties.SetVector(RoadView,world.View.transform.position);
            properties.SetVector(RoadFade,new Vector4(drawRange*.68f,drawRange,0,0));
            properties.SetVector(RoadNearFade,approach&&closeMeshRange>0?
                new Vector4(closeMeshRange*.60f,closeMeshRange*.92f,1,0):Vector4.zero);
            var position=world.RenderBodyPosition(meshAnchor);
            var bounds=mesh.bounds;
            bounds.center+=position;
            var transform=Matrix4x4.Translate(position);
            for(int i=0;i<materials.Length;i++)
            {
                if(mesh.GetIndexCount(i)==0)continue;
                if(i>=SurvivalRoadMesh.SurfaceBandCount)properties.SetVector(RoadFade,new Vector4(12800,13600,0,0));
                var render=new RenderParams(materials[i]){camera=world.View,matProps=properties,worldBounds=bounds,
                    shadowCastingMode=ShadowCastingMode.Off};
                Graphics.RenderMesh(render,mesh,i,transform);
            }
            VisibleRoadSections=uploadedSections;
            VisibleStreets=uploadedStreets;
        }

        internal float ActiveRange=>Surface==null?0:drawRange;

        void Upload(SurvivalRoadMesh source,int revision)
        {
            uploadedRevision=revision;
            uploadedAt=requestedAt;
            uploaded=source;
            uploadedStreets=source.StreetCount;
            uploadedSections=source.StreetCount;
            if(source.Triangles[0].Count>0||source.Tunnels.Count>0)uploadedSections+=source.TileCount;
            if(uploadedSections==0)return;
            if(mesh==null)
            {
                mesh=new Mesh {name=approach?"Approach road surfaces":"Close settlement road surfaces"};
                mesh.MarkDynamic();
                var shader=Resources.Load<Shader>("MassiveArmy/SurvivalCloseRoad");
                for(int i=0;i<materials.Length;i++)
                {
                    materials[i]=new Material(shader){name="Close settlement road "+i};
                    materials[i].SetColor("_RoadColour",Colours[i]);
                }
            }
            mesh.Clear(false);
            mesh.indexFormat=source.Vertices.Count>65535?IndexFormat.UInt32:IndexFormat.UInt16;
            mesh.SetVertices(source.Vertices);
            mesh.SetNormals(source.Normals);
            mesh.subMeshCount=materials.Length;
            for(int i=0;i<materials.Length;i++)mesh.SetTriangles(source.Triangles[i],i,false);
            mesh.RecalculateBounds();
            meshAnchor=source.Anchor;
        }

        public void Dispose()
        {
            lifetime.Cancel();
            if(pending==null)lifetime.Dispose();
            else pending.ContinueWith(done=>{_=done.Exception;lifetime.Dispose();},TaskScheduler.Default);
            ArmyLifetime.Destroy(mesh);
            foreach(var material in materials)ArmyLifetime.Destroy(material);
        }
    }
}
