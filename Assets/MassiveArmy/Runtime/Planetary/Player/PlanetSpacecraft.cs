using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
namespace MassiveArmy.Planetary
{
    /// <summary>One player capital ship. Double planet-local simulation, bounded meshes, no army mirrors.</summary>
    public sealed partial class PlanetSpacecraft:IDisposable
    {
        readonly PlanetDevelopment world;readonly PlanetSurface surface;readonly FloatingOrigin origin;readonly Camera camera;readonly GameObject hull;readonly Material steel,glass,engine;
        readonly ReferenceFrameManager frames;readonly ReferenceFrame shipFrame;SpacePose pose;bool active;Vector3 angularVelocity;
        SpacePose? orbitTelemetryPose;
        SpacePose FlightReadoutPose=>orbitTelemetryPose??pose;
        public bool GearDeployed=true;public bool Landed {get;private set;}=true;
        public float Speed=>(float)pose.linearVelocity.Magnitude;
        public Vector3 Direction=>pose.position.Float.normalized;
        internal GameObject VisualForValidation=>hull;
        public SpacePose Pose=>pose;public ReferenceFrameManager Frames=>frames;
        public PlanetSpacecraft(PlanetDevelopment world,PlanetSurface surface,FloatingOrigin origin,Camera camera,Transform parent,bool includePilotPresentation=true){
            this.world=world;this.surface=surface;this.origin=origin;this.camera=camera;frames=new ReferenceFrameManager{Origin=SimulationDefinition.position};var up=world.Base!=null?world.Base.Offset(new Vector2(0,-240)):(world.Rig.FocusDirection-Vector3.Cross(Vector3.up,world.Rig.FocusDirection).normalized*(240/SimulationDefinition.radius)).normalized;var east=Vector3.Cross(Vector3.up,up).normalized;
            pose=new SpacePose{position=surface.GetSurfacePositionPrecise(up,8),rotation=Quaternion.LookRotation(Vector3.Cross(up,east),up)};shipFrame=new ReferenceFrame(1,0,FrameKind.Ship,pose);frames.Register(shipFrame);
            hull=new GameObject("Pilotable capital ship");hull.transform.SetParent(parent);var shader=Shader.Find("HDRP/Lit");steel=new Material(shader);steel.SetColor("_BaseColor",new Color(.28f,.32f,.4f));steel.SetFloat("_Metallic",.35f);steel.SetFloat("_Smoothness",.4f);glass=new Material(shader);glass.SetColor("_BaseColor",new Color(.02f,.32f,.48f));glass.SetFloat("_Smoothness",.9f);engine=new Material(shader);engine.SetColor("_BaseColor",new Color(.04f,.5f,.9f));
            BuildInterior();if(includePilotPresentation)InitializePresentationInstruments();Rebase();
        }
        bool presentationInstruments;
        void InitializePresentationInstruments(){if(presentationInstruments)return;presentationInstruments=true;InitializePilotHud();InitializeTrajectory();InitializeWeapons();InitializeLanding();}
        // Presentation only: receives a predicted/replicated state, never reads controls
        // or integrates flight. The server and prediction adapter remain authoritative.
        internal void PresentNetwork(MassiveArmy.Industrial.ShipAssembly modules,PlanetShipSimulationSnapshot state,bool rear,bool inner,bool pilot,Double3 position,Quaternion rotation){
            SetAssembly(modules);RestoreSimulation(state);orbitTelemetryPose=state.orbitHold?state.pose:(SpacePose?)null;
            pose.position=position;pose.rotation=rotation;shipFrame.Pose=pose;
            if(pilot)InitializePresentationInstruments();active=pilot;
            hatches[0].requested=rear;hatches[1].requested=inner;
            Rebase();
        }
        internal void NetworkNavigationInput(){var keys=Keyboard.current;if(keys==null)return;if(keys.oKey.wasPressedThisFrame)ShowCelestialOrbits=!ShowCelestialOrbits;if(keys.pKey.wasPressedThisFrame)CycleApproachTarget();}
        public void SetActive(bool value){if(!value){EndCruise();OrbitalVelocityAssistActive=false;}active=value;Cursor.lockState=value?CursorLockMode.Locked:CursorLockMode.None;Cursor.visible=!value;if(value){nextLandingRefresh=0;nextArcRefresh=0;PresentCamera();}}
        public void StepUnpiloted(float dt){if(world.RemoteView)return;if(!active&&!world.Paused){AdvanceFlight(dt,Vector3.zero,Vector3.zero);}}
        public void Step(float dt){if(!active)return;if(world.Paused){EndCruise();PresentCamera();return;}var k=CockpitPowered?Keyboard.current:null;var mouse=Mouse.current;Vector3 thrust=Vector3.zero,turn=Vector3.zero;bool brake=false,boost=false,cruise=false,matchOrbit=false;
            if(k!=null&&Application.isFocused&&!world.PersonalMenuOpen){
                brake=k.bKey.isPressed;NetworkNavigationInput();
                if(!navigation.Active){thrust.z=(k.wKey.isPressed?1:0)-(k.sKey.isPressed?1:0);thrust.x=(k.dKey.isPressed?1:0)-(k.aKey.isPressed?1:0);thrust.y=(k.rKey.isPressed?1:0)-(k.cKey.isPressed?1:0);if(k.spaceKey.wasPressedThisFrame)TryLandingOrTakeoff();if(k[Networking.SurvivalNetworkSession.Bindings.pilotAssist].wasPressedThisFrame)SetFlightAssistance(!FlightAssistEnabled);turn.z=(k.qKey.isPressed?1:0)-(k.eKey.isPressed?1:0);boost=k.leftShiftKey.isPressed;if(k.gKey.wasPressedThisFrame&&!Landed&&!AutoFlightActive)GearDeployed=!GearDeployed;if(k.lKey.wasPressedThisFrame)ToggleRotationLock();if(k.jKey.wasPressedThisFrame)ToggleDock();cruise=k.kKey.isPressed;if(k.nKey.wasPressedThisFrame)ToggleOrbitalVelocityHold();if(mouse!=null){var delta=mouse.delta.ReadValue();turn.x=-delta.y*.035f;turn.y=delta.x*.035f;}}
            }
            if(EnginePower<=0)thrust=Vector3.zero;turn*=ThrusterPower;cruise&=EnginePower>0;AdvanceFlight(dt,thrust,turn,brake,boost,cruise,matchOrbit);PresentCamera();Rebase();
        }
        // Time acceleration shares the celestial clock, but contacts and controllers
        // still run in <=50 ms steps. Read edge-triggered input only once per frame.
        internal void AdvanceFlight(float elapsed,Vector3 thrust,Vector3 turn,bool brake=false,bool boost=false,bool cruise=false,bool matchOrbit=false){
            if(AutoFlightActive){
                float landingStep=VehicleMotor.LocalStepDuration(elapsed);
                if(landingStep>0){Integrate(landingStep,thrust,turn,brake,boost,cruise,matchOrbit);StepReentry(landingStep);}
                return;
            }
            float duration=FlightStepDuration(elapsed,cruise,brake)*world.SimulationSpeed;
            if(duration<=0)return;
            int count=Mathf.Max(1,Mathf.CeilToInt(duration/.05f));float step=duration/count;
            double end=FlightGalaxy?.Time??duration;
            for(int i=0;i<count;i++){
                Integrate(step,thrust,turn,brake,boost,cruise,matchOrbit,end-duration+(i+1)*step);
                StepReentry(step);
            }
        }
        internal void FollowCelestialFrame(){frames.Origin=SimulationDefinition.position;frames.OriginVelocity=SimulationDefinition.velocity;}
        void PresentCamera(){FollowCelestialFrame();var eye=frames.Resolve(new SpacePose{frameId=1,position=new Double3(PilotLocalEye),rotation=PilotLocalRotation});origin.Anchor(eye.position);camera.transform.SetPositionAndRotation(Vector3.zero,eye.rotation);VehicleCameraSettings.ApplyOrDefault(world.PilotCameraSettings,camera,(eye.position.RelativeTo(SimulationDefinition.position)).Magnitude,.1f);
        }
        internal void HoldForArrival(Double3 position,Double3 velocity){EndCruise();pose.position=position;pose.linearVelocity=velocity;shipFrame.Pose=pose;nextArcRefresh=0;}
        public void Integrate(float dt,Vector3 thrust,Vector3 turn,bool brake=false,bool boost=false,bool cruise=false,bool matchOrbit=false,double simulationEndTime=double.NaN,float? automaticFlightDt=null){if(dt<=0)return;OrbitalVelocityAssistActive=false;OrbitalVelocityAssistStatus="";
            Quaternion? navigationThrustFrame=null;
            if(navigation.Active){thrust=turn=Vector3.zero;boost=cruise=matchOrbit=false;if(brake)ReleaseNavigationControl();}
            if(!cruise)cruiseInhibited=false;else if(cruiseInhibited)cruise=false;if(world?.SystemRuntime?.HoldArrival(this)==true)return;if(!cruise||brake||Landed||Docked||Docking||AutoFlightActive)EndCruise();if(OrbitalVelocityHoldEnabled&&(brake||cruise||thrust.sqrMagnitude>.001f||Landed||Docked||Docking||AutoFlightActive))StopOrbitalVelocityHold();if(matchOrbit||OrbitalVelocityHoldEnabled){if(brake||cruise)OrbitalVelocityAssistStatus="Release brake / warp to match orbit";else ApplyOrbitalVelocityAssist(dt,boost,ref thrust);}if(navigation.Active&&!AutoFlightActive){
                navigationThrustFrame=pose.rotation;
                if(GuideNavigation(dt,simulationEndTime,ref thrust,ref turn))return;
                boost|=navigation.Active;
            }
            if(IntegrateDocked(dt))return;if(AutoFlightActive){
                if(navigation.Active&&(autoTakeoff||navigation.SurfaceLanding)&&!RecallPowered){CancelRecall("AUTO FLIGHT STOPPED · NO POWER");CancelNavigation(LandingStatus,true);}
                else if(brake&&!autoTakeoff&&!recallActive)CancelRecall("LANDING CANCELLED");
                else IntegrateAutoFlight(automaticFlightDt??dt);
                return;
            }if(Landed){pose.linearVelocity=new Double3();pose.angularVelocity=Vector3.zero;angularVelocity=Vector3.zero;shipFrame.Pose=pose;return;}if(cruise&&!brake&&IntegrateCruise(dt,turn))return;EndCruise();if(FlightAssistEnabled){IntegrateAssisted(dt,thrust,turn,brake,boost);return;}var p=pose.position;double radius=p.Magnitude;var up=p.Float.normalized;var velocity=pose.linearVelocity;
            if(RotationLocked){angularVelocity=Vector3.zero;if(!observationRotationLock)pose.rotation=LockedAttitude(p);}else{angularVelocity=Vector3.MoveTowards(angularVelocity,turn*35,70*dt);pose.rotation=(pose.rotation*Quaternion.Euler(angularVelocity*dt)).normalized;}
            // Navigation expresses its world-space guidance in the attitude it
            // sampled before steering this step. Keep the planned burn on course.
            var acceleration=(navigationThrustFrame??pose.rotation)*Vector3.ClampMagnitude(thrust,1)*((simulationOnly?(boost?simulationLimits.boostAcceleration:simulationLimits.acceleration):(boost?160:40))*ShipThrustScale);
            var proposed=p;var galaxy=FlightGalaxy;
            if(galaxy!=null){
                double endTime=double.IsNaN(simulationEndTime)?galaxy.Time:simulationEndTime;
                int reference=galaxy.NodeFor(SimulationDefinition);
                galaxy.Integrate(ref proposed,ref velocity,reference,Math.Max(0,endTime-dt),dt,new Double3(acceleration),
                    navigation.Active?navigationEphemeris:null,navigation.Active?navigationEndEphemeris:null);
                if(navigation.Active)GuardNavigationContact(p,ref proposed,ref velocity,reference);
                if(navigation.phase==NavigationPhase.SurfaceApproach&&reference==navigationNode&&!CheckSiteFlightStep(p,proposed)){
                    proposed=p;velocity=default;CancelNavigation("Auto land stopped · approach blocked",true);SetFlightAssistance(true);
                }
            }
            else {double mu=SimulationDefinition.gravitationalParameter;var a=new Double3(acceleration)-p*(mu/(radius*radius*radius));proposed=p+velocity*dt+a*(dt*dt*.5);double nextRadius=proposed.Magnitude;var b=new Double3(acceleration)-proposed*(mu/(nextRadius*nextRadius*nextRadius));velocity+=(a+b)*(dt*.5);}
            if(brake)velocity=velocity*Math.Max(0,1-dt*2);var d=proposed.Float.normalized;double floor=SimulationDefinition.radius+Mathf.Max(surface.SampleHeight(d),SimulationDefinition.oceanHeight)+(GearDeployed?8:5);
            if(proposed.Magnitude<floor){proposed=new Double3(d)*floor;float inward=Vector3.Dot(velocity.Float,d);if(inward<0)velocity-=new Double3(d)*inward;if(GearDeployed&&velocity.Magnitude<15){Landed=true;velocity=new Double3();RotationLocked=false;angularVelocity=Vector3.zero;pose.rotation=Quaternion.FromToRotation(pose.rotation*Vector3.up,d)*pose.rotation;}}
            StationCollision(p,ref proposed,ref velocity);pose.position=proposed;pose.linearVelocity=velocity;if(RotationLocked)UpdateLockedAttitude();else pose.angularVelocity=pose.rotation*(angularVelocity*Mathf.Deg2Rad);shipFrame.Pose=pose;
        }
        internal void ResetForSystemValidation(SpacePose state){ResetFlightState(state);PresentCamera();}
        internal void Arrive(SpacePose state,bool assist,bool gear,bool inhibitCruise=false){
            ResetFlightState(state);cruiseInhibited=inhibitCruise;GearDeployed=gear;SetFlightAssistance(assist);PresentCamera();world.Orbitals?.Tick();Rebase();
        }
        public void Rebase(){if(simulationOnly)return;PresentReentry();bool visible=!world.RemoteView&&(world.NetworkPresentation||!world.IsSurvival||world.HasRespawnCarrier);if(hull.activeSelf!=visible)hull.SetActive(visible);pilotUi?.Tick();UpdateInterior();hull.transform.SetPositionAndRotation(origin.RenderPosition(SimulationDefinition.position.Add(pose.position)),pose.rotation);navigationStation?.Tick();}
        public void Dispose(){if(simulationOnly)return;ReleaseReentryView();if(!world.NetworkPresentation)SetActive(false);if(presentationInstruments){DisposeTrajectory();DisposeWeapons();DisposeLanding();}pilotUi?.Dispose();navigationStation?.Dispose();ArmyLifetime.Destroy(hull);DisposeInterior();ArmyLifetime.Destroy(steel);ArmyLifetime.Destroy(glass);ArmyLifetime.Destroy(engine);}
    }
}
