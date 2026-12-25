using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;
namespace MassiveArmy.Planetary
{
    [CreateAssetMenu(menuName="Massive Army/Planet Stamp Library")]
    public sealed class PlanetStampLibrary:ScriptableObject
    {
        [Serializable]public sealed class StampDefinition
        {
            public string name;
            [Tooltip("Editor source path; original TIFFs are excluded from player dependencies.")]public string sourceAsset;
            [Range(0,1)]public float heightGain=1;
            [Range(.5f,3)]public float footprint=1.5f;
            [Range(-1,1)]public float heightOffset;
        }
        public const int Resolution=512,Grid=24,Points=Grid+1;
        const int LegacyStampCount=12;
        static readonly int[] MountainStamps={0,1,2,3,4,5,12,13};
        [StructLayout(LayoutKind.Sequential)]internal struct CornerRecord {public Vector4 u,v,appearance;}
        // The owning PlanetDefinition releases this immutable terrain metadata on unload.
        public sealed class Field:IDisposable
        {
            internal readonly int seed,version;internal readonly bool airless;internal readonly CornerRecord[] corners;GraphicsBuffer buffer;
            internal Field(PlanetStampLibrary library,int seed,int version,bool airless)
            {
                this.seed=seed;this.version=version;this.airless=airless;
                var plates=!airless&&version>=PlanetDefinition.FirstPlateTerrainVersion?new Plates(seed):null;
                corners=new CornerRecord[6*Points*Points];
                for(int f=0;f<6;f++)for(int y=0;y<Points;y++)for(int x=0;x<Points;x++)
                    corners[(f*Points+y)*Points+x]=library.MakeCorner(f,x,y,seed,plates,version,airless);
            }
            internal GraphicsBuffer Buffer {get{if(buffer==null){buffer=new GraphicsBuffer(GraphicsBuffer.Target.Structured,corners.Length,48);buffer.SetData(corners);}return buffer;}}
            public void Dispose(){buffer?.Dispose();buffer=null;}
        }
        public StampDefinition[] definitions;
        static PlanetStampLibrary instance;
        // Runtime caches must not participate in Unity's private-field hot-reload serialization.
        [NonSerialized]ushort[] heights;
        [NonSerialized]Texture2DArray texture,fallbackTexture;
        [NonSerialized]GraphicsBuffer fallbackBuffer;
        readonly Dictionary<string,int> kernelCounts=new Dictionary<string,int>();
        public static PlanetStampLibrary Shared=>instance!=null?instance:instance=Resources.Load<PlanetStampLibrary>("MassiveArmy/PlanetStamps/Library");
        public int Count=>definitions.Length;
        float maximumDisplacement=-1;
        public float MaximumDisplacement {get{if(maximumDisplacement>=0)return maximumDisplacement;maximumDisplacement=1;foreach(var d in definitions)maximumDisplacement=Mathf.Max(maximumDisplacement,Mathf.Max(.24f+.72f*(d.heightGain+Mathf.Max(0,d.heightOffset)),.36f+.72f*Mathf.Max(0,-d.heightOffset)));return maximumDisplacement;}}
        void OnValidate(){maximumDisplacement=-1;}
        void Initialize(){if(heights!=null&&heights.Length==Resolution*Resolution*Count)return;if(Count<1||Count>16)throw new InvalidOperationException("Use one to sixteen planet stamp definitions.");
            var asset=Resources.Load<TextAsset>("MassiveArmy/PlanetStamps/Heights");
            if(asset==null)throw new InvalidOperationException("Planet stamp bake is missing. Rebuild stamp data.");
            var bytes=asset.bytes;Resources.UnloadAsset(asset);
            if(bytes.Length!=Resolution*Resolution*Count*sizeof(ushort))throw new InvalidOperationException("Planet stamp bake does not match the library. Rebuild stamp data.");
            var loaded=new ushort[bytes.Length/2];Buffer.BlockCopy(bytes,0,loaded,0,bytes.Length);heights=loaded;
        }
        void InitializeGpu(bool enabled){if(kernelCounts.Count==0)foreach(var line in Resources.Load<TextAsset>("MassiveArmy/PlanetStamps/Kernels").text.Split('\n')){var parts=line.Trim().Split(':');if(parts.Length==2)kernelCounts[parts[0]]=int.Parse(parts[1]);}
            if(enabled){Initialize();if(texture==null){texture=new Texture2DArray(Resolution,Resolution,Count,TextureFormat.R16,false,true){name="Canonical planet stamp heightmaps",filterMode=FilterMode.Bilinear,wrapMode=TextureWrapMode.Clamp};for(int i=0;i<Count;i++)texture.SetPixelData(heights,0,i,i*Resolution*Resolution);texture.Apply(false,true);}}
            else if(fallbackTexture==null){fallbackTexture=new Texture2DArray(1,1,1,TextureFormat.R16,false,true);fallbackTexture.SetPixelData(new ushort[1],0,0);fallbackTexture.Apply(false,true);fallbackBuffer=new GraphicsBuffer(GraphicsBuffer.Target.Structured,1,48);fallbackBuffer.SetData(new CornerRecord[1]);}
        }
        Field GetField(PlanetDefinition d){Initialize();if(d.stampField==null||d.stampField.seed!=d.terrainSeed||d.stampField.version!=d.terrainGeneration||d.stampField.airless!=d.AirlessTerrain){d.stampField?.Dispose();d.stampField=new Field(this,d.terrainSeed,d.terrainGeneration,d.AirlessTerrain);}return d.stampField;}
        internal static bool UsesTerrainField(PlanetDefinition d)=>d.AirlessTerrain||d.stampTerrain&&d.radius>=20000;
        bool Enabled(PlanetDefinition d)=>UsesTerrainField(d)&&d.terrainHeight!=0;
        public void Bind(ComputeShader shader,PlanetDefinition d){bool enabled=Enabled(d);InitializeGpu(enabled&&!d.AirlessTerrain);shader.SetInt("_PlanetUseStamps",enabled?1:0);shader.SetInt("_PlanetAirless",d.AirlessTerrain?1:0);shader.SetInt("_PlanetPlateTerrain",d.terrainGeneration);var source=enabled?GetField(d).Buffer:fallbackBuffer;
            string name=shader.name.Replace("(Clone)","").Trim();if(!kernelCounts.TryGetValue(name,out int count))throw new InvalidOperationException("Unregistered terrain shader "+name);
            for(int i=0;i<count;i++){shader.SetTexture(i,"_PlanetStampMaps",enabled&&!d.AirlessTerrain?texture:fallbackTexture);shader.SetBuffer(i,"_PlanetStampCorners",source);}
        }
        public void Bind(Material material,PlanetDefinition d){bool enabled=Enabled(d);InitializeGpu(enabled&&!d.AirlessTerrain);material.SetInt("_PlanetUseStamps",enabled?1:0);material.SetInt("_PlanetAirless",d.AirlessTerrain?1:0);material.SetInt("_PlanetPlateTerrain",d.terrainGeneration);material.SetTexture("_PlanetStampMaps",enabled&&!d.AirlessTerrain?texture:fallbackTexture);material.SetBuffer("_PlanetStampCorners",enabled?GetField(d).Buffer:fallbackBuffer);}
        static uint Hash(Vector3 corner,int seed){unchecked{uint h=(uint)(int)corner.x*1597334677u^(uint)(int)corner.y*3812015801u^(uint)(int)corner.z*2798796415u^(uint)seed;h^=h>>16;h*=2246822519u;h^=h>>13;return h;}}
        // Shared integer cube corners keep seed choice identical across face seams.
        CornerRecord MakeCorner(int face,int x,int y,int seed,Plates plates=null,int version=0,bool airless=false){var c=CubeSphere.Normal[face]*Grid+CubeSphere.Right[face]*(x*2-Grid)+CubeSphere.Up[face]*(y*2-Grid);uint hash=Hash(c,seed);var center=c.normalized;
            var right=Vector3.Cross(Mathf.Abs(center.y)>.95f?Vector3.right:Vector3.up,center).normalized;var up=Vector3.Cross(center,right);
            // Break regular lattice rows without adding work to terrain queries. Shared edge hashes still agree.
            float jx=((hash>>8)&255)/255f-.5f,jy=((hash>>16)&255)/255f-.5f;
            center=(center+(right*jx+up*jy)*(.7f/Grid)).normalized;
            if(airless){
                if(hash%7==0)return default;
                float size=((hash>>19)&2047)/2047f;
                float radius=Mathf.Lerp(.003f,.067f,size*size*size);
                return new CornerRecord{u=new Vector4(center.x,center.y,center.z,1/radius),
                    appearance=new Vector4(-1,Mathf.Lerp(.16f,3,size*size),0,0)};
            }
            right=Vector3.ProjectOnPlane(right,center).normalized;up=Vector3.Cross(center,right);
            float angle=((hash>>3)&65535)*(Mathf.PI*2/65535f);var rotated=right*Mathf.Cos(angle)+up*Mathf.Sin(angle);up=Vector3.Cross(center,rotated);right=rotated;
            if(plates!=null)return PlateCorner(c.normalized,center,right,up,hash,plates,version);
            int slice=(int)(hash%(uint)Math.Min(Count,LegacyStampCount));var def=definitions[slice];float scale=Grid/(2f*def.footprint);right*=scale;up*=scale;
            // Bake rotation/reflection into the two dot products used by every GPU query.
            if((hash&16)!=0)right=-right;for(int k=0;k<(int)((hash>>5)&3);k++){var previous=right;right=-up;up=previous;}
            return new CornerRecord{u=new Vector4(right.x,right.y,right.z,-Vector3.Dot(center,right)),v=new Vector4(up.x,up.y,up.z,-Vector3.Dot(center,up)),appearance=new Vector4(slice,def.heightGain,def.heightOffset,MountainMask(c.normalized,seed))};
        }
        CornerRecord PlateCorner(Vector3 point,Vector3 centre,Vector3 right,Vector3 up,uint hash,Plates plates,int version)
        {
            float mountains=plates.Mountains(point,version<PlanetDefinition.StampOnlyTerrainVersion,out var across,out bool volcanicArc);
            bool authored=version>=PlanetDefinition.AuthoredStampTerrainVersion;
            bool volcano=Count>=16&&volcanicArc&&hash%(authored?19u:43u)==0;
            if(!volcano){
                bool place=version>=PlanetDefinition.ContinentalTerrainVersion?mountains>=.30f&&(mountains>=.5f||hash%5>=1)
                    :authored?mountains>=.30f&&hash%5>=2
                    :version<PlanetDefinition.ProceduralRangeTerrainVersion||mountains>=.45f&&hash%11==0;
                if(!place)return new CornerRecord{appearance=new Vector4(0,0,0,mountains)};
            }
            int slice=volcano?14+(int)((hash>>21)&1)
                : mountains>.24f?MountainStamps[(hash>>10)%(Count>=14?8u:6u)]:6+(int)((hash>>10)&3);
            slice=Math.Min(Count-1,slice);
            var stamp=definitions[slice];
            if(mountains>.24f&&!volcano)
            {
                up=Vector3.ProjectOnPlane(across,centre).normalized;
                right=Vector3.Cross(up,centre);
                if(authored){
                    float turn=(((hash>>17)&255)/255f-.5f)*.74f;
                    right=right*Mathf.Cos(turn)+up*Mathf.Sin(turn);
                    up=Vector3.Cross(centre,right);
                }
            }
            float span=authored?Mathf.Lerp(.85f,1.2f,((hash>>23)&255)/255f):1;
            if(version>=PlanetDefinition.WiderStampTerrainVersion)span*=volcano?1.20f:1.18f;
            if(version>=PlanetDefinition.BroadSummitTerrainVersion&&!volcano)span*=1.22f;
            float scale=Grid/(2*stamp.footprint*span);
            right*=scale;
            up*=scale*(mountains>.24f&&!volcano?1.4f:1);
            float strength;
            if(version>=PlanetDefinition.PlateTerrainVersion&&!volcano)strength=Mathf.Lerp(1.5f,3.15f,mountains)*1.22f;
            else if(version>=PlanetDefinition.TallStampTerrainVersion&&!volcano)strength=Mathf.Lerp(1.5f,3.15f,mountains);
            else if(version>=PlanetDefinition.WiderStampTerrainVersion)strength=volcano?3.6f:Mathf.Lerp(1.25f,2.55f,mountains);
            else if(version>=PlanetDefinition.StampOnlyTerrainVersion)strength=volcano?3:Mathf.Lerp(1.05f,1.95f,mountains);
            else if(authored)strength=volcano?1.85f:Mathf.Lerp(.85f,1.45f,mountains);
            else strength=volcano?1.45f:version==PlanetDefinition.ProceduralRangeTerrainVersion?.46f:Mathf.Lerp(.42f,1.35f,mountains);
            float gain=stamp.heightGain*strength;
            return new CornerRecord{
                u=new Vector4(right.x,right.y,right.z,-Vector3.Dot(centre,right)),
                v=new Vector4(up.x,up.y,up.z,-Vector3.Dot(centre,up)),
                appearance=new Vector4(slice,gain,stamp.heightOffset,mountains)
            };
        }
        sealed class Plates
        {
            const int Count=18;
            readonly Vector3[] centres=new Vector3[Count],motion=new Vector3[Count];
            readonly bool[] oceanic=new bool[Count];
            readonly Vector3 phase;

