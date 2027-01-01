#if UNITY_EDITOR || UNITY_SERVER
using System;
using System.IO;
using MassiveArmy.Industrial;
using MassiveArmy.Planetary;
using UnityEngine;
namespace MassiveArmy.Networking {
    internal static class SurvivalUniverseChecks {
        internal static void Run(Action<bool,string> check){
            int meshes=Resources.FindObjectsOfTypeAll<Mesh>().Length,materials=Resources.FindObjectsOfTypeAll<Material>().Length,cameras=Resources.FindObjectsOfTypeAll<Camera>().Length;
            SurvivalUniverse original=null,restored=null,client=null;IndustrialAuthority authority=null;
            const string path="TestResults/Multiplayer/universe-native.xml";
            try{
                foreach(string suffix in new[]{"",".journal",".bak"})if(File.Exists(path+suffix))File.Delete(path+suffix);
                original=SurvivalUniverse.Create("universe-test","region-test",73129,SurvivalNetworkSession.ServerDefinition(73129));
                check(original.Bodies.Length>1&&original.Definition(1)!=null&&original.State.regions.Count==original.Bodies.Length,"Headless universe definitions reserve stable identities and explicit region ownership for every generated body");
                check(original.Owns(1,"region-test")&&!original.Owns(1,"different-instance"),"Region ownership cannot be inferred from visibility or a client's requested instance");
                var world=new IndustrialWorld();authority=new IndustrialAuthority(world,path);authority.Save();authority.InitializeSurvivalUniverse(original.State);
                authority.Dispose();authority=null;world=IndustrialAuthority.Load(path);
                check(world.universe!=null&&world.universe.bodies.Count==original.Bodies.Length,"Universe initialization recovers through the existing flushed industrial journal before its next checkpoint");
                restored=SurvivalUniverse.Restore(world.universe,"universe-test",73129);original.Advance(1234.5);restored.Advance(1234.5);
                bool same=true;foreach(var body in original.Bodies){var copy=restored.Definition(body.bodyId);same&=copy!=null&&copy.terrainSeed==body.terrainSeed&&copy.radius==body.radius&&copy.displayName==body.displayName&&(copy.position.RelativeTo(body.position)).Magnitude<1e-6;}
                check(same,"Saved body definitions and prescribed celestial motion restore independently of rendering or visibility");
                client=SurvivalUniverse.FromManifest(original.Manifest("region-test"));client.Advance(1234.5);bool manifestMatches=true;foreach(var body in original.Bodies)manifestMatches&=client.Definition(body.bodyId)!=null&&client.Definition(body.bodyId).position.RelativeTo(body.position).Magnitude<.01;
                check(manifestMatches&&JsonUtility.ToJson(original.Manifest("region-test")).Length<16384,"Bounded discovery manifest reconstructs the same celestial frames on a client without render resources");
                SurvivalNetworkSession.RunSystemSurveyChecks(check,original,client);
                var updated=JsonUtility.ToJson(original.Definition(original.Bodies[1].bodyId));check(client.ApplyDefinition(updated).bodyId==original.Bodies[1].bodyId,"An authoritative region definition updates an existing stable client identity");
                const double sphereRadius=12000000;
                double edge=sphereRadius/Math.Tan(PlanetRtsCamera.VerticalFieldOfView*Math.PI/360)/PlanetSystemDefinition.DetailScreenFraction;
                double cutover=Math.Sqrt(sphereRadius*sphereRadius+edge*edge);
                check(PlanetSystemDefinition.MeetsScreenFraction(sphereRadius,cutover-1,PlanetRtsCamera.VerticalFieldOfView,PlanetSystemDefinition.DetailScreenFraction)
                    &&!PlanetSystemDefinition.MeetsScreenFraction(sphereRadius,cutover+1,PlanetRtsCamera.VerticalFieldOfView,PlanetSystemDefinition.DetailScreenFraction)
                    &&PlanetSystemDefinition.MeetsScreenFraction(sphereRadius,cutover+1,PlanetRtsCamera.VerticalFieldOfView,PlanetSystemDefinition.PreparationScreenFraction),
                    "Detailed terrain prepares before the projected planet covers a third of the viewport height");
                var p=new Double3(4,original.Definition(1).radius+10,5);var v=new Double3(1,2,3);var start=p;var velocity=v;int target=original.Bodies[1].bodyId;original.Reframe(1,target,ref p,ref v);original.Reframe(target,1,ref p,ref v);
                check((p-start).Magnitude<.01&&(v-velocity).Magnitude<1e-6,"Body reference changes conserve canonical position and velocity through a round trip");
                bool refused=false;try{SurvivalUniverse.Restore(world.universe,"wrong-world",73129);}catch(InvalidDataException){refused=true;}
                check(refused,"Universe restore rejects an incompatible persistent world identity");
                check(original.Surface(target)!=null&&original.Surface(target)==original.Surface(target)&&original.Surface(target)!=original.Surface(1),"Independent occupied planets share cached CPU terrain queries without sharing surfaces");
                var home=original.Definition(1);double envelope=home.radius+Math.Max(home.ReliefBound+6000,home.hasAtmosphere?home.atmosphereHeight:0);
                var above=new Double3(0,envelope+10000,0);var below=new Double3(0,home.radius+1000,0);
                check(original.SweepCelestials(1,above,below,0,out _)<1&&original.SweepCelestials(1,above,below,0,out _,true)==1,"Recall can descend through its own planet's atmosphere while ordinary warp retains the atmospheric stop boundary");
                CheckTerrainMigration(check,restored,path);
                CheckPlateUpgrade(check,restored,path);
                check(meshes==Resources.FindObjectsOfTypeAll<Mesh>().Length&&materials==Resources.FindObjectsOfTypeAll<Material>().Length&&cameras==Resources.FindObjectsOfTypeAll<Camera>().Length,"Universe scheduling, persistence and CPU surfaces allocate no render resources");
            }finally{authority?.Dispose();client?.Dispose();restored?.Dispose();original?.Dispose();}
        }

