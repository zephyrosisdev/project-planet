using System;
using UnityEngine;
using UnityEngine.Profiling;

namespace MassiveArmy.Planetary
{
    // Scale only cosmetic interest. A slow frame cannot reduce collision or interaction reach.
    internal sealed class SurvivalSettlementPerformance
    {
        readonly FrameTiming[] timing = new FrameTiming[1];
        double nextSample;
        int high, low;
        internal float Scale { get; private set; } = 1;
        internal float FrameMilliseconds { get; private set; }
        internal double GpuMilliseconds { get; private set; }
        internal long AllocatedBytes { get; private set; }
        internal double ViewMilliseconds { get; private set; }
        internal void RecordView(double elapsed)
        {
            ViewMilliseconds = ViewMilliseconds <= 0 ? elapsed : ViewMilliseconds + .09*(elapsed-ViewMilliseconds);
        }
        internal void Update(SurvivalSettlementSettings settings)
        {
            float frame = Mathf.Min(250,Time.unscaledDeltaTime*1000);
            if (frame > 0) FrameMilliseconds = FrameMilliseconds <= 0 ? frame : Mathf.Lerp(FrameMilliseconds,frame,.06f);
            double now = Time.unscaledTimeAsDouble;
            if (now < nextSample) return;
            nextSample = now + .5;
            FrameTimingManager.CaptureFrameTimings();
            if (FrameTimingManager.GetLatestTimings(1,timing) > 0) GpuMilliseconds = timing[0].gpuFrameTime;
            AllocatedBytes = Profiler.GetTotalAllocatedMemoryLong();
            if (!settings.adaptiveDetail) { Scale = 1; high = low = 0; return; }
            double budget = 1000.0 / Math.Max(1,settings.targetFrameRate);
            double load = Math.Max(Math.Max(FrameMilliseconds,GpuMilliseconds)/budget,ViewMilliseconds/settings.mainThreadBudgetMs);
            high = load > 1.13 ? high+1 : 0;
            low = load < .83 ? low+1 : 0;
            if (high >= 4) { Scale = Mathf.Max(.55f,Scale-.15f); high = low = 0; }
            else if (low >= 10) { Scale = Mathf.Min(1,Scale+.15f); high = low = 0; }
        }
    }
}
