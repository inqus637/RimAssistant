using System;
using System.Collections.Generic;

namespace RimAssistant.Tools
{
    /// <summary>
    /// Pure BCL helper for farming overview metrics, detailed growth blocker diagnosis,
    /// tier-aware fertile patch discovery, and 4-connected BFS soil-contour plot shaping.
    /// Completely decoupled from RimWorld/Verse for net8 testability.
    /// </summary>
    public static class FarmingOps
    {
        public const int MaxSearchRadius = 40;
        public const int MaxPlotCells = 2500;
        public const int MaxBfsVisitedCells = 8000;
        public const int BlightIsolationDistance = 4;

        private static readonly int[] Dx = { 1, -1, 0, 0 };
        private static readonly int[] Dz = { 0, 0, 1, -1 };

        public sealed class SoilPatch
        {
            public int SeedX;
            public int SeedZ;
            public string SoilTier;
            public int TierRank;
            public double AvgFertility;
            public int AvailableCells;
            public int DistanceToBase;
            public int? MinDistToExistingFarm;
            public bool BlightIsolated;
        }

        public sealed class ZoneBlockerInput
        {
            public bool HasBlight;
            public int MaxColonyGrowSkill;
            public int CropSowMinSkill;
            public bool HasPlants;
            public float GrowthRate;
            public float GrowthRateFactorTemp;
            public float GrowthRateFactorLight;
            public float GrowthRateFactorFertility;
            public float ZoneTemp;
            public float MinGrowthTemperature;
            public float MaxGrowthTemperature;
            public double AvgFertility;
            public float FertilityMin;
            public bool IsCavePlant;
            public bool RoofedWithoutSunLamp;
            public bool ExposedToLightForCavePlant;
        }

        public sealed class YieldEstimate
        {
            public double EffectiveRate;
            public double RealGrowDays;
            public double DailyRawYield;
            public double DailyNutrition;
        }

        public static int GetTierRank(float fertility)
        {
            if (fertility >= 1.35f) return 3;
            if (fertility >= 0.95f) return 2;
            if (fertility >= 0.70f) return 1;
            return 0;
        }

        public static string GetTierName(float fertility)
        {
            if (fertility >= 1.35f) return "rich_140";
            if (fertility >= 0.95f) return "normal_100";
            if (fertility >= 0.70f) return "gravel_70";
            return "poor";
        }

        public static int RecommendCells(int colonistCount, int growingPeriodDays)
        {
            int colonists = Math.Max(1, colonistCount);
            int perColonist = growingPeriodDays >= 45 ? 22 : (growingPeriodDays >= 25 ? 28 : 35);
            return colonists * perColonist;
        }

        public static YieldEstimate ComputeYieldEstimate(
            int cells,
            double avgFertility,
            float growDays,
            float harvestYield,
            float fertilitySensitivity,
            float harvestNutrition,
            bool isCavePlant)
        {
            double effRate = 1.0 + (avgFertility - 1.0) * fertilitySensitivity;
            if (effRate < 0.05)
            {
                effRate = 0.05;
            }

            // Regular crops grow ~13/24 (0.54) of the day due to 19:00-06:00 rest; cave plants grow full day when dark.
            double activeFraction = isCavePlant ? 1.0 : 0.54;
            double realGrowDays = growDays > 0f ? (growDays / (activeFraction * effRate)) : 0.0;
            double dailyRaw = (cells > 0 && realGrowDays > 0.0) ? (cells * (double)harvestYield / realGrowDays) : 0.0;
            double dailyNutrition = dailyRaw * Math.Max(0f, harvestNutrition);

            return new YieldEstimate
            {
                EffectiveRate = Math.Round(effRate, 2),
                RealGrowDays = Math.Round(realGrowDays, 2),
                DailyRawYield = Math.Round(dailyRaw, 2),
                DailyNutrition = Math.Round(dailyNutrition, 2)
            };
        }

