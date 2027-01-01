using System;
using System.Collections.Generic;
using UnityEngine;
namespace MassiveArmy.Planetary {
    /// <summary>When a piece of a part shows. The first seven match ShipFace.</summary>
    internal static class ForgeShow {
        internal const int Always=0,Exposed=1,Covered=2,Open=3,Doorway=4,Linked=5,Unlinked=6;
        /// <summary>Exposed, or beside something that leaves part of the face in view.</summary>
        internal const int Skin=7;
    }

    /// <summary>One part being forged at one level of detail: a sheet of geometry per visibility rule.</summary>
    internal sealed class ForgePart {
        internal readonly string name;internal readonly bool close;
        readonly Dictionary<(int,string),ForgeSheet> sheets=new Dictionary<(int,string),ForgeSheet>();
        readonly List<ForgeSheet> order=new List<ForgeSheet>();
        internal int plates;
        internal ForgePart(string name,int lod){this.name=name;close=lod==0;}
        internal ForgeSheet On(int show=ForgeShow.Always,string face="",bool framed=false){
            if(!sheets.TryGetValue((show,face),out var sheet)){sheets.Add((show,face),sheet=new ForgeSheet(this,show,face));order.Add(sheet);}
            sheet.Frame(framed?face:null);return sheet;
        }
        /// <summary>Bend, if given, moves finished points: that is how a part meets its neighbour's profile.</summary>
        internal List<ShipHullLibrary.Piece> Finish(Func<Vector3,Vector3> bend=null){
            var pieces=new List<ShipHullLibrary.Piece>();ForgeOutput shared=null;
            foreach(var sheet in order){
                var made=sheet.Realise();if(made.indices.Count==0)continue;
                if(bend!=null)made.Bend(bend);
                made.Occlude(shared);if(sheet.show==ForgeShow.Always)shared=made;
                pieces.Add(new ShipHullLibrary.Piece{module=name,socket=sheet.face,condition=(ShipHullLibrary.Condition)sheet.show,lod=close?0:1,
                    positions=made.positions.ToArray(),normals=made.normals.ToArray(),colours=made.colours.ToArray(),indices=made.indices.ToArray()});
            }
            return pieces;
        }
    }

    /// <summary>Solids to be skinned. Coordinates are metres in part space, or across, up and outward from
    /// the cell centre when framed on a face. Winding is worked out here, never by the caller.</summary>
    internal sealed class ForgeSheet {
        enum Aim {Out,In,Toward,Centre,Both}
        struct Solid {public Vector3[] points;public int[][] faces;public int slot;public float bevel;public Aim mode;public Vector3 aim;public byte plate;public bool flat;}
        readonly ForgePart part;internal readonly int show;internal readonly string face;readonly List<Solid> solids=new List<Solid>();
        Vector3 across=Vector3.right,up=Vector3.up,outward=Vector3.forward;
        internal bool Close=>part.close;
        /// <summary>Marks what follows as cabin fittings, which the shader lights by the ship's own lamps.</summary>
        internal ForgeSheet Inside(bool on=true){inside=on;return this;}
        bool inside;
        internal ForgeSheet(ForgePart part,int show,string face){this.part=part;this.show=show;this.face=face;}
        internal void Frame(string on){
            across=Vector3.right;up=Vector3.up;outward=Vector3.forward;
            switch(on){
                case "+x":across=Vector3.back;outward=Vector3.right;break;
                case "-x":across=Vector3.forward;outward=Vector3.left;break;
                case "+y":up=Vector3.forward;outward=Vector3.up;break;
                case "-y":up=Vector3.back;outward=Vector3.down;break;
                case "-z":across=Vector3.left;outward=Vector3.back;break;
            }
        }
        Vector3 Place(Vector3 p)=>across*p.x+up*p.y+outward*p.z;
        void Put(Vector3[] points,int[][] faces,int slot,double bevel,Aim mode,Vector3 aim,bool flat=false,bool seams=false){
            var placed=new Vector3[points.Length];for(int i=0;i<points.Length;i++)placed[i]=Place(points[i]);
            int n=++part.plates;
            solids.Add(new Solid{points=placed,faces=faces,slot=slot,bevel=Close?Mathf.Min((float)bevel,.04f):0,mode=mode,aim=Place(aim),flat=flat,plate=(byte)(inside?128+(n*97+part.name.Length*31)%128:seams?0:1+(n*97+part.name.Length*31)%127)});
        }
        static readonly int[][] single={new[]{0,1,2,3}};
        /// <summary>A flat polygon facing a direction.</summary>
        internal void Face(int slot,Vector3 toward,params Vector3[] points){var all=new int[points.Length];for(int i=0;i<all.Length;i++)all[i]=i;Put(points,points.Length==4?single:new[]{all},slot,0,Aim.Toward,toward);}
        internal void Sheet(int slot,params Vector3[] points)=>Put(points,single,slot,0,Aim.Both,default);
        /// <summary>Faces that each look away from a centre. Seams asks the shader to draw plate lines on it.</summary>
        internal void Body(int slot,Vector3 centre,Vector3[] points,int[][] faces,bool seams=false)=>Put(points,faces,slot,0,Aim.Centre,centre,false,seams);

