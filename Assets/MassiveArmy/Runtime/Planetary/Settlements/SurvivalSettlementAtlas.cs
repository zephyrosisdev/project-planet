using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using UnityEngine;

namespace MassiveArmy.Planetary
{
    public sealed class SurvivalSettlementSite
    {
        public ulong Id { get; internal set; }
        public ulong RegionId { get; internal set; }
        public int PlanetId { get; internal set; }
        public Vector3 Direction { get; internal set; }
        public float Latitude => (float)(Math.Asin(Math.Max(-1, Math.Min(1, Direction.y))) * 180 / Math.PI);
        public float Longitude => (float)(Math.Atan2(Direction.z, Direction.x) * 180 / Math.PI);
        public float Elevation { get; internal set; }
        public float Grade { get; internal set; }
        public float Roughness { get; internal set; }
        public float Suitability { get; internal set; }
        public bool NearWater { get; internal set; }
        public Biome Biome { get; internal set; }
        public float Radius { get; internal set; }
        public float DevelopedSquareKilometres => (float)(Math.PI * Radius * Radius * .000001);
        public int Population { get; internal set; }
        public int ResidentialCapacity { get; internal set; }
        public int CommercialEmployment { get; internal set; }
        public int IndustrialEmployment { get; internal set; }
        public int EstimatedBuildings { get; internal set; }
        public float Development { get; internal set; }
        public float GrowthPotential { get; internal set; }
        public string Name { get; internal set; }
        public SettlementSize Size { get; internal set; }
        public SettlementIndustry Industry { get; internal set; }
        public bool IsRegionalCentre { get; internal set; }
        public bool IsCapital { get; internal set; }
    }

    // The atlas contains only planet-relative metadata. Spatial queries use Euclidean chord
    // distances on the unit sphere, which have the same ordering as great-circle distances.
    public sealed class SurvivalSettlementAtlas
    {
        const uint Distribution = 0x53495445, SiteIdentity = 0x53494420, PopulationSeed = 0x504f5020, NameSeed = 0x4e414d45;
        readonly float planetRadius;
        readonly int[] tree;
        public SurvivalSettlementSite[] Sites { get; }
        public int RequestedCount { get; }
        public int CandidateAttempts { get; }
        public long TotalPopulation { get; private set; }

        SurvivalSettlementAtlas(float radius, int requested, int attempts, SurvivalSettlementSite[] sites, CancellationToken token)
        {
            planetRadius = radius;
            Sites = sites;
            RequestedCount = requested;
            CandidateAttempts = attempts;
            tree = new int[sites.Length];
            for (int i = 0; i < tree.Length; i++) tree[i] = i;
            var comparers = new IComparer<int>[3];
            for (int axis = 0; axis < 3; axis++)
            {
                int dimension = axis;
                comparers[axis] = Comparer<int>.Create((a, b) => {
                    int comparison = sites[a].Direction[dimension].CompareTo(sites[b].Direction[dimension]);
                    return comparison == 0 ? a.CompareTo(b) : comparison;
                });
            }
            Build(0, tree.Length, 0);
            void Build(int first, int end, int axis)
            {
                if (end - first < 2) return;
                token.ThrowIfCancellationRequested();
                Array.Sort(tree, first, end - first, comparers[axis]);
                int middle = first + (end - first) / 2;
                Build(first, middle, (axis + 1) % 3);
                Build(middle + 1, end, (axis + 1) % 3);
            }
        }

        static double Unit(ulong value) => (value >> 11) * (1.0 / 9007199254740992.0);
        static double Draw(ulong seed, uint index) => Unit(SurvivalSettlementTerrain.Derive(seed, Distribution, index));

        static Vector3 UniformDirection(ulong seed)
        {
            double y = 2 * Draw(seed, 0) - 1;
            double azimuth = Draw(seed, 1) * (2 * Math.PI);
            double horizontal = Math.Sqrt((1 - y) * (1 + y));
            return new Vector3((float)(horizontal * Math.Cos(azimuth)), (float)y, (float)(horizontal * Math.Sin(azimuth))).normalized;
        }

