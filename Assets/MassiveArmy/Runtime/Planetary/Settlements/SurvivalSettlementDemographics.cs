using System;
using System.IO;
using UnityEngine;

namespace MassiveArmy.Planetary
{
    public enum SettlementSize { Hamlet, Village, SmallTown, LargeTown, SmallCity, LargeCity, MetropolitanCity }
    public enum SettlementIndustry { Trading, Agricultural, Industrial, Mining, Port, Research, MilitaryOutpost }

    [Serializable]
    public struct SettlementPopulationBand
    {
        public SettlementSize size;
        [Min(1)] public int minimum, maximum;
        [Min(0)] public float weight;
        [Tooltip("Residents per developed square kilometre."), Min(1)] public float density;

        public SettlementPopulationBand(SettlementSize size, int minimum, int maximum, float weight, float density)
        {
            this.size = size;
            this.minimum = minimum;
            this.maximum = maximum;
            this.weight = weight;
            this.density = density;
        }
    }

    [Serializable]
    public sealed class SurvivalSettlementDemographics
    {
        public string[] namePrefixes = { "Alder", "Ar", "Bel", "Cael", "Dun", "El", "Fen", "Haven", "Kel", "Lin", "Mar", "Nor", "Or", "Pen", "Rin", "Sol", "Tor", "Val", "West", "Yar" };
        public string[] nameSyllables = { "", "a", "en", "in", "is", "le", "na", "o", "ra", "ri" };
        public string[] nameSuffixes = { "bank", "bridge", "bury", "combe", "cross", "dale", "den", "fall", "field", "ford", "haven", "hill", "mere", "mouth", "port", "stead", "ton", "vale", "wick", "wood" };
        [Tooltip("Land biomes permitting civilian settlement. An empty list permits all dry biomes.")]
        public Biome[] permittedBiomes = { Biome.Beach, Biome.Rainforest, Biome.SeasonalForest, Biome.Savanna, Biome.HotDesert, Biome.Steppe, Biome.Grassland, Biome.TemperateForest, Biome.TemperateRainforest, Biome.Mediterranean, Biome.BorealForest, Biome.Tundra, Biome.ColdDesert, Biome.Alpine };
        [Min(1)] public float maximumRadiusMetres = 15000;
        [Range(18, 160)] public float blockSpacingMetres = 48;
        [Range(0, 1)] public float organicLayoutPreference = .45f;
        [Range(0, 1)] public float buildingDensity = .78f;
        [Range(15, 250)] public float interiorDistanceMetres = 65;
        [Range(80, 2000)] public float proxyDistanceMetres = 420;
        [Range(16, 2048)] public int maximumStreamedBlocks = 225;
        public SettlementPopulationBand[] populations = {
            new SettlementPopulationBand(SettlementSize.Hamlet, 20, 149, 36, 1300),
            new SettlementPopulationBand(SettlementSize.Village, 150, 999, 30, 1800),
            new SettlementPopulationBand(SettlementSize.SmallTown, 1000, 9999, 19, 2800),
            new SettlementPopulationBand(SettlementSize.LargeTown, 10000, 49999, 9, 4000),
            new SettlementPopulationBand(SettlementSize.SmallCity, 50000, 249999, 4, 6500),
            new SettlementPopulationBand(SettlementSize.LargeCity, 250000, 999999, 1.5f, 9500),
            new SettlementPopulationBand(SettlementSize.MetropolitanCity, 1000000, 2000000, .5f, 14000)
        };

        public SurvivalSettlementDemographics Copy()
        {
            var copy = (SurvivalSettlementDemographics)MemberwiseClone();
            copy.namePrefixes = namePrefixes == null ? Array.Empty<string>() : (string[])namePrefixes.Clone();
            copy.nameSyllables = nameSyllables == null ? Array.Empty<string>() : (string[])nameSyllables.Clone();
            copy.nameSuffixes = nameSuffixes == null ? Array.Empty<string>() : (string[])nameSuffixes.Clone();
            copy.permittedBiomes = permittedBiomes == null ? Array.Empty<Biome>() : (Biome[])permittedBiomes.Clone();
            copy.populations = populations == null ? Array.Empty<SettlementPopulationBand>() : (SettlementPopulationBand[])populations.Clone();
            return copy;
        }

        public void Validate()
        {
            if (!(maximumRadiusMetres >= 1 && maximumRadiusMetres <= 100000000))
                throw new InvalidDataException("Invalid maximum settlement radius");
            if (!(blockSpacingMetres >= 18 && blockSpacingMetres <= 160) ||
                !(organicLayoutPreference >= 0 && organicLayoutPreference <= 1) || !(buildingDensity >= 0 && buildingDensity <= 1) ||
                !(interiorDistanceMetres >= 15 && interiorDistanceMetres <= 250) || !(proxyDistanceMetres >= Math.Max(80,interiorDistanceMetres) && proxyDistanceMetres <= 2000) ||
                maximumStreamedBlocks < 16 || maximumStreamedBlocks > 2048)
                throw new InvalidDataException("Invalid settlement local layout or streaming settings");
            int nameLength = 0;
            ValidateNames(namePrefixes, ref nameLength);
            ValidateNames(nameSyllables, ref nameLength);
            ValidateNames(nameSuffixes, ref nameLength);
            // Body definitions also travel in the welcome manifest. Bound their variable data.
            if (nameLength > 1024 || (permittedBiomes?.Length ?? 0) > 32 || (populations?.Length ?? 0) > 16)
                throw new InvalidDataException("Settlement demographic tables exceed their size limits");
            if (permittedBiomes != null)
                foreach (var biome in permittedBiomes)
                    if ((uint)biome > (uint)Biome.Glacier) throw new InvalidDataException("Unknown settlement biome");
            if (populations == null || populations.Length == 0) return;
            bool weighted = false;
            foreach (var band in populations)
            {
                if ((uint)band.size > (uint)SettlementSize.MetropolitanCity || band.minimum < 1 ||
                    band.maximum < band.minimum || !(band.weight >= 0 && band.weight <= 1000000) ||
                    !(band.density >= 1 && band.density <= 1000000))
                    throw new InvalidDataException("Invalid settlement population band");
                weighted |= band.weight > 0;
            }
            if (!weighted) throw new InvalidDataException("At least one settlement population band must have positive weight");
        }

        static void ValidateNames(string[] names, ref int length)
        {
            if (names == null) return;
            if (names.Length > 64) throw new InvalidDataException("Too many settlement naming components");
            foreach (string name in names)
            {
                if (name == null) continue;
                if (name.Length > 40) throw new InvalidDataException("Settlement naming component is too long");
                for (int i = 0; i < name.Length; i++)
                    if (char.IsControl(name[i])) throw new InvalidDataException("Invalid settlement naming character");
                length += name.Length;
            }
        }
    }
}
