using System;
using System.Collections.Generic;
using System.Linq;
using RimAssistant.Agent;
using RimAssistant.Core;
using Xunit;

namespace RimAssistant.Tests
{
    public class ContextAssemblerTests
    {
        [Fact]
        public void Assemble_EmptyHistory_ReturnsSystemAndUserOnly()
        {
            string systemPrompt = "You are RimAssistant.";
            string currentUser = "How is the colony doing?";

            var result = ContextAssembler.Assemble(systemPrompt, currentUser, new List<ConversationTurn>(), 10000);

            Assert.True(result.Ok);
            Assert.Null(result.Error);
            Assert.Equal(2, result.Messages.Count);
            Assert.Equal("system", result.Messages[0]["role"]?.ToString());
            Assert.Equal(systemPrompt, result.Messages[0]["content"]?.ToString());
            Assert.Equal("user", result.Messages[1]["role"]?.ToString());
            Assert.Equal(currentUser, result.Messages[1]["content"]?.ToString());
            Assert.Equal(systemPrompt.Length + currentUser.Length, result.UsedChars);
        }

        [Fact]
        public void Assemble_BudgetFitsAll_IncludesHistoryChronologicalOldestToNewest()
        {
            string systemPrompt = "SYS";
            string currentUser = "CURRENT_USER";

            // historyNewestFirst: turn1 is newest, turn2 is oldest
            var turn1 = new ConversationTurn
            {
                UserText = "U1",
                FinalText = "A1",
                ToolCallLines = new List<string> { "tool1() -> ok" }
            };
            var turn2 = new ConversationTurn
            {
                UserText = "U2",
                FinalText = "A2",
                ToolCallLines = new List<string> { "tool2() -> ok" }
            };

            var history = new List<ConversationTurn> { turn1, turn2 };
            var result = ContextAssembler.Assemble(systemPrompt, currentUser, history, 10000);

            Assert.True(result.Ok);
            // System, U2 (oldest), A2, U1 (newest), A1, CurrentUser
            Assert.Equal(6, result.Messages.Count);

            Assert.Equal("system", result.Messages[0]["role"]?.ToString());
            Assert.Equal("SYS", result.Messages[0]["content"]?.ToString());

            Assert.Equal("user", result.Messages[1]["role"]?.ToString());
            Assert.Equal("U2", result.Messages[1]["content"]?.ToString());

            Assert.Equal("assistant", result.Messages[2]["role"]?.ToString());
            Assert.Contains("tool2() -> ok", result.Messages[2]["content"]?.ToString());
            Assert.Contains("A2", result.Messages[2]["content"]?.ToString());

            Assert.Equal("user", result.Messages[3]["role"]?.ToString());
            Assert.Equal("U1", result.Messages[3]["content"]?.ToString());

            Assert.Equal("assistant", result.Messages[4]["role"]?.ToString());
            Assert.Contains("tool1() -> ok", result.Messages[4]["content"]?.ToString());
            Assert.Contains("A1", result.Messages[4]["content"]?.ToString());

            Assert.Equal("user", result.Messages[5]["role"]?.ToString());
            Assert.Equal("CURRENT_USER", result.Messages[5]["content"]?.ToString());
        }

        [Fact]
        public void Assemble_Overflow_DropsOldestTurns()
        {
            string systemPrompt = "SYS"; // 3 chars
            string currentUser = "CURR"; // 4 chars
            // Base = 7 chars

            var tNewest = new ConversationTurn { UserText = "U_NEW", FinalText = "A_NEW" }; // 5 + 5 = 10 chars
            var tMiddle = new ConversationTurn { UserText = "U_MID", FinalText = "A_MID" }; // 5 + 5 = 10 chars
            var tOldest = new ConversationTurn { UserText = "U_OLD", FinalText = "A_OLD" }; // 5 + 5 = 10 chars

            // Limit = 7 (base) + 20 = 27 chars -> exactly fits tNewest and tMiddle, tOldest must be dropped
            var history = new List<ConversationTurn> { tNewest, tMiddle, tOldest };
            var result = ContextAssembler.Assemble(systemPrompt, currentUser, history, 27);

            Assert.True(result.Ok);
            Assert.Null(result.Error);

            // Messages: system, U_MID, A_MID, U_NEW, A_NEW, CURR
            Assert.Equal(6, result.Messages.Count);

            var contents = result.Messages.Select(m => m["content"]?.ToString()).ToList();
            Assert.Contains("U_MID", contents);
            Assert.Contains("A_MID", contents);
            Assert.Contains("U_NEW", contents);
            Assert.Contains("A_NEW", contents);
            Assert.DoesNotContain("U_OLD", contents);
            Assert.DoesNotContain("A_OLD", contents);
        }

