using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RimAssistant.Agent;
using Xunit;

namespace RimAssistant.Tests
{
    /// <summary>
    /// Budget accounting for the physical chat-completion request: the serialized tool schemas,
    /// the mandatory prompt floor and the derived ModSettings lower bound.
    /// </summary>
    public class ContextBudgetTests
    {
        /// <summary>Tool description chars pinned by ToolDescriptionGateTests (cheats + knowledge-write included).</summary>
        private const int PinnedDescriptionChars = 6182;

        [Fact]
        public void Proizvodnyj_Pol_Zaprosa_Bolshe_Summy_BuiltInPrompt_Shem_i_Indeksa()
        {
            int promptChars = BuiltinPromptChars();
            int indexChars = KnowledgeIndexBlock.MaxBlockChars;
            int schemaChars = ContextBudget.PinnedToolSchemaChars;

            int floor = ContextBudget.RequestFloorChars(promptChars, schemaChars, indexChars, ContextBudget.MinReserveChars);

            Assert.Equal(promptChars + schemaChars + indexChars + ContextBudget.MinReserveChars, floor);
            Assert.True(floor > promptChars + schemaChars + indexChars,
                $"request floor {floor} must exceed built-in prompt + schemas + knowledge index");

            // Measured fact: the serialized schema blob dominates the request — it is ~5x the
            // pinned description sum and ~6x the built-in prompt, so it cannot stay unaccounted.
            Assert.True(schemaChars > PinnedDescriptionChars,
                $"schemas {schemaChars} must exceed the pinned description sum {PinnedDescriptionChars}");
            Assert.True(schemaChars > promptChars, $"schemas {schemaChars} must exceed the built-in prompt {promptChars}");
        }

        [Fact]
        public void Zaglushka_Razmera_Shem_Sootvetstvuet_Izmjerennomu_Poverkhu_Registra()
        {
            // Measured on the real registry (game 1.6.4871, 2026-11-10: cheats off / knowledge-write off =
            // 65 tools -> 29236 chars; cheats on = 73 tools -> 32181; cheats + knowledge-write
            // = 75 tools -> 32835). The lower bound was raised: the get_rooms schema grew, the floor must be computed from a fresh measurement.
            // The pin must stay inside that band, otherwise the tool
            // surface moved and the derived floor went stale with it. Re-measure with the
            // probe (JArray.FromObject(GetOpenAiTools()).ToString(Formatting.None)) or with
            // ToolSchemaBudgetGateTests, which recomputes the same blob from the sources.
            Assert.InRange(ContextBudget.PinnedToolSchemaChars, 27500, 31695);
        }

        [Fact]
        public void SerializedToolSchemaChars_Meritsja_Kak_Kompaktnyj_JSON_Telo_Zaprosa()
        {
            var tools = new List<object>
            {
                new
                {
                    type = "function",
                    function = new
                    {
                        name = "get_pawns",
                        description = "colony pawns slice",
                        parameters = new { type = "object", properties = new { ids = new { type = "array", items = new { type = "integer" } } } }
                    }
                },
                new
                {
                    type = "function",
                    function = new { name = "get_weather", description = "weather slice", parameters = new { type = "object", properties = new { } } }
                }
            };

            // RequestBuilder embeds the very same shape: payload["tools"] = JArray.FromObject(tools).
            string expected = JArray.FromObject(tools).ToString(Formatting.None);
            Assert.Contains("get_pawns", expected);
            Assert.Equal(expected.Length, ContextBudget.SerializedToolSchemaChars(tools));

            Assert.Equal(0, ContextBudget.SerializedToolSchemaChars(null));
            Assert.Equal(0, ContextBudget.SerializedToolSchemaChars(new List<object>()));
        }

        [Fact]
        public void Klamp_Podnimayet_Melkii_Porog_i_Sohranjaet_Fabrichnyj_Defolt()
        {
            int min = ContextBudget.MinimumContextKChars();

            // The old floor of 1 K chars let a setting live under which every request died with
            // "message too long"; the factory default must stay a legal value.
            Assert.True(min > 1, $"derived floor must be above 1 K chars, got {min}");
            Assert.True(min <= ContextBudget.DefaultContextKChars,
                $"the factory default {ContextBudget.DefaultContextKChars} K must stay legal, floor is {min}");

            Assert.Equal(ContextBudget.DefaultContextKChars, ContextBudget.ClampKChars(0));
            Assert.Equal(ContextBudget.DefaultContextKChars, ContextBudget.ClampKChars(-7));
            Assert.Equal(min, ContextBudget.ClampKChars(1));
            Assert.Equal(min, ContextBudget.ClampKChars(min - 1));
            Assert.Equal(min, ContextBudget.ClampKChars(min));
            Assert.Equal(64, ContextBudget.ClampKChars(64));
            Assert.Equal(ContextBudget.MaxContextKChars, ContextBudget.ClampKChars(ContextBudget.MaxContextKChars + 10));
        }

        [Fact]
        public void Proizvodnyy_Porog_KChars_Pokryvaet_BuiltIn_Prompt_i_Indeks_Znanij()
        {
            int floorChars = ContextBudget.MinimumContextKChars() * ContextBudget.CharsPerKChar;
            int promptChars = BuiltinPromptChars();

            Assert.True(floorChars >= ContextBudget.ConversationFloorChars(promptChars, KnowledgeIndexBlock.MaxBlockChars, ContextBudget.MinReserveChars));
            Assert.True(floorChars > promptChars + KnowledgeIndexBlock.MaxBlockChars,
                $"floor {floorChars} must cover the built-in prompt {promptChars} plus the KNOWLEDGE INDEX budget");
        }

