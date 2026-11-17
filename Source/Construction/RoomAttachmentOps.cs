using System;
using System.Collections.Generic;
using System.Linq;

namespace RimAssistant.Construction
{
    public sealed class AttachmentCandidate
    {
        public int MinX { get; set; }
        public int MinZ { get; set; }
        public int MaxX { get; set; }
        public int MaxZ { get; set; }
        public string Side { get; set; }
        public int SharedWallTiles { get; set; }
        public int ReusedExistingWalls { get; set; }
    }

    /// <summary>
    /// Pure BCL geometry helpers for roof-span validation and attaching new rooms to existing rooms.
    /// </summary>
    public static class RoomAttachmentOps
    {
        public const int MaxUnsupportedInnerSpan = 12;

        /// <summary>
        /// RimWorld roofs collapse when an interior cell is further than ~6.9 cells from the nearest wall/column.
        /// For a rectangular room without interior columns, collapse occurs when BOTH inner dimensions exceed 12.
        /// Returns suggested interior column positions when unsupported.
        /// </summary>
        public static bool HasUnsupportedRoofSpan(
            int outerMinX,
            int outerMinZ,
            int outerMaxX,
            int outerMaxZ,
            out int innerWidth,
            out int innerHeight,
            out List<(int x, int z)> suggestedColumns)
        {
            innerWidth = Math.Max(0, (outerMaxX - outerMinX + 1) - 2);
            innerHeight = Math.Max(0, (outerMaxZ - outerMinZ + 1) - 2);
            suggestedColumns = new List<(int x, int z)>();

            if (innerWidth <= MaxUnsupportedInnerSpan || innerHeight <= MaxUnsupportedInnerSpan)
            {
                return false;
            }

            int innerMinX = outerMinX + 1;
            int innerMaxX = outerMaxX - 1;
            int innerMinZ = outerMinZ + 1;
            int innerMaxZ = outerMaxZ - 1;

            int colsX = (int)Math.Ceiling(innerWidth / (double)(MaxUnsupportedInnerSpan + 1));
            int colsZ = (int)Math.Ceiling(innerHeight / (double)(MaxUnsupportedInnerSpan + 1));

            for (int ix = 1; ix <= colsX; ix++)
            {
                int cx = innerMinX + (int)Math.Round(ix * (innerWidth - 1) / (double)(colsX + 1));
                for (int iz = 1; iz <= colsZ; iz++)
                {
                    int cz = innerMinZ + (int)Math.Round(iz * (innerHeight - 1) / (double)(colsZ + 1));
                    if (cx >= innerMinX && cx <= innerMaxX && cz >= innerMinZ && cz <= innerMaxZ)
                    {
                        suggestedColumns.Add((cx, cz));
                    }
                }
            }

            if (suggestedColumns.Count == 0)
            {
                suggestedColumns.Add(((innerMinX + innerMaxX) / 2, (innerMinZ + innerMaxZ) / 2));
            }

            return true;
        }

