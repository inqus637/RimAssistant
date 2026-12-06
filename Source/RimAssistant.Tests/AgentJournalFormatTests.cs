using System;
using RimAssistant.Core;
using Xunit;

namespace RimAssistant.Tests
{
    /// <summary>
    /// Line-format contract of the optional agent journal (EnableLogging): local timestamp with
    /// millis, bracketed level, single-line bounded bodies. Pure formatter — no Verse references.
    /// </summary>
    public class AgentJournalFormatTests
    {
        [Fact]
        public void Format_UsesLocalTimestampWithMillisAndBracketedLevel()
        {
            var ts = new DateTime(2026, 12, 6, 2, 44, 56, 123);

            string line = JournalLineFormatter.Format(ts, "info", "hello");

            Assert.Equal("2026-12-06 02:44:56.123 [INFO] hello", line);
        }

        [Fact]
        public void Format_NormalizesLevelToUpperInvariant()
        {
            var ts = new DateTime(2026, 12, 6, 0, 0, 0, 0);

            Assert.StartsWith("2026-12-06 00:00:00.000 [WARN]", JournalLineFormatter.Format(ts, " warn ", "x"));
            Assert.Contains("[ERROR]", JournalLineFormatter.Format(ts, "Error", "x"));
        }

        [Fact]
        public void Format_BlankLevel_DefaultsToInfo_BlankMessage_IsEmpty()
        {
            var ts = new DateTime(2026, 12, 6, 0, 0, 0, 0);

            Assert.Equal("2026-12-06 00:00:00.000 [INFO] ", JournalLineFormatter.Format(ts, null, null));
            Assert.Equal("2026-12-06 00:00:00.000 [INFO] ", JournalLineFormatter.Format(ts, "  ", string.Empty));
        }

        [Fact]
        public void NormalizeLevel_BlankInput_IsInfo()
        {
            Assert.Equal("INFO", JournalLineFormatter.NormalizeLevel(null));
            Assert.Equal("INFO", JournalLineFormatter.NormalizeLevel("   "));
            Assert.Equal("DEBUG", JournalLineFormatter.NormalizeLevel("debug"));
        }

        [Fact]
        public void CollapseToSingleLine_ReplacesNewlinesAndTabs()
        {
            string collapsed = JournalLineFormatter.CollapseToSingleLine("a\r\nb\nc\td", 100);

            Assert.Equal("a b c d", collapsed);
            Assert.DoesNotContain("\n", collapsed);
            Assert.DoesNotContain("\r", collapsed);
            Assert.DoesNotContain("\t", collapsed);
        }

        [Fact]
        public void CollapseToSingleLine_ShortText_IsUnchanged()
        {
            Assert.Equal("short text", JournalLineFormatter.CollapseToSingleLine("short text", 100));
            Assert.Equal(string.Empty, JournalLineFormatter.CollapseToSingleLine(null, 100));
            Assert.Equal(string.Empty, JournalLineFormatter.CollapseToSingleLine("x", 0));
        }

        [Fact]
        public void CollapseToSingleLine_TruncatesWithSuffix_WithinBudget()
        {
            string longText = new string('x', 5000);

            string truncated = JournalLineFormatter.CollapseToSingleLine(longText, 100);

            Assert.True(truncated.Length <= 100, "truncated length " + truncated.Length + " exceeds budget");
            Assert.EndsWith("...", truncated);
        }

        [Fact]
        public void CollapseToSingleLine_NeverSplitsSurrogatePairs()
        {
            // 1000 ASCII chars + emoji (surrogate pair) + tail; the cut lands inside the pair.
            string text = new string('a', 1000) + "\U0001F600" + "tail";

            string truncated = JournalLineFormatter.CollapseToSingleLine(text, 1004);

            // Budget 1004 -> body 1001 -> cut would split the pair -> shifts back to 1000 a's.
            Assert.Equal(new string('a', 1000) + "...", truncated);
            char last = truncated[truncated.Length - 1];
            Assert.False(char.IsHighSurrogate(last), "dangling high surrogate at the cut");
        }

        [Fact]
        public void FormatToolCall_OkEntry_MatchesExampleShape()
        {
            string line = JournalLineFormatter.FormatToolCall("get_pawns", "{}", "ok", null, 412, 35);

            Assert.Equal("tool get_pawns({}) -> ok, 412 chars, 35 ms", line);
        }

