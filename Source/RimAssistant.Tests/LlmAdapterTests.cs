using System;
using System.Collections.Generic;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using ModAgent;
using ModAgent.Compaction;
using ModAgent.Models;
using ModAgent.Providers;
using Newtonsoft.Json.Linq;
using RimAssistant.Agent;
using Xunit;
using ModAgentLlmResponse = ModAgent.Providers.LlmResponse;

namespace RimAssistant.Tests
{
    public class LlmAdapterTests
    {
        [Theory]
        [InlineData("off")]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("unknown")]
        [InlineData("super_high")]
        public void BuildRequest_OffNullEmptyUnknown_OmitsReasoningEffort(string thinkingLevel)
        {
            var messages = new List<JObject>
            {
                new JObject { ["role"] = "user", ["content"] = "hello" }
            };

            LlmRequest request = LlmAdapter.BuildRequest("test-model", messages, null, thinkingLevel);

            Assert.True(request.ExtraBodyParameters == null || !request.ExtraBodyParameters.ContainsKey("reasoning_effort"));
        }

        [Fact]
        public void BuildRequest_ExplicitNone_SetsReasoningEffortNone()
        {
            var messages = new List<JObject>
            {
                new JObject { ["role"] = "user", ["content"] = "hello" }
            };

            LlmRequest request = LlmAdapter.BuildRequest("test-model", messages, null, " NONE ");

            Assert.NotNull(request.ExtraBodyParameters);
            Assert.Equal("none", request.ExtraBodyParameters["reasoning_effort"]);
        }

        [Theory]
        [InlineData("low", "low")]
        [InlineData("medium", "medium")]
        [InlineData("high", "high")]
        [InlineData(" LOW ", "low")]
        [InlineData("  Medium  ", "medium")]
        [InlineData("HIGH", "high")]
        public void BuildRequest_ValidLevels_SetsNormalizedReasoningEffort(string thinkingLevel, string expected)
        {
            var messages = new List<JObject>
            {
                new JObject { ["role"] = "user", ["content"] = "hello" }
            };

            LlmRequest request = LlmAdapter.BuildRequest("test-model", messages, null, thinkingLevel);

            Assert.NotNull(request.ExtraBodyParameters);
            Assert.Equal(expected, request.ExtraBodyParameters["reasoning_effort"]);
        }

        [Fact]
        public void BuildRequest_NullOrEmptyTools_OmitsToolsAndToolChoice()
        {
            var messages = new List<JObject>
            {
                new JObject { ["role"] = "user", ["content"] = "hello" }
            };

            LlmRequest reqNull = LlmAdapter.BuildRequest("test-model", messages, null, "off");
            Assert.Null(reqNull.Tools);
            Assert.Null(reqNull.ToolChoice);
            Assert.Null(reqNull.ExtraBodyParameters);

            LlmRequest reqEmpty = LlmAdapter.BuildRequest("test-model", messages, new List<object>(), "off");
            Assert.Null(reqEmpty.Tools);
            Assert.Null(reqEmpty.ToolChoice);
            Assert.Null(reqEmpty.ExtraBodyParameters);
        }

        [Fact]
        public void BuildRequest_NonEmptyTools_IncludesToolsAndToolChoiceAuto()
        {
            var messages = new List<JObject>
            {
                new JObject { ["role"] = "user", ["content"] = "hello" }
            };
            var tools = new List<object>
            {
                new
                {
                    type = "function",
                    function = new
                    {
                        name = "get_colony_summary",
                        description = "Summary",
                        parameters = new { type = "object", properties = new { } }
                    }
                }
            };

            LlmRequest request = LlmAdapter.BuildRequest("test-model", messages, tools, "off");

            Assert.NotNull(request.Tools);
            Assert.Single(request.Tools);
            Assert.Equal("get_colony_summary", request.Tools[0].Name);
            Assert.Equal("Summary", request.Tools[0].Description);
            Assert.Same(LlmToolChoice.Auto, request.ToolChoice);
            Assert.Null(request.ExtraBodyParameters);
        }

