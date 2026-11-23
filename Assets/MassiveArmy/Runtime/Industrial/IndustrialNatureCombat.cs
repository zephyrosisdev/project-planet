using System;
using System.IO;
namespace MassiveArmy.Industrial {
 [Serializable] public sealed class SurvivalNatureStrike {public long actor,target,sequence,nextTick;public string weapon,ammo;public double damage;}
 public sealed partial class IndustrialAuthority {
  public string StrikeNature(long actorId,long target,long sequence,string weapon,string ammo,double damage,double range,long nextTick){lock(gate){
   var actor=World.Actor(actorId);var node=World.Nature(target);var player=World.multiplayer?.players.Find(p=>p.actor==actorId);long now=World.multiplayer?.serverTick??World.tick;
   if(actor==null||actor.health<=0||World.multiplayer!=null&&player==null||actor.inventory.AtSlot(actor.inventory.activeSlot)?.item!=weapon||sequence<=actor.playerCombatSequence)return "Weapon unavailable";
   if(node==null||node.stage!=0||node.health<=0||!SurvivalNatureCatalogue.Definitions[node.kind].animal||actor.pose.Distance(node.pose)>range+2)return "Animal target unavailable";
   if(!SurvivalServerConfig.Finite(damage)||damage<=0||damage>1000||!SurvivalServerConfig.Finite(range)||range<=0||range>4000||nextTick<=now)return "Invalid attack definition";
   if((player?.nextAttackTick??actor.nextNatureTick)>now)return "Weapon is cooling down";
   if(!string.IsNullOrEmpty(ammo)&&actor.inventory.Count(ammo)<1)return "No ammunition";
   var strike=new SurvivalNatureStrike{actor=actorId,target=target,sequence=sequence,weapon=weapon,ammo=ammo,damage=damage,nextTick=nextTick};Append(new IndustrialJournalEntry{natureStrike=strike});ApplyNatureStrike(World,strike);return null;
  }}
  static void ApplyNatureStrike(IndustrialWorld world,SurvivalNatureStrike strike){var actor=world.Actor(strike.actor)??throw new InvalidDataException("Missing hunter");if(strike.sequence<=actor.playerCombatSequence)return;var node=world.Nature(strike.target)??throw new InvalidDataException("Missing animal");if(!string.IsNullOrEmpty(strike.ammo)&&!actor.inventory.Remove(strike.ammo,1))throw new InvalidDataException("Hunting ammunition overdraw");node.health=Math.Max(0,node.health-strike.damage);if(node.health<=0){node.stage=1;node.readyAt=world.tick+SurvivalNatureCatalogue.Definitions[node.kind].regrow;node.nextAttack=0;world.InvalidateNatureSchedule();}actor.playerCombatSequence=strike.sequence;var player=world.multiplayer?.players.Find(p=>p.actor==actor.id);if(player!=null)player.nextAttackTick=strike.nextTick;else actor.nextNatureTick=strike.nextTick;}
 }
}
