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
    /// Tool scanning a region (circular radius or rectangle) for mineable ore veins.
    /// </summary>
    public class ScanOreTool : ITool
    {
        /// <summary>
        /// Maximum number of cells scanned for mineable ore veins in rect mode (4096 cells = 64x64).
        /// Justification: Scans iterate cell-by-cell on the Unity main thread querying thingGrid. With MainThreadDispatcher
        /// throttling (10 calls/frame) and a 30s RPC timeout that does not abort scans once enqueued, an unbounded rect
        /// would freeze the game loop. 4096 cells offers generous ore survey coverage between DesignateAreaOps.DefaultMaxCells (1600 = 40x40)
        /// and SurveyTerrainTool's maximum window (radius 40 => 81x81 = 6561 cells).
        /// </summary>
        public const int MaxRectCells = 4096;

        public string Name => "scan_ore";

        public string Description => "Counts mineable ore cells per ore type near a point, with vein centroids for mining plans.";

        public object ParametersSchema => new
        {
            type = "object",
            properties = new
            {
                point = new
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
                    description = "Radius in cells (max 80)",
                    @default = 20
                },
                rect = new
                {
                    type = "object",
                    description = "Bounding rect",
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
            string extraErr = ToolArgs.RejectExtra(args, "point", "radius", "rect");
            if (extraErr != null)
            {
                return JsonConvert.SerializeObject(new { error = extraErr });
            }

            bool hasRect = ToolArgs.HasRectKeys(args);
            bool hasPoint = false;
            int pointX = 0;
            int pointZ = 0;

            JToken pointToken = args?["point"];
            if (pointToken != null && pointToken.Type != JTokenType.Null && pointToken.Type != JTokenType.Undefined)
            {
                if (pointToken is JObject pObj)
                {
                    if (!ToolArgs.TryGetInt(pObj, "x", out pointX, out string xErr))
                    {
                        return JsonConvert.SerializeObject(new { error = xErr });
                    }

                    if (!ToolArgs.TryGetInt(pObj, "z", out pointZ, out string zErr))
                    {
                        return JsonConvert.SerializeObject(new { error = zErr });
                    }

                    hasPoint = true;
                }
                else
                {
                    return JsonConvert.SerializeObject(new { error = "point must be an object" });
                }
            }

            if (!hasRect && !hasPoint)
            {
                return JsonConvert.SerializeObject(new { error = "provide point with radius or rect" });
            }

            await MainThreadDispatcher.EnsureGameLoadedAsync().ConfigureAwait(false);
            return await MainThreadDispatcher.EnqueueAsync(() =>
            {
                var map = Find.CurrentMap;
                if (map == null)
                {
                    return JsonConvert.SerializeObject(new { error = "no map" });
                }

                object areaObj;
                IEnumerable<IntVec3> cells;
                bool rectClamped = false;
                long cellsTotal = 0L;

                if (hasRect)
                {
                    if (!ToolArgs.TryGetValidatedRect(args, map.Size.x, map.Size.z, MaxRectCells, RectOverLimitMode.Truncate, out var validatedRect, out string rectErr))
                    {
                        return JsonConvert.SerializeObject(new { error = rectErr });
                    }

                    rectClamped = validatedRect.ClampedToMap || validatedRect.ClampedByCellLimit;
                    cellsTotal = validatedRect.CellsTotal;

                    int startX = validatedRect.MinX;
                    int startZ = validatedRect.MinZ;
                    int endX = validatedRect.MaxX;
                    int endZ = validatedRect.MaxZ;

                    areaObj = new
                    {
                        mode = "rect",
                        rect = new { min_x = startX, min_z = startZ, max_x = endX, max_z = endZ },
                        min_x = startX,
                        min_z = startZ,
                        max_x = endX,
                        max_z = endZ
                    };

                    cells = CellRect.FromLimits(startX, startZ, endX, endZ);
                }
                else
                {
                    int radius = ToolArgs.GetInt(args, "radius", 20, 1, 80);

                    areaObj = new
                    {
                        mode = "radius",
                        point = new { x = pointX, z = pointZ },
                        radius = radius
                    };

                    cells = GenRadial.RadialCellsAround(new IntVec3(pointX, 0, pointZ), radius, true);
                }

                int scannedCells = 0;
                int rockCells = 0;
                var oreStats = new Dictionary<string, (int cells, long sumX, long sumZ)>(StringComparer.Ordinal);

                foreach (var c in cells)
                {
                    if (!c.InBounds(map))
                    {
                        continue;
                    }

                    scannedCells++;

                    var things = map.thingGrid.ThingsListAt(c);
                    if (things != null)
                    {
                        for (int i = 0; i < things.Count; i++)
                        {
                            var thing = things[i];
                            if (thing?.def == null) continue;

                            bool isOre = MineableRockOps.IsMineableOre(
                                thing.def.mineable,
                                thing.def.category == ThingCategory.Building,
                                thing.def.building?.isResourceRock == true,
                                thing.def.defName);

                            if (isOre)
                            {
                                string defName = thing.def.defName;
                                if (oreStats.TryGetValue(defName, out var entry))
                                {
                                    oreStats[defName] = (entry.cells + 1, entry.sumX + c.x, entry.sumZ + c.z);
                                }
                                else
                                {
                                    oreStats[defName] = (1, c.x, c.z);
                                }
                                break;
                            }
                            else if (thing.def.mineable && (thing.def.IsNonResourceNaturalRock || thing.def.building?.isNaturalRock == true))
                            {
                                rockCells++;
                                break;
                            }
                        }
                    }
                }

                var ores = oreStats
                    .OrderByDescending(kv => kv.Value.cells)
                    .Select(kv => (object)new
                    {
                        @def = kv.Key,
                        cells = kv.Value.cells,
                        centroid = new
                        {
                            x = (int)Math.Round((double)kv.Value.sumX / kv.Value.cells),
                            z = (int)Math.Round((double)kv.Value.sumZ / kv.Value.cells)
                        }
                    })
                    .ToList();

                if (!hasRect)
                {
                    cellsTotal = scannedCells;
                }

                return JsonConvert.SerializeObject(new
                {
                    area = areaObj,
                    scanned_cells = scannedCells,
                    rock_cells = rockCells,
                    ores = ores,
                    rect_clamped = rectClamped,
                    cells_total = cellsTotal
                });
            }).ConfigureAwait(false);
        }
    }
}
