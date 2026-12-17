#if UNITY_EDITOR || UNITY_SERVER
using System;
using MassiveArmy.Industrial;
using MassiveArmy.Planetary;
using UnityEngine;
namespace MassiveArmy.Networking {
    public sealed partial class SurvivalNetworkSession {
        internal static void RunShipRecallChecks(Action<bool,string> check){
            int meshes=Resources.FindObjectsOfTypeAll<Mesh>().Length,cameras=Resources.FindObjectsOfTypeAll<Camera>().Length;
            var go=new GameObject("Headless ship recall fixture");var session=go.AddComponent<SurvivalNetworkSession>();var definition=ServerDefinition(73129);definition.radius=10000;definition.terrainHeight=0;definition.stampTerrain=false;definition.oceanHeight=-35;
            var world=new IndustrialWorld{multiplayer=new SurvivalSessionState{worldId="recall-native"}};var store=new IndustrialAuthority(world);session.authority=store;session.Config=new SurvivalServerConfig{proxyRadius=100};session.surfaces.Add(1,new PlanetSurface(definition));
            try{
                var actor=world.Register(1,new FramePose{body=1,y=10000.05});var record=new SurvivalPlayerRecord{actor=1,identity="recall-owner"};world.multiplayer.players.Add(record);var peer=new Peer{record=record,motion=new SurvivalMotion{actor=1,pose=actor.pose}};session.peers.Add(1,peer);
                var guest=new SurvivalPlayerRecord{actor=2,identity="recall-guest"};world.multiplayer.players.Add(guest);world.Register(2,new FramePose{body=1,y=-10000});var crew=new Peer{record=guest,motion=new SurvivalMotion{actor=2}};
                var layout=ShipModules.Starter(1);world.ships.Add(layout);var ship=new SurvivalShipState{entity=layout.id,owner=1,landed=false,pose=new FramePose{body=1,x=2000,y=12000},physics=JsonUtility.ToJson(new PlanetShipSimulationSnapshot{pose=new SpacePose{position=new Double3(2000,12000,0),rotation=Quaternion.identity},orbitHold=true})};world.multiplayer.ships.Add(ship);
                RunTerrainSkimLandingChecks(layout,check);
                check(session.RecallShip(crew,ship.entity)!=null,"Only the authenticated owner can call a ship");
                guest.attachedShip=ship.entity;check(session.RecallShip(peer,ship.entity)!=null,"Disconnected passengers also prevent remote ship recall");guest.attachedShip=0;
                ship.dockedStation=99;check(session.RecallShip(peer,ship.entity)!=null,"Recall cannot steal a ship from a station berth");ship.dockedStation=0;
                ship.pose.body=2;check(session.RecallShip(peer,ship.entity)!=null,"Recall rejects cross-planet travel");ship.pose.body=1;
                actor.pose.y+=20;check(session.RecallShip(peer,ship.entity)!=null,"An airborne owner cannot request a surface landing");actor.pose.y-=20;
                ship.landed=true;store.EnsureDroids(ship);
                var droidLaunch=SurvivalDroidFlight.Launch(ship,0);
                check(store.OrderDroid(1,ship,0,"hunt",droidLaunch)==null,"A remote landed ship can have an active hunting job");
                check(session.RecallShip(peer,ship.entity)?.Contains("F8")==true&&ship.recallReadyTick==0,
                    "Droids block ship recall before landing search or recall cooldown");
                check(session.DroidAction(peer,new SurvivalAction{kind="droid-order",entity=ship.entity,item="return"})==null,
                    "The owner can recall deployed droids from the ship recall destination");
                session.UpdateDroids();
                check(!world.DroidBay(ship.entity).Deployed,"The droid returns and clears the ship recall interlock");
                ship.landed=false;
                var start=ship.pose;check(session.RecallShip(peer,ship.entity)==null&&ship.recalling&&ship.autoFlight&&!ship.landed&&ship.pose.Distance(start)==0,"Recall plans a server-selected landing without teleporting the ship");
                check(session.RecallShip(peer,ship.entity)!=null&&session.CancelShipRecall(crew,ship.entity)!=null,"Repeated recalls and non-owner cancellation are rejected");
                var planned=JsonUtility.FromJson<PlanetShipSimulationSnapshot>(ship.physics);check(!planned.orbitHold&&!planned.rotationLocked&&planned.recallActive&&planned.recallDestination.Magnitude>10008,"Recall releases orbital hold and persists a supported landing destination");
                var caller=actor.pose;actor.pose=new FramePose{body=1,x=planned.recallDestination.x,y=planned.recallDestination.y,z=planned.recallDestination.z};check(!session.RecallPathClear(ship,planned.recallDestination,planned.recallDestination,0),"Players entering the landing footprint block recall instead of being crushed");actor.pose=caller;
                using(var shortcut=new PlanetSpacecraft(definition,layout,(a,b,q)=>true)){
                    var far=new PlanetShipSimulationSnapshot{pose=new SpacePose{position=new Double3(0,200000,0),rotation=Quaternion.identity},gear=true,assist=true};shortcut.RestoreSimulation(far);
                    check(!shortcut.BeginRecallShortcut(planned.recallDestination,planned.recallRotation,10000,p=>false)&&(shortcut.Pose.position-far.pose.position).Magnitude<.01,"Recall shortcut preserves the original ship when every nearby approach is occupied");
                    check(shortcut.BeginRecallShortcut(planned.recallDestination,planned.recallRotation,10000,p=>true)&&(shortcut.Pose.position-planned.recallDestination).Magnitude<601&&shortcut.AutoFlightActive&&!shortcut.Landed,"A distant recall relocates only to a clear nearby approach and retains a real landing phase");
                    for(int step=0;step<500&&shortcut.AutoFlightActive;step++)shortcut.StepSimulation(1f/30,Vector3.zero,Vector3.zero,false,false,false,false,false);
                    check(shortcut.Landed&&(shortcut.Pose.position-planned.recallDestination).Magnitude<.01,"Shortened recall completes the validated landing without a long global cruise");
                }
                double maxStep=0;bool restarted=false;
                for(int i=0;i<6000&&ship.recalling;i++){
                    var before=ship.pose;session.simulationStep++;session.StepServerShips(1f/30);maxStep=Math.Max(maxStep,ship.pose.Distance(before));
                    if(i==50){var restored=IndustrialAuthority.Restore(IndustrialAuthority.Snapshot(world));check(restored.multiplayer.ships[0].recalling&&JsonUtility.FromJson<PlanetShipSimulationSnapshot>(restored.multiplayer.ships[0].physics).recallActive,"Checkpoint recovery includes an in-flight recall route");session.DisposeShipSimulations();restarted=true;}
                }
                check(restarted&&ship.landed&&!ship.recalling&&!ship.autoFlight&&maxStep<=session.Config.shipRecallSpeed/30+.1,"Recall continues beyond AOI and across simulation reconstruction, then lands with bounded per-tick travel");
                check(ship.pose.Distance(actor.pose)>100&&ship.pose.Distance(actor.pose)<800,"Recall lands near the caller with room for the hull and boarding ramp");
                check((SurvivalVehicleSimulation.Position(ship.pose)-planned.recallDestination).Magnitude<.01,"Recall finishes at its validated canonical landing destination");
                var shipSimulation=session.GetShipSimulation(ship,layout,definition);ship.landed=false;var airborne=shipSimulation.ship.CaptureSimulation();airborne.landed=false;airborne.pose.position=new Double3(1000,12000,0);shipSimulation.ship.RestoreSimulation(airborne);check(shipSimulation.ship.BeginRecall(planned.recallDestination,planned.recallRotation,1000),"A new recall can be planned after arrival");CaptureShip(ship,shipSimulation);
                check(session.CancelShipRecall(peer,ship.entity)==null&&!ship.recalling&&!ship.autoFlight,"Owner cancellation clears the persisted flight job");
                using(var blocked=new PlanetSpacecraft(definition,layout,(a,b,q)=>false)){blocked.RestoreSimulation(airborne);blocked.BeginRecall(planned.recallDestination,planned.recallRotation,1000);blocked.StepSimulation(1f/30,Vector3.zero,Vector3.zero,false,false,false,false,false);var stopped=blocked.CaptureSimulation();check(!stopped.recallActive&&!stopped.autoFlight&&(stopped.pose.position-airborne.pose.position).Magnitude==0,"A blocked recall stops at its last safe pose");}
                check(meshes==Resources.FindObjectsOfTypeAll<Mesh>().Length&&cameras==Resources.FindObjectsOfTypeAll<Camera>().Length,"Recall authority creates no render resources");
            }finally{session.DisposeShipSimulations();session.authority=null;store.Dispose();DestroyImmediate(go);DestroyImmediate(definition);}
        }

