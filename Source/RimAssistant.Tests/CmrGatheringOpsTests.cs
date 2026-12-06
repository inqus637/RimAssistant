using System.Collections.Generic;
using RimAssistant.Automations;
using RimAssistant.UI;
using Xunit;

namespace RimAssistant.Tests
{
    public class CmrGatheringOpsTests
    {
        // ------------------------------------------------------------------ Forestry & Foraging

        [Fact]
        public void IsValidForestryPlantDef_MatchesCmrSemantics()
        {
            Assert.True(CmrGatheringOps.IsValidForestryPlantDef(true, null, false, 0f));
            Assert.True(CmrGatheringOps.IsValidForestryPlantDef(false, "Wood", false, 30f));
            Assert.True(CmrGatheringOps.IsValidForestryPlantDef(false, null, true, 15f));
            Assert.False(CmrGatheringOps.IsValidForestryPlantDef(false, "Food", false, 15f));
            Assert.False(CmrGatheringOps.IsValidForestryPlantDef(false, "Wood", true, 0f));
        }

        [Fact]
        public void ShouldPlanClearCut_ExcludesGrowingZonesPlantersAndDesignated()
        {
            Assert.True(CmrGatheringOps.ShouldPlanClearCut(true, false, true, false, false));
            Assert.False(CmrGatheringOps.ShouldPlanClearCut(false, false, true, false, false));
            Assert.False(CmrGatheringOps.ShouldPlanClearCut(true, true, true, false, false));
            Assert.False(CmrGatheringOps.ShouldPlanClearCut(true, false, false, false, false));
            Assert.False(CmrGatheringOps.ShouldPlanClearCut(true, false, true, true, false));
            Assert.False(CmrGatheringOps.ShouldPlanClearCut(true, false, true, false, true));
        }

        [Fact]
        public void IsForagingCandidate_RespectsForceFullyMatureAndWildOnly()
        {
            Assert.True(CmrGatheringOps.IsForagingCandidate(true, 10, mature: true, forceFullyMature: true, isWild: true, wildOnly: true));
            Assert.False(CmrGatheringOps.IsForagingCandidate(true, 10, mature: false, forceFullyMature: true, isWild: true, wildOnly: true));
            Assert.True(CmrGatheringOps.IsForagingCandidate(true, 10, mature: false, forceFullyMature: false, isWild: true, wildOnly: true));
            Assert.False(CmrGatheringOps.IsForagingCandidate(true, 1, mature: true, forceFullyMature: false, isWild: true, wildOnly: true));
            Assert.False(CmrGatheringOps.IsForagingCandidate(true, 10, mature: true, forceFullyMature: false, isWild: false, wildOnly: true));
        }

        [Fact]
        public void ComputeReduceCount_TrimsOnlyExcessAboveTarget()
        {
            // Stock + designated = 150, target = 100, yields = [20, 20, 20, 20]
            // Removing 1 -> 130 (>=100), removing 2 -> 110 (>=100), removing 3 -> 90 (<100, stop)
            int remove = CmrGatheringOps.ComputeReduceCount(150, new[] { 20, 20, 20, 20 }, 4, 100);
            Assert.Equal(2, remove);
        }

        [Fact]
        public void PlanReduceDesignations_SortsWorstScoreFirst_AndRespectsDryRun()
        {
            var existing = new List<AutomationCandidate>
            {
                new AutomationCandidate { index = 0, yieldNow = 30, distance = 10.0 }, // score 3.0 (keep)
                new AutomationCandidate { index = 1, yieldNow = 10, distance = 50.0 }, // score 0.2 (worst -> remove first)
                new AutomationCandidate { index = 2, yieldNow = 20, distance = 20.0 }  // score 1.0 (remove second? 150-10=140, 140-20=120 >=110 -> remove 2)
            };

            Assert.Empty(AutomationOps.PlanReduceDesignations(150, existing, 110, dryRun: true));

            var removals = AutomationOps.PlanReduceDesignations(150, existing, 110, dryRun: false);
            Assert.Equal(2, removals.Count);
            Assert.Equal(1, removals[0].index);
            Assert.Equal(2, removals[1].index);
        }

        // ------------------------------------------------------------------ Hunting

        [Fact]
        public void EstimateAnimalYield_SelectsMeatOrLeatherWithFallback1()
        {
            Assert.Equal(140, CmrGatheringOps.EstimateAnimalYield(140.7, 45.2, "meat"));
            Assert.Equal(45, CmrGatheringOps.EstimateAnimalYield(140.7, 45.2, "leather"));
            Assert.Equal(1, CmrGatheringOps.EstimateAnimalYield(0, 0, "meat"));
        }

