using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.Rendering;
namespace MassiveArmy.Planetary {
    // Isolated graphics fixture: no planets, army simulation or gameplay objects are allocated.
    public sealed class PlanetAirValidation:MonoBehaviour {
        [Serializable]public sealed class Report {
            public string status="PASS",error="",mode,gpu,scope="Standalone 2560x1440 atmosphere graphics fixture; no army or simulation. Fenced CPU+GPU draw time is not a GPU timestamp.";
            public List<string> checks=new List<string>();public double medianMs,p95Ms,frameMedianMs,frameP95Ms,renderFramesPerSecond,gpuMs;
            public long privateBytes,workingSetBytes,managedBytes,unityAllocatedBytes,unityReservedBytes,graphicsDriverBytes,targetBytes;
            public int samples,runtimeErrors;
        }
        Report report;string output;bool legacy;Material material;Texture2D depth;RenderTexture light,transmission,target,columns;CommandBuffer commands;Recorder recorder;
        readonly CustomSampler sampler=CustomSampler.Create("Atmosphere.Validation",true);
        readonly RenderTargetIdentifier[] drawTargets=new RenderTargetIdentifier[2];
        public static void RunSatelliteCloudBatch()
        {
            var host=new GameObject("Satellite cloud art fixture");
            host.SetActive(false);
            var test=host.AddComponent<PlanetAirValidation>();
            test.output="TestResults/Planetary/SatelliteClouds/Current";
            Directory.CreateDirectory(test.output);
            test.report=new Report();
            var noise=PlanetWeatherRenderer.CreateDensityNoise();
            try
            {
                test.commands=new CommandBuffer{name="Satellite cloud validation"};
                test.material=new Material(Resources.Load<Shader>("MassiveArmy/PlanetWeather"));
                test.Configure();
                const int width=2560,height=1440;
                const float radius=12000000;
                test.Setup(width,height);
                test.material.SetTexture("_WeatherNoise",noise);
                test.material.SetFloat("_WeatherRadius",radius);
                test.material.SetFloat("_WeatherNoiseFrequency",1);
                test.material.SetFloat("_WeatherNoiseSizeScale",PlanetSystemDefinition.AutomaticCloudNoiseScale(100));
                test.material.SetVector("_WeatherView",new Vector4((float)width/height,Mathf.Tan(30*Mathf.Deg2Rad),1,0));
                test.material.SetVector("_WeatherAtmosphere",new Vector4(.013f,0,2200/radius,3520/radius));
                test.material.SetVector("_AirScattering",Vector4.zero);
                test.material.SetVector("_WeatherLighting",new Vector4(.85f,0,0,1));
                test.material.SetVector("_WeatherSunColour",Vector3.one);
                test.material.SetVector("_WeatherWind",new Vector4(0,1,4.27f,5.33f));
                test.material.SetVector("_WeatherCloud",new Vector4(.62f,radius*.0018f,1,1));
                test.material.SetVector("_WeatherNoiseTuning",new Vector4(.52f,.22f,8.4f,.65f));
                PlanetWeather.SynopticSystems(73129,PlanetCloudSystem.Broken,out var north,out var south);
                var sun=(new Vector3(north.x,north.y+.8f,north.z)+Vector3.right*.45f).normalized;
                var outward=new Vector3(north.x,north.y,north.z);
                test.Pose(outward*(1+6159000/radius),-outward,sun);
                float[] reference=CaptureMode(Vector4.zero,Vector4.zero,"before",out var baseline);
                const float ultra=1;
                float orbitScale=PlanetWeatherRenderer.ScreenRenderScale(ultra,1,width,height);
                test.Check(PlanetWeatherRenderer.ScreenRenderScale(ultra,1,2050,1080)==1&&orbitScale>.85f&&orbitScale<=1&&PlanetWeatherRenderer.ScreenRenderScale(ultra,1,3840,2160)<.75f&&
                    PlanetWeatherRenderer.ScreenRenderScale(ultra,.1f,width,height)==.75f&&
                    PlanetWeatherRenderer.ScreenRenderScale(.5f,.1f,width,height)==.5f,"Weather resolution follows projected area within a pixel budget");
                test.Setup(width,height,orbitScale);
                const float stormThickness=31200;
                test.material.SetVector("_WeatherAtmosphere",new Vector4(.013f,0,2200/radius,stormThickness/radius));
                test.material.SetVector("_WeatherCloud",new Vector4(.62f,radius*.0018f*Mathf.Sqrt(3520/stormThickness),1,1));
                test.material.SetVector("_WeatherCloudLod",new Vector4(12,1.65f,1,0));
                float[] fronts=CaptureMode(north,south,"weather-fronts",out var revised);
                int changed=0,thin=0,dense=0;
                for(int i=0;i<fronts.Length;i++)
                {
                    if(Mathf.Abs(fronts[i]-reference[i])>.13f)changed++;
                    if(fronts[i]>.12f&&fronts[i]<.65f)thin++;
                    if(fronts[i]>.82f)dense++;
                }
                test.Check(changed>fronts.Length*.08f&&thin>fronts.Length*.02f&&dense>fronts.Length*.02f,
                    $"Orbital profile must show both thin fronts and dense cloud banks, got {changed}/{thin}/{dense} samples");
                test.Pose(outward*1.037f,-outward,sun);
                test.Draw();
                test.Capture("cloud-tops");
                test.Pose(outward*14,-outward,sun);
                test.material.SetVector("_WeatherCloud",new Vector4(.62f,radius*.0018f,0,1));
                test.Draw();
                var distant=AsyncGPUReadback.Request(test.light,0,TextureFormat.RGBAFloat);
                distant.WaitForCompletion();CheckRead(distant);
                float distantAlpha=0;
                foreach(var pixel in distant.GetData<Color>())distantAlpha=Mathf.Max(distantAlpha,pixel.a);
                test.Check(distantAlpha>.4f,"Distant cloud cover stays visible after transitioning out of volume marching");
                // At the reported orbit, depth in metres should accept the
                // cloud in front of a planet and reject it behind a foreground body.
                const int depthWidth=800,depthHeight=600;
                const float orbitAltitude=18235880;
                test.Setup(depthWidth,depthHeight,1);
                test.material.SetVector("_WeatherView",new Vector4((float)depthWidth/depthHeight,Mathf.Tan(30*Mathf.Deg2Rad),1,0));
                test.material.SetVector("_WeatherCloud",new Vector4(1,radius*.0018f,1,1));
                test.Pose(outward*(1+orbitAltitude/radius),-outward,sun);
                var scaledDepth=new Texture2D(depthWidth,depthHeight,TextureFormat.RFloat,false,true);
                try
                {
                    test.material.SetFloat("_WeatherHasScaledDistance",1);
                    test.material.SetTexture("_WeatherScaledDistance",scaledDepth);
                    var distances=new float[depthWidth*depthHeight];
                    double centreDistance=radius+orbitAltitude,halfTan=Math.Tan(Math.PI/6);
                    for(int y=0;y<depthHeight;y++)
                    for(int x=0;x<depthWidth;x++)
                    {
                        double px=(2.0*(x+.5)-depthWidth)/depthHeight*halfTan;
                        double py=(2.0*(y+.5)/depthHeight-1)*halfTan;
                        double squaredSlope=px*px+py*py;
                        double along=centreDistance/Math.Sqrt(1+squaredSlope);
                        double discriminant=(double)radius*radius-along*along*squaredSlope;
                        if(discriminant>=0)distances[y*depthWidth+x]=(float)(along-Math.Sqrt(discriminant));
                    }
                    ReadScaledDepth(distances);
                    float visible=test.Centre(test.light).a;
                    float groundTransmission=test.Centre(test.transmission).r;
                    test.Capture("clouds-at-18235km");
                    Array.Fill(distances,orbitAltitude-stormThickness*2);
                    ReadScaledDepth(distances);
                    test.Check(visible>.35f&&test.Centre(test.light).a<.001f,"Physical scaled depth preserves clouds over their planet and occludes them behind a foreground body");
                    test.Check(groundTransmission>=.39f,$"Distant cloud cover must preserve underlying terrain contrast, transmission {groundTransmission:F3}");
                    UnityEngine.Debug.Log($"Orbital cloud and terrain contrast PASS. Terrain transmission under the dense cloud column was {groundTransmission:P0}.");
                }
                finally{ArmyLifetime.Destroy(scaledDepth);}
                UnityEngine.Debug.Log($"Satellite clouds PASS. Changed/thin/dense sample counts {changed}/{thin}/{dense}. " +
                    $"Isolated 1440p median/p95 {baseline.x:F2}/{baseline.y:F2} ms before and {revised.x:F2}/{revised.y:F2} ms after. " +
                    $"Adaptive scale {orbitScale:F2}; distant cloud alpha {distantAlpha:F2}.");

                void ReadScaledDepth(float[] distances)
                {
                    scaledDepth.SetPixelData(distances,0);
                    scaledDepth.Apply(false);
                    test.Draw();
                }

                float[] CaptureMode(Vector4 a,Vector4 b,string file,out Vector2 timing)
                {
                    test.material.SetVector("_WeatherStormNorth",a);
                    test.material.SetVector("_WeatherStormSouth",b);
                    for(int i=0;i<5;i++)test.Draw();
                    var samples=new double[20];
                    for(int i=0;i<samples.Length;i++)
                    {
                        long start=Stopwatch.GetTimestamp();
                        test.Draw();
                        samples[i]=Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                    }
                    Array.Sort(samples);
                    timing=new Vector2((float)samples[10],(float)samples[18]);
                    test.Capture(file);
                    var read=AsyncGPUReadback.Request(test.light,0,TextureFormat.RGBAFloat);
                    read.WaitForCompletion();
                    CheckRead(read);
                    var pixels=read.GetData<Color>();
                    const int side=144;
                    var alpha=new float[side*side];
                    for(int y=0;y<side;y++)
                    for(int x=0;x<side;x++)
                    {
                        int px=(int)(test.light.width*(.5+(x+.5-side*.5)/side*.225));
                        int py=(int)(test.light.height*(.5+(y+.5-side*.5)/side*.4));
                        alpha[y*side+x]=pixels[py*test.light.width+px].a;
                    }
                    return alpha;
                }
            }
            finally
            {
                test.ReleaseBatchResources();
                DestroyImmediate(noise);
                DestroyImmediate(host);
            }
        }
        public static void ValidateAscentStreakVisibility()
        {
#if !UNITY_SERVER
            var body=Resources.Load<PlanetDefinition>("MassiveArmy/Planets/DefaultPlanet");
            UniversePosition EyeAt(float altitude)=>body.position.Add(new Double3(0,(double)body.radius+altitude,0));
            if(ShipSpeedParticles.AtmosphereClearance(body,EyeAt(body.AtmosphereCeiling*.3f))!=0||
                ShipSpeedParticles.AtmosphereClearance(body,EyeAt(body.AtmosphereCeiling*.75f)) is <.49f or >.51f||
                ShipSpeedParticles.AtmosphereClearance(body,EyeAt(body.AtmosphereCeiling+1))!=1)
                throw new InvalidOperationException("Flight streaks must fade in across the upper atmosphere");
#endif
        }

