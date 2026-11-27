using System;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace RimAssistant.Tests
{
    /// <summary>
    /// Static guard tests verifying zone validation logic presence in CreateStockpileTool,
    /// CheckBuildSiteTool, and PlaceBlueprintTool without calling Unity runtime.
    /// </summary>
    public class ZoneValidationGuardTests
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

        [Fact]
        public void CreateStockpileTool_ContainsFarmConflictCheck_AndNearestShift()
        {
            string path = Path.Combine(ToolsDir, "CreateStockpileTool.cs");
            Assert.True(File.Exists(path), "CreateStockpileTool.cs must exist at " + path);

            string content = File.ReadAllText(path);
            Assert.Contains("the stockpile overlaps the farm", content);
            Assert.Contains("nearest_shift", content);
            Assert.Contains("zone_warnings", content);
            Assert.Contains("ZoneConflictOps.CollectZoneConflicts", content);
            Assert.Contains("ZoneConflictOps.SuggestShift", content);
        }

        [Fact]
        public void BuildRoomAndFindLocation_ContainZoneConflictChecks()
        {
            string buildRoom = File.ReadAllText(Path.Combine(ToolsDir, "BuildRoomTool.cs"));
            string findLoc = File.ReadAllText(Path.Combine(ToolsDir, "FindBuildLocationTool.cs"));

            Assert.Contains("ZoneConflictOps.CollectZoneConflicts", buildRoom);
            Assert.Contains("ZoneConflictOps.CollectZoneConflicts", findLoc);
        }

        [Fact]
        public void PlaceBlueprintTool_ContainsFarmOverlapCheck_AndNearestShift()
        {
            string path = Path.Combine(ToolsDir, "PlaceBlueprintTool.cs");
            Assert.True(File.Exists(path), "PlaceBlueprintTool.cs must exist at " + path);

            string content = File.ReadAllText(path);
            Assert.Contains("overlaps the farm", content);
            Assert.Contains("nearest_shift", content);
            Assert.Contains("ZoneConflictOps.CollectZoneConflicts", content);
            Assert.Contains("ZoneConflictOps.SuggestShift", content);
            Assert.Contains("the wall overlaps the farm", content);
        }

        [Fact]
        public void BanFakeApiLandmines()
        {
            var files = Directory.GetFiles(ToolsDir, "*.cs", SearchOption.AllDirectories);
            Assert.NotEmpty(files);

            string[] banned = new[]
            {
                "isMakeableZone",
                "isDoor(",
                "BuildingExtensions",
                "ProjectQueue",
                "ResearchProjectQueue",
                "researchPrevent",
                "UseableBuildingMaterials",
                "ZoneType_Stockpile",
                "FlagZoneStockpile",
                "CellIsFlagged",
                "ThingsInReg",
                "JobMaker.MakeJob(JobDefOf.Haul,"
            };

            foreach (var file in files)
            {
                string text = File.ReadAllText(file);
                string fileName = Path.GetFileName(file);

                foreach (var b in banned)
                {
                    Assert.False(
                        text.Contains(b),
                        $"{fileName} contains forbidden fake API substring '{b}'");
                }
            }
        }

        [Fact]
        public void FactCheckedApiPresence()
        {
            string path = Path.Combine(ToolsDir, "AuditColonyBuildingsTool.cs");
            Assert.True(File.Exists(path), "AuditColonyBuildingsTool.cs must exist at " + path);

            string content = File.ReadAllText(path);
            Assert.Contains("PsychologicallyOutdoors", content);
            Assert.Contains("roofGrid.RoofAt", content);
            Assert.Contains("CanReach(", content);

            Assert.DoesNotContain("FastReachability", content);
            Assert.DoesNotContain("RoomManager", content);
            Assert.DoesNotContain("RoomGrid", content);
            Assert.DoesNotContain("isTable", content);

            string researchPath = Path.Combine(ToolsDir, "SetResearchPriorityTool.cs");
            Assert.True(File.Exists(researchPath), "SetResearchPriorityTool.cs must exist at " + researchPath);
            string researchContent = File.ReadAllText(researchPath);
            Assert.Contains("SetCurrentProject", researchContent);
            Assert.Contains("CanStartNow", researchContent);
            Assert.Contains("prerequisites", researchContent);
            Assert.Contains("IsFinished", researchContent);
        }

        [Fact]
        public void FactCheckedHaulApiPresence()
        {
            string zonePath = Path.Combine(ToolsDir, "GetZoneAnalysisTool.cs");
            Assert.True(File.Exists(zonePath), "GetZoneAnalysisTool.cs must exist at " + zonePath);
            string zoneContent = File.ReadAllText(zonePath);
            Assert.Contains("zoneManager", zoneContent);
            Assert.Contains("Zone_Stockpile", zoneContent);

            string haulPath = Path.Combine(ToolsDir, "HaulItemsTool.cs");
            Assert.True(File.Exists(haulPath), "HaulItemsTool.cs must exist at " + haulPath);
            string haulContent = File.ReadAllText(haulPath);
            Assert.Contains("SetForbidden(false, warnOnFail: false)", haulContent);
            Assert.Contains("DesignationDefOf.Haul", haulContent);
            Assert.Contains("AddDesignation", haulContent);
            Assert.Contains("TryFindBestBetterStorageFor", haulContent);
        }

        [Fact]
        public void SpawnThingToolClearsForbiddenGuard()
        {
            string spawnPath = Path.Combine(ToolsDir, "Cheats", "SpawnThingTool.cs");
            Assert.True(File.Exists(spawnPath), "SpawnThingTool.cs must exist at " + spawnPath);
            string content = File.ReadAllText(spawnPath);
            Assert.Contains("SetForbidden(false, warnOnFail: false)", content);
            Assert.Contains("forbidden = false", content);
        }

        [Fact]
        public void StockpilePriorityDefaultGuard()
        {
            string path = Path.Combine(ToolsDir, "CreateStockpileTool.cs");
            Assert.True(File.Exists(path), "CreateStockpileTool.cs must exist at " + path);
            string content = File.ReadAllText(path);

            string expectedAssignment = "stockpile.settings.Priority = (StoragePriority)priority;";
            int assignmentIdx = content.IndexOf(expectedAssignment, StringComparison.Ordinal);
            Assert.True(assignmentIdx >= 0, "Expected assignment must exist in CreateStockpileTool.cs");
            int nextAssignment = content.IndexOf(expectedAssignment, assignmentIdx + expectedAssignment.Length, StringComparison.Ordinal);
            Assert.Equal(-1, nextAssignment);

            // Ensure no other assignments to stockpile.settings.Priority exist
            Assert.Equal(-1, content.IndexOf("stockpile.settings.Priority =", assignmentIdx + expectedAssignment.Length, StringComparison.Ordinal));

            string conditionMarker = "if (args[\"priority\"] != null)";
            int condIdx = content.LastIndexOf(conditionMarker, assignmentIdx, StringComparison.Ordinal);
            Assert.True(condIdx >= 0, "if (args[\"priority\"] != null) must precede stockpile.settings.Priority assignment");

            Assert.True(assignmentIdx > condIdx, "Assignment must be inside if (args[\"priority\"] != null)");
            Assert.True(assignmentIdx - condIdx < 100, "Assignment must be within the if block");

            // The fallback priority must stay visible to the model. Since the 2026-11-05
            // parameter-description compression the default is carried by the schema
            // "default" key instead of being repeated in the prose, so both halves are
            // pinned: the range in the description and the default in the schema.
            Assert.Contains("Storage priority (-1..2)", content);
            Assert.True(Regex.IsMatch(content, @"@default\s*=\s*2\b"),
                "create_stockpile must expose priority default through @default = 2");
        }
    }
}
