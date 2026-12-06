using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RimAssistant.Agent;
using RimAssistant.Core;
using RimWorld;
using Verse;

namespace RimAssistant.Tools
{
    /// <summary>
    /// Analyzes a zone slice: ground items, blocked cells, stockpile coverage, and haul candidates.
    /// </summary>
    public class GetZoneAnalysisTool : ITool
    {
        /// <summary>
        /// Maximum number of cells processed in a single zone analysis call (4096 cells = 64x64).
        /// Justification: Zone analysis inspects all things and blueprints on every cell on the Unity main thread.
        /// With MainThreadDispatcher throttling of 10 calls per frame and a 30-second RPC timeout (which does not cancel ongoing scans),
        /// unbounded rect queries could stall the main thread. 4096 cells sits safely between DesignateAreaOps.DefaultMaxCells (1600 = 40x40)
        /// and SurveyTerrainTool's ceiling (radius 40 => 81x81 = 6561 cells), providing ample coverage for large colony zones while preventing main-thread stalls.
        /// </summary>
        public const int MaxRectCells = 4096;

        /// <summary>
        /// Character budget for the four list payloads ("items", "blocked_cells", "needs_hauling",
        /// "unhaulable") of one response. Live measurement (builds 2026-11-06/08, dev/exec_tool, compact JSON):
        /// get_zone_analysis on a whole empty colony map = 710 chars, i.e. the fixed part of the body
        /// (rect, distance_metric, cells_*, nearest_stockpile_distance, forbidden_count, *_sorted_by,
        /// rect_clamped, and the returned/total/truncated counters) is ~800 chars, while the lists are what
        /// grows: the count caps 40/20/20/10 allow ~40*113 + 20*45 + 20*80 + 10*80 ~= 7800 chars
        /// (JSON length of one record of each shape, measured on the real field sets).
        ///
        /// MaxResponsePayloadChars = 5200 stays strictly below ToolResultBudget.MaxToolResultChars (6000);
        /// EnvelopeReserveChars = 1000 covers the fixed part listed above, so the four shares below are
        /// exactly the remaining 4200 chars (1600 + 900 + 1000 + 700). Each share is far above the size of
        /// its own element (item ~113, blocked cell ~45, haul candidate ~80 chars), so every list returns a
        /// non-empty prefix and reports *_returned / *_total instead of a blind cut at 6000.
        /// </summary>
        public const int MaxResponsePayloadChars = 5200;
        private const int EnvelopeReserveChars = 1000;
        private const int ItemsPayloadChars = 1600;
        private const int BlockedCellsPayloadChars = 900;
        private const int NeedsHaulingPayloadChars = 1000;

        // Derived so the four shares can never drift above the budget by an edit: the last list takes
        // whatever the first three left of (MaxResponsePayloadChars - EnvelopeReserveChars) = 4200 chars.
        private const int UnhaulablePayloadChars =
            MaxResponsePayloadChars - EnvelopeReserveChars - ItemsPayloadChars - BlockedCellsPayloadChars - NeedsHaulingPayloadChars;

        public string Name => "get_zone_analysis";

        public string Description => "Zone slice: ground items with ids, blueprint-blocked cells, stockpile coverage, nearest stockpile distance, forbidden count and haul candidates.";

        public object ParametersSchema => new
        {
            type = "object",
            properties = new
            {
                rect = new
                {
                    type = "object",
                    description = "Zone rect; or zone_id",
                    properties = new
                    {
                        x1 = new { type = "integer" },
                        z1 = new { type = "integer" },
                        x2 = new { type = "integer" },
                        z2 = new { type = "integer" }
                    },
                    required = new[] { "x1", "z1", "x2", "z2" }
                },
                zone_id = new
                {
                    type = "integer",
                    description = "Zone ID; or rect"
                }
            }
        };

