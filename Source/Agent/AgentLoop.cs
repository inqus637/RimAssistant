using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using ModAgent;
using ModAgent.Abstractions;
using ModAgent.Compaction;
using ModAgent.Models;
using ModAgent.Providers;
using Newtonsoft.Json.Linq;
using RimAssistant.Core;
using RimAssistant.Tools;

namespace RimAssistant.Agent
{
    /// <summary>
    /// Thrown when an agent run cannot start because another run is already in flight.
    /// The HTTP layer maps it to 409 Conflict; the UI treats it as a busy signal.
    /// </summary>
    public sealed class AgentBusyException : Exception
    {
        public AgentBusyException() : base("Agent is busy.")
        {
        }
    }

    /// <summary>
    /// RimWorld host adapter driving multi-turn tool-calling LLM interactions through <see cref="AgentClient"/> (ModAgent).
    /// Operates entirely asynchronously on background threads with zero TPS impact.
    /// </summary>
    public static class AgentLoop
    {
        // RU builtin — temporary debug mode, revert commit
        private const string SystemPrompt = PromptSource.RussianBuiltin;
        // English original — revert target:
        // private const string SystemPrompt = PromptSource.EnglishBuiltin;

        /// <summary>
        /// Raw built-in system prompt template before cheat additions or custom overrides.
        /// </summary>
        public static string BuiltinSystemPrompt => SystemPrompt;

        private static readonly object SyncLock = new object();
        private static readonly object SessionLock = new object();
        private static readonly Dictionary<string, AgentSession> LiveSessions =
            new Dictionary<string, AgentSession>(StringComparer.OrdinalIgnoreCase);
        private static CancellationTokenSource _currentCts;

        /// <summary>
        /// Conversation identifier currently executing a turn inside <see cref="AgentLoop"/>,
        /// used by tools like <c>manage_notes</c> to bind edits to the executing conversation.
        /// </summary>
        public static volatile string CurrentRunConversationId = null;

        /// <summary>
        /// Disposes and clears all cached live <see cref="AgentSession"/> instances (e.g. on world change or store reset).
        /// </summary>
        public static void ResetAllSessions()
        {
            lock (SessionLock)
            {
                LiveSessions.Clear();
            }
        }

        private static void HandleConversationInvalidated(string convId)
        {
            if (string.IsNullOrEmpty(convId))
            {
                ResetAllSessions();
                return;
            }

            lock (SessionLock)
            {
                LiveSessions.Remove(convId);
            }
        }

        /// <summary>
        /// Total character count of all prompt messages assembled for the most recent LLM turn.
        /// </summary>
        public static volatile int LastContextUsed = 0;

        /// <summary>
        /// Configured context character limit applied during the most recent LLM turn.
        /// </summary>
        public static volatile int LastContextLimit = 32000;

        /// <summary>
        /// Serialized JSON size of the tool schemas attached to the most recent LLM call
        /// (measured once per iteration from the registry tool surface).
        /// </summary>
        public static volatile int LastToolSchemaChars = 0;

        /// <summary>
        /// Chars added to the conversation after the pre-flight assembly: assistant messages
        /// with tool_calls and tool result messages.
        /// </summary>
        public static volatile int LastAppendedChars = 0;

        /// <summary>
        /// Character count of the request that actually goes over the wire:
        /// assembled conversation + appended tool traffic + tool schemas.
        /// </summary>
        public static volatile int LastRequestChars = 0;

        /// <summary>
        /// Chars any request costs before a single history turn fits: prompt + schemas + slack.
        /// A ContextLimitKChars below this value cannot be met by the cascade.
        /// </summary>
        public static volatile int LastRequestFloorChars = 0;

        /// <summary>
        /// Finish reason returned by the LLM on the most recent completion ("stop", "tool_calls", "length", etc.).
        /// </summary>
        public static volatile string LastFinishReason = null;

        /// <summary>
        /// True if all conversation appends during the most recent turn succeeded; false if any append failed.
        /// </summary>
        public static volatile bool LastTurnPersisted = true;

