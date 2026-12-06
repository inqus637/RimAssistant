using System;
using System.IO;
using Newtonsoft.Json.Linq;
using Verse;

namespace RimAssistant.Core
{
    /// <summary>
    /// Optional detailed agent journal: when <see cref="RimAssistantSettings.EnableLogging"/> is
    /// on, agent work (LLM requests/responses, tool executions with args and outcomes, run
    /// lifecycle, exceptions) is appended to a mod log file next to the mod configs
    /// (<c>Config/RimAssistant/RimAssistant.log</c>, 5 MiB rotation). Player.log (Verse.Log) is
    /// deliberately NOT used for journal entries — this file is the post-session artifact.
    /// <para>
    /// Thread-safety: the agent loop and HTTP handlers run on background threads; all writes go
    /// through <see cref="JournalFileSink"/> under its lock. No Verse/RimWorld object is ever
    /// referenced by the journal (only path strings and the settings POCO), so a world transition
    /// cannot be kept alive by it; the per-world hook only writes a separator marker.
    /// Every write is fail-silent: a broken journal must never crash the game or the agent loop.
    /// </para>
    /// </summary>
    public static class AgentJournal
    {
        /// <summary>Journal file name inside the mod data directory.</summary>
        public const string LogFileName = "RimAssistant.log";

        /// <summary>
        /// Resolves the active journal file path. Overridable for tests; the default places the
        /// journal in <c>GenFilePaths.ConfigFolderPath/RimAssistant/</c> — the same data folder
        /// where the mod already persists its knowledge/prompt configs.
        /// </summary>
        public static Func<string> LogPathProvider { get; set; }

        /// <summary>
        /// Host hook for the one-shot "journal write failed" warning (wired to Verse.Log.Warning
        /// by the mod constructor). The journal itself never calls Verse.* on background threads.
        /// </summary>
        public static Action<string> WarningLogger { get; set; }

        private static readonly object SyncLock = new object();
        private static JournalFileSink _sink;
        private static bool _bannerWritten;

        /// <summary>
        /// Live journal switch: read from the settings POCO on every entry, so toggling the
        /// checkbox in the mod settings dialog takes effect immediately (no restart needed).
        /// </summary>
        public static bool Enabled
        {
            get
            {
                var settings = RimAssistant_Mod.Settings;
                return settings != null && settings.EnableLogging;
            }
        }

        /// <summary>
        /// Wires defaults and registers the per-world reset hook. Called once from the mod
        /// constructor; safe to call again (registration is idempotent by owner name).
        /// </summary>
        public static void Initialize()
        {
            if (LogPathProvider == null)
            {
                LogPathProvider = DefaultLogPath;
            }

            if (WarningLogger == null)
            {
                // Verse.Log.Warning may run on a background thread here (journal writes originate
                // from the agent loop / HTTP threads). Accepted repo-wide pattern for plain
                // logging (see the AgentHttpServer listener loop); the MainThreadDispatcher rule
                // in AGENTS.md targets the Verse/RimWorld object model, not Log.*.
                WarningLogger = message => Log.Warning("[RimAssistant] " + message);
            }

            PerWorldState.Register(nameof(AgentJournal), OnWorldReset);
        }

        private static string DefaultLogPath()
        {
            string configFolder = GenFilePaths.ConfigFolderPath;
            if (string.IsNullOrEmpty(configFolder))
            {
                return null;
            }

            return Path.Combine(configFolder, "RimAssistant", LogFileName);
        }

        /// <summary>
        /// Per-world transition hook (registered in <see cref="PerWorldState"/>): the journal
        /// holds no world references, so a reset only drops the one-shot banner state and writes
        /// a separator marker carrying the new generation, keeping the file readable across
        /// worlds instead of silently mixing runs.
        /// </summary>
        public static void OnWorldReset()
        {
            // Claimed under the same lock Write uses, so a concurrent background entry can
            // neither duplicate the banner nor observe a half-reset state.
            lock (SyncLock)
            {
                _bannerWritten = false;
            }

            Write("INFO", "=== world reset (PerWorldState generation " + PerWorldState.Generation + ") ===");
        }

        public static void Info(string message)
        {
            Write("INFO", message);
        }

        public static void Warn(string message)
        {
            Write("WARN", message);
        }

        public static void Error(string message)
        {
            Write("ERROR", message);
        }

        /// <summary>
        /// Writes an error entry with the exception collapsed to a single bounded line
        /// (type, message and stack in one grep-friendly entry).
        /// </summary>
        public static void Error(string message, Exception exception)
        {
            string detail = message ?? string.Empty;
            if (exception != null)
            {
                detail += ": " + JournalLineFormatter.CollapseToSingleLine(
                    exception.GetType().Name + ": " + exception,
                    JournalLineFormatter.DefaultMaxErrorChars);
            }

            Write("ERROR", detail);
        }

