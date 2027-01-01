#if UNITY_EDITOR
using System;
using MassiveArmy.Networking;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using MassiveArmy.Industrial;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.SceneManagement;
namespace MassiveArmy.Planetary {
    public sealed partial class PlanetSpacecraft {
        // Visual-only fixture that runs the production module and hull builders.
        PlanetSpacecraft(Transform parent){
            pose=new SpacePose{rotation=Quaternion.identity};
            hull=new GameObject("Hull review ship");hull.transform.SetParent(parent,false);var shader=Shader.Find("HDRP/Lit");steel=new Material(shader);steel.SetColor("_BaseColor",new Color(.13f,.128f,.125f));glass=new Material(shader);glass.SetColor("_BaseColor",new Color(.02f,.32f,.48f));engine=new Material(shader);HDMaterial.ValidateMaterial(steel);BuildInterior();
        }
        /// <summary>Unity -batchmode -executeMethod MassiveArmy.Planetary.PlanetSpacecraft.ReviewHull -quit</summary>
        public static void ReviewHull()=>ShipHullReview.Run();

        static class ShipHullReview {
            const string Folder="TestResults/ShipHull";
            [Serializable] sealed class Report {public string result="PASS";public List<string> checks=new List<string>(),failures=new List<string>(),measurements=new List<string>();}
            static Report report;
            static void Check(bool valid,string label){(valid?report.checks:report.failures).Add(label);if(!valid)report.result="FAIL";}
            /// <summary>Hull parts swap on their sockets, weigh nothing and respect side modules.</summary>
        static void HullPartRules(Action<bool,string> check){
            var world=new IndustrialWorld{creativeMode=true,multiplayer=new SurvivalSessionState()};var actor=world.Register(1,new FramePose{body=1,y=10000});
            var ship=ShipModules.Starter(actor.id);world.ships.Add(ship);long root=ship.modules[0].id;double mass=ship.Mass;
            string Error(string kind,long source,string socket,string definition,string pin)=>world.ShipCommandError(actor.id,new IndustrialCommand{kind=kind,source=source,item=socket,definition=definition,operationRole=pin});
            var saucer=ship.modules.Find(m=>m.definition=="saucer-port");
            check(Error("ship-place",root,"flank--1","wing-port","mount")!=null,"An occupied flank rejects a second hull part");
            check(Error("ship-remove",saucer.id,null,null,null)==null,"A fitted hull part can be recovered");ship.modules.Remove(saucer);
            check(Error("ship-place",root,"flank--1","wing-port","mount")==null,"A wing fits the freed flank");
            check(Error("ship-place",root,"flank--1","wing-starboard","mount")!=null,"Hull parts keep to their own side");
            var wing=ShipModules.Add(ship,root,"flank--1","wing-port","mount");
            check(Error("ship-place",root,"engineering","engineering","aft")!=null,"A side module cannot be built through the port wing");
            ship.modules.Remove(wing);ShipModules.Add(ship,root,"engineering","engineering","aft");
            check(Error("ship-place",root,"flank--1","wing-port","mount")!=null,"The port wing needs the side socket clear");
            check(Error("ship-place",root,"flank--1","saucer-port","mount")==null,"The saucer passes over a side module");
            check(Math.Abs(ship.Mass-mass-ShipModules.Definitions["engineering"].mass)<.5,"Hull parts add no mass");
        }
        static void AtmosphereCompiles(){
                var shader=Resources.Load<Shader>("MassiveArmy/PlanetWeather");var material=new Material(shader);
                for(int pass=0;pass<material.passCount;pass++)ShaderUtil.CompilePass(material,pass,true);
                int errors=0;foreach(var message in ShaderUtil.GetShaderMessages(shader))if(message.severity==UnityEditor.Rendering.ShaderCompilerMessageSeverity.Error){errors++;UnityEngine.Debug.LogError("Shader error: "+message.message+" line "+message.line);}
                Check(errors==0,"atmosphere shader compiles ("+errors+" errors)");UnityEngine.Object.DestroyImmediate(material);
            }

