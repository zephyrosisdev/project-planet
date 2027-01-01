using System.Collections.Generic;
using MassiveArmy.Industrial;
using UnityEngine;
namespace MassiveArmy.Planetary {
    /// <summary>What the forge needs to know to make a drive. Equal recipes give equal meshes.</summary>
    internal readonly struct DriveRecipe : System.IEquatable<DriveRecipe> {
        internal const int Finishes=4;
        public readonly string part;public readonly int chambers,finish,lod;
        public DriveRecipe(string part,int chambers,int finish,int lod){this.part=part;this.chambers=chambers;this.finish=finish;this.lod=lod;}
        public bool Equals(DriveRecipe o)=>part==o.part&&chambers==o.chambers&&finish==o.finish&&lod==o.lod;
        public override bool Equals(object o)=>o is DriveRecipe r&&Equals(r);
        public override int GetHashCode()=>unchecked((part.GetHashCode()*31+chambers)*31+finish*7+lod);
    }

    /// <summary>Makes ship parts from recipes at run time, in the form the catalogue stores them.
    /// Lengths are metres in part space: the anchor cell is centred on the origin.</summary>
    internal static class ShipForge {
        static readonly Dictionary<DriveRecipe,ShipHullLibrary.Piece> made=new Dictionary<DriveRecipe,ShipHullLibrary.Piece>();
        static readonly Dictionary<(string,int,int),List<ShipHullLibrary.Piece>> parts=new Dictionary<(string,int,int),List<ShipHullLibrary.Piece>>();
        internal static bool Makes(string part)=>ShipParts.Find(part)?.chambers.Length>0;
        /// <param name="moving">Leave out what the ship turns itself: the fold core's rings.</param>
        internal static ShipHullLibrary.Piece Drive(ShipPart part,int lod,bool moving=false)=>
            Drive(new DriveRecipe(moving&&part.part=="fold-core"?ShipForgeDrives.FoldFrame:part.part,ShipParts.Chambers(part),part.id%DriveRecipe.Finishes,lod));
        internal static ShipHullLibrary.Piece Drive(DriveRecipe recipe){
            if(made.TryGetValue(recipe,out var piece))return piece;
            var mesh=new ForgeMesh(recipe.lod);ShipForgeDrives.Make(mesh,recipe);
            piece=mesh.Piece(recipe.part);made.Add(recipe,piece);return piece;
        }
        /// <summary>For the review, which times a cold build.</summary>
        internal static void Forget(){made.Clear();parts.Clear();}

        /// <summary>Every part that is not a drive, plus what the mesher adds itself.</summary>
        internal static bool Knows(string module)=>module=="cable"||module=="cable-live"||module=="switch"||module=="holotable"||module=="pier"||
            System.Array.IndexOf(ShipForgeRooms.Names,module)>=0||System.Array.IndexOf(ShipForgeHull.Shapes,module)>=0||System.Array.IndexOf(ShipForgeHull.Equipment,module)>=0;
        /// <summary>Pieces of a part for one joint state, as ShipForgeJoints packs it.</summary>
        internal static List<ShipHullLibrary.Piece> Part(string module,int joints,int lod){
            if(!parts.TryGetValue((module,joints,lod),out var pieces))parts.Add((module,joints,lod),pieces=Forge(module,joints,lod));return pieces;
        }
        /// <summary>Forges what is missing on worker threads. Everything below here is plain arithmetic.</summary>
        internal static void Prepare(IEnumerable<(string,int,int)> wanted){
            var missing=new List<(string module,int joints,int lod)>();foreach(var key in new HashSet<(string,int,int)>(wanted))if(!parts.ContainsKey(key))missing.Add(key);
            if(missing.Count==0)return;var results=new List<ShipHullLibrary.Piece>[missing.Count];
            System.Threading.Tasks.Parallel.For(0,missing.Count,i=>results[i]=Forge(missing[i].module,missing[i].joints,missing[i].lod));
            for(int i=0;i<results.Length;i++)parts.Add(missing[i],results[i]);
        }
        static List<ShipHullLibrary.Piece> Forge(string module,int joints,int lod){
            var part=new ForgePart(module,lod);
            switch(module){
                case "cable":ShipForgeRooms.Conduit(part,false);break;
                case "cable-live":ShipForgeRooms.Conduit(part,true);break;
                case "switch":ShipForgeRooms.Breaker(part.On());break;
                case "holotable":ShipForgeRooms.Table(part.On());break;
                case "pier":ShipForgeRooms.Corner(part);break;
                default:
                    if(System.Array.IndexOf(ShipForgeRooms.Names,module)>=0)ShipForgeRooms.Make(part,module);
                    else if(System.Array.IndexOf(ShipForgeHull.Shapes,module)>=0)ShipForgeHull.Shape(part,module);
                    else ShipForgeHull.System(part,module);break;
            }
            return part.Finish(ShipForgeJoints.Bend(module,joints));
        }
    }

