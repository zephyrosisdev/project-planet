using System;
using System.Collections.Generic;
using MassiveArmy.Industrial;
using MassiveArmy.Planetary;
using UnityEngine;

namespace MassiveArmy.Networking {
    internal sealed class SurvivalTerrainRelief {
        readonly SurvivalUniverse universe;
        readonly double ratio;
        readonly int previousTerrainGeneration;
        readonly Dictionary<int,SurvivalSettlementTerrain> legacyTerrain;
        readonly Dictionary<long,Double3> siteOffsets=new Dictionary<long,Double3>();
        readonly Dictionary<long,Double3> moduleOffsets=new Dictionary<long,Double3>();
        readonly Dictionary<long,Double3> shipOffsets=new Dictionary<long,Double3>();
        readonly Dictionary<long,Double3> vehicleOffsets=new Dictionary<long,Double3>();
        readonly Dictionary<(long camp,int pad),Double3> padOffsets=new Dictionary<(long,int),Double3>();

        SurvivalTerrainRelief(SurvivalUniverse universe,float target){
            this.universe=universe;
#if UNITY_EDITOR || UNITY_SERVER
            ratio=target/(double)universe.TerrainRelief;
#else
            ratio=1;
#endif
        }
        SurvivalTerrainRelief(SurvivalUniverse universe){
            this.universe=universe;ratio=1;
            previousTerrainGeneration=universe.TerrainGeneration;
            legacyTerrain=new Dictionary<int,SurvivalSettlementTerrain>();
        }

#if UNITY_EDITOR || UNITY_SERVER
        internal static string Migrate(IndustrialAuthority authority,SurvivalUniverse universe,float target){
            if(target==0||target==universe.TerrainRelief)return null;
            if(!SurvivalServerConfig.ValidTerrainRelief(target))throw new ArgumentOutOfRangeException(nameof(target));
            var migration=new SurvivalTerrainRelief(universe,target);
            string backup=authority.BackUpBeforeTerrainMigration();
            migration.Relocate(authority.World);
            universe.SetTerrainRelief(target);
            authority.Save();
            return backup;
        }
#endif
        internal static string UpgradeToPlates(IndustrialAuthority authority,SurvivalUniverse universe)
        {
            if(universe.TerrainGeneration==PlanetDefinition.PlateTerrainVersion)return null;
            var migration=new SurvivalTerrainRelief(universe);
            var world=authority.World;
            string backup=authority.BackUpBeforeTerrainMigration(plateUpgrade:true);
            universe.SetTerrainGeneration(PlanetDefinition.PlateTerrainVersion);
            FramePose spawn=default;
            if(world.multiplayer?.players.Count>0){
                var home=universe.Surface(universe.State.homeBody);
                var spawnDirection=PlanetStartingRegion.Select(home.Definition,new Vector3(1,.12f,1.3f));
                var spawnPosition=home.GetSurfacePositionPrecise(spawnDirection,.05);
                spawn=new FramePose{body=home.Definition.bodyId,x=spawnPosition.x,y=spawnPosition.y,z=spawnPosition.z};
            }

            world.buildStates.Clear();
            world.mounts.Clear();
            world.haulObstacles.Clear();
            world.constructionSources.Clear();
            world.piles.RemoveAll(pile=>pile.pose.frame==0);
            world.camps.Clear();
            world.respawnPoints.RemoveAll(point=>point.pose.frame==0);
            world.natureNodes.Clear();
            world.natureChunks.Clear();
            world.deposits.Clear();
            world.navigationCheckpoint=null;
            world.machines.RemoveAll(machine=>machine.pose.frame==0&&!machine.Definition.Vehicle);
            var shipMachines=new HashSet<long>();
            foreach(var machine in world.machines){
                if(machine.pose.frame!=0){shipMachines.Add(machine.id);continue;}
                machine.haul=null;
                machine.attachmentSite=machine.attachmentModule=0;
                machine.attachmentSocket=-1;
                machine.waterIntake=machine.waterTarget=machine.powerSource=0;
                machine.powerRoute=machine.waterRoute=null;
            }
            world.belts.RemoveAll(belt=>!shipMachines.Contains(belt.source)||!shipMachines.Contains(belt.target));
            if(world.multiplayer!=null)
                foreach(var ship in world.multiplayer.ships){
                    ship.landingCamp=0;ship.landingPad=-1;
                }
            migration.Relocate(world);
            if(world.multiplayer!=null)
                foreach(var player in world.multiplayer.players){
                    player.spawn=spawn;
                    var actor=world.Actor(player.actor);
                    if(actor==null||player.eva||player.attachedShip!=0)continue;
                    actor.pose=spawn;
                    player.controlledEntity=player.pendingVehicleExit=0;
                    player.verticalSpeed=player.walkVelocityX=player.walkVelocityZ=0;
                }
            world.universe=universe.State;
#if UNITY_EDITOR || UNITY_SERVER
            if(world.multiplayer!=null)world.multiplayer.contentVersion=SurvivalNetworkSession.ServerSaveContent;
#endif
            authority.Save();
            Debug.Log("Regenerated planet terrain and reset surface bases. Previous save: "+backup);
            return backup;
        }