        /// <summary>
        /// Current human-readable lifecycle state of the agent loop:
        /// "idle", "thinking...", "tool: <name>...", "error: <msg>", or "cancelled".
        /// </summary>
        public static volatile string AgentStatus = "idle";

        static AgentLoop()
        {
            ConversationStore.OnInvalidated += HandleConversationInvalidated;
            Initialize();
        }

        /// <summary>
        /// Registers AgentLoop as the HTTP chat handler.
        /// </summary>
        public static void Initialize()
        {
            AgentHttpServer.ChatHandler = SendMessageAsync;
            AgentHttpServer.ChatHandlerWithConversation = (msg, convId, ct) => SendMessageAsync(msg, ct, convId);
        }

        /// <summary>
        /// Assembles the effective system prompt per agent run: editable prompt body
        /// (built-in or override, both cheat modes) + read-only KNOWLEDGE INDEX appended at the
        /// end. Entry bodies are NEVER injected — the agent fetches full topic text lazily via
        /// get_knowledge/get_playbook. The index is independent of AgentKnowledgeEnabled.
        /// </summary>
        public static string BuildSystemPrompt()
        {
            string prompt = BuildEditableSystemPrompt();
            string knowledgeIndex = KnowledgeIndexBlock.Build(KnowledgeStore.List());
            if (!string.IsNullOrEmpty(knowledgeIndex))
            {
                prompt += knowledgeIndex;
            }
            return prompt;
        }

        /// <summary>
        /// Prompt body that can be edited/saved as an override — never contains the dynamic
        /// KNOWLEDGE INDEX block (otherwise saving it would freeze a snapshot of topic titles).
        /// </summary>
        public static string BuildEditableSystemPrompt()
        {
            string builtin = BuildBuiltinSystemPrompt();
            string ov = PromptOverrideStore.HasOverride ? PromptOverrideStore.Get() : null;
            return PromptSource.SelectPrompt(builtin, RimAssistant_Mod.Settings?.EnableCheats == true, ov);
        }

        /// <summary>
        /// Runtime-adjusted built-in prompt (cheat/knowledge branches applied at selection time).
        /// </summary>
        public static string BuildBuiltinSystemPrompt()
        {
            string builtin = SystemPrompt;
            if (RimAssistant_Mod.Settings?.AgentKnowledgeEnabled != true)
            {
                // save_knowledge/delete_knowledge are hidden from the surface — do not
                // instruct the model to call tools it does not have.
                // RU builtin — temporary debug mode, revert commit
                builtin = builtin.Replace(PromptSource.KnowledgeTargetRu, PromptSource.KnowledgeReplacementRu);
                // English original — revert target:
                // builtin = builtin.Replace(PromptSource.KnowledgeTargetEn, PromptSource.KnowledgeReplacementEn);
            }
            return builtin;
        }

        private static volatile string _cancelSource = null;

