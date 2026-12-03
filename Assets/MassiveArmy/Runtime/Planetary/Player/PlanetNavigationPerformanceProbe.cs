#if UNITY_EDITOR || SURVIVAL_NAVIGATION_PROBE
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Profiling;

namespace MassiveArmy.Planetary
{
    internal sealed class PlanetNavigationPerformanceProbe : MonoBehaviour
    {
        [Serializable]
        sealed class Sample { public double medianMs, p95Ms; public long managedBytes, allocatedMemory, reservedMemory; }
        [Serializable]
        sealed class Report { public string gpu, error, environment; public int width, height; public Sample baseline, station; }

        string output;
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Install()
        {
            var args = Environment.GetCommandLineArgs();
            int index = Array.IndexOf(args, "-navigation-performance");
            if (index < 0 || index + 1 >= args.Length) return;
            new GameObject("Navigation performance fixture").AddComponent<PlanetNavigationPerformanceProbe>().output = args[index + 1];
        }

        IEnumerator Start()
        {
            var report = new Report();
            using var measure = Measure(report);
            while (true)
            {
                object step;
                try { if (!measure.MoveNext()) break; step = measure.Current; }
                catch (Exception error) { report.error = error.ToString(); break; }
                yield return step;
            }
            File.WriteAllText(output, JsonUtility.ToJson(report, true));
            if (!Application.isEditor) Application.Quit(report.error == null ? 0 : 1);
        }

        IEnumerator<object> Measure(Report report)
        {
            var app = FindAnyObjectByType<BattleApp>();
            app.StartSurvivalGame();
            var world = FindAnyObjectByType<PlanetDevelopment>();
            world.offlineWorldId = "NavigationPerformance";
            Application.targetFrameRate = -1;
            QualitySettings.vSyncCount = 0;
            double deadline = Time.realtimeSinceStartupAsDouble + 120;
            while (!world.Ready || world.ShipForValidation?.HasNavigationTable != true)
            {
                if (Time.realtimeSinceStartupAsDouble > deadline) throw new TimeoutException("Survival fixture did not initialise");
                yield return null;
            }
            var ship = world.ShipForValidation;
            var table = ship.VisualForValidation.transform.Find("Holographic navigation table");
            var feet = table.localPosition + table.localRotation * new Vector3(0, -1.18f, -2.3f);
            world.PlayerForValidation.RestoreShipView(ship, feet, table.localRotation * Vector3.forward, 14);
            world.Paused = true;
            report.environment = Application.isEditor ? "Unity Editor Play Mode" : "Standalone";
            report.gpu = SystemInfo.graphicsDeviceName;
            report.width = Screen.width;
            report.height = Screen.height;
            table.gameObject.SetActive(false);
            yield return MeasureFrames(result => report.baseline = result);
            table.gameObject.SetActive(true);
            yield return MeasureFrames(result => report.station = result);
        }

        static IEnumerator MeasureFrames(Action<Sample> complete)
        {
            const int frames = 180;
            for (int i = 0; i < 120; i++) yield return null;
            var timings = new double[frames];
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            double previous = Time.realtimeSinceStartupAsDouble;
            for (int i = 0; i < frames; i++)
            {
                yield return null;
                double now = Time.realtimeSinceStartupAsDouble;
                timings[i] = (now - previous) * 1000;
                previous = now;
            }
            allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
            Array.Sort(timings);
            complete(new Sample { medianMs = timings[frames / 2], p95Ms = timings[(int)(frames * .95) - 1],
                managedBytes = allocated, allocatedMemory = Profiler.GetTotalAllocatedMemoryLong(),
                reservedMemory = Profiler.GetTotalReservedMemoryLong() });
        }
    }
}
#endif


