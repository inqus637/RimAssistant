using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RimAssistant.Automations;
using Xunit;

namespace RimAssistant.Tests
{
    public class GoalOpsTests
    {
        [Fact]
        public void CountWood_CountsOnlySpawnedNonBurningWoodLogStacks()
        {
            var samples = new List<GoalOps.GoalThingSample>
            {
                new GoalOps.GoalThingSample { DefName = "WoodLog", Count = 30, Spawned = true, Burning = false },
                new GoalOps.GoalThingSample { DefName = "WoodLog", Count = 15, Spawned = true, Burning = false },
                new GoalOps.GoalThingSample { DefName = "SteelLog", Count = 50, Spawned = true, Burning = false }, // not WoodLog
                new GoalOps.GoalThingSample { DefName = "WoodLog", Count = 20, Spawned = false, Burning = false }, // not spawned
                new GoalOps.GoalThingSample { DefName = "WoodLog", Count = 10, Spawned = true, Burning = true },   // burning
                null // a null element must not crash the method
            };

            int count = GoalOps.CountWood(samples);

            Assert.Equal(45, count);
            Assert.Equal(0, GoalOps.CountWood(null));
        }

        [Fact]
        public void CountFood_CountsOnlySpawnedNonRottenNonBurningFood()
        {
            var samples = new List<GoalOps.GoalThingSample>
            {
                new GoalOps.GoalThingSample { DefName = "MealSimple", IsFood = true, Plant = false, Rotten = false, Count = 20, Spawned = true, Burning = false },
                new GoalOps.GoalThingSample { DefName = "RawPotatoes", IsFood = true, Plant = false, Rotten = false, Count = 15, Spawned = true, Burning = false },
                new GoalOps.GoalThingSample { DefName = "Plant_Potato", IsFood = true, Plant = true, Rotten = false, Count = 100, Spawned = true, Burning = false }, // growing plant
                new GoalOps.GoalThingSample { DefName = "MealSimple", IsFood = true, Plant = false, Rotten = true, Count = 30, Spawned = true, Burning = false },    // rotten
                new GoalOps.GoalThingSample { DefName = "RawMeat", IsFood = true, Plant = false, Rotten = false, Count = 10, Spawned = true, Burning = true },       // burning
                new GoalOps.GoalThingSample { DefName = "MealFine", IsFood = true, Plant = false, Rotten = false, Count = 25, Spawned = false, Burning = false },   // not spawned
                new GoalOps.GoalThingSample { DefName = "WoodLog", IsFood = false, Plant = false, Rotten = false, Count = 50, Spawned = true, Burning = false },     // wood is not food
                new GoalOps.GoalThingSample { DefName = "Steel", IsFood = false, Plant = false, Rotten = false, Count = 100, Spawned = true, Burning = false },      // not food
                null
            };

            int count = GoalOps.CountFood(samples);

            Assert.Equal(35, count);
            Assert.Equal(0, GoalOps.CountFood(null));
        }

        [Fact]
        public void CountFood_GrowingPlantsAndWoodDoNotCountAsFood()
        {
            var samples = new List<GoalOps.GoalThingSample>
            {
                // Growing plants have IsFood = true but Plant = true -> not counted as food until harvest
                new GoalOps.GoalThingSample { DefName = "Plant_Potato", IsFood = true, Plant = true, Rotten = false, Count = 200, Spawned = true, Burning = false },
                new GoalOps.GoalThingSample { DefName = "Plant_Corn", IsFood = true, Plant = true, Rotten = false, Count = 500, Spawned = true, Burning = false },
                // Negative test: WoodLog does not count as food (IsFood = false)
                new GoalOps.GoalThingSample { DefName = "WoodLog", IsFood = false, Plant = false, Rotten = false, Count = 300, Spawned = true, Burning = false },
                // Cut meals and raw food (Plant = false, IsFood = true) do count
                new GoalOps.GoalThingSample { DefName = "Meal", IsFood = true, Plant = false, Rotten = false, Count = 10, Spawned = true, Burning = false },
                new GoalOps.GoalThingSample { DefName = "RawPotatoes", IsFood = true, Plant = false, Rotten = false, Count = 25, Spawned = true, Burning = false }
            };

            int count = GoalOps.CountFood(samples);

            Assert.Equal(35, count);
        }