        [Fact]
        public void BuildRequest_PreservesRolesToolCallsAndToolResults()
        {
            var messages = new List<JObject>
            {
                new JObject { ["role"] = "system", ["content"] = "System prompt" },
                new JObject { ["role"] = "user", ["content"] = "Chop wood" },
                new JObject
                {
                    ["role"] = "assistant",
                    ["content"] = null,
                    ["tool_calls"] = new JArray
                    {
                        new JObject
                        {
                            ["id"] = "call_1",
                            ["type"] = "function",
                            ["function"] = new JObject
                            {
                                ["name"] = "chop_wood",
                                ["arguments"] = "{\"radius\":10}"
                            }
                        }
                    }
                },
                new JObject
                {
                    ["role"] = "tool",
                    ["tool_call_id"] = "call_1",
                    ["content"] = "{\"ok\":true}"
                }
            };

            LlmRequest request = LlmAdapter.BuildRequest("custom-llm-model", messages, null, "medium");

            Assert.Equal("custom-llm-model", request.Model);
            Assert.Equal(LlmAdapter.DefaultTemperature, request.Temperature);
            Assert.Equal(4, request.Messages.Count);
            Assert.Equal(ChatRole.System, request.Messages[0].Role);
            Assert.Equal("System prompt", request.Messages[0].Content);
            Assert.Equal(ChatRole.User, request.Messages[1].Role);
            Assert.Equal(ChatRole.Assistant, request.Messages[2].Role);
            Assert.Null(request.Messages[2].Content);
            Assert.Single(request.Messages[2].ToolCalls);
            Assert.Equal("call_1", request.Messages[2].ToolCalls[0].Id);
            Assert.Equal("chop_wood", request.Messages[2].ToolCalls[0].Function.Name);
            Assert.Equal("{\"radius\":10}", request.Messages[2].ToolCalls[0].Function.Arguments);
            Assert.Equal(ChatRole.Tool, request.Messages[3].Role);
            Assert.Equal("call_1", request.Messages[3].ToolCallId);
            Assert.Equal("{\"ok\":true}", request.Messages[3].Content);
        }

        [Fact]
        public void BuildProviderOptions_ClampsTimeoutAndConfiguresSafeRetry()
        {
            OpenAiProviderOptions options = LlmAdapter.BuildProviderOptions("http://localhost:8080/v1/", "secret", "model-x", 3);

            Assert.Equal("http://localhost:8080/v1", options.BaseUrl);
            Assert.Equal("secret", options.ApiKey);
            Assert.Equal("model-x", options.Model);
            Assert.Equal(TimeSpan.FromSeconds(10), options.Timeout);
            Assert.Equal(1, options.RetryPolicy.MaxRetries);
            Assert.False(options.RetryPolicy.RetryOnTimeout);
        }

        [Fact]
        public void ToLlmResponse_MapsContentFinishReasonAndToolCalls()
        {
            var modResp = new ModAgentLlmResponse
            {
                Content = "Done.",
                FinishReason = "tool_calls",
                ToolCalls = new List<ToolCall>
                {
                    new ToolCall
                    {
                        Id = "call_1",
                        Function = new ToolCallFunction { Name = "scan_area", Arguments = "{\"x\":1}" }
                    },
                    new ToolCall
                    {
                        Id = "",
                        Function = new ToolCallFunction { Name = "get_rooms", Arguments = "" }
                    },
                    new ToolCall
                    {
                        Id = "call_skip",
                        Function = new ToolCallFunction { Name = "", Arguments = "{}" }
                    }
                }
            };

            RimAssistant.Agent.LlmResponse mapped = LlmAdapter.ToLlmResponse(modResp);

            Assert.Equal("Done.", mapped.Content);
            Assert.Equal("tool_calls", mapped.FinishReason);
            Assert.Equal(2, mapped.ToolCalls.Count);
            Assert.Equal("call_1", mapped.ToolCalls[0].Id);
            Assert.Equal("scan_area", mapped.ToolCalls[0].Name);
            Assert.Equal("{\"x\":1}", mapped.ToolCalls[0].Arguments);
            Assert.False(string.IsNullOrWhiteSpace(mapped.ToolCalls[1].Id));
            Assert.Equal("get_rooms", mapped.ToolCalls[1].Name);
            Assert.Equal("{}", mapped.ToolCalls[1].Arguments);
        }

