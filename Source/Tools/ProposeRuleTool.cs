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
    /// Agent tool to draft a colony automation conveyor rule proposal.
    /// Stores the proposal as a draft pending player approval in the Automations tab;
    /// never activates or deletes rules.
    /// </summary>
    public class ProposeRuleTool : ITool
    {
        public string Name => "propose_rule";

        public string Description => "Drafts a colony automation conveyor rule (trigger/source/action) for the player to review in the Automations tab; never activates rules.";

        public object ParametersSchema => new
        {
            type = "object",
            properties = new
            {
                name = new
                {
                    type = "string",
                    description = "Optional rule name"
                },
                trigger = new
                {
                    type = "object",
                    properties = new
                    {
                        mode = new
                        {
                            type = "string",
                            @enum = new[] { "stock", "always" },
                            description = "'stock': count < target"
                        },
                        thing_def = new
                        {
                            type = "string",
                            description = "ThingDef to track (stock mode)"
                        },
                        count = new
                        {
                            type = "integer",
                            description = "Target stock count (1..100000)"
                        }
                    },
                    required = new[] { "mode", "count" },
                    description = "When the rule runs"
                },
                source = new
                {
                    type = "object",
                    properties = new
                    {
                        selector = new
                        {
                            type = "string",
                            @enum = new[] { "plantsHarvestable", "plantsMature", "zoneEmptyCells", "oreVeins" },
                            description = "Target selector"
                        },
                        area = new
                        {
                            type = "string",
                            @enum = new[] { "none", "home", "zone" },
                            description = "Area scope (default all map)"
                        },
                        zone_id = new
                        {
                            type = "integer",
                            description = "Zone id when area=zone"
                        },
                        def_names = new
                        {
                            type = "array",
                            items = new { type = "string" },
                            description = "Filter target defNames"
                        },
                        wild_only = new
                        {
                            type = "boolean",
                            description = "Wild plants only"
                        }
                    },
                    required = new[] { "selector" },
                    description = "What to target"
                },
                action = new
                {
                    type = "object",
                    properties = new
                    {
                        designation = new
                        {
                            type = "string",
                            @enum = new[] { "CutPlant", "HarvestPlant", "Mine", "Monitor" },
                            description = "Designation kind"
                        },
                        cleanup = new
                        {
                            type = "string",
                            @enum = new[] { "own_only", "none" },
                            description = "Cleanup policy (default own_only)"
                        }
                    },
                    required = new[] { "designation" },
                    description = "Designation + cleanup"
                },
                limit = new
                {
                    type = "integer",
                    description = "Designations per pass (default 10)"
                },
                sort = new
                {
                    type = "string",
                    @enum = new[] { "score", "distance", "yield", "hunt" },
                    description = "Sort order (default score)"
                }
            },
            required = new[] { "trigger", "source", "action" }
        };

        public async Task<string> Execute(JObject args)
        {
            string extraErr = ToolArgs.RejectExtra(args, "name", "trigger", "source", "action", "limit", "sort");
            if (extraErr != null)
            {
                return JsonConvert.SerializeObject(new { error = extraErr });
            }

            if (!AutomationOps.TryParsePipelineProposal(args, out var proposal, out string parseError))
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

                proposal.mapTile = Find.CurrentMap?.Tile ?? -1;
                if (Find.TickManager != null)
                {
                    proposal.createdTick = Find.TickManager.TicksGame;
                }
                comp.AddPending(proposal);

                return JsonConvert.SerializeObject(new
                {
                    pending = true,
                    note = "awaiting player approval in the Automations tab"
                });
            }).ConfigureAwait(false);
        }
    }
}
