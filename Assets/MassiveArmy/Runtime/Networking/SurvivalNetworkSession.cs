using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using MassiveArmy.Industrial;
using MassiveArmy.Planetary;
using Unity.Collections;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using Unity.Services.Authentication;
using UnityEngine;

namespace MassiveArmy.Networking {
    [DefaultExecutionOrder(-200)]
    public sealed partial class SurvivalNetworkSession:MonoBehaviour {
        const string InputMessage="SF.Input.1",ActionMessage="SF.Action.1",StateMessage="SF.State.1",WelcomeMessage="SF.Welcome.1",ReplyMessage="SF.Reply.1",RegionMessage="SF.Region.1",LeaveMessage="SF.Leave.1",LeaveAckMessage="SF.LeaveAck.1";
        public static SurvivalNetworkSession Active {get;private set;}
        internal event Action<SurvivalActionReply> ActionReplied;
#if UNITY_EDITOR || UNITY_SERVER || SURVIVAL_GRAPHICS_PROBE
        internal void RepeatProbeAction(SurvivalAction action){if(Probe!=null&&Connected)Send(ActionMessage,NetworkManager.ServerClientId,action);}
        internal SurvivalSessionProbe Probe;
#if UNITY_EDITOR || UNITY_SERVER
        internal SurvivalLoadProbe.Bot LoadBot;internal static bool DiagnosticMultipleSessions;
#endif
        internal string ProbeJoinCode=>services?.JoinCode;internal string ProbeWorldDefinition=>welcome?.definition;
        internal string ProbeLobbyId=>services?.LobbyId;
        internal HashSet<ulong> ProbeConnections=>new HashSet<ulong>(peers.Keys);
        internal long ProbeServerTick=>clock.Tick;
#endif
        internal SurvivalChat Chat=>chat;
        internal bool HeadlessProbeClient;PlanetDefinition headlessDefinition;
        internal bool ClientSimulationReady=>HeadlessProbeClient?headlessDefinition!=null:pendingNetworkPlanet==null&&clientWorld!=null&&clientWorld.Ready;
        internal PlanetDefinition ClientSimulationDefinition=>HeadlessProbeClient?headlessDefinition:clientWorld?.definition;
        public bool IsServer=>manager!=null&&manager.IsServer;
        public bool Connected=>manager!=null&&manager.IsConnectedClient;
        public bool Online=>!IsServer&&welcome!=null;
        public string Status {get;private set;}="Disconnected";
        public SurvivalServerConfig Config {get;private set;}
        public long ActorId=>welcome?.actor??0;
        public static bool ChatInputCaptured=>SurvivalConsole.CapturesInput||ShipDesignerScreen.CapturesInput||(Active?.chat?.BlockGameplay??false);
        public static readonly KeyBindings Bindings=new KeyBindings();
        NetworkManager manager;UnityTransport transport;SurvivalServices services;SurvivalIdentityVerifier verifier;Task disconnectTask;
        readonly SurvivalNetworkMetrics metrics=new SurvivalNetworkMetrics();
        IndustrialAuthority authority;SurvivalWelcome welcome;SurvivalSnapshot latest;SurvivalMotion predicted;
        readonly SurvivalTickClock clock=new SurvivalTickClock();readonly Dictionary<ulong,Peer> peers=new Dictionary<ulong,Peer>();
        readonly Dictionary<ulong,string> admitted=new Dictionary<ulong,string>();readonly HashSet<string> admitting=new HashSet<string>();
        readonly Dictionary<ulong,double> retiringConnections=new Dictionary<ulong,double>();TaskCompletionSource<bool> leaveAcknowledged;
        readonly HashSet<ulong> pendingAdmissions=new HashSet<ulong>();
        readonly Dictionary<int,PlanetSurface> surfaces=new Dictionary<int,PlanetSurface>();
        readonly SurvivalInterestIndex interest=new SurvivalInterestIndex();readonly Dictionary<long,SurvivalEntity> entities=new Dictionary<long,SurvivalEntity>();
        readonly Dictionary<long,SurvivalEntity> visible=new Dictionary<long,SurvivalEntity>();
        readonly List<SurvivalInput> unacknowledged=new List<SurvivalInput>();
        readonly Dictionary<uint,SurvivalMotion> predictionHistory=new Dictionary<uint,SurvivalMotion>();
        SurvivalChat chat;PlanetDevelopment clientWorld;BattleApp app;double lastUpdate,snapshotElapsed,lastClientStepAt;float clientAccumulator;
        uint inputSequence;long actionSequence;bool closing,starting;int lifecycle;double connectedAt;
        internal SurvivalSnapshot Latest=>latest;internal IReadOnlyDictionary<long,SurvivalEntity> Visible=>visible;
        internal SurvivalMotion Predicted=>predicted;internal PlanetDevelopment ClientWorld=>clientWorld;
        internal sealed class Peer {
            internal string scanSignal;internal double scanReady;internal int scanSystem=-1;internal long scanShip;
            public SurvivalInput tickInput;public SurvivalPlayerRecord record;public SurvivalMotion motion;public SurvivalInputQueue input=new SurvivalInputQueue();
            public SurvivalMessageBudget messages=new SurvivalMessageBudget();
            public Queue<SurvivalAction> actions=new Queue<SurvivalAction>();public long newestAction;public int actionsThisWindow;public long actionWindow;
            public SurvivalInterestDelivery delivery=new SurvivalInterestDelivery();public double tokens=65536;public HashSet<long> visible=new HashSet<long>();
            public Dictionary<long,long> nextProxyTick=new Dictionary<long,long>();public long privateShip,privateShipRevision=-1;
            internal int regionBody,readyBody;internal LargeSnapshot large;internal long nextLarge,cancelTransfer,takeoffNoticeUntil,nextRefit;internal string privateSignature;
        }
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Boot(){
#if !UNITY_SERVER
            Bindings.LoadFrom(PlayerPrefs.GetInt);
#endif
#if SURVIVAL_GRAPHICS_PROBE
            if(Array.IndexOf(Environment.GetCommandLineArgs(),"-survival-probe-report")<0&&Array.IndexOf(Environment.GetCommandLineArgs(),"-survival-offline-preset-probe")<0){Debug.LogError("This survival graphics fixture requires an explicit diagnostic probe; it is not a release build.");Application.Quit(2);return;}
#endif
#if UNITY_EDITOR || UNITY_SERVER
            var bootArgs=Environment.GetCommandLineArgs();int campIndex=Array.IndexOf(bootArgs,"-survival-camp-seed");if(campIndex>=0){bool ok=campIndex+1<bootArgs.Length&&SeedCampFixture(bootArgs[campIndex+1]);Application.Quit(ok?0:1);return;}int dockIndex=Array.IndexOf(bootArgs,"-survival-dock-seed");if(dockIndex>=0){bool ok=dockIndex+1<bootArgs.Length&&SeedDockFixture(bootArgs[dockIndex+1]);Application.Quit(ok?0:1);return;}int combatIndex=Array.IndexOf(bootArgs,"-survival-combat-seed");if(combatIndex>=0){bool ok=combatIndex+1<bootArgs.Length&&SeedCombatFixture(bootArgs[combatIndex+1]);Application.Quit(ok?0:1);return;}int planetIndex=Array.IndexOf(bootArgs,"-survival-planet-seed");if(planetIndex>=0){bool ok=planetIndex+1<bootArgs.Length&&SeedPlanetFixture(bootArgs[planetIndex+1]);Application.Quit(ok?0:1);return;}int interiorIndex=Array.IndexOf(bootArgs,"-survival-interior-seed");if(interiorIndex>=0){bool ok=interiorIndex+1<bootArgs.Length&&SeedInteriorFixture(bootArgs[interiorIndex+1]);Application.Quit(ok?0:1);return;}int fixtureIndex=Array.IndexOf(bootArgs,"-survival-factory-seed");if(fixtureIndex>=0){bool ok=fixtureIndex+1<bootArgs.Length&&SeedFactoryFixture(bootArgs[fixtureIndex+1]);Application.Quit(ok?0:1);return;}
            if(Array.IndexOf(Environment.GetCommandLineArgs(),"-survival-simulation-checks")>=0){SurvivalSimulationChecks.Run();Application.Quit(SurvivalSimulationChecks.LastRunPassed?0:1);return;}
#endif
#if UNITY_SERVER
            if(SurvivalLoadProbe.Install())return;
            if(!SurvivalSessionProbe.HeadlessRequested){Ensure();SurvivalSessionProbe.Install();Active.StartDedicated();return;}
#endif
#if UNITY_EDITOR || UNITY_SERVER || SURVIVAL_GRAPHICS_PROBE
            SurvivalSessionProbe.Install();
#endif
        }
        public static SurvivalNetworkSession Ensure(){if(Active!=null)return Active;return new GameObject("Survival networking").AddComponent<SurvivalNetworkSession>();}
        void Awake(){
#if UNITY_EDITOR || UNITY_SERVER
            if(DiagnosticMultipleSessions){if(Active==null)Active=this;DontDestroyOnLoad(gameObject);return;}
#endif
            if(Active!=null&&Active!=this){Destroy(gameObject);return;}Active=this;DontDestroyOnLoad(gameObject);
        }
        void Setup(bool server=false){
#if UNITY_EDITOR || UNITY_SERVER || SURVIVAL_GRAPHICS_PROBE
            SurvivalNetworkConditions.Configure();
#endif
            if(manager!=null)throw new InvalidOperationException("A network connection already exists");
            services=new SurvivalServices(
#if UNITY_EDITOR || UNITY_SERVER
                LoadBot?.registry
#else
                null
#endif
            );verifier=new SurvivalIdentityVerifier();
            var network=new GameObject("Survival transport");DontDestroyOnLoad(network);transport=network.AddComponent<UnityTransport>();
            // Keep transport alive until NGO's OnDestroy has finished. On one
            // shared GameObject Unity can destroy transport first after a timeout.
            var netcode=new GameObject("Survival netcode");DontDestroyOnLoad(netcode);manager=netcode.AddComponent<NetworkManager>();
            // Bounded shared packet queues must accommodate simultaneous joins and snapshot bursts.
            transport.MaxPacketQueueSize=server?8192:2048;
            manager.NetworkConfig=new NetworkConfig{NetworkTransport=transport,EnableSceneManagement=false,ConnectionApproval=true,TickRate=30,ClientConnectionBufferTimeout=20};
            manager.ConnectionApprovalCallback=Approve;manager.OnClientConnectedCallback+=OnConnected;manager.OnClientDisconnectCallback+=OnDisconnected;
        }
        void RegisterMessages(){
            manager.CustomMessagingManager.RegisterNamedMessageHandler(LeaveMessage,(sender,reader)=>{
                if(!IsServer||!peers.TryGetValue(sender,out var peer))return;
                try{var leave=Read<SurvivalLeave>(reader,64);if(leave?.version!=1)return;RetirePeer(sender,peer);Send(LeaveAckMessage,sender,new SurvivalLeave());}
                catch(Exception e){Debug.LogWarning("Session leave failed: "+e.GetType().Name);}
            });
            manager.CustomMessagingManager.RegisterNamedMessageHandler(LeaveAckMessage,(sender,reader)=>{
                if(IsServer||sender!=NetworkManager.ServerClientId)return;
                try{if(Read<SurvivalLeave>(reader,64)?.version==1)leaveAcknowledged?.TrySetResult(true);}catch(Exception){/* A malformed acknowledgement cannot release the wait. */}
            });
            manager.CustomMessagingManager.RegisterNamedMessageHandler(InputMessage,(sender,reader)=>{
                if(!IsServer||!peers.TryGetValue(sender,out var peer))return;metrics.Received(reader.Length);
                if(!peer.messages.Input(clock.Tick,Config.tickRate,reader.Length))return;
                try{var input=Read<SurvivalInput>(reader,1024);peer.input.Enqueue(input,clock.Tick,Config.tickRate,peer.motion.epoch);}catch(Exception){manager.DisconnectClient(sender,"Malformed input");}
            });
            manager.CustomMessagingManager.RegisterNamedMessageHandler(ActionMessage,(sender,reader)=>{
                if(!IsServer||!peers.TryGetValue(sender,out var peer))return;metrics.Received(reader.Length);
                if(!peer.messages.Action(clock.Tick,Config.tickRate,reader.Length))return;
                try{var action=Read<SurvivalAction>(reader,16384);long window=clock.Tick/Config.tickRate;if(peer.actionWindow!=window){peer.actionWindow=window;peer.actionsThisWindow=0;}
                    if(!ActionMatchesFrame(peer.motion.epoch,action)||action.tick>clock.Tick+Config.tickRate*2L||action.sequence<=peer.newestAction||action.sequence-peer.newestAction>4096||peer.actions.Count>=32||++peer.actionsThisWindow>30)return;
                    peer.newestAction=action.sequence;peer.actions.Enqueue(action);
                }catch(Exception){manager.DisconnectClient(sender,"Malformed action");}
            });
            manager.CustomMessagingManager.RegisterNamedMessageHandler(WelcomeMessage,(sender,reader)=>{
                if(IsServer||sender!=NetworkManager.ServerClientId)return;
                try{welcome=Read<SurvivalWelcome>(reader,32768);if(welcome.protocol!=SurvivalServerConfig.Protocol)throw new InvalidDataException("Incompatible protocol");
                    Config=welcome.config;Config.Validate();Status="Loading world";universe=SurvivalUniverse.FromManifest(welcome.universe);universe.ApplyDefinition(welcome.definition);universe.Advance(welcome.simulationSeconds);
                    if(HeadlessProbeClient){if(headlessDefinition!=null)Destroy(headlessDefinition);headlessDefinition=ScriptableObject.CreateInstance<PlanetDefinition>();headlessDefinition.OverwriteSavedDefinition(welcome.definition);}
                    else app.StartNetworkSurvival(welcome.definition,this);
                }catch(Exception e){Status="World load failed: "+e.Message;_ = Disconnect();}
            });
            manager.CustomMessagingManager.RegisterNamedMessageHandler(RegionMessage,(sender,reader)=>{if(IsServer||sender!=NetworkManager.ServerClientId)return;try{ChangeClientRegion(Read<SurvivalRegion>(reader,32768));}catch(Exception error){Status="Region load failed: "+error.Message;_ = Disconnect();}});
            manager.CustomMessagingManager.RegisterNamedMessageHandler(StateMessage,(sender,reader)=>{
                if(IsServer||sender!=NetworkManager.ServerClientId)return;
#if UNITY_EDITOR || UNITY_SERVER || SURVIVAL_GRAPHICS_PROBE
                Probe?.WireSnapshotBytes(reader.Length-reader.Position);
#endif
                try{Receive(SurvivalSnapshotEncoding.DecodeWire(ReadBytes(reader,65536)));}catch(Exception e){Status="Snapshot rejected: "+e.Message;
#if UNITY_EDITOR || UNITY_SERVER || SURVIVAL_GRAPHICS_PROBE
                    Probe?.SnapshotFailure(e.Message);
#if UNITY_EDITOR || UNITY_SERVER
                    LoadBot?.Failure(e.Message);
#endif
#endif
                }
            });
            manager.CustomMessagingManager.RegisterNamedMessageHandler(ReplyMessage,(sender,reader)=>{
                if(IsServer||sender!=NetworkManager.ServerClientId)return;var reply=Read<SurvivalActionReply>(reader,4096);Status=reply.message;if(!reply.accepted){onlineSlots?.Tell(reply.message);clientNavigationCraft?.TellNavigationTable(reply.message);}ReceiveConsoleReply(reply);ReceiveRefitReply(reply);ActionReplied?.Invoke(reply);
            });
        }
        static T Read<T>(FastBufferReader reader,int limit)=>JsonUtility.FromJson<T>(Encoding.UTF8.GetString(ReadBytes(reader,limit)));
        static byte[] ReadBytes(FastBufferReader reader,int limit){reader.ReadValueSafe(out int length);if(length<0||length>limit||length>reader.Length-reader.Position)throw new InvalidDataException("Packet length");var bytes=new byte[length];reader.ReadBytesSafe(ref bytes,length);return bytes;}
        int Send<T>(string name,ulong target,T value,NetworkDelivery delivery=NetworkDelivery.ReliableFragmentedSequenced){
            return SendPayload(name,target,Encoding.UTF8.GetBytes(JsonUtility.ToJson(value)),delivery);
        }
        int SendPayload(string name,ulong target,byte[] bytes,NetworkDelivery delivery=NetworkDelivery.ReliableFragmentedSequenced){
            if(bytes.Length>65536)throw new InvalidDataException("Snapshot exceeds packet limit");
            using(var writer=new FastBufferWriter(bytes.Length+4,Allocator.Temp)){writer.WriteValueSafe(bytes.Length);writer.WriteBytesSafe(bytes);manager.CustomMessagingManager.SendNamedMessage(name,target,writer,delivery);}metrics.Sent(bytes.Length+4);return bytes.Length+4;
        }
        async void Approve(NetworkManager.ConnectionApprovalRequest request,NetworkManager.ConnectionApprovalResponse response){
            response.Pending=true;response.CreatePlayerObject=false;int generation=lifecycle;string identity=null;
            try{
                if(!IsServer||peers.Count+admitted.Count+pendingAdmissions.Count>=Config.maxPlayers||request.Payload==null||request.Payload.Length>10000)throw new InvalidOperationException("Server full or invalid admission");
                pendingAdmissions.Add(request.ClientNetworkId);
                var admission=JsonUtility.FromJson<SurvivalAdmission>(Encoding.UTF8.GetString(request.Payload));
                if(admission==null||admission.protocol!=SurvivalServerConfig.Protocol||admission.content!=SurvivalServerConfig.Content)throw new InvalidOperationException("Incompatible game version");
                identity=await verifier.Verify(admission.token,Application.cloudProjectId,Config.environment);
                if(generation!=lifecycle||closing||manager==null||!manager.IsListening||!pendingAdmissions.Contains(request.ClientNetworkId))throw new InvalidOperationException("Connection cancelled");
                if(peers.Count+admitted.Count>=Config.maxPlayers)throw new InvalidOperationException("Server full");
                if(admitting.Contains(identity)||admitted.ContainsValue(identity))throw new InvalidOperationException("Character is already connected");
                foreach(var peer in peers.Values)if(peer.record.identity==identity)throw new InvalidOperationException("Character is already connected");
                admitting.Add(identity);var spawn=Spawn();string name=string.IsNullOrWhiteSpace(admission.name)?"Survivor":admission.name.Trim();if(name.Length>32)name=name.Substring(0,32);
                authority.RegisterSurvivor(identity,name,spawn,Config.worldId,Config.instanceId,Config.seed);admitted.Add(request.ClientNetworkId,identity);
                response.Approved=true;
            }catch(Exception e){response.Approved=false;response.Reason=e.Message;Debug.LogWarning("Survival admission rejected: "+e.Message);}
            finally{pendingAdmissions.Remove(request.ClientNetworkId);if(identity!=null)admitting.Remove(identity);response.Pending=false;}
        }
        FramePose? settlementSpawn;
        FramePose Spawn()
        {
            spawnPose??=settlementSpawn??StartingRegion(surfaces[universe.State.homeBody]);
            return spawnPose.Value;
        }
        static FramePose StartingRegion(PlanetSurface surface)
        {
            var direction=PlanetStartingRegion.Select(surface.Definition,new Vector3(1,.12f,1.3f).normalized);
            var point=surface.GetSurfacePositionPrecise(direction,.05);
            return new FramePose{body=surface.Definition.bodyId,x=point.x,y=point.y,z=point.z};
        }
        SurvivalServerConfig PublicConfig(){var config=JsonUtility.FromJson<SurvivalServerConfig>(JsonUtility.ToJson(Config));config.savePath=config.worldPresetPath="";config.adminPlayerIds=Array.Empty<string>();return config;}
        void OnConnected(ulong id){
            if(!IsServer){connectedAt=Time.realtimeSinceStartupAsDouble;Status="Waiting for world";return;}
            if(!admitted.TryGetValue(id,out var identity)){manager.DisconnectClient(id,"Admission missing");return;}admitted.Remove(id);
            var record=authority.World.multiplayer.players.Find(p=>p.identity==identity);if(!RestoreDriverExit(record)){manager.DisconnectClient(id,"Your vehicle exit is blocked; clear the surrounding area before reconnecting");return;}record.controlledEntity=0;var actor=authority.World.Actor(record.actor);
            var forward=SurvivalMovement.Tangent(Vector3.forward,PlanetPrecisionPolicy.Direction(new Double3(actor.pose.x,actor.pose.y,actor.pose.z)));
            var peer=new Peer{record=record,newestAction=record.lastActionSequence,motion=new SurvivalMotion{actor=record.actor,name=record.name,pose=actor.pose,pitch=record.pitch,verticalSpeed=record.verticalSpeed,walkVelocityX=record.walkVelocityX,walkVelocityY=record.walkVelocityY,walkVelocityZ=record.walkVelocityZ,eva=record.eva,evaVelocityX=record.evaVelocityX,evaVelocityY=record.evaVelocityY,evaVelocityZ=record.evaVelocityZ,evaSuitX=record.evaSuitX,evaSuitY=record.evaSuitY,evaSuitZ=record.evaSuitZ,forwardX=forward.x,forwardY=forward.y,forwardZ=forward.z,grounded=!record.eva}};
            EnsurePlayerShip(record);peer.motion.pose=actor.pose;if(!RestorePassengerBerth(record)){manager.DisconnectClient(id,"Passenger berths are full; retry after a berth is free");return;}if(record.attachedShip!=0){var aboard=authority.World.multiplayer.ships.Find(s=>s.entity==record.attachedShip);if(aboard!=null){if(!RestoreInterior(peer,aboard)){manager.DisconnectClient(id,"No clear space aboard your ship; retry after the area is clear");return;}}else {record.attachedShip=0;record.interiorWalking=false;}}
            actor.networkAbsent=false;peer.regionBody=actor.pose.body;peers.Add(id,peer);connectedActors.Add(record.actor);actor.pose=ActorPose(peer.motion);var definition=surfaces[actor.pose.body].Definition;
            Send(WelcomeMessage,id,new SurvivalWelcome{actor=record.actor,config=PublicConfig(),definition=JsonUtility.ToJson(definition),universe=universe.Manifest(Config.instanceId),simulationSeconds=authority.World.multiplayer.simulationSeconds});_ = services.Population(peers.Count);
            Debug.Log("Survivor connected; active="+peers.Count);
        }
        void OnDisconnected(ulong id){
            if(!IsServer)leaveAcknowledged?.TrySetResult(false);
            retiringConnections.Remove(id);
            admitted.Remove(id);pendingAdmissions.Remove(id);if(closing){peers.Remove(id);return;}
            if(IsServer){if(peers.TryGetValue(id,out var peer)){peer.input.Clear();ReleaseDriver(peer);SurvivalShipAuthority.Release(authority.World,peer.record);var leavingActor=authority.World.Actor(peer.record.actor);leavingActor.GodMode=false;leavingActor.networkAbsent=true;connectedActors.Remove(peer.record.actor);peerSettlementContacts.Remove(peer.record.actor);peers.Remove(id);authority.PersistSurvivorState(peer.record.actor);}_ = services.Population(peers.Count);}
            else if(!closing){Status="Disconnected: "+manager.DisconnectReason;_ = Disconnect(true);}
        }
        void RetirePeer(ulong id,Peer peer){
            // Reliable application acknowledgement precedes local transport disposal.
            // Old connection IDs lose command/control authority immediately.
            peer.input.Clear();peer.actions.Clear();ReleaseDriver(peer);SurvivalShipAuthority.Release(authority.World,peer.record);var leavingActor=authority.World.Actor(peer.record.actor);leavingActor.GodMode=false;leavingActor.networkAbsent=true;connectedActors.Remove(peer.record.actor);peerSettlementContacts.Remove(peer.record.actor);peers.Remove(id);authority.PersistSurvivorState(peer.record.actor);
            retiringConnections[id]=Time.realtimeSinceStartupAsDouble+1;_ = services?.Population(peers.Count);Debug.Log("Survivor left; active="+peers.Count);
        }
        async Task LeaveGracefully(){
            if(manager==null||manager.IsServer||!manager.IsConnectedClient||welcome==null)return;
            leaveAcknowledged=new TaskCompletionSource<bool>();
            try{
                Send(LeaveMessage,NetworkManager.ServerClientId,new SurvivalLeave());double until=Time.realtimeSinceStartupAsDouble+3;
                while(!leaveAcknowledged.Task.IsCompleted&&manager!=null&&manager.IsConnectedClient&&Time.realtimeSinceStartupAsDouble<until)await Task.Yield();
                // Relay still counts the retiring transport, even after its character
                // authority is gone. Wait for the server close before joining again.
                if(leaveAcknowledged.Task.IsCompleted&&leaveAcknowledged.Task.Result)while(manager!=null&&manager.IsConnectedClient&&Time.realtimeSinceStartupAsDouble<until+2)await Task.Yield();
            }
            catch(Exception e){Debug.LogWarning("Graceful leave unavailable: "+e.GetType().Name);}
            finally{leaveAcknowledged=null;}
        }
        public async Task Connect(BattleApp owner,string code,string lobbyId=null,string authenticationProfile="survival-client",string displayName=null){
            if(closing||starting||manager!=null)return;starting=true;closing=false;app=owner;int generation=++lifecycle;
            try{
                Setup();Status="Signing in";await services.Initialize("production",authenticationProfile);if(generation!=lifecycle)return;
                Status="Connecting through Relay";await services.Join(transport,code,lobbyId);if(generation!=lifecycle)return;
                manager.NetworkConfig.ConnectionData=Encoding.UTF8.GetBytes(JsonUtility.ToJson(new SurvivalAdmission{token=services.AccessToken,name=displayName??PlayerPrefs.GetString("Survival.DisplayName","Survivor")}));
                if(!manager.StartClient())throw new InvalidOperationException("Transport could not start");RegisterMessages();connectedAt=Time.realtimeSinceStartupAsDouble;
            }catch(Exception e){Status="Connection failed: "+e.Message;await Disconnect(false);}finally{starting=false;}
        }
#if UNITY_SERVER || UNITY_EDITOR
        internal static PlanetDefinition ServerDefinition(int seed)=>SurvivalWorldPreset.Load().CreateHome(seed);
#endif
#if UNITY_EDITOR || UNITY_SERVER
        internal static SurvivalServerConfig ReadServerConfig(string json){
            if(string.IsNullOrWhiteSpace(json))throw new InvalidDataException("Server config is empty");
            var config=new SurvivalServerConfig();JsonUtility.FromJsonOverwrite(json,config);config.Validate();return config;
        }
        internal const int ServerSaveContent=19;
        internal static bool SupportsServerSaveContent(int version)=>version>=1&&version<=ServerSaveContent;
#endif
#if UNITY_SERVER
        async void StartDedicated(){
            try{
                Application.runInBackground=true;Application.targetFrameRate=60;
                var args=Environment.GetCommandLineArgs();int index=Array.IndexOf(args,"-server-config");string configPath=index>=0&&index+1<args.Length?args[index+1]:Path.Combine(AppContext.BaseDirectory,"server.json");
                Config=ReadServerConfig(File.ReadAllText(configPath));
                if(Array.IndexOf(args,"-enable-hunger")>=0)Config.hungerEnabled=true;
                if(!string.IsNullOrWhiteSpace(Config.worldPresetPath)&&!Path.IsPathRooted(Config.worldPresetPath))Config.worldPresetPath=Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(configPath)),Config.worldPresetPath));
                if(string.IsNullOrEmpty(Config.savePath))Config.savePath=Path.Combine(Application.persistentDataPath,"Servers",Config.worldId,Config.instanceId,"industry.xml");
                Config.savePath=Path.GetFullPath(Config.savePath);var saved=IndustrialAuthority.Load(Config.savePath);
                if(saved.universe!=null&&(saved.universe.worldId!=Config.worldId||saved.universe.seed!=Config.seed))throw new InvalidOperationException("Saved universe belongs to another world or seed; choose a separate save path");
                if(saved.multiplayer!=null&&(saved.multiplayer.worldId!=Config.worldId||saved.multiplayer.instanceId!=Config.instanceId||saved.multiplayer.worldSeed!=Config.seed||!SupportsServerSaveContent(saved.multiplayer.contentVersion)))throw new InvalidOperationException("Server config does not match the saved world, instance, seed or content version");
                if(saved.multiplayer!=null)saved.multiplayer.stations??=new List<SurvivalStationState>();
                if(saved.ships!=null)foreach(var ship in saved.ships)ship.Refit();
                saved.multiplayer??=new SurvivalSessionState{worldId=Config.worldId,instanceId=Config.instanceId,worldSeed=Config.seed,contentVersion=ServerSaveContent};authority=new IndustrialAuthority(saved,Config.savePath);authority.JournalTiming=(serialize,flush)=>{metrics.Record(SurvivalNetworkMetrics.Phase.JournalSerialize,serialize);metrics.Record(SurvivalNetworkMetrics.Phase.JournalFlush,flush);};authority.CheckpointTiming=milliseconds=>metrics.Record(SurvivalNetworkMetrics.Phase.Checkpoint,milliseconds);authority.World.InventoryPoseResolver=ResolveNetworkInventoryPose;clock.Restore(saved.multiplayer.serverTick);
                // The recovery journal needs a base checkpoint when a world is first created.
                bool existingSave=File.Exists(Config.savePath);
                if(!existingSave)authority.Save();
                InitializeUniverse(existingSave);
                // Once per save: ships that outgrew their warp ring are given a bigger one where they are.
                if(saved.multiplayer.contentVersion<18&&saved.ships!=null)foreach(var ship in saved.ships){string fitted=ShipRing.Upgrade(authority,ship);if(fitted!=null){Debug.Log(fitted);RefreshShipConstruction(ship.owner);}}
                // And once more for lift jets, which ships of a player's own design were made without.
                if(saved.multiplayer.contentVersion<19&&saved.ships!=null)foreach(var ship in saved.ships){string fitted=ShipLift.Upgrade(authority,ship);if(fitted!=null){Debug.Log(fitted);RefreshShipConstruction(ship.owner);}}
                saved.multiplayer.contentVersion=ServerSaveContent;ResetDriverLeases();ResetPilotLeases();
                string reliefBackup=SurvivalTerrainRelief.Migrate(authority,universe,Config.terrainReliefMultiplier);
                await PrepareSettlementSpawn(surfaces[universe.State.homeBody].Definition);
                if(closing)return;
                if(reliefBackup!=null)Debug.Log($"Terrain relief migrated to {universe.TerrainRelief}x. Recovered pre-migration checkpoint: {reliefBackup}");
                SeedResources(Spawn());EnsureCampNear(Spawn());Setup(true);manager.NetworkConfig.TickRate=(uint)Config.tickRate;
                await services.Initialize(Config.environment,Config.AuthenticationProfile());await verifier.Prepare();await services.Allocate(transport,Config);
                if(!manager.StartServer())throw new InvalidOperationException("Server transport could not start");RegisterMessages();
                // Offset publication from the 10 Hz industrial journal/step at the default rates.
                snapshotElapsed=.5/Config.snapshotRate;lastUpdate=Time.realtimeSinceStartupAsDouble;
                nextWorldSaveAt=lastUpdate+WorldSaveInterval;
                nextMetricsAt=lastUpdate+30;
                metrics.Reset();
                // Bind Relay before join-code/Lobby retries so its allocation stays alive and
                // discovery never advertises a transport that has not started.
                await SurvivalSessionProbe.DelayBeforeJoinCode(this);
                await services.Advertise(Config,peers.Count);Status="Server ready · Relay "+services.JoinCode;Debug.Log(Status);
            }catch(Exception e){Status="Dedicated server startup failed: "+e.Message;Debug.LogError("Dedicated server startup failed: "+e);try{await Disconnect(false);}finally{Application.Quit(1);}}
        }
