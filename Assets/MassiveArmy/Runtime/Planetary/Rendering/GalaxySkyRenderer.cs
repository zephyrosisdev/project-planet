using System;
using UnityEngine;
using UnityEngine.Rendering;
namespace MassiveArmy.Planetary
{
    /// <summary>One sky draw for the catalogue. Resolved discs and sky points share an ID and smoothly change angular size.</summary>
    public sealed class GalaxySkyRenderer:IDisposable
    {
        internal struct Star {public Vector4 position,colour,properties;}
        internal static bool Drawn(CelestialBody body)=>body.kind==CelestialKind.Star||body.kind==CelestialKind.BlackHole||body.Mouth||body.White;
        internal static Star Record(CelestialBody body,Vector3 from,float hidden,float near)=>new Star{position=new Vector4(from.x,from.y,from.z,(float)body.radius),colour=body.colour,
            properties=new Vector4(body.kind==CelestialKind.BlackHole?1:body.Mouth?2:0,(int)body.stellarClass,hidden,near)};
        UniversePosition lastObserver;
        readonly GalaxyModel galaxy;readonly int[] nodes;readonly Star[] records;readonly GraphicsBuffer buffer;readonly Material material;
        readonly GalaxyBackdrop backdrop;readonly BlackHoleLens lens;
        internal BlackHoleLens Lens=>lens;
        int appearanceNode=-2,appearanceInstance;bool appearanceNeutral;
        internal void SetSunAppearance(int node,bool neutral){if(node==appearanceNode&&neutral==appearanceNeutral)return;appearanceNode=node;appearanceNeutral=neutral;appearanceInstance=Array.IndexOf(nodes,node);material.SetVector("_GalaxySunOverride",new Vector4(appearanceInstance,neutral?1:0,0,0));}
        internal void SetSunPreview(Vector3 direction,bool enabled)=>material.SetVector("_GalaxyPreviewSun",new Vector4(direction.x,direction.y,direction.z,enabled?1:0));
        UniversePosition anchor;double lastRefresh=-1e9;bool initialized;int count;
        public int RefreshCount {get;private set;}
        public int StarCount=>count;
        internal GalaxyBackdrop BackdropForValidation=>backdrop;
        public GalaxySkyRenderer(GalaxyModel galaxy){
            this.galaxy=galaxy;int total=0;foreach(var body in galaxy.Nodes)if(Drawn(body))total++;
            nodes=new int[total];records=new Star[total];for(int i=0;i<galaxy.Nodes.Length;i++)if(Drawn(galaxy.Nodes[i]))nodes[count++]=i;
            buffer=new GraphicsBuffer(GraphicsBuffer.Target.Structured,total,48);material=new Material(Resources.Load<Shader>("MassiveArmy/GalaxySky"));material.SetBuffer("_GalaxyStars",buffer);
            backdrop=new GalaxyBackdrop(galaxy);lens=new BlackHoleLens(galaxy);
        }
        internal bool NeedsRefresh(UniversePosition observer,double clock)=>!initialized||clock-lastRefresh>=Math.Max(1,galaxy.Settings.skyRefreshSeconds)&&((observer.RelativeTo(anchor).Magnitude>=galaxy.Settings.skyTravelThreshold)||clock-lastRefresh>=60);
        internal static float BackgroundVisibility(PlanetDefinition body,Double3 eye,Vector3 towardSun,float lightPower)
        {
            float ceiling=body.AtmosphereCeiling;
            if(ceiling<=0||body.surfacePressure<=0||lightPower<=0)return 1;
            double altitude=Math.Max(0,eye.Magnitude-body.radius);
            float density=body.surfacePressure*Mathf.Exp(-(float)altitude/(ceiling*.18f))*
                (1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(ceiling*.55f,ceiling, (float)altitude)));
            float day=Mathf.SmoothStep(0,1,Mathf.InverseLerp(-.08f,.28f,
                Vector3.Dot(PlanetPrecisionPolicy.Direction(eye),towardSun)));
            return Mathf.Exp(-9*density*day*lightPower);
        }
        internal void Update(Camera view,UniversePosition observer,PlanetDefinition foreground,Vector3 towardSun,float lightPower,Vector4 celestialWarp=default,FoldMouth fold=default,UniversePosition? ship=null,Vector4 passage=default){
            float visibility=BackgroundVisibility(foreground,observer.RelativeTo(foreground.position),towardSun,lightPower);
            backdrop.Update(view,observer,celestialWarp,visibility);
            material.SetFloat("_GalaxyBackgroundVisibility",visibility);
            double clock=Time.realtimeSinceStartupAsDouble;// Crossing a wormhole moves the observer to another system between two frames.
            bool refresh=NeedsRefresh(observer,clock)||observer.RelativeTo(lastObserver).Magnitude>galaxy.Settings.skyTravelThreshold*20;lastObserver=observer;
            if(refresh){anchor=observer;lastRefresh=clock;initialized=true;RefreshCount++;
                for(int i=0;i<count;i++){var body=galaxy.Nodes[nodes[i]];var d=galaxy.Origin.Add(galaxy.Current[nodes[i]].position).RelativeTo(anchor).Float;
                    records[i]=Record(body,d,0,0);
                }
            }
            lens.Choose(view,observer,fold);
            int firstDirty=count,lastDirty=-1;
            // Nearby ephemerides and parallax follow the observer every frame; far entries use the throttled catalogue.
            for(int i=0;i<count;i++){
                var d=galaxy.Origin.Add(galaxy.Current[nodes[i]].position).RelativeTo(observer);
                bool near=d.Magnitude<galaxy.Settings.resolvedStarDistance*1.5;
                if(near){var f=d.Float;records[i].position=new Vector4(f.x,f.y,f.z,(float)galaxy.Nodes[nodes[i]].radius);records[i].properties.w=1;firstDirty=Math.Min(firstDirty,i);lastDirty=i;}
                else if(records[i].properties.w>0){var f=galaxy.Origin.Add(galaxy.Current[nodes[i]].position).RelativeTo(anchor).Float;records[i].position=new Vector4(f.x,f.y,f.z,(float)galaxy.Nodes[nodes[i]].radius);records[i].properties.w=0;firstDirty=Math.Min(firstDirty,i);lastDirty=i;}
            }
            for(int i=0;i<count;i++){float hidden=lens.Shows(nodes[i])?1:0;if(records[i].properties.z!=hidden){records[i].properties.z=hidden;firstDirty=Math.Min(firstDirty,i);lastDirty=Math.Max(lastDirty,i);}}
            if(refresh)buffer.SetData(records);else if(lastDirty>=firstDirty)buffer.SetData(records,firstDirty,firstDirty,lastDirty-firstDirty+1);
            material.SetVector("_GalaxyObserverDelta",observer.RelativeTo(anchor).Float);
            material.SetVector("_CelestialWarp",celestialWarp);
            material.SetMatrix("_GalaxyVP",GL.GetGPUProjectionMatrix(view.projectionMatrix,true)*view.worldToCameraMatrix);
            material.SetVector("_GalaxyCamera",view.transform.position);material.SetVector("_GalaxyRight",view.transform.right);material.SetVector("_GalaxyUp",view.transform.up);
            material.SetVector("_GalaxyScreen",new Vector4(view.pixelWidth,view.pixelHeight,Mathf.Tan(view.fieldOfView*Mathf.Deg2Rad*.5f),0));
            var foregroundOffset=foreground.position.RelativeTo(observer).Float;
            foregroundOffset-=CelestialWarpProjection.DepthShift(foregroundOffset,foreground.radius,celestialWarp);
            material.SetVector("_GalaxyForeground",new Vector4(foregroundOffset.x,foregroundOffset.y,foregroundOffset.z,foreground.radius+Mathf.Max(foreground.ReliefBound,foreground.oceanHeight)));
            lens.Update(view,observer,celestialWarp,visibility,backdrop,material,count,ship);lens.Pass(passage,view);
        }
        public void Draw(CommandBuffer cmd){if(initialized){backdrop.Draw(cmd);cmd.DrawProcedural(Matrix4x4.identity,material,0,MeshTopology.Triangles,6,count);lens.Draw(cmd);}}
        public void Dispose(){backdrop.Dispose();lens.Dispose();buffer.Dispose();ArmyLifetime.Destroy(material);}
    }
}