        public static string DiagnoseZoneBlocker(ZoneBlockerInput input)
        {
            if (input == null)
            {
                return "ok";
            }

            if (input.HasBlight)
            {
                return "blight";
            }

            if (input.MaxColonyGrowSkill < input.CropSowMinSkill)
            {
                return "no_skilled_sower";
            }

            float midTemp = (input.MinGrowthTemperature + input.MaxGrowthTemperature) * 0.5f;
            if (input.ZoneTemp < input.MinGrowthTemperature)
            {
                return "cold";
            }
            if (input.ZoneTemp > input.MaxGrowthTemperature)
            {
                return "heat";
            }
            if (input.HasPlants && input.GrowthRateFactorTemp <= 0f)
            {
                return input.ZoneTemp <= midTemp ? "cold" : "heat";
            }

            if (input.IsCavePlant)
            {
                if (input.ExposedToLightForCavePlant)
                {
                    return "dark";
                }
            }
            else if (input.RoofedWithoutSunLamp)
            {
                return "dark";
            }

            if (input.AvgFertility < input.FertilityMin || (input.HasPlants && input.GrowthRateFactorFertility <= 0f))
            {
                return "low_fertility";
            }

            return "ok";
        }

        public static string CropSoilWarning(string cropDefName, double avgFertility, string blocker)
        {
            if (string.Equals(cropDefName, "Plant_Rice", StringComparison.Ordinal) &&
                avgFertility >= 0.65 && avgFertility < 0.85)
            {
                return "gravel_soil_warning: Plant_Rice loses yield on ~70% gravel soil; Plant_Potato (low fertilitySensitivity) performs better here.";
            }

            if (string.Equals(blocker, "dark", StringComparison.Ordinal))
            {
                return "light_warning: zone has roofed/lighting blocker (use a powered SunLamp for regular crops, or dark roofed room for Plant_Nutrifungus).";
            }

            return null;
        }

        public static List<SoilPatch> FindSoilPatches(
            int centerX,
            int centerZ,
            int radius,
            Func<int, int, bool> inBounds,
            Func<int, int, float> fertilityAt,
            Func<int, int, bool> isFreeSoil,
            IReadOnlyList<(int X, int Z)> existingFarmCells,
            int limit = 5)
        {
            int r = Math.Max(1, Math.Min(MaxSearchRadius, radius));
            var validCells = new Dictionary<(int X, int Z), (float Fert, int Tier)>();

            for (int x = centerX - r; x <= centerX + r; x++)
            {
                for (int z = centerZ - r; z <= centerZ + r; z++)
                {
                    if (inBounds != null && !inBounds(x, z)) continue;
                    if (isFreeSoil != null && !isFreeSoil(x, z)) continue;

                    float fert = fertilityAt(x, z);
                    int tier = GetTierRank(fert);
                    if (tier <= 0) continue;

                    validCells[(x, z)] = (fert, tier);
                }
            }

            var visited = new HashSet<(int X, int Z)>();
            var allPatches = new List<SoilPatch>();

            foreach (var kv in validCells)
            {
                var start = kv.Key;
                if (!visited.Add(start)) continue;

                int clusterTier = kv.Value.Tier;
                var queue = new Queue<(int X, int Z)>();
                queue.Enqueue(start);
                var members = new List<(int X, int Z, float Fert)>();

                long sumX = 0;
                long sumZ = 0;
                double sumFert = 0;

                while (queue.Count > 0)
                {
                    var (cx, cz) = queue.Dequeue();
                    var cellData = validCells[(cx, cz)];
                    members.Add((cx, cz, cellData.Fert));
                    sumX += cx;
                    sumZ += cz;
                    sumFert += cellData.Fert;

                    for (int i = 0; i < 4; i++)
                    {
                        var nb = (cx + Dx[i], cz + Dz[i]);
                        if (validCells.TryGetValue(nb, out var nbData) &&
                            nbData.Tier == clusterTier &&
                            visited.Add(nb))
                        {
                            queue.Enqueue(nb);
                        }
                    }
                }

                if (members.Count < 4)
                {
                    continue;
                }

                double targetX = (double)sumX / members.Count;
                double targetZ = (double)sumZ / members.Count;

                // Always pick an actual valid soil cell inside the cluster so seed_x/seed_z can never fall on rock/water.
                var bestSeed = members[0];
                double bestScore = double.MaxValue;
                foreach (var m in members)
                {
                    double dx = m.X - targetX;
                    double dz = m.Z - targetZ;
                    double distSq = dx * dx + dz * dz;
                    // Slight bias for higher fertility inside the tier and closeness to centroid.
                    double score = distSq - (m.Fert * 0.5);
                    if (score < bestScore)
                    {
                        bestScore = score;
                        bestSeed = m;
                    }
                }

                int? minFarmDist = null;
                if (existingFarmCells != null && existingFarmCells.Count > 0)
                {
                    int bestD = int.MaxValue;
                    for (int i = 0; i < members.Count; i++)
                    {
                        var mc = members[i];
                        for (int j = 0; j < existingFarmCells.Count; j++)
                        {
                            var fc = existingFarmCells[j];
                            int d = CellMetricsOps.Chebyshev(mc.X, mc.Z, fc.X, fc.Z);
                            if (d < bestD)
                            {
                                bestD = d;
                                if (bestD == 0) break;
                            }
                        }
                        if (bestD == 0) break;
                    }
                    minFarmDist = bestD;
                }

                bool isolated = !minFarmDist.HasValue || minFarmDist.Value >= BlightIsolationDistance;

                allPatches.Add(new SoilPatch
                {
                    SeedX = bestSeed.X,
                    SeedZ = bestSeed.Z,
                    SoilTier = GetTierName((float)(sumFert / members.Count)),
                    TierRank = clusterTier,
                    AvgFertility = Math.Round(sumFert / members.Count, 2),
                    AvailableCells = members.Count,
                    DistanceToBase = CellMetricsOps.Manhattan(bestSeed.X, bestSeed.Z, centerX, centerZ),
                    MinDistToExistingFarm = minFarmDist,
                    BlightIsolated = isolated
                });
            }

            allPatches.Sort((a, b) =>
            {
                int isoCmp = b.BlightIsolated.CompareTo(a.BlightIsolated);
                if (isoCmp != 0) return isoCmp;

                int tierCmp = b.TierRank.CompareTo(a.TierRank);
                if (tierCmp != 0) return tierCmp;

                bool aLarge = a.AvailableCells >= 16;
                bool bLarge = b.AvailableCells >= 16;
                int largeCmp = bLarge.CompareTo(aLarge);
                if (largeCmp != 0) return largeCmp;

                int distCmp = a.DistanceToBase.CompareTo(b.DistanceToBase);
                if (distCmp != 0) return distCmp;

                return b.AvailableCells.CompareTo(a.AvailableCells);
            });

            if (limit > 0 && allPatches.Count > limit)
            {
                return allPatches.GetRange(0, limit);
            }
            return allPatches;
        }

