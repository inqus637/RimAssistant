using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using RimAssistant.Automations;
using Xunit;

namespace RimAssistant.Tests
{
    public class AutomationTolerantMigrationAndGoalMapTests
    {
        private static readonly string RepoDir = FindRepoDir();
        private static readonly string SourceDir = Path.Combine(RepoDir, "Source");

        private static string FindRepoDir()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (Directory.Exists(Path.Combine(dir.FullName, "Source")) &&
                    Directory.Exists(Path.Combine(dir.FullName, "Defs")))
                {
                    return dir.FullName;
                }
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException("Repo directory not found from " + AppContext.BaseDirectory);
        }

        // ---------------------------------------------------------------- Part A: Tolerant loading tests

        [Fact]
        public void TryParseRulesTolerant_CorruptedAtBeginning_ValidRecordsSurvive()
        {
            string json = "[ { \"id\": 1, invalid_syntax: }, {\"id\": 2, \"name\": \"Rule2\"}, {\"id\": 3, \"name\": \"Rule3\"} ]";
            bool result = AutomationMigration.TryParseRulesTolerant(json, out List<PipelineRule> rules, out List<string> skipped);

            Assert.True(result);
            Assert.NotNull(rules);
            Assert.Equal(2, rules.Count);
            Assert.Equal(2, rules[0].id);
            Assert.Equal("Rule2", rules[0].name);
            Assert.Equal(3, rules[1].id);
            Assert.Equal("Rule3", rules[1].name);

            Assert.NotEmpty(skipped);
        }

        [Fact]
        public void TryParseRulesTolerant_CorruptedInMiddle_ValidRecordsSurvive()
        {
            string json = "[ {\"id\": 1, \"name\": \"Rule1\"}, { corrupt: json: here }, {\"id\": 3, \"name\": \"Rule3\"} ]";
            bool result = AutomationMigration.TryParseRulesTolerant(json, out List<PipelineRule> rules, out List<string> skipped);

            Assert.True(result);
            Assert.NotNull(rules);
            Assert.Equal(2, rules.Count);
            Assert.Equal(1, rules[0].id);
            Assert.Equal("Rule1", rules[0].name);
            Assert.Equal(3, rules[1].id);
            Assert.Equal("Rule3", rules[1].name);

            Assert.NotEmpty(skipped);
        }

        [Fact]
        public void TryParseRulesTolerant_CorruptedAtEnd_ValidRecordsSurvive()
        {
            string json = "[ {\"id\": 1, \"name\": \"Rule1\"}, {\"id\": 2, \"name\": \"Rule2\"}, { \"id\": 3, unclosed ";
            bool result = AutomationMigration.TryParseRulesTolerant(json, out List<PipelineRule> rules, out List<string> skipped);

            Assert.True(result);
            Assert.NotNull(rules);
            Assert.Equal(2, rules.Count);
            Assert.Equal(1, rules[0].id);
            Assert.Equal(2, rules[1].id);

            Assert.NotEmpty(skipped);
        }

        [Fact]
        public void TryParseRulesTolerant_NonObjectElement_SkippedWithoutBreakingOthers()
        {
            string json = "[ \"just a string\", 42, {\"id\": 5, \"name\": \"ValidRule\"} ]";
            bool result = AutomationMigration.TryParseRulesTolerant(json, out List<PipelineRule> rules, out List<string> skipped);

            Assert.True(result);
            Assert.NotNull(rules);
            Assert.Single(rules);
            Assert.Equal(5, rules[0].id);
            Assert.Equal("ValidRule", rules[0].name);

            Assert.Equal(2, skipped.Count);
        }

        [Fact]
        public void TryParseRulesTolerant_CompletelyGarbageInput_ReturnsEmptyRulesAndNonEmptySkipped()
        {
            string json = "!!!completely random garbage not json at all &&&";
            bool result = AutomationMigration.TryParseRulesTolerant(json, out List<PipelineRule> rules, out List<string> skipped);

            Assert.False(result);
            Assert.NotNull(rules);
            Assert.Empty(rules);
            Assert.NotEmpty(skipped);
        }