        static void Tangents(Vector3 up, out Vector3 east, out Vector3 north)
        {
            CubeSphere.Project(up, out var face, out _);
            east = Vector3.ProjectOnPlane(CubeSphere.Right[(int)face], up).normalized;
            north = Vector3.Cross(up, east);
        }

        static Vector3 WithinCap(Vector3 centre, double angle, ulong seed)
        {
            Tangents(centre, out var east, out var north);
            double cos = 1 - Draw(seed, 0) * (1 - Math.Cos(angle));
            double sin = Math.Sqrt(Math.Max(0, (1 - cos) * (1 + cos)));
            double yaw = 2 * Math.PI * Draw(seed, 1);
            return (centre * (float)cos + east * (float)(sin * Math.Cos(yaw)) + north * (float)(sin * Math.Sin(yaw))).normalized;
        }

        // A Cartesian hash keeps minimum-distance checks local, including at poles and cube seams.
        sealed class Spacing
        {
            readonly float chord, cellWidth;
            readonly Dictionary<Vector3Int, List<Vector3>> cells = new Dictionary<Vector3Int, List<Vector3>>();
            public Spacing(float radius, float metres)
            {
                chord = 2f * (float)Math.Sin(Math.Min(Math.PI, metres / (double)radius) * .5);
                cellWidth = Math.Max(1e-7f, chord);
            }
            Vector3Int Cell(Vector3 p) => new Vector3Int(Mathf.FloorToInt(p.x / cellWidth), Mathf.FloorToInt(p.y / cellWidth), Mathf.FloorToInt(p.z / cellWidth));
            public bool Clear(Vector3 p)
            {
                if (chord <= 0) return true;
                var cell = Cell(p);
                for (int x = -1; x <= 1; x++)
                    for (int y = -1; y <= 1; y++)
                        for (int z = -1; z <= 1; z++)
                            if (cells.TryGetValue(new Vector3Int(cell.x + x, cell.y + y, cell.z + z), out var points))
                                foreach (var point in points)
                                    if ((point - p).sqrMagnitude < chord * chord) return false;
                return true;
            }
            public void Add(Vector3 p)
            {
                if (chord <= 0) return;
                var address = Cell(p);
                if (!cells.TryGetValue(address, out var points)) cells.Add(address, points = new List<Vector3>(1));
                points.Add(p);
            }
        }

        public static SurvivalSettlementAtlas Generate(SurvivalSettlementTerrain terrain, SurvivalSettlementSettings settings, CancellationToken token)
        {
            if (terrain == null) throw new ArgumentNullException(nameof(terrain));
            if (settings == null) throw new ArgumentNullException(nameof(settings));
            token.ThrowIfCancellationRequested();
            settings.Validate();
            int target = settings.settlementCount;
            if (!settings.enabled || !terrain.Breathable || target <= 0)
                return new SurvivalSettlementAtlas(terrain.Radius, target, 0, Array.Empty<SurvivalSettlementSite>(), token);

            ulong seed = terrain.CivilisationSeed(settings);
            var demographics = settings.demographics ?? new SurvivalSettlementDemographics();
            var spacing = new Spacing(terrain.Radius, settings.minSeparationMetres);
            var sites = new List<SurvivalSettlementSite>(target);
            var hubs = new List<int>();
            int attempts = 0;
            int maximumAttempts = Math.Max(64, target * 32);
            double capAngle = Math.Min(.85, Math.Max(4 * settings.minSeparationMetres / terrain.Radius, 1.2 / Math.Sqrt(Math.Max(1, target / 12.0))));
            while (sites.Count < target && attempts < maximumAttempts)
            {
                token.ThrowIfCancellationRequested();
                ulong roll = SurvivalSettlementTerrain.Derive(seed, Distribution, (uint)attempts++);
                bool hub = sites.Count % 12 == 0;
                bool clustered = !hub && Draw(roll, 2) < settings.regionalClustering;
                int region = clustered ? hubs[(int)(Draw(roll, 3) * hubs.Count)] : -1;
                Vector3 direction = clustered ? WithinCap(sites[region].Direction, capAngle, roll) : UniformDirection(roll);
                if (!spacing.Clear(direction)) continue;
                if (!TrySite(terrain, settings, demographics, direction, roll, out var site)) continue;
                site.Id = SurvivalSettlementTerrain.Derive(seed, SiteIdentity, (uint)sites.Count);
                site.PlanetId = terrain.BodyId;
                site.IsCapital = sites.Count == 0;
                site.IsRegionalCentre = hub;
                site.RegionId = region >= 0 ? sites[region].Id : site.Id;
                if (hub) hubs.Add(sites.Count);
                spacing.Add(direction);
                sites.Add(site);
            }
            var atlas = new SurvivalSettlementAtlas(terrain.Radius, target, attempts, sites.ToArray(), token);
            atlas.Populate(demographics, hubs, token);
            return atlas;
        }