        /// <summary>
        /// Selects up to targetCells contiguous 4-connected valid cells starting from (seedX, seedZ).
        /// Expands cells of the seed's fertility tier (or higher) before spilling onto lower-fertility soil,
        /// preserving 4-connectivity throughout.
        /// </summary>
        public static List<(int X, int Z)> SelectPlotCellsBfs(
            int seedX,
            int seedZ,
            int targetCells,
            Func<int, int, bool> inBounds,
            Func<int, int, bool> isValidSoil,
            Func<int, int, float> fertilityAt)
        {
            var selected = new List<(int X, int Z)>();
            if (targetCells <= 0)
            {
                return selected;
            }

            int cappedTarget = Math.Min(MaxPlotCells, targetCells);
            if ((inBounds != null && !inBounds(seedX, seedZ)) ||
                (isValidSoil != null && !isValidSoil(seedX, seedZ)))
            {
                return selected;
            }

            int seedTier = fertilityAt != null ? GetTierRank(fertilityAt(seedX, seedZ)) : 2;
            var primaryQueue = new Queue<(int X, int Z)>();
            var fallbackQueue = new Queue<(int X, int Z)>();
            var seen = new HashSet<(int X, int Z)>();

            var seed = (seedX, seedZ);
            seen.Add(seed);
            primaryQueue.Enqueue(seed);

            int visitedSteps = 0;
            while (selected.Count < cappedTarget &&
                   (primaryQueue.Count > 0 || fallbackQueue.Count > 0) &&
                   visitedSteps < MaxBfsVisitedCells)
            {
                var curr = primaryQueue.Count > 0 ? primaryQueue.Dequeue() : fallbackQueue.Dequeue();
                visitedSteps++;
                selected.Add(curr);

                if (selected.Count >= cappedTarget)
                {
                    break;
                }

                for (int i = 0; i < 4; i++)
                {
                    var nb = (X: curr.X + Dx[i], Z: curr.Z + Dz[i]);
                    if (!seen.Add(nb)) continue;
                    if (inBounds != null && !inBounds(nb.X, nb.Z)) continue;
                    if (isValidSoil != null && !isValidSoil(nb.X, nb.Z)) continue;

                    int nbTier = fertilityAt != null ? GetTierRank(fertilityAt(nb.X, nb.Z)) : 2;
                    if (nbTier >= seedTier)
                    {
                        primaryQueue.Enqueue(nb);
                    }
                    else
                    {
                        fallbackQueue.Enqueue(nb);
                    }
                }
            }

            return selected;
        }

