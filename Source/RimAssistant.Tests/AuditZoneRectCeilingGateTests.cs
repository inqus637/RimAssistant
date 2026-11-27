using System;
using System.IO;
using RimAssistant.Tools;
using Xunit;

namespace RimAssistant.Tests
{
    /// <summary>
    /// Tests of the area ceiling for rectangular zones (CreateStockpileTool, CreateGrowingZoneTool).
    /// Checks pure validation via ToolArgs.TryGetValidatedRect with a ceiling of 16000 cells and Reject mode,
    /// as well as source-gate invariants of the zone creation tools.
    /// </summary>
    public class AuditZoneRectCeilingGateTests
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
        public void TryGetValidatedRect_AtExact16000Limit_ReturnsTrueAndCellsTotal16000()
        {
            // Rectangle 0..159 x 0..99 = 160 x 100 = 16000 cells.
            // With mapWidth=0, mapHeight=0 the clamp to map bounds is disabled.
            bool success = ToolArgs.TryGetValidatedRect(
                minX: 0,
                minZ: 0,
                maxX: 159,
                maxZ: 99,
                mapWidth: 0,
                mapHeight: 0,
                maxCells: 16000,
                mode: RectOverLimitMode.Reject,
                out RectRead rect,
                out string error
            );

            Assert.True(success, $"Validation failed unexpectedly: {error}");
            Assert.Null(error);
            Assert.NotNull(rect);
            Assert.Equal(16000L, rect.CellsTotal);
            Assert.False(rect.ClampedToMap);
            Assert.False(rect.ClampedByCellLimit);
        }

        [Fact]
        public void TryGetValidatedRect_At16001Cells_ReturnsFalseAndExactErrorMessage()
        {
            // Rectangle 0..16000 x 0..0 = 16001 x 1 = 16001 cells.
            bool success = ToolArgs.TryGetValidatedRect(
                minX: 0,
                minZ: 0,
                maxX: 16000,
                maxZ: 0,
                mapWidth: 0,
                mapHeight: 0,
                maxCells: 16000,
                mode: RectOverLimitMode.Reject,
                out RectRead rect,
                out string error
            );

            Assert.False(success);
            Assert.Equal("area too large: 16001 cells; maximum is 16000", error);
        }

        [Fact]
        public void TryGetValidatedRect_OldBehavior_MaxCellsZeroTruncate_Allows16001Cells()
        {
            // Old behavior before the fix: maxCells=0 and RectOverLimitMode.Truncate let
            // unlimited area through without checking the ceiling.
            bool success = ToolArgs.TryGetValidatedRect(
                minX: 0,
                minZ: 0,
                maxX: 16000,
                maxZ: 0,
                mapWidth: 0,
                mapHeight: 0,
                maxCells: 0,
                mode: RectOverLimitMode.Truncate,
                out RectRead rect,
                out string error
            );

            Assert.True(success, $"Expected success under old unconstrained mode, but got: {error}");
            Assert.Null(error);
            Assert.NotNull(rect);
            Assert.Equal(16001L, rect.CellsTotal);
            Assert.False(rect.ClampedByCellLimit);
        }

        [Theory]
        [InlineData("CreateStockpileTool.cs")]
        public void SourceGate_ZoneTools_DeclareMaxZoneRectCellsAndRejectOverLimit(string fileName)
        {
            string filePath = Path.Combine(ToolsDir, fileName);
            Assert.True(File.Exists(filePath), $"File not found: {filePath}");

            string content = File.ReadAllText(filePath);

            Assert.Contains("public const int MaxZoneRectCells = 16000;", content);
            Assert.Contains("RectOverLimitMode.Reject", content);
            Assert.DoesNotContain("map.Size.x, map.Size.z, 0,", content);
        }
    }
}