            public static void Run(){
                report=new Report();Directory.CreateDirectory(Folder);
                var scene=EditorSceneManager.NewPreviewScene();var objects=new List<UnityEngine.Object>();var previous=RenderTexture.active;PlanetSpacecraft craft=null;
                try{
                    GameObject Make(string name){var go=new GameObject(name);SceneManager.MoveGameObjectToScene(go,scene);objects.Add(go);return go;}
                    craft=new PlanetSpacecraft(Make("Review root").transform);
                    var starter=craft.Assembly;AtmosphereCompiles();
                    Check(starter!=null&&craft.hullMeshes[0]!=null,"Starter ship builds an exterior hull");
                    Measure(starter,"starter");
                    long bytes=0;foreach(var mesh in craft.hullMeshes)bytes+=UnityEngine.Profiling.Profiler.GetRuntimeMemorySizeLong(mesh);
                    report.measurements.Add($"starter hull meshes, all levels: {bytes/1048576f:0.00} MiB reported by the Unity profiler");
                    Geometry(starter,"starter",craft.hullMeshes[0]);

                    var camera=Make("Review camera").AddComponent<Camera>();camera.enabled=false;camera.scene=scene;camera.nearClipPlane=.2f;camera.farClipPlane=4000;
                    var hd=camera.gameObject.AddComponent<HDAdditionalCameraData>();hd.clearColorMode=HDAdditionalCameraData.ClearColorMode.Color;hd.backgroundColorHDR=new Color(.012f,.018f,.03f);hd.antialiasing=HDAdditionalCameraData.AntialiasingMode.SubpixelMorphologicalAntiAliasing;
                    var profile=ScriptableObject.CreateInstance<VolumeProfile>();objects.Add(profile);var exposure=profile.Add<Exposure>();exposure.mode.Override(ExposureMode.Fixed);exposure.fixedExposure.Override(12.5f);
                    profile.Add<Tonemapping>().mode.Override(TonemappingMode.ACES);profile.Add<VisualEnvironment>().skyType.Override(0);profile.Add<Fog>().enabled.Override(false);
                    var volume=Make("Review volume").AddComponent<Volume>();volume.isGlobal=true;volume.priority=10000;volume.sharedProfile=profile;
                    var sun=Make("Review sun").AddComponent<Light>();sun.type=LightType.Directional;var sunData=sun.gameObject.AddComponent<HDAdditionalLightData>();sun.lightUnit=LightUnit.Lux;sun.intensity=60000;sun.color=new Color(1,.95f,.88f);sun.shadows=LightShadows.Soft;sunData.EnableShadows(true);sun.transform.rotation=Quaternion.Euler(42,-142,0);
                    Shader.SetGlobalVector("_PlanetSkyAmbient",new Vector4(11000,15000,23000,0));Shader.SetGlobalVector("_PlanetSkyUp",Vector3.up);
                    var target=new RenderTexture(1600,1000,24,RenderTextureFormat.ARGB32){name="Hull review"};objects.Add(target);target.Create();
                    var image=new Texture2D(1600,1000,TextureFormat.RGB24,false);objects.Add(image);

                    void Shot(string name,Vector3 from,Vector3 to,float fov){
                        camera.fieldOfView=fov;camera.transform.position=from;camera.transform.LookAt(to);
                        // The game lights the two cabin lamps nearest the eye; do the same so exposure matches.
                        var nearest=new List<Light>(craft.cabinLights);nearest.Sort((a,b)=>(a.transform.position-from).sqrMagnitude.CompareTo((b.transform.position-from).sqrMagnitude));
                        for(int lamp=0;lamp<nearest.Count;lamp++)nearest[lamp].enabled=lamp<2&&(nearest[lamp].transform.position-from).sqrMagnitude<24*24;
                        for(int frame=0;frame<4;frame++)RenderPipeline.SubmitRenderRequest(camera,new RenderPipeline.StandardRequest{destination=target});
                        RenderTexture.active=target;image.ReadPixels(new Rect(0,0,1600,1000),0,0);image.Apply();File.WriteAllBytes(Folder+"/"+name+".png",image.EncodeToPNG());
                    }
                    var table=NavigationTable(craft,objects);
                    Shot("three_quarter",new Vector3(98,60,120),new Vector3(0,-2,2),38);
                    Shot("rear_quarter",new Vector3(-90,46,-128),new Vector3(0,0,-4),38);
                    Shot("top",new Vector3(0,215,4),new Vector3(0,0,4.01f),34);
                    Shot("side",new Vector3(235,6,4),new Vector3(0,1,4),30);
                    Shot("front",new Vector3(0,14,215),new Vector3(0,1,0),30);
                    Shot("close",new Vector3(34,13,60),new Vector3(6,-1,26),48);
                    Shot("ramp",new Vector3(14,-4,-72),new Vector3(0,-1,-36),55);
                    Shot("cockpit",craft.PilotLocalEye,craft.PilotLocalEye+new Vector3(0,-.12f,1),70);
                    Shot("interior",new Vector3(1,-2.2f,-6),new Vector3(0,-2.6f,30),70);
                    Shot("navigation_table",table.position+new Vector3(3.2f,2.6f,4.2f),table.position+Vector3.down*.3f,60);
                    Shot("interior_corridor",new Vector3(2.2f,-2.2f,10.8f),new Vector3(-1,-2.6f,22),72);
                    Shot("interior_cockpit",new Vector3(5.2f,-1.6f,24),new Vector3(-2,-2.6f,35),72);
                    Shot("interior_wall",new Vector3(2,-2.3f,13),new Vector3(9,-2,18),68);
                    Shot("interior_hangar",new Vector3(-13,-1.5f,-27),new Vector3(10,-2,8),74);
                    Shot("distant",new Vector3(420,230,520),Vector3.zero,30);

                    // Same interior frame with the hull hidden, to separate hull effects from existing shading.
                    var hullRenderers=craft.modularRoot.GetComponentsInChildren<Renderer>();
                    foreach(var renderer in hullRenderers)if(renderer.name.StartsWith("Exterior hull",StringComparison.Ordinal))renderer.forceRenderingOff=true;
                    Shot("interior_without_hull",new Vector3(1,-2.2f,-6),new Vector3(0,-2.6f,30),70);
                    foreach(var renderer in hullRenderers)renderer.forceRenderingOff=false;
                    sun.transform.rotation=Quaternion.Euler(32,24,0);Shot("aft_lit",new Vector3(-62,30,-128),new Vector3(0,0,-14),38);sun.transform.rotation=Quaternion.Euler(42,-142,0);

                    var variant=ShipModules.Starter(1);
                    var port=ShipModules.Add(variant,variant.modules[0].id,"engineering","engineering","aft");variant.UpdatePower();
                    craft.SetAssembly(variant);Measure(variant,"port engineering");Geometry(variant,"port engineering",craft.hullMeshes[0]);
                    Shot("variant_engineering",new Vector3(-105,62,105),new Vector3(-4,-2,-2),38);

                    HullPartRules(Check);
                    var winged=ShipModules.Starter(1);winged.modules.RemoveAll(m=>ShipModules.Definitions[m.definition].fairing);
                    foreach(int side in new[]{-1,1}){string hand=side<0?"port":"starboard";
                        ShipModules.Add(winged,winged.modules[0].id,"flank-"+side,"wing-"+hand,"mount");ShipModules.Add(winged,winged.modules[0].id,"crown-"+side,"fin-"+hand,"mount");}
                    winged.UpdatePower();craft.SetAssembly(winged);Measure(winged,"wings and fins");Geometry(winged,"wings and fins",craft.hullMeshes[0]);
                    Shot("variant_wings",new Vector3(-105,62,105),new Vector3(-4,-2,-2),38);
                    var longer=ShipModules.Starter(1);
                    var cockpit=longer.modules.Find(m=>m.definition=="cockpit");longer.modules.Remove(cockpit);
                    var corridor=longer.modules.Find(m=>m.definition=="corridor");
                    var extra=ShipModules.Add(longer,corridor.id,"forward","corridor","aft");ShipModules.Add(longer,extra.id,"forward","cockpit","aft");longer.modules.RemoveAll(m=>m.definition=="main-engine"&&m.pose.x<0);longer.UpdatePower();
                    craft.SetAssembly(longer);Measure(longer,"long neck, one drive");Geometry(longer,"long neck, one drive",craft.hullMeshes[0]);
                    Shot("variant_long",new Vector3(105,66,130),new Vector3(0,-2,6),40);
                }catch(Exception e){report.failures.Add(e.ToString());report.result="FAIL";}
                finally{
                    RenderTexture.active=previous;
                    if(craft!=null){craft.DisposeInterior();ArmyLifetime.Destroy(craft.steel);ArmyLifetime.Destroy(craft.glass);ArmyLifetime.Destroy(craft.engine);}
                    EditorSceneManager.ClosePreviewScene(scene);foreach(var o in objects)if(o!=null)UnityEngine.Object.DestroyImmediate(o);
                    File.WriteAllText(Folder+"/review.json",JsonUtility.ToJson(report,true));
                    UnityEngine.Debug.Log("Ship hull review "+report.result+"\n"+JsonUtility.ToJson(report,true));
                    if(Application.isBatchMode)EditorApplication.Exit(report.result=="PASS"?0:1);
                }
            }

