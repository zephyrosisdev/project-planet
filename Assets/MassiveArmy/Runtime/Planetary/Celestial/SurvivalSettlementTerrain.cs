using System;
using System.IO;
using UnityEngine;

namespace MassiveArmy.Planetary
{
    [Serializable]
    public sealed class SurvivalSettlementSettings
    {
        public const int CurrentVersion = 1;
        internal const int StraightStreetVersion = 6;
        internal const int PublicRealmVersion = 7;
        internal const int RoadFrontageVersion = 8;
        public bool enabled = true;
        [Tooltip("Generation revision stored with this planet.")] public int generationVersion = CurrentVersion;
        public int seedOffset;
        [Range(0,RoadFrontageVersion)] public int buildingCatalogueVersion;
        [NonSerialized] internal SettlementSeededCatalogue.Snapshot buildingCatalogue;
        [Min(0)] public int settlementCount = 100;
        [Min(0)] public float minSeparationMetres = 1000f;
        [Range(0f, 1f)] public float regionalClustering = .45f;
        [Tooltip("Maximum buildable grade, expressed as rise divided by horizontal run.")]
        [Min(0)] public float maxSlope = .35f;
        [Range(1, 32)] public int candidateNeighbours = 8;
        [Range(0f, 1f)] public float extraConnections = .2f;
        [Range(4, 64)] public int corridorSteps = 12;
        [Min(0)] public float waterCrossingCost = 8f;
        [Min(0)] public float gradeCost = 8f;
        public bool allowFerries = true;
        public bool showPlanetMap;
        [Range(32, 512)] public int maskResolution = 256;
        [Min(0)] public float orbitalEmission = 1f;
        public bool adaptiveDetail = true;
        [Range(20, 240)] public int targetFrameRate = 60;
        [Range(.25f, 8f)] public float mainThreadBudgetMs = 1.5f;
        public SurvivalRoadSettings roads = new SurvivalRoadSettings();
        public SurvivalSettlementDemographics demographics = new SurvivalSettlementDemographics();

        public SurvivalSettlementSettings Copy()
        {
            var copy = (SurvivalSettlementSettings)MemberwiseClone();
            copy.roads = roads?.Copy() ?? new SurvivalRoadSettings();
            copy.demographics = demographics?.Copy() ?? new SurvivalSettlementDemographics();
            return copy;
        }

        public void Validate()
        {
            if (!enabled) return;
            if (generationVersion != CurrentVersion)
                throw new InvalidDataException("Unsupported survival settlement generation version " + generationVersion);
            if (buildingCatalogueVersion<0 || buildingCatalogueVersion>RoadFrontageVersion ||
                settlementCount < 0 || settlementCount > 100000 || candidateNeighbours < 1 || candidateNeighbours > 32 ||
                !(minSeparationMetres >= 0 && minSeparationMetres <= float.MaxValue) ||
                !(maxSlope >= 0 && maxSlope <= float.MaxValue) || !(regionalClustering >= 0 && regionalClustering <= 1) ||
                !(extraConnections >= 0 && extraConnections <= 1) || corridorSteps < 4 || corridorSteps > 64 ||
                !(waterCrossingCost >= 0 && waterCrossingCost <= float.MaxValue) ||
                !(gradeCost >= 0 && gradeCost <= float.MaxValue) || maskResolution < 32 || maskResolution > 512 ||
                !(orbitalEmission >= 0 && orbitalEmission <= 100) || targetFrameRate < 20 || targetFrameRate > 240 ||
                !(mainThreadBudgetMs >= .25f && mainThreadBudgetMs <= 8))
                throw new InvalidDataException("Invalid survival settlement generation settings");
            demographics?.Validate();
            roads?.Validate();
        }
    }

    // Capture on the main thread. Workers only retain value data and immutable managed stamp arrays.
    public sealed class SurvivalSettlementTerrain
    {
        public int BodyId { get; }
        public int Seed { get; }
        public float Radius { get; }
        public float OceanHeight { get; }
        public bool Breathable { get; }
        readonly float terrainHeight;
        readonly int terrainGeneration;
        readonly bool airless;
        readonly PlanetStampLibrary.CpuField stamps;

        SurvivalSettlementTerrain(PlanetDefinition definition)
        {
            BodyId = definition.bodyId;
            Seed = definition.terrainSeed;
            Radius = definition.radius;
            OceanHeight = definition.oceanHeight;
            Breathable = definition.BreathableAt(0);
            terrainHeight = definition.terrainHeight;
            terrainGeneration = definition.terrainGeneration;
            airless=definition.AirlessTerrain;
            if (PlanetStampLibrary.UsesTerrainField(definition) && terrainHeight != 0)
                stamps = PlanetStampLibrary.Shared.CaptureCpuField(definition);
        }

        public static SurvivalSettlementTerrain Capture(PlanetDefinition definition)
        {
            if (definition == null) throw new ArgumentNullException(nameof(definition));
            return new SurvivalSettlementTerrain(definition);
        }

        public float BaseHeight(Vector3 direction)
        {
            if (terrainHeight == 0) return 0;
            var p = direction.normalized;
            return PlanetTerrainEdits.BaseHeight(p, Seed, Radius, terrainHeight, stamps.Present ? stamps.Sample(p) : (Vector2?)null, terrainGeneration,airless);
        }

        public Biome BaseBiome(Vector3 direction, float sampledHeight)
            => airless?Biome.Alpine:PlanetClimate.BiomeAt(direction, Seed, terrainHeight, OceanHeight, sampledHeight,terrainGeneration);

        public ulong CivilisationSeed(SurvivalSettlementSettings settings)
        {
            unchecked
            {
                ulong planet = ((ulong)(uint)Seed << 32) | (uint)BodyId;
                return Derive(planet, (uint)settings.generationVersion, (uint)settings.seedOffset);
            }
        }

        // SplitMix64 finalizer. Domain and index are independent 32-bit inputs.
        public static ulong Derive(ulong parent, uint domain, uint index)
        {
            unchecked
            {
                ulong value = parent ^ (((ulong)domain << 32) | index);
                value += 0x9e3779b97f4a7c15UL;
                value = (value ^ (value >> 30)) * 0xbf58476d1ce4e5b9UL;
                value = (value ^ (value >> 27)) * 0x94d049bb133111ebUL;
                return value ^ (value >> 31);
            }
        }
    }
}
