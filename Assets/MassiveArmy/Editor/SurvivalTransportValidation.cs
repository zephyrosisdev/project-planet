using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using MassiveArmy.Planetary;
using UnityEditor;
using UnityEngine;

namespace MassiveArmy.EditorTools
{
    public static partial class SurvivalSettlementValidation
    {
        [MenuItem("Survival/Validation/Settlement transportation and scale sweep")]
        public static void Transportation() => RunSuite("transportation", report =>
        {
            var terrain = FixtureTerrain();
            var timings = new ScaleMeasurements();
            Task.Run(() =>
            {
                foreach (int size in new[] { 10, 100, 250, 500, 1000, 5000 })
                {
                    var settings = new SurvivalSettlementSettings { settlementCount = size };
                    var timer = Stopwatch.StartNew();
                    long startAllocation = GC.GetAllocatedBytesForCurrentThread();
                    var atlas = SurvivalSettlementAtlas.Generate(terrain, settings, CancellationToken.None);
                    var row = new ScaleSample { requested = size, sites = atlas.Sites.Length, attempts = atlas.CandidateAttempts, atlasMilliseconds = timer.Elapsed.TotalMilliseconds, atlasAllocatedBytes = GC.GetAllocatedBytesForCurrentThread() - startAllocation };
                    startAllocation = GC.GetAllocatedBytesForCurrentThread();
                    timer.Restart();
                    var graph = SurvivalTransportGraph.Generate(terrain, settings, atlas, CancellationToken.None);
                    row.graphMilliseconds = timer.Elapsed.TotalMilliseconds;
                    row.graphAllocatedBytes = GC.GetAllocatedBytesForCurrentThread() - startAllocation;
                    row.routes = graph.Routes.Length;
                    row.candidates = graph.CandidateCount;
                    timings.samples.Add(row);
                    report.Check(row.sites == size, "Configured dry-land settlement count " + size);
                    report.Check(graph.Components == 1 && row.routes >= size - 1, "All sites logically connected " + size);
                    report.Check(row.candidates <= size * (settings.candidateNeighbours + 4), "Sparse graph candidate bound");
                    var union = new int[size];
                    for (int i = 0; i < size; i++) union[i] = i;
                    int Root(int i) { while (union[i] != i) { union[i] = union[union[i]]; i = union[i]; } return i; }
                    var ids = new HashSet<ulong>();
                    var pairs = new HashSet<(int, int)>();
                    int crossedFaces = 0;
                    foreach (var route in graph.Routes)
                    {
                        int a = route.A, b = route.B;
                        report.Check(a != b && a >= 0 && a < size && b >= 0 && b < size, "Valid, distinct route terminals");
                        report.Check(pairs.Add((Math.Min(a, b), Math.Max(a, b))) && ids.Add(route.Id), "One stable edge per pair");
                        var points = route.Directions;
                        report.Check(points.Length >= 2 && (points[0] - atlas.Sites[a].Direction).sqrMagnitude < 1e-10f && (points[points.Length - 1] - atlas.Sites[b].Direction).sqrMagnitude < 1e-10f, "Corridors meet both exact settlement centres");
                        report.Check(route.WaterSegments.Length == points.Length - 1, "One crossing designation per segment");
                        for (int j = 1; j < points.Length; j++)
                        {
                            report.Check(!route.WaterSegments[j - 1] && Math.Abs(points[j].sqrMagnitude - 1) < .0001f && points[j] != points[j - 1], "Dry routes retain distinct spherical points");
                            if (PlanetStreamedTerrain.Patch.At(points[j - 1], 4).face != PlanetStreamedTerrain.Patch.At(points[j], 4).face) crossedFaces++;
                        }
                        union[Root(a)] = Root(b);
                    }
                    for (int i = 0; i < size; i++) report.Check(Root(i) == Root(0), "Reachable from settlement zero");
                    report.Check(crossedFaces > 0, "Global corridors traverse cube-face boundaries");
                    if (size != 100) continue;
                    var repeat = SurvivalTransportGraph.Generate(terrain, settings, atlas, CancellationToken.None);
                    report.Check(graph.Routes.Length == repeat.Routes.Length, "Stable graph topology");
                    for (int i = graph.Routes.Length - 1; i >= 0; i--)
                    {
                        var a = graph.Routes[i]; var b = repeat.Routes[i];
                        report.Check(a.Id == b.Id && a.Directions.Length == b.Directions.Length, "Stable route identity and subdivision");
                        for (int j = 0; j < a.Directions.Length; j++) report.Check(a.Directions[j].Equals(b.Directions[j]), "Reloads preserve route centreline");
                    }
                }
            }).GetAwaiter().GetResult();
            File.WriteAllText(Path.Combine(Output, "scales.json"), JsonUtility.ToJson(timings, true));
            report.completed.Add("Six settlement densities, graph reachability, duplicate edges, cube-face crossings, deterministic geometry and bounded candidates");
        });
    }
}
