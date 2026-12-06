using System;
using Newtonsoft.Json.Linq;

namespace RimAssistant.Tools
{
    /// <summary>
    /// Pure BCL helper for rectangular area parsing, normalization, and bounds validation.
    /// Completely decoupled from RimWorld/Verse so it can be compiled into net8 test runner.
    /// </summary>
    public static class DesignateAreaOps
    {
        public const int DefaultMaxCells = 1600;

        /// <summary>
        /// Normalizes coordinates into min/max bounds.
        /// </summary>
        public static bool TryNormalizeRect(int x1, int z1, int x2, int z2, out int minX, out int minZ, out int maxX, out int maxZ)
        {
            minX = Math.Min(x1, x2);
            minZ = Math.Min(z1, z2);
            maxX = Math.Max(x1, x2);
            maxZ = Math.Max(z1, z2);
            return true;
        }

        /// <summary>
        /// Calculates the number of cells in the rectangular area [minX..maxX, minZ..maxZ].
        /// </summary>
        public static int AreaSize(int minX, int minZ, int maxX, int maxZ)
        {
            long area = ToolArgs.AreaCells(minX, minZ, maxX, maxZ);
            if (area > int.MaxValue)
            {
                return int.MaxValue;
            }
            return (int)area;
        }

        /// <summary>
        /// Returns true if the rectangular area has at most <paramref name="maxCells"/> cells.
        /// </summary>
        public static bool WithinAreaLimit(int minX, int minZ, int maxX, int maxZ, int maxCells = DefaultMaxCells)
        {
            if (maxCells <= 0)
            {
                return true;
            }
            return ToolArgs.AreaCells(minX, minZ, maxX, maxZ) <= maxCells;
        }

        /// <summary>
        /// Validates and parses rect coordinates from args (reading from args["rect"] or directly from args).
        /// Returns null on success, or an error string on failure.
        /// </summary>
        public static string ValidateRectArgs(JObject args, out int minX, out int minZ, out int maxX, out int maxZ)
        {
            return ValidateRectArgs(args, out minX, out minZ, out maxX, out maxZ, DefaultMaxCells);
        }

        /// <summary>
        /// Validates and parses rect coordinates from args with custom maxCells limit.
        /// Returns null on success, or an error string on failure.
        /// </summary>
        public static string ValidateRectArgs(JObject args, out int minX, out int minZ, out int maxX, out int maxZ, int maxCells)
        {
            minX = minZ = maxX = maxZ = 0;

            if (!ToolArgs.TryGetValidatedRect(args, 0, 0, maxCells, RectOverLimitMode.Reject, out var r, out string error))
            {
                if (maxCells > 0 && r != null && r.CellsTotal > maxCells)
                {
                    return $"area too large: {r.CellsTotal} cells; maximum is {maxCells} (40x40)";
                }
                return error;
            }

            minX = r.MinX;
            minZ = r.MinZ;
            maxX = r.MaxX;
            maxZ = r.MaxZ;
            return null;
        }
    }
}