        static void CheckPlateUpgrade(Action<bool,string> check,SurvivalUniverse universe,string path){
            universe.SetTerrainGeneration(PlanetDefinition.BroadSummitTerrainVersion);
            var world=new IndustrialWorld{universe=universe.State,multiplayer=new SurvivalSessionState()};
            var actor=world.Register(1,new FramePose{body=1,y=universe.Definition(1).radius});
            world.buildStates.Add(new ConstructionStorageRecord{body=1,json="{}"});
            world.multiplayer.players.Add(new SurvivalPlayerRecord{actor=actor.id,spawn=actor.pose});
            string backup;
            using(var store=new IndustrialAuthority(world,path)){
                store.Save();
                backup=SurvivalTerrainRelief.UpgradeToPlates(store,universe);
                check(backup!=null&&SurvivalTerrainRelief.UpgradeToPlates(store,universe)==null,"Plate terrain upgrade commits only once");
            }
            try{
                var recovered=IndustrialAuthority.Load(path);
                using var client=SurvivalUniverse.FromManifest(universe.Manifest("region-test"));
                var position=new Double3(actor.pose.x,actor.pose.y,actor.pose.z);
                var home=universe.Surface(1);
                check(backup!=null&&IndustrialAuthority.Load(backup).buildStates.Count==1&&recovered.buildStates.Count==0&&recovered.Actor(1).inventory.Count("stone")==64&&
                      home.SampleHeight(position)>home.Definition.oceanHeight&&
                      Math.Abs(position.Magnitude-home.Definition.radius-home.SampleHeight(position)-.05)<.1,
                      "Plate upgrade backs up the base, keeps personal inventory and puts the player on dry terrain");
                foreach(var body in universe.Bodies)
                    check(client.Definition(body.bodyId).terrainGeneration==PlanetDefinition.PlateTerrainVersion,
                        "Client manifest carries plate terrain for body "+body.bodyId);
            }finally{if(backup!=null)File.Delete(backup);}
        }

