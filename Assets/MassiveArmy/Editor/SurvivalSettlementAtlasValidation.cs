using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MassiveArmy.Planetary;
using UnityEditor;
using UnityEngine;

namespace MassiveArmy.EditorTools
{
    public static partial class SurvivalSettlementValidation
    {
        public static void RunAll()
        {
            FoundationAndAtlas();
            Transportation();
            SurvivalRoadValidation.Run();
            SurvivalSettlementLayoutValidation.Run();
        }
        [Serializable]
        sealed class ScaleSample
        {
            public int requested, sites, attempts, routes, candidates;
            public double atlasMilliseconds, graphMilliseconds;
            public long atlasAllocatedBytes, graphAllocatedBytes;
        }

        [Serializable]
        sealed class ScaleMeasurements
        {
            public string scope = "Unity Mono worker CPU elapsed time and thread allocations on a 120 km radius, analytic terrain planet. Standalone rendering is measured separately.";
            public List<ScaleSample> samples = new List<ScaleSample>();
        }

        static SurvivalSettlementTerrain FixtureTerrain(float ocean = -500)
        {
            var planet = ScriptableObject.CreateInstance<PlanetDefinition>();
            try
            {
                planet.radius = 120000;
                planet.terrainHeight = 120;
                planet.oceanHeight = ocean;
                return SurvivalSettlementTerrain.Capture(planet);
            }
            finally { UnityEngine.Object.DestroyImmediate(planet); }
        }

        public static void FoundationAndAtlas()
        {
            Foundation();
            Atlas();
        }

        [MenuItem("Survival/Validation/Settlement distributions and spatial queries")]
        public static void Atlas() => RunSuite("atlas", report =>
        {
            var terrain = FixtureTerrain();
            var water = FixtureTerrain(500);
            var settings = new SurvivalSettlementSettings();
            Task.Run(() =>
            {
                var atlas = SurvivalSettlementAtlas.Generate(terrain, settings, CancellationToken.None);
                var repeat = SurvivalSettlementAtlas.Generate(terrain, settings, CancellationToken.None);
                report.Check(atlas.Sites.Length == settings.settlementCount, "All requested sites fit on the dry planet");
                var ids = new HashSet<ulong>();
                var names = new HashSet<string>();
                long population = 0;
                for (int i = atlas.Sites.Length - 1; i >= 0; i--)
                {
                    var a = atlas.Sites[i];
                    var b = repeat.Sites[i];
                    report.Check(ids.Add(a.Id) && a.Id == b.Id && a.RegionId == b.RegionId && a.PlanetId == terrain.BodyId, "Stable, unique and planet-relative identities");
                    report.Check(names.Add(a.Name) && a.Name == b.Name && a.Direction.Equals(b.Direction) && a.Population == b.Population, "Stable names, positions, demography in reverse visit order");
                    report.Check(a.Population > 0 && a.ResidentialCapacity >= a.Population && a.Radius > 0 && a.EstimatedBuildings > 0, "Physical and demographic capacity");
                    report.Check(a.Elevation > terrain.OceanHeight && Math.Abs(a.Elevation - terrain.BaseHeight(a.Direction)) < .002f && a.Grade <= settings.maxSlope, "Terrain suitability constraints");
                    population += a.Population;
                    for (int j = 0; j < i; j++)
                        report.Check(CubeSphere.ArcDistance(a.Direction, atlas.Sites[j].Direction, terrain.Radius) >= settings.minSeparationMetres - .1f, "Minimum spherical site spacing");
                }
                report.Check(population == atlas.TotalPopulation, "Planet population aggregation");
                var results = new List<int>();
                foreach (CubeFace face in Enum.GetValues(typeof(CubeFace)))
                    foreach (float edge in new[] { -1.001f, -.999f, 0, .999f, 1.001f })
                    {
                        var query = CubeSphere.Direction(face, new Vector2(edge, -.712f));
                        var ordered = Enumerable.Range(0, atlas.Sites.Length).OrderBy(i => (query - atlas.Sites[i].Direction).sqrMagnitude).ThenBy(i => i).ToArray();
                        atlas.Nearest(query, 7, results);
                        report.Check(results.SequenceEqual(ordered.Take(7)), "Exact nearest neighbours across face seams");
                        atlas.Nearby(query, 40000, results);
                        var expected = ordered.Where(i => CubeSphere.ArcDistance(query, atlas.Sites[i].Direction, terrain.Radius) <= 40000).OrderBy(i => i);
                        report.Check(results.SequenceEqual(expected), "Exact spherical range query");
                    }
                var wet = SurvivalSettlementAtlas.Generate(water, settings, CancellationToken.None);
                report.Check(wet.Sites.Length == 0 && wet.CandidateAttempts <= settings.settlementCount * 32, "Bounded rejection on a submerged planet");
                settings.enabled = false;
                report.Check(SurvivalSettlementAtlas.Generate(terrain, settings, CancellationToken.None).Sites.Length == 0, "Disabled configurations generate no sites");
                bool cancelled = false;
                try { SurvivalSettlementAtlas.Generate(terrain, settings, new CancellationToken(true)); }
                catch (OperationCanceledException) { cancelled = true; }
                report.Check(cancelled, "Cancelled generation does not publish an atlas");
            }).GetAwaiter().GetResult();
            report.completed.Add("Stable distribution, identity, names, suitability, spacing, capacity, exact spatial queries and cancellation");
        });
    }
}
