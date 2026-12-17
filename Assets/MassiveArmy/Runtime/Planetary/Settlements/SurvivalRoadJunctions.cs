using System;
using System.Collections.Generic;
using UnityEngine;

namespace MassiveArmy.Planetary
{
    internal sealed partial class SurvivalRoadMesh
    {
        internal int JunctionCount {get;private set;}
        sealed class JunctionSurface
        {
            struct Mouth {internal SurvivalRoadIndex.Approach approach;internal float half,angle;internal Vector3 forward;}
            struct Rim {internal Double3 direction;internal double angle;}
            internal readonly Dictionary<int,double> Cuts=new Dictionary<int,double>();
            readonly List<Rim> rim=new List<Rim>();
            readonly Double3 axis;
            readonly float radius;
            readonly bool roundabout;
            JunctionSurface(Double3 axis,float radius,bool roundabout){this.axis=axis;this.radius=radius;this.roundabout=roundabout;}
            internal static JunctionSurface Create(SurvivalRoadIndex index,SurvivalRoadIndex.Junction node,SurvivalRoadSettings settings,float maximumRadius)
            {
                float planetRadius=index.Terrain.Radius;
                var normal=node.Direction.normalized;
                var east=Vector3.Cross(Mathf.Abs(normal.y)>.9f?Vector3.right:Vector3.up,normal).normalized;
                // Positive angles progress clockwise as seen from above. The rim triangles wind outwards.
                var north=Vector3.Cross(east,normal);
                double Angle(Vector3 direction)=>Math.Atan2(Vector3.Dot(direction,north),Vector3.Dot(direction,east));
                var mouths=new List<Mouth>(node.Approaches.Count);
                float maxHalf=0,available=float.MaxValue;
                foreach(var approach in node.Approaches){
                    var span=index.Spans[approach.Span];var curve=span.Curve;
                    var form=settings.Profile(index.Routes[span.Route].Class);
                    var forward=curve.Forward(approach.FromStart?0:1)*(approach.FromStart?1:-1);
                    float half=form.RoadWidth*.5f+form.shoulderWidth+form.pavementWidth;
                    mouths.Add(new Mouth{approach=approach,half=half,angle=(float)Angle(forward),forward=forward});
                    maxHalf=Math.Max(half,maxHalf);
                    available=Math.Min(available,(float)(curve.Evaluate(1)-curve.Evaluate(0)).Magnitude*planetRadius*.4f);
                }
                mouths.Sort((a,b)=>a.angle.CompareTo(b.angle));
                float radius=Math.Max(8,maxHalf*1.8f);
                for(int i=0;i<mouths.Count;i++){
                    var a=mouths[i];var b=mouths[(i+1)%mouths.Count];
                    float gap=b.angle-a.angle;if(gap<=0)gap+=Mathf.PI*2;
                    if(gap<Mathf.PI){
                        float spacing=Mathf.Sin(gap*.5f);
                        if(spacing<.001f)return null;
                        radius=Math.Max(radius,Math.Max(a.half,b.half)*1.06f/spacing);
                    }
                }
                if(radius>Math.Min(maximumRadius,available))return null;
                var center=new Double3(normal);center*=1/center.Magnitude;
                var junction=new JunctionSurface(center,radius,mouths.Count>=4);
                var bands=new List<Band>(40);
                void RimPoint(Double3 direction){
                    var delta=(direction-center).Float;
                    junction.rim.Add(new Rim{direction=direction,angle=Angle(delta)});
                }
                foreach(var mouth in mouths){
                    var approach=mouth.approach;var span=index.Spans[approach.Span];
                    double run=Math.Sqrt(radius*radius-mouth.half*mouth.half)/planetRadius;
                    double lo=0,hi=.5;
                    for(int k=0;k<30;k++){
                        double mid=(lo+hi)*.5;
                        double dist=(span.Curve.Evaluate(approach.FromStart?mid:1-mid)-center).Magnitude;
                        if(dist<run)lo=mid;else hi=mid;
                    }
                    double t=approach.FromStart?hi:1-hi;
                    junction.Cuts.Add(approach.Span,t);
                    var up=span.Curve.Evaluate(t);
                    var side=new Double3(Vector3.Cross(up.Float,span.Curve.Forward(t)).normalized);
                    CrossSection(settings.Profile(index.Routes[span.Route].Class),bands);
                    foreach(var band in bands)RimPoint(Lateral(up,side,band.End,planetRadius));
                }
                int slices=Math.Max(24,Mathf.CeilToInt(radius));
                for(int i=0;i<slices;i++){
                    float angle=2*Mathf.PI*i/slices;
                    Vector3 radial=east*Mathf.Cos(angle)+north*Mathf.Sin(angle);
                    bool mouthArc=false;
                    foreach(var mouth in mouths){
                        if(Vector3.Dot(radial,mouth.forward)>Mathf.Sqrt(1-mouth.half*mouth.half/(radius*radius))-.001f){
                            mouthArc=true;break;
                        }
                    }
                    if(!mouthArc)RimPoint(Lateral(center,new Double3(radial),radius,planetRadius));
                }
                junction.rim.Sort((a,b)=>a.angle.CompareTo(b.angle));
                return junction;
            }
            internal void Append(SurvivalRoadMesh mesh,SurvivalSettlementTerrain terrain,Func<Double3,float,float> modifiers)
            {
                int centre=mesh.Vertices.Count;
                mesh.AddPoint(axis,terrain,modifiers);
                int rings=Math.Max(3,Mathf.CeilToInt(radius/4));
                for(int ring=1;ring<=rings;ring++){
                    double t=ring/(double)rings;
                    foreach(var edge in rim){
                        var target=axis+(edge.direction-axis)*t;
                        var point=ring==rings?edge.direction:target*(1/target.Magnitude);
                        mesh.AddPoint(point,terrain,modifiers);
                    }
                    var triangles=mesh.Triangles[roundabout&&t<=.5?1:0];
                    int start=centre+1+(ring-1)*rim.Count;
                    for(int i=0;i<rim.Count;i++){
                        int j=(i+1)%rim.Count;
                        if(ring==1){triangles.Add(centre);triangles.Add(start+j);triangles.Add(start+i);}
                        else {
                            int prev=start-rim.Count;
                            triangles.Add(prev+i);triangles.Add(start+j);triangles.Add(start+i);
                            triangles.Add(prev+i);triangles.Add(prev+j);triangles.Add(start+j);
                        }
                    }
                }
                mesh.JunctionCount++;
            }
        }
    }
}