        [Fact]
        public void IsGoalResource_AllowsOnlyWoodLogAndFood()
        {
            Assert.True(GoalOps.IsGoalResource("WoodLog"));
            Assert.True(GoalOps.IsGoalResource("Food"));
            Assert.True(GoalOps.IsGoalResource("  WoodLog  "));
            Assert.True(GoalOps.IsGoalResource(" Food "));

            Assert.False(GoalOps.IsGoalResource("Meal"));
            Assert.False(GoalOps.IsGoalResource("SteelLog"));
            Assert.False(GoalOps.IsGoalResource(""));
            Assert.False(GoalOps.IsGoalResource("   "));
            Assert.False(GoalOps.IsGoalResource(null));
            Assert.False(GoalOps.IsGoalResource("woodlog"));
            Assert.False(GoalOps.IsGoalResource("food"));
        }

        [Fact]
        public void ColonyGoal_RoundTripJson_PreservesPropertiesAndIgnoresLastPassSummary()
        {
            Assert.True(new ColonyGoal().foragingEnabled);

            var original = new List<ColonyGoal>
            {
                new ColonyGoal
                {
                    id = 1,
                    resource = "WoodLog",
                    target = 250,
                    enabled = true,
                    huntingEnabled = false,
                    foragingEnabled = true,
                    lastPassSummary = "120/250 (+15)"
                },
                new ColonyGoal
                {
                    id = 2,
                    resource = "Food",
                    target = 400,
                    enabled = false,
                    huntingEnabled = true,
                    foragingEnabled = false,
                    lastPassSummary = "400/400 (goal met)"
                }
            };

            string json = JsonConvert.SerializeObject(original);

            Assert.DoesNotContain("lastPassSummary", json);
            Assert.Contains("\"foragingEnabled\":true", json);
            Assert.Contains("\"foragingEnabled\":false", json);

            List<ColonyGoal> restored = JsonConvert.DeserializeObject<List<ColonyGoal>>(json);

            Assert.NotNull(restored);
            Assert.Equal(2, restored.Count);

            Assert.Equal(1, restored[0].id);
            Assert.Equal("WoodLog", restored[0].resource);
            Assert.Equal(250, restored[0].target);
            Assert.True(restored[0].enabled);
            Assert.False(restored[0].huntingEnabled);
            Assert.True(restored[0].foragingEnabled);
            Assert.Null(restored[0].lastPassSummary);

            Assert.Equal(2, restored[1].id);
            Assert.Equal("Food", restored[1].resource);
            Assert.Equal(400, restored[1].target);
            Assert.False(restored[1].enabled);
            Assert.True(restored[1].huntingEnabled);
            Assert.False(restored[1].foragingEnabled);
            Assert.Null(restored[1].lastPassSummary);
        }

        [Fact]
        public void IsFoodResource_AllowsOnlyFood()
        {
            Assert.True(GoalOps.IsFoodResource("Food"));
            Assert.True(GoalOps.IsFoodResource("  Food  "));
            Assert.False(GoalOps.IsFoodResource("Meal"));
            Assert.False(GoalOps.IsFoodResource("WoodLog"));
            Assert.False(GoalOps.IsFoodResource(""));
            Assert.False(GoalOps.IsFoodResource(null));
        }

