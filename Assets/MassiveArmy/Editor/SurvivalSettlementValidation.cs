using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using MassiveArmy.Planetary;
using UnityEditor;
using UnityEngine;

namespace MassiveArmy.EditorTools
{
    public static partial class SurvivalSettlementValidation
    {
        const string Output = "TestResults/Planetary/ProceduralSettlements";

        [Serializable]
        sealed class Report
        {
            public string status, error;
            public int assertions;
            public List<string> completed = new List<string>();

            public void Check(bool condition, string description)
            {
                if (!condition) throw new InvalidOperationException(description);
                assertions++;
            }
        }

        static void RunSuite(string name, Action<Report> suite)
        {
            Directory.CreateDirectory(Output);
            var report = new Report();
            try
            {
                suite(report);
                report.status = "PASS";
                Debug.Log($"Survival settlements {name} passed {report.assertions} assertions");
            }
            catch (Exception error)
            {
                report.status = "FAIL";
                report.error = error.ToString();
                throw;
            }
            finally { File.WriteAllText(Path.Combine(Output, name + ".json"), JsonUtility.ToJson(report, true)); }
        }

        [MenuItem("Survival/Validation/Settlement terrain and identity")]
        public static void Foundation() => RunSuite("foundation", report =>
        {
            var authored = SurvivalWorldPreset.Load();
            var home = SurvivalWorldPresetData.Parse(JsonUtility.ToJson(authored)).CreateHome(73129);
            try
            {
                report.Check(home.settlements != null && home.settlements.enabled && home.settlements.settlementCount == 100, "Shipped home preset preserves settlement configuration");
            }
            finally { UnityEngine.Object.DestroyImmediate(home); }
            var definition = ScriptableObject.CreateInstance<PlanetDefinition>();
            try
            {
                report.Check(definition.settlements.enabled, "New planet settlement defaults");
                definition.settlements.seedOffset = 271;
                string snapshot = JsonUtility.ToJson(definition);
                definition.OverwriteSavedDefinition("{\"radius\":64000}");
                report.Check(!definition.settlements.enabled, "Legacy planet remains uninhabited");
                definition.OverwriteSavedDefinition(snapshot);
                report.Check(definition.settlements.enabled && definition.settlements.seedOffset == 271, "Round trip restores settlement settings");
                var firstSeed = SurvivalSettlementTerrain.Capture(definition).CivilisationSeed(definition.settlements);
                definition.settlements.seedOffset++;
                var secondSeed = SurvivalSettlementTerrain.Capture(definition).CivilisationSeed(definition.settlements);
                report.Check(firstSeed != secondSeed, "Independent civilisation seeds");
                var child = SurvivalSettlementTerrain.Derive(firstSeed, 3, 4);
                report.Check(child == SurvivalSettlementTerrain.Derive(firstSeed, 3, 4) && child != SurvivalSettlementTerrain.Derive(firstSeed, 4, 3), "Domain and index distinguish stable child IDs");
                report.completed.Add("Legacy saves, preset round trip, hierarchical identity");
            }
            finally { UnityEngine.Object.DestroyImmediate(definition); }

            var directions = new List<Vector3>();
            foreach (CubeFace face in Enum.GetValues(typeof(CubeFace)))
                foreach (float x in new[] { -1.001f, -1f, -.77f, 0, .63f, 1f, 1.001f })
                    foreach (float y in new[] { -1f, 0, .48f, 1f })
                        directions.Add(CubeSphere.Direction(face, new Vector2(x, y)));

            foreach (var direction in directions)
                foreach (int level in new[] { 0, 1, 5, 12, PlanetStreamedTerrain.MaximumLevel })
                {
                    var cell = CubeSphere.Cell(1, direction, 1 << level);
                    var patch = PlanetStreamedTerrain.Patch.At(direction, level);
                    report.Check(patch.level == level && patch.face == (int)cell.face && patch.x == cell.x && patch.y == cell.y, "Patch and canonical cube ownership diverged");
                }
            report.completed.Add("Six faces, poles, cube seams and patch ownership at five levels");

            foreach (bool stamped in new[] { false, true })
            {
                var planet = ScriptableObject.CreateInstance<PlanetDefinition>();
                var heights = new float[directions.Count];
                var biomes = new Biome[directions.Count];
                SurvivalSettlementTerrain terrain;
                try
                {
                    planet.stampTerrain = stamped;
                    planet.radius = 120000;
                    planet.terrainHeight = 400;
                    var surface = new PlanetSurface(planet);
                    for (int i = 0; i < directions.Count; i++)
                    {
                        heights[i] = surface.SampleHeight(directions[i]);
                        biomes[i] = surface.SampleBiome(directions[i]);
                    }
                    report.Check(planet.Edits.AddCrater(directions[0], 60), "Terrain edit admitted");
                    report.Check(Mathf.Abs(surface.SampleHeight(directions[0]) - heights[0]) > 1f, "Edit affected gameplay contact");
                    terrain = SurvivalSettlementTerrain.Capture(planet);
                }
                finally { UnityEngine.Object.DestroyImmediate(planet); }
                Task.Run(() =>
                {
                    for (int i = directions.Count - 1; i >= 0; i--)
                    {
                        float height = terrain.BaseHeight(directions[i]);
                        report.Check(Mathf.Abs(height - heights[i]) < .002f, "Worker changed base height at sample " + i);
                        report.Check(terrain.BaseBiome(directions[i], height) == biomes[i], "Worker changed base biome at sample " + i);
                    }
                }).GetAwaiter().GetResult();
            }
            report.completed.Add("Analytic and stamped terrain from a background thread after disposal, independent of edits");
        });
    }
}