        static bool TrySite(SurvivalSettlementTerrain terrain, SurvivalSettlementSettings settings, SurvivalSettlementDemographics demographics,
            Vector3 direction, ulong roll, out SurvivalSettlementSite site)
        {
            site = null;
            float height = terrain.BaseHeight(direction);
            if (!(height > terrain.OceanHeight)) return false;
            var biome = terrain.BaseBiome(direction, height);
            if (biome == Biome.Ocean || biome == Biome.Lake || biome == Biome.Pond || biome == Biome.River) return false;
            if (demographics.permittedBiomes != null && demographics.permittedBiomes.Length > 0 &&
                Array.IndexOf(demographics.permittedBiomes, biome) < 0) return false;
            Tangents(direction, out var east, out var north);
            float run = Mathf.Clamp(terrain.Radius * .001f, 1, 70);
            float angularStep = run / terrain.Radius;
            float westHeight = terrain.BaseHeight((direction - east * angularStep).normalized);
            float eastHeight = terrain.BaseHeight((direction + east * angularStep).normalized);
            float northHeight = terrain.BaseHeight((direction + north * angularStep).normalized);
            float southHeight = terrain.BaseHeight((direction - north * angularStep).normalized);
            float low = Math.Min(Math.Min(westHeight, eastHeight), Math.Min(northHeight, southHeight));
            float high = Math.Max(Math.Max(westHeight, eastHeight), Math.Max(northHeight, southHeight));
            float grade = Math.Max(Math.Abs(high - height), Math.Abs(low - height)) / run;
            if (!(grade <= settings.maxSlope)) return false;
            float roughness = (Math.Abs(westHeight + eastHeight - 2 * height) + Math.Abs(northHeight + southHeight - 2 * height)) / (2 * run);
            bool nearWater = low <= terrain.OceanHeight || biome == Biome.Beach;
            float suitability = Mathf.Clamp01(.94f - .55f * grade / Math.Max(.01f, settings.maxSlope) - .22f * roughness +
                (nearWater ? .06f : 0) - (biome == Biome.Alpine || biome == Biome.ColdDesert ? .18f : 0));
            if (Draw(roll, 4) > .35 + .65 * suitability) return false;
            site = new SurvivalSettlementSite { Direction = direction, Elevation = height, Biome = biome, Grade = grade,
                NearWater = nearWater, Roughness = roughness, Suitability = suitability };
            return true;
        }

