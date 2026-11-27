using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RimAssistant.Automations;
using Xunit;

namespace RimAssistant.Tests
{
    public class AutomationsOpsTests
    {
        [Fact]
        public void StockWithDesignated_IncludesPositiveDesignatedYields_AndIgnoresNegative()
        {
            int result = AutomationOps.StockWithDesignated(50, new[] { 10, 20, -3 });
            Assert.Equal(80, result);
        }

        [Fact]
        public void CandidateScore_ReturnsExpectedValues_AndOrdering()
        {
            Assert.Equal(double.MaxValue, AutomationOps.CandidateScore(10, 0.0));
            Assert.Equal(5.0, AutomationOps.CandidateScore(5, 1.0));
            Assert.True(AutomationOps.CandidateScore(100, 10.0) > AutomationOps.CandidateScore(1, 5.0));
        }

        [Fact]
        public void SortCandidatesDescending_OrdersCandidatesByScoreDescending()
        {
            var candidates = new List<AutomationCandidate>
            {
                new AutomationCandidate { index = 0, yieldNow = 5, distance = 1.0 },    // score = 5.0
                new AutomationCandidate { index = 1, yieldNow = 100, distance = 100.0 }, // score = 1.0
                new AutomationCandidate { index = 2, yieldNow = 10, distance = 0.0 }     // score = MaxValue
            };

            AutomationOps.SortCandidatesDescending(candidates);

            Assert.Equal(2, candidates[0].index);
            Assert.Equal(0, candidates[1].index);
            Assert.Equal(1, candidates[2].index);
        }

        [Fact]
        public void ShouldRunTick_GatesPassesByInterval()
        {
            Assert.False(AutomationOps.ShouldRunTick(1000, 0, 2500));
            Assert.True(AutomationOps.ShouldRunTick(2500, 0, 2500));
            Assert.False(AutomationOps.ShouldRunTick(3000, 2500, 2500));
            Assert.True(AutomationOps.ShouldRunTick(10, 5, 0));
        }

        [Fact]
        public void ShouldRefreshStockCache_BoundaryConditions_AndTickRewind()
        {
            const int period = 1500;
            Assert.Equal(1500, AutomationOps.StockCacheIntervalTicks);

            // 1. Initial / uninitialized state (lastRefreshTick < 0) -> refresh required
            Assert.True(AutomationOps.ShouldRefreshStockCache(nowTick: 0, lastRefreshTick: -1, periodTicks: period));
            Assert.True(AutomationOps.ShouldRefreshStockCache(nowTick: 5000, lastRefreshTick: -100, periodTicks: period));

            // 2. Tick rewind / world change (nowTick < lastRefreshTick) -> MUST refresh
            Assert.True(AutomationOps.ShouldRefreshStockCache(nowTick: 100, lastRefreshTick: 5000, periodTicks: period));
            Assert.True(AutomationOps.ShouldRefreshStockCache(nowTick: 0, lastRefreshTick: 1, periodTicks: period));

            // 3. Same tick (nowTick == lastRefreshTick) -> do not refresh
            Assert.False(AutomationOps.ShouldRefreshStockCache(nowTick: 1000, lastRefreshTick: 1000, periodTicks: period));

            // 4. Just under period (nowTick - lastRefreshTick == period - 1) -> do not refresh
            Assert.False(AutomationOps.ShouldRefreshStockCache(nowTick: 1000 + period - 1, lastRefreshTick: 1000, periodTicks: period));

            // 5. Exactly period (nowTick - lastRefreshTick == period) -> refresh required
            Assert.True(AutomationOps.ShouldRefreshStockCache(nowTick: 1000 + period, lastRefreshTick: 1000, periodTicks: period));

            // 6. Far above period (nowTick - lastRefreshTick >> period) -> refresh required
            Assert.True(AutomationOps.ShouldRefreshStockCache(nowTick: 1000 + period * 10, lastRefreshTick: 1000, periodTicks: period));

            // 7. Non-positive period (<= 0) -> always refresh
            Assert.True(AutomationOps.ShouldRefreshStockCache(nowTick: 1000, lastRefreshTick: 1000, periodTicks: 0));
            Assert.True(AutomationOps.ShouldRefreshStockCache(nowTick: 1000, lastRefreshTick: 1000, periodTicks: -5));

            // 8. Default parameter matches StockCacheIntervalTicks (1500)
            Assert.False(AutomationOps.ShouldRefreshStockCache(nowTick: 1499, lastRefreshTick: 0));
            Assert.True(AutomationOps.ShouldRefreshStockCache(nowTick: 1500, lastRefreshTick: 0));
        }

        [Fact]
        public void PlanPass_GoalMet_ProducesEmptyAssignAndGoalMetLog()
        {
            var plan = AutomationOps.PlanPass(100, new AutomationCandidate[0], 50, 10, false, "rule#1");

            Assert.True(plan.goalMet);
            Assert.Empty(plan.assign);
            Assert.Single(plan.logLines);
            Assert.Contains("skip (goal met)", plan.logLines[0]);
            Assert.Contains("100/50", plan.logLines[0]);
        }

        [Fact]
        public void PlanPass_RespectsLimitPerPass()
        {
            var candidates = Enumerable.Range(1, 10)
                .Select(i => new AutomationCandidate { index = i, yieldNow = 10, distance = i })
                .ToList();

            var plan = AutomationOps.PlanPass(0, candidates, 1000, 3, false, "rule#1");

            Assert.Equal(3, plan.assign.Count);
            Assert.Equal(3, plan.assignedCount);
            Assert.Equal(30, plan.stockProjected);
            Assert.Contains("assigned 3", plan.logLines[0]);
        }

        [Fact]
        public void PlanPass_StopsWhenTargetReached()
        {
            var candidates = Enumerable.Range(1, 5)
                .Select(i => new AutomationCandidate { index = i, yieldNow = 10, distance = 1.0 })
                .ToList();

            var plan = AutomationOps.PlanPass(0, candidates, 25, 10, false, "rule#1");

            Assert.Equal(3, plan.assign.Count);
            Assert.Equal(30, plan.stockProjected);
        }

        [Fact]
        public void PlanPass_DryRun_AssignsZeroThings_WithDryRunLog()
        {
            var candidates = Enumerable.Range(1, 10)
                .Select(i => new AutomationCandidate { index = i, yieldNow = 10, distance = i })
                .ToList();

            var plan = AutomationOps.PlanPass(0, candidates, 1000, 3, true, "rule#1");

            Assert.Empty(plan.assign);
            Assert.Equal(3, plan.assignedCount);
            Assert.Contains("would assign 3", plan.logLines[0]);
            Assert.Contains("dry-run", plan.logLines[0]);
        }

