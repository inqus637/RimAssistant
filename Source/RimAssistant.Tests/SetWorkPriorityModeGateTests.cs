using System;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace RimAssistant.Tests
{
    public class SetWorkPriorityModeGateTests
    {
        private static readonly string RepoDir = FindRepoDir();
        private static readonly string SingleToolPath = Path.Combine(RepoDir, "Source", "Tools", "SetWorkPriorityTool.cs");
        private static readonly string BatchToolPath = Path.Combine(RepoDir, "Source", "Tools", "SetWorkPriorityBatchTool.cs");
        private static readonly string HelperSourcePath = Path.Combine(RepoDir, "Source", "Tools", "WorkPriorityModeOps.cs");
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

        private static string ReadSingleToolSource() => File.ReadAllText(SingleToolPath);
        private static string ReadBatchToolSource() => File.ReadAllText(BatchToolPath);
        private static string ReadHelperSource() => File.ReadAllText(HelperSourcePath);
        private static string ReadTestCsproj() => File.ReadAllText(TestCsprojPath);

        [Fact]
        public void BothTools_CallWorkPriorityModeOpsDescribe()
        {
            string singleSrc = ReadSingleToolSource();
            string batchSrc = ReadBatchToolSource();

            Assert.Contains("WorkPriorityModeOps.Describe(", singleSrc);
            Assert.Contains("WorkPriorityModeOps.Describe(", batchSrc);
        }

        [Fact]
        public void BothTools_WriteRequiredResponseKeys()
        {
            string singleSrc = ReadSingleToolSource();
            string batchSrc = ReadBatchToolSource();

            Assert.Contains("[\"priorities_mode_turned_on\"] = mode.TurnedOnFlag", singleSrc);
            Assert.Contains("[\"priorities_mode\"] = mode.Mode", singleSrc);

            Assert.Contains("[\"priorities_mode_turned_on\"] = mode.TurnedOnFlag", batchSrc);
            Assert.Contains("[\"priorities_mode\"] = mode.Mode", batchSrc);
        }

        [Fact]
        public void BothTools_GuardNoteKeyBehindTurnedOnFlag()
        {
            var files = new[]
            {
                ReadSingleToolSource(),
                ReadBatchToolSource()
            };

            var guardRegex = new Regex("if\\s*\\(\\s*mode\\.TurnedOnFlag\\s*\\)\\s*\\{\\s*resp\\[\"note\"\\]\\s*=\\s*mode\\.Note\\s*;?\\s*\\}", RegexOptions.Singleline);

            foreach (string src in files)
            {
                Assert.True(guardRegex.IsMatch(src));
                Assert.Equal(1, Regex.Matches(src, "\\[\\\"note\\\"\\]").Count);
                Assert.Contains("var mode = WorkPriorityModeOps.Describe(wasWorkPriorities, afterWorkPriorities);", src);
                Assert.Contains("bool wasWorkPriorities = Find.PlaySettings != null && Find.PlaySettings.useWorkPriorities;", src);
                Assert.Contains("bool afterWorkPriorities = Find.PlaySettings != null && Find.PlaySettings.useWorkPriorities;", src);

                int enableIdx = src.IndexOf("useWorkPriorities = true;", StringComparison.Ordinal);
                int afterIdx = src.IndexOf("bool afterWorkPriorities", StringComparison.Ordinal);
                Assert.True(enableIdx >= 0, "useWorkPriorities = true; must be present");
                Assert.True(afterIdx > enableIdx, "afterWorkPriorities must be read after useWorkPriorities = true;");
            }
        }

        [Fact]
        public void BothTools_DoNotDuplicateNoteLiterals_AndHelperDefinesThem()
        {
            string singleSrc = ReadSingleToolSource();
            string batchSrc = ReadBatchToolSource();
            string helperSrc = ReadHelperSource();

            const string snippet1 = "has just been turned ON";
            const string snippet2 = "priority 0 for every work type";

            Assert.DoesNotContain(snippet1, singleSrc);
            Assert.DoesNotContain(snippet2, singleSrc);

            Assert.DoesNotContain(snippet1, batchSrc);
            Assert.DoesNotContain(snippet2, batchSrc);

            Assert.Contains(snippet1, helperSrc);
            Assert.Contains(snippet2, helperSrc);
        }

        [Fact]
        public void TestCsproj_IncludesWorkPriorityModeOps()
        {
            string csprojSrc = ReadTestCsproj();
            Assert.Contains("<Compile Include=\"../Tools/WorkPriorityModeOps.cs\"", csprojSrc);
        }

        [Fact]
        public void AffectedFiles_DoNotContainDecisionBypassesOrKillSwitches()
        {
            var files = new[]
            {
                SingleToolPath,
                BatchToolPath,
                HelperSourcePath
            };

            var forbiddenPatterns = new[]
            {
                @"if\s*\(\s*false\s*&&",
                @"\bwhile\s*\(\s*false\b",
                @"&&\s*false\b",
                @"if\s*\(\s*true\s*\)"
            };

            foreach (var file in files)
            {
                string content = File.ReadAllText(file);
                string relPath = file.Substring(RepoDir.Length + 1);

                foreach (var pattern in forbiddenPatterns)
                {
                    var matches = Regex.Matches(content, pattern);
                    Assert.True(matches.Count == 0,
                        $"File {relPath} contains forbidden kill-switch/bypass pattern '{pattern}' ({matches.Count} occurrences)");
                }
            }
        }

        [Fact]
        public void WorkPriorityModeOps_DoesNotDependOnForbiddenNamespaces()
        {
            string helperSrc = ReadHelperSource();

            Assert.DoesNotContain("using Verse", helperSrc);
            Assert.DoesNotContain("using RimWorld", helperSrc);
            Assert.DoesNotContain("using UnityEngine", helperSrc);
            Assert.DoesNotContain("using Newtonsoft", helperSrc);
            Assert.DoesNotContain("using System.Collections", helperSrc);
        }
    }
}
