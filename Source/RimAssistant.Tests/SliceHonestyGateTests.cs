using System;
using System.Collections.Generic;
using System.IO;
using RimAssistant.Tools;
using Xunit;

namespace RimAssistant.Tests
{
    /// <summary>
    /// Source-gate tests for Batch 4 S1 ("slices lie"):
    /// - scan_ore delegates ore classification to MineableRockOps without inline predicates;
    /// - scan_area delegates cell mapping to ScanAreaOps and avoids '~' for out-of-bounds;
    /// - share_at_least_0p5 naming is unified across all tools;
    /// - get_pawns includes total and truncated flags while preserving count.
    /// </summary>
    public class SliceHonestyGateTests
    {
        private static readonly string RepoDir = FindRepoDir();
        private static readonly string SourceDir = Path.Combine(RepoDir, "Source");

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

        private static string ReadToolSource(string fileName)
        {
            string path = Path.Combine(SourceDir, "Tools", fileName);
            Assert.True(File.Exists(path), $"Tool file must exist: {path}");
            return File.ReadAllText(path);
        }

        [Fact]
        public void ScanOreTool_UsesMineableRockOps_AndHasNoInlineOrePredicate()
        {
            string scanOre = ReadToolSource("ScanOreTool.cs");
            Assert.Contains("MineableRockOps.IsMineableOre(", scanOre);
            Assert.DoesNotContain("thing.def.mineable && thing.def.category == ThingCategory.Building", scanOre);
            Assert.Contains("rock_cells =", scanOre);
        }

        [Fact]
        public void ScanAreaTool_UsesScanAreaOps_AndNoTildeForOutOfBounds()
        {
            string scanArea = ReadToolSource("ScanAreaTool.cs");
            Assert.Contains("ScanAreaOps.SymbolFor(", scanArea);
            Assert.Contains("ScanAreaOps.Legend()", scanArea);
            Assert.DoesNotContain("sb.Append('~')", scanArea);
        }

        [Fact]
        public void AllTools_UseStandardShareAtLeast0p5_NotOld05()
        {
            var toolFiles = Directory.GetFiles(Path.Combine(SourceDir, "Tools"), "*.cs");
            Assert.NotEmpty(toolFiles);

            foreach (string file in toolFiles)
            {
                string content = File.ReadAllText(file);
                Assert.DoesNotContain("share_at_least_05", content);
            }

            string scanArea = ReadToolSource("ScanAreaTool.cs");
            Assert.Contains("share_at_least_0p5", scanArea);
        }

        [Fact]
        public void GetPawnsTool_CarriesTotalAndTruncated_AndPreservesCount()
        {
            string getPawns = ReadToolSource("GetPawnsTool.cs");
            Assert.Contains("total = compact.TotalCount", getPawns);
            Assert.Contains("truncated = compact.Truncated", getPawns);
            Assert.Contains("count = pawnsList.Count", getPawns);
            Assert.Contains("WorldSliceFormatters.CompactList(", getPawns);
        }

        [Fact]
        public void PowerSlice_UsedInBothTools_AndNoInlinePowerOnOutputCheck()
        {
            string getPower = ReadToolSource("GetPowerStatusTool.cs");
            string getSummary = ReadToolSource("GetColonySummaryTool.cs");

            Assert.Contains("PowerSliceOps.Summarize(", getPower);
            Assert.Contains("PowerSliceOps.Summarize(", getSummary);
            Assert.DoesNotContain("if (comp.PowerOn)", getPower);
        }

        [Fact]
        public void GetColonySummaryTool_UsesWorkPriorityFilterOps_AndPrioritiesMode_NoInlineThreeCheck()
        {
            string getSummary = ReadToolSource("GetColonySummaryTool.cs");

            Assert.Contains("WorkPriorityFilterOps.", getSummary);
            Assert.Contains("priorities_mode", getSummary);
            Assert.DoesNotContain("!= 3", getSummary);
        }

        [Fact]
        public void GetColonySummaryTool_UsesTimeSliceOps_AndDaysTotal()
        {
            string getSummary = ReadToolSource("GetColonySummaryTool.cs");

            Assert.Contains("TimeSliceOps.TicksToNextDay(", getSummary);
            Assert.Contains("days_total", getSummary);
        }