        [Fact]
        public void Uchenie_Shem_Drovaet_Old_Turny_Ranshe_Chem_Bez_Nih()
        {
            var turns = ManyTurns(6, 4000);
            string systemPrompt = new string('s', 1000);
            string user = "question";

            var withoutSchemas = ContextAssembler.Assemble(systemPrompt, user, turns, 40000, 0);
            var withSchemas = ContextAssembler.Assemble(systemPrompt, user, turns, 40000, 20000);

            Assert.True(withoutSchemas.Ok);
            Assert.True(withSchemas.Ok);
            Assert.Equal(0, withoutSchemas.SchemaReserveChars);
            Assert.Equal(20000, withSchemas.SchemaReserveChars);
            Assert.True(withSchemas.Messages.Count < withoutSchemas.Messages.Count,
                $"schema-aware budget must drop old turns earlier: {withSchemas.Messages.Count} vs {withoutSchemas.Messages.Count}");
            Assert.True(withSchemas.UsedChars <= 40000 && withoutSchemas.UsedChars <= 40000);
            Assert.Equal(0, withoutSchemas.ToolSchemaChars);
            Assert.Equal(20000, withSchemas.ToolSchemaChars);
        }

        [Fact]
        public void Pri_Fabrichnom_Defolte_Rezerv_Shem_Bersja_a_Istorija_Vivaet()
        {
            int limit = ContextBudget.DefaultContextKChars * ContextBudget.CharsPerKChar;
            int schemas = ContextBudget.PinnedToolSchemaChars;

            // The factory default must sit far above the pinned schema blob: 4x the blob, so the
            // reservation is actually taken instead of being skipped as "the ceiling cannot hold
            // prompt + schemas + headroom" (that skip is the degenerate branch, see the test below).
            Assert.True(schemas * 4 <= limit,
                $"factory default {limit} chars must leave >=4x room over the {schemas}-char schema blob");

            var res = ContextAssembler.Assemble(PromptSource.RussianBuiltin, "hello", ManyTurns(20, 2000),
                limit, schemas);

            Assert.True(res.Ok);
            Assert.Equal(schemas, res.SchemaReserveChars);
            Assert.True(res.Messages.Count > 20, "history must survive the reservation at the factory default");
            Assert.True(ContextBudget.RequestChars(res.UsedChars, res.ToolSchemaChars, 0) <= limit,
                "the physical request must fit the factory default while the reservation is active");
        }

        [Fact]
        public void Pri_Limite_Nizhe_Pola_Zaprosa_Rezerv_Ne_Sjedaet_Vsyu_Istoriju()
        {
            var turns = ManyTurns(4, 3000);
            string systemPrompt = new string('s', 2000);

            // The ceiling is derived from the pinned schema blob so the scenario stays
            // "overbooked" whatever the surface measures today: prompt + schemas +
            // MinHistoryHeadroomChars no longer fit, so reserving would leave zero for
            // history and the overflow is reported instead (RequestChars), not enforced.
            int schemas = ContextBudget.PinnedToolSchemaChars;
            int limit = systemPrompt.Length + schemas + ContextBudget.MinHistoryHeadroomChars - 1;

            var res = ContextAssembler.Assemble(systemPrompt, "hello", turns, limit, schemas);

            Assert.True(res.Ok);
            Assert.Equal(0, res.SchemaReserveChars);
            Assert.Equal(schemas, res.ToolSchemaChars);
            Assert.True(res.Messages.Count > 3, "history must survive an overbooked ceiling");
            Assert.True(ContextBudget.RequestChars(res.UsedChars, res.ToolSchemaChars, 0) > limit,
                "the overbooked physical request must be visible through RequestChars");
        }

        [Fact]
        public void Slishkom_Dlinnoe_Soobshchenie_Vse_Eshchyo_Daet_MessageTooLong()
        {
            string huge = new string('x', 33000);

            var res = ContextAssembler.Assemble("sys", huge, new List<ConversationTurn>(), 32000, ContextBudget.PinnedToolSchemaChars);

            Assert.False(res.Ok);
            Assert.Equal(ConversationErrors.MessageTooLong, res.Error);
            Assert.Equal(0, res.SchemaReserveChars);
        }

        [Fact]
        public void Rezerv_Shem_Ne_Lomajet_Kaskad_Sokraschenija_Tool_Strok()
        {
            // One long turn whose tool line only fits after the 120-char shortening: with a schema
            // reservation active the cascade order (drop old -> shorten tool lines -> message too
            // long) and the 120-char shortening itself must stay exactly as they were.
            var turn = new ConversationTurn
            {
                UserText = new string('u', 500),
                FinalText = new string('a', 100),
                ToolCallLines = new List<string> { new string('t', 4000) }
            };

            var aware = ContextAssembler.Assemble(new string('s', 1000), "u", new List<ConversationTurn> { turn }, 5200, 200);

            Assert.True(aware.Ok);
            Assert.Equal(200, aware.SchemaReserveChars);
            Assert.Equal(4, aware.Messages.Count); // system, history user, history assistant, current user

            string historyAssistant = aware.Messages[2]["content"].ToString();
            Assert.Contains(new string('t', 117) + "...", historyAssistant);
            Assert.DoesNotContain(new string('t', 200), historyAssistant);
        }

        private static int BuiltinPromptChars()
        {
            return Math.Max(PromptSource.RussianBuiltin.Length, PromptSource.EnglishBuiltin.Length);
        }

        private static List<ConversationTurn> ManyTurns(int count, int charsPerTurn)
        {
            var turns = new List<ConversationTurn>();
            for (int i = 0; i < count; i++)
            {
                turns.Add(new ConversationTurn
                {
                    UserText = new string('u', charsPerTurn / 2),
                    FinalText = new string('a', charsPerTurn / 2)
                });
            }

            return turns;
        }
    }
}