        [Fact]
        public void PlanGoalRuleTemplates_WoodLog_CreatesOneRowWithParameters()
        {
            var goal = new ColonyGoal
            {
                id = 1,
                resource = "WoodLog",
                target = 300,
                enabled = true
            };

            List<GoalOps.GoalRuleTemplate> templates = GoalOps.PlanGoalRuleTemplates(goal);

            Assert.Single(templates);
            GoalOps.GoalRuleTemplate t = templates[0];
            Assert.Equal("plantsMature", t.selectorType);
            Assert.Equal("CutPlant", t.action);
            Assert.Equal(3, t.areaRef); // Base
            Assert.Equal(30, t.radiusCells);
            Assert.False(t.wildOnly);
            Assert.False(t.skipAggressive);
            Assert.Equal(10, t.limitPerPass);
            Assert.Equal(15000, t.intervalTicks);
            Assert.Equal("yield", t.sortMode);
            Assert.Equal("WoodLog", t.triggerDefName);
            Assert.Equal(300, t.triggerCount);
            Assert.Equal(0, t.priority);
            Assert.Equal("Wood Chopping", t.name);
        }

        [Fact]
        public void PlanGoalRuleTemplates_FoodWithoutHunting_CreatesExactlyOneForagingTemplate()
        {
            var goal = new ColonyGoal
            {
                id = 2,
                resource = "Food",
                target = 500,
                enabled = true,
                huntingEnabled = false,
                foragingEnabled = true
            };

            List<GoalOps.GoalRuleTemplate> templates = GoalOps.PlanGoalRuleTemplates(goal);

            Assert.Single(templates);

            // Foraging
            GoalOps.GoalRuleTemplate foraging = templates[0];
            Assert.Equal("plantsHarvestable", foraging.selectorType);
            Assert.Equal("HarvestPlant", foraging.action);
            Assert.Equal(0, foraging.areaRef); // None
            Assert.True(foraging.wildOnly);
            Assert.False(foraging.skipAggressive);
            Assert.Equal(10, foraging.limitPerPass);
            Assert.Equal(15000, foraging.intervalTicks);
            Assert.Equal("yield", foraging.sortMode);
            Assert.Equal("Food", foraging.triggerDefName);
            Assert.Equal(500, foraging.triggerCount);
            Assert.Equal(1, foraging.priority);
            Assert.Equal("Foraging", foraging.name);
        }

        [Fact]
        public void PlanGoalRuleTemplates_FoodWithHunting_CreatesTwoTemplatesInPriorityOrder()
        {
            var goal = new ColonyGoal
            {
                id = 3,
                resource = "Food",
                target = 450,
                enabled = true,
                huntingEnabled = true,
                foragingEnabled = true
            };

            List<GoalOps.GoalRuleTemplate> templates = GoalOps.PlanGoalRuleTemplates(goal);

            Assert.Equal(2, templates.Count);

            // 1. Foraging
            Assert.Equal("plantsHarvestable", templates[0].selectorType);
            Assert.Equal("HarvestPlant", templates[0].action);
            Assert.True(templates[0].wildOnly);
            Assert.Equal(1, templates[0].priority);
            Assert.Equal("Foraging", templates[0].name);

            // 2. Hunting
            GoalOps.GoalRuleTemplate hunt = templates[1];
            Assert.Equal("animalsWild", hunt.selectorType);
            Assert.Equal("Hunt", hunt.action);
            Assert.Equal(0, hunt.areaRef); // None
            Assert.False(hunt.wildOnly);
            Assert.False(hunt.skipAggressive);
            Assert.Equal(4, hunt.limitPerPass);
            Assert.Equal(15000, hunt.intervalTicks);
            Assert.Equal("hunt", hunt.sortMode);
            Assert.Equal("Food", hunt.triggerDefName);
            Assert.Equal(450, hunt.triggerCount);
            Assert.Equal(2, hunt.priority);
            Assert.Equal("Hunting", hunt.name);
        }

        [Fact]
        public void PlanGoalRuleTemplates_FoodWithoutForaging_HasNoHarvestPlant_HuntingRemains()
        {
            var goal = new ColonyGoal
            {
                id = 6,
                resource = "Food",
                target = 450,
                enabled = true,
                huntingEnabled = true,
                foragingEnabled = false
            };

            List<GoalOps.GoalRuleTemplate> templates = GoalOps.PlanGoalRuleTemplates(goal);

            Assert.Single(templates);
            Assert.DoesNotContain(templates, t => t.action == "HarvestPlant" || t.selectorType == "plantsHarvestable");
            Assert.Equal("Hunt", templates[0].action);
            Assert.Equal("Hunting", templates[0].name);
        }