    /// <summary>Geometry kernel. Every surface carries its own normals, and triangles are wound to
    /// match them, so callers never think about winding.</summary>
    internal sealed class ForgeMesh {
        // Material slots of ShipHull.shader.
        internal const int Paint=0,Paint2=1,Accent=2,Armour=3,Metal=4,Ceramic=5,Lamp=6,Radiator=9,Warning=10,Glow=11;
        readonly List<Vector3> positions=new List<Vector3>(),normals=new List<Vector3>();
        readonly List<Color32> colours=new List<Color32>();readonly List<int> indices=new List<int>();
        readonly bool close;
        /// <summary>Occlusion multiplier for whatever is added next.</summary>
        internal float shade=1;
        /// <summary>Exhaust colour of glowing surfaces: 1 chemical, 2 ion, 3 fusion, 4 distortion field.</summary>
        internal int fuel;
        /// <summary>Off for repeated assemblies, which use fewer facets on small round things.</summary>
        internal bool fine=true;
        internal bool Close=>close;
        internal int Triangles=>indices.Count/3;
        internal ForgeMesh(int lod){close=lod==0;}
        internal ShipHullLibrary.Piece Piece(string module)=>new ShipHullLibrary.Piece{module=module,socket="",condition=ShipHullLibrary.Condition.Always,lod=close?0:1,
            positions=positions.ToArray(),normals=normals.ToArray(),colours=colours.ToArray(),indices=indices.ToArray()};

        int Vertex(Vector3 p,Vector3 n,int slot,float dark=1){
            positions.Add(p);normals.Add(n.normalized);
            // Only the exhaust carries the fuel; everything else is a plate, numbered below the cabin's half of the range.
            bool lit=slot==ForgeSlot.Drive;colours.Add(new Color32((byte)(slot*16+(lit?8:1)),(byte)(Mathf.Clamp01(shade*dark)*255),(byte)(lit?fuel==4?224:fuel*64:24+slot),255));return positions.Count-1;
        }
        void Triangle(int a,int b,int c){
            var face=Vector3.Cross(positions[b]-positions[a],positions[c]-positions[a]);
            if(face.sqrMagnitude<1e-12f)return;
            indices.Add(a);
            if(Vector3.Dot(face,normals[a]+normals[b]+normals[c])<0){indices.Add(c);indices.Add(b);}else{indices.Add(b);indices.Add(c);}
        }
        void Flat(Vector3 outward,int slot,params Vector3[] p){
            var n=Vector3.Cross(p[1]-p[0],p[2]-p[0]);if(Vector3.Dot(n,outward)<0)n=-n;
            int first=positions.Count;foreach(var point in p)Vertex(point,n,slot);
            for(int i=2;i<p.Length;i++)Triangle(first,first+i-1,first+i);
        }

