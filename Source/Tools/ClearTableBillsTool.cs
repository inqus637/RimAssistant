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
    /// Tool to remove all bills from a colonist work table. Defaults to preview mode unless dry_run is false.
    /// </summary>
    public class ClearTableBillsTool : ITool
    {
        public string Name => "clear_table_bills";

        public string Description => "Removes all bills from a work table. Preview-only unless dry_run is false.";

        public object ParametersSchema => new
        {
            type = "object",
            properties = new
            {
                work_table_id = new
                {
                    type = "integer",
                    description = "Work table thingIDNumber"
                },
                dry_run = new
                {
                    type = "boolean",
                    description = "Preview; false deletes",
                    @default = true
                }
            },
            required = new[] { "work_table_id" }
        };

        public async Task<string> Execute(JObject args)
        {
            string extraErr = ToolArgs.RejectExtra(args, "work_table_id", "dry_run");
            if (extraErr != null)
            {
                return JsonConvert.SerializeObject(new { error = extraErr });
            }

            if (!ToolArgs.TryGetInt(args, "work_table_id", out int workTableId, out string workTableIdErr))
            {
                return JsonConvert.SerializeObject(new { error = workTableIdErr });
            }

            bool executes = BillOps.ClearExecutes(args);

            await MainThreadDispatcher.EnsureGameLoadedAsync().ConfigureAwait(false);
            return await MainThreadDispatcher.EnqueueAsync(() =>
            {
                var map = Find.CurrentMap;
                if (map == null)
                {
                    return JsonConvert.SerializeObject(new { error = "no map" });
                }

                var colonistBuildings = map.listerBuildings?.allBuildingsColonist;
                var workTable = colonistBuildings?
                    .OfType<Building_WorkTable>()
                    .FirstOrDefault(b => b.thingIDNumber == workTableId);

                if (workTable == null)
                {
                    return JsonConvert.SerializeObject(new { error = $"no work table with id {workTableId} on map" });
                }

                var billStack = workTable.BillStack;
                var billsList = new List<object>();
                var billsToRemove = billStack?.Bills != null ? new List<Bill>(billStack.Bills) : new List<Bill>();

                foreach (var b in billsToRemove)
                {
                    if (b == null) continue;

                    string loadId;
                    try
                    {
                        loadId = b.GetUniqueLoadID();
                    }
                    catch
                    {
                        loadId = null;
                    }

                    int billId = BillOps.ParseBillId(loadId);
                    billsList.Add(new
                    {
                        bill_id = billId,
                        recipe_def = b.recipe?.defName,
                        label = b.recipe?.label ?? b.Label
                    });
                }

                if (executes)
                {
                    if (billStack != null)
                    {
                        foreach (var b in billsToRemove)
                        {
                            if (b != null)
                            {
                                billStack.Delete(b);
                            }
                        }
                    }

                    return JsonConvert.SerializeObject(new
                    {
                        work_table_id = workTableId,
                        dry_run = false,
                        removed = billsList.Count,
                        bills = billsList
                    });
                }
                else
                {
                    return JsonConvert.SerializeObject(new
                    {
                        work_table_id = workTableId,
                        dry_run = true,
                        would_remove = billsList.Count,
                        bills = billsList
                    });
                }
            }).ConfigureAwait(false);
        }
    }
}
