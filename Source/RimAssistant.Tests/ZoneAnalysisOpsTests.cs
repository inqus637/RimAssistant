using System;
using System.Collections.Generic;
using RimAssistant.Tools;
using Xunit;

namespace RimAssistant.Tests
{
    public class ZoneAnalysisOpsTests
    {
        [Fact]
        public void Analyze_FullCoverage_CellsCoveredEqualsCellsTotal()
        {
            // Rect (0,0) to (2,2) -> 3 x 3 = 9 cells
            var stockpiles = new List<IntVec>();
            for (int x = 0; x <= 2; x++)
            {
                for (int z = 0; z <= 2; z++)
                {
                    stockpiles.Add(new IntVec(x, z));
                }
            }

            var input = new ZoneAnalysisInput
            {
                X1 = 0,
                Z1 = 0,
                X2 = 2,
                Z2 = 2,
                StockpileCells = stockpiles
            };

            var result = ZoneAnalysisOps.Analyze(input);

            Assert.Equal(9, result.CellsTotal);
            Assert.Equal(9, result.CellsCoveredByStockpile);
            Assert.Equal(0, result.CellsUncovered);
            Assert.Equal(0, result.NearestStockpileDistance);
        }

        [Fact]
        public void Analyze_PartialCoverage_CountsAccurate()
        {
            // Rect (0,0) to (2,2) -> 9 cells total.
            // Stockpile covers (0,0), (0,1), (0,2), (1,1) -> 4 cells.
            var stockpiles = new List<IntVec>
            {
                new IntVec(0, 0),
                new IntVec(0, 1),
                new IntVec(0, 2),
                new IntVec(1, 1),
                new IntVec(50, 50) // outside rect
            };

            var input = new ZoneAnalysisInput
            {
                X1 = 0,
                Z1 = 0,
                X2 = 2,
                Z2 = 2,
                StockpileCells = stockpiles
            };

            var result = ZoneAnalysisOps.Analyze(input);

            Assert.Equal(9, result.CellsTotal);
            Assert.Equal(4, result.CellsCoveredByStockpile);
            Assert.Equal(5, result.CellsUncovered);
            Assert.Equal(0, result.NearestStockpileDistance);
        }

        [Fact]
        public void Analyze_ZeroCoverage_AllCellsUncovered()
        {
            // Rect (0,0) to (2,2) -> 9 cells total.
            // Stockpile exists at (10,10) and (10,11), completely outside rect.
            var stockpiles = new List<IntVec>
            {
                new IntVec(10, 10),
                new IntVec(10, 11)
            };

            var input = new ZoneAnalysisInput
            {
                X1 = 0,
                Z1 = 0,
                X2 = 2,
                Z2 = 2,
                StockpileCells = stockpiles
            };

            var result = ZoneAnalysisOps.Analyze(input);

            Assert.Equal(9, result.CellsTotal);
            Assert.Equal(0, result.CellsCoveredByStockpile);
            Assert.Equal(9, result.CellsUncovered);
            // Nearest cell in rect is (2,2). Distance to (10,10) is max(8, 8) = 8.
            Assert.Equal(8, result.NearestStockpileDistance);
        }

        [Fact]
        public void Analyze_ForbiddenCount_CountsForbiddenItemsOnly()
        {
            var items = new List<ZoneItemSnap>
            {
                new ZoneItemSnap { ThingId = 1, DefName = "WoodLog", Forbidden = true },
                new ZoneItemSnap { ThingId = 2, DefName = "Steel", Forbidden = false },
                new ZoneItemSnap { ThingId = 3, DefName = "MealSimple", Forbidden = true },
                new ZoneItemSnap { ThingId = 4, DefName = "Silver", Forbidden = false },
                new ZoneItemSnap { ThingId = 5, DefName = "Gold", Forbidden = true }
            };

            var input = new ZoneAnalysisInput
            {
                X1 = 0,
                Z1 = 0,
                X2 = 5,
                Z2 = 5,
                Items = items
            };

            var result = ZoneAnalysisOps.Analyze(input);

            Assert.Equal(3, result.ForbiddenCount);
            Assert.Equal(5, result.Items.Count);
        }