        /// <summary>
        /// Records one tool execution (the single choke point is <c>ToolRegistry.Execute</c>, so
        /// both agent-loop and HTTP dev-endpoint invocations are covered exactly once). The
        /// outcome is derived from the guaranteed {ok, data|error} envelope.
        /// </summary>
        public static void ToolExecuted(string tool, string argsJson, string resultJson, long durationMs)
        {
            try
            {
                if (!Enabled)
                {
                    // Journal off: skip JSON parsing and line formatting entirely — Execute is
                    // the hot path for every tool call (agent loop + HTTP dev endpoint).
                    return;
                }

                string status = "ok";
                string detail = null;

                if (!string.IsNullOrWhiteSpace(resultJson))
                {
                    try
                    {
                        var parsed = JObject.Parse(resultJson);
                        var okToken = parsed["ok"];
                        if (okToken != null && okToken.Type != JTokenType.Null && !(bool)okToken)
                        {
                            status = "error";
                            var errorToken = parsed["error"];
                            detail = errorToken != null ? errorToken.ToString() : null;
                        }
                    }
                    catch
                    {
                        // Non-JSON tool output is treated as ok (same semantics as the observer).
                    }
                }

                int resultChars = resultJson == null ? 0 : resultJson.Length;
                Write("INFO", JournalLineFormatter.FormatToolCall(tool, argsJson, status, detail, resultChars, durationMs));
            }
            catch
            {
                // Journaling must never break tool execution.
            }
        }

        public static void LlmRequest(string model, int messageCount, int messagesChars, int toolCount, int toolsSchemaChars)
        {
            Write("INFO", JournalLineFormatter.FormatLlmRequest(model, messageCount, messagesChars, toolCount, toolsSchemaChars));
        }

        /// <summary>
        /// Records an out-of-loop LLM completion (content preview is bounded by the formatter).
        /// </summary>
        public static void LlmResponse(string finishReason, string content, int toolCallCount)
        {
            Write("INFO", JournalLineFormatter.FormatLlmResponse(finishReason, content, toolCallCount));
        }

        /// <summary>
        /// Records one in-loop agent iteration finishing with the given finish reason.
        /// </summary>
        public static void LlmIterationFinished(int iteration, string finishReason)
        {
            string reason = string.IsNullOrWhiteSpace(finishReason) ? "?" : finishReason.Trim();
            Write("INFO", "llm iteration " + iteration + " finished: finish_reason=" + reason);
        }

        public static void LlmFailure(string error)
        {
            Write("ERROR", JournalLineFormatter.FormatLlmFailure(error));
        }

        /// <summary>
        /// Marks the start of an agent run (chat message, HTTP chat or autonomous cycle).
        /// </summary>
        public static void RunStart(string conversationId, bool autonomous)
        {
            string conversation = string.IsNullOrEmpty(conversationId) ? "(active)" : conversationId;
            Write("INFO", "agent run start: conversation=" + conversation + ", autonomous=" + (autonomous ? "yes" : "no"));
        }

        /// <summary>
        /// Marks the end of an agent run with a short outcome description.
        /// </summary>
        public static void RunFinished(string detail)
        {
            Write("INFO", "agent run finished: " + (detail ?? string.Empty));
        }

        private static void Write(string level, string message)
        {
            if (!Enabled)
            {
                return;
            }

            try
            {
                // Single-line, bounded body: facade messages can carry newlines and unbounded
                // length (provider error text, ex.Message), and every entry must stay one
                // grep-friendly line. Idempotent for pre-formatted builder output, whose lines
                // stay under JournalLineFormatter.DefaultMaxEntryChars.
                string body = JournalLineFormatter.SanitizeEntry(message);

                JournalFileSink sink;
                bool writeBanner;
                lock (SyncLock)
                {
                    sink = EnsureSink();
                    if (sink == null)
                    {
                        return;
                    }

                    writeBanner = !_bannerWritten;
                    if (writeBanner)
                    {
                        _bannerWritten = true;
                    }
                }

                if (writeBanner)
                {
                    sink.Append(JournalLineFormatter.Format(
                        DateTime.Now,
                        "INFO",
                        "=== RimAssistant agent journal started: path=" + sink.FilePath +
                        ", rotation=" + JournalRotation.DefaultMaxBytes + " bytes, generation=" + PerWorldState.Generation + " ==="));
                }

                sink.Append(JournalLineFormatter.Format(DateTime.Now, level, body));
            }
            catch
            {
                // A journal failure must never propagate into the game or the agent loop.
            }
        }

        private static JournalFileSink EnsureSink()
        {
            lock (SyncLock)
            {
                if (_sink != null)
                {
                    return _sink;
                }

                string path = LogPathProvider != null ? LogPathProvider() : null;
                if (string.IsNullOrEmpty(path))
                {
                    return null;
                }

                _sink = new JournalFileSink(path, JournalRotation.DefaultMaxBytes, ReportWriteFailure);
                return _sink;
            }
        }

        private static void ReportWriteFailure(string message)
        {
            try
            {
                var warningLogger = WarningLogger;
                if (warningLogger != null)
                {
                    warningLogger(message);
                }
            }
            catch
            {
                // Never let the warning hook itself throw.
            }
        }
    }
}
