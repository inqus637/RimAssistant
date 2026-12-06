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
    /// Tool to remove designation(s) of a specific kind at target coordinates.
    /// </summary>
    public class RemoveDesignationTool : ITool
    {
        public string Name => "remove_designation";

        public string Description => "Cancels designations of a given kind (mine, harvest, deconstruct...) at a cell.";

        public object ParametersSchema => new
        {
            type = "object",
            properties = new
            {
                kind = new
                {
                    type = "string",
                    description = "Designation kind"
                },
                point = new
                {
                    type = "object",
                    description = "Target map cell",
                    properties = new
                    {
                        x = new { type = "integer" },
                        z = new { type = "integer" }
                    },
                    required = new[] { "x", "z" }
                }
            },
            required = new[] { "kind", "point" }
        };

        public async Task<string> Execute(JObject args)
        {
            string extraErr = ToolArgs.RejectExtra(args, "kind", "point");
            if (extraErr != null)
            {
                return JsonConvert.SerializeObject(new { error = extraErr });
            }

            string kind = args?["kind"]?.Value<string>();
            if (string.IsNullOrWhiteSpace(kind))
            {
                return JsonConvert.SerializeObject(new { error = "kind is required; allowed: mine, cut, harvest, deconstruct" });
            }

            string lowerKind = kind.ToLowerInvariant();
            DesignationDef targetDef;
            switch (lowerKind)
            {
                case "mine":
                    targetDef = DesignationDefOf.Mine;
                    break;
                case "cut":
                    targetDef = DesignationDefOf.CutPlant;
                    break;
                case "harvest":
                    targetDef = DesignationDefOf.HarvestPlant;
                    break;
                case "deconstruct":
                    targetDef = DesignationDefOf.Deconstruct;
                    break;
                default:
                    return JsonConvert.SerializeObject(new { error = $"unknown kind '{kind}'; allowed: mine, cut, harvest, deconstruct" });
            }

            if (!(args?["point"] is JObject pointObj))
            {
                return JsonConvert.SerializeObject(new { error = "point object with integer x and z is required" });
            }

            if (!ToolArgs.TryGetInt(pointObj, "x", out int x, out string xErr))
            {
                return JsonConvert.SerializeObject(new { error = xErr });
            }

            if (!ToolArgs.TryGetInt(pointObj, "z", out int z, out string zErr))
            {
                return JsonConvert.SerializeObject(new { error = zErr });
            }

            await MainThreadDispatcher.EnsureGameLoadedAsync().ConfigureAwait(false);
            return await MainThreadDispatcher.EnqueueAsync(() =>
            {
                var map = Find.CurrentMap;
                if (map == null)
                {
                    return JsonConvert.SerializeObject(new { error = "no map" });
                }

                var cell = new IntVec3(x, 0, z);
                if (!cell.InBounds(map))
                {
                    return JsonConvert.SerializeObject(new { error = $"point ({x}, {z}) out of map bounds" });
                }

                var toRemove = new List<Designation>();
                foreach (var d in map.designationManager.AllDesignationsAt(cell))
                {
                    if (d.def == targetDef && !toRemove.Contains(d))
                    {
                        toRemove.Add(d);
                    }
                }

                var thingList = cell.GetThingList(map);
                if (thingList != null)
                {
                    foreach (var thing in thingList)
                    {
                        foreach (var d in map.designationManager.AllDesignationsOn(thing))
                        {
                            if (d.def == targetDef && !toRemove.Contains(d))
                            {
                                toRemove.Add(d);
                            }
                        }
                    }
                }

                foreach (var d in toRemove)
                {
                    map.designationManager.RemoveDesignation(d);
                }

                return JsonConvert.SerializeObject(new
                {
                    removed = toRemove.Count,
                    kind = lowerKind,
                    cell = new { x = cell.x, z = cell.z }
                });
            }).ConfigureAwait(false);
        }
    }
}
