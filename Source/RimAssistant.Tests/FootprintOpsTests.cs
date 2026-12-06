using System;
using System.Collections.Generic;
using RimAssistant.Construction;
using Xunit;

namespace RimAssistant.Tests
{
    public class FootprintOpsTests
    {
        // 1) 1x1 at any rot -> exactly the anchor cell
        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        [InlineData(4)] // rotInt & 3 -> 0
        [InlineData(-1)] // rotInt & 3 -> 3
        public void CellsFor_1x1_AnyRot_ReturnsExactlyAnchorCell(int rot)
        {
            var cells = FootprintOps.CellsFor(1, 1, 50, 60, rot);
            Assert.Single(cells);
            Assert.Equal(50, cells[0].X);
            Assert.Equal(60, cells[0].Z);

            var rect = FootprintOps.RectFor(1, 1, 50, 60, rot);
            Assert.Equal(50, rect.MinX);
            Assert.Equal(60, rect.MinZ);
            Assert.Equal(1, rect.Width);
            Assert.Equal(1, rect.Height);
            Assert.Equal(50, rect.MaxX);
            Assert.Equal(60, rect.MaxZ);
        }

        // 2) 1x2 rot North (anchor = bottom cell) -> {(x,z),(x,z+1)}
        [Fact]
        public void CellsFor_1x2_North_ReturnsAnchorAndAbove()
        {
            var cells = FootprintOps.CellsFor(1, 2, 10, 20, 0); // North = 0
            Assert.Equal(2, cells.Count);
            Assert.Equal(new FootprintCell(10, 20), cells[0]);
            Assert.Equal(new FootprintCell(10, 21), cells[1]);
        }

        // 3) 1x2 rot South (anchor = top cell) -> {(x,z-1),(x,z)}
        [Fact]
        public void CellsFor_1x2_South_ReturnsBelowAndAnchor()
        {
            var cells = FootprintOps.CellsFor(1, 2, 10, 20, 2); // South = 2
            Assert.Equal(2, cells.Count);
            Assert.Equal(new FootprintCell(10, 19), cells[0]);
            Assert.Equal(new FootprintCell(10, 20), cells[1]);
        }

        // 4) separately pin the live Bed case: CellsFor(1,2,114,122,SouthInt) == {(114,121),(114,122)}
        [Fact]
        public void CellsFor_Bed1x2_SouthAt114_122_MatchesLiveRunEdifices()
        {
            const int southInt = 2;
            var cells = FootprintOps.CellsFor(1, 2, 114, 122, southInt);
            Assert.Equal(2, cells.Count);
            Assert.Equal(114, cells[0].X);
            Assert.Equal(121, cells[0].Z);
            Assert.Equal(114, cells[1].X);
            Assert.Equal(122, cells[1].Z);
        }

        // 5) 2x2 rot North -> {(x,z),(x+1,z),(x,z+1),(x+1,z+1)}
        [Fact]
        public void CellsFor_2x2_North_ReturnsStandardBox()
        {
            var cells = FootprintOps.CellsFor(2, 2, 10, 20, 0);
            Assert.Equal(4, cells.Count);
            Assert.Equal(new FootprintCell(10, 20), cells[0]);
            Assert.Equal(new FootprintCell(11, 20), cells[1]);
            Assert.Equal(new FootprintCell(10, 21), cells[2]);
            Assert.Equal(new FootprintCell(11, 21), cells[3]);
        }

        // 6) 2x2 rot South -> offset (-1,-1) on both even axes
        [Fact]
        public void CellsFor_2x2_South_ShiftsMinusOneBothAxes()
        {
            var cells = FootprintOps.CellsFor(2, 2, 10, 20, 2);
            Assert.Equal(4, cells.Count);
            Assert.Equal(new FootprintCell(9, 19), cells[0]);
            Assert.Equal(new FootprintCell(10, 19), cells[1]);
            Assert.Equal(new FootprintCell(9, 20), cells[2]);
            Assert.Equal(new FootprintCell(10, 20), cells[3]);
        }

