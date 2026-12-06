using System;
using System.Collections.Generic;
using RimAssistant.Tools;
using Xunit;

namespace RimAssistant.Tests
{
    public class RoofDesignationOpsTests
    {
        [Fact]
        public void ClassifyCell_OutOfBounds_ReturnsOutOfBounds()
        {
            var status = RoofDesignationOps.ClassifyCell(inBounds: false, fogged: false, areaFlagSet: false, roofed: false);
            Assert.Equal(RoofCellStatus.OutOfBounds, status);
        }

        [Fact]
        public void ClassifyCell_Fogged_ReturnsFogged()
        {
            var status = RoofDesignationOps.ClassifyCell(inBounds: true, fogged: true, areaFlagSet: false, roofed: false);
            Assert.Equal(RoofCellStatus.Fogged, status);
        }

        [Fact]
        public void ClassifyCell_AlreadyFlagged_ReturnsAlreadyFlagged()
        {
            var status = RoofDesignationOps.ClassifyCell(inBounds: true, fogged: false, areaFlagSet: true, roofed: false);
            Assert.Equal(RoofCellStatus.AlreadyFlagged, status);
        }

        [Fact]
        public void ClassifyCell_AlreadyRoofed_ReturnsAlreadyRoofed()
        {
            var status = RoofDesignationOps.ClassifyCell(inBounds: true, fogged: false, areaFlagSet: false, roofed: true);
            Assert.Equal(RoofCellStatus.AlreadyRoofed, status);
        }

        [Fact]
        public void ClassifyCell_Eligible_ReturnsEligible()
        {
            var status = RoofDesignationOps.ClassifyCell(inBounds: true, fogged: false, areaFlagSet: false, roofed: false);
            Assert.Equal(RoofCellStatus.Eligible, status);
        }

        [Theory]
        [InlineData(true, false, false, false, RoofCellStatus.Eligible)]
        [InlineData(false, false, false, false, RoofCellStatus.OutOfBounds)]
        [InlineData(true, true, false, false, RoofCellStatus.Fogged)]
        [InlineData(true, false, true, false, RoofCellStatus.AlreadyFlagged)]
        [InlineData(true, false, false, true, RoofCellStatus.AlreadyRoofed)]
        public void ClassifyCell_Theory_CoversAllPermutations(
            bool inBounds, bool fogged, bool areaFlagSet, bool roofed, RoofCellStatus expected)
        {
            var status = RoofDesignationOps.ClassifyCell(inBounds, fogged, areaFlagSet, roofed);
            Assert.Equal(expected, status);
        }

        [Fact]
        public void RoofHolderWarning_ZeroOrNegative_ReturnsNull()
        {
            Assert.Null(RoofDesignationOps.RoofHolderWarning(0));
            Assert.Null(RoofDesignationOps.RoofHolderWarning(-5));
        }

        [Fact]
        public void RoofHolderWarning_PositiveCount_ReturnsVerbatimCollapseNote()
        {
            string note = RoofDesignationOps.RoofHolderWarning(4);
            Assert.Equal("4 cells have no roof holder within collapse range; roof work may stall — build walls under/next to the roof first", note);
        }

        [Fact]
        public void Count_NullOrEmptyList_ReturnsAllZeroes()
        {
            var countsFromNull = RoofDesignationOps.Count(null);
            Assert.Equal(0, countsFromNull.Designated);
            Assert.Equal(0, countsFromNull.SkippedAlready);
            Assert.Equal(0, countsFromNull.SkippedFogged);
            Assert.Equal(0, countsFromNull.SkippedOutOfBounds);
            Assert.Equal(0, countsFromNull.SkippedRoofed);
            Assert.Equal(0, countsFromNull.NoRoofHolder);

            var countsFromEmpty = RoofDesignationOps.Count(new List<RoofCellStatus>());
            Assert.Equal(0, countsFromEmpty.Designated);
        }

        [Fact]
        public void Count_MixedStatuses_AggregatesAccurately()
        {
            var statuses = new List<RoofCellStatus>
            {
                RoofCellStatus.Eligible,
                RoofCellStatus.Eligible,
                RoofCellStatus.AlreadyFlagged,
                RoofCellStatus.Fogged,
                RoofCellStatus.OutOfBounds,
                RoofCellStatus.AlreadyRoofed
            };
            var noRoofHolderFlags = new List<bool> { true, false, false, false, false, false };

            var counts = RoofDesignationOps.Count(statuses, noRoofHolderFlags);

            Assert.Equal(2, counts.Designated);
            Assert.Equal(1, counts.SkippedAlready);
            Assert.Equal(1, counts.SkippedFogged);
            Assert.Equal(1, counts.SkippedOutOfBounds);
            Assert.Equal(1, counts.SkippedRoofed);
            Assert.Equal(1, counts.NoRoofHolder);
        }

        [Fact]
        public void Accumulate_IncrementsAccurately()
        {
            var counts = new RoofCounts();
            RoofDesignationOps.Accumulate(ref counts, RoofCellStatus.Eligible, noRoofHolder: true);
            RoofDesignationOps.Accumulate(ref counts, RoofCellStatus.Eligible, noRoofHolder: false);
            RoofDesignationOps.Accumulate(ref counts, RoofCellStatus.AlreadyFlagged);
            RoofDesignationOps.Accumulate(ref counts, RoofCellStatus.Fogged);
            RoofDesignationOps.Accumulate(ref counts, RoofCellStatus.OutOfBounds);
            RoofDesignationOps.Accumulate(ref counts, RoofCellStatus.AlreadyRoofed);

            Assert.Equal(2, counts.Designated);
            Assert.Equal(1, counts.NoRoofHolder);
            Assert.Equal(1, counts.SkippedAlready);
            Assert.Equal(1, counts.SkippedFogged);
            Assert.Equal(1, counts.SkippedOutOfBounds);
            Assert.Equal(1, counts.SkippedRoofed);
        }
    }
}