        [Fact]
        public void PlanGoalRuleTemplates_FoodForagingOnly_NoHunting()
        {
            var goal = new ColonyGoal
            {
                id = 7,
                resource = "Food",
                target = 450,
                enabled = true,
                huntingEnabled = false,
                foragingEnabled = true
            };

            List<GoalOps.GoalRuleTemplate> templates = GoalOps.PlanGoalRuleTemplates(goal);

            Assert.Single(templates);
            Assert.Equal("HarvestPlant", templates[0].action);
            Assert.Equal("plantsHarvestable", templates[0].selectorType);
            Assert.Equal("Foraging", templates[0].name);
            Assert.DoesNotContain(templates, t => t.action == "Hunt");
        }

        [Fact]
        public void PlanGoalRuleTemplates_Food_HasNoTemplateWithNonWildHarvest()
        {
            var goalWithHunt = new ColonyGoal { resource = "Food", target = 100, enabled = true, huntingEnabled = true };
            var goalNoHunt = new ColonyGoal { resource = "Food", target = 100, enabled = true, huntingEnabled = false };

            List<GoalOps.GoalRuleTemplate> t1 = GoalOps.PlanGoalRuleTemplates(goalWithHunt);
            List<GoalOps.GoalRuleTemplate> t2 = GoalOps.PlanGoalRuleTemplates(goalNoHunt);

            Assert.DoesNotContain(t1, t => t.action == "HarvestPlant" && !t.wildOnly);
            Assert.DoesNotContain(t2, t => t.action == "HarvestPlant" && !t.wildOnly);
        }

        [Fact]
        public void PlanGoalRuleTemplates_DisabledGoal_ReturnsEmptyList()
        {
            var goal = new ColonyGoal
            {
                id = 4,
                resource = "Food",
                target = 200,
                enabled = false,
                huntingEnabled = true
            };

            Assert.Empty(GoalOps.PlanGoalRuleTemplates(goal));
            Assert.Empty(GoalOps.PlanGoalRuleTemplates(null));
        }

        [Fact]
        public void PlanGoalRuleTemplates_TargetChange_UpdatesTriggerCountInAllFoodRows()
        {
            var goal = new ColonyGoal
            {
                id = 5,
                resource = "Food",
                target = 100,
                enabled = true,
                huntingEnabled = true
            };

            List<GoalOps.GoalRuleTemplate> t1 = GoalOps.PlanGoalRuleTemplates(goal);
            Assert.All(t1, t => Assert.Equal(100, t.triggerCount));

            goal.target = 750;
            List<GoalOps.GoalRuleTemplate> t2 = GoalOps.PlanGoalRuleTemplates(goal);
            Assert.All(t2, t => Assert.Equal(750, t.triggerCount));
        }

