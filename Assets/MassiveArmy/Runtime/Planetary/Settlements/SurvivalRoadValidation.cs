#if UNITY_EDITOR || SURVIVAL_ROAD_MANAGED_CHECK
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using UnityEngine;

namespace MassiveArmy.Planetary
{
    public static class SurvivalRoadValidation
    {
        static void Check(bool pass,string message){if(!pass)throw new InvalidOperationException(message);}
        public static int CheckManaged(SurvivalSettlementTerrain terrain)
        {
            int checks=0;
            void Assert(bool pass,string message){Check(pass,message);checks++;}
            var token=CancellationToken.None;
            var centre=(Vector3.right+Vector3.forward).normalized;
            var east=Vector3.Cross(Vector3.up,centre).normalized;
            var north=Vector3.up;
            Vector3 Point(float x,float z)=>(centre+(east*x+north*z)/terrain.Radius).normalized;
            var roads=new List<SurvivalTransportRoute>();
            int count=64;
            for(int i=0;i<count;i++){
                float x=(i-32)*2100;
                roads.Add(new SurvivalTransportRoute(10+i*2,11+i*2,(ulong)i,SurvivalRouteClass.Regional,
                    new[]{Point(x,3500),Point(x+200,4200),Point(x,5200)},new[]{false,false}));
            }
            int centerRoute=roads.Count;
            for(int i=0;i<4;i++){
                float a=i*Mathf.PI/2;var end=Point(1800*Mathf.Cos(a),1800*Mathf.Sin(a));
                roads.Add(new SurvivalTransportRoute(777,800+i,(ulong)(1000+i),SurvivalRouteClass.Regional,new[]{centre,end},new[]{false}));
            }
            roads.Add(new SurvivalTransportRoute(820,821,1234,SurvivalRouteClass.Rural,new[]{Point(-700,-100),Point(700,100)},new[]{true}));
            var index=SurvivalRoadIndex.Build(roads.ToArray(),terrain,token);
            Assert(index.Spans.Length==count*2+4,"Ferry links must not emit land mesh spans");
            var seen=new List<SurvivalRoadTile>();
            index.Query(centre,320,12,seen,token);
            Assert(seen.Count>0&&seen.Count<=12,"Spatial query returns a bounded local set");
            for(int i=1;i<seen.Count;i++)Assert(seen[i-1].Distance<=seen[i].Distance,"Spatial query orders nearest tiles first");
            var span=index.Spans[count*2];
            Assert(span.Route==centerRoute&&span.Start.Site==777&&span.Start.Approaches.Count==4,"Explicit endpoint junction has exactly its incident approaches");
            Assert((span.Curve.Evaluate(0).Float-centre).magnitude<1e-6f&&
                (span.Curve.Evaluate(1).Float-roads[centerRoute].Directions[1]).magnitude<1e-6f,"Spherical cubic keeps canonical endpoints");
            var aCurve=index.Spans[0].Curve;var bCurve=index.Spans[1].Curve;
            Assert((aCurve.Evaluate(1)-bCurve.Evaluate(0)).Magnitude<1e-12&&
                Vector3.Dot(aCurve.Forward(1),bCurve.Forward(0))>.9999f,"Adjacent corridor curves share endpoint and unit tangent");
            var profile=new SurvivalRoadProfile(1,3.5f,1,0,true){forwardLanes=3};
            Assert(Mathf.Abs(profile.RoadWidth-14)<.0001f&&Mathf.Abs(profile.LaneCentre(true,0)-profile.LaneCentre(false,0)-3.5f)<.0001f,
                "Asymmetric lane centres preserve the nominal width");
            var settings=new SurvivalRoadSettings{visibleTileLimit=24,viewDistance=380};
            var data=SurvivalRoadMesh.Build(index,settings,new Double3(centre)*terrain.Radius,null,token);
            Assert(data.TileCount>0&&data.TileCount<=24&&data.Vertices.Count>0,"Camera-local road geometry is bounded");
            Assert(data.JunctionCount==1,"Nearby four-way roundabout is emitted once");
            Assert(data.Triangles[0].Count>0&&data.Triangles[1].Count>0&&data.Triangles[2].Count>0,"Road, shoulder and marking materials have separate area");
            foreach(var submesh in data.Triangles)for(int i=0;i<submesh.Count;i+=3){
                var a=data.Vertices[submesh[i]];var b=data.Vertices[submesh[i+1]];var c=data.Vertices[submesh[i+2]];
                Assert(Vector3.Dot(Vector3.Cross(b-a,c-a),data.Normals[submesh[i]])>=-.0001f,"Road triangles wind toward the sky");
            }
            var other=SurvivalRoadMesh.Build(index,settings,new Double3(centre)*terrain.Radius,null,token);
            Assert(other.Vertices.Count==data.Vertices.Count&&other.Vertices[other.Vertices.Count/3]==data.Vertices[data.Vertices.Count/3],
                "A repeated camera query reproduces the local geometry");
            var cancelled=new CancellationToken(true);
            bool stopped=false;try{SurvivalRoadIndex.Build(roads.ToArray(),terrain,cancelled);}catch(OperationCanceledException){stopped=true;}
            Assert(stopped,"Cancelled spatial builds stop before publishing geometry");
            return checks;
        }
        public static void Run()
        {
            var definition=ScriptableObject.CreateInstance<PlanetDefinition>();
            const string folder="TestResults/Planetary/ProceduralSettlements";
            Directory.CreateDirectory(folder);
            try{
                definition.radius=120000;definition.terrainHeight=0;definition.oceanHeight=-10;
                int assertions=CheckManaged(SurvivalSettlementTerrain.Capture(definition));
                var axis=new Vector3(.5f,.2f,.4f).normalized;
                definition.Edits.PrepareStartingAreas(axis,-axis);definition.Edits.AddCrater(axis,90);
                var modifiers=definition.Edits.CaptureHeightModifier();
                var direction=new Double3(axis);direction*=1/direction.Magnitude;
                Check(Math.Abs(modifiers(direction,0)-definition.Edits.Height(direction))<.001,"Rendered roads follow authoritative terrain edits");assertions++;
                File.WriteAllText(Path.Combine(folder,"roads.json"),"{\"status\":\"PASS\",\"assertions\":"+assertions+"}");
                Debug.Log("Settlement road checks passed "+assertions);
            }
            catch(Exception ex){File.WriteAllText(Path.Combine(folder,"road-failure.txt"),ex.ToString());throw;}
            finally{UnityEngine.Object.DestroyImmediate(definition);}
        }
    }
}
#endif
