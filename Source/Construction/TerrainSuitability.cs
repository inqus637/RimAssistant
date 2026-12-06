using System;
using System.Collections.Generic;

namespace RimAssistant.Construction
{
    public sealed class TerrainCounts
    {
        public int Total;
        public int Flat;
        public int Slope;
        public int Rock;
        public int Cave;
        public int Water;
        public int Unknown;
        public int Road;
        public int Roofed;
    }

    public static class TerrainSuitability
    {
        public const double MaxRockShareForStructure = 0.25;

        public static TerrainCounts Count(IReadOnlyList<SiteCellSample> cells)
        {
            var result = new TerrainCounts();
            if (cells == null) return result;

            for (int i = 0; i < cells.Count; i++)
            {
                var cell = cells[i];
                if (cell == null) continue;

                result.Total++;
                switch (cell.Kind)
                {
                    case SiteCellKind.Flat:
                        result.Flat++;
                        break;
                    case SiteCellKind.Slope:
                        result.Slope++;
                        break;
                    case SiteCellKind.Rock:
                        result.Rock++;
                        break;
                    case SiteCellKind.Cave:
                        result.Cave++;
                        break;
                    case SiteCellKind.Water:
                        result.Water++;
                        break;
                    case SiteCellKind.Unknown:
                        result.Unknown++;
                        break;
                }

                if (cell.Road)
                {
                    result.Road++;
                }

                if (cell.Roofed)
                {
                    result.Roofed++;
                }
            }

            return result;
        }

        public static List<string> TerrainReasons(TerrainCounts c, int cellsTotal, string purpose)
        {
            var reasons = new List<string>();
            if (c == null) return reasons;

            // 1. water: N cells
            if (c.Water > 0)
            {
                reasons.Add($"water: {c.Water} cells");
            }

            // 2. rock: N cells (P%)
            double rockShare = cellsTotal > 0 ? ((double)c.Rock / cellsTotal) : 0.0;
            if (rockShare > MaxRockShareForStructure)
            {
                int pct = (int)Math.Round(rockShare * 100.0);
                reasons.Add($"rock: {c.Rock} cells ({pct}%)");
            }

            return reasons;
        }

        public static bool TerrainRejects(TerrainCounts c, int cellsTotal, string purpose)
        {
            var reasons = TerrainReasons(c, cellsTotal, purpose);
            return reasons != null && reasons.Count > 0;
        }
    }
}