        [Fact]
        public void PlanPass_NoThreshold_AssignsUpToLimit()
        {
            var candidates = Enumerable.Range(0, 5)
                .Select(i => new AutomationCandidate { index = i, yieldNow = 10, distance = 1.0 })
                .ToList();

            var plan = AutomationOps.PlanPass(999999, candidates, 0, 10, false, "rule#1");

            Assert.False(plan.goalMet);
            Assert.Equal(5, plan.assign.Count);
            Assert.Contains("no-threshold", plan.logLines[0]);
        }

        [Fact]
        public void PlanPass_OrderMatters_FavorsHigherScoreCandidate()
        {
            var a = new AutomationCandidate { index = 0, yieldNow = 10, distance = 100.0 }; // score = 0.1
            var b = new AutomationCandidate { index = 1, yieldNow = 5, distance = 1.0 };     // score = 5.0

            var plan = AutomationOps.PlanPass(0, new[] { a, b }, 100, 1, false, "rule#1");

            Assert.Single(plan.assign);
            Assert.Equal(1, plan.assign[0].index);
        }

        [Fact]
        public void ShouldRemoveAllOwn_OnlyTrueWhenOverfulfilled()
        {
            Assert.True(AutomationOps.ShouldRemoveAllOwn(101, 100));
            Assert.False(AutomationOps.ShouldRemoveAllOwn(100, 100));
            Assert.False(AutomationOps.ShouldRemoveAllOwn(0, 0));
            Assert.False(AutomationOps.ShouldRemoveAllOwn(5, 0));
        }

        [Theory]
        [InlineData(true, CleanupPolicy.OwnOnly, false)]
        [InlineData(true, CleanupPolicy.None, false)]
        [InlineData(false, CleanupPolicy.OwnOnly, true)]
        [InlineData(false, CleanupPolicy.None, false)]
        public void ShouldCleanRuleDesignations_DryRunDisallowsCleanup_LivePassRequiresOwnOnly(bool dryRun, CleanupPolicy policy, bool expected)
        {
            Assert.Equal(expected, AutomationOps.ShouldCleanRuleDesignations(dryRun, policy));
            Assert.Equal(expected, AutomationOps.ShouldCleanRuleDesignations(dryRun, (CleanupPolicy?)policy));
        }

        [Fact]
        public void ShouldCleanRuleDesignations_NullPolicy_ReturnsFalse()
        {
            Assert.False(AutomationOps.ShouldCleanRuleDesignations(false, (CleanupPolicy?)null));
            Assert.False(AutomationOps.ShouldCleanRuleDesignations(true, (CleanupPolicy?)null));
        }

        [Fact]
        public void ClampLimitPerPass_ClampsBetweenOneAndCap()
        {
            Assert.Equal(50, AutomationOps.ClampLimitPerPass(500, 50));
            Assert.Equal(1, AutomationOps.ClampLimitPerPass(0, 50));
            Assert.Equal(1, AutomationOps.ClampLimitPerPass(5, 0));
            Assert.Equal(5, AutomationOps.ClampLimitPerPass(5, 50));
        }

        [Fact]
        public void AppendLogLine_OperatesAsRingBuffer()
        {
            var log = new List<string>();
            for (int i = 0; i < 250; i++)
            {
                AutomationOps.AppendLogLine(log, $"line{i}", 200);
            }

            Assert.Equal(200, log.Count);
            Assert.Equal("line50", log[0]);
            Assert.Equal("line249", log[199]);
        }

        [Fact]
        public void DistanceEuclidTimes2_CalculatesCorrectly()
        {
            double dist = AutomationOps.DistanceEuclidTimes2(3.0, 4.0);
            Assert.Equal(10.0, dist, precision: 9);
        }

        [Fact]
        public void JsonRoundTrip_SerializesAndDeserializesRulesAndPending()
        {
            var rules = new List<PipelineRule>
            {
                new PipelineRule
                {
                    id = 42,
                    name = "Wood Chopping",
                    dryRun = true,
                    trigger = new TriggerDef { mode = PipelineTriggerMode.Stock, thingDefName = "WoodLog", count = 200 },
                    source = new SourceDef { selectorType = "plantsMature", areaRef = AutomationAreaRef.Home, zoneId = 7 },
                    action = new ActionDef { designationDefName = "CutPlant", cleanup = CleanupPolicy.OwnOnly },
                    ownThings = new List<OwnThingRecord>
                    {
                        new OwnThingRecord { thingId = 1001, mapTile = 7 }
                    },
                    ownCells = new List<OwnCellRecord>
                    {
                        new OwnCellRecord { x = 10, z = 20, mapTile = 7 }
                    }
                }
            };
            var pending = new PendingRuleProposal
            {
                name = "Food Gathering",
                trigger = new TriggerDef { mode = PipelineTriggerMode.Stock, count = 150 },
                source = new SourceDef { selectorType = "plantsHarvestable" },
                action = new ActionDef { designationDefName = "HarvestPlant" },
                note = "sample pending note"
            };

            string rulesJson = JsonConvert.SerializeObject(rules);
            string pendingJson = JsonConvert.SerializeObject(pending);

            var deserRules = JsonConvert.DeserializeObject<List<PipelineRule>>(rulesJson);
            var deserPending = JsonConvert.DeserializeObject<PendingRuleProposal>(pendingJson);

            Assert.NotNull(deserRules);
            Assert.Single(deserRules);
            Assert.Equal(42, deserRules[0].id);
            Assert.Equal("Wood Chopping", deserRules[0].name);
            Assert.True(deserRules[0].dryRun);
            Assert.Equal(200, deserRules[0].trigger.count);
            Assert.Equal("WoodLog", deserRules[0].trigger.thingDefName);
            Assert.Equal(PipelineTriggerMode.Stock, deserRules[0].trigger.mode);
            Assert.Equal("plantsMature", deserRules[0].source.selectorType);
            Assert.Equal("CutPlant", deserRules[0].action.designationDefName);
            Assert.Single(deserRules[0].ownThings);
            Assert.Equal(1001, deserRules[0].ownThings[0].thingId);
            Assert.Equal(7, deserRules[0].ownThings[0].mapTile);
            Assert.Single(deserRules[0].ownCells);
            Assert.Equal(10, deserRules[0].ownCells[0].x);
            Assert.Equal(20, deserRules[0].ownCells[0].z);

            Assert.NotNull(deserPending);
            Assert.Equal("sample pending note", deserPending.note);
            Assert.Equal(150, deserPending.trigger.count);
            Assert.Equal("plantsHarvestable", deserPending.source.selectorType);
        }

