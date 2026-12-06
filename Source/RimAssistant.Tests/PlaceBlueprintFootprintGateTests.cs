using System;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace RimAssistant.Tests
{
    /// <summary>
    /// Source-gate tests for place_blueprint footprint check:
    /// - Footprint gate precedes MakeThing / GenConstruct / GenPlace
    /// - GenConstruct.CanPlaceBlueprintAt does not use literal Rot4.North
    /// </summary>
    public class PlaceBlueprintFootprintGateTests
    {
        private static readonly string RepoDir = FindRepoDir();
        private static readonly string ToolSourcePath = Path.Combine(RepoDir, "Source", "Tools", "PlaceBlueprintTool.cs");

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

        [Fact]
        public void PlaceBlueprintTool_FootprintGatePrecedesMakeThingAndGenPlace()
        {
            string source = ReadToolSource();

            int footprintOpsPos = source.IndexOf("FootprintOps.CellsFor(", StringComparison.Ordinal);
            int obstacleGatePos = source.IndexOf("EvaluateFootprintObstacles(", StringComparison.Ordinal);
            int firstMakeThingPos = source.IndexOf("ThingMaker.MakeThing(", StringComparison.Ordinal);
            int firstGenPlacePos = source.IndexOf("GenPlace.TryPlaceThing(", StringComparison.Ordinal);

            Assert.True(footprintOpsPos >= 0, "FootprintOps.CellsFor must be present in PlaceBlueprintTool.cs");
            Assert.True(obstacleGatePos >= 0, "EvaluateFootprintObstacles must be present in PlaceBlueprintTool.cs");
            Assert.True(firstMakeThingPos >= 0, "ThingMaker.MakeThing must be present in PlaceBlueprintTool.cs");
            Assert.True(firstGenPlacePos >= 0, "GenPlace.TryPlaceThing must be present in PlaceBlueprintTool.cs");

            Assert.True(footprintOpsPos < firstMakeThingPos,
                $"Footprint check at {footprintOpsPos} must precede ThingMaker.MakeThing at {firstMakeThingPos}");
            Assert.True(footprintOpsPos < firstGenPlacePos,
                $"Footprint check at {footprintOpsPos} must precede GenPlace.TryPlaceThing at {firstGenPlacePos}");
            Assert.True(obstacleGatePos < firstMakeThingPos,
                $"Obstacle refusal gate at {obstacleGatePos} must precede ThingMaker.MakeThing at {firstMakeThingPos}");
            Assert.True(obstacleGatePos < firstGenPlacePos,
                $"Obstacle refusal gate at {obstacleGatePos} must precede GenPlace.TryPlaceThing at {firstGenPlacePos}");
        }

        [Fact]
        public void PlaceBlueprintTool_CanPlaceBlueprintAt_DoesNotUseRot4NorthLiteral()
        {
            string source = ReadToolSource();

            // Verify that CanPlaceBlueprintAt is present
            Assert.Contains("GenConstruct.CanPlaceBlueprintAt(", source);

            // Verify that no CanPlaceBlueprintAt call passes Rot4.North
            Assert.False(
                Regex.IsMatch(source, @"GenConstruct\.CanPlaceBlueprintAt\s*\([^)]*Rot4\.North"),
                "PlaceBlueprintTool.cs must not call GenConstruct.CanPlaceBlueprintAt with literal Rot4.North");
        }

        [Fact]
        public void PlaceBlueprintTool_UsesDefaultPlacingRot_AndOutputOccupiedRect()
        {
            string source = ReadToolSource();

            Assert.Contains("defaultPlacingRot", source);
            Assert.Contains("overlapping_cells", source);
            Assert.Contains("placedThing.OccupiedRect()", source);
        }
    }
}
