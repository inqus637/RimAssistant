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
    /// Tool to delete a bill from its colonist work table.
    /// </summary>
    public class RemoveBillTool : ITool
    {
        public string Name => "remove_bill";

        public string Description => "Deletes a bill from its work table by bill_id.";

        public object ParametersSchema => new
        {
            type = "object",
            properties = new
            {
                bill_id = new
                {
                    type = "integer",
                    description = "Bill id to remove"
                }
            },
            required = new[] { "bill_id" }
        };

        public async Task<string> Execute(JObject args)
        {
            string extraErr = ToolArgs.RejectExtra(args, "bill_id");
            if (extraErr != null)
            {
                return JsonConvert.SerializeObject(new { error = extraErr });
            }

            if (!ToolArgs.TryGetInt(args, "bill_id", out int billId, out string billIdErr))
            {
                return JsonConvert.SerializeObject(new { error = billIdErr });
            }

            await MainThreadDispatcher.EnsureGameLoadedAsync().ConfigureAwait(false);
            return await MainThreadDispatcher.EnqueueAsync(() =>
            {
                var map = Find.CurrentMap;
                if (map == null)
                {
                    return JsonConvert.SerializeObject(new { error = "no map" });
                }

                if (!TryFindBill(map, billId, out var workTable, out var bill))
                {
                    return JsonConvert.SerializeObject(new { error = $"bill {billId} not found on map" });
                }

                int tableId = workTable.thingIDNumber;
                workTable.BillStack?.Delete(bill);

                return JsonConvert.SerializeObject(new
                {
                    bill_id = billId,
                    removed = true,
                    work_table_id = tableId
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