        static Double3 Position(FramePose pose)=>new Double3(pose.x,pose.y,pose.z);
        static FramePose Move(FramePose pose,Double3 offset){
            if(pose.frame!=0||pose.body<=0)return pose;
            pose.x+=offset.x;pose.y+=offset.y;pose.z+=offset.z;
            return pose;
        }
        Double3 GroundOffset(int body,Double3 position,double? clearance=null){
            double radius=position.Magnitude;
            if(body<=0||radius<1)return default;
            var surface=universe.Surface(body);
            if(surface==null)throw new InvalidOperationException("Cannot migrate terrain for unknown body "+body);
            double height=surface.SampleHeight(position),delta=height*(ratio-1),target=height+delta;
            if(legacyTerrain!=null){
                if(!legacyTerrain.TryGetValue(body,out var legacy)){
                    var definition=UnityEngine.Object.Instantiate(surface.Definition);
                    definition.terrainGeneration=previousTerrainGeneration;
                    legacy=SurvivalSettlementTerrain.Capture(definition);
                    legacyTerrain.Add(body,legacy);
                    ArmyLifetime.Destroy(definition);
                }
                delta=height-legacy.BaseHeight(PlanetPrecisionPolicy.Direction(position));
                if(clearance.HasValue)target=Math.Max(height,surface.Definition.oceanHeight);
            }
            if(clearance.HasValue)delta=Math.Max(0,surface.Definition.radius+target+clearance.Value-radius);
            return position*(delta/radius);
        }
        Double3 GroundOffset(FramePose pose,double? clearance=null)=>pose.frame==0?GroundOffset(pose.body,Position(pose),clearance):default;
        FramePose Ground(FramePose pose)=>Move(pose,GroundOffset(pose));
        void GroundRoute(List<FramePose> route){
            if(route==null)return;
            for(int i=0;i<route.Count;i++)route[i]=Ground(route[i]);
        }

        void Relocate(IndustrialWorld world){
            foreach(var camp in world.camps){
                camp.pose=Ground(camp.pose);
                foreach(var pad in camp.pads){
                    var offset=GroundOffset(pad.pose);
                    padOffsets.Add((camp.id,pad.index),offset);
                    pad.pose=Move(pad.pose,offset);
                }
                foreach(var shop in camp.shops)shop.pose=Ground(shop.pose);
            }
            if(world.multiplayer!=null){
                foreach(var ship in world.multiplayer.ships)RelocateShip(ship);
                foreach(var vehicle in world.multiplayer.vehicles){
                    var offset=GroundOffset(vehicle.pose,vehicle.grounded?(double?)null:1);
                    vehicle.pose=Move(vehicle.pose,offset);
                    vehicleOffsets.Add(vehicle.entity,offset);
                }
                foreach(var player in world.multiplayer.players){
                    player.spawn=Ground(player.spawn);
                    var actor=world.Actor(player.actor);
                    if(actor==null)continue;
                    var offset=shipOffsets.TryGetValue(player.attachedShip,out var ship)?ship:
                        vehicleOffsets.TryGetValue(player.controlledEntity,out var vehicle)?vehicle:
                        GroundOffset(actor.pose,player.eva?(double?)2:null);
                    actor.pose=Move(actor.pose,offset);
                }
            }
            foreach(var record in world.buildStates)RelocateBuildings(record);
            foreach(var mount in world.mounts)mount.pose=siteOffsets.TryGetValue(mount.site,out var anchor)?Move(mount.pose,anchor):Ground(mount.pose);
            foreach(var obstacle in world.haulObstacles)obstacle.pose=moduleOffsets.TryGetValue(obstacle.module,out var bounds)?Move(obstacle.pose,bounds):Ground(obstacle.pose);
            foreach(var source in world.constructionSources)source.pose=moduleOffsets.TryGetValue(source.module,out var emitter)?Move(source.pose,emitter):Ground(source.pose);
            foreach(var machine in world.machines){
                var offset=vehicleOffsets.TryGetValue(machine.id,out var vehicle)?vehicle:
                    siteOffsets.TryGetValue(machine.attachmentSite,out var site)?site:GroundOffset(machine.pose);
                machine.pose=Move(machine.pose,offset);
                if(machine.customConveyorPorts){
                    machine.conveyorInput=Move(machine.conveyorInput,offset);
                    machine.conveyorOutput=Move(machine.conveyorOutput,offset);
                }
                GroundRoute(machine.powerRoute);
                GroundRoute(machine.waterRoute);
                GroundRoute(machine.haul?.route);
            }
            foreach(var belt in world.belts){GroundRoute(belt.route);belt.path=null;}
            foreach(var pile in world.piles)pile.pose=Ground(pile.pose);
            foreach(var deposit in world.deposits)deposit.pose=Ground(deposit.pose);
            foreach(var point in world.respawnPoints)point.pose=Ground(point.pose);
            foreach(var drop in world.droppedItems){
                drop.pose=Ground(drop.pose);
                drop.resolvedPose=drop.pose.frame!=0&&shipOffsets.TryGetValue(drop.pose.frame,out var parent)
                    ?Move(drop.resolvedPose,parent):Ground(drop.resolvedPose);
            }
            foreach(var node in world.natureNodes){node.pose=Ground(node.pose);node.home=Ground(node.home);}
            foreach(var bay in world.droidBays)foreach(var droid in bay.droids)droid.pose=Ground(droid.pose);
        }

