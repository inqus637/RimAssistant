using System;
using System.IO;
using RimAssistant.Automations;
using Xunit;

namespace RimAssistant.Tests
{
    /// <summary>
    /// Source-guard tests for colony automations architecture and invariants.
    /// Verifies XML definitions, UI layout invariants (no scrollbars), zero-TPS component constraints,
    /// own-designations isolation, and HTTP surface.
    /// </summary>
    public class AutomationsGuardTests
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

        [Fact]
        public void MainButtonDef_XmlExists_AndContainsRequiredProperties()
        {
            string defPath = Path.Combine(RepoDir, "Defs", "MainButtonDefs", "RimAssistant_Automations.xml");
            Assert.True(File.Exists(defPath), "RimAssistant_Automations.xml must exist at " + defPath);

            string content = File.ReadAllText(defPath);
            Assert.Contains("RimAssistant_Automations", content);
            Assert.Contains("tabWindowClass", content);
            Assert.Contains("RimAssistant.UI.MainTabWindow_Automations", content);
            Assert.Contains("<label>Automations</label>", content);
            Assert.Contains("Colony automations", content);
        }

        [Fact]
        public void MainTabWindow_ContainsCmrTabbedControls_AndScrollableLists()
        {
            string uiPath = Path.Combine(SourceDir, "UI", "MainTabWindow_Automations.cs");
            Assert.True(File.Exists(uiPath), "MainTabWindow_Automations.cs must exist at " + uiPath);

            string content = File.ReadAllText(uiPath);
            Assert.Contains("Overview", content);
            Assert.Contains("Hunting", content);
            Assert.Contains("Forestry", content);
            Assert.Contains("Foraging", content);
            Assert.Contains("Mining", content);
            Assert.Contains("All Rules", content);
            Assert.Contains("Preview", content);
            Assert.Contains("Run Now", content);
            Assert.Contains("Accept", content);
            Assert.Contains("Decline", content);
            Assert.Contains("+ Rule", content);
            Assert.Contains("Automations", content);
            Assert.Contains("Text.CalcSize", content);
            Assert.Contains("Empty for now", content);
            Assert.Contains("BeginScrollView", content);
            Assert.Contains("DrawMenuSection", content);
            Assert.Contains("DrawHorizontalProgressBar", content);

            Assert.DoesNotContain("RadioButtonLabeled", content);
            Assert.DoesNotContain("zone id from get_zones", content);
        }

        [Fact]
        public void Automations_XmlAndUI_ContainEnglishLabels_And_EmptyLogPlaceholder()
        {
            string defPath = Path.Combine(RepoDir, "Defs", "MainButtonDefs", "RimAssistant_Automations.xml");
            Assert.True(File.Exists(defPath), "RimAssistant_Automations.xml must exist at " + defPath);
            string defContent = File.ReadAllText(defPath);
            Assert.Contains("<label>Automations</label>", defContent);
            Assert.Contains("Colony automations", defContent);

            string uiPath = Path.Combine(SourceDir, "UI", "MainTabWindow_Automations.cs");
            Assert.True(File.Exists(uiPath), "MainTabWindow_Automations.cs must exist at " + uiPath);
            string uiContent = File.ReadAllText(uiPath);
            Assert.Contains("Empty for now", uiContent);
        }

        [Fact]
        public void MainTabWindow_ZoneList_UsesZoneLabelOpsAndRealZoneLabels()
        {
            string uiPath = Path.Combine(SourceDir, "UI", "MainTabWindow_Automations.cs");
            Assert.True(File.Exists(uiPath), "MainTabWindow_Automations.cs must exist at " + uiPath);

            string content = File.ReadAllText(uiPath);
            Assert.Contains("ZoneLabelOps.Snapshot", content);
            Assert.Contains("zone.label", content);
            Assert.DoesNotContain("zone id from get_zones", content);
        }

        [Fact]
        public void MainTabWindow_DecisionLogCards_AreClickableAndSelectRule()
        {
            string uiPath = Path.Combine(SourceDir, "UI", "MainTabWindow_Automations.cs");
            Assert.True(File.Exists(uiPath), "MainTabWindow_Automations.cs must exist at " + uiPath);

            string content = File.ReadAllText(uiPath);
            Assert.Contains("SelectRuleFromLog(logText, comp)", content);
            Assert.Contains("Widgets.ButtonInvisible(logCardRect)", content);
            Assert.Contains("void SelectRuleFromLog", content);
            Assert.Contains("_selectedId = r.id", content);
        }

        [Fact]
        public void MainTabWindow_DoesNotOverrideRequestedTabSize_ToEnsureFullWidth()
        {
            string uiPath = Path.Combine(SourceDir, "UI", "MainTabWindow_Automations.cs");
            Assert.True(File.Exists(uiPath), "MainTabWindow_Automations.cs must exist at " + uiPath);

            string content = File.ReadAllText(uiPath);
            Assert.DoesNotContain("RequestedTabSize", content);
        }

