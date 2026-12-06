using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Xunit;
using RimAssistant.Tools;

namespace RimAssistant.Tests
{
    public class ColonyPriorityOpsTests
    {
        private static ColonyPriorityInput HealthyBaseline()
        {
            return new ColonyPriorityInput
            {
                Colonists = 3,
                HostilesCount = 0,
                DownedCount = 0,
                BleedingCount = 0,
                SickCount = 0,
                WoundedCount = 0,
                ThermalIllCount = 0,
                DaysWorth = 7.0,
                HungryPawnCount = 0,
                FoodFarmCells = 66,
                RecommendedFarmCells = 66,
                OpenFarmingViable = true,
                HasCookTable = true,
                HasCookBill = true,
                HasButcher = true,
                CapableFighters = 3,
                ArmedCapable = 3,
                UnarmedCapable = 0,
                RangedArmed = 2,
                HuntingReady = true,
                LooseWeapons = 0,
                ForbiddenWeapons = 0,
                ColdExposedNow = 0,
                HeatExposedNow = 0,
                ColdRiskSeason = 0,
                HeatRiskSeason = 0,
                NakedCount = 0,
                TatteredCount = 0,
                LooseApparel = 0,
                ForbiddenApparel = 0,
                HasTailor = true,
                MentalStateCount = 0,
                ExtremeBreakRisk = 0,
                MajorBreakRisk = 0,
                MinorBreakRisk = 0,
                MinMoodPct = 72.0,
                WorstMoodPawnId = 1,
                RoofedBeds = 3,
                UnroofedBeds = 0,
                ColdBedrooms = 0,
                HotBedrooms = 0,
                HasDining = true,
                HasJoy = true,
                HasCraftWeaponTable = true,
                HasResearchBench = true
            };
        }

        [Fact]
        public void NullOrZeroColonists_HandledSafely()
        {
            var nullVerdict = ColonyPriorityOps.Evaluate(null);
            Assert.Equal(ColonyPriorityOps.TierNone, nullVerdict.TopPriority);

            var zeroVerdict = ColonyPriorityOps.Evaluate(new ColonyPriorityInput { Colonists = 0, HostilesCount = 0 });
            Assert.Equal(ColonyPriorityOps.TierNone, zeroVerdict.TopPriority);

            var zeroWithHostiles = ColonyPriorityOps.Evaluate(new ColonyPriorityInput { Colonists = 0, HostilesCount = 2 });
            Assert.Equal(ColonyPriorityOps.TierHealth, zeroWithHostiles.TopPriority);
            Assert.Equal(ColonyPriorityOps.StatusCritical, zeroWithHostiles.TopStatus);
        }

        [Fact]
        public void AllSixSatisfied_ReturnsGrowthWithNoStopDoing()
        {
            var verdict = ColonyPriorityOps.Evaluate(HealthyBaseline());

            Assert.Equal(ColonyPriorityOps.TierGrowth, verdict.TopPriority);
            Assert.Equal(ColonyPriorityOps.StatusOk, verdict.TopStatus);
            Assert.Equal(6, verdict.Sufficient.Count);
            Assert.Empty(verdict.StopDoing);
            Assert.Empty(verdict.MissingTables);
        }

        [Fact]
        public void AntiFixation_Example1_FoodFarmsAlreadyMet_DoesNotBlockWeapons()
        {
            // Colony already planted recommended farm cells (66/66) and has a cook bill with 3.5 days food,
            // while 3 capable colonists have 0 weapons. Must prioritize weapons and forbid expanding farms.
            var input = HealthyBaseline();
            input.DaysWorth = 3.5;
            input.FoodFarmCells = 66;
            input.RecommendedFarmCells = 66;
            input.ArmedCapable = 0;
            input.UnarmedCapable = 3;
            input.RangedArmed = 0;
            input.HuntingReady = false;
            input.LooseWeapons = 3;
            input.ForbiddenWeapons = 3;

            var verdict = ColonyPriorityOps.Evaluate(input);

            Assert.Equal(ColonyPriorityOps.StatusOk, verdict.FoodStatus);
            Assert.True(verdict.FarmTargetMet);
            Assert.True(verdict.StopExpandingFarms);
            Assert.Equal(ColonyPriorityOps.StatusCritical, verdict.WeaponsStatus);
            Assert.Equal(ColonyPriorityOps.TierWeapons, verdict.TopPriority);
            Assert.Contains("expand_farms", verdict.StopDoing);
            Assert.Contains("unforbid", verdict.Reason);
        }

