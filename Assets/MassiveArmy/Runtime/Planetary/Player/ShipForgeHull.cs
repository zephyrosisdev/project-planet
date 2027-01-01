using System;
using System.Collections.Generic;
using UnityEngine;
using static MassiveArmy.Planetary.ForgeSlot;
namespace MassiveArmy.Planetary {
    /// <summary>Hull shapes and exterior equipment. Sizes and ids match ShipParts; the anchor cell is centred on
    /// the origin and longer parts grow towards +X, +Y and +Z.</summary>
    internal static class ShipForgeHull {
        const double H=1.5;
        internal static readonly string[] Shapes={"armour","slope","slope-long","prow","corner","corner-in","round","round-corner","dome","cylinder","taper","nose","canopy","bow-side","bow-crest","bow-shoulder","panorama","wing","fin","truss","container"};
        internal static readonly string[] Equipment={"thruster","lift","lift-heavy","gear","antenna","turret","sensor","shield","docking","radiator","solar","battery"};

        // ---------------------------------------------------------------- panelled bodies
        sealed class Style {public int paint=Paint;public double gap=.11,lift=.07;public Vector3? centre;public bool plainPlates;}
        static readonly Style plain=new Style();
        /// <summary>The cell face a polygon lies flat against, or null for sloped and curved skin.</summary>
        static string Socket(List<Vector3> ring){
            for(int axis=0;axis<3;axis++){
                float low=float.MaxValue,high=float.MinValue;foreach(var p in ring){low=Mathf.Min(low,p[axis]);high=Mathf.Max(high,p[axis]);}
                float off=(Mathf.Abs(low)-1.5f)/3;if(high-low<.01f&&Mathf.Abs(off-Mathf.Round(off))<.004f)return (low>0?"+":"-")+"xyz"[axis];
            }
            return null;
        }
        /// <summary>A dark body with a framed, layered panel on every face, so seams come free. Faces that lie
        /// against a neighbouring cell are kept apart and drawn only where the neighbour leaves them in view.</summary>
        static void Clad(ForgePart part,Vector3[] points,List<int[]> faces,Style style=null){
            style=style??plain;var middle=Vector3.zero;foreach(var p in points)middle+=p;middle/=points.Length;if(style.centre.HasValue)middle=style.centre.Value;
            for(int number=0;number<faces.Count;number++){
                var ring=new List<Vector3>();
                foreach(int i in faces[number])if(ring.Count==0||(points[i]-ring[ring.Count-1]).magnitude>.01f)ring.Add(points[i]);
                if(ring.Count>2&&(ring[0]-ring[ring.Count-1]).magnitude<.01f)ring.RemoveAt(ring.Count-1);if(ring.Count<3)continue;
                var c=Vector3.zero;foreach(var p in ring)c+=p;c/=ring.Count;var normal=Vector3.zero;double area=0;
                for(int i=0;i<ring.Count;i++){var x=Vector3.Cross(ring[i]-c,ring[(i+1)%ring.Count]-c);normal+=x;area+=x.magnitude*.5;}
                if(normal.magnitude<.05f)continue;normal.Normalize();if(Vector3.Dot(normal,c-middle)<0)normal=-normal;
                string socket=Socket(ring);var p0=socket==null?part.On():part.On(ForgeShow.Skin,socket);
                p0.Face(Paint2,normal,ring.ToArray());
                Vector3[] Shrink(double amount,double height){var o=new Vector3[ring.Count];for(int i=0;i<o.Length;i++){var d=c-ring[i];o[i]=ring[i]+d*Mathf.Min(.45f,(float)amount/Mathf.Max(.001f,d.magnitude))+normal*(float)height;}return o;}
                // One clean plate per face, eased at the rim, with a single engraved line and flush fasteners.
                double high=style.lift+.06,edge=style.gap*.3;
                Vector3[] outer=Shrink(edge,.005),lip=Shrink(edge+.05,high);p0.Loft(new[]{outer,lip},style.paint,0,false,false,normal);
                if(!part.close||area<.9){p0.Face(style.paint,normal,lip);continue;}
                Vector3[] rim=Shrink(edge+.2,high),inner=Shrink(edge+.24,high);p0.Loft(new[]{lip,rim},style.paint,0,false,false,normal);
                p0.Loft(new[]{rim,Shrink(edge+.21,high-.03),inner},Paint2,0,false,false,normal);p0.Face(style.paint,normal,inner);
                for(int i=0;i<ring.Count&&ring.Count<9;i++){
                    Vector3 a=Vector3.Lerp(lip[i],rim[i],.5f),b=Vector3.Lerp(lip[(i+1)%ring.Count],rim[(i+1)%ring.Count],.5f);float length=(b-a).magnitude;if(length<1.2f)continue;
                    int count=Mathf.Clamp((int)(length/1.8f),1,3);for(int k=0;k<count;k++){var at=Vector3.Lerp(a,b,(k+.5f)/count);p0.Tube(at-normal*.01f,at+normal*.008f,.022,.02,Metal,6);}
                }
                if(area>4.5&&!style.plainPlates)Layer(p0,Shrink(edge+.32,0),normal,high,style.paint,number);
            }
        }
        /// <summary>A second tier of plating on a large panel, and a service trench on the largest.</summary>
        static void Layer(ForgeSheet p,Vector3[] ring,Vector3 normal,double lift,int paint,int number){
            var c=Vector3.zero;foreach(var q in ring)c+=q;c/=ring.Length;double area=0;for(int i=0;i<ring.Length;i++)area+=Vector3.Cross(ring[i]-c,ring[(i+1)%ring.Length]-c).magnitude*.5;
            if(area<1.3||ring.Length!=4)return;
            if((ring[1]-ring[0]).magnitude+(ring[2]-ring[3]).magnitude<(ring[2]-ring[1]).magnitude+(ring[3]-ring[0]).magnitude)ring=new[]{ring[1],ring[2],ring[3],ring[0]};
            Vector3 At(double s,double t)=>Vector3.Lerp(Vector3.Lerp(ring[0],ring[1],(float)s),Vector3.Lerp(ring[3],ring[2],(float)s),(float)t);
            void Patch(double s0,double s1,double t0,double t1,double low,double high,int slot){
                var corners=new[]{At(s0,t0),At(s1,t0),At(s1,t1),At(s0,t1)};var mid=(corners[0]+corners[1]+corners[2]+corners[3])*.25f;
                p.Loft(new[]{Array.ConvertAll(corners,q=>q+normal*(float)low),Array.ConvertAll(corners,q=>q+(mid-q).normalized*.035f+normal*(float)high)},slot,0,false,true,normal);
            }
            bool flip=number%2!=0;double F(double v)=>flip?1-v:v;
            // One armour doubler, and on alternate plates a sunk service run along the edge.
            Patch(F(.04),F(.62),.1,.58,lift,lift+.035,paint);if(number%2!=0)return;
            Patch(.05,.95,.72,.86,lift,lift+.006,Armour);foreach(var (t,slot,radius) in new[]{(.755,Metal,.034),(.82,Radiator,.022)})p.Tube(At(.07,t)+normal*(float)(lift+.03),At(.93,t)+normal*(float)(lift+.03),radius,radius,slot,6,false);
            foreach(double v in new[]{.2,.74})Patch(F(v),F(v)+(flip?-.08:.08),.73,.85,lift+.006,lift+.07,Paint2);
        }
        static List<int[]> Tube(int n,int rows,bool start,bool end){
            var faces=new List<int[]>();for(int r=0;r<rows;r++)for(int i=0;i<n;i++)faces.Add(new[]{r*n+i,r*n+(i+1)%n,(r+1)*n+(i+1)%n,(r+1)*n+i});
            foreach(int row in new[]{start?0:-1,end?rows:-1})if(row>=0){var cap=new int[n];for(int i=0;i<n;i++)cap[i]=row*n+i;faces.Add(cap);}return faces;
        }
        static void Prism(ForgePart part,(double z,double y)[] outline,double x0,double x1,Style style=null){
            int n=outline.Length;var points=new Vector3[n*2];for(int i=0;i<n;i++){points[i]=V(x0,outline[i].y,outline[i].z);points[n+i]=V(x1,outline[i].y,outline[i].z);}
            Clad(part,points,Tube(n,1,true,true),style);
        }
        static void Lofted(ForgePart part,Vector3[][] rings,Style style=null){
            int n=rings[0].Length;var points=new List<Vector3>();foreach(var ring in rings)points.AddRange(ring);Clad(part,points.ToArray(),Tube(n,rings.Length-1,true,true),style);
        }
        static Vector3[] Circle(double z,double radius,int sides=12,double cx=0,double cy=0,double squash=1,bool close=false){
            var ring=new Vector3[sides+(close?1:0)];for(int i=0;i<ring.Length;i++){double a=Math.PI*2*(i%sides+.5)/sides;ring[i]=V(cx+Math.Cos(a)*radius,cy+Math.Sin(a)*radius*squash,z);}return ring;
        }
        static int[] Span(int from,int count){var all=new int[count];for(int i=0;i<count;i++)all[i]=from+i;return all;}

