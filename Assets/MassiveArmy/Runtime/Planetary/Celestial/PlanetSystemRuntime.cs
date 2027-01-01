using System;
using UnityEngine;
namespace MassiveArmy.Planetary
{
    /// <summary>One viewed planet. Unvisited bodies are definitions; visited worlds retain GPU state while frozen.</summary>
    [DefaultExecutionOrder(-100)] public sealed partial class PlanetSystemRuntime:MonoBehaviour
    {
        public PlanetSystemDefinition Settings {get;private set;}
        public PlanetDefinition[] Bodies {get;private set;}
        public GalaxyModel Galaxy {get;private set;}
        public CivilisationRuntime Civilisation {get;private set;}
        internal MassiveArmy.Industrial.IndustrialAuthority Industry;
        GalaxySkyRenderer sky;bool ownsScaledSettings,networkPresentation;
#if !UNITY_SERVER
        ShipSpeedParticles speedParticles;
#endif
        MassiveArmy.Networking.SurvivalUniverse presetUniverse;
        internal MassiveArmy.Industrial.SurvivalUniverseState PresetState=>presetUniverse?.State;
        internal GalaxySkyRenderer SkyForValidation=>sky;
        internal bool IsPreparedForValidation(int index)=>worlds[index]!=null&&worlds[index].Ready;
        internal PlanetDevelopment WorldForColonyValidation(int index)=>worlds[index];
        public PlanetDevelopment ActiveWorld {get;private set;}
        public Quaternion SunRotation {get;private set;}
        public double WeatherTime {get;private set;}
        PlanetDevelopment[] worlds;bool[] failed;PlanetDevelopment root;
        int arrivalTarget=-1;Double3 arrivalOffset;bool arrivalHolding;
        internal bool ArrivalPreparing=>arrivalTarget>=0;
        PlanetShipSimulationSnapshot siteCheckpoint;
        internal bool RestoringSiteCheckpoint=>siteCheckpoint!=null;
        internal void PrepareSiteCheckpoint(int index,PlanetShipSimulationSnapshot snapshot){
            siteCheckpoint=snapshot;
            InterceptArrival(index,Bodies[index].position.Add(snapshot.pose.position),false);
        }
        internal void InterceptArrival(int index,UniversePosition position,bool matchVelocity=true){
            var ship=ActiveWorld.ShipForValidation;if(matchVelocity)ship.MatchWarpArrivalFrame(Bodies[index].velocity-ActiveWorld.definition.velocity);
            arrivalTarget=index;arrivalOffset=position.RelativeTo(Bodies[index].position);arrivalHolding=ship.FlightAssistEnabled;PreparePlanet(index);
        }
        internal bool HoldArrival(PlanetSpacecraft ship){
            if(arrivalTarget<0||ship!=ActiveWorld.ShipForValidation||ship.AutoFlightActive)return false;
            if(failed[arrivalTarget]){arrivalTarget=-1;return false;}
            if(!ship.FlightAssistEnabled){arrivalHolding=false;return false;}
            if(!arrivalHolding){arrivalOffset=ship.Position.RelativeTo(Bodies[arrivalTarget].position);arrivalHolding=true;}
            ship.HoldForArrival(Bodies[arrivalTarget].position.Add(arrivalOffset).RelativeTo(ActiveWorld.definition.position),Bodies[arrivalTarget].velocity-ActiveWorld.definition.velocity);return true;
        }
        public string PreparationError {get;private set;}="";
        public readonly PlanetDistantTerrain DistantTerrain=new PlanetDistantTerrain();
        public int ResidentWorldCount {get;private set;}
        public double LongestPreparationStepMs {get;private set;}
        public readonly double[] PreparationStepMaxMs=new double[2048];
        internal void RecordPreparationStep(double ms,int step){LongestPreparationStepMs=Math.Max(LongestPreparationStepMs,ms);if(step<PreparationStepMaxMs.Length)PreparationStepMaxMs[step]=Math.Max(PreparationStepMaxMs[step],ms);}
        PlanetDevelopment CreateLocalWorld(int index){
            var host=new GameObject(Bodies[index].displayName+" local simulation");host.transform.SetParent(root.transform,false);
            var next=host.AddComponent<PlanetDevelopment>();next.DeferredInitialization=true;next.ResidentActive=false;next.SystemRuntime=this;next.systemDefinition=Settings;
            next.ConfigureDefinition(Bodies[index]);next.configuredRadius=Bodies[index].radius;next.terrainSeed=Bodies[index].terrainSeed;
            next.countryCount=root.countryCount;next.currentRtsContent=root.currentRtsContent;next.requestedCapacity=root.requestedCapacity;
            next.ambientZombies=root.ambientZombies;next.sessionMode=root.sessionMode;next.restoredCrowd=root.restoredCrowd;
            next.deformTerrainOnNuke=root.deformTerrainOnNuke;next.returnToMenu=root.ReturnToMenu;
            worlds[index]=next;ResidentWorldCount++;return next;
        }
        internal void PreparePlanet(int index){if(worlds[index]!=null||failed[index])return;var next=CreateLocalWorld(index);StartCoroutine(Prepare(index,next));}
        System.Collections.IEnumerator Prepare(int index,PlanetDevelopment next){
            var steps=next.InitializeOverFrames();while(true){
                bool more=false;Exception error=null;try{more=steps.MoveNext();}catch(Exception e){error=e;}
                if(error!=null){PreparationError=Bodies[index].displayName+": "+error.Message;Debug.LogException(error);failed[index]=true;worlds[index]=null;ResidentWorldCount--;ArmyLifetime.Destroy(next.gameObject);yield break;}
                if(!more)break;yield return steps.Current;
            }
            ArmyLifetime.Destroy(Bodies[index]);Bodies[index]=next.definition;RefreshDistantBodies();
        }
        public void Initialize(PlanetDevelopment home,PlanetSystemDefinition settings){
            if(home.systemSizeMultiplier!=1){settings=settings.CreateScaledCopy(home.systemSizeMultiplier);ownsScaledSettings=true;}
            root=ActiveWorld=home;SunRotation=home.LightingForValidation.Sun.transform.rotation;Settings=settings;
            if(settings.galaxy!=null&&settings.galaxy.enabledInGame&&Array.IndexOf(Environment.GetCommandLineArgs(),"-planet-legacy-system")<0){Galaxy=new GalaxyModel(settings.galaxy,settings,home.definition,out var planets,-home.LightingForValidation.Sun.transform.forward);Bodies=planets;sky=new GalaxySkyRenderer(Galaxy);DistantTerrain.MaximumCount=settings.galaxy.terrainPreviewBudget;}
            else Bodies=settings.Generate(home.definition);
            if(Galaxy!=null&&!home.IsSurvival){var config=Resources.Load<CivilisationSettings>("MassiveArmy/Civilisation/DefaultCivilisation");if(config!=null&&config.enabledInGame)Civilisation=new CivilisationRuntime(this,config);}
            worlds=new PlanetDevelopment[Bodies.Length];failed=new bool[Bodies.Length];worlds[0]=home;ResidentWorldCount=1;RefreshDistantBodies();
        }
        internal void InitializeShared(PlanetDevelopment home,MassiveArmy.Networking.SurvivalUniverse model){
            presetUniverse=model;root=ActiveWorld=home;SunRotation=home.LightingForValidation.Sun.transform.rotation;Settings=model.Settings;Galaxy=model.Galaxy;Bodies=model.Bodies;
            if(Galaxy!=null){sky=new GalaxySkyRenderer(Galaxy);DistantTerrain.MaximumCount=Settings.galaxy?.terrainPreviewBudget??4;}
            worlds=new PlanetDevelopment[Bodies.Length];failed=new bool[Bodies.Length];worlds[0]=home;ResidentWorldCount=1;RefreshDistantBodies();
        }
        // Borrow the server manifest's definitions. No offline simulation, authority,
        // planet preparation or local clock is created on a multiplayer client.
        internal void InitializeNetwork(PlanetDevelopment home,PlanetSystemDefinition settings,GalaxyModel galaxy,PlanetDefinition[] bodies){
            networkPresentation=true;root=ActiveWorld=home;Settings=settings;Galaxy=galaxy;Bodies=bodies;SunRotation=Quaternion.identity;
            worlds=new PlanetDevelopment[bodies.Length];failed=new bool[bodies.Length];
            int index=Array.FindIndex(bodies,b=>b.bodyId==home.definition.bodyId);if(index<0)throw new InvalidOperationException("Unknown network planet");
            worlds[index]=home;ResidentWorldCount=1;if(galaxy!=null){sky=new GalaxySkyRenderer(galaxy);DistantTerrain.MaximumCount=settings.galaxy?.terrainPreviewBudget??4;}RefreshDistantBodies();
        }
        internal void NetworkTime(double seconds){if(!networkPresentation)return;WeatherTime=seconds;}
        void RefreshDistantBodies(){for(int i=0;i<worlds.Length;i++)if(worlds[i]!=null){var far=new PlanetDefinition[Bodies.Length-1];int k=0;for(int j=0;j<Bodies.Length;j++)if(j!=i)far[k++]=Bodies[j];worlds[i].distantBodies=far;}}
        void Update(){
            if(networkPresentation){
                if(ActiveWorld==null||!ActiveWorld.Ready)return;
                var body=Array.Find(Bodies,b=>b.bodyId==ActiveWorld.definition.bodyId);
                ActiveWorld.definition.position=body.position;ActiveWorld.definition.velocity=body.velocity;WeatherTime=Galaxy?.Time??WeatherTime;UpdateStarlight();return;
            }
            UpdateRemoteView();
            if(ActiveWorld!=null&&ActiveWorld.Ready&&!ActiveWorld.Paused)WeatherTime+=Math.Min(Time.deltaTime,.05)*ActiveWorld.SimulationSpeed;
            if(Galaxy==null||ActiveWorld==null||!ActiveWorld.Ready)return;
            var observer=ActiveWorld.ObserverPosition;var offset=observer.RelativeTo(ActiveWorld.definition.position);
            if(!ActiveWorld.Paused){double step=Math.Min(Time.deltaTime,.05)*ActiveWorld.SimulationSpeed;Galaxy.Publish(Galaxy.Time+step,Bodies);Civilisation?.Advance(step);}
            for(int i=0;i<worlds.Length;i++)if(worlds[i]!=null&&worlds[i].definition!=Bodies[i]){worlds[i].definition.position=Bodies[i].position;worlds[i].definition.velocity=Bodies[i].velocity;}
            ActiveWorld.FollowCelestialFrame(offset);
            if(arrivalTarget>=0)HoldArrival(ActiveWorld.ShipForValidation);
            UpdateStarlight();
        }
        internal Vector4 CelestialWarp {get;private set;}
        internal void UpdateSky(){
            if(Galaxy==null||ActiveWorld==null)return;
            var observer=ActiveWorld.ObserverPosition;
            CelestialWarp=Vector4.zero;
#if !UNITY_SERVER
            var craft=ActiveWorld.ShipForValidation;
            bool aboard=craft!=null&&(networkPresentation||ActiveWorld.IsPiloting||ActiveWorld.PlayerForValidation?.AttachedToShip==true);
            if(aboard&&!ActiveWorld.RemoteView&&!ActiveWorld.LocalPlayerDead)
                (speedParticles??=new ShipSpeedParticles()).Present(craft,ShipSpeedParticles.AtmosphereClearance(ActiveWorld.definition,observer)*craft.ThroatLight,ActiveWorld.Paused,Math.Min(.1f,Time.unscaledDeltaTime));
            else speedParticles?.Present(null,0,false,0);
            CelestialWarp=speedParticles?.CelestialWarp??Vector4.zero;
#endif
            FoldMouth fold=default;Vector4 passage=default;UniversePosition? ship=null;float throat=1;
#if !UNITY_SERVER
            craft?.TryFoldMouth(out fold);
            if(aboard&&!ActiveWorld.RemoteView){ship=craft.Position;throat=craft.ThroatLight;craft.TryPassageView(out passage);}
#endif
            if(ActiveWorld.LightingForValidation!=null)ActiveWorld.LightingForValidation.Starlight=throat;
            var sun=ActiveWorld.LightingForValidation?.Sun;
            float lightPower=ActiveWorld.WeatherForValidation?.Enabled==true&&sun!=null&&sun.isActiveAndEnabled
                ?Mathf.Clamp01(sun.intensity/10000):0;
            sky.Update(ActiveWorld.View,observer,ActiveWorld.definition,sun!=null?-sun.transform.forward:Vector3.up,lightPower,CelestialWarp,fold,ship,passage);
        }
        internal void DrawSky(UnityEngine.Rendering.CommandBuffer cmd){sky?.Draw(cmd);}
        internal void UpdateStarlight(){
            if(Galaxy==null||ActiveWorld?.LightingForValidation==null)return;
            var observer=ActiveWorld.ObserverPosition.RelativeTo(Galaxy.Origin);int closest=-1,second=-1;double best=0,next=0;
            for(int i=0;i<Galaxy.Nodes.Length;i++)if(Galaxy.Nodes[i].kind==CelestialKind.Star){var d=Galaxy.Current[i].position-observer;double power=Galaxy.Nodes[i].mu/Math.Max(1,d.Magnitude*d.Magnitude);if(power>best){next=best;second=closest;best=power;closest=i;}else if(power>next){next=power;second=i;}}
            if(closest<0)return;var sun=ActiveWorld.LightingForValidation.Sun;
            var direction=(observer-Galaxy.Current[closest].position).Float.normalized;
            // Keep sub-pixel stellar motion from dirtying native shadow/culling state every frame.
            if((sun.transform.forward-direction).sqrMagnitude>2.74156e-7f)sun.transform.rotation=Quaternion.LookRotation(direction,Vector3.up);
            bool neutral=ActiveWorld.definition.weather?.neutralSunlight==true;sky?.SetSunAppearance(closest,neutral);if(neutral)sun.useColorTemperature=false;var colour=neutral?Color.white:Color.Lerp(Color.white,Galaxy.Nodes[closest].colour,.25f);if(sun.color!=colour)sun.color=colour;
            SunRotation=sun.transform.rotation;
            if(second>=0)ActiveWorld.LightingForValidation.SetCompanion((Galaxy.Current[second].position-observer).Float.normalized,Galaxy.Nodes[second].colour,Galaxy.Settings.secondaryStarlight?(float)(next/Math.Max(1e-30,best)):0);
        }
        void LateUpdate(){
            if(networkPresentation||IsRemoteView)return;
            if(ActiveWorld==null||!ActiveWorld.Ready||ActiveWorld.Paused)return;
            var carrier=ActiveWorld.ShipForValidation;
            if(siteCheckpoint!=null){
                if(arrivalTarget<0||failed[arrivalTarget]){
                    siteCheckpoint=null;arrivalTarget=-1;carrier?.CancelNavigation("Saved site region could not be prepared",true);
                }
                else if(worlds[arrivalTarget]?.Ready==true&&(ActiveWorld.IsPiloting||ActiveWorld.PlayerForValidation?.AttachedToShip==true)){
                    var saved=siteCheckpoint;
                    EnterPlanet(arrivalTarget,true);
                    ActiveWorld.ShipForValidation.RestoreSimulation(saved);
                    ActiveWorld.ShipForValidation.Rebase();
                    siteCheckpoint=null;
                }
                return;
            }
            if(carrier?.AutoFlightActive==true)return;
            if(carrier!=null&&(carrier.Navigation.Active||carrier.Navigation.phase==NavigationPhase.Arrived))
            {
                var navigation=carrier.Navigation;
                int node=carrier.FindNavigationNode(navigation.destination);
                int body=node>=0?Galaxy.Nodes[node].planet:-1;
                bool aboard=ActiveWorld.IsPiloting||ActiveWorld.PlayerForValidation?.AttachedToShip==true;
                if(aboard&&!ActiveWorld.LocalPlayerDead&&body>=0&&worlds[body]!=ActiveWorld&&!failed[body]&&navigation.phase>=NavigationPhase.Warp)
                {
                    if(worlds[body]==null)PreparePlanet(body);
                    else if(navigation.phase>NavigationPhase.Warp&&worlds[body].Ready&&!carrier.NavigationTableOpen){
                        var targetBody=Bodies[body];double distance=carrier.Position.RelativeTo(targetBody.position).Magnitude;
                        if(distance<navigation.radius*1.6||PlanetSystemDefinition.MeetsScreenFraction(targetBody.radius,distance,ActiveWorld.View.fieldOfView,PlanetSystemDefinition.DetailScreenFraction))EnterPlanet(body,true);
                    }
                }
                if(navigation.Active||!ActiveWorld.IsPiloting)return;
            }
            if(!ActiveWorld.IsPiloting)return;
            if(ActiveWorld.LocalPlayerDead)return;
            if(arrivalTarget>=0){if(worlds[arrivalTarget]!=null&&worlds[arrivalTarget].Ready)EnterPlanet(arrivalTarget);return;}
            var observer=ActiveWorld.ObserverPosition;double best=observer.RelativeTo(ActiveWorld.definition.position).Magnitude-ActiveWorld.definition.radius;int target=-1,prepare=-1;double preparationRange=double.PositiveInfinity;bool preparing=false;
            for(int i=0;i<Bodies.Length;i++)if(worlds[i]!=ActiveWorld){double altitude=observer.RelativeTo(Bodies[i].position).Magnitude-Bodies[i].radius;
                if(worlds[i]!=null&&!worlds[i].Ready)preparing=true;
                double distance=altitude+Bodies[i].radius;
                if(worlds[i]==null&&!failed[i]&&altitude<preparationRange&&(altitude<Settings.PreparationAltitude(Bodies[i])||PlanetSystemDefinition.MeetsScreenFraction(Bodies[i].radius,distance,ActiveWorld.View.fieldOfView,PlanetSystemDefinition.PreparationScreenFraction))){prepare=i;preparationRange=altitude;}
                if(worlds[i]!=null&&worlds[i].Ready&&altitude<best-Settings.sleepHysteresis&&(altitude<=Settings.DetailAltitude(Bodies[i])||PlanetSystemDefinition.MeetsScreenFraction(Bodies[i].radius,distance,ActiveWorld.View.fieldOfView,PlanetSystemDefinition.DetailScreenFraction))){best=altitude;target=i;}}
            if(!preparing&&prepare>=0)PreparePlanet(prepare);
            if(target>=0)EnterPlanet(target);
        }
        // Only at a sphere-of-interest crossing, never per unit. Canonical sector/double poses survive handoff.
        internal void EnterPlanet(int index,bool navigationHandoff=false){
            if(index<0||index>=Bodies.Length)throw new ArgumentOutOfRangeException(nameof(index));
            if(worlds[index]==ActiveWorld)return;
            var previous=ActiveWorld;var ship=previous.ShipForValidation;
            bool walking=navigationHandoff&&previous.IsFirstPerson&&previous.PlayerForValidation.AttachedToShip;
            if(ship==null||!previous.IsPiloting&&!walking)throw new InvalidOperationException("Enter a pilot seat before travelling between planets");
            var pose=ship.Pose;var position=previous.definition.position.Add(pose.position);
            var velocity=ship.NormalFlightVelocity+previous.definition.velocity;bool assist=ship.FlightAssistEnabled,gear=ship.GearDeployed;
            var next=worlds[index];if(next==null||!next.Ready)throw new InvalidOperationException("Destination planet is still preparing");
            previous.SetResidentActive(false);
            try{
                next.SetResidentActive(true);
                pose.position=position.RelativeTo(next.definition.position);pose.linearVelocity=assist?new Double3():velocity-next.definition.velocity;pose.frameId=0;
                next.PlayerForValidation.CopySessionFrom(previous.PlayerForValidation);next.ShipForValidation.CopyDoorsFrom(ship);next.ShipForValidation.CopyReentryStateFrom(ship);next.ShipForValidation.CopyFoldFrom(ship);
                respawnCarrierWorld=next;
                if(!walking)next.SetShipControl(true);
                next.ShipForValidation.Arrive(pose,assist,gear,ship.CruiseInhibited);
                next.ShipForValidation.CopyOrbitHoldFrom(ship);
                if(navigationHandoff){
                    next.ShipForValidation.RestoreNavigation(ship.Navigation);
                    next.ShipForValidation.CopyObservationAttitudeFrom(ship);
                }
                if(walking){next.SetFirstPerson(true);next.PlayerForValidation.TransferShipView(previous.PlayerForValidation,next.ShipForValidation);next.ShipForValidation.Rebase();}
                else next.ShipForValidation.SetActive(true);
                next.Base?.Rebase();Physics.SyncTransforms();
                previous.TransferParkedVehiclesTo(next);
                ActiveWorld=next;
                arrivalTarget=-1;
                Civilisation?.ObserveArrival(next.definition.bodyId,0);
            }catch{
                next.SetResidentActive(false);ActiveWorld=previous;respawnCarrierWorld=previous;
                previous.SetResidentActive(true);if(walking)previous.PlayerForValidation.Resume();else ship.SetActive(true);throw;
            }
        }
        void OnGUI(){
            if(networkPresentation||ActiveWorld?.IsSurvival==true)return; // Survival discovery is shown at the navigation station.
            if(ActiveWorld==null||!ActiveWorld.Ready||!ActiveWorld.IsPiloting)return;
            GUI.color=new Color(.5f,1,.72f);var observer=ActiveWorld.ObserverPosition;
            GUI.Label(new Rect(12,100,280,25),ActiveWorld.definition.displayName+" / "+(ActiveWorld.SimulationActive?"LOCAL SIMULATION":"SURFACE ASLEEP"));
            int row=0;int system=Galaxy!=null?Galaxy.Nodes[Galaxy.NodeFor(ActiveWorld.definition)].system:-1;
            for(int i=0;i<Bodies.Length;i++){
                var body=Bodies[i];if(worlds[i]==ActiveWorld)continue;
                if(Civilisation!=null&&ActiveWorld.sessionMode!=PlanetGameMode.AiTest&&!Civilisation.Known(0,body.bodyId))continue;
                if(Galaxy!=null&&Galaxy.Nodes[Galaxy.NodeFor(body)].system!=system)continue;
                var offset=body.position.RelativeTo(observer);double distance=Math.Max(0,offset.Magnitude-body.radius);
                GUI.Label(new Rect(12,128+row++*22,280,24),body.displayName+" / "+(distance/1000).ToString("0.0")+" km / "+(worlds[i]==null?"UNVISITED":!worlds[i].Ready?"PREPARING":"ASLEEP"));
                var point=ActiveWorld.View.WorldToScreenPoint(ActiveWorld.View.transform.position+offset.Float.normalized*1000);
                if(point.z>0&&point.x>15&&point.x<Screen.width-180&&point.y>100&&point.y<Screen.height-100){GUI.Label(new Rect(point.x-6,Screen.height-point.y-9,20,22),"+");GUI.Label(new Rect(point.x+12,Screen.height-point.y-9,180,40),body.displayName+"\n"+(distance/1000).ToString("0.0")+" km");}
            }
            if(Galaxy!=null){GUI.Label(new Rect(12,130+row++*22,280,24),Civilisation!=null&&ActiveWorld.sessionMode!=PlanetGameMode.AiTest?"Astronomical survey incomplete":Galaxy.SystemNodes.Length+" star systems · "+Bodies.Length+" planets");
                int shown=0;for(int i=0;i<Galaxy.Nodes.Length&&shown<5;i++){var body=Galaxy.Nodes[i];if(body.kind!=CelestialKind.Star||body.system!=system)continue;var offset=Galaxy.Origin.Add(Galaxy.Current[i].position).RelativeTo(observer);GUI.Label(new Rect(12,130+row++*22,280,24),body.name+" · "+body.stellarClass+" · "+(offset.Magnitude/1000).ToString("0")+" km");shown++;}}
            if(PreparationError.Length>0)GUI.Label(new Rect(12,310,390,70),PreparationError);
            GUI.color=Color.white;
        }
        void OnDestroy(){
#if !UNITY_SERVER
            speedParticles?.Dispose();
#endif
            ActiveWorld?.RecordNavigationCheckpoint();Industry?.Save();Industry?.Dispose();if(ownsScaledSettings){ArmyLifetime.Destroy(Settings.galaxy);ArmyLifetime.Destroy(Settings);}sky?.Dispose();DistantTerrain.Dispose();if(presetUniverse!=null){presetUniverse.Dispose();presetUniverse=null;return;}if(Bodies==null||networkPresentation)return;for(int i=1;i<Bodies.Length;i++)if(worlds[i]==null||Bodies[i]!=worlds[i].definition)ArmyLifetime.Destroy(Bodies[i]);
        }
    }
}



