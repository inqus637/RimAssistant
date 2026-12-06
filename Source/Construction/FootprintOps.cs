using System;
using System.Collections.Generic;

namespace RimAssistant.Construction
{
    /// <summary>
    /// Footprint cell coordinate (X, Z).
    /// </summary>
    public readonly struct FootprintCell : IEquatable<FootprintCell>
    {
        public int X { get; }
        public int Z { get; }

        public FootprintCell(int x, int z)
        {
            X = x;
            Z = z;
        }

        public bool Equals(FootprintCell other) => X == other.X && Z == other.Z;

        public override bool Equals(object obj) => obj is FootprintCell other && Equals(other);

        public override int GetHashCode() => unchecked((X * 397) ^ Z);

        public override string ToString() => $"({X},{Z})";
    }

    /// <summary>
    /// Bounding rectangle of a footprint.
    /// </summary>
    public readonly struct FootprintRect
    {
        public int MinX { get; }
        public int MinZ { get; }
        public int MaxX { get; }
        public int MaxZ { get; }
        public int Width { get; }
        public int Height { get; }

        public FootprintRect(int minX, int minZ, int width, int height)
        {
            MinX = minX;
            MinZ = minZ;
            Width = width;
            Height = height;
            MaxX = minX + width - 1;
            MaxZ = minZ + height - 1;
        }
    }

    /// <summary>
    /// Classification of an occupant on a footprint cell.
    /// </summary>
    public enum FootprintOccupant
    {
        None,
        BuiltEdifice,
        ConstructionSite,
        Plant,
        ItemOrDebris
    }

    /// <summary>
    /// Sliced cells result with truncation accounting.
    /// </summary>
    public sealed class FootprintSliceResult<T>
    {
        public IReadOnlyList<T> Slice { get; }
        public int Returned { get; }
        public int Total { get; }
        public bool Truncated { get; }

        public FootprintSliceResult(IReadOnlyList<T> slice, int returned, int total, bool truncated)
        {
            Slice = slice;
            Returned = returned;
            Total = total;
            Truncated = truncated;
        }
    }

    /// <summary>
    /// Pure BCL helper repeating vanilla 1.6 footprint math (F1/F2) and occupant classification.
    /// F1: GenAdj.OccupiedRect(IntVec3 center, Rot4 rot, IntVec2 size):
    ///     AdjustForRotation(ref center, ref size, rot);
    ///     return new CellRect(center.x - (size.x - 1) / 2, center.z - (size.z - 1) / 2, size.x, size.z);
    /// F2: GenAdj.AdjustForRotation(ref center, ref size, Rot4 reference, Rot4 rot):
    ///     early return if size.x == 1 &amp;&amp; size.z == 1;
    ///     if rot.IsHorizontal (East=1, West=3) => size.x and size.z swap;
    ///     shift (num, num2) when reference=North:
    ///         North: (0, 0)
    ///         East:  (0, -1)
    ///         South: (-1, -1)
    ///         West:  (-1, 0)
    ///     applied ONLY when rotated size along that axis is even:
    ///         if (size.x % 2 == 0) center.x += num;
    ///         if (size.z % 2 == 0) center.z += num2;
    /// </summary>
    public static class FootprintOps
    {
        /// <summary>
        /// Maximum footprint cells cap for tool payload output (e.g. SolarGenerator is 4x4 = 16).
        /// </summary>
        public const int MaxFootprintCells = 16;

        /// <summary>
        /// Calculates bounding rectangle of a building given unrotated size, anchor cell, and rotation int.
        /// Rot4 normalization: rotInt &amp; 3 (0=North, 1=East, 2=South, 3=West).
        /// </summary>
        public static FootprintRect RectFor(int sizeX, int sizeZ, int anchorX, int anchorZ, int rotInt)
        {
            int rot = rotInt & 3;
            int sx = sizeX;
            int sz = sizeZ;
            int cx = anchorX;
            int cz = anchorZ;

            if (!(sx == 1 && sz == 1))
            {
                if (rot == 1 || rot == 3) // East or West (IsHorizontal)
                {
                    int tmp = sx;
                    sx = sz;
                    sz = tmp;
                }

                int num = 0;
                int num2 = 0;
                switch (rot)
                {
                    case 0: // North
                        num = 0;
                        num2 = 0;
                        break;
                    case 1: // East
                        num = 0;
                        num2 = -1;
                        break;
                    case 2: // South
                        num = -1;
                        num2 = -1;
                        break;
                    case 3: // West
                        num = -1;
                        num2 = 0;
                        break;
                }

                if (sx % 2 == 0) cx += num;
                if (sz % 2 == 0) cz += num2;
            }

            int minX = cx - (sx - 1) / 2;
            int minZ = cz - (sz - 1) / 2;
            return new FootprintRect(minX, minZ, sx, sz);
        }

        /// <summary>
        /// Calculates deterministic list of cells occupied by the footprint.
        /// Ordering: outer loop minZ..maxZ, inner loop minX..maxX (first minZ, along rows by increasing X).
        /// </summary>
        public static List<FootprintCell> CellsFor(int sizeX, int sizeZ, int anchorX, int anchorZ, int rotInt)
        {
            var rect = RectFor(sizeX, sizeZ, anchorX, anchorZ, rotInt);
            var cells = new List<FootprintCell>(rect.Width * rect.Height);
            for (int z = rect.MinZ; z <= rect.MaxZ; z++)
            {
                for (int x = rect.MinX; x <= rect.MaxX; x++)
                {
                    cells.Add(new FootprintCell(x, z));
                }
            }
            return cells;
        }

