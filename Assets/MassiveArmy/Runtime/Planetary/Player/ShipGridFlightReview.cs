#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using MassiveArmy.Industrial;
using MassiveArmy.Networking;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.SceneManagement;
namespace MassiveArmy.Planetary {
    public sealed partial class PlanetSpacecraft {
        static void ReviewCinema(ShipAssembly ship,Camera camera,Action<bool,string> Check){
            // The live path, over real terrain: on the ground, just above it, and high up.
            var ground=ScriptableObject.CreateInstance<PlanetDefinition>();ground.radius=120000;ground.terrainHeight=1800;
            var land=new PlanetSurface(ground);var held=camera.fieldOfView;var frameOrigin=new FloatingOrigin(ground.position);bool filmed=true,above=true,aimed=true;
            foreach(double height in new[]{8.4,60,20000})foreach(var spot in new[]{new Vector3(.3f,.8f,.5f),new Vector3(-.7f,.1f,.6f),new Vector3(.2f,-.9f,.1f)})for(int i=0;i<ShipCinema.Shots;i++){
                var up=spot.normalized;var place=land.GetSurfacePositionPrecise(up,height);var turned=Quaternion.LookRotation(Vector3.Cross(up,Vector3.right),up);
                frameOrigin.Anchor(ground.position.Add(place));ShipCinema.Begin((ShipCinema.Shot)i);Double3 lens=place;var facing=turned;
                filmed&=ShipCinema.Film(ship,place,turned,height<10,land,frameOrigin,camera,ref lens,ref facing);
                above&=lens.Magnitude>=ground.radius+Math.Max(land.SampleHeight(lens.Float.normalized),ground.oceanHeight)+1.5;
                aimed&=Vector3.Angle(facing*Vector3.forward,(place-lens).Float)<60;
            }
            ShipCinema.Off();UnityEngine.Object.DestroyImmediate(ground);
            Check(filmed&&above&&aimed,$"Cinematic cameras stay above ground and on the ship, landed and flying (filmed {filmed}, above {above}, aimed {aimed})");
            Check(!ShipCinema.On&&Mathf.Approximately(camera.fieldOfView,held),"Leaving the cinematic view gives the pilot's lens back");
        }
        /// <summary>Builds the grid ship as the game does, walks a player from the ground to the pilot
        /// seat on the server's collision, and renders it.
        /// Unity -batchmode -executeMethod MassiveArmy.Planetary.PlanetSpacecraft.ReviewGridShip</summary>
        public static void ReviewGridShip(){
            const string folder="TestResults/ShipGrid";
            var checks=new List<string>();var failures=new List<string>();Directory.CreateDirectory(folder);
            void Check(bool valid,string label)=>(valid?checks:failures).Add(label);
            var scene=EditorSceneManager.NewPreviewScene();var objects=new List<UnityEngine.Object>();var previous=RenderTexture.active;PlanetSpacecraft craft=null;
            try{
                GameObject Make(string name){var go=new GameObject(name);SceneManager.MoveGameObjectToScene(go,scene);objects.Add(go);return go;}
                craft=new PlanetSpacecraft(Make("Grid review root").transform);
                var ship=craft.Assembly;var deck=ship.Deck;
                Check(ship.Grid&&deck!=null,"The starting ship is the grid design");
                Check(ship.Cockpit!=null&&ship.Cockpit.powered,"The cockpit has power");
                Check(craft.EnginePower==1&&craft.ThrusterPower==1,$"Drives and jets are powered ({craft.EnginePower:P0}, {craft.ThrusterPower:P0})");
                Check(Mathf.Abs(craft.ShipThrustScale-1)<.001f,$"Acceleration matches the previous ship ({craft.ShipThrustScale:0.000})");
                var field=deck.field;
                Check(craft.WarpFault==null&&field.chargeSeconds<=ShipField.QuickestCharge,$"The distortion ring holds the ship: bubble {field.radius:0.0} m, ship {field.reach:0.0} m, {field.spare:0} kW spare, full in {field.chargeSeconds:0.0} s ({field.fault})");
                // Joining a world in deep space builds the ship before the view has moved there.
                {
                    var near=craft.modularRoot.GetComponent<LODGroup>();float size=near.size;var centre=near.localReferencePoint;var sizes=new List<string>();bool measured=size>20;
                    foreach(float far in new[]{1e6f,1e9f,7e11f}){
                        craft.hull.transform.SetPositionAndRotation(new Vector3(far*.3f,-far*.1f,-far),Quaternion.Euler(20,130,-35));craft.RebuildGridShip();
                        var group=craft.modularRoot.GetComponent<LODGroup>();sizes.Add($"{group.size:0.0} m at {far:0e0}");measured&=Mathf.Abs(group.size-size)<.5f&&(group.localReferencePoint-centre).magnitude<.5f;
                        group.RecalculateBounds();sizes.Add($"Unity's own answer {group.size:0.0} m, centre {(group.localReferencePoint-centre).magnitude:0} m off");
                    }
                    craft.hull.transform.SetPositionAndRotation(Vector3.zero,Quaternion.identity);craft.RebuildGridShip();
                    Check(measured,$"Detail switching knows the ship's size wherever it is built ({size:0.0} m; {string.Join(", ",sizes)})");
                }
                Check(craft.DoorCount==4,"Rear hatch, inner airlock, bay door and stair door");
                Check(deck.berths.Count==SurvivalShipAuthority.PassengerCapacity,$"{deck.berths.Count} passenger spots");

                var state=new SurvivalShipState{entity=ship.id,owner=ship.owner,landed=true,rotationW=1,pose=new FramePose{body=1}};
                var shut=new SurvivalShipInteriorModel(ship,state);state.rearOpen=true;var outer=new SurvivalShipInteriorModel(ship,state);state.innerOpen=state.bayOpen=state.stairOpen=true;var open=new SurvivalShipInteriorModel(ship,state);
                var access=deck.access;float floor=(float)access.topY;
                SurvivalMotion Walker(Vector3 at)=>new SurvivalMotion{interior=true,grounded=true,pose=new FramePose{body=1,frame=ship.id,x=at.x,y=at.y,z=at.z},forwardZ=1};
                // Walks towards each point in turn, as a held forward key would.
                bool Follow(SurvivalShipInteriorModel model,SurvivalMotion motion,out string stopped,params Vector2[] route){
                    stopped="";
                    foreach(var target in route){
                        int steps=0;
                        for(;steps<600;steps++){
                            var to=new Vector2(target.x-(float)motion.pose.x,target.y-(float)motion.pose.z);if(to.magnitude<.15f)break;
                            motion.forwardX=to.normalized.x;motion.forwardY=0;motion.forwardZ=to.normalized.y;
                            SurvivalShipInteriorModel.Step(motion,new SurvivalInput{y=Mathf.Min(1,to.magnitude*3),sequence=motion.sequence+1},1f/60,3,model);
                        }
                        if(steps==600){stopped=$"stuck at ({motion.pose.x:0.00}, {motion.pose.y:0.00}, {motion.pose.z:0.00}) walking to ({target.x}, {target.y})";return false;}
                    }
                    return true;
                }
                var boarding=new Vector3(0,(float)access.footY+.1f,(float)access.footZ+.3f);
                var walker=Walker(boarding);
                bool aboard=Follow(open,walker,out var where,new Vector2(0,(float)access.hatchZ+.8f));
                Check(aboard&&Math.Abs(walker.pose.y-floor)<.5,$"Up the ramp and through the open hatch {where} y={walker.pose.y:0.00}");
                bool seated=Follow(open,walker,out where,new Vector2(0,-9),new Vector2(0,-6),new Vector2(0,-3),new Vector2(0,0),new Vector2(0,6),new Vector2(0,9),new Vector2((float)deck.pilotExit.x,(float)deck.pilotExit.z));
                Check(seated,"Through the airlock, engineering, corridor and bridge to the pilot seat "+where);
                var seat=deck.seatBack;Check(Vector3.Distance(new Vector3((float)walker.pose.x,(float)walker.pose.y+1.65f,(float)walker.pose.z),new Vector3((float)seat.x,(float)seat.y,(float)seat.z))<3.5f,"The pilot seat is in reach there");
                Check(open.contacts.ClearAt(1,new Double3(deck.pilotExit.x,deck.pilotExit.y+.05,deck.pilotExit.z),Vector3.up),"Leaving the pilot seat has room to stand");
                foreach(var berth in deck.berths)if(!open.contacts.ClearAt(1,new Double3(berth.x,berth.y+.05,berth.z),Vector3.up)){Check(false,$"Passenger spot is clear at ({berth.x:0.0}, {berth.z:0.0})");}
                var crew=Walker(new Vector3(0,floor+.05f,9));
                Check(Follow(open,crew,out where,new Vector2(-3,9.5f),new Vector2(-3,12.2f),new Vector2(-3,9.5f),new Vector2(3,9.5f),new Vector2(3,12.2f),new Vector2(3,9.5f),new Vector2(0,9)),"Both crew stations are a walk across the flight deck "+where);
                var front=Walker(new Vector3(3,floor+.05f,9.5f));
                Check(!Follow(open,front,out where,new Vector2(3,16))&&front.pose.z<13,"The window wall stops a walker");
                var back=Walker(new Vector3((float)walker.pose.x,(float)walker.pose.y,(float)walker.pose.z));
                Check(Follow(open,back,out where,new Vector2(0,9),new Vector2(0,1.5f)),"Back to the navigation room "+where);
                Check(Vector3.Distance(new Vector3((float)back.pose.x,(float)back.pose.y,(float)back.pose.z),NavigationTablePosition(ship))<3,"The navigation table is in reach there");
                var chart=NavigationTablePosition(ship);
                var round=Walker(new Vector3(0,floor+.05f,1.5f));
                Check(Follow(open,round,out where,new Vector2(0,0),new Vector2(chart.x+1.3f,0),new Vector2(chart.x+1.3f,chart.z+1.5f),new Vector2(chart.x+1.3f,3),new Vector2(0,3),new Vector2(0,1.5f)),"A walker can go right round the table "+where);
                var outside=Walker(boarding);
                Check(!Follow(shut,outside,out where,new Vector2(0,(float)access.hatchZ+.8f))&&outside.pose.z<access.hatchZ,"The shut hatch stops a walker");
                // Walls hold: push sideways and forward from several rooms and stay inside.
                bool held=true;
                foreach(var start in new[]{new Vector3(0,floor+.05f,0),new Vector3(0,floor+.05f,-9),new Vector3(0,floor+.05f,9),new Vector3(-3,floor+.05f,0)})
                    foreach(var push in new[]{new Vector2(30,0),new Vector2(-30,0),new Vector2(0,30),new Vector2(0,-30)}){
                        var motion=Walker(start);Follow(shut,motion,out _,new Vector2(start.x+push.x,start.z+push.y));
                        if(!SurvivalShipInteriorModel.Contains(ship,motion.pose,0))held=false;
                    }
                Check(held,"No walker leaves the rooms through a wall with the hatch shut");

                var held2=Walker(new Vector3(0,floor+.05f,-9));
                Check(!Follow(outer,held2,out where,new Vector2(0,-6))&&held2.pose.z<access.innerZ,"The shut inner door stops a walker");
                var chamber=new FramePose{y=floor+.05,z=-9};var cabin=new FramePose{y=floor+.05,z=0};
                float low=(float)deck.bayFloor+.05f;var inBay=new FramePose{y=low,z=0};
                Check(!outer.Pressurized(chamber)&&outer.Pressurized(cabin),"With the outer hatch open only the chamber loses pressure");
                Check(shut.Pressurized(chamber)&&shut.Pressurized(cabin)&&shut.Pressurized(inBay),"Sealed, chamber, cabin and bay hold pressure");
                state.rearOpen=state.innerOpen=state.stairOpen=false;state.bayOpen=true;var bayOnly=new SurvivalShipInteriorModel(ship,state);
                Check(!bayOnly.Pressurized(inBay)&&bayOnly.Pressurized(cabin),"With the bay door open and the stair door shut the cabin holds");
                state.stairOpen=true;var both=new SurvivalShipInteriorModel(ship,state);Check(!both.Pressurized(cabin),"Both bay doors open vent the cabin");
                state.bayOpen=false;var stairOnly=new SurvivalShipInteriorModel(ship,state);
                Check(stairOnly.Pressurized(cabin)&&stairOnly.Pressurized(inBay),"Behind a shut bay door the stairs are pressurized");

                Check(deck.hasStairs&&deck.hasBay&&deck.bayCeiling-deck.bayFloor>2.7,$"Vehicle bay {deck.bayMaxX-deck.vehicleMinX:0.0} x {deck.bayCeiling-deck.bayFloor:0.00} x {deck.bayFront-deck.bayAft:0.0} m beside the stair ramp");
                var bay=craft.VehicleBays.Length==1?craft.VehicleBays[0]:null;
                foreach(var id in new[]{"SF-QB1","SF-LUV1"}){
                    var vehicle=Resources.Load<VehicleDefinition>("MassiveArmy/Vehicles/"+id);var at=new Vector3((float)(deck.vehicleMinX+deck.bayMaxX)*.5f,(float)deck.bayFloor+.03f,(float)(deck.bayAft+deck.bayFront)*.5f);
                    Check(bay!=null&&vehicle!=null&&bay.FitsEntrance(vehicle)&&bay.Contains(vehicle,at,Quaternion.identity),id+" fits the vehicle bay");
                }
                var driver=Walker(new Vector3(0,low,0));
                Check(!Follow(shut,driver,out where,new Vector2(0,(float)deck.bayFront+.4f))&&driver.pose.z<deck.bayFront,"The shut bay door stops a walker");
                driver=Walker(new Vector3(0,low,0));
                Check(Follow(open,driver,out where,new Vector2(0,(float)deck.bayFront+.4f))&&open.ContainsWalking(driver.pose),"A walker reaches the open bay mouth "+where);
                var stepped=driver.pose;stepped.z=deck.bayFront+.8;Check(open.LeftRamp(driver.pose,stepped),"Stepping out of the mouth leaves the ship");
                Check(open.AtBayMouth(new FramePose{y=low,z=deck.bayFront-.8}),"Walking into the open bay boards the ship");
                float sx=(float)deck.stairX;
                var climber=Walker(new Vector3(0,low,7));
                bool up=Follow(open,climber,out where,new Vector2(sx,7),new Vector2(sx,(float)deck.stairTopZ-1));
                Check(up&&Math.Abs(climber.pose.y-floor)<.5,$"Up the bay ramp onto the main deck {where} y={climber.pose.y:0.00}");
                Check(Follow(open,climber,out where,new Vector2(sx,-3),new Vector2(0,-3),new Vector2(0,0)),"On from the ramp head to the corridor "+where);
                bool down=Follow(open,climber,out where,new Vector2(0,-3),new Vector2(sx,-3),new Vector2(sx,(float)deck.stairFootZ+.5f),new Vector2(0,7));
                Check(down&&Math.Abs(climber.pose.y-deck.bayFloor)<.5,$"And back down into the bay {where} y={climber.pose.y:0.00}");
                var blocked=Walker(new Vector3(0,low,7));state.bayOpen=true;state.stairOpen=false;var headShut=new SurvivalShipInteriorModel(ship,state);
                Check(!Follow(headShut,blocked,out where,new Vector2(sx,7),new Vector2(sx,(float)deck.stairTopZ-1))&&blocked.pose.z>deck.stairTopZ,"The shut stair door stops a walker");

                var camera=Make("Review camera").AddComponent<Camera>();camera.enabled=false;camera.scene=scene;camera.nearClipPlane=.1f;camera.farClipPlane=4000;
                var hd=camera.gameObject.AddComponent<HDAdditionalCameraData>();hd.clearColorMode=HDAdditionalCameraData.ClearColorMode.Color;hd.backgroundColorHDR=new Color(.012f,.018f,.03f);hd.antialiasing=HDAdditionalCameraData.AntialiasingMode.SubpixelMorphologicalAntiAliasing;
                var profile=ScriptableObject.CreateInstance<VolumeProfile>();objects.Add(profile);var exposure=profile.Add<Exposure>();exposure.mode.Override(ExposureMode.Fixed);exposure.fixedExposure.Override(12.5f);
                profile.Add<Tonemapping>().mode.Override(TonemappingMode.ACES);profile.Add<VisualEnvironment>().skyType.Override(0);profile.Add<Fog>().enabled.Override(false);
                var volume=Make("Review volume").AddComponent<Volume>();volume.isGlobal=true;volume.priority=10000;volume.sharedProfile=profile;
                var sun=Make("Review sun").AddComponent<Light>();sun.type=LightType.Directional;sun.gameObject.AddComponent<HDAdditionalLightData>();sun.lightUnit=LightUnit.Lux;sun.intensity=60000;sun.color=new Color(1,.95f,.88f);sun.shadows=LightShadows.Soft;sun.transform.rotation=Quaternion.Euler(42,-142,0);
                Shader.SetGlobalVector("_PlanetSkyAmbient",new Vector4(11000,15000,23000,0));Shader.SetGlobalVector("_PlanetSkyUp",Vector3.up);
                var target=new RenderTexture(1600,1000,24,RenderTextureFormat.ARGB32){name="Grid ship"};objects.Add(target);target.Create();
                var image=new Texture2D(1600,1000,TextureFormat.RGB24,false);objects.Add(image);
                var table=UnityEngine.Object.Instantiate(Resources.Load<GameObject>("MassiveArmy/HolographicNavigationTable"),craft.hull.transform,false).transform;
                table.localPosition=NavigationTablePosition(ship);table.localScale=Vector3.one*ShipNavigationStation.GridScale;
                var hologram=new Material(Resources.Load<Shader>("MassiveArmy/NavigationHologram"));objects.Add(hologram);
                Mesh disc=null;foreach(Transform part in table){var renderer=part.GetComponent<MeshRenderer>();if(renderer==null)continue;bool projected=part.name.StartsWith("Projection ",StringComparison.Ordinal);renderer.sharedMaterial=projected?hologram:craft.steel;
                    if(craft.HasDressedBridge)ShipNavigationStation.FitDressedBridge(part,renderer,projected,ref disc);}
                Physics.SyncTransforms();
                var over=table.localPosition+Vector3.Scale(table.localScale,ShipNavigationStation.InsideDeck(ShipNavigationStation.TableCameraEye,.24f,table.localScale.y));
                var above=table.localPosition+Vector3.up*(.24f*table.localScale.y);
                Vector3 overRender=craft.hull.transform.TransformPoint(over),aboveRender=craft.hull.transform.TransformPoint(above);
                Check(over.y<floor+2.4f&&!Physics.CheckSphere(overRender,.08f),$"The map camera is inside the room, {over.y-floor:0.00} m up");
                Check(!Physics.Linecast(overRender,aboveRender+(overRender-aboveRender).normalized*.3f),"Nothing stands between the map camera and the table");
                // A click on the globe must select the ground under the cursor, through the table's own scale.
                Check(table.localScale.x==table.localScale.y&&table.localScale.y==table.localScale.z,"The hologram is not stretched");
                float missed=0;int picks=0;
                for(int px=-2;px<=2;px++)for(int py=-2;py<=2;py++){
                    var facing=(ShipNavigationStation.TableCameraEye-ShipNavigationStation.GlobeCentre).normalized;var across=Vector3.Cross(Vector3.up,facing).normalized;
                    var site=(facing+across*(px*.22f)+Vector3.Cross(facing,across)*(py*.22f)).normalized;
                    var shown=table.localPosition+table.localRotation*Vector3.Scale(table.localScale,ShipNavigationStation.GlobeCentre+site*ShipNavigationStation.GlobeRadius);
                    ShipNavigationStation.OntoTable(table,over,(shown-over).normalized,out var start,out var along);
                    if(ShipNavigationStation.TryPickGlobeSurface(start,along,Quaternion.identity,out var hit)){picks++;missed=Mathf.Max(missed,Vector3.Angle(hit,site));}
                }
                Check(picks==25&&missed<.1f,$"Clicks land where they are aimed on the globe: {picks} of 25, worst {missed:0.000} degrees");
                void Shot(string name,Vector3 from,Vector3 to,float fov){
                    camera.fieldOfView=fov;camera.transform.position=from;camera.transform.LookAt(to);
                    foreach(var light in craft.cabinLights)light.enabled=(light.transform.position-from).sqrMagnitude<81;
                    for(int frame=0;frame<4;frame++)RenderPipeline.SubmitRenderRequest(camera,new RenderPipeline.StandardRequest{destination=target});
                    RenderTexture.active=target;image.ReadPixels(new Rect(0,0,1600,1000),0,0);image.Apply();File.WriteAllBytes(folder+"/"+name+".png",image.EncodeToPNG());
                }
                float eye=floor+1.65f;
                Shot("game_navmap",over,above,65);
                Shot("game_navroom",new Vector3(-.9f,eye+.2f,-1.1f),new Vector3(2,floor+.8f,2.4f),75);
                Shot("game_exterior",new Vector3(38,18,44),new Vector3(0,-3,0),40);
                var film=ShipCinema.Measure(ship);
                ReviewCinema(ship,camera,Check);
                for(int i=0;i<ShipCinema.Shots;i++){
                    var angle=(ShipCinema.Shot)i;bool clear=true,seen=true;
                    foreach(float side in new[]{-1f,1f})for(int u=0;u<=10;u++){
                        ShipCinema.Pose(angle,u/10f,side,film,out var at,out var to,out _);
                        clear&=film.SqrDistance(at)>1;seen&=film.IntersectRay(new Ray(at,to-at));
                    }
                    Check(clear&&seen,$"The {angle} camera stays outside the ship and looks at it");
                    ShipCinema.Pose(angle,.5f,1,film,out var lens,out var look,out float width);Shot("cinema_"+i+"_"+angle.ToString().ToLowerInvariant(),lens,look,width);
                }
                Shot("game_ramp",new Vector3(7,-5.5f,-30),new Vector3(0,-4.5f,-10),55);
                Shot("game_hatch",new Vector3(0,eye-.4f,-15),new Vector3(0,floor+1,-8),62);
                Shot("game_aft",new Vector3(0,eye,-9.6f),new Vector3(3,floor+.9f,-6),78);
                Shot("game_corridor",new Vector3(.3f,eye,-1),new Vector3(0,floor+1.1f,9),72);
                Shot("game_bridge",new Vector3(1.9f,eye+.2f,8),new Vector3(-3,floor+.8f,9.3f),72);
                foreach(var door in craft.hatches)door.panel.gameObject.SetActive(door.name!="BAY DOOR");
                Shot("game_stairs",new Vector3(2.5f,(float)deck.bayFloor+1.65f,6.8f),new Vector3(-3,(float)deck.bayFloor+1,.5f),80);
                Shot("game_bay",new Vector3(4.5f,-6,19),new Vector3(0,-6.6f,3),50);
                foreach(var door in craft.hatches)door.panel.gameObject.SetActive(true);
                Shot("game_baydoor",new Vector3(4.5f,-6,19),new Vector3(0,-6.6f,3),50);
                Shot("game_airlock",new Vector3(.6f,eye,-9.9f),new Vector3(-.2f,floor+1.1f,-7.5f),75);
                Shot("game_flightdeck",new Vector3(.4f,eye+.3f,7.8f),new Vector3(0,floor+1,13.5f),90);
                Shot("game_station",new Vector3(1.2f,eye,10.4f),new Vector3(-4,floor+1,13),80);
                // Stand-in terrain for the scope, which has no planet to sweep here.
                for(int i=0;i<craft.radarHeights.Length;i++)craft.radarHeights[i]=(Mathf.PerlinNoise(i%RadarCells*.23f+3,i/RadarCells*.23f)-.38f)*900;
                craft.warpCharge=.62f;craft.PresentWarpField(1);craft.radarReady=true;craft.radarRange=2500;craft.screenReadings=null;craft.RefreshShipScreens();
                // The five screens at the seat stand as high as they can without covering glass: every top corner stays
                // under the line from the eye to the far edge of the nose.
                {float edge=-90;var seen=new Vector3(0,.2f,-.2f);for(int k=0;k<5;k++){var panel=GridScreenPanels[k];foreach(int side in new[]{-1,1}){var corner=panel.centre+panel.right*(side*panel.width*.5f)+panel.up*(panel.height*.5f+.02f)-seen;edge=Mathf.Max(edge,Mathf.Atan2(corner.y,new Vector2(corner.x,corner.z).magnitude)*Mathf.Rad2Deg);}}
                // Nor does a front screen stand in front of a side one, seen from the seat.
                float Bearing(int k,int side){var panel=GridScreenPanels[k];var corner=panel.centre+panel.right*(side*(panel.width*.5f+.02f))-seen;return Mathf.Atan2(corner.x,corner.z)*Mathf.Rad2Deg;}
                Check(Bearing(8,-1)>Bearing(4,1)&&Bearing(7,1)<Bearing(3,-1),$"The side screens clear the front ones: {Bearing(8,-1)-Bearing(4,1):0.0} degrees apart");
                Check(edge<-9.5f&&edge>-15,$"The pilot's screens sit just under the window: highest edge {-edge:0.0} degrees below eye level");}
                Shot("game_pilot",craft.PilotLocalEye,craft.PilotLocalEye+new Vector3(0,-.2f,1),75);
                Shot("game_instruments",craft.PilotLocalEye,craft.PilotLocalEye+new Vector3(0,-.55f,1),70);
                craft.reviewHole=new CelestialBody{name="Sable",kind=CelestialKind.BlackHole,parent=1,radius=2e7,mu=1.78e18,passage=2};
                var kept=craft.pose.linearVelocity;craft.pose.linearVelocity=new Double3(4000,0,-9000);
                foreach(var (name,radii,off) in new[]{("hole_scope",11.2,52f),("hole_scope_close",5.4,9f)}){
                    craft.reviewRadial=new Double3(Quaternion.AngleAxis(off,Vector3.Cross(craft.reviewHole.SpinAxis,Vector3.forward))*craft.reviewHole.SpinAxis)*(craft.reviewHole.radius*radii);craft.screenReadings=null;craft.RefreshShipScreens();
                    Shot(name,craft.PilotLocalEye,craft.PilotLocalEye+new Vector3(.14f,-.5f,1),30);
                }
                craft.pose.linearVelocity=kept;craft.reviewHole=null;craft.screenReadings=null;craft.RefreshShipScreens();
                craft.fold=new ShipFoldState{charge=.72f,strain=.3f,target="review"};craft.screenReadings=null;craft.RefreshShipScreens();
                Shot("game_fold",new Vector3(2.9f,eye,11.5f),new Vector3(4.1f,floor+1.1f,12.45f),70);
                craft.fold=new ShipFoldState{strain=.8f,cooldown=61,outage=7};craft.screenReadings=null;craft.RefreshShipScreens();
                Shot("game_fold_surge",new Vector3(3.3f,eye,11.9f),new Vector3(4.05f,floor+1.15f,12.4f),62);
                craft.fold=default;craft.reviewWorldline="AP";craft.companions.Clear();craft.companions.Add(("Mira","U-1",true));craft.companions.Add(("Tomas","U-0",false));craft.screenReadings=null;craft.RefreshShipScreens();
                Shot("game_spacetime",new Vector3(-3.15f,eye,11.75f),new Vector3(-4.05f,floor+1.13f,12.45f),58);Shot("game_port_station",new Vector3(-1.8f,eye,10.6f),new Vector3(-3.7f,floor+1f,12.6f),72);
                craft.reviewWorldline="";craft.companions.Clear();craft.screenReadings=null;craft.RefreshShipScreens();Shot("game_spacetime_start",new Vector3(-3.15f,eye,11.75f),new Vector3(-4.05f,floor+1.13f,12.45f),58);craft.reviewWorldline=null;
                // The fold core's cage: every ring turned to many angles must stay clear of the pylons and of its neighbours.
                {
                    float widest=0;foreach(var cage in craft.foldCages)foreach(var link in cage.links)foreach(var filter in link.GetComponentsInChildren<MeshFilter>()){
                        if(filter.transform.parent!=link)continue;float trunnion=link==cage.links[0]?.2f:0;
                        foreach(var v in filter.sharedMesh.vertices)if(trunnion==0||new Vector2(v.y,v.z).magnitude>trunnion)widest=Mathf.Max(widest,v.magnitude);}
                    Check(craft.foldCages.Count==1&&widest<ShipForgeDrives.FoldReach,$"The fold core's rings turn inside their cage ({widest:0.00} m of {ShipForgeDrives.FoldReach:0.00})");
                    var was=craft.foldCages[0].links[1].rotation;for(int i=0;i<30;i++)craft.PresentFoldCages(.1f);Check(craft.foldSpin>0&&Quaternion.Angle(was,craft.foldCages[0].links[1].rotation)>5,"They turn while the core has power");
                    float idle=craft.foldSpin;craft.fold=new ShipFoldState{charge=1};for(int i=0;i<60;i++)craft.PresentFoldCages(.1f);Check(craft.foldSpin>idle*3,$"And faster as it charges ({idle:0} to {craft.foldSpin:0} degrees a second)");craft.fold=default;
                    var at=craft.foldCages[0].links[0].position;Shot("fold_rings",at+new Vector3(9,5,-9),at,42);for(int i=0;i<7;i++)craft.PresentFoldCages(.1f);Shot("fold_rings_later",at+new Vector3(9,5,-9),at,42);
                    Shot("lift_belly",new Vector3(20,-9,20),new Vector3(0,-3,0),45);Shot("lift_close",new Vector3(13,-8.5f,8),new Vector3(6,-4.5f,2.5f),40);
                }
                {
                    var tag=Make("Tag");var words=new Mesh();ShipLettering.NameTag(words,ShipLettering.Plain("Mira")+"\nPA-3");tag.AddComponent<MeshFilter>().sharedMesh=words;tag.AddComponent<MeshRenderer>().sharedMaterial=craft.screenMaterial;
                    var at=new Vector3(0,floor+1.95f,-3);var from=at+new Vector3(.3f,-.3f,-1.6f);tag.transform.SetPositionAndRotation(at,Quaternion.LookRotation(at-from,Vector3.up));
                    Check(words.vertexCount>=28,"A name tag shows a name and a universe");Shot("name_tag",from,at,50);UnityEngine.Object.DestroyImmediate(tag);UnityEngine.Object.DestroyImmediate(words);
                }
                Shot("game_drives",new Vector3(3,eye,11.1f),new Vector3(3,floor+1.05f,13),62);
                // The ring charging, then the bubble as it goes up and from the pilot seat.
                Shot("warp_ring",new Vector3(17,3,-34),new Vector3(0,-3,-9),52);
                craft.warpCharge=0;craft.CruiseActive=true;craft.fieldGlow=1;hd.backgroundColorHDR=Color.black;craft.PresentWarpField(.35f);
                Shot("warp_engage",new Vector3(62,24,60),new Vector3(0,-3,-6),50);
                craft.PresentWarpField(2);craft.hullMaterial.SetFloat("_FieldGlow",1);Shot("warp_bubble",new Vector3(62,24,60),new Vector3(0,-3,-6),50);
                Shot("warp_pilot",craft.PilotLocalEye,craft.PilotLocalEye+new Vector3(0,-.1f,1),80);
                craft.CruiseActive=false;craft.warpCharge=1;craft.PresentWarpField(5);
                // Free look at the side displays, filled with stand-in pilot readings.
                craft.active=true;
                craft.mapDrawing=new MassiveArmy.RtsUiDrawing();craft.landingDrawing=new MassiveArmy.RtsUiDrawing();
                for(int i=0;i<64;i++){float a=i*Mathf.PI*2/64,b=(i+1)*Mathf.PI*2/64;
                    craft.mapDrawing.Lines.Add((new Vector2(167+Mathf.Cos(a)*80,140+Mathf.Sin(a)*80),new Vector2(167+Mathf.Cos(b)*80,140+Mathf.Sin(b)*80),new Color(.3f,.55f,.8f)));
                    craft.mapDrawing.Lines.Add((new Vector2(177+Mathf.Cos(a)*115,140+Mathf.Sin(a)*96),new Vector2(177+Mathf.Cos(b)*115,140+Mathf.Sin(b)*96),Color.green));}
                for(int i=0;i<16;i++)craft.landingDrawing.Lines.Add((new Vector2(30+i*14,10+i*i*.24f),new Vector2(44+i*14,10+(i+1)*(i+1)*.24f),Color.green));
                craft.statusLabel=new UnityEngine.UIElements.Label("BOUND ORBIT · TERRAIN CLEAR");
                craft.readoutLabel=new UnityEngine.UIElements.Label("TIME 1x · SERVER CLOCK\nALTITUDE  12.40 km\nSPEED  1.62 km/s\nRADIAL  4.0 m/s\nAPOAPSIS ALT  18.10 km\nPERIOD  42.0 min");
                craft.landingLabel=new UnityEngine.UIElements.Label("LANDING SITE CLEAR · PRESS SPACE");
                craft.landingLabel.style.color=Color.green;
                craft.landingInfo=new UnityEngine.UIElements.Label("CLEARANCE 84 m · SPEED 12.0 m/s\nFLIGHT ASSIST ON");
                craft.orbitalDockLabel=new UnityEngine.UIElements.Label("");craft.weaponLabel=new UnityEngine.UIElements.Label("POWER NOMINAL");
                craft.screenReadings=null;craft.RefreshShipScreens();
                Vector3 Glance(float yaw,float pitch)=>craft.PilotLocalEye+Quaternion.Euler(pitch,yaw,0)*Vector3.forward;
                Shot("look_left",craft.PilotLocalEye,Glance(-62,22),62);
                Shot("look_right",craft.PilotLocalEye,Glance(62,22),62);
                Shot("look_window",craft.PilotLocalEye,Glance(0,-4),85);
                // Generated ships through the same craft: doors, lamps and screens have to follow the design.
                craft.active=false;
                // One drawn from an empty board, part by part, as a player would.
                var hand=new ShipDesigner(new ShipBlueprint{name="Hand built"});
                int Way(string id)=>ShipDesigner.Mounted(id,0,false,id=="thruster"?new GridCell(-1,0,0):new GridCell(0,id=="gear"?1:-1,0));
                foreach(var step in new[]{("hatch",0,0,0),("corridor",0,0,1),("corridor",0,0,2),("cockpit",0,0,3),("canopy",0,0,4),("reactor",1,0,1),("truss",1,0,3),("navroom",1,0,2),("engine",2,0,0),("thruster",2,0,3),("gear",1,-1,2),("antenna",0,1,1),
                    ("cable",0,0,1),("cable",0,0,2),("cable",0,0,3),("cable",1,0,1),("cable",1,0,2),("cable",1,0,3),("cable",2,0,2)}){
                    var spot=new GridCell(step.Item2,step.Item3,step.Item4);var problem=hand.Place(step.Item1,hand.Settle(step.Item1,spot,Way(step.Item1),false),Way(step.Item1),false);
                    if(problem!=null)Check(false,"Placing "+step.Item1+" at "+spot+": "+problem);
                }
                var ready=ShipDesignReview.Of(hand.Finished());Check(ready.Ready,"A ship built from an empty board is ready to fly "+string.Join("; ",ready.stops));
                string handBuilt=ShipDesignCode.Write(hand.Finished());
                foreach(var brief in new[]{handBuilt,"fighter/small/aerospace/11","fighter/large/exotic/12","scout/small/frontier/13","scout/large/military/14","explorer/medium/exotic/15","explorer/large/industrial/16",
                    "freighter/medium/industrial/17","freighter/large/frontier/18","warship/small/aerospace/19","warship/large/military/20"}){
                    var made=ShipModules.Starter(ship.owner);made.id=ship.id;
                    if(!made.Redesign(brief)){Check(false,brief+" can be built");continue;}bool byHand=ShipDesignCode.Is(brief);
                    var plan=made.Deck;craft.SetAssembly(made);var way=plan.access;
                    int roots=0;foreach(Transform child in craft.hull.transform)if(child.name=="Grid ship fittings"&&child.gameObject.activeSelf)roots++;
                    Check(craft.hatches.Count==way.Doors&&roots==1&&craft.ramp!=null&&Mathf.Abs(craft.hatches[0].closed.z-(float)way.hatchZ)<.6f,$"{(byHand?"Hand built":brief)}: {craft.hatches.Count} doors and the ramp stand where its design puts them");
                    Check(craft.EnginePower==1&&craft.ThrusterPower>0&&made.Cockpit.powered,$"{(byHand?"Hand built":brief)}: drives, jets and cockpit have power");
                    var berth=new SurvivalShipState{entity=ship.id,owner=ship.owner,landed=true,rotationW=1,pose=new FramePose{body=1}};var closed=new SurvivalShipInteriorModel(made,berth);
                    berth.rearOpen=berth.innerOpen=berth.bayOpen=berth.stairOpen=true;var wideOpen=new SurvivalShipInteriorModel(made,berth);
                    var visitor=Walker(new Vector3(0,(float)way.footY+.1f,(float)way.footZ+.3f));
                    var route=new List<Vector2>();for(float z=(float)way.hatchZ+.8f;z<plan.pilotExit.z;z+=9)route.Add(new Vector2(0,z));
                    route.Add(new Vector2(0,(float)plan.pilotExit.z));route.Add(new Vector2((float)plan.pilotExit.x,(float)plan.pilotExit.z));
                    Check(Follow(wideOpen,visitor,out where,route.ToArray()),(byHand?"Hand built":brief)+": from the ground to the pilot seat "+where);
                    var stopped=Walker(new Vector3(0,(float)way.footY+.1f,(float)way.footZ+.3f));
                    Check(!Follow(closed,stopped,out where,new Vector2(0,(float)way.hatchZ+.8f)),(byHand?"Hand built":brief)+": the shut hatch stops a walker");
                    if(plan.hasStairs){
                        var loader=Walker(new Vector3(0,(float)plan.bayFloor+.05f,(float)(plan.bayAft+plan.bayFront)*.5f));
                        Check(Follow(wideOpen,loader,out where,new Vector2(0,(float)plan.stairFootZ+.5f),new Vector2((float)plan.stairX,(float)plan.stairFootZ+.5f),new Vector2((float)plan.stairX,(float)plan.stairTopZ-1))&&Math.Abs(loader.pose.y-way.topY)<.5,(byHand?"Hand built":brief)+": up the bay ramp onto the deck "+where);
                    }
                    craft.screenReadings=null;craft.RefreshShipScreens();
                    if(byHand||brief.StartsWith("fighter/small",StringComparison.Ordinal)||brief.StartsWith("warship/large",StringComparison.Ordinal)){
                        string shot=byHand?"hand_built":"random_"+brief.Split('/')[0];if(byHand)Shot(shot,new Vector3(17,9,22),new Vector3(0,-3.5f,0),45);
                        table.gameObject.SetActive(false);
                        Shot(shot+"_pilot",craft.PilotLocalEye,craft.PilotLocalEye+new Vector3(0,-.25f,1),80);
                        Shot(shot+"_inside",new Vector3(.2f,(float)way.topY+1.65f,(float)way.innerZ+.6f),new Vector3(0,(float)way.topY+1.1f,(float)plan.pilotExit.z),75);
                        table.gameObject.SetActive(true);
                    }
                }
                {var back2=ShipModules.Starter(ship.owner);back2.id=ship.id;back2.Redesign("warship/small/exotic/1");Check(back2.Redesign("starter")&&back2.blueprint.stock==ShipDesigns.StockVersion,"The starting ship can be put back");
                    craft.SetAssembly(back2);Check(craft.hatches.Count==4&&Mathf.Abs(craft.ShipThrustScale-1)<.001f,"And the craft is the starting ship again");}
                // After dark: moonlight only, cabin in night mode, floodlights on over flat ground.
                var ground=GameObject.CreatePrimitive(PrimitiveType.Plane);objects.Add(ground);SceneManager.MoveGameObjectToScene(ground,scene);
                ground.transform.position=craft.hull.transform.TransformPoint(new Vector3(0,(float)craft.assembly.Access.footY,0));ground.transform.localScale=Vector3.one*40;
                var soil=new Material(craft.steel);objects.Add(soil);soil.SetColor("_BaseColor",new Color(.28f,.22f,.17f));soil.SetFloat("_Metallic",0);soil.SetFloat("_Smoothness",.1f);HDMaterial.ValidateMaterial(soil);ground.GetComponent<Renderer>().sharedMaterial=soil;
                sun.intensity=900;sun.color=new Color(.47f,.64f,1);Shader.SetGlobalVector("_PlanetSkyAmbient",Vector4.zero);
                PlanetLighting.Night=1;craft.ExternalLights=false;craft.PresentShipLighting();
                Shot("night_dark",new Vector3(30,6,42),new Vector3(0,-4,6),52);
                craft.ExternalLights=true;craft.PresentShipLighting();craft.screenReadings=null;craft.RefreshShipScreens();
                Shot("night_lights",new Vector3(30,6,42),new Vector3(0,-4,6),52);
                Shot("night_ahead",new Vector3(0,26,-34),new Vector3(0,-8,70),62);
                Shot("night_pilot",craft.PilotLocalEye,craft.PilotLocalEye+new Vector3(0,-.2f,1),75);
                Shot("night_corridor",new Vector3(.3f,eye,-1),new Vector3(0,floor+1.1f,9),72);
                Shot("night_flightdeck",new Vector3(.4f,eye+.3f,7.8f),new Vector3(0,floor+1,13.5f),90);
            }catch(Exception e){failures.Add(e.ToString());}
            finally{
                RenderTexture.active=previous;PlanetLighting.Night=0;if(craft!=null)craft.active=false;
                if(craft!=null){craft.DisposeInterior();ArmyLifetime.Destroy(craft.steel);ArmyLifetime.Destroy(craft.glass);ArmyLifetime.Destroy(craft.engine);}
                EditorSceneManager.ClosePreviewScene(scene);foreach(var o in objects)if(o!=null)UnityEngine.Object.DestroyImmediate(o);
                var lines=new List<string>{failures.Count==0?"PASS":"FAIL"};foreach(var f in failures)lines.Add("FAILED "+f);foreach(var c in checks)lines.Add("ok "+c);
                File.WriteAllLines(folder+"/game.txt",lines);
                if(Application.isBatchMode)EditorApplication.Exit(failures.Count==0?0:1);
            }
        }
    }
}
#endif
