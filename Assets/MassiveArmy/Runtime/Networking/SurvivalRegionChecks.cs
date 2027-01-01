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
                CheckCrossingPresentation(session,world,ship,peer,check);
                CheckWormholeCrossing(session,world,ship,record,peer,check);
                CheckHolePassage(session,world,ship,record,peer,check);
                CheckBlackHoleRecovery(session,world,ship,record,peer,check);
            }finally{session.authority=null;store?.Dispose();session.DisposeUniverse();DestroyImmediate(go);}
        }

        // A mouth must hold still beside a ship that keeps pace with it, at every instant drawn between two steps.
        static void CheckCrossingPresentation(SurvivalNetworkSession session,IndustrialWorld world,SurvivalShipState ship,Peer peer,Action<bool,string> check){
            var galaxy=session.universe.Galaxy;int mouth=galaxy.MouthNodes[0],body=ship.pose.body,home=galaxy.NodeFor(session.universe.Definition(body));double began=galaxy.Time,step=1.0/30;
            var beside=new Double3(400,-300,900);
            SurvivalMotion At(double time,uint sequence){
                session.universe.Advance(time);var place=galaxy.Current[mouth].position+beside-galaxy.Current[home].position;var speed=galaxy.Current[mouth].velocity-galaxy.Current[home].velocity;
                var motion=new SurvivalMotion{actor=77,tick=sequence,sequence=sequence,epoch=1,pose=new FramePose{body=body,x=place.x,y=place.y,z=place.z},ship=new SurvivalShipState{entity=997,owner=77,pilot=77,landed=false,velocityX=speed.x,velocityY=speed.y,velocityZ=speed.z}};
                motion.ship.pose=motion.pose;return motion;
            }
            session.previousRenderState=At(began,100);session.predicted=At(began+step,101);double worst=0,before=0;
            for(int i=0;i<=20;i++){
                session.clientAccumulator=(float)(step*i/20.0);float fraction=session.clientAccumulator*session.Config.tickRate;
                var view=SurvivalClientPresentation.Sample(session.previousRenderState,session.predicted,fraction,Vector2.zero,default);
                double Error(double time){session.universe.Advance(time);return (SurvivalVehicleSimulation.Position(view.ship.pose)+galaxy.Current[home].position-galaxy.Current[mouth].position-beside).Magnitude;}
                before=Math.Max(before,Error(began+step));worst=Math.Max(worst,Error(began+step-session.PresentationLag()));
            }
            check(worst<.1&&before>worst*50,$"A wormhole stays put beside the ship between steps: {worst:0.000} m of jitter, {before:0.0} m when only the ship is drawn between steps");
            var crossed=At(began+step,101);crossed.ship.passages=1;var behind=SurvivalClientPresentation.BeforePassage(crossed,step);var half=SurvivalClientPresentation.Sample(behind,crossed,.5f,Vector2.zero,default);
            check(SurvivalClientPresentation.Interpolates(behind,crossed)&&Math.Abs(half.ship.pose.Distance(crossed.ship.pose)-behind.ship.pose.Distance(crossed.ship.pose)*.5)<.01,"The view keeps moving through the step in which a ship crosses");
            session.previousRenderState=session.predicted=null;session.clientAccumulator=0;session.universe.Advance(began);

            // The region waits for the traveller's planet to load, but not for ever and never close to the ground.
            var local=new Double3(0,session.universe.Definition(body).radius*1.4,0);var far=local;var velocity=default(Double3);session.universe.Reframe(body,1,ref far,ref velocity);
            var pose=ship.pose;string physics=ship.physics;bool landed=ship.landed;int attachedRegion=peer.regionBody;
            void Put(Double3 place){ship.landed=false;ship.pose=new FramePose{body=1,x=place.x,y=place.y,z=place.z};ship.physics=JsonUtility.ToJson(new PlanetShipSimulationSnapshot{pose=new SpacePose{position=place,rotation=Quaternion.identity}});}
            peer.regionBody=1;peer.readyBody=0;double now=world.multiplayer.simulationSeconds;
            Put(far);session.passageHolds[ship.entity]=now+10;session.TransitionShipRegion(ship);bool waited=ship.pose.body==1;peer.readyBody=body;session.passageHolds[ship.entity]=now+20;session.TransitionShipRegion(ship);waited&=ship.pose.body==1;session.passageHolds[ship.entity]=now+10;session.TransitionShipRegion(ship);
            check(waited&&ship.pose.body==body,"After a crossing the region changes once the traveller has it loaded");
            peer.readyBody=0;Put(far);session.passageHolds[ship.entity]=now-1;session.TransitionShipRegion(ship);check(ship.pose.body==body,"A traveller whose planet never loads is still moved on");
            local=new Double3(0,session.universe.Definition(body).radius+3000,0);far=local;velocity=default;session.universe.Reframe(body,1,ref far,ref velocity);
            Put(far);session.passageHolds[ship.entity]=now+20;session.TransitionShipRegion(ship);check(ship.pose.body==body,"Nobody meets the ground in the wrong region");
            session.passageHolds.Clear();ship.pose=pose;ship.physics=physics;ship.landed=landed;peer.regionBody=attachedRegion;peer.readyBody=0;peer.motion.pose.body=pose.body;
        }

        // Two players aboard, one walking and one in the seat's place, with cargo on the floor.
        static void CheckWormholeCrossing(SurvivalNetworkSession session,IndustrialWorld world,SurvivalShipState ship,SurvivalPlayerRecord record,Peer peer,Action<bool,string> check){
            var galaxy=session.universe.Galaxy;var mouth=galaxy.Nodes[galaxy.MouthNodes[0]];var partner=galaxy.Nodes[mouth.partner];
            var craft=world.Ship(77);if(craft==null){craft=ShipModules.Starter(77);craft.id=ship.entity;world.ships.Add(craft);}craft.Refit();
            var mate=world.Register(79,ship.pose);var second=new SurvivalPlayerRecord{actor=79,attachedShip=ship.entity,interiorWalking=true,interiorPose=new FramePose{body=ship.pose.body,frame=ship.entity,x=-2,y=-1,z=4}};world.multiplayer.players.Add(second);
            var other=new Peer{record=second,motion=new SurvivalMotion{actor=79,ship=ship,interior=true,epoch=4,pose=second.interiorPose}};session.peers.Add(2,other);
            int body=ship.pose.body;var frame=galaxy.Current[galaxy.NodeFor(session.universe.Definition(body))];var near=galaxy.Current[mouth.id];
            var side=new Double3(mouth.plane*new Vector3(.6f,.2f,.77f).normalized);var place=near.position+side*(mouth.radius*1.4)-frame.position;var speed=side*-90+new Double3(mouth.plane*Vector3.up)*7;
            ship.landed=false;ship.autoFlight=ship.navigating=false;ship.pilot=0;ship.pose=new FramePose{body=body,x=place.x,y=place.y,z=place.z};
            ship.physics=JsonUtility.ToJson(new PlanetShipSimulationSnapshot{pose=new SpacePose{position=place,linearVelocity=near.velocity+speed-frame.velocity,rotation=Quaternion.identity}});
            var before=(record.interiorPose,second.interiorPose);int cargo=world.droppedItems.Count,steps=0;
            Double3 Beside(int node,out Double3 velocity){var at=galaxy.Current[galaxy.NodeFor(session.universe.Definition(ship.pose.body))];velocity=new Double3(ship.velocityX,ship.velocityY,ship.velocityZ)+at.velocity-galaxy.Current[node].velocity;return at.position+SurvivalVehicleSimulation.Position(ship.pose)-galaxy.Current[node].position;}
            for(;steps<1500&&ship.passages==0;steps++){session.universe.Advance(galaxy.Time+1/30.0);session.StepServerShips(1/30f);}
            var after=Beside(partner.id,out var kept);
            check(ship.passages==1&&after.Magnitude<mouth.radius*1.2&&partner.system!=mouth.system,"A ship crosses a wormhole into another system after "+steps+" steps");
            check(Math.Abs(kept.Magnitude-speed.Magnitude)<1.5,$"Crossing keeps speed: {speed.Magnitude:0.0} m/s in, {kept.Magnitude:0.0} m/s out");
            check(record.interiorPose.x==before.Item1.x&&record.interiorPose.z==before.Item1.z&&second.interiorPose.x==before.Item2.x&&second.interiorPose.z==before.Item2.z&&record.attachedShip==ship.entity&&second.attachedShip==ship.entity&&world.Actor(77).health>0&&mate.health>0,"Both players come through where they stood");
            check(world.droppedItems.Count==cargo&&world.droppedItems[0].pose.frame==ship.entity&&world.droppedItems[0].pose.body==ship.pose.body,"Cargo comes through with the ship");
            check(mate.pose.Distance(ship.pose)<80&&world.Actor(77).pose.Distance(ship.pose)<80,"Both survivors' world positions follow the ship");
            check(record.navigationSurvey.Contains(partner.IdentifiedKey)&&second.navigationSurvey.Contains(partner.IdentifiedKey),"Everyone aboard charts the far mouth");
            for(int i=0;i<90;i++){session.universe.Advance(galaxy.Time+1/30.0);session.StepServerShips(1/30f);}
            check(ship.passages==1&&Beside(partner.id,out _).Magnitude>after.Magnitude,"The ship flies clear of the far mouth");

            // One of them steps out and falls back through alone.
            second.attachedShip=0;second.interiorWalking=false;var home=galaxy.Current[galaxy.NodeFor(session.universe.Definition(body=ship.pose.body))];var far=galaxy.Current[partner.id];
            var start=far.position+side*(partner.radius+2)-home.position;var drift=far.velocity+side*-60-home.velocity;
            other.motion=new SurvivalMotion{actor=79,eva=true,epoch=9,forwardZ=1,pose=new FramePose{body=body,x=start.x,y=start.y,z=start.z},evaVelocityX=drift.x,evaVelocityY=drift.y,evaVelocityZ=drift.z};
            start-=side*3;other.motion.pose.x=start.x;other.motion.pose.y=start.y;other.motion.pose.z=start.z;
            session.StepWormholeSwimmers(1/20f);var swimmer=home.position+SurvivalVehicleSimulation.Position(other.motion.pose)-galaxy.Current[mouth.id].position;
            check(other.motion.epoch==10&&Math.Abs(swimmer.Magnitude-mouth.radius)<mouth.radius*.02&&Math.Abs((EvaVelocity(other.motion)+home.velocity-galaxy.Current[mouth.id].velocity).Magnitude-60)<.5,"A suited survivor crosses on their own and keeps their speed");
            session.peers.Remove(2);world.multiplayer.players.Remove(second);
        }

        // A pilotless ship falls past the horizon with someone aboard and someone who had logged off.
        /// <summary>Down a hole's axis with crew aboard: out of its white hole alive, with the far end on their charts.</summary>
        static void CheckHolePassage(SurvivalNetworkSession session,IndustrialWorld world,SurvivalShipState ship,SurvivalPlayerRecord record,Peer peer,Action<bool,string> check){
            var galaxy=session.universe.Galaxy;var hole=galaxy.Nodes[galaxy.HoleNodes[0]];
            check(hole.passage>=0,"The home black hole leads somewhere");var white=galaxy.Nodes[hole.passage];
            var craft=world.Ship(77);if(craft==null){craft=ShipModules.Starter(77);craft.id=ship.entity;world.ships.Add(craft);}craft.Refit();
            int body=ship.pose.body;var frame=galaxy.Current[galaxy.NodeFor(session.universe.Definition(body))];var state=galaxy.Current[hole.id];
            var place=state.position+new Double3(hole.SpinAxis)*(hole.radius*1.3)-frame.position;int passages=ship.passages;
            ship.landed=false;ship.autoFlight=ship.navigating=false;ship.pilot=0;
            ship.pose=new FramePose{body=body,x=place.x,y=place.y,z=place.z};
            ship.physics=JsonUtility.ToJson(new PlanetShipSimulationSnapshot{passages=passages,pose=new SpacePose{position=place,linearVelocity=state.velocity-frame.velocity,rotation=Quaternion.LookRotation(-hole.SpinAxis,hole.plane*Vector3.right)}});
            var actor=world.Actor(77);if(actor.health<=0)actor.health=100;double health=actor.health;int steps=0;bool went=false;
            for(;steps<20000;steps++){
                session.StepServerShips(1/30f);bool inside=session.shipSimulations.TryGetValue(ship.entity,out var flying)&&flying.ship.Crossing.active;
                went|=inside;if(went&&!inside||actor.health<=0)break;
            }
            var away=galaxy.Current[galaxy.NodeFor(session.universe.Definition(ship.pose.body))].position+SurvivalVehicleSimulation.Position(ship.pose)-galaxy.Current[white.id].position;
            check(went&&ship.passages==passages+1&&Math.Abs(away.Magnitude/white.radius-WhiteHole.Thrown)<.1,$"A ship flown down the axis comes out of {white.name}, {away.Magnitude/white.radius:0.00} radii clear after {steps/30} s");
            check(actor.health>=health,"Everyone aboard lives through the passage");
            check(PlanetNavigationSensors.Known(galaxy,white.id,record.navigationSurvey),"The crew chart the white hole they came out of");
            check(Worldline.Crossings(record.worldline)==1&&Worldline.Code(record.worldline)=="A-1"&&peer.motion.notice?.Contains("ANTIVERSE 1")==true,"Straight down the north axis leads to the first antiverse: "+Worldline.Code(record.worldline)+", "+peer.motion.notice);
            var kept=JsonUtility.FromJson<SurvivalPlayerRecord>(JsonUtility.ToJson(record));check(kept.worldline==record.worldline,"A survivor's worldline reaches their own screen");
            var shown=SurvivalPlayerProxy.From(peer.motion,actor.pose);string before=shown.Fingerprint();shown.universe=Worldline.Code(record.worldline);check(shown.Fingerprint()!=before,"Everyone else is told when it changes");
        }

        static void CheckBlackHoleRecovery(SurvivalNetworkSession session,IndustrialWorld world,SurvivalShipState ship,SurvivalPlayerRecord record,Peer peer,Action<bool,string> check){
            var galaxy=session.universe.Galaxy;var hole=galaxy.Nodes[galaxy.HoleNodes[0]];
            var craft=world.Ship(77);if(craft==null){craft=ShipModules.Starter(77);craft.id=ship.entity;world.ships.Add(craft);}craft.Refit();
            var sleeper=world.Register(78,ship.pose);sleeper.networkAbsent=true;world.multiplayer.players.Add(new SurvivalPlayerRecord{actor=78,attachedShip=ship.entity,interiorWalking=true,interiorPose=record.interiorPose});
            int body=ship.pose.body;var frame=galaxy.Current[galaxy.NodeFor(session.universe.Definition(body))];var state=galaxy.Current[hole.id];
            var place=state.position+new Double3(hole.plane*Vector3.right)*(hole.radius*1.5)-frame.position;
            ship.landed=false;ship.autoFlight=ship.navigating=false;ship.pilot=0;ship.rearOpen=true;
            ship.pose=new FramePose{body=body,x=place.x,y=place.y,z=place.z};
            ship.physics=JsonUtility.ToJson(new PlanetShipSimulationSnapshot{assist=true,pose=new SpacePose{position=place,linearVelocity=state.velocity-frame.velocity,rotation=Quaternion.identity}});
            var actor=world.Actor(77);bool warned=false;int steps=0;long epoch=peer.motion.epoch;
            for(;steps<20000&&actor.health>0;steps++){
                session.StepServerShips(1/30f);
                warned|=session.shipSimulations.TryGetValue(ship.entity,out var falling)&&falling.ship.HoleWarning!=null;
            }
            check(actor.health<=0&&warned&&steps>1,"A ship let go near a black hole falls in and its crew die");
            check(sleeper.health>0,"Survivors who had logged off aboard are spared");
            var home=session.universe.Definition(ship.pose.body);double height=SurvivalVehicleSimulation.Position(ship.pose).Magnitude-home.radius;
            check(ship.landed&&!ship.rearOpen&&Math.Abs(height)<20000&&new Double3(ship.velocityX,ship.velocityY,ship.velocityZ).Magnitude<1e-6,"The lost ship is found parked on the ground with its hatch shut, "+height.ToString("0")+" m up");
            check(peer.motion.epoch>epoch&&record.interiorPose.body==ship.pose.body&&world.droppedItems[0].pose.body==ship.pose.body&&actor.pose.body==ship.pose.body,"Crew, cargo and frames follow the recovered ship");
            for(int i=0;i<30;i++)session.StepServerShips(1/30f);
            check(ship.landed&&session.shipSimulations[ship.entity].ship.SwallowedBy<0,"The recovered ship stays put and flies again");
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
