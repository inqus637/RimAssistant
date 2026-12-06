using System;
using System.Collections.Generic;

namespace RimAssistant.Tools
{
    /// <summary>
    /// Pure BCL helper for detecting zone conflicts and suggesting rect shifts to resolve overlaps.
    /// Completely decoupled from RimWorld/Verse for net8 testability.
    /// </summary>
    public static class ZoneConflictOps
    {
        public sealed class ZoneSample
        {
            public int ZoneId;
            public string ZoneType;
            public string Label;
            public int MinX, MinZ, MaxX, MaxZ;
            public IReadOnlyList<(int X, int Z)> Cells;
        }

        public sealed class ZoneConflict
        {
            public int ZoneId;
            public string ZoneLabel;
            public string ZoneType;
            public int CellsOverlap;
        }

        /// <summary>
        /// Collects zones overlapping with the given rect.
        /// Normalizes rect coordinates, calculates overlapping cells count (set intersection when Cells is non-null,
        /// otherwise rect and bounding box intersection area).
        /// ZoneLabel falls back to ZoneType if Label is null or empty.
        /// Skips zones with zero overlap and returns list sorted by CellsOverlap DESC.
        /// </summary>
        public static IReadOnlyList<ZoneConflict> CollectZoneConflicts(
            int minX, int minZ, int maxX, int maxZ,
            IEnumerable<ZoneSample> zones)
        {
            var conflicts = new List<ZoneConflict>();
            if (zones == null)
            {
                return conflicts;
            }

            int rMinX = Math.Min(minX, maxX);
            int rMaxX = Math.Max(minX, maxX);
            int rMinZ = Math.Min(minZ, maxZ);
            int rMaxZ = Math.Max(minZ, maxZ);

            foreach (var zone in zones)
            {
                if (zone == null)
                {
                    continue;
                }

                int overlap = 0;
                if (zone.Cells != null)
                {
                    var inRect = new HashSet<(int X, int Z)>();
                    for (int i = 0; i < zone.Cells.Count; i++)
                    {
                        var cell = zone.Cells[i];
                        if (cell.X >= rMinX && cell.X <= rMaxX && cell.Z >= rMinZ && cell.Z <= rMaxZ)
                        {
                            inRect.Add(cell);
                        }
                    }
                    overlap = inRect.Count;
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
                        overlap = (iMaxX - iMinX + 1) * (iMaxZ - iMinZ + 1);
                    }
                }

                if (overlap > 0)
                {
                    string label = !string.IsNullOrEmpty(zone.Label) ? zone.Label : zone.ZoneType;
                    conflicts.Add(new ZoneConflict
                    {
                        ZoneId = zone.ZoneId,
                        ZoneLabel = label,
                        ZoneType = zone.ZoneType,
                        CellsOverlap = overlap
                    });
                }
            }

            conflicts.Sort((a, b) =>
            {
                int cmp = b.CellsOverlap.CompareTo(a.CellsOverlap);
                if (cmp != 0) return cmp;
                return string.Compare(a.ZoneLabel, b.ZoneLabel, StringComparison.Ordinal);
            });
            return conflicts;
        }

        /// <summary>
        /// Formats deterministic Russian note about perimeter/interior overlapping with a zone.
        /// </summary>
        public static string OverlapNote(int zoneId, string zoneLabel, string zoneType, int cells)
        {
            return $"the perimeter/interior overlaps zone \"{zoneLabel}\" ({zoneType}) by {cells} cells (zone_id {zoneId})";
        }

        /// <summary>
        /// Formats deterministic hint suggesting deletion of conflicting zone or moving/shifting site.
        /// </summary>
        public static string OverlapHint(int zoneId, int dx, int dz)
        {
            if (dx != 0 || dz != 0)
            {
                return $"delete_zone with zone_id {zoneId} or shift the site by dx={dx}, dz={dz}";
            }
            return $"delete_zone with zone_id {zoneId} or move the site away from the zone";
        }

        /// <summary>
        /// Pure verdict decider taking into account zone overlaps: any overlap forces 'not_suitable'.
        /// </summary>
        public static string DecideVerdictWithZones(string baseVerdict, int zoneOverlapCells)
        {
            return zoneOverlapCells > 0 ? "not_suitable" : baseVerdict;
        }

        /// <summary>
        /// Finds minimal non-zero 1D shift (dx == 0 xor dz != 0, minimizing |dx| + |dz|)
        /// that makes intersection with Zone_Growing zones equal to zero.
        /// Searches up to 40 cells in both directions on each axis.
        /// Ignores non-growing zones. Returns null if no solution is found or no shift is required.
        /// </summary>
        public static (int dx, int dz)? SuggestShift(
            int minX, int minZ, int maxX, int maxZ,
            IEnumerable<ZoneSample> growingZones)
        {
            if (growingZones == null)
            {
                return null;
            }

            var relevantZones = new List<ZoneSample>();
            foreach (var zone in growingZones)
            {
                if (zone != null && string.Equals(zone.ZoneType, "Zone_Growing", StringComparison.Ordinal))
                {
                    relevantZones.Add(zone);
                }
            }

            if (relevantZones.Count == 0)
            {
                return null;
            }

            int rMinX = Math.Min(minX, maxX);
            int rMaxX = Math.Max(minX, maxX);
            int rMinZ = Math.Min(minZ, maxZ);
            int rMaxZ = Math.Max(minZ, maxZ);

            if (!HasGrowingOverlap(rMinX, rMinZ, rMaxX, rMaxZ, relevantZones))
            {
                return null;
            }

            for (int d = 1; d <= 40; d++)
            {
                (int dx, int dz)[] candidates =
                {
                    (d, 0),
                    (-d, 0),
                    (0, d),
                    (0, -d)
                };

                for (int i = 0; i < candidates.Length; i++)
                {
                    var (dx, dz) = candidates[i];
                    if (!HasGrowingOverlap(rMinX + dx, rMinZ + dz, rMaxX + dx, rMaxZ + dz, relevantZones))
                    {
                        return (dx, dz);
                    }
                }
            }

            return null;
        }

        private static bool HasGrowingOverlap(int minX, int minZ, int maxX, int maxZ, List<ZoneSample> zones)
        {
            for (int i = 0; i < zones.Count; i++)
            {
                var zone = zones[i];
                if (zone.Cells != null)
                {
                    for (int c = 0; c < zone.Cells.Count; c++)
                    {
                        var cell = zone.Cells[c];
                        if (cell.X >= minX && cell.X <= maxX && cell.Z >= minZ && cell.Z <= maxZ)
                        {
                            return true;
                        }
                    }
                }
                else
                {
                    int zMinX = Math.Min(zone.MinX, zone.MaxX);
                    int zMaxX = Math.Max(zone.MinX, zone.MaxX);
                    int zMinZ = Math.Min(zone.MinZ, zone.MaxZ);
                    int zMaxZ = Math.Max(zone.MinZ, zone.MaxZ);

                    if (minX <= zMaxX && maxX >= zMinX && minZ <= zMaxZ && maxZ >= zMinZ)
                    {
                        return true;
                    }
                }
            }

            return false;
        }
    }
}
