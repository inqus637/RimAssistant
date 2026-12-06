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
    /// Tool to set or clear the forbidden flag on items by area or thing IDs.
    /// </summary>
    public class SetForbiddenTool : ITool
    {
        public string Name => "set_forbidden";

        public string Description => "Sets or clears the forbidden flag on items in an area or by ids; forbidden items are not hauled.";

        public object ParametersSchema => new
        {
            type = "object",
            properties = new
            {
                rect = new
                {
                    type = "object",
                    description = "Bounding rect; or thing_ids",
                    properties = new
                    {
                        x1 = new { type = "integer" },
                        z1 = new { type = "integer" },
                        x2 = new { type = "integer" },
                        z2 = new { type = "integer" }
                    },
                    required = new[] { "x1", "z1", "x2", "z2" }
                },
                thing_ids = new
                {
                    type = "array",
                    description = "thingIDNumbers; or rect",
                    items = new { type = "integer" }
                },
                forbidden = new
                {
                    type = "boolean",
                    description = "Forbid if true"
                }
            },
            required = new[] { "forbidden" }
        };

        public async Task<string> Execute(JObject args)
        {
            string extraErr = ToolArgs.RejectExtra(args, "rect", "thing_ids", "forbidden", "x1", "z1", "x2", "z2");
            if (extraErr != null)
            {
                return JsonConvert.SerializeObject(new { error = extraErr });
            }

            if (args?["forbidden"] == null || args["forbidden"].Type != JTokenType.Boolean)
            {
                return JsonConvert.SerializeObject(new { error = "forbidden boolean property is required" });
            }
            bool forbidden = args["forbidden"].Value<bool>();

            bool hasRect = args["rect"] != null || (args["x1"] != null && args["z1"] != null && args["x2"] != null && args["z2"] != null);
            bool hasThingIds = args["thing_ids"] != null;

            if ((hasRect && hasThingIds) || (!hasRect && !hasThingIds))
            {
                return JsonConvert.SerializeObject(new { error = "exactly one selector must be specified: either rect or thing_ids" });
            }

            int minX = 0, minZ = 0, maxX = 0, maxZ = 0;
            List<int> thingIds = null;

            if (hasRect)
            {
                string rectErr = DesignateAreaOps.ValidateRectArgs(args, out minX, out minZ, out maxX, out maxZ);
                if (rectErr != null)
                {
                    return JsonConvert.SerializeObject(new { error = rectErr });
                }
            }
            else
            {
                if (!(args["thing_ids"] is JArray arr))
                {
                    return JsonConvert.SerializeObject(new { error = "thing_ids must be an array of integers" });
                }

                thingIds = new List<int>(arr.Count);
                for (int i = 0; i < arr.Count; i++)
                {
                    if (!ToolArgs.TryGetInt(arr[i], $"thing_ids[{i}]", out int id, out string err))
                    {
                        return JsonConvert.SerializeObject(new { error = err });
                    }
                    thingIds.Add(id);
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

                int count = 0;
                int skippedAlready = 0;
                int skippedNoTarget = 0;

                if (hasThingIds)
                {
                    var allThings = map.listerThings.AllThings;
                    var thingById = new Dictionary<int, Thing>();
                    if (allThings != null)
                    {
                        for (int i = 0; i < allThings.Count; i++)
                        {
                            var t = allThings[i];
                            if (t != null)
                            {
                                thingById[t.thingIDNumber] = t;
                            }
                        }
                    }

                    foreach (int id in thingIds)
                    {
                        if (!thingById.TryGetValue(id, out Thing t) || t == null || t.def == null || t.def.category != ThingCategory.Item)
                        {
                            skippedNoTarget++;
                            continue;
                        }

                        var comp = t.TryGetComp<CompForbiddable>();
                        if (comp == null)
                        {
                            skippedNoTarget++;
                            continue;
                        }

                        if (comp.Forbidden == forbidden)
                        {
                            skippedAlready++;
                        }
                        else
                        {
                            t.SetForbidden(forbidden, warnOnFail: false);
                            count++;
                        }
                    }
                }
                else
                {
                    var seenItems = new HashSet<Thing>();
                    for (int z = minZ; z <= maxZ; z++)
                    {
                        for (int x = minX; x <= maxX; x++)
                        {
                            var cell = new IntVec3(x, 0, z);
                            if (!cell.InBounds(map))
                            {
                                continue;
                            }

                            var thingList = cell.GetThingList(map);
                            if (thingList == null)
                            {
                                continue;
                            }

                            for (int i = 0; i < thingList.Count; i++)
                            {
                                var t = thingList[i];
                                if (t != null && t.def != null && t.def.category == ThingCategory.Item)
                                {
                                    if (seenItems.Contains(t))
                                    {
                                        continue;
                                    }
                                    seenItems.Add(t);

                                    var comp = t.TryGetComp<CompForbiddable>();
                                    if (comp == null)
                                    {
                                        skippedNoTarget++;
                                    }
                                    else if (comp.Forbidden == forbidden)
                                    {
                                        skippedAlready++;
                                    }
                                    else
                                    {
                                        t.SetForbidden(forbidden, warnOnFail: false);
                                        count++;
                                    }
                                }
                            }
                        }
                    }
                }

                return JsonConvert.SerializeObject(new
                {
                    forbidden = forbidden,
                    count = count,
                    skipped_already = skippedAlready,
                    skipped_no_target = skippedNoTarget
                });
            }).ConfigureAwait(false);
        }
    }
}
