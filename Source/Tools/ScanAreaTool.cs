using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RimAssistant.Core;
using RimWorld;
using Verse;

namespace RimAssistant.Tools
{
    /// <summary>
    /// Scans a local radius and outputs an ASCII grid map representing terrain, buildings, pawns, and trees.
    /// </summary>
    public class ScanAreaTool : ITool
    {
        public string Name => "scan_area";

        public string Description => "ASCII map of an area around a point with terrain, things and obstacles marked.";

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
                    description = "Radius in cells (max 16)",
                    @default = 8
                }
            },
            required = new[] { "center" }
        };

        public async Task<string> Execute(JObject args)
        {
            string extraErr = ToolArgs.RejectExtra(args, "center", "radius");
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

                int centerX = map.Center.x;
                int centerZ = map.Center.z;

                var centerObj = args?["center"] as JObject;
                if (centerObj != null)
                {
                    centerX = ToolArgs.GetInt(centerObj, "x", centerX, int.MinValue, int.MaxValue);
                    centerZ = ToolArgs.GetInt(centerObj, "z", centerZ, int.MinValue, int.MaxValue);
                }

                int radius = ToolArgs.GetInt(args, "radius", 8, 1, 16);

                var gridRows = new List<string>(2 * radius + 1);
                var fertilities = new List<float>((2 * radius + 1) * (2 * radius + 1));

                // z down, x right
                for (int z = centerZ + radius; z >= centerZ - radius; z--)
                {
                    var sb = new StringBuilder(2 * radius + 1);
                    for (int x = centerX - radius; x <= centerX + radius; x++)
                    {
                        var cell = new IntVec3(x, 0, z);
                        if (!cell.InBounds(map))
                        {
                            sb.Append(ScanAreaOps.SymbolFor(
                                outOfBounds: true,
                                hasColonist: false,
                                hasPawn: false,
                                hasEdifice: false,
                                hasBlueprint: false,
                                hasTree: false,
                                isWater: false,
                                isImpassable: false));
                            continue;
                        }

                        fertilities.Add(cell.GetFertility(map));

                        var thingList = cell.GetThingList(map);
                        bool hasColonist = false;
                        bool hasPawn = false;
                        bool hasBlueprint = false;
                        bool hasTree = false;

                        if (thingList != null)
                        {
                            for (int i = 0; i < thingList.Count; i++)
                            {
                                var thing = thingList[i];
                                if (thing is Pawn p)
                                {
                                    if (map.mapPawns?.FreeColonists != null && map.mapPawns.FreeColonists.Contains(p))
                                    {
                                        hasColonist = true;
                                        break;
                                    }
                                    hasPawn = true;
                                }
                                else if (thing.def != null && (thing.def.IsBlueprint || thing.def.IsFrame))
                                {
                                    hasBlueprint = true;
                                }
                                else if (thing is Plant plant && plant.def?.plant != null)
                                {
                                    if (plant.def.plant.IsTree || plant.def.altitudeLayer.AltitudeFor() > 0.5f || (int)plant.def.altitudeLayer > (int)AltitudeLayer.LowPlant)
                                    {
                                        hasTree = true;
                                    }
                                }
                            }
                        }

                        var edifice = cell.GetEdifice(map);
                        var terrain = cell.GetTerrain(map);
                        bool isWater = terrain != null && (terrain.IsWater || terrain.defName.Contains("Water") || terrain.defName.Contains("Marsh"));
                        bool isImpassable = !cell.Walkable(map);

                        char ch = ScanAreaOps.SymbolFor(
                            outOfBounds: false,
                            hasColonist: hasColonist,
                            hasPawn: hasPawn,
                            hasEdifice: edifice != null,
                            hasBlueprint: hasBlueprint,
                            hasTree: hasTree,
                            isWater: isWater,
                            isImpassable: isImpassable);

                        sb.Append(ch);
                    }

                    gridRows.Add(sb.ToString());
                }

                var fertStats = FertilityOps.ComputeStats(fertilities);

                return JsonConvert.SerializeObject(new
                {
                    grid = gridRows,
                    legend = ScanAreaOps.Legend(),
                    center = new { x = centerX, z = centerZ },
                    radius = radius,
                    fertility = fertStats == null ? null : (object)new
                    {
                        min = fertStats.Value.Min,
                        avg = fertStats.Value.Avg,
                        max = fertStats.Value.Max,
                        share_at_least_0p5 = fertStats.Value.ShareAtLeast05,
                        cells = fertStats.Value.Count
                    }
                });
            }).ConfigureAwait(false);
        }
    }
}