        [Fact]
        public void GetZoneAnalysisTool_UsesCompactList_AndCarriesTotalAndTruncatedKeys()
        {
            string zoneTool = ReadToolSource("GetZoneAnalysisTool.cs");

            Assert.Contains("WorldSliceFormatters.CompactList(", zoneTool);
            Assert.Contains("needs_hauling", zoneTool);
            Assert.Contains("items_total", zoneTool);
            Assert.Contains("items_truncated", zoneTool);
            Assert.Contains("blocked_cells_total", zoneTool);
            Assert.Contains("needs_hauling_truncated", zoneTool);
            Assert.Contains("unhaulable_total", zoneTool);
        }

        [Fact]
        public void GetZoneAnalysisTool_DoesNotDirectlySerializeRawAnalysisLists()
        {
            string zoneTool = ReadToolSource("GetZoneAnalysisTool.cs");

            // Verify none of the raw lists are piped directly into the response dict
            Assert.DoesNotContain("[\"items\"] = analysis.Items", zoneTool);
            Assert.DoesNotContain("[\"blocked_cells\"] = analysis.BlockedCells", zoneTool);
            Assert.DoesNotContain("[\"needs_hauling\"] = analysis.NeedsHauling", zoneTool);
            Assert.DoesNotContain("[\"unhaulable\"] = analysis.Unhaulable", zoneTool);

            // Verify compact slices are used for list assignments
            Assert.Contains("[\"items\"] = itemsCompact.Items", zoneTool);
            Assert.Contains("[\"blocked_cells\"] = blockedCompact.Items", zoneTool);
            Assert.Contains("[\"needs_hauling\"] = needsHaulingCompact.Items", zoneTool);
            Assert.Contains("[\"unhaulable\"] = unhaulableCompact.Items", zoneTool);
        }

        [Fact]
        public void GetThreatSummaryTool_UsesThreatOps_NoZeroFallback_AndCarriesPawnsOwned()
        {
            string threatTool = ReadToolSource("GetThreatSummaryTool.cs");

            Assert.Contains("ThreatOps.", threatTool);
            Assert.DoesNotContain("sumX / spawnedCount", threatTool);
            Assert.DoesNotContain("spawnedCount > 0", threatTool);

            // Verify no fallback to 0 in lord coordinate averaging logic
            foreach (string line in threatTool.Split('\n'))
            {
                if (line.Contains("sumX") || line.Contains("avgX") || line.Contains("spawnedCount"))
                {
                    Assert.DoesNotContain(": 0;", line);
                }
            }

            Assert.Contains("pawns_owned", threatTool);
            Assert.Contains("pawns_counted", threatTool);
            Assert.Contains("hostile_pawn_count_owned", threatTool);
        }

