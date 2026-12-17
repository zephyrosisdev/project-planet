#if UNITY_EDITOR || UNITY_SERVER
using System;
using MassiveArmy.Industrial;
using MassiveArmy.Planetary;
using UnityEngine;
namespace MassiveArmy.Networking {
 public sealed partial class SurvivalNetworkSession {
  internal static void RunNatureChecks(Action<bool,string> check){
   var definition=ScriptableObject.CreateInstance<PlanetDefinition>();definition.bodyId=1;definition.radius=10000;definition.terrainHeight=0;definition.oceanHeight=-35;definition.stampTerrain=false;
   var go=new GameObject("Nature authority fixture");var session=go.AddComponent<SurvivalNetworkSession>();var world=new IndustrialWorld{multiplayer=new SurvivalSessionState()};var store=new IndustrialAuthority(world);session.authority=store;session.Config=new SurvivalServerConfig();var surface=new PlanetSurface(definition);session.surfaces.Add(1,surface);
   try{
    var actor=world.Register(1,new FramePose{body=1,y=10000.05});actor.inventory.items.Clear();actor.inventory.EnableSlots(40);actor.inventory.Add("hunting-rifle#native",1);actor.inventory.Add("ammo-rifle",3);actor.inventory.activeSlot=actor.inventory.items.Find(i=>i.item=="hunting-rifle#native").slot;var record=new SurvivalPlayerRecord{actor=1,identity="nature-fixture"};world.multiplayer.players.Add(record);var peer=new Peer{record=record,motion=new SurvivalMotion{actor=1,pose=actor.pose,forwardZ=1}};
    int meshes=Resources.FindObjectsOfTypeAll<Mesh>().Length,materials=Resources.FindObjectsOfTypeAll<Material>().Length,cameras=Resources.FindObjectsOfTypeAll<Camera>().Length;
    var wolf=new SurvivalNatureNode{id=world.nextId,kind="wolf",pose=new FramePose{body=1,y=10000.05,z=3},home=new FramePose{body=1,y=10000.05,z=3},health=100,remaining=1};store.InitializeNatureChunk(new SurvivalNatureChunk{key="fixture",nodes={wolf}});
    var weapon=PersonalItemCatalogue.Load().Find("hunting-rifle");var eye=new Double3(0,10000.9,0);var direction=new Double3(0,0,1);
    check(session.NatureShot(peer,1,weapon,eye,direction,250,out bool handled)==null&&handled&&wolf.health==25&&actor.inventory.Count("ammo-rifle")==2,"Server-owned aim resolves animal hits using catalogue damage and ammunition");
    check(session.NatureShot(peer,2,weapon,eye,direction,250,out handled)!=null&&wolf.health==25,"Animal shots share the authoritative weapon cooldown");
    world.multiplayer.serverTick=100;session.serverContacts.Put(new SurvivalContacts.Shape{id=80000,body=1,origin=new Double3(0,10000,1.5),rotation=Quaternion.identity,radius=3,solids=new[]{BuildSolid.Box(-2,2,-.05f,.05f,0,3)}});
    check(session.NatureShot(peer,2,weapon,eye,direction,250,out handled)==null&&wolf.health==25&&actor.inventory.Count("ammo-rifle")==1,"A constructed obstacle prevents hunting damage through walls while spending the fired round");session.serverContacts.Clear();world.multiplayer.serverTick=200;
    check(session.NatureShot(peer,3,weapon,eye,direction,250,out handled)==null&&wolf.stage==1,"A lethal authoritative animal hit enters carcass state");
    actor.inventory.Add("hunting-knife",1);actor.inventory.activeSlot=actor.inventory.items.Find(i=>i.item=="hunting-knife").slot;world.multiplayer.serverTick=200;var knife=PersonalItemCatalogue.Load().Find("hunting-knife");check(session.NatureShot(peer,4,knife,eye,direction,3,out handled)==null&&wolf.stage==2&&actor.inventory.Count("raw-meat")==4,"Server aim and reach validate carcass harvesting before inventory rewards");
    var tree=new SurvivalNatureNode{id=world.nextId,kind="oak-tree",pose=new FramePose{body=1,y=10000,z=8},home=new FramePose{body=1,y=10000,z=8},health=100,remaining=60};store.InitializeNatureChunk(new SurvivalNatureChunk{key="tree-fixture",nodes={tree}});var contacts=new SurvivalContacts();contacts.Put(NatureContact(tree));check(contacts.RayBlocked(1,eye,new Double3(0,10000.9,12))&&!contacts.RayBlocked(2,eye,new Double3(0,10000.9,12)),"Tree trunk CPU contacts block movement rays only on their own planet");tree.stage=2;check(NatureContact(tree)==null,"Exhausted resources release their CPU collision shapes");
    var moving=new SurvivalNatureNode{id=world.nextId,kind="deer",pose=new FramePose{body=1,y=10000.05,z=6},home=new FramePose{body=1,y=10000.05,z=6},health=70,remaining=1};store.InitializeNatureChunk(new SurvivalNatureChunk{key="rewind",nodes={moving}});session.clock.Advance(.1,30,()=>{});long viewed=session.clock.Tick;var old=moving.pose;session.CaptureNatureHistory();moving.pose.x=4;session.clock.Advance(.1,30,()=>{});session.CaptureNatureHistory();check(session.NatureAt(moving,viewed).Distance(old)<.000001,"Bounded animal history retains canonical positions at the client snapshot tick");
    actor.inventory.Add("ammo-rifle",1);actor.inventory.activeSlot=actor.inventory.items.Find(i=>i.item=="hunting-rifle#native").slot;world.multiplayer.serverTick=1000;check(session.NatureShot(peer,6,weapon,eye,direction,250,out handled,viewed)==null&&moving.stage==1,"Animal hit testing rewinds presentation delay without accepting client damage or target IDs");check(session.FireWeapon(peer,7,session.clock.Tick+1)!=null,"Future view ticks cannot extend the hunting rewind window");
    SurvivalNatureRuntime.GenerateNear(store,surface,actor.pose,73129,budget:2);check(world.natureChunks.Count==5&&world.natureNodes.Count>2,"Occupied terrain regions generate bounded deterministic nature chunks");int nodes=world.natureNodes.Count;
    SurvivalNatureRuntime.GenerateNear(store,surface,actor.pose,73129,budget:1);check(world.natureChunks.Count==6&&world.natureNodes.Count>=nodes,"Generation retains existing stable resource identities rather than reseeding harvested areas");
    var sterile=new IndustrialWorld();using(var barren=new IndustrialAuthority(sterile)){definition.breathable=false;SurvivalNatureRuntime.GenerateNear(barren,surface,actor.pose,73129,budget:2);check(sterile.natureNodes.TrueForAll(n=>!SurvivalNatureCatalogue.Definitions[n.kind].animal&&SurvivalNatureCatalogue.Definitions[n.kind].tool!="axe"&&n.kind!="berry-bush"),"Airless regions generate minerals rather than forests, food or wildlife");}
    var terrain=SurvivalSettlementTerrain.Capture(definition);
    var settings=new SurvivalSettlementSettings{settlementCount=0};
    var token=System.Threading.CancellationToken.None;
    var atlas=SurvivalSettlementAtlas.Generate(terrain,settings,token);
    var route=new SurvivalTransportRoute(0,1,1,SurvivalRouteClass.Motorway,
         new[]{new Vector3(-.15f,1,0).normalized,new Vector3(.15f,1,0).normalized},new[]{false});
    var roads=new SurvivalRoadReservation(SurvivalRoadIndex.Build(new[]{route},terrain,token),atlas,settings);
    check(roads.Covers(new Double3(60,10000,8),.75f)&&!roads.Covers(new Double3(60,10000,30),.75f),
        "Highway reservations include shoulders and leave nearby ground available");
    var legacyOnRoad=tree.Copy();legacyOnRoad.home=new FramePose{body=1,x=50,y=10000,z=1};
    check(!new SurvivalNatureRuntime.RoadNodeVisibility().Allows(legacyOnRoad,roads)&&legacyOnRoad.home.z==1,
        "A saved resource overlapping a road is suppressed without relocating its record");
    using(var roadWorld=new IndustrialAuthority(new IndustrialWorld()))
    {
        SurvivalNatureRuntime.GenerateNear(roadWorld,surface,actor.pose,73129,budget:8,roads:roads);
        check(roadWorld.World.natureNodes.Count>0&&roadWorld.World.natureNodes.TrueForAll(node=>
            !roads.Covers(new Double3(node.pose.x,node.pose.y,node.pose.z),(float)Math.Max(.5,SurvivalNatureCatalogue.Definitions[node.kind].radius))),
            "Authoritative nature generation keeps resource footprints outside roads");
    }
    check(Resources.FindObjectsOfTypeAll<Mesh>().Length==meshes&&Resources.FindObjectsOfTypeAll<Material>().Length==materials&&Resources.FindObjectsOfTypeAll<Camera>().Length==cameras,"Headless resource generation, hunting and contacts allocate no render meshes, materials or cameras");
   }finally{session.authority=null;store.Dispose();session.serverContacts.Clear();DestroyImmediate(go);DestroyImmediate(definition);}
  }
 }
}
#endif