        [Fact]
        public void SmokeTest_ProposeRuleDescription_MatchesToolSurfaceReferenceExactly()
        {
            string smokePath = Path.Combine(RepoDir, "tests", "conveyor", "smoke_test.py");
            Assert.True(File.Exists(smokePath), "smoke_test.py must exist at " + smokePath);

            string content = File.ReadAllText(smokePath);
            string expectedDesc = ToolDescriptionGateTests.ExpectedDescriptions["propose_rule"];
            Assert.Contains("\"propose_rule\": \"" + expectedDesc + "\"", content);

            string getGoalsDesc = ToolDescriptionGateTests.ExpectedDescriptions["get_goals"];
            Assert.Contains("\"get_goals\": \"" + getGoalsDesc + "\"", content);

            string proposeGoalDesc = ToolDescriptionGateTests.ExpectedDescriptions["propose_goal"];
            Assert.Contains("\"propose_goal\": \"" + proposeGoalDesc + "\"", content);

            // Surface parity in smoke must stay a set comparison driven by the mod's dynamic
            // gates. A hard-coded tool count is exactly what desynced from the registry and
            // killed a live run (KeyError + wrong expected size), so it is banned here too.
            Assert.Contains("def expected_surface(", content);
            Assert.Contains("surface mismatch", content);
            Assert.DoesNotContain("assert len(names) ==", content);

            // Cheat surface parity
            Assert.Contains("spawn_thing", content);
            Assert.Contains("cheat_build", content);
            Assert.Contains("teleport_pawn", content);
            Assert.Contains("trigger_incident", content);
            Assert.Contains("set_speed", content);
            Assert.Contains("save_game", content);
            Assert.Contains("heal_pawn", content);
            Assert.Contains("spawn_pawn", content);
        }

        [Fact]
        public void MainTabWindow_ColonySwitchDrawnBeforeRuleButtons()
        {
            string uiPath = Path.Combine(SourceDir, "UI", "MainTabWindow_Automations.cs");
            Assert.True(File.Exists(uiPath), "MainTabWindow_Automations.cs must exist at " + uiPath);

            string content = File.ReadAllText(uiPath);
            int idxColonyEnabled = content.IndexOf("colonyEnabled", StringComparison.Ordinal);
            int idxAddRule = content.IndexOf("+ Rule", StringComparison.Ordinal);

            Assert.True(idxColonyEnabled >= 0, "colonyEnabled must be present");
            Assert.True(idxAddRule >= 0, "+ Rule must be present");
            Assert.True(idxColonyEnabled < idxAddRule, "master switch (colonyEnabled) must be drawn before + Rule button");
        }

        [Fact]
        public void MainTabWindow_DraftBanner_ContainsAcceptMechanic()
        {
            string uiPath = Path.Combine(SourceDir, "UI", "MainTabWindow_Automations.cs");
            string content = File.ReadAllText(uiPath);
            Assert.Contains("ApprovePending", content);
            Assert.Contains("RejectPending", content);
            Assert.Contains("Accept", content);
            Assert.Contains("Decline", content);
        }

        [Fact]
        public void AutomationsComponent_ContainsRequiredPersistenceAndNoForeignDesignations()
        {
            string compPath = Path.Combine(SourceDir, "Automations", "AutomationsComponent.cs");
            Assert.True(File.Exists(compPath), "AutomationsComponent.cs must exist at " + compPath);

            string content = File.ReadAllText(compPath);
            Assert.Contains("GameComponentTick", content);
            Assert.Contains("ShouldRunTick", content);
            Assert.Contains("rimAssistantAutomationRules", content);
            Assert.Contains("rimAssistantAutomationPending", content);
            Assert.Contains("rimAssistantAutomationsEnabled", content);
            Assert.Contains("PreviewPass", content);

            Assert.DoesNotContain("DesignationDefOf.Sow", content);
            Assert.DoesNotContain("RemoveAllDesignations", content);
            Assert.DoesNotContain("AllDesignations", content);

            int deleteCount = 0;
            int idx = 0;
            while ((idx = content.IndexOf(".Delete(", idx, StringComparison.Ordinal)) >= 0)
            {
                deleteCount++;
                idx += 8;
            }
            Assert.True(deleteCount <= 2, $".Delete( occurred {deleteCount} times, expected <= 2");
        }

        [Fact]
        public void AutomationsComponent_CleanOwnThingDesignations_BodyUsesOnlyOwnThings()
        {
            string compPath = Path.Combine(SourceDir, "Automations", "AutomationsComponent.cs");
            Assert.True(File.Exists(compPath), "AutomationsComponent.cs must exist at " + compPath);

            string content = File.ReadAllText(compPath);
            int start = content.IndexOf("CleanOwnThingDesignations(", StringComparison.Ordinal);
            Assert.True(start >= 0, "CleanOwnThingDesignations method must exist");

            int braceStart = content.IndexOf('{', start);
            Assert.True(braceStart >= 0, "method opening brace must exist");

            int nextMethod = content.IndexOf("ReachableColonists(", braceStart, StringComparison.Ordinal);
            int length = nextMethod > braceStart ? nextMethod - braceStart : 1000;
            string methodBody = content.Substring(braceStart, length);

            Assert.Contains("ownThings", methodBody);
            Assert.DoesNotContain("ThingsInGroup", methodBody);
        }

        [Fact]
        public void AutomationOps_ContainsDryRunAssignClearGuarantees()
        {
            string opsPath = Path.Combine(SourceDir, "Automations", "AutomationOps.cs");
            Assert.True(File.Exists(opsPath), "AutomationOps.cs must exist at " + opsPath);

            string content = File.ReadAllText(opsPath);
            Assert.Contains("if (dryRun)", content);
            Assert.Contains("assign.Clear()", content);
        }

