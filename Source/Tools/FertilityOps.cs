using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace RimAssistant.Tools
{
    /// <summary>
    /// Pure BCL helper for fertility grid analysis, spot clustering, and statistics.
    /// Completely decoupled from RimWorld/Verse for net8 testability.
    /// </summary>
    public static class FertilityOps
    {
        public sealed class FertilitySpot
        {
            public int X;
            public int Z;
            public int AreaCells;
            public int DistanceManhattan;
            public double AvgFertility;
        }

        /// <summary>
        /// Scans cells in a Chebyshev-radius square around (cx, cz) and clusters fertile cells into spots.
        /// Always uses step = 1 (no subsampling); at max tool radius 40, the window is 81x81 = 6561 cells,
        /// which is the same order of magnitude as already allowed in survey_terrain, with negligible CPU cost.
        /// Clusters are formed via 4-neighbor connectivity on the sampled grid.
        /// Spots are sorted by AreaCells DESC, then DistanceManhattan ASC, taking up to limit spots.
        /// </summary>
        public static (List<FertilitySpot> Spots, int TotalScanned) FindSpots(
            Func<int, int, float> fertilityAt,
            Func<int, int, bool> inBounds,
            int cx,
            int cz,
            int radius,
            float minFertility,
            int limit)
        {
            if (fertilityAt == null) throw new ArgumentNullException(nameof(fertilityAt));

            int totalScanned = 0;

            var fertileCells = new Dictionary<(int x, int z), float>();

            for (int x = cx - radius; x <= cx + radius; x++)
            {
                for (int z = cz - radius; z <= cz + radius; z++)
                {
                    if (inBounds != null && !inBounds(x, z))
                    {
                        continue;
                    }

                    totalScanned++;
                    float fert = fertilityAt(x, z);
                    if (fert >= minFertility)
                    {
                        fertileCells[(x, z)] = fert;
                    }
                }
            }

            var visited = new HashSet<(int x, int z)>();
            var spots = new List<FertilitySpot>();

            int[] dx = { 1, -1, 0, 0 };
            int[] dz = { 0, 0, 1, -1 };

            foreach (var kv in fertileCells)
            {
                var startPos = kv.Key;
                if (visited.Contains(startPos))
                {
                    continue;
                }

                visited.Add(startPos);
                var queue = new Queue<(int x, int z)>();
                queue.Enqueue(startPos);

                long sumX = 0;
                long sumZ = 0;
                double sumFert = 0;
                int count = 0;

                while (queue.Count > 0)
                {
                    var (currX, currZ) = queue.Dequeue();
                    count++;
                    sumX += currX;
                    sumZ += currZ;
                    sumFert += fertileCells[(currX, currZ)];

                    for (int i = 0; i < 4; i++)
                    {
                        var neighbor = (currX + dx[i], currZ + dz[i]);
                        if (fertileCells.ContainsKey(neighbor) && visited.Add(neighbor))
                        {
                            queue.Enqueue(neighbor);
                        }
                    }
                }

                int centerX = (int)Math.Round((double)sumX / count, MidpointRounding.AwayFromZero);
                int centerZ = (int)Math.Round((double)sumZ / count, MidpointRounding.AwayFromZero);
                int areaCells = count;
                int dist = CellMetricsOps.Manhattan(centerX, centerZ, cx, cz);
                double avgFert = Math.Round(sumFert / count, 2);

                spots.Add(new FertilitySpot
                {
                    X = centerX,
                    Z = centerZ,
                    AreaCells = areaCells,
                    DistanceManhattan = dist,
                    AvgFertility = avgFert
                });
            }

            spots.Sort((a, b) =>
            {
                int cmp = b.AreaCells.CompareTo(a.AreaCells);
                if (cmp != 0) return cmp;
                return a.DistanceManhattan.CompareTo(b.DistanceManhattan);
            });

            if (limit > 0 && spots.Count > limit)
            {
                spots = spots.Take(limit).ToList();
            }
            else if (limit <= 0)
            {
                spots.Clear();
            }

            return (spots, totalScanned);
        }

        /// <summary>
        /// Computes count, min, avg, max, and fraction of cells with fertility >= 0.5.
        /// Returns null if vals is null or empty.
        /// </summary>
        public static (int Count, double Min, double Avg, double Max, double ShareAtLeast05)? ComputeStats(IEnumerable<float> vals)
        {
            if (vals == null) return null;

            int count = 0;
            double sum = 0;
            float min = float.MaxValue;
            float max = float.MinValue;
            int countAtLeast05 = 0;

            foreach (var v in vals)
            {
                count++;
                sum += v;
                if (v < min) min = v;
                if (v > max) max = v;
                if (v >= 0.5f) countAtLeast05++;
            }

            if (count == 0) return null;

            return (
                Count: count,
                Min: Math.Round((double)min, 2),
                Avg: Math.Round(sum / count, 2),
                Max: Math.Round((double)max, 2),
                ShareAtLeast05: Math.Round((double)countAtLeast05 / count, 2)
            );
        }

        /// <summary>
        /// Returns warning message if avgFertility is below 0.25, otherwise null.
        /// </summary>
        public static string LowFertilityWarning(double avgFertility)
        {
            if (avgFertility >= 0.25) return null;

            return string.Format(
                CultureInfo.InvariantCulture,
                "low_fertility: avg={0:0.00} \u2014 plants will grow ~10x slower; consider get_farming_overview or hydroponics",
                avgFertility);
        }
    }
}