        /// <summary>Curved hull as a few large moulded plates over a dark body. rows and cols are the grid
        /// lines where one plate ends and the next begins.</summary>
        static void Shell(ForgeSheet p,Vector3[][] grid,Vector3 centre,int[] rows,int[] cols,Func<int,int,int> paint=null,double gap=.05,double lift=.06){
            int height=grid.Length,width=grid[0].Length;
            Vector3 Normal(int r,int c){
                var along=grid[Mathf.Min(r+1,height-1)][c]-grid[Mathf.Max(r-1,0)][c];var across=grid[r][Mathf.Min(c+1,width-1)]-grid[r][Mathf.Max(c-1,0)];
                if((grid[r][0]-grid[r][width-1]).magnitude<.001f&&(c==0||c==width-1))across=grid[r][1]-grid[r][width-2];
                var n=Vector3.Cross(across,along);var o=grid[r][c]-centre;if(n.magnitude<1e-4f)return o.normalized;n.Normalize();return Vector3.Dot(n,o)>=0?n:-n;
            }
            var body=new List<Vector3>();foreach(var row in grid)body.AddRange(row);var quads=new List<int[]>();
            for(int r=0;r+1<height;r++)for(int c=0;c+1<width;c++)quads.Add(new[]{r*width+c,r*width+c+1,(r+1)*width+c+1,(r+1)*width+c});
            p.Body(Armour,centre,body.ToArray(),quads.ToArray());
            for(int i=0;i+1<rows.Length;i++)for(int j=0;j+1<cols.Length;j++){
                int r0=rows[i],r1=rows[i+1],c0=cols[j],c1=cols[j+1],w=c1-c0+1,slot=paint?.Invoke(i,j)??Paint;
                Vector3 Point(int r,int c,double inset,double up){
                    var q=grid[r][c];void Pull(bool on,int tr,int tc){if(!on)return;var d=grid[tr][tc]-grid[r][c];if(d.magnitude>1e-4f)q+=d.normalized*Mathf.Min(d.magnitude*.45f,(float)inset);}
                    Pull(r==r0,r0+1,c);Pull(r==r1,r1-1,c);Pull(c==c0,r,c0+1);Pull(c==c1,r,c1-1);return q+Normal(r,c)*(float)up;
                }
                var top=new List<Vector3>();for(int r=r0;r<=r1;r++)for(int c=c0;c<=c1;c++)top.Add(Point(r,c,gap*.5+.06,lift));
                var plates=new List<int[]>();for(int a=0;a<r1-r0;a++)for(int b=0;b<w-1;b++)plates.Add(new[]{a*w+b,a*w+b+1,(a+1)*w+b+1,(a+1)*w+b});
                p.Body(slot,centre,top.ToArray(),plates.ToArray());
                var border=new List<(int r,int c)>();for(int c=c0;c<c1;c++)border.Add((r0,c));for(int r=r0;r<r1;r++)border.Add((r,c1));for(int c=c1;c>c0;c--)border.Add((r1,c));for(int r=r1;r>r0;r--)border.Add((r,c0));
                int n=border.Count;var skirt=new Vector3[n*2];var mid=Vector3.zero;for(int k=0;k<n;k++){skirt[k]=Point(border[k].r,border[k].c,gap*.5,.004);skirt[n+k]=Point(border[k].r,border[k].c,gap*.5+.06,lift);mid+=skirt[k]/n;}
                p.Body(Paint2,mid,skirt,Tube(n,1,false,false).ToArray());
                if(!p.Close)continue;
                // Fasteners march along the long edges of each moulding.
                for(int k=1;k<n;k+=3){var (r,c)=border[k];var up=Normal(r,c);var at=Point(r,c,gap*.5+.15,lift);p.Tube(at-up*.01f,at+up*.012f,.024,.019,Metal,6);}
            }
        }

