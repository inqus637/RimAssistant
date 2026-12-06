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
    /// Tool to designate trees for cutting in a specified radius or bounding rectangle.
    /// </summary>
    public class ChopWoodTool : ITool
    {
        /// <summary>
        /// Maximum number of cells processed in a single chop_wood rect designation (1600 cells = 40x40).
        /// Justification: Matches DesignateAreaOps.DefaultMaxCells (1600 = 40x40). Tree cutting designation iterates
        /// across cells on the Unity main thread and manipulates designation managers. With MainThreadDispatcher throttling of 10 calls/frame
        /// and a 30s RPC timeout (which does not cancel background main-thread work), 1600 cells provides a safe, bounded work slice
        /// well below SurveyTerrainTool's 6561-cell ceiling (radius 40 => 81x81), avoiding main-thread frame drops.
        /// </summary>
        public const int MaxRectCells = 1600;

        public string Name => "chop_wood";

        public string Description => "Designates trees and harvestable plants for cutting in a circular or rectangular area.";

        public object ParametersSchema => new
        {
            type = "object",
            properties = new
            {
                center = new
                {
                    type = "object",
                    description = "Center {x, z}",
                    properties = new
                    {
                        x = new { type = "integer" },
                        z = new { type = "integer" }
                    },
                    required = new[] { "x", "z" }
                },
                radius = new
                {
                    type = "integer",
                    description = "Radius in cells",
                    @default = 10
                },
                rect = new
                {
                    type = "object",
                    description = "Bounding rect; overrides center/radius",
                    properties = new
                    {
                        min_x = new { type = "integer" },
                        min_z = new { type = "integer" },
                        max_x = new { type = "integer" },
                        max_z = new { type = "integer" }
                    },
                    required = new[] { "min_x", "min_z", "max_x", "max_z" }
                }
            }
        };

        public async Task<string> Execute(JObject args)
        {
            string extraErr = ToolArgs.RejectExtra(args, "center", "radius", "rect");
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

                int designated = 0;
                int skippedAlready = 0;
                int skippedProtected = 0;
                int foggedCells = 0;
                bool throttled = false;
                bool rectClamped = false;
                long cellsTotal = 0L;

                IEnumerable<IntVec3> cellsToProcess;

                if (ToolArgs.HasRectKeys(args))
                {
                    if (!ToolArgs.TryGetValidatedRect(args, map.Size.x, map.Size.z, MaxRectCells, RectOverLimitMode.Truncate, out var validatedRect, out string rectErr))
                    {
                        return JsonConvert.SerializeObject(new { error = rectErr });
                    }

                    rectClamped = validatedRect.ClampedToMap || validatedRect.ClampedByCellLimit;
                    cellsTotal = validatedRect.CellsTotal;

                    int startX = validatedRect.MinX;
                    int endX = validatedRect.MaxX;
                    int startZ = validatedRect.MinZ;
                    int endZ = validatedRect.MaxZ;

                    var cellList = new List<IntVec3>();
                    for (int x = startX; x <= endX; x++)
                    {
                        for (int z = startZ; z <= endZ; z++)
                        {
                            var cell = new IntVec3(x, 0, z);
                            if (cell.InBounds(map))
                            {
                                cellList.Add(cell);
                            }
                        }
                    }
                    cellsToProcess = cellList;
                }
                else
                {
                    int centerX = map.Center.x;
                    int centerZ = map.Center.z;

                    var centerObj = args?["center"] as JObject;
                    if (centerObj != null)
                    {
                        centerX = ToolArgs.GetInt(centerObj, "x", centerX, int.MinValue, int.MaxValue);
                        centerZ = ToolArgs.GetInt(centerObj, "z", centerZ, int.MinValue, int.MaxValue);
                    }

                    int radius = ToolArgs.GetInt(args, "radius", 10, 1, 100);

                    var centerCell = new IntVec3(centerX, 0, centerZ);
                    var radialList = GenRadial.RadialCellsAround(centerCell, radius, true)
                        .Where(c => c.InBounds(map))
                        .ToList();
                    cellsTotal = radialList.Count;
                    cellsToProcess = radialList;
                }

                foreach (var cell in cellsToProcess)
                {
                    if (!cell.InBounds(map))
                    {
                        continue;
                    }

                    if (cell.Fogged(map))
                    {
                        foggedCells++;
                        continue;
                    }

                    var plant = cell.GetPlant(map);
                    if (plant == null || plant.def.plant == null)
                    {
                        continue;
                    }

                    if (plant.TryGetComp(out CompPlantPreventCutting comp) && comp.PreventCutting)
                    {
                        skippedProtected++;
                        continue;
                    }

                    DesignationDef designationDef;
                    if (plant.def.plant.IsTree && !plant.def.plant.isStump && plant.HarvestableNow)
                    {
                        designationDef = DesignationDefOf.HarvestPlant;
                    }
                    else
                    {
                        designationDef = DesignationDefOf.CutPlant;
                    }

                    if (map.designationManager.DesignationOn(plant, designationDef) != null)
                    {
                        skippedAlready++;
                    }
                    else
                    {
                        map.designationManager.AddDesignation(new Designation(plant, designationDef));
                        designated++;

                        if (designated >= 200)
                        {
                            throttled = true;
                            break;
                        }
                    }
                }

                string reason = null;
                if (throttled)
                {
                    reason = "throttled to 200 designations max per call";
                }
                else if (designated == 0 && skippedAlready == 0)
                {
                    reason = "no eligible trees found in area";
                }

                return JsonConvert.SerializeObject(new
                {
                    designated = designated,
                    skipped_already = skippedAlready,
                    skipped_protected = skippedProtected,
                    fogged_cells = foggedCells,
                    reason = reason,
                    rect_clamped = rectClamped,
                    cells_total = cellsTotal
                });
            }).ConfigureAwait(false);
        }
    }
}