        [Fact]
        public void PipelineRule_RadiusCells_RoundTripsJson()
        {
            var rule = new PipelineRule
            {
                id = 99,
                name = "Radius Rule",
                source = new SourceDef
                {
                    areaRef = AutomationAreaRef.Base,
                    radiusCells = 45
                }
            };

            string json = JsonConvert.SerializeObject(rule);
            Assert.Contains("\"radiusCells\":45", json);
            Assert.Contains("\"areaRef\":3", json);

            var restored = JsonConvert.DeserializeObject<PipelineRule>(json);
            Assert.NotNull(restored);
            Assert.Equal(AutomationAreaRef.Base, restored.source.areaRef);
            Assert.Equal(45, restored.source.radiusCells);
        }

        [Fact]
        public void AutomationsSnapshot_BaseZoneRule_HasRadiusCellsPresenceAndDefault30()
        {
            var rule = new PipelineRule
            {
                id = 1,
                name = "Wood Chopping",
                source = new SourceDef
                {
                    selectorType = "plantsMature",
                    areaRef = AutomationAreaRef.Base
                }
            };

            // Mirror snapshot DTO structure as returned by GET /api/v1/automations (BuildAutomationsSnapshot)
            var ruleDto = new
            {
                id = rule.id,
                name = rule.name,
                selector_type = rule.source?.selectorType,
                area_ref = rule.source?.areaRef.ToString().ToLowerInvariant(),
                zone_id = rule.source?.zoneId ?? -1,
                radius_cells = rule.source?.radiusCells ?? 30
            };

            string json = JsonConvert.SerializeObject(ruleDto);
            JObject parsed = JObject.Parse(json);

            Assert.True(parsed.ContainsKey("radius_cells"));
            Assert.Equal(30, (int)parsed["radius_cells"]);
            Assert.Equal("base", (string)parsed["area_ref"]);
        }

        [Theory]
        [InlineData("base")]
        [InlineData("BASE")]
        [InlineData("\u0431\u0430\u0437\u0430")]
        [InlineData("\u0411\u0410\u0417\u0430")]
        public void ParseAreaRef_StringBase_ResolvesToBase(string input)
        {
            Assert.Equal(AutomationAreaRef.Base, AutomationMigration.ParseAreaRef(input));
            Assert.Equal(AutomationAreaRef.Base, AutomationMigration.ParseAreaRef(new JValue(input)));
        }

        [Fact]
        public void ParseAreaRef_Int3_ResolvesToBase()
        {
            Assert.Equal(AutomationAreaRef.Base, AutomationMigration.ParseAreaRef(3));
            Assert.Equal(AutomationAreaRef.Base, AutomationMigration.ParseAreaRef(new JValue(3)));
        }

        [Fact]
        public void AutomationMigration_DetectsV0Json()
        {
            Assert.True(AutomationMigration.IsV0Json("[{\"id\":1,\"kind\":0}]"));
            Assert.True(AutomationMigration.IsV0Json("{\"kind\":\"wood\"}"));
            Assert.False(AutomationMigration.IsV0Json("[{\"id\":1,\"trigger\":{}}]"));
            Assert.False(AutomationMigration.IsV0Json(null));
            Assert.False(AutomationMigration.IsV0Json(string.Empty));
        }

        [Fact]
        public void AutomationMigration_MigratesV0WoodJson()
        {
            string json = "[{\"id\":1,\"kind\":0,\"enabled\":true,\"dryRun\":false,\"targetDefName\":\"WoodLog\",\"targetCount\":300,\"areaRef\":1,\"zoneId\":-1,\"mapTile\":5,\"intervalTicks\":2500,\"limitPerPass\":10,\"lastRunTick\":100,\"ownThings\":[{\"thingId\":12,\"mapTile\":5}],\"ownCells\":[]}]";
            var rules = AutomationMigration.MigrateV0Rules(json);

            Assert.NotNull(rules);
            Assert.Single(rules);
            PipelineRule r = rules[0];
            Assert.Equal(1, r.id);
            Assert.Equal(AutomationMigration.WoodName, r.name);
            Assert.True(r.enabled);
            Assert.False(r.dryRun);
            Assert.Equal(5, r.mapTile);
            Assert.Equal(100, r.lastRunTick);
            Assert.Equal(2500, r.intervalTicks);
            Assert.Equal(10, r.limitPerPass);
            Assert.Equal("score", r.sortMode);

            Assert.Equal(PipelineTriggerMode.Stock, r.trigger.mode);
            Assert.Equal("WoodLog", r.trigger.thingDefName);
            Assert.Equal(300, r.trigger.count);

            Assert.Equal("plantsMature", r.source.selectorType);
            Assert.Equal(AutomationAreaRef.Home, r.source.areaRef);
            Assert.Equal(-1, r.source.zoneId);
            Assert.Empty(r.source.defNames);
            Assert.False(r.source.wildOnly);

            Assert.Equal("CutPlant", r.action.designationDefName);
            Assert.Equal(CleanupPolicy.OwnOnly, r.action.cleanup);

            Assert.Single(r.ownThings);
            Assert.Equal(12, r.ownThings[0].thingId);
            Assert.Equal(5, r.ownThings[0].mapTile);
        }

        [Fact]
        public void AutomationMigration_MigratesV0FoodJson()
        {
            string json = "[{\"id\":2,\"kind\":1,\"targetDefName\":\"MealSimple\",\"targetCount\":50}]";
            var rules = AutomationMigration.MigrateV0Rules(json);

            Assert.NotNull(rules);
            Assert.Single(rules);
            PipelineRule r = rules[0];
            Assert.Equal(2, r.id);
            Assert.Equal(AutomationMigration.FoodName, r.name);
            Assert.Equal(PipelineTriggerMode.Stock, r.trigger.mode);
            Assert.Equal("MealSimple", r.trigger.thingDefName);
            Assert.Equal(50, r.trigger.count);
            Assert.Equal("plantsHarvestable", r.source.selectorType);
            Assert.Empty(r.source.defNames);
            Assert.True(r.source.wildOnly);
            Assert.Equal("HarvestPlant", r.action.designationDefName);
            Assert.Equal(CleanupPolicy.OwnOnly, r.action.cleanup);
        }