        [Fact]
        public void AntiFixation_Example1b_StarvingWithFarmsCovered_SaysDoNotAddMoreFarms()
        {
            var input = HealthyBaseline();
            input.DaysWorth = 1.1;
            input.FoodFarmCells = 80;
            input.RecommendedFarmCells = 66;

            var verdict = ColonyPriorityOps.Evaluate(input);

            Assert.Equal(ColonyPriorityOps.TierFood, verdict.TopPriority);
            Assert.Equal(ColonyPriorityOps.StatusCritical, verdict.TopStatus);
            Assert.True(verdict.Starving);
            Assert.True(verdict.StopExpandingFarms);
            Assert.Contains("do not add more farms", verdict.Reason);
            Assert.Contains("expand_farms", verdict.StopDoing);
        }

        [Fact]
        public void AntiFixation_Example2_BasicWeaponsSatisfied_AdvancesToColdAndBeds()
        {
            // Every capable colonist has a basic weapon (short bow / club) and hunting is ready,
            // while colonists are freezing and missing roofed beds. Weapons must be ok and stopped from upgrading.
            var input = HealthyBaseline();
            input.ColdExposedNow = 3;
            input.RoofedBeds = 0;
            input.ExtremeBreakRisk = 1;

            var verdict = ColonyPriorityOps.Evaluate(input);

            Assert.Equal(ColonyPriorityOps.StatusOk, verdict.WeaponsStatus);
            Assert.True(verdict.BasicWeaponsSufficient);
            Assert.Equal(ColonyPriorityOps.TierApparel, verdict.TopPriority);
            Assert.Equal(ColonyPriorityOps.StatusCritical, verdict.TopStatus);
            Assert.Contains("upgrade_weapons", verdict.StopDoing);

            // Once cold exposure is fixed, mood break risk / missing beds take priority — never weapon upgrades.
            input.ColdExposedNow = 0;
            var verdict2 = ColonyPriorityOps.Evaluate(input);
            Assert.Equal(ColonyPriorityOps.TierMood, verdict2.TopPriority);
            Assert.Contains("upgrade_weapons", verdict2.StopDoing);

            input.ExtremeBreakRisk = 0;
            input.MinMoodPct = 60.0;
            var verdict3 = ColonyPriorityOps.Evaluate(input);
            Assert.Equal(ColonyPriorityOps.TierHousing, verdict3.TopPriority);
            Assert.Contains("upgrade_weapons", verdict3.StopDoing);
        }

        [Fact]
        public void NonViolentColonist_DoesNotBlockWeaponsSufficiency()
        {
            var input = HealthyBaseline();
            input.Colonists = 4;
            input.RoofedBeds = 4;
            input.CapableFighters = 3;
            input.ArmedCapable = 3;
            input.UnarmedCapable = 0;

            var verdict = ColonyPriorityOps.Evaluate(input);

            Assert.Equal(ColonyPriorityOps.StatusOk, verdict.WeaponsStatus);
            Assert.True(verdict.BasicWeaponsSufficient);
            Assert.Equal(ColonyPriorityOps.TierGrowth, verdict.TopPriority);
        }

        [Fact]
        public void CriticalOutranksWarning_AcrossAllSixTiers()
        {
            // Food warning (low buffer <5d, no farm yet) must yield to critical housing (0 roofed beds)
            var input = HealthyBaseline();
            input.DaysWorth = 3.2;
            input.FoodFarmCells = 0;
            input.RoofedBeds = 0;

            var verdict = ColonyPriorityOps.Evaluate(input);

            Assert.Equal(ColonyPriorityOps.StatusWarning, verdict.FoodStatus);
            Assert.Equal(ColonyPriorityOps.StatusCritical, verdict.HousingStatus);
            Assert.Equal(ColonyPriorityOps.TierHousing, verdict.TopPriority);
        }

        [Fact]
        public void PriorityOrder_HealthBeatsFoodBeatsWeaponsBeatsApparelBeatsMoodBeatsHousing()
        {
            var input = HealthyBaseline();
            input.BleedingCount = 1;
            input.DaysWorth = 0.5;
            input.ArmedCapable = 0;
            input.UnarmedCapable = 3;
            input.ColdExposedNow = 3;
            input.ExtremeBreakRisk = 2;
            input.RoofedBeds = 0;

            Assert.Equal(ColonyPriorityOps.TierHealth, ColonyPriorityOps.Evaluate(input).TopPriority);

            input.BleedingCount = 0;
            Assert.Equal(ColonyPriorityOps.TierFood, ColonyPriorityOps.Evaluate(input).TopPriority);

            input.DaysWorth = 7.0;
            Assert.Equal(ColonyPriorityOps.TierWeapons, ColonyPriorityOps.Evaluate(input).TopPriority);

            input.ArmedCapable = 3;
            input.UnarmedCapable = 0;
            Assert.Equal(ColonyPriorityOps.TierApparel, ColonyPriorityOps.Evaluate(input).TopPriority);

            input.ColdExposedNow = 0;
            Assert.Equal(ColonyPriorityOps.TierMood, ColonyPriorityOps.Evaluate(input).TopPriority);

            input.ExtremeBreakRisk = 0;
            Assert.Equal(ColonyPriorityOps.TierHousing, ColonyPriorityOps.Evaluate(input).TopPriority);
        }

