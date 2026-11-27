using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using RimAssistant.Agent;
using RimAssistant.Core;
using Xunit;

namespace RimAssistant.Tests
{
    public class SafeTruncateTests
    {
        private const string EmojiGrin = "\uD83D\uDE00"; // U+1F600 😀 (high: 0xD83D, low: 0xDE00)
        private const string EmojiSmile = "\uD83D\uDE01"; // U+1F601 😁
        private const string EmojiJoy = "\uD83D\uDE02"; // U+1F602 😂

        [Fact]
        public void Cut_NullOrEmptyOrNegative_ReturnsEmpty()
        {
            Assert.Equal(string.Empty, SafeTruncate.Cut(null, 10));
            Assert.Equal(string.Empty, SafeTruncate.Cut(string.Empty, 10));
            Assert.Equal(string.Empty, SafeTruncate.Cut("hello", 0));
            Assert.Equal(string.Empty, SafeTruncate.Cut("hello", -3));
        }

        [Fact]
        public void Cut_LengthUnderOrEqualMaxChars_ReturnsOriginal()
        {
            Assert.Equal("abc", SafeTruncate.Cut("abc", 5));
            Assert.Equal("abc", SafeTruncate.Cut("abc", 3));
            Assert.Equal(EmojiGrin, SafeTruncate.Cut(EmojiGrin, 2));
        }

        [Fact]
        public void Cut_BoundaryFallsInMiddleOfSurrogatePair_ShiftsBackByOne_NeverLeavesDanglingSurrogate()
        {
            // "A" (1) + EmojiGrin (2) + "B" (1) -> length 4
            string text = "A" + EmojiGrin + "B";

            // maxChars = 2 falls right between high surrogate (index 1) and low surrogate (index 2)
            string cut2 = SafeTruncate.Cut(text, 2);

            // Must shift back by 1 character, returning only "A"
            Assert.Equal("A", cut2);
            Assert.Equal(1, cut2.Length);
            Assert.False(cut2.Length > 0 && char.IsHighSurrogate(cut2[cut2.Length - 1]));
            Assert.DoesNotContain("\uFFFD", Encoding.UTF8.GetString(Encoding.UTF8.GetBytes(cut2)));

            // maxChars = 3 includes the full emoji
            string cut3 = SafeTruncate.Cut(text, 3);
            Assert.Equal("A" + EmojiGrin, cut3);
            Assert.Equal(3, cut3.Length);
            Assert.False(cut3.Length > 0 && char.IsHighSurrogate(cut3[cut3.Length - 1]));
            Assert.DoesNotContain("\uFFFD", Encoding.UTF8.GetString(Encoding.UTF8.GetBytes(cut3)));

            // Emoji alone with maxChars = 1
            string cutEmoji1 = SafeTruncate.Cut(EmojiGrin, 1);
            Assert.Equal(string.Empty, cutEmoji1);
        }

        [Fact]
        public void Cut_SequenceOfEmojisInARow_NeverSplitsAnyPair()
        {
            // 3 emojis, length = 6 code units
            string sequence = EmojiGrin + EmojiSmile + EmojiJoy;

            // Test all cutoff lengths 1..6
            for (int len = 1; len <= sequence.Length; len++)
            {
                string result = SafeTruncate.Cut(sequence, len);

                Assert.True(result.Length <= len);
                if (result.Length > 0)
                {
                    // Must never end with high surrogate
                    Assert.False(char.IsHighSurrogate(result[result.Length - 1]),
                        $"Cut at {len} ended with dangling high surrogate");
                    // UTF-8 round-trip must not produce U+FFFD
                    Assert.DoesNotContain("\uFFFD", Encoding.UTF8.GetString(Encoding.UTF8.GetBytes(result)));
                }
            }

            Assert.Equal(string.Empty, SafeTruncate.Cut(sequence, 1));
            Assert.Equal(EmojiGrin, SafeTruncate.Cut(sequence, 2));
            Assert.Equal(EmojiGrin, SafeTruncate.Cut(sequence, 3));
            Assert.Equal(EmojiGrin + EmojiSmile, SafeTruncate.Cut(sequence, 4));
            Assert.Equal(EmojiGrin + EmojiSmile, SafeTruncate.Cut(sequence, 5));
            Assert.Equal(sequence, SafeTruncate.Cut(sequence, 6));
        }

        [Fact]
        public void Cut_CjkCharacters_TruncatesSafely()
        {
            string cjk = "中文字符测试RimAssistant";
            string cut4 = SafeTruncate.Cut(cjk, 4);
            Assert.Equal("中文字符", cut4);
            Assert.Equal(4, cut4.Length);
        }

        [Fact]
        public void TruncateWithSuffix_PreservesSuffixAndNeverExceedsMaxChars()
        {
            string text = "AlphaBetaGamma";
            string res = SafeTruncate.TruncateWithSuffix(text, 8, "...");
            Assert.Equal("Alpha...", res);
            Assert.Equal(8, res.Length);
            Assert.EndsWith("...", res);
        }