        // ---------------------------------------------------------------- shapes
        internal static void Shape(ForgePart part,string name){
            var p=part.On();bool close=part.close;
            switch(name){
                case "armour":Prism(part,new[]{(-H,-H),(H,-H),(H,H),(-H,H)},-H,H,new Style{paint=Paint2});break;
                case "slope":
                    Prism(part,new[]{(-H,-H),(H,-H),(H,-H+.28),(-H+.28,H),(-H,H)},-H,H,new Style{plainPlates=true});
                    // One dark line runs the length of a sloped flank, whatever it is assembled from.
                    if(close){ForgeKit.Stripe(p,V(-H,.66,-.2),V(H,.66,-.2),.2,Armour);foreach(int s in Sides)ForgeKit.Stripe(p,V(s*1.05,1.16,-.82),V(s*1.05,.8,-.46),.12);}break;
                case "slope-long":
                    Prism(part,new[]{(-H,-H),(3*H,-H),(3*H,-H+.28),(H,.1),(-H+.2,H),(-H,H)},-H,H);
                    if(close){ForgeKit.Stripe(p,V(-.9,1.12,-.6),V(-.9,-.72,3.3),.1);ForgeKit.Vents(p,.55,.92,-.2,.9,.07,.9,5);}break;
                case "prow":{
                    // Half a chisel: with its reflection below, four long facets run out to one hard edge.
                    Vector3[] R(double z,double grow)=>new[]{V(-1.5+.2*(z+H)-grow,-H,z),V(1.5-.2*(z+H)+grow,-H,z),V(1.5-.2*(z+H)+grow,H-.44*(z+H)+grow,z),V(-1.5+.2*(z+H)-grow,H-.44*(z+H)+grow,z)};
                    Lofted(part,new[]{R(-H,0),R(1.2,0),R(4.3,0)},new Style{plainPlates=true});
                    p.Loft(new[]{R(3.55,.02),R(3.6,.06),R(4.3,.05),R(4.46,-.06)},Armour,.02,false,true);
                    p.Loft(new[]{R(-1.05,.01),R(-1.0,.05),R(-.62,.05),R(-.57,.01)},Paint2,0,false,false);
                    if(close)foreach(int s in Sides){ForgeKit.Stripe(p,V(s*.62,.86,.0),V(s*.3,-.46,3.0),.09,Armour);p.Tube(s*1.04,-.75,1.35,s*.62,-.95,3.3,.035,.035,Lamp,6);p.Box(s*.86,-.55,1.9,.12,.16,.6,Armour,.02);}break;}
                case "corner":{
                    Vector3 a=V(-H,-H,-H),b=V(H,-H,-H),c=V(-H,-H,H),d=V(-H,H,-H);Clad(part,new[]{a,b,c,d},new List<int[]>{new[]{0,1,2},new[]{0,1,3},new[]{0,2,3},new[]{1,2,3}});
                    var up=Vector3.one.normalized;var middle=(b+c+d)/3;Vector3 In(Vector3 q)=>middle+(q-middle)*.5f+up*.1f;p.Loft(new[]{new[]{In(b)-up*.09f,In(c)-up*.09f,In(d)-up*.09f},new[]{In(b),In(c),In(d)}},Paint2,0,false,true,up);
                    ForgeKit.Stripe(p,In(b),In(c),.08);ForgeKit.Stripe(p,In(c),In(d),.08);ForgeKit.Stripe(p,In(d),In(b),.08);break;}
                case "corner-in":
                    Clad(part,new[]{V(-H,-H,-H),V(H,-H,-H),V(H,-H,H),V(-H,-H,H),V(-H,H,-H),V(H,H,-H),V(-H,H,H)},
                        new List<int[]>{new[]{0,1,2,3},new[]{0,1,5,4},new[]{0,3,6,4},new[]{4,5,6},new[]{5,1,2},new[]{3,2,6},new[]{5,2,6}},new Style{centre=V(-.5,-.5,-.5)});break;
                case "round":Round(part,p,close);break;
                case "round-corner":RoundCorner(part,p,close);break;
                case "dome":{
                    int sides=close?24:10,levels=close?9:3;var grid=new Vector3[levels+1][];
                    for(int i=0;i<=levels;i++){double t=Math.PI*.5*i/levels,k=Math.Cos(t)*1.5+.001,y=-H+Math.Sin(t)*1.7;grid[i]=Array.ConvertAll(Circle(0,k,sides,close:true),q=>V(q.x,y,q.y));}
                    Shell(p,grid,V(0,-H,0),close?new[]{0,2,7,9}:new[]{0,levels},close?new[]{0,6,12,18,24}:new[]{0,5,10},(i,j)=>close&&i==0?Paint2:Paint);
                    p.Tube(0,.15,0,0,.34,0,.34,.2,Metal);p.Tube(0,.34,0,0,.42,0,.16,.16,Lamp);break;}
                case "cylinder":{
                    int sides=close?24:12,q=sides/4;double[] at={-H,-1.15,-.3,.3,1.15,H};
                    Shell(p,Array.ConvertAll(at,z=>Circle(z,1.5,sides,close:true)),Vector3.zero,close?new[]{0,1,2,3,4,5}:new[]{0,5},new[]{0,q,q*2,q*3,q*4},(i,j)=>!close?Paint:i==0||i==4?Paint2:i==2?Accent:Paint);
                    foreach(int s in Sides){var cap=part.On(ForgeShow.Skin,s>0?"+z":"-z");cap.Face(Armour,Vector3.forward*s,Circle(s*H,1.5,sides));ForgeKit.Hoop(cap,0,0,1.1,.07,s*1.5,Metal);cap.Tube(0,0,s*1.46,0,0,s*1.55,.5,.42,Paint2);}break;}
                case "taper":
                    Lofted(part,new[]{Circle(-H,1.62,8),Circle(0,1.5,8),Circle(2.2,1.15,8),Circle(3*H,.82,8)});p.Tube(0,0,4.4,0,0,4.56,.68,.58,Metal,8);
                    if(close)foreach(int s in Sides)ForgeKit.Stripe(p,V(s*1.44,0,-1.2),V(s*.86,0,4.1),.14);break;
                case "nose":{
                    int sides=close?24:8,half=sides/8;var at=new[]{(-H,1.6,1.0),(-1.0,1.58,.98),(.2,1.52,.94),(1.1,1.38,.9),(2.0,1.18,.84),(2.8,.94,.78),(3.5,.7,.72),(4.5,.16,.6)};
                    Shell(p,Array.ConvertAll(at,q=>Circle(q.Item1,q.Item2,sides,0,0,q.Item3,true)),V(0,0,.5),new[]{0,2,5,7},close?new[]{0,half,half*3,half*5,half*7,sides}:new[]{0,4,8},(i,j)=>close&&(i==0&&j==1||i==1&&(j==0||j==4))?Paint2:Paint);
                    part.On(ForgeShow.Skin,"-z").Face(Armour,Vector3.back,Circle(-H,1.6,sides));p.Tube(0,0,4.4,0,0,5.2,.06,.01,Metal,6);
                    if(close)foreach(int x in Sides){p.Tube(x*1.56,-.1,-1.2,x,-.08,2.7,.05,.05,Lamp,6);p.Box(x*1.45,.36,.5,.14,.22,.8,Armour,.02);}break;}
                case "bow-side":BowSide(part,p,close);break;
                case "bow-crest":{
                    var at=new[]{(-H,1.5,1.5,.9),(1.5,1.45,1.22,.55),(4.5,1.38,.1,-.7),(7.55,1.3,-1.22,-1.56)};
                    Lofted(part,Array.ConvertAll(at,q=>{var (z,half,top,shoulder)=q;double s=Math.Max(shoulder,-1.48);return new[]{V(-half,-H,z),V(half,-H,z),V(half,s,z),V(half*.55,top,z),V(-half*.55,top,z),V(-half,s,z)};}),new Style{centre=V(0,-1.1,2)});
                    for(int i=0;i<3;i++)foreach(int s in Sides)ForgeKit.Stripe(p,V(s*.34,at[i].Item3+.09,at[i].Item1),V(s*.34,at[i+1].Item3+.09,at[i+1].Item1),.09);p.Box(0,-1.16,7.58,1.5,.07,.08,Warm);break;}
                case "bow-shoulder":{
                    int steps=close?6:3;var at=new[]{(-H,1.0,1.0),(0,.97,.9),(1.5,.92,.76),(4.0,.8,.48),(7.5,.55,.1)};
                    var grid=Array.ConvertAll(at,q=>{var row=new Vector3[steps+1];for(int i=0;i<=steps;i++){double a=Math.PI*.5*i/steps;row[i]=V(-H+Math.Sin(a)*3*q.Item2,-H+Math.Cos(a)*3*q.Item3,q.Item1);}return row;});
                    Shell(p,grid,V(-H,-H,2.5),new[]{0,2,4},new[]{0,steps/2,steps},(i,j)=>close&&i==1&&j==1?Paint2:Paint);
                    var end=new List<Vector3>{V(-H,-H,-H)};end.AddRange(grid[0]);part.On(ForgeShow.Skin,"-z").Face(Armour,Vector3.back,end.ToArray());break;}
                case "panorama":Panorama(part,p);break;
                case "canopy":Canopy(part,p);break;
                case "wing":Wing(part,p,close);break;
                case "fin":
                    Clad(part,new[]{V(-.35,-H,-1.4),V(.35,-H,-1.4),V(.12,-H,4.2),V(-.12,-H,4.2),V(-.14,4.4,-1.5),V(.14,4.4,-1.5),V(.05,4.4,.4),V(-.05,4.4,.4)},
                        new List<int[]>{new[]{0,1,2,3},new[]{4,5,6,7},new[]{0,1,5,4},new[]{1,2,6,5},new[]{2,3,7,6},new[]{3,0,4,7}},new Style{gap=.14});
                    // The root spreads into the hull it stands on.
                    {Vector3[] Root(double y,double w,double k)=>new[]{V(-w,y,-1.46),V(w,y,-1.46),V(w,y,2.6*k),V(w*.3,y,4.35*k),V(-w*.3,y,4.35*k),V(-w,y,2.6*k)};p.Loft(new[]{Root(-1.5,1.1,1),Root(-1.36,.78,1),Root(-1.05,.5,.99),Root(-.55,.36,.95)},Paint2,.03);}
                    ForgeKit.Stripe(p,V(0,3.9,-1.5),V(0,3.9,.7),.34);p.Box(0,4.45,-.8,.16,.12,.8,Lamp);
                    if(close)foreach(double y in new[]{-.6,1.2,2.9}){p.Box(0,y,-1.42,.34-.03*y,.3,.16,Armour,.03);foreach(int s in Sides)p.Tube(s*.12,y,-1.46,s*.12,y,-1.62,.03,.012,Metal,6);}break;
                case "truss":{
                    const double e=1.34;
                    foreach(int a in Sides)foreach(int b in Sides){
                        int n=close?10:4;p.Tube(a*e,b*e,-1.5,a*e,b*e,1.5,.115,.115,Paint2,n);p.Tube(-1.5,a*e,b*e,1.5,a*e,b*e,.1,.1,Paint2,n);p.Tube(a*e,-1.5,b*e,a*e,1.5,b*e,.1,.1,Paint2,n);
                        if(close)foreach(int c in Sides){p.Tube(a*e,b*e,c*1.08,a*e,b*e,c*1.5,.2,.2,Armour,10);p.Tube(c*1.08,a*e,b*e,c*1.2,a*e,b*e,.17,.17,Metal,10);p.Tube(a*e,c*1.08,b*e,a*e,c*1.2,b*e,.17,.17,Metal,10);}
                    }
                    if(close)foreach(int s in Sides){p.Tube(s*e,-e,-e,s*e,e,e,.065,.065,Metal,8,false);p.Tube(-e,-e,s*e,e,e,s*e,.065,.065,Metal,8,false);p.Tube(-e,s*e,e,e,s*e,-e,.065,.065,Metal,8,false);
                    }
                    // What the frame carries: a strapped pressure tank with its valve gear.
                    int round=close?28:10;Vector3[] Hoop(double z,double r){var q=new Vector3[round];for(int i=0;i<round;i++){double a=Math.PI*2*i/round;q[i]=V(Math.Cos(a)*r,Math.Sin(a)*r,z);}return q;}
                    p.Loft(new[]{Hoop(-1.3,.3),Hoop(-1.22,.62),Hoop(-1.02,.86),Hoop(-.76,.98),Hoop(.76,.98),Hoop(1.02,.86),Hoop(1.22,.62),Hoop(1.3,.3)},Paint,0);
                    if(close){foreach(double z in new[]{-.62,.62}){p.Loft(new[]{Hoop(z-.07,.985),Hoop(z-.07,1.03),Hoop(z+.07,1.03),Hoop(z+.07,.985)},Armour,0,false,false);foreach(int a in Sides)foreach(int b in Sides)p.Tube(a*.72,b*.72,z,a*1.28,b*1.28,z,.05,.05,Metal,8);}
                        p.Loft(new[]{Hoop(-.1,.984),Hoop(-.1,.995),Hoop(.1,.995),Hoop(.1,.984)},Accent,0,false,false);
                        foreach(int s in Sides){p.Tube(0,0,s*1.28,0,0,s*1.42,.13,.11,Metal,12);ForgeKit.Pipe(p,V(.1,.98,s*.3),V(1.3,1.2,s*.3),.035,Radiator,0);}}
                    break;}
                case "container":
                    {Vector3[] R(double z,double h,double c)=>ForgeSheet.Octagon(0,0,h,h,c,z);
                    Lofted(part,new[]{R(-1.36,.98,.44),R(-.98,1.28,.58),R(3.98,1.28,.58),R(4.36,.98,.44)},new Style{plainPlates=true,paint=Paint2});
                    foreach(double z in new[]{-.62,1.5,3.62})p.Loft(new[]{R(z-.16,1.36,.61),R(z-.13,1.49,.66),R(z+.13,1.49,.66),R(z+.16,1.36,.61)},z==1.5?Paint:Accent,0,false,false);
                    foreach(int s in Sides)foreach(int t in Sides){p.Box(s*1.36,t*.72,-.62,.24,.24,.4,Armour,.04);p.Box(s*1.36,t*.72,3.62,.24,.24,.4,Armour,.04);}
                    if(close)foreach(int s in Sides){for(int i=0;i<8;i++){double z=-.25+i*.44+(i>3?.42:0);p.Box(s*1.43,0,z,.1,1.2,.14,Paint,.02);p.Box(0,s*1.43,z,1.2,.1,.14,Paint,.02);}
                        foreach(int t in Sides)ForgeKit.Pipe(p,V(s*1.12,t*1.12,-.6),V(s*1.12,t*1.12,3.6),.05,t>0?Metal:Radiator,3);
                        p.Tube(s*.4,-.75,4.47,s*.4,.75,4.47,.035,.035,Metal,8);foreach(int t in Sides)p.Box(s*.4,t*.5,4.46,.16,.12,.12,Armour);}}break;
            }
        }
        static void Round(ForgePart part,ForgeSheet p,bool close){
            int steps=close?12:4;var arc=new (double z,double y)[steps+1];for(int i=0;i<=steps;i++){double a=Math.PI*.5*i/steps;arc[i]=(-H+Math.Sin(a)*3,-H+Math.Cos(a)*3);}
            double[] xs={-H,-.95,.95,H};Shell(p,Array.ConvertAll(arc,q=>Array.ConvertAll(xs,x=>V(x,q.y,q.z))),V(0,-H,-H),close?new[]{0,7,12}:new[]{0,steps},new[]{0,3},null,.05);
            var mark=arc[steps*5/12];ForgeKit.Stripe(p,V(-H,mark.y+.1,mark.z+.1),V(H,mark.y+.1,mark.z+.1),.2,Accent);
            int n=steps+2;var points=new Vector3[n*2];for(int e=0;e<2;e++){double x=e==0?-H:H;points[e*n]=V(x,-H,-H);for(int i=0;i<=steps;i++)points[e*n+1+i]=V(x,arc[steps-i].y,arc[steps-i].z);}
            Clad(part,points,new List<int[]>{Span(0,n),Span(n,n),new[]{0,n,2*n-1,n-1},new[]{0,1,n+1,n}},new Style{gap=.08,centre=V(0,-.4,-.4)});
            if(close)foreach(int s in Sides)p.Tube(s*1.2,arc[2].y+.11,arc[2].z+.11,s*1.2,arc[4].y+.11,arc[4].z+.11,.045,.045,Metal,6);
        }
        static void RoundCorner(ForgePart part,ForgeSheet p,bool close){
            int steps=close?8:3,row=steps+1;Vector3 At(int i,int j){double lon=Math.PI*.5*i/steps,lat=Math.PI*.5*j/steps;return V(-H+Math.Cos(lat)*Math.Sin(lon)*3,-H+Math.Sin(lat)*3,-H+Math.Cos(lat)*Math.Cos(lon)*3);}
            var grid=new Vector3[row][];var points=new List<Vector3>();for(int j=0;j<row;j++){grid[j]=new Vector3[row];for(int i=0;i<row;i++){grid[j][i]=At(i,j);points.Add(At(i,j));}}
            Shell(p,grid,V(-H,-H,-H),close?new[]{0,3,6,8}:new[]{0,steps},close?new[]{0,4,8}:new[]{0,steps},(i,j)=>close&&i==2?Paint2:Paint);
            points.Add(V(-H,-H,-H));int o=points.Count-1;int[] low=new int[row+1],port=new int[row+1],aft=new int[row+1];low[0]=port[0]=aft[0]=o;for(int i=0;i<row;i++){low[i+1]=i;port[i+1]=i*row;aft[i+1]=i*row+steps;}
            Clad(part,points.ToArray(),new List<int[]>{low,port,aft},new Style{gap=.08,centre=V(-.4,-.4,-.4)});
        }
        /// <summary>One tapering chine along the cockpit and glazed nose. Ahead of the cockpit it stays below the sill.</summary>
        static void BowSide(ForgePart part,ForgeSheet p,bool close){
            var at=new[]{new[]{-H,-1.5,1.5,1.5,.55,-1.5},new[]{1.5,-1.5,.95,.12,-.42,-1.48},new[]{4.2,-1.62,-.3,-.42,-.62,-1.38},new[]{6.4,-2.1,-1.35,-.5,-.74,-1.12},new[]{7.7,-2.62,-2.22,-.56,-.7,-.88}};
            Lofted(part,Array.ConvertAll(at,q=>{double z=q[0],inner=q[1],outer=q[2],top=q[3],chine=q[4],bottom=q[5],w=outer-inner;return new[]{V(inner,bottom,z),V(inner+w*.66,bottom,z),V(outer,chine,z),V(inner+w*.7,top,z),V(inner,top,z)};}),new Style{centre=V(-1.3,-.6,2)});
            for(int i=0;i<4;i++)ForgeKit.Stripe(p,V(at[i][2]+.03,at[i][4],at[i][0]),V(at[i+1][2]+.03,at[i+1][4],at[i+1][0]),.13);p.Box(-2.42,-.72,7.66,.22,.1,.14,Lamp);
            if(close){p.Box(.3,.9,-.3,.9,.2,1.3,Armour,.04);ForgeKit.Vents(p,.3,1.02,-.3,.7,.07,1,5);p.Tube(.9,-.95,-1.1,-.55,-1.05,3.4,.09,.09,Metal,8);}
        }
        /// <summary>One wraparound windscreen across a three-wide flight deck. The anchor is the port cell, so the
        /// ship's middle is at x = 3. The sill drops away quickly so the crew can see down past the nose.</summary>
        static void Panorama(ForgePart part,ForgeSheet p){
            var st=new[]{(z:-H,w:4.5,top:1.5,sill:-.45,low:-1.5),(z:0.0,w:4.3,top:1.5,sill:-.6,low:-1.55),(z:.75,w:4.0,top:1.36,sill:-.76,low:-1.55),(z:3.0,w:2.45,top:-.9,sill:-1.08,low:-1.52),(z:4.3,w:1.3,top:-1.05,sill:-1.22,low:-1.46),(z:5.3,w:.45,top:-1.2,sill:-1.3,low:-1.42)};
            var hoops=Array.ConvertAll(st,s=>{double c=Math.Max(s.sill-.38,s.low+.05);return new[]{V(3-s.w,s.sill,s.z),V(3-s.w*.95,c,s.z),V(3-s.w*.62,s.low,s.z),V(3+s.w*.62,s.low,s.z),V(3+s.w*.95,c,s.z),V(3+s.w,s.sill,s.z)};});
            var points=new List<Vector3>();foreach(var h in hoops)points.AddRange(h);var faces=new List<int[]>();
            for(int r=0;r<5;r++)for(int i=0;i<5;i++)faces.Add(new[]{r*6+i,r*6+i+1,(r+1)*6+i+1,(r+1)*6+i});faces.Add(Span(30,6));Clad(part,points.ToArray(),faces,new Style{centre=V(3,-1.3,1)});
            for(int r=0;r<5;r++)p.Sheet(Armour,hoops[r][0],hoops[r+1][0],hoops[r+1][5],hoops[r][5]);
            var rings=new Vector3[4][];for(int r=0;r<4;r++){rings[r]=new Vector3[6];for(int i=0;i<6;i++){double c=Math.Cos(Math.PI*i/5),s=Math.Max(0,Math.Sin(Math.PI*i/5));rings[r][i]=V(3+st[r].w*Math.Sign(c)*Math.Pow(Math.Abs(c),.6),st[r].sill+(st[r].top-st[r].sill)*Math.Pow(s,.6),st[r].z);}}
            for(int r=0;r<3;r++)for(int i=0;i<5;i++){var o=(rings[r][i]+rings[r+1][i+1])*.5f-V(3,-1.6,(st[r].z+st[r+1].z)*.5);p.Face(Glass,o,rings[r][i],rings[r][i+1],rings[r+1][i+1],rings[r+1][i]);
                // The same one-way skin as the canopy: dark from outside, not drawn from the seats.
                Vector3 Under(Vector3 q)=>q-o.normalized*.025f;p.Face(DarkGlass,o,Under(rings[r][i]),Under(rings[r][i+1]),Under(rings[r+1][i+1]),Under(rings[r+1][i]));}
            // A framing member stands proud of the glass: its depth reads outside, not from the seats.
            void Bar(Vector3 a,Vector3 b,double width,double depth,int slot=Paint){
                var along=(b-a).normalized;var o=(a+b)*.5f-V(3,-1.6,(a.z+b.z)*.5);o=(o-along*Vector3.Dot(o,along)).normalized;var side=Vector3.Cross(along,o);float w=(float)width,d=(float)depth;
                Vector3[] Ring(Vector3 q)=>new[]{q+side*w*.5f-o*.02f,q+side*w*.34f+o*d,q-side*w*.34f+o*d,q-side*w*.5f-o*.02f};p.Loft(new[]{Ring(a-along*.04f),Ring(b+along*.04f)},slot,.015);
            }
            for(int i=0;i<5;i++){
                Vector3 a=rings[0][i],b=rings[0][i+1];Bar(a,b,.46,.24);Bar(rings[2][i],rings[2][i+1],.15,.17);Bar(rings[3][i],rings[3][i+1],.4,.2);
                foreach(var (lift,reach,slot) in new[]{(.16,.7,Paint),(.27,.34,Paint2)}){
                    var brow=new[]{a+V(0,lift,-.06),b+V(0,lift,-.06),b+V(0,lift,reach),a+V(0,lift,reach)};p.Loft(new[]{Array.ConvertAll(brow,q=>q+V(0,-.09,0)),brow},slot,.02);
                }
            }
            foreach(var (i,width,depth) in new[]{(0,.42,.22),(1,.13,.17),(2,.11,.15),(3,.11,.15),(4,.13,.17),(5,.42,.22)})for(int r=0;r<3;r++){
                Bar(rings[r][i],rings[r+1][i],width,depth);if(i!=0&&i!=5)continue;var lift=V(0,depth-.03,0);
                Bar(Vector3.Lerp(rings[r][i],rings[r+1][i],.12f)+lift,Vector3.Lerp(rings[r][i],rings[r+1][i],.88f)+lift,.1,.06,r==0?Accent:Metal);
            }
            for(int r=1;r<3;r++)for(int i=1;i<5;i++){var q=rings[r][i];p.Box(q.x,q.y+.13,q.z,.24,.1,.24,Paint2,.03);if(p.Close)foreach(int s in Sides)foreach(int t in Sides)p.Tube(q.x+s*.07,q.y+.17,q.z+t*.07,q.x+s*.07,q.y+.2,q.z+t*.07,.02,.016,Metal,6);}
            // Armoured cheeks along both sides, wholly under the sill.
            foreach(int side in Sides)for(int n=0;n<4;n++){
                var a=st[n];var b=st[n+1];
                Vector3[] Cheek((double z,double w,double top,double sill,double low) s,double t){double low=Math.Max(s.sill-.62,s.low);return new[]{V(3+side*(s.w-.05),s.sill-.03,s.z+t),V(3+side*(s.w+.34),s.sill-.12,s.z+t),V(3+side*(s.w+.34),low+.14,s.z+t),V(3+side*(s.w-.08),low,s.z+t)};}
                p.Loft(new[]{Cheek(a,.05),Cheek(b,-.05)},n%2==0?Paint:Paint2,.04);p.Box(3+side*((a.w+b.w)*.5+.35),(a.sill+b.sill)*.5-.28,(a.z+b.z)*.5,.05,.14,.7,Armour);
            }
            var humps=new List<Vector3>();for(int r=3;r<6;r++){var s=st[r];humps.Add(V(3-s.w,s.sill,s.z));humps.Add(V(3-s.w*.55,s.top,s.z));humps.Add(V(3+s.w*.55,s.top,s.z));humps.Add(V(3+s.w,s.sill,s.z));}
            var prow=new List<int[]>();for(int r=0;r<2;r++)for(int i=0;i<3;i++)prow.Add(new[]{r*4+i,r*4+i+1,(r+1)*4+i+1,(r+1)*4+i});Clad(part,humps.ToArray(),prow,new Style{centre=V(3,-2,4)});
            ForgeKit.Stripe(p,V(3,-.8,3.1),V(3,-1.08,5),.2,Armour);
            for(int r=0;r<5;r++)foreach(int s in Sides)ForgeKit.Stripe(p,V(3+s*(st[r].w*.95+.05),Math.Max(st[r].sill-.38,st[r].low+.05),st[r].z),V(3+s*(st[r+1].w*.95+.05),Math.Max(st[r+1].sill-.38,st[r+1].low+.05),st[r+1].z),.07,Accent);
            p.Box(3,-1.36,5.34,.7,.1,.1,Lamp);p.Box(3,-.47,-1.55,8.9,.08,.1,Metal);
            foreach(double x in new[]{-4.4,-3,-1.5,1.5,3,4.4})p.Box(3+x,-.98,-1.54,.1,.95,.07,Ivory);foreach(double x in new[]{-3.7,-2.25,2.25,3.7})for(int i=0;i<4;i++)p.Box(3+x,-.78-i*.11,-1.53,.9,.045,.04,Metal);
            p.Sheet(Armour,V(-H,-H,-H),V(6+H,-H,-H),V(6+H,-.45,-H),V(-H,-.45,-H));
            for(int i=0;i<5;i++){Vector3 a=rings[0][i],b=rings[0][i+1];p.Sheet(Armour,a,b,V(b.x,1.5,b.z),V(a.x,1.5,a.z));}
        }
        static void Canopy(ForgePart part,ForgeSheet p){
            var keel=new[]{(-1.5,0.0),(-1.2,-1.1),(-.5,-1.5),(.5,-1.5),(1.2,-1.1),(1.5,0.0)};Vector3[] Lower(double z,double k,double top)=>Array.ConvertAll(keel,q=>V(q.Item1*k,q.Item2<0?q.Item2*k:top,z));
            Lofted(part,new[]{Lower(-H,1,-.42),Lower(1.2,.92,-.5),Lower(3.4,.6,-.55),Lower(4.5,.2,-.5)});
            Vector3[] Arch(double z,double w,double h,double low){var ring=new Vector3[7];for(int i=0;i<7;i++)ring[i]=V(Math.Cos(Math.PI*i/6)*w,low+Math.Sin(Math.PI*i/6)*h,z);return ring;}
            var rings=new[]{Arch(-H,1.4,1.8,-.42),Arch(0,1.32,1.72,-.46),Arch(1.8,1,1.3,-.52),Arch(3.6,.42,.5,-.55)};
            for(int r=0;r<3;r++)for(int i=0;i<6;i++)p.Face(Glass,(rings[r][i]+rings[r+1][i+1])*.5f-V(0,-.6,0)-Vector3.forward*rings[r][i].z,rings[r][i],rings[r][i+1],rings[r+1][i+1],rings[r+1][i]);
            // One-way glass: a dark skin just under the panes that only faces out, so the pilot never sees it.
            Vector3 Under(Vector3 q)=>new Vector3(q.x*.985f,q.y-.02f,q.z);
            for(int r=0;r<3;r++)for(int i=0;i<6;i++)p.Face(DarkGlass,(rings[r][i]+rings[r+1][i+1])*.5f-V(0,-.6,0)-Vector3.forward*rings[r][i].z,Under(rings[r][i]),Under(rings[r][i+1]),Under(rings[r+1][i+1]),Under(rings[r+1][i]));
            for(int r=0;r<4;r++)for(int i=0;i<6;i++)ForgeKit.Stripe(p,rings[r][i],rings[r][i+1],r==0||r==3?.17:.13,Paint2);for(int i=0;i<7;i+=2)for(int r=0;r<3;r++)ForgeKit.Stripe(p,rings[r][i],rings[r+1][i],.13,Paint2);
            // A dark tub, so the glass has something to be dark against.
            Vector3[] Tub(double z,double w,double y)=>new[]{V(-w,y,z),V(w,y,z)};var tub=new[]{Tub(-1.48,1.4,-.38),Tub(1.2,1.12,-.45),Tub(3.5,.44,-.5)};
            for(int r=0;r<2;r++)p.Face(Armour,Vector3.up,tub[r][0],tub[r][1],tub[r+1][1],tub[r+1][0]);
            p.Box(0,-.45,.1,1.3,.12,1.6,Armour,.02);p.Box(0,-.34,.9,1,.2,.3,Paint2,.04);p.Box(0,-.22,.86,.7,.05,.24,Lamp);
        }
        static void Wing(ForgePart part,ForgeSheet p,bool close){
            var plan=new[]{(-H,-H),(-H,6.4),(.6,5.2),(7.5,.9),(7.5,-1.2),(1.4,-H)};int n=plan.Length;var points=new Vector3[n*2];
            for(int i=0;i<n;i++){var (x,z)=plan[i];double y=.3*(1-.62*Math.Max(0,(x+H)/9));points[i]=V(x,-y,z);points[n+i]=V(x,y,z);}
            Clad(part,points,Tube(n,1,true,true),new Style{gap=.16,lift=.06,centre=V(2,0,1.5)});ForgeKit.Stripe(p,V(-1.2,.3,5.7),V(7.3,.15,.8),.2);
            Vector3[] Fin(double x,double y,double back,double front,double t)=>new[]{V(x-t,y,back),V(x+t,y,back),V(x+t*.35,y,front),V(x-t*.35,y,front)};
            p.Loft(new[]{Fin(7.5,-.1,-1.4,.9,.14),Fin(8,1.5,-1.9,-.7,.063)},Paint2,.03);p.Box(7.55,0,-.1,.16,.24,2,Lamp);
            Vector3[] Root(double z,double half,double o)=>new[]{V(-H,-half,z),V(o,-half*.7,z),V(o,half*.7,z),V(-H,half,z)};p.Loft(new[]{Root(-1.45,.34,-1),Root(-.6,.56,-.45),Root(2.6,.52,-.55),Root(5.6,.2,-1.2)},Paint,.03);
            p.Tube(7.62,0,-1.7,7.62,0,.7,.26,.26,Paint2,8);p.Tube(7.62,0,.7,7.62,0,1.4,.26,.05,Metal,8);p.Tube(7.62,0,-.3,7.62,0,-.05,.3,.3,Accent,8);if(!close)return;
            foreach(var (x,z,w) in new[]{(1.2,.7,1.6),(3.6,.2,1.1)})ForgeKit.Vents(p,x,.34,z,w,.06,1,5);
            double Top(double x,double above)=>.37-.3*.62*Math.Max(0,(x+H)/9)+above;
            void Sheet(double high,int slot,params (double x,double z)[] o)=>p.Loft(new[]{Array.ConvertAll(o,q=>V(q.x,Top(q.x,-.02),q.z)),Array.ConvertAll(o,q=>V(q.x,Top(q.x,high),q.z))},slot,0,false,true,Vector3.up);
            Sheet(.045,Paint,(-1.15,-.9),(.85,-.9),(.85,2.9),(.2,3.5),(-1.15,3.5));Sheet(.03,Paint,(1.05,-.75),(4.6,-.75),(4.6,-.2),(2.9,1),(1.05,1));
            Sheet(.04,Paint2,(1.6,-1.42),(6.8,-1.16),(6.8,-.9),(1.6,-.9));Sheet(.012,Armour,(1.6,-.9),(6.8,-.9),(6.8,-.84),(1.6,-.84));
            foreach(double x in new[]{2.5,5.4}){p.Tube(x,Top(x,.07),-.55,x,Top(x,.07),-1.12,.06,.06,Metal,8);p.Box(x,Top(x,.06),-.5,.22,.1,.2,Armour);}
            double Edge(double x)=>4.1-.623*(x-.6);Sheet(.012,Armour,(-.5,Edge(-.5)-.24),(5,Edge(5)-.24),(5,Edge(5)+.24),(-.5,Edge(-.5)+.24));
            foreach(var (o,slot,radius) in new[]{(.09,Metal,.045),(-.1,Radiator,.03)})p.Tube(-.45,Top(-.45,.06),Edge(-.45)+o,4.95,Top(4.95,.06),Edge(4.95)+o,radius,radius,slot,6,false);
            foreach(double x in new[]{.3,1.9,3.4,4.3})p.Box(x,Top(x,.065),Edge(x),.26,.09,.44,Paint2);
            for(int i=0;i<3;i++)p.Tube(2.2+i*1.5,-.24,.2,2.2+i*1.5,-.24,2.6-i*.5,.22,.14,Paint2,8);
            // Fasteners along the spar line and the root plate.
            for(int i=0;i<14;i++)p.Tube(1.2+i*.25,Top(1.2+i*.25,.025),-.66,1.2+i*.25,Top(1.2+i*.25,.044),-.66,.022,.018,Metal,6);for(int i=0;i<11;i++)foreach(double x in new[]{-1.05,.75})p.Tube(x,Top(x,.04),-.75+i*.35,x,Top(x,.06),-.75+i*.35,.022,.018,Metal,6);
        }