        [Fact]
        public void TryParseGoalProposal_SuccessfulParsingOfValidArguments()
        {
            var args1 = new JObject
            {
                ["resource"] = "WoodLog",
                ["target"] = 350,
                ["enabled"] = true
            };
            Assert.True(GoalOps.TryParseGoalProposal(args1, out var draft1, out string err1));
            Assert.Null(err1);
            Assert.NotNull(draft1);
            Assert.Equal("WoodLog", draft1.resource);
            Assert.Equal(350, draft1.target);
            Assert.True(draft1.enabled);

            // Enabled defaults to true
            var args2 = new JObject
            {
                ["resource"] = "Food",
                ["target"] = 500
            };
            Assert.True(GoalOps.TryParseGoalProposal(args2, out var draft2, out string err2));
            Assert.Null(err2);
            Assert.NotNull(draft2);
            Assert.Equal("Food", draft2.resource);
            Assert.Equal(500, draft2.target);
            Assert.True(draft2.enabled);

            // Enabled false
            var args3 = new JObject
            {
                ["resource"] = "Food",
                ["target"] = 100,
                ["enabled"] = false
            };
            Assert.True(GoalOps.TryParseGoalProposal(args3, out var draft3, out string err3));
            Assert.Null(err3);
            Assert.NotNull(draft3);
            Assert.False(draft3.enabled);

            // resource trimming
            var args4 = new JObject
            {
                ["resource"] = "  WoodLog  ",
                ["target"] = 200
            };
            Assert.True(GoalOps.TryParseGoalProposal(args4, out var draft4, out string err4));
            Assert.Equal("WoodLog", draft4.resource);

            // target boundaries: 1 and 9999
            var argsMin = new JObject { ["resource"] = "WoodLog", ["target"] = 1 };
            Assert.True(GoalOps.TryParseGoalProposal(argsMin, out var draftMin, out _));
            Assert.Equal(1, draftMin.target);

            var argsMax = new JObject { ["resource"] = "WoodLog", ["target"] = 9999 };
            Assert.True(GoalOps.TryParseGoalProposal(argsMax, out var draftMax, out _));
            Assert.Equal(9999, draftMax.target);
        }

        [Fact]
        public void TryParseGoalProposal_ErrorsOnInvalidArguments()
        {
            // null
            Assert.False(GoalOps.TryParseGoalProposal(null, out _, out string errNull));
            Assert.NotNull(errNull);

            // Extra args
            var argsExtra = new JObject
            {
                ["resource"] = "WoodLog",
                ["target"] = 100,
                ["unknown_field"] = "bad"
            };
            Assert.False(GoalOps.TryParseGoalProposal(argsExtra, out _, out string errExtra));
            Assert.Contains("unexpected argument(s)", errExtra);

            // resource missing
            var argsNoRes = new JObject { ["target"] = 100 };
            Assert.False(GoalOps.TryParseGoalProposal(argsNoRes, out _, out string errNoRes));
            Assert.NotNull(errNoRes);

            // invalid resource
            var argsBadRes = new JObject { ["resource"] = "Steel", ["target"] = 100 };
            Assert.False(GoalOps.TryParseGoalProposal(argsBadRes, out _, out string errBadRes));
            Assert.Contains("WoodLog", errBadRes);

            // target missing
            var argsNoTarget = new JObject { ["resource"] = "WoodLog" };
            Assert.False(GoalOps.TryParseGoalProposal(argsNoTarget, out _, out string errNoTarget));
            Assert.NotNull(errNoTarget);

            // target < 1
            var argsZeroTarget = new JObject { ["resource"] = "WoodLog", ["target"] = 0 };
            Assert.False(GoalOps.TryParseGoalProposal(argsZeroTarget, out _, out string errZeroTarget));
            Assert.Contains("1 and 9999", errZeroTarget);

            // target > 9999
            var argsHugeTarget = new JObject { ["resource"] = "WoodLog", ["target"] = 10000 };
            Assert.False(GoalOps.TryParseGoalProposal(argsHugeTarget, out _, out string errHugeTarget));
            Assert.Contains("1 and 9999", errHugeTarget);

            // enabled is not a boolean
            var argsBadEnabled = new JObject
            {
                ["resource"] = "WoodLog",
                ["target"] = 100,
                ["enabled"] = "true"
            };
            Assert.False(GoalOps.TryParseGoalProposal(argsBadEnabled, out _, out string errBadEnabled));
            Assert.Contains("boolean", errBadEnabled);

            // resource is not a string (number)
            var argsResNum = new JObject { ["resource"] = 123, ["target"] = 100 };
            Assert.False(GoalOps.TryParseGoalProposal(argsResNum, out _, out string errResNum));
            Assert.Contains("string", errResNum);

            // resource is an empty string or whitespace
            var argsResEmpty = new JObject { ["resource"] = "", ["target"] = 100 };
            Assert.False(GoalOps.TryParseGoalProposal(argsResEmpty, out _, out _));

            var argsResSpace = new JObject { ["resource"] = "   ", ["target"] = 100 };
            Assert.False(GoalOps.TryParseGoalProposal(argsResSpace, out _, out _));

            // target is negative
            var argsNegTarget = new JObject { ["resource"] = "WoodLog", ["target"] = -10 };
            Assert.False(GoalOps.TryParseGoalProposal(argsNegTarget, out _, out string errNegTarget));
            Assert.Contains("1 and 9999", errNegTarget);

            // target is a string (not an integer token)
            var argsStrTarget = new JObject { ["resource"] = "WoodLog", ["target"] = "350" };
            Assert.False(GoalOps.TryParseGoalProposal(argsStrTarget, out _, out string errStrTarget));
            Assert.Contains("integer", errStrTarget);
        }