        [Fact]
        public void AutomationMigration_MigratesV0SowJson()
        {
            string json = "[{\"id\":3,\"kind\":2,\"targetDefName\":\"Plant_Potato\",\"targetCount\":80,\"areaRef\":2,\"zoneId\":4}]";
            var rules = AutomationMigration.MigrateV0Rules(json);

            Assert.NotNull(rules);
            Assert.Single(rules);
            PipelineRule r = rules[0];
            Assert.Equal(3, r.id);
            Assert.Equal(AutomationMigration.SowName, r.name);
            Assert.Equal(PipelineTriggerMode.Stock, r.trigger.mode);
            Assert.Equal("Plant_Potato", r.trigger.thingDefName);
            Assert.Equal(80, r.trigger.count);
            Assert.Equal("zoneEmptyCells", r.source.selectorType);
            Assert.Equal(AutomationAreaRef.Zone, r.source.areaRef);
            Assert.Equal(4, r.source.zoneId);
            Assert.Single(r.source.defNames);
            Assert.Equal("Plant_Potato", r.source.defNames[0]);
            Assert.False(r.source.wildOnly);
            Assert.Equal("Monitor", r.action.designationDefName);
            Assert.Equal(CleanupPolicy.None, r.action.cleanup);
        }

        [Fact]
        public void AutomationMigration_MigratesV0HarvestJson()
        {
            string json = "[{\"id\":4,\"kind\":3,\"targetCount\":0}]";
            var rules = AutomationMigration.MigrateV0Rules(json);

            Assert.NotNull(rules);
            Assert.Single(rules);
            PipelineRule r = rules[0];
            Assert.Equal(4, r.id);
            Assert.Equal(AutomationMigration.HarvestName, r.name);
            Assert.Equal(PipelineTriggerMode.Always, r.trigger.mode);
            Assert.Equal(0, r.trigger.count);
            Assert.Equal("plantsHarvestable", r.source.selectorType);
            Assert.False(r.source.wildOnly);
            Assert.Equal("HarvestPlant", r.action.designationDefName);
            Assert.Equal(CleanupPolicy.OwnOnly, r.action.cleanup);
        }

        [Fact]
        public void AutomationMigration_MigratesV0PendingProposal()
        {
            string json = "{\"kind\":0,\"targetDefName\":\"WoodLog\",\"targetCount\":100,\"areaRef\":0,\"zoneId\":-1,\"mapTile\":0,\"limitPerPass\":10,\"createdTick\":1234,\"note\":\"test\"}";
            var pending = AutomationMigration.MigrateV0Pending(json);

            Assert.NotNull(pending);
            Assert.Equal(AutomationMigration.WoodName, pending.name);
            Assert.Equal(PipelineTriggerMode.Stock, pending.trigger.mode);
            Assert.Equal("WoodLog", pending.trigger.thingDefName);
            Assert.Equal(100, pending.trigger.count);
            Assert.Equal("plantsMature", pending.source.selectorType);
            Assert.Empty(pending.source.defNames);
            Assert.False(pending.source.wildOnly);
            Assert.Equal("CutPlant", pending.action.designationDefName);
            Assert.Equal(1234, pending.createdTick);
            Assert.Equal("test", pending.note);
            Assert.Equal("score", pending.sortMode);
        }

        [Fact]
        public void SortCandidates_ByDistance_OrdersClosestFirst()
        {
            var candidates = new List<AutomationCandidate>
            {
                new AutomationCandidate { index = 0, yieldNow = 50, distance = 20.0 },
                new AutomationCandidate { index = 1, yieldNow = 10, distance = 5.0 },
                new AutomationCandidate { index = 2, yieldNow = 20, distance = 5.0 }
            };

            AutomationOps.SortCandidates(candidates, "distance");

            Assert.Equal(2, candidates[0].index); // dist 5.0, yield 20
            Assert.Equal(1, candidates[1].index); // dist 5.0, yield 10
            Assert.Equal(0, candidates[2].index); // dist 20.0
        }

        [Fact]
        public void SortCandidates_ByYield_OrdersHighestYieldFirst()
        {
            var candidates = new List<AutomationCandidate>
            {
                new AutomationCandidate { index = 0, yieldNow = 10, distance = 1.0 },
                new AutomationCandidate { index = 1, yieldNow = 50, distance = 20.0 },
                new AutomationCandidate { index = 2, yieldNow = 50, distance = 5.0 }
            };

            AutomationOps.SortCandidates(candidates, "yield");

            Assert.Equal(2, candidates[0].index); // yield 50, dist 5.0
            Assert.Equal(1, candidates[1].index); // yield 50, dist 20.0
            Assert.Equal(0, candidates[2].index); // yield 10
        }

        [Fact]
        public void SortCandidates_ByHunt_PrioritizesSafetyOverProximity()
        {
            // neutral distance=20 danger=1 vs wolf distance=10 danger=2.25 -> neutral first; two neutrals -> closest first.
            var candidates = new List<AutomationCandidate>
            {
                new AutomationCandidate { index = 0, distance = 10.0, danger = 2.25 }, // wolf
                new AutomationCandidate { index = 1, distance = 20.0, danger = 1.0 }    // neutral
            };

            AutomationOps.SortCandidates(candidates, "hunt");

            Assert.Equal(1, candidates[0].index); // neutral first
            Assert.Equal(0, candidates[1].index); // wolf second

            // two neutrals -> closest first
            var twoNeutrals = new List<AutomationCandidate>
            {
                new AutomationCandidate { index = 0, distance = 30.0, danger = 1.0 },
                new AutomationCandidate { index = 1, distance = 10.0, danger = 1.0 }
            };

            AutomationOps.SortCandidates(twoNeutrals, "hunt");

            Assert.Equal(1, twoNeutrals[0].index); // distance=10 first
            Assert.Equal(0, twoNeutrals[1].index); // distance=30 second
        }

        [Fact]
        public void PlanPass_WithDistanceSortMode_PicksClosestCandidates()
        {
            var candidates = new List<AutomationCandidate>
            {
                new AutomationCandidate { index = 0, yieldNow = 100, distance = 50.0 }, // high yield, far
                new AutomationCandidate { index = 1, yieldNow = 10, distance = 2.0 },   // lower yield, very close
            };

            var plan = AutomationOps.PlanPass(0, candidates, 1000, 1, false, "rule#1", "distance");

            Assert.Single(plan.assign);
            Assert.Equal(1, plan.assign[0].index);
        }

