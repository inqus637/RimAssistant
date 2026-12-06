using System;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace RimAssistant.Tests
{
    /// <summary>
    /// Source-gate tests for the unified construction tools:
    /// build_room, find_build_location, place_in_room, modify_room, manage_project,
    /// get_base_overview, audit_colony_buildings.
    /// </summary>
    public class BuildRoomToolGateTests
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

        [Theory]
        [InlineData("GetBaseOverviewTool")]
        [InlineData("FindBuildLocationTool")]
        [InlineData("BuildRoomTool")]
        [InlineData("PlaceInRoomTool")]
        [InlineData("ModifyRoomTool")]
        [InlineData("ManageProjectTool")]
        [InlineData("AuditColonyBuildingsTool")]
        public void ToolRegistry_RegistersAllSevenConstructionTools(string className)
        {
            string source = File.ReadAllText(Path.Combine(ToolsDir, "ToolRegistry.cs"));
            Assert.True(
                Regex.IsMatch(source, $@"(?m)^\s*Register\(new {Regex.Escape(className)}\(\)\);"),
                $"Active Register(new {className}()); call not found in ToolRegistry.cs");
        }

        [Fact]
        public void BuildRoomTool_ValidatesBeforePlacement_AndUsesShellPlanValidator()
        {
            string source = File.ReadAllText(Path.Combine(ToolsDir, "BuildRoomTool.cs"));

            int rectIdx = source.IndexOf("TryGetValidatedRect(", StringComparison.Ordinal);
            int planIdx = source.IndexOf("ShellPlanValidator.Validate(", StringComparison.Ordinal);
            int terrainIdx = source.IndexOf("TerrainSuitability.TerrainRejects(", StringComparison.Ordinal);
            int placeIdx = source.IndexOf("TryPlaceBuildingBlueprint(", StringComparison.Ordinal);

            Assert.True(rectIdx >= 0 && planIdx >= 0 && terrainIdx >= 0 && placeIdx >= 0);
            Assert.True(rectIdx < planIdx, "TryGetValidatedRect must precede ShellPlanValidator.Validate");
            Assert.True(planIdx < terrainIdx, "ShellPlanValidator.Validate must precede TerrainSuitability.TerrainRejects");
            Assert.True(terrainIdx < placeIdx, "TerrainSuitability.TerrainRejects must precede TryPlaceBuildingBlueprint");

            Assert.Contains("insufficient_materials", source, StringComparison.Ordinal);
            Assert.Contains("available_alternatives", source, StringComparison.Ordinal);
            Assert.Contains("HasUnsupportedRoofSpan", source, StringComparison.Ordinal);
            Assert.Contains("ApplyStatusOps.IsSuccessOutcome(", source, StringComparison.Ordinal);
            Assert.DoesNotContain("[\"ok\"] = true", source, StringComparison.Ordinal);
        }

        [Fact]
        public void FindBuildLocationTool_UsesPerWorldStateBackedCache_AndBoundedSampling()
        {
            string toolSrc = File.ReadAllText(Path.Combine(ToolsDir, "FindBuildLocationTool.cs"));
            string cacheSrc = File.ReadAllText(Path.Combine(RepoDir, "Source", "Construction", "BuildSiteCache.cs"));

            Assert.Contains("BuildSiteCache.StoreBatch(", toolSrc, StringComparison.Ordinal);
            Assert.Contains("MaxSampledCells", toolSrc, StringComparison.Ordinal);
            Assert.Contains("PerWorldState.Register(", cacheSrc, StringComparison.Ordinal);
        }

        [Fact]
        public void PlaceInRoomTool_EnforcesEnclosure_AndNoSpaceCheck()
        {
            string source = File.ReadAllText(Path.Combine(ToolsDir, "PlaceInRoomTool.cs"));
            Assert.Contains("room_not_enclosed", source, StringComparison.Ordinal);
            Assert.Contains("RoomPlacementOps.PlanPlacements(", source, StringComparison.Ordinal);
            Assert.Contains("no_space", source, StringComparison.Ordinal);
            Assert.Contains("GenConstruct.CanPlaceBlueprintAt(", source, StringComparison.Ordinal);
        }

        [Fact]
        public void ModifyRoomTool_DefaultsDryRunTrueForDestructiveActions()
        {
            string source = File.ReadAllText(Path.Combine(ToolsDir, "ModifyRoomTool.cs"));
            Assert.Contains("ToolArgs.GetBool(args, \"dry_run\", true)", source, StringComparison.Ordinal);
            Assert.Contains("remove_items", source, StringComparison.Ordinal);
            Assert.Contains("replace_items", source, StringComparison.Ordinal);
            Assert.Contains("upgrade_floor", source, StringComparison.Ordinal);
            Assert.Contains("connect_room", source, StringComparison.Ordinal);
        }
    }
}
