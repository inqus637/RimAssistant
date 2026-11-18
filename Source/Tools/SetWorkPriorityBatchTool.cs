using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RimAssistant.Core;
using RimWorld;
using Verse;

namespace RimAssistant.Tools
{
    /// <summary>
    /// Tool to set work priorities for multiple colonist pawns on the current map in batch.
    /// </summary>
    public class SetWorkPriorityBatchTool : ITool
    {
        public string Name => "set_work_priority_batch";

        public string Description => "Sets the same work priorities (0..4) for many colonists at once.";

        public object ParametersSchema => new
        {
            type = "object",
            properties = new
            {
                pawn_ids = new
                {
                    type = "array",
                    description = "Pawn thingIDNumbers (1..20)",
                    items = new
                    {
                        type = "integer"
                    }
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
            required = new[] { "pawn_ids", "priorities" }
        };

        private struct PriorityAssignment
        {
            public WorkTypeDef Def;
            public string Tag;
            public int Priority;
        }

        public async Task<string> Execute(JObject args)
        {
            string extraErr = ToolArgs.RejectExtra(args, "pawn_ids", "priorities");
            if (extraErr != null)
            {
                return JsonConvert.SerializeObject(new { error = extraErr });
            }

            if (args == null || args["pawn_ids"] == null)
            {
                return JsonConvert.SerializeObject(new { error = "pawn_ids is required" });
            }

            if (args["priorities"] == null)
            {
                return JsonConvert.SerializeObject(new { error = "priorities is required" });
            }

            if (!(args["pawn_ids"] is JArray pawnIdsArr))
            {
                return JsonConvert.SerializeObject(new { error = "pawn_ids must be an array" });
            }

            if (pawnIdsArr.Count < 1 || pawnIdsArr.Count > 20)
            {
                return JsonConvert.SerializeObject(new { error = "pawn_ids must contain between 1 and 20 entries" });
            }

            if (!(args["priorities"] is JObject prioritiesObj))
            {
                return JsonConvert.SerializeObject(new { error = "priorities must be an object" });
            }

            var pawnIds = new List<int>(pawnIdsArr.Count);
            for (int i = 0; i < pawnIdsArr.Count; i++)
            {
                if (!ToolArgs.TryGetInt(pawnIdsArr[i], $"pawn_ids[{i}]", out int pId, out string err))
                {
                    return JsonConvert.SerializeObject(new { error = err });
                }
                pawnIds.Add(pId);
            }

            await MainThreadDispatcher.EnsureGameLoadedAsync().ConfigureAwait(false);
            return await MainThreadDispatcher.EnqueueAsync(() =>
            {
                var map = Find.CurrentMap;
                if (map == null)
                {
                    return JsonConvert.SerializeObject(new { error = "no map" });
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

                var results = new List<object>();
                int okCount = 0;
                int errorCount = 0;

                foreach (int pawnId in pawnIds)
                {
                    var pawn = map.mapPawns?.AllPawnsSpawned?.FirstOrDefault(p => p != null && p.thingIDNumber == pawnId);
                    if (pawn == null)
                    {
                        errorCount++;
                        results.Add(new
                        {
                            pawn_id = pawnId,
                            ok = false,
                            error = $"pawn {pawnId} not found"
                        });
                        continue;
                    }

                    if (!pawn.IsColonist)
                    {
                        errorCount++;
                        results.Add(new
                        {
                            pawn_id = pawnId,
                            ok = false,
                            error = $"pawn {pawnId} is not a colonist"
                        });
                        continue;
                    }

                    if (pawn.workSettings == null || !pawn.workSettings.EverWork)
                    {
                        errorCount++;
                        string pName = string.IsNullOrEmpty(pawn.LabelShort) ? pawnId.ToString() : pawn.LabelShort;
                        results.Add(new
                        {
                            pawn_id = pawnId,
                            ok = false,
                            error = $"pawn {pName} does not work"
                        });
                        continue;
                    }

                    string disabledError = null;
                    foreach (var item in toApply)
                    {
                        if (item.Priority != 0 && pawn.WorkTypeIsDisabled(item.Def))
                        {
                            string pName = string.IsNullOrEmpty(pawn.LabelShort) ? pawnId.ToString() : pawn.LabelShort;
                            disabledError = $"work type {item.Tag} is disabled for pawn {pName}";
                            break;
                        }
                    }

                    if (disabledError != null)
                    {
                        errorCount++;
                        results.Add(new
                        {
                            pawn_id = pawnId,
                            ok = false,
                            error = disabledError
                        });
                        continue;
                    }

                    var applied = new Dictionary<string, int>();
                    foreach (var item in toApply)
                    {
                        pawn.workSettings.SetPriority(item.Def, item.Priority);
                        applied[item.Tag] = item.Priority;
                    }

                    okCount++;
                    results.Add(new
                    {
                        pawn_id = pawnId,
                        ok = true,
                        applied = applied
                    });
                }

                bool afterWorkPriorities = Find.PlaySettings != null && Find.PlaySettings.useWorkPriorities;
                var mode = WorkPriorityModeOps.Describe(wasWorkPriorities, afterWorkPriorities);

                var resp = new Dictionary<string, object>
                {
                    ["results"] = results,
                    ["ok_count"] = okCount,
                    ["error_count"] = errorCount,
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
