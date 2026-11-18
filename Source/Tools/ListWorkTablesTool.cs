using System;
using System.Collections.Generic;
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
    /// Tool to list all colonist work tables on the current map along with their active bills.
    /// </summary>
    public class ListWorkTablesTool : ITool
    {
        public string Name => "list_work_tables";

        public string Description => "Lists colonist work tables on the map with their current bills.";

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

                var workTables = new List<object>();
                var colonistBuildings = map.listerBuildings?.allBuildingsColonist;
                if (colonistBuildings != null)
                {
                    foreach (var wt in colonistBuildings.OfType<Building_WorkTable>())
                    {
                        if (wt == null) continue;

                        var billList = new List<object>();
                        var bills = wt.BillStack?.Bills;
                        if (bills != null)
                        {
                            for (int i = 0; i < bills.Count; i++)
                            {
                                var b = bills[i];
                                if (b == null) continue;

                                int repeatCount = 1;
                                int targetCount = 0;
                                string repeatMode = "count";
                                if (b is Bill_Production prod)
                                {
                                    repeatCount = prod.repeatCount;
                                    targetCount = prod.targetCount;
                                    repeatMode = BillOps.FormatRepeatMode(
                                        prod.repeatMode == BillRepeatModeDefOf.RepeatCount,
                                        prod.repeatMode == BillRepeatModeDefOf.TargetCount,
                                        prod.repeatMode == BillRepeatModeDefOf.Forever,
                                        prod.repeatMode?.defName);
                                }

                                int billId;
                                try
                                {
                                    billId = BillOps.ParseBillId(b.GetUniqueLoadID());
                                }
                                catch
                                {
                                    billId = -1;
                                }

                                billList.Add(new
                                {
                                    bill_id = billId,
                                    bill_index = i,
                                    recipe_def = b.recipe?.defName,
                                    label = b.recipe?.label ?? b.Label,
                                    repeat_mode = repeatMode,
                                    repeat_count = repeatCount,
                                    target_count = targetCount,
                                    suspended = b.suspended
                                });
                            }
                        }

                        workTables.Add(new
                        {
                            building_id = wt.thingIDNumber,
                            def_name = wt.def.defName,
                            label = wt.LabelShort,
                            x = wt.Position.x,
                            z = wt.Position.z,
                            bills = billList
                        });
                    }
                }

                return JsonConvert.SerializeObject(new
                {
                    work_tables = workTables
                });
            }).ConfigureAwait(false);
        }
    }
}
