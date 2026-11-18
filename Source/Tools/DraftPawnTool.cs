using System;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RimAssistant.Core;
using Verse;
using Verse.AI;

namespace RimAssistant.Tools
{
    /// <summary>
    /// Tool to draft or undraft a colonist pawn for combat.
    /// </summary>
    public class DraftPawnTool : ITool
    {
        public string Name => "draft_pawn";

        public string Description => "Drafts or undrafts a colonist for combat control.";

        public object ParametersSchema => new
        {
            type = "object",
            properties = new
            {
                pawn_id = new
                {
                    type = "integer",
                    description = "Pawn thingIDNumber"
                },
                drafted = new
                {
                    type = "boolean",
                    description = "Draft if true"
                }
            },
            required = new[] { "pawn_id", "drafted" }
        };

        public async Task<string> Execute(JObject args)
        {
            string extraErr = ToolArgs.RejectExtra(args, "pawn_id", "drafted");
            if (extraErr != null)
            {
                return JsonConvert.SerializeObject(new { error = extraErr });
            }

            if (!ToolArgs.TryGetInt(args, "pawn_id", out int pawnId, out string pawnIdErr))
            {
                return JsonConvert.SerializeObject(new { error = pawnIdErr });
            }

            if (args["drafted"] == null || args["drafted"].Type == JTokenType.Null)
            {
                return JsonConvert.SerializeObject(new { error = "drafted is required" });
            }

            bool drafted;
            if (args["drafted"].Type == JTokenType.Boolean)
            {
                drafted = args["drafted"].Value<bool>();
            }
            else if (bool.TryParse(args["drafted"].ToString(), out bool parsedDrafted))
            {
                drafted = parsedDrafted;
            }
            else
            {
                return JsonConvert.SerializeObject(new { error = "drafted must be a boolean" });
            }

            await MainThreadDispatcher.EnsureGameLoadedAsync().ConfigureAwait(false);
            return await MainThreadDispatcher.EnqueueAsync(() =>
            {
                var map = Find.CurrentMap;
                if (map == null)
                {
                    return JsonConvert.SerializeObject(new { error = "no map" });
                }

                var pawn = map.mapPawns?.AllPawnsSpawned?.FirstOrDefault(p => p != null && p.thingIDNumber == pawnId);
                if (pawn == null)
                {
                    return JsonConvert.SerializeObject(new { error = $"pawn {pawnId} not found" });
                }

                if (pawn.RaceProps == null || !pawn.RaceProps.Humanlike || !pawn.IsColonist)
                {
                    return JsonConvert.SerializeObject(new { error = $"pawn {pawnId} is not a colonist" });
                }

                if (drafted && (pawn.Downed || pawn.Dead))
                {
                    return JsonConvert.SerializeObject(new { error = $"pawn {pawnId} cannot be drafted" });
                }

                if (pawn.drafter == null)
                {
                    return JsonConvert.SerializeObject(new { error = $"pawn {pawnId} cannot be drafted" });
                }

                pawn.drafter.Drafted = drafted;

                return JsonConvert.SerializeObject(new
                {
                    pawn_id = pawnId,
                    drafted = pawn.drafter.Drafted,
                    name = pawn.Name?.ToStringShort ?? pawn.LabelShort ?? ""
                });
            }).ConfigureAwait(false);
        }
    }
}
