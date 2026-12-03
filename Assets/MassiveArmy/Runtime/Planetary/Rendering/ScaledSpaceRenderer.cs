using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
namespace MassiveArmy.Planetary
{
    /// <summary>Cheap visual spheres. Physics and navigation never receive these compressed poses.</summary>
    public sealed class ScaledSpaceRenderer : IDisposable
    {
        readonly TerrainSurfaceLibrary surfaceLibrary;readonly Vector4[] phases=new Vector4[81],noiseHigh=new Vector4[3],noiseLow=new Vector4[3],noisePhase=new Vector4[3];readonly Material material;PlanetDistantTerrain ownPreviews;
        internal int VisibleCount {get;private set;}
        internal PlanetDefinition VisibleBody(int index)=>nearest[index];
        readonly List<MaterialPropertyBlock> blocks=new List<MaterialPropertyBlock>();readonly List<int> counts=new List<int>();
        readonly PlanetDefinition[] nearest=new PlanetDefinition[16];readonly double[] distances=new double[16];
        public ScaledSpaceRenderer(GraphicsBuffer colours){material=new Material(Resources.Load<Shader>("MassiveArmy/PlanetScaledBody"));material.SetBuffer("_BiomeColours",colours);material.SetInteger("_BodyDebug",Array.IndexOf(Environment.GetCommandLineArgs(),"-planet-preview-debug")>=0?1:0);surfaceLibrary=Resources.Load<TerrainSurfaceLibrary>("MassiveArmy/TerrainArt/SurfaceLibrary");surfaceLibrary.Bind(material);}
        public void Render(Camera camera,FloatingOrigin origin,IReadOnlyList<PlanetDefinition> bodies,PlanetDefinition foreground=null,PlanetDistantTerrain previews=null,Vector4 celestialWarp=default)
        {
            if(foreground!=null)foreground.Edits.Bind(material);
            if(previews==null)previews=ownPreviews??(ownPreviews=new PlanetDistantTerrain());
            var observer=origin.Origin.Add(new Double3(camera.transform.position));var vp=GL.GetGPUProjectionMatrix(camera.projectionMatrix,true)*camera.worldToCameraMatrix;
            counts.Clear();
            int used=0,budget=Math.Min(nearest.Length,previews.MaximumCount);
            for(int j=0;j<bodies.Count;j++){var body=bodies[j];if(body==null)continue;double distance=body.position.RelativeTo(observer).Magnitude;
                if(body.radius/Math.Max(1,distance)*camera.pixelHeight/Math.Tan(camera.fieldOfView*Math.PI/360)<.5)continue;
                int at=0;while(at<used&&distances[at]<distance)at++;if(at>=budget)continue;
                used=Math.Min(budget,used+1);for(int k=used-1;k>at;k--){nearest[k]=nearest[k-1];distances[k]=distances[k-1];}nearest[at]=body;distances[at]=distance;
            }
            VisibleCount=used;
            var occluder=foreground!=null?foreground.position.RelativeTo(observer).Float:Vector3.zero;
            if(foreground!=null)occluder-=CelestialWarpProjection.DepthShift(occluder,foreground.radius,celestialWarp);
            for(int i=0;i<used;i++){
                var body=nearest[i];
                var preview=previews.Get(body);var visual=ScaledSpace.Project(body.position,observer,body.radius);
                var physical=body.position.RelativeTo(observer).Float;
                visual.position-=CelestialWarpProjection.DepthShift(physical,body.radius,celestialWarp)*visual.factor;
                while(blocks.Count<=counts.Count)blocks.Add(new MaterialPropertyBlock());var properties=blocks[counts.Count];
                var centre=camera.transform.position+visual.position;properties.Clear();properties.SetMatrix("_PlanetVP",vp);properties.SetVector("_ScaledCentre",centre);properties.SetFloat("_ScaledRadius",visual.radius);properties.SetVector("_CameraPosition",camera.transform.position);
                properties.SetVector("_CelestialWarp",celestialWarp);
                var eye=observer.RelativeTo(body.position);properties.SetVector("_BodyObserver",eye.Float);for(int band=0;band<9;band++)for(int layer=0;layer<9;layer++){double span=Math.Max(.1,surfaceLibrary.layerParameters[layer].x)*Math.Max(.01,surfaceLibrary.textureScale)*Math.Pow(Math.Max(1.5,surfaceLibrary.textureBandScale),band);float Phase(double value)=>(float)(value/span-Math.Floor(value/span));phases[band*9+layer]=new Vector4(Phase(eye.x),Phase(eye.y),Phase(eye.z),0);}properties.SetVectorArray("_TerrainTexturePhases",phases);
                PlanetTerrainNoiseAnchor.Fill(eye,(body.terrainSeed%1009)*.017f,surfaceLibrary.boundaryNoiseScale,surfaceLibrary.patchScale,noiseHigh,noiseLow,noisePhase);properties.SetVectorArray("_TerrainNoiseHigh",noiseHigh);properties.SetVectorArray("_TerrainNoiseLow",noiseLow);properties.SetVectorArray("_TerrainNoisePhase",noisePhase);properties.SetFloat("_TerrainNoiseAnchored",1);
                properties.SetVector("_PhysicalBody",new Vector4(physical.x,physical.y,physical.z,body.radius));
                properties.SetVector("_ForegroundSphere",new Vector4(occluder.x,occluder.y,occluder.z,foreground!=null?foreground.radius:0));properties.SetFloat("_PlanetRadius",foreground!=null?foreground.radius:1);properties.SetFloat("_PlanetHeight",foreground!=null?foreground.terrainHeight:0);properties.SetFloat("_PlanetOcean",foreground!=null?foreground.oceanHeight:0);properties.SetFloat("_PlanetSeed",foreground!=null?(foreground.terrainSeed%1009)*.017f:0);
                properties.SetTexture("_BodySurface",preview.Surface);properties.SetFloat("_BodyRadius",body.radius);properties.SetFloat("_BodyOcean",body.oceanHeight);properties.SetFloat("_BodySeed",(body.terrainSeed%1009)*.017f);properties.SetFloat("_ScaledFactor",visual.factor);
                float pixels=visual.radius/Mathf.Max(1,visual.position.magnitude)*camera.pixelHeight/Mathf.Tan(camera.fieldOfView*Mathf.Deg2Rad*.5f);int grid=pixels>300?64:pixels>60?32:16;properties.SetInteger("_BodyGrid",grid);
                counts.Add(36*grid*grid);
            }
        }
        public void Draw(CommandBuffer cmd){for(int i=0;i<counts.Count;i++)cmd.DrawProcedural(Matrix4x4.identity,material,0,MeshTopology.Triangles,counts[i],1,blocks[i]);}
        public void Dispose(){ownPreviews?.Dispose();TerrainSurfaceLibrary.Unbind(material);ArmyLifetime.Destroy(material);}
    }
}
