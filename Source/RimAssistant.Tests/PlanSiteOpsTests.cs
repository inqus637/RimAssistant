using System;
using System.Collections.Generic;
using RimAssistant.Tools;
using Xunit;

namespace RimAssistant.Tests
{
    public class PlanSiteOpsTests
    {
        [Fact]
        public void ScoreSpotOnSamples_RectOverGrowingZone_IsBlocked()
        {
            // (a) rect over a growing zone → blocked
            var growingZones = new List<ZoneConflictOps.ZoneSample>
            {
                new ZoneConflictOps.ZoneSample
                {
                    ZoneType = "Zone_Growing",
                    Label = "Rice field",
                    MinX = 10,
                    MinZ = 10,
                    MaxX = 15,
                    MaxZ = 15,
                    Cells = new List<(int X, int Z)> { (10, 10), (10, 11), (11, 10), (11, 11) }
                }
            };
            var cells = new Dictionary<(int, int), PlanSiteOps.CellKind>();

            // Rect [10..12, 10..12] intersects with growing zone cells (10, 10), (10, 11), (11, 10), (11, 11)
            var (score, reasons, blocked) = PlanSiteOps.ScoreSpotOnSamples(
                10, 10, 12, 12,
                cells,
                growingZones,
                homeCenter: (0, 0),
                nearestStockpileCenter: null);

            Assert.True(blocked);
            Assert.Contains(reasons, r => r.Contains("farm"));
        }

        [Fact]
        public void ScoreSpotOnSamples_RockShareOver25Percent_IsBlocked()
        {
            // (b) rect with rock>25% → blocked
            // 2x2 = 4 cells. 2 rocks = 50% > 25%
            var cells = new Dictionary<(int, int), PlanSiteOps.CellKind>
            {
                [(0, 0)] = PlanSiteOps.CellKind.Rock,
                [(0, 1)] = PlanSiteOps.CellKind.Rock,
                [(1, 0)] = PlanSiteOps.CellKind.Empty,
                [(1, 1)] = PlanSiteOps.CellKind.Empty
            };

            var (score, reasons, blocked) = PlanSiteOps.ScoreSpotOnSamples(
                0, 0, 1, 1,
                cells,
                growingZones: null,
                homeCenter: (0, 0),
                nearestStockpileCenter: null);

            Assert.True(blocked);
            Assert.Contains(reasons, r => r.Contains("rocks"));
        }

        [Fact]
        public void ScoreSpotOnSamples_CloserToHomeCenter_HasHigherScore()
        {
            // (c) candidate closer to the home center has a higher score than the far one
            var cells = new Dictionary<(int, int), PlanSiteOps.CellKind>();
            (int x, int z) homeCenter = (0, 0);

            // Near spot: center at (2, 2) -> Chebyshev dist = 2 -> score = -2
            var near = PlanSiteOps.ScoreSpotOnSamples(1, 1, 3, 3, cells, null, homeCenter, null);

            // Far spot: center at (20, 20) -> Chebyshev dist = 20 -> score = -20
            var far = PlanSiteOps.ScoreSpotOnSamples(19, 19, 21, 21, cells, null, homeCenter, null);

            Assert.False(near.blocked);
            Assert.False(far.blocked);
            Assert.True(near.score > far.score, $"Near score {near.score} should be > Far score {far.score}");
        }

        [Fact]
        public void ScoreSpotOnSamples_AdjacencyBonus_WithStockpileIsHigherThanWithout()
        {
            // (d) adjacency bonus: rect with nearestStockpileCenter<=15 scores higher than the same without a stockpile
            var cells = new Dictionary<(int, int), PlanSiteOps.CellKind>();
            (int x, int z) homeCenter = (0, 0);
            (int x, int z) stockpileCenter = (5, 5); // rect center at (2, 2), dist to stockpile = 3 <= 15

            var withStockpile = PlanSiteOps.ScoreSpotOnSamples(1, 1, 3, 3, cells, null, homeCenter, stockpileCenter);
            var withoutStockpile = PlanSiteOps.ScoreSpotOnSamples(1, 1, 3, 3, cells, null, homeCenter, null);

            Assert.False(withStockpile.blocked);
            Assert.False(withoutStockpile.blocked);
            Assert.Equal(2.0, withStockpile.score - withoutStockpile.score, precision: 3);
            Assert.Contains(withStockpile.reasons, r => r.Contains("stockpile"));
        }

        [Fact]
        public void GenerateRectCandidates_StaysWithinRadius_AndDeterministicOrder()
        {
            // (e) GenerateRectCandidates stays within radius, deterministic order
            int cx = 50;
            int cz = 50;
            int w = 12;
            int h = 8;
            int radius = 24;
            int step = 6;

            var candidates1 = PlanSiteOps.GenerateRectCandidates(cx, cz, w, h, radius, step);
            var candidates2 = PlanSiteOps.GenerateRectCandidates(cx, cz, w, h, radius, step);

            Assert.NotEmpty(candidates1);
            Assert.Equal(candidates1.Count, candidates2.Count);

            for (int i = 0; i < candidates1.Count; i++)
            {
                var c1 = candidates1[i];
                var c2 = candidates2[i];

                Assert.Equal(c1, c2); // Deterministic order

                // Every cell of the candidate rect must stay within radius of (cx, cz)
                Assert.True(c1.minX >= cx - radius, $"minX {c1.minX} < {cx - radius}");
                Assert.True(c1.minX + c1.w - 1 <= cx + radius, $"maxX {c1.minX + c1.w - 1} > {cx + radius}");
                Assert.True(c1.minZ >= cz - radius, $"minZ {c1.minZ} < {cz - radius}");
                Assert.True(c1.minZ + c1.h - 1 <= cz + radius, $"maxZ {c1.minZ + c1.h - 1} > {cz + radius}");
            }
        }

        [Fact]
        public void ScoreSpotOnSamples_BuildingCells_BlocksAndPenalizesScore()
        {
            // Candidate rect [5..8, 5..8] (4x4 = 16 cells)
            // Baseline: no buildings
            var emptyCells = new Dictionary<(int, int), PlanSiteOps.CellKind>();
            var baseline = PlanSiteOps.ScoreSpotOnSamples(
                5, 5, 8, 8,
                emptyCells,
                growingZones: null,
                homeCenter: (0, 0),
                nearestStockpileCenter: null);

            Assert.False(baseline.blocked);
            Assert.DoesNotContain(baseline.reasons, r => r.Contains("buildings"));

            // Same rect with CellKind.Building in 2 cells
            var buildingCells = new Dictionary<(int, int), PlanSiteOps.CellKind>
            {
                [(5, 5)] = PlanSiteOps.CellKind.Building,
                [(6, 6)] = PlanSiteOps.CellKind.Building
            };

            var withBuildings = PlanSiteOps.ScoreSpotOnSamples(
                5, 5, 8, 8,
                buildingCells,
                growingZones: null,
                homeCenter: (0, 0),
                nearestStockpileCenter: null);

            Assert.True(withBuildings.blocked);
            Assert.True(withBuildings.score < baseline.score);
            Assert.Equal(12.0, baseline.score - withBuildings.score, precision: 3); // 2 cells * 6.0 penalty = 12.0
            Assert.Contains(withBuildings.reasons, r => r.Contains("buildings"));
            Assert.Contains(withBuildings.reasons, r => r.Contains("2 cells"));
        }
    }
}
