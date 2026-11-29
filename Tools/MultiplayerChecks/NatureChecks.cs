using System;
using System.IO;
using MassiveArmy.Industrial;
internal static class NatureChecks {
 internal static void Run(Action<bool,string> check){
  var world=new IndustrialWorld();var actor=world.Register(1,new FramePose{body=1,y=10000});actor.inventory.items.Clear();actor.inventory.EnableSlots(40);actor.inventory.Add("stone-axe",1);actor.inventory.activeSlot=actor.inventory.items[0].slot;
  string path=Path.GetFullPath("TestResults/Multiplayer/nature-domain-"+Guid.NewGuid().ToString("N")+".xml");var tree=new SurvivalNatureNode{id=world.nextId,kind="oak-tree",pose=actor.pose,home=actor.pose,health=100,remaining=60};
  using(var authority=new IndustrialAuthority(world,path)){
   authority.Save();authority.InitializeNatureChunk(new SurvivalNatureChunk{key="1:0:40:0",nodes={tree}});check(world.Nature(tree.id)==tree&&world.natureChunks.Count==1,"Nature chunk initialization uses stable IDs and the existing journal");
   var command=new IndustrialCommand{sequence=1,kind="nature-harvest",target=tree.id};check(authority.Execute(1,command).accepted&&actor.inventory.Count("wood")==15&&tree.remaining==45,"Axe strikes transfer a bounded share of tree resources");
   authority.Execute(1,command);check(actor.inventory.Count("wood")==15&&tree.remaining==45,"Repeated harvest commands cannot duplicate resources");
   check(!authority.Execute(1,new IndustrialCommand{sequence=2,kind="nature-harvest",target=tree.id}).accepted,"Harvest cooldown rejects input flooding");
   authority.Step(5);actor.pose.z=5;check(!authority.Execute(1,new IndustrialCommand{sequence=2,kind="nature-harvest",target=tree.id}).accepted,"Out-of-reach resource harvesting is rejected");actor.pose=tree.pose;
   for(int i=0;i<3;i++){check(authority.Execute(1,new IndustrialCommand{sequence=actor.lastSequence+1,kind="nature-harvest",target=tree.id}).accepted,"A valid timed axe strike is accepted");authority.Step(5);}
   check(tree.stage==1&&tree.remaining==8&&actor.inventory.Count("wood")==60,"A felled tree leaves a separately harvestable stump");
   check(authority.Execute(1,new IndustrialCommand{sequence=actor.lastSequence+1,kind="nature-harvest",target=tree.id}).accepted&&tree.stage==2&&actor.inventory.Count("wood")==68,"Harvesting the stump exhausts its finite extra wood");
  }
  var recovered=IndustrialAuthority.Load(path);check(recovered.natureChunks.Count==1&&recovered.natureNodes[0].stage==2&&recovered.Actor(1).inventory.Count("wood")==68,"Crash recovery replays nature initialization, cooldowns and all finite harvest rewards");
  recovered.Actor(1).pose.z+=50;using(var authority=new IndustrialAuthority(recovered)){for(int i=0;i<6;i++)authority.Step(1000);check(recovered.natureNodes[0].stage==0&&recovered.natureNodes[0].remaining==60,"Resource regrowth advances on the persisted industrial clock");}
  check(SurvivalNatureCatalogue.Tool("stone-axe#owned")=="axe"&&SurvivalNatureCatalogue.Tool("hunting-knife#owned")=="knife","Provenance-tagged tools retain their harvesting role");
  Animals(check);
  actor=recovered.Actor(1);var node=recovered.natureNodes[0];actor.pose=node.pose;actor.inventory.items.Clear();actor.inventory.Add("hunting-knife",1);actor.inventory.activeSlot=actor.inventory.items[0].slot;check(!recovered.Execute(1,new IndustrialCommand{sequence=actor.lastSequence+1,kind="nature-harvest",target=node.id}).accepted,"The wrong equipped tool cannot harvest a tree");
 }
 static void Animals(Action<bool,string> check){
  var w=new IndustrialWorld();var a=w.Register(1,new FramePose{body=1,y=10000});a.inventory.items.Clear();a.inventory.EnableSlots(40);a.inventory.AddAt(0,"hunting-rifle",1,0);a.inventory.Add("ammo-rifle",3);a.inventory.activeSlot=a.inventory.items.Find(i=>i.item=="hunting-rifle").slot;
  var wolf=new SurvivalNatureNode{id=w.nextId,kind="wolf",pose=new FramePose{body=1,y=10000,z=1},home=new FramePose{body=1,y=10000,z=1},health=100,remaining=1};
  string path=Path.GetFullPath("TestResults/Multiplayer/nature-animals-"+Guid.NewGuid().ToString("N")+".xml");
  using(var auth=new IndustrialAuthority(w,path)){
   auth.Save();auth.InitializeNatureChunk(new SurvivalNatureChunk{key="animals",nodes={wolf}});
   w.NatureProject=(n,p)=>p;w.NatureSight=(x,y)=>true;
   auth.Step();check(a.health==90&&wolf.nextAttack==11,"Predators damage nearby on-foot players on the authoritative clock");
   auth.Step(5);check(a.health==90,"Predator attack cooldown cannot be accelerated by simulation calls");
   w.NatureSight=(x,y)=>false;auth.Step(10);check(a.health==90,"Predator attacks respect contact occlusion");
   a.networkAbsent=true;auth.Step(20);check(a.health==90,"Predators ignore disconnected characters");a.networkAbsent=false;
   check(auth.StrikeNature(1,wolf.id,1,"hunting-rifle","ammo-rifle",75,250,w.tick+10)==null&&a.inventory.Count("ammo-rifle")==2&&wolf.health==25,"Animal damage and one ammunition debit share one journal receipt");
   string crash=path+".shot.xml";File.Copy(path,crash,true);using(var journal=File.Open(path+".journal",FileMode.Open,FileAccess.Read,FileShare.ReadWrite))using(var copy=File.Create(crash+".journal"))journal.CopyTo(copy);var shot=IndustrialAuthority.Load(crash);check(shot.Actor(1).inventory.Count("ammo-rifle")==2&&shot.Nature(wolf.id).health==25&&shot.Actor(1).playerCombatSequence==1,"An interrupted checkpoint replays animal damage, ammunition and attack sequence atomically");
   check(auth.StrikeNature(1,wolf.id,1,"hunting-rifle","ammo-rifle",75,250,w.tick+10)!=null&&a.inventory.Count("ammo-rifle")==2,"Replayed animal attacks cannot consume ammunition or repeat damage");
   check(auth.StrikeNature(1,wolf.id,2,"hunting-rifle","ammo-rifle",75,250,w.tick+10)!=null,"Wildlife weapon cooldown rejects command flooding");auth.Step(10);
   check(auth.StrikeNature(1,wolf.id,2,"hunting-rifle","ammo-rifle",75,250,w.tick+10)==null&&wolf.stage==1&&a.inventory.Count("ammo-rifle")==1,"A lethal shot leaves a persistent carcass");
   a.inventory.AddAt(1,"hunting-knife",1,0);auth.Save();auth.SelectInventorySlot(1,1);auth.Step(10);
   long used=a.inventory.Used;a.inventory.capacity=used;check(!auth.Execute(1,new IndustrialCommand{sequence=a.lastSequence+1,kind="nature-harvest",target=wolf.id}).accepted&&wolf.stage==1&&a.inventory.Count("raw-meat")==0,"Full inventory rejects carcass harvesting without consuming its rewards");a.inventory.capacity=2000;
   check(auth.Execute(1,new IndustrialCommand{sequence=a.lastSequence+1,kind="nature-harvest",target=wolf.id}).accepted&&wolf.stage==2&&a.inventory.Count("raw-meat")==4&&a.inventory.Count("hide")==3,"A knife harvests finite meat, hide and bone from a carcass");
  }
  var restored=IndustrialAuthority.Load(path);check(restored.Actor(1).inventory.Count("ammo-rifle")==1&&restored.Actor(1).inventory.Count("raw-meat")==4&&restored.Nature(wolf.id).stage==2&&restored.Actor(1).inventory.activeSlot==1,"Crash replay conserves hunting ammunition and carcass rewards");
  var sheltered=new IndustrialWorld{multiplayer=new SurvivalSessionState()};var occupant=sheltered.Register(1,new FramePose{body=1,y=10000});sheltered.multiplayer.players.Add(new SurvivalPlayerRecord{actor=1,attachedShip=123});var predator=new SurvivalNatureNode{id=sheltered.nextId,kind="bear",pose=new FramePose{body=1,y=10000,z=1},home=new FramePose{body=1,y=10000,z=1},health=220,remaining=1};using(var auth=new IndustrialAuthority(sheltered)){auth.InitializeNatureChunk(new SurvivalNatureChunk{key="shelter",nodes={predator}});sheltered.NatureProject=(n,p)=>p;auth.Step(20);check(occupant.health==100,"Predators do not attack characters safely attached to ships");}
  var passive=new IndustrialWorld();var player=passive.Register(1,new FramePose{body=1,y=10000});var deer=new SurvivalNatureNode{id=passive.nextId,kind="deer",pose=new FramePose{body=1,y=10000,z=5},home=new FramePose{body=1,y=10000,z=5},health=70,remaining=1};
  using(var auth=new IndustrialAuthority(passive)){auth.InitializeNatureChunk(new SurvivalNatureChunk{key="passive",nodes={deer}});passive.NatureProject=(n,p)=>p;auth.Step();check(deer.pose.Distance(player.pose)>5&&player.health==100,"Passive wildlife flees close players without attacking");}

 }
}