        // ---------------------------------------------------------------- equipment
        /// <summary>Where a lift jet's exhaust leaves it, and its radius in w.</summary>
        internal static Vector4 LiftMouth(string part)=>part=="lift"?new Vector4(0,-1.02f,0,.84f):new Vector4(1.5f,-1.12f,1.5f,1.72f);
        /// <summary>A gimballed bell in an armoured drum under a mounting plate. Everything hangs from y=1.5.</summary>
        static void Lift(ForgePart part,ForgeSheet p,double cx,double cz,double half,double bell,double mouth){
            bool close=part.close;int n=close?20:10;double k=half/1.5;
            Vector3[] Ring(double y,double h,double cut){var o=ForgeSheet.Octagon(cx,cz,h,h,cut,y);for(int i=0;i<o.Length;i++)o[i]=new Vector3(o[i].x,o[i].z,o[i].y);return o;}
            // Mounting plate, then a shroud that narrows towards the lip.
            p.Loft(new[]{Ring(1.5,half*.97,.3*k),Ring(1.22,half*.97,.3*k)},Armour,.03);
            p.Loft(new[]{Ring(1.22,half*.9,.42*k),Ring(.62,half*.93,.46*k),Ring(-.1,half*.84,.5*k)},Paint,.03,false,false);
            p.Loft(new[]{Ring(-.1,half*.84,.5*k),Ring(-.28,half*.84,.5*k),Ring(-.34,half*.74,.46*k)},Accent,.02,false,false);
            // Open underneath: a dark throat round the bell.
            p.Loft(new[]{Ring(-.34,half*.74,.46*k),Ring(.5,half*.7,.44*k)},Armour,0,false,true,null,true);
            double top=.5,length=top-mouth;
            p.Tube(cx,top,cz,cx,mouth,cz,bell*.55,bell,Ceramic,n,false);p.Tube(cx,mouth,cz,cx,top-length*.2,cz,bell*.9,bell*.42,Ceramic,n,false,true);
            p.Tube(cx,mouth-.01,cz,cx,mouth+.04,cz,bell*1.03,bell*1.03,Metal,n,false);p.Tube(cx,mouth+.03,cz,cx,mouth-.01,cz,bell*.9,bell*1.03,Metal,n,false);
            p.Tube(cx,top-length*.18,cz,cx,top-length*.26,cz,bell*.5,bell*.5,Armour,n);
            if(!close)return;
            foreach(double t in new[]{.3,.52,.74}){double y=top-length*t,r=bell*(.55+.45*t);p.Tube(cx,y,cz,cx,y-length*.05,cz,r*1.08,r*1.1,Metal,n);}
            // Gimbal: a ring round the bell held by four actuators.
            p.Tube(cx,.02,cz,cx,-.1,cz,bell*.96,bell*.96,Paint2,n);
            for(int i=0;i<4;i++){
                double a=Math.PI*(i*.5+.25),c=Math.Cos(a),s=Math.Sin(a);
                p.Tube(cx+c*half*.78,.42,cz+s*half*.78,cx+c*bell*.94,-.06,cz+s*bell*.94,.05*k,.05*k,Metal,8);p.Tube(cx+c*half*.78,.42,cz+s*half*.78,cx+c*half*.86,.2,cz+s*half*.86,.085*k,.085*k,Paint2,8);
            }
            // Intake louvres, a service lamp and bolts on each side.
            for(int f=0;f<4;f++){
                bool along=f<2;int s=f%2==0?1:-1;double at=half*.935;
                void Plate(double u,double y,double su,double sy,double sd,int slot,double off=0){double d=s*(at+off);if(along)p.Box(cx+d,y,cz+u,sd,sy,su,slot,.02);else p.Box(cx+u,y,cz+d,su,sy,sd,slot,.02);}
                for(int i=0;i<4;i++)Plate(0,1.06-i*.14,half*.9,.055,.1,Armour);
                foreach(int t in new[]{-1,1}){Plate(t*half*.56,.86,.1*k,.5,.1,Paint2);Plate(t*half*.56,1.36,.09,.09,.07,Metal,half*.03);}
                Plate(0,.3,half*.34,.1,.06,Warning);
            }
        }
        static void Nozzle(ForgeSheet p,double x,double y,double z,double radius,double length){
            int n=p.Close?20:10;double end=z-length;
            p.Tube(x,y,z,x,y,end,radius*.72,radius,Ceramic,n,false);p.Tube(x,y,end,x,y,z-length*.25,radius*.9,radius*.52,Ceramic,n,false,true);
            // The lip joins the two skins, so the bell has thickness.
            p.Tube(x,y,end-.01,x,y,end+.03,radius*1.03,radius*1.03,Metal,n,false);p.Tube(x,y,end+.02,x,y,end-.01,radius*.9,radius*1.03,Metal,n,false);
            p.Tube(x,y,z-length*.22,x,y,z-length*.3,radius*.58,radius*.58,Drive,n);if(!p.Close)return;
            foreach(double t in new[]{.18,.48,.78}){double zz=z-length*t,r=radius*(.72+.28*t);p.Tube(x,y,zz,x,y,zz-length*.09,r*1.09,r*1.11,Metal,n);}
            for(int i=0;i<8;i++){double a=Math.PI*i/4,c=Math.Cos(a),s=Math.Sin(a);p.Tube(x+c*radius*.78,y+s*radius*.78,z+.1,x+c*radius*1.04,y+s*radius*1.04,end+length*.2,.035,.035,Metal,6,false);}
        }
        internal static void System(ForgePart part,string name){
            var p=part.On();bool close=part.close;int sides=close?16:10;
            switch(name){
                case "thruster":
                    Prism(part,new[]{(.45,-.72),(.8,-1.08),(1.5,-1.08),(1.5,1.08),(.8,1.08),(.45,.72)},-.95,.95,new Style{gap=.06});p.Box(0,0,1.45,2.2,2.44,.14,Armour,.04);
                    foreach(int s in Sides){p.Tube(0,s*.44,.5,0,s*.44,.32,.44,.42,Armour);p.Tube(0,s*.44,.34,0,s*.44,.26,.45,.45,Lamp,12,false);Nozzle(p,0,s*.44,.3,.37,.85);
                        if(!close)continue;p.Box(s*1.04,0,1,.12,1.2,.5,Paint2,.03);for(int i=0;i<3;i++)p.Box(s*1.113,-.36+i*.36,1,.05,.18,.3,Warm);
                        ForgeKit.Pipe(p,V(s*.62,-.9,.72),V(s*.62,.9,.72),.045,Metal,3);foreach(int t in Sides)foreach(int u in Sides)p.Tube(s*.95,t*1.08+u*.06,1.38,s*.95,t*1.08+u*.06,1.34,.03,.024,Metal,6);}break;
                case "lift":Lift(part,p,0,0,1.5,.88,-1);break;
                case "lift-heavy":Lift(part,p,1.5,1.5,3,1.8,-1.1);break;
                case "gear":Gear(p,close);break;
                case "antenna":{
                    p.Tube(0,-1.5,0,0,-1.1,0,.7,.5,Paint2,sides);p.Tube(0,-1.1,0,0,.2,0,.14,.12,Metal,8);var at=new[]{(-.2,.12),(-.12,.42),(.02,.74),(.17,1.03),(.34,1.3)};
                    var dish=Array.ConvertAll(at,q=>Circle(q.Item1,q.Item2,close?28:10,0,.35));p.Loft(dish,Paint,0,true,false,both:true);ForgeKit.Hoop(p,0,.35,1.3,.03,.34,Metal);
                    p.Tube(0,.35,0,0,.35,.9,.06,.06,Metal,6);p.Tube(0,.35,.86,0,.35,1.02,.14,.1,Lamp,8);if(!close)break;
                    for(int i=0;i<3;i++){double a=Math.PI*2*(i+.25)/3;p.Tube(Math.Cos(a)*1.15,.35+Math.Sin(a)*1.15,.26,0,.35,.92,.022,.022,Metal,6);}
                    for(int i=0;i<8;i++){double a=Math.PI*i/4;p.Tube(Math.Cos(a)*.14,.35+Math.Sin(a)*.14,-.22,Math.Cos(a)*1.22,.35+Math.Sin(a)*1.22,.24,.035,.02,Paint2,6);p.Tube(Math.Cos(a)*.56,-1.24,Math.Sin(a)*.56,Math.Cos(a)*.56,-1.17,Math.Sin(a)*.56,.03,.03,Metal,6);}
                    p.Box(0,.1,-.3,.3,.34,.3,Armour,.03);break;}
                case "turret":{
                    // Barbette, traverse ring, then a low faceted gunhouse raked back from the mantlet.
                    Vector3[] G(double y,double hw,double front,double back,double nose,double tail)=>new[]{V(-hw,y,back+tail),V(-hw+tail,y,back),V(hw-tail,y,back),V(hw,y,back+tail),V(hw,y,front-nose),V(hw-nose,y,front),V(-hw+nose,y,front),V(-hw,y,front-nose)};
                    p.Tube(0,-1.5,0,0,-1.16,0,1.42,1.3,Paint2,16);p.Tube(0,-1.16,0,0,-1.02,0,1.12,1.12,Metal,16);
                    p.Loft(new[]{G(-1.03,1.04,.9,-1.12,.42,.3),G(-.68,1.2,1.18,-1.3,.5,.34),G(-.14,.84,.36,-1.12,.3,.26)},Paint,.05);
                    p.Loft(new[]{G(-.15,.7,.24,-1.0,.24,.22),G(-.06,.64,.16,-.94,.22,.2)},Paint2,.02);
                    foreach(int s in Sides){
                        // Each gun rides in its own mantlet, with a recoil sleeve, evacuator and slotted brake.
                        p.Loft(new[]{ForgeSheet.Octagon(s*.42,-.6,.3,.27,.1,.55),ForgeSheet.Octagon(s*.42,-.6,.27,.24,.1,1.16),ForgeSheet.Octagon(s*.42,-.6,.17,.17,.07,1.34)},Armour,.02);
                        p.Tube(s*.42,-.6,1.3,s*.42,-.6,1.72,.15,.13,Paint2,12);p.Tube(s*.42,-.6,1.7,s*.42,-.6,2.72,.085,.07,Metal,12);p.Tube(s*.42,-.6,1.98,s*.42,-.6,2.18,.115,.115,Metal,12);
                        p.Tube(s*.42,-.6,2.52,s*.42,-.6,2.78,.12,.12,Armour,12);p.Tube(s*.42,-.6,2.781,s*.42,-.6,2.786,.065,.065,DarkGlass,10);
                        // Rangefinder ear and bolted cheek plate.
                        p.Tube(s*.7,-.34,-.62,s*1.3,-.34,-.62,.15,.13,Paint2,10);p.Tube(s*1.3,-.34,-.62,s*1.31,-.34,-.62,.09,.09,DarkGlass,10);
                        if(close){for(int i=0;i<2;i++)p.Tube(s*(.31+.22*i),-.42,1.2,s*(.31+.22*i),-.45,1.66,.025,.025,Metal,6);for(int i=0;i<3;i++)p.Box(s*.42,-.6,2.56+i*.08,.27,.1,.03,DarkGlass);
                            for(int i=0;i<4;i++)p.Tube(s*1.08,-.42,-.95+i*.45,s*1.14,-.44,-.95+i*.45,.03,.025,Metal,6);}
                    }
                    p.Box(-.3,.02,-.5,.42,.14,.5,Armour,.04);p.Box(-.3,.03,-.24,.3,.07,.03,Lamp);p.Tube(.34,-.07,-.55,.34,.03,-.55,.23,.21,Metal,14);p.Box(0,-.62,-1.32,.9,.4,.12,Armour,.03);
                    if(close)for(int i=0;i<16;i++){double a=Math.PI*i/8;p.Tube(Math.Cos(a)*1.3,-1.2,Math.Sin(a)*1.3,Math.Cos(a)*1.3,-1.11,Math.Sin(a)*1.3,.04,.035,Metal,6);}break;}
                case "sensor":
                    p.Tube(0,-1.5,0,0,-.8,0,.6,.3,Paint2,8);p.Tube(0,-.8,0,0,.5,0,.12,.1,Metal,8);p.Tube(0,.3,-.6,0,.3,.8,.34,.26,Paint,12);p.Tube(0,.3,.8,0,.3,.9,.2,.2,Lamp,10);p.Tube(0,.3,-.2,0,.3,-.05,.35,.35,Armour,12);
                    foreach(int s in Sides){p.Box(s*.7,.3,-.1,.8,.06,.4,Armour);p.Tube(s*1.1,.3,-.1,s*1.1,1.2,-.1,.035,.01,Metal,6);if(close)for(int i=0;i<4;i++)p.Box(s*(.42+i*.18),.34,-.1,.03,.05,.36,Metal);}break;
                case "shield":
                    p.Tube(0,-1.5,0,0,-1,0,1.35,1.15,Armour);for(int i=0;i<6;i++){double a=Math.PI*i/3,c=Math.Cos(a),s=Math.Sin(a);p.Tube(c,-1.05,s,c*.6,.1,s*.6,.14,.08,Paint,8);if(close)p.Tube(c*.82,-.55,s*.82,c*.72,-.25,s*.72,.15,.13,Metal,8);}
                    p.Tube(0,-1,0,0,-.55,0,.55,.4,Metal);p.Tube(0,-.55,0,0,0,0,.4,.1,Lamp);break;
                case "docking":{
                    p.Tube(0,0,-1.5,0,0,.7,1.2,1.2,Paint2);p.Tube(0,0,.7,0,0,1.5,1.42,1.3,Paint);p.Tube(0,0,1.5,0,0,1.56,.92,.92,Armour);ForgeKit.Hoop(p,0,0,1.08,.08,1.54,Warning);ForgeKit.Hoop(p,0,0,.66,.05,1.6,Lamp);if(!close)break;
                    // Capture latches round the ring and guide petals inside it.
                    for(int i=0;i<12;i++){double a=Math.PI*i/6;p.Box(Math.Cos(a)*1.24,Math.Sin(a)*1.24,1.5,.12,.12,.14,Metal);}for(int i=0;i<4;i++)ForgeKit.Hoop(p,0,0,1.21,.035,-1.1+i*.45,Metal);break;}
                case "radiator":{
                    p.Box(0,0,-1.32,.62,1.2,.36,Armour,.04);p.Tube(0,0,-1.3,0,0,-.9,.3,.26,Paint2,10);p.Box(0,0,1.65,.08,2.5,5.1,Armour);
                    foreach(int s in Sides){double y=s*1.36;p.Box(0,y,1.65,.26,.24,5.5,Paint,.04);ForgeKit.Pipe(p,V(0,y*.86,-.9),V(0,y*.86,4.2),.055,Metal,4);p.Box(0,y,4.5,.3,.26,.22,Accent,.04);p.Tube(0,y*.35,-1.2,0,y*1.05,1.7,.09,.07,Metal,8);
                        if(close)for(int i=0;i<9;i++)foreach(int t in Sides)p.Tube(t*.13,y,-.8+i*.6,t*.145,y,-.8+i*.6,.03,.024,Metal,6);}
                    foreach(double z in new[]{-1.0,.75,2.55,4.33})p.Box(0,0,z,.24,2.6,.18,Paint2,.04);int vanes=close?10:3;for(int bay=0;bay<3;bay++)for(int i=0;i<vanes;i++)p.Box(0,0,-.88+bay*1.78+(i+.5)*1.52/vanes,.17,2.1,close?.06:.3,Radiator);break;}
                case "solar":
                    p.Tube(0,-1.5,0,1.5,0,1.5,.2,.14,Metal,8);p.Box(1.5,0,1.5,5.8,.08,5.8,Armour);for(int i=0;i<4;i++)for(int j=0;j<4;j++){double x=-.66+i*1.44,z=-.66+j*1.44;p.Box(x,.07,z,1.32,.05,1.32,DarkGlass);if(close)for(int k=0;k<3;k++){p.Box(x-.33+k*.33,.098,z,.012,.006,1.3,Metal);p.Box(x,.098,z-.33+k*.33,1.3,.006,.012,Metal);}}
                    p.Box(1.5,.12,1.5,5.9,.06,.12,Metal);break;
                case "battery":
                    p.Box(0,-1.2,0,2.2,.5,2.2,Armour,.04);foreach(int s in Sides)foreach(int t in Sides){double x=s*.55,z=t*.55;p.Tube(x,-.95,z,x,.5,z,.44,.44,Paint2,12);p.Tube(x,-.4,z,x,.1,z,.47,.47,Lamp,12);p.Tube(x,.5,z,x,.68,z,.22,.16,Metal,8);if(close){p.Tube(x,-.46,z,x,-.38,z,.5,.5,Metal,12);p.Tube(x,.08,z,x,.16,z,.5,.5,Metal,12);p.Tube(x,.62,z,0,.62,0,.05,.05,Warning,6);}}break;
            }
        }
        static void Gear(ForgeSheet p,bool close){
            // A faired pod carries the leg, so the gear grows out of the hull.
            Vector3[] Pod(double z,double k)=>new[]{V(-1.15*k,1.5,z),V(-1.2*k,1.05,z),V(-.8*k,.62+.5*(1-k),z),V(.8*k,.62+.5*(1-k),z),V(1.2*k,1.05,z),V(1.15*k,1.5,z)};
            p.Loft(new[]{Pod(-1.48,.62),Pod(-.95,.96),Pod(.85,1),Pod(1.48,.55)},Paint,.03);p.Box(0,.63,0,1.0,.08,1.4,Armour,.02);
            foreach(int s in Sides)ForgeKit.Stripe(p,V(s*1.19,1.05,-.9),V(s*1.22,1.05,.8),.09,Accent);
            Vector3[] Slab(double y,double w,double z,double d)=>new[]{V(-w,y,z-d),V(w,y,z-d),V(w,y,z+d),V(-w,y,z+d)};
            p.Loft(new[]{Slab(1.1,.42,-.1,.42),Slab(.5,.34,.05,.34),Slab(.05,.27,.2,.27)},Paint,.04);
            p.Tube(0,.15,.2,0,-.55,.1,.17,.17,Metal,12);p.Tube(0,-.45,.11,0,-1.1,0,.11,.11,Ceramic,12);p.Tube(-.42,.05,.2,.42,.05,.2,.13,.13,Armour,12);
            foreach(int s in Sides){double x=s*.55;p.Tube(x,1.1,-.65,x*.5,-.9,-.2,.08,.07,Metal,8);p.Tube(x,1.1,.65,x*.5,-.9,.25,.06,.05,Armour,8);if(close){p.Tube(x*.75,.1,-.43,x*.6,-.55,-.28,.095,.09,Paint2,8);ForgeKit.Disc(p,s*.43,.05,.05,.05,.2,.2,Metal,6);
                // Hydraulic line with a service loop at the knee.
                p.Tube(s*.2,.9,.3,s*.24,.1,.44,.024,.024,Radiator,6,false);p.Tube(s*.24,.1,.44,s*.17,-.4,.3,.024,.024,Radiator,6,false);p.Tube(s*.17,-.4,.3,s*.14,-1.05,.1,.024,.024,Radiator,6,false);}}
            p.Tube(0,-1.12,-.26,0,-1.12,.26,.2,.2,Armour,12);
            foreach(int s in Sides){double z=s*.62;p.Loft(new[]{Slab(-1.46,.8,z,.46),Slab(-1.3,.78,z,.44),Slab(-1.14,.52,z,.26)},Paint,.04);p.Box(0,-1.47,z,1.68,.08,.98,Armour);foreach(int t in Sides)p.Box(t*.7,-1.22,z,.1,.1,.5,Accent);if(close)foreach(int t in Sides)foreach(int u in Sides)p.Tube(t*.34,-1.15,z+u*.16,t*.34,-1.11,z+u*.16,.035,.03,Metal,6);}
            p.Box(0,-1.36,0,.46,.12,.5,Paint2,.03);
        }