        /// <summary>
        /// Plans expansion cells for an existing zone via multi-source 4-connected BFS from its perimeter.
        /// Prefers higher fertility tiers first while remaining contiguous with the zone.
        /// </summary>
        public static List<(int X, int Z)> PlanExpandCellsBfs(
            IReadOnlyList<(int X, int Z)> existingCells,
            int addCount,
            Func<int, int, bool> inBounds,
            Func<int, int, bool> isValidSoil,
            Func<int, int, float> fertilityAt)
        {
            var added = new List<(int X, int Z)>();
            if (existingCells == null || existingCells.Count == 0 || addCount <= 0)
            {
                return added;
            }

            int cappedAdd = Math.Min(MaxPlotCells, addCount);
            var seen = new HashSet<(int X, int Z)>(existingCells);
            var queuesByTier = new Queue<(int X, int Z)>[4];
            for (int t = 0; t < queuesByTier.Length; t++)
            {
                queuesByTier[t] = new Queue<(int X, int Z)>();
            }

            void EnqueueNeighbors((int X, int Z) cell)
            {
                for (int i = 0; i < 4; i++)
                {
                    var nb = (X: cell.X + Dx[i], Z: cell.Z + Dz[i]);
                    if (!seen.Add(nb)) continue;
                    if (inBounds != null && !inBounds(nb.X, nb.Z)) continue;
                    if (isValidSoil != null && !isValidSoil(nb.X, nb.Z)) continue;

                    int tier = fertilityAt != null ? Math.Max(0, Math.Min(3, GetTierRank(fertilityAt(nb.X, nb.Z)))) : 2;
                    queuesByTier[tier].Enqueue(nb);
                }
            }

            for (int i = 0; i < existingCells.Count; i++)
            {
                EnqueueNeighbors(existingCells[i]);
            }

            int visitedSteps = 0;
            while (added.Count < cappedAdd && visitedSteps < MaxBfsVisitedCells)
            {
                Queue<(int X, int Z)> nextQ = null;
                for (int t = 3; t >= 0; t--)
                {
                    if (queuesByTier[t].Count > 0)
                    {
                        nextQ = queuesByTier[t];
                        break;
                    }
                }

                if (nextQ == null)
                {
                    break;
                }

                var curr = nextQ.Dequeue();
                visitedSteps++;
                added.Add(curr);
                EnqueueNeighbors(curr);
            }

            return added;
        }

