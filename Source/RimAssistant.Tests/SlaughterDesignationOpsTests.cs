using System;
using System.Collections.Generic;
using RimAssistant.Tools;
using Xunit;

namespace RimAssistant.Tests
{
    public class SlaughterDesignationOpsTests
    {
        [Fact]
        public void Classify_OutOfBounds_ReturnsSkipOutOfBounds()
        {
            var status = SlaughterDesignationOps.Classify(
                inBounds: false, isPlayerFaction: true, isAnimal: true, isHumanlike: false, drafted: false, alreadyDesignated: false);
            Assert.Equal(SlaughterTargetStatus.SkipOutOfBounds, status);
        }

        [Fact]
        public void Classify_NotPlayerFaction_ReturnsSkipNotPlayer()
        {
            var status = SlaughterDesignationOps.Classify(
                inBounds: true, isPlayerFaction: false, isAnimal: true, isHumanlike: false, drafted: false, alreadyDesignated: false);
            Assert.Equal(SlaughterTargetStatus.SkipNotPlayer, status);
        }

        [Fact]
        public void Classify_NotAnimal_ReturnsSkipNotAnimal()
        {
            var status = SlaughterDesignationOps.Classify(
                inBounds: true, isPlayerFaction: true, isAnimal: false, isHumanlike: false, drafted: false, alreadyDesignated: false);
            Assert.Equal(SlaughterTargetStatus.SkipNotAnimal, status);
        }

        [Fact]
        public void Classify_Humanlike_ReturnsSkipHumanlike()
        {
            var status = SlaughterDesignationOps.Classify(
                inBounds: true, isPlayerFaction: true, isAnimal: true, isHumanlike: true, drafted: false, alreadyDesignated: false);
            Assert.Equal(SlaughterTargetStatus.SkipHumanlike, status);
        }

        [Fact]
        public void Classify_Drafted_ReturnsSkipDrafted()
        {
            var status = SlaughterDesignationOps.Classify(
                inBounds: true, isPlayerFaction: true, isAnimal: true, isHumanlike: false, drafted: true, alreadyDesignated: false);
            Assert.Equal(SlaughterTargetStatus.SkipDrafted, status);
        }

        [Fact]
        public void Classify_AlreadyDesignated_ReturnsSkipAlreadyDesignated()
        {
            var status = SlaughterDesignationOps.Classify(
                inBounds: true, isPlayerFaction: true, isAnimal: true, isHumanlike: false, drafted: false, alreadyDesignated: true);
            Assert.Equal(SlaughterTargetStatus.SkipAlreadyDesignated, status);
        }

        [Fact]
        public void Classify_EligibleColonyAnimal_ReturnsEligible()
        {
            var status = SlaughterDesignationOps.Classify(
                inBounds: true, isPlayerFaction: true, isAnimal: true, isHumanlike: false, drafted: false, alreadyDesignated: false);
            Assert.Equal(SlaughterTargetStatus.Eligible, status);
        }

        [Theory]
        [InlineData(true, true, true, false, false, false, SlaughterTargetStatus.Eligible)]
        [InlineData(false, true, true, false, false, false, SlaughterTargetStatus.SkipOutOfBounds)]
        [InlineData(true, false, true, false, false, false, SlaughterTargetStatus.SkipNotPlayer)]
        [InlineData(true, true, false, false, false, false, SlaughterTargetStatus.SkipNotAnimal)]
        [InlineData(true, true, true, true, false, false, SlaughterTargetStatus.SkipHumanlike)]
        [InlineData(true, true, true, false, true, false, SlaughterTargetStatus.SkipDrafted)]
        [InlineData(true, true, true, false, false, true, SlaughterTargetStatus.SkipAlreadyDesignated)]
        public void Classify_Theory_CoversAllCombinations(
            bool inBounds, bool isPlayer, bool isAnimal, bool isHumanlike, bool drafted, bool alreadyDesignated, SlaughterTargetStatus expected)
        {
            var status = SlaughterDesignationOps.Classify(inBounds, isPlayer, isAnimal, isHumanlike, drafted, alreadyDesignated);
            Assert.Equal(expected, status);
        }

        [Fact]
        public void ButcherCorpseHint_MatchesContractVerbatim()
        {
            Assert.Equal("use add_bill with work_table_def TableButcher and bill_def ButcherCorpseFlesh for corpses", SlaughterDesignationOps.ButcherCorpseHint);
        }

        [Fact]
        public void Count_AccumulatesStatusesAccurately()
        {
            var statuses = new List<SlaughterTargetStatus>
            {
                SlaughterTargetStatus.Eligible,
                SlaughterTargetStatus.Eligible,
                SlaughterTargetStatus.SkipAlreadyDesignated,
                SlaughterTargetStatus.SkipNotPlayer,
                SlaughterTargetStatus.SkipNotAnimal,
                SlaughterTargetStatus.SkipHumanlike,
                SlaughterTargetStatus.SkipDrafted,
                SlaughterTargetStatus.SkipOutOfBounds
            };

            var counts = SlaughterDesignationOps.Count(statuses);
            Assert.Equal(2, counts.Designated);
            Assert.Equal(1, counts.SkippedAlreadyDesignated);
            Assert.Equal(1, counts.SkippedNotPlayer);
            Assert.Equal(1, counts.SkippedNotAnimal);
            Assert.Equal(1, counts.SkippedHumanlike);
            Assert.Equal(1, counts.SkippedDrafted);
            Assert.Equal(1, counts.SkippedOutOfBounds);
        }
    }
}
