using System;
using System.Collections.Generic;
using MassiveArmy.Industrial;
using UnityEngine;
namespace MassiveArmy.Planetary {
    /// <summary>Where hull parts meet. A joint names the outline a part shows on a cell face. When two outlines
    /// share a face both parts bend to their average, so any two members of a family close without a step.
    /// It is worked out from the grid while meshing: designs and saves know nothing about it.</summary>
    internal static class ShipForgeJoints {
        enum Outline {None,Line,Lip,Arc,Circle,Collar,Octagon}
        readonly struct Joint {
            internal readonly GridCell face,a,b;internal readonly Outline outline;
            /// <summary>a and b point to the corner the outline turns about, or are zero when it turns about the middle.</summary>
            internal Joint(GridCell face,GridCell a,GridCell b,Outline outline){this.face=face;this.a=a;this.b=b;this.outline=outline;}
        }
        static readonly GridCell none=new GridCell(0,0,0),left=new GridCell(-1,0,0),down=new GridCell(0,-1,0),back=new GridCell(0,0,-1);
        static readonly Joint[] empty={};
        static readonly Dictionary<string,Joint[]> joints=new Dictionary<string,Joint[]>{
            ["slope"]=Edge(Outline.Lip),["round"]=Edge(Outline.Arc),["corner"]=Corner(Outline.Line),["round-corner"]=Corner(Outline.Arc),
            ["corner-in"]=new[]{new Joint(-left,down,back,Outline.Line),new Joint(-down,left,back,Outline.Line),new Joint(-back,left,down,Outline.Line)},
            ["bow-shoulder"]=new[]{new Joint(back,left,down,Outline.Arc)},
            ["cylinder"]=new[]{new Joint(back,none,none,Outline.Circle),new Joint(-back,none,none,Outline.Circle)},
            ["nose"]=new[]{new Joint(back,none,none,Outline.Collar)},["taper"]=new[]{new Joint(back,none,none,Outline.Octagon)}
        };
        static Joint[] Edge(Outline o)=>new[]{new Joint(left,down,back,o),new Joint(-left,down,back,o)};
        static Joint[] Corner(Outline o)=>new[]{new Joint(left,down,back,o),new Joint(down,left,back,o),new Joint(back,left,down,o)};
        static Joint[] Of(string part)=>joints.TryGetValue(part,out var list)?list:empty;

        static float Radius(Outline o,float angle){
            float c=Mathf.Abs(Mathf.Cos(angle)),s=Mathf.Abs(Mathf.Sin(angle));
            switch(o){
                case Outline.Line:return 3/(c+s);
                case Outline.Lip:return Mathf.Min(3.28f/(c+s),3/Mathf.Max(c,s));
                case Outline.Circle:return 1.5f;case Outline.Collar:return 1.6f;
                case Outline.Octagon:{const float step=Mathf.PI/4;return 1.62f*Mathf.Cos(step*.5f)/Mathf.Cos(Mathf.Repeat(angle+step*.5f,step)-step*.5f);}
                default:return 3;
            }
        }
        /// <summary>The outline facing this joint, if the neighbour has one about the same corner.</summary>
        static Outline Across(ShipGrid grid,ShipPart part,Joint joint){
            var toward=GridTurn.Apply(part.turn,part.mirror,joint.face);var other=grid.Solid(part.cell+toward);
            if(other==null||other==part||!other.cell.Equals(part.cell+toward))return Outline.None;
            GridCell a=GridTurn.Apply(part.turn,part.mirror,joint.a),b=GridTurn.Apply(part.turn,part.mirror,joint.b);
            foreach(var j in Of(other.part)){
                if(!GridTurn.Apply(other.turn,other.mirror,j.face).Equals(-toward))continue;
                GridCell a2=GridTurn.Apply(other.turn,other.mirror,j.a),b2=GridTurn.Apply(other.turn,other.mirror,j.b);
                if(a.Equals(a2)&&b.Equals(b2)||a.Equals(b2)&&b.Equals(a2))return j.outline;
            }
            return Outline.None;
        }
        internal static bool Joined(ShipGrid grid,ShipPart part,GridCell face){
            foreach(var j in Of(part.part))if(j.face.Equals(face)&&Across(grid,part,j)!=Outline.None)return true;return false;
        }
        /// <summary>What a part's joints meet, packed three bits each. Zero needs no bending.</summary>
        internal static int State(ShipGrid grid,ShipPart part){
            int state=0;var list=Of(part.part);
            for(int i=0;i<list.Length;i++){var o=Across(grid,part,list[i]);if(o!=list[i].outline)state|=(int)o<<i*3;}
            return state;
        }
        static Vector3 V(GridCell c)=>new Vector3(c.x,c.y,c.z);
        internal static Func<Vector3,Vector3> Bend(string part,int state){
            if(state==0)return null;var list=Of(part);
            return p=>{for(int i=0;i<list.Length;i++){var other=(Outline)(state>>i*3&7);if(other!=Outline.None)p=Move(p,list[i],other);}return p;};
        }
        static Vector3 Move(Vector3 p,Joint j,Outline other){
            var face=V(j.face);float inside=1.5f-Vector3.Dot(p,face);float w=Mathf.Clamp01(1-inside/1.5f);if(w<=0)return p;w=w*w*(3-2*w);
            float along=Vector3.Dot(p,face);Vector3 axis=face*along,u,v;
            if(j.a.Equals(none)){u=Vector3.right;v=Vector3.up;}else{u=-V(j.a);v=-V(j.b);axis-=(u+v)*1.5f;}
            var d=p-axis;float x=Vector3.Dot(d,u),y=Vector3.Dot(d,v);if(!j.a.Equals(none)){x=Mathf.Max(0,x);y=Mathf.Max(0,y);}
            float angle=Mathf.Atan2(y,x),own=Radius(j.outline,angle),shared=(own+Radius(other,angle))*.5f;
            return p+(u*x+v*y)*((shared/own-1)*w);
        }

