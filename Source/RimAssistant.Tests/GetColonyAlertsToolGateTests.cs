using System;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace RimAssistant.Tests
{
    public class GetColonyAlertsToolGateTests
    {
        private static readonly string RepoDir = FindRepoDir();
        private static readonly string ToolSourcePath = Path.Combine(RepoDir, "Source", "Tools", "GetColonyAlertsTool.cs");
        private static readonly string HelperSourcePath = Path.Combine(RepoDir, "Source", "Tools", "AlertLabelOps.cs");
        private static readonly string TestCsprojPath = Path.Combine(RepoDir, "Source", "RimAssistant.Tests", "RimAssistant.Tests.csproj");

        private static string FindRepoDir()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (Directory.Exists(Path.Combine(dir.FullName, "Source")) &&
                    Directory.Exists(Path.Combine(dir.FullName, "Defs")))
                {
                    return dir.FullName;
                }
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException("Repo directory not found from " + AppContext.BaseDirectory);
        }

        private static string ReadToolSource() => File.ReadAllText(ToolSourcePath);
        private static string ReadHelperSource() => File.ReadAllText(HelperSourcePath);
        private static string ReadTestCsproj() => File.ReadAllText(TestCsprojPath);

        [Fact]
        public void GetColonyAlertsTool_CallsVanillaGetters_AndAlertLabelOpsHelpers()
        {
            string toolSrc = ReadToolSource();
            string helperSrc = ReadHelperSource();

            Assert.Contains("alert.GetLabel()", toolSrc);
            Assert.Contains("alert.GetExplanation()", toolSrc);
            Assert.Contains("AlertLabelOps.PickText(", toolSrc);
            Assert.Contains("AlertLabelOps.Clip(", toolSrc);
            Assert.Contains("AlertLabelOps.CompareAlertKeys(", toolSrc);
            Assert.Contains("AlertLabelOps.DedupDescription(", toolSrc);

            Assert.Contains("BaseKey(", helperSrc);
        }

        [Fact]
        public void GetColonyAlertsTool_GetExplanationCalledAfterGetReport_InsideEnqueueAsync()
        {
            string toolSrc = ReadToolSource();

            int enqueueIdx = toolSrc.IndexOf("MainThreadDispatcher.EnqueueAsync", StringComparison.Ordinal);
            int reportIdx = toolSrc.IndexOf("report = alert.GetReport();", StringComparison.Ordinal);
            int explainIdx = toolSrc.IndexOf("alert.GetExplanation()", StringComparison.Ordinal);

            Assert.True(enqueueIdx >= 0, "EnqueueAsync must be present");
            Assert.True(reportIdx > enqueueIdx, "GetReport must be inside EnqueueAsync");
            Assert.True(explainIdx > reportIdx, "GetExplanation must be called strictly AFTER GetReport");
        }

        [Fact]
        public void GetColonyAlertsTool_NoHardcodedTranslationMapsOrAlertClassLiterals()
        {
            string toolSrc = ReadToolSource();
            string helperSrc = ReadHelperSource();

            Assert.DoesNotContain("\"Alert_", toolSrc);
            Assert.DoesNotContain("Dictionary<string, string>", toolSrc);
            int execIdx = toolSrc.IndexOf("public async Task<string> Execute", StringComparison.Ordinal);
            Assert.True(execIdx >= 0);
            string execBody = toolSrc.Substring(execIdx);
            Assert.DoesNotContain("=> \"", execBody);

            Assert.DoesNotContain("\"Alert_", helperSrc);
            Assert.DoesNotContain("NeedColonistBeds", helperSrc);
            Assert.DoesNotContain("NeedWarmClothes", helperSrc);
            Assert.DoesNotContain("BreakRisk", helperSrc);
        }

        [Fact]
        public void ToolAndHelper_NoBypasses()
        {
            string[] sources = { ReadToolSource(), ReadHelperSource() };
            string[] patterns =
            {
                @"if\s*\(\s*false\s*&&",
                @"\bwhile\s*\(\s*false\b",
                @"&&\s*false\b",
                @"\bif\s*\(\s*true\s*\)"
            };

            foreach (var src in sources)
            {
                foreach (var pattern in patterns)
                {
                    Assert.False(Regex.IsMatch(src, pattern), "Found forbidden bypass matching pattern: " + pattern);
                }
            }
        }

        [Fact]
        public void GetColonyAlertsTool_NoDirectLabelAssignment()
        {
            string toolSrc = ReadToolSource();
            Assert.DoesNotContain("label = alert.Label", toolSrc);
            Assert.Contains("AlertLabelOps.PickText(", toolSrc);
        }

        [Fact]
        public void GetColonyAlertsTool_PayloadBudgetingAndHonestCounters()
        {
            string toolSrc = ReadToolSource();

            Assert.Contains("ToolPayloadBudget.SelectPrefix(", toolSrc);
            Assert.Contains("AlertLabelOps.MaxAlertsPayloadChars);", toolSrc);
            Assert.DoesNotContain("int.MaxValue", toolSrc);
            Assert.Contains("description = description,", toolSrc);
            Assert.Contains("active_count = alertsTotal", toolSrc);
            Assert.DoesNotContain("active_count = alertsReturned", toolSrc);

            int currentKeysAddIdx = toolSrc.IndexOf("currentKeys.Add(alertKey);", StringComparison.Ordinal);
            int selectPrefixIdx = toolSrc.IndexOf("ToolPayloadBudget.SelectPrefix(", StringComparison.Ordinal);
            Assert.True(currentKeysAddIdx >= 0, "currentKeys.Add(alertKey); must be present");
            Assert.True(selectPrefixIdx >= 0, "ToolPayloadBudget.SelectPrefix must be present");
            Assert.True(currentKeysAddIdx < selectPrefixIdx,
                "currentKeys must be populated for all active alerts BEFORE ToolPayloadBudget.SelectPrefix");
            Assert.Contains("_lastKeys = currentKeys;", toolSrc);

            Assert.Contains("alerts_returned =", toolSrc);
            Assert.Contains("alerts_total =", toolSrc);
            Assert.Contains("alerts_dropped =", toolSrc);
        }

        [Fact]
        public void AlertLabelOps_IsPureHelper_WithoutGameDependencies()
        {
            string helperSrc = ReadHelperSource();

            Assert.DoesNotContain("using Verse", helperSrc);
            Assert.DoesNotContain("using RimWorld", helperSrc);
            Assert.DoesNotContain("UnityEngine", helperSrc);
            Assert.DoesNotContain("Newtonsoft", helperSrc);

            foreach (var rawLine in File.ReadAllLines(HelperSourcePath))
            {
                string line = rawLine.Trim();
                if (line.StartsWith("using ", StringComparison.Ordinal))
                {
                    Assert.True(
                        line.StartsWith("using System", StringComparison.Ordinal) ||
                        line.StartsWith("using RimAssistant.Core", StringComparison.Ordinal),
                        "AlertLabelOps must only use System or RimAssistant.Core, found: " + line);
                }
            }
        }

        [Fact]
        public void AlertLabelOps_LinkedIntoTestCsproj()
        {
            string testCsproj = ReadTestCsproj();
            Assert.Contains("../Tools/AlertLabelOps.cs", testCsproj);
        }
    }
}
