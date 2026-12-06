using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RimAssistant.Agent;
using RimAssistant.Core;
using RimWorld;
using Verse;

namespace RimAssistant.Tools
{
    /// <summary>
    /// Tool to get the current research target and available research projects.
    /// </summary>
    public class GetResearchStatusTool : ITool
    {
        /// <summary>
        /// MaxResponsePayloadChars = 5200 stays strictly below ToolResultBudget.MaxToolResultChars (6000)
        /// so the hard 6000-char envelope truncator never cuts the JSON mid-stream.
        /// EnvelopeReserveChars = 1200 covers the fixed response envelope and the current research project.
        /// AvailablePayloadChars = 2400 and FinishedPayloadChars = 1600 partition the remaining 4000 chars:
        /// finished research records (def_name, label, tech_level) are more compact than available ones
        /// (which also include base_cost and can_start_now).
        /// </summary>
        private const int MaxResponsePayloadChars = 5200;
        private const int EnvelopeReserveChars = 1200;
        private const int AvailablePayloadChars = 2400;
        private const int FinishedPayloadChars = 1600;

        public string Name => "get_research_status";

        public string Description => "Current research project and available next projects with costs.";

        public object ParametersSchema => new
        {
            type = "object",
            properties = new { }
        };

        public async Task<string> Execute(JObject args)
        {
            string extraErr = ToolArgs.RejectExtra(args);
            if (extraErr != null)
            {
                return JsonConvert.SerializeObject(new { error = extraErr });
            }

            await MainThreadDispatcher.EnsureGameLoadedAsync().ConfigureAwait(false);
            return await MainThreadDispatcher.EnqueueAsync(() =>
            {
                var researchManager = Find.ResearchManager;
                if (researchManager == null)
                {
                    return JsonConvert.SerializeObject(new { error = "research manager is not available" });
                }

                var currentProject = researchManager.GetProject();
                object current = null;
                if (currentProject != null)
                {
                    float progress = (float)Math.Round((double)currentProject.ProgressPercent, 2);
                    current = new
                    {
                        def_name = currentProject.defName,
                        label = currentProject.label,
                        progress = progress,
                        progress_percent = progress
                    };
                }

                var allDefs = DefDatabase<ResearchProjectDef>.AllDefs ?? Enumerable.Empty<ResearchProjectDef>();

                var availableItems = allDefs
                    .Where(p => p != null && !p.IsFinished && p.CanStartNow)
                    .OrderBy(p => (int)p.techLevel)
                    .ThenBy(p => p.defName, StringComparer.Ordinal)
                    .Select(p => (object)new
                    {
                        def_name = p.defName,
                        label = p.label,
                        tech_level = p.techLevel.ToString(),
                        base_cost = (int)p.baseCost,
                        can_start_now = p.CanStartNow
                    })
                    .ToList();

                var availableSlice = BudgetSlice(availableItems, AvailablePayloadChars);

                var finishedItems = allDefs
                    .Where(p => p != null && p.IsFinished)
                    .OrderBy(p => (int)p.techLevel)
                    .ThenBy(p => p.defName, StringComparer.Ordinal)
                    .Select(p => (object)new
                    {
                        def_name = p.defName,
                        label = p.label,
                        tech_level = p.techLevel.ToString()
                    })
                    .ToList();

                var finishedSlice = BudgetSlice(finishedItems, FinishedPayloadChars);

                int available_returned = availableSlice.AcceptedCount;
                int available_total = availableSlice.TotalCount;
                int available_dropped = availableSlice.Dropped;

                int finished_returned = finishedSlice.AcceptedCount;
                int finished_total = finishedSlice.TotalCount;
                int finished_dropped = finishedSlice.Dropped;

                var responseDict = new Dictionary<string, object>
                {
                    ["current"] = current,
                    ["available"] = availableSlice.Items,
                    ["available_returned"] = available_returned,
                    ["available_total"] = available_total,
                    ["available_dropped"] = available_dropped,
                    ["finished"] = finishedSlice.Items,
                    ["finished_returned"] = finished_returned,
                    ["finished_total"] = finished_total,
                    ["finished_dropped"] = finished_dropped
                };

                var notes = new List<string>();
                if (availableSlice.Truncated)
                {
                    notes.Add($"available truncated: {available_dropped} of {available_total} not listed (ordered by tech level)");
                }
                if (finishedSlice.Truncated)
                {
                    notes.Add($"finished truncated: {finished_dropped} of {finished_total} not listed");
                }
                if (notes.Count > 0)
                {
                    responseDict["note"] = string.Join("; ", notes);
                }

                return JsonConvert.SerializeObject(responseDict);
            }).ConfigureAwait(false);
        }

        private static ToolPayloadBudget.Slice<object> BudgetSlice(List<object> items, int payloadChars) =>
            ToolPayloadBudget.SelectPrefix(items, item => JsonConvert.SerializeObject(item), payloadChars);
    }
}
