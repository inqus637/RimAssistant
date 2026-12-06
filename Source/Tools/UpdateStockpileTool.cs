using System;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RimAssistant.Core;
using RimWorld;
using Verse;

namespace RimAssistant.Tools
{
    /// <summary>
    /// Tool to update label and/or storage priority of an existing stockpile zone.
    /// </summary>
    public class UpdateStockpileTool : ITool
    {
        public string Name => "update_stockpile";

        public string Description => "Changes a stockpile zone's label or priority by zone_id.";

        public object ParametersSchema => new
        {
            type = "object",
            properties = new
            {
                zone_id = new
                {
                    type = "integer",
                    description = "Stockpile zone ID"
                },
                priority = new
                {
                    type = "integer",
                    description = "Storage priority (-1..2)"
                },
                label = new
                {
                    type = "string",
                    description = "New label (non-empty)"
                }
            },
            required = new[] { "zone_id" }
        };

        public async Task<string> Execute(JObject args)
        {
            string extraErr = ToolArgs.RejectExtra(args, "zone_id", "priority", "label");
            if (extraErr != null)
            {
                return JsonConvert.SerializeObject(new { error = extraErr });
            }

            if (!ToolArgs.TryGetInt(args, "zone_id", out int zoneId, out string zoneIdErr))
            {
                return JsonConvert.SerializeObject(new { error = zoneIdErr });
            }

            string newLabel = null;
            if (args["label"] != null)
            {
                newLabel = args["label"].Value<string>();
                if (string.IsNullOrWhiteSpace(newLabel))
                {
                    return JsonConvert.SerializeObject(new { error = "label cannot be empty" });
                }
            }

            bool hasPriority = args["priority"] != null;
            int priority = 0;
            if (hasPriority)
            {
                priority = ToolArgs.GetInt(args, "priority", 0, -1, 2);
            }

            await MainThreadDispatcher.EnsureGameLoadedAsync().ConfigureAwait(false);
            return await MainThreadDispatcher.EnqueueAsync(() =>
            {
                var map = Find.CurrentMap;
                if (map == null)
                {
                    return JsonConvert.SerializeObject(new { error = "no map" });
                }

                var stockpile = map.zoneManager.AllZones.OfType<Zone_Stockpile>().FirstOrDefault(z => z.ID == zoneId);
                if (stockpile == null)
                {
                    return JsonConvert.SerializeObject(new { error = $"stockpile zone {zoneId} not found" });
                }

                if (newLabel != null)
                {
                    stockpile.label = newLabel;
                }

                if (hasPriority)
                {
                    stockpile.settings.Priority = (StoragePriority)priority;
                }

                return JsonConvert.SerializeObject(new
                {
                    zone_id = stockpile.ID,
                    label = stockpile.label,
                    priority = (int)stockpile.settings.Priority
                });
            }).ConfigureAwait(false);
        }
    }
}
