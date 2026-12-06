using System;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RimAssistant.Core;
using RimWorld;
using Verse;

namespace RimAssistant.Tools.Cheats
{
    /// <summary>
    /// Cheat tool to instantly construct buildings at target coordinates.
    /// </summary>
    public class CheatBuildTool : ITool
    {
        public string Name => "cheat_build";

        public string Description => "Instantly places and completes a building at a cell, ignoring costs and research.";

        public object ParametersSchema => new
        {
            type = "object",
            properties = new
            {
                def = new
                {
                    type = "string",
                    description = "Building ThingDef defName"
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
                    description = "Stuff defName, else default stuff"
                }
            },
            required = new[] { "def", "point" }
        };

        public async Task<string> Execute(JObject args)
        {
            string extraErr = ToolArgs.RejectExtra(args, "def", "point", "stuff");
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

                if (def.building == null || def.blueprintDef == null)
                {
                    return JsonConvert.SerializeObject(new { error = "def is not a buildable building" });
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

                IntVec3 cell = new IntVec3(targetX, 0, targetZ);
                if (!cell.InBounds(map))
                {
                    return JsonConvert.SerializeObject(new { error = "cannot build here: cell out of bounds" });
                }

                if (!GenConstruct.CanPlaceBlueprintAt(def, cell, Rot4.North, map, godMode: true, stuffDef: stuff).Accepted)
                {
                    return JsonConvert.SerializeObject(new { error = "cannot build here" });
                }

                Blueprint_Build bp = GenConstruct.PlaceBlueprintForBuild(def, cell, map, Rot4.North, Faction.OfPlayer, stuff);
                if (bp == null)
                {
                    return JsonConvert.SerializeObject(new { error = "failed to place blueprint" });
                }

                Pawn worker = map.mapPawns?.FreeColonists?.FirstOrDefault() ?? map.mapPawns?.AllPawnsSpawned?.FirstOrDefault();
                if (worker == null)
                {
                    bp.Destroy(DestroyMode.Vanish);
                    return JsonConvert.SerializeObject(new { error = "no pawn available to complete construction" });
                }

                bool replaced = bp.TryReplaceWithSolidThing(worker, out Thing created, out bool jobEnded);
                if (!replaced || created == null)
                {
                    Thing blocker = GenConstruct.FirstBlockingThing(bp, worker);
                    string why = blocker != null
                        ? $"construction blocked by {blocker.def.defName} at {blocker.Position}"
                        : "failed to replace blueprint with solid thing";
                    bp.Destroy(DestroyMode.Vanish);
                    return JsonConvert.SerializeObject(new { error = why });
                }

                if (created is Frame frame)
                {
                    frame.CompleteConstruction(worker);
                }

                Building final = cell.GetEdifice(map);
                if (final == null)
                {
                    final = cell.GetThingList(map).OfType<Building>().FirstOrDefault(b => b.def == def);
                }

                if (final == null)
                {
                    return JsonConvert.SerializeObject(new { error = "building not found after completion" });
                }

                int buildingId = final.thingIDNumber;
                return JsonConvert.SerializeObject(new
                {
                    def = def.defName,
                    building_id = buildingId,
                    x = cell.x,
                    z = cell.z
                });
            }).ConfigureAwait(false);
        }
    }
}
