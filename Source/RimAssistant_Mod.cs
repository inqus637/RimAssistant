using System;
using System.Linq;
using RimAssistant.Agent;
using RimAssistant.Core;
using RimAssistant.UI;
using UnityEngine;
using Verse;

namespace RimAssistant
{
    /// <summary>
    /// Main mod class for RimAssistant.
    /// Handles mod initialization, starting persistent services, and rendering mod settings.
    /// </summary>
    public class RimAssistant_Mod : Mod
    {
        public static RimAssistant_Mod Instance { get; private set; }
        public static ModContentPack ModContent { get; private set; }
        public static RimAssistantSettings Settings { get; private set; }

        private static bool _serverStarted = false;
        private static readonly object _serverLock = new object();

        private string _httpPortBuffer;
        private string _maxIterationsBuffer;
        private string _contextLimitKCharsBuffer;
        private string _llmTimeoutSecondsBuffer;
        private string _automationIntervalBuffer;
        private string _automationCapBuffer;
        private string _restartStatusMessage;

        public RimAssistant_Mod(ModContentPack content) : base(content)
        {
            Instance = this;
            ModContent = content;
            Settings = GetSettings<RimAssistantSettings>();
            try
            {
                // Optional detailed agent journal (EnableLogging): wire path/warning defaults and
                // the PerWorldState reset hook before anything can log.
                AgentJournal.Initialize();

                string configPath = System.IO.Path.Combine(Verse.GenFilePaths.ConfigFolderPath, "Mod_RimAssistant_Knowledge.xml");
                KnowledgeStore.ConfigPathProvider = () => configPath;
                KnowledgeStore.SeedProvider = () => RimAssistant.Tools.KnowledgeCatalog.Topics
                    .Select(t => new KnowledgeEntry { Topic = t.Name, Text = RimAssistant.Tools.EmbeddedKnowledge.Read(t.Name), Source = "seed", CreatedTick = 0 })
                    .ToList();
                KnowledgeStore.ErrorLogger = msg => Log.Error($"[RimAssistant] {msg}");
                KnowledgeStore.Load();

                string promptConfigPath = System.IO.Path.Combine(Verse.GenFilePaths.ConfigFolderPath, "Mod_RimAssistant_Prompt.xml");
                PromptOverrideStore.ConfigPathProvider = () => promptConfigPath;
                PromptOverrideStore.ErrorLogger = msg => Log.Error($"[RimAssistant] {msg}");
                PromptOverrideStore.Load();

                ResponseWriter.WarningLogger = msg => Log.Warning(msg);

                RimAssistant.Automations.AutomationTemplates.TemplatesPathProvider = () =>
                {
                    string rootDir = ModContent?.RootDir;
                    if (!string.IsNullOrEmpty(rootDir))
                    {
                        return System.IO.Path.Combine(rootDir, "Templates", "automations_templates.xml");
                    }
                    return null;
                };
                RimAssistant.Automations.AutomationTemplates.WarningLogger = msg => Log.Warning(msg);

                ConversationStore.ErrorLogger = msg =>
                {
                    Log.Warning($"[RimAssistant] {msg}");
                    AgentLog.Error("conversation_lost", msg);
                };
            }
            catch (Exception ex)
            {
                Log.Warning($"[RimAssistant] Failed to initialize KnowledgeStore: {ex.Message}");
            }
            EnsureStarted();
        }

        /// <summary>
        /// Guarantees that the persistent dispatcher, agent loop, and HTTP server are started only once upon mod load.
        /// </summary>
        public static void EnsureStarted()
        {
            if (_serverStarted)
                return;

            lock (_serverLock)
            {
                if (_serverStarted)
                    return;

                try
                {
                    MainThreadDispatcher.EnsureInstance();
                    AgentLoop.Initialize();
                    AgentHttpServer.StartServer();
                    _serverStarted = AgentHttpServer.IsRunning;
                    if (!_serverStarted)
                    {
                        Log.Error("[RimAssistant] Failed to start AgentHttpServer: listener is not running.");
                    }
                }
                catch (Exception ex)
                {
                    _serverStarted = AgentHttpServer.IsRunning;
                    Log.Error($"[RimAssistant] Failed to start AgentHttpServer from Mod: {ex.Message}");
                }
            }
        }

