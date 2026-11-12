using Verse;

namespace RimAssistant
{
    /// <summary>
    /// Persistent configuration settings for the RimAssistant mod.
    /// Serialized via Verse Scribe into RimWorld mod settings.
    /// </summary>
    public class RimAssistantSettings : ModSettings
    {
        // Factory default lives in one place so the field, the Scribe default and the fallbacks stay in sync.
        public const string DefaultLlmModel = "qwen4-35b-a3b";

        public string LlmBaseUrl = "http://localhost:8090/v1";
        public string LlmModel = DefaultLlmModel;
        public string ApiKey = string.Empty;
        public int HttpPort = 8766;
        public int MaxIterations = 0; // 0 = unlimited
        // Factory default lives in ContextBudget so the field, the Scribe default, the UI and the
        // derived floor cannot drift apart. 124K chars needs llama.cpp n_ctx >= 65536.
        public int ContextLimitKChars = RimAssistant.Agent.ContextBudget.DefaultContextKChars;
        public bool EnableDevTools = false;
        public bool EnableCheats = false;
        public bool AgentKnowledgeEnabled = false;
        /// <summary>
        /// When on, the agent writes a detailed journal (LLM requests/responses, tool calls with
        /// args and outcomes, run lifecycle, exceptions) to the mod log file
        /// Config/RimAssistant/RimAssistant.log (5 MiB rotation). Off by default: Player.log
        /// (Verse.Log) behaviour is unchanged and no journal file is created.
        /// </summary>
        public bool EnableLogging = false;
        public string ChatHotkey = "F12";
        public string ThinkingLevel = "off";
        public int LlmTimeoutSeconds = 300;

        // Iteration 24 — Automations v0 (rules live in the save; settings hold only
        // defaults, the hard per-pass cap, and an emergency kill switch).
        public int AutomationDefaultIntervalTicks = 2500;
        public int AutomationLimitPerPassCap = 50;
        public bool AutomationsDisabled = false;

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref LlmBaseUrl, "llmBaseUrl", "http://localhost:8090/v1");
            Scribe_Values.Look(ref LlmModel, "llmModel", DefaultLlmModel);
            Scribe_Values.Look(ref ApiKey, "apiKey", string.Empty);
            Scribe_Values.Look(ref HttpPort, "httpPort", 8766);
            Scribe_Values.Look(ref MaxIterations, "maxIterations", 0);
            Scribe_Values.Look(ref ContextLimitKChars, "contextLimitKChars", RimAssistant.Agent.ContextBudget.DefaultContextKChars);
            Scribe_Values.Look(ref EnableDevTools, "enableDevTools", false);
            Scribe_Values.Look(ref EnableCheats, "enableCheats", false);
            Scribe_Values.Look(ref AgentKnowledgeEnabled, "agentKnowledgeEnabled", false);
            Scribe_Values.Look(ref EnableLogging, "enableLogging", false);
            Scribe_Values.Look(ref ChatHotkey, "chatHotkey", "F12");
            Scribe_Values.Look(ref ThinkingLevel, "thinkingLevel", "off");
            Scribe_Values.Look(ref LlmTimeoutSeconds, "llmTimeoutSeconds", 300);
            Scribe_Values.Look(ref AutomationDefaultIntervalTicks, "automationDefaultIntervalTicks", 2500);
            Scribe_Values.Look(ref AutomationLimitPerPassCap, "automationLimitPerPassCap", 50);
            Scribe_Values.Look(ref AutomationsDisabled, "automationsDisabled", false);

            // Load-side clamp: an older build (or a hand-edited config XML) could hold a budget
            // below what the built-in prompt alone needs, which made every request die with
            // "message too long". Same helper as the settings UI and WriteSettings.
            ContextLimitKChars = RimAssistant.Agent.ContextBudget.ClampKChars(ContextLimitKChars);
        }
    }
}