        [Fact]
        public void Analyze_UnhaulableFilter_ExcludesForbiddenItems()
        {
            var items = new List<ZoneItemSnap>
            {
                new ZoneItemSnap { ThingId = 10, DefName = "WoodLog", Forbidden = true, Haulable = true, X = 5, Z = 5 },
                new ZoneItemSnap { ThingId = 20, DefName = "Steel", Forbidden = false, Haulable = true, X = 5, Z = 6 }
            };

            var input = new ZoneAnalysisInput
            {
                X1 = 0,
                Z1 = 0,
                X2 = 10,
                Z2 = 10,
                Items = items,
                StockpileCells = new List<IntVec> { new IntVec(0, 0) }
            };

            var result = ZoneAnalysisOps.Analyze(input);

            Assert.Single(result.NeedsHauling);
            Assert.Equal(20, result.NeedsHauling[0].ThingId);
            Assert.Same(result.NeedsHauling, result.HaulCandidates);
            Assert.Empty(result.Unhaulable);
        }

        [Fact]
        public void Analyze_UnhaulableFilter_ExcludesNonHaulableItems()
        {
            var items = new List<ZoneItemSnap>
            {
                new ZoneItemSnap { ThingId = 10, DefName = "Plant_Potato", Forbidden = false, Haulable = false, X = 5, Z = 5 },
                new ZoneItemSnap { ThingId = 20, DefName = "RawPotatoes", Forbidden = false, Haulable = true, X = 5, Z = 6 }
            };

            var input = new ZoneAnalysisInput
            {
                X1 = 0,
                Z1 = 0,
                X2 = 10,
                Z2 = 10,
                Items = items,
                StockpileCells = new List<IntVec> { new IntVec(0, 0) }
            };

            var result = ZoneAnalysisOps.Analyze(input);

            Assert.Single(result.NeedsHauling);
            Assert.Equal(20, result.NeedsHauling[0].ThingId);
            Assert.Single(result.Unhaulable);
            Assert.Equal(10, result.Unhaulable[0].ThingId);
        }

        [Fact]
        public void Analyze_UnhaulableFilter_ExcludesItemsInsideStockpile()
        {
            // Stockpile at (1, 1). Item on (1, 1) is already in stockpile -> excluded from NeedsHauling candidates.
            var items = new List<ZoneItemSnap>
            {
                new ZoneItemSnap { ThingId = 10, DefName = "Steel", Forbidden = false, Haulable = true, X = 1, Z = 1 },
                new ZoneItemSnap { ThingId = 20, DefName = "Steel", Forbidden = false, Haulable = true, X = 2, Z = 2 }
            };

            var input = new ZoneAnalysisInput
            {
                X1 = 0,
                Z1 = 0,
                X2 = 5,
                Z2 = 5,
                Items = items,
                StockpileCells = new List<IntVec> { new IntVec(1, 1) }
            };

            var result = ZoneAnalysisOps.Analyze(input);

            Assert.Single(result.NeedsHauling);
            Assert.Equal(20, result.NeedsHauling[0].ThingId);
            Assert.Empty(result.Unhaulable);
        }

        [Fact]
        public void Analyze_UnhaulableSort_SortsByDistanceToNearestStockpileWithThingIdTieBreaker()
        {
            // Stockpile at (0, 0)
            // Item A at (5, 0) -> dist = 5, ThingId = 10
            // Item B at (2, 0) -> dist = 2, ThingId = 20
            // Item C at (2, 2) -> dist = 2, ThingId = 5
            // Item D at (0, 2) -> dist = 2, ThingId = 30
            var items = new List<ZoneItemSnap>
            {
                new ZoneItemSnap { ThingId = 10, DefName = "ItemA", Forbidden = false, Haulable = true, X = 5, Z = 0 },
                new ZoneItemSnap { ThingId = 20, DefName = "ItemB", Forbidden = false, Haulable = true, X = 2, Z = 0 },
                new ZoneItemSnap { ThingId = 5, DefName = "ItemC", Forbidden = false, Haulable = true, X = 2, Z = 2 },
                new ZoneItemSnap { ThingId = 30, DefName = "ItemD", Forbidden = false, Haulable = true, X = 0, Z = 2 }
            };

            var input = new ZoneAnalysisInput
            {
                X1 = 0,
                Z1 = 0,
                X2 = 10,
                Z2 = 10,
                Items = items,
                StockpileCells = new List<IntVec> { new IntVec(0, 0) }
            };

            var result = ZoneAnalysisOps.Analyze(input);

            Assert.Equal(4, result.NeedsHauling.Count);
            // Distance 2 group: ties broken by ThingId ASC (5, 20, 30)
            Assert.Equal(5, result.NeedsHauling[0].ThingId);
            Assert.Equal(20, result.NeedsHauling[1].ThingId);
            Assert.Equal(30, result.NeedsHauling[2].ThingId);
            // Distance 5:
            Assert.Equal(10, result.NeedsHauling[3].ThingId);
        }