        // 7) 2x1 rot East and West -> swap of axes + offset table; check that the offset is NOT applied on the odd axis
        // (1x2 rot East -> swap gives 2x1; size.x=2 even, size.z=1 odd; shift (0,-1) applies only to even x -> dx=0, dz not shifted -> {(x,z),(x+1,z)})
        [Fact]
        public void CellsFor_1x2_East_SwapsAxesAndShiftsCorrectly()
        {
            // 1x2 horizontal => becomes 2x1.
            // rot East (1): shift is (0, -1).
            // sx=2 (even) -> cx += 0.
            // sz=1 (odd) -> cz += 0 (shift -1 is NOT applied because sz is odd!).
            // minX = cx - (2-1)/2 = cx - 0 = cx.
            // minZ = cz - (1-1)/2 = cz.
            // cells: (x, z), (x+1, z)
            var cells = FootprintOps.CellsFor(1, 2, 114, 122, 1); // East = 1
            Assert.Equal(2, cells.Count);
            Assert.Equal(new FootprintCell(114, 122), cells[0]);
            Assert.Equal(new FootprintCell(115, 122), cells[1]);
        }

        [Fact]
        public void CellsFor_1x2_West_SwapsAxesAndShiftsCorrectly()
        {
            // 1x2 horizontal => becomes 2x1.
            // rot West (3): shift is (-1, 0).
            // sx=2 (even) -> cx += -1.
            // sz=1 (odd) -> cz += 0.
            // cx becomes 113.
            // minX = 113 - 0 = 113, minZ = 122.
            // cells: (113, 122), (114, 122)
            var cells = FootprintOps.CellsFor(1, 2, 114, 122, 3); // West = 3
            Assert.Equal(2, cells.Count);
            Assert.Equal(new FootprintCell(113, 122), cells[0]);
            Assert.Equal(new FootprintCell(114, 122), cells[1]);
        }

        [Fact]
        public void CellsFor_2x1_EastAndWest_Becomes1x2()
        {
            // 2x1 rot East: swap gives 1x2.
            // sx=1 (odd), sz=2 (even).
            // shift (0, -1) -> sx odd (no dx), sz even (num2 = -1 applied to cz).
            // cz becomes cz - 1.
            // minX = cx, minZ = (cz-1) - 0 = cz - 1.
            // cells: (cx, cz-1), (cx, cz)
            var eastCells = FootprintOps.CellsFor(2, 1, 50, 60, 1);
            Assert.Equal(2, eastCells.Count);
            Assert.Equal(new FootprintCell(50, 59), eastCells[0]);
            Assert.Equal(new FootprintCell(50, 60), eastCells[1]);

            // 2x1 rot West: swap gives 1x2.
            // shift (-1, 0) -> sx odd (no dx), sz even (num2 = 0 -> no dz).
            // minX = cx, minZ = cz.
            // cells: (cx, cz), (cx, cz+1)
            var westCells = FootprintOps.CellsFor(2, 1, 50, 60, 3);
            Assert.Equal(2, westCells.Count);
            Assert.Equal(new FootprintCell(50, 60), westCells[0]);
            Assert.Equal(new FootprintCell(50, 61), westCells[1]);
        }

        // 8) CellsOutside: a patch going outside the given rect (e.g. rect 114..114 x 122..122 and a 1x2 patch) -> the outer cells are listed, the inner ones untouched
        [Fact]
        public void CellsOutside_FiltersCellsOutsideBoundingRect()
        {
            // Bed South at 114, 122 occupies (114, 121) and (114, 122).
            var footprint = FootprintOps.CellsFor(1, 2, 114, 122, 2);
            var outside = FootprintOps.CellsOutside(footprint, 114, 122, 114, 122);
            Assert.Single(outside);
            Assert.Equal(new FootprintCell(114, 121), outside[0]);

            var noneOutside = FootprintOps.CellsOutside(footprint, 114, 120, 115, 123);
            Assert.Empty(noneOutside);
        }

        // 9) Overlaps: deterministic intersection
        [Fact]
        public void Overlaps_PreservesFootprintOrder()
        {
            var footprint = FootprintOps.CellsFor(2, 2, 10, 10, 0); // (10,10), (11,10), (10,11), (11,11)
            var others = new[] { new FootprintCell(11, 11), new FootprintCell(10, 10) };
            var overlaps = FootprintOps.Overlaps(footprint, others);

            Assert.Equal(2, overlaps.Count);
            Assert.Equal(new FootprintCell(10, 10), overlaps[0]);
            Assert.Equal(new FootprintCell(11, 11), overlaps[1]);
        }

