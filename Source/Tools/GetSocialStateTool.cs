using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RimAssistant.Core;
using RimWorld;
using Verse;

namespace RimAssistant.Tools
{
    /// <summary>
    /// Tool providing social state, relationships, recent conflicts, mood effects, and feuds for a colonist pawn.
    /// </summary>
    public class GetSocialStateTool : ITool
    {
        private static readonly FieldInfo IntDefField =
            typeof(PlayLogEntry_Interaction).GetField("intDef", BindingFlags.Instance | BindingFlags.NonPublic);

        public string Name => "get_social_state";

        public string Description => "A colonist's relationships, active conflicts and mood effects from social life.";

        public object ParametersSchema => new
        {
            type = "object",
            properties = new
            {
                pawn_id = new
                {
                    type = "integer",
                    description = "Pawn thingIDNumber"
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

                bool isColonist = pawn.RaceProps?.Humanlike == true && (pawn.IsColonist || pawn.Faction == Faction.OfPlayer);
                if (!isColonist)
                {
                    return JsonConvert.SerializeObject(new { error = $"pawn {pawnId} is not a colonist" });
                }

                // 1. Relations: other spawned humanlike living pawns on map
                var relationsList = new List<object>();
                if (map.mapPawns?.AllPawnsSpawned != null && pawn.relations != null)
                {
                    var candidates = map.mapPawns.AllPawnsSpawned
                        .Where(o => o != null && o != pawn && !o.Dead && o.RaceProps?.Humanlike == true)
                        .ToList();

                    var scored = new List<(Pawn other, int opinion, int absOpinion, string relLabels)>();
                    foreach (var other in candidates)
                    {
                        int op = pawn.relations.OpinionOf(other);
                        int clamped = Math.Max(-100, Math.Min(100, op));

                        var directRelDefs = pawn.GetRelations(other);
                        string relLabels = directRelDefs != null
                            ? string.Join(", ", directRelDefs.Select(r => r.label ?? r.defName))
                            : "";

                        scored.Add((other, clamped, Math.Abs(clamped), relLabels));
                    }

                    relationsList = scored
                        .OrderByDescending(x => x.absOpinion)
                        .Take(8)
                        .Select(x => (object)new
                        {
                            pawn_id = x.other.thingIDNumber,
                            name = x.other.Name?.ToStringShort ?? x.other.LabelShort ?? "",
                            opinion = x.opinion,
                            relations = x.relLabels
                        })
                        .ToList();
                }

                // 2. Conflicts: recent negative interactions (Age < 2500 ticks, cap 5)
                var conflictsList = new List<object>();
                var playLog = Find.PlayLog;
                if (playLog?.AllEntries != null)
                {
                    foreach (var entry in playLog.AllEntries)
                    {
                        if (entry is PlayLogEntry_Interaction interactionEntry && interactionEntry.Concerns(pawn))
                        {
                            if (interactionEntry.Age >= 2500) continue;

                            var intDef = IntDefField?.GetValue(interactionEntry) as InteractionDef;
                            if (intDef != null && !IsNegativeInteraction(intDef))
                            {
                                continue;
                            }

                            // Use Concerns(pawn) and GetConcerns() to find the OTHER pawn without reflection
                            var otherPawn = interactionEntry.GetConcerns()?.OfType<Pawn>().FirstOrDefault(p => p != pawn);
                            string otherName = otherPawn?.Name?.ToStringShort ?? otherPawn?.LabelShort ?? "unknown";
                            string defName = intDef?.defName ?? interactionEntry.GetTipString()?.Split('\n')?.FirstOrDefault() ?? "interaction";

                            conflictsList.Add(new
                            {
                                interaction = defName,
                                other_pawn = otherName,
                                age_ticks = interactionEntry.Age
                            });

                            if (conflictsList.Count >= 5) break;
                        }
                    }
                }

                // 3. Mood effects: top 3 draining (negative offset) and top 2 uplifting (positive offset)
                var draining = new List<object>();
                var uplifting = new List<object>();

                if (pawn.needs?.mood?.thoughts != null)
                {
                    var thList = new List<Thought>();
                    pawn.needs.mood.thoughts.GetAllMoodThoughts(thList);

                    var scoredMood = new List<(string label, double offset)>();
                    foreach (var th in thList)
                    {
                        if (th == null || th.CurStage == null) continue;
                        string label = th.CurStage.label ?? th.LabelCap ?? th.def?.label ?? "";
                        if (string.IsNullOrEmpty(label)) continue;
                        double offset = Math.Round((double)th.MoodOffset(), 1);
                        scoredMood.Add((label, offset));
                    }

                    draining = scoredMood
                        .Where(x => x.offset < 0)
                        .OrderBy(x => x.offset)
                        .Take(3)
                        .Select(x => (object)new
                        {
                            label = x.label,
                            offset = x.offset
                        })
                        .ToList();

                    uplifting = scoredMood
                        .Where(x => x.offset > 0)
                        .OrderByDescending(x => x.offset)
                        .Take(2)
                        .Select(x => (object)new
                        {
                            label = x.label,
                            offset = x.offset
                        })
                        .ToList();
                }

                // 4. Silence/avoid: feuds array from DirectRelations
                var feudsList = new List<object>();
                if (pawn.relations?.DirectRelations != null)
                {
                    foreach (var rel in pawn.relations.DirectRelations)
                    {
                        if (rel == null || rel.def == null || rel.otherPawn == null) continue;
                        string dName = rel.def.defName ?? "";
                        bool isFeud = dName.IndexOf("feud", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                      dName.IndexOf("enemy", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                      dName.IndexOf("rival", StringComparison.OrdinalIgnoreCase) >= 0;
                        if (isFeud)
                        {
                            feudsList.Add(new
                            {
                                other_pawn_id = rel.otherPawn.thingIDNumber,
                                other_pawn = rel.otherPawn.Name?.ToStringShort ?? rel.otherPawn.LabelShort ?? "",
                                def = dName,
                                label = rel.def.label ?? dName
                            });
                        }
                    }
                }

                return JsonConvert.SerializeObject(new
                {
                    pawn_id = pawnId,
                    relations = relationsList,
                    conflicts = conflictsList,
                    mood_effects = new
                    {
                        draining = draining,
                        uplifting = uplifting
                    },
                    feuds = feudsList
                });
            }).ConfigureAwait(false);
        }

        private static bool IsNegativeInteraction(InteractionDef intDef)
        {
            if (intDef == null) return false;
            if (intDef.socialFightBaseChance > 0f) return true;
            if (intDef.recipientThought?.stages != null)
            {
                foreach (var s in intDef.recipientThought.stages)
                {
                    if (s != null && (s.baseMoodEffect < 0f || s.baseOpinionOffset < 0f))
                    {
                        return true;
                    }
                }
            }
            if (intDef.initiatorThought?.stages != null)
            {
                foreach (var s in intDef.initiatorThought.stages)
                {
                    if (s != null && (s.baseMoodEffect < 0f || s.baseOpinionOffset < 0f))
                    {
                        return true;
                    }
                }
            }
            string dName = intDef.defName;
            if (dName.IndexOf("insult", StringComparison.OrdinalIgnoreCase) >= 0 ||
                dName.IndexOf("slight", StringComparison.OrdinalIgnoreCase) >= 0 ||
                dName.IndexOf("fight", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }
            return false;
        }
    }
}
