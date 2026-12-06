using System;
using System.Collections.Generic;
using System.Text;

namespace RimAssistant.Tools
{
    /// <summary>
    /// Classification of map cells for ASCII terrain survey representations.
    /// Symbols:
    /// '.' = sand-like open
    /// ',' = soil/fertile-like earth
    /// 'R' = natural rock
    /// 'O' = mineable ore
    /// '~' = water
    /// 'G' = steam geyser
    /// 'F' = constructed floor
    /// '?' = impassable
    /// '#' = other coating / obstacle
    /// </summary>
    public enum SurveyCellType
    {
        SandOpen,
        SoilFertile,
        Rock,
        Ore,
        Water,
        Geyser,
        Floor,
        Impassable,
        OtherCoating
    }

    /// <summary>
    /// Pure BCL helpers for terrain scouting, histogram calculation, rock/ore aggregation,
    /// water distance resolution, geothermal vent formatting, and ASCII map rendering.
    /// Decoupled from Verse/RimWorld for net8 testability.
    /// </summary>
    public static class TerrainSurveyOps
    {
        public sealed class WaterStats
        {
            public int Count { get; set; }
            public int? DistanceToNearest { get; set; }
        }

        public sealed class GeothermalVent
        {
            public int X { get; set; }
            public int Z { get; set; }
            public int Distance { get; set; }
            public string Hint { get; set; }
        }

        public sealed class RockOreAggregate
        {
            public int RockCount { get; set; }
            public Dictionary<string, int> Ore { get; set; } = new Dictionary<string, int>(StringComparer.Ordinal);
        }

        public static char ToChar(SurveyCellType cellType)
        {
            switch (cellType)
            {
                case SurveyCellType.SandOpen:
                    return '.';
                case SurveyCellType.SoilFertile:
                    return ',';
                case SurveyCellType.Rock:
                    return 'R';
                case SurveyCellType.Ore:
                    return 'O';
                case SurveyCellType.Water:
                    return '~';
                case SurveyCellType.Geyser:
                    return 'G';
                case SurveyCellType.Floor:
                    return 'F';
                case SurveyCellType.Impassable:
                    return '?';
                case SurveyCellType.OtherCoating:
                default:
                    return '#';
            }
        }

        public static Dictionary<string, int> ComputeTerrainHistogram(IEnumerable<string> terrainDefs)
        {
            var histogram = new Dictionary<string, int>(StringComparer.Ordinal);
            if (terrainDefs == null)
            {
                return histogram;
            }

            foreach (var def in terrainDefs)
            {
                if (string.IsNullOrEmpty(def))
                {
                    continue;
                }

                if (histogram.TryGetValue(def, out int count))
                {
                    histogram[def] = count + 1;
                }
                else
                {
                    histogram[def] = 1;
                }
            }

            return histogram;
        }

        public static int? FindNearestWaterDistance(IEnumerable<(int x, int z)> waterCells, int cx, int cz)
        {
            if (waterCells == null)
            {
                return null;
            }

            int? minDist = null;
            foreach (var (x, z) in waterCells)
            {
                int dist = CellMetricsOps.Manhattan(x, z, cx, cz);
                if (!minDist.HasValue || dist < minDist.Value)
                {
                    minDist = dist;
                }
            }

            return minDist;
        }

        public static WaterStats ComputeWaterStats(IEnumerable<(int x, int z)> waterCells, int cx, int cz)
        {
            if (waterCells == null)
            {
                return new WaterStats { Count = 0, DistanceToNearest = null };
            }

            int count = 0;
            int? minDist = null;
            foreach (var (x, z) in waterCells)
            {
                count++;
                int dist = CellMetricsOps.Manhattan(x, z, cx, cz);
                if (!minDist.HasValue || dist < minDist.Value)
                {
                    minDist = dist;
                }
            }

            return new WaterStats
            {
                Count = count,
                DistanceToNearest = minDist
            };
        }

        public static bool IsOreDefName(string defName)
        {
            if (string.IsNullOrEmpty(defName))
            {
                return false;
            }

            return defName.IndexOf("Ore", StringComparison.OrdinalIgnoreCase) >= 0
                || defName.IndexOf("DeepCore", StringComparison.OrdinalIgnoreCase) >= 0
                || defName.StartsWith("Mineable", StringComparison.OrdinalIgnoreCase);
        }

