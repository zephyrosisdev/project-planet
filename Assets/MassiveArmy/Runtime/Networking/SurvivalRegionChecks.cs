#if UNITY_EDITOR || UNITY_SERVER
using System;
using MassiveArmy.Industrial;
using MassiveArmy.Planetary;
using UnityEngine;
namespace MassiveArmy.Networking {
    public sealed partial class SurvivalNetworkSession {
        internal static void RunRegionChecks(Action<bool,string> check){
            var go=new GameObject("Headless region transition fixture");var session=go.AddComponent<SurvivalNetworkSession>();IndustrialAuthority store=null;
            try{
                session.Config=new SurvivalServerConfig{worldId="region-native",instanceId="native-owner"};session.universe=SurvivalUniverse.Create(session.Config.worldId,session.Config.instanceId,73129,ServerDefinition(73129));session.universe.Advance(123);
                int target=session.universe.Bodies[1].bodyId;foreach(int body in new[]{1,target})session.surfaces.Add(body,session.universe.Surface(body));
                var local=new Double3(0,session.universe.Definition(target).radius+500,0);var absolute=local;var velocity=new Double3(3,4,5);session.universe.Reframe(target,1,ref absolute,ref velocity);
                var world=new IndustrialWorld{multiplayer=new SurvivalSessionState{worldId=session.Config.worldId,instanceId=session.Config.instanceId}};store=new IndustrialAuthority(world);session.authority=store;var actor=world.Register(77,new FramePose{body=1,x=absolute.x,y=absolute.y,z=absolute.z});
                var ship=new SurvivalShipState{entity=997,owner=77,pose=actor.pose,landed=false,rotationW=1};var physics=new PlanetShipSimulationSnapshot{pose=new SpacePose{position=absolute,linearVelocity=velocity,rotation=Quaternion.identity},assist=false};ship.physics=JsonUtility.ToJson(physics);world.multiplayer.ships.Add(ship);
                var record=new SurvivalPlayerRecord{actor=77,attachedShip=ship.entity,interiorWalking=true,interiorPose=new FramePose{body=1,frame=ship.entity,x=3,y=-3.95,z=-20}};world.multiplayer.players.Add(record);
                var peer=new Peer{record=record,motion=new SurvivalMotion{actor=77,ship=ship,interior=true,epoch=10,pose=record.interiorPose}};peer.actions.Enqueue(new SurvivalAction{epoch=10});peer.input.Enqueue(new SurvivalInput{sequence=1,y=1},0,30);session.peers.Add(1,peer);
                world.respawnPoints.Add(new RespawnPoint{id=9,owner=77,pose=record.interiorPose});world.droppedItems.Add(new DroppedInventory{id=10,pose=record.interiorPose});
                session.TransitionShipRegion(ship);var result=JsonUtility.FromJson<PlanetShipSimulationSnapshot>(ship.physics);
                check(ship.pose.body==target&&(SurvivalVehicleSimulation.Position(ship.pose)-local).Magnitude<.01&&(result.pose.linearVelocity-new Double3(3,4,5)).Magnitude<1e-6,"Server region handoff preserves absolute position and velocity in the destination body's canonical frame");
                check(peer.motion.epoch==11&&peer.actions.Count==0&&peer.input.Next().y==0&&peer.motion.pose.frame==ship.entity&&peer.motion.pose.body==target&&record.interiorPose.x==3,"A region handoff invalidates old inputs and actions while retaining ship-local passenger coordinates");
                check(world.respawnPoints[0].pose.body==target&&world.droppedItems[0].pose.body==target&&world.respawnPoints[0].pose.frame==ship.entity,"Ship-local respawn points and recoverable death containers follow the stable parent into its destination region");
                var parked=ship.Copy();parked.entity=998;parked.pose=new FramePose{body=1,x=0,y=session.universe.Definition(1).radius+1000000};parked.physics=JsonUtility.ToJson(new PlanetShipSimulationSnapshot{pose=new SpacePose{position=SurvivalVehicleSimulation.Position(parked.pose),rotation=Quaternion.identity},assist=false});world.multiplayer.ships.Add(parked);var sleeping=parked.physics;session.StepServerShips(1f/30);
                check(parked.physics==sleeping,"Unoccupied distant regions allocate no detailed ship simulation while occupied planets remain independently owned");
                peer.regionBody=1;session.PublishRegion(1,peer,target);check(peer.regionBody==target&&peer.visible.Count==0,"Region changes restart per-client subscriptions without transferring simulation ownership");
                CheckProgradeAfterJump(session.universe,check);
            }finally{session.authority=null;store?.Dispose();session.DisposeUniverse();DestroyImmediate(go);}
        }

        static void CheckProgradeAfterJump(SurvivalUniverse universe,Action<bool,string> check){
            var galaxy=universe.Galaxy;
            var home=universe.Definition(1);
            int homeSystem=galaxy.Nodes[galaxy.NodeFor(home)].system;
            var destination=Array.Find(universe.Bodies,b=>galaxy.Nodes[galaxy.NodeFor(b)].system!=homeSystem);
            check(destination!=null,"Prograde regression fixture has a destination in another system");

            var localPosition=new Double3(0,destination.radius+500.125,0);
            var localVelocity=new Double3(3.125,-.5,12);
            var departurePosition=localPosition;
            var departureVelocity=localVelocity;
            universe.Reframe(destination.bodyId,home.bodyId,ref departurePosition,ref departureVelocity);
            using var inbound=new PlanetSpacecraft(home,null,(a,b,q)=>true,galaxy,universe.Bodies);
            using var arrived=new PlanetSpacecraft(destination,null,(a,b,q)=>true,galaxy,universe.Bodies);
            inbound.RestoreSimulation(new PlanetShipSimulationSnapshot{pose=new SpacePose{position=departurePosition,linearVelocity=departureVelocity,rotation=Quaternion.identity}});
            arrived.RestoreSimulation(new PlanetShipSimulationSnapshot{pose=new SpacePose{position=localPosition,linearVelocity=localVelocity,rotation=Quaternion.identity}});
            inbound.FlightReference(out _,out var before,out _,out var beforeName);
            arrived.FlightReference(out _,out var after,out _,out var afterName);
            check(beforeName==afterName&&(before-after).Magnitude<1e-7&&
                PlanetFlightInstrumentMath.TryProgradeDirection(before,Quaternion.identity,out var beforeDirection)&&
                PlanetFlightInstrumentMath.TryProgradeDirection(after,Quaternion.identity,out var afterDirection)&&
                (beforeDirection-afterDirection).sqrMagnitude<1e-10f,
                "The cockpit uses the same destination-relative prograde before and after a distant system handoff");

            int node=galaxy.NodeFor(destination);
            galaxy.Current[node]=new CelestialState{position=new Double3(1e20,1e20,-1e20),velocity=new Double3(1e17,1e17,1e17)};
            arrived.FlightReference(out var preciseRadial,out var preciseVelocity,out _,out _);
            check((preciseRadial-localPosition).Magnitude==0&&(preciseVelocity-localVelocity).Magnitude==0,
                "A distant frame preserves small local altitude and velocity offsets");
            check(PlanetFlightInstrumentMath.TryProgradeDirection(new Double3(1e24,0,1e24),Quaternion.Euler(0,45,0),out var forward)&&
                (forward-Vector3.forward).sqrMagnitude<1e-10f&&
                !PlanetFlightInstrumentMath.TryProgradeDirection(new Double3(.25,0,0),Quaternion.identity,out _),
                "Prograde normalizes before converting to floats and hides for near-zero speed");
        }
    }
}
#endif
