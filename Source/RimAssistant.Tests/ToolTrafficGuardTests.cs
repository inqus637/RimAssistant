using System;
using System.IO;
using Xunit;

namespace RimAssistant.Tests
{
    /// <summary>
    /// Source-gate of batch "2c": the ceiling of one tool body, eviction of old tool bodies for the budget
    /// and the end-to-end finish_reason.
    /// Checks the integration of AgentLoop, ToolResultBudget, ToolTrafficBudget and AgentHttpServer
    /// against production sources without launching the game runtime.
    /// </summary>
    public class ToolTrafficGuardTests
    {
        [Fact]
        public void AgentLoop_Pruner_Pered_Kazhdym_CompleteAsync()
        {
            string loop = ReadSource("Agent", "AgentLoop.cs");

            // AgentLoop delegates the ModAgent.AgentClient loop with soft ContextCompactor pruning and a final pass without tools
            Assert.Contains("new ContextCompactor(LlmAdapter.CreateCompactionOptions(limitChars)", loop);
            Assert.Contains("ForceFinalResponseOnMaxIterations = true", loop);
            Assert.Contains("agentClient.RunTurnAsync(session, userMessage, token)", loop);

            string adapter = ReadSource("Agent", "LlmAdapter.cs");
            Assert.Contains("EnableSoftToolPruning = true", adapter);
            Assert.Contains("PreserveRecentToolGroups = 1", adapter);
        }

        [Fact]
        public void AgentLoop_Truncator_Pered_Add_ToolSoobshcheniya()
        {
            string loop = ReadSource("Agent", "AgentLoop.cs");

            // Tool response body truncation is passed to ModAgent via ToolResultTruncator and MaxToolResultChars
            Assert.Contains("MaxToolResultChars = ToolResultBudget.MaxToolResultChars", loop);
            Assert.Contains("ToolResultTruncator = ToolResultBudget.TruncateForRequest", loop);

            // The chat buffer and log work on detail (up to 300 chars) inside observer.OnToolExecuted
            Assert.Contains("if (detail.Length > 300)", loop);
            Assert.Contains("AgentLog.ToolCall(toolName, _currentToolArgs, status, detail, isCheat);", loop);
            Assert.Contains("Content = detail,", loop);
        }

        [Fact]
        public void AgentLoop_FinishReason()
        {
            string loop = ReadSource("Agent", "AgentLoop.cs");

            // LastFinishReason field and its reset at the start of SendMessageAsync
            Assert.Contains("public static volatile string LastFinishReason", loop);
            Assert.Contains("LastFinishReason = null;", loop);

            // context_truncated is logged in exactly one branch (finish_reason == length)
            Assert.Equal(1, CountOccurrences(loop, "context_truncated"));
            Assert.Contains("string.Equals(finishReason, \"length\"", loop);

            // Freed/accumulated chars land in accounting via OnRequestPrepared
            Assert.Contains("LastAppendedChars = appendedChars;", loop);
            Assert.Contains("LastRequestChars = ContextBudget.RequestChars(_assembledUsedChars, activeSchemaChars, appendedChars);", loop);
        }

        [Fact]
        public void ToolTrafficBudget_ne_udalyaet_soobshcheniya()
        {
            string src = ReadSource("Agent", "ToolTrafficBudget.cs");

            // Placeholder and the truncation-check marker
            Assert.Contains("PrunedPrefix = \"[tool result pruned from context: \"", src);
            Assert.Contains("IsPruned", src);

            // Messages are not removed from the list (the list is not structurally mutated)
            Assert.DoesNotContain(".RemoveAt(", src);
            Assert.DoesNotContain(".Remove(", src);

            // Filtering by role == "tool" in the loop
            Assert.Contains("string role = msg.Value<string>(\"role\");", src);
            Assert.Contains("if (role != \"tool\")", src);
        }

        [Fact]
        public void ToolTrafficBudget_Zashchita_Svezhej_Gruppy_I_Oldest_First_Pin()
        {
            string src = ReadSource("Agent", "ToolTrafficBudget.cs");

            // Search from the end of the array for the last assistant with a non-empty tool_calls array (fresh group detection)
            Assert.Contains("int lastToolCallsIndex = messages.Count;", src);
            Assert.Contains("for (int i = messages.Count - 1; i >= 0; i--)", src);
            Assert.Contains("msg.Value<string>(\"role\") == \"assistant\"", src);
            Assert.Contains("msg[\"tool_calls\"] is JArray tcArray &&", src);
            Assert.Contains("tcArray.Count > 0", src);
            Assert.Contains("lastToolCallsIndex = i;", src);

            // Role pass strictly oldest-first (index from 0 to lastToolCallsIndex)
            Assert.Contains("for (int i = 0; i < lastToolCallsIndex; i++)", src);

            // Order check in the source: the fresh-group boundary definition precedes the eviction loop
            int boundaryIdx = src.IndexOf("lastToolCallsIndex = i;", StringComparison.Ordinal);
            int pruneLoopIdx = src.IndexOf("for (int i = 0; i < lastToolCallsIndex; i++)", StringComparison.Ordinal);
            Assert.True(boundaryIdx > 0 && boundaryIdx < pruneLoopIdx, "fresh group boundary must be computed before oldest-first pruning loop");
        }