        [Fact]
        public void PipelineRule_JsonRoundTrip_PreservesGoalIdAndPriority()
        {
            var rule = new PipelineRule
            {
                id = 42,
                name = "Goal-generated rule",
                enabled = true,
                goalId = 7,
                priority = 2,
                trigger = new TriggerDef { mode = PipelineTriggerMode.Stock, thingDefName = "Food", count = 500 },
                source = new SourceDef { selectorType = "animalsWild", wildOnly = false, skipAggressive = true },
                action = new ActionDef { designationDefName = "Hunt", cleanup = CleanupPolicy.OwnOnly }
            };

            string json = JsonConvert.SerializeObject(rule);
            Assert.Contains("\"goalId\":7", json);
            Assert.Contains("\"priority\":2", json);

            var restored = JsonConvert.DeserializeObject<PipelineRule>(json);
            Assert.NotNull(restored);
            Assert.Equal(42, restored.id);
            Assert.Equal(7, restored.goalId);
            Assert.Equal(2, restored.priority);
            Assert.Equal("Goal-generated rule", restored.name);

            // Legacy save migration: JSON without goalId and priority deserializes goalId = -1 and priority = 0
            string legacyJson = "{\"id\":10,\"name\":\"Classic Rule\",\"enabled\":true}";
            var legacyRule = JsonConvert.DeserializeObject<PipelineRule>(legacyJson);
            Assert.NotNull(legacyRule);
            Assert.Equal(10, legacyRule.id);
            Assert.Equal(-1, legacyRule.goalId);
            Assert.Equal(0, legacyRule.priority);
        }

        [Fact]
        public void PendingGoalProposal_RoundTripJson_SerializesAllFields()
        {
            var original = new PendingGoalProposal
            {
                resource = "WoodLog",
                target = 450,
                enabled = true,
                createdTick = 12345
            };

            string json = JsonConvert.SerializeObject(original);
            var restored = JsonConvert.DeserializeObject<PendingGoalProposal>(json);

            Assert.NotNull(restored);
            Assert.Equal("WoodLog", restored.resource);
            Assert.Equal(450, restored.target);
            Assert.True(restored.enabled);
            Assert.Equal(12345, restored.createdTick);
        }

        [Fact]
        public void EnsureGoalDefaults_OnEmptyList_AddsTwoGoalsWithDefaultsAndUniqueIds()
        {
            var goals = new List<ColonyGoal>();
            List<ColonyGoal> result = GoalOps.EnsureGoalDefaults(goals);

            Assert.Same(goals, result);
            Assert.Equal(2, goals.Count);

            ColonyGoal woodGoal = goals.Find(g => g.resource == "WoodLog");
            Assert.NotNull(woodGoal);
            Assert.Equal(350, woodGoal.target);
            Assert.True(woodGoal.enabled);
            Assert.False(woodGoal.huntingEnabled);
            Assert.True(woodGoal.foragingEnabled);

            ColonyGoal foodGoal = goals.Find(g => g.resource == "Food");
            Assert.NotNull(foodGoal);
            Assert.Equal(400, foodGoal.target);
            Assert.True(foodGoal.enabled);
            Assert.True(foodGoal.huntingEnabled);
            Assert.True(foodGoal.foragingEnabled);

            Assert.NotEqual(woodGoal.id, foodGoal.id);
        }

