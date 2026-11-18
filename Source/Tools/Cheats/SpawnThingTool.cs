using System;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RimAssistant.Core;
using RimWorld;
using Verse;

namespace RimAssistant.Tools.Cheats
{
    /// <summary>
    /// Cheat tool to spawn items or resources at coordinates.
    /// </summary>
    public class SpawnThingTool : ITool
    {
        public string Name => "spawn_thing";

        public string Description => "Spawns an item stack of a def at a cell.";

        public object ParametersSchema => new
        {
            type = "object",
            properties = new
            {
                def = new
                {
                    type = "string",
                    description = "Item ThingDef defName"
                },
                count = new
                {
                    type = "integer",
                    description = "Item count (default 1)"
                },
                point = new
                {
                    type = "object",
                    description = "Target cell {x, z}",
                    properties = new
                    {
                        x = new { type = "integer" },
                        z = new { type = "integer" }
                    },
                    required = new[] { "x", "z" }
                },
                stuff = new
                {
                    type = "string",
                    description = "Stuff defName (items from stuff)"
                }
            },
            required = new[] { "def", "point" }
        };

        public async Task<string> Execute(JObject args)
        {
            string extraErr = ToolArgs.RejectExtra(args, "def", "count", "point", "stuff");
            if (extraErr != null)
            {
                return JsonConvert.SerializeObject(new { error = extraErr });
            }

            if (args == null || args["def"] == null || args["def"].Type == JTokenType.Null)
            {
                return JsonConvert.SerializeObject(new { error = "def is required" });
            }

            string defName = args["def"].ToString();
            if (string.IsNullOrWhiteSpace(defName))
            {
                return JsonConvert.SerializeObject(new { error = "def cannot be empty" });
            }

            int count = 1;
            if (args["count"] != null && args["count"].Type != JTokenType.Null)
            {
                if (int.TryParse(args["count"].ToString(), out int parsedCount))
                {
                    count = Math.Max(1, Math.Min(1000, parsedCount));
                }
            }

            if (args["point"] == null || !(args["point"] is JObject pointObj))
            {
                return JsonConvert.SerializeObject(new { error = "point is required" });
            }

            if (!ToolArgs.TryGetInt(pointObj, "x", out int targetX, out string xErr))
            {
                return JsonConvert.SerializeObject(new { error = xErr });
            }

            if (!ToolArgs.TryGetInt(pointObj, "z", out int targetZ, out string zErr))
            {
                return JsonConvert.SerializeObject(new { error = zErr });
            }

            string stuffParam = args["stuff"]?.ToString();

            await MainThreadDispatcher.EnsureGameLoadedAsync().ConfigureAwait(false);
            return await MainThreadDispatcher.EnqueueAsync(() =>
            {
                Map map = Find.CurrentMap;
                if (map == null)
                {
                    return JsonConvert.SerializeObject(new { error = "no map" });
                }

                ThingDef def = DefDatabase<ThingDef>.GetNamedSilentFail(defName);
                if (def == null)
                {
                    return JsonConvert.SerializeObject(new { error = $"unknown def '{defName}'" });
                }

                ThingDef stuff = null;
                if (!string.IsNullOrEmpty(stuffParam))
                {
                    stuff = DefDatabase<ThingDef>.GetNamedSilentFail(stuffParam);
                }
                if (stuff == null && def.MadeFromStuff)
                {
                    stuff = GenStuff.DefaultStuffFor(def);
                }

                IntVec3 targetCell = new IntVec3(targetX, 0, targetZ);
                IntVec3 placementCell = targetCell;

                if (IsItemOrResource(def))
                {
                    if (!IsCellFreeForItem(targetCell, map))
                    {
                        bool found = false;
                        for (int r = 1; r <= 5; r++)
                        {
                            foreach (var cell in GenRadial.RadialCellsAround(targetCell, r, true))
                            {
                                if (IsCellFreeForItem(cell, map))
                                {
                                    placementCell = cell;
                                    found = true;
                                    break;
                                }
                            }
                            if (found)
                            {
                                break;
                            }
                        }

                        if (!found)
                        {
                            return JsonConvert.SerializeObject(new { error = "no free cell found within radius 5" });
                        }
                    }
                }
                else
                {
                    if (!targetCell.InBounds(map))
                    {
                        return JsonConvert.SerializeObject(new { error = "cell out of bounds" });
                    }
                }

                Thing thing = ThingMaker.MakeThing(def, stuff);
                int stack = Math.Min(count, Math.Max(1, def.stackLimit));
                thing.stackCount = stack;
                GenSpawn.Spawn(thing, placementCell, map, WipeMode.Vanish);
                thing.SetForbidden(false, warnOnFail: false);

                return JsonConvert.SerializeObject(new
                {
                    def = def.defName,
                    count = count,
                    spawned = thing.stackCount,
                    x = placementCell.x,
                    z = placementCell.z,
                    forbidden = false
                });
            }).ConfigureAwait(false);
        }

        private static bool IsItemOrResource(ThingDef def)
        {
            if (def == null) return false;
            if (def.category == ThingCategory.Item) return true;
            if (def.thingCategories != null)
            {
                foreach (var cat in def.thingCategories)
                {
                    if (cat == null) continue;
                    if (CategoryMatchesItemOrResource(cat)) return true;
                    if (cat.Parents != null)
                    {
                        foreach (var parent in cat.Parents)
                        {
                            if (CategoryMatchesItemOrResource(parent)) return true;
                        }
                    }
                }
            }
            return false;
        }

        private static bool CategoryMatchesItemOrResource(ThingCategoryDef cat)
        {
            if (cat == null) return false;
            string name = cat.defName ?? "";
            string label = cat.label ?? "";
            return name.IndexOf("Item", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   name.IndexOf("Resource", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   label.IndexOf("Item", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   label.IndexOf("Resource", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool IsCellFreeForItem(IntVec3 c, Map map)
        {
            if (!c.InBounds(map)) return false;
            if (c.Impassable(map)) return false;
            if (c.GetFirstItem(map) != null) return false;
            if (c.GetFirstBuilding(map) != null) return false;
            if (c.GetEdifice(map) != null) return false;
            return true;
        }
    }
}
