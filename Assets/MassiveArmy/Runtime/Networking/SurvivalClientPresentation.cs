using System;
using MassiveArmy.Industrial;
using MassiveArmy.Planetary;
using UnityEngine;
namespace MassiveArmy.Networking {
    internal readonly struct SurvivalCorrectionProfile {
        internal readonly double freeError,snapDistance;
        internal SurvivalCorrectionProfile(double freeError,double snapDistance,double defaultFreeError){
            this.snapDistance=snapDistance;
            this.freeError=freeError>0?freeError:Math.Min(defaultFreeError,snapDistance*.5);
        }
        internal bool ShouldSnap(double error)=>error>=snapDistance;
        internal Double3 Smooth(Double3 offset,float elapsed,int timeScale,bool keepFreeZone=true){
            double distance=offset.Magnitude,free=keepFreeZone?freeError:0;
            if(distance<=free)return offset;
            double excess=distance-free;
            double seconds=elapsed*timeScale;
            double correction=Math.Min(excess*(1-Math.Exp(-6*seconds)),(snapDistance-free)*seconds);
            return offset*((distance-correction)/distance);
        }
    }
    internal static class SurvivalClientPresentation {
        internal static bool SameFrame(SurvivalMotion a,SurvivalMotion b)=>SameJourney(a,b)&&a.ship?.passages==b.ship?.passages;
        /// <summary>Like SameFrame, but a wormhole may lie between the two. Places cannot be compared across one; clocks can.</summary>
        internal static bool SameJourney(SurvivalMotion a,SurvivalMotion b)=>a!=null&&b!=null&&a.epoch==b.epoch&&a.pose.body==b.pose.body&&a.pose.frame==b.pose.frame&&a.interior==b.interior&&a.ship?.entity==b.ship?.entity&&a.vehicle?.entity==b.vehicle?.entity;
        /// <summary>On the same deck both times, even if the ship went through a wormhole in between.</summary>
        internal static bool SameDeck(SurvivalMotion a,SurvivalMotion b)=>a!=null&&b!=null&&a.interior&&b.interior&&a.ship!=null&&b.ship!=null&&a.vehicle==null&&b.vehicle==null&&a.epoch==b.epoch&&a.ship.entity==b.ship.entity&&a.pose.body==b.pose.body&&a.pose.frame==b.pose.frame;
        internal static bool WalkingRampTransition(SurvivalMotion a,SurvivalMotion b)=>
            a!=null&&a.interior!=b.interior&&a.epoch==b.epoch&&a.pose.body==b.pose.body&&
            a.vehicle==null&&b.vehicle==null&&!a.eva&&!b.eva&&
            (a.interior?a.ship?.landed==true&&b.ship==null:b.ship?.landed==true&&a.ship==null);
        internal static bool Adjacent(SurvivalMotion a,SurvivalMotion b)=>a.sequence!=0?b.sequence==a.sequence+1:a.sequence==b.sequence&&a.tick+1==b.tick;
        internal static bool AtParkedShipControls(SurvivalMotion motion)=>motion.ship?.landed==true&&!motion.interior&&motion.vehicle==null;
        internal static Double3 WalkingCorrection(SurvivalMotion state,Double3 offset){
            var up=state.interior?Vector3.up:PlanetPrecisionPolicy.Direction(SurvivalVehicleSimulation.Position(state.pose));
            return offset-new Double3(up)*(offset.x*up.x+offset.y*up.y+offset.z*up.z);
        }
        internal static Double3 LimitWalkingRecovery(SurvivalMotion previousView,SurvivalMotion view,Vector2 movement,
            Double3 recovery,float elapsed){
            // Use render time for the correction budget even on accelerated servers.
            double speedLimit=movement.sqrMagnitude>.001f?1.75:.65;
            double length=recovery.Magnitude;
            double limit=speedLimit*elapsed;
            if(length>limit)recovery*=limit/length;
            if(movement.sqrMagnitude<=.001f||!SameFrame(previousView,view))return recovery;

            var up=view.interior?Vector3.up:PlanetPrecisionPolicy.Direction(SurvivalVehicleSimulation.Position(view.pose));
            var forward=SurvivalMovement.Tangent(SurvivalMovement.Forward(view),up);
            var direction=(forward*movement.y+Vector3.Cross(up,forward)*movement.x).normalized;
            double Dot(Double3 value)=>value.x*direction.x+value.y*direction.y+value.z*direction.z;
            double against=-Dot(recovery);
            if(against<=0)return recovery;
            var advance=SurvivalVehicleSimulation.Position(view.pose)-SurvivalVehicleSimulation.Position(previousView.pose);
            // Never spend more than a quarter of real forward progress on pulling
            // the view back, including frames where prediction makes no progress.
            double allowed=Math.Max(0,Dot(advance))*.25;
            return against>allowed?recovery+new Double3(direction)*(against-allowed):recovery;
        }
        internal static void ApplyOwnerLook(SurvivalMotion previousView,SurvivalMotion view,Vector2 frameLook){
            bool ramp=WalkingRampTransition(previousView,view);
            if(!ramp&&!SameFrame(previousView,view)&&!SameDeck(previousView,view))return;
            // Steering a ship moves the craft itself. Free look stays local to
            // the camera so rewinding simulation never replays mouse motions.
            if(view.vehicle==null&&view.ship!=null&&!view.interior&&view.ship.pilot==view.actor)return;
            int pitchLimit=view.vehicle!=null?60:85;
            view.pitch=Mathf.Clamp(previousView.pitch-frameLook.y,-pitchLimit,pitchLimit);
            if(view.vehicle!=null||view.ship!=null&&!view.interior){
                view.viewYaw=Mathf.Clamp(previousView.viewYaw+frameLook.x,-100,100);
                return;
            }
            var oldUp=previousView.interior?Vector3.up:PlanetPrecisionPolicy.Direction(SurvivalVehicleSimulation.Position(previousView.pose));
            var newUp=view.interior?Vector3.up:PlanetPrecisionPolicy.Direction(SurvivalVehicleSimulation.Position(view.pose));
            var heading=SurvivalMovement.Forward(previousView);
            if(ramp){
                var shipRotation=SurvivalShipInteriorModel.Rotation(previousView.interior?previousView.ship:view.ship);
                heading=(previousView.interior?shipRotation:Quaternion.Inverse(shipRotation))*heading;
            }else heading=Quaternion.FromToRotation(oldUp,newUp)*heading;
            heading=Quaternion.AngleAxis(frameLook.x,newUp)*SurvivalMovement.Tangent(heading,newUp);
            view.forwardX=heading.x;view.forwardY=heading.y;view.forwardZ=heading.z;
        }
        internal static bool Interpolates(SurvivalMotion previous,SurvivalMotion current)=>SameFrame(previous,current)&&(SurvivalPrediction.IsWalking(current)
            ?previous.tick+1==current.tick:Adjacent(previous,current));
        /// <summary>A step to blend from when a ship has just crossed: the far side, one step back along its flight. No path joins
        /// the two ends, so without it the view would stand still for a tick.</summary>
        internal static SurvivalMotion BeforePassage(SurvivalMotion now,double seconds){
            var before=now.Copy();before.tick--;before.sequence--;var ship=before.ship;
            ship.pose.x-=ship.velocityX*seconds;ship.pose.y-=ship.velocityY*seconds;ship.pose.z-=ship.velocityZ*seconds;
            if(!before.interior&&before.vehicle==null)before.pose=ship.pose;
            return before;
        }
        internal static SurvivalMotion Sample(SurvivalMotion previous,SurvivalMotion current,float fraction,Vector2 pendingLook,Double3 correction,Double3 shipCorrection=default,Quaternion shipRotationCorrection=default,Double3? orbitCentre=null,Double3? earlierCentre=null,Double3? drawnCentre=null){
            var view=current.Copy();if(current.ship!=null&&!current.interior&&current.vehicle==null&&current.ship.pilot==current.actor)pendingLook=Vector2.zero;fraction=Mathf.Clamp01(fraction);
            bool parkedControls=AtParkedShipControls(current);
            if(parkedControls)correction=default;
            bool interpolate=Interpolates(previous,current);
            if(interpolate){
                if(!parkedControls){
                    view.pose.x=Mathf.LerpUnclamped(0,1,fraction)*(current.pose.x-previous.pose.x)+previous.pose.x;
                    view.pose.y=previous.pose.y+(current.pose.y-previous.pose.y)*fraction;view.pose.z=previous.pose.z+(current.pose.z-previous.pose.z)*fraction;
                }
                if(view.ship!=null&&!view.ship.landed){var a=SurvivalVehicleSimulation.Position(previous.ship.pose);var b=SurvivalVehicleSimulation.Position(current.ship.pose);var point=a+(b-a)*fraction;view.ship.pose.x=point.x;view.ship.pose.y=point.y;view.ship.pose.z=point.z;var q=Quaternion.Slerp(SurvivalShipInteriorModel.Rotation(previous.ship),SurvivalShipInteriorModel.Rotation(current.ship),fraction);view.ship.rotationX=q.x;view.ship.rotationY=q.y;view.ship.rotationZ=q.z;view.ship.rotationW=q.w;}
                if(view.vehicle!=null){var a=previous.vehicle.pose;var b=current.vehicle.pose;view.vehicle.pose.x=a.x+(b.x-a.x)*fraction;view.vehicle.pose.y=a.y+(b.y-a.y)*fraction;view.vehicle.pose.z=a.z+(b.z-a.z)*fraction;var q=Quaternion.Slerp(SurvivalVehicleSimulation.Rotation(previous.vehicle),SurvivalVehicleSimulation.Rotation(current.vehicle),fraction);view.vehicle.rotationX=q.x;view.vehicle.rotationY=q.y;view.vehicle.rotationZ=q.z;view.vehicle.rotationW=q.w;}
            }
            else if(WalkingRampTransition(previous,current)&&Adjacent(previous,current)){
                var prior=current.interior?SurvivalShipInteriorModel.Local(current.ship,previous.pose)
                    :SurvivalShipInteriorModel.World(previous.ship,previous.pose);
                view.pose.x=prior.x+(current.pose.x-prior.x)*fraction;
                view.pose.y=prior.y+(current.pose.y-prior.y)*fraction;
                view.pose.z=prior.z+(current.pose.z-prior.z)*fraction;
            }
            view.pose.x+=correction.x;view.pose.y+=correction.y;view.pose.z+=correction.z;
            if(view.vehicle!=null){view.vehicle.pose.x+=correction.x;view.vehicle.pose.y+=correction.y;view.vehicle.pose.z+=correction.z;}
            if(view.ship!=null&&!view.ship.landed){view.ship.pose.x+=shipCorrection.x;view.ship.pose.y+=shipCorrection.y;view.ship.pose.z+=shipCorrection.z;if(Quaternion.Dot(shipRotationCorrection,shipRotationCorrection)>.5f){var q=shipRotationCorrection*SurvivalShipInteriorModel.Rotation(view.ship);view.ship.rotationX=q.x;view.ship.rotationY=q.y;view.ship.rotationZ=q.z;view.ship.rotationW=q.w;}}
            if(orbitCentre.HasValue&&view.ship!=null&&!view.ship.landed){
                var centre=orbitCentre.Value;
                var actual=SurvivalVehicleSimulation.Position(current.ship.pose)-centre;
                double radius=actual.Magnitude;
                if(interpolate){
                    double earlier=(SurvivalVehicleSimulation.Position(previous.ship.pose)-(earlierCentre??centre)).Magnitude;
                    radius=earlier+(radius-earlier)*fraction;
                }
                // Keep tangential smoothing without turning it into a change in altitude.
                // The centre moves too, so draw round where it is at this instant.
                centre=drawnCentre??centre;
                var drawn=SurvivalVehicleSimulation.Position(view.ship.pose)-centre;
                double drawnRadius=drawn.Magnitude;
                var point=centre+(drawnRadius>1e-12?drawn*(radius/drawnRadius):actual);
                view.ship.pose.x=point.x;view.ship.pose.y=point.y;view.ship.pose.z=point.z;
                if(!view.interior&&view.vehicle==null){view.pose.x=point.x;view.pose.y=point.y;view.pose.z=point.z;}
            }
            if(view.ship!=null&&(view.ship.autoFlight||view.ship.landed)&&!view.interior&&view.vehicle==null)
                view.pose=view.ship.pose;
            if(view.vehicle!=null||view.ship!=null&&!view.interior){view.viewYaw=Mathf.Clamp(view.viewYaw+pendingLook.x,-100,100);view.pitch=Mathf.Clamp(view.pitch-pendingLook.y,view.vehicle!=null?-60:-85,view.vehicle!=null?60:85);}
            else{var up=view.interior?Vector3.up:PlanetPrecisionPolicy.Direction(SurvivalVehicleSimulation.Position(view.pose));var heading=Quaternion.AngleAxis(pendingLook.x,up)*SurvivalMovement.Forward(view);view.forwardX=heading.x;view.forwardY=heading.y;view.forwardZ=heading.z;view.pitch=Mathf.Clamp(view.pitch-pendingLook.y,-85,85);}
            return view;
        }

