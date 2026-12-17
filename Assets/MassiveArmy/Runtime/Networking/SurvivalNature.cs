using System;
using System.Collections.Generic;
using MassiveArmy.Industrial;
using MassiveArmy.Planetary;
using UnityEngine;
namespace MassiveArmy.Networking {
 public sealed partial class SurvivalNetworkSession {
  readonly Dictionary<long,int> natureContactStages=new Dictionary<long,int>();
  readonly Dictionary<long,SurvivalNatureNode> clientNature=new Dictionary<long,SurvivalNatureNode>();
  SurvivalNatureView natureView;PlanetDevelopment natureViewWorld;long nextNatureGeneration;
  readonly SurvivalNatureRuntime.RoadNodeVisibility natureRoads=new SurvivalNatureRuntime.RoadNodeVisibility();
  bool ServerNatureAllowed(SurvivalNatureNode node)=>natureRoads.Allows(node,
   settlementAuthority.TryGetValue(node.pose.body,out var generation)?generation.Reservation:null);
  static long NatureEntity(long id)=>checked(id*8+7);
  internal static SurvivalContacts.Shape NatureContact(SurvivalNatureNode node){
   var d=SurvivalNatureCatalogue.Definitions[node.kind];if(node.stage==2||d.animal||d.tool=="hand")return null;
   float radius=(float)d.radius,height=(float)(node.stage==1?.65:d.height);if(d.tool=="axe"&&node.stage==0)radius=.3f;
   return new SurvivalContacts.Shape{id=NatureEntity(node.id),body=node.pose.body,origin=new Double3(node.pose.x,node.pose.y,node.pose.z),rotation=SurvivalCampGeneration.Rotation(node.pose),radius=Math.Max(height,radius*2),solids=new[]{BuildSolid.Box(-radius,radius,-radius,radius,0,height)}};
  }
  void UpdateNature(){
   authority.World.NatureVisibility??=ServerNatureAllowed;
   if(authority.World.NatureProject==null)SurvivalNatureRuntime.Bind(authority.World,body=>surfaces.TryGetValue(body,out var s)?s:null,(a,b)=>serverContacts.RayBlocked(a.body,new Double3(a.x,a.y,a.z)+new Double3(PlanetPrecisionPolicy.Direction(new Double3(a.x,a.y,a.z)))*.8,new Double3(b.x,b.y,b.z)+new Double3(PlanetPrecisionPolicy.Direction(new Double3(b.x,b.y,b.z)))*.8),
    (body,point)=>settlementAuthority.TryGetValue(body,out var layout)?layout.WildlifeTowerDepth(point):0,
    home=>settlementAuthority.TryGetValue(home.body,out var generation)&&
      generation.Reservation?.WithinSettlement(new Double3(home.x,home.y,home.z))==true);
   if(clock.Tick>=nextNatureGeneration){nextNatureGeneration=clock.Tick+Config.tickRate;
    if(pendingResourceSpawn.HasValue)SeedResources(pendingResourceSpawn.Value);
    foreach(var peer in peers.Values){var actor=authority.World.Actor(peer.record.actor);if(actor.health<=0||!universe.Owns(actor.pose.body,Config.instanceId)||!surfaces.TryGetValue(actor.pose.body,out var surface))continue;
     if(TryAuthorityRoadReservation(surface.Definition,out var roads)&&peer.record.attachedShip==0&&peer.record.controlledEntity==0)
      SurvivalNatureRuntime.GenerateNear(authority,surface,actor.pose,Config.seed,(p,r)=>ShipPathClear(-1,p.body,new Double3(p.x,p.y,p.z),new Double3(p.x,p.y,p.z),r),1,roads,
       settlementAuthority.TryGetValue(actor.pose.body,out var layout)?layout.WildlifeTowerDepth:null);
    }
   }
   foreach(var n in authority.World.natureNodes){
    if(!ServerNatureAllowed(n)){if(natureContactStages.Remove(n.id))serverContacts.Remove(NatureEntity(n.id));continue;}
    if(!natureContactStages.TryGetValue(n.id,out int stage)||stage!=n.stage){natureContactStages[n.id]=n.stage;var shape=NatureContact(n);if(shape==null)serverContacts.Remove(NatureEntity(n.id));else serverContacts.Put(shape);}
   }
  }
  sealed class NaturePublication {internal SurvivalNatureNode previous;internal string json;}
  readonly Dictionary<long,NaturePublication> naturePublications=new Dictionary<long,NaturePublication>();
  void PublishNature(){foreach(var n in authority.World.natureNodes)if(n.stage!=2&&ServerNatureAllowed(n)){if(!naturePublications.TryGetValue(n.id,out var entry))naturePublications[n.id]=entry=new NaturePublication();var p=entry.previous;if(p==null||p.stage!=n.stage||p.health!=n.health||p.remaining!=n.remaining||p.readyAt!=n.readyAt||p.pose.x!=n.pose.x||p.pose.y!=n.pose.y||p.pose.z!=n.pose.z||p.pose.yaw!=n.pose.yaw){entry.previous=n.Copy();entry.json=JsonUtility.ToJson(n);}AddEntity(NatureEntity(n.id),"nature",n.pose,entry.json,SurvivalNatureCatalogue.Definitions[n.kind].radius);}}