        [Fact]
        public void Analyze_UnhaulableSort_NoStockpiles_KeepsCandidatesSortedByThingId()
        {
            var items = new List<ZoneItemSnap>
            {
                new ZoneItemSnap { ThingId = 40, DefName = "Wood", Forbidden = false, Haulable = true, X = 1, Z = 1 },
                new ZoneItemSnap { ThingId = 15, DefName = "Steel", Forbidden = false, Haulable = true, X = 2, Z = 2 },
                new ZoneItemSnap { ThingId = 25, DefName = "Gold", Forbidden = false, Haulable = true, X = 3, Z = 3 }
            };

            var input = new ZoneAnalysisInput
            {
                X1 = 0,
                Z1 = 0,
                X2 = 10,
                Z2 = 10,
                Items = items,
                StockpileCells = new List<IntVec>() // no stockpiles
            };

            var result = ZoneAnalysisOps.Analyze(input);

            Assert.Equal(3, result.NeedsHauling.Count);
            Assert.Equal(15, result.NeedsHauling[0].ThingId);
            Assert.Equal(25, result.NeedsHauling[1].ThingId);
            Assert.Equal(40, result.NeedsHauling[2].ThingId);
        }

        [Fact]
        public void Analyze_ItemsSort_SortsByDistanceToRectCenterWithThingIdTieBreaker()
        {
            // Rect (0, 0) to (4, 4) -> Center is (2, 2)
            // Item 1 at (2, 2) -> dist = 0, ThingId = 100
            // Item 2 at (2, 3) -> dist = 1, ThingId = 50
            // Item 3 at (3, 3) -> dist = 1, ThingId = 20
            // Item 4 at (0, 0) -> dist = 2, ThingId = 10
            var items = new List<ZoneItemSnap>
            {
                new ZoneItemSnap { ThingId = 10, DefName = "Corner", X = 0, Z = 0 },
                new ZoneItemSnap { ThingId = 50, DefName = "NearCenter1", X = 2, Z = 3 },
                new ZoneItemSnap { ThingId = 20, DefName = "NearCenter2", X = 3, Z = 3 },
                new ZoneItemSnap { ThingId = 100, DefName = "ExactCenter", X = 2, Z = 2 }
            };

            var input = new ZoneAnalysisInput
            {
                X1 = 0,
                Z1 = 0,
                X2 = 4,
                Z2 = 4,
                Items = items
            };

            var result = ZoneAnalysisOps.Analyze(input);

            Assert.Equal(4, result.Items.Count);
            Assert.Equal(100, result.Items[0].ThingId); // dist 0
            Assert.Equal(20, result.Items[1].ThingId);  // dist 1, ThingId 20
            Assert.Equal(50, result.Items[2].ThingId);  // dist 1, ThingId 50
            Assert.Equal(10, result.Items[3].ThingId);  // dist 2
        }

        [Fact]
        public void Analyze_BlockedCellsSort_SortsByXAscThenZAsc()
        {
            var blocked = new List<BlockedCellSnap>
            {
                new BlockedCellSnap { X = 5, Z = 2, OccupiedDefName = "Wall" },
                new BlockedCellSnap { X = 2, Z = 9, OccupiedDefName = "Tree" },
                new BlockedCellSnap { X = 2, Z = 1, OccupiedDefName = "Rock" },
                new BlockedCellSnap { X = 5, Z = 1, OccupiedDefName = "Door" }
            };

            var input = new ZoneAnalysisInput
            {
                X1 = 0,
                Z1 = 0,
                X2 = 10,
                Z2 = 10,
                BlockedCells = blocked
            };

            var result = ZoneAnalysisOps.Analyze(input);

            Assert.Equal(4, result.BlockedCells.Count);
            Assert.Equal(2, result.BlockedCells[0].X);
            Assert.Equal(1, result.BlockedCells[0].Z);
            Assert.Equal("Rock", result.BlockedCells[0].OccupiedDefName);

            Assert.Equal(2, result.BlockedCells[1].X);
            Assert.Equal(9, result.BlockedCells[1].Z);
            Assert.Equal("Tree", result.BlockedCells[1].OccupiedDefName);

            Assert.Equal(5, result.BlockedCells[2].X);
            Assert.Equal(1, result.BlockedCells[2].Z);
            Assert.Equal("Door", result.BlockedCells[2].OccupiedDefName);

            Assert.Equal(5, result.BlockedCells[3].X);
            Assert.Equal(2, result.BlockedCells[3].Z);
            Assert.Equal("Wall", result.BlockedCells[3].OccupiedDefName);
        }