        // ---------------------------------------------------------------- joints
        static readonly HashSet<string> solid=new HashSet<string>(ShipForgeRooms.Names){"armour","slope","slope-long","prow","corner","corner-in","round","round-corner","dome","cylinder","nose","taper","bow-side","bow-crest","bow-shoulder"};
        internal static bool Solid(string part)=>solid.Contains(part);
        /// <summary>Whether the solid of a part fills a point just inside one of its cell faces. Two parts compare
        /// this across a shared face to decide what can be left out.</summary>
        internal static bool Fills(string part,Vector3 p){
            float x=p.x+1.5f,y=p.y+1.5f,z=p.z+1.5f;const float e=.12f;
            switch(part){
                case "armour":return true;
                case "slope":return y+z<=3.28f+e;
                case "slope-long":return y<=(z<.2f?3:z<3?3-(z-.2f)*.5f:1.6f-(z-3)*.44f)+e;
                case "prow":return Mathf.Abs(p.x)<=1.5f-.2f*z+e&&y<=3-.44f*z+e;
                case "corner":return x+y+z<=3+e;
                case "corner-in":return x+y+z<=6+e;
                case "round":return y*y+z*z<=9+e*6;
                case "round-corner":return x*x+y*y+z*z<=9+e*6;
                case "dome":return p.x*p.x+p.z*p.z<=2.25f&&y<.3f;
                case "cylinder":case "nose":case "taper":return p.x*p.x+p.y*p.y<=2.5f&&z<3;
                case "bow-side":return z<2.9f&&(p.x<.6f||p.y<.55f);
                case "bow-crest":return y<.2f||z<.3f&&(Mathf.Abs(p.x)<.85f||p.y<.9f);
                case "bow-shoulder":return z<.3f?x*x+y*y<=9+e*6:y<.2f&&x<2.4f;
                case "engine":return p.z>4.2f&&Mathf.Max(Mathf.Abs(p.x),Mathf.Abs(p.y))<1.38f;
                case "engine-heavy":return p.z>7.2f;case "fusion":return p.z>10.2f;case "ion":return p.z>1.2f;
                default:return Array.IndexOf(ShipForgeRooms.Names,part)>=0;
            }
        }
    }
}