        [Fact]
        public void Assemble_Cascade_ShortensToolLinesTo120WhenZeroTurnsFit()
        {
            string systemPrompt = "SYS"; // 3
            string currentUser = "CURR"; // 4
            // Base = 7

            string longToolLine = new string('x', 200); // 200 chars
            var heavyTurn = new ConversationTurn
            {
                UserText = "U", // 1
                FinalText = "A", // 1
                ToolCallLines = new List<string> { longToolLine }
            };

            // Full turn chars = 1 (user) + 200 (tool) + 1 (newline) + 1 (final) = 203 chars
            // Shortened tool line: 120 chars -> 1 + 120 + 1 + 1 = 123 chars
            // Budget for history = 130 chars
            // Limit = 7 (base) + 130 = 137 chars
            var history = new List<ConversationTurn> { heavyTurn };
            var result = ContextAssembler.Assemble(systemPrompt, currentUser, history, 137);

            Assert.True(result.Ok);
            // Must have included the turn with shortened tool line
            Assert.Equal(4, result.Messages.Count);

            string assistantContent = result.Messages[2]["content"]?.ToString();
            Assert.NotNull(assistantContent);
            Assert.Contains("...", assistantContent);

            string shortenedLine = assistantContent.Split('\n')[0];
            Assert.Equal(120, shortenedLine.Length);
            Assert.EndsWith("...", shortenedLine);
        }

        [Fact]
        public void Assemble_UserMessageAloneExceedsLimit_FailsWithMessageTooLong()
        {
            string systemPrompt = "SYS";
            string longUserMessage = new string('a', 500);

            var result = ContextAssembler.Assemble(systemPrompt, longUserMessage, new List<ConversationTurn>(), 200);

            Assert.False(result.Ok);
            Assert.Equal(ConversationErrors.MessageTooLong, result.Error);
            Assert.Empty(result.Messages);
        }

        [Fact]
        public void Assemble_SystemPlusUserExceedsLimit_FailsWithMessageTooLong()
        {
            string systemPrompt = new string('s', 150);
            string userMessage = new string('u', 100);

            var result = ContextAssembler.Assemble(systemPrompt, userMessage, new List<ConversationTurn>(), 200);

            Assert.False(result.Ok);
            Assert.Equal(ConversationErrors.MessageTooLong, result.Error);
            Assert.Empty(result.Messages);
        }

        [Fact]
        public void Assemble_UsedCharsMatchesContentSumAndNeverExceedsLimit()
        {
            string systemPrompt = "System Prompt";
            string currentUser = "Current User Message";

            var history = new List<ConversationTurn>
            {
                new ConversationTurn { UserText = "User 1", FinalText = "Reply 1", ToolCallLines = new List<string> { "tool(a=1) -> ok" } },
                new ConversationTurn { UserText = "User 2", FinalText = "Reply 2", ToolCallLines = new List<string> { "tool(b=2) -> ok" } }
            };

            int limit = 150;
            var result = ContextAssembler.Assemble(systemPrompt, currentUser, history, limit);

            Assert.True(result.Ok);
            Assert.True(result.UsedChars <= limit);

            int calculated = result.Messages.Sum(m => m["content"]?.ToString().Length ?? 0);
            Assert.Equal(calculated, result.UsedChars);
        }

        [Fact]
        public void ExtractTurns_ConvertsChatEntriesCorrectly()
        {
            var entries = new List<ChatEntry>
            {
                new ChatEntry { Role = "user", Content = "User Turn 1" },
                new ChatEntry { Role = "tool", Tool = "scan_area", Content = "raw tool result" },
                new ChatEntry { Role = "assistant", Content = "Assistant Turn 1", ToolCalls = new List<string> { "scan_area() -> ok" } },
                new ChatEntry { Role = "user", Content = "User Turn 2" },
                new ChatEntry { Role = "assistant", Content = "Assistant Turn 2" }
            };

            var turns = ContextAssembler.ExtractTurns(entries);

            Assert.Equal(2, turns.Count);

            Assert.Equal("User Turn 1", turns[0].UserText);
            Assert.Equal("Assistant Turn 1", turns[0].FinalText);
            Assert.Single(turns[0].ToolCallLines);
            Assert.Equal("scan_area() -> ok", turns[0].ToolCallLines[0]);

            Assert.Equal("User Turn 2", turns[1].UserText);
            Assert.Equal("Assistant Turn 2", turns[1].FinalText);
            Assert.Empty(turns[1].ToolCallLines);
        }

        [Fact]
        public void ExtractTurns_EmptyOrNull_ReturnsEmptyList()
        {
            Assert.Empty(ContextAssembler.ExtractTurns(null));
            Assert.Empty(ContextAssembler.ExtractTurns(new List<ChatEntry>()));
        }
    }
}