        static void CheckTerrainMigration(Action<bool,string> check,SurvivalUniverse universe,string path){
            var world=new IndustrialWorld{universe=universe.State};
            var surface=universe.Surface(1);
            var ground=surface.GetSurfacePositionPrecise(new Vector3(1,.12f,1.3f),8);
            var pose=new FramePose{body=1,x=ground.x,y=ground.y,z=ground.z};
            var actor=world.Register(1,pose);
            var player=new SurvivalPlayerRecord{actor=actor.id,identity="relief-fixture",name="Fixture",spawn=pose};
            world.multiplayer=new SurvivalSessionState{worldId=world.universe.worldId,instanceId="region-test",worldSeed=world.universe.seed};
            world.multiplayer.players.Add(player);
            var ship=new SurvivalShipState{entity=80,owner=player.actor,pose=pose,
                physics=JsonUtility.ToJson(new PlanetShipSimulationSnapshot{pose=new SpacePose{position=ground},landed=true})};
            world.multiplayer.ships.Add(ship);
            player.attachedShip=ship.entity;
            player.interiorPose=new FramePose{body=1,frame=ship.entity,y=3};
            var orbital=new FramePose{body=1,y=universe.Definition(1).radius+100000};
            world.multiplayer.ships.Add(new SurvivalShipState{entity=81,pose=orbital,landed=false});
            var storage=new PlayerBuildStorage();
            var site=new PlayerBuildSite{id=100,owner=player.actor,anchor=ground};
            storage.playerBuildSites.Add(site);
            world.buildStates.Add(new ConstructionStorageRecord{body=1,json=JsonUtility.ToJson(storage)});
            world.mounts.Add(new IndustrialMount{site=site.id,pose=pose});
            world.droppedItems.Add(new DroppedInventory{id=99,pose=player.interiorPose,resolvedPose=pose});
            double altitude=ground.Magnitude-surface.Definition.radius-surface.SampleHeight(ground);
            float oldHeight=surface.Definition.terrainHeight;
            string backup=null;
            try{
                using(var store=new IndustrialAuthority(world,path)){store.Save();store.CommitConstruction(player.actor,1,world.buildStates[0].json,2);}
                world=IndustrialAuthority.Load(path);
                using var migrationUniverse=SurvivalUniverse.Restore(world.universe,world.universe.worldId,world.universe.seed);
                using(var store=new IndustrialAuthority(world,path)){
                    backup=SurvivalTerrainRelief.Migrate(store,migrationUniverse,6.6f);
                    check(backup!=null&&SurvivalTerrainRelief.Migrate(store,migrationUniverse,6.6f)==null,"Relief migration checkpoints exactly once for the configured target");
                }
                surface=migrationUniverse.Surface(1);
                var prior=IndustrialAuthority.Load(backup);
                var recovered=IndustrialAuthority.Load(path);
                var landed=recovered.multiplayer.ships[0];
                var moved=new Double3(landed.pose.x,landed.pose.y,landed.pose.z);
                var physics=JsonUtility.FromJson<PlanetShipSimulationSnapshot>(landed.physics);
                check(Math.Abs(moved.Magnitude-surface.Definition.radius-surface.SampleHeight(moved)-altitude)<.01&&(physics.pose.position-moved).Magnitude<1e-7&&recovered.multiplayer.ships[1].pose.Distance(orbital)==0,"Terrain relief preserves landed ship clearance, updates its physics and leaves a clear orbit alone");
                var movedSite=JsonUtility.FromJson<PlayerBuildStorage>(recovered.buildStates[0].json).playerBuildSites[0];
                var mount=recovered.mounts[0].pose;
                check(movedSite.owner==player.actor&&(movedSite.anchor-new Double3(mount.x,mount.y,mount.z)).Magnitude<1e-7&&recovered.droppedItems[0].pose.Distance(player.interiorPose)==0&&recovered.Actor(player.actor).pose.Distance(landed.pose)==0,"Terrain migration keeps bases, attachments and ship-local contents together");
                check(prior.multiplayer.ships[0].pose.Distance(pose)==0&&prior.Actor(player.actor).inventory.Count("stone")==62&&recovered.Actor(player.actor).inventory.Count("stone")==62,"Migration backup contains the old terrain poses and inventory recovered from the journal");
                using(var resumed=SurvivalUniverse.Restore(recovered.universe,world.universe.worldId,world.universe.seed))
                using(var client=SurvivalUniverse.FromManifest(resumed.Manifest("region-test"))){
                    bool matches=resumed.TerrainRelief==6.6f&&Math.Abs(resumed.Definition(1).terrainHeight-oldHeight*6.6f)<.01;
                    foreach(var body in resumed.Bodies){var remote=client.Definition(body.bodyId);matches&=remote.terrainHeight==body.terrainHeight&&remote.oceanHeight==body.oceanHeight;}
                    check(matches,"Migrated client manifest reconstructs the same terrain and sea level for every body");
                }
            }finally{if(backup!=null)File.Delete(backup);}
        }
    }

