using System;
using System.IO;
using Xunit;

namespace RimAssistant.Tests
{
    /// <summary>
    /// Guards the wiring of the request-aware context budget into production sources:
    /// AgentLoop measures the tool schemas once per iteration and feeds them to the cascade,
    /// the settings floor is derived from production sources instead of the literal 1,
    /// and the API/chat indicator expose the real request size.
    /// Cascade order and error texts are pinned as untouched.
    /// </summary>
    public class ContextLimitFloorGuardTests
    {
        [Fact]
        public void AgentLoop_Schitaet_Stoimost_Shem_Odin_raz_Do_Kaskada()
        {
            string loop = ReadSource("Agent", "AgentLoop.cs");

            Assert.True(CountOccurrences(loop, "ToolRegistry.GetOpenAiTools()") == 1,
                "the tool surface must be built once per loop iteration, not per LLM call");
            Assert.Contains("int toolSchemaChars = ContextBudget.SerializedToolSchemaChars(tools);", loop);

            int toolsAt = loop.IndexOf("ToolRegistry.GetOpenAiTools()", StringComparison.Ordinal);
            int assembleAt = loop.IndexOf("ContextAssembler.Assemble(systemPrompt, userMessage, turns, limitChars, toolSchemaChars)", StringComparison.Ordinal);
            Assert.True(assembleAt > 0, "AgentLoop must pass the schema cost into the cascade");
            Assert.True(toolsAt < assembleAt, "the schema cost has to be measured before the cascade runs");

            Assert.Contains("LastRequestChars = ContextBudget.RequestChars(assembled.UsedChars, toolSchemaChars, 0);", loop);
            Assert.Contains("LastRequestFloorChars = ContextBudget.RequestFloorChars(", loop);
            Assert.Contains("public override void OnRequestPrepared(LlmRequestTelemetry telemetry)", loop);
        }

        [Fact]
        public void ContextAssembler_SchemaReserveCascade_Stays_In_Budget()
        {
            string assembler = ReadSource("Agent", "ContextAssembler.cs");

            Assert.Contains("int schemaReserve = ContextBudget.EffectiveSchemaReserve(limitChars, baseChars, toolSchemaChars);", assembler);
            Assert.Contains("int budgetForHistory = limitChars - baseChars - schemaReserve;", assembler);

            // Cascade order and the error text stay byte-for-byte as before.
            Assert.Contains("if (curUser.Length > limitChars || baseChars > limitChars)", assembler);
            Assert.Contains("Error = ConversationErrors.MessageTooLong", assembler);
            Assert.Contains("public const int DefaultToolLineBudgetShortened = 120;", assembler);
            Assert.Contains("maxToolLineLen: DefaultToolLineBudgetShortened", assembler);
        }

        [Fact]
        public void ModSettings_Pole_ContextLimita_Imeyet_Proizvedennyj_Minimum()
        {
            string mod = ReadSource("RimAssistant_Mod.cs");

            Assert.Contains("int minContextKChars = ContextBudget.MinimumContextKChars();", mod);
            Assert.Contains("right.TextFieldNumeric(ref Settings.ContextLimitKChars, ref _contextLimitKCharsBuffer, minContextKChars, ContextBudget.MaxContextKChars);", mod);
            Assert.Contains("Settings.ContextLimitKChars = ContextBudget.ClampKChars(Settings.ContextLimitKChars);", mod);

            // The old floor of 1 K chars (1000 chars) is gone: it was below the built-in prompt.
            Assert.DoesNotContain("_contextLimitKCharsBuffer, 1, 512", mod);
        }