        [Fact]
        public void AgentHttpServer_finish_reason_additivno()
        {
            string server = ReadSource("Core", "AgentHttpServer.cs");

            // finish_reason is added to /health and /chat/history
            Assert.Equal(2, CountOccurrences(server, "finish_reason = AgentLoop.LastFinishReason"));

            // Existing contract fields have not moved (2 occurrences each in /health and /chat/history)
            Assert.Equal(2, CountOccurrences(server, "context_used = AgentLoop.LastContextUsed"));
            Assert.Equal(2, CountOccurrences(server, "context_limit = AgentLoop.LastContextLimit"));
            Assert.Equal(2, CountOccurrences(server, "tool_schema_chars = AgentLoop.LastToolSchemaChars"));
            Assert.Equal(2, CountOccurrences(server, "appended_chars = AgentLoop.LastAppendedChars"));
            Assert.Equal(2, CountOccurrences(server, "request_chars = AgentLoop.LastRequestChars"));
            Assert.Equal(2, CountOccurrences(server, "request_floor_chars = AgentLoop.LastRequestFloorChars"));
        }

        [Fact]
        public void Kaskad_i_konstanty_ne_tronuty()
        {
            string assembler = ReadSource("Agent", "ContextAssembler.cs");

            // ContextAssembler cascade and constants are untouched
            Assert.Contains("if (curUser.Length > limitChars || baseChars > limitChars)", assembler);
            Assert.Contains("Error = ConversationErrors.MessageTooLong", assembler);
            Assert.Contains("public const int DefaultToolLineBudgetShortened = 120;", assembler);
            Assert.Contains("maxToolLineLen: DefaultToolLineBudgetShortened", assembler);
            Assert.Contains("int schemaReserve = ContextBudget.EffectiveSchemaReserve(limitChars, baseChars, toolSchemaChars);", assembler);
            Assert.Contains("int budgetForHistory = limitChars - baseChars - schemaReserve;", assembler);

            string budget = ReadSource("Agent", "ContextBudget.cs");

            // ContextBudget constants are untouched
            Assert.Contains("public const int DefaultContextKChars = 124;", budget);
            Assert.Contains("public const int MaxContextKChars = 512;", budget);
            Assert.Contains("public const int PinnedToolSchemaChars = 27543;", budget);
            Assert.Contains("public const int MinReserveChars = 512;", budget);
            Assert.Contains("public const int MinHistoryHeadroomChars = 1024;", budget);

            string schemaTests = ReadSource("RimAssistant.Tests", "ToolSchemaBudgetGateTests.cs");

            // Tool schema budget ceilings are untouched
            Assert.Contains("MaxToolSchemaChars = 26500;", schemaTests);
            Assert.Contains("MaxCheatsOnToolSchemaChars = 29500;", schemaTests);
            Assert.Contains("MinParameterDescriptionChars = 12;", schemaTests);
        }

        [Fact]
        public void Potolok_Odnogo_Tela_zafiksirovanChislom()
        {
            string resBudget = ReadSource("Agent", "ToolResultBudget.cs");

            // One tool body limit and the truncation marker
            Assert.Contains("public const int MaxToolResultChars = 6000;", resBudget);
            Assert.Contains("public const string TruncationMarker", resBudget);

            // Pure helpers without Verse.* dependencies
            Assert.DoesNotContain("Verse.", resBudget);

            string trafficBudget = ReadSource("Agent", "ToolTrafficBudget.cs");
            Assert.DoesNotContain("Verse.", trafficBudget);
        }

        private static string ReadSource(params string[] parts)
        {
            return File.ReadAllText(ProductionSourcePath(parts));
        }

        private static string ProductionSourcePath(string[] parts)
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            string sourceDir = null;
            while (dir != null)
            {
                var candidate = Path.Combine(dir.FullName, "Source");
                if (Directory.Exists(candidate))
                {
                    sourceDir = candidate;
                    break;
                }

                dir = dir.Parent;
            }

            Assert.NotNull(sourceDir);
            string path = sourceDir;
            foreach (string part in parts)
            {
                path = Path.Combine(path, part);
            }

            Assert.True(File.Exists(path), "production source must exist at " + path);
            return path;
        }

        private static int CountOccurrences(string text, string needle)
        {
            int count = 0;
            int index = 0;
            while ((index = text.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
            {
                count++;
                index += needle.Length;
            }

            return count;
        }
    }
}
