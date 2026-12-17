#if UNITY_EDITOR || UNITY_SERVER
using System;
using MassiveArmy.Industrial;
using MassiveArmy.Planetary;
using UnityEngine;
namespace MassiveArmy.Networking {
    public sealed partial class SurvivalNetworkSession {
        internal static void RunClientPresentationChecks(Action<bool,string> check){
            RunWalkingRecoveryChecks(check);
            RunFlightPresentationChecks(check);
            RunShipLandingPresentationChecks(check);
            GameObject clockObject=null;PlanetDefinition clockDefinition=null;bool previousMultiple=DiagnosticMultipleSessions;
            try{
                DiagnosticMultipleSessions=true;clockObject=new GameObject("Fixed-step test clock checks");var clockSession=clockObject.AddComponent<SurvivalNetworkSession>();clockSession.Config=new SurvivalServerConfig();
                check(clockSession.RequestTestTimeScale(2)!=null&&clockSession.pendingTestTimeScale==0,"Production sessions reject client requests to accelerate the clock");
                clockSession.Config.allowTestTimeControls=true;check(clockSession.RequestTestTimeScale(3)!=null&&clockSession.pendingTestTimeScale==0,"Test sessions reject malformed speed ladder values");
                clockSession.Config.testTimeScale=8;clockSession.HeadlessProbeClient=true;clockDefinition=ScriptableObject.CreateInstance<PlanetDefinition>();clockDefinition.bodyId=1;clockDefinition.radius=120000;clockDefinition.terrainHeight=0;clockDefinition.gravitationalParameter=9.81*120000*120000;clockSession.headlessDefinition=clockDefinition;
                clockSession.latest=new SurvivalSnapshot{tick=20,simulationSeconds=10,self=new IndustrialActor{health=100},vitals=new SurvivalPlayerRecord()};
                var surface=new PlanetSurface(clockDefinition);var point=surface.ProjectToSurface(new Double3(0,120000,0),.05);var accelerated=new SurvivalMotion{actor=1,tick=20,epoch=1,pose=new FramePose{body=1,x=point.x,y=point.y,z=point.z},grounded=true,forwardZ=1};var reference=accelerated.Copy();
                var input=new SurvivalInput{sequence=1,epoch=1,y=1,lookX=8,lookY=3,jump=true};clockSession.PredictMotion(accelerated,input,1f/30);
                for(int sub=0;sub<8;sub++)clockSession.PredictMotionStep(reference,input.Substep(sub),1f/30,10+(sub+1)/30.0);
                check(accelerated.tick==21&&accelerated.pose.Distance(reference.pose)<1e-8&&accelerated.pitch==reference.pitch&&Math.Abs(accelerated.verticalSpeed-reference.verticalSpeed)<1e-8,"An 8x predicted input runs eight ordinary fixed steps, consumes look/jump once and advances one acknowledged transport tick");
                using(var replayUniverse=SurvivalUniverse.Create("walking-replay","native",73129,ServerDefinition(73129))){
                    clockSession.universe=replayUniverse;
                    var replay=reference.Copy();
                    replay.tick=20;replay.pose=new FramePose{body=1,x=point.x,y=point.y,z=point.z};replay.grounded=true;replay.verticalSpeed=0;
                    SurvivalMovement.ResetWalkingVelocity(replay);
                    var perTick=replay.Copy();
                    clockSession.PredictMotion(perTick,input,1f/30);
                    double end=replayUniverse.Galaxy.Time;
                    replayUniverse.Advance(10);
                    clockSession.PredictMotionDuringReplay(replay,input,1f/30);
                    check(replayUniverse.Galaxy.Time==10&&replay.pose.Distance(perTick.pose)<1e-8&&replay.verticalSpeed==perTick.verticalSpeed,
                        "Walking replay preserves collision and movement without publishing orbital states for intermediate substeps");
                    clockSession.FinishPredictionReplay(replay);
                    check(Math.Abs(replayUniverse.Galaxy.Time-end)<1e-7,
                        "Completing a surface replay publishes the same final world time as per-substep prediction");
                    clockSession.universe=null;
                }
                check(clockSession.RequestTestTimeScale(8)==null&&clockSession.pendingTestTimeScale==8,"Enabled test controls stage a bounded server-wide clock change");check(clockSession.RequestTestTimeScale(16)!=null&&clockSession.pendingTestTimeScale==8,"Test controls reject speeds above the measured 8x ceiling without changing the pending clock");
                for(uint sequence=1;sequence<=71;sequence++){
                    clockSession.RememberInput(new SurvivalInput{sequence=sequence});
                    clockSession.predictionHistory[sequence]=accelerated;
                }
                check(clockSession.unacknowledged.Count==60&&clockSession.unacknowledged[0].sequence==12&&
                    clockSession.unacknowledged[59].sequence==71&&clockSession.predictionHistory.Count==60,
                    "An acknowledgement stall keeps accepting new input and trims only the oldest replay samples");
                var clockPacket=new SurvivalSnapshot{testTimeScale=8,self=new IndustrialActor(),vitals=new SurvivalPlayerRecord()};check(Envelope(clockPacket).testTimeScale==8&&LeanSnapshot(clockPacket).testTimeScale==8,"Large and lean snapshot envelopes preserve the authoritative test clock");
            }finally{if(clockObject!=null)UnityEngine.Object.DestroyImmediate(clockObject);if(clockDefinition!=null)UnityEngine.Object.DestroyImmediate(clockDefinition);DiagnosticMultipleSessions=previousMultiple;}
            var a=new SurvivalMotion{actor=1,tick=10,epoch=1,pose=new FramePose{body=1,y=10000},forwardZ=1};var b=a.Copy();b.tick++;b.pose.x=.2;
            var view=SurvivalClientPresentation.Sample(a,b,.5f,new Vector2(5,2),default);
            check(Math.Abs(view.pose.x-.1)<1e-8&&Math.Abs(view.pitch+2)<1e-6&&view.forwardX>0,"A render between simulation ticks interpolates walking and applies unconsumed mouse look without a server round trip");
            check(b.pose.x==.2&&b.pitch==0&&b.forwardX==0&&b.tick==11,"Render sampling cannot mutate prediction, input history or authoritative simulation time");
            var next=SurvivalClientPresentation.Sample(a,b,.75f,new Vector2(8,3),default);check(next.pose.x>view.pose.x&&next.forwardX>view.forwardX&&next.pitch<view.pitch,"Multiple render frames can advance presentation and mouse look between fixed simulation ticks");
            var corrected=b.Copy();corrected.forwardX=.174f;corrected.forwardZ=.985f;corrected.pitch=8;
            var continued=SurvivalClientPresentation.Sample(null,corrected,1,Vector2.zero,default);
            SurvivalClientPresentation.ApplyOwnerLook(view,continued,Vector2.zero);
            check(Math.Abs(continued.pitch-view.pitch)<1e-5&&Vector3.Angle(SurvivalMovement.Forward(view),
                SurvivalMovement.Forward(continued))<.05f,"A reconciled turn cannot rotate the camera when the player gives no new input");
            SurvivalClientPresentation.ApplyOwnerLook(view,continued,new Vector2(12,3));
            check(Math.Abs(continued.pitch-view.pitch+3)<1e-5&&Math.Abs(Vector3.Angle(SurvivalMovement.Forward(view),
                SurvivalMovement.Forward(continued))-12)<.02f,"The owner camera applies the new mouse delta once during reconciliation");
            b.epoch++;view=SurvivalClientPresentation.Sample(a,b,.2f,Vector2.zero,default);check(view.pose.x==b.pose.x,"Respawns and control-frame resets do not interpolate across authority epochs");
            var walkingHistory=new System.Collections.Generic.Dictionary<uint,SurvivalMotion>{{1,a},{2,a}};
            var stalled=a.Copy();stalled.tick=70;
            float allLook=0;
            bool replayedJump=false;
            SurvivalPrediction.ReplayRecent(stalled,73,new[]{
                new SurvivalInput{sequence=1,lookX=1,jump=true},new SurvivalInput{sequence=2,lookX=2},
                new SurvivalInput{sequence=3,lookX=3,cumulativeLook=true},new SurvivalInput{sequence=4,lookX=4},new SurvivalInput{sequence=5,lookX=5}},
                walkingHistory,1f/30,(state,input,dt)=>{state.tick++;state.sequence=input.sequence;allLook+=input.lookX;replayedJump|=input.jump;});
            check(stalled.tick==73&&stalled.sequence==5&&walkingHistory.Count==3&&!walkingHistory.ContainsKey(1)&&
                allLook==15&&replayedJump,"Delayed walking acknowledgements preserve the prediction clock without dropping pending mouse or jump edges");
            var single=new SurvivalMotion{tick=91,sequence=12,epoch=3,pose=new FramePose{body=1,y=10000},grounded=true,forwardZ=1};
            var predecessor=SurvivalPrediction.ReplayRecent(single,92,new[]{new SurvivalInput{sequence=19}},walkingHistory,1f/30,
                (state,input,dt)=>{state.tick++;state.sequence=input.sequence;state.pose.x+=.2;});
            var interpolated=SurvivalClientPresentation.Sample(predecessor,single,.5f,Vector2.zero,default);
            check(predecessor.tick==91&&predecessor.sequence==12&&Math.Abs(interpolated.pose.x-.1)<1e-8,
                "A walking replay uses its actual preceding fixed tick for interpolation even when acknowledged inputs skipped sequence numbers");
            float steering=0;bool toggled=false;
            SurvivalPrediction.ReplayRecent(single,93,new[]{
                new SurvivalInput{sequence=20,lookX=90,toggleLock=true},new SurvivalInput{sequence=21,lookX=3}},walkingHistory,1f/30,
                (state,input,dt)=>{state.tick++;steering=input.lookX;toggled=input.toggleLock;});
            check(steering==3&&toggled,"A pilot replay keeps the current steering sample instead of reapplying elapsed mouse steering");
            RunCorrectionZoneChecks(check);
            var payload=SurvivalSnapshotEncoding.Encode(new SurvivalSnapshot{
                self=new IndustrialActor{id=1},motion=a,changed=new System.Collections.Generic.List<SurvivalEntity>{
                    new SurvivalEntity{id=11,kind="fixture",data=new string('x',3000)}}});
            var compressed=SurvivalSnapshotEncoding.EncodeWire(payload);
            var roundTrip=SurvivalSnapshotEncoding.DecodeWire(compressed);
            check(compressed.Length<payload.Length/2&&roundTrip.self.id==1&&roundTrip.changed[0].data.Length==3000,
                "The snapshot wire compresses repeated state and preserves its exact gameplay data");
            bool rejectsOverflow=false;
            compressed[1]=1;compressed[2]=0;
            try{SurvivalSnapshotEncoding.DecodeWire(compressed);}catch(System.IO.InvalidDataException){rejectsOverflow=true;}
            check(rejectsOverflow,"Snapshot decoding bounds the expanded data by the declared size");
            var world=new IndustrialWorld{multiplayer=new SurvivalSessionState()};var actor=world.Register(71,new FramePose{body=1,y=10000});actor.inventory.EnableSlots(40);actor.inventory.Add("water",8);var layout=ShipModules.Starter(actor.id);layout.id=world.AllocateId();world.ships.Add(layout);var ship=new SurvivalShipState{entity=layout.id,owner=actor.id,pose=actor.pose};world.multiplayer.ships.Add(ship);
            using(var authority=new IndustrialAuthority(world)){
                world.InventoryPoseResolver=pose=>SurvivalShipInteriorModel.World(ship,pose);
                int slot=actor.inventory.items.Find(s=>s.item=="water").slot;
                check(authority.MoveInventory(actor.id,new InventoryAddress{slot=slot},new InventoryAddress{slot=5},4,"water")==null&&actor.inventory.Count("water")==8&&actor.inventory.AtSlot(5).count==4,"Backpack/action-bar split transfers conserve items through the authoritative inventory transaction");
                check(authority.MoveInventory(actor.id,new InventoryAddress{slot=5},new InventoryAddress{slot=6},1,"ration")!=null&&actor.inventory.AtSlot(5).count==4,"A stale dragged-item identity cannot move a replacement stack");
                var local=new FramePose{body=1,frame=ship.entity};check(authority.DropInventory(actor.id,new InventoryAddress{slot=5},2,local,actor.pose,"water")==null&&world.droppedItems.Count==1&&actor.inventory.Count("water")==6,"Carried items can be dropped into a recoverable container in a stable multiplayer ship frame");
                var drop=world.droppedItems[0];var stack=drop.inventory.items[0];check(authority.MoveInventory(actor.id,new InventoryAddress{section="ground",entity=drop.id,slot=stack.slot},new InventoryAddress{slot=5},2,"water")==null&&actor.inventory.Count("water")==8,"Recovering a ship-local dropped stack conserves the same carried inventory");
            }
        }
        static void RunWalkingRecoveryChecks(Action<bool,string> check){
            var before=new SurvivalMotion{epoch=1,pose=new FramePose{body=1,y=12000000},forwardZ=1};
            var after=before.Copy();
            var offset=new Double3(0,0,2.5);
            var profile=new SurvivalCorrectionProfile(1.25,3,1.25);
            float elapsed=1f/60;
            var recovery=profile.Smooth(offset,elapsed,1)-offset;
            var stalled=SurvivalClientPresentation.LimitWalkingRecovery(before,after,Vector2.up,recovery,elapsed);
            check(recovery.z<-.01&&Math.Abs(stalled.z)<1e-8,
                "A held forward key cannot produce a backward step from soft correction between prediction ticks");
            after.pose.z=.04;
            var moving=SurvivalClientPresentation.LimitWalkingRecovery(before,after,Vector2.up,recovery,elapsed);
            check(Math.Abs(moving.z+.01)<1e-7,"Walking keeps at least three quarters of its predicted forward progress while correcting");
            var strafe=SurvivalClientPresentation.LimitWalkingRecovery(before,before,Vector2.right,
                new Double3(-.04,0,.005),elapsed);
            check(Math.Abs(strafe.x)<1e-8&&strafe.z>0,"Correction cannot pull against a held strafe while the cross-axis correction can settle");
            var idle=SurvivalClientPresentation.LimitWalkingRecovery(before,before,Vector2.zero,new Double3(0,0,-.6),elapsed);
            check(idle.z<0&&Math.Abs(idle.z)<.011,"An idle walker releases delayed correction at a bounded render-time speed");
        }
        static void RunCorrectionZoneChecks(Action<bool,string> check){
            bool multiple=DiagnosticMultipleSessions;DiagnosticMultipleSessions=true;
            var fixture=new GameObject("Owner movement correction zone checks");var session=fixture.AddComponent<SurvivalNetworkSession>();
            try{
                session.Config=ReadServerConfig("{}");
                var walking=new SurvivalMotion{actor=1,epoch=1,pose=new FramePose{body=1,y=10000}};
                var driving=walking.Copy();driving.vehicle=new SurvivalVehicleState{entity=2,pose=driving.pose};
                var flying=walking.Copy();flying.ship=new SurvivalShipState{entity=3,pose=flying.pose,rotationW=1,landed=false};
                var interior=flying.Copy();interior.interior=true;interior.pose.frame=3;
                foreach(var test in new[]{(walking,1.25,3d),(driving,4d,10d),(flying,20d,50d),(interior,1.25,3d)}){
                    var (motion,free,hard)=test;
                    var profile=session.CorrectionProfile(motion);
                    check(profile.freeError==free&&profile.snapDistance==hard,"The active movement frame selects its own free and hard distances");
                    session.ResetPresentation();session.snapPresentation=false;
                    session.predicted=motion.Copy();session.predicted.pose.x=free;
                    session.ReconcilePresentation(motion);
                    check(profile.Smooth(session.visualCorrection,1,1).x==-free,
                        "A snapshot at the free boundary leaves the visible position alone over time");
                    var previous=session.predicted;session.predicted=motion.Copy();session.predicted.pose.x=(free+hard)*.5;
                    session.ReconcilePresentation(previous);
                    var excess=session.visualCorrection;
                    var eased=profile.Smooth(excess,1f/60,1);
                    check(eased.Magnitude>free&&eased.Magnitude<excess.Magnitude&&
                        (excess-eased).Magnitude<=(hard-free)/60+.00001,"The middle zone corrects only the excess at a bounded rate");
                    previous=session.predicted;session.predicted=motion.Copy();session.predicted.pose.x=hard;
                    session.ReconcilePresentation(previous);
                    check(!session.snapPresentation&&Math.Abs(session.visualCorrection.Magnitude-hard)<1e-6&&
                        !session.ConfirmHardCorrection(21,true,false)&&!session.ConfirmHardCorrection(21,true,false)&&
                        session.ConfirmHardCorrection(24,true,false),
                        "Presentation drift stays smooth until two distinct, nearby snapshots confirm the hard limit");
                }
                session.ResetPresentation();
                check(!session.ConfirmHardCorrection(30,true,false)&&!session.ConfirmHardCorrection(33,false,false)&&
                    !session.ConfirmHardCorrection(36,true,false)&&!session.ConfirmHardCorrection(48,true,false)&&
                    session.ConfirmHardCorrection(51,true,true),
                    "An isolated breach expires while a severe comparable displacement can still reset immediately");
                session.Config=ReadServerConfig("{\"walkFreeError\":0.75,\"walkSnap\":2,\"vehicleFreeError\":2,\"shipFreeError\":15}");
                var clientConfig=session.PublicConfig();
                check(clientConfig.walkFreeError==.75&&clientConfig.walkSnap==2&&clientConfig.vehicleFreeError==2&&clientConfig.shipFreeError==15,
                    "Operator correction zones reach clients in the public server configuration");
                session.Config=ReadServerConfig("{\"walkSnap\":0.5}");
                check(session.CorrectionProfile(walking).freeError==.25,"A legacy tight hard limit receives a smaller automatic free zone");
                bool rejected=false;
                try{ReadServerConfig("{\"walkFreeError\":3,\"walkSnap\":3}");}catch(ArgumentOutOfRangeException){rejected=true;}
                check(rejected,"Server configuration rejects a free zone at or above its hard snap limit");
            }finally{DestroyImmediate(fixture);DiagnosticMultipleSessions=multiple;}
        }
        static void RunShipLandingPresentationChecks(Action<bool,string> check){
            bool multiple=DiagnosticMultipleSessions;DiagnosticMultipleSessions=true;
            var go=new GameObject("Recall proxy promotion and landed ramp presentation");var session=go.AddComponent<SurvivalNetworkSession>();var definition=ScriptableObject.CreateInstance<PlanetDefinition>();definition.radius=10000;definition.terrainHeight=0;definition.oceanHeight=-35;
            try{
                const long id=85;var ship=new SurvivalShipState{entity=10,owner=1,landed=false,pose=new FramePose{body=1,y=12000}};
                session.visible[id]=new SurvivalEntity{id=id,kind="ship-proxy",pose=ship.pose};session.clientShips[ship.entity]=ship;session.entityPositions[id]=new Double3(0,15000,0);
                session.PrepareShipPoses(.2f);check(Math.Abs(session.presentedShips[10].point.y-14400)<.001,"Airborne ship presentation interpolates from the previous coarse proxy");
                session.visible[id].kind="ship";for(int i=0;i<60;i++)session.PrepareShipPoses(.2f);
                check(Math.Abs(session.presentedShips[10].point.y-12000)<.01&&(session.entityPositions[id]-session.presentedShips[10].point).Magnitude<1e-9,"Detailed ship promotion updates the presentation origin every frame instead of remaining suspended near the old proxy");
                ship.pose.y=10008.3;ship.landed=true;session.entityPositions[id]=new Double3(0,14000,0);session.shipPresentationRotations[10]=Quaternion.Euler(0,0,40);session.PrepareShipPoses(.001f);
                check((session.presentedShips[10].point-new Double3(0,10008.3,0)).Magnitude<1e-9&&Quaternion.Angle(session.presentedShips[10].rotation,Quaternion.identity)<.001,"Landing immediately aligns the rendered ship and attitude with authoritative boarding contacts, even at a low render blend");
                var touchdown=new SurvivalMotion{actor=1,tick=101,sequence=11,pose=ship.pose,ship=ship.Copy()};
                touchdown.ship.pilot=1;
                var approach=touchdown.Copy();approach.tick--;approach.sequence--;approach.ship.landed=false;approach.ship.autoFlight=true;approach.pose.y+=75;approach.ship.pose.y+=75;
                var lagOffset=new Double3(0,20,0);
                var tilt=Quaternion.Euler(0,0,40);
                var groundSurface=new PlanetSurface(definition);
                var unsafeDisplay=SurvivalClientPresentation.Sample(null,approach,1,Vector2.zero,new Double3(0,-150,0),new Double3(0,-100,0),Quaternion.identity);
                check(unsafeDisplay.pose.Distance(unsafeDisplay.ship.pose)==0&&
                    SurvivalClientPresentation.ShipGroundClearance(unsafeDisplay.ship,groundSurface)<-.35&&
                    SurvivalClientPresentation.ShipGroundClearance(approach.ship,groundSurface)>0,
                    "The cockpit and hull share the sampled pose and the ground check detects a buried visual correction");
                var viewed=SurvivalClientPresentation.Sample(approach,touchdown,.1f,Vector2.zero,lagOffset,lagOffset,tilt);
                check(viewed.pose.Distance(touchdown.pose)==0&&viewed.ship.pose.Distance(touchdown.ship.pose)==0&&Quaternion.Angle(ShipRotation(viewed.ship),Quaternion.identity)<.001f,
                    "Touchdown clears flight interpolation and residual correction while the pilot is still seated");
                session.Config=new SurvivalServerConfig();
                session.predicted=touchdown;session.visualCorrection=session.visualShipCorrection=lagOffset;session.visualShipRotationCorrection=tilt;
                session.ReconcilePresentation(approach);
                check(session.visualCorrection.Magnitude==0&&session.visualShipCorrection.Magnitude==0&&session.visualShipRotationCorrection==Quaternion.identity,
                    "Reconciliation cannot reintroduce a flight correction after touchdown");
                var manual=approach.Copy();manual.ship.autoFlight=false;manual.ship.pose.y+=20;manual.pose=manual.ship.pose;
                session.predicted=approach;
                session.visualCorrection=session.visualShipCorrection=new Double3(0,-75,0);
                session.ReconcilePresentation(manual);
                check(session.visualCorrection.Magnitude==0&&session.visualShipCorrection.Magnitude==0,
                    "Entering an automatic descent drops stale manual-flight corrections");
                session.predicted=touchdown;
                var profile=session.ShipCorrectionProfile;
                check(profile.Smooth(lagOffset,.1f,1).Magnitude==20&&profile.Smooth(lagOffset,.1f,1,keepFreeZone:false).Magnitude<20,
                    "Automatic descent corrects offsets inside the manual flight free zone");
                session.visualMotion=viewed;session.PrepareShipPoses(.001f);
                check((session.presentedShips[10].point-SurvivalVehicleSimulation.Position(touchdown.ship.pose)).Magnitude<1e-9,
                    "The occupied landed ship renders at the same parked pose as its pilot camera");
                session.predicted=session.visualMotion=null;
                var drawn=ship.Copy();var p=session.presentedShips[10];drawn.pose.x=p.point.x;drawn.pose.y=p.point.y;drawn.pose.z=p.point.z;drawn.rotationX=p.rotation.x;drawn.rotationY=p.rotation.y;drawn.rotationZ=p.rotation.z;drawn.rotationW=p.rotation.w;
                var layout=ShipModules.Starter(1);var surface=new PlanetSurface(definition);var authorityRamp=new SurvivalShipInteriorModel(layout,ship,surface);var visualRamp=new SurvivalShipInteriorModel(layout,drawn,surface);
                check(Math.Abs(authorityRamp.rampFootY-visualRamp.rampFootY)<.001&&Math.Abs(visualRamp.rampFootY+8.3)<.3,"The displayed landed ramp has the same reachable ground endpoint and slope as server walking collision");
                session.ReceiveShipStates(new SurvivalSnapshot{motion=new SurvivalMotion(),removed=new System.Collections.Generic.List<long>{id}});
                check(!session.entityPositions.ContainsKey(id)&&!session.shipPresentationRotations.ContainsKey(10)&&!session.clientShips.ContainsKey(10),"Leaving interest clears the ship's old presentation origin and attitude");
                ship.pose.y=20000;ship.landed=false;session.clientShips[10]=ship;session.PrepareShipPoses(.001f);
                check(Math.Abs(session.presentedShips[10].point.y-20000)<1e-9,"Interest re-entry starts at the current ship position without dragging it from stale cached coordinates");
            }finally{session.ClearParentPresentations();DestroyImmediate(go);DestroyImmediate(definition);DiagnosticMultipleSessions=multiple;}
        }
    }
}
#endif