        // 10) Classification: a wall in the patch -> RefusalStatus == "footprint_blocked"; grass/tree/rubble/item -> null; frame/blueprint (including a wall frame) -> "footprint_reserved"
        [Fact]
        public void ClassifyOccupant_AndRefusalStatus_RulesAreStrict()
        {
            // Built edifice (e.g. built Wall)
            var wallOcc = FootprintOps.ClassifyOccupant(isBlueprintOrFrame: false, isPlant: false, isItemOrHaulable: false, isEdifice: true);
            Assert.Equal(FootprintOccupant.BuiltEdifice, wallOcc);
            Assert.Equal("footprint_blocked", FootprintOps.RefusalStatus(wallOcc));

            // Construction site: frame of a wall (isEdifice is true for Frame in vanilla, but isBlueprintOrFrame takes precedence!)
            var frameOcc = FootprintOps.ClassifyOccupant(isBlueprintOrFrame: true, isPlant: false, isItemOrHaulable: false, isEdifice: true);
            Assert.Equal(FootprintOccupant.ConstructionSite, frameOcc);
            Assert.Equal("footprint_reserved", FootprintOps.RefusalStatus(frameOcc));

            // Construction site: blueprint
            var bpOcc = FootprintOps.ClassifyOccupant(isBlueprintOrFrame: true, isPlant: false, isItemOrHaulable: false, isEdifice: false);
            Assert.Equal(FootprintOccupant.ConstructionSite, bpOcc);
            Assert.Equal("footprint_reserved", FootprintOps.RefusalStatus(bpOcc));

            // Plant (grass, tree, etc.)
            var plantOcc = FootprintOps.ClassifyOccupant(isBlueprintOrFrame: false, isPlant: true, isItemOrHaulable: false, isEdifice: false);
            Assert.Equal(FootprintOccupant.Plant, plantOcc);
            Assert.Null(FootprintOps.RefusalStatus(plantOcc));

            // Item / haulable / debris / chunk
            var itemOcc = FootprintOps.ClassifyOccupant(isBlueprintOrFrame: false, isPlant: false, isItemOrHaulable: true, isEdifice: false);
            Assert.Equal(FootprintOccupant.ItemOrDebris, itemOcc);
            Assert.Null(FootprintOps.RefusalStatus(itemOcc));

            // None (empty cell)
            var noneOcc = FootprintOps.ClassifyOccupant(isBlueprintOrFrame: false, isPlant: false, isItemOrHaulable: false, isEdifice: false);
            Assert.Equal(FootprintOccupant.None, noneOcc);
            Assert.Null(FootprintOps.RefusalStatus(noneOcc));
        }

        // 11) Error texts: BlockedError and ReservedError
        [Fact]
        public void ErrorMessages_MatchExactContract()
        {
            Assert.Equal("footprint overlaps built Wall at (114,121)", FootprintOps.BlockedError("Wall", 114, 121));
            Assert.Equal("footprint overlaps frame of Wall at (114,121)", FootprintOps.ReservedError("frame", "Wall", 114, 121));
            Assert.Equal("footprint overlaps blueprint of Bed at (114,122)", FootprintOps.ReservedError("blueprint", "Bed", 114, 122));
        }

        // 12) LimitCells: truncation >16 gives Returned/Total/Truncated, Returned == 16, Truncated true; empty input -> Total 0, Truncated false, without exceptions
        [Fact]
        public void LimitCells_HandlesOverflowAndEmptyProperly()
        {
            // Empty
            var empty = FootprintOps.LimitCells<int>(new int[0], 16);
            Assert.Empty(empty.Slice);
            Assert.Equal(0, empty.Returned);
            Assert.Equal(0, empty.Total);
            Assert.False(empty.Truncated);

            // Null input
            var fromNull = FootprintOps.LimitCells<int>(null, 16);
            Assert.Empty(fromNull.Slice);
            Assert.Equal(0, fromNull.Returned);
            Assert.Equal(0, fromNull.Total);
            Assert.False(fromNull.Truncated);

            // Exactly 16
            var list16 = new List<int>();
            for (int i = 0; i < 16; i++) list16.Add(i);
            var exact = FootprintOps.LimitCells(list16, 16);
            Assert.Equal(16, exact.Returned);
            Assert.Equal(16, exact.Total);
            Assert.False(exact.Truncated);

            // 20 items (overflow > 16)
            var list20 = new List<int>();
            for (int i = 0; i < 20; i++) list20.Add(i);
            var sliced = FootprintOps.LimitCells(list20, 16);
            Assert.Equal(16, sliced.Returned);
            Assert.Equal(20, sliced.Total);
            Assert.True(sliced.Truncated);
            Assert.Equal(16, sliced.Slice.Count);
            Assert.Equal(0, sliced.Slice[0]);
            Assert.Equal(15, sliced.Slice[15]);
        }
    }
}