        public async Task<string> Execute(JObject args)
        {
            string extraErr = ToolArgs.RejectExtra(args, "rect", "zone_id");
            if (extraErr != null)
            {
                return JsonConvert.SerializeObject(new { error = extraErr });
            }

            bool hasRect = args?["rect"] != null && args["rect"].Type != JTokenType.Null;
            bool hasZoneId = args?["zone_id"] != null && args["zone_id"].Type != JTokenType.Null;

            if ((hasRect && hasZoneId) || (!hasRect && !hasZoneId))
            {
                return JsonConvert.SerializeObject(new { error = "exactly one selector must be specified: either rect or zone_id" });
            }

            int zoneId = 0;
            if (hasZoneId)
            {
                if (!ToolArgs.TryGetInt(args, "zone_id", out zoneId, out string zoneIdErr))
                {
                    return JsonConvert.SerializeObject(new { error = zoneIdErr });
                }
            }

            await MainThreadDispatcher.EnsureGameLoadedAsync().ConfigureAwait(false);
            return await MainThreadDispatcher.EnqueueAsync(() =>
            {
                var map = Find.CurrentMap;
                if (map == null)
                {
                    return JsonConvert.SerializeObject(new { error = "no map" });
                }

                RectRead validatedRect;
                Zone targetZone = null;

                if (hasRect)
                {
                    if (!ToolArgs.TryGetValidatedRect(args, map.Size.x, map.Size.z, MaxRectCells, RectOverLimitMode.Truncate, out validatedRect, out string rectErr))
                    {
                        return JsonConvert.SerializeObject(new { error = rectErr });
                    }
                }
                else
                {
                    if (map.zoneManager?.AllZones != null)
                    {
                        foreach (var z in map.zoneManager.AllZones)
                        {
                            if (z != null && z.ID == zoneId)
                            {
                                targetZone = z;
                                break;
                            }
                        }
                    }

                    if (targetZone == null)
                    {
                        return JsonConvert.SerializeObject(new { error = $"zone {zoneId} not found" });
                    }

                    if (targetZone.Cells == null || targetZone.Cells.Count == 0)
                    {
                        return JsonConvert.SerializeObject(new { error = $"zone {zoneId} has no cells" });
                    }

                    int rawMinX = targetZone.Cells.Min(c => c.x);
                    int rawMaxX = targetZone.Cells.Max(c => c.x);
                    int rawMinZ = targetZone.Cells.Min(c => c.z);
                    int rawMaxZ = targetZone.Cells.Max(c => c.z);

                    if (!ToolArgs.TryGetValidatedRect(rawMinX, rawMinZ, rawMaxX, rawMaxZ, map.Size.x, map.Size.z, MaxRectCells, RectOverLimitMode.Truncate, out validatedRect, out string rectErr))
                    {
                        return JsonConvert.SerializeObject(new { error = rectErr });
                    }
                }

                int minX = validatedRect.MinX;
                int minZ = validatedRect.MinZ;
                int maxX = validatedRect.MaxX;
                int maxZ = validatedRect.MaxZ;

                // Collect all stockpile cells on map
                var stockpileCells = new List<IntVec>();
                if (map.zoneManager?.AllZones != null)
                {
                    foreach (var z in map.zoneManager.AllZones)
                    {
                        if (z is Zone_Stockpile sp)
                        {
                            var cells = sp.slotGroup?.CellsList ?? sp.Cells;
                            if (cells != null)
                            {
                                foreach (var c in cells)
                                {
                                    stockpileCells.Add(new IntVec(c.x, c.z));
                                }
                            }
                        }
                    }
                }

                var items = new List<ZoneItemSnap>();
                var seenItemIds = new HashSet<int>();
                var blockedCells = new List<BlockedCellSnap>();

                for (int z = minZ; z <= maxZ; z++)
                {
                    for (int x = minX; x <= maxX; x++)
                    {
                        var cell = new IntVec3(x, 0, z);
                        if (!cell.InBounds(map))
                        {
                            continue;
                        }

                        var thingList = map.thingGrid.ThingsListAt(cell);
                        if (thingList == null)
                        {
                            continue;
                        }

                        bool hasBlueprint = false;

                        for (int i = 0; i < thingList.Count; i++)
                        {
                            var thing = thingList[i];
                            if (thing == null)
                            {
                                continue;
                            }

                            if (thing is Blueprint || thing is Frame)
                            {
                                hasBlueprint = true;
                            }

                            if (thing.Spawned && thing.def != null && thing.def.category == ThingCategory.Item)
                            {
                                if (seenItemIds.Add(thing.thingIDNumber))
                                {
                                    bool isForbidden = thing.TryGetComp<CompForbiddable>()?.Forbidden == true;
                                    bool isHaulable = thing.def.EverHaulable || thing.def.alwaysHaulable;
                                    items.Add(new ZoneItemSnap
                                    {
                                        ThingId = thing.thingIDNumber,
                                        DefName = thing.def.defName,
                                        Count = thing.stackCount,
                                        StackSize = thing.def.stackLimit,
                                        Forbidden = isForbidden,
                                        Haulable = isHaulable,
                                        X = thing.Position.x,
                                        Z = thing.Position.z
                                    });
                                }
                            }
                        }

                        if (hasBlueprint)
                        {
                            string obstacleDefName = null;
                            for (int i = 0; i < thingList.Count; i++)
                            {
                                var thing = thingList[i];
                                if (thing == null || thing is Blueprint || thing is Frame || thing.def == null)
                                {
                                    continue;
                                }

                                if (thing.def.category == ThingCategory.Item || thing.def.category == ThingCategory.Plant)
                                {
                                    obstacleDefName = thing.def.defName;
                                    break;
                                }
                            }

                            blockedCells.Add(new BlockedCellSnap
                            {
                                X = x,
                                Z = z,
                                OccupiedDefName = obstacleDefName ?? string.Empty
                            });
                        }
                    }
                }

                var analysisInput = new ZoneAnalysisInput
                {
                    X1 = minX,
                    Z1 = minZ,
                    X2 = maxX,
                    Z2 = maxZ,
                    Items = items,
                    BlockedCells = blockedCells,
                    StockpileCells = stockpileCells
                };

                var analysis = ZoneAnalysisOps.Analyze(analysisInput);

                object FormatItemWithDistance(ZoneItemSnap item)
                {
                    int dist = -1;
                    if (stockpileCells.Count > 0)
                    {
                        int minDist = int.MaxValue;
                        for (int s = 0; s < stockpileCells.Count; s++)
                        {
                            var sp = stockpileCells[s];
                            int d = CellMetricsOps.Chebyshev(item.X, item.Z, sp.X, sp.Z);
                            if (d < minDist)
                            {
                                minDist = d;
                            }
                        }
                        dist = minDist == int.MaxValue ? -1 : minDist;
                    }

                    return new
                    {
                        thing_id = item.ThingId,
                        def_name = item.DefName,
                        count = item.Count,
                        distance_to_stockpile = dist
                    };
                }

                var itemsFormatted = analysis.Items.Select(i => (object)new
                {
                    thing_id = i.ThingId,
                    def_name = i.DefName,
                    count = i.Count,
                    stack_size = i.StackSize,
                    forbidden = i.Forbidden,
                    x = i.X,
                    z = i.Z
                });
                var itemsByCount = WorldSliceFormatters.CompactList(itemsFormatted, 40);
                var itemsCompact = BudgetSlice(itemsByCount.Items, ItemsPayloadChars);

                var blockedFormatted = analysis.BlockedCells.Select(b => (object)new
                {
                    x = b.X,
                    z = b.Z,
                    occupied_by = b.OccupiedDefName ?? string.Empty
                });
                var blockedByCount = WorldSliceFormatters.CompactList(blockedFormatted, 20);
                var blockedCompact = BudgetSlice(blockedByCount.Items, BlockedCellsPayloadChars);

                var needsHaulingFormatted = analysis.NeedsHauling.Select(FormatItemWithDistance);
                var needsHaulingByCount = WorldSliceFormatters.CompactList(needsHaulingFormatted, 20);
                var needsHaulingCompact = BudgetSlice(needsHaulingByCount.Items, NeedsHaulingPayloadChars);

                var unhaulableFormatted = analysis.Unhaulable.Select(FormatItemWithDistance);
                var unhaulableByCount = WorldSliceFormatters.CompactList(unhaulableFormatted, 10);
                var unhaulableCompact = BudgetSlice(unhaulableByCount.Items, UnhaulablePayloadChars);

                var responseObj = new Dictionary<string, object>
                {
                    ["rect"] = new { x1 = minX, z1 = minZ, x2 = maxX, z2 = maxZ },
                    ["distance_metric"] = "chebyshev",
                    ["items"] = itemsCompact.Items,
                    ["items_returned"] = itemsCompact.AcceptedCount,
                    ["items_total"] = itemsByCount.TotalCount,
                    ["items_truncated"] = itemsByCount.Truncated || itemsCompact.Truncated,
                    ["items_sorted_by"] = "chebyshev_distance_to_rect_center",
                    ["blocked_cells"] = blockedCompact.Items,
                    ["blocked_cells_returned"] = blockedCompact.AcceptedCount,
                    ["blocked_cells_total"] = blockedByCount.TotalCount,
                    ["blocked_cells_truncated"] = blockedByCount.Truncated || blockedCompact.Truncated,
                    ["blocked_cells_sorted_by"] = "x_then_z",
                    ["cells_total"] = analysis.CellsTotal,
                    ["cells_covered_by_stockpile"] = analysis.CellsCoveredByStockpile,
                    ["cells_uncovered"] = analysis.CellsUncovered,
                    ["nearest_stockpile_distance"] = analysis.NearestStockpileDistance,
                    ["forbidden_count"] = analysis.ForbiddenCount,
                    ["needs_hauling"] = needsHaulingCompact.Items,
                    ["needs_hauling_returned"] = needsHaulingCompact.AcceptedCount,
                    ["needs_hauling_total"] = needsHaulingByCount.TotalCount,
                    ["needs_hauling_truncated"] = needsHaulingByCount.Truncated || needsHaulingCompact.Truncated,
                    ["needs_hauling_sorted_by"] = "chebyshev_distance_to_stockpile",
                    ["unhaulable"] = unhaulableCompact.Items,
                    ["unhaulable_returned"] = unhaulableCompact.AcceptedCount,
                    ["unhaulable_total"] = unhaulableByCount.TotalCount,
                    ["unhaulable_truncated"] = unhaulableByCount.Truncated || unhaulableCompact.Truncated,
                    ["unhaulable_sorted_by"] = "chebyshev_distance_to_stockpile",
                    ["rect_clamped"] = validatedRect.ClampedToMap || validatedRect.ClampedByCellLimit
                };

                var budgetNotes = new List<string>();
                if (itemsCompact.Truncated)
                {
                    budgetNotes.Add($"items truncated to fit {ItemsPayloadChars} chars");
                }
                if (blockedCompact.Truncated)
                {
                    budgetNotes.Add($"blocked_cells truncated to fit {BlockedCellsPayloadChars} chars");
                }
                if (needsHaulingCompact.Truncated)
                {
                    budgetNotes.Add($"needs_hauling truncated to fit {NeedsHaulingPayloadChars} chars");
                }
                if (unhaulableCompact.Truncated)
                {
                    budgetNotes.Add($"unhaulable truncated to fit {UnhaulablePayloadChars} chars");
                }
                if (budgetNotes.Count > 0)
                {
                    responseObj["note"] = string.Join("; ", budgetNotes);
                }

                if (hasZoneId && targetZone != null)
                {
                    responseObj["zone_id"] = targetZone.ID;
                    responseObj["zone_label"] = targetZone.label;
                }

                return JsonConvert.SerializeObject(responseObj);
            });
        }

        /// <summary>
        /// Applies this tool's per-list character budget to a count-capped list: whole elements only,
        /// prefix order, exact "Chars" accounting. Returns the slice whose counters feed the response.
        /// </summary>
        private static ToolPayloadBudget.Slice<object> BudgetSlice(List<object> items, int payloadChars)
        {
            return ToolPayloadBudget.SelectPrefix(
                items,
                item => JsonConvert.SerializeObject(item),
                payloadChars);
        }
    }
}