#endif
        void Update(){
            services?.Tick();
            if(manager==null)return;
            if(IsServer&&retiringConnections.Count>0){double now=Time.realtimeSinceStartupAsDouble;foreach(var pair in new List<KeyValuePair<ulong,double>>(retiringConnections))if(now>=pair.Value){retiringConnections.Remove(pair.Key);manager.DisconnectClient(pair.Key,"Session left");}}
            if(IsServer){
                if(authority==null)return;
                double now=Time.realtimeSinceStartupAsDouble,elapsed=now-lastUpdate;
                lastUpdate=now;
                clock.Advance(elapsed,Config.tickRate,()=>{long started=metrics.Begin();ServerTick();metrics.End(started,peers.Count,clock.Tick,Config.testTimeScale);});
                UpdateWorldSave(now);
                if(now>=nextMetricsAt){nextMetricsAt=now+30;metrics.Write(Config.savePath+".network-metrics.json",peers.Count);}
            }
            else {if(!closing&&connectedAt>0&&welcome==null&&Time.realtimeSinceStartupAsDouble-connectedAt>30){Status="Connection timed out";_ = Disconnect(true);}TickNetworkConsole();TickShipDesigner();ClientTick();}
        }
        const double WorldSaveInterval=60*60;
        double nextWorldSaveAt,nextMetricsAt;
        string QueueWorldSave(double now){
            try{
                if(!authority.BeginCheckpoint())return "A world save is already in progress";
                nextWorldSaveAt=now+WorldSaveInterval;
                return null;
            }catch(Exception e){
                Debug.LogError("World save could not start: "+e);
                return "World save could not start. See the server log.";
            }
        }
        void UpdateWorldSave(double now){
            try{if(authority.CompleteCheckpoint())Debug.Log("World checkpoint saved.");}
            catch(Exception e){Debug.LogError("World checkpoint failed; retaining journal: "+e);}
            if(now<nextWorldSaveAt){
                try{if(authority.CheckpointLongJournal(now))nextWorldSaveAt=now+WorldSaveInterval;}
                catch(Exception e){Debug.LogError("Long journal checkpoint could not start; retaining journal: "+e);}
                return;
            }
            nextWorldSaveAt=now+WorldSaveInterval;
            QueueWorldSave(now);
        }
        void JournalReleasedPlayers(){
            foreach(var peer in peers.Values){
                peer.input.Clear();
                ReleaseDriver(peer);
                SurvivalShipAuthority.Release(authority.World,peer.record);
                authority.PersistSurvivorState(peer.record.actor);
            }
        }
        long simulationStep;int pendingTestTimeScale;
        void ServerTick(){
            float dt=1f/Config.tickRate;UpdateCamps();UpdateNature();
            if(pendingTestTimeScale!=0){int speed=pendingTestTimeScale;pendingTestTimeScale=0;if(speed!=Config.testTimeScale){Config.testTimeScale=speed;foreach(var peer in peers.Values){peer.motion.epoch++;peer.input.Clear();}Debug.Log("TEST server time: "+Config.testTimeScale+"x");}}
            foreach(var peer in peers.Values)peer.tickInput=peer.input.Next(peer.motion.vehicle!=null);
            // One transport/input tick contains bounded ordinary physics steps.
            // Packet arrival, snapshots, input sequences and rate limits stay on wall time.
            authority.World.multiplayer.serverTick++;
            for(int substep=0;substep<Config.testTimeScale;substep++)ServerSimulationStep(dt,substep);
            CaptureNatureHistory();
            foreach(var pair in peers){var peer=pair.Value;int n=0;while(peer.actions.Count>0&&n++<4)ApplyAction(pair.Key,peer,peer.actions.Dequeue());peer.tokens=Math.Min(Config.packetBytesPerSecond,peer.tokens+Config.packetBytesPerSecond*dt);}
            snapshotElapsed+=dt;if(snapshotElapsed>=1.0/Config.snapshotRate){snapshotElapsed-=1.0/Config.snapshotRate;long stage=metrics.Begin();Publish();metrics.Measure(SurvivalNetworkMetrics.Phase.Snapshot,stage);}
        }
        void ServerSimulationStep(float dt,int substep){
            simulationStep++;CaptureEvaFrames();long stage=metrics.Begin();StepUniverse(dt);UpdateServerContacts();
            foreach(var peer in peers.Values){var actor=authority.World.Actor(peer.record.actor);var input=peer.tickInput.Substep(substep);if(substep>0&&input.epoch!=peer.motion.epoch)input=new SurvivalInput{sequence=peer.motion.sequence,epoch=peer.motion.epoch};
                if(actor.health>0&&surfaces.TryGetValue(actor.pose.body,out var surface)){if(peer.record.controlledEntity!=0)DriveServer(peer,input,dt);else if(peer.record.attachedShip!=0)DriveServerShip(peer,input,dt);else StepWalking(peer.motion,input,surface,dt,actor.dose>=50?4:actor.dose>=25?6:Config.walkSpeed,true);}
                peer.motion.sequence=input.sequence;peer.motion.tick=clock.Tick;actor.pose=ActorPose(peer.motion);
                if(peer.motion.ActiveTowerLift.tower!=0)
                {
                    // Resume from a safe landing if the rider disconnects during a trip.
                    var departure=peer.motion.ActiveTowerLift.Departure;
                    var saved=actor.pose;saved.x=departure.x;saved.y=departure.y;saved.z=departure.z;actor.pose=saved;
                }
                else if(actor.health>0&&peer.record.attachedShip==0&&!peer.motion.eva)TryWalkAboard(peer);
                actor.collisionRadius=peer.motion.vehicle!=null?2.8:.35;peer.record.walkVelocityX=peer.motion.walkVelocityX;peer.record.walkVelocityY=peer.motion.walkVelocityY;peer.record.walkVelocityZ=peer.motion.walkVelocityZ;peer.record.verticalSpeed=peer.motion.verticalSpeed;peer.record.pitch=peer.motion.pitch;peer.record.acknowledgedInput=peer.motion.sequence;StoreEva(peer.motion,peer.record);
                StepFoodAndWater(peer.record,actor,Config.hungerEnabled,Config.thirstEnabled,dt);
                var body=surfaces[actor.pose.body].Definition;double altitude=new Double3(actor.pose.x,actor.pose.y,actor.pose.z).Magnitude-body.radius;
                if(!body.BreathableAt((float)altitude)&&!ShipPressurized(peer)){peer.record.oxygen=Math.Max(0,peer.record.oxygen-dt*.5);if(peer.record.oxygen<=0&&!actor.GodMode)actor.health=Math.Max(0,actor.health-dt*5);}
                if(actor.health<=0){peer.motion.towerLift?.Clear();DropDeadSurvivor(peer.record);ReleaseDriver(peer);SurvivalShipAuthority.Release(authority.World,peer.record);}
            }
            metrics.Measure(SurvivalNetworkMetrics.Phase.Players,stage);stage=metrics.Begin();StepUnoccupiedVehicles(dt);StepServerShips(dt);StepNavigationScans();CompleteEvaTransitions();metrics.Measure(SurvivalNetworkMetrics.Phase.Craft,stage);
            industryElapsed+=dt;if(industryElapsed>=.1){stage=metrics.Begin();authority.Step();UpdateDroids();metrics.Measure(SurvivalNetworkMetrics.Phase.Industry,stage);industryElapsed-=.1;}
            stage=metrics.Begin();ProcessNetworkDeaths();metrics.Measure(SurvivalNetworkMetrics.Phase.Death,stage);
        }
        string RequestTestTimeScale(long speed){if(!Config.allowTestTimeControls)return "Test time controls are disabled on this server";if(!SurvivalServerConfig.ValidTestTimeScale(speed))return "Invalid test time scale";pendingTestTimeScale=(int)speed;return null;}
        internal string TestTimeLabel=>Config.allowTestTimeControls?"TEST TIME "+Config.testTimeScale+"x · NUMPAD + / -":"TIME 1x · SERVER CLOCK";
        double industryElapsed;
        internal static bool ActionMatchesFrame(long epoch,SurvivalAction action)=>action!=null&&action.version==1&&action.epoch==epoch;
        void ApplyAction(ulong client,Peer peer,SurvivalAction action){
            var actor=authority.World.Actor(peer.record.actor);string error=null,consoleFeedback=null;
            try{
                error=!ActionMatchesFrame(peer.motion.epoch,action)?"Control changed; retry the action":authority.ExecuteSurvivalAction(actor.id,action.sequence,()=>{if(actor.health<=0&&action.kind!="respawn"&&!(action.kind=="console"&&SurvivalConsole.Is(action.item,"world save")))return "Respawn before performing gameplay actions";
                    if(peer.motion.ActiveTowerLift.tower!=0)return "Wait until the lift reaches its landing";
                    string actionError=null;switch(action.kind){
                    case "industrial":
                        actionError=ExecuteNetworkIndustrial(peer,action.command);break;
                    case "building":actionError=ExecuteBuilding(actor.id,action.building);break;
                    case "settlement-claim":actionError=ClaimSettlement(actor.id);break;
                    case "tower-lift":actionError=BeginTowerLift(peer,action.slot);break;
                    case "camp-land":actionError=LandAtCamp(peer,action.entity,action.slot);break;
                    case "camp-launch":actionError=CampFlightAction(peer,true);break;
                    case "camp-abort":actionError=CampFlightAction(peer,false);break;
                    case "station-deploy":actionError=DeployStation(peer);break;
                    case "station-dock":actionError=ToggleStationDock(peer,action.entity);break;
                    case "station-invite":case "station-revoke":actionError=InviteStation(peer,action.entity,action.count,action.kind=="station-invite");break;
                    case "ship-invite":actionError=SurvivalShipAuthority.Invite(authority.World,actor.id,action.entity,action.count,true);break;
                    case "ship-revoke":actionError=SurvivalShipAuthority.Invite(authority.World,actor.id,action.entity,action.count,false);break;
                    case "navigation-scan":
                    case "navigation-system-scan":
                    case "navigation-engage":
                    case "navigation-land":
                    case "navigation-fold":
                    case "navigation-fold-release":
                    case "navigation-fold-hold":
                    case "navigation-cancel":
                        actionError=ApplyNavigationAction(peer,action);break;
                    case "region-ready":peer.readyBody=(int)action.entity;break;
                    case "ship-recall":actionError=RecallShip(peer,action.entity);break;
                    case "ship-takeoff":actionError=RequestShipTakeoff(peer,action.entity);break;
                    case "ship-recall-cancel":actionError=CancelShipRecall(peer,action.entity);break;
                    case "board-passenger":actionError=BoardPassenger(peer,action.entity);break;
                    case "ship-door":actionError=ToggleShipDoor(peer,action.entity,action.slot);break;
                    case "enter-pilot":actionError=EnterPilot(peer,action.entity);break;
                    case "leave-pilot":actionError=LeavePilot(peer);break;
                    case "exit-ship":actionError=ExitShip(peer);break;
                    case "enter-driver":actionError=EnterDriver(peer,action.entity);break;
                    case "exit-driver":actionError=ExitDriver(peer);break;
                    case "use":actionError=UseItem(peer,action.item);break;
                    case "droid-order":case "hold-deposit":case "hold-withdraw":actionError=DroidAction(peer,action);break;
                    case "ship-refit":actionError=RefitShip(peer,action.item,out consoleFeedback);break;
                    case "console":actionError=ExecuteConsole(peer,action.item,out consoleFeedback);break;
                    case "harvest":actionError=HarvestNature(peer);break;
                    case "shoot":actionError=FireWeapon(peer,action.sequence,action.viewTick);break;
                    case "inventory-move":actionError=authority.MoveInventory(actor.id,action.from,action.to,action.count,action.item);break;
                    case "inventory-drop":actionError=DropNetworkInventory(peer,action);break;
                    case "use-equipped":actionError=UseItem(peer,actor.inventory.AtSlot(actor.inventory.activeSlot)?.item);break;
                    case "slot":if(action.slot<0||action.slot>=10)actionError="Invalid slot";else authority.SelectInventorySlot(actor.id,action.slot);break;
                    case "respawn-place":actionError=PlaceNetworkRespawn(peer,action);break;
                    case "respawn-pack":actionError=ManageNetworkRespawn(peer,action,false);break;
                    case "respawn-rename":actionError=ManageNetworkRespawn(peer,action,true);break;
                    case "test-time-scale":actionError=RequestTestTimeScale(action.count);break;
                    case "respawn":actionError=RespawnNetworkPlayer(peer,action.entity,action.item=="settlement");break;
                    default:actionError="Unknown action";break;
                }
                return actionError;});
            }catch(Exception e){error="Rejected: "+e.GetType().Name;}
            Send(ReplyMessage,client,new SurvivalActionReply{sequence=action.sequence,tick=clock.Tick,accepted=error==null,message=error??consoleFeedback??(action.kind=="ship-recall"?"Your ship is flying to a landing area near your call location":action.kind=="ship-recall-cancel"?"Ship recall cancelled":"Applied")});
        }
        static readonly HashSet<string> AllowedIndustrial=new HashSet<string>{"place","pack","pile","craft","cancel-craft","camp-barter","dig","dig-vehicle","pump-intake","shield","dump","scoop","bulk-transfer","feed","deposit-item","withdraw-item","withdraw-input","fill-water","drain-water","protection","treat","recipe","toggle","drain-energy","recycle-legacy","recover-tailings","haul-stop","power","water","belt","remove-power","remove-water","remove-belt","disconnect","ship-place","ship-remove","ship-wire","ship-unwire"};
        string ExecuteNetworkIndustrial(Peer peer,IndustrialCommand command){
            var actor=authority.World.Actor(peer.record.actor);if(actor==null||actor.health<=0)return "Respawn before performing gameplay actions";
            if(command==null||command.route?.Count>128||!AllowedIndustrial.Contains(command.kind??""))return "Action is not available through this network adapter";
            string error=ValidatePlacement(actor,command)??ValidateFactoryConnection(actor,command)??ValidateShipConstruction(actor,command);if(error!=null)return error;
            if((command.kind=="dig"||command.kind=="dig-vehicle")&&peer.record.nextGatherTick>clock.Tick)return "Gathering is cooling down";
            if(command.kind=="dig"||command.kind=="dig-vehicle")peer.record.nextGatherTick=clock.Tick+(long)Math.Ceiling(.4*Config.tickRate);
            command.sequence=actor.lastSequence+1;var result=authority.Execute(actor.id,command);if(!result.accepted)return result.message;
            if(ShipConstruction(command.kind))RefreshShipConstruction(actor.id);return null;
        }
        void Publish()=>Publish((client,packet,payload)=>SendPayload(StateMessage,client,SurvivalSnapshotEncoding.EncodeWire(payload)));
        void Publish(Func<ulong,SurvivalSnapshot,byte[],int> send){
            var rejected=new List<ulong>();
            interest.Clear();entities.Clear();
            foreach(var peer in peers.Values){var actor=authority.World.Actor(peer.record.actor);var proxy=SurvivalPlayerProxy.From(peer.motion,actor.pose);proxy.universe=Worldline.Code(peer.record.worldline);AddEntity(actor.id*8+1,"player",actor.pose,JsonUtility.ToJson(proxy));entities[actor.id*8+1].fingerprintData=proxy.Fingerprint();var presentation=entities[actor.id*8+1];if(proxy.TryParentPose(out var local)){local.body=actor.pose.body;presentation.fingerprintPose=local;presentation.requiredParent=proxy.parent*8+(proxy.parentKind=="ship"?5:2);}}
            foreach(var m in authority.World.machines){var canonical=ResolveNetworkInventoryPose(m.pose);if(!canonical.HasValue)continue;AddEntity(m.id*8+2,"machine",canonical.Value,"");if(m.pose.frame!=0){entities[m.id*8+2].fingerprintPose=m.pose;entities[m.id*8+2].requiredParent=m.pose.frame*8+5;}}
            foreach(var p in authority.World.piles)AddEntity(p.id*8+3,"pile",p.pose,JsonUtility.ToJson(p));
            foreach(var d in authority.World.deposits)AddEntity(d.id*8+4,"deposit",d.pose,JsonUtility.ToJson(d));
            foreach(var point in authority.World.respawnPoints){var resolved=ResolveNetworkInventoryPose(point.pose);if(resolved.HasValue)AddEntity(point.id*8+7,"respawn-point",resolved.Value,point.definition);}
            foreach(var drop in authority.World.droppedItems){var pose=ResolveNetworkInventoryPose(drop.pose)??drop.resolvedPose;AddEntity(drop.id*8,"loot",pose,"");}
            foreach(var ship in authority.World.multiplayer.ships){var state=ship.Copy();state.physics="";state.invitedActors.Clear();AddEntity(ship.entity*8+5,"ship",ship.pose,JsonUtility.ToJson(state));entities[ship.entity*8+6]=new SurvivalEntity{id=ship.entity*8+6,kind="ship-layout",pose=new FramePose{body=ship.pose.body,frame=ship.entity},data=ShipLayout(ship)};}
            PublishFactoryLinks();PublishBuildings();PublishSettlementClaims();PublishStations();PublishCamps();PublishNature();PublishDroids();
            foreach(var pair in peers){var peer=pair.Value;var actor=authority.World.Actor(peer.record.actor);
                PublishRegion(pair.Key,peer,actor.pose.body);
                double speed=peer.motion.ship==null?0:new Double3(peer.motion.ship.velocityX,peer.motion.ship.velocityY,peer.motion.ship.velocityZ).Magnitude;
                double radius=(peer.motion.ship!=null?Config.shipRadius:Config.surfaceRadius)+Math.Min(20000,speed);
                var nearby=new HashSet<long>();interest.Query(actor.pose,radius,nearby);
                var retained=new HashSet<long>();interest.Query(actor.pose,radius+Config.hysteresis,retained);foreach(long id in peer.visible)if(retained.Contains(id))nearby.Add(id);
                var detailedShips=new HashSet<long>();interest.Query(actor.pose,Config.shipRadius+Math.Min(20000,speed),detailedShips,true);
                var retainedDetails=new HashSet<long>();interest.Query(actor.pose,Config.shipRadius+Math.Min(20000,speed)+Config.hysteresis,retainedDetails,true);
                foreach(long id in retainedDetails)if(peer.visible.Contains(id+1))detailedShips.Add(id);
                foreach(long id in detailedShips){nearby.Add(id);nearby.Add(id+1);}
                interest.Query(actor.pose,Config.proxyRadius,nearby,true);nearby.Remove(actor.id*8+1);
                if(peer.motion.ship?.dockedStation>0)nearby.Add(StationEntity(peer.motion.ship.dockedStation));
                var retainedProxies=new HashSet<long>();interest.Query(actor.pose,Config.proxyRadius+Config.hysteresis,retainedProxies,true);foreach(long id in retainedProxies)if(peer.visible.Contains(id))nearby.Add(id);
                if(peer.motion.ship!=null){nearby.Add(peer.motion.ship.entity*8+5);nearby.Add(peer.motion.ship.entity*8+6);detailedShips.Add(peer.motion.ship.entity*8+5);}
                foreach(long id in new List<long>(nearby))if(entities.TryGetValue(id,out var child)&&child.requiredParent!=0&&entities.TryGetValue(child.requiredParent,out var parent)){nearby.Add(parent.id);if(parent.kind=="ship"){nearby.Add(parent.id+1);detailedShips.Add(parent.id);}}
                AddFactoryEndpoints(nearby);
                nearby.RemoveWhere(id=>entities.TryGetValue(id,out var e)&&e.kind=="nature"&&actor.pose.Distance(e.pose)>Config.surfaceRadius+(peer.visible.Contains(id)?Config.hysteresis:0));
                RetainLarge(peer,nearby);
                var assembly=peer.motion.ship==null?null:authority.World.Ship(peer.motion.ship.owner);
                if(assembly==null){peer.privateShip=0;peer.privateShipRevision=-1;}
                bool sendLayout=assembly!=null&&(peer.privateShip!=peer.motion.ship.entity||peer.privateShipRevision!=assembly.revision);
                var packetMotion=peer.motion;if(packetMotion.ship!=null){packetMotion=packetMotion.Copy();packetMotion.ship.invitedActors.Clear();if(packetMotion.ship.owner!=actor.id)packetMotion.ship.physics="";}
                var ownShip=authority.World.multiplayer.ships.Find(s=>s.owner==actor.id);
                var packet=new SurvivalSnapshot{campBeacons=CampBeacons(actor.pose.body),testTimeScale=Config.testTimeScale,simulationSeconds=authority.World.multiplayer.simulationSeconds,tick=clock.Tick,motion=packetMotion,self=actor,vitals=peer.record,pilotedShip=sendLayout&&peer.large==null?(assembly.owner==actor.id?assembly:JsonUtility.FromJson<ShipAssembly>(ShipLayout(peer.motion.ship))):null,ownedShip=ownShip?.entity??0,shipInvites=ShipInvites(ownShip),incomingInvitations=IncomingInvitations(actor.id)};
                if(ownShip!=null&&authority.World.DroidBay(ownShip.entity) is SurvivalDroidBay bay)packet.droidDetails.Add(bay);
                if(ownShip!=null)packet.shipNavigation=new SurvivalShipNavigation{entity=ownShip.entity,pose=ownShip.pose};
                packet.industryTick=authority.World.tick;foreach(var point in authority.World.respawnPoints)if(point.owner==actor.id)packet.respawnPoints.Add(point);
                peer.delivery.RetainPending(nearby);
                var candidates=new List<SurvivalInterestDelivery.Candidate>();var changes=new Dictionary<long,SurvivalEntity>();
                foreach(long id in nearby){var entity=entities[id];string data=entity.data,kind=entity.kind;
                    if(entity.kind=="machine"){
                        var machine=authority.World.Machine(id/8);PrepareMachinePublication(entity,machine);
                        data=machine.owner==actor.id&&authority.World.InteractionDistance(actor.pose,machine.pose)<=12?entity.privateData:entity.data;
                    }else if(entity.kind=="loot"){
                        var drop=authority.World.Dropped(id/8);data=JsonUtility.ToJson(new DroppedInventory{id=drop.id,pose=entity.pose,resolvedPose=entity.pose,inventory=actor.health>0&&actor.pose.Distance(entity.pose)<=12?drop.inventory:new Inventory()});
                    }else if(entity.kind=="ship"&&!detailedShips.Contains(id)){
                        if(peer.nextProxyTick.TryGetValue(id,out long due)&&clock.Tick<due)continue;
                        var ship=authority.World.multiplayer.ships.Find(x=>x.entity==id/8);kind="ship-proxy";data=entity.proxyVariant?.data??JsonUtility.ToJson(new ShipProxy{pose=ship.pose,rotationX=ship.rotationX,rotationY=ship.rotationY,rotationZ=ship.rotationZ,rotationW=ship.rotationW});
                    }
                    var signature=new SurvivalInterestDelivery.Fingerprint{kind=kind,data=entity.fingerprintData??data,pose=entity.fingerprintPose??(entity.kind=="player"?SurvivalPlayerProxy.FingerprintPose(entity.pose):entity.pose)};
                    if(peer.delivery.IsCurrent(id,signature))continue;
                    SurvivalEntity change;
                    if(kind==entity.kind&&data==entity.data)change=entity;
                    else if(kind==entity.kind&&data==entity.privateData)change=entity.privateVariant??(entity.privateVariant=new SurvivalEntity{id=id,kind=kind,pose=entity.pose,data=data,revision=clock.Tick});
                    else if(kind=="ship-proxy")change=entity.proxyVariant??(entity.proxyVariant=new SurvivalEntity{id=id,kind=kind,pose=entity.pose,data=data,revision=clock.Tick});
                    else change=new SurvivalEntity{id=id,kind=kind,pose=entity.pose,data=data,revision=clock.Tick};
                    change.revision=clock.Tick;int cost=SurvivalSnapshotEncoding.Entity(change).Length+1;
                    int priority=kind=="player"?0:kind=="ship-layout"?1:kind=="ship-proxy"?3:2;
                    var candidate=peer.delivery.Stage(id,signature,clock.Tick,priority,actor.pose.Distance(entity.pose),cost);
                    if(candidate!=null){candidates.Add(candidate);changes.Add(id,change);}
                }
                int maximum=(int)Math.Min(60000,Config.packetBytesPerSecond);
                if(candidates.Exists(candidate=>candidate.bytes>SurvivalChunkSender.MaximumBytes)){rejected.Add(pair.Key);continue;}
                if(peer.large==null){
                    int basis=Encoding.UTF8.GetByteCount(JsonUtility.ToJson(packet))+4;
                    var ordered=SurvivalInterestDelivery.Select(new List<SurvivalInterestDelivery.Candidate>(candidates),clock.Tick,Config.tickRate,SurvivalChunkSender.MaximumBytes);
                    string signature=basis>maximum?PrivateSignature(packet):null;bool includePrivate=signature==null||signature!=peer.privateSignature;
                    int coreBasis=basis>maximum?Encoding.UTF8.GetByteCount(JsonUtility.ToJson(LeanSnapshot(packet)))+4:basis;
                    int inlineLimit=Math.Max(768,Math.Min(maximum-coreBasis,Config.packetBytesPerSecond/Config.snapshotRate));
                    var oversized=ordered.Find(candidate=>coreBasis+candidate.bytes>maximum||candidate.bytes>inlineLimit);
                    if(basis>maximum&&(includePrivate||packet.pilotedShip!=null)||oversized!=null){if(!BeginLarge(peer,packet,oversized,oversized==null?null:changes[oversized.id],maximum,includePrivate,signature)){rejected.Add(pair.Key);continue;}}
                    else if(basis>maximum)packet=LeanSnapshot(packet);
                }
                if(peer.large!=null)packet=StreamingEnvelope(peer,packet);
                packet.cancelTransfer=peer.cancelTransfer;
                int estimated=Encoding.UTF8.GetByteCount(JsonUtility.ToJson(packet))+4;
                if(estimated>maximum){rejected.Add(pair.Key);continue;}
                foreach(long removed in peer.delivery.Removals(nearby)){
                    int cost=removed.ToString(System.Globalization.CultureInfo.InvariantCulture).Length+1;
                    if(estimated+cost>Math.Min(maximum,peer.tokens))break;packet.removed.Add(removed);estimated+=cost;
                }
                int available=(int)Math.Min(maximum,peer.tokens)-estimated;
                if(peer.large?.target!=null)candidates.RemoveAll(candidate=>candidate.id==peer.large.target.id);
                // Every fourth snapshot gives live deltas the full envelope. The
                // other frames reserve fragment progress, even when the core grows.
                bool liveDeltaFrame=(clock.Tick/Math.Max(1,Config.tickRate/Config.snapshotRate))%4==0;
                int reserved=peer.large==null||liveDeltaFrame&&candidates.Exists(c=>changes[c.id].kind=="player")?0:512;
                if(reserved>maximum-estimated){rejected.Add(pair.Key);continue;}
                int smallest=int.MaxValue;foreach(var candidate in candidates)if(candidate.bytes<=maximum-estimated-reserved)smallest=Math.Min(smallest,candidate.bytes);
                int advance=reserved+(smallest==int.MaxValue?0:smallest);
                // Accumulate enough budget for useful data. Sending only the core
                // each time tokens cross its size can otherwise starve all deltas.
                if((peer.large!=null||candidates.Count>0)&&available<advance)continue;
                var selected=SurvivalInterestDelivery.Select(candidates,clock.Tick,Config.tickRate,available-reserved);
                foreach(var candidate in selected)packet.changed.Add(changes[candidate.id]);
                var fragment=FitChunk(peer,packet,(int)Math.Min(maximum,peer.tokens));
                // Check the actual envelope before committing any subscription/removal state.
                byte[] payload=SurvivalSnapshotEncoding.Encode(packet);int packetBytes=payload.Length+4;
                if(packetBytes<=Math.Min(maximum,peer.tokens)){
                    peer.tokens-=send(pair.Key,packet,payload);peer.delivery.Commit(selected);peer.delivery.CommitRemovals(packet.removed);
                    CommitLarge(peer,fragment);
                    peer.cancelTransfer=0;
                    if(packet.privateDetails)peer.privateSignature=null;
                    foreach(long removed in packet.removed)peer.nextProxyTick.Remove(removed);
                    foreach(var change in packet.changed)if(change.kind=="ship-proxy")peer.nextProxyTick[change.id]=clock.Tick+Config.tickRate;
                    peer.visible=nearby;if(packet.pilotedShip!=null){peer.privateShip=peer.motion.ship.entity;peer.privateShipRevision=assembly.revision;}
                }
            }
            foreach(ulong client in rejected){Debug.LogError("Client state exceeds bounded snapshot/core limits: "+client);if(manager!=null)manager.DisconnectClient(client,"State exceeds configured snapshot limits; contact the server operator");}
        }
        void AddEntity(long id,string kind,FramePose pose,string data,double extent=0){entities.Add(id,new SurvivalEntity{id=id,kind=kind,pose=pose,data=data});interest.Add(new SurvivalInterestIndex.Entry{id=id,pose=pose,ship=kind=="ship",extent=extent});}
        void Receive(SurvivalSnapshot snapshot){
            if(closing||snapshot==null||welcome==null||snapshot.self==null||snapshot.self.id!=ActorId||snapshot.motion==null||snapshot.motion.actor!=ActorId||latest!=null&&snapshot.tick<latest.tick)return;
            if(!SurvivalServerConfig.ValidTestTimeScale(snapshot.testTimeScale)||!Config.allowTestTimeControls&&snapshot.testTimeScale!=1)throw new InvalidDataException("Invalid server test clock");Config.testTimeScale=snapshot.testTimeScale;
            int normalized=snapshot.NormalizeReferences();universe?.Advance(snapshot.simulationSeconds);
            largeReceiver.Cancel(snapshot.cancelTransfer);
            MergePrivate(snapshot);
#if UNITY_EDITOR || UNITY_SERVER || SURVIVAL_GRAPHICS_PROBE
            if(Probe!=null)Probe.EmptyReferencesNormalized(normalized);
#endif
            ReceiveMachineStates(snapshot);ReceiveShipStates(snapshot);ReceivePlayers(snapshot);ReceiveFactoryLinks(snapshot);ReceiveBuildings(snapshot);ReceiveContacts(snapshot);
            bool wasDead=latest?.self!=null&&latest.self.health<=0;latest=snapshot;if(wasDead!=(snapshot.self.health<=0))UpdateNetworkCursor();actionSequence=Math.Max(actionSequence,snapshot.vitals.lastActionSequence);foreach(long id in snapshot.removed)visible.Remove(id);foreach(var entity in snapshot.changed)visible[entity.id]=entity;
            if(clientWorld!=null&&ClientSimulationReady&&!ClientBaseline){
                // Entity deltas still apply in order. Replay local prediction only once
                // per rendered frame if transport releases several snapshots together.
                deferredClientMotion=true;
            }else ReconcileMotion(snapshot);
            if(snapshot.chunk!=null)ReceiveLarge(snapshot.chunk);
        }
        bool deferredClientMotion;
        void ReconcileMotion(SurvivalSnapshot snapshot){
            bool reset=predicted!=null&&predicted.epoch!=snapshot.motion.epoch;
            if(reset){unacknowledged.Clear();predictionHistory.Clear();pendingLook=Vector2.zero;totalLookX=totalLookY=0;pendingJump=pendingAssist=pendingGear=pendingLights=pendingLock=pendingOrbit=false;}
            unacknowledged.RemoveAll(i=>i.sequence<=snapshot.motion.sequence);
            bool sameFrame=SurvivalClientPresentation.SameFrame(predicted,snapshot.motion);
            bool ramp=SurvivalClientPresentation.WalkingRampTransition(predicted,snapshot.motion);
            double error=SurvivalPrediction.MatchingError(predictionHistory,snapshot.motion);
            long replayStarted=ClientDiagnosticsEnabled?clientDiagnostics.Begin():0;
            var previousPrediction=predicted;bool retained=ClientSimulationReady&&latest.self.health>0&&sameFrame&&predictionHistory.TryGetValue(snapshot.motion.sequence,out var acknowledged)&&SurvivalPredictionReuse.CanRetain(acknowledged,snapshot.motion,previousPrediction,unacknowledged.Count);
            SurvivalMotion replayPrevious=null;
            double replayError=0;
            if(retained){retainedShipSnapshots++;universe?.Advance(StationTime(predicted));}
            else{
                replayedSnapshots++;
                predicted=snapshot.motion.Copy();
                if(ClientSimulationReady&&latest.self.health>0){
                    float dt=1f/Config.tickRate;
                    // The server's news is still from the near side for a moment after a crossing. That must not reset the clock.
                    if(sameFrame||ramp||SurvivalClientPresentation.SameJourney(previousPrediction,predicted))
                        replayPrevious=SurvivalPrediction.ReplayRecent(predicted,previousPrediction.tick,unacknowledged,predictionHistory,dt,PredictMotionDuringReplay);
                    else SurvivalPrediction.Replay(predicted,unacknowledged,predictionHistory,dt,PredictMotionDuringReplay);
                    FinishPredictionReplay(predicted);
                    if(previousPrediction?.tick==predicted.tick&&SurvivalClientPresentation.SameFrame(previousPrediction,predicted))
                        replayError=previousPrediction.pose.Distance(predicted.pose);
                }
            }
            bool rampCrossing=SurvivalClientPresentation.WalkingRampTransition(previousPrediction,predicted);
            bool frameReset=!SurvivalClientPresentation.SameFrame(previousPrediction,predicted)&&!rampCrossing;
            double snapDistance=CorrectionDistance(predicted);
            // The visual offset can outlive the error that created it. Only
            // comparable simulation states can confirm excess displacement.
            bool beyondLimit=!rampCrossing&&(error>=CorrectionDistance(snapshot.motion)||replayError>=snapDistance);
            bool hard=frameReset||ConfirmHardCorrection(snapshot.tick,beyondLimit,replayError>=2*snapDistance);
            if(hard){
                var step=visualCorrection;ResetPresentation();
                if(SurvivalClientPresentation.SameDeck(previousPrediction,predicted)&&frameReset)visualCorrection=step;
                BlendFromPassage(replayPrevious??StepBefore());
            }
            else if(!retained)ReconcilePresentation(previousPrediction,replayPrevious);
#if UNITY_EDITOR || UNITY_SERVER || SURVIVAL_GRAPHICS_PROBE
            Probe?.Snapshot(snapshot,error,previousPrediction!=null&&hard,predictionHistory,inputSequence);
#endif
#if UNITY_EDITOR || UNITY_SERVER
            LoadBot?.Snapshot(snapshot,error,previousPrediction!=null&&hard);
#endif
            if(ClientBaseline)clientWorld?.PresentNetworkObserver(predicted,hard);
            if(ClientDiagnosticsEnabled)clientDiagnostics.End("Reconciliation",replayStarted);
            var keys=new List<uint>(predictionHistory.Keys);foreach(uint key in keys)if(key<=snapshot.motion.sequence)predictionHistory.Remove(key);
            Status="Connected";
        }
        internal void BindWorld(PlanetDevelopment world){clientWorld=world;world.ConfigureNetworkUniverse(universe.Settings,universe.Galaxy,universe.Bodies);BindOnlineCompass();if(chat==null){chat=gameObject.AddComponent<SurvivalChat>();chat.Bind(this);}}
        void ClientTick(){
            if(closing||!Online)return;
            bool dismissedNavigation=DismissPendingNavigation();
            if(!HeadlessProbeClient)UpdateNetworkPlanetPreparation();
            if(!ClientSimulationReady)return;
            if(deferredClientMotion){
                deferredClientMotion=false;
                ReconcileMotion(latest);
            }
            if(predicted==null)return;
            long clientStarted=ClientDiagnosticsEnabled?clientDiagnostics.Begin():0;
            if(!HeadlessProbeClient&&!dismissedNavigation){BlueprintInput();AutopilotInput();GameplayInput();PlacementInput();StationInput();}var keys=UnityEngine.InputSystem.Keyboard.current;var mouse=UnityEngine.InputSystem.Mouse.current;
            bool blocked=HeadlessProbeClient||ChatInputCaptured||ClientMenuOpen||blueprintWheelOpen||!Application.isFocused||clientWorld.PersonalMenuOpen;
            var movement=blocked||keys==null?Vector2.zero:new Vector2(
                (keys.dKey.isPressed?1:0)-(keys.aKey.isPressed?1:0),
                (keys.wKey.isPressed?1:0)-(keys.sKey.isPressed?1:0));
            var presentedMovement=movement;
#if UNITY_EDITOR || UNITY_SERVER || SURVIVAL_GRAPHICS_PROBE
            if(Probe!=null&&unacknowledged.Count>0){
                var last=unacknowledged[unacknowledged.Count-1];
                presentedMovement=new Vector2(last.x,last.y);
            }
#endif
            Vector2 frameLook=Vector2.zero;
            if(blocked){pendingLook=Vector2.zero;pendingJump=pendingAssist=pendingGear=pendingLights=pendingLock=pendingOrbit=false;}
            if(!blocked&&!lookWasBlocked&&mouse!=null){
                frameLook=mouse.delta.ReadValue()*.12f;
                frameLook=new Vector2(Mathf.Clamp(frameLook.x,-180,180),Mathf.Clamp(frameLook.y,-180,180));
                var look=pendingLook+frameLook;
                pendingLook=new Vector2(Mathf.Clamp(look.x,-180,180),Mathf.Clamp(look.y,-180,180));
            }
            lookWasBlocked=blocked;
            bool helm=predicted.ship!=null&&!predicted.interior&&predicted.vehicle==null&&predicted.ship.pilot==predicted.actor;
            ShipCinema.Tick(helm&&latest.self.health>0,!blocked);
            // At the helm, holding left Alt moves the pilot's head instead of steering the ship.
            if(helm){
                bool looking=!blocked&&keys?.leftAltKey.isPressed==true;
                CockpitLook.Step(frameLook,looking,Time.unscaledDeltaTime);
                if(looking)pendingLook=frameLook=Vector2.zero;
            }else CockpitLook.Reset();
            if(!blocked&&keys?.spaceKey.wasPressedThisFrame==true){
                if(predicted.ship?.landed==true&&latest.vitals.controlledShip==predicted.ship.entity)
                    Submit(new SurvivalAction{kind="ship-takeoff",entity=predicted.ship.entity});
                else pendingJump=true;
            }
            if(!blocked&&keys!=null&&predicted.ship!=null&&predicted.vehicle==null&&!predicted.interior){pendingAssist|=keys[Bindings.pilotAssist].wasPressedThisFrame;pendingGear|=keys.gKey.wasPressedThisFrame;pendingLights|=keys.tKey.wasPressedThisFrame;pendingLock|=keys.lKey.wasPressedThisFrame;pendingOrbit|=keys.nKey.wasPressedThisFrame;}
            // Sample the clock where input is consumed, so prediction and the camera
            // agree on elapsed time even when work before this Update varies.
            double now=Time.realtimeSinceStartupAsDouble;
            float elapsed=lastClientStepAt>0?(float)Math.Min(now-lastClientStepAt,.25):0;
            lastClientStepAt=now;
            clientAccumulator=Mathf.Min(clientAccumulator+elapsed,.25f);float dt=1f/Config.tickRate;
            while(clientAccumulator>=dt){
                clientAccumulator-=dt;
                var input=new SurvivalInput{sequence=++inputSequence,epoch=predicted.epoch,brake=blocked?predicted.vehicle!=null:(predicted.ship!=null?keys?.bKey.isPressed==true:predicted.vehicle!=null&&keys?.spaceKey.isPressed==true),boost=!blocked&&keys?.leftShiftKey.isPressed==true,cruise=!blocked&&keys?.kKey.isPressed==true,toggleOrbit=pendingOrbit,z=blocked||keys==null?0:(keys.rKey.isPressed?1:0)-(keys.cKey.isPressed?1:0),roll=blocked||keys==null?0:(keys.qKey.isPressed?1:0)-(keys.eKey.isPressed?1:0),toggleAssist=pendingAssist,toggleGear=pendingGear,toggleLights=pendingLights,toggleLock=pendingLock,x=movement.x,y=movement.y,lookX=Mathf.Clamp(pendingLook.x,-180,180),lookY=Mathf.Clamp(pendingLook.y,-180,180),jump=pendingJump};pendingLook=Vector2.zero;pendingJump=pendingAssist=pendingGear=pendingLights=pendingLock=pendingOrbit=false;
#if UNITY_EDITOR || UNITY_SERVER || SURVIVAL_GRAPHICS_PROBE
                if(Probe!=null){
                    var rawLook=new Vector2(input.lookX,input.lookY);
                    input=Probe.Controls(input);
                    frameLook+=new Vector2(input.lookX,input.lookY)-rawLook;
                    presentedMovement=new Vector2(input.x,input.y);
                }
#if UNITY_EDITOR || UNITY_SERVER
                if(LoadBot!=null)input=LoadBot.Controls(input);
#endif
#endif
                input=StepPrediction(input,dt,frameLook);
                Send(InputMessage,NetworkManager.ServerClientId,input,NetworkDelivery.UnreliableSequenced);
            }
            if(ClientDiagnosticsEnabled)clientDiagnostics.End("SimulationAndInput",clientStarted);long presentationStarted=ClientDiagnosticsEnabled?clientDiagnostics.Begin():0;
            PresentClientFrame(blocked,elapsed,frameLook,presentedMovement);RenderEntities();PresentClientNavigation();if(ClientDiagnosticsEnabled)clientDiagnostics.End("Presentation",presentationStarted);
            long uiStarted=ClientDiagnosticsEnabled?clientDiagnostics.Begin():0;RefreshNetworkToolkit();if(ClientDiagnosticsEnabled){clientDiagnostics.End("UI",uiStarted);clientDiagnostics.End("ClientTick",clientStarted);}
        }
        /// <summary>Flies or walks the local guess on by one input, and returns that input as it should be sent.</summary>
        SurvivalInput StepPrediction(SurvivalInput input,float dt,Vector2 frameLook){
            bool pilot=predicted.ship!=null&&!predicted.interior&&predicted.vehicle==null&&predicted.ship.pilot==predicted.actor;
            if(!pilot){
                input.cumulativeLook=true;
                input.totalLookX=totalLookX+=input.lookX;
                input.totalLookY=totalLookY+=input.lookY;
            }
            if(SurvivalPrediction.IsWalking(predicted)){
                var aim=SurvivalClientPresentation.Sample(null,predicted,1,new Vector2(input.lookX,input.lookY),default);
                SurvivalClientPresentation.ApplyOwnerLook(visualMotion,aim,frameLook);
                input.walkHeading=SurvivalMovement.EncodeWalkHeading(aim);
            }
            RememberInput(input);
            previousRenderState=predicted.Copy();if(latest.self.health>0)PredictMotion(predicted,input,dt);if(previousRenderState.ship?.passages!=predicted.ship?.passages){var near=previousRenderState;var step=visualCorrection;ResetPresentation();if(SurvivalClientPresentation.SameDeck(near,predicted))visualCorrection=step;BlendFromPassage(near);}predictionHistory[input.sequence]=predicted.Copy();
            return input;
        }
        void RememberInput(SurvivalInput input){
            if(unacknowledged.Count>=Config.tickRate*2){
                // A lost acknowledgement cannot stop input delivery or freeze local look.
                predictionHistory.Remove(unacknowledged[0].sequence);
                unacknowledged.RemoveAt(0);
            }
            unacknowledged.Add(input);
        }
        Vector2 pendingLook;double totalLookX,totalLookY;bool lookWasBlocked=true;bool pendingJump,pendingAssist,pendingGear,pendingLights,pendingLock,pendingOrbit;
        internal void Submit(SurvivalAction action){if(closing||!Connected||!Online)return;action.sequence=++actionSequence;action.tick=predicted?.tick??latest?.tick??0;action.epoch=predicted?.epoch??latest?.motion.epoch??0;action.inputSequence=inputSequence;Send(ActionMessage,NetworkManager.ServerClientId,action);}
        public Task Disconnect(bool returnToMenu=true){if(disconnectTask!=null&&!disconnectTask.IsCompleted)return disconnectTask;return disconnectTask=DisconnectCore(returnToMenu);}
        async Task DisconnectCore(bool returnToMenu){
            if(closing)return;closing=true;++lifecycle;var previousChat=chat;chat=null;var chatCleanup=previousChat?.StopAsync();
            Exception failure=null;
            try{
                await LeaveGracefully();welcome=null;
                if(authority!=null){
                    try{JournalReleasedPlayers();}
                    catch(Exception e){failure=e;}
                    finally{try{authority.Dispose();}catch(Exception e){failure??=e;}authority=null;}
                }
                var previousManager=manager;manager=null;var previousTransport=transport;transport=null;
                if(previousManager!=null){
                    previousManager.OnClientConnectedCallback-=OnConnected;previousManager.OnClientDisconnectCallback-=OnDisconnected;previousManager.ConnectionApprovalCallback-=Approve;
                    try{previousManager.Shutdown(true);double until=Time.realtimeSinceStartupAsDouble+2;while(previousManager!=null&&previousManager.IsListening&&Time.realtimeSinceStartupAsDouble<until)await Task.Yield();}
                    catch(Exception e){failure??=e;}
                    finally{
                        if(previousManager!=null){Destroy(previousManager.gameObject);while(previousManager!=null)await Task.Yield();}
                    }
                    // Let the old manager clear its singleton before a reconnect creates another.
                    await Task.Yield();
                }
                if(previousTransport!=null)Destroy(previousTransport.gameObject);
                var previousServices=services;services=null;if(previousServices!=null)try{await previousServices.Leave();}catch(Exception e){failure??=e;}
                if(chatCleanup!=null)await chatCleanup;if(previousChat!=null)Destroy(previousChat);
                ShipCinema.Off();DisposeUniverse();peers.Clear();connectedActors.Clear();admitted.Clear();retiringConnections.Clear();visible.Clear();ClearLargeSnapshots();ClearEntityViews();DisposeVehicleSimulations();DisposeShipSimulations();unacknowledged.Clear();predictionHistory.Clear();predicted=null;latest=null;deferredClientMotion=false;visualMotion=null;ResetPresentation();pendingLook=Vector2.zero;lookWasBlocked=true;totalLookX=totalLookY=0;inputSequence=0;actionSequence=0;connectedAt=0;clientAccumulator=0;lastClientStepAt=0;inventoryOpen=industryOpen=networkMenu=false;DisposeNetworkToolkit();
                pendingNetworkPlanet=null;nextNetworkPreparation=0;app?.CancelNetworkPlanetPreparation();
                if(returnToMenu&&app!=null)app.ReturnFromNetwork();clientWorld=null;if(headlessDefinition!=null)Destroy(headlessDefinition);headlessDefinition=null;
            }finally{closing=false;}
            if(failure!=null)throw new InvalidOperationException("Session cleanup failed",failure);
        }
        void OnApplicationFocus(bool focus){if(!focus){lookWasBlocked=true;pendingLook=Vector2.zero;pendingJump=pendingAssist=pendingGear=pendingLights=pendingLock=pendingOrbit=false;chat?.Mute();}}
        void OnApplicationQuit(){
            closing=true;chat?.Mute();
            try{if(authority!=null)JournalReleasedPlayers();}
            catch(Exception e){Debug.LogError("Could not journal player state at shutdown: "+e);}
            try{authority?.Dispose();}
            catch(Exception e){Debug.LogError("World checkpoint failed at shutdown; retaining journal: "+e);}
            DisposeVehicleSimulations();DisposeShipSimulations();_ = services?.Leave();
        }
        void OnDestroy(){if(Active==this)Active=null;}
    }
}