        [Fact]
        public void CanUnforbidCorpse_ProtectsStorageRottingAndHumanCorpses()
        {
            Assert.True(CmrGatheringOps.CanUnforbidCorpse(false, true, true, false, false, isAllowedAnimal: true, isHumanlike: false));
            Assert.False(CmrGatheringOps.CanUnforbidCorpse(true, true, true, true, false, isAllowedAnimal: true, isHumanlike: false));
            Assert.False(CmrGatheringOps.CanUnforbidCorpse(false, false, true, true, false, isAllowedAnimal: true, isHumanlike: false));
            Assert.False(CmrGatheringOps.CanUnforbidCorpse(false, true, false, true, false, isAllowedAnimal: true, isHumanlike: false));
            Assert.False(CmrGatheringOps.CanUnforbidCorpse(false, true, true, true, unforbidHumanCorpses: false, isAllowedAnimal: false, isHumanlike: true));
            Assert.True(CmrGatheringOps.CanUnforbidCorpse(false, true, true, true, unforbidHumanCorpses: true, isAllowedAnimal: false, isHumanlike: true));
        }

        // ------------------------------------------------------------------ Mining

        [Fact]
        public void MiningSafetyPredicates_MatchCmrRules()
        {
            Assert.True(CmrGatheringOps.IsRoofSupportBasic(0, 0));
            Assert.True(CmrGatheringOps.IsRoofSupportBasic(15, 25));
            Assert.False(CmrGatheringOps.IsRoofSupportBasic(14, 25));

            Assert.False(CmrGatheringOps.WouldCollapse(false, new[] { false }));
            Assert.True(CmrGatheringOps.WouldCollapse(true, new[] { false, false }));
            Assert.False(CmrGatheringOps.WouldCollapse(true, new[] { false, true }));

            Assert.True(CmrGatheringOps.IsAllowedToMineRoof(false, null));
            Assert.True(CmrGatheringOps.IsAllowedToMineRoof(false, false));
            Assert.False(CmrGatheringOps.IsAllowedToMineRoof(false, true));
            Assert.True(CmrGatheringOps.IsAllowedToMineRoof(true, true));

            Assert.True(CmrGatheringOps.ShouldSkipAncientDanger(true, false, true));
            Assert.False(CmrGatheringOps.ShouldSkipAncientDanger(false, false, true));
            Assert.False(CmrGatheringOps.ShouldSkipAncientDanger(true, true, true));

            Assert.True(CmrGatheringOps.ShouldEnableDrills(true, 100, 200));
            Assert.False(CmrGatheringOps.ShouldEnableDrills(true, 200, 200));
            Assert.False(CmrGatheringOps.ShouldEnableDrills(false, 100, 200));
        }

        // ------------------------------------------------------------------ UI Helpers

        [Fact]
        public void AutomationsUiHelpers_MapsCategoriesChecklistAndProgress()
        {
            Assert.Equal(AutomationsTabKind.Hunting, AutomationsUiHelpers.TabForSelector("animalsWild"));
            Assert.Equal(AutomationsTabKind.Forestry, AutomationsUiHelpers.TabForSelector("plantsMature"));
            Assert.Equal(AutomationsTabKind.Forestry, AutomationsUiHelpers.TabForSelector("plantsClearArea"));
            Assert.Equal(AutomationsTabKind.Foraging, AutomationsUiHelpers.TabForSelector("plantsHarvestable"));
            Assert.Equal(AutomationsTabKind.Mining, AutomationsUiHelpers.TabForSelector("oreVeins"));
            Assert.Equal(AutomationsTabKind.Mining, AutomationsUiHelpers.TabForSelector("stoneChunks"));
            Assert.Equal(AutomationsTabKind.Mining, AutomationsUiHelpers.TabForSelector("deconstructRuins"));

            var defs = new List<string>();
            Assert.True(AutomationsUiHelpers.IsDefAllowed(defs, "Muffalo"));
            AutomationsUiHelpers.SetDefAllowed(defs, new[] { "Muffalo", "Deer", "Rat" }, "Rat", false);
            Assert.True(AutomationsUiHelpers.IsDefAllowed(defs, "Muffalo"));
            Assert.True(AutomationsUiHelpers.IsDefAllowed(defs, "Deer"));
            Assert.False(AutomationsUiHelpers.IsDefAllowed(defs, "Rat"));

            ProgressBarMetrics m = AutomationsUiHelpers.ComputeProgressMetrics(50, 25, 100, 100f);
            Assert.True(m.FillSpan > 0f && m.ExpectedSpan > m.FillSpan && m.MarkOffset > m.ExpectedSpan);

            var clearRule = AutomationsUiHelpers.CreateDefaultRuleForTab(AutomationsTabKind.Forestry, 1, 5, "clear");
            Assert.Equal("plantsClearArea", clearRule.source.selectorType);
            Assert.Equal("CutPlant", clearRule.action.designationDefName);

            var chunksRule = AutomationsUiHelpers.CreateDefaultRuleForTab(AutomationsTabKind.Mining, 2, 5, "chunks");
            Assert.Equal("stoneChunks", chunksRule.source.selectorType);
            Assert.Equal("Haul", chunksRule.action.designationDefName);

            var ruinsRule = AutomationsUiHelpers.CreateDefaultRuleForTab(AutomationsTabKind.Mining, 3, 5, "ruins");
            Assert.Equal("deconstructRuins", ruinsRule.source.selectorType);
            Assert.Equal("Deconstruct", ruinsRule.action.designationDefName);
        }
    }
}
