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
    public class SetResearchPriorityTool : ITool
    {
        public string Name => "set_research_priority";

        public string Description => "Sets the research project to work on now (1.6 has no queue).";

        public object ParametersSchema => new
        {
            type = "object",
            properties = new
            {
                def_name = new
                {
                    type = "string",
                    description = "ResearchProjectDef defName"
                }
            },
            required = new[] { "def_name" }
        };

        public async Task<string> Execute(JObject args)
        {
            string extraErr = ToolArgs.RejectExtra(args, "def_name");
            if (extraErr != null)
            {
                return JsonConvert.SerializeObject(new { error = extraErr });
            }

            if (args == null)
            {
                return JsonConvert.SerializeObject(new { error = "def_name is required" });
            }

            string defName = args["def_name"]?.Value<string>();
            if (string.IsNullOrWhiteSpace(defName))
            {
                return JsonConvert.SerializeObject(new { error = "def_name is required" });
            }

            await MainThreadDispatcher.EnsureGameLoadedAsync().ConfigureAwait(false);
            return await MainThreadDispatcher.EnqueueAsync(() =>
            {
                var researchManager = Find.ResearchManager;
                if (researchManager == null)
                {
                    return JsonConvert.SerializeObject(new { error = "research manager is not available" });
                }

                var def = DefDatabase<ResearchProjectDef>.GetNamedSilentFail(defName);
                if (def == null)
                {
                    var didYouMean = DefFuzzy.TopMatches(defName, DefDatabase<ResearchProjectDef>.AllDefs.Select(p => p.defName), 3);
                    return JsonConvert.SerializeObject(new
                    {
                        error = $"research project not found: {defName}",
                        did_you_mean = didYouMean
                    });
                }

                if (def.IsFinished)
                {
                    return JsonConvert.SerializeObject(new { error = $"project {defName} is already finished" });
                }

                if (!def.CanStartNow)
                {
                    var missingPrereqs = def.prerequisites?.Where(p => p != null && !p.IsFinished).Select(p => p.defName).ToList() ?? new List<string>();
                    if (missingPrereqs.Count > 0)
                    {
                        return JsonConvert.SerializeObject(new
                        {
                            error = $"project {defName} cannot be started now; unfinished prerequisites: {string.Join(", ", missingPrereqs)}",
                            unmet_prerequisites = missingPrereqs
                        });
                    }

                    return JsonConvert.SerializeObject(new
                    {
                        error = $"project {defName} cannot be started now (missing prerequisites or required bench)"
                    });
                }

                researchManager.SetCurrentProject(def);

                float progress = (float)Math.Round((double)def.ProgressPercent, 2);
                return JsonConvert.SerializeObject(new
                {
                    ok = true,
                    current_project = def.defName,
                    progress = progress
                });
            }).ConfigureAwait(false);
        }
    }
}