        public override string SettingsCategory() => "RimAssistant";

        public override void DoSettingsWindowContents(Rect inRect)
        {
            // RimWorld 1.6 Dialog_ModSettings calls this with a FIXED inner rect
            // (measured live: x=0, y=40, width=864, height=584) and no outer scroll view,
            // so anything drawn past inRect.bottom is clipped forever. A Unity-GUI scroll
            // view never engaged here and section nesting broke the layout, so per the
            // author's decision the page uses a deterministic manual layout instead:
            // - both editor buttons are drawn unconditionally via Widgets.ButtonText on
            //   explicit rects in the top row => always visible the moment the window opens;
            // - two independent Listing_Standard columns (Begin(Rect) is a Widgets.BeginGroup
            //   clipped to the rect) below, each <= 6 plain "Label + field" rows, which fit
            //   the minimum window height at typical widths (verified at 864px and ~700px).
            Text.Font = GameFont.Small;

            float topRowHeight = 41f;
            float topGap = 8f;
            float halfTop = (inRect.width - topGap) * 0.5f;
            if (Widgets.ButtonText(new Rect(inRect.x, inRect.y, halfTop, topRowHeight), "Edit knowledge base…"))
            {
                Window_KnowledgeEditor.OpenOrFocus();
            }
            if (Widgets.ButtonText(new Rect(inRect.x + halfTop + topGap, inRect.y, halfTop, topRowHeight), "Edit system prompt…"))
            {
                Window_PromptEditor.OpenOrFocus();
            }

            float columnGap = 16f;
            float columnGapBelowButtons = 12f;
            float columnTop = inRect.y + topRowHeight + columnGapBelowButtons;
            float columnWidth = (inRect.width - columnGap) * 0.5f;
            float columnHeight = inRect.height - topRowHeight - columnGapBelowButtons;

            // Left column: LLM connection + HTTP server controls.
            Listing_Standard left = new Listing_Standard();
            left.Begin(new Rect(inRect.x, columnTop, columnWidth, columnHeight));

            left.Label("LLM Base URL:");
            Settings.LlmBaseUrl = left.TextEntry(Settings.LlmBaseUrl ?? string.Empty);

            left.Label("LLM Model:");
            Settings.LlmModel = left.TextEntry(Settings.LlmModel ?? string.Empty);

            left.Label("API Key (optional):");
            Settings.ApiKey = left.TextEntry(Settings.ApiKey ?? string.Empty);

            left.Label("Chat Hotkey (e.g. F12, None):");
            Settings.ChatHotkey = left.TextEntry(Settings.ChatHotkey ?? "F12");

            left.Label("HTTP Port:");
            if (_httpPortBuffer == null)
            {
                _httpPortBuffer = Settings.HttpPort.ToString();
            }
            left.TextFieldNumeric(ref Settings.HttpPort, ref _httpPortBuffer, 1, 65535);

            // NOTE: Changing HttpPort and closing the settings window does NOT auto-restart the server.
            // Server restarts are triggered explicitly via this button or by restarting the game.
            if (left.ButtonText("Restart HTTP server"))
            {
                WriteSettings();
                if (AgentHttpServer.RestartServer(out string error))
                {
                    _restartStatusMessage = $"Server restarted on port {Settings.HttpPort}";
                }
                else
                {
                    _restartStatusMessage = $"Restart failed: {error}";
                }
            }
            if (!string.IsNullOrEmpty(_restartStatusMessage))
            {
                Color oldColor = GUI.color;
                GUI.color = AgentHttpServer.IsRunning ? Color.green : Color.red;
                left.Label(_restartStatusMessage);
                GUI.color = oldColor;
            }

            left.End();

            // Right column: agent parameters and toggles.
            Listing_Standard right = new Listing_Standard();
            right.Begin(new Rect(inRect.x + columnWidth + columnGap, columnTop, columnWidth, columnHeight));

            right.Label("Max Iterations (0 = unlimited):");
            if (_maxIterationsBuffer == null)
            {
                _maxIterationsBuffer = Settings.MaxIterations.ToString();
            }
            right.TextFieldNumeric(ref Settings.MaxIterations, ref _maxIterationsBuffer, 0, 10000);

            int minContextKChars = ContextBudget.MinimumContextKChars();
            right.Label($"Context Limit (K chars) [min {minContextKChars}]:");
            if (_contextLimitKCharsBuffer == null)
            {
                _contextLimitKCharsBuffer = Settings.ContextLimitKChars.ToString();
            }
            right.TextFieldNumeric(ref Settings.ContextLimitKChars, ref _contextLimitKCharsBuffer, minContextKChars, ContextBudget.MaxContextKChars);
            // TextFieldNumeric clamps only what is typed into it; clamp the live value as well so
            // a number written by an older build or straight into the config XML cannot survive.
            Settings.ContextLimitKChars = ContextBudget.ClampKChars(Settings.ContextLimitKChars);

            right.Label("LLM timeout (s):");
            if (_llmTimeoutSecondsBuffer == null)
            {
                _llmTimeoutSecondsBuffer = Settings.LlmTimeoutSeconds.ToString();
            }
            right.TextFieldNumeric(ref Settings.LlmTimeoutSeconds, ref _llmTimeoutSecondsBuffer, 10, 3600);

            switch (Settings.ThinkingLevel?.Trim().ToLowerInvariant())
            {
                case "low":
                    Settings.ThinkingLevel = "low";
                    break;
                case "medium":
                    Settings.ThinkingLevel = "medium";
                    break;
                case "high":
                    Settings.ThinkingLevel = "high";
                    break;
                default:
                    Settings.ThinkingLevel = "off";
                    break;
            }

            if (right.ButtonText($"Thinking: {Settings.ThinkingLevel}"))
            {
                switch (Settings.ThinkingLevel)
                {
                    case "off":
                        Settings.ThinkingLevel = "low";
                        break;
                    case "low":
                        Settings.ThinkingLevel = "medium";
                        break;
                    case "medium":
                        Settings.ThinkingLevel = "high";
                        break;
                    case "high":
                    default:
                        Settings.ThinkingLevel = "off";
                        break;
                }
            }

            right.CheckboxLabeled("Enable DevTools", ref Settings.EnableDevTools);
            right.CheckboxLabeled("Enable cheats (dev/test)", ref Settings.EnableCheats);
            right.CheckboxLabeled("Agent may write knowledge", ref Settings.AgentKnowledgeEnabled);
            right.Label("Note: cheat toggles apply immediately — no restart needed.");
            // Optional detailed agent journal (LLM requests/responses, tool calls, exceptions) in
            // Config/RimAssistant/RimAssistant.log. One plain checkbox row keeps the fixed-height
            // page (no scroll view in 1.6) within its layout budget.
            right.CheckboxLabeled("Enable detailed agent logging (mod log file)", ref Settings.EnableLogging);

            // Iteration 24 — Automations defaults block, compact on purpose: labeled numeric
            // rows keep label+field on ONE line (no scroll view exists on this fixed-height
            // page, so vertical economy keeps everything visible).
            if (_automationIntervalBuffer == null)
            {
                _automationIntervalBuffer = Settings.AutomationDefaultIntervalTicks.ToString();
            }
            if (_automationCapBuffer == null)
            {
                _automationCapBuffer = Settings.AutomationLimitPerPassCap.ToString();
            }
            right.TextFieldNumericLabeled("Automations interval (ticks)", ref Settings.AutomationDefaultIntervalTicks, ref _automationIntervalBuffer, 250, 600000);
            right.TextFieldNumericLabeled("Automations limit/pass cap", ref Settings.AutomationLimitPerPassCap, ref _automationCapBuffer, 1, 1000);
            right.CheckboxLabeled("Disable automations (emergency)", ref Settings.AutomationsDisabled);

            right.End();

            base.DoSettingsWindowContents(inRect);
        }

        public override void WriteSettings()
        {
            // Persist only a budget the cascade can actually honour (derived from the built-in
            // prompt, the KNOWLEDGE INDEX budget and the JSON slack — see ContextBudget).
            Settings.ContextLimitKChars = ContextBudget.ClampKChars(Settings.ContextLimitKChars);
            base.WriteSettings();
            _httpPortBuffer = null;
            _maxIterationsBuffer = null;
            _contextLimitKCharsBuffer = null;
            _llmTimeoutSecondsBuffer = null;
            // NOTE: Changing HttpPort and closing settings does NOT auto-restart the server (only the button restarts).
        }
    }
}
