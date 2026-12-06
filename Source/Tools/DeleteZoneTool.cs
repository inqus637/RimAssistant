using System;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RimAssistant.Core;
using Verse;

namespace RimAssistant.Tools
{
    /// <summary>
    /// Tool to delete any zone by its zone ID.
    /// </summary>
    public class DeleteZoneTool : ITool
    {
        public string Name => "delete_zone";

        public string Description => "Deletes a zone (stockpile, growing zone, etc.) by its id.";

        public object ParametersSchema => new
        {
            type = "object",
            properties = new
            {
                zone_id = new
                {
                    type = "integer",
                    description = "Zone ID to delete"
                }
            },
            required = new[] { "zone_id" }
        };

        public async Task<string> Execute(JObject args)
        {
            string extraErr = ToolArgs.RejectExtra(args, "zone_id");
            if (extraErr != null)
            {
                return JsonConvert.SerializeObject(new { error = extraErr });
            }

            if (!ToolArgs.TryGetInt(args, "zone_id", out int zoneId, out string zoneIdErr))
            {
                return JsonConvert.SerializeObject(new { error = zoneIdErr });
            }

            await MainThreadDispatcher.EnsureGameLoadedAsync().ConfigureAwait(false);
            return await MainThreadDispatcher.EnqueueAsync(() =>
            {
                var map = Find.CurrentMap;
                if (map == null)
                {
                    return JsonConvert.SerializeObject(new { error = "no map" });
                }

                var zone = map.zoneManager.AllZones.FirstOrDefault(z => z.ID == zoneId);
                if (zone == null)
                {
                    return JsonConvert.SerializeObject(new { error = $"zone {zoneId} not found" });
                }

                string label = zone.label;
                // Deletion — only via ZoneTeardown (vanilla Zone.Delete(playSound: false)):
                // cell-by-cell RemoveCell cleans zoneManager.zoneGrid, HaulDestinationManager.groupGrid
                // and recalculates listerHaulables. A direct DeregisterZone left the map in a storm of
                // NullReferenceExceptions in StoreUtility.TryFindBestBetterStorageFor (P0 2026-11-06).
                // grid_cleared / slot_grid_cleared — read-back of the vanilla grids' state.
                var teardown = ZoneTeardown.DeleteZone(map, zone);

                return JsonConvert.SerializeObject(new
                {
                    zone_id = zoneId,
                    deleted = true,
                    label = label,
                    cells_removed = teardown.CellsRemoved,
                    grid_cleared = teardown.GridCleared,
                    slot_grid_cleared = teardown.SlotGridCleared,
                    haul_destination_removed = teardown.HaulDestinationRemoved,
                    teardown_ok = teardown.Violations.Count == 0
                });
            }).ConfigureAwait(false);
        }
    }
}