    public sealed partial class SurvivalNetworkSession
    {
        // Every way an owner can stop the autopilot, in each part of a course.
        static void CheckAutopilotCancel(SurvivalNetworkSession session, IndustrialWorld world, SurvivalPlayerRecord player, Peer peer,
            SurvivalShipState ship, ShipAssembly layout, Action<bool,string> check)
        {
            layout.Refit();
            var galaxy = session.universe.Galaxy;
            var target = galaxy.Nodes[galaxy.SystemNodes[1]];
            var table = PlanetSpacecraft.NavigationTablePosition(layout);
            var home = session.universe.Definition(1);
            var place = new Double3(0, home.radius * 40, 0);
            foreach (var phase in new[] { NavigationPhase.Departure, NavigationPhase.Warp, NavigationPhase.Approach, NavigationPhase.HoldingObservation })
                foreach (bool seated in new[] { false, true })
                {
                    ship.landed = ship.autoFlight = false;
                    ship.pilot = seated ? player.actor : 0;
                    player.controlledShip = seated ? ship.entity : 0;
                    ship.pose = new FramePose { body = 1, x = place.x, y = place.y, z = place.z };
                    var course = new ShipNavigationState { destination = target.stableId, origin = target.stableId, phase = phase, hybrid = true, observation = true,
                        radius = 5e7, estimate = 1000, warpDuration = 100, warpProgress = phase == NavigationPhase.Approach ? 1 : .2, departureRadius = place.Magnitude };
                    ship.physics = JsonUtility.ToJson(new PlanetShipSimulationSnapshot { navigation = course, warpCharge = 1, pose = new SpacePose { position = place, rotation = Quaternion.identity } });
                    peer.motion = new SurvivalMotion { actor = 1, epoch = 4, interior = !seated, ship = ship, pose = new FramePose { body = 1, frame = ship.entity, x = table.x + .6, y = table.y - .95, z = table.z - 1.4 } };
                    session.GetShipSimulation(ship, layout, session.surfaces[1].Definition);
                    string error = null;
                    if (seated)
                    {
                        var held = JsonUtility.FromJson<SurvivalInput>(JsonUtility.ToJson(new SurvivalInput { sequence = 1, epoch = 4, brake = true }));
                        var queue = new SurvivalInputQueue();
                        if (!queue.Enqueue(held, 1, 30, 4)) error = "input refused";
                        session.DriveServerShip(peer, queue.Next(false), 1 / 30f);
                    }
                    else error = session.ApplyNavigationAction(peer, new SurvivalAction { entity = ship.entity, kind = "navigation-cancel" });
                    var now = session.GetShipSimulation(ship, layout, session.surfaces[1].Definition).ship.Navigation;
                    check(error == null && now.phase == NavigationPhase.Cancelled && !ship.navigating,
                        $"Autopilot in {phase} can be cancelled {(seated ? "with the brake from the seat" : "at the table")}: {error ?? now.phase + " " + now.message}");
                }
            // Away from the table, and for someone who does not own the ship.
            ship.pilot = 0; player.controlledShip = 0;
            var walking = JsonUtility.FromJson<PlanetShipSimulationSnapshot>(ship.physics);
            walking.navigation = new ShipNavigationState { destination = target.stableId, origin = target.stableId, phase = NavigationPhase.Approach, hybrid = true, observation = true, radius = 5e7, estimate = 1000, warpProgress = 1 };
            ship.physics = JsonUtility.ToJson(walking);
            peer.motion = new SurvivalMotion { actor = 1, epoch = 4, interior = true, ship = ship, pose = new FramePose { body = 1, frame = ship.entity, x = table.x, y = table.y, z = table.z + 60 } };
            var stop = new SurvivalAction { entity = ship.entity, kind = "navigation-cancel" };
            var stranger = new Peer { record = world.multiplayer.players[1], motion = peer.motion };
            check(session.ApplyNavigationAction(stranger, stop) != null, "Only the owner can cancel the autopilot");
            check(session.ApplyNavigationAction(peer, new SurvivalAction { entity = ship.entity, kind = "navigation-system-scan" }) != null, "Everything but cancelling still needs the table");
            check(session.ApplyNavigationAction(peer, stop) == null && session.GetShipSimulation(ship, layout, session.surfaces[1].Definition).ship.Navigation.phase == NavigationPhase.Cancelled,
                "The owner can cancel the autopilot from anywhere aboard");
        }

