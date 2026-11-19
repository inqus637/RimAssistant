using System;
using System.Collections.Generic;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using ModAgent;
using ModAgent.Compaction;
using ModAgent.Models;
using ModAgent.Providers;
using ModAgent.Tools;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace RimAssistant.Agent
{
    /// <summary>
    /// Represents parsed response information from the LLM chat completion API.
    /// Pure BCL DTO for unit testing.
    /// </summary>
    public class LlmResponse
    {
        public string Content { get; set; }
        public List<ToolCallInfo> ToolCalls { get; set; } = new List<ToolCallInfo>();
        public string FinishReason { get; set; }
    }

    /// <summary>
    /// Represents a single tool invocation requested by the LLM.
    /// Pure BCL DTO for unit testing.
    /// </summary>
    public class ToolCallInfo
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Arguments { get; set; }
    }

    /// <summary>
    /// Pure BCL adapter bridging RimAssistant's message/tool representations with ModAgent's
    /// <see cref="OpenAiCompatibleProvider"/>, <see cref="LlmRequest"/>, and <see cref="ModAgent.Providers.LlmResponse"/>.
    /// </summary>
    public static class LlmAdapter
    {
        public const double DefaultTemperature = 0.3;

        private static readonly object ToolRegistryCacheLock = new object();
        private static string _cachedToolRegistryKey;
        private static ToolRegistry _cachedToolRegistry;

        /// <summary>
        /// Builds <see cref="OpenAiProviderOptions"/> for <see cref="OpenAiCompatibleProvider"/>.
        /// Allows 1 retry for transient network/5xx errors while keeping <c>RetryOnTimeout = false</c>
        /// so long LLM timeouts fail promptly instead of multiplying wait time.
        /// </summary>
        public static OpenAiProviderOptions BuildProviderOptions(
            string baseUrl,
            string apiKey,
            string model,
            int timeoutSeconds,
            string thinkingLevel = null)
        {
            int effTimeout = Math.Max(10, timeoutSeconds);
            string effBaseUrl = string.IsNullOrWhiteSpace(baseUrl)
                ? "http://localhost:8090/v1"
                : baseUrl.Trim().TrimEnd('/');

            var options = new OpenAiProviderOptions
            {
                BaseUrl = effBaseUrl,
                ApiKey = apiKey,
                Model = model,
                Temperature = DefaultTemperature,
                Timeout = TimeSpan.FromSeconds(effTimeout),
                RetryPolicy = new RetryPolicy
                {
                    MaxRetries = 1,
                    RetryOnTimeout = false
                },
                DefaultToolChoice = LlmToolChoice.Auto
            };

            string effort = NormalizeReasoningEffort(thinkingLevel);
            if (effort != null)
            {
                options.ExtraBodyParameters["reasoning_effort"] = effort;
            }

            // Enable llama.cpp KV-cache reuse across Block 1..3 prefixes (while Block 4 lives only at the transient tail).
            options.ExtraBodyParameters["cache_prompt"] = true;

            return options;
        }

        /// <summary>
        /// Returns a cached <see cref="ModAgent.Tools.ToolRegistry"/> for the given <paramref name="cacheKey"/>,
        /// avoiding repeated JSON schema conversions when tool surface settings have not changed.
        /// </summary>
        public static ToolRegistry GetOrBuildToolRegistry(
            string cacheKey,
            IEnumerable<object> openAiTools,
            Func<string, string, Task<string>> executor)
        {
            if (executor == null)
            {
                throw new ArgumentNullException(nameof(executor));
            }

            if (!string.IsNullOrEmpty(cacheKey))
            {
                lock (ToolRegistryCacheLock)
                {
                    if (_cachedToolRegistry != null && string.Equals(_cachedToolRegistryKey, cacheKey, StringComparison.Ordinal))
                    {
                        return _cachedToolRegistry;
                    }
                }
            }

            var built = BuildToolRegistry(openAiTools, executor);

            if (!string.IsNullOrEmpty(cacheKey))
            {
                lock (ToolRegistryCacheLock)
                {
                    _cachedToolRegistryKey = cacheKey;
                    _cachedToolRegistry = built;
                }
            }

            return built;
        }

        /// <summary>
        /// Creates a <see cref="ModAgent.Tools.ToolRegistry"/> from OpenAI-shaped tool schemas and an async executor delegate.
        /// </summary>
        public static ToolRegistry BuildToolRegistry(
            IEnumerable<object> openAiTools,
            Func<string, string, Task<string>> executor)
        {
            if (executor == null)
            {
                throw new ArgumentNullException(nameof(executor));
            }

            var registry = new ToolRegistry();
            var converted = ConvertTools(openAiTools);
            if (converted == null)
            {
                return registry;
            }

            foreach (var tool in converted)
            {
                string toolName = tool.Name;
                registry.Register(
                    toolName,
                    tool.Description,
                    tool.ParametersSchema,
                    (argsJson, ct) => executor(toolName, argsJson),
                    runOnMainThread: false);
            }

            return registry;
        }

        /// <summary>
        /// Creates an <see cref="AgentSession"/> pre-populated with historical messages from
        /// <see cref="ContextAssembler"/> (excluding the leading system prompt and trailing current user prompt,
        /// which <see cref="AgentClient.RunTurnAsync"/> injects itself) and optional prior summary.
        /// </summary>
        public static AgentSession CreateSessionFromAssembled(List<JObject> assembledMessages, string summary = null)
        {
            var session = new AgentSession
            {
                Summary = string.IsNullOrWhiteSpace(summary) ? null : summary
            };
            if (assembledMessages == null || assembledMessages.Count == 0)
            {
                return session;
            }

            int start = 0;
            if (string.Equals(assembledMessages[0]?["role"]?.ToString(), "system", StringComparison.OrdinalIgnoreCase))
            {
                start = 1;
            }

            int endExclusive = assembledMessages.Count;
            if (endExclusive > start &&
                string.Equals(assembledMessages[endExclusive - 1]?["role"]?.ToString(), "user", StringComparison.OrdinalIgnoreCase))
            {
                endExclusive--;
            }

            if (endExclusive > start)
            {
                var historySlice = assembledMessages.GetRange(start, endExclusive - start);
                session.History.AddRange(ConvertMessages(historySlice));
            }

            return session;
        }

        /// <summary>
        /// Creates <see cref="CompactionOptions"/> scaled proportionally from <paramref name="limitChars"/>
        /// (derived from <c>RimAssistantSettings.ContextLimitKChars</c>) for KV-cache friendly soft pruning and summarization.
        /// </summary>
        public static CompactionOptions CreateCompactionOptions(int limitChars)
        {
            int effLimitChars = Math.Max(0, limitChars);
            int approxMaxTokens = Math.Max(1000, effLimitChars / 3);
            int summarizationMaxTokens = ClampInt((int)(approxMaxTokens * 0.04), 512, 2560);
            int summaryBudgetEstimate = ClampInt(summarizationMaxTokens / 2, 256, 1024);
            int maxFallbackSummaryChars = ClampInt(effLimitChars / 40, 1200, 4800);
            int preserveLastMessages = approxMaxTokens >= 60000
                ? 6
                : (approxMaxTokens < 10000 ? 2 : 4);

            return new CompactionOptions
            {
                MaxContextTokens = approxMaxTokens,
                EnableSoftToolPruning = true,
                SoftPruningPlaceholder = ToolTrafficBudget.PrunedPrefix + "pruned]",
                PreserveRecentToolGroups = 1,
                PreserveLastMessages = preserveLastMessages,
                SummarizationPrompt = LiveStateOps.SmartCompactionSystemPrompt,
                SummarizationMaxTokens = summarizationMaxTokens,
                SummarizationReasoningEffort = "none",
                SummaryBudgetEstimateTokens = summaryBudgetEstimate,
                EnableDeterministicFallback = true,
                MaxFallbackSummaryChars = maxFallbackSummaryChars
            };
        }

        private static int ClampInt(int value, int min, int max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        /// <summary>
        /// Estimates character volume held in a live <see cref="AgentSession"/> (system prompt, summary, and history messages + tool call payloads).
        /// Pure BCL helper for telemetry and overflow tracking.
        /// </summary>
        public static int EstimateSessionChars(string systemPrompt, AgentSession session)
        {
            int total = systemPrompt?.Length ?? 0;
            if (session == null)
            {
                return total;
            }

            if (!string.IsNullOrEmpty(session.Summary))
            {
                total += session.Summary.Length;
            }

            if (session.History != null)
            {
                for (int i = 0; i < session.History.Count; i++)
                {
                    ChatMessage msg = session.History[i];
                    if (msg == null) continue;
                    if (!string.IsNullOrEmpty(msg.Content))
                    {
                        total += msg.Content.Length;
                    }
                    if (msg.ToolCalls != null)
                    {
                        for (int j = 0; j < msg.ToolCalls.Count; j++)
                        {
                            ToolCall tc = msg.ToolCalls[j];
                            if (tc?.Function == null) continue;
                            total += tc.Function.Name?.Length ?? 0;
                            total += tc.Function.Arguments?.Length ?? 0;
                        }
                    }
                }
            }

            return total;
        }

        /// <summary>
        /// Converts RimAssistant's <see cref="JObject"/> messages, OpenAI-shaped tool definitions,
        /// and <paramref name="thinkingLevel"/> into a ModAgent <see cref="LlmRequest"/>.
        /// </summary>
        public static LlmRequest BuildRequest(
            string model,
            List<JObject> messages,
            List<object> tools,
            string thinkingLevel)
        {
            var convertedMessages = ConvertMessages(messages);
            var convertedTools = ConvertTools(tools);
            bool hasTools = convertedTools != null && convertedTools.Count > 0;
            var extraParams = new Dictionary<string, object>();

            // A/B live conveyor evidence: "off" leaves reasoning_effort ABSENT so llama.cpp
            // uses server default thinking; only explicit none/low/medium/high sends the field.
            string effort = NormalizeReasoningEffort(thinkingLevel);
            if (effort != null)
            {
                extraParams["reasoning_effort"] = effort;
            }

            return new LlmRequest
            {
                Model = model,
                Temperature = DefaultTemperature,
                Messages = convertedMessages,
                Tools = hasTools ? convertedTools : null,
                ToolChoice = hasTools ? LlmToolChoice.Auto : null,
                ExtraBodyParameters = extraParams.Count > 0 ? extraParams : null
            };
        }

        /// <summary>
        /// Maps a ModAgent <see cref="ModAgent.Providers.LlmResponse"/> back into RimAssistant's <see cref="LlmResponse"/>.
        /// </summary>
        public static LlmResponse ToLlmResponse(ModAgent.Providers.LlmResponse response)
        {
            if (response == null)
            {
                throw new ArgumentNullException(nameof(response));
            }

            var result = new LlmResponse
            {
                Content = response.Content,
                FinishReason = response.FinishReason
            };

            if (response.ToolCalls != null)
            {
                foreach (var call in response.ToolCalls)
                {
                    if (call == null)
                    {
                        continue;
                    }

                    string funcName = call.Function?.Name;
                    if (string.IsNullOrEmpty(funcName))
                    {
                        continue;
                    }

                    string callId = string.IsNullOrWhiteSpace(call.Id)
                        ? Guid.NewGuid().ToString("n")
                        : call.Id;
                    string funcArgs = call.Function?.Arguments;
                    if (string.IsNullOrEmpty(funcArgs))
                    {
                        funcArgs = "{}";
                    }

                    result.ToolCalls.Add(new ToolCallInfo
                    {
                        Id = callId,
                        Name = funcName,
                        Arguments = funcArgs
                    });
                }
            }

            return result;
        }

        /// <summary>
        /// Normalizes ThinkingLevel setting; returns null for "off" or unrecognized values.
        /// </summary>
        public static string NormalizeReasoningEffort(string thinkingLevel)
        {
            if (string.IsNullOrWhiteSpace(thinkingLevel))
            {
                return null;
            }

            string normalized = thinkingLevel.Trim().ToLowerInvariant();
            if (normalized == "none" || normalized == "low" || normalized == "medium" || normalized == "high")
            {
                return normalized;
            }

            return null;
        }

        /// <summary>
        /// Maps ModAgent provider exceptions (notably HTTP 408 RequestTimeout) to RimAssistant's
        /// expected <see cref="TimeoutException"/> / <see cref="OperationCanceledException"/> contracts.
        /// </summary>
        public static Exception MapProviderException(Exception ex, int effTimeoutSeconds, CancellationToken ct)
        {
            if (ct.IsCancellationRequested)
            {
                return new OperationCanceledException(ct);
            }

            if (ex is LlmException llmEx && llmEx.StatusCode == HttpStatusCode.RequestTimeout)
            {
                return new TimeoutException($"LLM request timed out after {effTimeoutSeconds}s", llmEx);
            }

            return ex;
        }

        private static List<ChatMessage> ConvertMessages(List<JObject> messages)
        {
            var result = new List<ChatMessage>();
            if (messages == null)
            {
                return result;
            }

            foreach (var msg in messages)
            {
                if (msg == null)
                {
                    continue;
                }

                string roleStr = (msg["role"]?.ToString() ?? "user").Trim().ToLowerInvariant();
                ChatRole role;
                switch (roleStr)
                {
                    case "system":
                        role = ChatRole.System;
                        break;
                    case "assistant":
                        role = ChatRole.Assistant;
                        break;
                    case "tool":
                        role = ChatRole.Tool;
                        break;
                    default:
                        role = ChatRole.User;
                        break;
                }

                var chatMessage = new ChatMessage
                {
                    Role = role,
                    Content = msg["content"]?.Type == JTokenType.Null ? null : msg["content"]?.ToString(),
                    Name = msg["name"]?.Type == JTokenType.Null ? null : msg["name"]?.ToString(),
                    ToolCallId = msg["tool_call_id"]?.Type == JTokenType.Null ? null : msg["tool_call_id"]?.ToString()
                };

                if (msg["tool_calls"] is JArray tcArray && tcArray.Count > 0)
                {
                    chatMessage.ToolCalls = new List<ToolCall>(tcArray.Count);
                    foreach (var tcToken in tcArray)
                    {
                        if (!(tcToken is JObject tcObj))
                        {
                            continue;
                        }

                        var fnObj = tcObj["function"] as JObject;
                        var argsToken = fnObj?["arguments"];
                        string argsStr = "{}";
                        if (argsToken != null && argsToken.Type != JTokenType.Null)
                        {
                            argsStr = argsToken.Type == JTokenType.String
                                ? argsToken.ToString()
                                : argsToken.ToString(Formatting.None);
                        }

                        chatMessage.ToolCalls.Add(new ToolCall
                        {
                            Id = tcObj["id"]?.ToString() ?? string.Empty,
                            Type = tcObj["type"]?.ToString() ?? "function",
                            Function = new ToolCallFunction
                            {
                                Name = fnObj?["name"]?.ToString() ?? string.Empty,
                                Arguments = argsStr
                            }
                        });
                    }
                }

                result.Add(chatMessage);
            }

            return result;
        }

        private static List<LlmToolDefinition> ConvertTools(IEnumerable<object> tools)
        {
            if (tools == null)
            {
                return null;
            }

            var result = new List<LlmToolDefinition>();
            foreach (object toolObj in tools)
            {
                if (toolObj == null)
                {
                    continue;
                }

                var token = toolObj as JObject ?? JObject.FromObject(toolObj);
                var fn = token["function"] as JObject ?? token;

                string name = fn["name"]?.ToString();
                if (string.IsNullOrEmpty(name))
                {
                    continue;
                }

                var parameters = fn["parameters"] as JObject;
                if (parameters == null && fn["parameters"] != null)
                {
                    parameters = JObject.FromObject(fn["parameters"]);
                }

                result.Add(new LlmToolDefinition
                {
                    Name = name,
                    Description = fn["description"]?.ToString() ?? string.Empty,
                    ParametersSchema = parameters ?? new JObject
                    {
                        ["type"] = "object",
                        ["properties"] = new JObject()
                    }
                });
            }

            return result;
        }
    }
}
