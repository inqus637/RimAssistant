using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RimAssistant.Core;

namespace RimAssistant.Tools
{
    /// <summary>
    /// Central registry of tools available to the autonomous agent.
    /// Handles tool registration, execution dispatching, and OpenAI/API schema generation.
    /// </summary>
    public static partial class ToolRegistry
    {
        private static readonly Dictionary<string, ITool> Tools = new Dictionary<string, ITool>(StringComparer.OrdinalIgnoreCase);

        static partial void RegisterCheatTools();

        private static bool CheatsEnabled => RimAssistant_Mod.Settings?.EnableCheats == true;

        /// <summary>
        /// Tools that WRITE to the knowledge base. Hidden from the LLM surface and blocked
        /// in Execute unless the author enables "Agent may write knowledge" in ModSettings —
        /// the agent's automatic note-taking polluted the base with trivia otherwise.
        /// </summary>
        private static readonly HashSet<string> KnowledgeWriteToolNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "save_knowledge", "delete_knowledge"
        };

        private static bool KnowledgeWriteEnabled => RimAssistant_Mod.Settings?.AgentKnowledgeEnabled == true;

        private static bool KnowledgeWriteAllowed(string name)
        {
            return KnowledgeWriteEnabled || !KnowledgeWriteToolNames.Contains(name ?? string.Empty);
        }

        static ToolRegistry()
        {
            Register(new GetColonySummaryTool());
            Register(new ChopWoodTool());
            Register(new PlaceBlueprintTool());
            Register(new ScanAreaTool());
            Register(new CreateStockpileTool());
            Register(new UpdateStockpileTool());
            Register(new DeleteZoneTool());
            Register(new GetFarmingOverviewTool());
            Register(new CreateFarmPlotTool());
            Register(new ManageFarmTool());
            Register(new RemoveDesignationTool());
            Register(new GetZonesTool());
            Register(new ListWorkTablesTool());
            Register(new AddBillTool());
            Register(new SetWorkPriorityTool());
            Register(new OrderPawnTool());
            Register(new SetResearchTargetTool());
            Register(new GetResearchStatusTool());
            Register(new GetColonyNeedsTool());
            Register(new GetColonyAlertsTool());
            Register(new GetPawnsTool());
            Register(new LookupDefsTool());
            Register(new GetThreatSummaryTool());
            Register(new GetWeatherTool());
            Register(new GetGameClockTool());
            Register(new ScanOreTool());
            Register(new UpdateBillTool());
            Register(new SuspendBillTool());
            Register(new RemoveBillTool());
            Register(new ReorderBillTool());
            Register(new ClearTableBillsTool());
            Register(new GetStorageStatusTool());
            Register(new TogglePowerTool());
            Register(new GetPowerStatusTool());
            Register(new SetTimeAssignmentTool());
            Register(new SetWorkPriorityBatchTool());
            Register(new GetPawnInventoryTool());
            Register(new GetPawnDetailsTool());
            Register(new GetSocialStateTool());
            Register(new DraftPawnTool());
            Register(new GetRoomsTool());
            Register(new DesignateAreaTool());
            Register(new SetForbiddenTool());
            Register(new GetZoneAnalysisTool());
            Register(new HaulItemsTool());
            Register(new GetPlaybookTool());
            Register(new SaveKnowledgeTool()); // save_knowledge
            Register(new GetKnowledgeTool());
            Register(new ListKnowledgeTool());
            Register(new DeleteKnowledgeTool());
            Register(new ManageNotesTool());
            Register(new ProposeRuleTool());
            Register(new GetGoalsTool());
            Register(new ProposeGoalTool());
            Register(new SetResearchPriorityTool());
            Register(new GetBaseOverviewTool());
            Register(new FindBuildLocationTool());
            Register(new BuildRoomTool());
            Register(new PlaceInRoomTool());
            Register(new ModifyRoomTool());
            Register(new ManageProjectTool());
            Register(new AuditColonyBuildingsTool());
            RegisterCheatTools();
        }

        /// <summary>
        /// Registers a tool into the registry.
        /// </summary>
        public static void Register(ITool tool)
        {
            if (tool == null) throw new ArgumentNullException(nameof(tool));
            lock (Tools)
            {
                Tools[tool.Name] = tool;
            }
        }

        /// <summary>
        /// Returns all registered tools.
        /// </summary>
        public static IReadOnlyDictionary<string, ITool> GetAll()
        {
            lock (Tools)
            {
                return new Dictionary<string, ITool>(Tools, StringComparer.OrdinalIgnoreCase);
            }
        }

