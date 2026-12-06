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
    /// Agent tool to draft a colony goal proposal (resource limit for WoodLog or Food).
    /// Stores the proposal as a draft pending player approval in the Automations tab;
    /// never applies goals or rules.
    /// </summary>
    public class ProposeGoalTool : ITool
    {
        public string Name => "propose_goal";

        public string Description => "Drafts a colony goal (resource limit for WoodLog or Food) for the player to review in the Automations tab; never applies goals or rules.";

        public object ParametersSchema => new
        {
            type = "object",
            properties = new
            {
                resource = new
                {
                    type = "string",
                    @enum = new[] { "WoodLog", "Food" },
                    description = "Colony goal resource"
                },
                target = new
                {
                    type = "integer",
                    description = "Target stock count (1..9999)"
                },
                enabled = new
                {
                    type = "boolean",
                    description = "Enabled flag (default true)"
                }
            },
            required = new[] { "resource", "target" }
        };

        public async Task<string> Execute(JObject args)
        {
            string extraErr = ToolArgs.RejectExtra(args, "resource", "target", "enabled");
            if (extraErr != null)
            {
                return JsonConvert.SerializeObject(new { error = extraErr });
            }

            if (!GoalOps.TryParseGoalProposal(args, out var draft, out string parseError))
            {
                return JsonConvert.SerializeObject(new { error = parseError });
            }

            await MainThreadDispatcher.EnsureGameLoadedAsync().ConfigureAwait(false);
            return await MainThreadDispatcher.EnqueueAsync(() =>
            {
                var comp = AutomationsComponent.Get();
                if (comp == null)
                {
                    return JsonConvert.SerializeObject(new { error = "automations component is not available" });
                }

                if (Find.TickManager != null)
                {
                    draft.createdTick = Find.TickManager.TicksGame;
                }
                comp.AddPendingGoal(draft);

                return JsonConvert.SerializeObject(new
                {
                    pending = true,
                    note = "awaiting player approval in the Automations tab"
                });
            }).ConfigureAwait(false);
        }
    }
}