        /// <summary>
        /// Returns intersection of footprint cells with otherCells, preserving deterministic footprint order.
        /// </summary>
        public static List<FootprintCell> Overlaps(IReadOnlyList<FootprintCell> footprint, IEnumerable<FootprintCell> otherCells)
        {
            if (footprint == null || footprint.Count == 0 || otherCells == null)
            {
                return new List<FootprintCell>();
            }

            var set = otherCells as HashSet<FootprintCell> ?? new HashSet<FootprintCell>(otherCells);
            var result = new List<FootprintCell>();
            for (int i = 0; i < footprint.Count; i++)
            {
                var cell = footprint[i];
                if (set.Contains(cell))
                {
                    result.Add(cell);
                }
            }
            return result;
        }

        /// <summary>
        /// Returns footprint cells that lie outside the given bounding box [minX..maxX, minZ..maxZ].
        /// </summary>
        public static List<FootprintCell> CellsOutside(IReadOnlyList<FootprintCell> footprint, int minX, int minZ, int maxX, int maxZ)
        {
            var result = new List<FootprintCell>();
            if (footprint == null) return result;

            int lowX = Math.Min(minX, maxX);
            int highX = Math.Max(minX, maxX);
            int lowZ = Math.Min(minZ, maxZ);
            int highZ = Math.Max(minZ, maxZ);

            for (int i = 0; i < footprint.Count; i++)
            {
                var c = footprint[i];
                if (c.X < lowX || c.X > highX || c.Z < lowZ || c.Z > highZ)
                {
                    result.Add(c);
                }
            }
            return result;
        }

        /// <summary>
        /// Pure classification of an occupant on a footprint cell from boolean facts.
        /// Priority:
        /// 1. isBlueprintOrFrame -> ConstructionSite (checked before BuiltEdifice, since Frame is an edifice in vanilla)
        /// 2. isPlant -> Plant
        /// 3. isItemOrHaulable -> ItemOrDebris
        /// 4. isEdifice -> BuiltEdifice
        /// 5. else None
        /// </summary>
        public static FootprintOccupant ClassifyOccupant(bool isBlueprintOrFrame, bool isPlant, bool isItemOrHaulable, bool isEdifice)
        {
            if (isBlueprintOrFrame) return FootprintOccupant.ConstructionSite;
            if (isPlant) return FootprintOccupant.Plant;
            if (isItemOrHaulable) return FootprintOccupant.ItemOrDebris;
            if (isEdifice) return FootprintOccupant.BuiltEdifice;
            return FootprintOccupant.None;
        }

        /// <summary>
        /// Returns refusal status string: "footprint_blocked" for BuiltEdifice, "footprint_reserved" for ConstructionSite, null otherwise.
        /// </summary>
        public static string RefusalStatus(FootprintOccupant occupant)
        {
            switch (occupant)
            {
                case FootprintOccupant.BuiltEdifice:
                    return "footprint_blocked";
                case FootprintOccupant.ConstructionSite:
                    return "footprint_reserved";
                default:
                    return null;
            }
        }

        /// <summary>
        /// Exact error message for blocked footprint: "footprint overlaps built " + defName + " at (" + x + "," + z + ")"
        /// </summary>
        public static string BlockedError(string defName, int x, int z)
        {
            return "footprint overlaps built " + defName + " at (" + x + "," + z + ")";
        }

        /// <summary>
        /// Exact error message for reserved footprint: "footprint overlaps " + kind + " of " + entityDefName + " at (" + x + "," + z + ")"
        /// </summary>
        public static string ReservedError(string kind, string entityDefName, int x, int z)
        {
            return "footprint overlaps " + kind + " of " + entityDefName + " at (" + x + "," + z + ")";
        }

        /// <summary>
        /// Formats stage error message with coordinate and refusal reason: "cell (x,z) cannot be placed: " + refusalReason
        /// </summary>
        public static string FormatStageError(int x, int z, string refusalReason)
        {
            return "cell (" + x + "," + z + ") cannot be placed: " + refusalReason;
        }

        /// <summary>
        /// Limits a list of items up to max, returning slice and accounting metadata.
        /// Does not throw exceptions, handles empty/null safely.
        /// </summary>
        public static FootprintSliceResult<T> LimitCells<T>(IReadOnlyList<T> cells, int max)
        {
            if (cells == null || cells.Count == 0)
            {
                return new FootprintSliceResult<T>(new T[0], 0, 0, false);
            }

            int total = cells.Count;
            if (max <= 0)
            {
                return new FootprintSliceResult<T>(new T[0], 0, total, total > 0);
            }

            if (total <= max)
            {
                var exact = new T[total];
                for (int i = 0; i < total; i++) exact[i] = cells[i];
                return new FootprintSliceResult<T>(exact, total, total, false);
            }

            var slice = new T[max];
            for (int i = 0; i < max; i++) slice[i] = cells[i];
            return new FootprintSliceResult<T>(slice, max, total, true);
        }
    }
}