        /// <summary>
        /// Produces tool schemas for the /api/v1/tools endpoint.
        /// </summary>
        public static List<ToolSchema> Schemas()
        {
            bool cheats = CheatsEnabled;
            lock (Tools)
            {
                return Tools.Values
                    .Where(t => CheatGate.IsAllowed(t.Name, CheatToolNames, cheats) && KnowledgeWriteAllowed(t.Name))
                    .Select(t => new ToolSchema
                    {
                        Name = t.Name,
                        Description = t.Description,
                        Parameters = t.ParametersSchema
                    }).ToList();
            }
        }

        /// <summary>
        /// Formats registered tools into OpenAI function calling format.
        /// </summary>
        public static List<object> GetOpenAiTools()
        {
            bool cheats = CheatsEnabled;
            lock (Tools)
            {
                return Tools.Values
                    .Where(t => CheatGate.IsAllowed(t.Name, CheatToolNames, cheats) && KnowledgeWriteAllowed(t.Name))
                    .Select(t => (object)new
                    {
                        type = "function",
                        function = new
                        {
                            name = t.Name,
                            description = t.Description,
                            parameters = t.ParametersSchema
                        }
                    }).ToList();
            }
        }

        /// <summary>
        /// Executes a tool by name with arguments and guarantees a non-throwing JSON envelope {ok, data|error}.
        /// Single choke point for every tool invocation (agent loop via the LlmAdapter executor
        /// and the HTTP dev endpoint): times the execution and records it in the agent journal
        /// when EnableLogging is on — the journal derives ok/error from the envelope itself.
        /// </summary>
        public static async Task<string> Execute(string name, string argsJson)
        {
            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            string result = await ExecuteCoreAsync(name, argsJson).ConfigureAwait(false);
            stopwatch.Stop();
            AgentJournal.ToolExecuted(name, argsJson, result, stopwatch.ElapsedMilliseconds);
            return result;
        }

        private static async Task<string> ExecuteCoreAsync(string name, string argsJson)
        {
            try
            {
                if (string.IsNullOrEmpty(name))
                {
                    return JsonConvert.SerializeObject(new { ok = false, error = "Tool name cannot be empty." });
                }

                if (IsCheatTool(name) && !CheatsEnabled)
                {
                    return JsonConvert.SerializeObject(new { ok = false, error = $"Unknown tool '{name}'." });
                }

                if (!KnowledgeWriteAllowed(name))
                {
                    return JsonConvert.SerializeObject(new { ok = false, error = $"Unknown tool '{name}'." });
                }

                ITool tool;
                lock (Tools)
                {
                    if (!Tools.TryGetValue(name, out tool))
                    {
                        return JsonConvert.SerializeObject(new { ok = false, error = $"Unknown tool '{name}'." });
                    }
                }

                JObject argsObj;
                try
                {
                    argsObj = string.IsNullOrWhiteSpace(argsJson) ? new JObject() : JObject.Parse(argsJson);
                }
                catch (Exception ex)
                {
                    return JsonConvert.SerializeObject(new { ok = false, error = $"Invalid JSON arguments: {ex.Message}" });
                }

                string rawResult = await tool.Execute(argsObj).ConfigureAwait(false);

                if (string.IsNullOrWhiteSpace(rawResult))
                {
                    return JsonConvert.SerializeObject(new { ok = true, data = new { } });
                }

                try
                {
                    var token = JToken.Parse(rawResult);
                    if (token is JObject obj)
                    {
                        if (obj["ok"] != null)
                        {
                            return rawResult;
                        }
                        if (obj["error"] != null)
                        {
                            // Preserve auxiliary error fields (e.g. did_you_mean suggestions)
                            // while keeping the {ok:false, error} contract intact.
                            var errorObj = new JObject
                            {
                                ["ok"] = false,
                                ["error"] = obj["error"].ToString()
                            };
                            foreach (var prop in obj.Properties())
                            {
                                if (prop.Name != "ok" && prop.Name != "error")
                                {
                                    errorObj[prop.Name] = prop.Value;
                                }
                            }
                            return errorObj.ToString(Formatting.None);
                        }
                        return JsonConvert.SerializeObject(new { ok = true, data = token });
                    }
                    return JsonConvert.SerializeObject(new { ok = true, data = token });
                }
                catch
                {
                    return JsonConvert.SerializeObject(new { ok = true, data = rawResult });
                }
            }
            catch (Exception ex)
            {
                return JsonConvert.SerializeObject(new { ok = false, error = ex.Message });
            }
        }
    }
}