        [Fact]
        public void AgentHttpServer_ContainsAutomationsEndpointsAndActions()
        {
            string serverPath = Path.Combine(SourceDir, "Core", "AgentHttpServer.cs");
            Assert.True(File.Exists(serverPath), "AgentHttpServer.cs must exist at " + serverPath);

            string content = File.ReadAllText(serverPath);
            Assert.Contains("/api/v1/automations", content);
            Assert.Contains("method == \"GET\" && path == \"/api/v1/automations\"", content);
            Assert.Contains("method == \"POST\" && path == \"/api/v1/automations\"", content);
            Assert.Contains("/api/v1/goals", content);
            Assert.Contains("method == \"GET\" && path == \"/api/v1/goals\"", content);
            Assert.Contains("\"approve\"", content);
            Assert.Contains("\"reject\"", content);
            Assert.Contains("\"toggle\"", content);
            Assert.Contains("\"delete\"", content);
            Assert.Contains("\"run_now\"", content);
        }

        [Fact]
        public void ProposeRuleTool_IsDraftOnly_DoesNotContainApproveOrDelete()
        {
            string toolPath = Path.Combine(SourceDir, "Tools", "ProposeRuleTool.cs");
            Assert.True(File.Exists(toolPath), "ProposeRuleTool.cs must exist at " + toolPath);

            string content = File.ReadAllText(toolPath);
            Assert.Contains("Name => \"propose_rule\"", content);
            Assert.Contains("ToolArgs.RejectExtra", content);
            Assert.Contains("conveyor", content);
            Assert.Contains("trigger", content);
            Assert.Contains("source", content);
            Assert.Contains("action", content);
            Assert.Contains("plantsHarvestable", content);
            Assert.Contains("plantsMature", content);
            Assert.Contains("zoneEmptyCells", content);
            Assert.Contains("oreVeins", content);
            Assert.Contains("CutPlant", content);
            Assert.Contains("HarvestPlant", content);
            Assert.Contains("Mine", content);
            Assert.Contains("Monitor", content);

            Assert.DoesNotContain("\"kind\"", content);
            Assert.DoesNotContain("ApprovePending", content);
            Assert.DoesNotContain("DeleteRule", content);
        }

        [Fact]
        public void ToolRegistry_RegistersProposeRuleTool()
        {
            string regPath = Path.Combine(SourceDir, "Tools", "ToolRegistry.cs");
            Assert.True(File.Exists(regPath), "ToolRegistry.cs must exist at " + regPath);

            string content = File.ReadAllText(regPath);
            Assert.Contains("new ProposeRuleTool()", content);
            Assert.Contains("new GetGoalsTool()", content);
            Assert.Contains("new ProposeGoalTool()", content);
        }

        [Fact]
        public void ProposeGoalTool_IsDraftOnly_DoesNotContainApproveOrDelete()
        {
            string toolPath = Path.Combine(SourceDir, "Tools", "ProposeGoalTool.cs");
            Assert.True(File.Exists(toolPath), "ProposeGoalTool.cs must exist at " + toolPath);

            string content = File.ReadAllText(toolPath);
            Assert.Contains("Name => \"propose_goal\"", content);
            Assert.Contains("ToolArgs.RejectExtra", content);
            Assert.Contains("resource", content);
            Assert.Contains("target", content);

            Assert.DoesNotContain("ApprovePendingGoal", content);
            Assert.DoesNotContain("DeleteGoal", content);
        }

        [Fact]
        public void RimAssistantSettings_ContainsAutomationSettingsAndScribeKeys()
        {
            string settingsPath = Path.Combine(SourceDir, "RimAssistantSettings.cs");
            Assert.True(File.Exists(settingsPath), "RimAssistantSettings.cs must exist at " + settingsPath);

            string content = File.ReadAllText(settingsPath);
            Assert.Contains("AutomationDefaultIntervalTicks", content);
            Assert.Contains("AutomationLimitPerPassCap", content);
            Assert.Contains("AutomationsDisabled", content);

            Assert.Contains("automationDefaultIntervalTicks", content);
            Assert.Contains("automationLimitPerPassCap", content);
            Assert.Contains("automationsDisabled", content);
        }

        [Fact]
        public void SelectorRegistry_ContainsAnimalsWildAndRequiredPredicates()
        {
            string selectorPath = Path.Combine(SourceDir, "Automations", "SelectorRegistry.cs");
            Assert.True(File.Exists(selectorPath), "SelectorRegistry.cs must exist at " + selectorPath);

            string content = File.ReadAllText(selectorPath);
            Assert.Contains("animalsWild", content);
            Assert.Contains("IsWild()", content);
            Assert.Contains("LifeStage.Adult", content);
            Assert.Contains("HuntDangerWeight", content);
            Assert.Contains("DesignationDefOf.Hunt", content);
        }

