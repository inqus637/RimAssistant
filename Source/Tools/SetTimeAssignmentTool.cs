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
    /// Tool to set a schedule time assignment for a colonist pawn for a given hour.
    /// </summary>
    public class SetTimeAssignmentTool : ITool
    {
        public string Name => "set_time_assignment";

        public string Description => "Sets a colonist's daily schedule assignment for an hour block.";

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
                hour = new
                {
                    type = "integer",
                    description = "Hour of day (0..23)"
                },
                assignment_def = new
                {
                    type = "string",
                    description = "TimeAssignmentDef (Anything/Work/Joy/Sleep)"
                }
            },
            required = new[] { "pawn_id", "hour", "assignment_def" }
        };

        public async Task<string> Execute(JObject args)
        {
            string extraErr = ToolArgs.RejectExtra(args, "pawn_id", "hour", "assignment_def");
            if (extraErr != null)
            {
                return JsonConvert.SerializeObject(new { error = extraErr });
            }

            if (!ToolArgs.TryGetInt(args, "pawn_id", out int pawnId, out string pawnIdErr))
            {
                return JsonConvert.SerializeObject(new { error = pawnIdErr });
            }

            if (args["assignment_def"] == null)
            {
                return JsonConvert.SerializeObject(new { error = "assignment_def is required" });
            }

            if (!ToolArgs.TryGetInt(args, "hour", out int hour, out string hourErr))
            {
                return JsonConvert.SerializeObject(new { error = hourErr });
            }

            if (hour < 0 || hour > 23)
            {
                return JsonConvert.SerializeObject(new { error = "hour must be between 0 and 23" });
            }

            string assignmentDef = args["assignment_def"].Value<string>();
            if (string.IsNullOrWhiteSpace(assignmentDef))
            {
                return JsonConvert.SerializeObject(new { error = "assignment_def is required" });
            }

            await MainThreadDispatcher.EnsureGameLoadedAsync().ConfigureAwait(false);
            return await MainThreadDispatcher.EnqueueAsync(() =>
            {
                var map = Find.CurrentMap;
                if (map == null)
                {
                    return JsonConvert.SerializeObject(new { error = "no map" });
                }

                var def = DefDatabase<TimeAssignmentDef>.GetNamedSilentFail(assignmentDef);
                if (def == null)
                {
                    var allDefs = DefDatabase<TimeAssignmentDef>.AllDefs;
                    var validDefsStr = allDefs != null
                        ? string.Join(", ", allDefs.Select(d => d.defName).OrderBy(n => n, StringComparer.Ordinal))
                        : string.Empty;
                    return JsonConvert.SerializeObject(new
                    {
                        error = $"unknown assignment_def '{assignmentDef}'; allowed: {validDefsStr}"
                    });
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

                if (pawn.timetable == null)
                {
                    return JsonConvert.SerializeObject(new { error = $"pawn {pawnId} has no timetable" });
                }

                pawn.timetable.SetAssignment(hour, def);

                var timetable = new Dictionary<string, string>();
                for (int h = 0; h < 24; h++)
                {
                    var cur = pawn.timetable.GetAssignment(h);
                    timetable[h.ToString()] = cur != null ? cur.defName : string.Empty;
                }

                return JsonConvert.SerializeObject(new
                {
                    pawn_id = pawnId,
                    hour = hour,
                    assignment_def = def.defName,
                    timetable = timetable
                });
            }).ConfigureAwait(false);
        }
    }
}
