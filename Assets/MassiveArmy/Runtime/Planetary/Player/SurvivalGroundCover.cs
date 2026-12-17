using System;
using System.Collections.Generic;
using UnityEngine;

namespace MassiveArmy.Planetary
{
    // Client-side details rooted on the same planet surface as the resource nodes.
    internal sealed class SurvivalGroundCover
    {
        internal enum Kind { None, Grass, DryGrass, Fern, DryBush }

        internal struct Plant
        {
            internal Kind kind;
            internal Double3 position;
            internal float yaw, scale;
        }

        const double Range = 32;
        const int GridRadius = 13;
        const int SamplesPerFrame = 16;
        readonly PlanetDevelopment world;
        readonly int resolution;
        readonly Dictionary<(int x, int y), Plant> cells = new Dictionary<(int, int), Plant>();
        readonly List<(int x, int y)> expired = new List<(int, int)>();
        readonly Queue<(int x, int y)> pending = new Queue<(int, int)>();
        CubeFace face;
        int centerX = -1, centerY = -1, revision = -1;
        SurvivalRoadReservation roads;

        internal SurvivalGroundCover(PlanetDevelopment world)
        {
            this.world = world;
            resolution = Mathf.Max(1, Mathf.CeilToInt(world.definition.radius * 2 / 5f));
        }

        internal void Present(Double3 eye, Action<Plant> draw)
        {
            var definition = world.definition;
            double altitude = eye.Magnitude - definition.radius;
            if (Math.Abs(altitude) > definition.ReliefBound + Range ||
                !definition.BreathableAt((float)altitude) ||
                Math.Abs(altitude - world.CampSurface.SampleHeight(eye)) > Range ||
                !world.TrySettlementRoadReservation(out var reservation))
                return;

            var cell = CubeSphere.Cell(definition.bodyId, PlanetPrecisionPolicy.Direction(eye), resolution);
            int terrainRevision = definition.edits?.Revision ?? 0;
            if (cell.face != face || terrainRevision != revision || reservation != roads)
            {
                cells.Clear();
                centerX = centerY = -1;
                face = cell.face;
                revision = terrainRevision;
                roads = reservation;
            }
            if (centerX != cell.x || centerY != cell.y) Recenter(cell.x, cell.y);

            for (int i = 0; i < SamplesPerFrame && pending.Count > 0; i++)
            {
                var key = pending.Dequeue();
                cells.Add(key, Sample(key.x, key.y));
            }
            foreach (var source in cells.Values)
            {
                if (source.kind == Kind.None) continue;
                var offset = source.position - eye;
                double distance = offset.x * offset.x + offset.y * offset.y + offset.z * offset.z;
                if (distance >= Range * Range) continue;
                var plant = source;
                plant.scale *= 1 - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(24 * 24, (float)(Range * Range), (float)distance));
                draw(plant);
            }
        }

        void Recenter(int x, int y)
        {
            centerX = x;
            centerY = y;
            expired.Clear();
            foreach (var key in cells.Keys)
                if (Math.Abs(key.x - x) > GridRadius || Math.Abs(key.y - y) > GridRadius)
                    expired.Add(key);
            foreach (var key in expired) cells.Remove(key);

            // Fill the innermost rings first after landing or a teleport.
            pending.Clear();
            for (int ring = 0; ring <= GridRadius; ring++)
                for (int dy = -ring; dy <= ring; dy++)
                    for (int dx = -ring; dx <= ring; dx++)
                    {
                        if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != ring) continue;
                        var key = (x + dx, y + dy);
                        if (!cells.ContainsKey(key)) pending.Enqueue(key);
                    }
        }

        Plant Sample(int x, int y)
        {
            var definition = world.definition;
            uint random = unchecked((uint)(x * 73856093 ^ y * 19349663 ^ (int)face * 83492791 ^ definition.terrainSeed));
            if (random == 0) random = 1;
            float Next()
            {
                random ^= random << 13;
                random ^= random >> 17;
                random ^= random << 5;
                return (random >> 8) * (1f / 16777216);
            }

            int f = (int)face;
            var radial = new Double3(CubeSphere.Normal[f]) +
                         new Double3(CubeSphere.Right[f]) * (2 * (x + (double)Next()) / resolution - 1) +
                         new Double3(CubeSphere.Up[f]) * (2 * (y + (double)Next()) / resolution - 1);
            radial = radial * (1 / radial.Magnitude);
            float height = world.CampSurface.SampleHeight(radial);
            if (height <= definition.oceanHeight + .3f) return default;
            var biome = PlanetClimate.BiomeAt(PlanetPrecisionPolicy.Direction(radial), definition.terrainSeed,
                definition.terrainHeight, definition.oceanHeight, height);
            float variation = Next();
            Kind kind;
            switch (biome)
            {
                case Biome.Grassland:
                case Biome.TemperateForest:
                case Biome.BorealForest:
                    kind = variation < .12f ? Kind.Fern : Kind.Grass;
                    break;
                case Biome.Rainforest:
                case Biome.SeasonalForest:
                case Biome.TemperateRainforest:
                case Biome.Wetland:
                    kind = variation < .35f ? Kind.Fern : Kind.Grass;
                    break;
                case Biome.Steppe:
                case Biome.Savanna:
                case Biome.Mediterranean:
                    kind = variation < .10f ? Kind.DryBush : Kind.DryGrass;
                    break;
                case Biome.Tundra:
                    if (variation > .35f) return default;
                    kind = Kind.DryGrass;
                    break;
                default:
                    return default;
            }
            var point = radial * (definition.radius + (double)height - .02);
            if (roads?.AllowsGroundCover(point)==false) return default;
            return new Plant {kind=kind,position=point,yaw=Next()*360,scale=Mathf.Lerp(.7f,1.25f,Next())};
        }
    }
}
