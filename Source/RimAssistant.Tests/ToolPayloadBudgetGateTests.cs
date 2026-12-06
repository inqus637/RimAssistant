using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace RimAssistant.Tests
{
    /// <summary>
    /// Reads the payload-budget constants that the big read-only tools declare in their source,
    /// so both the gates and the size estimates below work against the real production numbers.
    /// </summary>
    internal static class ToolPayloadConstants
    {
        private static readonly Regex ConstDeclaration = new Regex(
            @"const int\s+(?<name>\w+)\s*=\s*(?<value>[^;]+);",
            RegexOptions.Compiled);

        private static string FindRepoDir()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (Directory.Exists(Path.Combine(dir.FullName, "Source")) &&
                    Directory.Exists(Path.Combine(dir.FullName, "Templates")))
                {
                    return dir.FullName;
                }
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException("Repo directory not found from " + AppContext.BaseDirectory);
        }

        public static string ToolSource(string fileName)
        {
            string path = Path.Combine(FindRepoDir(), "Source", "Tools", fileName);
            Assert.True(File.Exists(path), $"Tool file must exist: {path}");
            return File.ReadAllText(path);
        }

        public static string AgentSource(string fileName)
        {
            string path = Path.Combine(FindRepoDir(), "Source", "Agent", fileName);
            Assert.True(File.Exists(path), $"Agent file must exist: {path}");
            return File.ReadAllText(path);
        }

        public static string TestProjectFile()
        {
            string path = Path.Combine(FindRepoDir(), "Source", "RimAssistant.Tests", "RimAssistant.Tests.csproj");
            Assert.True(File.Exists(path), $"Test project file must exist: {path}");
            return File.ReadAllText(path);
        }

        /// <summary>
        /// All "const int NAME = VALUE;" declarations of a file, with arithmetic RHS resolved
        /// (the zone tool derives its last list share from the total budget).
        /// </summary>
        public static Dictionary<string, int> ReadIntConstants(string source)
        {
            var raw = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (Match match in ConstDeclaration.Matches(source))
            {
                raw[match.Groups["name"].Value] = match.Groups["value"].Value.Trim();
            }

            var values = new Dictionary<string, int>(StringComparer.Ordinal);
            int guard = 0;
            while (raw.Count > 0 && guard++ < 16)
            {
                bool progress = false;
                foreach (var pair in raw.ToList())
                {
                    if (TryEvaluate(pair.Value, values, out int value))
                    {
                        values[pair.Key] = value;
                        raw.Remove(pair.Key);
                        progress = true;
                    }
                }
                if (!progress)
                {
                    break;
                }
            }

            Assert.True(raw.Count == 0, "Unresolvable const int declaration(s): " + string.Join(", ", raw.Keys));
            return values;
        }

        /// <summary>
        /// Budget constants: every const whose name contains "Payload".
        /// </summary>
        public static Dictionary<string, int> ReadPayloadConstants(string source)
        {
            return ReadIntConstants(source)
                .Where(pair => pair.Key.IndexOf("Payload", StringComparison.Ordinal) >= 0)
                .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
        }

        public static int EffectiveArrayBudget(string source)
        {
            var consts = ReadIntConstants(source);
            Assert.True(consts.ContainsKey("MaxResponsePayloadChars"), "tool must declare MaxResponsePayloadChars");
            Assert.True(consts.ContainsKey("EnvelopeReserveChars"), "tool must declare EnvelopeReserveChars");
            return consts["MaxResponsePayloadChars"] - consts["EnvelopeReserveChars"];
        }

        private static bool TryEvaluate(string expression, Dictionary<string, int> known, out int value)
        {
            value = 0;
            string text = expression.Replace("\r", " ").Replace("\n", " ");
            var tokens = new List<string>();
            var current = string.Empty;
            foreach (char c in text)
            {
                if (char.IsWhiteSpace(c) || c == '+' || c == '-')
                {
                    if (current.Length > 0)
                    {
                        tokens.Add(current);
                        current = string.Empty;
                    }
                    if (c == '+' || c == '-')
                    {
                        tokens.Add(c.ToString());
                    }
                }
                else
                {
                    current += c;
                }
            }
            if (current.Length > 0)
            {
                tokens.Add(current);
            }

            if (tokens.Count == 0)
            {
                value = 0;
                return false;
            }

            int result = 0;
            int sign = 1;
            bool expectOperand = true;

            foreach (string token in tokens)
            {
                if (token == "+" || token == "-")
                {
                    if (expectOperand)
                    {
                        if (token == "-")
                        {
                            sign = -sign;
                        }
                        continue;
                    }
                    sign = token == "+" ? 1 : -1;
                    expectOperand = true;
                    continue;
                }

                if (!expectOperand)
                {
                    return false;
                }

                int operand;
                if (!int.TryParse(token, out operand))
                {
                    if (!known.TryGetValue(token, out operand))
                    {
                        return false;
                    }
                }

                result += sign * operand;
                sign = 1;
                expectOperand = false;
            }

            value = result;
            return !expectOperand;
        }
    }

    /// <summary>
    /// Source gates for the tool-side payload budget:
    /// - the three biggest read tools must route their arrays through ToolPayloadBudget;
    /// - each of them must own its budget constants, inside (smallest meaningful slice, 5200] so the
    ///   response body stays under ToolResultBudget.MaxToolResultChars = 6000 untouched;
    /// - the honest counters must be present;
    /// - ToolResultBudget.MaxToolResultChars stays 6000 (no silent "answer size fix");
    /// - the helper stays pure BCL and stays linked into this test project.
    /// </summary>
    public class ToolPayloadBudgetGateTests
    {
        private static readonly string[] BigReadTools =
        {
            "GetPawnsTool.cs",
            "GetZoneAnalysisTool.cs",
            "GetResearchStatusTool.cs",
            "GetRoomsTool.cs"
        };

        /// <summary>
        /// Largest single record seen live: one market record in get_world_markets = ~590 chars
        /// (8869 chars / 15 settlements). An effective array budget below that would return nothing
        /// at all for the biggest tool, which is not a meaningful answer.
        /// </summary>
        private const int LiveLargestSingleRecordChars = 590;

        /// <summary>
        /// Smallest meaningful inner list: one live sell entry is ~26 chars of JSON ("Steel x45 (~2.0 silver)")
        /// plus the surrounding key/counter text, so a share of 200 chars can still hold a real element.
        /// </summary>
        private const int SmallestMeaningfulListBudgetChars = 200;

        [Theory]
        [InlineData("GetPawnsTool.cs")]
        [InlineData("GetZoneAnalysisTool.cs")]
        [InlineData("GetResearchStatusTool.cs")]
        [InlineData("GetRoomsTool.cs")]
        public void BigReadTools_CallToolPayloadBudget_AndDeclareOwnBudget(string fileName)
        {
            string source = ToolPayloadConstants.ToolSource(fileName);
            Assert.True(source.Length > 500, $"Unexpectedly small source: {fileName}");

            Assert.Contains("using RimAssistant.Agent;", source, StringComparison.Ordinal);
            Assert.Contains("ToolPayloadBudget.SelectPrefix(", source, StringComparison.Ordinal);
            Assert.Contains("MaxResponsePayloadChars", source, StringComparison.Ordinal);
            Assert.Contains("EnvelopeReserveChars", source, StringComparison.Ordinal);

            var payloadConstants = ToolPayloadConstants.ReadPayloadConstants(source);
            Assert.NotEmpty(payloadConstants);
        }

        [Theory]
        [InlineData("GetPawnsTool.cs")]
        [InlineData("GetZoneAnalysisTool.cs")]
        [InlineData("GetResearchStatusTool.cs")]
        [InlineData("GetRoomsTool.cs")]
        public void BigReadTools_PayloadBudgetConstants_AreWithinCeilingAndFloor(string fileName)
        {
            string source = ToolPayloadConstants.ToolSource(fileName);
            var payloadConstants = ToolPayloadConstants.ReadPayloadConstants(source);

            foreach (var pair in payloadConstants)
            {
                Assert.True(
                    pair.Value > SmallestMeaningfulListBudgetChars,
                    $"{fileName}: budget constant {pair.Key} = {pair.Value} is not larger than the smallest meaningful list ({SmallestMeaningfulListBudgetChars} chars). Live sizes: pawn 159, market inner sell entry ~26, zone item ~110.");
                Assert.True(
                    pair.Value <= 5200,
                    $"{fileName}: budget constant {pair.Key} = {pair.Value} exceeds the 5200 ceiling; ToolResultBudget.MaxToolResultChars = 6000 must stay untouched and must not fire.");
            }

            int effective = ToolPayloadConstants.EffectiveArrayBudget(source);
            Assert.True(
                effective > LiveLargestSingleRecordChars,
                $"{fileName}: effective array budget {effective} must exceed the largest live single record ({LiveLargestSingleRecordChars} chars: one market record), otherwise the array is always empty.");
            Assert.True(effective <= 5200, $"{fileName}: effective array budget {effective} must stay within 5200.");

            var allConstants = ToolPayloadConstants.ReadIntConstants(source);
            Assert.True(allConstants["MaxResponsePayloadChars"] <= 5200, $"{fileName}: MaxResponsePayloadChars must stay <= 5200.");
        }

        [Fact]
        public void GetZoneAnalysisTool_ListShares_DoNotExceedEffectiveBudget()
        {
            string source = ToolPayloadConstants.ToolSource("GetZoneAnalysisTool.cs");
            var payloadConstants = ToolPayloadConstants.ReadPayloadConstants(source);

            int shareSum = payloadConstants
                .Where(pair => pair.Key != "MaxResponsePayloadChars")
                .Sum(pair => pair.Value);

            int effective = ToolPayloadConstants.EffectiveArrayBudget(source);
            Assert.True(
                shareSum <= effective,
                $"get_zone_analysis list shares sum to {shareSum}, effective budget is {effective}.");
        }

        [Fact]
        public void GetResearchStatusTool_ListShares_DoNotExceedEffectiveBudget()
        {
            string source = ToolPayloadConstants.ToolSource("GetResearchStatusTool.cs");
            var payloadConstants = ToolPayloadConstants.ReadPayloadConstants(source);

            int shareSum = payloadConstants
                .Where(pair => pair.Key != "MaxResponsePayloadChars")
                .Sum(pair => pair.Value);

            int effective = ToolPayloadConstants.EffectiveArrayBudget(source);
            Assert.True(
                shareSum <= effective,
                $"get_research_status list shares sum to {shareSum}, effective budget is {effective}.");
            Assert.Equal(4000, effective);
            Assert.Equal(4000, shareSum);
        }

        [Fact]
        public void GetResearchStatusTool_CallsToolPayloadBudget()
        {
            string source = ToolPayloadConstants.ToolSource("GetResearchStatusTool.cs");
            Assert.Contains("using RimAssistant.Agent;", source, StringComparison.Ordinal);
            Assert.Contains("ToolPayloadBudget.SelectPrefix(", source, StringComparison.Ordinal);
            Assert.Contains("private static ToolPayloadBudget.Slice<object> BudgetSlice(", source, StringComparison.Ordinal);
        }

        [Fact]
        public void GetResearchStatusTool_NoSilentTakeOfAvailable()
        {
            string source = ToolPayloadConstants.ToolSource("GetResearchStatusTool.cs");
            Assert.DoesNotContain(".Take(", source, StringComparison.Ordinal);
            Assert.DoesNotContain("Take(15)", source, StringComparison.Ordinal);
        }

        [Fact]
        public void GetResearchStatusTool_ReportsBothListCounters()
        {
            string source = ToolPayloadConstants.ToolSource("GetResearchStatusTool.cs");

            // Require each counter to be derived from its honest slice property, either via local int or direct dict assignment:
            Assert.Matches(@"int\s+available_returned\s*=\s*availableSlice\.AcceptedCount\s*;", source);
            Assert.Matches(@"int\s+available_total\s*=\s*availableSlice\.TotalCount\s*;", source);
            Assert.Matches(@"int\s+available_dropped\s*=\s*availableSlice\.Dropped\s*;", source);

            Assert.Matches(@"int\s+finished_returned\s*=\s*finishedSlice\.AcceptedCount\s*;", source);
            Assert.Matches(@"int\s+finished_total\s*=\s*finishedSlice\.TotalCount\s*;", source);
            Assert.Matches(@"int\s+finished_dropped\s*=\s*finishedSlice\.Dropped\s*;", source);

            // Response dictionary must assign honest counters, never swapping total for returned:
            Assert.Matches(@"\[""available_returned""\]\s*=\s*(?:available_returned|availableSlice\.AcceptedCount)", source);
            Assert.Matches(@"\[""available_total""\]\s*=\s*(?:available_total|availableSlice\.TotalCount)", source);
            Assert.Matches(@"\[""available_dropped""\]\s*=\s*(?:available_dropped|availableSlice\.Dropped)", source);

            Assert.Matches(@"\[""finished_returned""\]\s*=\s*(?:finished_returned|finishedSlice\.AcceptedCount)", source);
            Assert.Matches(@"\[""finished_total""\]\s*=\s*(?:finished_total|finishedSlice\.TotalCount)", source);
            Assert.Matches(@"\[""finished_dropped""\]\s*=\s*(?:finished_dropped|finishedSlice\.Dropped)", source);

            // Mutations D2b & D2c: assigning returned to total is strictly prohibited:
            Assert.False(Regex.IsMatch(source, @"\[""available_total""\]\s*=\s*available_returned"), "available_total must not be assigned available_returned");
            Assert.False(Regex.IsMatch(source, @"\[""finished_total""\]\s*=\s*finished_returned"), "finished_total must not be assigned finished_returned");
            Assert.False(Regex.IsMatch(source, @"int\s+available_total\s*=\s*available_returned"), "available_total must not be assigned available_returned");
            Assert.False(Regex.IsMatch(source, @"int\s+finished_total\s*=\s*finished_returned"), "finished_total must not be assigned finished_returned");
        }

        [Fact]
        public void GetResearchStatusTool_FinishedComesFromIsFinished()
        {
            string source = ToolPayloadConstants.ToolSource("GetResearchStatusTool.cs");

            // Positive filter for finished: must require p.IsFinished (not negated):
            Assert.Matches(@"\.Where\(\s*p\s*=>\s*p\s*!=\s*null\s*&&\s*p\.IsFinished\s*\)", source);

            // Negative filter for available: must require !p.IsFinished:
            Assert.Matches(@"\.Where\(\s*p\s*=>\s*p\s*!=\s*null\s*&&\s*!p\.IsFinished", source);

            // Mutation D2f: finished query must not use !p.IsFinished:
            Assert.False(
                Regex.IsMatch(source, @"finishedItems\s*=\s*allDefs\s*\.Where\(\s*p\s*=>\s*p\s*!=\s*null\s*&&\s*!p\.IsFinished"),
                "finishedItems must not filter by !p.IsFinished");

            Assert.Contains("p.CanStartNow", source, StringComparison.Ordinal);
            Assert.Contains("finishedItems", source, StringComparison.Ordinal);
            Assert.Contains("finishedSlice", source, StringComparison.Ordinal);
        }

        [Fact]
        public void GetResearchStatusTool_NoteOnlyOnTruncation()
        {
            string source = ToolPayloadConstants.ToolSource("GetResearchStatusTool.cs");

            // Substrings for both truncation messages:
            Assert.Contains("available truncated:", source, StringComparison.Ordinal);
            Assert.Contains("finished truncated:", source, StringComparison.Ordinal);

            // Explicit statement checks from start of line:
            Assert.Matches(@"(?m)^\s*notes\.Add\(\$?""?available truncated:", source);
            Assert.Matches(@"(?m)^\s*notes\.Add\(\$?""?finished truncated:", source);

            // Guards for both truncation conditions:
            Assert.Matches(@"if\s*\(\s*availableSlice\.Truncated\s*\)", source);
            Assert.Matches(@"if\s*\(\s*finishedSlice\.Truncated\s*\)", source);

            // Guard-to-statement association (dead code prevention):
            Assert.Matches(@"if\s*\(\s*availableSlice\.Truncated\s*\)\s*\{?\s*notes\.Add\(\$?""?available truncated:", source);
            Assert.Matches(@"if\s*\(\s*finishedSlice\.Truncated\s*\)\s*\{?\s*notes\.Add\(\$?""?finished truncated:", source);
            Assert.DoesNotContain("if (false)", source, StringComparison.Ordinal);

            Assert.Contains("notes.Count > 0", source, StringComparison.Ordinal);
            Assert.Contains("responseDict[\"note\"] = ", source, StringComparison.Ordinal);
        }

        [Theory]
        [InlineData("GetPawnsTool.cs", new[] { "pawns_returned", "pawns_total", "dropped", "truncated to fit" })]
        [InlineData("GetZoneAnalysisTool.cs", new[] { "items_returned", "blocked_cells_returned", "needs_hauling_returned", "unhaulable_returned", "truncated to fit" })]
        [InlineData("GetBaseOverviewTool.cs", new[] { "rooms_returned", "rooms_total", "rooms_dropped", "active_projects_total", "active_projects_dropped" })]
        [InlineData("AuditColonyBuildingsTool.cs", new[] { "issues_total", "issues_returned", "issues_dropped" })]
        [InlineData("GetResearchStatusTool.cs", new[] { "available_returned", "available_total", "available_dropped", "finished_returned", "finished_total", "finished_dropped", "not listed" })]
        public void BigReadTools_ReportHonestCountersAndNote(string fileName, string[] requiredKeys)
        {
            string source = ToolPayloadConstants.ToolSource(fileName);
            foreach (string key in requiredKeys)
            {
                Assert.Contains(key, source, StringComparison.Ordinal);
            }
        }

        [Fact]
        public void ToolResultBudget_KeepsMaxToolResultCharsAt6000()
        {
            string source = ToolPayloadConstants.AgentSource("ToolResultBudget.cs");
            Assert.Contains("public const int MaxToolResultChars = 6000;", source, StringComparison.Ordinal);
            Assert.DoesNotContain("MaxToolResultChars = 10000", source, StringComparison.Ordinal);
        }

        [Fact]
        public void ToolPayloadBudget_IsPureBclOnly()
        {
            string source = ToolPayloadConstants.AgentSource("ToolPayloadBudget.cs");
            Assert.True(source.Length > 500, "ToolPayloadBudget.cs must exist and carry the budget helper");

            Assert.DoesNotContain("Verse", source, StringComparison.Ordinal);
            Assert.DoesNotContain("UnityEngine", source, StringComparison.Ordinal);
            Assert.DoesNotContain("RimWorld", source, StringComparison.Ordinal);
            Assert.DoesNotContain("MainThreadDispatcher", source, StringComparison.Ordinal);

            foreach (Match match in Regex.Matches(source, @"^\s*using\s+([^;]+);", RegexOptions.Multiline))
            {
                string used = match.Groups[1].Value.Trim();
                Assert.True(
                    used == "System" || used == "System.Collections.Generic" || used == "Newtonsoft.Json",
                    $"ToolPayloadBudget.cs must stay pure BCL, found using: {used}");
            }
        }

        [Fact]
        public void ToolPayloadBudget_IsLinkedIntoTestProject()
        {
            string csproj = ToolPayloadConstants.TestProjectFile();
            Assert.Contains(
                "<Compile Include=\"../Agent/ToolPayloadBudget.cs\" Link=\"Agent/ToolPayloadBudget.cs\" />",
                csproj,
                StringComparison.Ordinal);
        }

        [Fact]
        public void ToolTrafficBudget_IsNotUsedToFixAnswerSize()
        {
            // The payload fix must not move the pruning line: the three tools stay under the ceilings.
            foreach (string fileName in BigReadTools)
            {
                string source = ToolPayloadConstants.ToolSource(fileName);
                Assert.DoesNotContain("PruneToolBodiesForBudget", source, StringComparison.Ordinal);
                Assert.DoesNotContain("TruncateForRequest", source, StringComparison.Ordinal);
            }
        }
    }
}
