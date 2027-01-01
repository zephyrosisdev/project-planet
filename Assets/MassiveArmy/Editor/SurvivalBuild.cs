using System;
using System.IO;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.Rendering;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace MassiveArmy.EditorTools {
    public static class SurvivalBuild {
        internal static bool DedicatedBuildActive {get;private set;}
        [MenuItem("Massive Army/Build/Windows Client")]
        public static void Client()=>Build(false);
        [MenuItem("Massive Army/Build/Windows Dedicated Server")]
        public static void Server()=>Build(true);
        public static void PlaytestClient(string output)=>Build(false,output:output);
        public static void PlaytestServer(string output)=>Build(true,output:output);
        public static void GraphicsProbeClient()=>Build(false,true);
        public static void WeatherTraceClient()=>Build(false,false,true);
        public static void ShipFrameProbeClient()=>Build(false,output:"TestResults/ShipPerformance/Client/ShipFrameProbe.exe",define:"SURVIVAL_SHIP_FRAME_PROBE");
        public static void NaturePresentationClients(){GraphicsProbeClient();WeatherTraceClient();}
        public static void PresentationClients(){GraphicsProbeClient();Client();}
        public static void MultiplayerPresentationValidation(){Server();GraphicsProbeClient();Client();}
        public static void TestClockValidation(){Server();GraphicsProbeClient();Client();WeatherTraceClient();}
        public static void TestClockProbeBuild(){Server();GraphicsProbeClient();}
        public static void ShipRecallValidation(){Server();GraphicsProbeClient();WeatherTraceClient();}
        public static void ShipLandingPresentationValidation(){Server();WeatherTraceClient();}
        static void Build(bool server,bool graphicsProbe=false,bool weatherTrace=false,string output=null,string define=null){
            var worldPreset=MassiveArmy.Planetary.SurvivalWorldPreset.Load();
            const BuildTarget target=BuildTarget.StandaloneWindows64;
            if(!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Standalone,target))throw new InvalidOperationException("Install Windows Build Support for this Unity editor");
            string variations=Path.Combine(EditorApplication.applicationContentsPath,"PlaybackEngines/WindowsStandaloneSupport/Variations");
            if(server&&(!Directory.Exists(variations)||
                (Directory.GetDirectories(variations,"win64_server*mono").Length==0&&
                 Directory.GetDirectories(variations,"win64_server*coreclr").Length==0)))
                throw new InvalidOperationException("Install Windows Dedicated Server Build Support for Unity "+Application.unityVersion);
            output??=weatherTrace?"Builds/WeatherTraceClient/SyntheticFront.exe":graphicsProbe?"TestResults/Multiplayer/GraphicsProbeClient/SyntheticFrontGraphicsProbe.exe":server?"Builds/WindowsServer/SyntheticFrontServer.exe":"Builds/WindowsClient/SyntheticFront.exe";
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            // An empty server scene prevents any offline/render bootstrap from running.
            const string serverScene="Assets/MassiveArmy/Generated/SurvivalServer.unity";
            if(server){
                if(!Application.isBatchMode&&!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())return;
                Directory.CreateDirectory("Assets/MassiveArmy/Generated");
                var previous=SceneManager.GetActiveScene();
                if(!Application.isBatchMode&&string.IsNullOrEmpty(previous.path))throw new InvalidOperationException("Save the untitled scene before building a dedicated server.");
                var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,Application.isBatchMode?NewSceneMode.Single:NewSceneMode.Additive);
                EditorSceneManager.SaveScene(scene,serverScene);
                if(!Application.isBatchMode){EditorSceneManager.CloseScene(scene,true);SceneManager.SetActiveScene(previous);}AssetDatabase.Refresh();
            }
            BuildReport report;DedicatedBuildActive=server;
            try{report=BuildPipeline.BuildPlayer(new BuildPlayerOptions{
                scenes=new[]{server?serverScene:"Assets/Scenes/MassiveBattle.unity"},locationPathName=output,target=target,
                subtarget=(int)(server?StandaloneBuildSubtarget.Server:StandaloneBuildSubtarget.Player),options=BuildOptions.None,
                extraScriptingDefines=define!=null?new[]{define}:graphicsProbe?new[]{"SURVIVAL_GRAPHICS_PROBE"}:weatherTrace?new[]{"SURVIVAL_WEATHER_TRACE"}:Array.Empty<string>()
            });}finally{DedicatedBuildActive=false;}
            if(report.summary.result!=BuildResult.Succeeded)throw new InvalidOperationException("Build failed: "+report.summary.result+"; errors="+report.summary.totalErrors);
            string probeMarker=Path.Combine(Path.GetDirectoryName(output),"session-probe.version");
            if(server)File.WriteAllText(Path.Combine(Path.GetDirectoryName(output),"load-probe.version"),"3");
            if(server||graphicsProbe)File.WriteAllText(probeMarker,MassiveArmy.Industrial.SurvivalServerConfig.Protocol.ToString());else if(File.Exists(probeMarker))File.Delete(probeMarker);
            string dockMarker=Path.Combine(Path.GetDirectoryName(output),"dock-probe.version");if(server||graphicsProbe)File.WriteAllText(dockMarker,"1");else if(File.Exists(dockMarker))File.Delete(dockMarker);
            if(graphicsProbe)File.WriteAllText(Path.Combine(Path.GetDirectoryName(output),"graphics-probe-only"),"Survival diagnostic fixture only. Offline army/RTS compute kernels omitted. Not a release, RTS, capacity or performance acceptance build. See SurvivalServerShaderFilter.RetiredRtsShaders for the exact exclusion list.");
            File.WriteAllText(Path.Combine(Path.GetDirectoryName(output),"survival-only"),"Offline survival and multiplayer. RTS/army modes and their stress benchmarks are retired.");
            File.WriteAllText(Path.Combine(Path.GetDirectoryName(output),"world-preset.example.json"),JsonUtility.ToJson(worldPreset,true));
            if (!graphicsProbe && !weatherTrace && define == null)
                InstallLaunchers(Path.GetDirectoryName(output), server);
            Debug.Log("Built "+Path.GetFullPath(output));
        }

        static void InstallLaunchers(string folder, bool server)
        {
            if (!server)
            {
                File.Copy("Tools/Launchers/RunSinglePlayer.bat", Path.Combine(folder, "RunSinglePlayer.bat"), true);
                return;
            }

            string config = Path.Combine(folder, "server.json");
            if (!File.Exists(config)) File.Copy("Server/server.example.json", config);
            File.Copy("Tools/Launchers/RunServer.bat", Path.Combine(folder, "RunServer.bat"), true);
            File.Copy("Tools/Launchers/RunServer.ps1", Path.Combine(folder, "RunServer.ps1"), true);
        }
    }
    // RTS was retired by the user on 2026-11-13. All player builds omit its
    // compute kernels; survival terrain, surface sampling and rendering remain.
    public sealed class SurvivalServerShaderFilter:IPreprocessShaders,IPreprocessComputeShaders {
        internal static readonly HashSet<string> RetiredRtsShaders=new HashSet<string>{"Battle","Rts","Navigation","SwarmNavigation","PlanetDevelopment","PlanetEncounter","PlanetCommands","PlanetGoal","PlanetRegionalCosts","PlanetVehicles","ZombieNoise","AiAreaQuery","CombatPresentation","Crowd","BenchmarkSetup"};
        public int callbackOrder=>int.MaxValue;
        public void OnProcessShader(Shader shader,ShaderSnippetData snippet,IList<ShaderCompilerData> data){if(SurvivalBuild.DedicatedBuildActive)data.Clear();}
        public void OnProcessComputeShader(ComputeShader shader,string kernel,IList<ShaderCompilerData> data){
            if(SurvivalBuild.DedicatedBuildActive){data.Clear();return;}
            string path=AssetDatabase.GetAssetPath(shader);if(path.StartsWith("Assets/MassiveArmy/Resources/MassiveArmy/",StringComparison.Ordinal)&&RetiredRtsShaders.Contains(Path.GetFileNameWithoutExtension(path)))data.Clear();
        }
    }
}
