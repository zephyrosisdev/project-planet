using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;
namespace MassiveArmy.Planetary
{
    [DefaultExecutionOrder(-225)]public sealed class PlanetSystemValidation:MonoBehaviour
    {
        public static void RunFullDiskTextureBatch()
        {
            const int width=1334,height=1050;
            const float diameter=920;
            var host=new GameObject("Full-disk orbital texture fixture");
            var view=host.AddComponent<Camera>();
            view.enabled=false;
            view.fieldOfView=60;
            var target=new RenderTexture(width,height,0);
            target.Create();
            view.targetTexture=target;
            var body=Instantiate(Resources.Load<PlanetDefinition>("MassiveArmy/Planets/DefaultPlanet"));
            body.radius=12000000;
            var small=Instantiate(body);
            var origin=new FloatingOrigin(default);
            double distance=body.radius*Math.Sqrt(1+Math.Pow(height/(diameter*Math.Tan(view.fieldOfView*Math.PI/360)),2));
            body.position=origin.Origin.Add(new Double3(0,0,distance));
            small.position=origin.Origin.Add(new Double3(body.radius*2,0,body.radius*24));
            small.bodyId=body.bodyId+1;
            using var colours=new GraphicsBuffer(GraphicsBuffer.Target.Structured,Biomes.Colours.Length,16);
            using var renderer=new ScaledSpaceRenderer(colours);
            var terrain=new Material(Resources.Load<Shader>("MassiveArmy/PlanetTerrain"));
            try
            {
                var bodies=new[]{body,small};
                renderer.RenderFrame(view,origin,bodies,null,null,default,0);
                if(renderer.VisibleCount!=2||renderer.ColourResolution(0)!=2048||renderer.ColourResolution(1)!=512)
                    throw new InvalidOperationException("Orbital disks must choose the globe texture resolution from screen coverage");
                var distantGlobe=renderer.OrbitalGlobeForValidation(0);
                var eye=new Double3(0,0,-distance);
                renderer.BindForeground(terrain,body,eye,view,0);
                var surfaceGlobe=terrain.GetTexture("_OrbitalGlobeColour");
                renderer.RenderFrame(view,origin,new[]{small},body,null,default,1,true);
                if(surfaceGlobe==null||surfaceGlobe.width!=2048||!ReferenceEquals(surfaceGlobe,renderer.OrbitalGlobeForValidation(0)))
                    throw new InvalidOperationException("Ground and active orbital terrain must share the same continuous colour map");
                var globeRead=AsyncGPUReadback.Request(distantGlobe,0,TextureFormat.RGBA32);
                var surfaceRead=AsyncGPUReadback.Request(surfaceGlobe,0,TextureFormat.RGBA32);
                globeRead.WaitForCompletion();
                surfaceRead.WaitForCompletion();
                if(globeRead.hasError||surfaceRead.hasError)throw new InvalidOperationException("Could not read the orbital and surface globe maps");
                var globePixels=globeRead.GetData<Color32>();
                var surfacePixels=surfaceRead.GetData<Color32>();
                int land=0,water=0;
                for(int i=0;i<globePixels.Length;i++)
                {
                    var pixel=globePixels[i];
                    if(!pixel.Equals(surfacePixels[i]))
                        throw new InvalidOperationException("The remote orbital and close-up globe maps disagree");
                    if(pixel.a==255&&pixel.g>0)land++;
                    if(pixel.a==0&&pixel.b>0)water++;
                }
                if(land<globePixels.Length*.02f||water<globePixels.Length*.02f)
                    throw new InvalidOperationException($"Orbital globe must contain both continents and oceans, got {land}/{water} texels");
                Debug.Log($"Shared orbital and ground globe PASS. {land} land and {water} ocean texels.");
                double orbitalDistance=body.radius+6159000d;
                var orbitalEye=new Double3(0,0,-orbitalDistance);
                if(ScaledSpaceRenderer.SatelliteGrid((float)(6159000d/body.radius*Math.Tan(Math.PI/6)/height))!=PlanetSatelliteTiles.OrbitGrid)
                    throw new InvalidOperationException("Screenshot altitude must choose the intermediate satellite tier");
                renderer.BindForeground(terrain,body,orbitalEye,view,66);
                if(terrain.GetFloat("_OrbitalTileEnabled")!=1||terrain.GetTexture("_OrbitalTiles")?.width!=PlanetSatelliteTiles.Extent)
                    throw new InvalidOperationException("The intermediate satellite texture was not bound at 6159 km");
                Debug.Log("Full-disk satellite binding PASS. Large orbital disk uses a 2048-wide continuous globe map. Small disk uses 512. Close foreground still streams 4096 tiles.");
                if(Array.IndexOf(Environment.GetCommandLineArgs(),"-planet-preview-debug")>=0)
                {
                    view.farClipPlane=30000;
                    renderer.RenderFrame(view,origin,bodies,null,null,default,67);
                    var distanceTarget=new RenderTexture(width,height,0,RenderTextureFormat.RFloat);
                    var depthTarget=new RenderTexture(width,height,24,RenderTextureFormat.Depth);
                    using var draw=new CommandBuffer();
                    try
                    {
                        distanceTarget.Create();
                        depthTarget.Create();
                        float metres=ReadDiscDistance(.5f,.5f);
                        if(!float.IsFinite(metres)||Math.Abs(metres-(distance-body.radius))>body.radius*.04)
                            throw new InvalidOperationException($"Scaled planet distance was {metres:F0} m, expected approximately {distance-body.radius:F0} m");
                        Debug.Log("Scaled planet physical distance attachment PASS.");
                        if(!ScaledSpaceRenderer.UseOrbitalSurface(body,distance,false)||
                            ScaledSpaceRenderer.UseOrbitalSurface(body,body.radius*1.18,false)||
                            !ScaledSpaceRenderer.UseOrbitalSurface(body,body.radius*1.18,true))
                            throw new InvalidOperationException("Orbital terrain handoff is missing its altitude hysteresis");
                        view.farClipPlane=(float)(distance*3);
                        var position=new Vector3(0,0,(float)distance);
                        float initial=DrawForeground(0,68);
                        float angled=DrawForeground(9,69);
                        if(!float.IsFinite(initial)||!float.IsFinite(angled)||initial<=0||angled<=0||Math.Abs(angled-initial)>body.radius*.002)
                            throw new InvalidOperationException($"Active orbital surface changed depth when the camera rotated ({initial:F0} m to {angled:F0} m)");
                        Debug.Log("Active orbital terrain camera-angle check PASS.");

                        // Aim at the former cube corners, longitude wrap and poles.
                        // Keep terrain flat so real shorelines cannot mask a seam.
                        renderer.ShowSatelliteColourForValidation();
                        body.terrainHeight=0;
                        body.oceanHeight=-10;
                        body.radius=44000000;
                        const double longOrbitDistance=44000000d+57223540d;
                        view.farClipPlane=(float)(longOrbitDistance*3);
                        const int patch=9;
                        for(int probe=0;probe<11;probe++)
                        {
                            var axis=probe switch{
                                8=>Vector3.right,9=>Vector3.up,10=>Vector3.down,
                                _=>new Vector3((probe&1)==0?-1:1,(probe&2)==0?-1:1,(probe&4)==0?-1:1).normalized
                            };
                            body.position=origin.Origin.Add(new Double3(axis)*longOrbitDistance);
                            var up=Mathf.Abs(axis.y)>.95f?Vector3.forward:Vector3.up;
                            view.transform.rotation=Quaternion.LookRotation(axis,up)*Quaternion.Euler(0,0,37);
                            renderer.RenderFrame(view,origin,Array.Empty<PlanetDefinition>(),body,null,default,70+probe,true);
                            DrawDisc();
                            var read=AsyncGPUReadback.Request(target,0,width/2-patch/2,patch,height/2-patch/2,patch,0,1,TextureFormat.RGBA32);
                            read.WaitForCompletion();
                            if(read.hasError)throw new InvalidOperationException("Could not read orbital face colours");
                            var pixels=read.GetData<Color32>();
                            for(int y=0;y<patch;y++)
                            for(int x=0;x<patch;x++)
                            {
                                int index=y*patch+x;
                                int horizontal=x>0?ColourJump(pixels[index],pixels[index-1]):0;
                                int vertical=y>0?ColourJump(pixels[index],pixels[index-patch]):0;
                                if(pixels[index].a<250||horizontal>28||vertical>28)
                                    throw new InvalidOperationException($"Orbital colour or coverage broke at globe probe {probe}, pixel {x},{y}. Pixel {pixels[index]}, horizontal change {horizontal}, vertical change {vertical}.");
                            }
                        }
                        Debug.Log("Orbital colour continuity PASS. Former cube corners, longitude wrap and both poles remained covered and continuous at 57,224 km.");

                        static int ColourJump(Color32 a,Color32 b)=>
                            Math.Max(Math.Abs(a.r-b.r),Math.Max(Math.Abs(a.g-b.g),Math.Abs(a.b-b.b)));


                        float DrawForeground(float heading,int frame)
                        {
                            view.transform.rotation=Quaternion.Euler(0,heading,heading*.5f);
                            renderer.RenderFrame(view,origin,new[]{small},body,null,default,frame,true);
                            if(renderer.VisibleCount!=1||!renderer.HasVisibleDisc)
                                throw new InvalidOperationException("Active orbital terrain must use the scaled draw without duplicating its weather");
                            var uv=view.WorldToViewportPoint(position);
                            return ReadDiscDistance(uv.x,uv.y);
                        }
                        float ReadDiscDistance(float x,float y)
                        {
                            DrawDisc();
                            var sample=AsyncGPUReadback.Request(distanceTarget,0,(int)(x*width),1,(int)((1-y)*height),1,0,1,TextureFormat.RFloat);
                            sample.WaitForCompletion();
                            return sample.hasError?float.NaN:sample.GetData<float>()[0];
                        }
                        void DrawDisc()
                        {
                            draw.Clear();
                            draw.SetRenderTarget(new RenderTargetIdentifier[]{target,distanceTarget},depthTarget);
                            draw.ClearRenderTarget(true,true,Color.clear);
                            draw.SetViewport(new Rect(0,0,width,height));
                            renderer.Draw(draw);
                            Graphics.ExecuteCommandBuffer(draw);
                        }
                    }
                    finally{distanceTarget.Release();DestroyImmediate(distanceTarget);depthTarget.Release();DestroyImmediate(depthTarget);}
                }
            }
            finally
            {
                DestroyImmediate(terrain);
                DestroyImmediate(host);
                target.Release();
                DestroyImmediate(target);
                DestroyImmediate(small);
                DestroyImmediate(body);
            }
        }

        [Serializable]sealed class Report{public string status="PASS",error="";public double firstVisitMs,returnVisitMs,longestPreparationStepMs;public long initialAllocatedBytes,visitedAllocatedBytes,visitedReservedBytes;public double[] preparationSteps;public List<string> checks=new List<string>();}
        readonly Report report=new Report();int runtimeErrors;PlanetDevelopment home;string output;
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]static void Install(){if(!Application.isEditor&&Array.IndexOf(Environment.GetCommandLineArgs(),"-planet-system-validation")>=0)new GameObject("Planet system validation").AddComponent<PlanetSystemValidation>();}
        void OnLog(string message,string trace,LogType type){if(type==LogType.Error||type==LogType.Exception||type==LogType.Assert)runtimeErrors++;}
        void OnDestroy(){Application.logMessageReceived-=OnLog;}
        void Awake(){Application.logMessageReceived+=OnLog;var args=Environment.GetCommandLineArgs();output=args[Array.IndexOf(args,"-planet-output")+1];Directory.CreateDirectory(output);home=FindAnyObjectByType<PlanetDevelopment>();home.ambientZombies=32;home.requestedCapacity=4096;Application.targetFrameRate=-1;QualitySettings.vSyncCount=0;}
        void Check(bool condition,string label){if(!condition)throw new InvalidOperationException(label);report.checks.Add(label);}
        IEnumerator Start(){var run=Run();while(true){object current;try{if(!run.MoveNext())break;current=run.Current;}catch(Exception e){report.status="FAIL";report.error=e.ToString();Debug.LogException(e);break;}yield return current;}File.WriteAllText(Path.Combine(output,"validation.json"),JsonUtility.ToJson(report,true));Application.Quit(report.status=="PASS"?0:1);}
        void Capture(PlanetDevelopment world,string name){
            var camera=world.View;bool enabled=camera.enabled;var previous=camera.targetTexture;var target=new RenderTexture(1600,1000,24,RenderTextureFormat.ARGBHalf);target.Create();camera.enabled=false;camera.targetTexture=target;
            RenderPipeline.SubmitRenderRequest(camera,new RenderPipeline.StandardRequest{destination=target});var old=RenderTexture.active;RenderTexture.active=target;var image=new Texture2D(1600,1000,TextureFormat.RGB24,false);image.ReadPixels(new Rect(0,0,1600,1000),0,0);image.Apply();int visible=0;var pixels=image.GetPixels32();for(int y=250;y<750;y++)for(int x=400;x<1200;x++){var c=pixels[x+y*1600];if(c.r+c.g+c.b>30)visible++;}Check(visible>2000,name+" shows visible planetary terrain in the central flight view ("+visible+" pixels)");File.WriteAllBytes(Path.Combine(output,name+".png"),image.EncodeToPNG());RenderTexture.active=old;Destroy(image);camera.targetTexture=previous;camera.enabled=enabled;target.Release();Destroy(target);
        }
        IEnumerator Run(){
            while(!home.Ready||home.ShipForValidation==null)yield return null;
            report.initialAllocatedBytes=UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong();
            var system=home.SystemRuntime;Check(system!=null&&system.Bodies.Length==4,"Default session generates four planets");
            Check(system.ResidentWorldCount==1,"Only the home planet allocates a local simulation at startup");
            var repeat=system.Settings.Generate(home.definition);
            for(int i=1;i<repeat.Length;i++){
                var body=system.Bodies[i];Check(body.terrainSeed==repeat[i].terrainSeed&&body.radius==repeat[i].radius&&body.position.RelativeTo(repeat[i].position).Magnitude==0,"Deterministic body "+i);
                Check(body.edits==null&&body.stampField==null,"Unvisited body "+i+" has no terrain/edit cache");
                for(int j=0;j<i;j++)Check(body.position.RelativeTo(system.Bodies[j].position).Magnitude>body.radius+system.Bodies[j].radius+2*system.Settings.activationAltitude,"Planet activation regions do not intersect "+i+"/"+j);
                Destroy(repeat[i]);
            }
            home.PlayerForValidation.Inventory.Add("transit-test",3);home.PlayerForValidation.Environment.Health=72;home.PlayerForValidation.Environment.Oxygen=81;
            var settings=system.Settings;var boundary=home.definition.position.Add(new Double3(home.definition.radius+settings.activationAltitude+settings.sleepHysteresis*.5,0,0));
            Check(settings.ShouldSimulate(home.definition,boundary,true)&&!settings.ShouldSimulate(home.definition,boundary,false),"Distance hysteresis prevents boundary thrashing");
            home.SetShipControl(true);var ship=home.ShipForValidation;var state=ship.Pose;
            var bodyPreview=system.Bodies[1];var preview=system.DistantTerrain.Get(bodyPreview);var expectedHeight=new float[6];float worst=0;
            for(int face=0;face<6;face++){
                const int x=47,y=91;var read=AsyncGPUReadback.Request(preview.Surface,0,x,1,y,1,face,1);read.WaitForCompletion();Check(!read.hasError,"Distant face "+face+" height cache is readable");
                var d=CubeSphere.Direction((CubeFace)face,new Vector2((x-.5f)/PlanetDistantTerrain.Resolution*2-1,(y-.5f)/PlanetDistantTerrain.Resolution*2-1));expectedHeight[face]=PlanetTerrainEdits.BaseHeight(preview.Definition,d);worst=Mathf.Max(worst,Mathf.Abs(read.GetData<Vector4>()[0].w-expectedHeight[face]));
            }
            Check(worst<.2f,"Low-detail planet height is baked from the canonical CPU/GPU terrain field (error "+worst.ToString("F4")+" m)");
            var isolatedA=Instantiate(home.definition);var isolatedB=Instantiate(bodyPreview);isolatedA.bodyId=1001;isolatedB.bodyId=1002;
            var sampleDirection=CubeSphere.Direction((CubeFace)0,new Vector2((47-.5f)/PlanetDistantTerrain.Resolution*2-1,(91-.5f)/PlanetDistantTerrain.Resolution*2-1));
            using(var isolated=new PlanetDistantTerrain()){
                isolatedA.Edits.AddCrater(-sampleDirection,120);isolatedB.Edits.AddCrater(-sampleDirection,120);isolated.Get(isolatedA);isolated.Get(isolatedB);
                isolatedA.Edits.AddCrater(sampleDirection,240);isolatedB.Edits.AddCrater(Vector3.up,240);
                var refreshed=isolated.Get(isolatedA);var read=AsyncGPUReadback.Request(refreshed.Surface,0,47,1,91,1,0,1);read.WaitForCompletion();
                Check(!read.hasError&&Mathf.Abs(read.GetData<Vector4>()[0].w-new PlanetSurface(isolatedA).SampleHeight(sampleDirection))<.2f,"Interleaved terrain edits on separate planets cannot contaminate a preview rebake");
            }
            Destroy(isolatedA);Destroy(isolatedB);
            Check(bodyPreview.edits==null&&bodyPreview.stampField==null&&system.ResidentWorldCount==1,"Visible distant terrain creates only visual metadata, with no dormant simulation allocation");
            var farPose=state;var outward=(-home.LightingForValidation.Sun.transform.forward+bodyPreview.position.RelativeTo(home.definition.position).Float.normalized*.4f).normalized;farPose.position=bodyPreview.position.Add(new Double3(outward)*(bodyPreview.radius+500000)).RelativeTo(home.definition.position);farPose.rotation=Quaternion.LookRotation(-outward,Vector3.up);farPose.linearVelocity=new Double3();home.Paused=true;ship.ResetForSystemValidation(farPose);yield return null;Capture(home,"planet-from-500km");home.Paused=false;
            state.position=new Double3(home.definition.radius+settings.activationAltitude+settings.sleepHysteresis+10000,0,0);state.linearVelocity=new Double3();ship.ResetForSystemValidation(state);
            yield return null;yield return null;uint ticks=home.SimulationTicks;yield return new WaitForSeconds(.3f);
            Check(!home.SimulationActive&&home.SimulationTicks==ticks,"Leaving the simulation interest range freezes army and base ticks");
            state.position=new Double3(home.definition.radius+10000,0,0);ship.ResetForSystemValidation(state);yield return new WaitForSeconds(.3f);
            Check(home.SimulationActive&&home.SimulationTicks>ticks,"Returning to range resumes simulation without catch-up ticks");
            home.definition.Edits.AddCrater(Vector3.down,120);int craters=home.definition.Edits.Count;
            var destination=system.Bodies[1];var universe=destination.position.Add(new Double3(outward)*(destination.radius+50000)+new Double3(.125,.375,.625));
            state.position=universe.RelativeTo(home.definition.position);state.linearVelocity=new Double3(12,3,7);state.rotation=Quaternion.LookRotation(-outward,Vector3.up);ship.ResetForSystemValidation(state);
            var parking=state;parking.position=new Double3(home.definition.radius+10000,0,0);ship.ResetForSystemValidation(parking);
            system.PreparePlanet(1);float deadline=Time.realtimeSinceStartup+30;
            while(system.Bodies[1]==destination){if(Time.realtimeSinceStartup>deadline)throw new TimeoutException("Planet preparation did not finish");yield return null;}
            report.longestPreparationStepMs=system.LongestPreparationStepMs;report.preparationSteps=system.PreparationStepMaxMs;
            // Restore the exact pose after preparation frames before testing coordinate conversion.
            home.Paused=true;ship.ResetForSystemValidation(state);yield return null;Capture(home,"planet-before-handoff");home.Paused=false;
            var timer=System.Diagnostics.Stopwatch.StartNew();system.EnterPlanet(1);timer.Stop();report.firstVisitMs=timer.Elapsed.TotalMilliseconds;var other=system.ActiveWorld;
            Check(other.PlayerForValidation.Inventory.Items.ContainsKey("transit-test")&&other.PlayerForValidation.Environment.Health==72&&other.PlayerForValidation.Environment.Oxygen==81,"Player inventory, health and oxygen transfer with the ship");
            for(int face=0;face<6;face++){const int x=47,y=91;var d=CubeSphere.Direction((CubeFace)face,new Vector2((x-.5f)/PlanetDistantTerrain.Resolution*2-1,(y-.5f)/PlanetDistantTerrain.Resolution*2-1));Check(Mathf.Abs(PlanetTerrainEdits.BaseHeight(other.definition,d)-expectedHeight[face])<.2f,"Activation preserves distant terrain identity on face "+face);}
            Check(other!=home&&other.Ready&&other.IsPiloting&&system.ResidentWorldCount==2,"Approached planet creates its local RTS world and transfers pilot control");
            Check(other.definition.position.Add(other.ShipForValidation.Pose.position).RelativeTo(universe).Magnitude<.00001,"Ship universe position survives the body-frame change at sub-millimetre precision");
            Check((other.ShipForValidation.Pose.linearVelocity-new Double3(12,3,7)).Magnitude<.00001,"Ship inertial velocity survives the body-frame change");
            Check(other.ShipForValidation.VisualForValidation.transform.TransformPoint(PlanetSpacecraft.PilotEye).magnitude<.02f,"Ship hull and pilot camera agree in the destination render frame immediately after handoff");
            Check(Quaternion.Angle(other.LightingForValidation.Sun.transform.rotation,system.SunRotation)<.001f,"Sun direction remains fixed across planet handoff");
            Check(other.View.transform.position==Vector3.zero&&!home.View.gameObject.activeInHierarchy,"Only the destination camera is active, at world zero");
            other.Paused=true;yield return null;Capture(other,"planet-after-handoff");other.Paused=false;
            ticks=home.SimulationTicks;var record=new UnitState[1];home.UnitsForValidation.GetData(record,0,0,1);var saved=record[0];
            yield return new WaitForSeconds(.5f);home.UnitsForValidation.GetData(record,0,0,1);
            Check(home.SimulationTicks==ticks&&record[0].position==saved.position&&record[0].health==saved.health,"Dormant planet retains GPU unit state with no simulation dispatch");
            Check(home.definition.Edits.Count==craters,"Dormancy retains crater edits");
            var nextState=other.ShipForValidation.Pose;var back=home.definition.position.Add(new Double3(home.definition.radius+50000,.25,.5));nextState.position=back.RelativeTo(other.definition.position);nextState.linearVelocity=new Double3(8,9,10);other.ShipForValidation.ResetForSystemValidation(nextState);
            timer.Restart();system.EnterPlanet(0);timer.Stop();report.returnVisitMs=timer.Elapsed.TotalMilliseconds;Check(system.ActiveWorld==home&&system.ResidentWorldCount==2&&home.definition.Edits.Count==craters,"Return reuses the original army, buildings and edited terrain without regenerating");
            Check(home.definition.position.Add(home.ShipForValidation.Pose.position).RelativeTo(back).Magnitude<.00001&&home.View.transform.position==Vector3.zero,"Return flight preserves precision and the zero-origin camera");
            yield return new WaitForSeconds(.2f);Check(home.SimulationTicks>ticks&&!other.ResidentActive,"Only the returned planet resumes ticking");
            state=home.ShipForValidation.Pose;universe=other.definition.position.Add(new Double3(other.definition.radius+50000,0,0));state.position=universe.RelativeTo(home.definition.position);state.linearVelocity=new Double3();home.ShipForValidation.ResetForSystemValidation(state);
            yield return null;yield return null;Check(system.ActiveWorld==other&&system.ResidentWorldCount==2,"Approaching a visited planet automatically transfers context without a manual travel command");
            for(int i=2;i<system.Bodies.Length;i++){
                var active=system.ActiveWorld;var body=system.Bodies[i];int bodyId=body.bodyId;var arrival=active.ShipForValidation.Pose;
                arrival.position=body.position.Add(new Double3(body.radius+50000,0,0)).RelativeTo(active.definition.position);arrival.linearVelocity=new Double3();active.ShipForValidation.ResetForSystemValidation(arrival);
                deadline=Time.realtimeSinceStartup+30;while(system.ActiveWorld==active){if(Time.realtimeSinceStartup>deadline)throw new TimeoutException("Automatic arrival failed for planet "+i);yield return null;}
                Check(system.ActiveWorld.definition.bodyId==bodyId&&system.ActiveWorld.Ready,"Generated planet "+i+" prepares and activates through automatic approach");
            }
            report.longestPreparationStepMs=system.LongestPreparationStepMs;report.preparationSteps=system.PreparationStepMaxMs;
            report.visitedAllocatedBytes=UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong();report.visitedReservedBytes=UnityEngine.Profiling.Profiler.GetTotalReservedMemoryLong();
            DontDestroyOnLoad(gameObject);home.ReturnToMenu();yield return null;yield return new WaitForSeconds(.3f);
            Check(runtimeErrors==0,"Generation, automatic travel and teardown produce no runtime errors or exceptions");
            Check(FindObjectsByType<PlanetDevelopment>(FindObjectsSortMode.None).Length==0&&FindAnyObjectByType<PlanetSystemRuntime>()==null,"Returning to the menu releases all visited planet contexts and the system controller");
        }
    }
}
