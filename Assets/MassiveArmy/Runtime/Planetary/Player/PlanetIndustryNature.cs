using System;
using System.Collections.Generic;
using MassiveArmy.Industrial;
using UnityEngine;
namespace MassiveArmy.Planetary {
 internal sealed partial class PlanetIndustry {
  SurvivalNatureView natureView;bool natureBound;double nextNatureGeneration,nextNatureContact;Mesh natureMesh;MeshCollider natureCollider;long natureHash=long.MinValue;Double3 natureAnchor;
  readonly SurvivalNatureRuntime.RoadNodeVisibility natureRoads=new SurvivalNatureRuntime.RoadNodeVisibility();
  Func<SurvivalNatureNode,bool> offlineNatureVisibility;
  bool OfflineNatureAllowed(SurvivalNatureNode node)=>node.pose.body!=world.definition.bodyId||natureRoads.Allows(node,world.SettlementGeneration?.Reservation);
  void UpdateOfflineNature(){
   if(!natureBound){natureBound=true;SurvivalNatureRuntime.Bind(Authority.World,body=>body==world.definition.bodyId?surface:null,(a,b)=>{var from=world.RenderBodyPosition(Body(a))+PlanetPrecisionPolicy.Direction(Body(a))*.8f;var to=world.RenderBodyPosition(Body(b))+PlanetPrecisionPolicy.Direction(Body(b))*.8f;return Physics.Linecast(from,to,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore);},
    (body,point)=>body==world.definition.bodyId?(world.SettlementGeneration?.WildlifeTowerDepth(point)??0):0,
    home=>home.body==world.definition.bodyId&&world.SettlementGeneration?.Reservation?.WithinSettlement(Body(home))==true);}
   Authority.World.NatureVisibility=offlineNatureVisibility??=OfflineNatureAllowed;
   PrepareDepositSites();
   if(!world.Paused&&world.IsFirstPerson&&!world.LocalPlayerDead&&!world.PlayerForValidation.AttachedToShip&&Time.realtimeSinceStartupAsDouble>=nextNatureGeneration&&world.TrySettlementRoadReservation(out var roads)){nextNatureGeneration=Time.realtimeSinceStartupAsDouble+1;SurvivalNatureRuntime.GenerateNear(Authority,surface,actor.pose,world.terrainSeed,(p,r)=>p.Distance(actor.pose)>5&&(world.ShipForValidation==null||(Body(p)-world.ShipForValidation.Pose.position).Magnitude>70)&&!new PlayerBuildAuthority(Authority,body=>body==world.definition.bodyId?surface:null).Overlaps(p.body,Body(p),Rotation(p),new[]{BuildSolid.Box(-4,4,-4,4,0,6)},10),1,roads,
    point=>world.SettlementGeneration?.WildlifeTowerDepth(point)??0);}
   natureView??=new SurvivalNatureView(world);natureView.Present(Authority.World.natureNodes,world.SimulationSpeed,offlineNatureVisibility);
   if(natureCollider!=null&&Time.realtimeSinceStartupAsDouble<nextNatureContact){natureCollider.transform.position=world.RenderBodyPosition(natureAnchor);return;}nextNatureContact=Time.realtimeSinceStartupAsDouble+.1;
   long hash=17;var shapes=new List<Networking.SurvivalContacts.Shape>();foreach(var n in Authority.World.natureNodes)if(n.pose.body==actor.pose.body&&n.pose.Distance(actor.pose)<300&&OfflineNatureAllowed(n)){var shape=Networking.SurvivalNetworkSession.NatureContact(n);if(shape!=null){shapes.Add(shape);hash=unchecked(hash*31+n.id*3+n.stage);}}
   if(natureCollider==null){var go=new GameObject("Nearby nature contacts");go.transform.SetParent(world.transform);natureCollider=go.AddComponent<MeshCollider>();}
   if(hash!=natureHash){natureHash=hash;natureAnchor=Body(actor.pose);var vertices=new List<Vector3>();var triangles=new List<int>();foreach(var shape in shapes)foreach(var solid in shape.solids){int start=vertices.Count,count=solid.polygon.Length;foreach(float h in new[]{solid.bottom,solid.top})foreach(var p in solid.polygon)vertices.Add((shape.origin-natureAnchor).Float+shape.rotation*new Vector3(p.x,h,p.y));for(int i=0;i<count;i++){int j=(i+1)%count;triangles.AddRange(new[]{start+i,start+j,start+count+j,start+i,start+count+j,start+count+i});}for(int i=1;i<count-1;i++)triangles.AddRange(new[]{start,start+i+1,start+i,start+count,start+count+i,start+count+i+1});}natureCollider.sharedMesh=null;if(natureMesh!=null)UnityEngine.Object.Destroy(natureMesh);natureMesh=new Mesh{indexFormat=UnityEngine.Rendering.IndexFormat.UInt32};natureMesh.SetVertices(vertices);natureMesh.SetTriangles(triangles,0);natureMesh.RecalculateBounds();if(vertices.Count>0)natureCollider.sharedMesh=natureMesh;}
   natureCollider.transform.position=world.RenderBodyPosition(natureAnchor);
  }
  internal bool UseNatureItem(PersonalItemDefinition weapon){
   if(!world.IsFirstPerson||world.PlayerForValidation.AttachedToShip)return false;var origin=world.RenderToBody(world.View.transform.position);double distance=Math.Min(4000,weapon.range);SurvivalNatureNode nearest=null;foreach(var n in Authority.World.natureNodes){if(n.pose.body!=actor.pose.body||!OfflineNatureAllowed(n))continue;double hit=SurvivalNatureRuntime.RayDistance(n,origin,world.View.transform.forward);if(hit<distance){distance=hit;nearest=n;}}
   if(nearest==null)return false;var end=origin+new Double3(world.View.transform.forward)*Math.Max(0,distance-.05);if(Networking.SurvivalWeaponGeometry.TerrainBlocked(surface,origin,end)){message="Target is obstructed";return true;}
   // Stop before the target's CPU contact while retaining buildings and other obstacles.
   foreach(var hit in Physics.RaycastAll(world.RenderBodyPosition(origin),world.View.transform.forward,(float)Math.Max(0,distance-.05),Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore))if(hit.collider!=natureCollider){message="Target is obstructed";return true;}
   foreach(var n in Authority.World.natureNodes)if(n.id!=nearest.id&&n.pose.body==actor.pose.body&&OfflineNatureAllowed(n)&&SurvivalNatureRuntime.RayDistance(n,origin,world.View.transform.forward)<distance){message="Target is obstructed";return true;}
   var def=SurvivalNatureCatalogue.Definitions[nearest.kind];if(def.animal&&nearest.stage==0){if(string.IsNullOrEmpty(weapon.id)){message="Equip a weapon to hunt wildlife";return true;}message=Authority.StrikeNature(actor.id,nearest.id,actor.playerCombatSequence+1,actor.inventory.AtSlot(actor.inventory.activeSlot)?.item,weapon.ammo,weapon.damage,weapon.range,Authority.World.tick+(long)Math.Ceiling(weapon.useSeconds*10))??"Hit "+nearest.kind;}
   else if(!string.IsNullOrEmpty(weapon.ammo))message="Use the appropriate harvesting tool";else Execute(Command("nature-harvest",to:nearest.id));return true;
  }
  internal bool InteractNature()=>UseNatureItem(new PersonalItemDefinition{id="",range=3,damage=0,useSeconds=.5f});
  void DisposeOfflineNature(){if(Authority.World.NatureVisibility==offlineNatureVisibility)Authority.World.NatureVisibility=null;natureView?.Dispose();if(natureCollider!=null)UnityEngine.Object.Destroy(natureCollider.gameObject);if(natureMesh!=null)UnityEngine.Object.Destroy(natureMesh);}
 }
}
