using System;
using System.Collections.Generic;
using System.Linq;

namespace RimAssistant.Tools
{
    /// <summary>
    /// Simple coordinate struct for pure BCL zone and stockpile calculations.
    /// Completely decoupled from RimWorld/Verse for net8 testability.
    /// </summary>
    public struct IntVec : IEquatable<IntVec>
    {
        public int X;
        public int Z;

        public IntVec(int x, int z)
        {
            X = x;
            Z = z;
        }

        public bool Equals(IntVec other) => X == other.X && Z == other.Z;

        public override bool Equals(object obj) => obj is IntVec other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                return (X * 397) ^ Z;
            }
        }

        public static bool operator ==(IntVec left, IntVec right) => left.Equals(right);
        public static bool operator !=(IntVec left, IntVec right) => !left.Equals(right);

        public override string ToString() => $"({X},{Z})";
    }

    /// <summary>
    /// Snapshot of an item found in or near an analyzed zone.
    /// </summary>
    public sealed class ZoneItemSnap
    {
        public int ThingId;
        public string DefName;
        public int Count;
        public int StackSize;
        public bool Forbidden;
        public bool Haulable;
        public int X;
        public int Z;
    }

    /// <summary>
    /// Snapshot of a cell blocked by a blueprint/project/plant/item.
    /// </summary>
    public sealed class BlockedCellSnap
    {
        public int X;
        public int Z;
        public string OccupiedDefName;
    }

    /// <summary>
    /// Input parameters for zone analysis.
    /// </summary>
    public sealed class ZoneAnalysisInput
    {
        public int X1;
        public int Z1;
        public int X2;
        public int Z2;
        public List<ZoneItemSnap> Items;
        public List<BlockedCellSnap> BlockedCells;
        public List<IntVec> StockpileCells;
    }

    /// <summary>
    /// Structured result of deterministic zone analysis.
    /// </summary>
    public sealed class ZoneAnalysisResult
    {
        public List<ZoneItemSnap> Items = new List<ZoneItemSnap>();
        public int ForbiddenCount;

        /// <summary>
        /// Items outside of stockpiles that are eligible to be hauled (not forbidden, haulable def).
        /// Distinct from <see cref="Unhaulable"/>, which are items that cannot be hauled.
        /// </summary>
        public List<ZoneItemSnap> NeedsHauling = new List<ZoneItemSnap>();

        /// <summary>
        /// Items outside of stockpiles that cannot be hauled due to their definition (Haulable == false).
        /// Distinct from <see cref="NeedsHauling"/>, which are active haul candidates.
        /// </summary>
        public List<ZoneItemSnap> Unhaulable = new List<ZoneItemSnap>();

        public List<BlockedCellSnap> BlockedCells = new List<BlockedCellSnap>();
        public long CellsTotal;
        public int CellsCoveredByStockpile;
        public long CellsUncovered;
        public int NearestStockpileDistance = -1;

        /// <summary>
        /// Haul candidates (alias for <see cref="NeedsHauling"/>).
        /// </summary>
        public List<ZoneItemSnap> HaulCandidates => NeedsHauling;
    }

    /// <summary>
    /// Pure BCL helper for deterministic zone slice analysis.
    /// Completely decoupled from RimWorld/Verse/UnityEngine for net8 testability.
    /// </summary>
    public static class ZoneAnalysisOps
    {
        /// <summary>
        /// Analyzes a zone slice deterministically:
        /// - Normalizes bounding rect
        /// - Computes covered and uncovered cells against stockpile cells
        /// - Finds minimum Chebyshev distance from rect to nearest stockpile cell
        /// - Sorts items by Chebyshev distance to rect center ASC (ties by ThingId ASC)
        /// - Filters and sorts NeedsHauling haul candidates (Forbidden==false, Haulable==true, not in stockpile)
        ///   by distance to nearest stockpile cell ASC (ties by ThingId ASC; when no stockpiles, by ThingId ASC)
        /// - Filters and sorts Unhaulable items (Haulable==false, not in stockpile)
        ///   by distance to nearest stockpile cell ASC (ties by ThingId ASC; when no stockpiles, by ThingId ASC)
        /// - Sorts blocked cells by X ASC, then Z ASC
        /// </summary>
        public static ZoneAnalysisResult Analyze(ZoneAnalysisInput input)
        {
            var result = new ZoneAnalysisResult();

            if (input == null)
            {
                return result;
            }

            // Normalize rect coordinates (inclusive rect)
            int minX = Math.Min(input.X1, input.X2);
            int maxX = Math.Max(input.X1, input.X2);
            int minZ = Math.Min(input.Z1, input.Z2);
            int maxZ = Math.Max(input.Z1, input.Z2);

            long width = (long)maxX - minX + 1;
            long height = (long)maxZ - minZ + 1;
            result.CellsTotal = (width > 0 && height > 0) ? width * height : 0L;

            // Prepare stockpile cells set
            var rawStockpile = input.StockpileCells ?? new List<IntVec>();
            var stockpileSet = new HashSet<IntVec>(rawStockpile);

            // Compute covered cells within rect
            int coveredCount = 0;
            foreach (var sp in stockpileSet)
            {
                if (sp.X >= minX && sp.X <= maxX && sp.Z >= minZ && sp.Z <= maxZ)
                {
                    coveredCount++;
                }
            }
            result.CellsCoveredByStockpile = coveredCount;
            result.CellsUncovered = Math.Max(0L, result.CellsTotal - result.CellsCoveredByStockpile);

            // Calculate minimum Chebyshev distance from any rect cell to nearest stockpile cell
            if (rawStockpile.Count == 0)
            {
                result.NearestStockpileDistance = -1;
            }
            else
            {
                int minDistance = int.MaxValue;
                foreach (var sp in stockpileSet)
                {
                    int clampedX = sp.X < minX ? minX : (sp.X > maxX ? maxX : sp.X);
                    int clampedZ = sp.Z < minZ ? minZ : (sp.Z > maxZ ? maxZ : sp.Z);
                    int d = CellMetricsOps.Chebyshev(sp.X, sp.Z, clampedX, clampedZ);
                    if (d < minDistance)
                    {
                        minDistance = d;
                        if (minDistance == 0)
                        {
                            break;
                        }
                    }
                }
                result.NearestStockpileDistance = minDistance == int.MaxValue ? -1 : minDistance;
            }

            // Rect center: ((x1+x2)/2, (z1+z2)/2) integer division
            int centerX = (minX + maxX) / 2;
            int centerZ = (minZ + maxZ) / 2;

            // Items processing
            var rawItems = input.Items ?? new List<ZoneItemSnap>();
            var validItems = rawItems.Where(i => i != null).ToList();

            // Items sorted by Chebyshev distance to center ASC, then ThingId ASC
            result.Items = validItems
                .OrderBy(item => CellMetricsOps.Chebyshev(item.X, item.Z, centerX, centerZ))
                .ThenBy(item => item.ThingId)
                .ToList();

            // ForbiddenCount: count of items with Forbidden == true
            result.ForbiddenCount = validItems.Count(i => i.Forbidden);

            // NeedsHauling candidates: Forbidden == false && Haulable == true && cell not in StockpileCells
            var haulCandidates = validItems
                .Where(item => !item.Forbidden && item.Haulable && !stockpileSet.Contains(new IntVec(item.X, item.Z)))
                .ToList();
            result.NeedsHauling = SortByStockpileDistance(haulCandidates, stockpileSet);

            // Unhaulable: Haulable == false && cell not in StockpileCells
            var unhaulableItems = validItems
                .Where(item => !item.Haulable && !stockpileSet.Contains(new IntVec(item.X, item.Z)))
                .ToList();
            result.Unhaulable = SortByStockpileDistance(unhaulableItems, stockpileSet);

            // BlockedCells sorted by X ASC, then Z ASC
            var rawBlocked = input.BlockedCells ?? new List<BlockedCellSnap>();
            result.BlockedCells = rawBlocked
                .Where(b => b != null)
                .OrderBy(b => b.X)
                .ThenBy(b => b.Z)
                .ToList();

            return result;
        }

        private static List<ZoneItemSnap> SortByStockpileDistance(List<ZoneItemSnap> candidates, HashSet<IntVec> stockpileSet)
        {
            if (stockpileSet.Count == 0)
            {
                return candidates
                    .OrderBy(item => item.ThingId)
                    .ToList();
            }

            return candidates
                .OrderBy(item =>
                {
                    int minDist = int.MaxValue;
                    foreach (var sp in stockpileSet)
                    {
                        int d = CellMetricsOps.Chebyshev(item.X, item.Z, sp.X, sp.Z);
                        if (d < minDist)
                        {
                            minDist = d;
                            if (minDist == 0)
                            {
                                break;
                            }
                        }
                    }
                    return minDist;
                })
                .ThenBy(item => item.ThingId)
                .ToList();
        }
    }
}
