using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace RimAssistant.Automations
{
    public class AutomationPreviewResult
    {
        public List<string> lines = new List<string>();
        public string summary = string.Empty;
    }

    /// <summary>
    /// Colony-level storage + zero-TPS engine for deterministic automations (iteration 24).
    /// Rules persist into the save as JSON (Scribe string, same pattern as
    /// ConversationGameComponent) — NOT in mod XML settings. The LLM never runs at pass
    /// time: GameComponentTick early-returns until a rule's interval elapsed, then one
    /// deterministic poller pass runs (stock → cleanup → candidates → CM-style sort →
    /// capped assign).
    /// The engine only ever creates/removes designations recorded in a rule's own lists;
    /// player designations are never touched.
    /// <para>
    /// RimWorld 1.6 fact-check note: DesignationDefOf has NO Sow designation (verified
    /// against DesignationDefOf metadata and Core Designations.xml — sowing is performed
    /// directly by WorkGiver_GrowerSow with no cell designation). The Sow rule therefore
    /// monitors growing-zone occupancy and logs sow blockers (allowSow off, season, roof)
    /// instead of designating cells; it never touches any designation.
    /// </para>
    /// </summary>
    public class AutomationsComponent : GameComponent
    {
        private const string DefaultWoodDef = AutomationKeys.Wood;
        private const string DefaultFoodDef = AutomationKeys.Food;
        private const int TicksPerDay = 60000;
        private const int TicksPerHour = 2500;

        public bool colonyEnabled = true;
        public List<PipelineRule> rules = new List<PipelineRule>();
        public List<ColonyGoal> goals = new List<ColonyGoal>();
        public bool advancedMode;
        public PendingRuleProposal pending;
        public PendingGoalProposal pendingGoal;
        private bool goalsSynced;

        /// <summary>Runtime-only decision log ring buffer (HH:mm | rule | what | why).</summary>
        public List<string> decisionLog = new List<string>();

        // Runtime stock cache for UI / goals snapshot (avoids O(N) map scans every OnGUI frame)
        private int _stockCacheTick = -1;
        private int _stockCacheTile = -1;
        private int _cachedWoodStock;
        private int _cachedFoodStock;
        private int _cachedWildCorpseCount;
        private readonly Dictionary<string, int> _cachedDefStock = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        public AutomationsComponent()
        {
        }

        public AutomationsComponent(Game game)
        {
        }

        /// <summary>Resolves the component for the active game (null outside a session).</summary>
        public static AutomationsComponent Get()
        {
            Game game = Current.Game;
            return game?.GetComponent<AutomationsComponent>();
        }

        /// <summary>Global game clock (same source CM uses for ShouldDoNow).</summary>
        private static int Clock
        {
            get
            {
                TickManager tm = Find.TickManager;
                return tm?.TicksGame ?? 0;
            }
        }

        // ---------------------------------------------------------------- persistence

        public override void ExposeData()
        {
            base.ExposeData();

            string rulesJson = null;
            string pendingJson = null;
            string goalsJson = null;
            string pendingGoalJson = null;
            bool enabled = colonyEnabled;
            bool goalsAdvanced = advancedMode;

            if (Scribe.mode == LoadSaveMode.Saving)
            {
                rulesJson = JsonConvert.SerializeObject(rules ?? new List<PipelineRule>());
                pendingJson = pending != null ? JsonConvert.SerializeObject(pending) : null;
                goalsJson = JsonConvert.SerializeObject(goals ?? new List<ColonyGoal>());
                pendingGoalJson = pendingGoal != null ? JsonConvert.SerializeObject(pendingGoal) : null;
            }

            Scribe_Values.Look(ref rulesJson, "rimAssistantAutomationRules");
            Scribe_Values.Look(ref pendingJson, "rimAssistantAutomationPending");
            Scribe_Values.Look(ref enabled, "rimAssistantAutomationsEnabled", true);
            Scribe_Values.Look(ref goalsJson, "rimAssistantColonyGoals");
            Scribe_Values.Look(ref goalsAdvanced, "rimAssistantGoalsAdvanced", false);
            Scribe_Values.Look(ref pendingGoalJson, "rimAssistantGoalPending");

            if (Scribe.mode == LoadSaveMode.LoadingVars)
            {
                colonyEnabled = enabled;
                advancedMode = goalsAdvanced;
                rules = new List<PipelineRule>();
                goals = new List<ColonyGoal>();
                pending = null;
                pendingGoal = null;
                decisionLog = decisionLog ?? new List<string>();
                decisionLog.Clear();

                if (!string.IsNullOrWhiteSpace(pendingGoalJson))
                {
                    try
                    {
                        pendingGoal = JsonConvert.DeserializeObject<PendingGoalProposal>(pendingGoalJson);
                    }
                    catch (Exception ex)
                    {
                        Log.Warning("[RimAssistant] Automations: failed to deserialize pending goal: " + ex.Message);
                        pendingGoal = null;
                    }
                }

                if (!string.IsNullOrWhiteSpace(goalsJson))
                {
                    try
                    {
                        goals = JsonConvert.DeserializeObject<List<ColonyGoal>>(goalsJson)
                                ?? new List<ColonyGoal>();
                    }
                    catch (Exception ex)
                    {
                        Log.Warning("[RimAssistant] Automations: failed to deserialize colony goals: " + ex.Message);
                        goals = new List<ColonyGoal>();
                    }
                }

                if (!string.IsNullOrWhiteSpace(rulesJson))
                {
                    List<string> skipped;
                    AutomationMigration.TryParseRulesTolerant(rulesJson, out rules, out skipped);
                    if (skipped != null)
                    {
                        for (int i = 0; i < skipped.Count; i++)
                        {
                            Log.Warning("[RimAssistant] Automations: skipped invalid rule entry: " + skipped[i]);
                        }
                    }
                }

                if (!string.IsNullOrWhiteSpace(pendingJson))
                {
                    try
                    {
                        if (AutomationMigration.IsV0Json(pendingJson))
                        {
                            pending = AutomationMigration.MigrateV0Pending(pendingJson);
                        }
                        else
                        {
                            pending = JsonConvert.DeserializeObject<PendingRuleProposal>(pendingJson);
                        }
                    }
                    catch (Exception ex)
                    {
                        Log.Warning("[RimAssistant] Automations: failed to deserialize pending rule: " + ex.Message);
                        pending = null;
                    }
                }

                foreach (PipelineRule rule in rules)
                {
                    NormalizeRule(rule);
                }

                int loadMapTile = Find.CurrentMap?.Tile ?? (Find.Maps != null && Find.Maps.Count > 0 ? Find.Maps[0].Tile : -1);
                foreach (PipelineRule rule in rules)
                {
                    if (rule == null) continue;
                    bool needsWarning;
                    int resolvedTile = AutomationMigration.ResolveMigratedMapTile(rule.mapTile, loadMapTile, out needsWarning);
                    if (needsWarning)
                    {
                        rule.mapTile = resolvedTile;
                        if (resolvedTile >= 0)
                        {
                            Log.Warning($"[RimAssistant] Automation rule #{rule.id} ('{rule.name}') had unassigned mapTile; migrated to map tile {resolvedTile}.");
                        }
                        else
                        {
                            Log.Warning($"[RimAssistant] Automation rule #{rule.id} ('{rule.name}') has unassigned mapTile (-1) and no map is available at load time.");
                        }
                    }
                }

                goalsSynced = false;
            }
        }

        private static void NormalizeRule(PipelineRule rule)
        {
            if (rule == null)
            {
                return;
            }

            if (rule.trigger == null)
            {
                rule.trigger = new TriggerDef();
            }

            // Repairs rules persisted by pre-fix builds: the built-in food template and the v0
            // migration used a dead def name as trigger key, so the stock counter stayed 0.
            rule.trigger.thingDefName = AutomationKeys.NormalizeTriggerKey(rule.trigger.thingDefName);

            if (rule.source == null)
            {
                rule.source = new SourceDef();
            }

            if (rule.source.defNames == null)
            {
                rule.source.defNames = new List<string>();
            }

            if (string.IsNullOrWhiteSpace(rule.source.huntingResource))
            {
                rule.source.huntingResource = "meat";
            }

            if (rule.action == null)
            {
                rule.action = new ActionDef();
            }

            if (string.IsNullOrEmpty(rule.sortMode))
            {
                rule.sortMode = "score";
            }

            rule.ownThings = rule.ownThings ?? new List<OwnThingRecord>();
            rule.ownCells = rule.ownCells ?? new List<OwnCellRecord>();
            rule.intervalTicks = AutomationOps.ClampIntervalTicks(rule.intervalTicks, 2500);
            rule.limitPerPass = Math.Max(1, rule.limitPerPass);
            if (rule.goalId >= 0)
            {
                rule.priority = Math.Max(1, rule.priority);
            }
        }

        // ---------------------------------------------------------------- engine (zero-TPS)

        /// <summary>
        /// Zero-TPS gate: called on the game tick, but performs real work only when a
        /// rule's interval has elapsed — otherwise a per-rule integer comparison and an
        /// early continue. No lambdas, no allocations on the hot path.
        /// </summary>
        public override void GameComponentTick()
        {
            base.GameComponentTick();

            if (RimAssistant_Mod.Settings?.AutomationsDisabled == true)
            {
                return;
            }

            if (!goalsSynced)
            {
                goalsSynced = true;
                StripLegacyGoalRules();
                SortRulesByPriority();
            }

            if (!colonyEnabled || rules == null || rules.Count == 0)
            {
                return;
            }

            int defaultInterval = RimAssistant_Mod.Settings?.AutomationDefaultIntervalTicks ?? 2500;
            int now = Clock;

            for (int i = 0; i < rules.Count; i++)
            {
                PipelineRule rule = rules[i];
                if (rule == null || !rule.enabled)
                {
                    continue;
                }

                int interval = AutomationOps.ClampIntervalTicks(rule.intervalTicks, defaultInterval);
                if (!AutomationOps.ShouldRunTick(now, rule.lastRunTick, interval))
                {
                    continue;
                }

                Map map = ResolveMap(rule.mapTile);
                if (map == null)
                {
                    continue;
                }

                try
                {
                    RunPass(rule, map);
                }
                catch (Exception ex)
                {
                    Log.Error("[RimAssistant] Automation rule #" + rule.id + " pass failed: " + ex);
                }
            }
        }

        private static Map ResolveMap(int mapTile)
        {
            List<Map> maps = Find.Maps;
            if (maps == null || maps.Count == 0)
            {
                return null;
            }

            if (mapTile >= 0)
            {
                for (int i = 0; i < maps.Count; i++)
                {
                    if (maps[i].Tile == mapTile)
                    {
                        return maps[i];
                    }
                }

                return null;
            }

            Log.WarningOnce("[RimAssistant] Automation rule has unassigned mapTile (-1); falling back to CurrentMap.", 9182371);
            return Find.CurrentMap ?? maps[0];
        }

        /// <summary>
        /// One deterministic pass for one rule (main thread). Forced from UI/HTTP "run_now"
        /// or from the interval gate in GameComponentTick.
        /// Universal pipeline: validate action & selector -> context -> candidates from SelectorRegistry
        /// -> stock accounting -> cleanup by action.cleanup -> plan pass -> execute via ActionRegistry -> log.
        /// </summary>
        public void RunPass(PipelineRule rule, Map map)
        {
            if (rule == null || map == null)
            {
                return;
            }

            int now = Clock;
            rule.lastRunTick = now;

            string actionName = rule.action?.designationDefName ?? string.Empty;
            string selectorType = rule.source?.selectorType ?? string.Empty;

            if (!SelectorOps.IsAllowedAction(actionName))
            {
                Log.Warning("[RimAssistant] Automation rule #" + rule.id + " pass skipped: unknown or unsafe action '" + actionName + "'");
                return;
            }

            if (!SelectorRegistry.TryGet(selectorType, out SelectorFunc selectorFunc))
            {
                Log.Warning("[RimAssistant] Automation rule #" + rule.id + " pass skipped: unknown selector '" + selectorType + "'");
                return;
            }

            string ruleName = !string.IsNullOrWhiteSpace(rule.name) ? rule.name : (rule.source?.selectorType ?? ("Rule #" + rule.id));
            var context = BuildSelectorContext(rule, map);

            SelectorResult selection = selectorFunc(rule, context);
            if (selection == null)
            {
                return;
            }

            bool noThreshold = rule.trigger?.mode == PipelineTriggerMode.Always;
            int targetCount = noThreshold ? 0 : (rule.trigger?.count ?? 0);
            bool countAllOnMap = rule.trigger?.countAllOnMap ?? true;

            // 1. Stock accounting
            int stockBase = 0;
            if (selection.StockOverride >= 0)
            {
                stockBase = selection.StockOverride;
            }
            else
            {
                // Virtual aggregate key first: "Food" is NOT a ThingDef in RimWorld 1.6
                // (AutomationKeys fact-check), so it must never go through DefDatabase<ThingDef>.
                if (GoalOps.IsFoodResource(rule.trigger?.thingDefName))
                {
                    stockBase = CountMapFood(map, countAllOnMap);
                }
                else
                {
                    ThingDef targetDef = ResolveTargetDef(rule.trigger?.thingDefName, FallbackDefForSelector(selectorType));
                    if (targetDef != null)
                    {
                        List<Thing> things = map.listerThings.ThingsMatching(ThingRequest.ForDef(targetDef));
                        for (int i = 0; i < things.Count; i++)
                        {
                            Thing t = things[i];
                            if (t.Spawned && !t.IsBurning() && (countAllOnMap || t.IsInAnyStorage()))
                            {
                                stockBase += t.stackCount;
                            }
                        }
                    }
                }
            }

            int stockTotal = AutomationOps.StockWithDesignated(stockBase, new[] { selection.DesignatedYield });

            // 2. Cleanup of OUR designations by action.cleanup policy (dryRun is strictly non-mutating)
            if (AutomationOps.ShouldCleanRuleDesignations(rule.dryRun, rule.action?.cleanup))
            {
                bool overfulfilled = !noThreshold && AutomationOps.ShouldRemoveAllOwn(stockBase, targetCount);
                CleanRuleDesignations(rule, map, overfulfilled);

                if (!overfulfilled && !noThreshold && stockTotal > targetCount)
                {
                    int trimmed = TrimExcessOwnDesignations(rule, map, stockTotal, targetCount, context.Origin);
                    if (trimmed > 0)
                    {
                        selection = selectorFunc(rule, context) ?? selection;
                        stockTotal = AutomationOps.StockWithDesignated(stockBase, new[] { selection.DesignatedYield });
                    }
                }
            }

            // 2b. Unforbid fresh animal corpses (Hunting) & control deep drills (Mining) when live
            if (!rule.dryRun)
            {
                if (selection.CorpsesToUnforbid != null && selection.CorpsesToUnforbid.Count > 0 && (rule.source?.unforbidCorpses ?? true))
                {
                    for (int i = 0; i < selection.CorpsesToUnforbid.Count; i++)
                    {
                        Corpse corpse = selection.CorpsesToUnforbid[i];
                        if (corpse != null && corpse.Spawned && !corpse.Destroyed)
                        {
                            corpse.SetForbidden(false, warnOnFail: false);
                        }
                    }
                }

                if (string.Equals(selectorType, "oreVeins", StringComparison.OrdinalIgnoreCase) && (rule.source?.controlDeepDrills ?? false))
                {
                    bool enableDrills = CmrGatheringOps.ShouldEnableDrills(true, stockTotal, targetCount);
                    UpdateDeepDrills(rule, map, enableDrills);
                }
            }

            // 3. Monitor action: read-only occupancy log, no designations
            if (string.Equals(actionName, "Monitor", StringComparison.OrdinalIgnoreCase))
            {
                string why = selection.CustomLog ?? string.Empty;
                rule.lastPassSummary = "monitor: " + stockBase + "/" + (targetCount > 0 ? targetCount.ToString() : "—");
                string line = Stamp(now) + " · " + ruleName + " · monitor: growing " + stockBase + "/" + (targetCount > 0 ? targetCount.ToString() : "—") + why;

                AutomationOps.AppendLogLine(decisionLog, line);
                LogDebug(line);
                return;
            }

            // 4. Trigger check for designation actions
            if (targetCount > 0 && stockTotal >= targetCount)
            {
                rule.lastPassSummary = "skipped: stock " + stockTotal + "/" + targetCount;
                string line = Stamp(now) + " · " + ruleName + " · skipped: stock ≥ target (" + stockTotal + "/" + targetCount + ")";
                AutomationOps.AppendLogLine(decisionLog, line);
                LogDebug(line);
                return;
            }

            // 5. Candidates
            List<SelectorTarget> targets = selection.Targets ?? new List<SelectorTarget>();
            var candidates = new List<AutomationCandidate>(targets.Count);
            for (int i = 0; i < targets.Count; i++)
            {
                candidates.Add(new AutomationCandidate
                {
                    index = i,
                    yieldNow = targets[i].YieldNow,
                    distance = targets[i].Distance,
                    danger = targets[i].DangerWeight
                });
            }

            // 6. Plan pass (sort + capped greedy assign)
            int cap = RimAssistant_Mod.Settings?.AutomationLimitPerPassCap ?? 50;
            int limit = AutomationOps.ClampLimitPerPass(rule.limitPerPass, cap);
            AutomationPassPlan plan = AutomationOps.PlanPass(
                stockTotal,
                candidates,
                targetCount,
                limit,
                rule.dryRun,
                ruleName,
                rule.sortMode ?? "score");

            // 7. Execution of assign list
            foreach (AutomationCandidate cand in plan.assign)
            {
                SelectorTarget target = targets[cand.index];
                ActionRegistry.Execute(actionName, rule, map, target);
            }

            string extra = selection.CustomLog ?? string.Empty;
            string passLog;
            if (rule.dryRun)
            {
                rule.lastPassSummary = "preview · will designate " + plan.assignedCount + " · stock " + plan.stockStart + "→" + plan.stockProjected + extra;
                passLog = Stamp(now) + " · " + ruleName + " · draft · will designate " + plan.assignedCount + " · stock " + plan.stockStart + "/" + (targetCount > 0 ? targetCount.ToString() : "—") + extra;
            }
            else
            {
                rule.lastPassSummary = "+" + plan.assignedCount + " designated · stock " + plan.stockStart + "→" + plan.stockProjected + extra;
                passLog = Stamp(now) + " · " + ruleName + " · +" + plan.assignedCount + " designated · stock " + plan.stockStart + "→" + plan.stockProjected + (targetCount > 0 ? (" (target " + targetCount + ")") : "") + extra;
            }

            AutomationOps.AppendLogLine(decisionLog, passLog);
            LogDebug(passLog);
        }

        /// <summary>
        /// Pure preview pass (zero mutations, no designations placed, no logs appended).
        /// Returns line list "(x,y,z) defName/label xYield" and summary string.
        /// </summary>
        public AutomationPreviewResult PreviewPass(PipelineRule rule, Map map)
        {
            var preview = new AutomationPreviewResult();
            if (rule == null || map == null)
            {
                preview.summary = "No data for preview";
                return preview;
            }

            string actionName = rule.action?.designationDefName ?? string.Empty;
            string selectorType = rule.source?.selectorType ?? string.Empty;

            if (!SelectorOps.IsAllowedAction(actionName))
            {
                preview.summary = "Invalid action: " + actionName;
                return preview;
            }

            if (!SelectorRegistry.TryGet(selectorType, out SelectorFunc selectorFunc))
            {
                preview.summary = "Unknown selector: " + selectorType;
                return preview;
            }

            var context = BuildSelectorContext(rule, map);

            SelectorResult selection = selectorFunc(rule, context);
            if (selection == null)
            {
                preview.summary = "Selector returned no data";
                return preview;
            }

            bool noThreshold = rule.trigger?.mode == PipelineTriggerMode.Always;
            int targetCount = noThreshold ? 0 : (rule.trigger?.count ?? 0);
            bool countAllOnMap = rule.trigger?.countAllOnMap ?? true;

            int stockBase = 0;
            if (selection.StockOverride >= 0)
            {
                stockBase = selection.StockOverride;
            }
            else
            {
                // Virtual aggregate key first: "Food" is NOT a ThingDef in RimWorld 1.6
                // (AutomationKeys fact-check), so it must never go through DefDatabase<ThingDef>.
                if (GoalOps.IsFoodResource(rule.trigger?.thingDefName))
                {
                    stockBase = CountMapFood(map, countAllOnMap);
                }
                else
                {
                    ThingDef targetDef = ResolveTargetDef(rule.trigger?.thingDefName, FallbackDefForSelector(selectorType));
                    if (targetDef != null)
                    {
                        List<Thing> things = map.listerThings.ThingsMatching(ThingRequest.ForDef(targetDef));
                        for (int i = 0; i < things.Count; i++)
                        {
                            Thing t = things[i];
                            if (t.Spawned && !t.IsBurning() && (countAllOnMap || t.IsInAnyStorage()))
                            {
                                stockBase += t.stackCount;
                            }
                        }
                    }
                }
            }

            int stockTotal = AutomationOps.StockWithDesignated(stockBase, new[] { selection.DesignatedYield });

            if (string.Equals(actionName, "Monitor", StringComparison.OrdinalIgnoreCase))
            {
                preview.summary = "Monitoring: growing " + stockBase + (targetCount > 0 ? (" / target " + targetCount) : "") + (selection.CustomLog ?? string.Empty);
                return preview;
            }

            if (targetCount > 0 && stockTotal >= targetCount)
            {
                preview.summary = "Goal reached: stock " + stockTotal + " ≥ " + targetCount + " · no designations needed";
                return preview;
            }

            List<SelectorTarget> targets = selection.Targets ?? new List<SelectorTarget>();
            var candidates = new List<AutomationCandidate>(targets.Count);
            for (int i = 0; i < targets.Count; i++)
            {
                candidates.Add(new AutomationCandidate
                {
                    index = i,
                    yieldNow = targets[i].YieldNow,
                    distance = targets[i].Distance,
                    danger = targets[i].DangerWeight
                });
            }

            int cap = RimAssistant_Mod.Settings?.AutomationLimitPerPassCap ?? 50;
            int limit = AutomationOps.ClampLimitPerPass(rule.limitPerPass, cap);

            // Run pure plan with dryRun=false to obtain assign candidates without executing them
            AutomationPassPlan plan = AutomationOps.PlanPass(
                stockTotal,
                candidates,
                targetCount,
                limit,
                false,
                rule.name,
                rule.sortMode ?? "score");

            foreach (AutomationCandidate cand in plan.assign)
            {
                SelectorTarget target = targets[cand.index];
                IntVec3 pos = target.Thing != null ? target.Thing.Position : target.Cell;
                string defLabel = target.Thing?.def?.label ?? "Object";
                preview.lines.Add("(" + pos.x + "," + pos.y + "," + pos.z + ") " + defLabel + " ×" + cand.yieldNow);
            }

            preview.summary = "Result: will designate " + plan.assign.Count + " · stock " + plan.stockStart + "→" + plan.stockProjected +
                              (targetCount > 0 ? (" (target " + targetCount + ")") : string.Empty) + (selection.CustomLog ?? string.Empty);
            return preview;
        }

        private static string FallbackDefForSelector(string selectorType)
        {
            if (selectorType == "plantsMature") return DefaultWoodDef;
            if (selectorType == "plantsHarvestable") return DefaultFoodDef;
            if (selectorType == "animalsWild") return DefaultFoodDef;
            return null;
        }

        private static SelectorContext BuildSelectorContext(PipelineRule rule, Map map)
        {
            HashSet<IntVec3> areaSet = null;
            bool areaFound = false;
            if (rule?.source?.areaRef == AutomationAreaRef.Area && map?.areaManager != null && !string.IsNullOrWhiteSpace(rule.source.areaLabel))
            {
                Area area = map.areaManager.GetLabeled(rule.source.areaLabel);
                if (area != null)
                {
                    areaFound = true;
                    areaSet = new HashSet<IntVec3>(area.ActiveCells);
                }
            }

            List<CellRect> ancientRects = null;
            if (string.Equals(rule?.source?.selectorType, "deconstructRuins", StringComparison.OrdinalIgnoreCase) && map?.listerThings != null)
            {
                ancientRects = new List<CellRect>();
                var triggers = map.listerThings.GetThingsOfType<RectTrigger>();
                if (triggers != null)
                {
                    foreach (RectTrigger rt in triggers)
                    {
                        if (rt != null && rt.signalTag != null && rt.signalTag.StartsWith("ancientTempleApproached", StringComparison.Ordinal))
                        {
                            ancientRects.Add(rt.Rect);
                        }
                    }
                }
            }

            return new SelectorContext
            {
                Map = map,
                Colonists = ReachableColonists(map),
                Origin = OriginPoint(map),
                HomeSet = BuildHomeSet(rule, map),
                AreaSet = areaSet,
                AreaFound = areaFound,
                BaseCenter = BaseCenterPoint(map),
                BaseRadiusCells = rule?.source?.radiusCells ?? 30,
                AncientDangerRects = ancientRects
            };
        }

        private static List<Thing> ThingsForDesignation(Map map, DesignationDef desDef)
        {
            if (desDef == DesignationDefOf.Hunt)
            {
                return map.listerThings.ThingsInGroup(ThingRequestGroup.Pawn);
            }
            if (desDef == DesignationDefOf.Haul)
            {
                return map.listerThings.ThingsInGroup(ThingRequestGroup.Chunk);
            }
            if (desDef == DesignationDefOf.Deconstruct)
            {
                return map.listerThings.ThingsInGroup(ThingRequestGroup.BuildingArtificial);
            }
            return map.listerThings.ThingsInGroup(ThingRequestGroup.Plant);
        }

        private static int TrimExcessOwnDesignations(PipelineRule rule, Map map, int stockTotal, int targetCount, IntVec3 origin)
        {
            if (rule == null || rule.dryRun || map == null || targetCount <= 0)
            {
                return 0;
            }

            DesignationDef desDef = DesignationDefFor(rule);
            if (desDef == null)
            {
                return 0;
            }

            int removed = 0;

            if (desDef == DesignationDefOf.Mine && rule.ownCells != null && rule.ownCells.Count > 0)
            {
                var candidates = new List<AutomationCandidate>();
                var records = new List<OwnCellRecord>();
                float mineYieldFactor = Find.Storyteller?.difficulty?.mineYieldFactor ?? 1f;

                for (int i = 0; i < rule.ownCells.Count; i++)
                {
                    OwnCellRecord rec = rule.ownCells[i];
                    if (rec.mapTile != map.Tile) continue;
                    IntVec3 c = new IntVec3(rec.x, 0, rec.z);
                    if (map.designationManager.DesignationAt(c, DesignationDefOf.Mine) == null) continue;
                    Building edifice = c.GetEdifice(map);
                    int y = edifice?.def?.building != null ? Math.Max(1, (int)(edifice.def.building.mineableYield * mineYieldFactor)) : 1;
                    candidates.Add(new AutomationCandidate
                    {
                        index = records.Count,
                        yieldNow = y,
                        distance = AutomationOps.DistanceEuclidTimes2(c.x - origin.x, c.z - origin.z)
                    });
                    records.Add(rec);
                }

                var toRemove = AutomationOps.PlanReduceDesignations(stockTotal, candidates, targetCount, rule.dryRun);
                var removeSet = new HashSet<OwnCellRecord>();
                for (int i = 0; i < toRemove.Count; i++)
                {
                    OwnCellRecord rec = records[toRemove[i].index];
                    IntVec3 c = new IntVec3(rec.x, 0, rec.z);
                    Designation des = map.designationManager.DesignationAt(c, DesignationDefOf.Mine);
                    if (des != null)
                    {
                        DeleteDesignation(des);
                        removed++;
                    }
                    removeSet.Add(rec);
                }
                if (removeSet.Count > 0)
                {
                    rule.ownCells.RemoveAll(r => removeSet.Contains(r));
                }
                return removed;
            }

            if (rule.ownThings != null && rule.ownThings.Count > 0)
            {
                List<Thing> group = ThingsForDesignation(map, desDef);
                var byId = new Dictionary<int, Thing>();
                for (int i = 0; i < group.Count; i++)
                {
                    Thing t = group[i];
                    if (t != null && t.Spawned)
                    {
                        byId[t.thingIDNumber] = t;
                    }
                }

                var candidates = new List<AutomationCandidate>();
                var records = new List<OwnThingRecord>();
                for (int i = 0; i < rule.ownThings.Count; i++)
                {
                    OwnThingRecord rec = rule.ownThings[i];
                    if (rec.mapTile != map.Tile) continue;
                    if (!byId.TryGetValue(rec.thingId, out Thing thing)) continue;
                    if (map.designationManager.DesignationOn(thing, desDef) == null) continue;

                    int y = 1;
                    if (thing is Plant plant) y = Math.Max(1, plant.YieldNow());
                    else if (thing is Pawn pawn) y = CmrGatheringOps.EstimateAnimalYield(pawn.GetStatValue(StatDefOf.MeatAmount), pawn.GetStatValue(StatDefOf.LeatherAmount), rule.source?.huntingResource);

                    candidates.Add(new AutomationCandidate
                    {
                        index = records.Count,
                        yieldNow = y,
                        distance = AutomationOps.DistanceEuclidTimes2(thing.Position.x - origin.x, thing.Position.z - origin.z)
                    });
                    records.Add(rec);
                }

                var toRemove = AutomationOps.PlanReduceDesignations(stockTotal, candidates, targetCount, rule.dryRun);
                var removeIds = new HashSet<int>();
                for (int i = 0; i < toRemove.Count; i++)
                {
                    OwnThingRecord rec = records[toRemove[i].index];
                    if (byId.TryGetValue(rec.thingId, out Thing thing))
                    {
                        Designation des = map.designationManager.DesignationOn(thing, desDef);
                        if (des != null)
                        {
                            DeleteDesignation(des);
                            removed++;
                        }
                    }
                    removeIds.Add(rec.thingId);
                }
                if (removeIds.Count > 0)
                {
                    rule.ownThings.RemoveAll(r => r.mapTile == map.Tile && removeIds.Contains(r.thingId));
                }
            }

            return removed;
        }

        private static void UpdateDeepDrills(PipelineRule rule, Map map, bool enableDrills)
        {
            if (rule == null || rule.dryRun || map?.listerBuildings?.allBuildingsColonist == null)
            {
                return;
            }

            ThingDef triggerDef = ResolveTargetDef(rule.trigger?.thingDefName, null);
            List<Building> buildings = map.listerBuildings.allBuildingsColonist;
            for (int i = 0; i < buildings.Count; i++)
            {
                Building b = buildings[i];
                if (b == null || b.Destroyed || !b.Spawned) continue;
                CompDeepDrill drill = b.TryGetComp<CompDeepDrill>();
                if (drill == null) continue;

                if (b.IsForbidden(Faction.OfPlayer)) continue;
                ThingDef deepRes = map.deepResourceGrid?.ThingDefAt(b.Position);
                if (triggerDef != null && deepRes != triggerDef) continue;

                CompFlickable flick = b.TryGetComp<CompFlickable>();
                if (flick != null && flick.SwitchIsOn != enableDrills)
                {
                    flick.SwitchIsOn = enableDrills;
                }
            }
        }

        // ------------------------------------------------------------- own-designation cleanup

        /// <summary>
        /// Validates/removes ONLY the rule's own thing designations. A record whose
        /// designation vanished (removed by the player or consumed by a worker) is silently
        /// dropped; when <paramref name="overfulfilled"/> is true, live own designations are
        /// also deleted. Validation is done against the live plant list (1.6 has no
        /// thing-ID registry on Find), so no foreign designation is ever enumerated.
        /// </summary>
        private static void CleanOwnThingDesignations(PipelineRule rule, Map map, List<Thing> things,
            DesignationDef desDef, bool overfulfilled)
        {
            if (rule.ownThings == null || rule.ownThings.Count == 0)
            {
                return;
            }

            HashSet<int> ownIds = new HashSet<int>();
            foreach (OwnThingRecord rec in rule.ownThings)
            {
                if (rec.mapTile == map.Tile)
                {
                    ownIds.Add(rec.thingId);
                }
            }

            if (ownIds.Count == 0)
            {
                return;
            }

            Dictionary<int, Thing> liveById = new Dictionary<int, Thing>();
            for (int i = 0; i < things.Count; i++)
            {
                Thing thing = things[i];
                if (thing != null && thing.Spawned && ownIds.Contains(thing.thingIDNumber))
                {
                    liveById[thing.thingIDNumber] = thing;
                }
            }

            List<OwnThingRecord> kept = new List<OwnThingRecord>(rule.ownThings.Count);
            foreach (OwnThingRecord rec in rule.ownThings)
            {
                if (rec.mapTile != map.Tile)
                {
                    kept.Add(rec);
                    continue;
                }

                Thing thing;
                if (!liveById.TryGetValue(rec.thingId, out thing))
                {
                    continue; // gone (cut/despawned/hunted) — forget
                }

                Designation des = map.designationManager.DesignationOn(thing, desDef);
                if (des == null)
                {
                    continue; // player removed it — just forget the record
                }

                if (overfulfilled)
                {
                    des.Delete();
                }
                else
                {
                    kept.Add(rec);
                }
            }

            rule.ownThings = kept;
        }

        // ---------------------------------------------------------------- helpers

        private static List<Pawn> ReachableColonists(Map map)
        {
            List<Pawn> list = map.mapPawns.FreeColonistsSpawned;
            return list ?? new List<Pawn>();
        }

        private static void DeleteDesignation(Designation des)
        {
            des.Delete();
        }

        private static void CleanOwnCellDesignations(PipelineRule rule, Map map, DesignationDef desDef, bool overfulfilled)
        {
            if (rule.ownCells == null || rule.ownCells.Count == 0)
            {
                return;
            }

            List<OwnCellRecord> kept = new List<OwnCellRecord>(rule.ownCells.Count);
            foreach (OwnCellRecord rec in rule.ownCells)
            {
                if (rec.mapTile != map.Tile)
                {
                    kept.Add(rec);
                    continue;
                }

                IntVec3 c = new IntVec3(rec.x, 0, rec.z);
                Designation des = map.designationManager.DesignationAt(c, desDef);
                if (des == null)
                {
                    continue;
                }

                if (overfulfilled)
                {
                    DeleteDesignation(des);
                }
                else
                {
                    kept.Add(rec);
                }
            }

            rule.ownCells = kept;
        }

        private static void CleanRuleDesignations(PipelineRule rule, Map map, bool overfulfilled)
        {
            if (rule == null || rule.dryRun)
            {
                return;
            }

            if (rule.ownThings != null && rule.ownThings.Count > 0)
            {
                DesignationDef desDef = DesignationDefFor(rule);
                if (desDef != null)
                {
                    List<Thing> things = ThingsForDesignation(map, desDef);
                    CleanOwnThingDesignations(rule, map, things, desDef, overfulfilled);
                }
            }

            if (rule.ownCells != null && rule.ownCells.Count > 0)
            {
                CleanOwnCellDesignations(rule, map, DesignationDefOf.Mine, overfulfilled);
            }
        }

        /// <summary>CM ManagerJob.cs:132–138 — not fogged AND at least one free colonist can reach.</summary>
        private static bool IsReachableThing(Map map, List<Pawn> colonists, Thing target)
        {
            if (map.fogGrid.IsFogged(target.Position))
            {
                return false;
            }

            TraverseParms parms = TraverseParms.For(TraverseMode.PassDoors, Danger.Some);
            for (int i = 0; i < colonists.Count; i++)
            {
                if (map.reachability.CanReach(colonists[i].Position, target, PathEndMode.Touch, parms))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsReachableCell(Map map, List<Pawn> colonists, IntVec3 c)
        {
            if (map.fogGrid.IsFogged(c))
            {
                return false;
            }

            TraverseParms parms = TraverseParms.For(TraverseMode.PassDoors, Danger.Some);
            for (int i = 0; i < colonists.Count; i++)
            {
                if (map.reachability.CanReach(colonists[i].Position, c, PathEndMode.OnCell, parms))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>Distance origin: Home area center when set, otherwise map center.</summary>
        private static IntVec3 OriginPoint(Map map)
        {
            List<IntVec3> homeCells = HomeCellsSnapshot(map);
            if (homeCells != null && homeCells.Count > 0)
            {
                long sx = 0, sz = 0;
                for (int i = 0; i < homeCells.Count; i++)
                {
                    sx += homeCells[i].x;
                    sz += homeCells[i].z;
                }

                return new IntVec3((int)(sx / homeCells.Count), 0, (int)(sz / homeCells.Count));
            }

            return map.Center;
        }

        private static List<IntVec3> HomeCellsSnapshot(Map map)
        {
            IEnumerable<IntVec3> active = map.areaManager?.Home?.ActiveCells;
            if (active == null)
            {
                return null;
            }

            return new List<IntVec3>(active);
        }

        private static IntVec3 BaseCenterPoint(Map map)
        {
            if (map == null)
            {
                return IntVec3.Zero;
            }

            IEnumerable<IntVec3> active = map.areaManager?.Home?.ActiveCells;
            if (active != null)
            {
                int minX = int.MaxValue, maxX = int.MinValue;
                int minZ = int.MaxValue, maxZ = int.MinValue;
                bool any = false;
                foreach (IntVec3 c in active)
                {
                    any = true;
                    if (c.x < minX) minX = c.x;
                    if (c.x > maxX) maxX = c.x;
                    if (c.z < minZ) minZ = c.z;
                    if (c.z > maxZ) maxZ = c.z;
                }

                if (any)
                {
                    (int cx, int cz) = SelectorOps.BaseCenterFromBounds(minX, minZ, maxX, maxZ);
                    return new IntVec3(cx, 0, cz);
                }
            }

            return map.Center;
        }

        private static HashSet<IntVec3> BuildHomeSet(PipelineRule rule, Map map)
        {
            if (rule.source?.areaRef == AutomationAreaRef.Home)
            {
                IEnumerable<IntVec3> cells = map.areaManager?.Home?.ActiveCells;
                if (cells != null)
                {
                    return new HashSet<IntVec3>(cells);
                }
            }

            return null;
        }

        private static bool AreaAllows(PipelineRule rule, Map map, IntVec3 c, HashSet<IntVec3> homeSet)
        {
            AutomationAreaRef areaRef = rule.source?.areaRef ?? AutomationAreaRef.None;
            int zoneId = rule.source?.zoneId ?? -1;
            switch (areaRef)
            {
                case AutomationAreaRef.Home:
                    return homeSet != null && homeSet.Contains(c);
                case AutomationAreaRef.Zone:
                    Zone zone = map.zoneManager?.ZoneAt(c);
                    return zone != null && zone.ID == zoneId;
                default:
                    return true;
            }
        }

        public static bool ZoneTouchesHomeSet(Map map, Zone zone, HashSet<IntVec3> homeSet)
        {
            if (homeSet == null)
            {
                return true;
            }

            foreach (IntVec3 c in zone.Cells)
            {
                if (homeSet.Contains(c))
                {
                    return true;
                }
            }

            return false;
        }

        public static bool IsWildPlant(Map map, Plant plant)
        {
            return !(map.zoneManager?.ZoneAt(plant.Position) is Zone_Growing);
        }

        private static int CountMapFood(Map map, bool countAllOnMap)
        {
            if (map?.listerThings?.AllThings == null)
            {
                return 0;
            }

            List<Thing> all = map.listerThings.AllThings;
            List<GoalOps.GoalThingSample> samples = new List<GoalOps.GoalThingSample>(all.Count);

            for (int i = 0; i < all.Count; i++)
            {
                Thing t = all[i];
                if (t == null)
                {
                    continue;
                }

                if (!countAllOnMap && !t.IsInAnyStorage())
                {
                    continue;
                }

                ThingDef def = t.def;
                // Fact-check 1.6: ThingDef in RimWorld 1.6 uses IsNutritionGivingIngestible for food definitions.
                // FoodUtility.IsRotten does not exist in Assembly-CSharp 1.6; RottableUtility.GetRotStage(t) != RotStage.Fresh is the standard RimWorld 1.6 API.
                // Growing plants are not food before harvest (Plant is filtered out in GoalOps.CountFood)
                bool isFood = def != null && def.IsNutritionGivingIngestible;
                bool rotten = t.GetRotStage() != RotStage.Fresh;

                samples.Add(new GoalOps.GoalThingSample
                {
                    DefName = def?.defName,
                    IsFood = isFood,
                    Rotten = rotten,
                    Count = t.stackCount,
                    Spawned = t.Spawned,
                    Burning = t.Spawned && t.IsBurning(),
                    Plant = t is Plant
                });
            }

            return GoalOps.CountFood(samples);
        }

        private static int CountMapFood(Map map)
        {
            return CountMapFood(map, true);
        }

        public int GetWoodStock(Map map)
        {
            if (map == null) return 0;
            RefreshStockCacheIfNeeded(map);
            return _cachedWoodStock;
        }

        public int GetFoodStock(Map map)
        {
            if (map == null) return 0;
            RefreshStockCacheIfNeeded(map);
            return _cachedFoodStock;
        }

        public int GetWildCorpseCount(Map map)
        {
            if (map == null) return 0;
            RefreshStockCacheIfNeeded(map);
            return _cachedWildCorpseCount;
        }

        public void RefreshStockCacheIfNeeded(Map map)
        {
            if (map == null)
            {
                return;
            }

            int nowTick = Clock;
            if (_stockCacheTile == map.Tile && !AutomationOps.ShouldRefreshStockCache(nowTick, _stockCacheTick, AutomationOps.StockCacheIntervalTicks))
            {
                return;
            }

            _stockCacheTile = map.Tile;
            _stockCacheTick = nowTick;
            _cachedWoodStock = CountMapWood(map);
            _cachedFoodStock = CountMapFood(map);
            _cachedWildCorpseCount = CountWildCorpses(map);
            _cachedDefStock.Clear();
            LogDebug("Stock cache refreshed: tile=" + _stockCacheTile + ", tick=" + nowTick + " (wood=" + _cachedWoodStock + ", food=" + _cachedFoodStock + ", corpses=" + _cachedWildCorpseCount + ")");
        }

        public int GetRuleDisplayStock(PipelineRule rule, Map map)
        {
            if (rule == null || map == null) return 0;
            RefreshStockCacheIfNeeded(map);

            string triggerDef = rule.trigger?.thingDefName;
            bool countAll = rule.trigger?.countAllOnMap ?? true;
            if (GoalOps.IsFoodResource(triggerDef))
            {
                return countAll ? _cachedFoodStock : CountMapFood(map, false);
            }

            ThingDef resolved = ResolveTargetDef(triggerDef, FallbackDefForSelector(rule.source?.selectorType));
            if (resolved == null)
            {
                return 0;
            }

            string cacheKey = resolved.defName + (countAll ? ":all" : ":stored");
            if (_cachedDefStock.TryGetValue(cacheKey, out int cached))
            {
                return cached;
            }

            int sum = 0;
            List<Thing> things = map.listerThings?.ThingsMatching(ThingRequest.ForDef(resolved));
            if (things != null)
            {
                for (int i = 0; i < things.Count; i++)
                {
                    Thing t = things[i];
                    if (t != null && t.Spawned && !t.IsBurning() && (countAll || t.IsInAnyStorage()))
                    {
                        sum += t.stackCount;
                    }
                }
            }

            _cachedDefStock[cacheKey] = sum;
            return sum;
        }

        private static int CountMapWood(Map map)
        {
            if (map == null) return 0;
            ThingDef woodDef = ResolveTargetDef("WoodLog", "WoodLog");
            if (woodDef == null) return 0;
            int count = 0;
            // Standing trees are Plant with separate defs (e.g. Plant_TreeOak); only chopped WoodLog matches ForDef(WoodLog)
            List<Thing> things = map.listerThings?.ThingsMatching(ThingRequest.ForDef(woodDef));
            if (things != null)
            {
                for (int i = 0; i < things.Count; i++)
                {
                    Thing t = things[i];
                    if (t != null && t.Spawned && !t.IsBurning())
                    {
                        count += t.stackCount;
                    }
                }
            }
            return count;
        }

        private static int CountWildCorpses(Map map)
        {
            if (map?.listerThings == null)
            {
                return 0;
            }

            List<Thing> corpses = map.listerThings.ThingsInGroup(ThingRequestGroup.Corpse);
            if (corpses == null)
            {
                return 0;
            }

            int count = 0;
            Faction playerFaction = Faction.OfPlayer;

            for (int i = 0; i < corpses.Count; i++)
            {
                Thing t = corpses[i];
                if (t is Corpse corpse)
                {
                    Pawn innerPawn = corpse.InnerPawn;
                    if (innerPawn == null)
                    {
                        continue;
                    }

                    bool isCorpseDef = corpse.def != null && corpse.def.IsCorpse;
                    bool isAnimal = innerPawn.RaceProps != null && innerPawn.RaceProps.Animal;
                    bool wild = innerPawn.Faction == null;
                    bool forbidden = playerFaction != null && corpse.IsForbidden(playerFaction);
                    bool dead = innerPawn.Dead;

                    if (corpse.Spawned && SelectorOps.IsWildAnimalCorpse(isCorpseDef, isAnimal, wild, forbidden, dead))
                    {
                        count++;
                    }
                }
            }

            return count;
        }

        public ColonyGoal FindGoal(string resource)
        {
            if (string.IsNullOrWhiteSpace(resource) || goals == null) return null;
            return goals.Find(g => g != null && string.Equals(g.resource?.Trim(), resource.Trim(), StringComparison.OrdinalIgnoreCase));
        }

        public ColonyGoal GetOrCreateGoal(string resource, int defaultTarget)
        {
            ColonyGoal g = FindGoal(resource);
            if (g == null)
            {
                g = new ColonyGoal
                {
                    id = NextGoalId(),
                    resource = resource,
                    target = defaultTarget,
                    enabled = true,
                    huntingEnabled = (resource == "Food" || string.Equals(resource?.Trim(), "Food", StringComparison.OrdinalIgnoreCase))
                };
                goals = goals ?? new List<ColonyGoal>();
                goals.Add(g);
                SyncGoalRules(g);
            }
            return g;
        }

        public void EnsureGoalDefaults(List<ColonyGoal> targetGoals = null)
        {
            if (goals == null)
            {
                goals = new List<ColonyGoal>();
            }

            List<ColonyGoal> list = targetGoals ?? goals;
            GoalOps.EnsureGoalDefaults(list, NextGoalId);
            if (goals.Count == 0 && list.Count > 0)
            {
                goals = list;
            }
        }

        public int GoalDesignationCount(ColonyGoal goal)
        {
            if (goal == null || rules == null) return 0;
            int count = 0;
            for (int i = 0; i < rules.Count; i++)
            {
                PipelineRule r = rules[i];
                if (r != null && r.goalId == goal.id)
                {
                    count += (r.ownThings?.Count ?? 0) + (r.ownCells?.Count ?? 0);
                }
            }
            return count;
        }

        public static ThingDef ResolveTargetDef(string defName, string fallbackDefName)
        {
            if (!string.IsNullOrWhiteSpace(defName))
            {
                ThingDef def = DefDatabase<ThingDef>.GetNamedSilentFail(defName.Trim());
                if (def != null)
                {
                    return def;
                }
            }

            if (!string.IsNullOrEmpty(fallbackDefName))
            {
                return DefDatabase<ThingDef>.GetNamedSilentFail(fallbackDefName);
            }

            return null;
        }

        /// <summary>HH:mm in game time (60 000 ticks/day, 24×2 500-tick hours).</summary>
        public static string Stamp(int ticksGame)
        {
            int tickOfDay = ((ticksGame % TicksPerDay) + TicksPerDay) % TicksPerDay;
            int hour = tickOfDay / TicksPerHour;
            int minute = (tickOfDay % TicksPerHour) * 60 / TicksPerHour;
            return hour.ToString("D2") + ":" + minute.ToString("D2");
        }

        private static void LogDebug(string line)
        {
            if (RimAssistant_Mod.Settings?.EnableDevTools == true)
            {
                Log.Message("[RimAssistant][automations] " + line);
            }
        }

        // ---------------------------------------------------------------- player/HTTP API (main thread only)

        public int NextRuleId()
        {
            int max = 0;
            foreach (PipelineRule r in rules)
            {
                if (r != null && r.id > max)
                {
                    max = r.id;
                }
            }

            return max + 1;
        }

        public int NextGoalId()
        {
            int max = 0;
            foreach (ColonyGoal g in goals)
            {
                if (g != null && g.id > max)
                {
                    max = g.id;
                }
            }

            return max + 1;
        }

        public void SyncGoalRules(ColonyGoal goal)
        {
            SyncGoalRules(goal, Find.CurrentMap?.Tile ?? -1);
        }

        public void SyncGoalRules(ColonyGoal goal, int mapTile)
        {
            if (goal == null)
            {
                return;
            }

            List<GoalOps.GoalRuleTemplate> templates = GoalOps.PlanGoalRuleTemplates(goal);
            rules = rules ?? new List<PipelineRule>();

            // Existing rules belonging to this goal
            List<PipelineRule> existing = rules.FindAll(r => r != null && r.goalId == goal.id);

            // Match and update or delete
            for (int i = 0; i < existing.Count; i++)
            {
                PipelineRule r = existing[i];
                GoalOps.GoalRuleTemplate match = templates.Find(t => GoalOps.RuleMatchesTemplate(r, t));

                if (match == null)
                {
                    // Goal rule no longer in templates (e.g. legacy farmsHarvest rule from older saves,
                    // hunting toggled off, or goal disabled) -> clean own designations and delete rule.
                    DeleteRule(r.id);
                }
                else
                {
                    r.enabled = goal.enabled;
                    r.priority = match.priority;
                    r.limitPerPass = match.limitPerPass;
                    r.intervalTicks = match.intervalTicks;
                    r.sortMode = match.sortMode;
                    r.name = match.name;
                    if (r.mapTile < 0)
                    {
                        int resolvedTile = GoalOps.ResolveGoalRuleMapTile(mapTile, Find.CurrentMap?.Tile ?? -1);
                        if (resolvedTile >= 0)
                        {
                            r.mapTile = resolvedTile;
                        }
                    }
                    if (r.trigger == null) r.trigger = new TriggerDef();
                    r.trigger.mode = PipelineTriggerMode.Stock;
                    r.trigger.thingDefName = match.triggerDefName;
                    r.trigger.count = match.triggerCount;

                    if (r.source == null) r.source = new SourceDef();
                    r.source.selectorType = match.selectorType;
                    r.source.areaRef = (AutomationAreaRef)match.areaRef;
                    r.source.radiusCells = match.radiusCells;
                    r.source.wildOnly = match.wildOnly;
                    r.source.skipAggressive = match.skipAggressive;

                    if (r.action == null) r.action = new ActionDef();
                    r.action.designationDefName = match.action;
                    r.action.cleanup = CleanupPolicy.OwnOnly;
                }
            }

            // Create missing template rules
            for (int i = 0; i < templates.Count; i++)
            {
                GoalOps.GoalRuleTemplate t = templates[i];
                bool exists = rules.Exists(r => r != null && r.goalId == goal.id && GoalOps.RuleMatchesTemplate(r, t));

                if (!exists)
                {
                    var newRule = new PipelineRule
                    {
                        id = NextRuleId(),
                        goalId = goal.id,
                        name = t.name,
                        enabled = goal.enabled,
                        dryRun = false,
                        priority = t.priority,
                        intervalTicks = t.intervalTicks,
                        limitPerPass = t.limitPerPass,
                        sortMode = t.sortMode,
                        mapTile = GoalOps.ResolveGoalRuleMapTile(mapTile, Find.CurrentMap?.Tile ?? -1),
                        trigger = new TriggerDef
                        {
                            mode = PipelineTriggerMode.Stock,
                            thingDefName = t.triggerDefName,
                            count = t.triggerCount
                        },
                        source = new SourceDef
                        {
                            selectorType = t.selectorType,
                            areaRef = (AutomationAreaRef)t.areaRef,
                            radiusCells = t.radiusCells,
                            wildOnly = t.wildOnly,
                            skipAggressive = t.skipAggressive
                        },
                        action = new ActionDef
                        {
                            designationDefName = t.action,
                            cleanup = CleanupPolicy.OwnOnly
                        }
                    };
                    rules.Add(newRule);
                }
            }

            SortRulesByPriority();
        }

        public void SortRulesByPriority()
        {
            if (rules == null || rules.Count <= 1)
            {
                return;
            }

            rules.Sort((a, b) =>
            {
                if (a == null && b == null) return 0;
                if (a == null) return 1;
                if (b == null) return -1;

                int pA = a.priority > 0 ? a.priority : int.MaxValue;
                int pB = b.priority > 0 ? b.priority : int.MaxValue;
                int cmp = pA.CompareTo(pB);
                if (cmp != 0) return cmp;

                return a.id.CompareTo(b.id);
            });
        }

        public void StripLegacyGoalRules()
        {
            if (rules != null)
            {
                List<PipelineRule> legacy = rules.FindAll(r => r != null && r.goalId >= 0);
                for (int i = 0; i < legacy.Count; i++)
                {
                    DeleteRule(legacy[i].id);
                }
            }

            if (goals != null && goals.Count > 0)
            {
                goals.Clear();
            }
        }

        public void EnsureGoalRulesMaterialized()
        {
            if (goals == null || goals.Count == 0)
            {
                return;
            }

            int currentTile = Find.CurrentMap?.Tile ?? -1;
            for (int i = 0; i < goals.Count; i++)
            {
                ColonyGoal goal = goals[i];
                if (goal != null)
                {
                    // SyncGoalRules updates existing templates, creates missing ones, and removes
                    // deprecated rules (such as legacy farmsHarvest rules from older saves) via DeleteRule.
                    SyncGoalRules(goal, currentTile);
                }
            }
        }

        public void DeleteGoal(int goalId)
        {
            if (rules != null)
            {
                List<PipelineRule> toDelete = rules.FindAll(r => r != null && r.goalId == goalId);
                for (int i = 0; i < toDelete.Count; i++)
                {
                    DeleteRule(toDelete[i].id);
                }
            }

            ColonyGoal g = goals?.Find(x => x != null && x.id == goalId);
            if (g != null)
            {
                goals.Remove(g);
                AutomationOps.AppendLogLine(decisionLog, Stamp(Clock) + " · goal removed");
            }
        }

        public void SetGoalTarget(int goalId, int target)
        {
            ColonyGoal g = goals?.Find(x => x != null && x.id == goalId);
            if (g != null)
            {
                g.target = Math.Max(0, target);
                SyncGoalRules(g);
            }
        }

        public void SetGoalEnabled(int goalId, bool enabled)
        {
            ColonyGoal g = goals?.Find(x => x != null && x.id == goalId);
            if (g != null)
            {
                g.enabled = enabled;
                SyncGoalRules(g);
            }
        }

        public void SetGoalHunting(int goalId, bool hunting)
        {
            ColonyGoal g = goals?.Find(x => x != null && x.id == goalId);
            if (g != null)
            {
                g.huntingEnabled = hunting;
                SyncGoalRules(g);
            }
        }

        public void SetGoalForaging(int goalId, bool foraging)
        {
            ColonyGoal g = goals?.Find(x => x != null && x.id == goalId);
            if (g != null)
            {
                g.foragingEnabled = foraging;
                SyncGoalRules(g);
            }
        }

        /// <summary>Agent entry point: stores a DRAFT only. Activation is a player action.</summary>
        public void AddPending(PendingRuleProposal proposal)
        {
            if (proposal == null)
            {
                return;
            }

            proposal.createdTick = Clock;
            pending = proposal;
        }

        public PipelineRule ApprovePending()
        {
            if (pending == null)
            {
                return null;
            }

            var rule = new PipelineRule
            {
                id = NextRuleId(),
                name = pending.name ?? "New Rule",
                enabled = true,
                dryRun = false,
                trigger = new TriggerDef
                {
                    mode = pending.trigger?.mode ?? PipelineTriggerMode.Stock,
                    thingDefName = pending.trigger?.thingDefName,
                    count = pending.trigger?.count ?? 100
                },
                source = new SourceDef
                {
                    selectorType = pending.source?.selectorType ?? "plantsMature",
                    areaRef = pending.source?.areaRef ?? AutomationAreaRef.None,
                    zoneId = pending.source?.zoneId ?? -1,
                    areaLabel = pending.source?.areaLabel,
                    invertArea = pending.source?.invertArea ?? false,
                    defNames = pending.source?.defNames != null ? new List<string>(pending.source.defNames) : new List<string>(),
                    wildOnly = pending.source?.wildOnly ?? false
                },
                action = new ActionDef
                {
                    designationDefName = pending.action?.designationDefName ?? "CutPlant",
                    cleanup = pending.action?.cleanup ?? CleanupPolicy.OwnOnly
                },
                mapTile = GoalOps.ResolveGoalRuleMapTile(pending.mapTile, Find.CurrentMap?.Tile ?? -1),
                intervalTicks = RimAssistant_Mod.Settings?.AutomationDefaultIntervalTicks ?? 2500,
                limitPerPass = pending.limitPerPass,
                sortMode = pending.sortMode ?? "score"
            };
            NormalizeRule(rule);
            rule.limitPerPass = AutomationOps.ClampLimitPerPass(rule.limitPerPass,
                RimAssistant_Mod.Settings?.AutomationLimitPerPassCap ?? 50);

            rules.Add(rule);
            pending = null;
            AutomationOps.AppendLogLine(decisionLog, Stamp(Clock) + " · " + (rule.name ?? ("Rule #" + rule.id)) + " · draft accepted");
            return rule;
        }

        public void RejectPending()
        {
            string draftName = pending?.name ?? "Draft";
            pending = null;
            AutomationOps.AppendLogLine(decisionLog, Stamp(Clock) + " · " + draftName + " · draft removed");
        }

        /// <summary>Agent entry point: stores a DRAFT goal only. Activation is a player action.</summary>
        public void AddPendingGoal(PendingGoalProposal proposal)
        {
            if (proposal == null)
            {
                return;
            }

            proposal.createdTick = Clock;
            pendingGoal = proposal;
            AutomationOps.AppendLogLine(decisionLog, Stamp(Clock) + " · Goal " + proposal.resource + " ≥ " + proposal.target + " · proposed by agent");
        }

        public ColonyGoal ApprovePendingGoal()
        {
            if (pendingGoal == null)
            {
                return null;
            }

            ColonyGoal g = goals?.Find(x => x != null && string.Equals(x.resource, pendingGoal.resource, StringComparison.OrdinalIgnoreCase));
            if (g == null)
            {
                g = new ColonyGoal
                {
                    id = NextGoalId(),
                    resource = pendingGoal.resource,
                    target = pendingGoal.target,
                    enabled = pendingGoal.enabled
                };
                if (goals == null)
                {
                    goals = new List<ColonyGoal>();
                }
                goals.Add(g);
            }
            else
            {
                g.target = pendingGoal.target;
                g.enabled = pendingGoal.enabled;
            }

            SyncGoalRules(g);
            string res = pendingGoal.resource;
            int tgt = pendingGoal.target;
            pendingGoal = null;
            AutomationOps.AppendLogLine(decisionLog, Stamp(Clock) + " · Goal " + res + " ≥ " + tgt + " · goal draft accepted");
            return g;
        }

        public void RejectPendingGoal()
        {
            string res = pendingGoal?.resource ?? "Goal draft";
            pendingGoal = null;
            AutomationOps.AppendLogLine(decisionLog, Stamp(Clock) + " · " + res + " · goal draft rejected");
        }

        public object BuildGoalsSnapshot(Map map)
        {
            if (map == null)
            {
                map = Find.CurrentMap;
            }

            return GoalOps.BuildGoalsSnapshot(
                goals,
                colonyEnabled,
                advancedMode,
                pendingGoal,
                g =>
                {
                    int stock = 0;
                    int carcasses = 0;
                    if (string.Equals(g.resource, "WoodLog", StringComparison.OrdinalIgnoreCase))
                    {
                        stock = GetWoodStock(map);
                    }
                    else if (string.Equals(g.resource, "Food", StringComparison.OrdinalIgnoreCase))
                    {
                        stock = GetFoodStock(map);
                        carcasses = GetWildCorpseCount(map);
                    }

                    int assigned = GoalDesignationCount(g);
                    return (stock, carcasses, assigned);
                });
        }

        public PipelineRule FindRule(int id)
        {
            foreach (PipelineRule r in rules)
            {
                if (r != null && r.id == id)
                {
                    return r;
                }
            }

            return null;
        }

        public void DeleteRule(int id)
        {
            PipelineRule rule = FindRule(id);
            if (rule == null)
            {
                return;
            }

            // Deleting a rule strips ONLY designations that rule recorded as its own.
            string action = rule.action?.designationDefName ?? string.Empty;
            if (!string.Equals(action, "Monitor", StringComparison.OrdinalIgnoreCase))
            {
                DesignationDef desDef = DesignationDefFor(rule);
                Map map = ResolveMap(rule.mapTile);
                if (map != null)
                {
                    if (rule.ownThings != null && rule.ownThings.Count > 0 && desDef != null)
                    {
                        List<Thing> things = ThingsForDesignation(map, desDef);
                        foreach (OwnThingRecord rec in rule.ownThings)
                        {
                            if (rec.mapTile != map.Tile)
                            {
                                continue;
                            }

                            for (int i = 0; i < things.Count; i++)
                            {
                                Thing thing = things[i];
                                if (thing == null || thing.thingIDNumber != rec.thingId)
                                {
                                    continue;
                                }

                                Designation des = map.designationManager.DesignationOn(thing, desDef);
                                if (des != null)
                                {
                                    DeleteDesignation(des);
                                }

                                break;
                            }
                        }
                    }

                    if (rule.ownCells != null && rule.ownCells.Count > 0)
                    {
                        foreach (OwnCellRecord rec in rule.ownCells)
                        {
                            if (rec.mapTile != map.Tile)
                            {
                                continue;
                            }

                            IntVec3 c = new IntVec3(rec.x, 0, rec.z);
                            Designation des = map.designationManager.DesignationAt(c, DesignationDefOf.Mine);
                            if (des != null)
                            {
                                DeleteDesignation(des);
                            }
                        }
                    }
                }
            }

            rules.Remove(rule);
            AutomationOps.AppendLogLine(decisionLog, Stamp(Clock) + " · " + (rule.name ?? ("Rule #" + id)) + " · rule removed");
        }

        public bool RunRuleNow(int id)
        {
            PipelineRule rule = FindRule(id);
            if (rule == null)
            {
                return false;
            }

            Map map = ResolveMap(rule.mapTile);
            if (map == null)
            {
                return false;
            }

            RunPass(rule, map);
            return true;
        }

        public int OwnedDesignationCount()
        {
            int n = 0;
            foreach (PipelineRule r in rules)
            {
                if (r == null)
                {
                    continue;
                }

                n += (r.ownThings?.Count ?? 0) + (r.ownCells?.Count ?? 0);
            }

            return n;
        }

        public static DesignationDef DesignationDefFor(PipelineRule rule)
        {
            return ActionRegistry.GetDesignationDef(rule?.action?.designationDefName);
        }
    }
}
