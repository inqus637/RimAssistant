using System;
using System.Collections.Generic;
using System.IO;
using RimAssistant.Agent;
using Xunit;

namespace RimAssistant.Tests
{
    public class PromptPatchTests
    {
        private static readonly string SourceDir = FindSourceDir();

        private static string FindSourceDir()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                var candidate = Path.Combine(dir.FullName, "Source");
                if (Directory.Exists(candidate) && File.Exists(Path.Combine(candidate, "RimAssistant_Mod.cs")))
                {
                    return candidate;
                }
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException("Could not locate Source directory from " + AppContext.BaseDirectory);
        }

        [Fact]
        public void ParseChanges_CleanJsonArray_TwoChangesWithSequentialIndicesAndReasons()
        {
            string json = @"[
                {""section"": ""farming"", ""old"": ""grow potatoes"", ""new"": ""grow rice"", ""reason"": ""faster harvest""},
                {""old"": ""build wood walls"", ""new"": ""build stone walls"", ""reason"": ""fire safety""}
            ]";

            var (changes, parseError) = PromptPatch.ParseChanges(json);

            Assert.Null(parseError);
            Assert.Equal(2, changes.Count);

            Assert.Equal(0, changes[0].Index);
            Assert.Equal("grow potatoes", changes[0].Old);
            Assert.Equal("grow rice", changes[0].New);
            Assert.Equal("faster harvest", changes[0].Reason);

