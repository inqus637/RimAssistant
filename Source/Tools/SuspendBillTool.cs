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
    /// Tool to suspend or resume an existing bill on a work table.
    /// </summary>
    public class SuspendBillTool : ITool
    {
        public string Name => "suspend_bill";

        public string Description => "Suspends or resumes a bill on a work table.";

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
                suspended = new
                {
                    type = "boolean",
                    description = "Suspend if true"
                }
            },
            required = new[] { "bill_id", "suspended" }
        };

        public async Task<string> Execute(JObject args)
        {
            string extraErr = ToolArgs.RejectExtra(args, "bill_id", "suspended");
            if (extraErr != null)
            {
                return JsonConvert.SerializeObject(new { error = extraErr });
            }

            if (!ToolArgs.TryGetInt(args, "bill_id", out int billId, out string billIdErr))
            {
                return JsonConvert.SerializeObject(new { error = billIdErr });
            }

            if (args["suspended"] == null || args["suspended"].Type != JTokenType.Boolean)
            {
                return JsonConvert.SerializeObject(new { error = "suspended is required" });
            }

            bool suspended = args["suspended"].Value<bool>();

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

                bill.suspended = suspended;

                return JsonConvert.SerializeObject(new
                {
                    bill_id = billId,
                    suspended = bill.suspended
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