        /// <summary>Skins equal rings of points. Without a direction an open loft faces away from its axis.</summary>
        internal void Loft(Vector3[][] rings,int slot,double bevel=0,bool start=true,bool end=true,Vector3? toward=null,bool inward=false,bool both=false){
            int n=rings[0].Length;var points=new Vector3[n*rings.Length];var faces=new List<int[]>((rings.Length-1)*n+2);
            for(int r=0;r<rings.Length;r++)Array.Copy(rings[r],0,points,r*n,n);
            for(int r=0;r+1<rings.Length;r++)for(int i=0;i<n;i++){int j=(i+1)%n;faces.Add(new[]{r*n+i,r*n+j,(r+1)*n+j,(r+1)*n+i});}
            if(start){var cap=new int[n];for(int i=0;i<n;i++)cap[i]=n-1-i;faces.Add(cap);}
            if(end){var cap=new int[n];for(int i=0;i<n;i++)cap[i]=(rings.Length-1)*n+i;faces.Add(cap);}
            Put(points,faces.ToArray(),slot,bevel,both?Aim.Both:toward.HasValue?Aim.Toward:inward?Aim.In:Aim.Out,toward??default);
        }
        static readonly int[][] cube={new[]{3,2,1,0},new[]{4,5,6,7},new[]{0,1,5,4},new[]{1,2,6,5},new[]{2,3,7,6},new[]{3,0,4,7}};
        internal void Box(double x,double y,double z,double sx,double sy,double sz,int slot,double bevel=0){
            float a=(float)(x-sx*.5),b=(float)(x+sx*.5),c=(float)(y-sy*.5),d=(float)(y+sy*.5),e=(float)(z-sz*.5),f=(float)(z+sz*.5);
            if(Math.Min(sx,Math.Min(sy,sz))<.09)bevel=0;
            Put(new[]{new Vector3(a,c,e),new Vector3(b,c,e),new Vector3(b,d,e),new Vector3(a,d,e),new Vector3(a,c,f),new Vector3(b,c,f),new Vector3(b,d,f),new Vector3(a,d,f)},cube,slot,bevel,Aim.Out,default,bevel<=0);
        }
        internal void Tube(Vector3 a,Vector3 b,double r0,double r1,int slot,int sides=12,bool caps=true,bool inward=false,double bevel=0){
            if(Close&&sides>=8&&Math.Max(r0,r1)>=.3)sides=sides<16?sides*2:sides*3/2;else if(!Close)sides=Mathf.Min(sides,10);
            var axis=(b-a).normalized;var u=Vector3.Cross(axis,Mathf.Abs(axis.y)<.9f?Vector3.up:Vector3.right).normalized;var v=Vector3.Cross(axis,u);
            Vector3[] Ring(Vector3 c,float r){var ring=new Vector3[sides];for(int i=0;i<sides;i++){float t=(i+.5f)*Mathf.PI*2/sides;ring[i]=c+(u*Mathf.Cos(t)+v*Mathf.Sin(t))*r;}return ring;}
            Loft(new[]{Ring(a,(float)r0),Ring(b,(float)r1)},slot,bevel,caps,caps,null,inward);
        }
        internal void Tube(double x0,double y0,double z0,double x1,double y1,double z1,double r0,double r1,int slot,int sides=12,bool caps=true,bool inward=false)=>
            Tube(new Vector3((float)x0,(float)y0,(float)z0),new Vector3((float)x1,(float)y1,(float)z1),r0,r1,slot,sides,caps,inward);
        /// <summary>A chamfered raised plate. Its hidden back is left out.</summary>
        internal void Pad(double u,double v,double hu,double hv,double from,double to,int slot,double cut=.14,double chamfer=.07,double bevel=0){
            cut=Math.Min(cut,Math.Min(hu*.6,hv*.6));double side=Math.Sign(to-from);
            Vector3[] Ring(double w,double s)=>Octagon(u,v,hu-s,hv-s,Math.Max(.01,cut-s*.4),w);
            Loft(chamfer>0?new[]{Ring(from,0),Ring(to-side*chamfer*.7,0),Ring(to,chamfer)}:new[]{Ring(from,0),Ring(to,0)},slot,bevel,false,true,new Vector3(0,0,(float)side));
        }
        internal static Vector3[] Octagon(double u,double v,double hu,double hv,double cut,double w){
            Vector3 P(double x,double y)=>new Vector3((float)(u+x),(float)(v+y),(float)w);
            return new[]{P(-hu+cut,-hv),P(hu-cut,-hv),P(hu,-hv+cut),P(hu,hv-cut),P(hu-cut,hv),P(-hu+cut,hv),P(-hu,hv-cut),P(-hu,-hv+cut)};
        }

