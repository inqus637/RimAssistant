using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RimAssistant.Core;
using Verse;

namespace RimAssistant.Tools
{
    /// <summary>
    /// Tool to set work priorities for a colonist pawn on the current map.
    /// </summary>
    public class SetWorkPriorityTool : ITool
    {
        public string Name => "set_work_priority";

        public string Description => "Sets one colonist's work priorities (0..4) by work tag.";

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
                priorities = new
                {
                    type = "object",
                    description = "Work tag defName -> 0..4",
                    additionalProperties = new
                    {
                        type = "integer"
                    }
                }
            },
            required = new[] { "pawn_id", "priorities" }
        };

        private struct PriorityAssignment
        {
            public WorkTypeDef Def;
            public string Tag;
            public int Priority;
        }

        public async Task<string> Execute(JObject args)
        {
            string extraErr = ToolArgs.RejectExtra(args, "pawn_id", "priorities");
            if (extraErr != null)
            {
                return JsonConvert.SerializeObject(new { error = extraErr });
            }

            if (!ToolArgs.TryGetInt(args, "pawn_id", out int pawnId, out string pawnIdErr))
            {
                return JsonConvert.SerializeObject(new { error = pawnIdErr });
            }

            if (args["priorities"] == null)
            {
                return JsonConvert.SerializeObject(new { error = "priorities is required" });
            }

            if (!(args["priorities"] is JObject prioritiesObj))
            {
                return JsonConvert.SerializeObject(new { error = "priorities must be an object" });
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

                if (!pawn.IsColonist)
                {
                    return JsonConvert.SerializeObject(new { error = $"pawn {pawnId} is not a colonist" });
                }

                if (pawn.workSettings == null || !pawn.workSettings.EverWork)
                {
                    string pName = string.IsNullOrEmpty(pawn.LabelShort) ? pawnId.ToString() : pawn.LabelShort;
                    return JsonConvert.SerializeObject(new { error = $"pawn {pName} does not work" });
                }

                var allDefs = DefDatabase<WorkTypeDef>.AllDefs;
                var defMap = allDefs != null
                    ? allDefs.ToDictionary(w => w.defName, StringComparer.Ordinal)
                    : new Dictionary<string, WorkTypeDef>(StringComparer.Ordinal);

                string validTagsStr = string.Join(", ", defMap.Keys.OrderBy(n => n, StringComparer.Ordinal));

                var toApply = new List<PriorityAssignment>();

                foreach (var prop in prioritiesObj.Properties())
                {
                    string tagName = prop.Name;
                    if (!defMap.TryGetValue(tagName, out var workTypeDef))
                    {
                        return JsonConvert.SerializeObject(new
                        {
                            error = $"unknown work tag '{tagName}'; valid tags: {validTagsStr}"
                        });
                    }

                    if (!ToolArgs.TryGetInt(prop.Value, $"priorities.{tagName}", out int priority, out string err))
                    {
                        return JsonConvert.SerializeObject(new { error = err });
                    }

                    if (priority < 0 || priority > 4)
                    {
                        return JsonConvert.SerializeObject(new
                        {
                            error = $"invalid priority {priority} for tag '{tagName}'; allowed: 0, 1, 2, 3, 4"
                        });
                    }

                    if (priority != 0 && pawn.WorkTypeIsDisabled(workTypeDef))
                    {
                        string pName = string.IsNullOrEmpty(pawn.LabelShort) ? pawnId.ToString() : pawn.LabelShort;
                        return JsonConvert.SerializeObject(new
                        {
                            error = $"work type {tagName} is disabled for pawn {pName}"
                        });
                    }

                    toApply.Add(new PriorityAssignment
                    {
                        Def = workTypeDef,
                        Tag = tagName,
                        Priority = priority
                    });
                }

                bool wasWorkPriorities = Find.PlaySettings != null && Find.PlaySettings.useWorkPriorities;

                if (!Find.PlaySettings.useWorkPriorities)
                {
                    Find.PlaySettings.useWorkPriorities = true;
                }

                var applied = new Dictionary<string, int>();
                foreach (var item in toApply)
                {
                    pawn.workSettings.SetPriority(item.Def, item.Priority);
                    applied[item.Tag] = item.Priority;
                }

                bool afterWorkPriorities = Find.PlaySettings != null && Find.PlaySettings.useWorkPriorities;
                var mode = WorkPriorityModeOps.Describe(wasWorkPriorities, afterWorkPriorities);

                var resp = new Dictionary<string, object>
                {
                    ["pawn_id"] = pawnId,
                    ["applied"] = applied,
                    ["use_work_priorities"] = true,
                    ["priorities_mode_turned_on"] = mode.TurnedOnFlag,
                    ["priorities_mode"] = mode.Mode
                };
                if (mode.TurnedOnFlag)
                {
                    resp["note"] = mode.Note;
                }

                return JsonConvert.SerializeObject(resp);
            }).ConfigureAwait(false);
        }
    }
}
