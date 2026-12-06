using System;
using System.Collections.Generic;

namespace RimAssistant.Tools
{
    /// <summary>
    /// Pure BCL helper for site candidate generation and deterministic scoring.
    /// Completely decoupled from RimWorld/Verse for net8 testability.
    /// </summary>
    public static class PlanSiteOps
    {
        public enum CellKind
        {
            Empty,
            Rock,
            Impassable,
            Building
        }

        public static IReadOnlyList<(int minX, int minZ, int w, int h)> GenerateRectCandidates(
            int centerX, int centerZ, int w, int h, int radius, int step)
        {
            if (step <= 0) step = 1;
            if (radius < 0 || w <= 0 || h <= 0) return Array.Empty<(int, int, int, int)>();

            var list = new List<(int minX, int minZ, int w, int h)>();
            int minBoundX = centerX - radius;
            int maxBoundX = centerX + radius;
            int minBoundZ = centerZ - radius;
            int maxBoundZ = centerZ + radius;

            for (int x = minBoundX; x + w - 1 <= maxBoundX; x += step)
            {
                for (int z = minBoundZ; z + h - 1 <= maxBoundZ; z += step)
                {
                    list.Add((x, z, w, h));
                }
            }

            return list;
        }

        public static (double score, string[] reasons, bool blocked) ScoreSpotOnSamples(
            int minX, int minZ, int maxX, int maxZ,
            IReadOnlyDictionary<(int, int), CellKind> cells,
            IReadOnlyList<ZoneConflictOps.ZoneSample> growingZones,
            (int x, int z)? homeCenter,
            (int x, int z)? nearestStockpileCenter)
        {
            int rMinX = Math.Min(minX, maxX);
            int rMaxX = Math.Max(minX, maxX);
            int rMinZ = Math.Min(minZ, maxZ);
            int rMaxZ = Math.Max(minZ, maxZ);

            int width = rMaxX - rMinX + 1;
            int height = rMaxZ - rMinZ + 1;
            int totalCells = width * height;

            int rcx = rMinX + (rMaxX - rMinX) / 2;
            int rcz = rMinZ + (rMaxZ - rMinZ) / 2;

            int distHome = 0;
            if (homeCenter.HasValue)
            {
                distHome = CellMetricsOps.Chebyshev(rcx, rcz, homeCenter.Value.x, homeCenter.Value.z);
            }

            int distStockpile = int.MaxValue;
            bool hasStockpileBonus = false;
            if (nearestStockpileCenter.HasValue)
            {
                distStockpile = CellMetricsOps.Chebyshev(rcx, rcz, nearestStockpileCenter.Value.x, nearestStockpileCenter.Value.z);
                if (distStockpile <= 15)
                {
                    hasStockpileBonus = true;
                }
            }

            int rockCount = 0;
            int impassableCount = 0;
            int buildingCount = 0;
            if (cells != null)
            {
                for (int x = rMinX; x <= rMaxX; x++)
                {
                    for (int z = rMinZ; z <= rMaxZ; z++)
                    {
                        if (cells.TryGetValue((x, z), out var kind))
                        {
                            if (kind == CellKind.Rock)
                            {
                                rockCount++;
                            }
                            else if (kind == CellKind.Impassable)
                            {
                                impassableCount++;
                            }
                            else if (kind == CellKind.Building)
                            {
                                buildingCount++;
                            }
                        }
                    }
                }
            }

            int growingOverlap = 0;
            if (growingZones != null)
            {
                var growingCellsInRect = new HashSet<(int X, int Z)>();
                for (int zIdx = 0; zIdx < growingZones.Count; zIdx++)
                {
                    var zone = growingZones[zIdx];
                    if (zone == null) continue;
                    if (!string.Equals(zone.ZoneType, "Zone_Growing", StringComparison.Ordinal) && !string.IsNullOrEmpty(zone.ZoneType))
                    {
                        continue;
                    }

                    if (zone.Cells != null)
                    {
                        for (int i = 0; i < zone.Cells.Count; i++)
                        {
                            var c = zone.Cells[i];
                            if (c.X >= rMinX && c.X <= rMaxX && c.Z >= rMinZ && c.Z <= rMaxZ)
                            {
                                growingCellsInRect.Add((c.X, c.Z));
                            }
                        }
                    }
                    else
                    {
                        int zMinX = Math.Min(zone.MinX, zone.MaxX);
                        int zMaxX = Math.Max(zone.MinX, zone.MaxX);
                        int zMinZ = Math.Min(zone.MinZ, zone.MaxZ);
                        int zMaxZ = Math.Max(zone.MinZ, zone.MaxZ);

                        int iMinX = Math.Max(rMinX, zMinX);
                        int iMaxX = Math.Min(rMaxX, zMaxX);
                        int iMinZ = Math.Max(rMinZ, zMinZ);
                        int iMaxZ = Math.Min(rMaxZ, zMaxZ);

                        if (iMinX <= iMaxX && iMinZ <= iMaxZ)
                        {
                            for (int ix = iMinX; ix <= iMaxX; ix++)
                            {
                                for (int iz = iMinZ; iz <= iMaxZ; iz++)
                                {
                                    growingCellsInRect.Add((ix, iz));
                                }
                            }
                        }
                    }
                }
                growingOverlap = growingCellsInRect.Count;
            }

            double rockShare = totalCells > 0 ? (double)rockCount / totalCells : 0.0;
            bool blocked = growingOverlap > 0 || rockShare > 0.25 || buildingCount > 0;

            double score = -distHome - (5.0 * growingOverlap) - (3.0 * impassableCount) - (3.0 * rockCount) - (6.0 * buildingCount) + (hasStockpileBonus ? 2.0 : 0.0);

            var reasons = new List<string>();
            if (growingOverlap > 0)
            {
                reasons.Add($"blocked: farm ({growingOverlap} cells)");
            }
            if (rockShare > 0.25)
            {
                reasons.Add($"blocked: rocks ({rockShare:P0})");
            }
            if (buildingCount > 0)
            {
                reasons.Add($"blocked: buildings ({buildingCount} cells)");
            }
            if (growingOverlap == 0)
            {
                reasons.Add("no zone overlaps");
            }
            if (homeCenter.HasValue)
            {
                if (distHome <= 15)
                {
                    reasons.Add("closer to the home center");
                }
                else
                {
                    reasons.Add($"distance to home: {distHome}");
                }
            }
            if (hasStockpileBonus)
            {
                reasons.Add("near a stockpile");
            }

            return (score, reasons.ToArray(), blocked);
        }
    }
}
