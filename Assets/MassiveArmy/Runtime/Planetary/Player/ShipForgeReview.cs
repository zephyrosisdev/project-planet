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
    /// <summary>Checks and photographs forged parts. Batch:
    /// -executeMethod MassiveArmy.Planetary.ShipForgeReview.Run</summary>
    public static class ShipForgeReview {
        const string Folder="TestResults/ShipForge";
        [Serializable] sealed class Report {public string result="PASS";public List<string> checks=new List<string>(),failures=new List<string>(),measurements=new List<string>();}
        static Mesh Build(ShipHullLibrary.Piece p){
            var mesh=new Mesh{name="Forged "+p.module,indexFormat=IndexFormat.UInt32};
            mesh.SetVertices(p.positions);mesh.SetNormals(p.normals);mesh.SetColors(p.colours);mesh.SetTriangles(p.indices,0);mesh.RecalculateBounds();return mesh;
        }
        static void Parts(Action<bool,string> check,List<string> measurements){
            check(ShipForgeJoints.WorstGap()<.002f,$"hull outlines meet at every joint: widest gap {ShipForgeJoints.WorstGap()*1000:0.00} mm");
            var names=new List<string>{"cable","cable-live","switch","holotable","pier"};names.AddRange(ShipForgeRooms.Names);names.AddRange(ShipForgeHull.Shapes);names.AddRange(ShipForgeHull.Equipment);
            foreach(var spec in ShipParts.All)if(spec.chambers.Length==0&&!ShipForge.Knows(spec.id))check(false,"the forge cannot make "+spec.id);
            foreach(string name in names)for(int lod=0;lod<2;lod++){
                ShipForge.Forget();var watch=System.Diagnostics.Stopwatch.StartNew();var made=ShipForge.Part(name,0,lod);double ms=watch.Elapsed.TotalMilliseconds;ShipForge.Forget();var again=ShipForge.Part(name,0,lod);
                bool same=made.Count==again.Count,sound=true;int faces=0,wrong=0;var bounds=new Bounds();
                for(int k=0;k<made.Count&&same;k++){
                    var p=made[k];var q=again[k];same=p.positions.Length==q.positions.Length&&p.indices.Length==q.indices.Length;faces+=p.indices.Length/3;
                    for(int i=0;i<p.positions.Length;i++){same=same&&p.positions[i]==q.positions[i]&&p.colours[i].g==q.colours[i].g;sound&=Mathf.Abs(p.normals[i].magnitude-1)<.02f&&!float.IsNaN(p.positions[i].x+p.positions[i].y+p.positions[i].z);bounds.Encapsulate(p.positions[i]);}
                    for(int i=0;i<p.indices.Length;i+=3){int a=p.indices[i],b=p.indices[i+1],c=p.indices[i+2];if(Vector3.Dot(Vector3.Cross(p.positions[b]-p.positions[a],p.positions[c]-p.positions[a]),p.normals[a]+p.normals[b]+p.normals[c])<0)wrong++;}
                }
                if(!same||!sound||wrong>0)check(false,$"{name} LOD{lod}: same mesh again {same}, sound normals {sound}, {wrong} faces turned the wrong way");
                measurements.Add($"{name} LOD{lod}: {faces} triangles in all pieces, {ms:0.0} ms, {bounds.min:0.00} to {bounds.max:0.00}");
            }
            check(true,"hull, rooms and equipment checked for determinism, normals and winding");
        }
        [MenuItem("Massive Army/Ship grid/Render forged drives")]
        public static void Run(){
            var report=new Report();Directory.CreateDirectory(Folder);
            void Check(bool valid,string label){(valid?report.checks:report.failures).Add(label);if(!valid)report.result="FAIL";}
            var scene=EditorSceneManager.NewPreviewScene();var objects=new List<UnityEngine.Object>();var previous=RenderTexture.active;
            try{
                GameObject Make(string name){var go=new GameObject(name);SceneManager.MoveGameObjectToScene(go,scene);objects.Add(go);return go;}
                Material Hull(float glow){var m=new Material(Resources.Load<Shader>("MassiveArmy/ShipArt/ShipHull"));PlanetSpacecraft.PaintGridHull(m);m.SetFloat("_DriveGlow",glow);m.SetFloat("_FieldGlow",glow);objects.Add(m);return m;}
                var cold=Hull(0);var lit=Hull(.7f);
                var camera=Make("Camera").AddComponent<Camera>();camera.enabled=false;camera.scene=scene;camera.nearClipPlane=.05f;camera.farClipPlane=500;
                var hd=camera.gameObject.AddComponent<HDAdditionalCameraData>();hd.clearColorMode=HDAdditionalCameraData.ClearColorMode.Color;hd.backgroundColorHDR=new Color(.05f,.055f,.065f);hd.antialiasing=HDAdditionalCameraData.AntialiasingMode.SubpixelMorphologicalAntiAliasing;
                var profile=ScriptableObject.CreateInstance<VolumeProfile>();objects.Add(profile);var exposure=profile.Add<Exposure>();exposure.mode.Override(ExposureMode.Fixed);exposure.fixedExposure.Override(12.5f);
                profile.Add<Tonemapping>().mode.Override(TonemappingMode.ACES);profile.Add<VisualEnvironment>().skyType.Override(0);profile.Add<Fog>().enabled.Override(false);
                var volume=Make("Volume").AddComponent<Volume>();volume.isGlobal=true;volume.priority=10000;volume.sharedProfile=profile;
                void Sun(Vector3 angles,float lux,Color tint,bool shadows){var l=Make("Light").AddComponent<Light>();l.type=LightType.Directional;var d=l.gameObject.AddComponent<HDAdditionalLightData>();l.lightUnit=LightUnit.Lux;l.intensity=lux;l.color=tint;l.shadows=shadows?LightShadows.Soft:LightShadows.None;if(shadows)d.EnableShadows(true);l.transform.rotation=Quaternion.Euler(angles);}
                Sun(new Vector3(42,35,0),60000,new Color(1,.93f,.84f),true);Sun(new Vector3(-20,-120,0),9000,new Color(.6f,.72f,1),false);
                Shader.SetGlobalVector("_PlanetSkyAmbient",new Vector4(11000,15000,23000,0));Shader.SetGlobalVector("_PlanetSkyUp",Vector3.up);
                var target=new RenderTexture(1600,900,24,RenderTextureFormat.ARGB32);objects.Add(target);target.Create();var image=new Texture2D(1600,900,TextureFormat.RGB24,false);objects.Add(image);
                void Shot(string name,Vector3 from,Vector3 to,float fov){
                    camera.fieldOfView=fov;camera.transform.position=from;camera.transform.LookAt(to);
                    for(int f=0;f<4;f++)RenderPipeline.SubmitRenderRequest(camera,new RenderPipeline.StandardRequest{destination=target});
                    RenderTexture.active=target;image.ReadPixels(new Rect(0,0,1600,900),0,0);image.Apply();File.WriteAllBytes(Folder+"/"+name+".png",image.EncodeToPNG());
                }
                var stage=new List<GameObject>();
                void Put(Mesh mesh,Material material,Vector3 at){var go=Make(mesh.name);go.transform.position=at;go.AddComponent<MeshFilter>().sharedMesh=mesh;go.AddComponent<MeshRenderer>().sharedMaterial=material;stage.Add(go);}
                void Clear(){foreach(var go in stage)go.SetActive(false);stage.Clear();}

                Parts(Check,report.measurements);
                // The hull edge family side by side: every neighbour differs, so every joint has to bend.
                void Row(string name,Vector3 from,Vector3 to,params string[] row){
                    var plan=new ShipBlueprint();int turn=GridTurn.Find(new GridCell(0,1,0),new GridCell(0,0,1));
                    for(int i=0;i<row.Length;i++)plan.parts.Add(new ShipPart{id=i+1,part=row[i],cell=new GridCell(i,0,0),turn=turn});
                    var grid=new ShipGrid(plan);if(grid.rejected.Count>0)Check(false,name+": "+grid.rejected[0]);foreach(var mesh in ShipGridMesh.Build(grid).solid)Put(mesh,cold,Vector3.zero);Shot(name,from,to,40);Clear();
                }
                Row("joints_edge",new Vector3(15,9,17),new Vector3(7.5f,0,0),"slope","slope","round","round","slope","round-corner");
                Row("joints_mixed",new Vector3(15,9,17),new Vector3(7.5f,0,0),"armour","round","slope","corridor","slope","corner");
                foreach(var part in new[]{"engine","engine-heavy","ion","fusion","coil","coil-corner","fold-core"}){
                    var spec=ShipParts.Find(part);var size=new Vector3(spec.sx,spec.sy,spec.sz)*3;var low=Vector3.one*-1.5f;var high=low+size;
                    ShipForge.Forget();var watch=System.Diagnostics.Stopwatch.StartNew();ShipForge.Drive(new DriveRecipe(part,spec.chambers[0],0,0));double ms=watch.Elapsed.TotalMilliseconds;
                    var counts=new List<string>();float gap=size.x+1.6f,x=0;var middle=high*.5f+low*.5f;
                    foreach(int chambers in spec.chambers)for(int lod=0;lod<2;lod++)for(int finish=0;finish<DriveRecipe.Finishes;finish++){
                        var recipe=new DriveRecipe(part,chambers,finish,lod);var p=ShipForge.Drive(recipe);string label=part+" "+chambers+" finish "+finish+" LOD"+lod;
                        ShipForge.Forget();var again=ShipForge.Drive(recipe);bool same=p.indices.Length==again.indices.Length;for(int i=0;same&&i<p.positions.Length;i++)same=p.positions[i]==again.positions[i]&&p.normals[i]==again.normals[i];
                        bool sound=true;var bounds=new Bounds(p.positions[0],Vector3.zero);
                        for(int i=0;i<p.positions.Length;i++){bounds.Encapsulate(p.positions[i]);sound&=Mathf.Abs(p.normals[i].magnitude-1)<.01f&&!float.IsNaN(p.positions[i].x+p.positions[i].y+p.positions[i].z);}
                        const float slack=.02f;bool inside=bounds.min.x>=low.x-slack&&bounds.min.y>=low.y-slack&&bounds.min.z>=low.z-slack&&bounds.max.x<=high.x+slack&&bounds.max.y<=high.y+slack&&bounds.max.z<=high.z+slack;
                        if(!same||!sound||!inside)Check(false,$"{label}: same mesh again {same}, sound normals {sound}, inside its cells {inside} ({bounds.min} to {bounds.max})");
                        if(finish==0)counts.Add($"{chambers}/LOD{lod} {p.indices.Length/3}");
                    }
                    Check(true,part+": recipes checked for determinism, normals and cell limits");
                    report.measurements.Add($"{part}: triangles {string.Join(", ",counts)}; {ms:0.0} ms for the first close mesh (editor)");
                    int shown=0;foreach(int chambers in spec.chambers){Put(Build(ShipForge.Drive(new DriveRecipe(part,chambers,shown,0))),shown==0?cold:lit,new Vector3(x,0,0));x+=gap;shown++;}
                    float width=x-gap;var centre=middle+Vector3.right*width*.5f;float reach=(width+size.x+size.z*.5f)*1.05f;
                    Shot(part+"_rear",centre+new Vector3(-.35f,.32f,-1).normalized*reach,centre,42);
                    Shot(part+"_side",centre+new Vector3(-.75f,.4f,.65f).normalized*reach,centre,42);
                    Shot(part+"_close",middle+new Vector3(-1.15f,.35f,-.75f).normalized*size.z*1.05f,middle,48);
                    Clear();
                    // Close and distant meshes from the same place.
                    int slot=0;
                    Put(Build(ShipForge.Drive(new DriveRecipe(part,spec.chambers[0],0,0))),cold,Vector3.right*gap*slot++);
                    Put(Build(ShipForge.Drive(new DriveRecipe(part,spec.chambers[0],0,1))),cold,Vector3.right*gap*slot++);
                    centre=middle+Vector3.right*gap*(slot-1)*.5f;Shot(part+"_compare",centre+new Vector3(-.55f,.35f,-1).normalized*(gap*slot+size.z*.4f),centre,42);
                    Clear();
                }
            }catch(Exception e){report.failures.Add(e.ToString());report.result="FAIL";}
            finally{
                RenderTexture.active=previous;foreach(var item in objects)if(item!=null)UnityEngine.Object.DestroyImmediate(item);
                EditorSceneManager.ClosePreviewScene(scene);File.WriteAllText(Folder+"/review.json",JsonUtility.ToJson(report,true));
                if(Application.isBatchMode)EditorApplication.Exit(report.result=="PASS"?0:1);
            }
        }
    }
}
#endif
