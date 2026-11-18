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
    /// Tool to create a stockpile storage zone in a rectangular area.
    /// </summary>
    public class CreateStockpileTool : ITool
    {
        /// <summary>
        /// Area ceiling for creating a stockpile zone (16000 cells ≈ 1/4 of a 250×250 map).
        /// Rationale: the ceiling is a policy of this specific tool, so it lives in the tool, not in ToolArgs;
        /// 16000 cells ≈ 1/4 of a 250×250 map, enough for any reasonable stockpile/farm zone,
        /// and a single LLM call can no longer cause two passes over 62,500 cells on the main thread.
        /// When the limit is exceeded the tool honestly rejects the request (RectOverLimitMode.Reject) instead of silently clipping the zone.
        /// </summary>
        public const int MaxZoneRectCells = 16000;

        public string Name => "create_stockpile";

        public string Description => "Creates a stockpile storage zone in a rect with optional priority; returns zone_id. Rect is capped at 16000 cells; larger requests are rejected.";

        public object ParametersSchema => new
        {
            type = "object",
            properties = new
            {
                point_a = new
                {
                    type = "object",
                    description = "Corner {x, z}; max 16000 cells",
                    properties = new
                    {
                        x = new { type = "integer" },
                        z = new { type = "integer" }
                    },
                    required = new[] { "x", "z" }
                },
                point_b = new
                {
                    type = "object",
                    description = "Other corner; max 16000 cells",
                    properties = new
                    {
                        x = new { type = "integer" },
                        z = new { type = "integer" }
                    },
                    required = new[] { "x", "z" }
                },
                priority = new
                {
                    type = "integer",
                    description = "Storage priority (-1..2)",
                    @default = 2
                }
            },
            required = new[] { "point_a", "point_b" }
        };

        public async Task<string> Execute(JObject args)
        {
            string extraErr = ToolArgs.RejectExtra(args, "point_a", "point_b", "priority");
            if (extraErr != null)
            {
                return JsonConvert.SerializeObject(new { error = extraErr });
            }

            if (args == null || !(args["point_a"] is JObject pA) || !(args["point_b"] is JObject pB))
            {
                return JsonConvert.SerializeObject(new { error = "point_a and point_b objects are required" });
            }

            if (!ToolArgs.TryGetInt(pA, "x", out int ax, out string axErr))
            {
                return JsonConvert.SerializeObject(new { error = axErr });
            }

            if (!ToolArgs.TryGetInt(pA, "z", out int az, out string azErr))
            {
                return JsonConvert.SerializeObject(new { error = azErr });
            }

            if (!ToolArgs.TryGetInt(pB, "x", out int bx, out string bxErr))
            {
                return JsonConvert.SerializeObject(new { error = bxErr });
            }

            if (!ToolArgs.TryGetInt(pB, "z", out int bz, out string bzErr))
            {
                return JsonConvert.SerializeObject(new { error = bzErr });
            }

            int priority = 2;
            if (args["priority"] != null)
            {
                priority = ToolArgs.GetInt(args, "priority", 2, -1, 2);
            }

            int minX = Math.Min(ax, bx);
            int maxX = Math.Max(ax, bx);
            int minZ = Math.Min(az, bz);
            int maxZ = Math.Max(az, bz);

            await MainThreadDispatcher.EnsureGameLoadedAsync().ConfigureAwait(false);
            return await MainThreadDispatcher.EnqueueAsync(() =>
            {
                var map = Find.CurrentMap;
                if (map == null)
                {
                    return JsonConvert.SerializeObject(new { error = "no map" });
                }

                if (!ToolArgs.TryGetValidatedRect(minX, minZ, maxX, maxZ, map.Size.x, map.Size.z, MaxZoneRectCells, RectOverLimitMode.Reject, out var validatedRect, out string rectError))
                {
                    return JsonConvert.SerializeObject(new { error = rectError });
                }

                minX = validatedRect.MinX;
                minZ = validatedRect.MinZ;
                maxX = validatedRect.MaxX;
                maxZ = validatedRect.MaxZ;
                bool rectClamped = validatedRect.ClampedToMap || validatedRect.ClampedByCellLimit;
                long cellsTotal = validatedRect.CellsTotal;

                var zoneSamples = new List<ZoneConflictOps.ZoneSample>();
                if (map.zoneManager?.AllZones != null)
                {
                    foreach (var zone in map.zoneManager.AllZones)
                    {
                        if (zone == null) continue;
                        var cells = new List<(int X, int Z)>(zone.CellCount);
                        if (zone.Cells != null)
                        {
                            foreach (var c in zone.Cells)
                            {
                                cells.Add((c.x, c.z));
                            }
                        }
                        zoneSamples.Add(new ZoneConflictOps.ZoneSample
                        {
                            ZoneType = zone is Zone_Growing ? "Zone_Growing" : zone.GetType().Name,
                            Label = zone.label,
                            Cells = cells
                        });
                    }
                }

                var conflicts = ZoneConflictOps.CollectZoneConflicts(minX, minZ, maxX, maxZ, zoneSamples);
                var growingConflict = conflicts.FirstOrDefault(c => c.ZoneType == "Zone_Growing");
                if (growingConflict != null)
                {
                    var shift = ZoneConflictOps.SuggestShift(minX, minZ, maxX, maxZ, zoneSamples);
                    object nearestShift = shift.HasValue ? new { dx = shift.Value.dx, dz = shift.Value.dz } : null;
                    return JsonConvert.SerializeObject(new
                    {
                        error = $"the stockpile overlaps the farm \"{growingConflict.ZoneLabel}\" by {growingConflict.CellsOverlap} cells",
                        nearest_shift = nearestShift
                    });
                }

                var rectCells = new List<(int X, int Z)>();
                for (int x = minX; x <= maxX; x++)
                {
                    for (int z = minZ; z <= maxZ; z++)
                    {
                        rectCells.Add((x, z));
                    }
                }

                Func<(int X, int Z), bool> ownedByOtherZoneAt = c =>
                {
                    var cell = new IntVec3(c.X, 0, c.Z);
                    return map.zoneManager != null && map.zoneManager.ZoneAt(cell) != null;
                };

                Func<(int X, int Z), bool> zoneIncompatibleAt = c =>
                {
                    var cell = new IntVec3(c.X, 0, c.Z);
                    var things = map.thingGrid.ThingsListAt(cell);
                    if (things != null)
                    {
                        for (int i = 0; i < things.Count; i++)
                        {
                            var thing = things[i];
                            if (thing?.def != null && !thing.def.CanOverlapZones)
                            {
                                return true;
                            }
                        }
                    }
                    return false;
                };

                var plan = ZoneOps.BuildZoneCellPlan(rectCells, zoneIncompatibleAt, ownedByOtherZoneAt);

                if (plan.Cells.Count == 0)
                {
                    if (plan.EmptyReason == "in_other_zone")
                    {
                        return JsonConvert.SerializeObject(new { error = "all requested cells already belong to other zones; zone not created (zone_overlap)" });
                    }
                    if (plan.EmptyReason == "empty_rect")
                    {
                        return JsonConvert.SerializeObject(new { error = "no cells in rectangle" });
                    }
                    return JsonConvert.SerializeObject(new { error = "no compatible cells in rectangle (all cells covered by rocks/buildings)" });
                }

                var stockpile = new Zone_Stockpile(StorageSettingsPreset.DefaultStockpile, map.zoneManager);
                int count = map.zoneManager.AllZones.OfType<Zone_Stockpile>().Count() + 1;
                stockpile.label = $"Stockpile {count}";
                if (args["priority"] != null)
                {
                    stockpile.settings.Priority = (StoragePriority)priority;
                }

                map.zoneManager.RegisterZone(stockpile);

                foreach (var c in plan.Cells)
                {
                    stockpile.AddCell(new IntVec3(c.X, 0, c.Z));
                }

                if (stockpile.CellCount == 0)
                {
                    ZoneTeardown.DeleteZone(map, stockpile);
                    return JsonConvert.SerializeObject(new { error = "no compatible cells in rectangle (all cells covered by rocks/buildings)" });
                }

                stockpile.slotGroup.RemoveHaulDesignationOnStoredThings();

                var zoneWarnings = conflicts.Select(c => new
                {
                    zone_label = c.ZoneLabel,
                    zone_type = c.ZoneType,
                    cells_overlap = c.CellsOverlap
                }).ToList();

                return JsonConvert.SerializeObject(new
                {
                    zone_id = stockpile.ID,
                    label = stockpile.label,
                    area = stockpile.CellCount,
                    priority = (int)stockpile.settings.Priority,
                    skipped_incompatible = plan.SkippedIncompatible,
                    skipped_in_other_zone = plan.SkippedInOtherZone,
                    zone_warnings = zoneWarnings,
                    rect_clamped = rectClamped,
                    cells_total = cellsTotal
                });
            }).ConfigureAwait(false);
        }
    }
}
