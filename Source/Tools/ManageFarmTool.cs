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
    /// Manages an existing Zone_Growing: change_crop, resize, toggle_sowing, force_harvest, cut_blighted, or delete.
    /// </summary>
    public class ManageFarmTool : ITool
    {
        private static readonly HashSet<string> AllowedActions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "change_crop", "resize", "toggle_sowing", "force_harvest", "cut_blighted", "delete"
        };

        public string Name => "manage_farm";

        public string Description => "Edits growing zone: crop, resize, toggle_sowing, force_harvest, cut_blighted, delete.";

        public object ParametersSchema => new
        {
            type = "object",
            properties = new
            {
                zone_id = new
                {
                    type = "integer",
                    description = "Growing zone id"
                },
                action = new
                {
                    type = "string",
                    description = "Zone farm action",
                    @enum = new[] { "change_crop", "resize", "toggle_sowing", "force_harvest", "cut_blighted", "delete" }
                },
                crop_def = new
                {
                    type = "string",
                    description = "Crop plant def"
                },
                target_cells = new
                {
                    type = "integer",
                    description = "New cell count"
                },
                allow_sow = new
                {
                    type = "boolean",
                    description = "Enable sowing"
                },
                allow_roofed = new
                {
                    type = "boolean",
                    description = "Allow under roof",
                    @default = false
                }
            },
            required = new[] { "zone_id", "action" }
        };

        public async Task<string> Execute(JObject args)
        {
            string extraErr = ToolArgs.RejectExtra(args, "zone_id", "action", "crop_def", "target_cells", "allow_sow", "allow_roofed");
            if (extraErr != null)
            {
                return JsonConvert.SerializeObject(new { error = extraErr });
            }

            if (!ToolArgs.TryGetInt(args, "zone_id", out int zoneId, out string zErr))
            {
                return JsonConvert.SerializeObject(new { error = zErr });
            }

            string rawAction = args?["action"]?.ToString();
            string action = string.IsNullOrWhiteSpace(rawAction) ? "" : rawAction.Trim().ToLowerInvariant();
            if (!AllowedActions.Contains(action))
            {
                return JsonConvert.SerializeObject(new
                {
                    error = $"unknown action '{rawAction}'; allowed: change_crop, resize, toggle_sowing, force_harvest, cut_blighted, delete"
                });
            }

            int requestedTargetCells = 0;
            if (action == "resize")
            {
                if (!ToolArgs.TryGetInt(args, "target_cells", out requestedTargetCells, out string tcErr))
                {
                    return JsonConvert.SerializeObject(new { error = tcErr });
                }
                if (requestedTargetCells < 1 || requestedTargetCells > FarmingOps.MaxPlotCells)
                {
                    return JsonConvert.SerializeObject(new
                    {
                        error = $"target_cells must be between 1 and {FarmingOps.MaxPlotCells} (got {requestedTargetCells})"
                    });
                }
            }

            string rawCropDef = args?["crop_def"]?.ToString();
            bool? requestedAllowSow = null;
            if (args != null && args["allow_sow"] != null && args["allow_sow"].Type != JTokenType.Null)
            {
                if (args["allow_sow"].Type != JTokenType.Boolean)
                {
                    return JsonConvert.SerializeObject(new { error = "allow_sow must be a boolean" });
                }
                requestedAllowSow = args["allow_sow"].Value<bool>();
            }
            bool allowRoofed = ToolArgs.GetBool(args, "allow_roofed", false);

            await MainThreadDispatcher.EnsureGameLoadedAsync().ConfigureAwait(false);
            return await MainThreadDispatcher.EnqueueAsync(() =>
            {
                var map = Find.CurrentMap;
                if (map == null)
                {
                    return JsonConvert.SerializeObject(new { error = "no map" });
                }

                var rawZone = map.zoneManager?.AllZones?.FirstOrDefault(z => z.ID == zoneId);
                if (rawZone == null)
                {
                    return JsonConvert.SerializeObject(new { error = $"zone {zoneId} not found" });
                }

                if (!(rawZone is Zone_Growing zone))
                {
                    return JsonConvert.SerializeObject(new { error = $"zone {zoneId} ('{rawZone.label}') is not a growing zone" });
                }

                switch (action)
                {
                    case "change_crop":
                        return ExecuteChangeCrop(map, zone, rawCropDef);

                    case "resize":
                        return ExecuteResize(map, zone, requestedTargetCells, allowRoofed);

                    case "toggle_sowing":
                        bool nextAllowSow = requestedAllowSow.HasValue ? requestedAllowSow.Value : !zone.allowSow;
                        zone.allowSow = nextAllowSow;
                        return JsonConvert.SerializeObject(new
                        {
                            zone_id = zone.ID,
                            action = "toggle_sowing",
                            allow_sow = zone.allowSow
                        });

                    case "force_harvest":
                        return ExecuteForceHarvest(map, zone);

                    case "cut_blighted":
                        return ExecuteCutBlighted(map, zone);

                    case "delete":
                        string label = zone.label ?? "";
                        var teardown = ZoneTeardown.DeleteZone(map, zone);
                        return JsonConvert.SerializeObject(new
                        {
                            zone_id = zoneId,
                            action = "delete",
                            deleted = true,
                            label = label,
                            cells_removed = teardown.CellsRemoved,
                            grid_cleared = teardown.GridCleared,
                            teardown_ok = teardown.Violations.Count == 0
                        });

                    default:
                        return JsonConvert.SerializeObject(new { error = $"unsupported action '{action}'" });
                }
            }).ConfigureAwait(false);
        }

        private static string ExecuteChangeCrop(Map map, Zone_Growing zone, string rawCropDef)
        {
            int maxSkill = FarmingWorldHelper.GetMaxColonyGrowSkill(map);
            string cropErr = FarmingWorldHelper.ValidateCropForMap(map, rawCropDef, maxSkill, out var cropDef);
            if (cropErr != null)
            {
                return cropErr;
            }

            double avgFert = 0.0;
            if (zone.Cells != null && zone.Cells.Count > 0)
            {
                double sum = 0.0;
                for (int i = 0; i < zone.Cells.Count; i++)
                {
                    sum += map.fertilityGrid.FertilityAt(zone.Cells[i]);
                }
                avgFert = Math.Round(sum / zone.Cells.Count, 2);
            }

            if (avgFert < cropDef.plant.fertilityMin)
            {
                return JsonConvert.SerializeObject(new
                {
                    error = $"zone avg fertility {avgFert:0.00} is below '{cropDef.defName}' minimum {cropDef.plant.fertilityMin:0.00}",
                    status = "low_fertility",
                    avg_fertility = avgFert,
                    fertility_min = cropDef.plant.fertilityMin
                });
            }

            zone.SetPlantDefToGrow(cropDef);
            var readBackDef = zone.GetPlantDefToGrow();
            string warning = FarmingOps.CropSoilWarning(cropDef.defName, avgFert, "ok");

            return JsonConvert.SerializeObject(new
            {
                zone_id = zone.ID,
                action = "change_crop",
                crop_def = readBackDef?.defName ?? cropDef.defName,
                avg_fertility = avgFert,
                warning = warning
            });
        }

        private static string ExecuteResize(Map map, Zone_Growing zone, int targetCells, bool allowRoofed)
        {
            var cropDef = zone.GetPlantDefToGrow();
            if (cropDef?.plant == null)
            {
                return JsonConvert.SerializeObject(new { error = $"zone {zone.ID} has no valid crop_def set" });
            }

            var currentCoords = zone.Cells?.Select(c => (c.x, c.z)).ToList() ?? new List<(int X, int Z)>();
            int beforeCount = currentCoords.Count;

            if (targetCells == beforeCount)
            {
                return JsonConvert.SerializeObject(new
                {
                    zone_id = zone.ID,
                    action = "resize",
                    before_cells = beforeCount,
                    actual_cells = zone.CellCount,
                    added = 0,
                    removed = 0
                });
            }

            if (targetCells > beforeCount)
            {
                int needAdd = targetCells - beforeCount;
                var sunLampCells = FarmingWorldHelper.CollectSunLampCells(map, requirePoweredNow: false);
                var toAdd = FarmingOps.PlanExpandCellsBfs(
                    currentCoords,
                    needAdd,
                    (x, z) => new IntVec3(x, 0, z).InBounds(map),
                    (x, z) => FarmingWorldHelper.IsCellEligibleForCrop(
                        map,
                        new IntVec3(x, 0, z),
                        cropDef,
                        allowRoofed,
                        sunLampCells,
                        requireFreeZone: true),
                    (x, z) => map.fertilityGrid.FertilityAt(new IntVec3(x, 0, z)));

                var plan = ZoneOps.BuildZoneCellPlan(
                    toAdd,
                    c => FarmingWorldHelper.HasZoneIncompatibleThing(map, new IntVec3(c.X, 0, c.Z)),
                    c => map.zoneManager.ZoneAt(new IntVec3(c.X, 0, c.Z)) != null);

                var addedCells = new List<IntVec3>(plan.Cells.Count);
                foreach (var c in plan.Cells)
                {
                    var cell = new IntVec3(c.X, 0, c.Z);
                    zone.AddCell(cell);
                    addedCells.Add(cell);
                }

                int cleared = FarmingWorldHelper.DesignateBlockingVegetationCut(map, addedCells, cropDef);
                return JsonConvert.SerializeObject(new
                {
                    zone_id = zone.ID,
                    action = "resize",
                    before_cells = beforeCount,
                    actual_cells = zone.CellCount,
                    added = addedCells.Count,
                    removed = 0,
                    cleared_plants_count = cleared
                });
            }
            else
            {
                var toRemove = FarmingOps.PlanShrinkCells(currentCoords, targetCells);
                int removed = 0;
                foreach (var c in toRemove)
                {
                    if (zone.CellCount <= 1) break;
                    var cell = new IntVec3(c.X, 0, c.Z);
                    if (zone.ContainsCell(cell))
                    {
                        zone.RemoveCell(cell);
                        removed++;
                    }
                }

                return JsonConvert.SerializeObject(new
                {
                    zone_id = zone.ID,
                    action = "resize",
                    before_cells = beforeCount,
                    actual_cells = zone.CellCount,
                    added = 0,
                    removed = removed
                });
            }
        }

        private static string ExecuteForceHarvest(Map map, Zone_Growing zone)
        {
            int designated = 0;
            if (zone.Cells != null && map.designationManager != null)
            {
                foreach (var c in zone.Cells)
                {
                    var things = map.thingGrid.ThingsListAt(c);
                    if (things == null) continue;
                    for (int i = 0; i < things.Count; i++)
                    {
                        if (!(things[i] is Plant plant) || !plant.Spawned || plant.def?.plant == null) continue;
                        if (!plant.def.plant.Harvestable || !plant.HarvestableNow) continue;
                        if (map.designationManager.DesignationOn(plant, DesignationDefOf.HarvestPlant) == null)
                        {
                            map.designationManager.AddDesignation(new Designation(plant, DesignationDefOf.HarvestPlant));
                            designated++;
                        }
                    }
                }
            }

            return JsonConvert.SerializeObject(new
            {
                zone_id = zone.ID,
                action = "force_harvest",
                designated_count = designated
            });
        }

        private static string ExecuteCutBlighted(Map map, Zone_Growing zone)
        {
            int designated = 0;
            if (zone.Cells != null && map.designationManager != null)
            {
                foreach (var c in zone.Cells)
                {
                    var things = map.thingGrid.ThingsListAt(c);
                    if (things == null) continue;
                    for (int i = 0; i < things.Count; i++)
                    {
                        if (!(things[i] is Plant plant) || !plant.Spawned || !plant.Blighted) continue;
                        if (map.designationManager.DesignationOn(plant, DesignationDefOf.CutPlant) == null)
                        {
                            map.designationManager.AddDesignation(new Designation(plant, DesignationDefOf.CutPlant));
                            designated++;
                        }
                    }
                }
            }

            return JsonConvert.SerializeObject(new
            {
                zone_id = zone.ID,
                action = "cut_blighted",
                designated_count = designated
            });
        }
    }
}
