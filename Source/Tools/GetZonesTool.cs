using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RimAssistant.Core;
using RimWorld;
using Verse;

namespace RimAssistant.Tools
{
    /// <summary>
    /// Tool to get all zones on the current map.
    /// </summary>
    public class GetZonesTool : ITool
    {
        public string Name => "get_zones";

        public string Description => "Lists all map zones with kind, size, bounds and priority.";

        public object ParametersSchema => new
        {
            type = "object",
            properties = new { }
        };

        public async Task<string> Execute(JObject args)
        {
            string extraErr = ToolArgs.RejectExtra(args);
            if (extraErr != null)
            {
                return JsonConvert.SerializeObject(new { error = extraErr });
            }

            await MainThreadDispatcher.EnsureGameLoadedAsync().ConfigureAwait(false);
            return await MainThreadDispatcher.EnqueueAsync(() =>
            {
                var map = Find.CurrentMap;
                if (map == null)
                {
                    return JsonConvert.SerializeObject(new { error = "no map" });
                }

                var zoneList = new List<object>();
                foreach (var zone in map.zoneManager.AllZones)
                {
                    if (zone == null) continue;

                    string kind;
                    int? priority = null;

                    if (zone is Zone_Stockpile stockpile)
                    {
                        kind = "stockpile";
                        priority = (int)stockpile.settings.Priority;
                    }
                    else if (zone is Zone_Growing)
                    {
                        kind = "growing";
                    }
                    else
                    {
                        kind = "other";
                    }

                    int minX = int.MaxValue;
                    int minZ = int.MaxValue;
                    int maxX = int.MinValue;
                    int maxZ = int.MinValue;

                    var cells = zone.Cells;
                    if (cells != null && cells.Count > 0)
                    {
                        foreach (var cell in cells)
                        {
                            if (cell.x < minX) minX = cell.x;
                            if (cell.x > maxX) maxX = cell.x;
                            if (cell.z < minZ) minZ = cell.z;
                            if (cell.z > maxZ) maxZ = cell.z;
                        }
                    }
                    else
                    {
                        minX = 0;
                        minZ = 0;
                        maxX = 0;
                        maxZ = 0;
                    }

                    zoneList.Add(new
                    {
                        zone_id = zone.ID,
                        kind = kind,
                        label = zone.label,
                        cell_count = zone.CellCount,
                        priority = priority,
                        min_x = minX,
                        min_z = minZ,
                        max_x = maxX,
                        max_z = maxZ
                    });
                }

                return JsonConvert.SerializeObject(new
                {
                    zones = zoneList
                });
            }).ConfigureAwait(false);
        }
    }
}