        [Fact]
        public void FormatToolCall_ErrorEntry_AppendsBoundedDetail()
        {
            string line = JournalLineFormatter.FormatToolCall("get_pawns", "{\"x\":1}", "error", "boom", 30, 5);

            Assert.Equal("tool get_pawns({\"x\":1}) -> error, 30 chars, 5 ms | boom", line);
        }

        [Fact]
        public void FormatToolCall_CollapsesAndBoundsLongArgs()
        {
            string args = "{\"k\":\"" + new string('v', 5000) + "\"}";

            string line = JournalLineFormatter.FormatToolCall("tool", args, "ok", null, 10, 1);

            // args field is capped: the whole line stays far below the raw payload size
            Assert.True(line.Length < 1400, "line length " + line.Length + " not bounded");
            Assert.Contains("tool tool(", line);
            Assert.Contains("-> ok, 10 chars, 1 ms", line);
        }

        [Fact]
        public void FormatLlmRequest_CarriesModelAndCounts()
        {
            string line = JournalLineFormatter.FormatLlmRequest("qwen3.8-flash-next", 12, 34567, 25, 8901);

            Assert.Equal(
                "llm request: model=qwen3.8-flash-next, messages=12 (34567 chars), tools=25 (schemas 8901 chars)",
                line);
        }

        [Fact]
        public void FormatLlmResponse_CarriesFinishReasonSizesAndBoundedPreview()
        {
            string content = new string('r', 5000);

            string line = JournalLineFormatter.FormatLlmResponse("stop", content, 2);

            Assert.StartsWith("llm response: finish_reason=stop, content=5000 chars, tool_calls=2, preview: ", line);
            string preview = line.Substring(line.IndexOf("preview: ", StringComparison.Ordinal) + "preview: ".Length);
            Assert.True(preview.Length <= JournalLineFormatter.DefaultMaxPreviewChars + 3,
                "preview too long: " + preview.Length);
        }

        [Fact]
        public void FormatLlmResponse_BlankFinishReason_IsQuestionMark()
        {
            string line = JournalLineFormatter.FormatLlmResponse(null, "hi", 0);

            Assert.Contains("finish_reason=?", line);
            Assert.Contains("content=2 chars", line);
        }

        [Fact]
        public void FormatLlmFailure_CollapsesAndBoundsErrorPayload()
        {
            string error = "line1\nline2\t" + new string('e', 9000);

            string line = JournalLineFormatter.FormatLlmFailure(error);

            Assert.StartsWith("llm failure: ", line);
            Assert.DoesNotContain("\n", line);
            Assert.True(line.Length <= JournalLineFormatter.DefaultMaxErrorChars + "llm failure: ".Length + 3);
        }

        [Fact]
        public void SanitizeEntry_CollapsesNewlinesAndBoundsLongText()
        {
            // Raw facade messages (provider errors, ex.Message) may be multiline and unbounded;
            // Write must hand the sink exactly one bounded line.
            string sanitized = JournalLineFormatter.SanitizeEntry("line1\nline2\ttail" + new string('x', 5000));

            Assert.DoesNotContain("\n", sanitized);
            Assert.DoesNotContain("\r", sanitized);
            Assert.DoesNotContain("\t", sanitized);
            Assert.True(sanitized.Length <= JournalLineFormatter.DefaultMaxEntryChars,
                "sanitized length " + sanitized.Length + " exceeds the entry ceiling");
            Assert.EndsWith("...", sanitized);
        }

        [Fact]
        public void SanitizeEntry_NullMessage_IsEmpty()
        {
            Assert.Equal(string.Empty, JournalLineFormatter.SanitizeEntry(null));
        }

        [Fact]
        public void SanitizeEntry_IsIdempotent_ForBoundedBuilderOutput()
        {
            // Builder lines are already single-line and bounded; the Write-level entry ceiling
            // must not re-truncate them (no limit interference between the two bounds).
            string failureLine = JournalLineFormatter.FormatLlmFailure(new string('e', 9000));
            Assert.True(failureLine.Length <= JournalLineFormatter.DefaultMaxEntryChars);
            Assert.Equal(failureLine, JournalLineFormatter.SanitizeEntry(failureLine));

            string toolLine = JournalLineFormatter.FormatToolCall(
                "tool", "{\"k\":\"" + new string('v', 5000) + "\"}", "error", new string('d', 5000), 10, 1);
            Assert.True(toolLine.Length <= JournalLineFormatter.DefaultMaxEntryChars);
            Assert.Equal(toolLine, JournalLineFormatter.SanitizeEntry(toolLine));
        }
    }
}
