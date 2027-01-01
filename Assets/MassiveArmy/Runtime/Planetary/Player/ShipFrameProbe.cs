#if UNITY_EDITOR || SURVIVAL_SHIP_FRAME_PROBE
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Profiling;

namespace MassiveArmy.Planetary
{
    /// <summary>Standalone frame-time measurement of the survival ship. Launch the build made by
    /// SurvivalBuild.ShipFrameProbeClient with -ship-frame-probe &lt;folder&gt;. It uses its own save slot.</summary>
    internal sealed class ShipFrameProbe : MonoBehaviour
    {
        [Serializable] sealed class Sample
        {
            public string scene, variant;
            public int frames;
            public double frameMedianMs, frameP95Ms, gpuMedianMs, gpuP95Ms, mainThreadMedianMs, renderThreadMedianMs;
            public long triangles, drawCalls, setPassCalls;
        }
        [Serializable] sealed class Report
        {
            public string status = "FAIL", error = "", gpu, api, cpu, ship;
            public int width, height, shipTriangles;
            public float cloudScale;
            public long allocatedMemory, reservedMemory, graphicsMemory;
            public List<Sample> samples = new List<Sample>();
        }

        const int Warm = 120, Measured = 300;
        string folder;
        readonly Report report = new Report();
        readonly FrameTiming[] timing = new FrameTiming[1];

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Install()
        {
            var args = Environment.GetCommandLineArgs();
            int at = Array.IndexOf(args, "-ship-frame-probe");
            if (at < 0 || at + 1 >= args.Length) return;
            new GameObject("Ship frame probe").AddComponent<ShipFrameProbe>().folder = Path.GetFullPath(args[at + 1]);
        }

        IEnumerator Start()
        {
            Directory.CreateDirectory(folder);
            var steps = Drive();
            while (true)
            {
                object step;
                try { if (!steps.MoveNext()) { report.status = "PASS"; break; } step = steps.Current; }
                catch (Exception error) { report.error = error.ToString(); break; }
                yield return step;
            }
            File.WriteAllText(Path.Combine(folder, "report.json"), JsonUtility.ToJson(report, true));
            if (!Application.isEditor) Application.Quit(report.status == "PASS" ? 0 : 1);
        }

        IEnumerator<object> Drive()
        {
            // The menu hides itself only once it exists.
            for (int i = 0; i < 90; i++) yield return null;
            FindAnyObjectByType<BattleApp>().StartSurvivalGame();
            var world = FindAnyObjectByType<PlanetDevelopment>();
            world.offlineWorldId = "ShipFrameProbe-" + Guid.NewGuid().ToString("N");
            QualitySettings.vSyncCount = 0; Application.targetFrameRate = -1;
            double deadline = Time.realtimeSinceStartupAsDouble + 180;
            while (!world.Ready || world.ShipForValidation == null || world.PlayerForValidation == null)
            {
                if (Time.realtimeSinceStartupAsDouble > deadline) throw new TimeoutException("Survival did not initialise");
                yield return null;
            }
            double settle = Time.realtimeSinceStartupAsDouble + 12;
            while (Time.realtimeSinceStartupAsDouble < settle) yield return null;

            var ship = world.ShipForValidation; var player = world.PlayerForValidation;
            report.gpu = SystemInfo.graphicsDeviceName; report.api = SystemInfo.graphicsDeviceType.ToString(); report.cpu = SystemInfo.processorType;
            report.ship = ship.Assembly.Grid ? "grid" : "legacy"; report.cloudScale = world.definition.weather.EffectiveRenderScale;
            foreach (var filter in ship.VisualForValidation.GetComponentsInChildren<MeshFilter>())
                if (filter.name.EndsWith("LOD0") && filter.sharedMesh != null)
                    for (int i = 0; i < filter.sharedMesh.subMeshCount; i++) report.shipTriangles += (int)(filter.sharedMesh.GetIndexCount(i) / 3);
            world.AutomaticPlayerStep = false;

            void Outside(Vector3 local, bool towardsShip, float look)
            {
                var from = ship.LocalToBodyPrecise(local); var at = ship.LocalToBodyPrecise(Vector3.zero);
                var facing = (at - from).Float; if (!towardsShip) facing = -facing;
                player.Enter(from.Float.normalized, facing.normalized);
                player.Step(0, Vector2.zero, new Vector2(0, look));
            }
            // Inside the navigation room, looking forward through the deck.
            var table = ship.VisualForValidation.transform.Find("Holographic navigation table");
            var feet = table.localPosition + table.localRotation * new Vector3(0, -1.18f, -2.3f);
            foreach (var step in Scene(world, ship, "cabin", () => player.RestoreShipView(ship, feet, Vector3.forward, 8))) yield return step;
            foreach (var step in Scene(world, ship, "outside-near", () => Outside(new Vector3(16, 0, 22), true, 60))) yield return step;
            foreach (var step in Scene(world, ship, "outside-far", () => Outside(new Vector3(60, 0, 90), true, 40))) yield return step;
            foreach (var step in Scene(world, ship, "outside-aft", () => Outside(new Vector3(9, 0, -26), true, 40))) yield return step;
            foreach (var step in Scene(world, ship, "open-sky", () => Outside(new Vector3(60, 0, 90), false, 260))) yield return step;
            // Last, because leaving the pilot seat again would need an exit walk.
            player.RestoreShipView(ship, ship.PilotExitPoint, Vector3.forward, 0);
            world.SetShipControl(true);
            for (int i = 0; i < 30; i++) yield return null;
            if (!world.IsPiloting) throw new InvalidOperationException("Could not take the pilot seat: " + world.SurvivalNotice);
            foreach (var step in Scene(world, ship, "pilot-seat", () => { })) yield return step;

            report.allocatedMemory = Profiler.GetTotalAllocatedMemoryLong(); report.reservedMemory = Profiler.GetTotalReservedMemoryLong();
            report.graphicsMemory = Profiler.GetAllocatedMemoryForGraphicsDriver();
        }

