using System.Collections.Generic;
using MassiveArmy.Industrial;
using MassiveArmy.Planetary;
using UnityEngine;
using UnityEngine.Rendering;

namespace MassiveArmy.Networking {
    public sealed partial class SurvivalNetworkSession {
        readonly Dictionary<long,PlanetSpacecraft> craftViews=new Dictionary<long,PlanetSpacecraft>();
        readonly Dictionary<long,GameObject> entityViews=new Dictionary<long,GameObject>();
        readonly Dictionary<long,Double3> entityPositions=new Dictionary<long,Double3>();
        Material playerMaterial,machineMaterial,depositMaterial,shipMaterial;Mesh proxyCube;
        readonly Dictionary<string,Mesh> combinedShips=new Dictionary<string,Mesh>();
        readonly Dictionary<long,int> renderedShipDoors=new Dictionary<long,int>();
        readonly Dictionary<long,ShipAssembly> renderedShipLayouts=new Dictionary<long,ShipAssembly>();
        readonly Dictionary<long,(string json,PlanetShipSimulationSnapshot snapshot)> visualShipPhysics=new Dictionary<long,(string,PlanetShipSimulationSnapshot)>();
        PlanetShipSimulationSnapshot PresentationPhysics(SurvivalShipState ship){
            if(!string.IsNullOrEmpty(ship.physics)){
                if(!ClientBaseline&&visualShipPhysics.TryGetValue(ship.entity,out var cached)&&cached.json==ship.physics)return cached.snapshot;
                var parsed=JsonUtility.FromJson<PlanetShipSimulationSnapshot>(ship.physics);visualShipPhysics[ship.entity]=(ship.physics,parsed);return parsed;
            }
            if(!visualShipPhysics.TryGetValue(ship.entity,out var entry)||entry.json!=null)entry=(null,new PlanetShipSimulationSnapshot());
            var value=entry.snapshot;value.landed=ship.landed;value.gear=true;value.autoFlight=ship.autoFlight;value.pose.linearVelocity=new Double3(ship.velocityX,ship.velocityY,ship.velocityZ);visualShipPhysics[ship.entity]=entry;return value;
        }
        int shipMeshesBuiltThisFrame;
        Material gridShipMaterial;
        Material GridShipMaterial(){
            if(gridShipMaterial==null){var shader=Resources.Load<Shader>("MassiveArmy/ShipArt/ShipHull");if(shader!=null){gridShipMaterial=new Material(shader){name="Distant grid ship"};PlanetSpacecraft.PaintGridHull(gridShipMaterial);}}
            return gridShipMaterial;
        }
        // The kit's distant level, combined into one draw.
        Mesh GridShipMesh(ShipAssembly layout){
            string key="grid:"+layout.id+":"+layout.revision;if(combinedShips.TryGetValue(key,out var mesh))return mesh;
            if(shipMeshesBuiltThisFrame>=1)return null;shipMeshesBuiltThisFrame++;
            var parts=ShipGridMesh.Build(layout.Deck.grid,1).solid;var combine=new CombineInstance[parts.Count];
            for(int i=0;i<parts.Count;i++)combine[i]=new CombineInstance{mesh=parts[i],transform=Matrix4x4.Translate(new Vector3(0,(float)ShipDeck.OriginY,0))};
            mesh=new Mesh{name="Replicated grid ship",indexFormat=UnityEngine.Rendering.IndexFormat.UInt32};mesh.CombineMeshes(combine,true,true);
            foreach(var part in parts)ArmyLifetime.Destroy(part);combinedShips.Add(key,mesh);return mesh;
        }
        Mesh ShipMesh(ShipAssembly layout,SurvivalShipState state){
            if(layout.Grid)return GridShipMesh(layout);
            var key=new System.Text.StringBuilder();foreach(var module in layout.modules){key.Append(module.definition).Append(':').Append(module.pose.x.ToString("R",System.Globalization.CultureInfo.InvariantCulture)).Append(',').Append(module.pose.y.ToString("R",System.Globalization.CultureInfo.InvariantCulture)).Append(',').Append(module.pose.z.ToString("R",System.Globalization.CultureInfo.InvariantCulture)).Append(',').Append(module.pose.yaw.ToString("R",System.Globalization.CultureInfo.InvariantCulture)).Append(';');}
            key.Append(state?.DoorMask??0);string fingerprint=key.ToString();if(combinedShips.TryGetValue(fingerprint,out var mesh))return mesh;
            if(shipMeshesBuiltThisFrame>=1)return null;shipMeshesBuiltThisFrame++;
            var geometry=new ModularGeometry();foreach(var module in layout.modules){var asset=ShipPrototypeLibrary.Find(module.definition);if(asset!=null)geometry.AppendMesh(asset.Mesh("Shared network ship "+module.definition),new Vector3((float)module.pose.x,(float)module.pose.y,(float)module.pose.z),Quaternion.Euler(0,module.pose.yaw,0));}
            if(state!=null){var interior=Interior(state,layout);foreach(var fitting in interior.fittings)if(fitting.visible)geometry.Box(fitting.centre,fitting.size,new Color(.25f,.33f,.4f),fitting.rotation);}
            mesh=geometry.Build("Shared replicated ship layout");combinedShips.Add(fingerprint,mesh);return mesh;
        }
        void RenderEntities(){
            if(clientWorld==null||!clientWorld.Ready)return;
            if(playerMaterial==null){var shader=Shader.Find("HDRP/Lit");playerMaterial=new Material(shader);playerMaterial.SetColor("_BaseColor",Color.cyan);machineMaterial=new Material(shader);machineMaterial.SetColor("_BaseColor",new Color(.35f,.4f,.45f));depositMaterial=new Material(shader);depositMaterial.SetColor("_BaseColor",new Color(.7f,.4f,.15f));}
            PresentCamps();PresentNature();var previousNavigationCraft=clientNavigationCraft;shipMeshesBuiltThisFrame=0;PrepareShipPoses();if(predicted?.ship==null)clientWorld.SetNetworkCraft(null,false);clientNavigationCraft=null;clientNavigationShip=0;
            foreach(var pair in visible){var entity=pair.Value;if(entity.kind=="machine"&&clientMachines.TryGetValue(pair.Key/8,out var virtualMachine)&&virtualMachine.integratedLogistics)continue;if(entity.pose.body!=clientWorld.definition.bodyId||(entity.kind=="ship-layout"||entity.kind=="factory-link"||entity.kind=="building"||entity.kind=="settlement-claim"||entity.kind=="camp"||entity.kind=="nature"))continue;
                if(entity.kind=="ship"&&clientShipAssemblies.TryGetValue(pair.Key/8,out var fullLayout)&&clientShips.TryGetValue(pair.Key/8,out var fullState)){
                    if(!craftViews.TryGetValue(pair.Key,out var craft)){craft=clientWorld.CreateNetworkCraft();craftViews.Add(pair.Key,craft);}
                    var state=predicted?.ship?.entity==fullState.entity?predicted.ship:fullState;
                    bool pilot=predicted?.ship?.entity==state.entity&&latest.vitals.controlledShip==state.entity;
                    if(predicted?.ship?.entity==state.entity)clientWorld.SetNetworkCraft(craft,pilot);
                    var pose=presentedShips[state.entity];
                    var physics=PresentationPhysics(state);
                    craft.PresentationLag=predicted?.ship?.entity==state.entity?(float)presentationLag:0;
                    craft.PresentNetwork(fullLayout,physics,state.DoorMask|(state.lightsOn?PlanetSpacecraft.LightsBit:0),pilot,pose.point,pose.rotation);
                    if(predicted?.ship?.entity==state.entity&&state.owner==ActorId&&networkToolkit?.Root!=null){
                        AttachClientNavigation(craft,state.entity);
                        if(!pilot&&predicted.interior){clientNavigationCraft=craft;clientNavigationShip=state.entity;}
                    }
                    if(pilot&&!ClientMenuOpen&&!ChatInputCaptured&&Application.isFocused)craft.NetworkNavigationInput();
                    if(entityViews.Remove(pair.Key,out var obsolete))Destroy(obsolete);
                    continue;
                }
                if(entity.kind=="ship")continue; // Await its bounded layout snapshot; never substitute a solid boarding box.
                if(!entityViews.TryGetValue(pair.Key,out var go)){
                    if(entity.kind=="droid"){go=SurvivalDroidArt.Create(clientWorld.transform);entityViews.Add(pair.Key,go);}
                    else {
                    go=GameObject.CreatePrimitive(entity.kind=="player"?PrimitiveType.Capsule:PrimitiveType.Cube);go.name="Remote "+entity.kind+" "+pair.Key;go.transform.SetParent(clientWorld.transform);Destroy(go.GetComponent<Collider>());
                    var filter=go.GetComponent<MeshFilter>();if(entity.kind!="player"&&proxyCube==null)proxyCube=filter.sharedMesh;
                    go.GetComponent<Renderer>().sharedMaterial=entity.kind=="player"?playerMaterial:entity.kind=="deposit"?depositMaterial:machineMaterial;
                    go.transform.localScale=entity.kind=="player"?new Vector3(.7f,.9f,.7f):entity.kind=="deposit"?new Vector3(1,.3f,1):entity.kind=="respawn-point"?new Vector3(1.5f,.4f,2.5f):entity.kind=="loot"?Vector3.one*.8f:new Vector3(2,2.5f,2);entityViews.Add(pair.Key,go);}
                }
                var target=new Double3(entity.pose.x,entity.pose.y,entity.pose.z);Quaternion? craftRotation=null;Vector3? playerUp=null;bool parented=false;
                if(entity.kind=="player"&&ParentPlayerPose(pair.Key,out var crew,out var crewUp,out var crewRotation)){target=crew;playerUp=crewUp;craftRotation=crewRotation;parented=true;}
                if(entity.kind=="droid"&&!string.IsNullOrEmpty(entity.data)){
                    var local=JsonUtility.FromJson<FramePose>(entity.data);
                    if(presentedShips.TryGetValue(local.frame,out var dock)){
                        target=dock.point+Double3.Rotate(dock.rotation,SurvivalDroidFlight.Point(local));
                        craftRotation=dock.rotation;parented=true;
                    }
                }
                if(entity.kind=="ship"||entity.kind=="ship-proxy"){
                    var state=predicted?.ship?.entity==pair.Key/8?predicted.ship:clientShips.GetValueOrDefault(pair.Key/8);
                    if(state!=null&&presentedShips.TryGetValue(pair.Key/8,out var presented)){target=presented.point;craftRotation=presented.rotation;parented=true;}
                    if(entity.kind=="ship"&&clientShipAssemblies.TryGetValue(pair.Key/8,out var layout)){
                        if(!renderedShipLayouts.TryGetValue(pair.Key,out var drawn)||!object.ReferenceEquals(drawn,layout)||!renderedShipDoors.TryGetValue(pair.Key,out int doors)||doors!=(state?.DoorMask??0)){
                            var mesh=ShipMesh(layout,state);if(mesh!=null){go.GetComponent<MeshFilter>().sharedMesh=mesh;go.transform.localScale=Vector3.one;
                                if(shipMaterial==null){shipMaterial=ColonyPrototypeLibrary.Material("Network ship modules");shipMaterial.SetFloat("_OpaqueVertexAlpha",1);}
                                var renderer=go.GetComponent<Renderer>();
                                renderer.sharedMaterial=layout.Grid?GridShipMaterial():shipMaterial;renderer.receiveShadows=true;
                                renderedShipLayouts[pair.Key]=layout;renderedShipDoors[pair.Key]=(state?.DoorMask??0);}
                        }
                    }else{go.GetComponent<MeshFilter>().sharedMesh=proxyCube;go.transform.localScale=new Vector3(52,11,100);go.GetComponent<Renderer>().sharedMaterial=machineMaterial;renderedShipLayouts.Remove(pair.Key);}
                    bool localShadow=entity.kind=="ship"&&(target-clientWorld.RenderToBody(clientWorld.View.transform.position)).Magnitude<2200;
                    go.GetComponent<Renderer>().shadowCastingMode=localShadow?ShadowCastingMode.On:ShadowCastingMode.Off;
                }else if(entity.kind=="station"){
                    var station=JsonUtility.FromJson<SurvivalStationState>(entity.data);var orbital=StationPose(station,StationTime(predicted));target=orbital.position;craftRotation=orbital.rotation;parented=true;go.transform.localScale=Vector3.one;go.GetComponent<MeshFilter>().sharedMesh=StationMesh();
                }else if(entity.kind=="machine"&&clientMachines.TryGetValue(pair.Key/8,out var machine)){
                    go.transform.localScale=new Vector3((float)machine.Definition.Width,2.5f,(float)machine.Definition.Depth);
                    if(machine.pose.frame!=0&&presentedShips.TryGetValue(machine.pose.frame,out var parent)){target=parent.point+Double3.Rotate(parent.rotation,SurvivalVehicleSimulation.Position(machine.pose));craftRotation=parent.rotation*Quaternion.Euler(0,machine.pose.yaw,0);playerUp=parent.rotation*Vector3.up;parented=true;}
                    if(predicted?.vehicle?.entity==machine.id){target=clientWorld.NetworkPresentedFeet;craftRotation=(predicted.ship!=null&&predicted.vehicle.pose.frame==predicted.ship.entity?ShipRotation(predicted.ship):Quaternion.identity)*SurvivalVehicleSimulation.Rotation(predicted.vehicle);}
                }
                if(entity.kind=="droid"){
                    var droidRotation=craftRotation??Quaternion.FromToRotation(Vector3.up,PlanetPrecisionPolicy.Direction(target))*Quaternion.Euler(0,entity.pose.yaw,0);
                    go.GetComponent<SurvivalDroidArt>().Present(clientWorld,entity.pose.body,target,droidRotation,parented,Time.unscaledDeltaTime,Config.testTimeScale);
                    continue;
                }
                if(!parented&&(entity.kind=="player"||entity.kind=="ship"||entity.kind=="machine")&&predicted?.ship?.entity!=pair.Key/8&&predicted?.vehicle?.entity!=pair.Key/8&&entityPositions.TryGetValue(pair.Key,out var previous))target=previous+(target-previous)*(1-System.Math.Exp(-15*Time.unscaledDeltaTime));
                entityPositions[pair.Key]=target;var up=playerUp??PlanetPrecisionPolicy.Direction(target);go.transform.position=clientWorld.RenderBodyPosition(target)+up*(entity.kind=="player"?.9f:entity.kind=="machine"?1.25f:entity.kind=="respawn-point"?.2f:entity.kind=="loot"?.4f:0);go.transform.rotation=craftRotation??Quaternion.FromToRotation(Vector3.up,up)*Quaternion.Euler(0,entity.pose.yaw,0);
                if(entity.kind=="player")PresentNameTag(pair.Key,go.transform.position+up*.95f,up);
            }
            if(previousNavigationCraft!=clientNavigationCraft)previousNavigationCraft?.CloseNavigationTable();
            var lostCraft=new List<long>();foreach(var pair in craftViews)if(!visible.TryGetValue(pair.Key,out var present)||present.kind!="ship"){pair.Value.Dispose();lostCraft.Add(pair.Key);}foreach(long id in lostCraft){craftViews.Remove(id);visualShipPhysics.Remove(id);}
            RenderPlacement();RenderBlueprint();RenderFactoryLinks();RenderBuildings();
            var removed=new List<long>();foreach(var pair in entityViews)if(!visible.ContainsKey(pair.Key)){Destroy(pair.Value);removed.Add(pair.Key);}foreach(long id in removed){entityViews.Remove(id);entityPositions.Remove(id);renderedShipLayouts.Remove(id);renderedShipDoors.Remove(id);}DropNameTags(false);
        }
        void ClearEntityViews(bool preserveNavigationTable=false){if(!preserveNavigationTable)pendingNavigationTable=null;clientNavigationCraft=null;clientNavigationShip=0;DisposeNature();DisposeCamps();visualShipPhysics.Clear();clientWorld?.SetNetworkCraft(null,false);foreach(var craft in craftViews.Values)craft.Dispose();craftViews.Clear();clientStations.Clear();if(stationMesh!=null)Destroy(stationMesh);stationMesh=null;ClearParentPresentations();ClearFactoryViews();ClearBuildings();if(placementGhost!=null)Destroy(placementGhost);placementGhost=null;placingMachine=null;placementPose=null;foreach(var view in entityViews.Values)if(view!=null)Destroy(view);entityViews.Clear();entityPositions.Clear();if(playerMaterial!=null)Destroy(playerMaterial);if(machineMaterial!=null)Destroy(machineMaterial);if(depositMaterial!=null)Destroy(depositMaterial);if(shipMaterial!=null)Destroy(shipMaterial);foreach(var mesh in combinedShips.Values)Destroy(mesh);combinedShips.Clear();renderedShipLayouts.Clear();renderedShipDoors.Clear();proxyCube=null;}
        void DrawNetworkToolkit(){
            if(HeadlessProbeClient||!Online||latest?.self==null)return;
            networkUi.Begin();
            networkUi.Box(new Rect(12,12,550,90),"SURVIVAL ONLINE · "+Status+" · "+TestTimeLabel+"\nHealth "+latest.self.health.ToString("0")+" · O₂ "+latest.vitals.oxygen.ToString("0")+" · Food "+latest.vitals.hunger.ToString("0")+" · Water "+latest.vitals.thirst.ToString("0")+"\nEnter text chat · Hold "+Bindings.pushToTalk+" proximity voice · Escape menu");
            string controls=predicted?.vehicle!=null?"DRIVER · W/S drive · A/D steer · Space brake · F exit":predicted?.ship!=null?(latest.vitals.controlledShip!=0?"PILOT · WASD thrust · R/C vertical · Q/E roll · Space land/takeoff · "+Bindings.pilotAssist+" assist · G gear · B brake · J dock/undock · "+ShipCinema.Toggle+" cinematic · F leave seat":"ABOARD · WASD walk · Space jump · F hatch/pilot seat · walk down ramp to disembark"):"WASD walk · F harvest/interact · LMB equipped tool/weapon · I inventory · F4 crafting · F8 ship droids";
            if(AutopilotCancellable)controls=latest.vitals.controlledShip!=0?"AUTOPILOT ACTIVE · B cancel and brake · F leave seat":"AUTOPILOT ACTIVE · B cancel";
            networkUi.Label(new Rect(12,104,networkUi.ViewWidth-24,30),string.IsNullOrEmpty(latest.motion.notice)?controls:latest.motion.notice);
            if(placingMachine!=null)networkUi.Label(new Rect(12,136,800,30),"PLACE "+placingMachine+" · LMB place · R rotate · RMB cancel");
            if(predicted?.ship==null){foreach(var ship in clientShips.Values)if(ship.owner==ActorId){networkUi.Label(new Rect(12,166,800,30),"Your ship boarding ramp: "+latest.self.pose.Distance(ClientShipEntry(ship)).ToString("0")+" m");break;}}
            if(placingMachine==null){string naturePrompt=NaturePrompt();if(!string.IsNullOrEmpty(naturePrompt))networkUi.Label(new Rect(12,136,900,30),naturePrompt);}
            if(BlueprintEquipped&&!ClientMenuOpen&&!blueprintWheelOpen)networkUi.Label(new Rect(12,195,850,32),BlueprintHint());
            StationGuidance();
            bool enabled=networkUi.Enabled;networkUi.Enabled=enabled&&!ChatInputCaptured;GameplayGUI();networkUi.Enabled=enabled;networkUi.End();
        }
    }
}