        [Fact]
        public void WorstCaseColonyNeedsPayloadShape_FitsStrictlyUnderSmokeTest2048ByteCap()
        {
            var input = HealthyBaseline();
            input.DaysWorth = 1.2;
            input.FoodFarmCells = 0;
            input.ArmedCapable = 1;
            input.UnarmedCapable = 2;
            input.HuntingReady = false;
            input.ColdExposedNow = 2;
            input.ExtremeBreakRisk = 1;
            input.RoofedBeds = 1;
            input.UnroofedBeds = 2;
            input.HasDining = false;
            input.HasJoy = false;
            input.HasCookTable = false;
            input.HasButcher = false;
            input.HasTailor = false;
            input.HasCraftWeaponTable = false;
            input.HasResearchBench = false;

            var v = ColonyPriorityOps.Evaluate(input);
            var wounded = Enumerable.Range(1, 5)
                .Select(i => new { id = 10000 + i, name = "ColonistLongName_" + i, health = 0.45 })
                .ToList();

            var payload = new
            {
                priority = new
                {
                    top = v.TopPriority,
                    status = v.TopStatus,
                    reason = v.Reason,
                    sufficient = v.Sufficient,
                    stop_doing = v.StopDoing
                },
                food = new
                {
                    nutrition_total = 2.7,
                    days_worth = 1.2,
                    starving = v.Starving,
                    low_food = v.LowFood,
                    farm_cells = input.FoodFarmCells,
                    recommended_cells = input.RecommendedFarmCells,
                    farm_target_met = v.FarmTargetMet,
                    has_cook_bill = input.HasCookBill,
                    status = v.FoodStatus
                },
                health = new
                {
                    wounded = wounded,
                    downed_count = input.DownedCount,
                    sick_count = input.SickCount,
                    bleeding_count = input.BleedingCount,
                    thermal_ill_count = input.ThermalIllCount,
                    status = v.HealthStatus
                },
                weapons = new
                {
                    capable = input.CapableFighters,
                    armed = input.ArmedCapable,
                    unarmed = input.UnarmedCapable,
                    ranged_armed = input.RangedArmed,
                    hunting_ready = input.HuntingReady,
                    loose_weapons = input.LooseWeapons,
                    forbidden_weapons = input.ForbiddenWeapons,
                    status = v.WeaponsStatus
                },
                apparel = new
                {
                    cold_unprotected = input.ColdExposedNow,
                    heat_unprotected = input.HeatExposedNow,
                    cold_risk_season = input.ColdRiskSeason,
                    heat_risk_season = input.HeatRiskSeason,
                    naked = input.NakedCount,
                    tattered = input.TatteredCount,
                    loose_apparel = input.LooseApparel,
                    forbidden_apparel = input.ForbiddenApparel,
                    status = v.ApparelStatus
                },
                mood = new
                {
                    mental_state_count = input.MentalStateCount,
                    extreme_risk = input.ExtremeBreakRisk,
                    major_risk = input.MajorBreakRisk,
                    minor_risk = input.MinorBreakRisk,
                    min_mood_pct = 18.0,
                    worst_pawn_id = input.WorstMoodPawnId,
                    status = v.MoodStatus
                },
                housing = new
                {
                    roofed_beds = input.RoofedBeds,
                    unroofed_beds = input.UnroofedBeds,
                    colonists = input.Colonists,
                    cold_bedrooms = input.ColdBedrooms,
                    hot_bedrooms = input.HotBedrooms,
                    has_dining = input.HasDining,
                    has_joy = input.HasJoy,
                    missing_tables = v.MissingTables,
                    status = v.HousingStatus
                },
                needs = new
                {
                    hungriest = new { id = 10001, food = 0.12 },
                    exhausted = new { id = 10002, rest = 0.15 }
                },
                power = new { output = 1200.0, draw = 800.0, deficit = false },
                threats = new { hostiles_count = 0, mental_state_count = 0 },
                environment = new
                {
                    outdoor_temp_c = -4.2,
                    temp_day = 3.0,
                    temp_night = -11.0,
                    cold_danger = true,
                    hot_danger = false
                },
                time = new { day = 12.4 }
            };

            string json = JsonConvert.SerializeObject(payload);
            int bytes = Encoding.UTF8.GetByteCount(json);
            Assert.True(bytes < 2048, $"get_colony_needs payload reached {bytes} bytes (smoke_test cap is 2048)");
        }
    }
}