        /// <summary>
        /// Cancels the active agent conversation run if one is currently in-flight.
        /// </summary>
        /// <param name="source">Optional label describing what triggered cancellation.</param>
        /// <returns><c>true</c> if an active run was cancelled; otherwise, <c>false</c>.</returns>
        public static bool Cancel(string source = null)
        {
            bool stoppedAutonomous = AutonomousCoordinator.SetEnabled(false);

            CancellationTokenSource cts;
            lock (SyncLock)
            {
                cts = _currentCts;
                if (cts == null || cts.IsCancellationRequested)
                {
                    return stoppedAutonomous;
                }
                _cancelSource = source;
            }

            // Cancel outside the lock: CTS.Cancel() runs registered callbacks
            // synchronously on the caller's thread (game thread for the UI Stop
            // button) — never execute third-party callbacks while holding SyncLock.
            try
            {
                cts.Cancel();
                SetStatus("cancelled");
                return true;
            }
            catch (ObjectDisposedException)
            {
                return false;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Compatibility wrapper for <see cref="SendMessageAsync(string, CancellationToken)"/> using <see cref="CancellationToken.None"/>.
        /// </summary>
        /// <param name="userMessage">User chat prompt.</param>
        /// <returns>Final LLM response text or formatted error string.</returns>
        public static Task<string> Run(string userMessage)
        {
            return SendMessageAsync(userMessage, CancellationToken.None);
        }

        /// <summary>
        /// Single entry point for autonomous agent runs supporting cancellation.
        /// Driven by both the HTTP server and in-game UI windows.
        /// </summary>
        /// <param name="userMessage">User chat prompt.</param>
        /// <param name="ct">Cancellation token from the caller.</param>
        /// <returns>Final LLM response text or formatted status string.</returns>
        public static Task<string> SendMessageAsync(string userMessage, CancellationToken ct)
        {
            return SendMessageAsync(userMessage, ct, null);
        }

        /// <summary>
        /// Single entry point for autonomous agent runs supporting cancellation and targeted conversation.
        /// Driven by both the HTTP server and in-game UI windows.
        /// </summary>
        /// <param name="userMessage">User chat prompt.</param>
        /// <param name="ct">Cancellation token from the caller.</param>
        /// <param name="conversationId">Target conversation ID. If null, active conversation at dispatch is used.</param>
        /// <returns>Final LLM response text or formatted status string.</returns>
        public static Task<string> SendMessageAsync(string userMessage, CancellationToken ct, string conversationId)
        {
            return SendMessageCoreAsync(userMessage, ct, conversationId, autonomousCycle: false);
        }

        /// <summary>
        /// Executes a single monitoring/action cycle in infinite autonomous mode with Block 4 live colony telemetry
        /// injected via <see cref="RimWorldLiveContextProvider"/> without altering append-only history.
        /// </summary>
        public static Task<string> SendAutonomousCycleAsync(CancellationToken ct, string conversationId = null)
        {
            return SendMessageCoreAsync(AutonomousLoopOps.ConstantAutonomousPrompt, ct, conversationId, autonomousCycle: true);
        }

        internal static bool IsErrorReply(string reply)
        {
            if (string.IsNullOrEmpty(reply))
            {
                return false;
            }

            return reply.StartsWith("Agent error:", StringComparison.Ordinal) ||
                   reply.StartsWith("LLM timeout:", StringComparison.Ordinal) ||
                   string.Equals(reply, ConversationErrors.MessageTooLong, StringComparison.Ordinal);
        }

        private static async Task<string> SendMessageCoreAsync(
            string userMessage,
            CancellationToken ct,
            string conversationId,
            bool autonomousCycle)
        {
            if (string.IsNullOrWhiteSpace(userMessage))
            {
                return "No message provided.";
            }

            string targetConvId = conversationId;
            if (string.IsNullOrEmpty(targetConvId))
            {
                targetConvId = ConversationStore.ActiveId;
            }

            CancellationTokenSource linkedCts;
            lock (SyncLock)
            {
                if (AgentHttpServer.AgentBusy)
                {
                    throw new AgentBusyException();
                }
                AgentHttpServer.AgentBusy = true;
                linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                _currentCts = linkedCts;
                CurrentRunConversationId = targetConvId;
            }

            CancellationToken token = linkedCts.Token;
            var turnToolCalls = new List<string>();

            // Journal (EnableLogging): mark the run boundary; the matching RunFinished lines sit
            // at every return point and in the catch blocks below.
            AgentJournal.RunStart(targetConvId, autonomousCycle);

            LastTurnPersisted = true;
            void AppendTurnEntry(ChatEntry entry)
            {
                bool appended = ConversationStore.Append(targetConvId, entry);
                if (!appended && LastTurnPersisted)
                {
                    LastTurnPersisted = false;
                    AgentLog.Error("agent_error", $"turn not persisted: conversation {targetConvId} disappeared");
                }
            }

            try
            {
                using (MainThreadDispatcher.BeginCallerScope(token))
                {
                    int limitKChars = ContextBudget.ClampKChars(RimAssistant_Mod.Settings?.ContextLimitKChars ?? ContextBudget.DefaultContextKChars);
                    int limitChars = limitKChars * ContextBudget.CharsPerKChar;

                    var snapshot = ConversationStore.Snapshot(targetConvId, 500);
                    var turns = ContextAssembler.ExtractTurns(snapshot);
                    turns.Reverse();

                    string systemPrompt = BuildSystemPrompt();

                    // Tool schemas ride on every tool-calling request and are not droppable by the
                    // cascade, so their real serialized size is measured once here and held out of
                    // the character budget before the cascade runs (ContextBudget).
                    var tools = ToolRegistry.GetOpenAiTools();
                    int toolSchemaChars = ContextBudget.SerializedToolSchemaChars(tools);

                    var assembled = ContextAssembler.Assemble(systemPrompt, userMessage, turns, limitChars, toolSchemaChars);

                    // Invariant: the user turn is preserved in the conversation even when rejected by the context budget.
                    bool userEntryAppended = false;
                    void AppendUserEntryOnce()
                    {
                        if (userEntryAppended)
                        {
                            return;
                        }
                        userEntryAppended = true;
                        AppendTurnEntry(new ChatEntry
                        {
                            Role = "user",
                            Content = userMessage,
                            Ts = DateTime.UtcNow,
                            Tick = MainThreadDispatcher.CachedTicksGame
                        });
                    }

                    if (!assembled.Ok)
                    {
                        SetStatus("idle");
                        AppendUserEntryOnce();
                        AgentJournal.RunFinished("rejected: context budget (message too long)");
                        return ConversationErrors.MessageTooLong;
                    }

                    LastContextUsed = assembled.UsedChars;
                    LastContextLimit = limitChars;
                    LastToolSchemaChars = toolSchemaChars;
                    LastAppendedChars = 0;
                    LastFinishReason = null;
                    LastRequestChars = ContextBudget.RequestChars(assembled.UsedChars, toolSchemaChars, 0);
                    LastRequestFloorChars = ContextBudget.RequestFloorChars(systemPrompt.Length, toolSchemaChars, 0, ContextBudget.MinReserveChars);

                    string existingSummary = ConversationStore.GetSummary(targetConvId);
                    AgentSession session = GetOrCreateSession(targetConvId, assembled.Messages, existingSummary, out bool isNewSession);

                    int baselineUsedChars = isNewSession
                        ? assembled.UsedChars
                        : LlmAdapter.EstimateSessionChars(systemPrompt, session) + userMessage.Length;

                    if (!isNewSession)
                    {
                        LastContextUsed = baselineUsedChars;
                        LastRequestChars = ContextBudget.RequestChars(baselineUsedChars, toolSchemaChars, 0);
                    }

                    AppendUserEntryOnce();

                    int configuredMaxIterations = RimAssistant_Mod.Settings?.MaxIterations ?? 0;
                    int maxIterations = autonomousCycle
                        ? AutonomousLoopOps.EffectiveCycleMaxIterations(configuredMaxIterations)
                        : (configuredMaxIterations <= 0 ? int.MaxValue : configuredMaxIterations);

                    string surfaceKey = $"{RimAssistant_Mod.Settings?.EnableCheats == true}:{RimAssistant_Mod.Settings?.AgentKnowledgeEnabled == true}:{tools.Count}";
                    var modAgentTools = LlmAdapter.GetOrBuildToolRegistry(surfaceKey, tools, (name, args) => ToolRegistry.Execute(name, args));
                    var compactor = new ContextCompactor(LlmAdapter.CreateCompactionOptions(limitChars), LlmClient.Logger);
                    var clientOptions = new AgentClientOptions
                    {
                        SystemPrompt = systemPrompt,
                        MaxToolIterations = maxIterations,
                        ForceFinalResponseOnMaxIterations = true,
                        ParallelToolCalls = false,
                        MaxToolResultChars = ToolResultBudget.MaxToolResultChars,
                        ToolResultTruncator = ToolResultBudget.TruncateForRequest,
                        ThrowIfSessionBusy = true,
                        ToolChoice = LlmToolChoice.Auto,
                        MaxContextTokens = Math.Max(1000, limitChars / 3),
                        EnableOverflowRecovery = true,
                        RollbackIncompleteTurnOnFailure = true
                    };

                    var observer = new RimAssistantAgentObserver(
                        baselineUsedChars,
                        toolSchemaChars,
                        turnToolCalls,
                        AppendTurnEntry);

                    IContextProvider liveContextProvider = autonomousCycle
                        ? new RimWorldLiveContextProvider(targetConvId)
                        : null;
                    var tokenCounter = LlmClient.CreateTokenCounter();

                    string preTurnSummary = session.Summary;

                    AgentTurnResult turnResult;
                    using (var provider = LlmClient.CreateProvider(out int effTimeout))
                    {
                        var agentClient = new AgentClient(
                            provider,
                            clientOptions,
                            modAgentTools,
                            contextProvider: liveContextProvider,
                            tokenCounter: tokenCounter,
                            compactor: compactor,
                            logger: LlmClient.Logger,
                            observer: observer);

                        try
                        {
                            turnResult = await agentClient.RunTurnAsync(session, userMessage, token).ConfigureAwait(false);
                        }
                        catch (OperationCanceledException)
                        {
                            throw;
                        }
                        catch (Exception ex)
                        {
                            Exception mapped = LlmAdapter.MapProviderException(ex, effTimeout, token);
                            if (mapped is OperationCanceledException || mapped is TimeoutException)
                            {
                                throw mapped;
                            }

                            AgentLog.Error("llm_error", $"AgentClient run failed: {mapped.Message}");
                            throw mapped;
                        }
                        finally
                        {
                            if (!string.Equals(session.Summary, preTurnSummary, StringComparison.Ordinal))
                            {
                                ConversationStore.SetSummary(targetConvId, session.Summary);
                            }

                            if (string.IsNullOrEmpty(targetConvId))
                            {
                                session.Dispose();
                            }
                        }
                    }

                    if (turnResult.StopReason == AgentStopReason.MaxIterationsReached)
                    {
                        if (!string.IsNullOrWhiteSpace(turnResult.FinalResponse))
                        {
                            AgentLog.Info("info", "iteration_limit_fallback: generated final answer without tools.");
                            AgentJournal.RunFinished("max iterations reached, final answer generated without tools");
                            AppendTurnEntry(new ChatEntry
                            {
                                Role = "assistant",
                                Content = turnResult.FinalResponse,
                                Status = null,
                                Ts = DateTime.UtcNow,
                                ToolCalls = turnToolCalls.Count > 0 ? turnToolCalls : null,
                                Tick = MainThreadDispatcher.CachedTicksGame
                            });
                            return turnResult.FinalResponse;
                        }

                        string limitMsg = "Iteration limit reached.";
                        AgentJournal.RunFinished("max iterations reached, no final answer");
                        AppendTurnEntry(new ChatEntry
                        {
                            Role = "assistant",
                            Content = limitMsg,
                            Status = null,
                            Ts = DateTime.UtcNow,
                            ToolCalls = turnToolCalls.Count > 0 ? turnToolCalls : null,
                            Tick = MainThreadDispatcher.CachedTicksGame
                        });
                        return limitMsg;
                    }

                    string finalAnswer = turnResult.FinalResponse ?? string.Empty;
                    AgentJournal.RunFinished($"stop_reason={turnResult.StopReason}, final_chars={finalAnswer.Length}");
                    AppendTurnEntry(new ChatEntry
                    {
                        Role = "assistant",
                        Content = finalAnswer,
                        Status = null,
                        Ts = DateTime.UtcNow,
                        ToolCalls = turnToolCalls.Count > 0 ? turnToolCalls : null,
                        Tick = MainThreadDispatcher.CachedTicksGame
                    });
                    return finalAnswer;
                }
            }
            catch (TimeoutException tex)
            {
                SetStatus("error: " + tex.Message);
                AgentLog.Error("llm_timeout", tex.Message);
                AgentJournal.LlmFailure("timeout: " + tex.Message);
                AgentJournal.RunFinished("error: llm timeout");

                int seconds = 300;
                var match = System.Text.RegularExpressions.Regex.Match(tex.Message ?? "", @"timed out after (\d+)s");
                if (match.Success && int.TryParse(match.Groups[1].Value, out int parsed))
                {
                    seconds = parsed;
                }
                else if (RimAssistant_Mod.Settings?.LlmTimeoutSeconds > 0)
                {
                    seconds = RimAssistant_Mod.Settings.LlmTimeoutSeconds;
                }

                string timeoutMsg = $"LLM timeout: the model did not respond within {seconds} s. Clarify/shorten the request or lower thinking.";
                AppendTurnEntry(new ChatEntry
                {
                    Role = "assistant",
                    Content = timeoutMsg,
                    Status = "error",
                    Ts = DateTime.UtcNow,
                    ToolCalls = turnToolCalls.Count > 0 ? turnToolCalls : null,
                    Tick = MainThreadDispatcher.CachedTicksGame
                });
                return timeoutMsg;
            }
            catch (OperationCanceledException)
            {
                SetStatus("cancelled");
                string src = _cancelSource;
                string detail = string.IsNullOrEmpty(src)
                    ? "Agent run was cancelled."
                    : $"Agent run was cancelled (source: {src}).";
                AgentLog.Info("cancelled", detail);
                AgentJournal.Warn(detail);
                AgentJournal.RunFinished("cancelled");
                AppendTurnEntry(new ChatEntry
                {
                    Role = "assistant",
                    Content = "Cancelled.",
                    Status = "cancelled",
                    Ts = DateTime.UtcNow,
                    ToolCalls = turnToolCalls.Count > 0 ? turnToolCalls : null,
                    Tick = MainThreadDispatcher.CachedTicksGame
                });
                return "Cancelled.";
            }
            catch (Exception ex)
            {
                SetStatus($"error: {ex.Message}");
                AgentLog.Error("agent_error", ex.ToString());
                AgentJournal.Error("agent run failed", ex);
                AgentJournal.RunFinished("error: " + ex.Message);
                string errorMsg = $"Agent error: {ex.Message}";
                AppendTurnEntry(new ChatEntry
                {
                    Role = "assistant",
                    Content = errorMsg,
                    Status = "error",
                    Ts = DateTime.UtcNow,
                    ToolCalls = turnToolCalls.Count > 0 ? turnToolCalls : null,
                    Tick = MainThreadDispatcher.CachedTicksGame
                });
                return errorMsg;
            }
            finally
            {
                lock (SyncLock)
                {
                    _cancelSource = null;
                    if (_currentCts == linkedCts)
                    {
                        _currentCts = null;
                    }
                    CurrentRunConversationId = null;
                    AgentHttpServer.AgentBusy = false;
                }
                linkedCts.Dispose();

                if (AgentStatus != "cancelled" && !(AgentStatus != null && AgentStatus.StartsWith("error:")))
                {
                    SetStatus("idle");
                }
            }
        }

        private static AgentSession GetOrCreateSession(
            string convId,
            List<JObject> assembledMessages,
            string existingSummary,
            out bool isNewSession)
        {
            lock (SessionLock)
            {
                if (!string.IsNullOrEmpty(convId) &&
                    LiveSessions.TryGetValue(convId, out AgentSession existing))
                {
                    isNewSession = false;
                    return existing;
                }
            }

            var created = LlmAdapter.CreateSessionFromAssembled(assembledMessages, existingSummary);
            isNewSession = true;

            if (string.IsNullOrEmpty(convId))
            {
                return created;
            }

            lock (SessionLock)
            {
                if (LiveSessions.TryGetValue(convId, out AgentSession raced))
                {
                    created.Dispose();
                    isNewSession = false;
                    return raced;
                }

                LiveSessions[convId] = created;
                return created;
            }
        }

        private static void NoteFinishReason(string finishReason, string iterationLabel)
        {
            LastFinishReason = finishReason;
            if (string.Equals(finishReason, "length", StringComparison.OrdinalIgnoreCase))
            {
                AgentLog.Info("context_truncated", $"{iterationLabel}: finish_reason=length, request_chars={LastRequestChars}");
            }
        }

        private static void SetStatus(string status)
        {
            try
            {
                AgentStatus = status;
            }
            catch
            {
                // Never throw from status updates
            }
        }

        private sealed class RimAssistantAgentObserver : AgentObserverBase
        {
            private readonly int _assembledUsedChars;
            private readonly int _toolSchemaChars;
            private readonly List<string> _turnToolCalls;
            private readonly Action<ChatEntry> _appendTurnEntry;

            private int? _baseMessagesChars;
            private int _iterationCount;
            private string _currentToolArgs = "{}";

            public RimAssistantAgentObserver(
                int assembledUsedChars,
                int toolSchemaChars,
                List<string> turnToolCalls,
                Action<ChatEntry> appendTurnEntry)
            {
                _assembledUsedChars = assembledUsedChars;
                _toolSchemaChars = toolSchemaChars;
                _turnToolCalls = turnToolCalls;
                _appendTurnEntry = appendTurnEntry;
            }

            public override void OnRequestPrepared(LlmRequestTelemetry telemetry)
            {
                if (telemetry == null)
                {
                    return;
                }

                // Journal: bounded per-iteration request summary (counts/sizes, never bodies).
                AgentJournal.LlmRequest(
                    RimAssistant_Mod.Settings?.LlmModel,
                    telemetry.MessageCount,
                    telemetry.MessagesChars,
                    telemetry.ToolCount,
                    telemetry.ToolsSchemaChars);

                if (!_baseMessagesChars.HasValue)
                {
                    _baseMessagesChars = telemetry.MessagesChars;
                }

                int appendedChars = Math.Max(0, telemetry.MessagesChars - _baseMessagesChars.Value);
                int activeSchemaChars = telemetry.ToolCount > 0 ? _toolSchemaChars : 0;

                LastAppendedChars = appendedChars;
                LastRequestChars = ContextBudget.RequestChars(_assembledUsedChars, activeSchemaChars, appendedChars);
            }

            public override void OnRequestStarted()
            {
                SetStatus("thinking...");
            }

            public override void OnCompactionStarted()
            {
                SetStatus("compacting context...");
                AgentJournal.Info("context compaction started");
            }

            public override void OnCompactionCompleted(int tokensBefore, int tokensAfter)
            {
                AgentLog.Info("context_compacted", $"tokens {tokensBefore} -> {tokensAfter}");
                AgentJournal.Info($"context compacted: tokens {tokensBefore} -> {tokensAfter}");
            }

            public override void OnResponseFinishReason(string finishReason)
            {
                _iterationCount++;
                NoteFinishReason(finishReason, $"iteration {_iterationCount}");
                AgentJournal.LlmIterationFinished(_iterationCount, finishReason);
            }

            public override void OnToolExecuting(string toolName, string argsJson)
            {
                _currentToolArgs = argsJson ?? "{}";
                SetStatus($"tool: {toolName}...");
            }

            public override void OnToolExecuted(string toolName, string result, long durationMs, bool isError)
            {
                string resultJson = result ?? string.Empty;
                bool isOk = !isError;
                if (isOk)
                {
                    try
                    {
                        var parsed = JObject.Parse(resultJson);
                        if (parsed["ok"] != null && !(bool)parsed["ok"])
                        {
                            isOk = false;
                        }
                    }
                    catch
                    {
                        // Non-JSON tool output treated as ok unless isError was set
                    }
                }

                string status = isOk ? "ok" : "error";
                string detail = resultJson;
                if (detail.Length > 300)
                {
                    detail = detail.Substring(0, 300);
                }

                bool? isCheat = ToolRegistry.IsCheatTool(toolName) ? (bool?)true : null;
                AgentLog.ToolCall(toolName, _currentToolArgs, status, detail, isCheat);

                string toolLine = ToolLineFormatter.FormatToolLine(toolName, _currentToolArgs, resultJson);
                _turnToolCalls.Add(toolLine);

                _appendTurnEntry(new ChatEntry
                {
                    Role = "tool",
                    Tool = toolName,
                    Status = status,
                    Content = detail,
                    Ts = DateTime.UtcNow,
                    Cheat = isCheat,
                    Tick = MainThreadDispatcher.CachedTicksGame
                });
            }
        }
    }
}