        /// <summary>
        /// Computes candidate rectangles for attaching an outerWidth x outerHeight room to the specified side
        /// of an existing room, reusing the existing room's perimeter wall line on that side.
        /// </summary>
        public static List<AttachmentCandidate> BuildAttachCandidates(
            IReadOnlyCollection<(int x, int z)> roomCells,
            HashSet<long> existingWallCells,
            string side,
            int outerWidth,
            int outerHeight,
            int mapWidth,
            int mapHeight)
        {
            var results = new List<AttachmentCandidate>();
            if (roomCells == null || roomCells.Count == 0 || outerWidth < 3 || outerHeight < 3)
            {
                return results;
            }

            string normalizedSide = side?.Trim().ToLowerInvariant();
            if (normalizedSide != "north" && normalizedSide != "south" && normalizedSide != "east" && normalizedSide != "west")
            {
                return results;
            }

            int roomMinX = int.MaxValue, roomMaxX = int.MinValue;
            int roomMinZ = int.MaxValue, roomMaxZ = int.MinValue;
            foreach (var (x, z) in roomCells)
            {
                if (x < roomMinX) roomMinX = x;
                if (x > roomMaxX) roomMaxX = x;
                if (z < roomMinZ) roomMinZ = z;
                if (z > roomMaxZ) roomMaxZ = z;
            }

            int wallMinX = roomMinX - 1;
            int wallMaxX = roomMaxX + 1;
            int wallMinZ = roomMinZ - 1;
            int wallMaxZ = roomMaxZ + 1;

            var roomCellSet = new HashSet<long>();
            foreach (var (x, z) in roomCells)
            {
                roomCellSet.Add(ShellPlanValidator.Pack(x, z));
            }

            void ConsiderRect(int minX, int minZ, int maxX, int maxZ, IEnumerable<(int x, int z)> sharedLine)
            {
                if (minX < 0 || minZ < 0 || maxX >= mapWidth || maxZ >= mapHeight)
                {
                    return;
                }

                // Do not overlap the interior cells of the source room itself.
                for (int x = minX; x <= maxX; x++)
                {
                    for (int z = minZ; z <= maxZ; z++)
                    {
                        if (roomCellSet.Contains(ShellPlanValidator.Pack(x, z)))
                        {
                            return;
                        }
                    }
                }

                int sharedCount = 0;
                int reusedWalls = 0;
                foreach (var (sx, sz) in sharedLine)
                {
                    sharedCount++;
                    if (existingWallCells != null && existingWallCells.Contains(ShellPlanValidator.Pack(sx, sz)))
                    {
                        reusedWalls++;
                    }
                }

                if (sharedCount <= 0)
                {
                    return;
                }

                results.Add(new AttachmentCandidate
                {
                    MinX = minX,
                    MinZ = minZ,
                    MaxX = maxX,
                    MaxZ = maxZ,
                    Side = normalizedSide,
                    SharedWallTiles = sharedCount,
                    ReusedExistingWalls = reusedWalls
                });
            }

            if (normalizedSide == "north" || normalizedSide == "south")
            {
                int sharedZ = normalizedSide == "north" ? wallMaxZ : wallMinZ;
                int minZ = normalizedSide == "north" ? sharedZ : sharedZ - outerHeight + 1;
                int maxZ = normalizedSide == "north" ? sharedZ + outerHeight - 1 : sharedZ;

                int startXMin = wallMinX - outerWidth + 3;
                int startXMax = wallMaxX - 2;
                int centerAlignX = (wallMinX + wallMaxX - outerWidth + 1) / 2;

                var candidateStarts = new List<int> { wallMinX, wallMaxX - outerWidth + 1, centerAlignX };
                for (int sx = startXMin; sx <= startXMax; sx++)
                {
                    if (!candidateStarts.Contains(sx))
                    {
                        candidateStarts.Add(sx);
                    }
                }

                foreach (int minX in candidateStarts)
                {
                    int maxX = minX + outerWidth - 1;
                    int overlapStart = Math.Max(minX, wallMinX);
                    int overlapEnd = Math.Min(maxX, wallMaxX);
                    if (overlapEnd - overlapStart + 1 < 3) continue;

                    var line = new List<(int, int)>();
                    for (int x = overlapStart; x <= overlapEnd; x++)
                    {
                        line.Add((x, sharedZ));
                    }
                    ConsiderRect(minX, minZ, maxX, maxZ, line);
                }
            }
            else
            {
                int sharedX = normalizedSide == "east" ? wallMaxX : wallMinX;
                int minX = normalizedSide == "east" ? sharedX : sharedX - outerWidth + 1;
                int maxX = normalizedSide == "east" ? sharedX + outerWidth - 1 : sharedX;

                int startZMin = wallMinZ - outerHeight + 3;
                int startZMax = wallMaxZ - 2;
                int centerAlignZ = (wallMinZ + wallMaxZ - outerHeight + 1) / 2;

                var candidateStarts = new List<int> { wallMinZ, wallMaxZ - outerHeight + 1, centerAlignZ };
                for (int sz = startZMin; sz <= startZMax; sz++)
                {
                    if (!candidateStarts.Contains(sz))
                    {
                        candidateStarts.Add(sz);
                    }
                }

                foreach (int minZ in candidateStarts)
                {
                    int maxZ = minZ + outerHeight - 1;
                    int overlapStart = Math.Max(minZ, wallMinZ);
                    int overlapEnd = Math.Min(maxZ, wallMaxZ);
                    if (overlapEnd - overlapStart + 1 < 3) continue;

                    var line = new List<(int, int)>();
                    for (int z = overlapStart; z <= overlapEnd; z++)
                    {
                        line.Add((sharedX, z));
                    }
                    ConsiderRect(minX, minZ, maxX, maxZ, line);
                }
            }

            return results
                .OrderByDescending(c => c.ReusedExistingWalls)
                .ThenByDescending(c => c.SharedWallTiles)
                .ToList();
        }
    }
}