        public static RockOreAggregate AggregateRockAndOre(int rockCount, IEnumerable<string> oreDefs)
        {
            var agg = new RockOreAggregate { RockCount = Math.Max(0, rockCount) };
            if (oreDefs != null)
            {
                foreach (var def in oreDefs)
                {
                    if (string.IsNullOrEmpty(def))
                    {
                        continue;
                    }

                    if (agg.Ore.TryGetValue(def, out int count))
                    {
                        agg.Ore[def] = count + 1;
                    }
                    else
                    {
                        agg.Ore[def] = 1;
                    }
                }
            }
            return agg;
        }

        public static GeothermalVent FormatGeothermalVent(int x, int z, int cx, int cz)
        {
            int dist = CellMetricsOps.Manhattan(x, z, cx, cz);
            return new GeothermalVent
            {
                X = x,
                Z = z,
                Distance = dist,
                Hint = $"geothermal plant buildable at ({x},{z}) — needs research GeothermalPower"
            };
        }

        public static List<GeothermalVent> FormatGeothermalVents(IEnumerable<(int x, int z)> vents, int cx, int cz)
        {
            var list = new List<GeothermalVent>();
            if (vents == null)
            {
                return list;
            }

            foreach (var (vx, vz) in vents)
            {
                list.Add(FormatGeothermalVent(vx, vz, cx, cz));
            }

            list.Sort((a, b) =>
            {
                int cmp = a.Distance.CompareTo(b.Distance);
                if (cmp != 0) return cmp;
                int cxCmp = a.X.CompareTo(b.X);
                if (cxCmp != 0) return cxCmp;
                return a.Z.CompareTo(b.Z);
            });

            return list;
        }

        public static double ComputeShare(int count, int total)
        {
            if (total <= 0)
            {
                return 0.0;
            }

            return Math.Round((double)count / total, 2);
        }

        public static SurveyCellType ClassifyCell(
            bool isGeyser,
            bool isOre,
            bool isRock,
            bool isWater,
            bool isFloor,
            bool isImpassable,
            float fertility,
            string terrainDefName)
        {
            if (isGeyser) return SurveyCellType.Geyser;
            if (isOre) return SurveyCellType.Ore;
            if (isRock) return SurveyCellType.Rock;
            if (isWater) return SurveyCellType.Water;
            if (isFloor) return SurveyCellType.Floor;
            if (isImpassable) return SurveyCellType.Impassable;

            if (fertility >= 0.5f || (terrainDefName != null && terrainDefName.IndexOf("Soil", StringComparison.OrdinalIgnoreCase) >= 0))
            {
                return SurveyCellType.SoilFertile;
            }

            if ((terrainDefName != null && terrainDefName.IndexOf("Sand", StringComparison.OrdinalIgnoreCase) >= 0) || (fertility > 0 && fertility < 0.5f))
            {
                return SurveyCellType.SandOpen;
            }

            return SurveyCellType.OtherCoating;
        }

        public static List<string> RenderAsciiMap(SurveyCellType[,] grid)
        {
            if (grid == null)
            {
                return new List<string>();
            }

            int width = grid.GetLength(0);
            int height = grid.GetLength(1);

            int maxRows = Math.Min(height, 41);
            int maxCols = Math.Min(width, 41);

            var rows = new List<string>(maxRows);
            for (int z = 0; z < maxRows; z++)
            {
                var sb = new StringBuilder(maxCols);
                for (int x = 0; x < maxCols; x++)
                {
                    sb.Append(ToChar(grid[x, z]));
                }
                rows.Add(sb.ToString());
            }

            return rows;
        }

        public static List<string> RenderAsciiMap(Func<int, int, SurveyCellType> cellTypeAt, int minX, int minZ, int maxX, int maxZ)
        {
            if (cellTypeAt == null || minX > maxX || minZ > maxZ)
            {
                return new List<string>();
            }

            int width = maxX - minX + 1;
            int height = maxZ - minZ + 1;

            int maxRows = Math.Min(height, 41);
            int maxCols = Math.Min(width, 41);

            var rows = new List<string>(maxRows);
            for (int z = minZ; z < minZ + maxRows; z++)
            {
                var sb = new StringBuilder(maxCols);
                for (int x = minX; x < minX + maxCols; x++)
                {
                    sb.Append(ToChar(cellTypeAt(x, z)));
                }
                rows.Add(sb.ToString());
            }

            return rows;
        }
    }
}
