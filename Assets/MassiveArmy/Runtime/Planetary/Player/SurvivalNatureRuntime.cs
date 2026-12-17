using System;
using System.Collections.Generic;
using MassiveArmy.Industrial;
using UnityEngine;
namespace MassiveArmy.Planetary {
 internal static class SurvivalNatureRuntime {
  internal const int Cell=160;
  static int Grid(double n)=>(int)Math.Floor(n/Cell);
  static string Key(int body,int x,int y,int z)=>body+":"+x+":"+y+":"+z;
  internal static void Bind(IndustrialWorld world,Func<int,PlanetSurface> surfaces,Func<FramePose,FramePose,bool> blocked=null,
   Func<int,Double3,float> towerDepth=null,Func<FramePose,bool> settlementSpawnBlocked=null){
   world.NatureAnimalHomeBlocked=settlementSpawnBlocked;
   world.NatureProject=(node,desired)=>{var surface=surfaces(desired.body);if(surface==null)return null;var from=new Double3(node.pose.x,node.pose.y,node.pose.z);var point=surface.ProjectToSurface(new Double3(desired.x,desired.y,desired.z),.05);if(surface.SampleHeight(point)<=surface.Definition.oceanHeight+.3)return null;var result=new FramePose{body=desired.body,x=point.x,y=point.y,z=point.z,yaw=node.pose.yaw};
    float depth=towerDepth?.Invoke(desired.body,point)??0;
    // Restored animals inside footprints may walk out, but cannot move deeper.
    if(depth>0&&depth>=(towerDepth?.Invoke(desired.body,from)??0)-.005f)return null;
    if(world.CampReserved(result,4)||(point-from).Magnitude>2||
     (blocked?.Invoke(node.pose,result)==true&&(towerDepth?.Invoke(desired.body,from)??0)<=0))return null;
    var up=PlanetPrecisionPolicy.Direction(point);var local=Quaternion.Inverse(Quaternion.FromToRotation(Vector3.up,up))*(point-from).Float;if(local.sqrMagnitude>.00001f)result.yaw=Mathf.Atan2(local.x,local.z)*Mathf.Rad2Deg;return result;};
   world.NatureSight=(a,b)=>{
    if(towerDepth!=null){
     var from=new Double3(a.x,a.y,a.z);var to=new Double3(b.x,b.y,b.z);
     if(towerDepth(a.body,from)>0||towerDepth(a.body,to)>0||towerDepth(a.body,(from+to)*.5)>0)return false;
    }
    return blocked?.Invoke(a,b)!=true;
   };
  }
  internal sealed class RoadNodeVisibility {
   readonly Dictionary<long,bool> allowed=new Dictionary<long,bool>();
   internal void Clear()=>allowed.Clear();
   internal bool Allows(SurvivalNatureNode node,SurvivalRoadReservation roads){
    var definition=SurvivalNatureCatalogue.Definitions[node.kind];
    if(allowed.TryGetValue(node.id,out bool result))return result;
    if(roads==null)return true;
    var point=new Double3(node.home.x,node.home.y,node.home.z);
    allowed[node.id]=result=definition.animal?!roads.WithinSettlement(point):!roads.Covers(point,(float)Math.Max(.5,definition.radius));
    return result;
   }
  }
  internal static int GenerateNear(IndustrialAuthority authority,PlanetSurface surface,FramePose actor,int seed,Func<FramePose,double,bool> clear=null,int budget=2,SurvivalRoadReservation roads=null,
   Func<Double3,float> towerDepth=null){
   if(actor.frame!=0)return 0;var near=new Double3(actor.x,actor.y,actor.z);var ground=surface.ProjectToSurface(near,.05);if((ground-near).Magnitude>50)return 0;int made=0,gx=Grid(ground.x),gy=Grid(ground.y),gz=Grid(ground.z);var world=authority.World;
   for(int shell=0;shell<=2;shell++)for(int x=-shell;x<=shell;x++)for(int y=-shell;y<=shell;y++)for(int z=-shell;z<=shell;z++){
    if(Math.Max(Math.Abs(x),Math.Max(Math.Abs(y),Math.Abs(z)))!=shell)continue;int cx=gx+x,cy=gy+y,cz=gz+z;string key=Key(actor.body,cx,cy,cz);if(world.HasNatureChunk(key))continue;
    var chunk=new SurvivalNatureChunk{key=key};var center=new Double3((cx+.5)*Cell,(cy+.5)*Cell,(cz+.5)*Cell);var projected=surface.ProjectToSurface(center,.05);
    if((projected-center).Magnitude<Cell*.9){uint random=unchecked((uint)(seed^cx*73856093^cy*19349663^cz*83492791^actor.body*7919));double Next(){random^=random<<13;random^=random>>17;random^=random<<5;return random/4294967296.0;}if(random==0)random=1234567;
     for(int n=0;n<96;n++){var raw=new Double3((cx+Next())*Cell,(cy+Next())*Cell,(cz+Next())*Cell);var point=surface.ProjectToSurface(raw,.05);if(Grid(point.x)!=cx||Grid(point.y)!=cy||Grid(point.z)!=cz||surface.SampleHeight(point)<=surface.Definition.oceanHeight+.3)continue;
      var pose=new FramePose{body=actor.body,x=point.x,y=point.y,z=point.z,yaw=(float)(Next()*360)};if(world.CampReserved(pose,8)||clear!=null&&!clear(pose,4))continue;bool close=false;foreach(var other in world.actors)if(other.pose.Distance(pose)<5){close=true;break;}if(close)continue;
      var biome=surface.SampleBiome(PlanetPrecisionPolicy.Direction(point));bool life=surface.Definition.BreathableAt((float)(point.Magnitude-surface.Definition.radius));bool forest=biome==Biome.TemperateForest||biome==Biome.TemperateRainforest||biome==Biome.Rainforest||biome==Biome.SeasonalForest||biome==Biome.BorealForest;bool desert=biome==Biome.HotDesert||biome==Biome.ColdDesert||biome==Biome.Glacier;double choice=Next();string kind;
      if(!life||desert)kind=choice<.6?"pebbles":choice<.78?"stone-node":choice<.87?"iron-node":choice<.95?"copper-node":"sulfur-node";
      else if(choice<(forest?.6:.1))kind=Next()<.12?"stump":biome==Biome.BorealForest?"pine-tree":biome==Biome.Rainforest||biome==Biome.SeasonalForest?"palm-tree":"oak-tree";
      else if(choice<.7)kind="kindling-bush";else if(choice<.77)kind="berry-bush";else if(choice<.8)kind="fruit-bush";else if(choice<.86)kind=Next()<.33?"carrot-plant":Next()<.5?"potato-plant":"cabbage-plant";else if(choice<.9)kind="pebbles";else if(choice<.94)kind="stone-node";else if(choice<.96)kind="iron-node";else if(choice<.975)kind="copper-node";else if(choice<.985)kind="sulfur-node";else kind=Next()<.5?"deer":Next()<.5?"rabbit":Next()<.7?"wolf":"bear";
      var definition=SurvivalNatureCatalogue.Definitions[kind];
      if(roads?.Covers(point,(float)Math.Max(.5,definition.radius))==true)continue;
      if(definition.animal){if(roads?.WithinSettlement(point)==true||towerDepth?.Invoke(point)>0||pose.Distance(actor)<35||chunk.nodes.Exists(p=>SurvivalNatureCatalogue.Definitions[p.kind].animal))continue;}
      else if(chunk.nodes.Exists(p=>p.pose.Distance(pose)<(definition.tool=="axe"?5:2)))continue;
      chunk.nodes.Add(new SurvivalNatureNode{id=world.nextId+chunk.nodes.Count,kind=kind,pose=pose,home=pose,health=definition.health,remaining=definition.supply});
     }
    }
    authority.InitializeNatureChunk(chunk);if(++made>=budget)return made;
   }return made;
  }
  internal static double RayDistance(SurvivalNatureNode node,Double3 eye,Vector3 direction){var def=SurvivalNatureCatalogue.Definitions[node.kind];if(node.stage==2)return double.PositiveInfinity;double height=node.stage==1?.6:def.height;double radius=node.kind=="pebbles"?.35:Math.Max(.35,def.radius);var up=PlanetPrecisionPolicy.Direction(new Double3(node.pose.x,node.pose.y,node.pose.z));var center=new Double3(node.pose.x,node.pose.y,node.pose.z)+new Double3(up)*Math.Min(height*.6,1.2);var delta=center-eye;double along=delta.x*direction.x+delta.y*direction.y+delta.z*direction.z;if(along<0)return double.PositiveInfinity;double perpendicular=delta.x*delta.x+delta.y*delta.y+delta.z*delta.z-along*along;if(perpendicular>radius*radius)return double.PositiveInfinity;return Math.Max(0,along-Math.Sqrt(Math.Max(0,radius*radius-perpendicular)));}
 }
}