            // The game adds this once its UI and galaxy exist; the fixture has neither, so it
            // places the same prefab at the same pose to show it with the rest of the ship.
            static Transform NavigationTable(PlanetSpacecraft craft,List<UnityEngine.Object> objects){
                var table=UnityEngine.Object.Instantiate(Resources.Load<GameObject>("MassiveArmy/HolographicNavigationTable"),craft.hull.transform,false).transform;
                table.localRotation=craft.PilotLocalRotation;table.localPosition=craft.NavigationTablePosition();
                var hologram=new Material(Resources.Load<Shader>("MassiveArmy/NavigationHologram"));objects.Add(hologram);
                int parts=0;Mesh disc=null;
                foreach(Transform part in table){var renderer=part.GetComponent<MeshRenderer>();if(renderer==null)continue;bool projected=part.name.StartsWith("Projection ",StringComparison.Ordinal);renderer.sharedMaterial=projected?hologram:craft.steel;parts++;
                    if(craft.HasDressedBridge){ShipNavigationStation.FitDressedBridge(part,renderer,projected,ref disc);}}
                if(disc!=null)objects.Add(disc);
                var room=craft.PilotModule;var local=Quaternion.Euler(0,-room.pose.yaw,0)*(table.localPosition-new Vector3((float)room.pose.x,(float)room.pose.y,(float)room.pose.z));
                var size=ShipModules.Definitions[room.definition];
                Check(parts>0&&Mathf.Abs(local.x)<size.width/2&&Mathf.Abs(local.y)<size.height/2&&Mathf.Abs(local.z)<size.depth/2,$"navigation table prefab sits inside the cockpit ({parts} parts)");
                return table;
            }

