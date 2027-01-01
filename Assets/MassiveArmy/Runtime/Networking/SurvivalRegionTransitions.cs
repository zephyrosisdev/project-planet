using System;
using System.IO;
using MassiveArmy.Industrial;
using MassiveArmy.Planetary;
using UnityEngine;
namespace MassiveArmy.Networking {
    public sealed partial class SurvivalNetworkSession {
        PlanetDefinition pendingNetworkPlanet;int reportedReady;
        double nextNetworkPreparation;
        void PublishRegion(ulong client,Peer peer,int body){
            if(peer.regionBody==body)return;
            if(manager!=null)Send(RegionMessage,client,new SurvivalRegion{definition=JsonUtility.ToJson(surfaces[body].Definition),simulationSeconds=authority.World.multiplayer.simulationSeconds});
            peer.regionBody=body;peer.readyBody=0;peer.delivery=new SurvivalInterestDelivery();peer.visible.Clear();peer.nextProxyTick.Clear();peer.privateSignature=null;
            if(peer.large!=null){peer.cancelTransfer=peer.large.sender.Id;peer.large=null;}
        }
        void ChangeClientRegion(SurvivalRegion region){
            if(welcome==null||region?.version!=1||!SurvivalServerConfig.Finite(region.simulationSeconds)||region.simulationSeconds<0)throw new InvalidDataException("Invalid region transition");
            var definition=universe.ApplyDefinition(region.definition);universe.Advance(region.simulationSeconds);welcome.definition=region.definition;
            CaptureClientNavigation(definition.bodyId);
            visible.Clear();ClearEntityViews(preserveNavigationTable:true);DisposeVehicleSimulations();DisposeShipSimulations();ClearLargeSnapshots();unacknowledged.Clear();predictionHistory.Clear();predicted=null;clientAccumulator=0;lastClientStepAt=0;
            if(HeadlessProbeClient){if(headlessDefinition!=null)Destroy(headlessDefinition);headlessDefinition=Instantiate(definition);}
            else{pendingNetworkPlanet=definition;app.PrepareNetworkPlanet(definition,universe.Settings.RuntimeSizeMultiplier,this);}
        }
        void UpdateNetworkPlanetPreparation(){
            if(app==null||universe?.Galaxy==null)return;
            int ready=app.ReadyNetworkPlanet;
            if(ready!=reportedReady&&pendingNetworkPlanet==null&&latest?.motion?.ship!=null){reportedReady=ready;if(ready!=0)Submit(new SurvivalAction{kind="region-ready",entity=ready});}
            if(pendingNetworkPlanet!=null){
                if(!app.HasPreparedNetworkPlanet){var definition=pendingNetworkPlanet;pendingNetworkPlanet=null;app.StartNetworkSurvival(JsonUtility.ToJson(definition),this);}
                else if(latest?.motion?.pose.body==pendingNetworkPlanet.bodyId&&app.ActivatePreparedNetworkPlanet(pendingNetworkPlanet.bodyId,this)){
                    pendingNetworkPlanet=null;ResetPresentation();
                }
                return;
            }
            if(clientWorld==null||!clientWorld.Ready||latest?.motion?.ship==null||Time.unscaledTimeAsDouble<nextNetworkPreparation)return;
            nextNetworkPreparation=Time.unscaledTimeAsDouble+.5;
            var ship=latest.motion.ship;
            var current=universe.Definition(ship.pose.body);
            if(current==null)return;
            var navigation=ship.navigating?PresentationPhysics(ship).navigation:default;
            var galaxy=universe.Galaxy;
            var beyond=string.IsNullOrEmpty(ship.physics)?null:FarSide(ship,PresentationPhysics(ship),current);
            if(beyond!=null){app.PrepareNetworkPlanet(beyond,universe.Settings.RuntimeSizeMultiplier,this);return;}
            if(navigation.Active&&navigation.phase<=NavigationPhase.Warp){
                int node=Array.FindIndex(galaxy.Nodes,body=>body.stableId==navigation.destination);
                if(node>=0&&galaxy.Nodes[node].planet>=0){
                    var destination=universe.Bodies[galaxy.Nodes[node].planet];
                    if(destination.bodyId!=current.bodyId&&universe.Owns(destination.bodyId,Config.instanceId))
                        app.PrepareNetworkPlanet(destination,universe.Settings.RuntimeSizeMultiplier,this);
                }
                return;
            }
            var observer=current.position.Add(SurvivalVehicleSimulation.Position(ship.pose));
            PlanetDefinition nearest=null;
            double closest=observer.RelativeTo(current.position).Magnitude-current.radius;
            foreach(var body in universe.Bodies){
                if(body.bodyId==current.bodyId||!universe.Owns(body.bodyId,Config.instanceId))continue;
                double distance=observer.RelativeTo(body.position).Magnitude;
                double altitude=distance-body.radius;
                if(altitude>=closest||!PlanetSystemDefinition.MeetsScreenFraction(body.radius,distance,PlanetRtsCamera.VerticalFieldOfView,PlanetSystemDefinition.PreparationScreenFraction))continue;
                nearest=body;closest=altitude;
            }
            if(nearest!=null)app.PrepareNetworkPlanet(nearest,universe.Settings.RuntimeSizeMultiplier,this);
        }
        static void ReframeRoute(System.Collections.Generic.List<FramePose> route,int body){if(route==null)return;for(int i=0;i<route.Count;i++){var pose=route[i];pose.body=body;route[i]=pose;}}
        void TransitionShipRegion(SurvivalShipState ship){
            if(universe==null||ship.landed||ship.autoFlight)return;
            if(ship.navigating&&GetNavigationForRegion(ship).phase<=NavigationPhase.Warp)return;
            int target=universe.ClosestRegion(ship.pose.body,SurvivalVehicleSimulation.Position(ship.pose));
            if(target==ship.pose.body||!universe.Owns(target,Config.instanceId)||!surfaces.ContainsKey(target)||HoldRegion(ship,target))return;
            int previous=ship.pose.body;var physics=JsonUtility.FromJson<PlanetShipSimulationSnapshot>(ship.physics);
            // Warp runs on in the frame it began in. Changing region would cut it and rebuild the scene in mid flight.
            if(physics.cruiseActive||physics.navigation.Active&&physics.navigation.phase<=NavigationPhase.Warp)return;
            var position=physics.pose.position;var velocity=physics.pose.linearVelocity;
            universe.Reframe(previous,target,ref position,ref velocity);physics.pose.position=position;physics.pose.linearVelocity=velocity;physics.autoFlight=physics.cruiseActive=false;physics.cruiseInhibited=true;
            PlaceShip(ship,target,physics);
        }
        /// <summary>Puts a ship on a region with everything and everyone it carries.</summary>
        void PlaceShip(SurvivalShipState ship,int target,PlanetShipSimulationSnapshot physics){
            var position=physics.pose.position;var velocity=physics.pose.linearVelocity;
            ship.pose=new FramePose{body=target,x=position.x,y=position.y,z=position.z,yaw=ship.pose.yaw};ship.velocityX=velocity.x;ship.velocityY=velocity.y;ship.velocityZ=velocity.z;ship.physics=JsonUtility.ToJson(physics);
            foreach(var player in authority.World.multiplayer.players)if(player.attachedShip==ship.entity)player.interiorPose.body=target;
            foreach(var peer in peers.Values)if(peer.record.attachedShip==ship.entity){peer.motion.pose.body=target;peer.motion.ship=ship;peer.motion.epoch++;peer.input.Clear();peer.actions.Clear();}
            foreach(var machine in authority.World.machines)if(machine.pose.frame==ship.entity){var pose=machine.pose;pose.body=target;machine.pose=pose;ReframeRoute(machine.powerRoute,target);ReframeRoute(machine.waterRoute,target);}
            foreach(var belt in authority.World.belts)if(authority.World.Machine(belt.source)?.pose.frame==ship.entity){ReframeRoute(belt.route,target);belt.path=null;}authority.World.connectionRevision++;
            foreach(var vehicle in authority.World.multiplayer.vehicles)if(vehicle.pose.frame==ship.entity){var pose=vehicle.pose;pose.body=target;vehicle.pose=pose;}
            foreach(var point in authority.World.respawnPoints)if(point.pose.frame==ship.entity){var pose=point.pose;pose.body=target;point.pose=pose;}
            foreach(var drop in authority.World.droppedItems)if(drop.pose.frame==ship.entity){var pose=drop.pose;pose.body=target;drop.pose=pose;}
        }
        ShipNavigationState GetNavigationForRegion(SurvivalShipState ship){
            if(shipSimulations.TryGetValue(ship.entity,out var simulation)&&simulation.restored==ship.physics)return simulation.ship.Navigation;
            return JsonUtility.FromJson<PlanetShipSimulationSnapshot>(ship.physics).navigation;
        }
    }
}
