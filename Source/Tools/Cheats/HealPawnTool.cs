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
    /// Cheat tool to fully heal a pawn.
    /// </summary>
    public class HealPawnTool : ITool
    {
        public string Name => "heal_pawn";

        public string Description => "Fully heals a pawn: all injuries and diseases removed.";

        public object ParametersSchema => new
        {
            type = "object",
            properties = new
            {
                pawn_id = new
                {
                    type = "integer",
                    description = "Pawn thingIDNumber to heal"
                }
            },
            required = new[] { "pawn_id" }
        };

        public async Task<string> Execute(JObject args)
        {
            string extraErr = ToolArgs.RejectExtra(args, "pawn_id");
            if (extraErr != null)
            {
                return JsonConvert.SerializeObject(new { error = extraErr });
            }

            if (!ToolArgs.TryGetInt(args, "pawn_id", out int pawnId, out string pawnIdErr))
            {
                return JsonConvert.SerializeObject(new { error = pawnIdErr });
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

                if (pawn.health == null)
                {
                    return JsonConvert.SerializeObject(new { error = $"pawn {pawnId} has no health tracker" });
                }

                HealthUtility.HealNonPermanentInjuriesAndRestoreLegs(pawn);
                pawn.health.RestorePart(null);

                if (pawn.health.hediffSet != null)
                {
                    foreach (var hediff in pawn.health.hediffSet.hediffs.ToList())
                    {
                        if (hediff is Hediff_Injury || (hediff.def != null && hediff.def.HasComp(typeof(HediffComp_Immunizable))))
                        {
                            pawn.health.RemoveHediff(hediff);
                        }
                    }
                }

                return JsonConvert.SerializeObject(new
                {
                    pawn_id = pawnId,
                    name = pawn.Name?.ToStringShort ?? pawn.LabelShort ?? "",
                    healed = true
                });
            }).ConfigureAwait(false);
        }
    }
}
