using System;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RimAssistant.Automations;
using RimAssistant.Core;
using Verse;

namespace RimAssistant.Tools
{
    /// <summary>
    /// Agent tool to inspect colony goals (resource limits for WoodLog and Food,
    /// current map stock, assigned designations, and food chain state).
    /// </summary>
    public class GetGoalsTool : ITool
    {
        public string Name => "get_goals";

        public string Description => "Snapshot of colony goals: resource limits (WoodLog, Food), current stock on map, assigned designations, and food chain state for foraging and hunting.";

        public object ParametersSchema => new
        {
            type = "object",
            properties = new { },
            required = Array.Empty<string>()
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
                var comp = AutomationsComponent.Get();
                if (comp == null)
                {
                    return JsonConvert.SerializeObject(new { error = "automations component is not available" });
                }

                var snapshot = comp.BuildGoalsSnapshot(Find.CurrentMap);
                return JsonConvert.SerializeObject(snapshot);
            }).ConfigureAwait(false);
        }
    }
}
