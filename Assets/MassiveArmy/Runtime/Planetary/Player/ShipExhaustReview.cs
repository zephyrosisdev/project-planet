#if UNITY_EDITOR
using System;
using System.Collections.Generic;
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
        /// <summary>The throttle a real flight produces, then every kind of exhaust at several outputs.
        /// Unity -batchmode -executeMethod MassiveArmy.Planetary.PlanetSpacecraft.ReviewExhaust</summary>
        public static void ReviewExhaust(){
            const string folder="TestResults/ShipExhaust";Directory.CreateDirectory(folder);
            var checks=new List<string>();var failures=new List<string>();void Check(bool valid,string label)=>(valid?checks:failures).Add(label);
            var scene=EditorSceneManager.NewPreviewScene();var objects=new List<UnityEngine.Object>();var previous=RenderTexture.active;PlanetSpacecraft craft=null;
            try{
                ReviewThrottle(Check);
                GameObject Make(string name){var go=new GameObject(name);SceneManager.MoveGameObjectToScene(go,scene);objects.Add(go);return go;}
                craft=new PlanetSpacecraft(Make("Exhaust review").transform);
                var camera=Make("Camera").AddComponent<Camera>();camera.enabled=false;camera.scene=scene;camera.nearClipPlane=.1f;camera.farClipPlane=4000;
                var hd=camera.gameObject.AddComponent<HDAdditionalCameraData>();hd.clearColorMode=HDAdditionalCameraData.ClearColorMode.Color;hd.antialiasing=HDAdditionalCameraData.AntialiasingMode.SubpixelMorphologicalAntiAliasing;
                var profile=ScriptableObject.CreateInstance<VolumeProfile>();objects.Add(profile);var exposure=profile.Add<Exposure>();exposure.mode.Override(ExposureMode.Fixed);exposure.fixedExposure.Override(12.5f);
                profile.Add<Tonemapping>().mode.Override(TonemappingMode.ACES);profile.Add<VisualEnvironment>().skyType.Override(0);profile.Add<Fog>().enabled.Override(false);
                var volume=Make("Volume").AddComponent<Volume>();volume.isGlobal=true;volume.priority=10000;volume.sharedProfile=profile;
                var sun=Make("Sun").AddComponent<Light>();sun.type=LightType.Directional;sun.gameObject.AddComponent<HDAdditionalLightData>();sun.lightUnit=LightUnit.Lux;sun.shadows=LightShadows.Soft;sun.transform.rotation=Quaternion.Euler(42,-142,0);
                var ground=GameObject.CreatePrimitive(PrimitiveType.Plane);objects.Add(ground);SceneManager.MoveGameObjectToScene(ground,scene);ground.transform.localScale=Vector3.one*60;
                var soil=new Material(craft.steel);objects.Add(soil);soil.SetColor("_BaseColor",new Color(.28f,.22f,.17f));soil.SetFloat("_Metallic",0);soil.SetFloat("_Smoothness",.1f);HDMaterial.ValidateMaterial(soil);ground.GetComponent<Renderer>().sharedMaterial=soil;ground.SetActive(false);
                var target=new RenderTexture(1600,900,24,RenderTextureFormat.ARGB32);objects.Add(target);target.Create();var image=new Texture2D(1600,900,TextureFormat.RGB24,false);objects.Add(image);
                void Light(bool day){sun.intensity=day?60000:700;sun.color=day?new Color(1,.95f,.88f):new Color(.47f,.64f,1);PlanetLighting.Night=day?0:1;
                    Shader.SetGlobalVector("_PlanetSkyAmbient",day?new Vector4(11000,15000,23000,0):Vector4.zero);Shader.SetGlobalVector("_PlanetSkyUp",Vector3.up);hd.backgroundColorHDR=day?new Color(.20f,.34f,.56f):new Color(.004f,.006f,.012f);craft.PresentShipLighting();}
                Color32[] Shot(string name,Vector3 from,Vector3 to,float fov){
                    camera.fieldOfView=fov;camera.transform.position=craft.hull.transform.TransformPoint(from);camera.transform.LookAt(craft.hull.transform.TransformPoint(to));
                    for(int f=0;f<3;f++)RenderPipeline.SubmitRenderRequest(camera,new RenderPipeline.StandardRequest{destination=target});
                    RenderTexture.active=target;image.ReadPixels(new Rect(0,0,1600,900),0,0);image.Apply();if(name!=null)File.WriteAllBytes(folder+"/"+name+".png",image.EncodeToPNG());return image.GetPixels32();
                }
                double Sum(Color32[] p){double s=0;foreach(var c in p)s+=c.r+c.g+c.b;return s/p.Length/3;}
                ShipAssembly Load(string design){var made=ShipModules.Starter(1);made.id=craft.assembly.id;if(!made.Redesign(design??"starter"))throw new Exception("Cannot build "+design);craft.SetAssembly(made);return made;}
                var starter=Load(null);var b=craft.GridBounds();
                var found=Exhausts(starter.Deck.grid);int engines=found.FindAll(e=>e.fuel>0).Count;
                Check(engines>0&&found.Exists(e=>e.fuel==0),$"The starting ship has {engines} engine nozzles and {found.Count-engines} jet nozzles");
                var astern=new Vector3(b.extents.x*1.5f,b.center.y+7,b.min.z-26);var stern=new Vector3(0,b.center.y,b.min.z-6);
                foreach(bool day in new[]{false,true}){
                    Light(day);double last=-1;
                    foreach(var (label,t) in new[]{("off",0f),("25",.25f),("65",.65f),("100",1f)}){
                        craft.ReviewBurn(new Vector3(0,0,t),Vector3.zero,day?.8f:0);
                        if(label=="off"){craft.Landed=true;for(int i=0;i<120;i++)craft.PresentExhaust(.05f);Check(!craft.exhaustRenderer.enabled,"A landed ship shows no exhaust");}
                        double light=Sum(Shot($"rocket_{(day?"day":"space")}_{label}",astern,stern,55));Check(light>last+.05,$"Rocket {(day?"by day":"in space")} at {label}: brighter than the step before ({light:0.0} after {last:0.0})");last=light;
                    }
                }
                Light(false);craft.ReviewBurn(new Vector3(0,0,1),Vector3.zero,0);
                Shot("rocket_side",new Vector3(70,8,b.min.z-12),new Vector3(0,b.center.y,b.min.z-8),50);
                Shot("rocket_close",new Vector3(5.5f,b.center.y+2,b.min.z-7),new Vector3(0,b.center.y,b.min.z+1),60);
                Shot("rocket_inside",new Vector3(0,b.center.y,b.min.z-14),new Vector3(0,b.center.y,b.min.z),70);
                Check(craft.exhausts.TrueForAll(e=>!e.lift||e.level<.01f),"Lift jets stay out when flying straight ahead");
                craft.ReviewBurn(new Vector3(.9f,.6f,-.9f),new Vector3(.8f,-.8f,0),0);Shot("jets",new Vector3(34,16,40),new Vector3(0,-3,0),48);
                Light(false);ground.SetActive(true);ground.transform.position=craft.hull.transform.TransformPoint(new Vector3(0,b.min.y-7,0));
                craft.ReviewBurn(new Vector3(0,1,.2f),Vector3.zero,1);Shot("takeoff_night",new Vector3(38,-6,-46),new Vector3(0,-6,0),52);
                {var jets=craft.exhausts.FindAll(e=>e.lift);Check(jets.Count==4&&jets.TrueForAll(e=>e.dir==Vector3.down&&e.level>.9f),$"{jets.Count} lift jets burn straight down in a climb");
                    Check(craft.exhausts.TrueForAll(e=>e.light<0||Vector3.Dot(craft.exhaustLights[e.light].dir,e.dir)>.9f),"No nozzle lights the ground the wrong way");}
                Light(true);Shot("takeoff_day",new Vector3(38,-6,-46),new Vector3(0,-6,0),52);ground.SetActive(false);
                foreach(var (name,design) in new[]{("ion","halo"),("fusion","cruiser")}){
                    var made=Load(ShipDesignCode.Write(ShipDesigns.Create(design)));b=craft.GridBounds();var list=craft.exhausts;int kind=name=="ion"?2:3;
                    Check(list.Exists(e=>e.fuel==kind),design+" has "+name+" exhausts");Check(list.Count<=MaxExhausts,$"{design}: {list.Count} nozzles fit the limit");
                    var middle=Vector3.zero;int n=0;float lowest=1e9f;foreach(var e in list)if(e.fuel==kind){middle+=e.at;n++;lowest=Mathf.Min(lowest,e.at.z);}middle/=Mathf.Max(1,n);middle.y+=(float)ShipDeck.OriginY;
                    foreach(float t in new[]{.25f,1f}){Light(false);craft.ReviewBurn(new Vector3(0,0,t),Vector3.zero,0);float far=name=="ion"?17:34;
                        Shot($"{name}_space_{t*100:0}",middle+new Vector3(far*.8f,far*.3f,-far),middle-Vector3.forward*far*.35f,55);}
                    Shot(name+"_close",middle+new Vector3(5,2.5f,-7)*(name=="ion"?.7f:1.5f),middle,60);
                    Light(true);craft.ReviewBurn(Vector3.forward,Vector3.zero,.8f);Shot(name+"_day_100",middle+new Vector3(20,8,-26),middle-Vector3.forward*6,55);
                }
                // What it costs: the same full-output view at 1440p with and without the exhaust.
                Load(null);b=craft.GridBounds();Light(false);
                var big=new RenderTexture(2560,1440,24,RenderTextureFormat.ARGB32);objects.Add(big);big.Create();var dot=new Texture2D(1,1,TextureFormat.RGB24,false);objects.Add(dot);
                foreach(var (view,from,to) in new[]{("28 m astern",new Vector3(12,b.center.y+7,b.min.z-26),stern),("inside the plume",new Vector3(0,b.center.y,b.min.z-9),new Vector3(0,b.center.y,b.min.z))}){
                    // One exhaust is lost in the noise of an editor render, so time a stack of them.
                    const int stack=24;craft.ReviewBurn(Vector3.forward,Vector3.zero,.8f);var copies=new List<Renderer>();
                    for(int i=0;i<stack;i++)copies.Add(UnityEngine.Object.Instantiate(craft.exhaustRenderer.gameObject,craft.exhaustRenderer.transform.parent).GetComponent<Renderer>());
                    foreach(var copy in copies)foreach(var l in copy.GetComponentsInChildren<Light>())l.enabled=false;
                    camera.transform.position=craft.hull.transform.TransformPoint(from);camera.transform.LookAt(craft.hull.transform.TransformPoint(to));camera.fieldOfView=60;
                    var gains=new List<double>();double first=0;
                    for(int i=0;i<26;i++){
                        foreach(var copy in copies)copy.enabled=i%2==1;var watch=System.Diagnostics.Stopwatch.StartNew();
                        RenderPipeline.SubmitRenderRequest(camera,new RenderPipeline.StandardRequest{destination=big});RenderTexture.active=big;dot.ReadPixels(new Rect(0,0,1,1),0,0);
                        double ms=watch.Elapsed.TotalMilliseconds;if(i%2==0)first=ms;else if(i>5)gains.Add((ms-first)/stack);
                    }
                    foreach(var copy in copies)UnityEngine.Object.DestroyImmediate(copy.gameObject);gains.Sort();
                    checks.Add($"COST {view}, 2560x1440, full output: median {gains[gains.Count/2]:0.00} ms, range {gains[0]:0.00} to {gains[gains.Count-1]:0.00}");
                }
            }catch(Exception e){failures.Add(e.ToString());}
            finally{
                RenderTexture.active=previous;PlanetLighting.Night=0;
                if(craft!=null){craft.DisposeInterior();ArmyLifetime.Destroy(craft.steel);ArmyLifetime.Destroy(craft.glass);ArmyLifetime.Destroy(craft.engine);}
                EditorSceneManager.ClosePreviewScene(scene);foreach(var o in objects)if(o!=null)UnityEngine.Object.DestroyImmediate(o);
                var lines=new List<string>{failures.Count==0?"PASS":"FAIL"};foreach(var f in failures)lines.Add("FAILED "+f);foreach(var c in checks)lines.Add("ok "+c);File.WriteAllLines(folder+"/review.txt",lines);
                if(Application.isBatchMode)EditorApplication.Exit(failures.Count==0?0:1);
            }
        }
        /// <summary>Flies the simulated ship and reads back what its engines were doing.</summary>
        static ShipAssembly Fitted(){var made=ShipModules.Starter(1);if(!made.Redesign("starter"))made.Refit();return made;}
        static void ReviewThrottle(Action<bool,string> Check){
            var body=ScriptableObject.CreateInstance<PlanetDefinition>();body.radius=120000;body.terrainHeight=1800;
            using(var ship=new PlanetSpacecraft(body,Fitted(),(a,b,q)=>true)){
                PlanetShipSimulationSnapshot Fly(bool assist,Vector3 thrust,Vector3 turn,bool boost,int steps=1,bool brake=false,Vector3 speed=default){
                    ship.RestoreSimulation(new PlanetShipSimulationSnapshot{assist=assist,pose=new SpacePose{position=new Double3(0,200000,0),rotation=Quaternion.identity,linearVelocity=new Double3(speed)}});
                    for(int i=0;i<steps;i++)ship.StepSimulation(1f/30,thrust,turn,brake,boost,false,false,false);return ship.CaptureSimulation();
                }
                Fly(false,Vector3.forward,default,true);Check(ship.Throttle==1,$"Boost runs the engines at full output ({ship.Throttle:0.00})");
                Fly(false,Vector3.forward,default,false);Check(Mathf.Abs(ship.Throttle-.65f)<.01f,$"Normal thrust runs them at 65% ({ship.Throttle:0.00})");
                Fly(false,default,default,false);Check(ship.burnMove==Vector3.zero&&ship.burnTurn==Vector3.zero,"Drifting uses nothing");
                Fly(true,default,default,false,1,false,Vector3.forward*100);Check(ship.burnMove.z<-.2f&&ship.Throttle==0,$"Letting go under flight assist fires the braking jets ({ship.burnMove.z:0.00})");
                Fly(false,default,default,false,1,true,Vector3.right*100);Check(ship.burnMove.x<-.5f,$"The brake fires against the drift ({ship.burnMove.x:0.00})");
                var state=Fly(false,default,Vector3.up,false);Check(ship.burnTurn.y>.5f,$"Turning fires the jets ({ship.burnTurn.y:0.00})");
                float side=0;foreach(var e in Exhausts(ship.assembly.Deck.grid))if(e.fuel==0)side+=ExhaustDemand(e,Vector3.zero,ship.burnTurn)*Vector3.Dot(e.lever,Vector3.up);Check(side>0,"The jets that fire are the ones that turn it that way");
                ship.RestoreSimulation(JsonUtility.FromJson<PlanetShipSimulationSnapshot>(JsonUtility.ToJson(state)));Check(ship.burnTurn.y>.5f,"Other players receive it with the ship");
                state.landed=true;ship.RestoreSimulation(state);ship.StepSimulation(1f/30,Vector3.forward,default,false,true,false,false,false);Check(ship.Throttle==0&&ship.burnMove==Vector3.zero,"Landed engines are off");
                float worst=0;var rng=new System.Random(4);
                for(int i=0;i<500;i++){Vector3 R()=>new Vector3((float)rng.NextDouble()*2-1,(float)rng.NextDouble()*2-1,(float)rng.NextDouble()*2-1);var m=R();var t=R();UnpackBurn(PackBurn(m,t),out var m2,out var t2);for(int k=0;k<3;k++)worst=Mathf.Max(worst,Mathf.Max(Mathf.Abs(m[k]-m2[k]),Mathf.Abs(t[k]-t2[k])));}
                Check(worst<=.034f&&PackBurn(default,default)==0,$"The packed throttle is within {worst*100:0.0}%");
            }
            UnityEngine.Object.DestroyImmediate(body);
        }
    }
}
#endif
