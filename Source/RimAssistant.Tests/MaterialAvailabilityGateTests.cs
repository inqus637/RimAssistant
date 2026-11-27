using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace RimAssistant.Tests
{
    public class MaterialAvailabilityGateTests
    {
        private static readonly string RepoDir = FindRepoDir();
        private static readonly string ToolsDir = Path.Combine(RepoDir, "Source", "Tools");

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

        // (a) across all Source/Tools/**/*.cs files: the occurrence of "IsInAnyStorage" is forbidden; the allow-list is EXPLICIT = { "MaterialInventoryScanner.cs" } and in that file there is exactly 1 occurrence; verify that the allow-list and the actual files match (an extra file in the allow-list = FAIL)
        [Fact]
        public void OnlyAllowedToolsFilesContainIsInAnyStorage()
        {
            var csFiles = Directory.GetFiles(ToolsDir, "*.cs", SearchOption.AllDirectories);

            var explicitAllowList = new HashSet<string>(StringComparer.Ordinal)
            {
                "MaterialInventoryScanner.cs"
            };

            var filesWithCall = new List<string>();
            foreach (var file in csFiles)
            {
                string text = File.ReadAllText(file);
                if (text.Contains("IsInAnyStorage"))
                {
                    filesWithCall.Add(Path.GetFileName(file));
                }
            }

            Assert.Equal(explicitAllowList.OrderBy(x => x).ToList(), filesWithCall.OrderBy(x => x).ToList());

            string scannerPath = Path.Combine(ToolsDir, "MaterialInventoryScanner.cs");
            string scannerText = File.ReadAllText(scannerPath);
            int occurrences = Regex.Matches(scannerText, @"\bIsInAnyStorage\b").Count;
            Assert.Equal(1, occurrences);
        }

        [Fact]
        public void ConstructionToolsCallMaterialInventoryScanner()
        {
            string overviewSource = File.ReadAllText(Path.Combine(ToolsDir, "GetBaseOverviewTool.cs"));
            string buildRoomSource = File.ReadAllText(Path.Combine(ToolsDir, "BuildRoomTool.cs"));
            string manageSource = File.ReadAllText(Path.Combine(ToolsDir, "ManageProjectTool.cs"));

            Assert.Contains("MaterialInventoryScanner.Collect(", overviewSource);
            Assert.Contains("MaterialInventoryScanner.Collect(", buildRoomSource);
            Assert.Contains("MaterialInventoryScanner.Collect(", manageSource);
        }

        // (c) MaterialInventoryScanner.cs must contain "MaterialAvailabilityOps.CountsTowardAvailability(" and "MaterialAvailabilityOps.Add(" and NOT contain "IsInAnyStorage(t)" in the availability counting condition (i.e. the ban of the form if (... IsInAnyStorage(t)) continue; — by regex on the line with continue)
        [Fact]
        public void MaterialInventoryScannerUsesAvailabilityOpsAndDoesNotFilterByStorage()
        {
            string scannerPath = Path.Combine(ToolsDir, "MaterialInventoryScanner.cs");
            string scannerSource = File.ReadAllText(scannerPath);

            Assert.Contains("MaterialAvailabilityOps.CountsTowardAvailability(", scannerSource);
            Assert.Contains("MaterialAvailabilityOps.Add(", scannerSource);

            Assert.False(
                Regex.IsMatch(scannerSource, @"if\s*\([^\n]*IsInAnyStorage[^\n]*\)\s*continue\s*;", RegexOptions.Multiline),
                "MaterialInventoryScanner must not filter out items with continue based on IsInAnyStorage");
        }

        // (d) neither GetBaseOverviewTool.cs nor BuildRoomTool.cs should have direct listerThings loops for materials accounting
        [Fact]
        public void NoListerThingsCyclesForMaterialsInConstructionTools()
        {
            string overviewSource = File.ReadAllText(Path.Combine(ToolsDir, "GetBaseOverviewTool.cs"));
            string buildRoomSource = File.ReadAllText(Path.Combine(ToolsDir, "BuildRoomTool.cs"));

            Assert.DoesNotContain("ThingsOfDef", buildRoomSource);
            Assert.DoesNotContain("AllThings", buildRoomSource);
            Assert.DoesNotContain("AllThings", overviewSource);
        }

        // (e) Response keys: GetBaseOverviewTool.cs has in_storage and on_ground next to total
        [Fact]
        public void BaseOverviewResponseIncludesStorageAndGroundKeys()
        {
            string overviewSource = File.ReadAllText(Path.Combine(ToolsDir, "GetBaseOverviewTool.cs"));

            Assert.Contains("total =", overviewSource);
            Assert.Contains("in_storage =", overviewSource);
            Assert.Contains("on_ground =", overviewSource);
        }

        [Fact]
        public void BuildRoomTool_StuffMatching_SourceGate()
        {
            string buildRoomSource = File.ReadAllText(Path.Combine(ToolsDir, "BuildRoomTool.cs"));

            Assert.Contains("stuffProps", buildRoomSource);
            Assert.Contains("stuffCategories", buildRoomSource);
        }

        // (f) BuildSiteAssessment.cs: entries into materialsAvailable, materialsInStorage, materialsOnGround
        // must be protected by a zero check (avail != 0), and an unconditional write without a check is forbidden.
        [Fact]
        public void BuildSiteAssessment_MaterialsDictionariesWriteGuardedByNonZeroCheck()
        {
            string corePath = Path.Combine(RepoDir, "Source", "Construction", "BuildSiteAssessment.cs");
            Assert.True(File.Exists(corePath), "BuildSiteAssessment.cs must exist at " + corePath);
            string coreSource = File.ReadAllText(corePath);

            // Regex for checking the guard branch: if (avail != 0)
            Assert.True(Regex.IsMatch(coreSource, @"if\s*\(\s*avail\s*!=\s*0\s*\)"),
                "BuildSiteAssessment.cs must contain if (avail != 0) guard check");

            // Check that the entries into the dictionaries are inside the body of this if
            string guardedBlockPattern = @"if\s*\(\s*avail\s*!=\s*0\s*\)\s*\{[^}]*materialsAvailable\[def\]\s*=[^}]*materialsInStorage\[def\]\s*=[^}]*materialsOnGround\[def\]\s*=[^}]*\}";
            Assert.True(Regex.IsMatch(coreSource, guardedBlockPattern),
                "materialsAvailable/materialsInStorage/materialsOnGround assignments must be inside the if (avail != 0) block");

            // Ban on an unconditional write of the form materialsAvailable[def] = tally.GetAvailable without a check
            Assert.False(Regex.IsMatch(coreSource, @"materialsAvailable\[def\]\s*=\s*tally\.GetAvailable"),
                "BuildSiteAssessment.cs must not assign materialsAvailable[def] directly from tally.GetAvailable without non-zero guard");
        }
    }
}