        [Fact]
        public void MapProviderException_TimeoutAndCancel_MappedAccurately()
        {
            var timeoutEx = new LlmException("timed out", HttpStatusCode.RequestTimeout, isTransient: true);
            Exception mappedTimeout = LlmAdapter.MapProviderException(timeoutEx, 120, CancellationToken.None);
            Assert.IsType<TimeoutException>(mappedTimeout);
            Assert.Contains("timed out after 120s", mappedTimeout.Message);

            using (var cts = new CancellationTokenSource())
            {
                cts.Cancel();
                Exception mappedCancel = LlmAdapter.MapProviderException(timeoutEx, 120, cts.Token);
                Assert.IsType<OperationCanceledException>(mappedCancel);
            }
        }

        [Fact]
        public void CreateSessionFromAssembled_ExcludesLeadingSystemAndTrailingUser()
        {
            var assembled = new List<JObject>
            {
                new JObject { ["role"] = "system", ["content"] = "sys" },
                new JObject { ["role"] = "user", ["content"] = "prev user" },
                new JObject { ["role"] = "assistant", ["content"] = "prev reply" },
                new JObject { ["role"] = "user", ["content"] = "current user" }
            };

            using (AgentSession session = LlmAdapter.CreateSessionFromAssembled(assembled, "Prior summary"))
            {
                Assert.Equal("Prior summary", session.Summary);
                Assert.Equal(2, session.History.Count);
                Assert.Equal(ChatRole.User, session.History[0].Role);
                Assert.Equal("prev user", session.History[0].Content);
                Assert.Equal(ChatRole.Assistant, session.History[1].Role);
                Assert.Equal("prev reply", session.History[1].Content);
            }
        }

        [Fact]
        public void GetOrBuildToolRegistry_CachesSameKeyAndRebuildsOnNewKey()
        {
            var tools = new List<object>
            {
                new
                {
                    type = "function",
                    function = new
                    {
                        name = "scan_area",
                        description = "Scan map",
                        parameters = new { type = "object", properties = new { } }
                    }
                }
            };

            var first = LlmAdapter.GetOrBuildToolRegistry("test:key:1", tools, (n, a) => Task.FromResult("{}"));
            var second = LlmAdapter.GetOrBuildToolRegistry("test:key:1", tools, (n, a) => Task.FromResult("{}"));
            var third = LlmAdapter.GetOrBuildToolRegistry("test:key:2", tools, (n, a) => Task.FromResult("{}"));

            Assert.Same(first, second);
            Assert.NotSame(first, third);
        }

        [Fact]
        public async Task BuildToolRegistry_RegistersAndDispatchesTools()
        {
            var tools = new List<object>
            {
                new
                {
                    type = "function",
                    function = new
                    {
                        name = "scan_area",
                        description = "Scan map",
                        parameters = new { type = "object", properties = new { } }
                    }
                }
            };

            string capturedName = null;
            string capturedArgs = null;
            var registry = LlmAdapter.BuildToolRegistry(tools, (name, args) =>
            {
                capturedName = name;
                capturedArgs = args;
                return Task.FromResult("{\"ok\":true}");
            });

            Assert.True(registry.TryGetTool("scan_area", out var registered));
            Assert.False(registered.RunOnMainThread);
            string res = await registered.ExecuteAsync("{\"x\":5}", CancellationToken.None);
            Assert.Equal("{\"ok\":true}", res);
            Assert.Equal("scan_area", capturedName);
            Assert.Equal("{\"x\":5}", capturedArgs);
        }