        internal static double ShipGroundClearance(SurvivalShipState ship,PlanetSurface surface)
        {
            var point=SurvivalVehicleSimulation.Position(ship.pose);
            if(point.Magnitude-surface.Definition.radius>surface.Definition.ReliefBound+150)return double.PositiveInfinity;
            var rotation=SurvivalShipInteriorModel.Rotation(ship);
            double minimum=double.PositiveInfinity;
            for(int z=-1;z<=1;z++)
            for(int x=-1;x<=1;x++)
            {
                var foot=point+Double3.Rotate(rotation,new Double3(x*26,-8,z*50));
                double height=surface.SampleHeight(PlanetPrecisionPolicy.Direction(foot));
                minimum=Math.Min(minimum,foot.Magnitude-surface.Definition.radius-height);
            }
            return minimum;
        }
    }
    public sealed partial class SurvivalNetworkSession {
        SurvivalMotion previousRenderState,visualMotion;Double3 visualCorrection,visualShipCorrection;Quaternion visualShipRotationCorrection=Quaternion.identity;bool snapPresentation;
        long hardCandidateTick=-1;
        internal SurvivalMotion VisualMotion=>visualMotion;
        /// <summary>Checks work out what a player would be shown without a scene to show it in.</summary>
        internal bool DrawsHeadless;
        bool InWarp(SurvivalShipState ship)=>ship?.navigating==true&&!string.IsNullOrEmpty(ship.physics)
            &&PresentationPhysics(ship).navigation.phase==NavigationPhase.Warp;