        [Fact]
        public void TryParsePipelineProposal_FullValidPayload_ParsesAllFields()
        {
            var json = JObject.Parse(@"{
                ""name"": ""Wood Chopping"",
                ""trigger"": { ""mode"": ""stock"", ""thing_def"": ""WoodLog"", ""count"": 250 },
                ""source"": { ""selector"": ""plantsMature"", ""area"": ""home"", ""zone_id"": 3, ""def_names"": [""Plant_TreeOak""], ""wild_only"": true },
                ""action"": { ""designation"": ""CutPlant"", ""cleanup"": ""none"" },
                ""limit"": 15,
                ""sort"": ""yield""
            }");

            bool ok = AutomationOps.TryParsePipelineProposal(json, out var proposal, out string error);

            Assert.True(ok, error);
            Assert.Null(error);
            Assert.NotNull(proposal);
            Assert.Equal("Wood Chopping", proposal.name);
            Assert.Equal(PipelineTriggerMode.Stock, proposal.trigger.mode);
            Assert.Equal("WoodLog", proposal.trigger.thingDefName);
            Assert.Equal(250, proposal.trigger.count);
            Assert.Equal("plantsMature", proposal.source.selectorType);
            Assert.Equal(AutomationAreaRef.Home, proposal.source.areaRef);
            Assert.Equal(3, proposal.source.zoneId);
            Assert.Single(proposal.source.defNames);
            Assert.Equal("Plant_TreeOak", proposal.source.defNames[0]);
            Assert.True(proposal.source.wildOnly);
            Assert.Equal("CutPlant", proposal.action.designationDefName);
            Assert.Equal(CleanupPolicy.None, proposal.action.cleanup);
            Assert.Equal(15, proposal.limitPerPass);
            Assert.Equal("yield", proposal.sortMode);
            Assert.Equal("awaiting player approval in the Automations tab", proposal.note);
        }

        [Fact]
        public void TryParsePipelineProposal_MinimalValidPayload_AppliesDefaults()
        {
            var json = JObject.Parse(@"{
                ""trigger"": { ""mode"": ""always"", ""count"": 0 },
                ""source"": { ""selector"": ""plantsHarvestable"" },
                ""action"": { ""designation"": ""HarvestPlant"" }
            }");

            bool ok = AutomationOps.TryParsePipelineProposal(json, out var proposal, out string error);

            Assert.True(ok, error);
            Assert.NotNull(proposal);
            Assert.Equal("Rule from chat", proposal.name);
            Assert.Equal(PipelineTriggerMode.Always, proposal.trigger.mode);
            Assert.Null(proposal.trigger.thingDefName);
            Assert.Equal(0, proposal.trigger.count);
            Assert.Equal("plantsHarvestable", proposal.source.selectorType);
            Assert.Equal(AutomationAreaRef.None, proposal.source.areaRef);
            Assert.Equal(-1, proposal.source.zoneId);
            Assert.Empty(proposal.source.defNames);
            Assert.False(proposal.source.wildOnly);
            Assert.Equal("HarvestPlant", proposal.action.designationDefName);
            Assert.Equal(CleanupPolicy.OwnOnly, proposal.action.cleanup);
            Assert.Equal(10, proposal.limitPerPass);
            Assert.Equal("score", proposal.sortMode);
        }

        [Fact]
        public void TryParsePipelineProposal_CaseInsensitivity_CanonicalizesNames()
        {
            var json = JObject.Parse(@"{
                ""trigger"": { ""mode"": ""STOCK"", ""count"": 50 },
                ""source"": { ""selector"": ""PLANTSMATURE"" },
                ""action"": { ""designation"": ""cutplant"", ""cleanup"": ""OWN_ONLY"" },
                ""sort"": ""DISTANCE""
            }");

            bool ok = AutomationOps.TryParsePipelineProposal(json, out var proposal, out string error);

            Assert.True(ok, error);
            Assert.Equal(PipelineTriggerMode.Stock, proposal.trigger.mode);
            Assert.Equal("plantsMature", proposal.source.selectorType);
            Assert.Equal("CutPlant", proposal.action.designationDefName);
            Assert.Equal(CleanupPolicy.OwnOnly, proposal.action.cleanup);
            Assert.Equal("distance", proposal.sortMode);
        }

        [Fact]
        public void TryParsePipelineProposal_StockModeRequiresPositiveCount()
        {
            var json = JObject.Parse(@"{
                ""trigger"": { ""mode"": ""stock"", ""count"": 0 },
                ""source"": { ""selector"": ""plantsMature"" },
                ""action"": { ""designation"": ""CutPlant"" }
            }");

            bool ok = AutomationOps.TryParsePipelineProposal(json, out var proposal, out string error);

            Assert.False(ok);
            Assert.Null(proposal);
            Assert.Contains("greater than 0", error);
        }

        [Fact]
        public void TryParsePipelineProposal_AlwaysModeAllowsZeroCount()
        {
            var json = JObject.Parse(@"{
                ""trigger"": { ""mode"": ""always"", ""count"": 0 },
                ""source"": { ""selector"": ""plantsHarvestable"" },
                ""action"": { ""designation"": ""HarvestPlant"" }
            }");

            bool ok = AutomationOps.TryParsePipelineProposal(json, out var proposal, out string error);

            Assert.True(ok);
            Assert.Equal(0, proposal.trigger.count);
        }

        [Fact]
        public void TryParsePipelineProposal_InvalidSelector_ReturnsErrorWithList()
        {
            var json = JObject.Parse(@"{
                ""trigger"": { ""mode"": ""always"", ""count"": 0 },
                ""source"": { ""selector"": ""unknownSelector"" },
                ""action"": { ""designation"": ""CutPlant"" }
            }");

            bool ok = AutomationOps.TryParsePipelineProposal(json, out var proposal, out string error);

            Assert.False(ok);
            Assert.Contains("invalid selector 'unknownSelector'", error);
            Assert.Contains("plantsHarvestable", error);
            Assert.Contains("oreVeins", error);
        }

        [Fact]
        public void TryParsePipelineProposal_InvalidDesignation_ReturnsErrorWithList()
        {
            var json = JObject.Parse(@"{
                ""trigger"": { ""mode"": ""always"", ""count"": 0 },
                ""source"": { ""selector"": ""plantsMature"" },
                ""action"": { ""designation"": ""KillThing"" }
            }");

            bool ok = AutomationOps.TryParsePipelineProposal(json, out var proposal, out string error);

            Assert.False(ok);
            Assert.Contains("invalid designation 'KillThing'", error);
            Assert.Contains("CutPlant", error);
            Assert.Contains("Mine", error);
        }

