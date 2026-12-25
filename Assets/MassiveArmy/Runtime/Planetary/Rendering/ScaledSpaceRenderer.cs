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
        readonly PlanetDistantTerrain foregroundPreview=new PlanetDistantTerrain(foreground:true){MaximumCount=1};
        readonly PlanetDistantTerrain prominentPreview=new PlanetDistantTerrain(foreground:true){MaximumCount=1};
        readonly PlanetSatelliteTiles foregroundTiles=new PlanetSatelliteTiles();
        readonly PlanetSatelliteTiles prominentTiles=new PlanetSatelliteTiles(24);
        const float FullDiskDetailPixels=320;
        static readonly float[] TileProbeCoordinates={.5f,.25f,.75f,0,1};
        internal int VisibleCount {get;private set;}
        internal bool HasVisibleDisc {get;private set;}
        internal PlanetDefinition VisibleBody(int index)=>nearest[index];
        internal int ColourResolution(int index)=>(int)blocks[index].GetFloat("_OrbitalColourResolution");
        internal Texture OrbitalGlobeForValidation(int index)=>blocks[index].GetTexture("_OrbitalGlobeColour");
        internal void ShowSatelliteColourForValidation()=>material.SetInteger("_BodyDebug",2);
        readonly List<MaterialPropertyBlock> blocks=new List<MaterialPropertyBlock>();int drawCount;
        readonly PlanetDefinition[] nearest=new PlanetDefinition[16];readonly double[] distances=new double[16];
        public ScaledSpaceRenderer(GraphicsBuffer colours){material=new Material(Resources.Load<Shader>("MassiveArmy/PlanetScaledBody"));material.SetBuffer("_BiomeColours",colours);material.SetInteger("_BodyDebug",Array.IndexOf(Environment.GetCommandLineArgs(),"-planet-preview-debug")>=0?1:0);surfaceLibrary=Resources.Load<TerrainSurfaceLibrary>("MassiveArmy/TerrainArt/SurfaceLibrary");surfaceLibrary.Bind(material);}
        internal void BindForeground(Material terrain,PlanetDefinition body,Double3 eye,Camera camera,int frame=-1)
        {
            if(frame<0)frame=Time.frameCount;
            double centreDistance=eye.Magnitude;
            terrain.SetFloat("_OrbitalBlend",PlanetDistantTerrain.ForegroundColourBlend(centreDistance,body));
            terrain.SetFloat("_OrbitalSurfaceBlend",PlanetDistantTerrain.SurfaceColourBlend);
            var preview=foregroundPreview.Get(body,cube:false);
            foregroundTiles.Bind(terrain,RequestVisiblePages(foregroundTiles,preview,body,eye,camera,frame));
            terrain.SetTexture("_OrbitalGlobeSurface",preview.globeSurface);
            terrain.SetTexture("_OrbitalGlobeColour",preview.globeColour);
            terrain.SetFloat("_OrbitalColourResolution",preview.globeColour.width);
            terrain.SetFloat("_OrbitalNormalStrength",OrbitalNormalStrength(body));
        }

        internal static bool UseOrbitalSurface(PlanetDefinition body,double centreDistance,bool alreadyOrbital)
        {
            // At orbit the streamed land and water meshes can expose their
            // overlapping patch skirts. Use a single closed surface instead.
            double handoff=Math.Max(50000,Math.Max(5d*body.ReliefBound,.20*body.radius));
            return centreDistance-body.radius>=handoff*(alreadyOrbital?.8:1);
        }

        static bool RequestVisiblePages(PlanetSatelliteTiles tiles,PlanetDistantTerrain.Preview preview,
            PlanetDefinition body,Double3 eye,Camera camera,int frame)
        {
            double radius=body.radius;
            double distance=eye.Magnitude;
            if(distance<1)return false;
            float pixelAngle=2*Mathf.Tan(camera.fieldOfView*Mathf.Deg2Rad*.5f)/Mathf.Max(1,camera.scaledPixelHeight);
            if(Math.Max(0,distance-radius)*pixelAngle/radius*.5*4096>1.8)return false;
            tiles.Begin(preview,frame);
            bool requested=false;
            // Pick the tier from the surface footprint at each probe, so the
            // limbs and centre preserve different levels of detail in one view.
            foreach(float y in TileProbeCoordinates)
            foreach(float x in TileProbeCoordinates)
            {
                var ray=camera.ViewportPointToRay(new Vector3(x,y,0)).direction;
                double along=eye.x*ray.x+eye.y*ray.y+eye.z*ray.z;
                double discriminant=along*along+(radius-distance)*(radius+distance);
                if(discriminant<0)continue;
                double root=Math.Sqrt(discriminant),hit=-along-root;
                if(hit<0)hit=-along+root;
                if(hit<0)continue;
                var direction=PlanetPrecisionPolicy.Direction(eye+new Double3(ray)*hit);
                CubeSphere.Project(direction,out var face,out _);
                double incidence=Math.Max(.25,root/radius);
                float footprint=(float)(hit/radius*pixelAngle*.5/(incidence*Vector3.Dot(direction,CubeSphere.Normal[(int)face])));
                int grid=SatelliteGrid(footprint);
                if(grid==0)continue;
                requested=true;
                tiles.RequestPage(CubeSphere.Cell(body.bodyId,direction,grid),grid);
            }
            return requested;
        }

        internal static int SatelliteGrid(float footprint)
        {
            if(footprint*16384<=1.1f)return PlanetSatelliteTiles.NearGrid;
            if(footprint*8192<=1.1f)return PlanetSatelliteTiles.Grid;
            if(footprint*4096<=1.8f)return PlanetSatelliteTiles.OrbitGrid;
            return 0;
        }

        static float VisibleDiameter(Camera camera,Vector3 offset,float radius)
        {
            var view=camera.transform.InverseTransformDirection(offset);
            float tanY=Mathf.Tan(camera.fieldOfView*Mathf.Deg2Rad*.5f),tanX=tanY*camera.aspect;
            if(Mathf.Abs(view.x)-view.z*tanX>radius*Mathf.Sqrt(1+tanX*tanX)||
                Mathf.Abs(view.y)-view.z*tanY>radius*Mathf.Sqrt(1+tanY*tanY)||
                !PlanetWeatherProjection.Bounds(view,radius,tanY,camera.aspect,out var bounds))return 0;
            return Mathf.Min((bounds.z-bounds.x)*camera.pixelWidth,(bounds.w-bounds.y)*camera.pixelHeight)*.5f;
        }
        static float OrbitalNormalStrength(PlanetDefinition body)=>Mathf.Clamp(1.3f*Mathf.Sqrt(body.radius/PlanetDefinition.TargetRadius),1,6.5f);
        public void Render(Camera camera,FloatingOrigin origin,IReadOnlyList<PlanetDefinition> bodies,PlanetDefinition foreground=null,PlanetDistantTerrain previews=null,Vector4 celestialWarp=default,bool orbitalForeground=false)=>
            RenderFrame(camera,origin,bodies,foreground,previews,celestialWarp,Time.frameCount,orbitalForeground);
        internal void RenderFrame(Camera camera,FloatingOrigin origin,IReadOnlyList<PlanetDefinition> bodies,
            PlanetDefinition foreground,PlanetDistantTerrain previews,Vector4 celestialWarp,int frame,bool orbitalForeground=false)
        {
            if(foreground!=null)foreground.Edits.Bind(material);
            if(previews==null)previews=ownPreviews??(ownPreviews=new PlanetDistantTerrain());
            var observer=origin.Origin.Add(new Double3(camera.transform.position));
            var projection=GL.GetGPUProjectionMatrix(camera.projectionMatrix,true);
            var vp=projection*camera.worldToCameraMatrix;
            var viewToWorld=camera.cameraToWorldMatrix;
            viewToWorld.SetColumn(3,new Vector4(0,0,0,1));
            var rayProjection=viewToWorld*projection.inverse;
            drawCount=0;
            int used=0,budget=Math.Min(nearest.Length,previews.MaximumCount);
            for(int j=0;j<bodies.Count;j++){var body=bodies[j];if(body==null)continue;double distance=body.position.RelativeTo(observer).Magnitude;
                if(body.radius/Math.Max(1,distance)*camera.pixelHeight/Math.Tan(camera.fieldOfView*Math.PI/360)<.5)continue;
                int at=0;while(at<used&&distances[at]<distance)at++;if(at>=budget)continue;
                used=Math.Min(budget,used+1);for(int k=used-1;k>at;k--){nearest[k]=nearest[k-1];distances[k]=distances[k-1];}nearest[at]=body;distances[at]=distance;
            }
            VisibleCount=used;
            HasVisibleDisc=used>0&&celestialWarp.w>0;
            int prominent=-1;
            float prominentPixels=FullDiskDetailPixels;
            for(int i=0;i<used;i++)
            {
                var body=nearest[i];
                float diameter=VisibleDiameter(camera,body.position.RelativeTo(observer).Float,body.radius);
                HasVisibleDisc|=diameter>=.5f;
                if(diameter<prominentPixels)continue;
                prominentPixels=diameter;
                prominent=i;
            }
            var occluder=foreground!=null?foreground.position.RelativeTo(observer).Float:Vector3.zero;
            if(foreground!=null)occluder-=CelestialWarpProjection.DepthShift(occluder,foreground.radius,celestialWarp);
            if(orbitalForeground&&foreground!=null)DrawBody(foreground,observer.RelativeTo(foreground.position).Magnitude,false,true);
            for(int i=0;i<used;i++)DrawBody(nearest[i],distances[i],i==prominent,false);

            void DrawBody(PlanetDefinition body,double distance,bool isProminent,bool isForeground)
            {
                var eye=observer.RelativeTo(body.position);
                var preview=isForeground?foregroundPreview.Get(body,cube:false):isProminent?prominentPreview.Get(body,cube:false):previews.Get(body,cube:false);
                var colour=preview.globeColour;
                var visual=ScaledSpace.Project(body.position,observer,body.radius);
                var physical=body.position.RelativeTo(observer).Float;
                visual.position-=CelestialWarpProjection.DepthShift(physical,body.radius,celestialWarp)*visual.factor;
                float outerRadius=visual.radius+Mathf.Max(body.ReliefBound,body.oceanHeight)*visual.factor;
                var cap=visual.position;
                float capRadius=outerRadius;
                if(celestialWarp.w>0&&cap.magnitude>capRadius)
                {
                    float distanceToCap=cap.magnitude;
                    cap=CelestialWarpProjection.Direction(cap/distanceToCap,celestialWarp)*distanceToCap;
                    float halfAngle=Mathf.Asin(capRadius/distanceToCap);
                    capRadius=distanceToCap*Mathf.Sin(Mathf.Min(Mathf.PI*.5f,halfAngle*(1+CelestialWarpProjection.AngularStrength*celestialWarp.w)+.002f));
                }
                var viewCap=camera.transform.InverseTransformDirection(cap);
                float tan=Mathf.Tan(camera.fieldOfView*Mathf.Deg2Rad*.5f);
                bool visible=PlanetWeatherProjection.Bounds(viewCap,capRadius,tan,camera.aspect,out var bounds);
                while(blocks.Count<=drawCount)blocks.Add(new MaterialPropertyBlock());var properties=blocks[drawCount++];
                var centre=camera.transform.position+visual.position;properties.Clear();properties.SetMatrix("_PlanetVP",vp);properties.SetVector("_ScaledCentre",centre);properties.SetFloat("_ScaledRadius",visual.radius);properties.SetVector("_CameraPosition",camera.transform.position);
                properties.SetMatrix("_BodyRayProjection",rayProjection);
                properties.SetVector("_BodyBounds",visible?bounds:Vector4.zero);
                properties.SetFloat("_BodyFlipY",projection.m11<0?-1:1);
                properties.SetFloat("_BodyOuterRadius",outerRadius);
                properties.SetVector("_CelestialWarp",celestialWarp);
                float blend=isForeground?1:PlanetDistantTerrain.OrbitalBlend(distance,body);
                properties.SetFloat("_BodyPhysicalSceneDepth",isForeground?1:0);
                properties.SetFloat("_OrbitalBlend",blend);properties.SetTexture("_OrbitalGlobeColour",colour);properties.SetFloat("_BodyHeight",body.terrainHeight);
                properties.SetInteger("_BodyAirless",body.AirlessTerrain?1:0);
                properties.SetInteger("_BodyPlateTerrain",body.terrainGeneration);
                properties.SetFloat("_OrbitalColourResolution",colour.width);
                var tiles=isForeground?foregroundTiles:prominentTiles;
                tiles.Bind(properties,(isForeground||isProminent)&&RequestVisiblePages(tiles,preview,body,eye,camera,frame));
                properties.SetFloat("_OrbitalNormalStrength",OrbitalNormalStrength(body));
                if(blend<1){
                properties.SetVector("_BodyObserver",eye.Float);for(int band=0;band<9;band++)for(int layer=0;layer<9;layer++){double span=Math.Max(.1,surfaceLibrary.layerParameters[layer].x)*Math.Max(.01,surfaceLibrary.textureScale)*Math.Pow(Math.Max(1.5,surfaceLibrary.textureBandScale),band);float Phase(double value)=>(float)(value/span-Math.Floor(value/span));phases[band*9+layer]=new Vector4(Phase(eye.x),Phase(eye.y),Phase(eye.z),0);}properties.SetVectorArray("_TerrainTexturePhases",phases);
                PlanetTerrainNoiseAnchor.Fill(eye,(body.terrainSeed%1009)*.017f,surfaceLibrary.boundaryNoiseScale,surfaceLibrary.patchScale,noiseHigh,noiseLow,noisePhase);properties.SetVectorArray("_TerrainNoiseHigh",noiseHigh);properties.SetVectorArray("_TerrainNoiseLow",noiseLow);properties.SetVectorArray("_TerrainNoisePhase",noisePhase);properties.SetFloat("_TerrainNoiseAnchored",1);
                }
                properties.SetVector("_PhysicalBody",new Vector4(physical.x,physical.y,physical.z,body.radius));
                properties.SetVector("_ForegroundSphere",new Vector4(occluder.x,occluder.y,occluder.z,foreground!=null&&!isForeground?foreground.radius:0));properties.SetFloat("_PlanetRadius",foreground!=null?foreground.radius:1);properties.SetFloat("_PlanetHeight",foreground!=null?foreground.terrainHeight:0);properties.SetFloat("_PlanetOcean",foreground!=null?foreground.oceanHeight:0);properties.SetFloat("_PlanetSeed",foreground!=null?(foreground.terrainSeed%1009)*.017f:0);
                properties.SetTexture("_OrbitalGlobeSurface",preview.globeSurface);properties.SetFloat("_BodyRadius",body.radius);properties.SetFloat("_BodyOcean",body.oceanHeight);properties.SetFloat("_BodySeed",(body.terrainSeed%1009)*.017f);properties.SetFloat("_ScaledFactor",visual.factor);
                properties.SetFloat("_OrbitalSurfaceResolution",preview.globeSurface.width/3);
                HasVisibleDisc|=visible;
            }
        }
        public void Draw(CommandBuffer cmd){for(int i=0;i<drawCount;i++)cmd.DrawProcedural(Matrix4x4.identity,material,0,MeshTopology.Triangles,6,1,blocks[i]);}
        public void Dispose(){foregroundTiles.Dispose();prominentTiles.Dispose();foregroundPreview.Dispose();prominentPreview.Dispose();ownPreviews?.Dispose();TerrainSurfaceLibrary.Unbind(material);ArmyLifetime.Destroy(material);}
    }
}
