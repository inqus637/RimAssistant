using System;
using RimAssistant.Agent;
using Xunit;

namespace RimAssistant.Tests
{
    public class PromptSourceTests
    {
        private const string StubBuiltin = "You are RimAssistant v9.\n" +
            PromptSource.StandardProhibition + "\n" +
            "Act as helpful colony AI assistant.";

        [Fact]
        public void SelectPrompt_WithoutOverrideAndCheatsDisabled_ReturnsBuiltin()
        {
            // SelectPrompt(builtin,false,null)==builtin
            string resultNull = PromptSource.SelectPrompt(StubBuiltin, false, null);
            Assert.Equal(StubBuiltin, resultNull);
            Assert.Contains(PromptSource.StandardProhibition, resultNull);
            Assert.DoesNotContain("CHEAT MODE IS ACTIVE", resultNull);

            // SelectPrompt(builtin,false,"   ")==builtin (whitespace=no override)
            string resultWhitespace = PromptSource.SelectPrompt(StubBuiltin, false, "   \t\r\n   ");
            Assert.Equal(StubBuiltin, resultWhitespace);

            string resultEmpty = PromptSource.SelectPrompt(StubBuiltin, false, "");
            Assert.Equal(StubBuiltin, resultEmpty);
        }

        [Fact]
        public void SelectPrompt_WithCustomOverride_OverridesCheatsAndBuiltin()
        {
            string customOverride = "Custom instructions for pawn control.";

            // SelectPrompt(builtin,true,ov)==ov (override > cheat)
            string resultWithCheats = PromptSource.SelectPrompt(StubBuiltin, true, customOverride);
            Assert.Equal(customOverride, resultWithCheats);

            string resultWithoutCheats = PromptSource.SelectPrompt(StubBuiltin, false, customOverride);
            Assert.Equal(customOverride, resultWithoutCheats);
        }

        [Fact]
        public void SelectPrompt_CheatsEnabledWithoutOverride_ReplacesStandardProhibitionWithCheatParagraph()
        {
            // SelectPrompt(builtin,true,null) contains "CHEAT MODE IS ACTIVE" and does NOT contain StandardProhibition
            string result = PromptSource.SelectPrompt(StubBuiltin, true, null);

            Assert.Contains("CHEAT MODE IS ACTIVE", result);
            Assert.Contains("Forbidden even in cheat mode", result);
            Assert.DoesNotContain(PromptSource.StandardProhibition, result);
        }

        [Fact]
        public void SelectPrompt_CheatsDisabledWithoutOverride_ContainsStandardProhibitionAndNoCheatParagraph()
        {
            // SelectPrompt(builtin,false,null) contains StandardProhibition and does NOT contain "CHEAT MODE IS ACTIVE"
            string result = PromptSource.SelectPrompt(StubBuiltin, false, null);

            Assert.Contains(PromptSource.StandardProhibition, result);
            Assert.DoesNotContain("CHEAT MODE IS ACTIVE", result);
        }

        [Fact]
        public void ApplyCheat_NullBuiltin_ReturnsNull()
        {
            Assert.Null(PromptSource.ApplyCheat(null));
        }

