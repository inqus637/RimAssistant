using System;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RimAssistant.Core;
using Verse;

namespace RimAssistant.Tools.Cheats
{
    /// <summary>
    /// Cheat tool to teleport a pawn to target coordinates.
    /// </summary>
    public class TeleportPawnTool : ITool
    {
        public string Name => "teleport_pawn";

        public string Description => "Teleports a pawn on the map to a cell.";

        public object ParametersSchema => new
        {
            type = "object",
            properties = new
            {
                pawn_id = new
                {
                    type = "integer",
                    description = "Pawn thingIDNumber to move"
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
                }
            },
            required = new[] { "pawn_id", "point" }
        };

        public async Task<string> Execute(JObject args)
        {
            string extraErr = ToolArgs.RejectExtra(args, "pawn_id", "point");
            if (extraErr != null)
            {
                return JsonConvert.SerializeObject(new { error = extraErr });
            }

            if (!ToolArgs.TryGetInt(args, "pawn_id", out int pawnId, out string pawnIdErr))
            {
                return JsonConvert.SerializeObject(new { error = pawnIdErr });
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

            await MainThreadDispatcher.EnsureGameLoadedAsync().ConfigureAwait(false);
            return await MainThreadDispatcher.EnqueueAsync(() =>
            {
                Map map = Find.CurrentMap;
                if (map == null)
                {
                    return JsonConvert.SerializeObject(new { error = "no map" });
                }

                Pawn pawn = map.mapPawns?.AllPawnsSpawned?.FirstOrDefault(p => p != null && p.thingIDNumber == pawnId);
                if (pawn == null)
                {
                    return JsonConvert.SerializeObject(new { error = $"pawn {pawnId} not found" });
                }

                IntVec3 targetCell = new IntVec3(targetX, 0, targetZ);
                if (!targetCell.InBounds(map))
                {
                    return JsonConvert.SerializeObject(new { error = "cell out of bounds" });
                }

                if (!targetCell.Standable(map))
                {
                    CellFinder.TryFindRandomCellNear(targetCell, map, 5, c => c.Standable(map), out targetCell);
                }

                pawn.Position = targetCell;
                pawn.Notify_Teleported(true, false);

                return JsonConvert.SerializeObject(new
                {
                    pawn_id = pawnId,
                    name = pawn.Name?.ToStringShort ?? pawn.LabelShort ?? "",
                    x = targetCell.x,
                    z = targetCell.z
                });
            }).ConfigureAwait(false);
        }
    }
}