        [Fact]
        public void EnsureGoalDefaults_OnNullList_CreatesAndReturnsTwoGoals()
        {
            List<ColonyGoal> result = GoalOps.EnsureGoalDefaults(null);

            Assert.NotNull(result);
            Assert.Equal(2, result.Count);

            ColonyGoal woodGoal = result.Find(g => g.resource == "WoodLog");
            Assert.NotNull(woodGoal);
            Assert.Equal(350, woodGoal.target);
            Assert.True(woodGoal.enabled);
            Assert.False(woodGoal.huntingEnabled);
            Assert.True(woodGoal.foragingEnabled);

            ColonyGoal foodGoal = result.Find(g => g.resource == "Food");
            Assert.NotNull(foodGoal);
            Assert.Equal(400, foodGoal.target);
            Assert.True(foodGoal.enabled);
            Assert.True(foodGoal.huntingEnabled);
            Assert.True(foodGoal.foragingEnabled);

            Assert.NotEqual(woodGoal.id, foodGoal.id);
        }

        [Fact]
        public void EnsureGoalDefaults_OnNonEmptyList_AddsNothing_Idempotent()
        {
            var goals = new List<ColonyGoal>
            {
                new ColonyGoal { id = 42, resource = "WoodLog", target = 100, enabled = false, huntingEnabled = false }
            };

            List<ColonyGoal> result = GoalOps.EnsureGoalDefaults(goals);

            Assert.Same(goals, result);
            Assert.Single(goals);
            Assert.Equal(42, goals[0].id);
            Assert.Equal(100, goals[0].target);
            Assert.False(goals[0].enabled);
        }

        [Fact]
        public void EnsureGoalDefaults_UsesIdGeneratorOrStartingId()
        {
            var goals = new List<ColonyGoal>();
            int curId = 10;
            GoalOps.EnsureGoalDefaults(goals, () => curId += 5);

            Assert.Equal(2, goals.Count);
            Assert.Equal(15, goals[0].id);
            Assert.Equal(20, goals[1].id);

            var goals2 = new List<ColonyGoal>();
            GoalOps.EnsureGoalDefaults(goals2, 100);
            Assert.Equal(2, goals2.Count);
            Assert.Equal(100, goals2[0].id);
            Assert.Equal(101, goals2[1].id);
        }

        [Fact]
        public void PipelineRule_JsonRoundTrip_PreservesSkipAggressiveFalse()
        {
            var rule = new PipelineRule
            {
                id = 1,
                name = "Hunt Rule",
                source = new SourceDef
                {
                    selectorType = "animalsWild",
                    skipAggressive = false
                },
                sortMode = "hunt"
            };

            string json = JsonConvert.SerializeObject(rule);
            Assert.Contains("\"skipAggressive\":false", json);

            var restored = JsonConvert.DeserializeObject<PipelineRule>(json);
            Assert.NotNull(restored?.source);
            Assert.False(restored.source.skipAggressive);
            Assert.Equal("hunt", restored.sortMode);
        }