        // ---------------------------------------------------------------- skinning
        static readonly float Smooth=Mathf.Cos(38*Mathf.Deg2Rad),Sharp=Mathf.Cos(34*Mathf.Deg2Rad);
        internal ForgeOutput Realise(){
            var o=new ForgeOutput();foreach(var solid in solids)Skin(o,solid);return o;
        }
        static void Skin(ForgeOutput o,Solid s){
            int count=s.faces.Length;var faces=new int[count][];var normals=new Vector3[count];var points=s.points;
            var middle=Vector3.zero;foreach(var p in points)middle+=p;middle/=points.Length;float sum=0;
            for(int f=0;f<count;f++){
                var ring=s.faces[f];var c=Vector3.zero;foreach(int i in ring)c+=points[i];c/=ring.Length;
                var n=Vector3.zero;for(int i=0;i<ring.Length;i++)n+=Vector3.Cross(points[ring[i]]-c,points[ring[(i+1)%ring.Length]]-c);
                faces[f]=ring;normals[f]=n;
                if(s.mode==Aim.Centre){if(Vector3.Dot(n,c-s.aim)<0)Reverse(f);}
                else sum+=s.mode==Aim.Toward?Vector3.Dot(n,s.aim):Vector3.Dot(n,c-middle);
            }
            void Reverse(int f){var copy=(int[])faces[f].Clone();Array.Reverse(copy);faces[f]=copy;normals[f]=-normals[f];}
            if(s.mode!=Aim.Centre&&sum<0!=(s.mode==Aim.In))for(int f=0;f<count;f++)Reverse(f);
            if(s.flat){
                for(int f=0;f<count;f++){if(normals[f].sqrMagnitude<1e-10f)continue;var n=normals[f].normalized;var ring=faces[f];int first=o.positions.Count;
                    foreach(int i in ring)o.Vertex(points[i],n,s.slot,s.plate);for(int i=2;i<ring.Length;i++)o.Triangle(first,first+i-1,first+i);}
                return;
            }
            // Corner normals: average the faces round a point that turn less than the smoothing angle.
            var around=new List<int>[points.Length];
            for(int f=0;f<count;f++)if(normals[f].sqrMagnitude>1e-10f)foreach(int i in faces[f])(around[i]??=new List<int>(4)).Add(f);
            var unit=new Vector3[count];for(int f=0;f<count;f++)unit[f]=normals[f].normalized;
            Vector3 Corner(int f,int i){var n=Vector3.zero;foreach(int g in around[i])if(Vector3.Dot(unit[f],unit[g])>Smooth)n+=normals[g];return n.normalized;}
            if(s.bevel>0&&s.mode!=Aim.Both){Chamfer(o,s,faces,normals,unit,around,Corner);return;}
            for(int f=0;f<count;f++){
                if(normals[f].sqrMagnitude<1e-10f)continue;var ring=faces[f];
                var at=new Vector3[ring.Length];var n=new Vector3[ring.Length];for(int i=0;i<ring.Length;i++){at[i]=points[ring[i]];n[i]=Corner(f,ring[i]);}
                Polygon(o,at,n,unit[f],s.slot,s.plate,false);
                if(s.mode==Aim.Both){for(int i=0;i<n.Length;i++)n[i]=-n[i];Polygon(o,at,n,-unit[f],s.slot,s.plate,false);}
            }
        }
        /// <summary>Insets every face from its sharp edges, then bridges the edges and corners.</summary>
        static void Chamfer(ForgeOutput o,Solid s,int[][] faces,Vector3[] normals,Vector3[] unit,List<int>[] around,Func<int,int,Vector3> corner){
            var points=s.points;long Key(int a,int b)=>((long)a<<32)|(uint)b;
            var owner=new Dictionary<long,int>();
            for(int f=0;f<faces.Length;f++)if(normals[f].sqrMagnitude>1e-10f)for(int i=0;i<faces[f].Length;i++)owner[Key(faces[f][i],faces[f][(i+1)%faces[f].Length])]=f;
            bool Hard(int a,int b,int f)=>owner.TryGetValue(Key(b,a),out int g)&&Vector3.Dot(unit[f],unit[g])<Sharp;
            float width=s.bevel;
            foreach(var ring in faces)for(int i=0;i<ring.Length;i++){float length=(points[ring[i]]-points[ring[(i+1)%ring.Length]]).magnitude;if(length>.004f)width=Mathf.Min(width,length*.3f);}
            var inset=new Dictionary<long,Vector3>();
            for(int f=0;f<faces.Length;f++){
                if(normals[f].sqrMagnitude<1e-10f)continue;var ring=faces[f];int n=ring.Length;var at=new Vector3[n];var shade=new Vector3[n];
                for(int i=0;i<n;i++){
                    int before=ring[(i+n-1)%n],here=ring[i],after=ring[(i+1)%n];
                    var m1=Vector3.Cross(unit[f],points[here]-points[before]).normalized;var m2=Vector3.Cross(unit[f],points[after]-points[here]).normalized;
                    float d1=Hard(before,here,f)?width:0,d2=Hard(here,after,f)?width:0,g=Vector3.Dot(m1,m2),det=1-g*g;
                    at[i]=points[here]+(det<.02f?m1*Mathf.Max(d1,d2):m1*((d1-g*d2)/det)+m2*((d2-g*d1)/det));
                    inset[Key(f,here)]=at[i];shade[i]=corner(f,here);
                }
                Polygon(o,at,shade,unit[f],s.slot,s.plate,false);
            }
            foreach(var pair in owner){
                int a=(int)(pair.Key>>32),b=(int)(uint)pair.Key,f=pair.Value;if(a>b||!Hard(a,b,f))continue;int g=owner[Key(b,a)];
                Polygon(o,new[]{inset[Key(f,a)],inset[Key(f,b)],inset[Key(g,b)],inset[Key(g,a)]},new[]{corner(f,a),corner(f,b),corner(g,b),corner(g,a)},(unit[f]+unit[g]).normalized,s.slot,s.plate,true);
            }
            for(int v=0;v<points.Length;v++){
                if(around[v]==null||around[v].Count<3)continue;
                // Walk the faces in order round the corner; an open edge has no corner to fill.
                var loop=new List<Vector3>();int start=around[v][0],f=start;var mean=Vector3.zero;bool closed=false;
                for(int guard=0;guard<around[v].Count+1;guard++){
                    var p=inset[Key(f,v)];if(loop.Count==0||(loop[loop.Count-1]-p).sqrMagnitude>1e-8f)loop.Add(p);mean+=unit[f];
                    var ring=faces[f];int at=Array.IndexOf(ring,v);
                    if(!owner.TryGetValue(Key(v,ring[(at+ring.Length-1)%ring.Length]),out f))break;
                    if(f==start){closed=true;break;}
                }
                if(!closed||loop.Count<3)continue;if((loop[0]-loop[loop.Count-1]).sqrMagnitude<1e-8f)loop.RemoveAt(loop.Count-1);if(loop.Count<3)continue;
                mean=mean.normalized;var n=new Vector3[loop.Count];for(int i=0;i<n.Length;i++)n[i]=mean;Polygon(o,loop.ToArray(),n,mean,s.slot,s.plate,true);
            }
        }
        static void Polygon(ForgeOutput o,Vector3[] at,Vector3[] normals,Vector3 facing,int slot,byte plate,bool edge){
            int first=o.positions.Count,n=at.Length;for(int i=0;i<n;i++)o.Vertex(at[i],normals[i],slot,plate,edge);
            bool convex=true;
            if(n>4)for(int i=0;i<n&&convex;i++)convex=Vector3.Dot(Vector3.Cross(at[(i+1)%n]-at[i],at[(i+2)%n]-at[(i+1)%n]),facing)>=-1e-6f;
            if(convex){for(int i=2;i<n;i++)o.Triangle(first,first+i-1,first+i);return;}
            var left=new List<int>();for(int i=0;i<n;i++)left.Add(i);
            while(left.Count>3){
                bool cut=false;
                for(int i=0;i<left.Count&&!cut;i++){
                    int a=left[(i+left.Count-1)%left.Count],b=left[i],c=left[(i+1)%left.Count];
                    float turn=Vector3.Dot(Vector3.Cross(at[b]-at[a],at[c]-at[b]),facing);if(turn<-1e-7f)continue;bool clear=true;
                    foreach(int k in left){if(k==a||k==b||k==c)continue;
                        if(Vector3.Dot(Vector3.Cross(at[b]-at[a],at[k]-at[a]),facing)>1e-7f&&Vector3.Dot(Vector3.Cross(at[c]-at[b],at[k]-at[b]),facing)>1e-7f&&Vector3.Dot(Vector3.Cross(at[a]-at[c],at[k]-at[c]),facing)>1e-7f){clear=false;break;}}
                    if(!clear)continue;o.Triangle(first+a,first+b,first+c);left.RemoveAt(i);cut=true;
                }
                if(!cut)break;
            }
            for(int i=2;i<left.Count;i++)o.Triangle(first+left[0],first+left[i-1],first+left[i]);
        }
    }

