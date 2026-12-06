using System;
using System.Collections.Generic;
using System.Linq;

namespace RimAssistant.Construction
{
    public sealed class OwnedCellKey
    {
        public int X;
        public int Z;
        public string Role;
        public int ProjectId;
    }

    public sealed class OwnershipResult
    {
        public List<ProjectCell> NewCells;
        public List<OwnedCellKey> AlreadyPlanned;
        public List<int> OverlappingProjectIds;
        public int OverlapCells;
    }

    public static class ProjectCellOwnership
    {
        public const string ReasonOverlapSameRect = "the rect is already planned by another project";

        public static OwnershipResult Classify(IEnumerable<ProjectCell> plannedCells, IEnumerable<OwnedCellKey> ownedByOtherProjects)
        {
            var ownedMap = new Dictionary<(int x, int z), OwnedCellKey>();
            if (ownedByOtherProjects != null)
            {
                foreach (var ok in ownedByOtherProjects)
                {
                    if (ok == null) continue;
                    var coord = (ok.X, ok.Z);
                    if (!ownedMap.ContainsKey(coord))
                    {
                        ownedMap[coord] = ok;
                    }
                }
            }

            var seenCoords = new HashSet<(int x, int z)>();
            var newCells = new List<ProjectCell>();
            var alreadyPlanned = new List<OwnedCellKey>();
            var overlapProjectIdsSet = new HashSet<int>();

            if (plannedCells != null)
            {
                foreach (var cell in plannedCells)
                {
                    if (cell == null) continue;
                    var coord = (cell.X, cell.Z);
                    if (!seenCoords.Add(coord))
                    {
                        continue;
                    }

                    if (ownedMap.TryGetValue(coord, out var ownedKey))
                    {
                        alreadyPlanned.Add(ownedKey);
                        overlapProjectIdsSet.Add(ownedKey.ProjectId);
                    }
                    else
                    {
                        newCells.Add(cell);
                    }
                }
            }

            var sortedProjectIds = overlapProjectIdsSet.OrderBy(id => id).ToList();

            return new OwnershipResult
            {
                NewCells = newCells,
                AlreadyPlanned = alreadyPlanned,
                OverlappingProjectIds = sortedProjectIds,
                OverlapCells = alreadyPlanned.Count
            };
        }

        public static List<int> RectOverlapProjectIds(IEnumerable<(int Id, int MinX, int MinZ, int MaxX, int MaxZ)> projectRects, int minX, int minZ, int maxX, int maxZ)
        {
            if (projectRects == null)
            {
                return new List<int>();
            }

            int rMinX = Math.Min(minX, maxX);
            int rMaxX = Math.Max(minX, maxX);
            int rMinZ = Math.Min(minZ, maxZ);
            int rMaxZ = Math.Max(minZ, maxZ);

            var matchedIds = new HashSet<int>();

            foreach (var p in projectRects)
            {
                int pMinX = Math.Min(p.MinX, p.MaxX);
                int pMaxX = Math.Max(p.MinX, p.MaxX);
                int pMinZ = Math.Min(p.MinZ, p.MaxZ);
                int pMaxZ = Math.Max(p.MinZ, p.MaxZ);

                bool overlaps = (Math.Max(rMinX, pMinX) <= Math.Min(rMaxX, pMaxX)) &&
                                (Math.Max(rMinZ, pMinZ) <= Math.Min(rMaxZ, pMaxZ));

                if (overlaps)
                {
                    matchedIds.Add(p.Id);
                }
            }

            return matchedIds.OrderBy(id => id).ToList();
        }
    }
}