        [Fact]
        public void TruncateWithSuffix_MaxCharsLessThanSuffixLength_FallsBackToCut()
        {
            string text = "ABCDE";
            string res = SafeTruncate.TruncateWithSuffix(text, 2, "...");
            Assert.Equal("AB", res);
            Assert.Equal(2, res.Length);
        }

        [Fact]
        public void TruncateWithSuffix_EmojiAtBoundary_NeverBreaksSurrogate()
        {
            // 5 ASCII chars + Emoji (2 chars) + 5 ASCII chars = 12 chars
            string text = "Hello" + EmojiGrin + "World";

            // Suffix length = 3 ("...")
            // maxChars = 9 -> maxBody = 6 (Hello + high surrogate of emoji) -> body cuts to "Hello" (len 5)
            string res9 = SafeTruncate.TruncateWithSuffix(text, 9, "...");
            Assert.Equal("Hello...", res9);
            Assert.Equal(8, res9.Length);
            Assert.True(res9.Length <= 9);
            Assert.DoesNotContain("\uFFFD", Encoding.UTF8.GetString(Encoding.UTF8.GetBytes(res9)));

            // maxChars = 10 -> maxBody = 7 (Hello + full Emoji) -> body is "Hello😀" (len 7)
            string res10 = SafeTruncate.TruncateWithSuffix(text, 10, "...");
            Assert.Equal("Hello" + EmojiGrin + "...", res10);
            Assert.Equal(10, res10.Length);
            Assert.True(res10.Length <= 10);
            Assert.DoesNotContain("\uFFFD", Encoding.UTF8.GetString(Encoding.UTF8.GetBytes(res10)));
        }

        [Fact]
        public void ToolLineFormatter_ExceedingLengthWithEmoji_DoesNotBreakSurrogateAndWithinLimit()
        {
            string name = "test_tool";
            // Create args such that cutoff at MaxLineLength (160) lands right on an emoji
            int paddingLen = ToolLineFormatter.MaxLineLength - 20;
            string padding = new string('x', paddingLen);
            string args = "{\"p\": \"" + padding + "\"}";
            string result = "{\"ok\": true, \"data\": {\"text\": \"" + EmojiGrin + " extra data\"}}";

            string line = ToolLineFormatter.FormatToolLine(name, args, result);

            Assert.True(line.Length <= ToolLineFormatter.MaxLineLength);
            Assert.EndsWith("...", line);
            Assert.False(char.IsHighSurrogate(line[line.Length - 1]));
            Assert.DoesNotContain("\uFFFD", Encoding.UTF8.GetString(Encoding.UTF8.GetBytes(line)));
        }

        [Fact]
        public void ContextAssembler_ToolLineWithEmojiAtCutoff_DoesNotBreakSurrogate()
        {
            var turn = new ConversationTurn
            {
                UserText = "Status?",
                FinalText = "All good",
                ToolCallLines = new List<string>
                {
                    // 116 ASCII chars + Emoji (2 chars) + trailing chars
                    new string('a', 116) + EmojiGrin + "bbbbbbbbbbbb"
                }
            };

            var history = new List<ConversationTurn> { turn };
            var assembled = ContextAssembler.Assemble(
                systemPrompt: "System",
                currentUser: "ping",
                historyNewestFirst: history,
                limitChars: 50000,
                toolSchemaChars: 1000
            );

            Assert.True(assembled.Ok);
            var assistantMsg = assembled.Messages.Find(m => (string)m["role"] == "assistant");
            Assert.NotNull(assistantMsg);

            string content = (string)assistantMsg["content"];
            // UTF-8 check: no Unicode replacement character anywhere
            Assert.DoesNotContain("\uFFFD", Encoding.UTF8.GetString(Encoding.UTF8.GetBytes(content)));
        }

        [Fact]
        public void ConversationStore_GenerateTitle_WithEmojiAt40thChar_NeverSplitsPair()
        {
            // 39 ASCII characters + EmojiGrin (2 chars at indices 39 and 40) + more text
            string text = new string('x', 39) + EmojiGrin + " extra long text that continues";

            string title = ConversationStore.GenerateTitle(text);

            Assert.EndsWith("...", title);
            Assert.True(title.Length <= 43); // 40 max body + 3 for "..."
            Assert.False(char.IsHighSurrogate(title[title.Length - 4])); // character right before "..."
            Assert.DoesNotContain("\uFFFD", Encoding.UTF8.GetString(Encoding.UTF8.GetBytes(title)));
        }

        [Fact]
        public void SourceGate_NoManualSubstringMinusThreeInTargetFiles()
        {
            var filesToCheck = new[]
            {
                ReadSource("Core", "ToolLineFormatter.cs"),
                ReadSource("Agent", "ContextAssembler.cs"),
                ReadSource("Core", "ConversationStore.cs")
            };

            foreach (var content in filesToCheck)
            {
                Assert.DoesNotContain("- 3) + \"...\"", content);
                Assert.False(Regex.IsMatch(content, @"Substring\s*\([^)]*-\s*3\s*\)\s*\+\s*""\.\.\."""),
                    "File contains manual Substring(... - 3) + \"...\"");
            }
        }

        private static string ReadSource(params string[] parts)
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

            Assert.True(File.Exists(path), "source file must exist at " + path);
            return File.ReadAllText(path);
        }
    }
}