            Assert.Equal(1, changes[1].Index);
            Assert.Equal("build wood walls", changes[1].Old);
            Assert.Equal("build stone walls", changes[1].New);
            Assert.Equal("fire safety", changes[1].Reason);
        }

        [Fact]
        public void ParseChanges_MarkdownFencedJson_ParsedSuccessfully()
        {
            string json = "```json\n[\n  {\"old\": \"rule A\", \"new\": \"rule B\", \"reason\": \"clarity\"}\n]\n```";

            var (changes, parseError) = PromptPatch.ParseChanges(json);

            Assert.Null(parseError);
            Assert.Single(changes);
            Assert.Equal(0, changes[0].Index);
            Assert.Equal("rule A", changes[0].Old);
            Assert.Equal("rule B", changes[0].New);
            Assert.Equal("clarity", changes[0].Reason);
        }

        [Fact]
        public void ParseChanges_LeadingChatterBeforeArray_Recovered()
        {
            string json = "Here are my suggested changes to the prompt:\n\n[{\"old\": \"rule X\", \"new\": \"rule Y\"}]\nHope this helps!";

            var (changes, parseError) = PromptPatch.ParseChanges(json);

            Assert.Null(parseError);
            Assert.Single(changes);
            Assert.Equal(0, changes[0].Index);
            Assert.Equal("rule X", changes[0].Old);
            Assert.Equal("rule Y", changes[0].New);
            Assert.Equal(string.Empty, changes[0].Reason);
        }

        [Fact]
        public void ParseChanges_GarbageNotJson_ReturnsEmptyAndParseErrorStartingWithParseError()
        {
            string raw = "This is definitely not JSON at all!";

            var (changes, parseError) = PromptPatch.ParseChanges(raw);

            Assert.Empty(changes);
            Assert.NotNull(parseError);
            Assert.StartsWith("parse_error", parseError, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void ParseChanges_EmptyArray_ReturnsEmptyAndNullParseError()
        {
            string raw = "[]";

            var (changes, parseError) = PromptPatch.ParseChanges(raw);

            Assert.Empty(changes);
            Assert.Null(parseError);
        }

        [Fact]
        public void ParseChanges_SevenElements_OnlyFiveKept()
        {
            string json = @"[
                {""old"": ""1"", ""new"": ""a""},
                {""old"": ""2"", ""new"": ""b""},
                {""old"": ""3"", ""new"": ""c""},
                {""old"": ""4"", ""new"": ""d""},
                {""old"": ""5"", ""new"": ""e""},
                {""old"": ""6"", ""new"": ""f""},
                {""old"": ""7"", ""new"": ""g""}
            ]";

            var (changes, parseError) = PromptPatch.ParseChanges(json);

            Assert.Null(parseError);
            Assert.Equal(PromptPatch.MaxChanges, changes.Count);
            Assert.Equal(5, changes.Count);
            for (int i = 0; i < 5; i++)
            {
                Assert.Equal(i, changes[i].Index);
                Assert.Equal((i + 1).ToString(), changes[i].Old);
            }
        }

        [Fact]
        public void ParseChanges_MissingNew_SkippedSilently()
        {
            string json = @"[
                {""old"": ""1"", ""reason"": ""missing new""},
                {""old"": ""2"", ""new"": ""b"", ""reason"": ""valid""},
                {""new"": ""c"", ""reason"": ""missing old""}
            ]";

            var (changes, parseError) = PromptPatch.ParseChanges(json);

            Assert.Null(parseError);
            Assert.Single(changes);
            Assert.Equal(0, changes[0].Index);
            Assert.Equal("2", changes[0].Old);
            Assert.Equal("b", changes[0].New);
            Assert.Equal("valid", changes[0].Reason);
        }

        [Fact]
        public void BuildMessages_ContainsTwoMessagesWithRolesAndSubstrings()
        {
            string prompt = "Original prompt text with instructions.";
            string hint = "be more concise";

            var messages = PromptPatch.BuildMessages(prompt, hint);

            Assert.NotNull(messages);
            Assert.Equal(2, messages.Count);

            Assert.Equal("system", messages[0]["role"]?.ToString());
            Assert.Equal("user", messages[1]["role"]?.ToString());

            string systemContent = messages[0]["content"]?.ToString();
            Assert.NotNull(systemContent);
            Assert.Contains("dry_run", systemContent);
            Assert.Contains("kill", systemContent);
            Assert.Contains("load", systemContent);
            Assert.Contains("quit", systemContent);
            Assert.Contains("console", systemContent);
            Assert.Contains("5", systemContent);

            string userContent = messages[1]["content"]?.ToString();
            Assert.NotNull(userContent);
            Assert.Contains(prompt, userContent);
            Assert.Contains(hint, userContent);
        }

        [Fact]
        public void BuildInstruction_ContainsMandatorySecurityKeywordsAndLimit()
        {
            string instruction = PromptPatch.BuildInstruction();

            Assert.Contains("dry_run", instruction);
            Assert.Contains("kill", instruction);
            Assert.Contains("load", instruction);
            Assert.Contains("quit", instruction);
            Assert.Contains("console", instruction);
            Assert.True(instruction.Contains("no more than 5") || instruction.Contains("No more than 5"));
        }

        [Fact]
        public void ApplyChanges_ExactSingleReplacement()
        {
            string original = "The quick brown fox jumps over the lazy dog.";
            var changes = new List<PromptChange>
            {
                new PromptChange { Index = 0, Old = "brown fox", New = "red cat", Reason = "swap animal" }
            };

            var (newText, skipped) = PromptPatch.ApplyChanges(original, changes);

            Assert.Empty(skipped);
            Assert.Equal("The quick red cat jumps over the lazy dog.", newText);
        }

        [Fact]
        public void ApplyChanges_OldNotFound_SkippedEntryAndTextUnchanged()
        {
            string original = "Hello world";
            var changes = new List<PromptChange>
            {
                new PromptChange { Index = 0, Old = "goodbye", New = "hi", Reason = "test" }
            };

            var (newText, skipped) = PromptPatch.ApplyChanges(original, changes);

            Assert.Equal(original, newText);
            Assert.Single(skipped);
            Assert.Contains("old not found: goodbye", skipped[0]);
        }

        [Fact]
        public void ApplyChanges_MultipleOccurrencesOfOld_OnlyFirstReplaced()
        {
            string original = "apple orange apple banana";
            var changes = new List<PromptChange>
            {
                new PromptChange { Index = 0, Old = "apple", New = "pear", Reason = "fruit change" }
            };

            var (newText, skipped) = PromptPatch.ApplyChanges(original, changes);

            Assert.Empty(skipped);
            Assert.Equal("pear orange apple banana", newText);
            Assert.Contains("apple banana", newText);
        }

        [Fact]
        public void AgentHttpServer_ProposeHandlerPassesNullTools()
        {
            string serverPath = Path.Combine(SourceDir, "Core", "AgentHttpServer.cs");
            Assert.True(File.Exists(serverPath), "AgentHttpServer.cs must exist at " + serverPath);

            string content = File.ReadAllText(serverPath);
            Assert.Contains("/api/v1/dev/prompt/propose", content);

            int start = content.IndexOf("private async Task HandleDevPromptProposeAsync", StringComparison.Ordinal);
            Assert.True(start >= 0, "HandleDevPromptProposeAsync not found");
            int end = content.IndexOf("HandleDevSaveUserNoteAsync", start, StringComparison.Ordinal);
            if (end < 0) end = content.Length;
            string handlerSlice = content.Substring(start, end - start);

            Assert.Contains("CompleteAsync(messages, null", handlerSlice);
        }
    }
}