        /// <summary>Whether a neighbour leaves any of this cell face in view.</summary>
        internal static bool Bare(ShipGrid grid,ShipPart part,GridCell cell,GridCell local){
            var toward=GridTurn.Apply(part.turn,part.mirror,local);var other=grid.Solid(cell+toward);
            if(other==null)return true;if(other==part||cell.Equals(part.cell)&&Joined(grid,part,local))return false;
            var centre=V(cell)*3;var n=V(toward);var u=new Vector3(n.y,n.z,n.x);var v=Vector3.Cross(n,u);bool known=ShipForgeHull.Solid(part.part);
            for(int i=-3;i<=3;i++)for(int k=-3;k<=3;k++){
                var at=centre+(u*i+v*k)*.45f+n*1.5f;
                if((!known||ShipForgeHull.Fills(part.part,Local(part,at-n*.06f)))&&!ShipForgeHull.Fills(other.part,Local(other,at+n*.06f)))return true;
            }
            return false;
        }
        static Vector3 Local(ShipPart part,Vector3 world){
            var d=world-V(part.cell)*3;return new Vector3(Vector3.Dot(d,V(GridTurn.Right(part.turn)))*(part.mirror?-1:1),Vector3.Dot(d,V(GridTurn.Up(part.turn))),Vector3.Dot(d,V(GridTurn.Forward(part.turn))));
        }
        /// <summary>Largest distance between two outlines after both bend, over every pair that can meet. For the review.</summary>
        internal static float WorstGap(){
            float worst=0;
            foreach(var one in joints)foreach(var a in one.Value)foreach(var two in joints)foreach(var b in two.Value){
                if(a.a.Equals(none)!=b.a.Equals(none))continue;
                for(int i=1;i<24;i++){
                    float angle=a.a.Equals(none)?i*Mathf.PI/12:i*Mathf.PI/48;
                    worst=Mathf.Max(worst,Mathf.Abs(End(a,b.outline,angle)-End(b,a.outline,angle)));
                }
            }
            return worst;
        }
        static float End(Joint j,Outline other,float angle){
            var u=j.a.Equals(none)?Vector3.right:-V(j.a);var v=j.a.Equals(none)?Vector3.up:-V(j.b);var axis=V(j.face)*1.5f-(j.a.Equals(none)?Vector3.zero:(u+v)*1.5f);
            var p=axis+(u*Mathf.Cos(angle)+v*Mathf.Sin(angle))*Radius(j.outline,angle);return (Move(p,j,other)-axis).magnitude;
        }
    }
}
