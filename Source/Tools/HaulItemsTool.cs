using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RimAssistant.Core;
using RimWorld;
using Verse;
using Verse.AI;

namespace RimAssistant.Tools
{
    /// <summary>
    /// Unforbids and queues items for hauling to colony stockpiles.
    /// </summary>
    public class HaulItemsTool : ITool
    {
        public string Name => "haul_items";

        public string Description => "Unforbids items and queues them for colonist hauling to stockpiles; items stay intact on the map. Selectors: thing_ids array or rect+def_name.";

        public object ParametersSchema => new
        {
            type = "object",
            properties = new
            {
                thing_ids = new
                {
                    type = "array",
                    description = "Thing IDs to haul; or rect+def_name",
                    items = new { type = "integer" }
                },
                rect = new
                {
                    type = "object",
                    description = "Bounding rect; needs def_name",
                    properties = new
                    {
                        x1 = new { type = "integer" },
                        z1 = new { type = "integer" },
                        x2 = new { type = "integer" },
                        z2 = new { type = "integer" }
                    },
                    required = new[] { "x1", "z1", "x2", "z2" }
                },
                def_name = new
                {
                    type = "string",
                    description = "Item defName + rect"
                }
            }
        };

        public async Task<string> Execute(JObject args)
        {
            string extraErr = ToolArgs.RejectExtra(args, "thing_ids", "rect", "def_name");
            if (extraErr != null)
            {
                return JsonConvert.SerializeObject(new { error = extraErr });
            }

            bool hasThingIds = args?["thing_ids"] != null && args["thing_ids"].Type != JTokenType.Null;
            bool hasRect = args?["rect"] != null && args["rect"].Type != JTokenType.Null;
            bool hasDefName = args?["def_name"] != null && args["def_name"].Type != JTokenType.Null;

            if (hasThingIds && (hasRect || hasDefName))
            {
                return JsonConvert.SerializeObject(new { error = "provide exactly one selector: either thing_ids array or rect + def_name" });
            }
            if (!hasThingIds && (!hasRect || !hasDefName))
            {
                return JsonConvert.SerializeObject(new { error = "provide exactly one selector: either thing_ids array or rect + def_name" });
            }

            List<int> thingIds = null;
            int minX = 0, minZ = 0, maxX = 0, maxZ = 0;
            string defName = null;

            if (hasThingIds)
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
            else
            {
                defName = args["def_name"].Value<string>();
                if (string.IsNullOrWhiteSpace(defName))
                {
                    return JsonConvert.SerializeObject(new { error = "def_name must be a non-empty string" });
                }

                if (!(args["rect"] is JObject rectObj))
                {
                    return JsonConvert.SerializeObject(new { error = "rect must be an object with integer x1, z1, x2, z2" });
                }

                string keyX1 = rectObj["min_x"] != null && rectObj["x1"] == null ? "rect.min_x" : "rect.x1";
                JToken tX1 = rectObj["x1"] ?? rectObj["min_x"];
                if (!ToolArgs.TryGetInt(tX1, keyX1, out int rawX1, out string errX1))
                {
                    return JsonConvert.SerializeObject(new { error = errX1 });
                }

                string keyZ1 = rectObj["min_z"] != null && rectObj["z1"] == null ? "rect.min_z" : "rect.z1";
                JToken tZ1 = rectObj["z1"] ?? rectObj["min_z"];
                if (!ToolArgs.TryGetInt(tZ1, keyZ1, out int rawZ1, out string errZ1))
                {
                    return JsonConvert.SerializeObject(new { error = errZ1 });
                }

                string keyX2 = rectObj["max_x"] != null && rectObj["x2"] == null ? "rect.max_x" : "rect.x2";
                JToken tX2 = rectObj["x2"] ?? rectObj["max_x"];
                if (!ToolArgs.TryGetInt(tX2, keyX2, out int rawX2, out string errX2))
                {
                    return JsonConvert.SerializeObject(new { error = errX2 });
                }

                string keyZ2 = rectObj["max_z"] != null && rectObj["z2"] == null ? "rect.max_z" : "rect.z2";
                JToken tZ2 = rectObj["z2"] ?? rectObj["max_z"];
                if (!ToolArgs.TryGetInt(tZ2, keyZ2, out int rawZ2, out string errZ2))
                {
                    return JsonConvert.SerializeObject(new { error = errZ2 });
                }

                minX = Math.Min(rawX1, rawX2);
                maxX = Math.Max(rawX1, rawX2);
                minZ = Math.Min(rawZ1, rawZ2);
                maxZ = Math.Max(rawZ1, rawZ2);
            }

            await MainThreadDispatcher.EnsureGameLoadedAsync().ConfigureAwait(false);
            return await MainThreadDispatcher.EnqueueAsync(() =>
            {
                var map = Find.CurrentMap;
                if (map == null)
                {
                    return JsonConvert.SerializeObject(new { error = "no map" });
                }

                int queued = 0;
                int alreadyQueued = 0;
                var errors = new List<object>();
                int selected = 0;

                if (hasThingIds)
                {
                    selected = thingIds.Count;
                    var allThings = map.listerThings?.AllThings;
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
                        if (!thingById.TryGetValue(id, out Thing thing) || thing == null || !thing.Spawned || thing.def == null || thing.def.category != ThingCategory.Item)
                        {
                            errors.Add(new { thing_id = id, reason = $"unknown id {id}" });
                            continue;
                        }

                        ProcessThing(thing, map, ref queued, ref alreadyQueued, errors);
                    }
                }
                else
                {
                    ThingDef targetDef = DefDatabase<ThingDef>.GetNamedSilentFail(defName);
                    if (targetDef == null)
                    {
                        return JsonConvert.SerializeObject(new { error = $"unknown def_name '{defName}'" });
                    }

                    var allThings = map.listerThings?.AllThings;
                    var itemsInRect = new List<Thing>();
                    if (allThings != null)
                    {
                        for (int i = 0; i < allThings.Count; i++)
                        {
                            var t = allThings[i];
                            if (t != null && t.Spawned && t.def == targetDef && t.def.category == ThingCategory.Item)
                            {
                                if (t.Position.x >= minX && t.Position.x <= maxX && t.Position.z >= minZ && t.Position.z <= maxZ)
                                {
                                    itemsInRect.Add(t);
                                }
                            }
                        }
                    }

                    itemsInRect.Sort((a, b) => a.thingIDNumber.CompareTo(b.thingIDNumber));
                    selected = itemsInRect.Count;

                    foreach (var thing in itemsInRect)
                    {
                        ProcessThing(thing, map, ref queued, ref alreadyQueued, errors);
                    }
                }

                return JsonConvert.SerializeObject(new
                {
                    queued,
                    already_queued = alreadyQueued,
                    errors,
                    selected
                });
            });
        }