        [Fact]
        public void TryParseRulesTolerant_GarbageInputWithValidObjectsInside_RecoversRules()
        {
            string json = "noise header [[ { broken } {\"id\": 10, \"name\": \"Recovered10\"} junk text {\"id\": 20, \"name\": \"Recovered20\"} trailing garbage";
            bool result = AutomationMigration.TryParseRulesTolerant(json, out List<PipelineRule> rules, out List<string> skipped);

            Assert.True(result);
            Assert.NotNull(rules);
            Assert.Equal(2, rules.Count);
            Assert.Equal(10, rules[0].id);
            Assert.Equal("Recovered10", rules[0].name);
            Assert.Equal(20, rules[1].id);
            Assert.Equal("Recovered20", rules[1].name);

            Assert.NotEmpty(skipped);
        }

        [Fact]
        public void TryParseRulesTolerant_DuplicateId_DoesNotBreakOtherRules()
        {
            string json = "[ {\"id\": 1, \"name\": \"First\"}, {\"id\": 1, \"name\": \"FirstDup\"}, {\"id\": 2, \"name\": \"Second\"} ]";
            bool result = AutomationMigration.TryParseRulesTolerant(json, out List<PipelineRule> rules, out List<string> skipped);

            Assert.True(result);
            Assert.NotNull(rules);
            Assert.Equal(2, rules.Count);
            Assert.Equal(1, rules[0].id);
            Assert.Equal("First", rules[0].name);
            Assert.Equal(2, rules[1].id);
            Assert.Equal("Second", rules[1].name);

            Assert.Single(skipped);
            Assert.Contains("Duplicate rule id 1", skipped[0]);
        }

        [Fact]
        public void TryParseRulesTolerant_V0CorruptedEntry_ValidV0RecordsMigrate()
        {
            string v0Json = @"[
                {""id"": 1, ""kind"": 0, ""targetDefName"": ""WoodLog"", ""targetCount"": 300},
                {""id"": 99, corrupted: ::: },
                {""id"": 2, ""kind"": 1, ""targetDefName"": ""Food"", ""targetCount"": 200}
            ]";

            bool result = AutomationMigration.TryParseRulesTolerant(v0Json, out List<PipelineRule> rules, out List<string> skipped);

            Assert.True(result);
            Assert.NotNull(rules);
            Assert.Equal(2, rules.Count);

            PipelineRule wood = rules[0];
            Assert.Equal(1, wood.id);
            Assert.Equal(AutomationMigration.WoodName, wood.name);
            Assert.Equal("WoodLog", wood.trigger.thingDefName);
            Assert.Equal("plantsMature", wood.source.selectorType);

            PipelineRule food = rules[1];
            Assert.Equal(2, food.id);
            Assert.Equal(AutomationMigration.FoodName, food.name);
            Assert.Equal("Food", food.trigger.thingDefName);
            Assert.Equal("plantsHarvestable", food.source.selectorType);