        public static void RunSunwardAirBatch()
        {
            var host=new GameObject("Sunward daylight fixture");
            host.SetActive(false);
            var test=host.AddComponent<PlanetAirValidation>();
            var body=Instantiate(Resources.Load<PlanetDefinition>("MassiveArmy/Planets/DefaultPlanet"));
            body.radius=PlanetDefinition.TargetRadius*100;
            body.terrainGeneration=PlanetDefinition.PlateTerrainVersion;
            test.report=new Report();
            try
            {
                var summit=new Double3(0,body.radius+body.ReliefBound,0);
                test.Check(GalaxySkyRenderer.BackgroundVisibility(body,summit,Vector3.up,1)<.03f&&
                    GalaxySkyRenderer.BackgroundVisibility(body,summit,Vector3.down,1)>.99f&&
                    GalaxySkyRenderer.BackgroundVisibility(body,new Double3(0,body.radius+body.AtmosphereCeiling,0),Vector3.up,1)>.99f,
                    "The galaxy is suppressed in summit daylight and visible at night or above the atmosphere");
                test.commands=new CommandBuffer{name="Sunward daylight validation"};
                test.material=new Material(Resources.Load<Shader>("MassiveArmy/PlanetWeather"));
                test.Configure();
                test.Setup(320,180);
                float atmosphere=body.AtmosphereCeiling/body.radius;
                test.material.SetVector("_WeatherAtmosphere",new Vector4(atmosphere,.45f,0,0));
                test.BuildColumns(atmosphere);
                test.Pose(summit.Float/body.radius,Vector3.up,Vector3.up);
                test.Draw();
                var day=test.Centre(test.light);
                test.Check(day.b>day.g*1.2f&&day.b>day.r*1.45f&&day.b>.015f,
                    $"Looking straight into the high daytime sun should still scatter blue air, got {day}");
                UnityEngine.Debug.Log($"Sunward daylight validation PASS. Summit atmosphere RGB {day.r:F3}, {day.g:F3}, {day.b:F3}.");

                const int size=32;
                test.Setup(size,size,1);
                test.material.SetFloat("_WeatherRadius",body.radius);
                test.material.SetVector("_WeatherAtmosphere",new Vector4(10000/body.radius,.9f,0,0));
                test.material.SetVector("_WeatherView",new Vector4(1,Mathf.Tan(30*Mathf.Deg2Rad),1,0));
                test.material.SetVector("_AirScattering",new Vector4(1,0,0,4));
                test.Pose(Vector3.up*(1+10/body.radius),Vector3.forward,Vector3.up);
                var occluder=new Texture2D(size,size,TextureFormat.RFloat,false,true);
                try
                {
                    test.material.SetFloat("_WeatherHasScaledDistance",1);
                    test.material.SetTexture("_WeatherScaledDistance",occluder);
                    var distances=new float[size*size];
                    float ratio=OpticalDepth(200)/OpticalDepth(100);
                    test.Check(ratio>3.7f&&ratio<4.3f,$"Doubling near-camera distance should quadruple optical depth, measured {ratio:F2}×");
                    UnityEngine.Debug.Log($"Near-camera quadratic haze PASS. Doubling distance raised optical depth {ratio:F2}×.");
                    var columns=new Texture2D(8,4,TextureFormat.RFloat,false,true);
                    try
                    {
                        test.material.SetVector("_WeatherAtmosphere",new Vector4(10000/body.radius,.9f,600/body.radius,1200/body.radius));
                        test.material.SetVector("_WeatherCloud",new Vector4(.6f,0,0,1));
                        test.material.SetVector("_WeatherLighting",new Vector4(.85f,0,1,1));
                        test.material.SetTexture("_WeatherGroundShadow",columns);
                        test.Pose(Vector3.up*(1+10/body.radius),new Vector3(0,.14f,1),new Vector3(0,.31f,1));
                        OpticalDepth(2200);
                        float clear=HazeThroughCloud(0);
                        float blocked=HazeThroughCloud(5);
                        test.Check(clear>.00005f&&clear>blocked*1.5f,$"Sunlit haze should be brighter through a cloud gap, measured {clear:F5} and {blocked:F5}");
                        UnityEngine.Debug.Log($"Cloud-gap light shafts PASS. Clear column {clear:F5}, blocked column {blocked:F5}.");
                        float HazeThroughCloud(float opticalDepth)
                        {
                            columns.SetPixelData(Enumerable.Repeat(opticalDepth,32).ToArray(),0);
                            columns.Apply(false);
                            test.Draw();
                            return test.Centre(test.light).r;
                        }
                    }
                    finally{DestroyImmediate(columns);}
                    float OpticalDepth(float metres)
                    {
                        Array.Fill(distances,metres);
                        occluder.SetPixelData(distances,0);
                        occluder.Apply(false);
                        test.Draw();
                        return -Mathf.Log(test.Centre(test.transmission).r);
                    }
                }
                finally{DestroyImmediate(occluder);}

                test.CheckSilhouettes(body.radius);

                // Full-resolution compositing has no weighted upsample. A bad
                // radiance or transmission pixel must still preserve the scene.
                var invalid=new Texture2D(size,size,TextureFormat.RGBAFloat,false,true);
                var opaque=new Texture2D(size,size,TextureFormat.RGBAFloat,false,true);
                try
                {
                    invalid.SetPixelData(Enumerable.Repeat(new Color(float.NaN,float.PositiveInfinity,0,1),size*size).ToArray(),0);
                    invalid.Apply(false);
                    opaque.SetPixelData(new Color[size*size],0);
                    opaque.Apply(false);
                    test.material.SetTexture("_WeatherIntegrated",invalid);
                    test.commands.Clear();
                    test.commands.SetRenderTarget(test.target);
                    var background=new Color(.14f,.23f,.37f,1);
                    test.commands.ClearRenderTarget(false,true,background);
                    test.commands.DrawProcedural(Matrix4x4.identity,test.material,3,MeshTopology.Triangles,3);
                    test.commands.DrawProcedural(Matrix4x4.identity,test.material,4,MeshTopology.Triangles,3);
                    foreach(var transmission in new[]{invalid,opaque})
                    {
                        test.material.SetTexture("_WeatherTransmission",transmission);
                        Graphics.ExecuteCommandBuffer(test.commands);
                        var visible=test.Centre(test.target);
                        test.Check(Mathf.Abs(visible.r-background.r)<.002f&&Mathf.Abs(visible.g-background.g)<.002f&&
                            Mathf.Abs(visible.b-background.b)<.002f,$"Invalid weather colour must leave the scene visible, got {visible}");
                    }
                    UnityEngine.Debug.Log("Native weather composite safety PASS. Invalid light and transmission left the scene visible.");
                }
                finally{DestroyImmediate(invalid);DestroyImmediate(opaque);}
            }
            finally
            {
                test.ReleaseBatchResources();
                DestroyImmediate(body);
                DestroyImmediate(host);
            }
        }
        /// <summary>Sky beside a tree, a hull or the horizon must look like open sky. Reduced-resolution air samples that
        /// straddle an edge stop at the nearer side, and once left the sky pixels there undimmed: a bright outline at night.</summary>
        void CheckSilhouettes(float radius)
        {
            const int size=96;
            foreach(float scale in new[]{.75f,.5f})
            {
                Setup(size,size,scale);
                material.SetFloat("_WeatherHasScaledDistance",0);
                material.SetFloat("_WeatherRadius",radius);
                material.SetVector("_WeatherAtmosphere",new Vector4(10000/radius,.9f,0,0));
                material.SetVector("_WeatherCloud",Vector4.zero);
                // A small piece of a 1440-line picture, so the sky changes from pixel to pixel as little as it does in play.
                material.SetVector("_WeatherView",new Vector4(1,Mathf.Tan(30*Mathf.Deg2Rad)*size/1440,1,0));
                // Reversed depth with the far plane at infinity: eye distance is .1 / depth.
                material.SetVector("_WeatherDepthProjection",new Vector4(0,.1f,1,0));
                Pose(Vector3.up*(1+10/radius),new Vector3(0,.05f,1),new Vector3(0,.2f,1));
                var random=new System.Random(7);var near=new float[size*size];
                for(int y=0;y<size;y++)for(int x=0;x<size;x++)
                {
                    int up=size-1-y;bool ground=up<31,hull=x<30&&up<52+x/3,leaves=x>55&&x<85&&up<80&&random.NextDouble()<.45;
                    near[y*size+x]=ground||hull||leaves?.1f/(leaves?40:60):0;
                }
                var shape=new Texture2D(size,size,TextureFormat.RFloat,false,true);
                try
                {
                    Color[] Render(float[] depths)
                    {
                        shape.SetPixelData(depths,0);shape.Apply(false);
                        material.SetTexture("_WeatherLocalDepth",shape);material.SetTexture("_WeatherSceneDepth",shape);
                        Draw();
                        var read=AsyncGPUReadback.Request(target,0,TextureFormat.RGBAFloat);read.WaitForCompletion();CheckRead(read);
                        return read.GetData<Color>().ToArray();
                    }
                    var open=Render(new float[size*size]);var seen=Render(near);
                    double worst=0,solid=0;int sky=0,wrong=0;
                    for(int i=0;i<seen.Length;i++)
                    {
                        double level=open[i].r+open[i].g+open[i].b,apart=Math.Abs(seen[i].r-open[i].r)+Math.Abs(seen[i].g-open[i].g)+Math.Abs(seen[i].b-open[i].b);
                        if(near[i]>0){solid=Math.Max(solid,apart/level);continue;}
                        sky++;worst=Math.Max(worst,apart/level);// Sky borrowed from a little way off, deep in leaves, may be a shade out. An outline is out by nearly everything.
                        if(apart>level*.2)wrong++;
                    }
                    string result=$"Silhouettes at {scale} scale: {wrong} of {sky} sky pixels wrong, worst {worst*100:F0}%, solid pixels differ from sky by up to {solid*100:F0}%";
                    UnityEngine.Debug.Log(result);
                    Check(solid>.3,"The silhouette test needs air that shows · "+result);
                    Check(wrong==0,"Sky beside an edge must match open sky · "+result);
                }
                finally{DestroyImmediate(shape);}
            }
            Setup(32,32,1);
        }
        void ReleaseBatchResources()
        {
            commands?.Dispose();commands=null;
            foreach(var rt in new[]{light,transmission,target,columns})
                if(rt!=null){rt.Release();DestroyImmediate(rt);}
            light=transmission=target=columns=null;
            if(depth!=null)DestroyImmediate(depth);
            if(material!=null)DestroyImmediate(material);
            depth=null;material=null;
        }
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]static void Install(){if(Array.IndexOf(Environment.GetCommandLineArgs(),"-atmosphere-validation")>=0)new GameObject("Atmosphere graphics validation").AddComponent<PlanetAirValidation>();}
        void Awake(){var args=Environment.GetCommandLineArgs();int index=Array.IndexOf(args,"-planet-output");output=index>=0?args[index+1]:"TestResults/Planetary/Atmosphere/Current";legacy=Array.IndexOf(args,"-atmosphere-legacy")>=0;report=new Report{mode=legacy?"legacy":"Rayleigh + Mie",gpu=SystemInfo.graphicsDeviceName};Directory.CreateDirectory(output);Application.targetFrameRate=-1;QualitySettings.vSyncCount=0;Application.logMessageReceived+=Log;}
        void Log(string text,string stack,LogType type){if(type==LogType.Error||type==LogType.Exception||type==LogType.Assert)report.runtimeErrors++;}
        void Check(bool value,string label){if(!value)throw new InvalidOperationException(label);report.checks.Add(label);}
        IEnumerator Start(){var run=Run();while(true){bool more;object next=null;try{more=run.MoveNext();if(more)next=run.Current;}catch(Exception e){report.status="FAIL";report.error=e.ToString();UnityEngine.Debug.LogException(e);break;}if(!more)break;yield return next;}File.WriteAllText(Path.Combine(output,"validation.json"),JsonUtility.ToJson(report,true));Application.Quit(report.status=="PASS"?0:1);}
        RenderTexture RT(int w,int h,string name){var rt=new RenderTexture(w,h,0,RenderTextureFormat.ARGBHalf,RenderTextureReadWrite.Linear){name=name,filterMode=FilterMode.Point};rt.Create();return rt;}
        void Setup(int w,int h,float scale=.5f){
            if(light!=null){light.Release();ArmyLifetime.Destroy(light);if(transmission!=null){transmission.Release();ArmyLifetime.Destroy(transmission);}target.Release();ArmyLifetime.Destroy(target);ArmyLifetime.Destroy(depth);}
            int rw=Mathf.CeilToInt(w*scale),rh=Mathf.CeilToInt(h*scale);
            light=RT(rw,rh,"Validation radiance");if(!legacy)transmission=RT(rw,rh,"Validation spectral transmission");target=RT(w,h,"Validation background");drawTargets[0]=light;drawTargets[1]=transmission;
            depth=new Texture2D(w,h,TextureFormat.RFloat,false,true);depth.SetPixelData(new float[w*h],0);depth.Apply(false,true);
            material.SetTexture("_WeatherLocalDepth",depth);material.SetTexture("_WeatherSceneDepth",depth);material.SetVector("_WeatherFullSize",new Vector4(w,h,1f/w,1f/h));material.SetVector("_WeatherHalfSize",new Vector4(rw,rh,1f/rw,1f/rh));
            material.SetTexture("_WeatherIntegrated",light);material.SetTexture("_WeatherTransmission",transmission);
        }
        void Pose(Vector3 eye,Vector3 forward,Vector3 sun){
            forward.Normalize();var right=Vector3.Cross(Mathf.Abs(forward.y)>.99f?Vector3.forward:Vector3.up,forward).normalized;var up=Vector3.Cross(forward,right);
            material.SetVector("_WeatherCentre",-eye);material.SetFloat("_WeatherEyeAltitude",eye.magnitude-1);material.SetVector("_WeatherForward",forward);material.SetVector("_WeatherRight",right);material.SetVector("_WeatherUp",up);material.SetVector("_WeatherSun",sun.normalized);
        }
        void Draw(bool fence=true){
            commands.Clear();commands.BeginSample(sampler);commands.SetRenderTarget(light);commands.ClearRenderTarget(false,true,Color.clear);
            if(!legacy){commands.SetRenderTarget(transmission);commands.ClearRenderTarget(false,true,Color.white);commands.SetRenderTarget(drawTargets,BuiltinRenderTextureType.None);}
            commands.SetViewport(new Rect(0,0,light.width,light.height));commands.DrawProcedural(Matrix4x4.identity,material,1,MeshTopology.Triangles,6);
            commands.SetRenderTarget(target);commands.SetViewport(new Rect(0,0,target.width,target.height));commands.ClearRenderTarget(false,true,new Color(.02f,.02f,.02f,1));
            if(!legacy){commands.DrawProcedural(Matrix4x4.identity,material,3,MeshTopology.Triangles,3);commands.DrawProcedural(Matrix4x4.identity,material,4,MeshTopology.Triangles,3);}else commands.DrawProcedural(Matrix4x4.identity,material,2,MeshTopology.Triangles,3);
            commands.EndSample(sampler);Graphics.ExecuteCommandBuffer(commands);
            if(fence){var read=AsyncGPUReadback.Request(target,0,0,1,0,1,0,1,TextureFormat.RGBAFloat);read.WaitForCompletion();CheckRead(read);}
        }
        static void CheckRead(AsyncGPUReadbackRequest read){if(read.hasError)throw new InvalidOperationException("Atmosphere GPU readback failed");}
        Color Centre(RenderTexture texture){var read=AsyncGPUReadback.Request(texture,0,texture.width/2,1,texture.height/2,1,0,1,TextureFormat.RGBAFloat);read.WaitForCompletion();CheckRead(read);return read.GetData<Color>()[0];}
        void Capture(string name){var read=AsyncGPUReadback.Request(target,0,TextureFormat.RGBA32);read.WaitForCompletion();CheckRead(read);var image=new Texture2D(target.width,target.height,TextureFormat.RGBA32,false,true);image.LoadRawTextureData(read.GetData<byte>());image.Apply();File.WriteAllBytes(Path.Combine(output,name+".png"),image.EncodeToPNG());ArmyLifetime.Destroy(image);}
        void BuildColumns(float atmosphere=.08333333f){
            columns=new RenderTexture(128,64,0,RenderTextureFormat.RGFloat,RenderTextureReadWrite.Linear){dimension=TextureDimension.Tex2DArray,volumeDepth=17,enableRandomWrite=true,filterMode=FilterMode.Bilinear,wrapMode=TextureWrapMode.Clamp};columns.Create();
            var compute=Resources.Load<ComputeShader>("MassiveArmy/PlanetAirOpticalDepth");compute.SetFloat("_AirHeight",atmosphere);compute.SetInt("_AirSlice",0);compute.SetTexture(0,"_AirColumnsWrite",columns);compute.Dispatch(0,16,8,1);material.SetTexture("_AirColumns",columns);
            var read=AsyncGPUReadback.Request(columns,0);read.WaitForCompletion();CheckRead(read);var values=read.GetData<Vector2>();
            foreach(int y in new[]{0,4,16,40,63})foreach(int x in new[]{0,4,16,64,127}){
                double height=atmosphere,alt=height*y*y/(63d*63),r=1+alt,horizon=-Math.Sqrt(alt*(2+alt))/r,mu=horizon+(1-horizon)*x*x/(127d*127),b=r*mu,c=(alt-height)*(2+alt+height),distance=Math.Max(0,-b+Math.Sqrt(Math.Max(0,b*b-c)));
                var actual=values[y*128+x];double[] expected=new double[2];const int count=8192;
                for(int i=0;i<count;i++){double t=(i+.5)*distance/count,h=Math.Max(0,Math.Sqrt(r*r+2*r*mu*t+t*t)-1);for(int j=0;j<2;j++){double scale=height*(j==0?.125:.01875);expected[j]+=Math.Exp(-h/scale)*distance/count/scale;}}
                Check(Math.Abs(actual.x-expected[0])<.08*Math.Max(.02,expected[0])&&Math.Abs(actual.y-expected[1])<.08*Math.Max(.02,expected[1]),"GPU sunlight density columns agree with independent 8192-step reference at "+x+","+y);
            }
        }
        void Configure(){
            material.SetVector("_WeatherBounds",new Vector4(-1,-1,1,1));material.SetVector("_WeatherView",new Vector4(16f/9,Mathf.Tan(30*Mathf.Deg2Rad),1,0));
            material.SetVector("_WeatherAtmosphere",new Vector4(.08333333f,.45f,.018f,.013f));material.SetFloat("_WeatherRadius",120000);material.SetFloat("_WeatherPrecisionEnabled",1);
            material.SetVector("_AirScattering",legacy?Vector4.zero:new Vector4(1,0,1,1));material.SetVector("_WeatherSunColour",Vector3.one);material.SetColor("_WeatherAirColour",new Color(.18f,.4f,.85f).linear);
            material.SetVector("_WeatherCloud",Vector4.zero);material.SetVector("_WeatherCloudColour",Vector3.one);material.SetVector("_WeatherLighting",new Vector4(.85f,0,0,1));material.SetVector("_WeatherLightEffects",new Vector4(.65f,.55f,.28f,1));material.SetVector("_WeatherCloudLod",new Vector4(12,1.65f,0,0));material.SetVector("_WeatherWind",new Vector4(0,1,1,1));material.SetVector("_WeatherDetailMotion",new Vector4(0,1,.25f,.4f));material.SetVector("_WeatherNoiseTuning",new Vector4(.45f,0,2,.3f));
        }
        void CheckPhysics(){
            var eye=new Vector3(0,1.0001f,0);Pose(eye,Vector3.up,new Vector3(.8f,.6f,0));Draw();var day=Centre(light);var clear=Centre(transmission);Check(day.b>day.r*1.4f&&day.b>day.g,"Daytime zenith is blue from wavelength-dependent scattering");Check(clear.b<clear.g&&clear.g<clear.r,"Blue light is extinguished more strongly than red along the view ray");var composed=Centre(target);Check(Mathf.Abs(composed.r-day.r-clear.r*.02f)<.005f&&Mathf.Abs(composed.g-day.g-clear.g*.02f)<.005f&&Mathf.Abs(composed.b-day.b-clear.b*.02f)<.005f,"RGB extinction and in-scattering composite onto the scene in the correct order");Capture("daytime-zenith");
            Pose(eye,new Vector3(1,.025f,0),new Vector3(1,.001f,0));Draw();var sunset=Centre(light);Check(sunset.r>sunset.b&&sunset.r>.001f,"Long sunset sunlight paths redden the horizon");Capture("sunset-horizon");
            Pose(eye,Vector3.up,Vector3.down);Draw();var night=Centre(light);Check(night.r+night.g+night.b<.0001f,"Planet occlusion removes direct atmospheric scattering on the night side");Capture("night");
            Pose(eye,Vector3.up,Vector3.up);material.SetVector("_AirScattering",new Vector4(1,0,4,4));Draw();var dense=Centre(transmission);Check(dense.r<clear.r&&dense.b<clear.b,"Higher atmospheric density reduces transmission");
            material.SetVector("_AirScattering",new Vector4(1,0,0,0));Draw();var vacuum=Centre(light);var transparent=Centre(transmission);Check(vacuum.r+vacuum.g+vacuum.b<.0001f&&transparent.r>.999f&&transparent.g>.999f&&transparent.b>.999f,"Zero scattering leaves a transparent atmosphere without created light");
            material.SetVector("_AirScattering",new Vector4(1,0,1,0));Draw();var noAerosol=Centre(light);material.SetVector("_AirScattering",new Vector4(1,0,1,1));Draw();Check(Centre(light).r>noAerosol.r,"Aerosols produce forward-scattered sunlight around the star");
            // Sealed foreground: the exterior integration starts after the wall depth.
            material.SetVector("_WeatherCabinEye",new Vector4(0,0,0,1));material.SetMatrix("_WeatherWorldToCabin",Matrix4x4.identity);material.SetVector("_WeatherAftMin",new Vector3(-200000,-200000,-200000));material.SetVector("_WeatherAftMax",new Vector3(200000,200000,200000));material.SetVector("_WeatherBridgeMin",Vector3.one*-200000);material.SetVector("_WeatherBridgeMax",Vector3.one*200000);Draw();Check(Centre(light).r<.0001f&&Centre(transmission).r>.999f,"Sealed cabin exclusion prevents atmospheric scattering inside the hull");material.SetVector("_WeatherCabinEye",Vector4.zero);
            Pose(new Vector3(0,0,-2.2f),new Vector3(.45f,0,1),Vector3.right);Draw();var orbit=Centre(light);Check(float.IsFinite(orbit.r)&&float.IsFinite(orbit.b),"Orbital limb integration remains finite");Capture("orbital-limb");
        }
        IEnumerator Run(){
            commands=new CommandBuffer{name="Atmosphere validation"};var shader=Resources.Load<Shader>(legacy?"MassiveArmy/PlanetWeatherLegacyValidation":"MassiveArmy/PlanetWeather");Check(shader!=null,"Atmosphere shader asset is available");material=new Material(shader);Configure();Setup(512,288);if(!legacy){BuildColumns();CheckPhysics();}
            // Same camera, density, cloud field, resolution and draw work in each mode.
            Setup(2560,1440);Configure();Pose(new Vector3(0,1.0001f,0),new Vector3(1,.12f,0),new Vector3(1,.3f,0));
            var noise=new Texture3D(2,2,2,TextureFormat.RFloat,false);noise.SetPixels(Enumerable.Repeat(Color.white,8).ToArray());noise.Apply();material.SetTexture("_WeatherNoise",noise);material.SetFloat("_WeatherNoiseSizeScale",1);material.SetFloat("_WeatherNoiseFrequency",1);material.SetVector("_WeatherCloud",new Vector4(.65f,216,1,1));
            recorder=sampler.GetRecorder();recorder.enabled=true;var times=new List<double>();var frames=new List<double>();var watch=new Stopwatch();
            for(int i=0;i<160;i++){watch.Restart();Draw();double elapsed=watch.Elapsed.TotalMilliseconds;if(i>=40){times.Add(elapsed);frames.Add(Time.unscaledDeltaTime*1000);}yield return null;}
            times.Sort();frames.Sort();report.samples=times.Count;report.medianMs=times[times.Count/2];report.p95Ms=times[(int)((times.Count-1)*.95)];report.frameMedianMs=frames[frames.Count/2];report.frameP95Ms=frames[(int)((frames.Count-1)*.95)];report.renderFramesPerSecond=1000/frames.Average();report.gpuMs=recorder.gpuSampleBlockCount>0?recorder.gpuElapsedNanoseconds/1e6:0;
            var process=Process.GetCurrentProcess();report.privateBytes=process.PrivateMemorySize64;report.workingSetBytes=process.WorkingSet64;report.managedBytes=GC.GetTotalMemory(false);report.unityAllocatedBytes=Profiler.GetTotalAllocatedMemoryLong();report.unityReservedBytes=Profiler.GetTotalReservedMemoryLong();report.graphicsDriverBytes=Profiler.GetAllocatedMemoryForGraphicsDriver();report.targetBytes=2560L*1440*8+1280L*720*8+2560L*1440*4+(legacy?0:1280L*720*8+128L*64*17*8);
            Check(report.runtimeErrors==0,"No runtime or shader errors");Capture("near-cloud-benchmark");Destroy(noise);
        }
        void OnDestroy(){Application.logMessageReceived-=Log;if(recorder!=null)recorder.enabled=false;commands?.Dispose();foreach(var rt in new[]{light,transmission,target,columns})if(rt!=null){rt.Release();Destroy(rt);}Destroy(depth);Destroy(material);}
    }
}