            static void Measure(ShipAssembly ship,string name){
                for(int lod=0;lod<ShipHullLibrary.Levels;lod++){
                    ShipHullLibrary.Build(ship,lod);// first call loads the catalogue
                    var times=new List<double>();Mesh mesh=null;
                    for(int i=0;i<20;i++){ArmyLifetime.Destroy(mesh);var clock=Stopwatch.StartNew();mesh=ShipHullLibrary.Build(ship,lod);times.Add(clock.Elapsed.TotalMilliseconds);}
                    times.Sort();
                    report.measurements.Add($"{name} LOD{lod}: {mesh.triangles.Length/3} triangles, {mesh.vertexCount} vertices, build median {times[10]:0.00} ms / p95 {times[18]:0.00} ms (editor)");
                    ArmyLifetime.Destroy(mesh);
                }
            }

            static void Geometry(ShipAssembly ship,string name,Mesh mesh){
                var v=mesh.vertices;var n=mesh.normals;var t=mesh.triangles;
                bool finite=true;foreach(var normal in n)if(!(normal.sqrMagnitude>.5f&&normal.sqrMagnitude<1.6f)){finite=false;break;}
                Check(finite,name+": every hull normal is usable");
                int inRoom=0,inRamp=0;float lowest=float.MaxValue;var offender="";
                for(int i=0;i<t.Length;i+=3){
                    Vector3 a=v[t[i]],b=v[t[i+1]],c=v[t[i+2]];
                    int steps=Mathf.Clamp(Mathf.CeilToInt(Mathf.Max((b-a).magnitude,(c-a).magnitude)/.6f),1,40);
                    for(int x=0;x<=steps;x++)for(int y=0;x+y<=steps;y++){
                        var p=a+(b-a)*(x/(float)steps)+(c-a)*(y/(float)steps);
                        if(!(Mathf.Abs(p.x)>16&&Mathf.Abs(p.x)<22&&p.z>-6&&p.z<2))lowest=Mathf.Min(lowest,p.y);// landing gear reaches the ground by design
                        if(Mathf.Abs(p.x)<6.4f&&p.y>-4+(p.z+38)*4/14-.1f&&p.y<4.6f&&p.z<-38.6f&&p.z>-52)inRamp++;
                        foreach(var m in ship.modules){
                            var d=ShipModules.Definitions[m.definition];if(!d.room)continue;
                            var local=Quaternion.Euler(0,-m.pose.yaw,0)*(p-new Vector3((float)m.pose.x,(float)m.pose.y,(float)m.pose.z));
                            if(Mathf.Abs(local.x)<d.width/2-.55f&&Mathf.Abs(local.y)<d.height/2-.55f&&Mathf.Abs(local.z)<d.depth/2-.55f){inRoom++;if(offender.Length==0)offender=$" first in {m.definition} at {local}";}
                        }
                    }
                }
                Check(inRoom==0,name+": no hull surface inside a habitable room"+(inRoom>0?$" ({inRoom} samples{offender})":""));
                Check(inRamp==0,name+": rear hatch and boarding ramp stay clear"+(inRamp>0?$" ({inRamp} samples)":""));
                Check(lowest>-6.3f,name+$": belly stays above walking head height (lowest {lowest:0.00} m, ground -8 m)");

                var cockpit=ship.modules.Find(m=>m.definition=="cockpit");if(cockpit==null)return;
                Walk(ship,cockpit,name);
                var eye=PilotEyeInShip(cockpit);var q=Quaternion.Euler(0,cockpit.pose.yaw,0);int rays=0,level=0,blockedLevel=0,blocked=0;
                for(int x=-5;x<=5;x++)for(int y=0;y<=10;y++){
                    var through=ShipModulePointStatic(cockpit,ShipModules.P(x,-2.6+y*.5,8.25));var dir=(through-eye).normalized;bool hit=false;
                    for(int i=0;i<t.Length&&!hit;i+=3)hit=Ray(eye,dir,v[t[i]],v[t[i+1]],v[t[i+2]],(through-eye).magnitude+.05f);
                    rays++;if(hit)blocked++;if(through.y>=eye.y-1){level++;if(hit)blockedLevel++;}
                }
                Check(blockedLevel==0,name+$": pilot view at and near eye level is unobstructed ({blockedLevel}/{level} rays)");
                var dressing=ShipHullLibrary.Build(ship,0,ShipHullLibrary.Interior);
                Check(dressing!=null,name+": interior dressing builds");
                if(dressing!=null){
                    var dv=dressing.vertices;var dt=dressing.triangles;int hidden=0;
                    for(int x=-5;x<=5;x++)for(int y=0;y<=10;y++){
                        var through=ShipModulePointStatic(cockpit,ShipModules.P(x,-2.6+y*.5,8.25));if(through.y<eye.y-1)continue;
                        var dir=(through-eye).normalized;
                        for(int i=0;i<dt.Length;i+=3)if(RayBefore(eye,dir,dv[dt[i]],dv[dt[i+1]],dv[dt[i+2]],(through-eye).magnitude-.3f)){hidden++;break;}
                    }
                    Check(hidden==0,name+$": interior dressing leaves the pilot's view clear ({hidden} rays blocked)");
                    report.measurements.Add($"{name}: interior dressing {dt.Length/3} triangles, {dv.Length} vertices");
                    ArmyLifetime.Destroy(dressing);
                }
                report.measurements.Add($"{name}: hull covers {blocked*100f/rays:0.0}% of the whole windshield sample grid (own nose, below the sill line)");
            }
            // Walks the server's own contacts into the curved window and along the way past the table.
            static void Walk(ShipAssembly ship,ShipModuleRecord cockpit,string name){
                var state=new SurvivalShipState{pose=new FramePose(),rotationW=1};
                var model=new Networking.SurvivalShipInteriorModel(ship,state);
                float Forward(float x,float from){
                    var start=ShipModules.Transform(cockpit.pose,ShipModules.P(x,-2.98,from));
                    var motion=new Networking.SurvivalMotion{pose=start,forwardZ=1,grounded=true};
                    for(int step=0;step<300;step++)Networking.SurvivalShipInteriorModel.Step(motion,new SurvivalInput{y=1,sequence=(uint)step},.05f,4,model);
                    return (float)(motion.pose.z-cockpit.pose.z);
                }
                var stops=new List<string>();bool held=true;
                foreach(float x in new[]{-7f,-4f,4f,7f}){
                    float z=Forward(x,0),glass=Mathf.Abs(x)>5.4f?Mathf.Lerp(7.15f,5.5f,(Mathf.Abs(x)-5.4f)/2.2f):Mathf.Lerp(8.05f,7.15f,(Mathf.Abs(x)-2.8f)/2.6f);
                    stops.Add($"x {x:0}: {z:0.00}/{glass:0.00}");held&=z<glass-.3f&&z>glass-2f;
                }
                Check(held,name+": walking stops just inside the curved window ("+string.Join(", ",stops)+")");
                Vector3 Go(string room,float x,float z,float dx,float dz){
                    var m=ship.modules.Find(n=>n.definition==room);var floor=-ShipModules.Definitions[room].height/2+.52;
                    var motion=new Networking.SurvivalMotion{pose=ShipModules.Transform(m.pose,ShipModules.P(x,floor,z)),forwardX=dx,forwardZ=dz,grounded=true};
                    for(int step=0;step<300;step++)Networking.SurvivalShipInteriorModel.Step(motion,new SurvivalInput{y=1,sequence=(uint)step},.05f,4,model);
                    return new Vector3((float)(motion.pose.x-m.pose.x),(float)motion.pose.y,(float)(motion.pose.z-m.pose.z));
                }
                void Stops(string room,float z,float wallX){
                    foreach(int side in new[]{-1,1}){
                        var end=Go(room,0,z,side,0);
                        Check(Mathf.Abs(end.x)<wallX&&Mathf.Abs(end.x)>wallX-1.6f,name+$": {room} wall holds at z {z:0} side {side} (stopped x {end.x:0.00}, wall {wallX:0.00})");
                    }
                }
                Stops("corridor",0,6);Stops("cockpit",-7,7.33f);Stops("hangar",20,22);
                var through=Go("corridor",3,-8,0,1);
                Check(through.z>8,name+$": the way from the hangar to the bridge is open (reached corridor z {through.z:0.00})");
                // A character saved before the reshape stood here, now beyond the window.
                FramePose At(string room,float x,float z){var m=ship.modules.Find(n=>n.definition==room);return ShipModules.Transform(m.pose,ShipModules.P(x,-ShipModules.Definitions[room].height/2+.55,z));}
                Check(!model.WithinWalls(At("cockpit",4.73f,7.63f))&&!model.WithinWalls(At("corridor",8,0))&&!model.WithinWalls(At("hangar",24,22)),name+": spots behind the new walls and window are refused");
                Check(model.WithinWalls(At("cockpit",4.73f,6.6f))&&model.WithinWalls(At("cockpit",1.8f,-3))&&model.WithinWalls(At("corridor",5,0))&&model.WithinWalls(At("hangar",16,-10))&&model.WithinWalls(At("hangar",8,0)),name+": the deck, pilot exit and passenger berths are accepted");
                float past=Forward(1.8f,-7f);
                Check(past>0,name+$": the way past the navigation table is open (reached z {past:0.00})");
            }
            static bool RayBefore(Vector3 origin,Vector3 dir,Vector3 a,Vector3 b,Vector3 c,float limit)=>Ray(origin,dir,a,b,c,.2f)&&!Ray(origin,dir,a,b,c,limit);
            static Vector3 ShipModulePointStatic(ShipModuleRecord m,FramePose p)=>Local(ShipModules.Transform(m.pose,p));
            static bool Ray(Vector3 origin,Vector3 dir,Vector3 a,Vector3 b,Vector3 c,float beyond){
                Vector3 e1=b-a,e2=c-a,p=Vector3.Cross(dir,e2);float det=Vector3.Dot(e1,p);if(Mathf.Abs(det)<1e-6f)return false;
                var s=origin-a;float u=Vector3.Dot(s,p)/det;if(u<0||u>1)return false;var r=Vector3.Cross(s,e1);float w=Vector3.Dot(dir,r)/det;if(w<0||u+w>1)return false;
                return Vector3.Dot(e2,r)/det>beyond;
            }
        }
    }
}
#endif