        void RelocateShip(SurvivalShipState ship){
            if(ship.dockedStation!=0){if(legacyTerrain!=null)shipOffsets.Add(ship.entity,default);return;}
            bool lift=false;
            if(legacyTerrain!=null&&ship.landed&&ship.pose.frame==0){
                var surface=universe.Surface(ship.pose.body);
                var direction=PlanetPrecisionPolicy.Direction(Position(ship.pose));
                lift=surface.SampleHeight(direction)<surface.Definition.oceanHeight+4||
                    Vector3.Dot(direction,surface.SampleNormal(direction))<.98f;
                if(lift)ship.landed=false;
            }
            var offset=ship.landed&&padOffsets.TryGetValue((ship.landingCamp,ship.landingPad),out var pad)?pad:
                GroundOffset(ship.pose,ship.landed?(double?)null:Math.Max(15,ship.collisionRadius));
            shipOffsets.Add(ship.entity,offset);
            ship.pose=Move(ship.pose,offset);
            if(string.IsNullOrEmpty(ship.physics))return;
            var physics=JsonUtility.FromJson<PlanetShipSimulationSnapshot>(ship.physics);
            physics.pose.position+=offset;
            if(lift){physics.landed=false;physics.heldClearance=Math.Max(15,ship.collisionRadius);}
            // An old landing or takeoff curve may now intersect the ground.
            ship.autoFlight=physics.autoFlight=false;
            if(physics.recallActive){
                physics.recallDestination+=GroundOffset(ship.pose.body,physics.recallDestination);
                var definition=universe.Definition(ship.pose.body);
                double safeRadius=definition.radius+Math.Max(definition.ReliefBound,definition.oceanHeight)*ratio+1000;
                physics.recallCruiseRadius=Math.Max(physics.pose.position.Magnitude,Math.Max(safeRadius,physics.recallDestination.Magnitude+1000));
                physics.recallStage=0;
                physics.recallSpeed=0;
                ship.autoFlight=physics.autoFlight=true;
            }
            ship.physics=JsonUtility.ToJson(physics);
        }

        static readonly PlayerModuleProfile[] Profiles=PlayerBuildingProfiles.Create(true);
        void RelocateBuildings(ConstructionStorageRecord record){
            var storage=JsonUtility.FromJson<PlayerBuildStorage>(record.json);
            foreach(var site in storage.playerBuildSites){
                var offset=GroundOffset(record.body,site.anchor);
                double radius=site.anchor.Magnitude;
                if(radius<1)throw new InvalidOperationException("Invalid anchor for saved construction site "+site.id);
                var up=site.anchor*(1/radius);
                double lift=Dot(up,offset);
                // Keep linked modules rigid, using the largest rise under their existing supports.
                foreach(var module in site.modules){
                    var profile=Profiles[(int)module.kind];
                    if(!profile.Foundation&&(module.parent!=0||!profile.Room))continue;
                    var turn=Quaternion.Euler(0,module.yaw,0);
                    for(int z=-1;z<=1;z++)for(int x=-1;x<=1;x++){
                        var local=module.position+turn*new Vector3(x*profile.bounds.extents.x,0,z*profile.bounds.extents.z);
                        var point=site.anchor+Double3.Rotate(site.rotation,new Double3(local));
                        lift=Math.Max(lift,Dot(up,GroundOffset(record.body,point)));
                    }
                }
                offset=up*lift;
                site.anchor+=offset;
                siteOffsets.Add(site.id,offset);
                foreach(var module in site.modules)moduleOffsets.Add(module.id,offset);
            }
            if(storage.settlementClaims!=null)
                foreach(var claim in storage.settlementClaims)
                    claim.anchor+=siteOffsets.TryGetValue(claim.site,out var offset)?offset:GroundOffset(record.body,claim.anchor);
            record.json=JsonUtility.ToJson(storage);
        }

        static double Dot(Double3 a,Double3 b)=>a.x*b.x+a.y*b.y+a.z*b.z;
    }
}
