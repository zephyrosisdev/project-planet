using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
namespace MassiveArmy.Planetary
{
    /// <summary>Small visual-only caches, shared by a system. No navigation, army or simulation allocation.</summary>
    public sealed class PlanetDistantTerrain:IDisposable
    {
        public const int Resolution=128,Extent=Resolution+2;
        const int DetailedSurfaceResolution=256;
        public const int CloseColourResolution=2048;
        public const int DetailColourResolution=8192;
        public const int NearColourResolution=16384;
        public const float SurfaceColourBlend=.18f;
        readonly int colourResolution;
        public PlanetDistantTerrain(bool foreground=false){colourResolution=foreground?1024:256;}
        public sealed class Preview:IDisposable
        {
            internal PlanetDefinition source,visual;internal int revision,signature;internal ComputeShader baker;internal LinkedListNode<int> link;
            public RenderTexture Surface {get;internal set;}
            public RenderTexture Colour {get;internal set;}
            internal RenderTexture closeColour,globeSurface,globeColour;
            internal bool cubeValid,globeValid;
            internal int closeRows;
            public int BakeCount {get;internal set;}
            internal PlanetDefinition Definition=>visual!=null?visual:source;
            public void Dispose(){
                Release(Surface);Release(Colour);Release(closeColour);Release(globeSurface);Release(globeColour);
                ArmyLifetime.Destroy(visual);ArmyLifetime.Destroy(baker);
                static void Release(RenderTexture texture){if(texture!=null){texture.Release();ArmyLifetime.Destroy(texture);}}
            }
        }
        readonly Dictionary<int,Preview> previews=new Dictionary<int,Preview>();
        internal static float OrbitalBlend(double centreDistance,PlanetDefinition body)
        {
            float altitude=(float)Math.Max(0,centreDistance-body.radius);
            float start=Mathf.Max(body.ReliefBound+600,body.radius*.001f);
            float end=Mathf.Max(start+4500,body.radius*.008f);
            return Mathf.SmoothStep(0,1,Mathf.InverseLerp(start,end,altitude));
        }
        public static float ForegroundColourBlend(double centreDistance,PlanetDefinition body)=>
            Mathf.Lerp(SurfaceColourBlend,1,OrbitalBlend(centreDistance,body));
        public int MaximumCount=16;
        readonly System.Collections.Generic.LinkedList<int> recent=new System.Collections.Generic.LinkedList<int>();
        public int Count=>previews.Count;
        static int Signature(PlanetDefinition d){unchecked{return (((((d.terrainSeed*397^d.radius.GetHashCode())*397^d.terrainHeight.GetHashCode())*397^d.oceanHeight.GetHashCode())*397^(d.stampTerrain?1:0))*397^d.terrainGeneration)*397^(d.AirlessTerrain?1:0);}}
        public Preview Get(PlanetDefinition body,bool cube=true){
            while(previews.Count>=Math.Max(1,MaximumCount)&&!previews.ContainsKey(body.bodyId)){int oldest=recent.First.Value;recent.RemoveFirst();if(previews.TryGetValue(oldest,out var expired)){expired.Dispose();previews.Remove(oldest);}}
            int signature=Signature(body),revision=body.edits?.Revision??0;
            if(!previews.TryGetValue(body.bodyId,out var preview)){preview=new Preview{link=new LinkedListNode<int>(body.bodyId)};previews.Add(body.bodyId,preview);}else recent.Remove(preview.link);
            recent.AddLast(preview.link);
            if(!ReferenceEquals(preview.source,body)||preview.signature!=signature||preview.revision!=revision){
                ArmyLifetime.Destroy(preview.visual);preview.visual=null;preview.source=body;preview.signature=signature;preview.revision=revision;
                preview.closeRows=0;preview.cubeValid=preview.globeValid=false;
                // A preview owns only compact stamp descriptors for unvisited worlds.
                if(body.edits==null){preview.visual=UnityEngine.Object.Instantiate(body);preview.visual.name=body.name+" visual field";}
                preview.baker??=UnityEngine.Object.Instantiate(Resources.Load<ComputeShader>("MassiveArmy/PlanetDistantBake"));
                PlanetDevelopment.BindSurface(preview.baker,preview.Definition);
                preview.BakeCount++;
            }
            if(!cube){if(!preview.globeValid)BakeGlobe(preview);return preview;}
            if(preview.cubeValid)return preview;
            int surfaceResolution=colourResolution>256?DetailedSurfaceResolution:Resolution;
            int surfaceExtent=surfaceResolution+2;
            if(preview.Surface==null){preview.Surface=new RenderTexture(surfaceExtent,surfaceExtent,0,RenderTextureFormat.ARGBFloat,RenderTextureReadWrite.Linear){name=body.displayName+" orbital normal and height",dimension=TextureDimension.Tex2DArray,volumeDepth=6,enableRandomWrite=true,filterMode=FilterMode.Bilinear,wrapMode=TextureWrapMode.Clamp};preview.Surface.Create();}
            int colourExtent=colourResolution+2;
            if(preview.Colour==null)preview.Colour=CreateColour(colourExtent,body.displayName+" satellite colour");
            var baker=preview.baker;
            int geometry=baker.FindKernel("Bake"),colour=baker.FindKernel("BakeColour");
            baker.SetInt("_PreviewResolution",surfaceResolution);baker.SetTexture(geometry,"_PreviewSurface",preview.Surface);
            baker.Dispatch(geometry,(surfaceExtent+7)/8,(surfaceExtent+7)/8,6);
            baker.SetInt("_ColourResolution",colourResolution);
            baker.SetInt("_ColourRowOffset",0);
            baker.SetInt("_ColourTileExtent",0);
            baker.SetTexture(colour,"_PreviewColour",preview.Colour);baker.Dispatch(colour,(colourExtent+7)/8,(colourExtent+7)/8,6);
            preview.Colour.GenerateMips();preview.cubeValid=true;
            return preview;
        }
        void BakeGlobe(Preview preview)
        {
            int width=colourResolution>256?2048:512;
            int surfaceWidth=colourResolution>256?768:384;
            preview.globeColour??=CreateGlobe(width,RenderTextureFormat.ARGB32,true,preview.source.displayName+" orbital colour");
            preview.globeSurface??=CreateGlobe(surfaceWidth,RenderTextureFormat.ARGBFloat,false,preview.source.displayName+" orbital height and normal");
            var baker=preview.baker;
            int surface=baker.FindKernel("BakeGlobe"),colour=baker.FindKernel("BakeGlobeColour");
            baker.SetInt("_GlobeWidth",surfaceWidth);
            baker.SetTexture(surface,"_GlobeSurface",preview.globeSurface);
            baker.Dispatch(surface,surfaceWidth/8,surfaceWidth/16,1);
            baker.SetInt("_GlobeWidth",width);
            baker.SetInt("_ColourResolution",width);
            baker.SetTexture(colour,"_GlobeColour",preview.globeColour);
            baker.Dispatch(colour,width/8,width/16,1);
            preview.globeColour.GenerateMips();
            preview.globeValid=true;
        }
        static RenderTexture CreateGlobe(int width,RenderTextureFormat format,bool mips,string label)
        {
            var texture=new RenderTexture(width,width/2,0,format,RenderTextureReadWrite.Linear){
                name=label,enableRandomWrite=true,useMipMap=mips,autoGenerateMips=false,
                filterMode=mips?FilterMode.Trilinear:FilterMode.Bilinear,wrapModeU=TextureWrapMode.Repeat,wrapModeV=TextureWrapMode.Clamp
            };
            texture.Create();
            return texture;
        }
        static RenderTexture CreateColour(int extent,string label)
        {
            var texture=new RenderTexture(extent,extent,0,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Linear){
                name=label,dimension=TextureDimension.Tex2DArray,volumeDepth=6,enableRandomWrite=true,useMipMap=true,
                autoGenerateMips=false,filterMode=FilterMode.Trilinear,wrapMode=TextureWrapMode.Clamp};
            texture.Create();
            return texture;
        }
        // The foreground owns one close-orbit atlas. Keep using the ordinary
        // atlas until all strips and mip levels of the close atlas are ready.
        public RenderTexture BakeCloseColour(Preview preview,int rows=32)
        {
            const int extent=CloseColourResolution+2;
            if(colourResolution!=1024)return preview.Colour;
            if(preview.closeRows==extent)return preview.closeColour;
            if(preview.closeColour==null)
                preview.closeColour=CreateColour(extent,preview.source.displayName+" close orbit colour");
            var baker=preview.baker;
            int kernel=baker.FindKernel("BakeColour");
            baker.SetInt("_ColourResolution",CloseColourResolution);
            baker.SetInt("_ColourRowOffset",preview.closeRows);
            baker.SetInt("_ColourTileExtent",0);
            baker.SetTexture(kernel,"_PreviewColour",preview.closeColour);
            int groups=(Math.Min(Math.Max(1,rows),extent-preview.closeRows)+7)/8;
            baker.Dispatch(kernel,(extent+7)/8,groups,6);
            preview.closeRows=Math.Min(extent,preview.closeRows+groups*8);
            if(preview.closeRows<extent)return preview.Colour;
            preview.closeColour.GenerateMips();
            return preview.closeColour;
        }
        public void Dispose(){foreach(var preview in previews.Values)preview.Dispose();previews.Clear();recent.Clear();}
    }