        [Fact]
        public void CountWildCorpses_CountsOnlyWildNonForbiddenDeadAnimalCorpses()
        {
            var samples = new List<GoalOps.GoalCorpseSample>
            {
                new GoalOps.GoalCorpseSample { IsCorpseDef = true, IsAnimal = true, Wild = true, Forbidden = false, Dead = true, Spawned = true },
                new GoalOps.GoalCorpseSample { IsCorpseDef = true, IsAnimal = true, Wild = true, Forbidden = false, Dead = true, Spawned = true },
                new GoalOps.GoalCorpseSample { IsCorpseDef = true, IsAnimal = true, Wild = true, Forbidden = true,  Dead = true, Spawned = true }, // forbidden
                new GoalOps.GoalCorpseSample { IsCorpseDef = true, IsAnimal = true, Wild = true, Forbidden = false, Dead = false, Spawned = true }, // not dead
                new GoalOps.GoalCorpseSample { IsCorpseDef = false, IsAnimal = true, Wild = true, Forbidden = false, Dead = true, Spawned = true }, // not a corpse def
                new GoalOps.GoalCorpseSample { IsCorpseDef = true, IsAnimal = false, Wild = true, Forbidden = false, Dead = true, Spawned = true }, // not an animal
                new GoalOps.GoalCorpseSample { IsCorpseDef = true, IsAnimal = true, Wild = false, Forbidden = false, Dead = true, Spawned = true }, // domestic (not wild)
                new GoalOps.GoalCorpseSample { IsCorpseDef = true, IsAnimal = true, Wild = true, Forbidden = false, Dead = true, Spawned = false }, // not spawned
                null
            };

            int count = GoalOps.CountWildCorpses(samples);
            Assert.Equal(2, count);
            Assert.Equal(0, GoalOps.CountWildCorpses(null));
        }

        [Fact]
        public void BuildGoalsSnapshot_FoodGoal_ContainsCarcassesField()
        {
            var woodGoal = new ColonyGoal
            {
                id = 1,
                resource = "WoodLog",
                target = 350,
                enabled = true,
                huntingEnabled = false,
                foragingEnabled = true
            };
            var foodGoal = new ColonyGoal
            {
                id = 2,
                resource = "Food",
                target = 400,
                enabled = true,
                huntingEnabled = true,
                foragingEnabled = true
            };

            var fakeCorpseSamples = new List<GoalOps.GoalCorpseSample>
            {
                new GoalOps.GoalCorpseSample { IsCorpseDef = true, IsAnimal = true, Wild = true, Forbidden = false, Dead = true, Spawned = true },
                new GoalOps.GoalCorpseSample { IsCorpseDef = true, IsAnimal = true, Wild = true, Forbidden = false, Dead = true, Spawned = true },
                new GoalOps.GoalCorpseSample { IsCorpseDef = true, IsAnimal = true, Wild = true, Forbidden = false, Dead = true, Spawned = true }
            };
            int fakeCarcasses = GoalOps.CountWildCorpses(fakeCorpseSamples);

            object snapshotObj = GoalOps.BuildGoalsSnapshot(
                new[] { woodGoal, foodGoal },
                colonyEnabled: true,
                advancedMode: false,
                pendingGoal: null,
                g =>
                {
                    if (string.Equals(g.resource, "Food", StringComparison.OrdinalIgnoreCase))
                    {
                        return (stock: 120, carcasses: fakeCarcasses, assigned: 4);
                    }
                    return (stock: 200, carcasses: 0, assigned: 2);
                });

            string json = JsonConvert.SerializeObject(snapshotObj);
            JObject parsed = JObject.Parse(json);
            JArray goalsArray = (JArray)parsed["goals"];
            Assert.NotNull(goalsArray);
            Assert.Equal(2, goalsArray.Count);

            JObject woodItem = (JObject)goalsArray[0];
            Assert.Equal("WoodLog", (string)woodItem["resource"]);
            Assert.Equal(0, (int)woodItem["carcasses"]);

            JObject foodItem = (JObject)goalsArray[1];
            Assert.Equal("Food", (string)foodItem["resource"]);
            Assert.Equal(3, (int)foodItem["carcasses"]);
            Assert.Equal(120, (int)foodItem["current_stock"]);
        }

        [Fact]
        public void FormatFoodStockLabel_FormatsStringAndTruncatesWhenTooWide()
        {
            string normal = GoalOps.FormatFoodStockLabel(350, 4);
            Assert.Equal("· now: 350 · carcasses: 4 on map", normal);

            string longLabel = GoalOps.FormatFoodStockLabel(99999, 99999, 34);
            Assert.True(longLabel.Length <= 34);
            Assert.EndsWith("…", longLabel);
            Assert.Contains("carcasses:", longLabel);
        }
    }
}