        void Populate(SurvivalSettlementDemographics demographics, List<int> hubs, CancellationToken token)
        {
            if (Sites.Length == 0) return;
            var centres = new SurvivalSettlementSite[hubs.Count];
            for (int i = 0; i < hubs.Count; i++) centres[i] = Sites[hubs[i]];
            var regions = new SurvivalSettlementAtlas(planetRadius, hubs.Count, 0, centres, token);
            var neighbours = new List<int>(2);
            var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var names = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var bands = demographics.populations;
            if (bands == null || bands.Length == 0) bands = new SurvivalSettlementDemographics().populations;
            for (int i = 0; i < Sites.Length; i++)
            {
                token.ThrowIfCancellationRequested();
                var site = Sites[i];
                if (!site.IsRegionalCentre && site.RegionId == site.Id)
                {
                    regions.Nearest(site.Direction, 1, neighbours);
                    site.RegionId = centres[neighbours[0]].Id;
                }
                Nearest(site.Direction, 2, neighbours);
                float radiusLimit = Math.Min(Math.Max(1, demographics.maximumRadiusMetres), planetRadius * .12f);
                foreach (int neighbour in neighbours)
                    if (i != neighbour) radiusLimit = Math.Min(radiusLimit, .46f * CubeSphere.ArcDistance(site.Direction, Sites[neighbour].Direction, planetRadius));
                var populationSeed = SurvivalSettlementTerrain.Derive(site.Id, PopulationSeed, 0);
                AssignPopulation(site, bands, radiusLimit, populationSeed);
                TotalPopulation += site.Population;
                var nameSeed = SurvivalSettlementTerrain.Derive(site.Id, NameSeed, 0);
                string stem = Syllable(demographics.namePrefixes, nameSeed, 0) + Syllable(demographics.nameSyllables, nameSeed, 1) + Syllable(demographics.nameSuffixes, nameSeed, 2);
                if (string.IsNullOrWhiteSpace(stem)) stem = "Settlement";
                string name = stem;
                names.TryGetValue(stem, out int ordinal);
                while (!usedNames.Add(name)) name = stem + " " + (++ordinal + 1).ToString(CultureInfo.InvariantCulture);
                names[stem] = ordinal;
                site.Name = name;
            }
        }

        static string Syllable(string[] options, ulong seed, uint index)
            => options == null || options.Length == 0 ? "" : options[(int)(Draw(seed, index) * options.Length)] ?? "";

        static void AssignPopulation(SurvivalSettlementSite site, SettlementPopulationBand[] bands, float radiusLimit, ulong seed)
        {
            double maximumArea = Math.PI * radiusLimit * radiusLimit * .000001;
            // Weighted reservoir selection supports reordered and custom bands. Regional seats
            // favour larger qualifying bands without assigning a metropolis to a tiny island.
            double totalWeight = 0;
            var chosen = new SettlementPopulationBand(SettlementSize.Hamlet, 1, 30, 1, 1300);
            int largestMinimum = 0;
            for (int i = 0; i < bands.Length; i++)
            {
                var band = bands[i];
                if (band.minimum < 1 || band.maximum < band.minimum || !(band.density > 0) ||
                    !(band.weight > 0) || maximumArea * band.density < band.minimum) continue;
                if (site.IsCapital)
                {
                    if (band.minimum > largestMinimum) { chosen = band; largestMinimum = band.minimum; }
                    continue;
                }
                double weight = band.weight * (site.IsRegionalCentre ? Math.Pow(1.85, (int)band.size) : 1);
                totalWeight += weight;
                if (Draw(seed, (uint)i) * totalWeight < weight) chosen = band;
            }
            int available = (int)Math.Min(int.MaxValue, Math.Max(1, Math.Floor(maximumArea * chosen.density)));
            int high = Math.Min(chosen.maximum, available);
            int low = Math.Min(chosen.minimum, high);
            site.Population = low + (int)(Draw(seed, 100) * (high - (long)low + 1));
            site.Size = chosen.size;
            site.ResidentialCapacity = (int)Math.Min(available, Math.Ceiling(site.Population * (1.06 + Draw(seed, 101) * .2)));
            site.Radius = Math.Min(radiusLimit, (float)Math.Sqrt(site.ResidentialCapacity * 1000000.0 / (Math.PI * chosen.density)));
            site.EstimatedBuildings = Math.Max(1, (int)Math.Ceiling(site.ResidentialCapacity / (3.5 + (int)site.Size * (int)site.Size * 1.5)));
            site.Industry = Industry(site, Draw(seed, 102));
            double jobs = site.Population * (.48 + Draw(seed, 103) * .09);
            double industrialShare = site.Industry == SettlementIndustry.Industrial || site.Industry == SettlementIndustry.Mining ? .65 : .25;
            site.IndustrialEmployment = (int)(jobs * industrialShare);
            site.CommercialEmployment = (int)jobs - site.IndustrialEmployment;
            site.Development = Mathf.Clamp01(.18f + .10f * (int)site.Size + .14f * site.Suitability);
            site.GrowthPotential = site.Suitability * (1 - site.Population / (float)site.ResidentialCapacity);
        }

