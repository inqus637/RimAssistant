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
    /// Tool to reorder a bill in its work table bill stack.
    /// </summary>
    public class ReorderBillTool : ITool
    {
        public string Name => "reorder_bill";

        public string Description => "Moves a bill up, down, to top or bottom of its table's queue.";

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
                direction = new
                {
                    type = "string",
                    description = "Move direction",
                    @enum = new[] { "up", "down", "top", "bottom" }
                }
            },
            required = new[] { "bill_id", "direction" }
        };

        public async Task<string> Execute(JObject args)
        {
            string extraErr = ToolArgs.RejectExtra(args, "bill_id", "direction");
            if (extraErr != null)
            {
                return JsonConvert.SerializeObject(new { error = extraErr });
            }

            if (!ToolArgs.TryGetInt(args, "bill_id", out int billId, out string billIdErr))
            {
                return JsonConvert.SerializeObject(new { error = billIdErr });
            }

            if (args["direction"] == null || args["direction"].Type == JTokenType.Null)
            {
                return JsonConvert.SerializeObject(new { error = "direction is required" });
            }

            string direction = args["direction"].Value<string>();
            string dirErr = BillOps.ValidateDirection(direction);
            if (dirErr != null)
            {
                return JsonConvert.SerializeObject(new { error = dirErr });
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

                var bills = workTable.BillStack?.Bills;
                if (bills == null)
                {
                    return JsonConvert.SerializeObject(new { error = $"bill {billId} not found on map" });
                }

                int index = bills.IndexOf(bill);
                if (index < 0)
                {
                    return JsonConvert.SerializeObject(new { error = $"bill {billId} not found on map" });
                }

                string dirLower = direction.ToLowerInvariant();
                if (dirLower == "up")
                {
                    if (index > 0)
                    {
                        var temp = bills[index - 1];
                        bills[index - 1] = bill;
                        bills[index] = temp;
                    }
                }
                else if (dirLower == "down")
                {
                    if (index < bills.Count - 1)
                    {
                        var temp = bills[index + 1];
                        bills[index + 1] = bill;
                        bills[index] = temp;
                    }
                }
                else if (dirLower == "top")
                {
                    if (index > 0)
                    {
                        bills.RemoveAt(index);
                        bills.Insert(0, bill);
                    }
                }
                else if (dirLower == "bottom")
                {
                    if (index < bills.Count - 1)
                    {
                        bills.RemoveAt(index);
                        bills.Add(bill);
                    }
                }

                int newIndex = bills.IndexOf(bill);

                return JsonConvert.SerializeObject(new
                {
                    bill_id = billId,
                    bill_index = newIndex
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
