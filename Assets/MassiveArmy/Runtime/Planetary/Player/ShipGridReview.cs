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
    /// <summary>Renders the demonstration designs. Menu: Massive Army/Ship grid. Batch:
    /// -executeMethod MassiveArmy.Planetary.ShipGridReview.Run -quit</summary>
    public static class ShipGridReview {
        const string Folder="TestResults/ShipGrid";
        [Serializable] sealed class Report {public string result="PASS";public List<string> checks=new List<string>(),failures=new List<string>(),measurements=new List<string>();}

        static Material Hull(){
            var shader=Resources.Load<Shader>("MassiveArmy/ShipArt/ShipHull");
            var material=new Material(shader){hideFlags=HideFlags.DontSave};
            PlanetSpacecraft.PaintGridHull(material);
            return material;
        }
        static Material Glass(){
            var material=new Material(Shader.Find("HDRP/Lit")){hideFlags=HideFlags.DontSave};
            material.SetFloat("_SurfaceType",1);material.SetColor("_BaseColor",new Color(.02f,.038f,.05f,.3f));
            material.SetFloat("_Smoothness",.92f);material.SetFloat("_Metallic",0);HDMaterial.ValidateMaterial(material);return material;
        }
        static GameObject Spawn(ShipGridMesh.Result meshes,string name,Material hull,Material glass,Func<string,GameObject> make){
            var root=make(name);
            void Add(Mesh mesh,Material material,bool shadows){
                var child=make(mesh.name);child.transform.SetParent(root.transform,false);
                child.AddComponent<MeshFilter>().sharedMesh=mesh;var renderer=child.AddComponent<MeshRenderer>();renderer.sharedMaterial=material;
                renderer.shadowCastingMode=shadows?ShadowCastingMode.On:ShadowCastingMode.Off;
            }
            foreach(var mesh in meshes.solid)Add(mesh,hull,true);
            foreach(var mesh in meshes.glass)Add(mesh,glass,false);
            return root;
        }

        [MenuItem("Massive Army/Ship grid/Show demo fleet in scene")]
        public static void ShowFleet(){
            var hull=Hull();var glass=Glass();float x=0;
            foreach(var name in ShipDesigns.Names){
                var root=Spawn(ShipGridMesh.Build(new ShipGrid(ShipDesigns.Create(name))),"Demo "+name,hull,glass,n=>new GameObject(n){hideFlags=HideFlags.DontSave});
                root.transform.position=new Vector3(x,0,0);x+=70;
            }
        }

        [MenuItem("Massive Army/Ship grid/Render review")]
        public static void Run(){
            var fleet=new List<(string,ShipBlueprint)>();foreach(var name in ShipDesigns.Names)fleet.Add((name,ShipDesigns.Create(name)));
            Review(Folder,fleet,false);
        }
        /// <summary>One picture of each role in each style, for judging the generator by eye. -shipSeed picks another set.</summary>
        [MenuItem("Massive Army/Ship grid/Render random ships")]
        public static void RunRandom(){
            var arguments=Environment.GetCommandLineArgs();int at=Array.IndexOf(arguments,"-shipSeed"),seed=at>=0?int.Parse(arguments[at+1]):1;
            var fleet=new List<(string,ShipBlueprint)>();int n=0;
            foreach(ShipRole role in Enum.GetValues(typeof(ShipRole)))foreach(ShipStyle style in Enum.GetValues(typeof(ShipStyle))){
                var brief=new ShipBrief(role,(ShipSize)(n++*2%3),style,seed);fleet.Add((brief.ToString().Replace('/','-'),ShipGenerator.Create(brief)));
            }
            Review("TestResults/RandomShips",fleet,true);
        }
        static void Review(string Folder,List<(string name,ShipBlueprint design)> fleet,bool sheet){
            var report=new Report();Directory.CreateDirectory(Folder);
            void Check(bool valid,string label){(valid?report.checks:report.failures).Add(label);if(!valid)report.result="FAIL";}
            var scene=EditorSceneManager.NewPreviewScene();var objects=new List<UnityEngine.Object>();var previous=RenderTexture.active;
            try{
                GameObject Make(string name){var go=new GameObject(name);SceneManager.MoveGameObjectToScene(go,scene);objects.Add(go);return go;}
                var hull=Hull();var glass=Glass();objects.Add(hull);objects.Add(glass);
                var camera=Make("Review camera").AddComponent<Camera>();camera.enabled=false;camera.scene=scene;camera.nearClipPlane=.1f;camera.farClipPlane=4000;
                var hd=camera.gameObject.AddComponent<HDAdditionalCameraData>();hd.clearColorMode=HDAdditionalCameraData.ClearColorMode.Color;hd.backgroundColorHDR=new Color(.012f,.018f,.03f);hd.antialiasing=HDAdditionalCameraData.AntialiasingMode.SubpixelMorphologicalAntiAliasing;
                var profile=ScriptableObject.CreateInstance<VolumeProfile>();objects.Add(profile);var exposure=profile.Add<Exposure>();exposure.mode.Override(ExposureMode.Fixed);exposure.fixedExposure.Override(12.5f);
                profile.Add<Tonemapping>().mode.Override(TonemappingMode.ACES);profile.Add<VisualEnvironment>().skyType.Override(0);profile.Add<Fog>().enabled.Override(false);
                var volume=Make("Review volume").AddComponent<Volume>();volume.isGlobal=true;volume.priority=10000;volume.sharedProfile=profile;
                var sun=Make("Review sun").AddComponent<Light>();sun.type=LightType.Directional;var sunData=sun.gameObject.AddComponent<HDAdditionalLightData>();sun.lightUnit=LightUnit.Lux;sun.intensity=60000;sun.color=new Color(1,.93f,.84f);sun.shadows=LightShadows.Soft;sunData.EnableShadows(true);sun.transform.rotation=Quaternion.Euler(40,-140,0);
                var fill=Make("Review fill").AddComponent<Light>();fill.type=LightType.Directional;fill.gameObject.AddComponent<HDAdditionalLightData>();fill.lightUnit=LightUnit.Lux;fill.intensity=9000;fill.color=new Color(.6f,.72f,1);fill.shadows=LightShadows.None;fill.transform.rotation=Quaternion.Euler(12,48,0);
                Shader.SetGlobalVector("_PlanetSkyAmbient",new Vector4(11000,15000,23000,0));Shader.SetGlobalVector("_PlanetSkyUp",Vector3.up);
                var target=new RenderTexture(1600,1000,24,RenderTextureFormat.ARGB32){name="Grid review"};objects.Add(target);target.Create();
                var image=new Texture2D(1600,1000,TextureFormat.RGB24,false);objects.Add(image);
                var lamps=new List<Light>();

                void Shot(string name,Vector3 from,Vector3 to,float fov){
                    camera.fieldOfView=fov;camera.transform.position=from;camera.transform.LookAt(to);
                    for(int frame=0;frame<4;frame++)RenderPipeline.SubmitRenderRequest(camera,new RenderPipeline.StandardRequest{destination=target});
                    RenderTexture.active=target;image.ReadPixels(new Rect(0,0,1600,1000),0,0);image.Apply();File.WriteAllBytes(Folder+"/"+name+".png",image.EncodeToPNG());
                }
                void Lamps(ShipGrid grid){
                    foreach(var lamp in lamps)UnityEngine.Object.DestroyImmediate(lamp.gameObject);lamps.Clear();
                    foreach(var part in grid.blueprint.parts){
                        if(ShipParts.Find(part.part).kind!=ShipPartKind.Room||lamps.Count>=24||part.cell.x<-1||part.cell.x>1)continue;
                        var light=Make("Cabin lamp").AddComponent<Light>();light.type=LightType.Point;var data=light.gameObject.AddComponent<HDAdditionalLightData>();
                        light.transform.position=new Vector3(part.cell.x,part.cell.y,part.cell.z)*3+Vector3.up*.7f;light.color=new Color(1,.8f,.6f);light.range=4.5f;light.lightUnit=LightUnit.Lumen;light.intensity=9000;lamps.Add(light);
                    }
                }
                Bounds Extent(ShipGridMesh.Result meshes){var b=meshes.solid[0].bounds;foreach(var m in meshes.solid)b.Encapsulate(m.bounds);return b;}
                void Around(string name,Bounds b,Vector3 direction,float fov=34){
                    float distance=b.extents.magnitude/Mathf.Sin(fov*.5f*Mathf.Deg2Rad)*.82f;
                    Shot(name,b.center+direction.normalized*distance,b.center,fov);
                }

                foreach(var (name,design) in fleet){
                    var grid=new ShipGrid(design);var problems=grid.Problems();
                    Check(problems.Count==0,name+": passes the construction rules "+string.Join("; ",problems));
                    var watch=System.Diagnostics.Stopwatch.StartNew();var meshes=ShipGridMesh.Build(grid);watch.Stop();
                    var far=ShipGridMesh.Build(grid,1);
                    Check(meshes.solid.Count>0&&far.triangles<meshes.triangles,name+": both levels of detail build");
                    report.measurements.Add($"{name}: {grid.blueprint.parts.Count} parts, {meshes.triangles} triangles ({far.triangles} at distance), {meshes.solid.Count+meshes.glass.Count} draws, {watch.Elapsed.TotalMilliseconds:0.0} ms to build once (editor)");
                    foreach(var part in grid.blueprint.parts)if(!ShipGridMesh.Has(part.part))Check(false,name+": the kit has no mesh for "+part.part);
                    if(meshes.triangles>300000&&!sheet){
                        // Over budget: say which parts spend it.
                        var spend=new Dictionary<string,(int count,int triangles)>();
                        foreach(var kind in new HashSet<string>(grid.blueprint.parts.ConvertAll(q=>q.part))){var alone=ShipGridMesh.Build(grid,0,int.MaxValue,q=>q.part==kind);spend[kind]=(grid.blueprint.parts.FindAll(q=>q.part==kind).Count,alone.triangles);foreach(var mesh in alone.solid)UnityEngine.Object.DestroyImmediate(mesh);foreach(var mesh in alone.glass)UnityEngine.Object.DestroyImmediate(mesh);}
                        var order=new List<string>(spend.Keys);order.Sort((x,y)=>spend[y].triangles.CompareTo(spend[x].triangles));
                        report.measurements.Add(name+" spends: "+string.Join(", ",order.GetRange(0,Math.Min(9,order.Count)).ConvertAll(k=>$"{k} x{spend[k].count} {spend[k].triangles}")));
                    }
                    PlanetSpacecraft.MarkGridHull(hull,grid,0);var root=Spawn(meshes,name,hull,glass,Make);Lamps(grid);var bounds=Extent(meshes);
                    Around(name,bounds,new Vector3(.9f,.62f,1));
                    if(sheet){Around(name+"_rear",bounds,new Vector3(-.8f,.45f,-1));root.SetActive(false);UnityEngine.Object.DestroyImmediate(root);foreach(var mesh in meshes.solid)UnityEngine.Object.DestroyImmediate(mesh);foreach(var mesh in meshes.glass)UnityEngine.Object.DestroyImmediate(mesh);continue;}
                    Around(name+"_rear",bounds,new Vector3(-.8f,.45f,-1));
                    Around(name+"_top",bounds,new Vector3(0,1,.001f),30);
                    if(name=="cruiser"){Shot("cruiser_command",new Vector3(0,3.45f,-3.1f),new Vector3(0,3.1f,6),70);Around("cruiser_guns",new Bounds(new Vector3(3,3,3),Vector3.one*7),new Vector3(.8f,.5f,1));Around("cruiser_stern",new Bounds(new Vector3(0,0,-29),Vector3.one*18),new Vector3(-.7f,.35f,-1));Around("cruiser_bow",new Bounds(new Vector3(0,0,21),Vector3.one*14),new Vector3(.7f,-.25f,1));}
                    root.SetActive(false);
                    if(name=="explorer"){
                        var cut=ShipGridMesh.Build(grid,0,true);var open=Spawn(cut,"cutaway",hull,glass,Make);
                        Around("cutaway",Extent(cut),new Vector3(.25f,1,-.45f),32);open.SetActive(false);
                        root.SetActive(true);
                        Shot("inside_corridor",new Vector3(.45f,.25f,-1.2f),new Vector3(-.2f,-.5f,9),72);
                        Shot("inside_reactor",new Vector3(1.1f,.4f,-3.3f),new Vector3(-.4f,-.5f,-6.6f),72);
                        Shot("inside_cockpit",new Vector3(.5f,.2f,10.4f),new Vector3(0,-.25f,14),78);
                        Shot("inside_quarters",new Vector3(.6f,.3f,3.4f),new Vector3(-3.6f,-.6f,2.7f),74);
                        root.SetActive(false);
                    }
                }
            }catch(Exception e){report.failures.Add(e.ToString());report.result="FAIL";}
            finally{
                RenderTexture.active=previous;
                foreach(var item in objects)if(item!=null)UnityEngine.Object.DestroyImmediate(item);
                EditorSceneManager.ClosePreviewScene(scene);
                File.WriteAllText(Folder+"/review.json",JsonUtility.ToJson(report,true));
                if(Application.isBatchMode)EditorApplication.Exit(report.result=="PASS"?0:1);
            }
        }
    }
}
#endif
