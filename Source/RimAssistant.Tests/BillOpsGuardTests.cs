using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using RimAssistant.Tools;
using Xunit;

namespace RimAssistant.Tests
{
    /// <summary>
    /// Iteration-6 protective tests: the pure validation logic behind the bill tools
    /// (clear_table_bills must NEVER delete unless dry_run is explicitly boolean false)
    /// and the dev-registry boundary (spawn_thing / build_worktable are CHEAT endpoints
    /// and must never appear on the agent tool surface).
    /// </summary>
    public class BillOpsGuardTests
    {
        private static readonly string ToolsDir = FindToolsDir();

        private static string FindToolsDir()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                var candidate = Path.Combine(dir.FullName, "Source", "Tools");
                if (Directory.Exists(candidate))
                {
                    return candidate;
                }
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException("Source/Tools directory not found from " + AppContext.BaseDirectory);
        }

        // --- clear_table_bills dry_run gate (author decision: mass destructive ops
        // default to dry_run; execution requires an EXPLICIT boolean false) ---

        [Fact]
        public void ClearExecutes_RequiresExplicitBooleanFalse()
        {
            Assert.True(BillOps.ClearExecutes(JObject.Parse(@"{""work_table_id"": 5, ""dry_run"": false}")));
        }

        [Fact]
        public void ClearExecutes_RefusesMissingTrueAndNonBooleanDryRun()
        {
            Assert.False(BillOps.ClearExecutes(null));
            Assert.False(BillOps.ClearExecutes(new JObject()));
            Assert.False(BillOps.ClearExecutes(JObject.Parse(@"{""work_table_id"": 5}")));
            Assert.False(BillOps.ClearExecutes(JObject.Parse(@"{""dry_run"": true}")));
            Assert.False(BillOps.ClearExecutes(JObject.Parse(@"{""dry_run"": null}")));
            // string "false" is NOT an execution consent
            Assert.False(BillOps.ClearExecutes(JObject.Parse(@"{""dry_run"": ""false""}")));
            // integer 0 is NOT an execution consent
            Assert.False(BillOps.ClearExecutes(JObject.Parse(@"{""dry_run"": 0}")));
        }

        // --- bill id parsing (Bill.GetUniqueLoadID() == "Bill_<recipe>_<loadID>") ---

        [Theory]
        [InlineData("Bill_Make_ComponentIndustrial_42", 42)]
        [InlineData("Bill_Shell_HighExplosive_7", 7)]
        [InlineData("Bill_Weird_Name_With_Underscores_123", 123)]
        [InlineData("Bill_NoNumber_abc", -1)]
        [InlineData("NoUnderscore", -1)]
        [InlineData("Bill_TrailingUnderscore_", -1)]
        [InlineData("", -1)]
        [InlineData(null, -1)]
        public void ParseBillId_ExtractsNumberAfterLastUnderscore(string loadId, int expected)
        {
            Assert.Equal(expected, BillOps.ParseBillId(loadId));
        }

        [Fact]
        public void ValidateDirection_AcceptsOnlyContractedDirections()
        {
            foreach (var d in new[] { "up", "down", "top", "bottom", "UP", "Top", "BOTTOM" })
            {
                Assert.Null(BillOps.ValidateDirection(d));
            }
            foreach (var d in new[] { "left", "Up ", "", null })
            {
                var err = BillOps.ValidateDirection(d);
                Assert.NotNull(err);
                Assert.Contains("allowed: up, down, top, bottom", err);
            }
        }

        [Fact]
        public void ValidateRepeatMode_AcceptsOnlyContractedModes()
        {
            foreach (var m in new[] { "count", "target", "forever", "FOREVER", "Target" })
            {
                Assert.Null(BillOps.ValidateRepeatMode(m));
            }
            var err = BillOps.ValidateRepeatMode("sometimes");
            Assert.NotNull(err);
            Assert.Contains("allowed: count, target, forever", err);
        }

        [Theory]
        [InlineData(true, false, false, "RepeatCount", "count")]
        [InlineData(false, true, false, "TargetCount", "target")]
        [InlineData(false, false, true, "Forever", "forever")]
        [InlineData(false, false, false, "CustomMode", "CustomMode")]
        [InlineData(false, false, false, null, "unknown")]
        public void FormatRepeatMode_MapsAllModesConsistently(bool isCount, bool isTarget, bool isForever, string defName, string expected)
        {
            Assert.Equal(expected, BillOps.FormatRepeatMode(isCount, isTarget, isForever, defName));
        }

        // --- dev-registry boundary: CHEAT names must never reach the agent surface ---

        [Fact]
        public void DevCheatNamesAreAbsentFromToolSurface()
        {
            // No ITool implementation may declare Name => "spawn_thing"/"build_worktable",
            // and ToolRegistry must not register anything with those names.
            foreach (var file in Directory.GetFiles(ToolsDir, "*.cs"))
            {
                string text = File.ReadAllText(file);
                foreach (var devName in new[] { "spawn_thing", "build_worktable" })
                {
                    Assert.False(
                        Regex.IsMatch(text, $"Name\\s*=>\\s*\"{devName}\""),
                        $"{Path.GetFileName(file)}: dev-only name '{devName}' declared as an agent tool");
                    Assert.False(
                        text.Contains($"\"{devName}\"", StringComparison.Ordinal) && Regex.IsMatch(text, @":\s*ITool\b"),
                        $"{Path.GetFileName(file)}: ITool references dev-only name '{devName}'");
                }
            }

            string registry = File.ReadAllText(Path.Combine(ToolsDir, "ToolRegistry.cs"));
            foreach (var devName in new[] { "spawn_thing", "build_worktable", "SpawnThing", "BuildWorktable" })
            {
                Assert.False(registry.Contains(devName, StringComparison.Ordinal),
                    $"ToolRegistry references dev-only name '{devName}'");
            }
        }
    }
}