    // Only the visible parts of the high-resolution maps are resident. The complete
    // lower-resolution maps cover the rest of the planet while tiles stream in.
    public sealed class PlanetSatelliteTiles : IDisposable
    {
        public const int TileSize=512, Gutter=1, Extent=TileSize+2*Gutter;
        public const int Grid=PlanetDistantTerrain.DetailColourResolution/TileSize, Capacity=48;
        public const int OrbitGrid=4096/TileSize;
        public const int NearGrid=PlanetDistantTerrain.NearColourResolution/TileSize;
        const int DetailOffset=6*OrbitGrid*OrbitGrid, NearOffset=DetailOffset+6*Grid*Grid;
        readonly uint[] pages=new uint[NearOffset+6*NearGrid*NearGrid];
        readonly int[] tileIds,lastUsed;
        GraphicsBuffer pageBuffer;
        PlanetDistantTerrain.Preview preview;
        int revision,frame=-1,budget;
        bool dirty=true;
        public RenderTexture Texture {get;private set;}
        public PlanetSatelliteTiles(int capacity=Capacity)
        {
            tileIds=new int[capacity];
            lastUsed=new int[capacity];
        }

        public void Begin(PlanetDistantTerrain.Preview next,int frameNumber)
        {
            if(!ReferenceEquals(preview,next)||revision!=next.BakeCount)
            {
                preview=next;
                revision=next.BakeCount;
                Array.Clear(pages,0,pages.Length);
                Array.Fill(tileIds,-1);
                Array.Fill(lastUsed,-1);
                dirty=true;
            }
            if(frame!=frameNumber){frame=frameNumber;budget=2;}
        }

