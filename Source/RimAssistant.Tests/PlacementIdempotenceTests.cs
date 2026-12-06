using System;
using RimAssistant.Construction;
using Xunit;

namespace RimAssistant.Tests
{
    public class PlacementIdempotenceTests
    {
        [Theory]
        [InlineData(true, true, false, false, false, PlacementIdempotence.StatePlayerBlueprint)]
        [InlineData(true, false, true, false, false, PlacementIdempotence.StatePlayerFrame)]
        [InlineData(true, false, false, true, false, PlacementIdempotence.StateBuilt)]
        [InlineData(true, false, false, false, true, PlacementIdempotence.StateOtherFaction)]
        [InlineData(true, false, false, false, false, PlacementIdempotence.StateFree)]
        public void Classify_EachCombination_ReturnsExpectedState(
            bool inBounds,
            bool hasBlueprint,
            bool hasFrame,
            bool hasBuilt,
            bool hasOther,
            string expectedState)
        {
            string actual = PlacementIdempotence.Classify(inBounds, hasBlueprint, hasFrame, hasBuilt, hasOther);
            Assert.Equal(expectedState, actual);
        }

        [Fact]
        public void Classify_WhenOutOfBounds_ReturnsFreeRegardlessOfFlags()
        {
            // inBounds=false → free behavior without a false skip (a cell outside the map gives stage_error in the tool anyway)
            string actual = PlacementIdempotence.Classify(false, true, true, true, true);
            Assert.Equal(PlacementIdempotence.StateFree, actual);
            Assert.False(PlacementIdempotence.ShouldSkip(actual));
        }

        [Theory]
        [InlineData(PlacementIdempotence.StatePlayerBlueprint, true)]
        [InlineData(PlacementIdempotence.StatePlayerFrame, true)]
        [InlineData(PlacementIdempotence.StateBuilt, true)]
        [InlineData(PlacementIdempotence.StateFree, false)]
        [InlineData(PlacementIdempotence.StateOtherFaction, false)]
        [InlineData("unknown_state", false)]
        public void ShouldSkip_ReturnsTrueOnlyForBlueprintFrameOrBuilt(string state, bool expectedSkip)
        {
            bool actual = PlacementIdempotence.ShouldSkip(state);
            Assert.Equal(expectedSkip, actual);
        }

        [Fact]
        public void SkipNote_ContainsBothNumbers()
        {
            string note = PlacementIdempotence.SkipNote(5, 21);
            Assert.Contains("5", note);
            Assert.Contains("21", note);
            Assert.Equal("5 of 21 cells already have a blueprint or build: skipped (skipped_already_planned)", note);
        }

        [Fact]
        public void Classify_PriorityOrder_BlueprintOverFrameAndBuilt()
        {
            // Blueprint has precedence over frame and built
            string actual = PlacementIdempotence.Classify(true, true, true, true, false);
            Assert.Equal(PlacementIdempotence.StatePlayerBlueprint, actual);
            Assert.True(PlacementIdempotence.ShouldSkip(actual));
        }

        [Fact]
        public void Classify_PriorityOrder_FrameOverBuilt()
        {
            string actual = PlacementIdempotence.Classify(true, false, true, true, false);
            Assert.Equal(PlacementIdempotence.StatePlayerFrame, actual);
            Assert.True(PlacementIdempotence.ShouldSkip(actual));
        }
    }
}