        [Fact]
        public void GetFarmingOverviewTool_NoLocalizedText_NoCatch_UsesFarmingOps()
        {
            string farmTool = ReadToolSource("GetFarmingOverviewTool.cs");

            // a) GetFarmingOverviewTool.cs does not contain the substrings not grow, cannot, GrowingQuadrumsDescription and does not contain the word catch
            Assert.DoesNotContain("not grow", farmTool, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("cannot", farmTool, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("GrowingQuadrumsDescription", farmTool);
            Assert.DoesNotContain("catch", farmTool);

            // b) GetFarmingOverviewTool.cs contains FarmingOps. and the blocker key
            Assert.Contains("FarmingOps.", farmTool);
            Assert.Contains("blocker", farmTool);
        }

        [Fact]
        public void FertilityOps_NoStepMultiplication_UsesCellMetricsOpsManhattan()
        {
            string fertilitySource = ReadToolSource("FertilityOps.cs");

            // c) FertilityOps.cs does not contain step * step and contains CellMetricsOps.Manhattan
            Assert.DoesNotContain("step * step", fertilitySource);
            Assert.Contains("CellMetricsOps.Manhattan", fertilitySource);
        }

        [Fact]
        public void ZoneAnalysisOps_And_PlanSiteOps_NoInlineChebyshevAbsPatterns()
        {
            string zoneSource = ReadToolSource("ZoneAnalysisOps.cs");
            string planSource = ReadToolSource("PlanSiteOps.cs");

            // d) neither Source/Tools/ZoneAnalysisOps.cs nor Source/Tools/PlanSiteOps.cs has Math.Max(Math.Abs( left
            Assert.DoesNotContain("Math.Max(Math.Abs(", zoneSource);
            Assert.DoesNotContain("Math.Max(Math.Abs(", planSource);

            Assert.Contains("CellMetricsOps.Chebyshev", zoneSource);
            Assert.Contains("CellMetricsOps.Chebyshev", planSource);
        }

        [Fact]
        public void GetPowerStatusTool_CarriesOffForcedTruncated_DocumentedInXml_NoDuplicateTotal()
        {
            string powerSource = ReadToolSource("GetPowerStatusTool.cs");

            // Additive honesty: off_forced_truncated flag present in response literal
            Assert.Contains("off_forced_truncated = offForcedList.Count < summary.OffForcedCount", powerSource);

            // off_forced_count already carries the full count; no duplicate off_forced_total field
            Assert.Contains("off_forced_count = summary.OffForcedCount", powerSource);
            Assert.DoesNotContain("off_forced_total", powerSource);

            // XML documentation captures that off_forced_count is the total and off_forced is a preview list
            Assert.Contains("off_forced_count represents the total count", powerSource);
            Assert.Contains("off_forced is a preview list", powerSource);
        }

        [Fact]
        public void GetZoneAnalysisTool_CarriesExplicitSortingAndDistanceMetrics_MatchingOps()
        {
            string zoneToolSource = ReadToolSource("GetZoneAnalysisTool.cs");
            string zoneOpsSource = ReadToolSource("ZoneAnalysisOps.cs");

            // Explicit distance & sorting metrics added additively in responseObj literal
            Assert.Contains("[\"distance_metric\"] = \"chebyshev\"", zoneToolSource);
            Assert.Contains("[\"items_sorted_by\"] = \"chebyshev_distance_to_rect_center\"", zoneToolSource);
            Assert.Contains("[\"needs_hauling_sorted_by\"] = \"chebyshev_distance_to_stockpile\"", zoneToolSource);
            Assert.Contains("[\"unhaulable_sorted_by\"] = \"chebyshev_distance_to_stockpile\"", zoneToolSource);
            Assert.Contains("[\"blocked_cells_sorted_by\"] = \"x_then_z\"", zoneToolSource);

            // Verify ZoneAnalysisOps implementation matches declared sorting semantics
            Assert.Contains("CellMetricsOps.Chebyshev(item.X, item.Z, centerX, centerZ)", zoneOpsSource);
            Assert.Contains("SortByStockpileDistance(haulCandidates, stockpileSet)", zoneOpsSource);
            Assert.Contains("SortByStockpileDistance(unhaulableItems, stockpileSet)", zoneOpsSource);
            Assert.Contains(".OrderBy(b => b.X)", zoneOpsSource);
            Assert.Contains(".ThenBy(b => b.Z)", zoneOpsSource);
        }

        [Fact]
        public void TerrainSurveyOps_CarriesManhattanDistanceMetric()
        {
            string surveyOpsSource = ReadToolSource("TerrainSurveyOps.cs");

            // Verify TerrainSurveyOps uses CellMetricsOps.Manhattan for both water and geyser calculations
            Assert.Contains("CellMetricsOps.Manhattan(x, z, cx, cz)", surveyOpsSource);
            Assert.DoesNotContain("CellMetricsOps.Chebyshev", surveyOpsSource);
        }

        [Fact]
        public void CellMetricsOps_ChebyshevVsManhattan_DivergeOnDiagonal()
        {
            // Point (0,0) to (3,4): dx = 3, dz = 4
            // Chebyshev (L-inf / 8-connected king moves): max(3, 4) = 4
            // Manhattan (L1 / 4-connected taxicab moves): 3 + 4 = 7
            int chebyshev = CellMetricsOps.Chebyshev(0, 0, 3, 4);
            int manhattan = CellMetricsOps.Manhattan(0, 0, 3, 4);

            Assert.Equal(4, chebyshev);
            Assert.Equal(7, manhattan);
            Assert.NotEqual(chebyshev, manhattan);
        }

        [Fact]
        public void ZoneAnalysisOps_SortOrders_MatchDeclaredMetricContracts()
        {
            // 1. Rect (0,0) to (10,10): Center is (5,5).
            // Item A at (5,6) -> Chebyshev dist = max(0, 1) = 1
            // Item B at (5,8) -> Chebyshev dist = max(0, 3) = 3
            // Item C at (1,1) -> Chebyshev dist = max(4, 4) = 4
            var items = new List<ZoneItemSnap>
            {
                new ZoneItemSnap { ThingId = 300, DefName = "ItemC", X = 1, Z = 1, Forbidden = false, Haulable = true },
                new ZoneItemSnap { ThingId = 100, DefName = "ItemA", X = 5, Z = 6, Forbidden = false, Haulable = true },
                new ZoneItemSnap { ThingId = 200, DefName = "ItemB", X = 5, Z = 8, Forbidden = false, Haulable = true },
                // Unhaulable items to verify unhaulable_sorted_by
                new ZoneItemSnap { ThingId = 500, DefName = "UnhaulFar", X = 2, Z = 4, Forbidden = false, Haulable = false },
                new ZoneItemSnap { ThingId = 400, DefName = "UnhaulNear", X = 1, Z = 2, Forbidden = false, Haulable = false }
            };

            // Stockpile at (0,0)
            var stockpiles = new List<IntVec> { new IntVec(0, 0) };

            // Blocked cells to verify blocked_cells_sorted_by = "x_then_z"
            var blockedCells = new List<BlockedCellSnap>
            {
                new BlockedCellSnap { X = 5, Z = 2, OccupiedDefName = "Wall" },
                new BlockedCellSnap { X = 2, Z = 9, OccupiedDefName = "Tree" },
                new BlockedCellSnap { X = 2, Z = 1, OccupiedDefName = "Rock" }
            };

            var input = new ZoneAnalysisInput
            {
                X1 = 0,
                Z1 = 0,
                X2 = 10,
                Z2 = 10,
                Items = items,
                StockpileCells = stockpiles,
                BlockedCells = blockedCells
            };

            var result = ZoneAnalysisOps.Analyze(input);

            // A) items_sorted_by = 'chebyshev_distance_to_rect_center'
            // Distances to (5,5):
            // ItemA (5,6): max(0, 1) = 1
            // UnhaulNear (1,2): max(4, 3) = 4, ThingId 400
            // ItemC (1,1): max(4, 4) = 4, ThingId 300 -> tie-breaker ThingId 300 before 400
            // UnhaulFar (2,4): max(3, 1) = 3
            // ItemB (5,8): max(0, 3) = 3, ThingId 200
            // Distance 1: ItemA (100)
            // Distance 3: ItemB (200), UnhaulFar (500)
            // Distance 4: ItemC (300), UnhaulNear (400)
            Assert.Equal(100, result.Items[0].ThingId);
            Assert.Equal(200, result.Items[1].ThingId);
            Assert.Equal(500, result.Items[2].ThingId);
            Assert.Equal(300, result.Items[3].ThingId);
            Assert.Equal(400, result.Items[4].ThingId);

            // B) needs_hauling_sorted_by = 'chebyshev_distance_to_stockpile'
            // Stockpile at (0,0):
            // ItemA at (5,6) -> max(5, 6) = 6
            // ItemB at (5,8) -> max(5, 8) = 8
            // ItemC at (1,1) -> max(1, 1) = 1
            // Sorted: ItemC (1), ItemA (6), ItemB (8)
            Assert.Equal(3, result.NeedsHauling.Count);
            Assert.Equal(300, result.NeedsHauling[0].ThingId); // dist 1
            Assert.Equal(100, result.NeedsHauling[1].ThingId); // dist 6
            Assert.Equal(200, result.NeedsHauling[2].ThingId); // dist 8

            // C) unhaulable_sorted_by = 'chebyshev_distance_to_stockpile'
            // Stockpile at (0,0):
            // UnhaulNear at (1,2) -> max(1, 2) = 2
            // UnhaulFar at (2,4) -> max(2, 4) = 4
            // Sorted: UnhaulNear (dist 2), UnhaulFar (dist 4)
            Assert.Equal(2, result.Unhaulable.Count);
            Assert.Equal(400, result.Unhaulable[0].ThingId); // dist 2
            Assert.Equal(500, result.Unhaulable[1].ThingId); // dist 4

            // D) blocked_cells_sorted_by = 'x_then_z'
            // Inputs: (5,2), (2,9), (2,1)
            // Sorted: (2,1), (2,9), (5,2)
            Assert.Equal(3, result.BlockedCells.Count);
            Assert.Equal(2, result.BlockedCells[0].X);
            Assert.Equal(1, result.BlockedCells[0].Z);
            Assert.Equal(2, result.BlockedCells[1].X);
            Assert.Equal(9, result.BlockedCells[1].Z);
            Assert.Equal(5, result.BlockedCells[2].X);
            Assert.Equal(2, result.BlockedCells[2].Z);
        }
    }
}