  void ReceiveNature(SurvivalSnapshot packet){foreach(long id in packet.removed)if(id%8==7)clientNature.Remove(id/8);foreach(var e in packet.changed)if(e.kind=="nature"){var n=JsonUtility.FromJson<SurvivalNatureNode>(e.data);clientNature[n.id]=n;var shape=NatureContact(n);if(shape==null)clientContacts.Remove(e.id);else clientContacts.Put(shape);}}
  internal int NatureVisibleNodes=>natureView?.VisibleNodes??0;
  internal double NatureClosestDistance=>natureView?.ClosestDistance??-1;
  internal string NatureHeldName=>natureHeld?.name??"";
  GameObject natureHeld;string natureHeldKey;PlanetDevelopment natureHeldWorld;
  void PresentNatureHeld(){var equipped=latest?.self?.inventory.AtSlot(latest.self.inventory.activeSlot)?.item;if(natureHeldWorld!=clientWorld||natureHeldKey!=equipped){if(natureHeld!=null)Destroy(natureHeld);natureHeldWorld=clientWorld;natureHeldKey=equipped;serverItems??=PersonalItemCatalogue.Load();natureHeld=SurvivalNatureArt.Equip(serverItems.Find(equipped)?.mesh,clientWorld.View.transform);}if(natureHeld!=null)natureHeld.SetActive(latest.self.health>0&&!ClientMenuOpen&&!ChatInputCaptured&&predicted?.vehicle==null&&latest.vitals.controlledShip==0);}
  void PresentNature(){if(clientWorld==null||!clientWorld.Ready)return;if(natureViewWorld!=clientWorld){natureView?.Dispose();natureView=new SurvivalNatureView(clientWorld);natureViewWorld=clientWorld;}natureView.Present(clientNature.Values,Config.testTimeScale);PresentNatureHeld();}
  void DisposeNature(){if(natureHeld!=null)Destroy(natureHeld);natureHeld=null;natureHeldKey=null;natureHeldWorld=null;natureView?.Dispose();natureView=null;natureViewWorld=null;clientNature.Clear();natureContactStages.Clear();natureHistory.Clear();naturePublications.Clear();natureRoads.Clear();pendingResourceSpawn=null;}
  string NaturePrompt(){if(clientWorld==null||ClientMenuOpen||predicted?.ship!=null||predicted?.vehicle!=null)return "";var eye=clientWorld.RenderToBody(clientWorld.View.transform.position);double best=3;SurvivalNatureNode target=null;foreach(var n in clientNature.Values)if(n.pose.body==latest.self.pose.body){double distance=SurvivalNatureRuntime.RayDistance(n,eye,clientWorld.View.transform.forward);if(distance<best){target=n;best=distance;}}if(target==null)return "";var d=SurvivalNatureCatalogue.Definitions[target.kind];return (d.animal&&target.stage==0?"HUNT · ":"F collect / LMB tool · ")+target.kind.Replace('-', ' ').ToUpperInvariant()+(d.tool=="hand"?"":" · "+d.tool.ToUpperInvariant()+" REQUIRED");}
  bool ClientHarvestNature(){if(clientWorld==null)return false;var eye=clientWorld.RenderToBody(clientWorld.View.transform.position);double best=3;SurvivalNatureNode target=null;foreach(var node in clientNature.Values){if(node.pose.body!=latest.self.pose.body)continue;double distance=SurvivalNatureRuntime.RayDistance(node,eye,clientWorld.View.transform.forward);if(distance<best){best=distance;target=node;}}if(target==null)return false;Submit(new SurvivalAction{kind="harvest"});return true;}
  string HarvestNature(Peer peer){var actor=authority.World.Actor(peer.record.actor);var position=new Double3(actor.pose.x,actor.pose.y,actor.pose.z);var up=PlanetPrecisionPolicy.Direction(position);var heading=SurvivalMovement.Tangent(SurvivalMovement.Forward(peer.motion),up);float angle=peer.motion.pitch*Mathf.Deg2Rad;var direction=new Double3((heading*Mathf.Cos(angle)-up*Mathf.Sin(angle)).normalized);var hand=new PersonalItemDefinition{id="",damage=1,range=3,useSeconds=.5f};var error=NatureShot(peer,actor.playerCombatSequence+1,hand,position+new Double3(up)*1.65,direction,3,out bool handled);return handled?error:"No resource within reach";}
  readonly Dictionary<long,Queue<(long tick,FramePose pose)>> natureHistory=new Dictionary<long,Queue<(long,FramePose)>>();
  void CaptureNatureHistory(){foreach(var n in authority.World.natureNodes){if(!SurvivalNatureCatalogue.Definitions[n.kind].animal)continue;if(n.stage!=0){natureHistory.Remove(n.id);continue;}if(!natureHistory.TryGetValue(n.id,out var queue))natureHistory[n.id]=queue=new Queue<(long,FramePose)>();queue.Enqueue((clock.Tick,n.pose));while(queue.Count>Config.tickRate+2)queue.Dequeue();}}
  FramePose NatureAt(SurvivalNatureNode node,long tick){if(tick<=0||!natureHistory.TryGetValue(node.id,out var queue))return node.pose;var result=node.pose;foreach(var entry in queue){if(entry.tick>tick)break;result=entry.pose;}return result;}
  string NatureShot(Peer peer,long sequence,PersonalItemDefinition weapon,Double3 origin,Double3 direction,double limit,out bool handled,long viewTick=0){
   handled=false;var actor=authority.World.Actor(peer.record.actor);if(peer.record.attachedShip!=0||peer.record.controlledEntity!=0)return null;SurvivalNatureNode nearest=null;double distance=limit;
   foreach(var node in authority.World.natureNodes){if(node.pose.body!=actor.pose.body||!ServerNatureAllowed(node))continue;var sample=node;if(viewTick>0&&SurvivalNatureCatalogue.Definitions[node.kind].animal&&node.stage==0){sample=node.Copy();sample.pose=NatureAt(node,viewTick);}double hit=SurvivalNatureRuntime.RayDistance(sample,origin,direction.Float);if(hit<distance){nearest=node;distance=hit;}}
   if(nearest==null)return null;handled=true;var end=origin+direction*distance;
   if(serverContacts.RayBlocked(actor.pose.body,origin,end,NatureEntity(nearest.id))||SurvivalWeaponGeometry.TerrainBlocked(surfaces[actor.pose.body],origin,end))return !string.IsNullOrEmpty(weapon.ammo)?authority.ExecuteSurvivalWeapon(actor.id,0,sequence,actor.inventory.AtSlot(actor.inventory.activeSlot)?.item,weapon.ammo,weapon.damage,weapon.range,authority.World.multiplayer.serverTick+(long)Math.Ceiling(Math.Max(.05,weapon.useSeconds)*Config.tickRate)):"Target is obstructed";
   var def=SurvivalNatureCatalogue.Definitions[nearest.kind];
   if(def.animal&&nearest.stage==0){if(string.IsNullOrEmpty(weapon.id))return "Equip a weapon to hunt wildlife";long cooldown=authority.World.multiplayer.serverTick+(long)Math.Ceiling(Math.Max(.05,weapon.useSeconds)*Config.tickRate);return authority.StrikeNature(actor.id,nearest.id,sequence,actor.inventory.AtSlot(actor.inventory.activeSlot)?.item,weapon.ammo,weapon.damage,weapon.range,cooldown);}
   if(!string.IsNullOrEmpty(weapon.ammo))return "Use the appropriate harvesting tool";
   var result=authority.Execute(actor.id,new IndustrialCommand{kind="nature-harvest",target=nearest.id,sequence=actor.lastSequence+1});return result.accepted?null:result.message;
  }
 }
}