        [Fact]
        public void TryParsePipelineProposal_LegacyKindArgs_RejectedByRejectExtra()
        {
            var json = JObject.Parse(@"{
                ""kind"": ""wood"",
                ""count"": 100,
                ""target"": ""WoodLog""
            }");

            bool ok = AutomationOps.TryParsePipelineProposal(json, out var proposal, out string error);

            Assert.False(ok);
            Assert.Contains("unexpected argument(s): kind", error);
        }

        [Fact]
        public void TryParsePipelineProposal_ExtraFieldsInSubObjects_Rejected()
        {
            var json = JObject.Parse(@"{
                ""trigger"": { ""mode"": ""always"", ""count"": 0, ""extra_field"": 123 },
                ""source"": { ""selector"": ""plantsMature"" },
                ""action"": { ""designation"": ""CutPlant"" }
            }");

            bool ok = AutomationOps.TryParsePipelineProposal(json, out var proposal, out string error);

            Assert.False(ok);
            Assert.Contains("unexpected argument(s): extra_field", error);
        }

        [Fact]
        public void TryParsePipelineProposal_OreVeinsWithMineAction_Valid()
        {
            var json = JObject.Parse(@"{
                ""name"": ""Steel Mining"",
                ""trigger"": { ""mode"": ""stock"", ""thing_def"": ""Steel"", ""count"": 500 },
                ""source"": { ""selector"": ""oreVeins"", ""area"": ""home"", ""def_names"": [""MineableSteel""] },
                ""action"": { ""designation"": ""Mine"", ""cleanup"": ""own_only"" },
                ""limit"": 20,
                ""sort"": ""distance""
            }");

            bool ok = AutomationOps.TryParsePipelineProposal(json, out var proposal, out string error);

            Assert.True(ok, error);
            Assert.Equal("oreVeins", proposal.source.selectorType);
            Assert.Equal("Mine", proposal.action.designationDefName);
            Assert.Equal("distance", proposal.sortMode);
            Assert.Equal(20, proposal.limitPerPass);
        }

        [Fact]
        public void AutomationMigration_RoundTrip_AllFourKinds_PreservesFieldsAndOwnRecords()
        {
            // Build a v0 array containing all 4 legacy kinds with ownThings and ownCells
            string v0Json = @"[
                {
                    ""id"": 1,
                    ""kind"": 0,
                    ""enabled"": true,
                    ""dryRun"": false,
                    ""targetDefName"": ""WoodLog"",
                    ""targetCount"": 250,
                    ""areaRef"": 1,
                    ""zoneId"": 2,
                    ""mapTile"": 3,
                    ""intervalTicks"": 2500,
                    ""limitPerPass"": 12,
                    ""lastRunTick"": 500,
                    ""ownThings"": [{ ""thingId"": 101, ""mapTile"": 3 }],
                    ""ownCells"": [{ ""x"": 10, ""z"": 20, ""mapTile"": 3 }]
                },
                {
                    ""id"": 2,
                    ""kind"": 1,
                    ""enabled"": true,
                    ""dryRun"": true,
                    ""targetDefName"": ""MealSimple"",
                    ""targetCount"": 60,
                    ""areaRef"": 0,
                    ""zoneId"": -1,
                    ""mapTile"": 3,
                    ""intervalTicks"": 5000,
                    ""limitPerPass"": 8,
                    ""lastRunTick"": 1000,
                    ""ownThings"": [{ ""thingId"": 201, ""mapTile"": 3 }],
                    ""ownCells"": []
                },
                {
                    ""id"": 3,
                    ""kind"": 2,
                    ""enabled"": false,
                    ""dryRun"": false,
                    ""targetDefName"": ""Plant_Potato"",
                    ""targetCount"": 80,
                    ""areaRef"": 2,
                    ""zoneId"": 5,
                    ""mapTile"": 3,
                    ""intervalTicks"": 2500,
                    ""limitPerPass"": 15,
                    ""lastRunTick"": 0,
                    ""ownThings"": [],
                    ""ownCells"": [{ ""x"": 5, ""z"": 7, ""mapTile"": 3 }]
                },
                {
                    ""id"": 4,
                    ""kind"": 3,
                    ""enabled"": true,
                    ""dryRun"": false,
                    ""targetDefName"": ""Plant_Corn"",
                    ""targetCount"": 0,
                    ""areaRef"": 0,
                    ""zoneId"": -1,
                    ""mapTile"": 3,
                    ""intervalTicks"": 2500,
                    ""limitPerPass"": 10,
                    ""lastRunTick"": 250,
                    ""ownThings"": [{ ""thingId"": 401, ""mapTile"": 3 }],
                    ""ownCells"": [{ ""x"": 15, ""z"": 25, ""mapTile"": 3 }]
                }
            ]";

            // 1. Verify v0 detection
            Assert.True(AutomationMigration.IsV0Json(v0Json));

            // 2. Migrate to v1 PipelineRule list
            List<PipelineRule> migrated = AutomationMigration.MigrateV0Rules(v0Json);
            Assert.NotNull(migrated);
            Assert.Equal(4, migrated.Count);

            // 3. Serialize migrated rules to v1 JSON
            string v1Json = JsonConvert.SerializeObject(migrated);

            // 4. Verify v1 JSON is NOT detected as v0
            Assert.False(AutomationMigration.IsV0Json(v1Json));

            // 5. Deserialize v1 JSON back to PipelineRule list
            List<PipelineRule> roundTripped = JsonConvert.DeserializeObject<List<PipelineRule>>(v1Json);
            Assert.NotNull(roundTripped);
            Assert.Equal(4, roundTripped.Count);

            // Assert Wood (kind 0)
            PipelineRule wood = roundTripped[0];
            Assert.Equal(1, wood.id);
            Assert.Equal(AutomationMigration.WoodName, wood.name);
            Assert.True(wood.enabled);
            Assert.False(wood.dryRun);
            Assert.Equal(PipelineTriggerMode.Stock, wood.trigger.mode);
            Assert.Equal("WoodLog", wood.trigger.thingDefName);
            Assert.Equal(250, wood.trigger.count);
            Assert.Equal("plantsMature", wood.source.selectorType);
            Assert.Equal(AutomationAreaRef.Home, wood.source.areaRef);
            Assert.Equal(2, wood.source.zoneId);
            Assert.False(wood.source.wildOnly);
            Assert.Equal("CutPlant", wood.action.designationDefName);
            Assert.Equal(CleanupPolicy.OwnOnly, wood.action.cleanup);
            Assert.Equal("score", wood.sortMode);
            Assert.Single(wood.ownThings);
            Assert.Equal(101, wood.ownThings[0].thingId);
            Assert.Single(wood.ownCells);
            Assert.Equal(10, wood.ownCells[0].x);
            Assert.Equal(20, wood.ownCells[0].z);