        /// <summary>
        /// Selects boundary cells to remove when shrinking an existing zone to targetCells (>= 1),
        /// peeling from the outside inward so the remaining zone avoids splitting into islands.
        /// </summary>
        public static List<(int X, int Z)> PlanShrinkCells(
            IReadOnlyList<(int X, int Z)> existingCells,
            int targetCells)
        {
            var removals = new List<(int X, int Z)>();
            if (existingCells == null || existingCells.Count <= 1 || targetCells >= existingCells.Count)
            {
                return removals;
            }

            int keepTarget = Math.Max(1, targetCells);
            int toRemove = existingCells.Count - keepTarget;

            var remaining = new HashSet<(int X, int Z)>(existingCells);
            double sumX = 0;
            double sumZ = 0;
            foreach (var c in existingCells)
            {
                sumX += c.X;
                sumZ += c.Z;
            }
            double cx = sumX / existingCells.Count;
            double cz = sumZ / existingCells.Count;

            for (int step = 0; step < toRemove && remaining.Count > 1; step++)
            {
                (int X, int Z) bestCandidate = default;
                bool found = false;
                int bestNeighbors = int.MaxValue;
                double bestDistSq = -1.0;

                foreach (var c in remaining)
                {
                    int nbCount = 0;
                    for (int i = 0; i < 4; i++)
                    {
                        if (remaining.Contains((c.X + Dx[i], c.Z + Dz[i])))
                        {
                            nbCount++;
                        }
                    }

                    double dx = c.X - cx;
                    double dz = c.Z - cz;
                    double distSq = dx * dx + dz * dz;

                    // Leaf (nbCount <= 1) or locally bridged in 3x3 neighborhood never disconnects the zone (O(1) check).
                    if (nbCount > 1 && WouldLocallyDisconnect(remaining, c))
                    {
                        if (remaining.Count > 300 || WouldDisconnect(remaining, c))
                        {
                            continue;
                        }
                    }

                    if (!found || nbCount < bestNeighbors || (nbCount == bestNeighbors && distSq > bestDistSq))
                    {
                        found = true;
                        bestCandidate = c;
                        bestNeighbors = nbCount;
                        bestDistSq = distSq;
                    }
                }

                if (!found)
                {
                    foreach (var c in remaining)
                    {
                        double dx = c.X - cx;
                        double dz = c.Z - cz;
                        double distSq = dx * dx + dz * dz;
                        if (!found || distSq > bestDistSq)
                        {
                            found = true;
                            bestCandidate = c;
                            bestDistSq = distSq;
                        }
                    }
                }

                if (!found) break;
                remaining.Remove(bestCandidate);
                removals.Add(bestCandidate);
            }

            return removals;
        }

        private static bool WouldLocallyDisconnect(HashSet<(int X, int Z)> cells, (int X, int Z) c)
        {
            var local = new List<(int X, int Z)>(8);
            var orth = new List<(int X, int Z)>(4);
            for (int dx = -1; dx <= 1; dx++)
            {
                for (int dz = -1; dz <= 1; dz++)
                {
                    if (dx == 0 && dz == 0) continue;
                    var p = (c.X + dx, c.Z + dz);
                    if (cells.Contains(p))
                    {
                        local.Add(p);
                        if (Math.Abs(dx) + Math.Abs(dz) == 1)
                        {
                            orth.Add(p);
                        }
                    }
                }
            }

            if (orth.Count <= 1) return false;
            var localSet = new HashSet<(int X, int Z)>(local);
            var visited = new HashSet<(int X, int Z)> { orth[0] };
            var queue = new Queue<(int X, int Z)>();
            queue.Enqueue(orth[0]);
            while (queue.Count > 0)
            {
                var curr = queue.Dequeue();
                for (int i = 0; i < 4; i++)
                {
                    var nb = (X: curr.X + Dx[i], Z: curr.Z + Dz[i]);
                    if (localSet.Contains(nb) && visited.Add(nb))
                    {
                        queue.Enqueue(nb);
                    }
                }
            }

            foreach (var o in orth)
            {
                if (!visited.Contains(o)) return true;
            }
            return false;
        }

        private static bool WouldDisconnect(HashSet<(int X, int Z)> cells, (int X, int Z) candidate)
        {
            if (cells.Count <= 2) return false;

            (int X, int Z)? start = null;
            foreach (var c in cells)
            {
                if (!c.Equals(candidate))
                {
                    start = c;
                    break;
                }
            }
            if (!start.HasValue) return false;

            var visited = new HashSet<(int X, int Z)> { start.Value };
            var queue = new Queue<(int X, int Z)>();
            queue.Enqueue(start.Value);

            while (queue.Count > 0)
            {
                var curr = queue.Dequeue();
                for (int i = 0; i < 4; i++)
                {
                    var nb = (X: curr.X + Dx[i], Z: curr.Z + Dz[i]);
                    if (nb.Equals(candidate)) continue;
                    if (cells.Contains(nb) && visited.Add(nb))
                    {
                        queue.Enqueue(nb);
                    }
                }
            }

            return visited.Count < cells.Count - 1;
        }
    }
}
