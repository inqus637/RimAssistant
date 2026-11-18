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
    /// Tool to add a production bill to a colonist work table on the current map.
    /// </summary>
    public class AddBillTool : ITool
    {
        public string Name => "add_bill";

        public string Description => "Adds a production recipe bill to a work table; returns bill_id for later changes.";

        public object ParametersSchema => new
        {
            type = "object",
            properties = new
            {
                work_table_def = new
                {
                    type = "string",
                    description = "Work table defName, case-sensitive"
                },
                bill_def = new
                {
                    type = "string",
                    description = "RecipeDef defName, case-sensitive"
                },
                count = new
                {
                    type = "integer",
                    description = "Repeat count (1..999)",
                    @default = 1
                }
            },
            required = new[] { "work_table_def", "bill_def" }
        };

        public async Task<string> Execute(JObject args)
        {
            string extraErr = ToolArgs.RejectExtra(args, "work_table_def", "bill_def", "count");
            if (extraErr != null)
            {
                return JsonConvert.SerializeObject(new { error = extraErr });
            }

            if (args == null)
            {
                return JsonConvert.SerializeObject(new { error = "work_table_def and bill_def are required" });
            }

            string workTableDef = args["work_table_def"]?.Value<string>();
            if (string.IsNullOrWhiteSpace(workTableDef))
            {
                return JsonConvert.SerializeObject(new { error = "work_table_def is required" });
            }

            string billDef = args["bill_def"]?.Value<string>();
            if (string.IsNullOrWhiteSpace(billDef))
            {
                return JsonConvert.SerializeObject(new { error = "bill_def is required" });
            }

            int count = ToolArgs.GetInt(args, "count", 1, 1, 999);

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
                    .FirstOrDefault(b => b.def.defName == workTableDef);

                if (workTable == null)
                {
                    return JsonConvert.SerializeObject(new { error = $"no work table of def {workTableDef} on map" });
                }

                var recipe = DefDatabase<RecipeDef>.GetNamedSilentFail(billDef);
                if (recipe == null)
                {
                    var didYouMean = DefFuzzy.TopMatches(billDef, DefDatabase<RecipeDef>.AllDefs.Select(r => r.defName), 3);
                    return JsonConvert.SerializeObject(new
                    {
                        error = $"recipe not found: {billDef}",
                        did_you_mean = didYouMean
                    });
                }

                if (workTable.def.AllRecipes == null || !workTable.def.AllRecipes.Contains(recipe))
                {
                    return JsonConvert.SerializeObject(new { error = $"recipe {billDef} cannot be made on work table {workTableDef}" });
                }

                if (workTable.BillStack == null || workTable.BillStack.Count >= 15)
                {
                    return JsonConvert.SerializeObject(new { error = "work table bill stack is full (15)" });
                }

                Bill_Production bill = recipe.UsesUnfinishedThing
                    ? new Bill_ProductionWithUft(recipe)
                    : new Bill_Production(recipe);

                bill.repeatCount = count;
                var repeatModeDef = DefDatabase<BillRepeatModeDef>.GetNamedSilentFail("Repeat_Count");
                if (repeatModeDef != null)
                {
                    bill.repeatMode = repeatModeDef;
                }

                workTable.BillStack.AddBill(bill);
                int billIndex = workTable.BillStack.IndexOf(bill);
                if (billIndex < 0)
                {
                    billIndex = workTable.BillStack.Count - 1;
                }

                int billId;
                try
                {
                    billId = BillOps.ParseBillId(bill.GetUniqueLoadID());
                }
                catch
                {
                    billId = -1;
                }

                return JsonConvert.SerializeObject(new
                {
                    building_id = workTable.thingIDNumber,
                    work_table_def = workTableDef,
                    bill_def = billDef,
                    count = count,
                    bill_index = billIndex,
                    bill_id = billId
                });
            }).ConfigureAwait(false);
        }
    }
}