            // Assert Food (kind 1)
            PipelineRule food = roundTripped[1];
            Assert.Equal(2, food.id);
            Assert.Equal(AutomationMigration.FoodName, food.name);
            Assert.True(food.enabled);
            Assert.True(food.dryRun);
            Assert.Equal(PipelineTriggerMode.Stock, food.trigger.mode);
            Assert.Equal("MealSimple", food.trigger.thingDefName);
            Assert.Equal(60, food.trigger.count);
            Assert.Equal("plantsHarvestable", food.source.selectorType);
            Assert.True(food.source.wildOnly);
            Assert.Equal("HarvestPlant", food.action.designationDefName);
            Assert.Equal(CleanupPolicy.OwnOnly, food.action.cleanup);
            Assert.Equal("score", food.sortMode);
            Assert.Single(food.ownThings);
            Assert.Equal(201, food.ownThings[0].thingId);
            Assert.Empty(food.ownCells);

            // Assert Sow (kind 2)
            PipelineRule sow = roundTripped[2];
            Assert.Equal(3, sow.id);
            Assert.Equal(AutomationMigration.SowName, sow.name);
            Assert.False(sow.enabled);
            Assert.Equal(PipelineTriggerMode.Stock, sow.trigger.mode);
            Assert.Equal("Plant_Potato", sow.trigger.thingDefName);
            Assert.Equal(80, sow.trigger.count);
            Assert.Equal("zoneEmptyCells", sow.source.selectorType);
            Assert.Equal(AutomationAreaRef.Zone, sow.source.areaRef);
            Assert.Equal(5, sow.source.zoneId);
            Assert.Single(sow.source.defNames);
            Assert.Equal("Plant_Potato", sow.source.defNames[0]);
            Assert.Equal("Monitor", sow.action.designationDefName);
            Assert.Equal(CleanupPolicy.None, sow.action.cleanup);
            Assert.Equal("score", sow.sortMode);
            Assert.Empty(sow.ownThings);
            Assert.Single(sow.ownCells);
            Assert.Equal(5, sow.ownCells[0].x);
            Assert.Equal(7, sow.ownCells[0].z);

            // Assert Harvest (kind 3)
            PipelineRule harvest = roundTripped[3];
            Assert.Equal(4, harvest.id);
            Assert.Equal(AutomationMigration.HarvestName, harvest.name);
            Assert.True(harvest.enabled);
            Assert.Equal(PipelineTriggerMode.Always, harvest.trigger.mode);
            Assert.Equal("Plant_Corn", harvest.trigger.thingDefName);
            Assert.Equal(0, harvest.trigger.count);
            Assert.Equal("plantsHarvestable", harvest.source.selectorType);
            Assert.False(harvest.source.wildOnly);
            Assert.Equal("HarvestPlant", harvest.action.designationDefName);
            Assert.Equal(CleanupPolicy.OwnOnly, harvest.action.cleanup);
            Assert.Equal("score", harvest.sortMode);
            Assert.Single(harvest.ownThings);
            Assert.Equal(401, harvest.ownThings[0].thingId);
            Assert.Single(harvest.ownCells);
            Assert.Equal(15, harvest.ownCells[0].x);
            Assert.Equal(25, harvest.ownCells[0].z);
        }

        [Fact]
        public void PlanPass_AlwaysTrigger_AssignsUpToLimitEvenWithHugeStock()
        {
            var candidates = Enumerable.Range(0, 10)
                .Select(i => new AutomationCandidate { index = i, yieldNow = 15, distance = i + 1.0 })
                .ToList();

            // Huge on-map stock: 500,000, targetCount=0 (Always trigger mode)
            var plan = AutomationOps.PlanPass(
                stock: 500000,
                candidates: candidates,
                targetCount: 0,
                limitPerPass: 4,
                dryRun: false,
                ruleLabel: "AlwaysRule");

            Assert.False(plan.goalMet);
            Assert.Equal(4, plan.assign.Count);
            Assert.Equal(4, plan.assignedCount);
            Assert.Equal(500000, plan.stockStart);
            Assert.Equal(500060, plan.stockProjected);
            Assert.Single(plan.logLines);
            Assert.Contains("AlwaysRule", plan.logLines[0]);
            Assert.Contains("assigned 4", plan.logLines[0]);
            Assert.Contains("no-threshold", plan.logLines[0]);
        }

        [Fact]
        public void PlanPass_StockTrigger_SkipsWhenStockExceedsTarget_AndGreedyUntilTarget()
        {
            var candidates = Enumerable.Range(0, 6)
                .Select(i => new AutomationCandidate { index = i, yieldNow = 25, distance = 1.0 })
                .ToList();

            // Scenario A: stock >= target -> skip (goal met), empty assign list
            var planSkip = AutomationOps.PlanPass(
                stock: 150,
                candidates: candidates,
                targetCount: 100,
                limitPerPass: 10,
                dryRun: false,
                ruleLabel: "StockRule");

            Assert.True(planSkip.goalMet);
            Assert.Empty(planSkip.assign);
            Assert.Equal(0, planSkip.assignedCount);
            Assert.Single(planSkip.logLines);
            Assert.Contains("skip (goal met)", planSkip.logLines[0]);
            Assert.Contains("150/100", planSkip.logLines[0]);

            // Scenario B: stock < target -> greedy assignment until projected stock reaches target
            var planGreedy = AutomationOps.PlanPass(
                stock: 40,
                candidates: candidates,
                targetCount: 100,
                limitPerPass: 10,
                dryRun: false,
                ruleLabel: "StockRule");

            Assert.False(planGreedy.goalMet);
            // 40 + 25 = 65 -> + 25 = 90 -> + 25 = 115 >= 100: exactly 3 candidates assigned
            Assert.Equal(3, planGreedy.assign.Count);
            Assert.Equal(3, planGreedy.assignedCount);
            Assert.Equal(115, planGreedy.stockProjected);
            Assert.Contains("assigned 3", planGreedy.logLines[0]);
            Assert.Contains("40/100", planGreedy.logLines[0]);
        }

