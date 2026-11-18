using System.Collections.Generic;
using RimWorld;
using Verse;

namespace RimAssistant.Tools
{
    /// <summary>
    /// Thread-safe helper (runs only on main thread) to collect live Zone samples from map.zoneManager.
    /// Deduplicates zone iteration across AssessBuildSiteTool, OrderBuildTool, and CheckBuildSiteTool.
    /// </summary>
    public static class ZoneSampleCollector
    {
        public static List<ZoneConflictOps.ZoneSample> Collect(Map map)
        {
            var samples = new List<ZoneConflictOps.ZoneSample>();
            if (map?.zoneManager?.AllZones == null)
            {
                return samples;
            }

            var allZones = map.zoneManager.AllZones;
            for (int i = 0; i < allZones.Count; i++)
            {
                var zone = allZones[i];
                if (zone == null) continue;

                var cells = new List<(int X, int Z)>(zone.CellCount);
                int minX = int.MaxValue;
                int maxX = int.MinValue;
                int minZ = int.MaxValue;
                int maxZ = int.MinValue;

                if (zone.Cells != null)
                {
                    for (int c = 0; c < zone.Cells.Count; c++)
                    {
                        var cell = zone.Cells[c];
                        cells.Add((cell.x, cell.z));
                        if (cell.x < minX) minX = cell.x;
                        if (cell.x > maxX) maxX = cell.x;
                        if (cell.z < minZ) minZ = cell.z;
                        if (cell.z > maxZ) maxZ = cell.z;
                    }
                }

                if (cells.Count == 0)
                {
                    minX = maxX = minZ = maxZ = 0;
                }

                samples.Add(new ZoneConflictOps.ZoneSample
                {
                    ZoneId = zone.ID,
                    ZoneType = zone.GetType().Name,
                    Label = zone.label,
                    MinX = minX,
                    MaxX = maxX,
                    MinZ = minZ,
                    MaxZ = maxZ,
                    Cells = cells
                });
            }

            return samples;
        }
    }
}
