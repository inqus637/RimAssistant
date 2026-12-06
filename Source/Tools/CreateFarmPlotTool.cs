using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RimAssistant.Core;
using RimWorld;
using Verse;

namespace RimAssistant.Tools
{
    /// <summary>
    /// Creates a soil-contour growing zone via 4-connected BFS from (seed_x, seed_z),
    /// validating sow skill, research unlock, terrain fertility, roof rules, and zone overlaps.
    /// </summary>
    public class CreateFarmPlotTool : ITool
    {
        public string Name => "create_farm_plot";

        public string Description => "BFS soil-contour growing zone from seed; cuts blocking plants.";

        public object ParametersSchema => new
        {
            type = "object",
            properties = new
            {
                seed_x = new
                {
                    type = "integer",
                    description = "Patch seed X"
                },
                seed_z = new
                {
                    type = "integer",
                    description = "Patch seed Z"
                },
                crop_def = new
                {
                    type = "string",
                    description = "Plant defName"
                },
                target_cells = new
                {
                    type = "integer",
                    description = "Desired cells"
                },
                allow_roofed = new
                {
                    type = "boolean",
                    description = "Allow under roof",
                    @default = false
                }
            },
            required = new[] { "seed_x", "seed_z", "crop_def", "target_cells" }
        };

        public async Task<string> Execute(JObject args)
        {
            string extraErr = ToolArgs.RejectExtra(args, "seed_x", "seed_z", "crop_def", "target_cells", "allow_roofed");
            if (extraErr != null)
            {
                return JsonConvert.SerializeObject(new { error = extraErr });
            }

            if (!ToolArgs.TryGetInt(args, "seed_x", out int seedX, out string sxErr))
            {
                return JsonConvert.SerializeObject(new { error = sxErr });
            }
            if (!ToolArgs.TryGetInt(args, "seed_z", out int seedZ, out string szErr))
            {
                return JsonConvert.SerializeObject(new { error = szErr });
            }
            if (!ToolArgs.TryGetInt(args, "target_cells", out int targetCells, out string tcErr))
            {
                return JsonConvert.SerializeObject(new { error = tcErr });
            }

            if (targetCells < 1 || targetCells > FarmingOps.MaxPlotCells)
            {
                return JsonConvert.SerializeObject(new
                {
                    error = $"target_cells must be between 1 and {FarmingOps.MaxPlotCells} (got {targetCells})"
                });
            }

            string rawCropDef = args?["crop_def"]?.ToString();
            bool allowRoofed = ToolArgs.GetBool(args, "allow_roofed", false);

            await MainThreadDispatcher.EnsureGameLoadedAsync().ConfigureAwait(false);
            return await MainThreadDispatcher.EnqueueAsync(() =>
            {
                var map = Find.CurrentMap;
                if (map == null)
                {
                    return JsonConvert.SerializeObject(new { error = "no map" });
                }

                int maxSkill = FarmingWorldHelper.GetMaxColonyGrowSkill(map);
                string cropErr = FarmingWorldHelper.ValidateCropForMap(map, rawCropDef, maxSkill, out var cropDef);
                if (cropErr != null)
                {
                    return cropErr;
                }

                var seedCell = new IntVec3(seedX, 0, seedZ);
                if (!seedCell.InBounds(map))
                {
                    return JsonConvert.SerializeObject(new
                    {
                        error = $"seed ({seedX}, {seedZ}) is outside map bounds (0..{map.Size.x - 1}, 0..{map.Size.z - 1})",
                        status = "no_valid_soil_at_seed"
                    });
                }

                var sunLampCells = FarmingWorldHelper.CollectSunLampCells(map, requirePoweredNow: false);

                var bfsCells = FarmingOps.SelectPlotCellsBfs(
                    seedX,
                    seedZ,
                    targetCells,
                    (x, z) => new IntVec3(x, 0, z).InBounds(map),
                    (x, z) => FarmingWorldHelper.IsCellEligibleForCrop(
                        map,
                        new IntVec3(x, 0, z),
                        cropDef,
                        allowRoofed,
                        sunLampCells,
                        requireFreeZone: true),
                    (x, z) => map.fertilityGrid.FertilityAt(new IntVec3(x, 0, z)));

                // Always validate candidate cells through ZoneOps.BuildZoneCellPlan to preserve zone boundary/overlap invariants.
                var plan = ZoneOps.BuildZoneCellPlan(
                    bfsCells,
                    c => FarmingWorldHelper.HasZoneIncompatibleThing(map, new IntVec3(c.X, 0, c.Z)),
                    c => map.zoneManager.ZoneAt(new IntVec3(c.X, 0, c.Z)) != null);

                if (plan.Cells.Count == 0)
                {
                    if (plan.EmptyReason == "in_other_zone" || map.zoneManager.ZoneAt(seedCell) != null)
                    {
                        return JsonConvert.SerializeObject(new
                        {
                            error = $"no free cells at seed ({seedX}, {seedZ}); occupied by another zone",
                            status = "zone_overlap",
                            skipped_in_other_zone = plan.SkippedInOtherZone,
                            skipped_incompatible = plan.SkippedIncompatible
                        });
                    }

                    return JsonConvert.SerializeObject(new
                    {
                        error = $"no valid soil for '{cropDef.defName}' at seed ({seedX}, {seedZ})",
                        status = "no_valid_soil_at_seed",
                        skipped_in_other_zone = plan.SkippedInOtherZone,
                        skipped_incompatible = plan.SkippedIncompatible
                    });
                }

                var zone = new Zone_Growing(map.zoneManager);
                map.zoneManager.RegisterZone(zone);

                var addedCells = new List<IntVec3>(plan.Cells.Count);
                double fertSum = 0.0;
                foreach (var c in plan.Cells)
                {
                    var cell = new IntVec3(c.X, 0, c.Z);
                    zone.AddCell(cell);
                    addedCells.Add(cell);
                    fertSum += map.fertilityGrid.FertilityAt(cell);
                }

                zone.SetPlantDefToGrow(cropDef);
                var readBackDef = zone.GetPlantDefToGrow();

                int clearedPlantsCount = FarmingWorldHelper.DesignateBlockingVegetationCut(map, addedCells, cropDef);
                double avgFert = Math.Round(fertSum / addedCells.Count, 2);

                string warning = FarmingOps.CropSoilWarning(cropDef.defName, avgFert, blocker: "ok");
                if (addedCells.Count < targetCells)
                {
                    string shortNote = $"patch_ended: created {addedCells.Count} of requested {targetCells} contiguous valid cells.";
                    warning = warning != null ? warning + " " + shortNote : shortNote;
                }

                return JsonConvert.SerializeObject(new
                {
                    zone_id = zone.ID,
                    label = zone.label ?? "",
                    crop_def = readBackDef?.defName ?? cropDef.defName,
                    actual_cells = addedCells.Count,
                    avg_fertility = avgFert,
                    cleared_plants_count = clearedPlantsCount,
                    skipped_in_other_zone = plan.SkippedInOtherZone,
                    skipped_incompatible = plan.SkippedIncompatible,
                    warning = warning
                });
            }).ConfigureAwait(false);
        }
    }
}