        [Fact]
        public void Nastroyki_Klampyutsya_Pri_Zagruzke_i_Pri_Zapisi()
        {
            string settings = ReadSource("RimAssistantSettings.cs");
            string mod = ReadSource("RimAssistant_Mod.cs");

            Assert.Contains("ContextLimitKChars = RimAssistant.Agent.ContextBudget.ClampKChars(ContextLimitKChars);", settings);
            Assert.Contains("Scribe_Values.Look(ref ContextLimitKChars, \"contextLimitKChars\", RimAssistant.Agent.ContextBudget.DefaultContextKChars);", settings);

            int writeAt = mod.IndexOf("public override void WriteSettings()", StringComparison.Ordinal);
            Assert.True(writeAt > 0, "RimAssistant_Mod must keep a WriteSettings override");
            int clampAt = mod.IndexOf("Settings.ContextLimitKChars = ContextBudget.ClampKChars(Settings.ContextLimitKChars);", writeAt, StringComparison.Ordinal);
            int baseWriteAt = mod.IndexOf("base.WriteSettings();", writeAt, StringComparison.Ordinal);
            Assert.True(clampAt > 0 && clampAt < baseWriteAt, "WriteSettings must clamp the budget before serializing it");
        }

        [Fact]
        public void Defolt_Konteksta_Odnim_Istochnik_v_ContextBudget()
        {
            string settings = ReadSource("RimAssistantSettings.cs");
            string budget = ReadSource("Agent", "ContextBudget.cs");

            // 124 K chars (~31-39K tokens) is the factory default; it is written once, in
            // ContextBudget, and both the settings field and the Scribe default reference it, so
            // they cannot drift. 124 K assumes llama.cpp n_ctx >= 65536 — a smaller server context
            // truncates the request and nobody in the mod reads finish_reason to notice.
            Assert.Equal(124, RimAssistant.Agent.ContextBudget.DefaultContextKChars);
            Assert.Contains("public int ContextLimitKChars = RimAssistant.Agent.ContextBudget.DefaultContextKChars;", settings);
            Assert.Contains("public const int DefaultContextKChars = 124;", budget);
            Assert.Contains("public const int MaxContextKChars = 512;", budget);

            // No literal budget defaults left in the settings file (the old "32" pair is gone).
            Assert.DoesNotContain("ContextLimitKChars = 32;", settings);
            Assert.DoesNotContain("\"contextLimitKChars\", 32)", settings);
        }

        [Fact]
        public void Health_i_Okno_Chata_Pokazyvajut_Realnyj_Razmer_Zaprosa()
        {
            string server = ReadSource("Core", "AgentHttpServer.cs");
            string chat = ReadSource("UI", "Window_AIChat.cs");

            Assert.Equal(2, CountOccurrences(server, "request_chars = AgentLoop.LastRequestChars"));
            Assert.Equal(2, CountOccurrences(server, "tool_schema_chars = AgentLoop.LastToolSchemaChars"));
            Assert.Equal(2, CountOccurrences(server, "appended_chars = AgentLoop.LastAppendedChars"));
            Assert.Equal(2, CountOccurrences(server, "request_floor_chars = AgentLoop.LastRequestFloorChars"));

            // The pre-existing contract fields stay (the live conveyor asserts on them).
            Assert.Equal(2, CountOccurrences(server, "context_used = AgentLoop.LastContextUsed"));
            Assert.Equal(2, CountOccurrences(server, "context_limit = AgentLoop.LastContextLimit"));

            Assert.Contains("float requestK = AgentLoop.LastRequestChars / 1000f;", chat);
            Assert.Contains("req {requestK:F1}K", chat);
        }

        [Fact]
        public void Minimum_Vyveden_Iz_BuiltIn_Prompta_i_Indeksa_Znanij_a_Ne_Iz_Literalov()
        {
            string budget = ReadSource("Agent", "ContextBudget.cs");

            Assert.Contains("Math.Max(PromptSource.RussianBuiltin.Length, PromptSource.EnglishBuiltin.Length)", budget);
            Assert.Contains("KnowledgeIndexBlock.MaxBlockChars", budget);
            Assert.Contains("public const int MinReserveChars = 512;", budget);
            Assert.Contains("public const int MinHistoryHeadroomChars = 1024;", budget);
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