        [Fact]
        public void Analyze_InvertedRect_NormalizesCoordinatesAndProducesSameCounts()
        {
            var stockpiles = new List<IntVec>
            {
                new IntVec(1, 1),
                new IntVec(2, 2)
            };

            var regularInput = new ZoneAnalysisInput
            {
                X1 = 0,
                Z1 = 0,
                X2 = 3,
                Z2 = 3,
                StockpileCells = stockpiles
            };

            var invertedInput = new ZoneAnalysisInput
            {
                X1 = 3,
                Z1 = 3,
                X2 = 0,
                Z2 = 0,
                StockpileCells = stockpiles
            };

            var regResult = ZoneAnalysisOps.Analyze(regularInput);
            var invResult = ZoneAnalysisOps.Analyze(invertedInput);

            Assert.Equal(16, regResult.CellsTotal);
            Assert.Equal(regResult.CellsTotal, invResult.CellsTotal);
            Assert.Equal(regResult.CellsCoveredByStockpile, invResult.CellsCoveredByStockpile);
            Assert.Equal(regResult.CellsUncovered, invResult.CellsUncovered);
            Assert.Equal(regResult.NearestStockpileDistance, invResult.NearestStockpileDistance);
        }

        [Fact]
        public void Analyze_NullInput_ReturnsSafeEmptyResultWithoutThrowing()
        {
            var result = ZoneAnalysisOps.Analyze(null);

            Assert.NotNull(result);
            Assert.NotNull(result.Items);
            Assert.Empty(result.Items);
            Assert.NotNull(result.NeedsHauling);
            Assert.Empty(result.NeedsHauling);
            Assert.NotNull(result.Unhaulable);
            Assert.Empty(result.Unhaulable);
            Assert.NotNull(result.HaulCandidates);
            Assert.Empty(result.HaulCandidates);
            Assert.NotNull(result.BlockedCells);
            Assert.Empty(result.BlockedCells);
            Assert.Equal(0, result.ForbiddenCount);
            Assert.Equal(0, result.CellsTotal);
            Assert.Equal(0, result.CellsCoveredByStockpile);
            Assert.Equal(0, result.CellsUncovered);
            Assert.Equal(-1, result.NearestStockpileDistance);
        }

        [Fact]
        public void Analyze_EmptyLists_ReturnsSafeResultWithoutThrowing()
        {
            var input = new ZoneAnalysisInput
            {
                X1 = 5,
                Z1 = 5,
                X2 = 6,
                Z2 = 6,
                Items = null,
                BlockedCells = null,
                StockpileCells = null
            };

            var result = ZoneAnalysisOps.Analyze(input);

            Assert.NotNull(result);
            Assert.Empty(result.Items);
            Assert.Empty(result.NeedsHauling);
            Assert.Empty(result.Unhaulable);
            Assert.Empty(result.HaulCandidates);
            Assert.Empty(result.BlockedCells);
            Assert.Equal(0, result.ForbiddenCount);
            Assert.Equal(4, result.CellsTotal);
            Assert.Equal(0, result.CellsCoveredByStockpile);
            Assert.Equal(4, result.CellsUncovered);
            Assert.Equal(-1, result.NearestStockpileDistance);
        }

        [Fact]
        public void Analyze_SeparationOfNeedsHaulingAndUnhaulable()
        {
            // 4 items:
            // 1) Haulable, not forbidden, outside stockpile -> NeedsHauling & HaulCandidates
            // 2) Haulable, forbidden, outside stockpile -> neither NeedsHauling nor Unhaulable
            // 3) Non-haulable, not forbidden, outside stockpile -> Unhaulable
            // 4) Non-haulable, inside stockpile -> neither (in stockpile)
            var items = new List<ZoneItemSnap>
            {
                new ZoneItemSnap { ThingId = 1, DefName = "Steel", Forbidden = false, Haulable = true, X = 3, Z = 3 },
                new ZoneItemSnap { ThingId = 2, DefName = "Gold", Forbidden = true, Haulable = true, X = 4, Z = 4 },
                new ZoneItemSnap { ThingId = 3, DefName = "RockRubble", Forbidden = false, Haulable = false, X = 5, Z = 5 },
                new ZoneItemSnap { ThingId = 4, DefName = "SteamGeyser", Forbidden = false, Haulable = false, X = 0, Z = 0 }
            };

            var input = new ZoneAnalysisInput
            {
                X1 = 0,
                Z1 = 0,
                X2 = 10,
                Z2 = 10,
                Items = items,
                StockpileCells = new List<IntVec> { new IntVec(0, 0) }
            };

            var result = ZoneAnalysisOps.Analyze(input);

            // NeedsHauling & HaulCandidates contain only ThingId 1
            Assert.Single(result.NeedsHauling);
            Assert.Equal(1, result.NeedsHauling[0].ThingId);
            Assert.Same(result.NeedsHauling, result.HaulCandidates);

            // Unhaulable contains only ThingId 3 (outside stockpile, Haulable == false)
            Assert.Single(result.Unhaulable);
            Assert.Equal(3, result.Unhaulable[0].ThingId);

            // ThingId 2 (forbidden) is in neither
            Assert.DoesNotContain(result.NeedsHauling, i => i.ThingId == 2);
            Assert.DoesNotContain(result.Unhaulable, i => i.ThingId == 2);

            // ThingId 4 (inside stockpile) is in neither
            Assert.DoesNotContain(result.NeedsHauling, i => i.ThingId == 4);
            Assert.DoesNotContain(result.Unhaulable, i => i.ThingId == 4);
        }