            internal Plates(int seed)
            {
                var random=new System.Random(seed);
                float rotation=(float)random.NextDouble()*Mathf.PI*2;
                phase=new Vector3(rotation,rotation*.37f,-rotation*.61f);
                for(int i=0;i<Count;i++)
                {
                    float y=1-(i+.5f)*2/Count;
                    float radius=Mathf.Sqrt(1-y*y),angle=i*2.39996323f+rotation;
                    centres[i]=(new Vector3(radius*Mathf.Cos(angle),y,radius*Mathf.Sin(angle))+RandomVector(random)*.17f).normalized;
                    motion[i]=RandomVector(random).normalized;
                    oceanic[i]=random.Next(2)==0;
                }
            }
            static Vector3 RandomVector(System.Random random)=>new Vector3(
                (float)random.NextDouble()*2-1,(float)random.NextDouble()*2-1,(float)random.NextDouble()*2-1);

            internal float Mountains(Vector3 point,bool warpBoundary,out Vector3 across,out bool volcanicArc)
            {
                var boundaryPoint=point;
                if(warpBoundary){
                    var p=point*6+phase;
                    boundaryPoint+=new Vector3(PlanetClimate.Noise(p),PlanetClimate.Noise(p+Vector3.one*19),PlanetClimate.Noise(p-Vector3.one*11))*.09f-Vector3.one*.045f;
                }
                int nearest=0,second=1;
                float firstDot=-2,secondDot=-2;
                for(int i=0;i<Count;i++)
                {
                    float dot=Vector3.Dot(boundaryPoint,centres[i]);
                    if(dot>firstDot){second=nearest;secondDot=firstDot;nearest=i;firstDot=dot;}
                    else if(dot>secondDot){second=i;secondDot=dot;}
                }
                across=(centres[second]-centres[nearest]).normalized;
                float width=(firstDot-secondDot)/(centres[second]-centres[nearest]).magnitude;
                float compression=Vector3.Dot(Vector3.Cross(motion[nearest]-motion[second],point),across);
                volcanicArc=!oceanic[nearest]&&oceanic[second]&&compression>.18f&&width>.015f&&width<.095f;
                float boundary=1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.015f,.16f,width));
                return boundary*Mathf.SmoothStep(0,1,Mathf.InverseLerp(-.03f,.45f,compression));
            }
        }
        static float MountainMask(Vector3 p,int seed){float s=(seed%1009)*.017f;var q=p*3.1f+new Vector3(s,s*.37f,-s*.61f);float n=PlanetClimate.Noise(q);float t=Mathf.Clamp01((n-.44f)/.28f);return t*t*(3-2*t);}
        static float Sample(ushort[] heights,int slice,float u,float v){float x=Mathf.Clamp(u*Resolution-.5f,0,Resolution-1),y=Mathf.Clamp(v*Resolution-.5f,0,Resolution-1);int ix=(int)x,iy=(int)y,nx=Math.Min(ix+1,Resolution-1),ny=Math.Min(iy+1,Resolution-1),offset=slice*Resolution*Resolution;
            float a=Mathf.Lerp(heights[offset+iy*Resolution+ix],heights[offset+iy*Resolution+nx],x-ix),b=Mathf.Lerp(heights[offset+ny*Resolution+ix],heights[offset+ny*Resolution+nx],x-ix);return Mathf.Lerp(a,b,y-iy)/65535f;
        }
        static float MirrorStamp(float value)=>1-Mathf.Abs(Mathf.Repeat(value,2)-1);
        static float StampEdge(float u,float v){
            float edge=Mathf.Clamp01((.5f-Mathf.Max(Mathf.Abs(u),Mathf.Abs(v)))*10);
            return edge*edge*(3-2*edge);
        }
        static float Corner(ushort[] heights,Vector3 p,CornerRecord c,float scale,int version){
            bool sparse=version>=PlanetDefinition.ProceduralRangeTerrainVersion;
            if(sparse&&c.appearance.y==0&&c.appearance.z==0)return 0;
            if(c.appearance.x<0){
                float q=(p-(Vector3)c.u).magnitude*c.u.w;
                float bowl=Mathf.Max(0,1-q*q),rim=Mathf.Max(0,1-Mathf.Abs(q-1)*4);
                return c.appearance.y*(.24f*rim*rim-bowl*bowl);
            }
            float u=Vector3.Dot(p,(Vector3)c.u)+c.u.w,v=Vector3.Dot(p,(Vector3)c.v)+c.v.w;
            int slice=(int)c.appearance.x;
            bool singleStamp=sparse||slice>=14;
            if(singleStamp){
                float size=version>=PlanetDefinition.AuthoredStampTerrainVersion?(slice>=14?Mathf.Min(8,Mathf.Sqrt(scale)):1):scale;
                u*=size;v*=size;
            }
            float edge=StampEdge(u,v);
            if(edge<=0)return 0;
            float sampleU=scale>1&&!singleStamp?MirrorStamp(u*scale+.5f):u+.5f;
            float sampleV=scale>1&&!singleStamp?MirrorStamp(v*scale+.5f):v+.5f;
            float stamp=Sample(heights,slice,sampleU,sampleV);
            // One narrower projection of the authored shape gives large planets a steep summit.
            float summitScale=scale*SummitProjection(version);
            if(version>=PlanetDefinition.StampOnlyTerrainVersion&&slice<14&&summitScale>1){
                u*=summitScale;v*=summitScale;
                float summitEdge=StampEdge(u,v);
                if(summitEdge>0)stamp+=Sample(heights,slice,u+.5f,v+.5f)*summitEdge*.8f;
            }
            return (stamp*c.appearance.y+c.appearance.z)*edge;
        }
        public static float SummitProjection(int version)=>version>=PlanetDefinition.BroadSummitTerrainVersion?.075f:
            version>=PlanetDefinition.WiderStampTerrainVersion?.21f:.24f;
        static void Locate(Vector3 direction,out CubeFace face,out int x,out int y,out float a,out float b)
        {
            CubeSphere.Project(direction,out face,out var uv);
            var q=(uv+Vector2.one)*(Grid*.5f);
            x=Math.Min(Grid-1,Mathf.FloorToInt(q.x));
            y=Math.Min(Grid-1,Mathf.FloorToInt(q.y));
            a=q.x-x;b=q.y-y;a=a*a*(3-2*a);b=b*b*(3-2*b);
        }
        static Vector2 Interpolate(ushort[] heights,Vector3 p,float a,float b,CornerRecord c00,CornerRecord c10,CornerRecord c01,CornerRecord c11,float scale,int version)
        {
            return new Vector2(Mathf.Lerp(Mathf.Lerp(Corner(heights,p,c00,scale,version),Corner(heights,p,c10,scale,version),a),Mathf.Lerp(Corner(heights,p,c01,scale,version),Corner(heights,p,c11,scale,version),a),b),Mathf.Lerp(Mathf.Lerp(c00.appearance.w,c10.appearance.w,a),Mathf.Lerp(c01.appearance.w,c11.appearance.w,a),b));
        }
        internal readonly struct CpuField
        {
            readonly ushort[] heights;
            readonly CornerRecord[] corners;
            readonly float scale;
            readonly int version;
            internal bool Present=>corners!=null;
            internal CpuField(ushort[] heights,CornerRecord[] corners,float scale,int version){this.heights=heights;this.corners=corners;this.scale=scale;this.version=version;}
            internal Vector2 Sample(Vector3 p)
            {
                Locate(p,out var face,out int x,out int y,out float a,out float b);
                int start=((int)face*Points+y)*Points+x;
                return Interpolate(heights,p,a,b,corners[start],corners[start+1],corners[start+Points],corners[start+Points+1],scale,version);
            }
        }
        // Managed arrays are filled once. Captures share them and can outlive GPU field disposal.
        internal CpuField CaptureCpuField(PlanetDefinition definition)
        {
            var field=GetField(definition);
            float scale=definition.terrainGeneration>=PlanetDefinition.FirstPlateTerrainVersion?Mathf.Max(1,definition.radius/PlanetDefinition.TargetRadius):1;
            return new CpuField(heights,field.corners,scale,definition.terrainGeneration);
        }
        public Vector2 Terrain(Vector3 p,PlanetDefinition definition)=>CaptureCpuField(definition).Sample(p);
        public float Height(Vector3 p,PlanetDefinition definition)=>Terrain(p,definition).x;
        public IEnumerable<(int slice,Vector3 centre,Vector3 right,Vector3 up)> AuthoredStampSites(PlanetDefinition definition)
        {
            var corners=GetField(definition).corners;
            float volcanicScale=Mathf.Min(8,Mathf.Sqrt(Mathf.Max(1,definition.radius/PlanetDefinition.TargetRadius)));
            for(int face=0;face<6;face++)
            for(int y=0;y<Points;y++)
            for(int x=0;x<Points;x++){
                var corner=corners[(face*Points+y)*Points+x];
                if(corner.appearance.y<=0||corner.appearance.x<0)continue;
                int slice=(int)corner.appearance.x;
                Vector3 u=corner.u,v=corner.v;
                Vector3 centre=Vector3.Cross(u,v).normalized;
                if(Vector3.Dot(centre,CubeSphere.Normal[face])<0)centre=-centre;
                float scale=slice>=14?volcanicScale:1;
                yield return (slice,centre,u/(u.sqrMagnitude*scale),v/(v.sqrMagnitude*scale));
            }
        }
        public float Height(Vector3 p,int seed)
        {
            Initialize();
            Locate(p,out var face,out int x,out int y,out float a,out float b);
            return Interpolate(heights,p,a,b,MakeCorner((int)face,x,y,seed),MakeCorner((int)face,x+1,y,seed),
                MakeCorner((int)face,x,y+1,seed),MakeCorner((int)face,x+1,y+1,seed),1,0).x;
        }
        void OnDisable(){if(texture!=null)ArmyLifetime.Destroy(texture);if(fallbackTexture!=null)ArmyLifetime.Destroy(fallbackTexture);fallbackBuffer?.Dispose();fallbackBuffer=null;texture=null;fallbackTexture=null;heights=null;}
    }
}