        /// <summary>Spins a profile about the frame's Z axis. Profile points are (along, radius, occlusion);
        /// travelling towards +Z faces outward and travelling back faces inward, so a closed loop is a solid ring.
        /// Flutes raise that many cooling channels round the surface.</summary>
        internal void Revolve(Vector3 at,Quaternion turn,int slot,int sides,Vector3[] profile,int flutes=0,float depth=0){
            if(!close)flutes=0;
            if(flutes>0)sides=flutes*4;
            var faces=new Vector2[profile.Length-1];
            for(int i=0;i<faces.Length;i++)faces[i]=new Vector2(-(profile[i+1].y-profile[i].y),profile[i+1].x-profile[i].x).normalized;
            int Row(int i,Vector2 n){
                int first=positions.Count;
                for(int s=0;s<=sides;s++){
                    float a=s*Mathf.PI*2/sides,c=Mathf.Cos(a),d=Mathf.Sin(a),r=profile[i].y,tilt=0;
                    if(flutes>0){r+=Mathf.Cos(a*flutes)*depth;tilt=Mathf.Sin(a*flutes)*.8f;}
                    var radial=new Vector3(c,d,0);var round=new Vector3(-d,c,0);
                    Vertex(at+turn*(radial*r+Vector3.forward*profile[i].x),turn*(radial*n.y+Vector3.forward*n.x+round*tilt),slot,profile[i].z);
                }
                return first;
            }
            int open=-1;
            for(int i=0;i<faces.Length;i++){
                Vector2 Joint(int other)=>other>=0&&other<faces.Length&&Vector2.Dot(faces[i],faces[other])>.82f?(faces[i]+faces[other]).normalized:faces[i];
                int from=open>=0?open:Row(i,Joint(i-1));
                bool smooth=i+1<faces.Length&&Vector2.Dot(faces[i],faces[i+1])>.82f;
                int to=Row(i+1,Joint(i+1));open=smooth?to:-1;
                for(int s=0;s<sides;s++){Triangle(from+s,from+s+1,to+s+1);Triangle(from+s,to+s+1,to+s);}
            }
        }
        /// <summary>A solid ring with chamfered corners between two radii.</summary>
        internal void Ring(Vector3 at,Quaternion turn,int slot,int sides,float inner,float outer,float length,float bevel=.03f){
            float h=length*.5f;bevel=Mathf.Min(bevel,Mathf.Min(h,(outer-inner)*.5f)*.9f);
            if(!close){Revolve(at,turn,slot,sides,new[]{new Vector3(-h,inner,.7f),new Vector3(-h,outer,1),new Vector3(h,outer,1),new Vector3(h,inner,.7f)});return;}
            Revolve(at,turn,slot,sides,new[]{new Vector3(-h,inner,.7f),new Vector3(-h,outer-bevel,1),new Vector3(-h+bevel,outer,1),new Vector3(h-bevel,outer,1),new Vector3(h,outer-bevel,1),new Vector3(h,inner,.7f),new Vector3(-h,inner,.55f)});
        }
        /// <summary>A band round a turned surface, with no hidden inner face.</summary>
        internal void Hoop(Vector3 at,int slot,int sides,float inner,float outer,float length)=>
            Revolve(at,Quaternion.identity,slot,sides,new[]{new Vector3(-length*.5f,inner,.7f),new Vector3(-length*.4f,outer,1),new Vector3(length*.4f,outer,1),new Vector3(length*.5f,inner,.7f)});
        internal void Torus(Vector3 at,Quaternion turn,int slot,int sides,float radius,float tube,int round){
            if(!fine)round=Mathf.Min(round,6);
            var profile=new Vector3[round+1];
            for(int i=0;i<=round;i++){float a=-i*Mathf.PI*2/round;profile[i]=new Vector3(Mathf.Cos(a)*-tube,radius-Mathf.Sin(a)*tube,Mathf.Lerp(.55f,1,.5f-Mathf.Sin(a)*.5f));}
            Revolve(at,turn,slot,sides,profile);
        }
        internal void Ball(Vector3 at,int slot,float radius,int sides){
            int rows=close?8:5;var profile=new Vector3[rows+1];
            for(int i=0;i<=rows;i++){float a=Mathf.PI*i/rows;profile[i]=new Vector3(-Mathf.Cos(a)*radius,Mathf.Sin(a)*radius,1);}
            Revolve(at,Quaternion.identity,slot,sides,profile);
        }
        internal void Disc(Vector3 at,Quaternion turn,int slot,int sides,float radius)=>
            Revolve(at,turn,slot,sides,new[]{new Vector3(0,radius,1),new Vector3(0,0,1)});