        static void RunTerrainSkimLandingChecks(ShipAssembly layout,Action<bool,string> check){
            var planet=ScriptableObject.CreateInstance<PlanetDefinition>();
            planet.radius=10375902;planet.terrainHeight=0;planet.oceanHeight=-100;planet.stampTerrain=false;
            try{
                bool pathClear=true;
                using var ship=new PlanetSpacecraft(planet,layout,(_,_,_)=>pathClear);
                const float dt=1f/30;
                var start=new PlanetShipSimulationSnapshot{pose=new SpacePose{position=new Double3(0,planet.radius+5d,0),rotation=Quaternion.identity}};
                void Step(bool land=false)=>ship.StepSimulation(dt,Vector3.zero,Vector3.zero,false,false,false,false,land);
                ship.RestoreSimulation(start);
                Step();
                check(!ship.Landed&&Math.Abs(ship.GroundClearance-5)<.01,"Manual flight keeps a gear-up hull above the terrain");
                Step(true);
                check(ship.AutoFlightActive&&ship.GearDeployed&&ship.GroundClearance>5,"Space starts a rising landing approach from the gear-up terrain floor");
                for(int tick=0;tick<240&&ship.AutoFlightActive;tick++)Step();
                check(ship.Landed&&!ship.AutoFlightActive&&Math.Abs(ship.GroundClearance-8.3)<.01,"The skim recovery completes a landing at large-planet scale");

                ship.RestoreSimulation(start);
                Step(true);var safePose=ship.Pose.position;pathClear=false;Step();
                check(!ship.AutoFlightActive&&!ship.Landed&&(ship.Pose.position-safePose).Magnitude<.001,"A new obstruction stops the skim recovery at the last safe pose");
                pathClear=true;var fast=start.pose;fast.linearVelocity=new Double3(200,0,0);start.pose=fast;ship.RestoreSimulation(start);
                Step(true);
                check(!ship.AutoFlightActive&&!ship.Landed,"The skim recovery still rejects excessive landing speed");
            }finally{DestroyImmediate(planet);}
        }
    }
}
#endif
