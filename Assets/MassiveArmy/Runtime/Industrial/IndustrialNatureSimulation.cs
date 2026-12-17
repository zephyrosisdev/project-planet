using System;
using System.Collections.Generic;
using System.Xml.Serialization;
namespace MassiveArmy.Industrial {
 [Serializable] public sealed class SurvivalNatureMove {public long id,victim,nextAttack;public FramePose pose;public double damage;}
 [Serializable] public sealed class SurvivalNatureFrame {public List<SurvivalNatureMove> moves=new List<SurvivalNatureMove>();}
 public sealed partial class IndustrialWorld {
  [NonSerialized,XmlIgnore] public Func<SurvivalNatureNode,FramePose,FramePose?> NatureProject;
  [NonSerialized,XmlIgnore] public Func<FramePose,bool> NatureAnimalHomeBlocked;
  [NonSerialized,XmlIgnore] public Func<FramePose,FramePose,bool> NatureSight;
  [NonSerialized] Dictionary<long,SurvivalNatureNode> natureIndex;[NonSerialized] int natureIndexCount=-1;
  internal SurvivalNatureNode IndexedNature(long id){if(natureIndex==null||natureIndexCount!=natureNodes.Count){natureIndex=new Dictionary<long,SurvivalNatureNode>();foreach(var n in natureNodes)natureIndex.Add(n.id,n);natureIndexCount=natureNodes.Count;}return natureIndex.TryGetValue(id,out var node)?node:null;}
  internal List<SurvivalNatureFrame> PrepareNatureFrames(int count){
   if(NatureProject==null)return null;var animals=new List<SurvivalNatureNode>();foreach(var n in natureNodes)if(SurvivalNatureCatalogue.Definitions[n.kind].animal&&NatureVisibility?.Invoke(n)!=false)animals.Add(n.Copy());if(animals.Count==0)return null;
   var frames=new List<SurvivalNatureFrame>(count);
   for(int step=0;step<count;step++){long at=tick+step+1;var frame=new SurvivalNatureFrame();
    foreach(var node in animals){var def=SurvivalNatureCatalogue.Definitions[node.kind];if(node.readyAt>0&&node.readyAt<=at){if(NatureRegrowBlocked(node)){node.readyAt=at+100;continue;}node.health=def.health;node.stage=0;node.pose=node.home;node.nextAttack=0;node.readyAt=0;}if(node.stage!=0||node.health<=0)continue;
     IndustrialActor nearest=null;double distance=600;foreach(var actor in actors){if(actor.health<=0||actor.networkAbsent||actor.pose.body!=node.pose.body||actor.pose.frame!=0)continue;var player=multiplayer?.players.Find(p=>p.actor==actor.id);if(player!=null&&(player.attachedShip!=0||player.controlledEntity!=0))continue;double r=node.pose.Distance(actor.pose);if(r<distance){distance=r;nearest=actor;}}
     if(nearest==null)continue;var point=node.pose;double dx,dy,dz;bool alarm=distance<(def.predator?45:14);bool home=node.pose.Distance(node.home)>100;
     if(home){dx=node.home.x-point.x;dy=node.home.y-point.y;dz=node.home.z-point.z;}
     else if(alarm){double sign=def.predator?1:-1;dx=(nearest.pose.x-point.x)*sign;dy=(nearest.pose.y-point.y)*sign;dz=(nearest.pose.z-point.z)*sign;}
     else{double phase=(at/45+node.id*17)*2.399963;dx=Math.Cos(phase);dy=Math.Sin(phase*.37);dz=Math.Sin(phase);}
     double radius=Math.Sqrt(point.x*point.x+point.y*point.y+point.z*point.z);if(radius<1)continue;double ux=point.x/radius,uy=point.y/radius,uz=point.z/radius;double dot=dx*ux+dy*uy+dz*uz;dx-=dot*ux;dy-=dot*uy;dz-=dot*uz;double length=Math.Sqrt(dx*dx+dy*dy+dz*dz);double speed=def.predator&&distance<1.4?0:alarm?def.speed:def.speed*.25;
     if(length>.0001){var desired=point;desired.x+=dx/length*speed*.1;desired.y+=dy/length*speed*.1;desired.z+=dz/length*speed*.1;var projected=NatureProject(node,desired);if(projected.HasValue)node.pose=projected.Value;}
     var move=new SurvivalNatureMove{id=node.id,pose=node.pose,nextAttack=node.nextAttack};
     if(def.predator&&!nearest.GodMode&&distance<=2&&at>=node.nextAttack&&(NatureSight==null||NatureSight(node.pose,nearest.pose))){move.victim=nearest.id;move.damage=node.kind=="bear"?20:10;node.nextAttack=move.nextAttack=at+10;}
     frame.moves.Add(move);
    }frames.Add(frame);
   }return frames;
  }
  internal void ApplyNatureFrame(SurvivalNatureFrame frame){if(frame==null)return;foreach(var move in frame.moves){var node=IndexedNature(move.id);if(node==null||node.stage!=0||node.health<=0)continue;node.pose=move.pose;node.nextAttack=move.nextAttack;if(move.victim!=0){var target=Actor(move.victim);if(target!=null&&target.health>0){target.health=Math.Max(0,target.health-move.damage);target.playerCombatRevision++;}}}}
 }
}