        /// <summary>A tube through waypoints with its corners rounded, as a pipe bender would leave it.</summary>
        internal void Pipe(int slot,float radius,params Vector3[] way){
            int sides=close?radius>.08f&&fine?12:radius>.035f?8:6:5,steps=close?fine?5:3:1;
            var path=new List<Vector3>{way[0]};
            for(int i=1;i<way.Length-1;i++){
                var back=way[i-1]-way[i];var on=way[i+1]-way[i];
                float cut=Mathf.Min(radius*3.2f,Mathf.Min(back.magnitude,on.magnitude)*.48f);
                Vector3 a=way[i]+back.normalized*cut,b=way[i]+on.normalized*cut;
                int bend=Vector3.Angle(-back,on)<25?1:steps;
                for(int s=0;s<=bend;s++){float t=s/(float)bend;path.Add(Vector3.Lerp(Vector3.Lerp(a,way[i],t),Vector3.Lerp(way[i],b,t),t));}
            }
            path.Add(way[way.Length-1]);
            var along=(path[1]-path[0]).normalized;var side=Vector3.Cross(along,Mathf.Abs(along.y)<.9f?Vector3.up:Vector3.right).normalized;int last=-1;
            for(int i=0;i<path.Count;i++){
                var next=i+1<path.Count?(path[i+1]-path[i]).normalized:along;var mean=(along+next).normalized;along=next;
                side=Vector3.ProjectOnPlane(side,mean).normalized;var up=Vector3.Cross(mean,side);int row=positions.Count;
                for(int s=0;s<=sides;s++){float a=s*Mathf.PI*2/sides;var n=side*Mathf.Cos(a)+up*Mathf.Sin(a);Vertex(path[i]+n*radius,n,slot);}
                if(last>=0)for(int s=0;s<sides;s++){Triangle(last+s,last+s+1,row+s+1);Triangle(last+s,row+s+1,row+s);}
                last=row;
            }
        }
        /// <summary>Bolted joint on a pipe or shaft, facing both ways along an axis.</summary>
        internal void Flange(Vector3 at,Vector3 axis,float bore,int bolts){
            if(!close)return;
            var turn=Quaternion.LookRotation(axis);
            Ring(at,turn,Metal,16,bore*.9f,bore*1.75f,bore*.55f,bore*.12f);
            Bolts(at+axis.normalized*bore*.275f,turn,bore*1.42f,bolts,bore*.26f);
        }
        /// <summary>A hexagon head standing on a surface.</summary>
        internal void Bolt(Vector3 at,Vector3 normal,float size,int slot=Metal){
            if(!close)return;
            var turn=Quaternion.LookRotation(normal);var top=new Vector3[6];
            for(int i=0;i<6;i++){float a=i*Mathf.PI/3;top[i]=at+turn*new Vector3(Mathf.Cos(a)*size*.5f,Mathf.Sin(a)*size*.5f,size*.45f);}
            var down=turn*Vector3.forward*(size*.45f);
            for(int i=0;i<6;i++){int j=(i+1)%6;Flat((top[i]+top[j])*.5f-at-down,slot,top[i]-down,top[j]-down,top[j],top[i]);}
            Flat(normal,slot,top);
        }
        internal void Bolts(Vector3 at,Quaternion turn,float radius,int count,float size,float phase=0){
            for(int i=0;i<count;i++){float a=(i+phase)*Mathf.PI*2/count;Bolt(at+turn*new Vector3(Mathf.Cos(a)*radius,Mathf.Sin(a)*radius,0),turn*Vector3.forward,size);}
        }
        internal void BoltRow(Vector3 from,Vector3 to,Vector3 normal,int count,float size){
            for(int i=0;i<count;i++)Bolt(Vector3.Lerp(from,to,count==1?.5f:i/(count-1f)),normal,size);
        }
        /// <summary>A box with chamfered edges.</summary>
        internal void Box(Vector3 at,Vector3 size,int slot,float bevel=.03f,Quaternion? rotation=null){
            var turn=rotation??Quaternion.identity;var h=size*.5f;float b=close?Mathf.Min(bevel,Mathf.Min(h.x,Mathf.Min(h.y,h.z))*.6f):0;
            Vector3 P(int axis,int sx,int sy,int sz){
                var p=new Vector3(h.x-(axis==0?0:b),h.y-(axis==1?0:b),h.z-(axis==2?0:b));
                return at+turn*new Vector3(p.x*sx,p.y*sy,p.z*sz);
            }
            for(int s=-1;s<=1;s+=2){
                Flat(turn*new Vector3(s,0,0),slot,P(0,s,-1,-1),P(0,s,1,-1),P(0,s,1,1),P(0,s,-1,1));
                Flat(turn*new Vector3(0,s,0),slot,P(1,-1,s,-1),P(1,1,s,-1),P(1,1,s,1),P(1,-1,s,1));
                Flat(turn*new Vector3(0,0,s),slot,P(2,-1,-1,s),P(2,1,-1,s),P(2,1,1,s),P(2,-1,1,s));
            }
            if(b<=0)return;
            for(int s=-1;s<=1;s+=2)for(int t=-1;t<=1;t+=2){
                Flat(turn*new Vector3(s,t,0),slot,P(0,s,t,-1),P(0,s,t,1),P(1,s,t,1),P(1,s,t,-1));
                Flat(turn*new Vector3(s,0,t),slot,P(0,s,-1,t),P(0,s,1,t),P(2,s,1,t),P(2,s,-1,t));
                Flat(turn*new Vector3(0,s,t),slot,P(1,-1,s,t),P(1,1,s,t),P(2,1,s,t),P(2,-1,s,t));
                for(int u=-1;u<=1;u+=2)Flat(turn*new Vector3(s,t,u),slot,P(0,s,t,u),P(1,s,t,u),P(2,s,t,u));
            }
        }