            Assert.NotEmpty(skipped);
        }

        // ---------------------------------------------------------------- Part B: Migration <-> Goals Linking

        [Fact]
        public void LinkMigratedRulesToGoals_WoodAndFood_LinksToGoalIds_AndOthersStayMinusOne()
        {
            string v0Json = @"[
                {""id"": 1, ""kind"": 0, ""targetDefName"": ""WoodLog"", ""targetCount"": 300},
                {""id"": 2, ""kind"": 1, ""targetDefName"": ""Food"", ""targetCount"": 250},
                {""id"": 3, ""kind"": 2, ""targetDefName"": ""Plant_Potato"", ""targetCount"": 50},
                {""id"": 4, ""kind"": 3, ""targetDefName"": ""Plant_Corn"", ""targetCount"": 0}
            ]";

            List<PipelineRule> rules = AutomationMigration.MigrateV0Rules(v0Json);
            Assert.Equal(4, rules.Count);
            Assert.All(rules, r => Assert.Equal(-1, r.goalId));

            var goals = new List<ColonyGoal>
            {
                new ColonyGoal { id = 10, resource = "WoodLog", target = 350, enabled = true },
                new ColonyGoal { id = 20, resource = "Food", target = 400, enabled = true, huntingEnabled = true, foragingEnabled = true }
            };

            int linked = GoalOps.LinkMigratedRulesToGoals(rules, goals);
            Assert.Equal(2, linked);

            PipelineRule woodRule = rules.Find(r => r.id == 1);
            Assert.NotNull(woodRule);
            Assert.Equal(10, woodRule.goalId);

            PipelineRule foodRule = rules.Find(r => r.id == 2);
            Assert.NotNull(foodRule);
            Assert.Equal(20, foodRule.goalId);

            PipelineRule sowRule = rules.Find(r => r.id == 3);
            Assert.NotNull(sowRule);
            Assert.Equal(-1, sowRule.goalId);

            PipelineRule harvestRule = rules.Find(r => r.id == 4);
            Assert.NotNull(harvestRule);
            Assert.Equal(-1, harvestRule.goalId);
        }

        [Fact]
        public void LinkMigratedRulesToGoals_IsIdempotent_SecondCallChangesNothing()
        {
            var rules = new List<PipelineRule>
            {
                new PipelineRule
                {
                    id = 1,
                    goalId = -1,
                    trigger = new TriggerDef { thingDefName = "WoodLog" },
                    source = new SourceDef { selectorType = "plantsMature", wildOnly = false },
                    action = new ActionDef { designationDefName = "CutPlant" }
                },
                new PipelineRule
                {
                    id = 2,
                    goalId = -1,
                    trigger = new TriggerDef { thingDefName = "Food" },
                    source = new SourceDef { selectorType = "plantsHarvestable", wildOnly = true },
                    action = new ActionDef { designationDefName = "HarvestPlant" }
                }
            };

            var goals = new List<ColonyGoal>
            {
                new ColonyGoal { id = 1, resource = "WoodLog", target = 300, enabled = true },
                new ColonyGoal { id = 2, resource = "Food", target = 400, enabled = true }
            };

            int firstPass = GoalOps.LinkMigratedRulesToGoals(rules, goals);
            Assert.Equal(2, firstPass);
            Assert.Equal(1, rules[0].goalId);
            Assert.Equal(2, rules[1].goalId);

            int secondPass = GoalOps.LinkMigratedRulesToGoals(rules, goals);
            Assert.Equal(0, secondPass);
            Assert.Equal(1, rules[0].goalId);
            Assert.Equal(2, rules[1].goalId);
        }

        [Fact]
        public void SyncGoalRules_WithLinkedMigratedRules_DoesNotDuplicateRules()
        {
            string v0Json = @"[
                {""id"": 1, ""kind"": 0, ""targetDefName"": ""WoodLog"", ""targetCount"": 300},
                {""id"": 2, ""kind"": 1, ""targetDefName"": ""Food"", ""targetCount"": 250},
                {""id"": 3, ""kind"": 2, ""targetDefName"": ""Plant_Potato"", ""targetCount"": 50},
                {""id"": 4, ""kind"": 3, ""targetDefName"": ""Plant_Corn"", ""targetCount"": 0}
            ]";

            List<PipelineRule> rules = AutomationMigration.MigrateV0Rules(v0Json);
            var goals = new List<ColonyGoal>
            {
                new ColonyGoal { id = 1, resource = "WoodLog", target = 350, enabled = true },
                new ColonyGoal { id = 2, resource = "Food", target = 400, enabled = true, huntingEnabled = false, foragingEnabled = true }
            };

            GoalOps.LinkMigratedRulesToGoals(rules, goals);
            Assert.Equal(4, rules.Count);

            // First sync
            int addedWood1 = GoalOps.SyncGoalRules(rules, goals[0]);
            int addedFood1 = GoalOps.SyncGoalRules(rules, goals[1]);
            Assert.Equal(0, addedWood1);
            Assert.Equal(0, addedFood1);
            Assert.Equal(4, rules.Count);

            // Second sync
            int addedWood2 = GoalOps.SyncGoalRules(rules, goals[0]);
            int addedFood2 = GoalOps.SyncGoalRules(rules, goals[1]);
            Assert.Equal(0, addedWood2);
            Assert.Equal(0, addedFood2);
            Assert.Equal(4, rules.Count);
        }

        [Fact]
        public void RuleMatchesTemplate_PureMatchingLogic()
        {
            var rule = new PipelineRule
            {
                source = new SourceDef { selectorType = "plantsMature", wildOnly = false },
                action = new ActionDef { designationDefName = "CutPlant" }
            };

            var matchingTemplate = new GoalOps.GoalRuleTemplate
            {
                selectorType = "plantsMature",
                action = "CutPlant",
                wildOnly = false
            };

            var nonMatchingSelector = new GoalOps.GoalRuleTemplate
            {
                selectorType = "plantsHarvestable",
                action = "CutPlant",
                wildOnly = false
            };

            var nonMatchingAction = new GoalOps.GoalRuleTemplate
            {
                selectorType = "plantsMature",
                action = "HarvestPlant",
                wildOnly = false
            };

            var nonMatchingWild = new GoalOps.GoalRuleTemplate
            {
                selectorType = "plantsMature",
                action = "CutPlant",
                wildOnly = true
            };

            Assert.True(GoalOps.RuleMatchesTemplate(rule, matchingTemplate));
            Assert.False(GoalOps.RuleMatchesTemplate(rule, nonMatchingSelector));
            Assert.False(GoalOps.RuleMatchesTemplate(rule, nonMatchingAction));
            Assert.False(GoalOps.RuleMatchesTemplate(rule, nonMatchingWild));
            Assert.False(GoalOps.RuleMatchesTemplate(null, matchingTemplate));
            Assert.False(GoalOps.RuleMatchesTemplate(rule, null));
        }

        [Fact]
        public void LinkMigratedRulesToGoals_LegacyMealTrigger_NormalizesToFoodAndMatchesFoodGoal()
        {
            var rules = new List<PipelineRule>
            {
                new PipelineRule
                {
                    id = 1,
                    goalId = -1,
                    trigger = new TriggerDef { thingDefName = "Meal" }, // LegacyMeal
                    source = new SourceDef { selectorType = "plantsHarvestable", wildOnly = true },
                    action = new ActionDef { designationDefName = "HarvestPlant" }
                }
            };

            var goals = new List<ColonyGoal>
            {
                new ColonyGoal { id = 42, resource = "Food", target = 400, enabled = true, foragingEnabled = true }
            };

            int linked = GoalOps.LinkMigratedRulesToGoals(rules, goals);
            Assert.Equal(1, linked);
            Assert.Equal(42, rules[0].goalId);
        }

        // ---------------------------------------------------------------- Part C: MapTile migration & Source Guards

        [Fact]
        public void ResolveGoalRuleMapTile_RequestedNonNegative_ReturnsRequested()
        {
            Assert.Equal(5, GoalOps.ResolveGoalRuleMapTile(5, 10));
            Assert.Equal(0, GoalOps.ResolveGoalRuleMapTile(0, 10));
            Assert.Equal(0, GoalOps.ResolveGoalRuleMapTile(0, -1));
        }

        [Fact]
        public void ResolveGoalRuleMapTile_RequestedNegative_WithValidCurrent_ReturnsCurrent()
        {
            Assert.Equal(12, GoalOps.ResolveGoalRuleMapTile(-1, 12));
            Assert.Equal(0, GoalOps.ResolveGoalRuleMapTile(-5, 0));
            Assert.Equal(3, GoalOps.ResolveGoalRuleMapTile(-100, 3));
        }

        [Fact]
        public void ResolveGoalRuleMapTile_RequestedNegative_WithCurrentMinusOne_ReturnsMinusOne()
        {
            Assert.Equal(-1, GoalOps.ResolveGoalRuleMapTile(-1, -1));
            Assert.Equal(-1, GoalOps.ResolveGoalRuleMapTile(-99, -1));
        }

        [Fact]
        public void ResolveMigratedMapTile_AlreadyHasTile_NoWarning()
        {
            int result = AutomationMigration.ResolveMigratedMapTile(ruleMapTile: 5, loadMapTile: 12, out bool needsWarning);
            Assert.Equal(5, result);
            Assert.False(needsWarning);
        }

        [Fact]
        public void ResolveMigratedMapTile_MissingTileWithAvailableMap_MigratesAndWarns()
        {
            int result = AutomationMigration.ResolveMigratedMapTile(ruleMapTile: -1, loadMapTile: 12, out bool needsWarning);
            Assert.Equal(12, result);
            Assert.True(needsWarning);
        }

        [Fact]
        public void ResolveMigratedMapTile_MissingTileWithoutAvailableMap_RemainsMinusOneAndWarns()
        {
            int result = AutomationMigration.ResolveMigratedMapTile(ruleMapTile: -1, loadMapTile: -1, out bool needsWarning);
            Assert.Equal(-1, result);
            Assert.True(needsWarning);
        }

        private static string StripSourceComments(string code)
        {
            if (string.IsNullOrEmpty(code))
            {
                return string.Empty;
            }

            string noBlock = Regex.Replace(code, @"/\*.*?\*/", "", RegexOptions.Singleline);
            return Regex.Replace(noBlock, @"//[^\r\n]*", "");
        }

        private static int CountSubstrings(string text, string target)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(target))
            {
                return 0;
            }

            int count = 0;
            int idx = 0;
            while ((idx = text.IndexOf(target, idx, StringComparison.Ordinal)) >= 0)
            {
                count++;
                idx += target.Length;
            }
            return count;
        }

        [Fact]
        public void AutomationsComponent_SourceGate_SyncGoalRules_SetsMapTile()
        {
            string compPath = Path.Combine(SourceDir, "Automations", "AutomationsComponent.cs");
            Assert.True(File.Exists(compPath), "AutomationsComponent.cs must exist at " + compPath);
            string content = File.ReadAllText(compPath);

            // SyncGoalRules accepts mapTile and initializes newRule.mapTile
            Assert.Contains("public void SyncGoalRules(ColonyGoal goal, int mapTile)", content);
            int syncIdx = content.IndexOf("public void SyncGoalRules(ColonyGoal goal, int mapTile)", StringComparison.Ordinal);
            int syncEnd = content.IndexOf("public void SortRulesByPriority()", syncIdx, StringComparison.Ordinal);
            string syncBody = content.Substring(syncIdx, syncEnd - syncIdx);
            string cleanSyncBody = StripSourceComments(syncBody);

            Assert.Contains("mapTile =", cleanSyncBody);
            int helperCallsInSync = CountSubstrings(cleanSyncBody, "GoalOps.ResolveGoalRuleMapTile(");
            Assert.True(helperCallsInSync >= 2,
                $"SyncGoalRules must call GoalOps.ResolveGoalRuleMapTile at least twice (rule creation and backfill), but found {helperCallsInSync}.");
            Assert.DoesNotContain("mapTile = -1,", cleanSyncBody, StringComparison.Ordinal);
            Assert.False(Regex.IsMatch(cleanSyncBody, @"mapTile\s*=\s*-1\s*,"),
                "SyncGoalRules must not assign literal 'mapTile = -1,'.");

            // EnsureGoalRulesMaterialized passes current tile
            int ensureIdx = content.IndexOf("public void EnsureGoalRulesMaterialized()", StringComparison.Ordinal);
            int ensureEnd = content.IndexOf("public void DeleteGoal", ensureIdx, StringComparison.Ordinal);
            string ensureBody = content.Substring(ensureIdx, ensureEnd - ensureIdx);
            Assert.Contains("SyncGoalRules(goal, currentTile)", ensureBody);

            // ApprovePending assigns mapTile via GoalOps.ResolveGoalRuleMapTile
            int approveIdx = content.IndexOf("public PipelineRule ApprovePending()", StringComparison.Ordinal);
            int approveEnd = content.IndexOf("public void RejectPending()", approveIdx, StringComparison.Ordinal);
            string approveBody = content.Substring(approveIdx, approveEnd - approveIdx);
            string cleanApproveBody = StripSourceComments(approveBody);
            Assert.Contains("mapTile =", cleanApproveBody);
            Assert.Contains("GoalOps.ResolveGoalRuleMapTile(", cleanApproveBody, StringComparison.Ordinal);
        }

        [Fact]
        public void AutomationsComponent_SourceGate_ExposeData_MigratesMapTileWithLogWarning()
        {
            string compPath = Path.Combine(SourceDir, "Automations", "AutomationsComponent.cs");
            Assert.True(File.Exists(compPath), "AutomationsComponent.cs must exist at " + compPath);
            string content = File.ReadAllText(compPath);

            int exposeIdx = content.IndexOf("public override void ExposeData()", StringComparison.Ordinal);
            int exposeEnd = content.IndexOf("private static void NormalizeRule", exposeIdx, StringComparison.Ordinal);
            string exposeBody = content.Substring(exposeIdx, exposeEnd - exposeIdx);

            // ExposeData uses TryParseRulesTolerant and ResolveMigratedMapTile (without linking global goal rules)
            Assert.Contains("AutomationMigration.TryParseRulesTolerant(rulesJson", exposeBody);
            Assert.DoesNotContain("GoalOps.LinkMigratedRulesToGoals(", exposeBody);
            Assert.Contains("AutomationMigration.ResolveMigratedMapTile(", exposeBody);
            Assert.Contains("Log.Warning(", exposeBody);

            // ResolveMap warns on mapTile < 0
            int resolveMapIdx = content.IndexOf("private static Map ResolveMap(int mapTile)", StringComparison.Ordinal);
            int resolveMapEnd = content.IndexOf("public void RunPass(", resolveMapIdx, StringComparison.Ordinal);
            string resolveMapBody = content.Substring(resolveMapIdx, resolveMapEnd - resolveMapIdx);
            Assert.Contains("Log.Warning", resolveMapBody);
        }
    }
}