        [Fact]
        public void RussianBuiltin_ContainsStandardProhibitionAndCorePhrases()
        {
            Assert.Contains(PromptSource.StandardProhibition, PromptSource.RussianBuiltin);
            Assert.Contains("Answer concisely in the user's language.", PromptSource.RussianBuiltin);
            Assert.Contains("Colony state is NOT in this prompt", PromptSource.RussianBuiltin);
            Assert.Contains("History is the PAST", PromptSource.RussianBuiltin);
            Assert.Contains("Batch calls", PromptSource.RussianBuiltin);
            // New construction chain: get_base_overview -> audit_colony_buildings -> find_build_location -> build_room -> place_in_room
            Assert.Contains("get_base_overview -> audit_colony_buildings -> find_build_location -> build_room -> place_in_room", PromptSource.RussianBuiltin);
            // Checks of the forbidden-material availability rule and RimWorld 1.6 rules in RU
            Assert.Contains("set_forbidden", PromptSource.RussianBuiltin);
            Assert.Contains("haul_items", PromptSource.RussianBuiltin);
            Assert.Contains("get_zone_analysis", PromptSource.RussianBuiltin);
            Assert.Contains("pawns ignore forbidden items", PromptSource.RussianBuiltin);
            Assert.Contains("get_farming_overview -> create_farm_plot/manage_farm", PromptSource.RussianBuiltin);
            Assert.Contains("zone ID 0 is valid", PromptSource.RussianBuiltin);
            Assert.Contains("propose_rule", PromptSource.RussianBuiltin);
            Assert.Contains("confirmation", PromptSource.RussianBuiltin);

            Assert.Contains(PromptSource.EnglishStandardProhibition, PromptSource.EnglishBuiltin);
            Assert.Contains("Colony state is NOT in this prompt", PromptSource.EnglishBuiltin);
            Assert.Contains("History is the PAST", PromptSource.EnglishBuiltin);
            Assert.Contains("Batch calls", PromptSource.EnglishBuiltin);
            Assert.Contains("get_base_overview -> audit_colony_buildings -> find_build_location -> build_room -> place_in_room", PromptSource.EnglishBuiltin);
            // Checks of the forbidden-material availability rule and RimWorld 1.6 rules in EN
            Assert.Contains("set_forbidden", PromptSource.EnglishBuiltin);
            Assert.Contains("haul_items", PromptSource.EnglishBuiltin);
            Assert.Contains("get_zone_analysis", PromptSource.EnglishBuiltin);
            Assert.Contains("pawns ignore forbidden items", PromptSource.EnglishBuiltin);
            Assert.Contains("get_farming_overview -> create_farm_plot/manage_farm", PromptSource.EnglishBuiltin);
            Assert.Contains("zone ID 0 is valid", PromptSource.EnglishBuiltin);
            Assert.Contains("propose_rule", PromptSource.EnglishBuiltin);
            Assert.Contains("Answer concisely in the user's language.", PromptSource.EnglishBuiltin);
            Assert.Contains("confirmation", PromptSource.EnglishBuiltin);

            Assert.InRange(PromptSource.RussianBuiltin.Length, 600, 2200);
            Assert.InRange(PromptSource.EnglishBuiltin.Length, 600, 2200);
        }

        [Fact]
        public void BuiltinPrompts_ContainBatchToolCallsInstruction()
        {
            string russian = PromptSource.RussianBuiltin;
            string english = PromptSource.EnglishBuiltin;

            // RU: presence of "several tool_calls" and "independent"
            Assert.Contains("several tool_calls", russian);
            Assert.Contains("independent", russian);

            // EN: presence of "several tool_calls" (or "multiple tool_calls") and "independent"
            Assert.True(english.Contains("several tool_calls") || english.Contains("multiple tool_calls"));
            Assert.Contains("independent", english);

            // Assert of absence of tool names ("get_") in the added line
            string[] ruLines = russian.Split('\n');
            string ruBatchLine = Array.Find(ruLines, l => l.Contains("several tool_calls"));
            Assert.NotNull(ruBatchLine);
            Assert.DoesNotContain("get_", ruBatchLine);

            string[] enLines = english.Split('\n');
            string enBatchLine = Array.Find(enLines, l => l.Contains("tool_calls") && l.Contains("independent"));
            Assert.NotNull(enBatchLine);
            Assert.DoesNotContain("get_", enBatchLine);
        }

        [Fact]
        public void BuiltinPrompts_BudgetAndFloorInvariants_ArePreserved()
        {
            Assert.InRange(PromptSource.RussianBuiltin.Length, 600, 2200);
            Assert.InRange(PromptSource.EnglishBuiltin.Length, 600, 2200);

            // minimal ContextLimitKChars — derived from built-in; after adding the forbidden rule the built-in became 1951 chars, floor 1951+600+512=3063 -> 4K
            int minKChars = ContextBudget.MinimumContextKChars();
            Assert.Equal(4, minKChars);

            int maxPromptChars = Math.Max(PromptSource.RussianBuiltin.Length, PromptSource.EnglishBuiltin.Length);
            int requestFloor = ContextBudget.RequestFloorChars(
                maxPromptChars,
                ContextBudget.PinnedToolSchemaChars,
                KnowledgeIndexBlock.MaxBlockChars,
                ContextBudget.MinReserveChars);

            Assert.Equal(maxPromptChars + ContextBudget.PinnedToolSchemaChars + KnowledgeIndexBlock.MaxBlockChars + ContextBudget.MinReserveChars, requestFloor);
            Assert.InRange(requestFloor, 30500, 31500);
            // Was 32239 with prompt 5118, was 28894 with prompt 1773 and schemas 26009, was 30322 with schemas 27437, became 31419 with schemas 28534, became 32300 with schemas 29236 (get_rooms selectors), became 32319 with schemas 29255 (designate_area: roof + slaughter in @enum).
        }

        [Fact]
        public void ApplyCheat_OnRussianBuiltin_ReplacesStandardProhibitionWithCheatParagraph()
        {
            string result = PromptSource.ApplyCheat(PromptSource.RussianBuiltin);
            Assert.DoesNotContain(PromptSource.StandardProhibition, result);
            Assert.Contains("CHEAT MODE IS ACTIVE", result);
            Assert.Contains("Forbidden even in cheat mode", result);
        }
    }
}