        [Fact]
        public void Analyze_UnhaulableSorting_DistanceAndTieBreakers()
        {
            var items = new List<ZoneItemSnap>
            {
                new ZoneItemSnap { ThingId = 50, DefName = "ChunkA", Forbidden = false, Haulable = false, X = 5, Z = 0 },
                new ZoneItemSnap { ThingId = 20, DefName = "ChunkB", Forbidden = false, Haulable = false, X = 2, Z = 0 },
                new ZoneItemSnap { ThingId = 10, DefName = "ChunkC", Forbidden = false, Haulable = false, X = 2, Z = 2 }
            };

            var input = new ZoneAnalysisInput
            {
                X1 = 0,
                Z1 = 0,
                X2 = 10,
                Z2 = 10,
                Items = items,
                StockpileCells = new List<IntVec> { new IntVec(0, 0) }
            };

            var result = ZoneAnalysisOps.Analyze(input);

            Assert.Equal(3, result.Unhaulable.Count);
            // Distance 2: ties broken by ThingId ASC (10, 20)
            Assert.Equal(10, result.Unhaulable[0].ThingId);
            Assert.Equal(20, result.Unhaulable[1].ThingId);
            // Distance 5:
            Assert.Equal(50, result.Unhaulable[2].ThingId);
        }

        [Fact]
        public void Analyze_NearestStockpileDistance_NoStockpiles_ReturnsMinusOne()
        {
            var input = new ZoneAnalysisInput
            {
                X1 = 1,
                Z1 = 1,
                X2 = 2,
                Z2 = 2,
                StockpileCells = new List<IntVec>()
            };

            var result = ZoneAnalysisOps.Analyze(input);

            Assert.Equal(-1, result.NearestStockpileDistance);
        }

        [Fact]
        public void Analyze_NearestStockpileDistance_ControlRectAndStockpile_ReturnsExactDistance()
        {
            // Control sample from requirement specification:
            // rect (0,0)-(1,1), stockpile (4,2) -> Chebyshev distance is 3
            var input = new ZoneAnalysisInput
            {
                X1 = 0,
                Z1 = 0,
                X2 = 1,
                Z2 = 1,
                StockpileCells = new List<IntVec>
                {
                    new IntVec(4, 2)
                }
            };

            var result = ZoneAnalysisOps.Analyze(input);

            Assert.Equal(3, result.NearestStockpileDistance);
        }

        [Fact]
        public void Analyze_DuplicateStockpileCells_HandledCorrectlyWithoutDoubleCounting()
        {
            // Rect (0,0)-(2,2) -> 9 cells
            // Stockpile with duplicates at (1,1)
            var input = new ZoneAnalysisInput
            {
                X1 = 0,
                Z1 = 0,
                X2 = 2,
                Z2 = 2,
                StockpileCells = new List<IntVec>
                {
                    new IntVec(1, 1),
                    new IntVec(1, 1),
                    new IntVec(1, 1),
                    new IntVec(4, 4),
                    new IntVec(4, 4)
                }
            };

            var result = ZoneAnalysisOps.Analyze(input);

            Assert.Equal(9, result.CellsTotal);
            Assert.Equal(1, result.CellsCoveredByStockpile);
            Assert.Equal(8, result.CellsUncovered);
            Assert.Equal(0, result.NearestStockpileDistance); // (1,1) is inside rect
        }
    }
}