    /// <summary>Finished triangles, then what is done to them as a whole: bending and occlusion.</summary>
    internal sealed class ForgeOutput {
        internal readonly List<Vector3> positions=new List<Vector3>(),normals=new List<Vector3>();
        internal readonly List<Color32> colours=new List<Color32>();internal readonly List<int> indices=new List<int>();
        internal int Vertex(Vector3 p,Vector3 n,int slot,byte plate,bool edge=false){
            positions.Add(p);normals.Add(n);colours.Add(new Color32((byte)(slot*16+1),255,slot==11?(byte)0:plate,(byte)(edge?0:255)));return positions.Count-1;
        }
        internal void Triangle(int a,int b,int c){
            var face=Vector3.Cross(positions[b]-positions[a],positions[c]-positions[a]);if(face.sqrMagnitude<1e-11f)return;
            indices.Add(a);if(Vector3.Dot(face,normals[a]+normals[b]+normals[c])<0){indices.Add(c);indices.Add(b);}else{indices.Add(b);indices.Add(c);}
        }
        /// <summary>Splits long edges where the bend would leave the chord, by a rule that depends only on the edge so no
        /// cracks open, then moves every point.</summary>
        internal void Bend(Func<Vector3,Vector3> bend){
            const float longest=.62f,slack=.0025f;
            bool Straight(Vector3 a,Vector3 b){
                Vector3 from=bend(a),to=bend(b);
                for(int k=1;k<4;k++)if((bend(Vector3.Lerp(a,b,k*.25f))-Vector3.Lerp(from,to,k*.25f)).sqrMagnitude>slack*slack)return false;return true;
            }
            for(int pass=0;pass<4;pass++){
                var middles=new Dictionary<long,int>();var old=indices.ToArray();indices.Clear();bool any=false;
                int Middle(int a,int b){
                    if((positions[a]-positions[b]).sqrMagnitude<=longest*longest)return -1;
                    long key=a<b?((long)a<<32)|(uint)b:((long)b<<32)|(uint)a;if(middles.TryGetValue(key,out int m)){if(m>=0)any=true;return m;}
                    if(a>b){int t=a;a=b;b=t;}if(Straight(positions[a],positions[b]))return middles[key]=-1;any=true;
                    positions.Add((positions[a]+positions[b])*.5f);normals.Add((normals[a]+normals[b]).normalized);colours.Add(colours[a]);
                    return middles[key]=positions.Count-1;
                }
                void Out(int a,int b,int c){indices.Add(a);indices.Add(b);indices.Add(c);}
                for(int i=0;i<old.Length;i+=3){
                    int a=old[i],b=old[i+1],c=old[i+2],ab=Middle(a,b),bc=Middle(b,c),ca=Middle(c,a);
                    if(ab<0&&bc<0&&ca<0){Out(a,b,c);continue;}
                    while(ab<0||ab>=0&&ca>=0&&bc<0){int t=a;a=b;b=c;c=t;t=ab;ab=bc;bc=ca;ca=t;}
                    if(bc<0)     {Out(a,ab,c);Out(ab,b,c);}
                    else if(ca<0){Out(ab,b,bc);Out(a,ab,bc);Out(a,bc,c);}
                    else         {Out(a,ab,ca);Out(ab,b,bc);Out(ca,bc,c);Out(ab,bc,ca);}
                }
                if(!any)break;
            }
            for(int i=0;i<positions.Count;i++){
                var p=positions[i];var n=normals[i];var t=Vector3.Cross(n,Mathf.Abs(n.y)<.9f?Vector3.up:Vector3.right).normalized;var u=Vector3.Cross(n,t);const float e=.01f;
                var moved=Vector3.Cross(bend(p+t*e)-bend(p-t*e),bend(p+u*e)-bend(p-u*e));
                positions[i]=bend(p);if(moved.sqrMagnitude>1e-14f)normals[i]=Vector3.Dot(moved,n)<0?-moved.normalized:moved.normalized;
            }
        }
        /// <summary>Light spilling from lamps onto the metal round them, kept in the low four bits of red.</summary>
        void Glow(ForgeOutput also){
            var lamps=new List<(Vector3 at,Vector3 area)>();
            void Gather(ForgeOutput from){
                for(int i=0;i<from.indices.Count;i+=3){
                    int a=from.indices[i],slot=from.colours[a].r/16;if(slot!=6&&slot!=7)continue;var p=from.positions[a];var q=from.positions[from.indices[i+1]];var r=from.positions[from.indices[i+2]];
                    var area=Vector3.Cross(q-p,r-p)*.5f;if(area.sqrMagnitude>1e-8f)lamps.Add(((p+q+r)/3,area));
                }
            }
            Gather(this);if(also!=null&&also!=this)Gather(also);
            for(int i=0;i<positions.Count;i++){
                var c=colours[i];int slot=c.r/16;float light=0;
                if(slot!=6&&slot!=7&&slot!=11&&slot!=12)foreach(var (at,area) in lamps){
                    var d=at-positions[i];float far=d.sqrMagnitude;if(far>4)continue;d/=Mathf.Sqrt(far)+1e-4f;
                    light+=Mathf.Max(0,Vector3.Dot(normals[i],d)+.12f)*Mathf.Max(0,-Vector3.Dot(area,d))/(far+.01f);
                }
                c.r=(byte)(slot*16+Mathf.Clamp(1+(int)(Mathf.Sqrt(light/1.6f)*14+.5f),1,15));colours[i]=c;
            }
        }
        static readonly Vector3[] rays=Rays();static readonly float[] reach={0,.12f,.26f,.43f,.64f,.9f,1.25f,1.7f,2.3f};
        static Vector3[] Rays(){var r=new Vector3[12];for(int i=0;i<12;i++){float t=(i+.5f)/12,a=i*2.399963f,s=Mathf.Sqrt(t);r[i]=new Vector3(s*Mathf.Cos(a),s*Mathf.Sin(a),Mathf.Sqrt(1-t));}return r;}
        /// <summary>Ambient occlusion by marching a coarse voxel copy of the piece, with the part's fixed geometry in it.</summary>
        internal void Occlude(ForgeOutput also){
            Glow(also);
            var low=positions[0];var high=low;foreach(var p in positions){low=Vector3.Min(low,p);high=Vector3.Max(high,p);}
            var size=high-low;float cell=Mathf.Max(.1f,Mathf.Max(size.x,Mathf.Max(size.y,size.z))/90);
            int w=(int)(size.x/cell)+1,h=(int)(size.y/cell)+1,d=(int)(size.z/cell)+1;var full=new bool[w*h*d];
            int At(Vector3 p){var q=(p-low)/cell;if(q.x<0||q.y<0||q.z<0)return -1;int x=(int)q.x,y=(int)q.y,z=(int)q.z;return x>=w||y>=h||z>=d?-1:(z*h+y)*w+x;}
            void Mark(ForgeOutput from){
                for(int i=0;i<from.indices.Count;i+=3){
                    if(from.colours[from.indices[i]].r/16==12)continue;
                    var a=from.positions[from.indices[i]];var b=from.positions[from.indices[i+1]]-a;var c=from.positions[from.indices[i+2]]-a;
                    int m=Mathf.Clamp((int)(b.magnitude/cell*1.3f)+1,1,60),n=Mathf.Clamp((int)(c.magnitude/cell*1.3f)+1,1,60);
                    for(int s=0;s<=m;s++)for(int t=0;t<=n;t++){float u=s/(float)m,v=t/(float)n;if(u+v>1.001f)break;int at=At(a+b*u+c*v);if(at>=0)full[at]=true;}
                }
            }
            Mark(this);if(also!=null&&also!=this)Mark(also);
            for(int i=0;i<positions.Count;i++){
                var n=normals[i];var t=Vector3.Cross(n,Mathf.Abs(n.y)<.9f?Vector3.up:Vector3.right).normalized;var b=Vector3.Cross(n,t);var from=positions[i]+n*(cell*1.65f);float hit=0;
                foreach(var r in rays){var ray=t*r.x+b*r.y+n*r.z;foreach(float far in reach){int at=At(from+ray*far);if(at>=0&&full[at]){hit+=1-far/2.3f*.6f;break;}}}
                var colour=colours[i];colour.g=(byte)(Mathf.Max(.2f,1-hit/rays.Length*1.1f)*255);colours[i]=colour;
            }
        }
    }
}