        [Fact]
        public void PlanPass_SortModes_DeterministicOrder_Distance_Yield_Score()
        {
            // 3 distinct candidates:
            // Cand 1 (index 1): yield 100, distance 50.0 -> score = 2.0
            // Cand 2 (index 2): yield 5,   distance 2.0  -> score = 2.5
            // Cand 3 (index 3): yield 30,  distance 10.0 -> score = 3.0
            var cands = new List<AutomationCandidate>
            {
                new AutomationCandidate { index = 1, yieldNow = 100, distance = 50.0 },
                new AutomationCandidate { index = 2, yieldNow = 5, distance = 2.0 },
                new AutomationCandidate { index = 3, yieldNow = 30, distance = 10.0 }
            };

            // Mode "distance": closest first: Cand 2 (2.0) -> Cand 3 (10.0) -> Cand 1 (50.0)
            // Cand 2 is selected first even though its yield is only 5!
            var planDist = AutomationOps.PlanPass(0, cands, 1000, 3, false, "rule", "distance");
            Assert.Equal(3, planDist.assign.Count);
            Assert.Equal(2, planDist.assign[0].index);
            Assert.Equal(3, planDist.assign[1].index);
            Assert.Equal(1, planDist.assign[2].index);

            // Mode "yield": highest yield first: Cand 1 (100) -> Cand 3 (30) -> Cand 2 (5)
            var planYield = AutomationOps.PlanPass(0, cands, 1000, 3, false, "rule", "yield");
            Assert.Equal(3, planYield.assign.Count);
            Assert.Equal(1, planYield.assign[0].index);
            Assert.Equal(3, planYield.assign[1].index);
            Assert.Equal(2, planYield.assign[2].index);

            // Mode "score": CandidateScore (yield/distance) DESC:
            // Cand 3 (score 3.0) -> Cand 2 (score 2.5) -> Cand 1 (score 2.0)
            var planScore = AutomationOps.PlanPass(0, cands, 1000, 3, false, "rule", "score");
            Assert.Equal(3, planScore.assign.Count);
            Assert.Equal(3, planScore.assign[0].index);
            Assert.Equal(2, planScore.assign[1].index);
            Assert.Equal(1, planScore.assign[2].index);
        }

        [Fact]
        public void TryParsePipelineProposal_UnknownDesignation_PrisonerKill_ReturnsErrorWithList()
        {
            var json = JObject.Parse(@"{
                ""trigger"": { ""mode"": ""always"", ""count"": 0 },
                ""source"": { ""selector"": ""plantsMature"" },
                ""action"": { ""designation"": ""PrisonerKill"" }
            }");

            bool ok = AutomationOps.TryParsePipelineProposal(json, out var proposal, out string error);

            Assert.False(ok);
            Assert.Null(proposal);
            Assert.Contains("invalid designation 'PrisonerKill'", error);
            Assert.Contains("CutPlant", error);
            Assert.Contains("HarvestPlant", error);
            Assert.Contains("Mine", error);
            Assert.Contains("Monitor", error);
        }

        [Fact]
        public void TryParsePipelineProposal_SnakeCaseFields_ReadCorrectly()
        {
            var json = JObject.Parse(@"{
                ""name"": ""Resource Mining"",
                ""trigger"": { ""mode"": ""stock"", ""thing_def"": ""Steel"", ""count"": 400 },
                ""source"": {
                    ""selector"": ""oreVeins"",
                    ""area"": ""zone"",
                    ""zone_id"": 14,
                    ""def_names"": [""MineableSteel"", ""MineableGold""],
                    ""wild_only"": true
                },
                ""action"": { ""designation"": ""Mine"", ""cleanup"": ""none"" },
                ""limit"": 25,
                ""sort"": ""distance""
            }");

            bool ok = AutomationOps.TryParsePipelineProposal(json, out var proposal, out string error);

            Assert.True(ok, error);
            Assert.NotNull(proposal);
            Assert.Equal("Resource Mining", proposal.name);
            Assert.Equal("Steel", proposal.trigger.thingDefName);
            Assert.Equal(400, proposal.trigger.count);
            Assert.Equal(PipelineTriggerMode.Stock, proposal.trigger.mode);

            Assert.Equal("oreVeins", proposal.source.selectorType);
            Assert.Equal(AutomationAreaRef.Zone, proposal.source.areaRef);
            Assert.Equal(14, proposal.source.zoneId);
            Assert.Equal(2, proposal.source.defNames.Count);
            Assert.Equal("MineableSteel", proposal.source.defNames[0]);
            Assert.Equal("MineableGold", proposal.source.defNames[1]);
            Assert.True(proposal.source.wildOnly);

            Assert.Equal("Mine", proposal.action.designationDefName);
            Assert.Equal(CleanupPolicy.None, proposal.action.cleanup);

            Assert.Equal(25, proposal.limitPerPass);
            Assert.Equal("distance", proposal.sortMode);
        }

        [Fact]
        public void TryParsePipelineProposal_ExtraFieldsInTopLevelAndSubObjects_Rejected()
        {
            // Extra top-level field
            var jsonTop = JObject.Parse(@"{
                ""trigger"": { ""mode"": ""always"", ""count"": 0 },
                ""source"": { ""selector"": ""plantsMature"" },
                ""action"": { ""designation"": ""CutPlant"" },
                ""extra_top_level"": ""not_allowed""
            }");
            Assert.False(AutomationOps.TryParsePipelineProposal(jsonTop, out _, out string errTop));
            Assert.Contains("unexpected argument(s): extra_top_level", errTop);

            // Extra field in source
            var jsonSrc = JObject.Parse(@"{
                ""trigger"": { ""mode"": ""always"", ""count"": 0 },
                ""source"": { ""selector"": ""plantsMature"", ""forbidden_src_prop"": 123 },
                ""action"": { ""designation"": ""CutPlant"" }
            }");
            Assert.False(AutomationOps.TryParsePipelineProposal(jsonSrc, out _, out string errSrc));
            Assert.Contains("unexpected argument(s): forbidden_src_prop", errSrc);

            // Extra field in action
            var jsonAct = JObject.Parse(@"{
                ""trigger"": { ""mode"": ""always"", ""count"": 0 },
                ""source"": { ""selector"": ""plantsMature"" },
                ""action"": { ""designation"": ""CutPlant"", ""invalid_action_prop"": true }
            }");
            Assert.False(AutomationOps.TryParsePipelineProposal(jsonAct, out _, out string errAct));
            Assert.Contains("unexpected argument(s): invalid_action_prop", errAct);
        }
    }
}
