using System;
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
    /// Tool to set the active colony research project.
    /// </summary>
    public class SetResearchTargetTool : ITool
    {
        public string Name => "set_research_target";

        public string Description => "Starts researching a project by its defName.";

        public object ParametersSchema => new
        {
            type = "object",
            properties = new
            {
                project_def = new
                {
                    type = "string",
                    description = "ResearchProjectDef defName"
                }
            },
            required = new[] { "project_def" }
        };

        public async Task<string> Execute(JObject args)
        {
            string extraErr = ToolArgs.RejectExtra(args, "project_def");
            if (extraErr != null)
            {
                return JsonConvert.SerializeObject(new { error = extraErr });
            }

            if (args == null)
            {
                return JsonConvert.SerializeObject(new { error = "project_def is required" });
            }

            string projectDef = args["project_def"]?.Value<string>();
            if (string.IsNullOrWhiteSpace(projectDef))
            {
                return JsonConvert.SerializeObject(new { error = "project_def is required" });
            }

            await MainThreadDispatcher.EnsureGameLoadedAsync().ConfigureAwait(false);
            return await MainThreadDispatcher.EnqueueAsync(() =>
            {
                var researchManager = Find.ResearchManager;
                if (researchManager == null)
                {
                    return JsonConvert.SerializeObject(new { error = "research manager is not available" });
                }

                var project = DefDatabase<ResearchProjectDef>.GetNamedSilentFail(projectDef);
                if (project == null)
                {
                    var didYouMean = DefFuzzy.TopMatches(projectDef, DefDatabase<ResearchProjectDef>.AllDefs.Select(p => p.defName), 3);
                    return JsonConvert.SerializeObject(new
                    {
                        error = $"research project not found: {projectDef}",
                        did_you_mean = didYouMean
                    });
                }

                if (project.IsFinished)
                {
                    return JsonConvert.SerializeObject(new { error = $"project {projectDef} is already finished" });
                }

                if (!project.CanStartNow)
                {
                    return JsonConvert.SerializeObject(new { error = $"project {projectDef} is not available now (missing prerequisites or research bench)" });
                }

                researchManager.SetCurrentProject(project);

                return JsonConvert.SerializeObject(new
                {
                    project_def = project.defName,
                    label = project.label,
                    base_cost = (int)project.baseCost
                });
            }).ConfigureAwait(false);
        }
    }
}
