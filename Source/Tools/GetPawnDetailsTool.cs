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
    /// Tool providing compact details for a colonist pawn.
    /// </summary>
    public class GetPawnDetailsTool : ITool
    {
        private static readonly FieldInfo PrioritiesField =
            typeof(Pawn_WorkSettings).GetField("priorities", BindingFlags.NonPublic | BindingFlags.Instance);

        public string Name => "get_pawn_details";

        public string Description => "One colonist in detail: health, needs, mood, skills, traits, current work.";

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

                // 1. States
                var states = new List<string>();
                if (pawn.Downed) states.Add("downed");
                if (pawn.IsPrisonerOfColony) states.Add("prisoner");
                if (pawn.IsSlaveOfColony) states.Add("slave");
                if (pawn.InMentalState && pawn.MentalStateDef != null)
                {
                    states.Add(pawn.MentalStateDef.defName);
                }
                if (pawn.Drafted) states.Add("drafted");
                // Pawn.Sleeping does not exist on Pawn in 1.6; omitted as instructed.

                // 2. Health
                double healthPercent = 1.0;
                if (pawn.health?.summaryHealth != null)
                {
                    healthPercent = Math.Round((double)pawn.health.summaryHealth.SummaryHealthPercent, 2);
                }
                else if (pawn.MaxHitPoints > 0)
                {
                    healthPercent = Math.Round((double)pawn.HitPoints / pawn.MaxHitPoints, 2);
                }

                var damagedParts = new List<string>();
                if (pawn.health?.hediffSet?.hediffs != null)
                {
                    foreach (var h in pawn.health.hediffSet.hediffs)
                    {
                        if (h == null) continue;
                        if (h is Hediff_Injury || h is Hediff_MissingPart || h.Part != null)
                        {
                            string partLabel = h.Part != null ? (h.Part.LabelCap ?? h.Part.Label) : "Whole body";
                            string hediffLabel = h.LabelCap ?? h.def?.label ?? "injury";
                            double sev = Math.Round((double)h.Severity, 1);
                            damagedParts.Add($"{partLabel}: {hediffLabel} ({sev})");
                        }
                    }
                }

                // 3. Needs: ONLY needs with CurLevel < 0.5f (skip NaN/Infinity)
                var needsList = new List<object>();
                if (pawn.needs?.AllNeeds != null)
                {
                    foreach (var need in pawn.needs.AllNeeds)
                    {
                        if (need == null || need.def == null) continue;
                        float lvl = need.CurLevel;
                        if (float.IsNaN(lvl) || float.IsInfinity(lvl)) continue;
                        if (lvl < 0.5f)
                        {
                            needsList.Add(new
                            {
                                def = need.def.defName,
                                level = Math.Round((double)lvl, 2)
                            });
                        }
                    }
                }

                // 4. Mood: TotalMoodOffset(), MoodString, and top 5 mood sources (no full thoughts dump)
                object moodObj = null;
                if (pawn.needs?.mood != null)
                {
                    var needMood = pawn.needs.mood;
                    double totalOffset = 0.0;
                    string moodLabel = needMood.MoodString ?? "";
                    var moodSources = new List<object>();

                    if (needMood.thoughts != null)
                    {
                        totalOffset = Math.Round((double)needMood.thoughts.TotalMoodOffset(), 1);
                        var thList = new List<Thought>();
                        needMood.thoughts.GetAllMoodThoughts(thList);

                        var scored = new List<(string label, double offset)>();
                        foreach (var th in thList)
                        {
                            if (th == null) continue;
                            string label = th.CurStage?.label ?? th.LabelCap ?? th.def?.label ?? "";
                            if (string.IsNullOrEmpty(label)) continue;
                            double offset = Math.Round((double)th.MoodOffset(), 1);
                            scored.Add((label, offset));
                        }

                        moodSources = scored
                            .OrderByDescending(x => Math.Abs(x.offset))
                            .Take(5)
                            .Select(x => (object)new
                            {
                                label = x.label,
                                offset = x.offset
                            })
                            .ToList();
                    }

                    moodObj = new
                    {
                        total_offset = totalOffset,
                        mood_string = moodLabel,
                        mood_sources = moodSources
                    };
                }

                // 5. Skills: Level >= 6 only
                var skillsList = new List<object>();
                if (pawn.skills?.skills != null)
                {
                    foreach (var sk in pawn.skills.skills)
                    {
                        if (sk == null || sk.def == null || sk.Level < 6) continue;
                        skillsList.Add(new
                        {
                            def = sk.def.defName,
                            level = sk.Level
                        });
                    }
                }

                // 6. Traits: max 12
                var traitsList = new List<string>();
                if (pawn.story?.traits?.allTraits != null)
                {
                    foreach (var tr in pawn.story.traits.allTraits)
                    {
                        if (tr == null) continue;
                        string l = tr.LabelCap;
                        if (!string.IsNullOrEmpty(l))
                        {
                            traitsList.Add(l);
                            if (traitsList.Count >= 12) break;
                        }
                    }
                }

                // 7. Work: current job and work priorities
                bool workPrioritiesEnabled = Find.PlaySettings?.useWorkPriorities ?? false;
                string curJob = pawn.CurJob?.def?.defName ?? pawn.CurJobDef?.defName;
                Dictionary<string, int> workPriorities = null;
                if (pawn.workSettings != null && pawn.workSettings.EverWork)
                {
                    DefMap<WorkTypeDef, int> defMap = null;
                    if (PrioritiesField != null)
                    {
                        try
                        {
                            defMap = PrioritiesField.GetValue(pawn.workSettings) as DefMap<WorkTypeDef, int>;
                        }
                        catch
                        {
                            defMap = null;
                        }
                    }

                    var rawPriorities = new Dictionary<string, int>(StringComparer.Ordinal);
                    var allWorkDefs = DefDatabase<WorkTypeDef>.AllDefs;
                    if (allWorkDefs != null)
                    {
                        foreach (var wt in allWorkDefs.OrderBy(w => w.defName, StringComparer.Ordinal))
                        {
                            int raw;
                            if (defMap != null)
                            {
                                try
                                {
                                    raw = defMap[wt];
                                }
                                catch
                                {
                                    raw = pawn.workSettings.GetPriority(wt);
                                }
                            }
                            else
                            {
                                raw = pawn.workSettings.GetPriority(wt);
                            }
                            rawPriorities[wt.defName] = raw;
                        }
                    }

                    workPriorities = WorkPriorityFilterOps.Filter(rawPriorities, workPrioritiesEnabled);
                }

                object workObj;
                if (!workPrioritiesEnabled)
                {
                    workObj = new
                    {
                        work_priorities_enabled = false,
                        note = "priorities are global defaults (manual priorities off)",
                        current_job = curJob,
                        priorities = workPriorities
                    };
                }
                else
                {
                    workObj = new
                    {
                        work_priorities_enabled = true,
                        current_job = curJob,
                        priorities = workPriorities
                    };
                }

                return JsonConvert.SerializeObject(new
                {
                    id = pawn.thingIDNumber,
                    name = pawn.Name?.ToStringShort ?? pawn.LabelShort ?? "",
                    age = pawn.ageTracker?.AgeBiologicalYears ?? 0,
                    states = states,
                    health = new
                    {
                        percent = healthPercent,
                        parts = damagedParts
                    },
                    needs = needsList,
                    mood = moodObj,
                    skills = skillsList,
                    traits = traitsList,
                    work = workObj
                });
            }).ConfigureAwait(false);
        }
    }
}
