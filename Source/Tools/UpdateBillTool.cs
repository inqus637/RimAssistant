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
    /// Tool to update repeat mode, repeat count, or target count of an existing production bill.
    /// </summary>
    public class UpdateBillTool : ITool
    {
        public string Name => "update_bill";

        public string Description => "Changes a bill's repeat mode, count or target count.";

        public object ParametersSchema => new
        {
            type = "object",
            properties = new
            {
                bill_id = new
                {
                    type = "integer",
                    description = "Numeric bill id"
                },
                repeat_mode = new
                {
                    type = "string",
                    description = "Bill repeat mode",
                    @enum = new[] { "count", "target", "forever" }
                },
                count = new
                {
                    type = "integer",
                    description = "Repeat count (1..999)"
                },
                target_count = new
                {
                    type = "integer",
                    description = "Target count (1..999)"
                }
            },
            required = new[] { "bill_id" }
        };

        public async Task<string> Execute(JObject args)
        {
            string extraErr = ToolArgs.RejectExtra(args, "bill_id", "repeat_mode", "count", "target_count");
            if (extraErr != null)
            {
                return JsonConvert.SerializeObject(new { error = extraErr });
            }

            if (!ToolArgs.TryGetInt(args, "bill_id", out int billId, out string billIdErr))
            {
                return JsonConvert.SerializeObject(new { error = billIdErr });
            }

            bool hasRepeatMode = args["repeat_mode"] != null && args["repeat_mode"].Type != JTokenType.Null;
            bool hasCount = args["count"] != null && args["count"].Type != JTokenType.Null;
            bool hasTargetCount = args["target_count"] != null && args["target_count"].Type != JTokenType.Null;

            if (!hasRepeatMode && !hasCount && !hasTargetCount)
            {
                return JsonConvert.SerializeObject(new { error = "no fields to update (repeat_mode|count|target_count)" });
            }

            string repeatMode = null;
            if (hasRepeatMode)
            {
                repeatMode = args["repeat_mode"].Value<string>();
                string modeErr = BillOps.ValidateRepeatMode(repeatMode);
                if (modeErr != null)
                {
                    return JsonConvert.SerializeObject(new { error = modeErr });
                }
            }

            int count = hasCount ? ToolArgs.GetInt(args, "count", 1, 1, 999) : 0;
            int targetCount = hasTargetCount ? ToolArgs.GetInt(args, "target_count", 1, 1, 999) : 0;

            await MainThreadDispatcher.EnsureGameLoadedAsync().ConfigureAwait(false);
            return await MainThreadDispatcher.EnqueueAsync(() =>
            {
                var map = Find.CurrentMap;
                if (map == null)
                {
                    return JsonConvert.SerializeObject(new { error = "no map" });
                }

                if (!TryFindBill(map, billId, out _, out var bill))
                {
                    return JsonConvert.SerializeObject(new { error = $"bill {billId} not found on map" });
                }

                if (!(bill is Bill_Production prod))
                {
                    return JsonConvert.SerializeObject(new { error = $"bill {billId} is not a production bill" });
                }

                if (hasRepeatMode)
                {
                    if (string.Equals(repeatMode, "count", StringComparison.OrdinalIgnoreCase))
                    {
                        prod.repeatMode = BillRepeatModeDefOf.RepeatCount;
                    }
                    else if (string.Equals(repeatMode, "target", StringComparison.OrdinalIgnoreCase))
                    {
                        prod.repeatMode = BillRepeatModeDefOf.TargetCount;
                    }
                    else if (string.Equals(repeatMode, "forever", StringComparison.OrdinalIgnoreCase))
                    {
                        prod.repeatMode = BillRepeatModeDefOf.Forever;
                    }
                }

                if (hasCount)
                {
                    prod.repeatCount = count;
                }

                if (hasTargetCount)
                {
                    prod.targetCount = targetCount;
                }

                string currentMode = BillOps.FormatRepeatMode(
                    prod.repeatMode == BillRepeatModeDefOf.RepeatCount,
                    prod.repeatMode == BillRepeatModeDefOf.TargetCount,
                    prod.repeatMode == BillRepeatModeDefOf.Forever,
                    prod.repeatMode?.defName);

                return JsonConvert.SerializeObject(new
                {
                    bill_id = billId,
                    recipe_def = prod.recipe?.defName,
                    repeat_mode = currentMode,
                    count = prod.repeatCount,
                    target_count = prod.targetCount
                });
            }).ConfigureAwait(false);
        }

        private static bool TryFindBill(Map map, int billId, out Building_WorkTable workTable, out Bill bill)
        {
            workTable = null;
            bill = null;
            var colonistBuildings = map?.listerBuildings?.allBuildingsColonist;
            if (colonistBuildings == null) return false;

            foreach (var wt in colonistBuildings.OfType<Building_WorkTable>())
            {
                var bills = wt.BillStack?.Bills;
                if (bills == null) continue;

                for (int i = 0; i < bills.Count; i++)
                {
                    var b = bills[i];
                    if (b == null) continue;

                    string loadId;
                    try
                    {
                        loadId = b.GetUniqueLoadID();
                    }
                    catch
                    {
                        continue;
                    }

                    if (BillOps.ParseBillId(loadId) == billId)
                    {
                        workTable = wt;
                        bill = b;
                        return true;
                    }
                }
            }

            return false;
        }
    }
}