        private static void ProcessThing(Thing thing, Map map, ref int queued, ref int alreadyQueued, List<object> errors)
        {
            int id = thing.thingIDNumber;

            if (!thing.def.EverHaulable && !thing.def.alwaysHaulable)
            {
                errors.Add(new { thing_id = id, reason = "not_haulable" });
                return;
            }

            bool anyColonistCanReach = false;
            if (map.mapPawns?.AllPawnsSpawned != null)
            {
                for (int i = 0; i < map.mapPawns.AllPawnsSpawned.Count; i++)
                {
                    var p = map.mapPawns.AllPawnsSpawned[i];
                    if (p != null && p.IsColonist && !p.Drafted && p.CanReach(thing, PathEndMode.ClosestTouch, Danger.Deadly))
                    {
                        anyColonistCanReach = true;
                        break;
                    }
                }
            }

            if (!anyColonistCanReach)
            {
                errors.Add(new { thing_id = id, reason = "unreachable" });
                return;
            }

            if (!StoreUtility.TryFindBestBetterStorageFor(thing, null, map, StoreUtility.CurrentStoragePriorityOf(thing), Faction.OfPlayer, out IntVec3 _, out IHaulDestination _, needAccurateResult: false))
            {
                errors.Add(new { thing_id = id, reason = "no_stockpile_space" });
                return;
            }

            thing.SetForbidden(false, warnOnFail: false);

            if (map.designationManager.DesignationOn(thing, DesignationDefOf.Haul) == null)
            {
                map.designationManager.AddDesignation(new Designation(thing, DesignationDefOf.Haul));
                queued++;
            }
            else
            {
                alreadyQueued++;
            }
        }
    }
}
