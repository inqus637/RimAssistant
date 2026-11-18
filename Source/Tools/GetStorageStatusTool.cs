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
    /// Tool to get the capacity and contents status of stockpile storage zones.
    /// </summary>
    public class GetStorageStatusTool : ITool
    {
        public string Name => "get_storage_status";

        public string Description => "All stockpile zones: capacity, fill level and stored contents.";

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

                var allStockpiles = map.zoneManager?.AllZones?.OfType<Zone_Stockpile>()?.ToList() ?? new List<Zone_Stockpile>();
                int totalStockpiles = allStockpiles.Count;
                bool anyNoSpace = false;

                var stockpileDataList = new List<StockpileItem>();

                foreach (var zone in allStockpiles)
                {
                    if (zone == null) continue;

                    var slotGroup = zone.slotGroup;
                    int cellsTotal = zone.CellCount;
                    int cellsOccupied = slotGroup != null ? slotGroup.HeldThingsCount : 0;

                    var blockedCells = new HashSet<IntVec3>();
                    var cellsList = slotGroup?.CellsList ?? zone.Cells;
                    if (cellsList != null && map.thingGrid != null)
                    {
                        var heldThingsSet = new HashSet<Thing>(slotGroup?.HeldThings ?? Enumerable.Empty<Thing>());

                        foreach (var cell in cellsList)
                        {
                            var things = map.thingGrid.ThingsListAt(cell);
                            if (things == null) continue;

                            for (int i = 0; i < things.Count; i++)
                            {
                                var thing = things[i];
                                if (thing == null || thing.def == null) continue;
                                if (thing is Pawn) continue;
                                if (thing.def.CanOverlapZones) continue;

                                if (heldThingsSet.Contains(thing)) continue;
                                if (GetSlot(thing)?.Parent == slotGroup) continue;

                                blockedCells.Add(cell);
                                break;
                            }
                        }
                    }

                    int cellsBlocked = blockedCells.Count;
                    int cellsFree = Math.Max(0, cellsTotal - cellsOccupied - cellsBlocked);
                    bool noSpace = cellsFree == 0 && cellsOccupied > 0;

                    if (noSpace)
                    {
                        anyNoSpace = true;
                    }

                    var topCategories = (slotGroup?.HeldThings ?? Enumerable.Empty<Thing>())
                        .Where(t => t != null && t.def != null)
                        .GroupBy(t => t.def.thingCategories?.FirstOrDefault()?.defName ?? t.def.defName)
                        .Select(g => new
                        {
                            category = g.Key,
                            count = g.Sum(t => t.stackCount)
                        })
                        .OrderByDescending(x => x.count)
                        .ThenBy(x => x.category, StringComparer.Ordinal)
                        .Take(5)
                        .ToList();

                    stockpileDataList.Add(new StockpileItem
                    {
                        ZoneId = zone.ID,
                        Label = zone.label,
                        CellsTotal = cellsTotal,
                        CellsOccupied = cellsOccupied,
                        CellsBlocked = cellsBlocked,
                        CellsFree = cellsFree,
                        NoSpace = noSpace,
                        TopCategories = topCategories
                    });
                }

                var sortedStockpiles = stockpileDataList
                    .OrderByDescending(s => s.CellsOccupied)
                    .ThenBy(s => s.ZoneId)
                    .Take(12)
                    .Select(s => new
                    {
                        zone_id = s.ZoneId,
                        label = s.Label,
                        cells_total = s.CellsTotal,
                        cells_occupied = s.CellsOccupied,
                        cells_blocked = s.CellsBlocked,
                        cells_free = s.CellsFree,
                        no_space = s.NoSpace,
                        top_categories = s.TopCategories,
                        categories = s.TopCategories
                    })
                    .ToList();

                return JsonConvert.SerializeObject(new
                {
                    stockpiles = sortedStockpiles,
                    total_stockpiles = totalStockpiles,
                    any_no_space = anyNoSpace
                });
            }).ConfigureAwait(false);
        }

        private sealed class Slot
        {
            public SlotGroup Parent { get; }
            public Slot(SlotGroup parent)
            {
                Parent = parent;
            }
        }

        private static Slot GetSlot(Thing thing)
        {
            if (thing == null || !thing.Spawned || thing.Map == null || thing.def == null || !thing.def.EverStorable(false))
            {
                return null;
            }
            var group = thing.Position.GetSlotGroup(thing.Map);
            return group != null ? new Slot(group) : null;
        }

        private sealed class StockpileItem
        {
            public int ZoneId;
            public string Label;
            public int CellsTotal;
            public int CellsOccupied;
            public int CellsBlocked;
            public int CellsFree;
            public bool NoSpace;
            public object TopCategories;
        }
    }
}