        internal static void RunSystemSurveyChecks(Action<bool,string> check, SurvivalUniverse server, SurvivalUniverse client)
        {
            var host = new GameObject("System survey authority fixture");
            var session = host.AddComponent<SurvivalNetworkSession>();
            var world = new IndustrialWorld { multiplayer = new SurvivalSessionState { worldId = "survey-fixture" } };
            using var store = new IndustrialAuthority(world);
            session.authority = store;
            session.universe = server;
            session.Config = new SurvivalServerConfig { instanceId = "region-test" };
            var definition = server.Definition(1);
            session.surfaces.Add(1, new PlanetSurface(definition));
            var layout = ShipModules.Starter(1);
            world.ships.Add(layout);
            var table = PlanetSpacecraft.NavigationTablePosition(layout.modules.Find(module => module.definition == "cockpit"));
            var ship = new SurvivalShipState { entity = layout.id, owner = 1 };
            world.Register(1,new FramePose { body = 1 });
            world.Register(2,new FramePose { body = 1 });
            var player = new SurvivalPlayerRecord { actor = 1, identity = "survey-owner", attachedShip = ship.entity };
            var guest = new SurvivalPlayerRecord { actor = 2, identity = "survey-guest", attachedShip = ship.entity };
            world.multiplayer.players.AddRange(new[] { player, guest });
            world.multiplayer.ships.Add(ship);
            var motion = new SurvivalMotion { actor = 1, interior = true, pose = new FramePose { body = 1, frame = ship.entity, x = table.x, y = table.y, z = table.z } };
            var peer = new Peer { record = player, motion = motion };
            session.peers.Add(1, peer);
            var action = new SurvivalAction { entity = ship.entity, kind = "navigation-system-scan" };
            var galaxy = server.Galaxy;
            int remote = Array.Find(galaxy.PlanetNodes, node => galaxy.Nodes[node].system == 1);
            int other = Array.Find(galaxy.PlanetNodes, node => galaxy.Nodes[node].system == 2);
            var atRemoteStar = galaxy.Current[galaxy.SystemNodes[1]].position;
            double duration = galaxy.Settings.navigationScanSeconds;
            try
            {
                Place(default);
                check(session.ApplyNavigationAction(peer,action)!=null && player.navigationSurvey.Count==0,
                    "A system scan cannot start in interstellar space");
                Place(atRemoteStar);
                check(galaxy.LocalNavigationSystem(session.NavigationShipPosition(ship))==1 && ship.pose.body==1 &&
                    !PlanetNavigationSensors.Known(galaxy,remote,player.navigationSurvey),
                    "A ship anchored to the home planet can arrive in an uncharted remote system");
                check(session.ApplyNavigationAction(new Peer { record = guest, motion = motion },action)!=null &&
                    session.ApplyNavigationAction(peer,action)==null && session.ApplyNavigationAction(peer,action)!=null,
                    "Only the ship owner at its navigation table can start one scan at a time");
                session.StepNavigationScans();
                check(player.navigationSurvey.Count==0,"System scan results wait for the server's scan timer");
                Place(default);
                world.multiplayer.simulationSeconds = duration;
                session.StepNavigationScans();
                check(player.navigationSurvey.Count==0,"Leaving the system before the scan completes yields no discoveries");
                Place(atRemoteStar);
                check(session.ApplyNavigationAction(peer,action)==null,"An interrupted system scan can be retried");
                world.multiplayer.simulationSeconds += duration;
                session.StepNavigationScans();
                var restored = IndustrialAuthority.Restore(IndustrialAuthority.Snapshot(world));
                var record = restored.multiplayer.players[0];
                var received = JsonUtility.FromJson<SurvivalSnapshot>(JsonUtility.ToJson(new SurvivalSnapshot { vitals = record }));
                bool allLocalVisible = Array.TrueForAll(client.Galaxy.PlanetNodes, node => client.Galaxy.Nodes[node].system != 1 ||
                    PlanetNavigationSensors.Known(client.Galaxy,node,received.vitals.navigationSurvey));
                check(record.navigationSurvey.Count==1 && allLocalVisible &&
                    PlanetNavigationSensors.Known(client.Galaxy,client.Galaxy.PlanetNodes[0],received.vitals.navigationSurvey) &&
                    !PlanetNavigationSensors.Known(client.Galaxy,other,received.vitals.navigationSurvey) &&
                    !PlanetNavigationSensors.Known(galaxy,remote,guest.navigationSurvey) && session.ApplyNavigationAction(peer,action)!=null,
                    "One private survey entry persists through checkpoint and snapshot, charts every local planet, retains Home and leaves other systems uncharted");
            }
            finally
            {
                CheckAutopilotCancel(session, world, player, peer, ship, layout, check);
                session.DisposeShipSimulations();
                session.universe = null;
                session.authority = null;
                DestroyImmediate(host);
            }

            void Place(Double3 galaxyPosition)
            {
                var offset = galaxyPosition - galaxy.Current[galaxy.NodeFor(definition)].position;
                ship.pose = new FramePose { body = 1, x = offset.x, y = offset.y, z = offset.z };
                ship.physics = JsonUtility.ToJson(new PlanetShipSimulationSnapshot { pose = new SpacePose { position = offset, rotation = Quaternion.identity } });
            }
        }
    }
}
#endif