        [Fact]
        public void CreateCompactionOptions_EnablesSoftToolPruning()
        {
            CompactionOptions opts = LlmAdapter.CreateCompactionOptions(124000);

            Assert.True(opts.EnableSoftToolPruning);
            Assert.Equal(1, opts.PreserveRecentToolGroups);
            Assert.Equal(4, opts.PreserveLastMessages);
            Assert.Equal(LiveStateOps.SmartCompactionSystemPrompt, opts.SummarizationPrompt);
            Assert.Equal(1653, opts.SummarizationMaxTokens);
            Assert.Equal("none", opts.SummarizationReasoningEffort);
            Assert.Equal(826, opts.SummaryBudgetEstimateTokens);
            Assert.True(opts.EnableDeterministicFallback);
            Assert.Equal(3100, opts.MaxFallbackSummaryChars);
            Assert.StartsWith(ToolTrafficBudget.PrunedPrefix, opts.SoftPruningPlaceholder);
            Assert.True(opts.MaxContextTokens >= 1000);
        }

        [Fact]
        public void CreateCompactionOptions_ScalesProportionallyWithContextLimit()
        {
            CompactionOptions tiny = LlmAdapter.CreateCompactionOptions(24000);
            Assert.Equal(8000, tiny.MaxContextTokens);
            Assert.Equal(2, tiny.PreserveLastMessages);
            Assert.Equal(512, tiny.SummarizationMaxTokens);
            Assert.Equal(256, tiny.SummaryBudgetEstimateTokens);
            Assert.Equal(1200, tiny.MaxFallbackSummaryChars);

            CompactionOptions small = LlmAdapter.CreateCompactionOptions(32000);
            Assert.Equal(10666, small.MaxContextTokens);
            Assert.Equal(4, small.PreserveLastMessages);
            Assert.Equal(512, small.SummarizationMaxTokens);
            Assert.Equal(256, small.SummaryBudgetEstimateTokens);
            Assert.Equal(1200, small.MaxFallbackSummaryChars);

            CompactionOptions large = LlmAdapter.CreateCompactionOptions(256000);
            Assert.Equal(85333, large.MaxContextTokens);
            Assert.Equal(6, large.PreserveLastMessages);
            Assert.Equal(2560, large.SummarizationMaxTokens);
            Assert.Equal(1024, large.SummaryBudgetEstimateTokens);
            Assert.Equal(4800, large.MaxFallbackSummaryChars);
        }

        [Fact]
        public void BuildProviderOptions_EnablesPromptCaching_AndRespectsThinkingOff()
        {
            OpenAiProviderOptions off = LlmAdapter.BuildProviderOptions("http://127.0.0.1:8080/v1", null, "test-model", 60, "off");
            Assert.Equal(true, off.ExtraBodyParameters["cache_prompt"]);
            Assert.False(off.ExtraBodyParameters.ContainsKey("reasoning_effort"));

            OpenAiProviderOptions low = LlmAdapter.BuildProviderOptions("http://127.0.0.1:8080/v1", null, "test-model", 60, "low");
            Assert.Equal(true, low.ExtraBodyParameters["cache_prompt"]);
            Assert.Equal("low", low.ExtraBodyParameters["reasoning_effort"]);
        }

        [Fact]
        public void EstimateSessionChars_SumsSystemSummaryAndHistory()
        {
            using var session = new AgentSession { Summary = "12345" };
            session.History.Add(ChatMessage.User("abc"));
            session.History.Add(ChatMessage.Assistant(null, new List<ToolCall>
            {
                new ToolCall { Id = "t1", Function = new ToolCallFunction { Name = "fn", Arguments = "{}" } }
            }));

            int total = LlmAdapter.EstimateSessionChars("sys", session);
            Assert.Equal(3 + 5 + 3 + 2 + 2, total);
        }
    }
}