        /// <summary>One section of a casing: half width, corner radius and place along Z. A corner radius
        /// equal to the half width is a circle, so sections can blend square into round.</summary>
        internal readonly struct Section {
            public readonly float z,half,corner,dark;
            public Section(float z,float half,float corner,float dark=1){this.z=z;this.half=half;this.corner=Mathf.Min(corner,half);this.dark=dark;}
        }
        /// <summary>Skins sections along Z. Ascending Z faces outward, descending faces inward; two
        /// sections at one Z make the flat between them.</summary>
        internal void Casing(Vector3 centre,int slot,params Section[] sections){
            int arc=close?5:2,count=4*(arc+1);
            Vector3 Point(Section s,int i,out Vector3 n){
                int q=i/(arc+1)%4;float a=(q+(i%(arc+1))/(float)arc)*Mathf.PI*.5f,flat=s.half-s.corner;
                n=new Vector3(Mathf.Cos(a),Mathf.Sin(a),0);
                return centre+new Vector3((q==0||q==3?flat:-flat)+n.x*s.corner,(q<2?flat:-flat)+n.y*s.corner,s.z);
            }
            for(int k=0;k+1<sections.Length;k++){
                var a=sections[k];var b=sections[k+1];int first=positions.Count;
                float dz=b.z-a.z,dr=b.half-a.half;var lean=new Vector2(dz,-dr).normalized;
                for(int i=0;i<=count;i++){
                    var p=Point(a,i%count,out var n);var o=Point(b,i%count,out _);var normal=n*lean.x+Vector3.forward*lean.y;
                    Vertex(p,normal,slot,a.dark);Vertex(o,normal,slot,b.dark);
                }
                for(int i=0;i<count;i++){int v=first+i*2;Triangle(v,v+2,v+3);Triangle(v,v+3,v+1);}
            }
        }
        /// <summary>Closes a casing with a flat plate.</summary>
        internal void Plate(Vector3 centre,int slot,Section s,float facing){
            int arc=close?5:2,first=positions.Count;var n=Vector3.forward*facing;
            Vertex(centre+Vector3.forward*s.z,n,slot,s.dark);
            for(int i=0;i<4*(arc+1);i++){
                int q=i/(arc+1);float a=(q+(i%(arc+1))/(float)arc)*Mathf.PI*.5f,flat=s.half-s.corner;
                Vertex(centre+new Vector3((q==0||q==3?flat:-flat)+Mathf.Cos(a)*s.corner,(q<2?flat:-flat)+Mathf.Sin(a)*s.corner,s.z),n,slot,s.dark);
            }
            int count=4*(arc+1);for(int i=0;i<count;i++)Triangle(first,first+1+i,first+1+(i+1)%count);
        }
    }
}
