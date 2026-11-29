#if UNITY_EDITOR || UNITY_SERVER
using System;
using System.IO;
using MassiveArmy.Industrial;
using MassiveArmy.Planetary;
using UnityEngine;
namespace MassiveArmy.Networking {
    public sealed partial class SurvivalNetworkSession {
        internal static void RunShipWalkingChecks(Action<bool,string> check){
            RunRampReboardingChecks(check);
            int meshes=Resources.FindObjectsOfTypeAll<Mesh>().Length,materials=Resources.FindObjectsOfTypeAll<Material>().Length,cameras=Resources.FindObjectsOfTypeAll<Camera>().Length;
            var go=new GameObject("Ship-local walking authority fixture");var session=go.AddComponent<SurvivalNetworkSession>();IndustrialAuthority authority=null;var terrain=ServerDefinition(73129);terrain.radius=10000;terrain.terrainHeight=0;terrain.stampTerrain=false;terrain.oceanHeight=-35;session.surfaces.Add(1,new PlanetSurface(terrain));
            const string path="TestResults/Multiplayer/ship-walking-native.xml";
            try{
                foreach(string suffix in new[]{"",".journal",".bak"})if(File.Exists(path+suffix))File.Delete(path+suffix);
                var world=new IndustrialWorld{multiplayer=new SurvivalSessionState{worldId="ship-walking-native"}};var owner=world.Register(1,new FramePose{body=1,y=10008});var guest=world.Register(2,owner.pose);var layout=ShipModules.Starter(1);world.ships.Add(layout);
                var q=Quaternion.Euler(0,20,0);var ship=new SurvivalShipState{entity=layout.id,owner=1,pose=new FramePose{body=1,y=10008},rotationX=q.x,rotationY=q.y,rotationZ=q.z,rotationW=q.w};world.multiplayer.ships.Add(ship);
                var record=new SurvivalPlayerRecord{actor=1,identity="walking-owner"};var passenger=new SurvivalPlayerRecord{actor=2,identity="walking-guest"};world.multiplayer.players.Add(record);world.multiplayer.players.Add(passenger);
                var peer=new Peer{record=record,motion=new SurvivalMotion{actor=1,pose=owner.pose,forwardZ=1}};var crew=new Peer{record=passenger,motion=new SurvivalMotion{actor=2,pose=guest.pose,forwardZ=1}};
                authority=new IndustrialAuthority(world,path);session.authority=authority;session.Config=new SurvivalServerConfig();session.peers[1]=peer;session.peers[2]=crew;session.connectedActors.Add(1);session.connectedActors.Add(2);
                var facing=q*Vector3.forward;peer.motion.forwardX=crew.motion.forwardX=facing.x;peer.motion.forwardY=crew.motion.forwardY=facing.y;peer.motion.forwardZ=crew.motion.forwardZ=facing.z;
                var ramp=session.Interior(ship,layout);var ownerFoot=ShipModules.P(0,ramp.rampFootY+.05,-52);var guestFoot=ShipModules.P(2,ramp.rampFootY+.05,-52);
                var cockpit=layout.modules.Find(m=>m.definition=="cockpit");
                var backrest=PlanetSpacecraft.PilotInteractionPoint(cockpit);
                var backrestPoint=SurvivalVehicleSimulation.Position(backrest);
                var eye=PlanetSpacecraft.PilotEyeInShip(cockpit);
                check(Math.Abs(eye.z-cockpit.pose.z)<.001&&ramp.contacts.RayBlocked(1,backrestPoint-new Double3(0,0,1),backrestPoint),
                    "Pilot camera centres on the chair and the interact point is on the solid backrest");
                var turnedCockpit=new ShipModuleRecord{pose=ShipModules.P(4,2,20,90)};
                eye=PlanetSpacecraft.PilotEyeInShip(turnedCockpit);
                var turnedBackrest=PlanetSpacecraft.PilotInteractionPoint(turnedCockpit);
                check(Math.Abs(eye.x-4)<.001&&Math.Abs(eye.z-20)<.001&&Math.Abs(turnedBackrest.x-3.5)<.001&&Math.Abs(turnedBackrest.z-20)<.001,
                    "Rotated cockpit modules carry their seat view and interaction points with their geometry");
                var airborneShip=ship.Copy();airborneShip.landed=false;
                var airborneInterior=new SurvivalShipInteriorModel(layout,airborneShip);
                var edge=new SurvivalMotion{pose=new FramePose{body=1,frame=ship.entity,x=-.25,y=-3.15,z=30.63},forwardZ=1};
                for(int tick=0;tick<300;tick++)SurvivalShipInteriorModel.Step(edge,default,1f/30,7,airborneInterior);
                check(edge.grounded&&Math.Abs(edge.pose.y+3.15)<.01&&edge.verticalSpeed==0,
                    $"The capsule settles at the chair edge in an airborne ship (y={edge.pose.y:F3}, fall speed={edge.verticalSpeed:F2})");
                edge.pose.z=31.02;
                for(int tick=0;tick<30;tick++)SurvivalShipInteriorModel.Step(edge,default,1f/30,7,airborneInterior);
                check(edge.grounded&&Math.Abs(edge.pose.y+3.95)<.01,
                    "Walking clear of the chair footprint returns the player to the cockpit floor");
                var backrestLanding=new SurvivalMotion{
                    pose=new FramePose{body=1,frame=ship.entity,x=.2,y=-1.95,z=29.3},forwardZ=1,verticalSpeed=-2
                };
                for(int tick=0;tick<90;tick++)SurvivalShipInteriorModel.Step(backrestLanding,default,1f/30,7,airborneInterior);
                check(backrestLanding.grounded&&Math.Abs(backrestLanding.pose.y+2.1)<.01&&backrestLanding.verticalSpeed==0,
                    "Landing near the thin backrest edge establishes a stable support contact");
                owner.pose=SurvivalShipInteriorModel.World(ship,ownerFoot);guest.pose=SurvivalShipInteriorModel.World(ship,guestFoot);var beforeBoard=owner.pose;
                check(session.BoardPassenger(crew,ship.entity)!=null&&session.BoardPassenger(peer,ship.entity)==null,"Boarding requires invitation while the owner can enter their own ship as a walker");
                check(peer.motion.interior&&peer.motion.pose.frame==ship.entity&&owner.pose.frame==0&&owner.pose.Distance(Actor(session,peer.motion))<1e-7,"Controlled walking uses a stable ship frame while industrial authority retains canonical body coordinates");
                SurvivalShipAuthority.Invite(world,1,ship.entity,2,true);
                check(session.BoardPassenger(crew,ship.entity)==null&&crew.motion.interior&&guest.pose.Distance(owner.pose)>=.75&&session.EnterPilot(crew,ship.entity)!=null,"An invited passenger receives clear walking space and cannot obtain pilot authority");
                check(owner.pose.Distance(beforeBoard)<.5&&peer.motion.pose.z<-50,"Walk-on boarding settles canonical feet onto the physical ramp instead of teleporting into the airlock");
                check(session.RestoreInterior(peer,ship)&&owner.pose.Distance(beforeBoard)<.5,"Reconnect at the sloped boarding ramp restores supported feet without an airlock teleport or disconnect");
                check(!session.SealForTakeoff(ship),"Takeoff cannot retract a ramp beneath an attached walking passenger, even with the rear hatch closed");
                var onRamp=peer.motion.Copy();for(int i=0;i<80;i++)SurvivalShipInteriorModel.Step(onRamp,new SurvivalInput{sequence=(uint)(i+1),y=1},1f/30,7,ramp);
                check(onRamp.pose.z>-40&&onRamp.pose.z<-38&&onRamp.pose.y>-5.5,"CPU boarding ramp supports a walker up to the closed exterior hatch");
                session.BeginInterior(peer,ship,new FramePose{body=1,frame=ship.entity,x=-5.8,y=-3.95,z=-39});owner.pose=session.ActorPose(peer.motion);
                check(session.ToggleShipDoor(peer,ship.entity,0)==null&&ship.rearOpen,"An authorized walker opens the rear hatch from its physical exterior control");
                session.BeginInterior(peer,ship,new FramePose{body=1,frame=ship.entity,y=-3.95,z=-35});owner.pose=session.ActorPose(peer.motion);
                var start=peer.motion.Copy();for(int i=0;i<40;i++){session.StepInterior(peer,ship,new SurvivalInput{sequence=(uint)(i+1),y=1},1f/30);owner.pose=session.ActorPose(peer.motion);}
                check(peer.motion.pose.z<-31.4&&peer.motion.pose.z>-33&&Math.Abs(peer.motion.pose.y+3.95)<.03,"Authored CPU floors support a walker and the closed inner hatch stops passage in a rotated ship");
                var stopped=peer.motion.Copy();check(session.ToggleShipDoor(peer,ship.entity,1)==null,"A nearby authorized walker can open the inner hatch");
                for(int i=0;i<40;i++){session.StepInterior(peer,ship,new SurvivalInput{sequence=(uint)(50+i),y=1},1f/30);owner.pose=session.ActorPose(peer.motion);}
                check(peer.motion.pose.z>-30&&peer.motion.pose.frame==ship.entity,"Opening the authoritative hatch restores passage without a world-frame teleport");
                var first=start.Copy();var replay=start.Copy();var model=session.Interior(ship,layout);for(int i=0;i<30;i++){var input=new SurvivalInput{sequence=(uint)(100+i),x=.2f,y=1};SurvivalShipInteriorModel.Step(first,input,1f/30,7,model);SurvivalShipInteriorModel.Step(replay,input,1f/30,7,model);}
                check(first.pose.Distance(replay.pose)<1e-8&&first.sequence==replay.sequence,"Prediction replay uses the same ship-local floor and hatch contacts as authority");
                var local=peer.motion.pose;var before=session.ActorPose(peer.motion);ship.pose.x+=1000;session.StepServerShips(1f/30);
                check(peer.motion.pose.Distance(local)==0&&Math.Abs(owner.pose.x-before.x-1000)<1e-6,"Parent motion transports walking passengers without rewriting local coordinates or advancing walking twice");
                var localRoundTrip=SurvivalShipInteriorModel.Local(ship,SurvivalShipInteriorModel.World(ship,local));check(localRoundTrip.Distance(local)<1e-7,"Canonical ship/body coordinate conversion is independent of rendering origin");
                ship.rearOpen=true;session.BeginInterior(peer,ship,new FramePose{body=1,frame=ship.entity,x=-6.55,y=-3.95,z=-37.85});session.BeginInterior(crew,ship,new FramePose{body=1,frame=ship.entity,y=-3.95,z=-38.25});
                check(session.ToggleShipDoor(peer,ship.entity,0)!=null&&ship.rearOpen,"The exterior hatch cannot close onto another living passenger");session.BeginInterior(crew,ship,new FramePose{body=1,frame=ship.entity,x=2,y=-3.95,z=-35});
                check(session.ToggleShipDoor(peer,ship.entity,0)==null&&!ship.rearOpen,"A clear exterior hatch closes through validated authority");
                ship.rearOpen=ship.innerOpen=true;model=session.Interior(ship,layout);check(!model.Pressurized(ShipModules.P(0,-3.95,-20)),"Both open pressure doors expose the main compartment");ship.innerOpen=false;model=session.Interior(ship,layout);check(model.Pressurized(ShipModules.P(0,-3.95,-20))&&!model.Pressurized(ShipModules.P(0,-3.95,-35)),"The inner hatch isolates the main compartment from an open airlock");
                session.BeginInterior(peer,ship,new FramePose{body=1,frame=ship.entity,x=1.8,y=-3.95,z=28});long epoch=peer.motion.epoch;
                check(session.EnterPilot(peer,ship.entity)==null&&!peer.motion.interior&&peer.motion.epoch>epoch&&record.controlledShip==ship.entity&&session.CorrectionDistance(peer.motion)==session.Config.shipSnap,"Owner pilot entry validates seat reach and explicitly resets the walking prediction frame");
                peer.input.Enqueue(new SurvivalInput{sequence=1,y=1},1,30);epoch=peer.motion.epoch;
                check(session.LeavePilot(peer)==null&&peer.motion.interior&&peer.motion.epoch>epoch&&peer.input.Next().y==0&&session.CorrectionDistance(peer.motion)==session.Config.walkSnap,"Leaving the pilot seat selects clear authored floor space, releases held controls and restores walking correction limits");
                session.BeginInterior(peer,ship,new FramePose{body=1,frame=ship.entity,x=3,y=-3.95,z=-10});owner.pose=session.ActorPose(peer.motion);owner.inventory.Add("sleeping-bag",1);owner.inventory.activeSlot=owner.inventory.items.Find(s=>s.item=="sleeping-bag").slot;
                var bed=peer.motion.pose;bed.z+=3;
                check(session.PlaceShipRespawn(peer,new SurvivalAction{item="sleeping-bag",command=new IndustrialCommand{pose=bed}})==null,"An equipped respawn point can be placed on clear authored ship deck");
                var point=world.respawnPoints[0];check(point.pose.frame==ship.entity&&point.pose.body==ship.pose.body&&Math.Abs(point.pose.y+3.95)<.01,"Ship respawn placement retains parent-local deck coordinates");
                point.readyAtTick=0;authority.RecordPlayerDeath(owner.id);epoch=peer.motion.epoch;
                check(session.RespawnAboardShip(peer,point)==null&&owner.health==100&&peer.motion.interior&&record.attachedShip==ship.entity&&peer.motion.epoch>epoch&&owner.pose.Distance(session.ActorPose(peer.motion))<1e-7,"Ship revival selects clear deck space and resets prediction with canonical authority agreement");
                world.InventoryPoseResolver=session.ResolveNetworkInventoryPose;world.EnableInventoryWorkflow();string deploy=IndustrialCatalog.MachineItem("store");owner.inventory.Add(deploy,1);owner.inventory.activeSlot=owner.inventory.items.Find(s=>s.item==deploy).slot;
                var machinePose=peer.motion.pose;machinePose.x+=6;machinePose.z-=6;
                string machineError=session.ExecuteNetworkIndustrial(peer,new IndustrialCommand{kind="place",definition="store",pose=machinePose});
                check(machineError==null,"Owned ship machinery placement validates paid inventory, clear deck support and hull contacts: "+machineError);
                var machine=world.machines.Find(m=>m.definition=="store");model=session.Interior(ship,layout);
                check(machine!=null&&machine.pose.frame==ship.entity&&!model.contacts.ClearAt(ship.pose.body,SurvivalVehicleSimulation.Position(machine.pose),Vector3.up),"Placed ship machinery participates in the same CPU contacts used by walking prediction and authority");
                check(session.ExecuteNetworkIndustrial(peer,new IndustrialCommand{kind="pack",target=machine.id})==null&&owner.inventory.Count(deploy)==1,"Packing reachable empty ship machinery returns its paid item through the existing journalled gateway");
                string truckItem=IndustrialCatalog.MachineItem("truck");owner.inventory.Add(truckItem,1);owner.inventory.activeSlot=owner.inventory.items.Find(s=>s.item==truckItem).slot;
                string truckError=session.ExecuteNetworkIndustrial(peer,new IndustrialCommand{kind="place",definition="truck",pose=machinePose});check(truckError==null,"A crafted truck can be deployed on clear owned ship deck: "+truckError);
                var truck=world.machines.Find(m=>m.definition=="truck");truck.progress=100;epoch=peer.motion.epoch;
                check(session.EnterDriver(peer,truck.id)==null&&peer.motion.vehicle!=null&&!peer.motion.interior&&record.attachedShip==ship.entity&&record.controlledShip==0&&peer.motion.epoch>epoch,"Entering an owned deck vehicle transfers walking controls while retaining the ship parent");
                var vehicleStart=peer.motion.vehicle.pose;for(int i=0;i<30;i++)session.clock.Advance(1.0/30,30,()=>{session.simulationStep++;session.DriveServer(peer,new SurvivalInput{sequence=(uint)(300+i),y=1},1f/30);});
                check(peer.motion.vehicle.pose.Distance(vehicleStart)>.5&&Math.Abs(peer.motion.vehicle.pose.y+4)<.3&&session.CorrectionDistance(peer.motion)==session.Config.vehicleSnap,"Deck driving uses shared CPU floor contacts, fixed gravity and the vehicle correction profile: distance="+peer.motion.vehicle.pose.Distance(vehicleStart)+", y="+peer.motion.vehicle.pose.y);
                var substepPose=peer.motion.vehicle.pose;session.DriveServer(peer,new SurvivalInput{sequence=400,y=1},1f/30);check(peer.motion.vehicle.pose.Distance(substepPose)<1e-10,"Duplicate vehicle simulation is rejected within one physical substep");session.simulationStep++;session.DriveServer(peer,new SurvivalInput{sequence=400,y=1},1f/30);check(peer.motion.vehicle.pose.Distance(substepPose)>1e-5,"The next physical substep can advance a vehicle without advancing the transport tick");
                var driven=peer.motion.vehicle.pose;ship.pose.x+=1000;session.StepServerShips(1f/30);
                check(peer.motion.vehicle.pose.Distance(driven)==0&&owner.pose.Distance(SurvivalShipInteriorModel.World(ship,VehicleSeatLocal(peer.motion.vehicle)))<1e-7,"Parent motion carries the driver and vehicle without rewriting local driving coordinates");
                check(session.ExitDriver(peer)==null&&peer.motion.interior&&peer.motion.vehicle==null&&record.controlledEntity==0&&record.interiorWalking&&record.attachedShip==ship.entity,"Leaving a deck vehicle selects supported ship-local walking space and releases its driver lease");
                authority.Save();authority.Dispose();authority=null;var saved=IndustrialAuthority.Load(path);
                check(saved.multiplayer.players[0].interiorWalking&&saved.multiplayer.players[0].interiorPose.frame==ship.entity&&saved.multiplayer.ships[0].rearOpen,"Player-local coordinates and authoritative hatch states survive the existing checkpoint store");
                check(meshes==Resources.FindObjectsOfTypeAll<Mesh>().Length&&materials==Resources.FindObjectsOfTypeAll<Material>().Length&&cameras==Resources.FindObjectsOfTypeAll<Camera>().Length,"Ship-local collision, handoff and persistence allocate no render resources");
            }finally{session.authority=null;authority?.Dispose();DestroyImmediate(terrain);DestroyImmediate(go);}
        }
        static void RunRampReboardingChecks(Action<bool,string> check){
            var go=new GameObject("Landed ramp approach regression");var session=go.AddComponent<SurvivalNetworkSession>();var terrain=ServerDefinition(73129);
            terrain.radius=10000;terrain.terrainHeight=0;terrain.stampTerrain=false;terrain.oceanHeight=-35;var surface=new PlanetSurface(terrain);
            var world=new IndustrialWorld{multiplayer=new SurvivalSessionState()};var store=new IndustrialAuthority(world);
            try{
                session.authority=store;session.Config=new SurvivalServerConfig();session.surfaces.Add(1,surface);
                var layout=ShipModules.Starter(1);world.ships.Add(layout);var ship=new SurvivalShipState{entity=layout.id,owner=1,landed=true,pose=new FramePose{body=1,y=10018}};world.multiplayer.ships.Add(ship);
                var actor=world.Register(1,new FramePose{body=1,y=10000});var record=new SurvivalPlayerRecord{actor=1};world.multiplayer.players.Add(record);
                var peer=new Peer{record=record,motion=new SurvivalMotion{actor=1,epoch=3,grounded=true,forwardZ=1,pitch=16}};session.peers.Add(1,peer);session.clientShips.Add(ship.entity,ship);session.clientShipAssemblies.Add(ship.entity,layout);
                var before=session.Interior(ship,layout);var q=Quaternion.Euler(4,35,0);ship.rotationX=q.x;ship.rotationY=q.y;ship.rotationZ=q.z;ship.rotationW=q.w;
                var model=session.Interior(ship,layout);check(!ReferenceEquals(before,model)&&Math.Abs(before.rampFootY-model.rampFootY)>1,"Landing attitude changes invalidate ramp collision even when ship position is unchanged");
                var start=SurvivalShipInteriorModel.World(ship,ShipModules.P(5.7,0,-59));var foot=surface.ProjectToSurface(SurvivalVehicleSimulation.Position(start),.05);peer.motion.pose=actor.pose=new FramePose{body=1,x=foot.x,y=foot.y,z=foot.z};
                var forward=SurvivalMovement.Tangent(q*Vector3.forward,PlanetPrecisionPolicy.Direction(foot));peer.motion.forwardX=forward.x;peer.motion.forwardY=forward.y;peer.motion.forwardZ=forward.z;
                var prediction=peer.motion.Copy();bool boarded=false;double predictionError=0;uint sequence=0;
                int transitions=0;float slowestTransition=float.PositiveInfinity;bool matchedFrame=true;
                var lip=ShipModules.P(0,model.RampHeight(-52.8)+.06,-52.8);
                check(model.NearRampSupport(lip)&&!model.AtRampFoot(lip)&&model.ContainsWalking(lip),"Ramp probe, board and exit thresholds leave room for a continuous handoff");
                void Walk(float control){
                    bool wasAboard=peer.motion.interior;var input=new SurvivalInput{sequence=++sequence,y=control,epoch=3};
                    if(peer.record.attachedShip==0)session.StepWalking(peer.motion,input,surface,1f/30,7,true);else session.StepInterior(peer,ship,input,1f/30);
                    actor.pose=session.ActorPose(peer.motion);if(record.attachedShip==0)session.TryWalkAboard(peer);
                    if(prediction.interior)session.PredictInterior(prediction,input,1f/30);else {session.StepWalking(prediction,input,surface,1f/30,7,false);session.PredictRampBoarding(prediction);}
                    matchedFrame &= prediction.pose.frame==peer.motion.pose.frame;
                    if(wasAboard!=peer.motion.interior){transitions++;slowestTransition=Math.Min(slowestTransition,WalkingVelocityOf(peer.motion).magnitude);}
                    var predictedWorld=prediction.interior?SurvivalShipInteriorModel.World(ship,prediction.pose):prediction.pose;predictionError=Math.Max(predictionError,predictedWorld.Distance(actor.pose));
                }
                for(int i=0;i<200;i++){Walk(1);boarded|=record.attachedShip==ship.entity;var local=SurvivalShipInteriorModel.Local(ship,actor.pose);if(boarded&&local.z> -40)break;}
                check(boarded&&peer.motion.interior&&peer.motion.pose.z> -40&&peer.motion.pose.y> -6,"An off-centre ground walker climbs a newly landed elevated/tilted ramp without falling through or needing the old fixed-height entry point");
                check(predictionError<.02,"Exterior ramp support agrees between local prediction and server before the attachment acknowledgement");
                for(int i=0;i<220;i++){Walk(-1);if(record.attachedShip==0&&SurvivalShipInteriorModel.Local(ship,actor.pose).z< -58)break;}
                check(record.attachedShip==0&&peer.motion.ship==null,"Walking down the landed ramp releases the ship frame onto terrain");
                for(int i=0;i<220;i++){Walk(1);if(record.attachedShip==ship.entity&&peer.motion.pose.z> -40)break;}
                check(record.attachedShip==ship.entity&&peer.motion.interior&&peer.motion.pose.z> -40,"The same survivor can turn around and reboard through the physical ramp after disembarking");
                check(matchedFrame&&predictionError<.02&&transitions==3&&slowestTransition>4&&peer.motion.epoch==3&&Math.Abs(peer.motion.pitch-16)<.01,
                    "Predicting a tilted ramp crossing keeps the camera pitch, movement speed and input epoch without reattachment oscillation");
                var rampView=peer.motion.Copy();
                rampView.pose.z=-53.1;rampView.forwardX=rampView.forwardY=0;rampView.forwardZ=-1;
                var reconciled=rampView.Copy();LeaveRampMotion(reconciled,ship,surface);SurvivalMovement.ResetWalkingVelocity(reconciled);
                var up=PlanetPrecisionPolicy.Direction(SurvivalVehicleSimulation.Position(reconciled.pose));
                var cameraForward=SurvivalMovement.Tangent(SurvivalShipInteriorModel.Rotation(ship)*Vector3.back,up);
                var staleForward=Vector3.Cross(up,cameraForward);
                reconciled.forwardX=staleForward.x;reconciled.forwardY=staleForward.y;reconciled.forwardZ=staleForward.z;
                var exteriorView=reconciled.Copy();
                SurvivalClientPresentation.ApplyOwnerLook(rampView,exteriorView,Vector2.zero);
                check(Vector3.Dot(SurvivalMovement.Forward(exteriorView),cameraForward)>.9999&&exteriorView.pitch==rampView.pitch,
                    "A delayed exit snapshot cannot rotate an owner camera away from its view down the tilted ramp");
                var pressedForward=new SurvivalInput{sequence=++sequence,y=1,walkHeading=SurvivalMovement.EncodeWalkHeading(exteriorView)};
                var beforeForward=SurvivalVehicleSimulation.Position(reconciled.pose);
                for(int i=0;i<8;i++)SurvivalMovement.Step(reconciled,pressedForward,surface,1f/30,7);
                var walked=Vector3.ProjectOnPlane((SurvivalVehicleSimulation.Position(reconciled.pose)-beforeForward).Float,up).normalized;
                check(pressedForward.Valid&&Vector3.Dot(walked,cameraForward)>.9999&&
                    Vector3.Dot(SurvivalMovement.WalkForward(rampView,pressedForward,Vector3.up),Vector3.back)>.9999,
                    "W follows the displayed heading despite a stale right-angle movement heading, even when the two peers disagree on the ramp frame");

                ship.rearOpen=ship.innerOpen=true;
                model=session.Interior(ship,layout);
                var side=RampCapsuleFeet(model,ShipModules.P(5.65,model.RampHeight(-46),-46));
                session.BeginInterior(peer,ship,side);
                prediction=peer.motion.Copy();
                double minimumClearance=double.PositiveInfinity;
                bool leftDuringJump=false;
                void Advance(SurvivalInput input){
                    if(peer.record.attachedShip==0)session.StepWalking(peer.motion,input,surface,1f/30,7,true);else session.StepInterior(peer,ship,input,1f/30);
                    actor.pose=session.ActorPose(peer.motion);
                    if(record.attachedShip==0)session.TryWalkAboard(peer);
                    if(prediction.interior)session.PredictInterior(prediction,input,1f/30);
                    else{session.StepWalking(prediction,input,surface,1f/30,7,false);session.PredictRampBoarding(prediction);}
                    foreach(var motion in new[]{peer.motion,prediction})if(!motion.interior){
                        var position=SurvivalVehicleSimulation.Position(motion.pose);
                        minimumClearance=Math.Min(minimumClearance,position.Magnitude-surface.ProjectToSurface(position).Magnitude);
                    }
                }
                for(int i=0;i<95;i++){
                    Advance(new SurvivalInput{sequence=++sequence,x=i<27?1:0,jump=i==0});
                    leftDuringJump|=!peer.motion.interior&&!peer.motion.grounded;
                }
                check(leftDuringJump&&peer.motion.grounded&&prediction.grounded&&!peer.motion.interior&&!prediction.interior&&minimumClearance>=.049,
                    "Jumping off the tilted ramp detaches while airborne and lands both authoritative and predicted feet above terrain");

                var reboardTrace="";
                var route=new[]{ShipModules.P(11,0,-60),ShipModules.P(0,0,-59),ShipModules.P(0,-4,-40),ShipModules.P(1.8,-3.95,28)};
                for(int leg=0;leg<route.Length;leg++){
                    var local=route[leg];
                    var worldTarget=SurvivalShipInteriorModel.World(ship,local);
                    for(int i=0;i<500;i++){
                        var motion=peer.motion;
                        var point=SurvivalVehicleSimulation.Position(motion.pose);
                        var goal=SurvivalVehicleSimulation.Position(motion.interior?local:worldTarget);
                        var normal=motion.interior?Vector3.up:PlanetPrecisionPolicy.Direction(point);
                        var offset=Vector3.ProjectOnPlane((goal-point).Float,normal);
                        if(offset.magnitude<.3f)break;
                        var heading=SurvivalMovement.Tangent(SurvivalMovement.Forward(motion),normal);
                        var right=Vector3.Cross(normal,heading);
                        var direction=offset.normalized;
                        Advance(new SurvivalInput{sequence=++sequence,x=Vector3.Dot(direction,right),y=Vector3.Dot(direction,heading)});
                    }
                    var at=SurvivalShipInteriorModel.Local(ship,session.ActorPose(peer.motion));
                    reboardTrace+=$" leg {leg}: {at.x:F2}, {at.y:F2}, {at.z:F2} interior={peer.motion.interior}";
                }
                var deckFeet=SurvivalVehicleSimulation.Position(peer.motion.pose);
                bool onDeck=model.contacts.ProbeGround(ship.pose.body,deckFeet,Vector3.up,.1f,.3f,out var deckSupport);
                check(peer.motion.interior&&prediction.interior&&peer.motion.grounded&&onDeck&&
                    Math.Abs(deckFeet.y-deckSupport.position.y-.05)<.15&&peer.motion.pose.Distance(prediction.pose)<.02,
                    $"Reboarding after the side jump recovers the same deck height in authority and prediction ({reboardTrace}; support {onDeck}; ground {peer.motion.grounded}; predicted {prediction.interior})");
                check(session.EnterPilot(peer,ship.entity)==null&&peer.record.controlledShip==ship.entity,
                    "The owner can take the pilot seat after jumping off, landing and walking back aboard");
                var correction=SurvivalClientPresentation.WalkingCorrection(exteriorView,new Double3(up)*-.9);
                check(correction.Magnitude<.00001&&SurvivalClientPresentation.WalkingCorrection(rampView,new Double3(0,1.1,0)).Magnitude<.00001,
                    "Walking reconciliation never preserves a sunk or elevated eye-height offset in either frame");
            }finally{session.authority=null;store.Dispose();DestroyImmediate(terrain);DestroyImmediate(go);}
        }
        static FramePose Actor(SurvivalNetworkSession session,SurvivalMotion motion)=>session.ActorPose(motion);
    }
}
#endif
