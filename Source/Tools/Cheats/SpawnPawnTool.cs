using System;
using System.Collections.Generic;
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
    /// Cheat tool to generate and spawn pawns at target coordinates.
    /// </summary>
    public class SpawnPawnTool : ITool
    {
        public string Name => "spawn_pawn";

        public string Description => "Spawns pawns of a kind at a cell.";

        public object ParametersSchema => new
        {
            type = "object",
            properties = new
            {
                kind_def = new
                {
                    type = "string",
                    description = "PawnKindDef defName"
                },
                faction = new
                {
                    type = "string",
                    description = "Faction defName/label (default Player)"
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
                count = new
                {
                    type = "integer",
                    description = "Pawn count (1..10, default 1)"
                }
            },
            required = new[] { "kind_def", "point" }
        };

        public async Task<string> Execute(JObject args)
        {
            string extraErr = ToolArgs.RejectExtra(args, "kind_def", "faction", "point", "count");
            if (extraErr != null)
            {
                return JsonConvert.SerializeObject(new { error = extraErr });
            }

            if (args == null || args["kind_def"] == null || args["kind_def"].Type == JTokenType.Null)
            {
                return JsonConvert.SerializeObject(new { error = "kind_def is required" });
            }

            string kindDefName = args["kind_def"].ToString();
            if (string.IsNullOrWhiteSpace(kindDefName))
            {
                return JsonConvert.SerializeObject(new { error = "kind_def cannot be empty" });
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

            string factionParam = args["faction"]?.ToString();

            int count = 1;
            if (args["count"] != null && args["count"].Type != JTokenType.Null)
            {
                if (int.TryParse(args["count"].ToString(), out int parsedCount))
                {
                    count = Math.Max(1, Math.Min(10, parsedCount));
                }
            }

            await MainThreadDispatcher.EnsureGameLoadedAsync().ConfigureAwait(false);
            return await MainThreadDispatcher.EnqueueAsync(() =>
            {
                Map map = Find.CurrentMap;
                if (map == null)
                {
                    return JsonConvert.SerializeObject(new { error = "no map" });
                }

                PawnKindDef kindDef = DefDatabase<PawnKindDef>.GetNamedSilentFail(kindDefName);
                if (kindDef == null)
                {
                    return JsonConvert.SerializeObject(new { error = $"unknown kind_def '{kindDefName}'" });
                }

                Faction fac = Faction.OfPlayer;
                if (!string.IsNullOrWhiteSpace(factionParam) &&
                    !string.Equals(factionParam, "Player", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(factionParam, "PlayerColony", StringComparison.OrdinalIgnoreCase))
                {
                    fac = Find.FactionManager?.AllFactions?.FirstOrDefault(f =>
                        string.Equals(f.def?.defName, factionParam, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(f.Name, factionParam, StringComparison.OrdinalIgnoreCase));

                    if (fac == null)
                    {
                        FactionDef fDef = DefDatabase<FactionDef>.GetNamedSilentFail(factionParam);
                        if (fDef != null)
                        {
                            fac = Find.FactionManager?.FirstFactionOfDef(fDef);
                        }
                    }

                    if (fac == null)
                    {
                        return JsonConvert.SerializeObject(new { error = $"unknown faction '{factionParam}'" });
                    }
                }

                IntVec3 baseCell = new IntVec3(targetX, 0, targetZ);
                if (!baseCell.InBounds(map))
                {
                    return JsonConvert.SerializeObject(new { error = "cell out of bounds" });
                }

                var spawnedList = new List<object>();
                for (int i = 0; i < count; i++)
                {
                    IntVec3 spawnCell = baseCell;
                    if (!spawnCell.Standable(map))
                    {
                        CellFinder.TryFindRandomCellNear(baseCell, map, 5, c => c.Standable(map), out spawnCell);
                    }

                    var request = new PawnGenerationRequest(kindDef, fac);
                    Pawn pawn = PawnGenerator.GeneratePawn(request);
                    GenSpawn.Spawn(pawn, spawnCell, map, WipeMode.Vanish);

                    spawnedList.Add(new
                    {
                        pawn_id = pawn.thingIDNumber,
                        name = pawn.Name?.ToStringShort ?? pawn.LabelShort ?? "",
                        x = spawnCell.x,
                        z = spawnCell.z
                    });
                }

                return JsonConvert.SerializeObject(new
                {
                    kind = kindDef.defName,
                    count = spawnedList.Count,
                    pawns = spawnedList
                });
            }).ConfigureAwait(false);
        }
    }
}