        static SettlementIndustry Industry(SurvivalSettlementSite site, double roll)
        {
            if (site.NearWater && roll < .72) return SettlementIndustry.Port;
            if (site.Biome == Biome.Alpine || site.Biome == Biome.ColdDesert || site.Grade > .2f) return SettlementIndustry.Mining;
            if ((int)site.Size <= (int)SettlementSize.SmallTown && site.Grade < .12f && roll < .58) return SettlementIndustry.Agricultural;
            if (roll < .42) return SettlementIndustry.Trading;
            if (roll < .80) return SettlementIndustry.Industrial;
            if (roll < .94) return SettlementIndustry.Research;
            return SettlementIndustry.MilitaryOutpost;
        }

        // Both queries clear the caller-owned result. The tree is read-only and can be shared
        // by independent workers. Radius searches return indices in generation order.
        public void Nearby(Vector3 direction, float metres, List<int> result)
        {
            if (result == null) throw new ArgumentNullException(nameof(result));
            result.Clear();
            if (!(metres >= 0) || direction.sqrMagnitude < 1e-16f || tree.Length == 0) return;
            direction.Normalize();
            float chord = (float)(2 * Math.Sin(Math.Min(Math.PI, metres / (double)planetRadius) * .5));
            RadiusVisit(0, tree.Length, 0, direction, chord * chord, result);
            result.Sort();
        }

        void RadiusVisit(int first, int end, int axis, Vector3 query, float limit, List<int> result)
        {
            if (first >= end) return;
            int middle = first + (end - first) / 2;
            int index = tree[middle];
            var offset = query - Sites[index].Direction;
            if (offset.sqrMagnitude <= limit) result.Add(index);
            float split = offset[axis];
            int next = (axis + 1) % 3;
            if (split <= 0 || split * split <= limit) RadiusVisit(first, middle, next, query, limit, result);
            if (split >= 0 || split * split <= limit) RadiusVisit(middle + 1, end, next, query, limit, result);
        }

        // Exact nearest neighbours, including the query site if its direction is supplied.
        // Equal distances are ordered by stable site ordinal.
        public void Nearest(Vector3 direction, int k, List<int> result)
        {
            if (result == null) throw new ArgumentNullException(nameof(result));
            result.Clear();
            if (k <= 0 || direction.sqrMagnitude < 1e-16f || tree.Length == 0) return;
            NearestVisit(0, tree.Length, 0, direction.normalized, Math.Min(k, tree.Length), result);
        }

        void NearestVisit(int first, int end, int axis, Vector3 query, int count, List<int> result)
        {
            if (first >= end) return;
            int middle = first + (end - first) / 2;
            int index = tree[middle];
            var offset = query - Sites[index].Direction;
            float distance = offset.sqrMagnitude;
            int insert = result.Count;
            while (insert > 0)
            {
                int previous = result[insert - 1];
                float prior = (query - Sites[previous].Direction).sqrMagnitude;
                if (distance > prior || (distance == prior && index > previous)) break;
                insert--;
            }
            if (insert < count)
            {
                if (result.Count == count) result.RemoveAt(count - 1);
                result.Insert(insert, index);
            }
            float split = offset[axis];
            int next = (axis + 1) % 3;
            bool left = split < 0;
            NearestVisit(left ? first : middle + 1, left ? middle : end, next, query, count, result);
            if (result.Count < count || split * split <= (query - Sites[result[result.Count - 1]].Direction).sqrMagnitude)
                NearestVisit(left ? middle + 1 : first, left ? end : middle, next, query, count, result);
        }
    }
}
