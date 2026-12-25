using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace MassiveArmy.Planetary
{
    /// <summary>Sparse visual quadtree. Only visible patch descriptors are resident on the GPU;
    /// vertices and surface layers are evaluated on demand by the existing terrain shader.
    /// This owns no simulation state and eviction cannot remove armies or buildings.</summary>
    public sealed class PlanetStreamedTerrain : IDisposable
    {
        public const int Grid=16,MaximumLevel=20;
        public readonly int PatchBudget;
        public struct Patch
        {
            public int face,level,x,y;
            // Same half-open ownership as CubeSphere.Cell, independent of render residency.
            public static Patch At(Vector3 direction,int level)
            {
                if(level<0||level>MaximumLevel)throw new ArgumentOutOfRangeException(nameof(level));
                var cell=CubeSphere.Cell(0,direction,1<<level);
                return new Patch{face=(int)cell.face,level=level,x=cell.x,y=cell.y};
            }
            public float Span=>2f/(1<<level);
            public Vector4 Descriptor=>new Vector4(-1+x*Span,-1+y*Span,Span,face);
        }
        readonly PlanetDefinition definition;int lastTerrainRevision=-1;
        readonly List<Patch> leaves;
        struct Candidate { public Patch patch;public float score; }
        readonly List<Candidate> queue;
        readonly Vector4[] descriptors;
        readonly GraphicsBuffer patches,patchMorph,queueBuffer;
        readonly float[] referenceMorph;
        GraphicsBuffer historyRead,historyWrite;readonly int historyCapacity;
        public int BufferLayers=2;
        public float MergeThreshold=.7f;
        public float ViewDetailBias;
        public GraphicsBuffer DrawArguments {get;}
        public GraphicsBuffer Statistics {get;}
        readonly ComputeShader shader;readonly int generate,clearHistory;
        readonly CommandBuffer generationCommands=new CommandBuffer{name="Planet sparse terrain residency"};
        readonly Vector4[] gpuPlanes=new Vector4[6];bool reading,disposed;double nextReadback;
        uint[] telemetry=new uint[4];
        readonly Plane[] planes=new Plane[6];
        Vector3 observer,lastPosition,detailObserver,lastDetailObserver,viewForward;bool keepObserverDetail;Quaternion lastRotation;Matrix4x4 lastProjection;
        float observerSurfaceRadius,safetySurfaceRadius,projection,error,lastRadius,lastHeight,lastError,lastOcean,lastMergeThreshold,lastViewDetailBias;int lastPixelHeight,lastBufferLayers;bool hasView;
        HashSet<(int face,int level,int x,int y)> referencePreviousSplits=new HashSet<(int,int,int,int)>(),referenceSplits=new HashSet<(int,int,int,int)>();
        public int ResidentPatches {get;private set;}
        public int LeafCount=>leaves.Count;
        public int DeepestLevel {get;private set;}
        public bool BudgetLimited {get;private set;}
        public int Revision {get;private set;}
        public long BufferBytes=>(long)PatchBudget*52+32+(long)historyCapacity*8;
        public int VerticesPerPatch=>(Grid*Grid+4*Grid)*6;
        public IReadOnlyList<Patch> Leaves=>leaves;
        public PlanetStreamedTerrain(PlanetDefinition definition,int patchBudget=384)
        {
            if(definition==null)throw new ArgumentNullException(nameof(definition));
            if(patchBudget<6||patchBudget>4096)throw new ArgumentOutOfRangeException(nameof(patchBudget));
            this.definition=definition;PatchBudget=patchBudget;leaves=new List<Patch>(patchBudget);
            queue=new List<Candidate>(patchBudget);descriptors=new Vector4[patchBudget];patches=new GraphicsBuffer(GraphicsBuffer.Target.Structured,patchBudget,16);
            patchMorph=new GraphicsBuffer(GraphicsBuffer.Target.Structured,patchBudget,4);
            referenceMorph=new float[patchBudget];
            Array.Fill(referenceMorph,1);
            queueBuffer=new GraphicsBuffer(GraphicsBuffer.Target.Structured,patchBudget,32);Statistics=new GraphicsBuffer(GraphicsBuffer.Target.Structured,4,4);
            DrawArguments=new GraphicsBuffer(GraphicsBuffer.Target.IndirectArguments|GraphicsBuffer.Target.Structured,4,4);
            historyCapacity=Mathf.NextPowerOfTwo(patchBudget*4);historyRead=new GraphicsBuffer(GraphicsBuffer.Target.Structured,historyCapacity,4);historyWrite=new GraphicsBuffer(GraphicsBuffer.Target.Structured,historyCapacity,4);historyRead.SetData(new uint[historyCapacity]);
            shader=UnityEngine.Object.Instantiate(Resources.Load<ComputeShader>("MassiveArmy/PlanetStreaming"));generate=shader.FindKernel("Generate");clearHistory=shader.FindKernel("ClearHistory");
            shader.SetBuffer(generate,"_Queue",queueBuffer);shader.SetBuffer(generate,"_Patches",patches);shader.SetBuffer(generate,"_PatchMorph",patchMorph);shader.SetBuffer(generate,"_Stats",Statistics);shader.SetBuffer(generate,"_DrawArgs",DrawArguments);
            shader.SetInt("_Budget",patchBudget);shader.SetInt("_Vertices",VerticesPerPatch);
            shader.SetInt("_HistoryCapacity",historyCapacity);
        }
        public void Bind(Material material)
        {
            material.DisableKeyword("PLANET_CBT");material.EnableKeyword("PLANET_STREAMED");
            material.SetBuffer("_PlanetPatches",patches);material.SetBuffer("_PlanetPatchMorph",patchMorph);material.SetInteger("_PlanetPatchGrid",Grid);
        }
        public void Bind(MaterialPropertyBlock block){block.SetBuffer("_PlanetPatches",patches);block.SetBuffer("_PlanetPatchMorph",patchMorph);block.SetInteger("_PlanetPatchGrid",Grid);}
        // Conservative sphere enclosing the patch on land and ocean, including its skirts.
        void Bound(Patch p,out Vector3 centre,out float bound)
        {
            var uv=p.Descriptor;var axis=CubeSphere.Direction((CubeFace)p.face,new Vector2(uv.x+uv.z*.5f,uv.y+uv.z*.5f));
            float chord=0;
            for(int y=0;y<2;y++)for(int x=0;x<2;x++)chord=Mathf.Max(chord,(axis-CubeSphere.Direction((CubeFace)p.face,new Vector2(uv.x+uv.z*x,uv.y+uv.z*y))).magnitude);
            centre=axis*definition.radius;bound=definition.radius*chord+Mathf.Abs(definition.ReliefBound)*3+Mathf.Abs(definition.oceanHeight);
        }
        bool Visible(Patch p,out float distance)
        {
            Bound(p,out var centre,out float bound);float footprint=Mathf.Max(0,bound-Mathf.Abs(definition.ReliefBound)*3-Mathf.Abs(definition.oceanHeight));distance=Mathf.Max(1,Vector3.Distance(detailObserver,centre*(observerSurfaceRadius/definition.radius))-footprint);
            if(keepObserverDetail)distance=Mathf.Min(distance,Mathf.Max(1,Vector3.Distance(observer,centre*(safetySurfaceRadius/definition.radius))-footprint)*2);
            foreach(var plane in planes)if(plane.GetDistanceToPoint(centre)<-bound)return false;
            float rmin=Mathf.Max(1,definition.radius-Mathf.Abs(definition.ReliefBound)),length=observer.magnitude;
            if(length>rmin){float horizon=rmin*rmin/length;
                // The tangent plane at the conservative inner sphere cannot occlude a patch above it.
                if(Vector3.Dot(centre,observer/length)+bound<horizon-Mathf.Abs(definition.ReliefBound)*2)return false;}
            return true;
        }
        float Score(Patch p)
        {
            if(p.level>=MaximumLevel||!Visible(p,out float distance))return 0;
            float segment=definition.radius*p.Span/Grid;
            bool retained=referencePreviousSplits.Contains((p.face,p.level,p.x,p.y));distance=Mathf.Max(1,distance-segment*Mathf.Clamp(BufferLayers,0,8));
            if(distance<(retained?96:64)&&segment>1)return 1000000+segment;
            // Curvature plus the current analytic relief Hessian estimate; texture frequency does not require geometry subdivision.
            Bound(p,out var center,out float bound);
            float curvature=Mathf.Max((.125f+80*definition.ReliefBound/Mathf.Max(1,definition.radius))/Mathf.Max(1,definition.radius),Mathf.Max(PlanetTerrainEdits.ReliefCurvature(definition),definition.Edits.FeatureCurvature(center,bound)));
            float projected=segment*segment*curvature*projection/distance/error;
            if(ViewDetailBias>0){
                Vector3 toPatch=center*(observerSurfaceRadius/definition.radius)-observer;
                float forward=Vector3.Dot(toPatch,viewForward)/Mathf.Max(1,toPatch.magnitude);
                projected*=1+ViewDetailBias*Mathf.SmoothStep(0,1,Mathf.InverseLerp(.90f,.993f,forward));
            }
            return projected/(retained?Mathf.Clamp(MergeThreshold,.5f,.95f):1);
        }
        public void UpdateReferenceForValidation(Camera camera,Vector3 planetRenderCentre,float errorPixels=2,bool force=false,Vector3? detailFocus=null)
        {
            observer=camera.transform.position-planetRenderCentre;keepObserverDetail=detailFocus.HasValue;detailObserver=detailFocus??observer;observerSurfaceRadius=Mathf.Max(1,definition.radius+new PlanetSurface(definition).SampleHeight(detailObserver.normalized));projection=camera.pixelHeight/(2*Mathf.Tan(camera.fieldOfView*Mathf.Deg2Rad*.5f));error=Mathf.Max(.25f,errorPixels);
            safetySurfaceRadius=keepObserverDetail?Mathf.Max(1,definition.radius+new PlanetSurface(definition).SampleHeight(observer.normalized)):observerSurfaceRadius;
            if(!force&&hasView&&(lastDetailObserver-detailObserver).sqrMagnitude<.01f&&(lastPosition-observer).sqrMagnitude<.01f&&Quaternion.Angle(lastRotation,camera.transform.rotation)<.02f&&lastProjection.Equals(camera.projectionMatrix)&&lastPixelHeight==camera.pixelHeight&&lastRadius==definition.radius&&lastHeight==definition.ReliefBound&&lastTerrainRevision==definition.Edits.Revision&&lastOcean==definition.oceanHeight&&lastError==error&&lastBufferLayers==BufferLayers&&lastMergeThreshold==MergeThreshold&&lastViewDetailBias==ViewDetailBias)return;
            hasView=true;lastPosition=observer;lastDetailObserver=detailObserver;lastRotation=camera.transform.rotation;lastProjection=camera.projectionMatrix;lastPixelHeight=camera.pixelHeight;lastRadius=definition.radius;lastHeight=definition.ReliefBound;lastTerrainRevision=definition.Edits.Revision;lastOcean=definition.oceanHeight;lastError=error;lastBufferLayers=BufferLayers;lastMergeThreshold=MergeThreshold;
            lastViewDetailBias=ViewDetailBias;viewForward=camera.transform.forward;
            GeometryUtility.CalculateFrustumPlanes(camera,planes);
            for(int i=0;i<planes.Length;i++){var p=planes[i];p.distance+=Vector3.Dot(p.normal,planetRenderCentre);planes[i]=p;}
            var history=referencePreviousSplits;referencePreviousSplits=referenceSplits;referenceSplits=history;referenceSplits.Clear();leaves.Clear();queue.Clear();for(int face=0;face<6;face++)Push(new Patch{face=face});
            BudgetLimited=false;DeepestLevel=0;
            // A bounded max heap keeps camera updates O(budget log budget).
            while(queue.Count>0){var candidate=Pop();
                if(candidate.score<=1){leaves.Add(candidate.patch);continue;}
                if(leaves.Count+queue.Count+4>PatchBudget){BudgetLimited=true;leaves.Add(candidate.patch);continue;}
                var parent=candidate.patch;referenceSplits.Add((parent.face,parent.level,parent.x,parent.y));
                for(int y=0;y<2;y++)for(int x=0;x<2;x++)Push(new Patch{face=parent.face,level=parent.level+1,x=parent.x*2+x,y=parent.y*2+y});
            }
            ResidentPatches=0;
            foreach(var p in leaves){DeepestLevel=Mathf.Max(DeepestLevel,p.level);if(Visible(p,out _))descriptors[ResidentPatches++]=p.Descriptor;}
            if(ResidentPatches>0){
                patches.SetData(descriptors,0,0,ResidentPatches);
                patchMorph.SetData(referenceMorph,0,0,ResidentPatches);
            }
            Revision++;
        }
        bool lastWarpView;
        public void Update(Camera camera,Vector3 planetRenderCentre,float errorPixels=2,bool force=false,Vector3? detailFocus=null,bool warpView=false)
        {
            observer=camera.transform.position-planetRenderCentre;keepObserverDetail=detailFocus.HasValue;detailObserver=detailFocus??observer;error=Mathf.Max(.25f,errorPixels);
            if(!force&&hasView&&lastWarpView==warpView&&(lastDetailObserver-detailObserver).sqrMagnitude<.01f&&(lastPosition-observer).sqrMagnitude<.01f&&Quaternion.Angle(lastRotation,camera.transform.rotation)<.02f&&lastProjection.Equals(camera.projectionMatrix)&&lastPixelHeight==camera.pixelHeight&&lastRadius==definition.radius&&lastHeight==definition.ReliefBound&&lastTerrainRevision==definition.Edits.Revision&&lastOcean==definition.oceanHeight&&lastError==error&&lastBufferLayers==BufferLayers&&lastMergeThreshold==MergeThreshold&&lastViewDetailBias==ViewDetailBias){ReadTelemetry();return;}
            hasView=true;lastPosition=observer;lastDetailObserver=detailObserver;lastRotation=camera.transform.rotation;lastProjection=camera.projectionMatrix;lastPixelHeight=camera.pixelHeight;lastRadius=definition.radius;lastHeight=definition.ReliefBound;lastTerrainRevision=definition.Edits.Revision;lastOcean=definition.oceanHeight;lastError=error;lastBufferLayers=BufferLayers;lastMergeThreshold=MergeThreshold;
            lastViewDetailBias=ViewDetailBias;
            GeometryUtility.CalculateFrustumPlanes(camera,planes);
            if(warpView)CelestialWarpProjection.WidenTerrainFrustum(camera,planes);
            lastWarpView=warpView;
            for(int i=0;i<6;i++)gpuPlanes[i]=new Vector4(planes[i].normal.x,planes[i].normal.y,planes[i].normal.z,planes[i].distance+Vector3.Dot(planes[i].normal,planetRenderCentre));
            PlanetDevelopment.BindSurface(shader,definition);shader.SetVectorArray("_Planes",gpuPlanes);shader.SetVector("_Observer",observer);shader.SetVector("_DetailObserver",detailObserver);shader.SetFloat("_DetailSafety",keepObserverDetail?2:0);shader.SetFloat("_Projection",camera.pixelHeight/(2*Mathf.Tan(camera.fieldOfView*Mathf.Deg2Rad*.5f)));shader.SetFloat("_Error",error);
            shader.SetFloat("_LodBufferLayers",Mathf.Clamp(BufferLayers,0,8));shader.SetFloat("_MergeThreshold",Mathf.Clamp(MergeThreshold,.5f,.95f));
            shader.SetVector("_ViewForward",camera.transform.forward);shader.SetFloat("_ViewDetailBias",ViewDetailBias);
            generationCommands.Clear();generationCommands.BeginSample(GpuSamples.Get("Planet.Streaming.Generate"));
            generationCommands.SetComputeBufferParam(shader,clearHistory,"_HistoryWrite",historyWrite);generationCommands.DispatchCompute(shader,clearHistory,(historyCapacity+63)/64,1,1);
            generationCommands.SetComputeBufferParam(shader,generate,"_HistoryRead",historyRead);generationCommands.SetComputeBufferParam(shader,generate,"_HistoryWrite",historyWrite);generationCommands.DispatchCompute(shader,generate,1,1,1);
            generationCommands.EndSample(GpuSamples.Get("Planet.Streaming.Generate"));Graphics.ExecuteCommandBuffer(generationCommands);var previousHistory=historyRead;historyRead=historyWrite;historyWrite=previousHistory;Revision++;ReadTelemetry();
        }
        void ReadTelemetry(){if(disposed||reading||Time.realtimeSinceStartupAsDouble<nextReadback)return;reading=true;nextReadback=Time.realtimeSinceStartupAsDouble+.25;
            AsyncGPUReadback.Request(Statistics,result=>{if(disposed)return;reading=false;if(result.hasError)return;telemetry=result.GetData<uint>().ToArray();ApplyTelemetry();});}
        void ApplyTelemetry(){ResidentPatches=(int)telemetry[0];DeepestLevel=(int)telemetry[2];BudgetLimited=telemetry[3]!=0;}
        public int GpuLeafCount=>(int)telemetry[1];
        public Vector4[] ReadPatchesForValidation(){Statistics.GetData(telemetry);ApplyTelemetry();var values=new Vector4[ResidentPatches];if(values.Length>0)patches.GetData(values);return values;}
        public float[] ReadMorphForValidation(){Statistics.GetData(telemetry);ApplyTelemetry();var values=new float[ResidentPatches];if(values.Length>0)patchMorph.GetData(values,0,0,values.Length);return values;}
        void Push(Patch patch)
        {
            var value=new Candidate{patch=patch,score=Score(patch)};int index=queue.Count;queue.Add(value);
            while(index>0){int parent=(index-1)/2;if(queue[parent].score>=value.score)break;queue[index]=queue[parent];index=parent;}queue[index]=value;
        }
        Candidate Pop()
        {
            var result=queue[0];int count=queue.Count-1;var last=queue[count];queue.RemoveAt(count);if(count==0)return result;int index=0;
            while(index*2+1<count){int child=index*2+1;if(child+1<count&&queue[child+1].score>queue[child].score)child++;if(queue[child].score<=last.score)break;queue[index]=queue[child];index=child;}queue[index]=last;return result;
        }
        public void Dispose(){disposed=true;generationCommands.Dispose();historyRead.Dispose();historyWrite.Dispose();patches.Dispose();patchMorph.Dispose();queueBuffer.Dispose();Statistics.Dispose();DrawArguments.Dispose();ArmyLifetime.Destroy(shader);}
    }
}
