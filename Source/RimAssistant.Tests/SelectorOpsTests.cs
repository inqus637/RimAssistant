using System.Collections.Generic;
using RimAssistant.Automations;
using Xunit;

namespace RimAssistant.Tests
{
    public class SelectorOpsTests
    {
        [Theory]
        [InlineData("CutPlant", true)]
        [InlineData("cutplant", true)]
        [InlineData("HarvestPlant", true)]
        [InlineData("Mine", true)]
        [InlineData("mine", true)]
        [InlineData("Haul", true)]
        [InlineData("haul", true)]
        [InlineData("Deconstruct", true)]
        [InlineData("deconstruct", true)]
        [InlineData("Monitor", true)]
        [InlineData("monitor", true)]
        [InlineData("Hunt", true)]
        [InlineData("hunt", true)]
        [InlineData("kill", false)]
        [InlineData("slaughter", false)]
        [InlineData("Sow", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void IsAllowedAction_ValidatesWhitelist(string action, bool expected)
        {
            Assert.Equal(expected, SelectorOps.IsAllowedAction(action));
        }

        [Theory]
        [InlineData("plantsHarvestable", true)]
        [InlineData("plantsMature", true)]
        [InlineData("plantsClearArea", true)]
        [InlineData("zoneEmptyCells", true)]
        [InlineData("oreVeins", true)]
        [InlineData("stoneChunks", true)]
        [InlineData("deconstructRuins", true)]
        [InlineData("animalsWild", true)]
        [InlineData("custom", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void IsKnownSelector_ValidatesSelectors(string selector, bool expected)
        {
            Assert.Equal(expected, SelectorOps.IsKnownSelector(selector));
        }

        [Fact]
        public void IsMaturePlant_MatchesV0WoodPredicate()
        {
            Assert.True(SelectorOps.IsMaturePlant(mature: true, yieldNow: 2));
            Assert.True(SelectorOps.IsMaturePlant(mature: true, yieldNow: 50));
            Assert.False(SelectorOps.IsMaturePlant(mature: true, yieldNow: 1));
            Assert.False(SelectorOps.IsMaturePlant(mature: true, yieldNow: 0));
            Assert.False(SelectorOps.IsMaturePlant(mature: false, yieldNow: 10));
        }

        [Fact]
        public void IsHarvestablePlant_FoodMode_RequiresWildAndYieldAboveOne()
        {
            Assert.True(SelectorOps.IsHarvestablePlant(harvestableNow: true, yieldNow: 2, isWild: true, wildOnly: true));
            Assert.False(SelectorOps.IsHarvestablePlant(harvestableNow: true, yieldNow: 1, isWild: true, wildOnly: true));
            Assert.False(SelectorOps.IsHarvestablePlant(harvestableNow: true, yieldNow: 5, isWild: false, wildOnly: true));
            Assert.False(SelectorOps.IsHarvestablePlant(harvestableNow: false, yieldNow: 5, isWild: true, wildOnly: true));
        }

        [Fact]
        public void IsHarvestablePlant_HarvestMode_RequiresHarvestableAndYieldAboveZero()
        {
            Assert.True(SelectorOps.IsHarvestablePlant(harvestableNow: true, yieldNow: 1, isWild: false, wildOnly: false));
            Assert.True(SelectorOps.IsHarvestablePlant(harvestableNow: true, yieldNow: 10, isWild: true, wildOnly: false));
            Assert.False(SelectorOps.IsHarvestablePlant(harvestableNow: true, yieldNow: 0, isWild: true, wildOnly: false));
            Assert.False(SelectorOps.IsHarvestablePlant(harvestableNow: false, yieldNow: 10, isWild: true, wildOnly: false));
        }

        [Fact]
        public void MatchesDefNames_EmptyFilterMatchesAll_NonEmptyFiltersExact()
        {
            Assert.True(SelectorOps.MatchesDefNames("Plant_Potato", null));
            Assert.True(SelectorOps.MatchesDefNames("Plant_Potato", new List<string>()));
            Assert.True(SelectorOps.MatchesDefNames("Plant_Potato", new[] { "Plant_Corn", "Plant_Potato" }));
            Assert.False(SelectorOps.MatchesDefNames("Plant_Rice", new[] { "Plant_Corn", "Plant_Potato" }));
        }

        [Theory]
        [InlineData("MineableSteel", true)]
        [InlineData("MineableGold", true)]
        [InlineData("IronOre", true)]
        [InlineData("DeepCoreUranium", true)]
        [InlineData("WoodLog", false)]
        [InlineData("Granite", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void IsOreDefName_IdentifiesOrePatterns(string defName, bool expected)
        {
            Assert.Equal(expected, SelectorOps.IsOreDefName(defName));
        }

        [Fact]
        public void IsOreCandidate_RequiresMineableAndResourceAndMatchesFilter()
        {
            Assert.True(SelectorOps.IsOreCandidate(
                isMineableBuilding: true,
                isResourceRockOrOre: true,
                defName: "MineableSteel",
                defNamesFilter: null));

            Assert.True(SelectorOps.IsOreCandidate(
                isMineableBuilding: true,
                isResourceRockOrOre: true,
                defName: "MineableSteel",
                defNamesFilter: new[] { "MineableSteel", "MineableGold" }));

            Assert.False(SelectorOps.IsOreCandidate(
                isMineableBuilding: true,
                isResourceRockOrOre: true,
                defName: "MineableSilver",
                defNamesFilter: new[] { "MineableSteel", "MineableGold" }));

            Assert.False(SelectorOps.IsOreCandidate(
                isMineableBuilding: false,
                isResourceRockOrOre: true,
                defName: "MineableSteel",
                defNamesFilter: null));

            Assert.False(SelectorOps.IsOreCandidate(
                isMineableBuilding: true,
                isResourceRockOrOre: false,
                defName: "Granite",
                defNamesFilter: null));
        }

        [Fact]
        public void IsOreDeposit_FiltersByResourceDepositAndDefs()
        {
            Assert.True(SelectorOps.IsOreDeposit(true, null, "MineablePlasteel"));
            Assert.False(SelectorOps.IsOreDeposit(false, null, "MineablePlasteel"));
            Assert.True(SelectorOps.IsOreDeposit(true, new[] { "MineablePlasteel" }, "MineablePlasteel"));
            Assert.False(SelectorOps.IsOreDeposit(true, new[] { "MineableSteel" }, "MineablePlasteel"));
        }

        private sealed class FakeTileCell
        {
            public int x;
            public int z;
            public bool isMineableBuilding;
            public bool isResourceRock;
            public string defName;
            public bool isResourceDeposit;
        }

        [Fact]
        public void FakeTile_OreVeins_PredicatesSimulation_MatchesCandidateAndDepositCriteria()
        {
            var fakeTileGrid = new List<FakeTileCell>
            {
                new FakeTileCell { x = 0, z = 0, isMineableBuilding = true,  isResourceRock = true,  defName = "MineableSteel",    isResourceDeposit = true },
                new FakeTileCell { x = 0, z = 1, isMineableBuilding = true,  isResourceRock = true,  defName = "MineableGold",     isResourceDeposit = true },
                new FakeTileCell { x = 0, z = 2, isMineableBuilding = true,  isResourceRock = false, defName = "Granite",          isResourceDeposit = false },
                new FakeTileCell { x = 1, z = 0, isMineableBuilding = false, isResourceRock = false, defName = "Wall",             isResourceDeposit = false },
                new FakeTileCell { x = 1, z = 1, isMineableBuilding = false, isResourceRock = true,  defName = "MineableSteel",    isResourceDeposit = true },
                new FakeTileCell { x = 1, z = 2, isMineableBuilding = true,  isResourceRock = true,  defName = "MineablePlasteel", isResourceDeposit = true },
                new FakeTileCell { x = 2, z = 0, isMineableBuilding = true,  isResourceRock = true,  defName = "DeepCoreUranium",  isResourceDeposit = true },
                new FakeTileCell { x = 2, z = 1, isMineableBuilding = true,  isResourceRock = false, defName = "Sandstone",        isResourceDeposit = false },
                new FakeTileCell { x = 2, z = 2, isMineableBuilding = false, isResourceRock = false, defName = null,               isResourceDeposit = false }
            };

            // 1. Unfiltered ore candidate scan: only mineable buildings with resource rock/ore
            var candidatesAll = fakeTileGrid.FindAll(c =>
                SelectorOps.IsOreCandidate(c.isMineableBuilding, c.isResourceRock, c.defName, null));

            Assert.Equal(4, candidatesAll.Count);
            Assert.Contains(candidatesAll, c => c.x == 0 && c.z == 0 && c.defName == "MineableSteel");
            Assert.Contains(candidatesAll, c => c.x == 0 && c.z == 1 && c.defName == "MineableGold");
            Assert.Contains(candidatesAll, c => c.x == 1 && c.z == 2 && c.defName == "MineablePlasteel");
            Assert.Contains(candidatesAll, c => c.x == 2 && c.z == 0 && c.defName == "DeepCoreUranium");

            // Empty filter behaves identical to null
            var candidatesEmptyFilter = fakeTileGrid.FindAll(c =>
                SelectorOps.IsOreCandidate(c.isMineableBuilding, c.isResourceRock, c.defName, new List<string>()));
            Assert.Equal(4, candidatesEmptyFilter.Count);

            // 2. Filtered candidate scan: specific ore defs
            var filterSteelGold = new[] { "MineableSteel", "MineableGold" };
            var candidatesSteelGold = fakeTileGrid.FindAll(c =>
                SelectorOps.IsOreCandidate(c.isMineableBuilding, c.isResourceRock, c.defName, filterSteelGold));

            Assert.Equal(2, candidatesSteelGold.Count);
            Assert.Contains(candidatesSteelGold, c => c.defName == "MineableSteel");
            Assert.Contains(candidatesSteelGold, c => c.defName == "MineableGold");

            // 3. Unknown def candidate scan: absent on map
            var filterUnknown = new[] { "MineableSilver" };
            var candidatesUnknown = fakeTileGrid.FindAll(c =>
                SelectorOps.IsOreCandidate(c.isMineableBuilding, c.isResourceRock, c.defName, filterUnknown));
            Assert.Empty(candidatesUnknown);

            // 4. Resource deposit predicate scan
            var depositsAll = fakeTileGrid.FindAll(c =>
                SelectorOps.IsOreDeposit(c.isResourceDeposit, null, c.defName));

            // Cell (1,1) has isResourceDeposit=true, even though isMineableBuilding=false
            Assert.Equal(5, depositsAll.Count);
            Assert.Contains(depositsAll, c => c.x == 1 && c.z == 1 && c.defName == "MineableSteel");

            var depositsSteel = fakeTileGrid.FindAll(c =>
                SelectorOps.IsOreDeposit(c.isResourceDeposit, new[] { "MineableSteel" }, c.defName));
            Assert.Equal(2, depositsSteel.Count);

            var depositsUnknown = fakeTileGrid.FindAll(c =>
                SelectorOps.IsOreDeposit(c.isResourceDeposit, new[] { "NonExistentOre" }, c.defName));
            Assert.Empty(depositsUnknown);

            // Non-deposit cells never match
            Assert.False(SelectorOps.IsOreDeposit(false, null, "MineableSteel"));
            Assert.False(SelectorOps.IsOreDeposit(false, new[] { "Granite" }, "Granite"));
        }

        [Theory]
        [InlineData(false, 0.0, 1.0)]
        [InlineData(true, 0.0, 1.5)]
        [InlineData(false, 0.5, 1.5)]
        [InlineData(true, 1.0, 3.0)]
        [InlineData(false, -0.3, 1.0)]
        public void HuntDangerWeight_ValidatesExpectedValues(bool predator, double manhunterChance, double expected)
        {
            double actual = SelectorOps.HuntDangerWeight(predator, manhunterChance);
            Assert.Equal(expected, actual, precision: 4);
        }

        [Fact]
        public void IsWildAnimalCandidate_DangerAndSkipAggressiveRequirements()
        {
            // predator danger=1.5, skipAggressive=true -> false; skipAggressive=false -> true; neutral danger=1 -> true.
            Assert.False(SelectorOps.IsWildAnimalCandidate(true, true, true, 1.5, true));
            Assert.True(SelectorOps.IsWildAnimalCandidate(true, true, true, 1.5, false));
            Assert.True(SelectorOps.IsWildAnimalCandidate(true, true, true, 1.0, true));
            Assert.True(SelectorOps.IsWildAnimalCandidate(true, true, true, 1.0, false));
        }

        [Theory]
        [InlineData(true, true, true, 1.0, true, true)]    // wild+adult+non-aggressive (danger=1.0) -> true
        [InlineData(true, true, true, 0.5, true, true)]    // wild+adult+danger<=1.0 -> true
        [InlineData(true, false, true, 1.0, true, false)]  // tamed (wild=false) -> false
        [InlineData(true, true, false, 1.0, true, false)]  // juvenile (adult=false) -> false
        [InlineData(true, true, true, 1.5, true, false)]   // aggressive (danger=1.5) with skipAggressive=true -> false
        [InlineData(true, true, true, 1.5, false, true)]   // aggressive (danger=1.5) with skipAggressive=false -> true
        [InlineData(false, true, true, 1.0, true, false)]  // not-an-animal (isAnimal=false) -> false
        public void IsWildAnimalCandidate_ValidatesExpectedCases(
            bool isAnimal, bool wild, bool adult, double dangerWeight, bool skipAggressive, bool expected)
        {
            bool actual = SelectorOps.IsWildAnimalCandidate(isAnimal, wild, adult, dangerWeight, skipAggressive);
            Assert.Equal(expected, actual);
        }

        [Theory]
        [InlineData(25, 0, 30, true)]
        [InlineData(0, 45, 30, false)]
        [InlineData(30, 30, 30, true)]
        [InlineData(0, 0, 0, true)]
        [InlineData(1, 0, 0, false)]
        [InlineData(-25, 0, 30, true)]
        [InlineData(0, 0, -1, false)]
        [InlineData(10, 10, -1, false)]
        public void IsWithinBaseRadius_ValidatesChebyshevDistance(int dx, int dz, int radius, bool expected)
        {
            Assert.Equal(expected, SelectorOps.IsWithinBaseRadius(dx, dz, radius));
        }

        [Fact]
        public void BaseCenterFromBounds_CalculatesMidpoint()
        {
            var (x, z) = SelectorOps.BaseCenterFromBounds(10, 10, 60, 90);
            Assert.Equal(35, x);
            Assert.Equal(50, z);
        }

        [Theory]
        [InlineData(true, true, true, false, true, true)]   // (true,true,true,false,true)=true
        [InlineData(true, true, true, true, true, false)]   // forbidden=true -> false
        [InlineData(true, true, true, false, false, false)] // dead=false -> false
        [InlineData(false, true, true, false, true, false)]  // not-a-corpse def -> false
        [InlineData(true, false, true, false, true, false)]  // not-an-animal -> false
        [InlineData(true, true, false, false, true, false)]  // not-wild -> false
        public void IsWildAnimalCorpse_TruthTable_ValidatesAllConditions(
            bool isCorpseDef, bool isAnimal, bool wild, bool forbidden, bool dead, bool expected)
        {
            Assert.Equal(expected, SelectorOps.IsWildAnimalCorpse(isCorpseDef, isAnimal, wild, forbidden, dead));
        }

        [Theory]
        [InlineData(AutomationAreaRef.Zone, false, false)]
        [InlineData(AutomationAreaRef.Zone, true, false)]
        [InlineData(AutomationAreaRef.None, false, true)]
        [InlineData(AutomationAreaRef.None, true, true)]
        [InlineData(AutomationAreaRef.Home, false, false)]
        [InlineData(AutomationAreaRef.Base, false, false)]
        public void ShouldFallbackToWholeMap_NeverFallsBackWhenZoneRequested(
            AutomationAreaRef areaRef, bool zoneFound, bool expected)
        {
            Assert.Equal(expected, SelectorOps.ShouldFallbackToWholeMap(areaRef, zoneFound));
        }

        [Fact]
        public void FormatZoneMissingLog_ContainsZoneIdAndMissingTag()
        {
            string log = SelectorOps.FormatZoneMissingLog(7);
            Assert.Equal(" · zone #7 not found (zone_missing)", log);
        }

        [Theory]
        [InlineData("CutPlant", "CutPlant")]
        [InlineData("cutplant", "CutPlant")]
        [InlineData("HarvestPlant", "HarvestPlant")]
        [InlineData("harvestplant", "HarvestPlant")]
        [InlineData("Mine", "Mine")]
        [InlineData("mine", "Mine")]
        [InlineData("Hunt", "Hunt")]
        [InlineData("hunt", "Hunt")]
        [InlineData("Monitor", null)]
        [InlineData("monitor", null)]
        [InlineData("unknownAction", null)]
        [InlineData("", null)]
        [InlineData("   ", null)]
        [InlineData(null, null)]
        public void DesignationNameForAction_MapsActionStrictly(string action, string expected)
        {
            Assert.Equal(expected, SelectorOps.DesignationNameForAction(action));
            Assert.Equal(expected, SelectorOps.DesignationDefNameForAction(action));
        }

        [Fact]
        public void DesignationDefNameForRule_StrictlyFollowsAction_NotSelector()
        {
            // Case 1: plantsMature + HarvestPlant => MUST return HarvestPlant, NEVER CutPlant
            var matureHarvestRule = new PipelineRule
            {
                source = new SourceDef { selectorType = "plantsMature" },
                action = new ActionDef { designationDefName = "HarvestPlant" }
            };
            Assert.Equal("HarvestPlant", SelectorOps.DesignationDefNameForRule(matureHarvestRule));
            Assert.Equal("HarvestPlant", SelectorOps.DesignationNameForAction(matureHarvestRule.action.designationDefName));

            // Case 2: plantsMature + CutPlant => CutPlant
            var matureCutRule = new PipelineRule
            {
                source = new SourceDef { selectorType = "plantsMature" },
                action = new ActionDef { designationDefName = "CutPlant" }
            };
            Assert.Equal("CutPlant", SelectorOps.DesignationDefNameForRule(matureCutRule));

            // Case 3: plantsHarvestable + CutPlant => CutPlant
            var harvestCutRule = new PipelineRule
            {
                source = new SourceDef { selectorType = "plantsHarvestable" },
                action = new ActionDef { designationDefName = "CutPlant" }
            };
            Assert.Equal("CutPlant", SelectorOps.DesignationDefNameForRule(harvestCutRule));

            // Case 4: Monitor action => null
            var monitorRule = new PipelineRule
            {
                source = new SourceDef { selectorType = "zoneEmptyCells" },
                action = new ActionDef { designationDefName = "Monitor" }
            };
            Assert.Null(SelectorOps.DesignationDefNameForRule(monitorRule));

            // Case 5: Null rule or null action => null
            Assert.Null(SelectorOps.DesignationDefNameForRule(null));
            Assert.Null(SelectorOps.DesignationDefNameForRule(new PipelineRule()));
        }
    }
}
