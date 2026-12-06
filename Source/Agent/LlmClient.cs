using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using ModAgent.Abstractions;
using ModAgent.Providers;
using ModAgent.Tokens;
using Newtonsoft.Json.Linq;
using RimAssistant.Core;

namespace RimAssistant.Agent
{
    /// <summary>
    /// Background LLM client backed by <see cref="OpenAiCompatibleProvider"/> from ModAgent.
    /// Executes completely on background worker threads without touching RimWorld main thread.
    /// </summary>
    public static class LlmClient
    {
        private static readonly HttpClient HttpClient = new HttpClient
        {
            Timeout = Timeout.InfiniteTimeSpan
        };

        private static readonly IAgentLogger ModAgentLogger = new DelegateAgentLogger((level, message, ex) =>
        {
            if (level >= AgentLogLevel.Error)
            {
                AgentLog.Error("llm_error", message);
                AgentJournal.Error(message);
            }
            else if (level == AgentLogLevel.Warning)
            {
                AgentLog.Info("llm_warn", message);
                AgentJournal.Warn(message);
            }
        });

        /// <summary>
        /// Creates a configured <see cref="OpenAiCompatibleProvider"/> sharing the background <see cref="HttpClient"/>.
        /// </summary>
        public static OpenAiCompatibleProvider CreateProvider(out int effectiveTimeoutSeconds)
        {
            var settings = RimAssistant_Mod.Settings;
            int timeoutSetting = settings?.LlmTimeoutSeconds ?? 300;
            effectiveTimeoutSeconds = Math.Max(10, timeoutSetting);
            string baseUrl = settings?.LlmBaseUrl ?? "http://localhost:8090/v1";
            string model = settings?.LlmModel ?? RimAssistantSettings.DefaultLlmModel;

            var options = LlmAdapter.BuildProviderOptions(baseUrl, settings?.ApiKey, model, effectiveTimeoutSeconds, settings?.ThinkingLevel);
            return new OpenAiCompatibleProvider(options, HttpClient, disposeHttpClient: false, logger: ModAgentLogger);
        }

        /// <summary>
        /// Creates a <see cref="LlamaCppTokenCounter"/> sharing the background <see cref="HttpClient"/>
        /// with automatic fallback to <see cref="HeuristicTokenCounter"/>.
        /// </summary>
        public static ITokenCounter CreateTokenCounter()
        {
            var settings = RimAssistant_Mod.Settings;
            string baseUrl = settings?.LlmBaseUrl ?? "http://localhost:8090/v1";
            if (string.IsNullOrWhiteSpace(baseUrl))
            {
                return new HeuristicTokenCounter();
            }

            return new LlamaCppTokenCounter(
                baseUrl,
                settings?.ApiKey,
                timeout: TimeSpan.FromSeconds(3),
                httpClient: HttpClient,
                disposeHttpClient: false,
                fallback: new HeuristicTokenCounter(),
                logger: ModAgentLogger);
        }

        /// <summary>
        /// Shared logger routing ModAgent warnings/errors into <see cref="AgentLog"/>.
        /// </summary>
        public static IAgentLogger Logger => ModAgentLogger;

        /// <summary>
        /// Sends a chat completion request to the configured LLM endpoint via ModAgent.
        /// </summary>
        /// <param name="messages">List of OpenAI format message objects.</param>
        /// <param name="tools">Optional list of OpenAI format tool schemas.</param>
        /// <param name="ct">Optional cancellation token.</param>
        /// <returns>A parsed <see cref="LlmResponse"/> object.</returns>
        public static async Task<LlmResponse> CompleteAsync(List<JObject> messages, List<object> tools = null, CancellationToken ct = default(CancellationToken))
        {
            if (messages == null)
                throw new ArgumentNullException(nameof(messages));

            var settings = RimAssistant_Mod.Settings;
            string model = settings?.LlmModel ?? RimAssistantSettings.DefaultLlmModel;
            var request = LlmAdapter.BuildRequest(model, messages, tools, settings?.ThinkingLevel);

            // Journal: one bounded request summary per direct (out-of-loop) completion. Guarded so
            // CountMessageChars (full content stringification) is skipped when the journal is off.
            if (AgentJournal.Enabled)
            {
                AgentJournal.LlmRequest(model, messages.Count, CountMessageChars(messages), tools?.Count ?? 0, 0);
            }

            using (var provider = CreateProvider(out int effTimeout))
            {
                try
                {
                    var response = await provider.CompleteAsync(request, ct).ConfigureAwait(false);
                    ct.ThrowIfCancellationRequested();
                    var result = LlmAdapter.ToLlmResponse(response);
                    AgentJournal.LlmResponse(result.FinishReason, result.Content, result.ToolCalls?.Count ?? 0);
                    return result;
                }
                catch (OperationCanceledException)
                {
                    AgentJournal.Info("llm request cancelled");
                    throw;
                }
                catch (Exception ex)
                {
                    Exception mapped = LlmAdapter.MapProviderException(ex, effTimeout, ct);
                    AgentJournal.LlmFailure(mapped.Message);
                    if (mapped is OperationCanceledException || mapped is TimeoutException)
                    {
                        throw mapped;
                    }

                    AgentLog.Error("llm_error", mapped.Message);
                    throw mapped;
                }
            }
        }

        private static int CountMessageChars(List<JObject> messages)
        {
            int total = 0;
            foreach (JObject message in messages)
            {
                var content = message?["content"];
                if (content != null && content.Type != JTokenType.Null)
                {
                    total += content.ToString().Length;
                }
            }

            return total;
        }
    }
}