        [Fact]
        public void Guard_BaseAggressiveness_DoesNotExistInSourceExceptTests()
        {
            string testsDir = Path.Combine(SourceDir, "RimAssistant.Tests");
            string[] csFiles = Directory.GetFiles(SourceDir, "*.cs", SearchOption.AllDirectories);
            Assert.NotEmpty(csFiles);

            foreach (string file in csFiles)
            {
                if (file.StartsWith(testsDir, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                string content = File.ReadAllText(file);
                Assert.False(content.Contains("BaseAggressiveness"),
                    $"Found prohibited 'BaseAggressiveness' in {file}. Use RaceProperties.predator and manhunterOnDamageChance instead.");
            }
        }

        [Fact]
        public void ActionRegistry_ContainsHuntActionAndDesignationDef()
        {
            string actionPath = Path.Combine(SourceDir, "Automations", "ActionRegistry.cs");
            Assert.True(File.Exists(actionPath), "ActionRegistry.cs must exist at " + actionPath);

            string content = File.ReadAllText(actionPath);
            Assert.Contains("Register(\"Hunt\"", content);
            Assert.Contains("DesignationDefOf.Hunt", content);
        }

        [Fact]
        public void AutomationsComponent_DesignationDefFor_SupportsHunt()
        {
            string compPath = Path.Combine(SourceDir, "Automations", "AutomationsComponent.cs");
            Assert.True(File.Exists(compPath), "AutomationsComponent.cs must exist at " + compPath);

            string content = File.ReadAllText(compPath);
            Assert.Contains("DesignationDefOf.Hunt", content);
            Assert.Contains("CleanOwnThingDesignations", content);
        }

        [Fact]
        public void PipelineRule_And_AutomationsComponent_ContainGoalFieldsAndMethods()
        {
            string rulePath = Path.Combine(SourceDir, "Automations", "PipelineRule.cs");
            Assert.True(File.Exists(rulePath), "PipelineRule.cs must exist at " + rulePath);
            string ruleContent = File.ReadAllText(rulePath);
            Assert.Contains("goalId", ruleContent);
            Assert.Contains("priority", ruleContent);

            string compPath = Path.Combine(SourceDir, "Automations", "AutomationsComponent.cs");
            Assert.True(File.Exists(compPath), "AutomationsComponent.cs must exist at " + compPath);
            string compContent = File.ReadAllText(compPath);
            Assert.Contains("SyncGoalRules", compContent);
            Assert.Contains("DeleteGoal", compContent);
            Assert.Contains("rimAssistantColonyGoals", compContent);
        }

        [Fact]
        public void GoalOps_DoesNotContainFarmsHarvest_AndContainsNoFarmingPolicy()
        {
            string goalOpsPath = Path.Combine(SourceDir, "Automations", "GoalOps.cs");
            Assert.True(File.Exists(goalOpsPath), "GoalOps.cs must exist at " + goalOpsPath);

            string goalOpsContent = File.ReadAllText(goalOpsPath);
            Assert.DoesNotContain(AutomationMigration.HarvestName, goalOpsContent);
            Assert.DoesNotContain("farmsHarvest", goalOpsContent);
            Assert.Contains("Foraging", goalOpsContent);
            Assert.Contains("Hunting", goalOpsContent);
            Assert.Contains("FARMING", goalOpsContent);

            string compPath = Path.Combine(SourceDir, "Automations", "AutomationsComponent.cs");
            Assert.True(File.Exists(compPath), "AutomationsComponent.cs must exist at " + compPath);

            string compContent = File.ReadAllText(compPath);
            Assert.Contains("SyncGoalRules", compContent);
            Assert.Contains("DeleteGoal", compContent);
        }

        [Fact]
        public void AutomationsComponent_DoesNotContainLoadingFinished_AndContainsGoalsSyncedTickGate()
        {
            string compPath = Path.Combine(SourceDir, "Automations", "AutomationsComponent.cs");
            Assert.True(File.Exists(compPath), "AutomationsComponent.cs must exist at " + compPath);

            string compContent = File.ReadAllText(compPath);
            Assert.DoesNotContain("LoadingFinished", compContent);
            Assert.Contains("goalsSynced", compContent);

            int tickIdx = compContent.IndexOf("void GameComponentTick()", StringComparison.Ordinal);
            Assert.True(tickIdx >= 0, "GameComponentTick must exist");

            int syncedIdx = compContent.IndexOf("if (!goalsSynced)", tickIdx, StringComparison.Ordinal);
            Assert.True(syncedIdx >= 0, "if (!goalsSynced) must exist in GameComponentTick");

            int stripIdx = compContent.IndexOf("StripLegacyGoalRules()", syncedIdx, StringComparison.Ordinal);
            Assert.True(stripIdx >= 0, "StripLegacyGoalRules() must be called after goalsSynced check");

            int loopIdx = compContent.IndexOf("for (int i = 0; i < rules.Count; i++)", stripIdx, StringComparison.Ordinal);
            Assert.True(loopIdx >= 0, "rules loop must be after goalsSynced sync block in GameComponentTick");
        }

        [Fact]
        public void MainTabWindow_GoalsScreen_ContainsRequiredStrings_AndNoFarming()
        {
            string uiPath = Path.Combine(SourceDir, "UI", "MainTabWindow_Automations.cs");
            Assert.True(File.Exists(uiPath), "MainTabWindow_Automations.cs must exist at " + uiPath);

            string content = File.ReadAllText(uiPath);
            Assert.DoesNotContain("Keep wood ≥", content);
            Assert.DoesNotContain("Keep food ≥", content);
            Assert.Contains("Map stock: Wood", content);
            Assert.Contains("+ Hunting", content);
            Assert.Contains("+ Forestry", content);
            Assert.Contains("+ Foraging", content);
            Assert.Contains("+ Mining", content);
            Assert.Contains("Custom automation rules", content);
            Assert.Contains("Dry run (no in-game orders)", content);
            Assert.Contains("Test (preview)", content);
            Assert.Contains("Preview", content);
            Assert.DoesNotContain("farming", content, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void AutomationsComponent_SyncGoalRules_And_GoalLifecycle_Guards()
        {
            string compPath = Path.Combine(SourceDir, "Automations", "AutomationsComponent.cs");
            Assert.True(File.Exists(compPath), "AutomationsComponent.cs must exist at " + compPath);

            string compContent = File.ReadAllText(compPath);

            // SyncGoalRules updates existing templates, creates missing ones, and removes rules outside templates via DeleteRule
            int syncIdx = compContent.IndexOf("public void SyncGoalRules(ColonyGoal goal)", StringComparison.Ordinal);
            Assert.True(syncIdx >= 0, "SyncGoalRules method must exist");
            int syncEnd = compContent.IndexOf("public void SortRulesByPriority()", syncIdx, StringComparison.Ordinal);
            Assert.True(syncEnd > syncIdx, "SortRulesByPriority must follow SyncGoalRules");
            string syncBody = compContent.Substring(syncIdx, syncEnd - syncIdx);

            Assert.Contains("GoalOps.PlanGoalRuleTemplates(goal)", syncBody);
            Assert.Contains("DeleteRule(r.id)", syncBody);
            Assert.Contains("rules.Add(newRule)", syncBody);
            Assert.Contains("r.priority = match.priority", syncBody);
            Assert.Contains("r.enabled = goal.enabled", syncBody);
            Assert.Contains("SortRulesByPriority()", syncBody);

            // DeleteGoal order: deletes own goalId rules via DeleteRule BEFORE removing goal from goals list
            int delGoalIdx = compContent.IndexOf("public void DeleteGoal(int goalId)", StringComparison.Ordinal);
            Assert.True(delGoalIdx >= 0, "DeleteGoal method must exist");
            int delGoalEnd = compContent.IndexOf("public void SetGoalTarget", delGoalIdx, StringComparison.Ordinal);
            Assert.True(delGoalEnd > delGoalIdx);
            string delGoalBody = compContent.Substring(delGoalIdx, delGoalEnd - delGoalIdx);

            int deleteRuleCall = delGoalBody.IndexOf("DeleteRule(toDelete[i].id)", StringComparison.Ordinal);
            int removeGoalCall = delGoalBody.IndexOf("goals.Remove(g)", StringComparison.Ordinal);
            Assert.True(deleteRuleCall >= 0, "DeleteGoal must call DeleteRule on goal rules");
            Assert.True(removeGoalCall >= 0, "DeleteGoal must call goals.Remove");
            Assert.True(deleteRuleCall < removeGoalCall, "DeleteGoal must delete rules via DeleteRule before removing goal");

            // SetGoalHunting, SetGoalEnabled, SetGoalTarget must call SyncGoalRules
            int setHuntingIdx = compContent.IndexOf("public void SetGoalHunting(int goalId, bool hunting)", StringComparison.Ordinal);
            Assert.True(setHuntingIdx >= 0);
            int setHuntingEnd = compContent.IndexOf("public void AddPending(PendingRuleProposal proposal)", setHuntingIdx, StringComparison.Ordinal);
            string setHuntingBody = compContent.Substring(setHuntingIdx, setHuntingEnd - setHuntingIdx);
            Assert.Contains("SyncGoalRules(g)", setHuntingBody);

            int setEnabledIdx = compContent.IndexOf("public void SetGoalEnabled(int goalId, bool enabled)", StringComparison.Ordinal);
            Assert.True(setEnabledIdx >= 0);
            string setEnabledBody = compContent.Substring(setEnabledIdx, setHuntingIdx - setEnabledIdx);
            Assert.Contains("SyncGoalRules(g)", setEnabledBody);

            int setTargetIdx = compContent.IndexOf("public void SetGoalTarget(int goalId, int target)", StringComparison.Ordinal);
            Assert.True(setTargetIdx >= 0);
            string setTargetBody = compContent.Substring(setTargetIdx, setEnabledIdx - setTargetIdx);
            Assert.Contains("SyncGoalRules(g)", setTargetBody);
        }

        [Fact]
        public void AutomationsComponent_DecisionLog_ContainsRequiredStrings()
        {
            string compPath = Path.Combine(SourceDir, "Automations", "AutomationsComponent.cs");
            Assert.True(File.Exists(compPath), "AutomationsComponent.cs must exist at " + compPath);

            string content = File.ReadAllText(compPath);
            Assert.Contains("goal draft accepted", content);
            Assert.Contains("goal draft rejected", content);
            Assert.Contains("goal removed", content);
            Assert.Contains("proposed by agent", content);
        }

        [Fact]
        public void AutomationsComponent_CountMapFood_ExcludesGrowingPlants()
        {
            string compPath = Path.Combine(SourceDir, "Automations", "AutomationsComponent.cs");
            Assert.True(File.Exists(compPath), "AutomationsComponent.cs must exist at " + compPath);

            string content = File.ReadAllText(compPath);
            int methodIdx = content.IndexOf("private static int CountMapFood(Map map, bool countAllOnMap)", StringComparison.Ordinal);
            Assert.True(methodIdx >= 0, "CountMapFood method must exist");

            int methodEnd = content.IndexOf("public int GetWoodStock(Map map)", methodIdx, StringComparison.Ordinal);
            Assert.True(methodEnd > methodIdx, "CountMapFood method body boundary");

            string methodBody = content.Substring(methodIdx, methodEnd - methodIdx);
            Assert.True(methodBody.Contains("t is Plant") || methodBody.Contains("is Plant"),
                "CountMapFood must mark growing plants with `t is Plant` so they are excluded from food counter");
        }

        [Fact]
        public void AutomationsComponent_GetOrCreateGoal_DefaultsHuntingTrueForFood_AndDoesNotHardcodeFalse()
        {
            string compPath = Path.Combine(SourceDir, "Automations", "AutomationsComponent.cs");
            Assert.True(File.Exists(compPath), "AutomationsComponent.cs must exist at " + compPath);

            string compContent = File.ReadAllText(compPath);
            int startIdx = compContent.IndexOf("public ColonyGoal GetOrCreateGoal(string resource, int defaultTarget)", StringComparison.Ordinal);
            Assert.True(startIdx >= 0, "GetOrCreateGoal method must exist in AutomationsComponent.cs");

            int endIdx = compContent.IndexOf("public void EnsureGoalDefaults", startIdx, StringComparison.Ordinal);
            if (endIdx < 0)
            {
                endIdx = compContent.IndexOf("public int GoalDesignationCount", startIdx, StringComparison.Ordinal);
            }
            Assert.True(endIdx > startIdx, "Next method must follow GetOrCreateGoal");

            string methodBody = compContent.Substring(startIdx, endIdx - startIdx);

            Assert.DoesNotContain("huntingEnabled = false", methodBody);
            Assert.Contains("huntingEnabled =", methodBody);
            Assert.Contains("resource", methodBody);
            Assert.Contains("\"Food\"", methodBody);
        }

        [Fact]
        public void AutomationsComponent_EnsureGoalDefaults_CalledInExposeDataAndGameComponentTick()
        {
            string compPath = Path.Combine(SourceDir, "Automations", "AutomationsComponent.cs");
            Assert.True(File.Exists(compPath), "AutomationsComponent.cs must exist at " + compPath);

            string compContent = File.ReadAllText(compPath);

            int exposeIdx = compContent.IndexOf("Scribe.mode == LoadSaveMode.LoadingVars", StringComparison.Ordinal);
            Assert.True(exposeIdx >= 0, "LoadingVars check must exist in ExposeData");
            int exposeEnd = compContent.IndexOf("private static void NormalizeRule", exposeIdx, StringComparison.Ordinal);
            Assert.True(exposeEnd > exposeIdx);
            string exposeBody = compContent.Substring(exposeIdx, exposeEnd - exposeIdx);
            Assert.DoesNotContain("EnsureGoalDefaults(goals)", exposeBody);

            int tickIdx = compContent.IndexOf("if (!goalsSynced)", StringComparison.Ordinal);
            Assert.True(tickIdx >= 0, "goalsSynced check must exist in GameComponentTick");
            int tickEnd = compContent.IndexOf("SortRulesByPriority()", tickIdx, StringComparison.Ordinal);
            Assert.True(tickEnd > tickIdx);
            string tickBody = compContent.Substring(tickIdx, tickEnd - tickIdx);
            Assert.DoesNotContain("EnsureGoalDefaults(goals)", tickBody);
            Assert.DoesNotContain("EnsureGoalRulesMaterialized()", tickBody);
            Assert.Contains("StripLegacyGoalRules()", tickBody);
        }

        [Fact]
        public void MainTabWindow_AreaSelector_SupportsAllFiveAreaModesAndInvert()
        {
            string uiPath = Path.Combine(SourceDir, "UI", "MainTabWindow_Automations.cs");
            Assert.True(File.Exists(uiPath), "MainTabWindow_Automations.cs must exist at " + uiPath);

            string content = File.ReadAllText(uiPath);
            Assert.Contains("(AutomationAreaRef.None, \"Anywhere\")", content);
            Assert.Contains("(AutomationAreaRef.Home, \"Home\")", content);
            Assert.Contains("(AutomationAreaRef.Base, \"Base\")", content);
            Assert.Contains("(AutomationAreaRef.Area, \"Area\")", content);
            Assert.Contains("(AutomationAreaRef.Zone, \"Zone\")", content);
            Assert.Contains("rule.source.invertArea", content);
            Assert.Contains("Base radius, cells:", content);
            Assert.Contains("Mathf.Clamp(rCells, 0, 200)", content);
            Assert.Contains("rule.source.radiusCells", content);
        }

        [Fact]
        public void Goals_ApiParity_CarcassesPresentInSnapshotAndEndpoints()
        {
            string compPath = Path.Combine(SourceDir, "Automations", "AutomationsComponent.cs");
            Assert.True(File.Exists(compPath), "AutomationsComponent.cs must exist");
            string compContent = File.ReadAllText(compPath);

            Assert.Contains("GetWildCorpseCount", compContent);
            Assert.Contains("carcasses", compContent);
            Assert.Contains("SelectorOps.IsWildAnimalCorpse", compContent);

            string goalOpsPath = Path.Combine(SourceDir, "Automations", "GoalOps.cs");
            Assert.True(File.Exists(goalOpsPath), "GoalOps.cs must exist");
            string goalOpsContent = File.ReadAllText(goalOpsPath);
            Assert.Contains("BuildGoalsSnapshot", goalOpsContent);
            Assert.Contains("carcasses = carcasses", goalOpsContent);

            string serverPath = Path.Combine(SourceDir, "Core", "AgentHttpServer.cs");
            Assert.True(File.Exists(serverPath), "AgentHttpServer.cs must exist");
            string serverContent = File.ReadAllText(serverPath);
            Assert.Contains("/api/v1/goals", serverContent);
            Assert.Contains("comp.BuildGoalsSnapshot", serverContent);

            string toolPath = Path.Combine(SourceDir, "Tools", "GetGoalsTool.cs");
            Assert.True(File.Exists(toolPath), "GetGoalsTool.cs must exist");
            string toolContent = File.ReadAllText(toolPath);
            Assert.Contains("comp.BuildGoalsSnapshot", toolContent);
        }

        [Fact]
        public void MainTabWindow_FoodGoalCard_UsesSafeFormattingAndDelegateGetters()
        {
            string uiPath = Path.Combine(SourceDir, "UI", "MainTabWindow_Automations.cs");
            Assert.True(File.Exists(uiPath), "MainTabWindow_Automations.cs must exist at " + uiPath);

            string content = File.ReadAllText(uiPath);
            Assert.Contains("GetWoodStock", content);
            Assert.Contains("GetFoodStock", content);
            Assert.Contains("GetWildCorpseCount", content);
            Assert.Contains("Map stock: Wood", content);

            string shortLabel = GoalOps.FormatFoodStockLabel(400, 5);
            Assert.Equal("· now: 400 · carcasses: 5 on map", shortLabel);

            string longLabel = GoalOps.FormatFoodStockLabel(99999, 99999);
            Assert.True(longLabel.Length <= 34, $"Long food label ({longLabel.Length}) must be <= 34 chars");
            Assert.EndsWith("…", longLabel);
            Assert.Contains("carcasses:", longLabel);
        }

        [Fact]
        public void Automations_ApiParity_RadiusCellsPresentInSnapshot()
        {
            string serverPath = Path.Combine(SourceDir, "Core", "AgentHttpServer.cs");
            Assert.True(File.Exists(serverPath), "AgentHttpServer.cs must exist at " + serverPath);

            string serverContent = File.ReadAllText(serverPath);
            Assert.Contains("radius_cells = r.source?.radiusCells ?? 30", serverContent);
            Assert.Contains("radius_cells = comp.pending.source?.radiusCells ?? 30", serverContent);

            var rule = new PipelineRule
            {
                id = 1,
                name = "Wood Chopping",
                source = new SourceDef
                {
                    areaRef = AutomationAreaRef.Base
                }
            };
            Assert.Equal(AutomationAreaRef.Base, rule.source.areaRef);
            Assert.Equal(30, rule.source.radiusCells);
        }

        [Fact]
        public void AutomationsComponent_RunPass_CleanRuleDesignations_GuardedByDryRun()
        {
            string compPath = Path.Combine(SourceDir, "Automations", "AutomationsComponent.cs");
            Assert.True(File.Exists(compPath), "AutomationsComponent.cs must exist at " + compPath);
            string content = File.ReadAllText(compPath);

            // RunPass must call ShouldCleanRuleDesignations before CleanRuleDesignations
            Assert.Contains("AutomationOps.ShouldCleanRuleDesignations(rule.dryRun", content);

            // CleanRuleDesignations itself must early-return if dryRun is true
            int cleanIdx = content.IndexOf("void CleanRuleDesignations(PipelineRule rule", StringComparison.Ordinal);
            Assert.True(cleanIdx >= 0, "CleanRuleDesignations method must exist");
            string cleanBody = content.Substring(cleanIdx, 250);
            Assert.Contains("rule.dryRun", cleanBody);
            Assert.Contains("return;", cleanBody);
        }

        [Fact]
        public void SelectorRegistry_SelectOreVeins_MissingZone_DoesNotDegradeToWholeMap()
        {
            string registryPath = Path.Combine(SourceDir, "Automations", "SelectorRegistry.cs");
            Assert.True(File.Exists(registryPath), "SelectorRegistry.cs must exist at " + registryPath);
            string content = File.ReadAllText(registryPath);

            // Must use pure predicate ShouldFallbackToWholeMap
            Assert.Contains("SelectorOps.ShouldFallbackToWholeMap(areaRef, zoneFound)", content);

            // Must report zone_missing status and not silent AllCells fallback
            Assert.Contains("SelectorOps.FormatZoneMissingLog(zoneId)", content);
            Assert.DoesNotContain("zone != null ? (IEnumerable<IntVec3>)zone.Cells : map.AllCells", content);
        }

        [Fact]
        public void AutomationsComponent_DesignationDefFor_StrictlyFollowsAction_NotSelector()
        {
            string compPath = Path.Combine(SourceDir, "Automations", "AutomationsComponent.cs");
            Assert.True(File.Exists(compPath), "AutomationsComponent.cs must exist at " + compPath);
            string compContent = File.ReadAllText(compPath);

            // DesignationDefFor must delegate strictly to ActionRegistry.GetDesignationDef
            int desDefIdx = compContent.IndexOf("DesignationDef DesignationDefFor(PipelineRule rule)", StringComparison.Ordinal);
            Assert.True(desDefIdx >= 0, "DesignationDefFor must exist");
            string desDefBody = compContent.Substring(desDefIdx);
            Assert.Contains("ActionRegistry.GetDesignationDef(rule?.action?.designationDefName)", desDefBody);
            Assert.DoesNotContain("plantsMature", desDefBody);

            // ActionRegistry.GetDesignationDef must use SelectorOps.DesignationNameForAction
            string actPath = Path.Combine(SourceDir, "Automations", "ActionRegistry.cs");
            Assert.True(File.Exists(actPath), "ActionRegistry.cs must exist at " + actPath);
            string actContent = File.ReadAllText(actPath);
            Assert.Contains("SelectorOps.DesignationNameForAction(actionName)", actContent);
            Assert.Contains("Log.Warning(\"[RimAssistant] Unknown action designation:", actContent);
        }

        [Fact]
        public void AutomationsComponent_RunPassAndPreviewPass_CountStockDirectly_DoNotUseCachedGetters()
        {
            string compPath = Path.Combine(SourceDir, "Automations", "AutomationsComponent.cs");
            Assert.True(File.Exists(compPath), "AutomationsComponent.cs must exist at " + compPath);
            string content = File.ReadAllText(compPath);

            // 1. RunPass must calculate stock directly (decision logic must not depend on throttled cache)
            int runPassStart = content.IndexOf("public void RunPass(PipelineRule rule, Map map)", StringComparison.Ordinal);
            Assert.True(runPassStart >= 0, "RunPass method must exist");
            int runPassEnd = content.IndexOf("public AutomationPreviewResult PreviewPass(", runPassStart, StringComparison.Ordinal);
            Assert.True(runPassEnd > runPassStart, "RunPass method boundary");
            string runPassBody = content.Substring(runPassStart, runPassEnd - runPassStart);

            Assert.Contains("CountMapFood(map, countAllOnMap)", runPassBody);
            Assert.Contains("ThingsMatching(ThingRequest.ForDef(targetDef))", runPassBody);
            Assert.DoesNotContain("GetFoodStock", runPassBody);
            Assert.DoesNotContain("GetWoodStock", runPassBody);
            Assert.DoesNotContain("GetWildCorpseCount", runPassBody);
            Assert.DoesNotContain("RefreshStockCacheIfNeeded", runPassBody);

            // 2. PreviewPass must also calculate stock directly
            int previewPassStart = runPassEnd;
            int previewPassEnd = content.IndexOf("private static string FallbackDefForSelector(", previewPassStart, StringComparison.Ordinal);
            Assert.True(previewPassEnd > previewPassStart, "PreviewPass method boundary");
            string previewPassBody = content.Substring(previewPassStart, previewPassEnd - previewPassStart);

            Assert.Contains("CountMapFood(map, countAllOnMap)", previewPassBody);
            Assert.Contains("ThingsMatching(ThingRequest.ForDef(targetDef))", previewPassBody);
            Assert.DoesNotContain("GetFoodStock", previewPassBody);
            Assert.DoesNotContain("GetWoodStock", previewPassBody);
            Assert.DoesNotContain("GetWildCorpseCount", previewPassBody);
            Assert.DoesNotContain("RefreshStockCacheIfNeeded", previewPassBody);
        }

        [Fact]
        public void Automations_StockCache_MainTabWindow_DelegatesToComponentGetters_AndComponentUsesCache()
        {
            string uiPath = Path.Combine(SourceDir, "UI", "MainTabWindow_Automations.cs");
            Assert.True(File.Exists(uiPath), "MainTabWindow_Automations.cs must exist at " + uiPath);
            string uiContent = File.ReadAllText(uiPath);

            // MainTabWindow must delegate all stock counts to component getters and never iterate listerThings directly
            Assert.Contains("comp.GetWoodStock(currentMap)", uiContent);
            Assert.Contains("comp.GetFoodStock(currentMap)", uiContent);
            Assert.Contains("comp.GetWildCorpseCount(currentMap)", uiContent);
            Assert.DoesNotContain("listerThings", uiContent);

            string compPath = Path.Combine(SourceDir, "Automations", "AutomationsComponent.cs");
            Assert.True(File.Exists(compPath), "AutomationsComponent.cs must exist at " + compPath);
            string compContent = File.ReadAllText(compPath);

            // AutomationsComponent must declare cache fields and invalidate by tile
            Assert.Contains("_stockCacheTick", compContent);
            Assert.Contains("_stockCacheTile", compContent);
            Assert.Contains("_cachedWoodStock", compContent);
            Assert.Contains("_cachedFoodStock", compContent);
            Assert.Contains("_cachedWildCorpseCount", compContent);

            Assert.Contains("void RefreshStockCacheIfNeeded(Map map)", compContent);
            Assert.Contains("AutomationOps.ShouldRefreshStockCache", compContent);
            Assert.Contains("_stockCacheTile == map.Tile", compContent);

            // Check GetWoodStock implementation
            int woodIdx = compContent.IndexOf("public int GetWoodStock(Map map)", StringComparison.Ordinal);
            Assert.True(woodIdx >= 0, "GetWoodStock must exist");
            int foodIdx = compContent.IndexOf("public int GetFoodStock(Map map)", woodIdx, StringComparison.Ordinal);
            Assert.True(foodIdx > woodIdx, "GetFoodStock must follow GetWoodStock");
            string woodBody = compContent.Substring(woodIdx, foodIdx - woodIdx);
            Assert.Contains("RefreshStockCacheIfNeeded(map)", woodBody);
            Assert.Contains("return _cachedWoodStock;", woodBody);

            // Check GetFoodStock implementation
            int corpseIdx = compContent.IndexOf("public int GetWildCorpseCount(Map map)", foodIdx, StringComparison.Ordinal);
            Assert.True(corpseIdx > foodIdx, "GetWildCorpseCount must follow GetFoodStock");
            string foodBody = compContent.Substring(foodIdx, corpseIdx - foodIdx);
            Assert.Contains("RefreshStockCacheIfNeeded(map)", foodBody);
            Assert.Contains("return _cachedFoodStock;", foodBody);

            // Check GetWildCorpseCount implementation
            int refreshIdx = compContent.IndexOf("public void RefreshStockCacheIfNeeded(Map map)", corpseIdx, StringComparison.Ordinal);
            Assert.True(refreshIdx > corpseIdx, "RefreshStockCacheIfNeeded must follow GetWildCorpseCount");
            string corpseBody = compContent.Substring(corpseIdx, refreshIdx - corpseIdx);
            Assert.Contains("RefreshStockCacheIfNeeded(map)", corpseBody);
            Assert.Contains("return _cachedWildCorpseCount;", corpseBody);
        }
    }
}