        void ClearWarpCorrection(SurvivalMotion motion){
            visualShipCorrection=default;
            visualShipRotationCorrection=Quaternion.identity;
            if(!motion.interior&&motion.vehicle==null)visualCorrection=default;
        }

        /// <summary>When the newest step is the one that went through, blends from the far side instead of from nowhere.
        /// Without it the drawn clock leaps to the end of the step. Feet and their smoothing are on the deck, so they carry on.</summary>
        void BlendFromPassage(SurvivalMotion near){
            if(near?.ship==null||predicted?.ship==null||near.ship.entity!=predicted.ship.entity||near.ship.passages==predicted.ship.passages)return;
            previousRenderState=SurvivalClientPresentation.BeforePassage(predicted,(double)Config.testTimeScale/Config.tickRate);
            if(SurvivalClientPresentation.SameDeck(near,predicted))previousRenderState.pose=near.pose;
        }
        void ReconcilePresentation(SurvivalMotion before,SurvivalMotion replayPrevious=null){
            bool ramp=SurvivalClientPresentation.WalkingRampTransition(before,predicted);
            if(!ramp&&!SurvivalClientPresentation.SameFrame(before,predicted))return;
            float fraction=clientAccumulator*Config.tickRate;
            var oldView=SurvivalClientPresentation.Sample(previousRenderState,before,fraction,Vector2.zero,
                ramp?visualCorrection:default,ramp?visualShipCorrection:default,ramp?visualShipRotationCorrection:default);
            previousRenderState=replayPrevious;
            if(previousRenderState==null&&predicted.sequence>0&&predictionHistory.TryGetValue(predicted.sequence-1,out var prior)&&
                SurvivalClientPresentation.SameFrame(prior,predicted))previousRenderState=prior.Copy();
            if(previousRenderState==null||!SurvivalClientPresentation.SameFrame(previousRenderState,predicted))BlendFromPassage(replayPrevious??StepBefore());
            var newView=SurvivalClientPresentation.Sample(previousRenderState,predicted,fraction,Vector2.zero,default);
            if(ramp){
                var feet=oldView.interior?SurvivalShipInteriorModel.World(oldView.ship,oldView.pose):oldView.pose;
                if(newView.interior)feet=SurvivalShipInteriorModel.Local(newView.ship,feet);
                visualCorrection=SurvivalVehicleSimulation.Position(feet)-SurvivalVehicleSimulation.Position(newView.pose);
                visualShipCorrection=default;
                visualShipRotationCorrection=Quaternion.identity;
                return;
            }
            bool inWarp=InWarp(predicted.ship)||InWarp(before.ship);
            if(SurvivalClientPresentation.AtParkedShipControls(predicted))visualCorrection=default;
            else visualCorrection+=SurvivalVehicleSimulation.Position(oldView.pose)-SurvivalVehicleSimulation.Position(newView.pose);
            if(inWarp||predicted.ship?.autoFlight==true||before.ship?.autoFlight==true||predicted.ship?.landed!=before.ship?.landed)
                ClearWarpCorrection(predicted);
            else if(predicted.ship?.landed==true){
                visualShipCorrection=default;
                visualShipRotationCorrection=Quaternion.identity;
            }else if(before.ship!=null){
                visualShipCorrection+=SurvivalVehicleSimulation.Position(oldView.ship.pose)-SurvivalVehicleSimulation.Position(newView.ship.pose);
                visualShipRotationCorrection=(visualShipRotationCorrection*SurvivalShipInteriorModel.Rotation(oldView.ship)*Quaternion.Inverse(SurvivalShipInteriorModel.Rotation(newView.ship))).normalized;
            }
        }
        SurvivalMotion StepBefore()=>predicted.sequence>0&&predictionHistory.TryGetValue(predicted.sequence-1,out var step)?step:null;
        bool ConfirmHardCorrection(long tick,bool beyondLimit,bool severe){
            if(severe)return true;
            if(!beyondLimit){hardCandidateTick=-1;return false;}
            // An isolated error or another copy of the same snapshot is not
            // corroboration. Long gaps start a new confirmation window.
            if(hardCandidateTick>=0&&tick>hardCandidateTick&&tick-hardCandidateTick<=Math.Ceiling(3.0*Config.tickRate/Config.snapshotRate))
                return true;
            hardCandidateTick=tick;
            return false;
        }
        SurvivalCorrectionProfile ShipCorrectionProfile=>new SurvivalCorrectionProfile(Config.shipFreeError,Config.shipSnap,20);
        SurvivalCorrectionProfile CorrectionProfile(SurvivalMotion motion){
            if(motion.vehicle!=null)return new SurvivalCorrectionProfile(Config.vehicleFreeError,Config.vehicleSnap,4);
            if(motion.ship!=null&&!motion.interior)return ShipCorrectionProfile;
            return new SurvivalCorrectionProfile(Config.walkFreeError,Config.walkSnap,1.25);
        }
        void ResetPresentation(){previousRenderState=null;visualCorrection=visualShipCorrection=default;visualShipRotationCorrection=Quaternion.identity;hardCandidateTick=-1;snapPresentation=true;}
        CelestialState[] centreStates;
        /// <summary>Seconds the drawn world is behind the last simulated step. Everything drawn uses one instant: at orbital
        /// speed a wormhole or a star moves kilometres between two steps.</summary>
        double presentationLag;
        double PresentationLag(){
            if(!SurvivalClientPresentation.Interpolates(previousRenderState,predicted))return 0;
            return (1-Mathf.Clamp01(clientAccumulator*Config.tickRate))*(double)Config.testTimeScale/Config.tickRate;
        }
        Double3? OrbitPresentationCentre(SurvivalShipState ship,double time){
            if(ship==null||ship.landed||ship.autoFlight||string.IsNullOrEmpty(ship.physics))return null;
            var flight=PresentationPhysics(ship);
            if(!flight.orbitHold)return null;
            var galaxy=universe?.Galaxy;
            var body=universe?.Definition(ship.pose.body);
            int source=body==null?-1:galaxy?.NodeFor(body)??-1;
            int target=flight.orbitHoldNode;
            if(galaxy==null||target<0)return new Double3();
            if(source<0||target>=galaxy.Current.Length)return null;
            if(target==source)return new Double3();
            if(centreStates==null||centreStates.Length!=galaxy.Current.Length)centreStates=new CelestialState[galaxy.Current.Length];
            galaxy.Evaluate(time,centreStates);
            return centreStates[target].position-centreStates[source].position;
        }
#if UNITY_EDITOR || UNITY_SERVER || SURVIVAL_GRAPHICS_PROBE
        static readonly bool baselineArgument=Array.IndexOf(Environment.GetCommandLineArgs(),"-survival-client-baseline")>=0;
#endif
        internal bool ClientBaseline {
            get {
#if UNITY_EDITOR || UNITY_SERVER || SURVIVAL_GRAPHICS_PROBE
                return Probe!=null&&baselineArgument;
#else
                return false;
#endif
            }
        }
        void PresentClientFrame(bool blocked,float elapsed,Vector2 frameLook,Vector2 movement){
            if(clientWorld==null&&!DrawsHeadless)return;
            if(ClientBaseline){visualMotion=predicted;clientWorld.PresentNetworkObserver(predicted,snapPresentation);snapPresentation=false;return;}
            bool walking=SurvivalPrediction.IsWalking(predicted);
            if(walking)visualCorrection=SurvivalClientPresentation.WalkingCorrection(predicted,visualCorrection);
            if(SurvivalClientPresentation.AtParkedShipControls(predicted))visualCorrection=default;
            bool automaticFlight=predicted.ship?.autoFlight==true;
            if(automaticFlight||InWarp(predicted.ship))ClearWarpCorrection(predicted);
            var smoothed=CorrectionProfile(predicted).Smooth(visualCorrection,elapsed,Config.testTimeScale,keepFreeZone:walking||!automaticFlight);
            if(!walking)visualCorrection=smoothed;
            if(predicted.ship?.landed==true){
                // The landed ramp and the deck contacts share one rigid pose.
                visualShipCorrection=default;
                visualShipRotationCorrection=Quaternion.identity;
            }else if(predicted.ship!=null)visualShipCorrection=ShipCorrectionProfile.Smooth(visualShipCorrection,elapsed,Config.testTimeScale,keepFreeZone:!automaticFlight);
            visualShipRotationCorrection=Quaternion.Slerp(visualShipRotationCorrection,Quaternion.identity,(float)(1-Math.Exp(-15*elapsed)));
            double stepped=StationTime(predicted);presentationLag=PresentationLag();
            var orbitCentre=OrbitPresentationCentre(predicted.ship,stepped);
            var earlierCentre=orbitCentre.HasValue?OrbitPresentationCentre(predicted.ship,stepped-(double)Config.testTimeScale/Config.tickRate):null;
            var drawnCentre=orbitCentre.HasValue?OrbitPresentationCentre(predicted.ship,stepped-presentationLag):null;
            // Prediction sets the clock back to its own step before it runs again.
            if(universe?.Galaxy!=null){universe.Advance(stepped-presentationLag);SyncPredictionBody(ClientSimulationDefinition);}
            if(orbitCentre.HasValue||predicted.ship!=null&&!predicted.ship.landed){
                // Snapshot catch-up can accumulate display-only corrections over
                // several orbital ticks. Bound that debt without rewinding physics.
                // One tick out of step is kilometres for a fast coasting ship too, and
                // paying that off at walking pace left it drawn far from where it was.
                double length=visualShipCorrection.Magnitude;
                if(length>Config.shipSnap)visualShipCorrection*=Config.shipSnap/length;
                if(!predicted.interior&&predicted.vehicle==null)visualCorrection=visualShipCorrection;
            }
            var nextView=SurvivalClientPresentation.Sample(previousRenderState,predicted,clientAccumulator*Config.tickRate,blocked?Vector2.zero:pendingLook,visualCorrection,visualShipCorrection,visualShipRotationCorrection,orbitCentre,earlierCentre,drawnCentre);
            var ground=clientWorld==null?null:clientWorld.CampSurface;
            if(nextView.ship!=null&&!nextView.ship.landed&&ground!=null&&
                (automaticFlight||visualShipCorrection.Magnitude>.001||previousRenderState?.ship?.autoFlight==true)&&
                SurvivalClientPresentation.ShipGroundClearance(nextView.ship,ground)<-.35)
            {
                ClearWarpCorrection(predicted);
                nextView=SurvivalClientPresentation.Sample(null,predicted,1,blocked?Vector2.zero:pendingLook,visualCorrection);
                var confirmed=latest?.motion;
                if(confirmed?.ship?.entity==predicted.ship.entity&&SurvivalClientPresentation.SameFrame(confirmed,predicted)&&
                    SurvivalClientPresentation.ShipGroundClearance(nextView.ship,ground)<-.35&&
                    SurvivalClientPresentation.ShipGroundClearance(confirmed.ship,ground)>=-.35)
                    nextView=SurvivalClientPresentation.Sample(null,confirmed,1,blocked?Vector2.zero:pendingLook,default);
            }
            if(nextView.ship!=null&&!nextView.interior&&nextView.vehicle==null)
                nextView.pose=nextView.ship.pose;
            SurvivalClientPresentation.ApplyOwnerLook(visualMotion,nextView,frameLook);
            if(walking){
                var recovery=SurvivalClientPresentation.LimitWalkingRecovery(visualMotion,nextView,movement,smoothed-visualCorrection,elapsed);
                visualCorrection+=recovery;
                nextView.pose.x+=recovery.x;nextView.pose.y+=recovery.y;nextView.pose.z+=recovery.z;
            }
            if(walking&&!predicted.interior&&ground!=null&&
                (visualCorrection.Magnitude>.001||SurvivalClientPresentation.WalkingRampTransition(previousRenderState,predicted)))
                KeepFeetAboveTerrain(nextView,ground);
            visualMotion=nextView;
#if SURVIVAL_GRAPHICS_PROBE
            Probe?.WeatherOrbitView(ref visualMotion);
#endif
            if(clientWorld!=null)clientWorld.PresentNetworkObserver(visualMotion,snapPresentation,true);snapPresentation=false;
        }
    }
}