        IEnumerable<object> Scene(PlanetDevelopment world, PlanetSpacecraft ship, string name, Action place)
        {
            var weather = world.WeatherForValidation; var visual = ship.VisualForValidation;
            foreach (var variant in new[] { "all", "no-ship", "no-clouds" })
            {
                var renderers = visual.GetComponentsInChildren<Renderer>();
                place();
                foreach (var r in renderers) if (r != null) r.forceRenderingOff = variant == "no-ship";
                weather.Enabled = variant != "no-clouds";
                foreach (var step in Measure(name, variant)) yield return step;
                foreach (var r in renderers) if (r != null) r.forceRenderingOff = false;
            }
            weather.Enabled = true;
        }

        IEnumerable<object> Measure(string scene, string variant)
        {
            for (int i = 0; i < Warm; i++) yield return null;
            using var triangles = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Triangles Count");
            using var draws = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Draw Calls Count");
            using var passes = ProfilerRecorder.StartNew(ProfilerCategory.Render, "SetPass Calls Count");
            var frame = new List<double>(); var gpu = new List<double>(); var main = new List<double>(); var render = new List<double>();
            double previous = Time.realtimeSinceStartupAsDouble;
            for (int i = 0; i < Measured; i++)
            {
                FrameTimingManager.CaptureFrameTimings();
                yield return null;
                double now = Time.realtimeSinceStartupAsDouble; frame.Add((now - previous) * 1000); previous = now;
                if (FrameTimingManager.GetLatestTimings(1, timing) == 0) continue;
                if (timing[0].gpuFrameTime > 0) gpu.Add(timing[0].gpuFrameTime);
                main.Add(timing[0].cpuMainThreadFrameTime); render.Add(timing[0].cpuRenderThreadFrameTime);
            }
            report.samples.Add(new Sample
            {
                scene = scene, variant = variant, frames = frame.Count,
                frameMedianMs = At(frame, .5), frameP95Ms = At(frame, .95), gpuMedianMs = At(gpu, .5), gpuP95Ms = At(gpu, .95),
                mainThreadMedianMs = At(main, .5), renderThreadMedianMs = At(render, .5),
                triangles = triangles.Valid ? triangles.LastValue : -1, drawCalls = draws.Valid ? draws.LastValue : -1, setPassCalls = passes.Valid ? passes.LastValue : -1
            });
            report.width = Screen.width; report.height = Screen.height;
            if (variant == "all")
            {
                ScreenCapture.CaptureScreenshot(Path.Combine(folder, scene + ".png"));
                for (int i = 0; i < 5; i++) yield return null;
            }
        }

        static double At(List<double> values, double fraction)
        {
            if (values.Count == 0) return -1;
            values.Sort();
            return values[Math.Min(values.Count - 1, (int)(values.Count * fraction))];
        }
    }
}
#endif