        public int Request(PlanetNavCoordinate tile,bool near=false)=>RequestPage(tile,near?NearGrid:Grid);
        internal int RequestPage(PlanetNavCoordinate tile,int grid)
        {
            int index=(grid==NearGrid?NearOffset:grid==Grid?DetailOffset:0)+tile.Index(grid);
            int slot=(int)pages[index]-1;
            if(slot>=0){lastUsed[slot]=frame;return slot;}
            if(budget==0)return -1;
            slot=0;
            for(int i=1;i<lastUsed.Length;i++)if(lastUsed[i]<lastUsed[slot])slot=i;
            if(lastUsed[slot]==frame)return -1;
            if(Texture==null)
            {
                Texture=new RenderTexture(Extent,Extent,0,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Linear){
                    name="Close satellite map tiles",dimension=TextureDimension.Tex2DArray,
                    volumeDepth=tileIds.Length,enableRandomWrite=true,filterMode=FilterMode.Bilinear,wrapMode=TextureWrapMode.Clamp};
                Texture.Create();
            }
            var baker=preview.baker;
            int kernel=baker.FindKernel("BakeColour");
            baker.SetInt("_ColourResolution",grid*TileSize);
            baker.SetInt("_ColourRowOffset",0);
            baker.SetInt("_ColourTileExtent",Extent);
            baker.SetVector("_ColourTile",new Vector4(tile.x*TileSize,tile.y*TileSize,(int)tile.face,slot));
            baker.SetTexture(kernel,"_PreviewColour",Texture);
            baker.Dispatch(kernel,(Extent+7)/8,(Extent+7)/8,1);
            if(tileIds[slot]>=0)pages[tileIds[slot]]=0;
            tileIds[slot]=index;
            lastUsed[slot]=frame;
            pages[index]=(uint)(slot+1);
            dirty=true;
            budget--;
            return slot;
        }

        static readonly Vector4 Layout=new Vector4(OrbitGrid,TileSize,Gutter,Extent);
        static readonly Vector4 DetailPages=new Vector4(Grid,DetailOffset,NearGrid,NearOffset);
        bool PrepareBindings(bool enabled)
        {
            if(!enabled||Texture==null)return false;
            pageBuffer??=new GraphicsBuffer(GraphicsBuffer.Target.Structured,pages.Length,sizeof(uint));
            if(dirty){pageBuffer.SetData(pages);dirty=false;}
            return true;
        }
        internal void Bind(Material material,bool enabled)
        {
            bool ready=PrepareBindings(enabled);
            material.SetFloat("_OrbitalTileEnabled",ready?1:0);
            if(!ready)return;
            material.SetBuffer("_OrbitalTilePages",pageBuffer);
            material.SetTexture("_OrbitalTiles",Texture);
            material.SetVector("_OrbitalTileLayout",Layout);
            material.SetVector("_OrbitalDetailPages",DetailPages);
        }
        internal void Bind(MaterialPropertyBlock properties,bool enabled)
        {
            bool ready=PrepareBindings(enabled);
            properties.SetFloat("_OrbitalTileEnabled",ready?1:0);
            if(!ready)return;
            properties.SetBuffer("_OrbitalTilePages",pageBuffer);
            properties.SetTexture("_OrbitalTiles",Texture);
            properties.SetVector("_OrbitalTileLayout",Layout);
            properties.SetVector("_OrbitalDetailPages",DetailPages);
        }

        public void Dispose()
        {
            pageBuffer?.Dispose();
            if(Texture!=null){Texture.Release();ArmyLifetime.Destroy(Texture);}
        }
    }
}
