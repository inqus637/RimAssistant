using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RimAssistant.Tools;

namespace RimAssistant.Automations
{
    public sealed class PendingGoalProposal
    {
        public string resource;
        public int target;
        public bool enabled = true;
        public int createdTick;
    }

    public sealed class ColonyGoal
    {
        public int id;
        public string resource;
        public int target;
        public bool enabled = true;
        public bool huntingEnabled = false;
        public bool foragingEnabled = true;
        [JsonIgnore]
        public string lastPassSummary;
    }

    public static class GoalOps
    {
        public static List<ColonyGoal> EnsureGoalDefaults(List<ColonyGoal> goals, Func<int> nextId = null)
        {
            if (goals == null)
            {
                goals = new List<ColonyGoal>();
            }

            if (goals.Count > 0)
            {
                return goals;
            }

            int fallbackId = 1;
            Func<int> idGen = nextId ?? (() => fallbackId++);

            goals.Add(new ColonyGoal
            {
                id = idGen(),
                resource = AutomationKeys.Wood,
                target = 350,
                enabled = true,
                huntingEnabled = false,
                foragingEnabled = true
            });

            goals.Add(new ColonyGoal
            {
                id = idGen(),
                resource = AutomationKeys.Food,
                target = 400,
                enabled = true,
                huntingEnabled = true,
                foragingEnabled = true
            });

            return goals;
        }

        public static List<ColonyGoal> EnsureGoalDefaults(List<ColonyGoal> goals, int startingId)
        {
            int next = startingId;
            return EnsureGoalDefaults(goals, () => next++);
        }

        public static bool IsGoalResource(string resource)
        {
            if (string.IsNullOrWhiteSpace(resource))
            {
                return false;
            }

            string trimmed = resource.Trim();
            return string.Equals(trimmed, AutomationKeys.Wood, StringComparison.Ordinal) ||
                   string.Equals(trimmed, AutomationKeys.Food, StringComparison.Ordinal);
        }

        public static bool TryParseGoalProposal(JObject args, out PendingGoalProposal draft, out string error)
        {
            draft = null;
            error = null;

            if (args == null)
            {
                error = "arguments are required";
                return false;
            }

            string extra = ToolArgs.RejectExtra(args, "resource", "target", "enabled");
            if (extra != null)
            {
                error = extra;
                return false;
            }

            JToken resToken = args["resource"];
            if (resToken == null || resToken.Type != JTokenType.String)
            {
                error = "resource is required and must be a string";
                return false;
            }

            string resource = resToken.Value<string>();
            if (!IsGoalResource(resource))
            {
                error = "resource must be 'WoodLog' or 'Food'";
                return false;
            }

            JToken targetToken = args["target"];
            if (targetToken == null || targetToken.Type != JTokenType.Integer)
            {
                error = "target is required and must be an integer";
                return false;
            }

            int target = targetToken.Value<int>();
            if (target < 1 || target > 9999)
            {
                error = "target must be an integer between 1 and 9999";
                return false;
            }

            bool enabled = true;
            JToken enabledToken = args["enabled"];
            if (enabledToken != null && enabledToken.Type != JTokenType.Null && enabledToken.Type != JTokenType.Undefined)
            {
                if (enabledToken.Type != JTokenType.Boolean)
                {
                    error = "enabled must be a boolean";
                    return false;
                }
                enabled = enabledToken.Value<bool>();
            }

            draft = new PendingGoalProposal
            {
                resource = resource.Trim(),
                target = target,
                enabled = enabled,
                createdTick = 0
            };
            return true;
        }

        public sealed class GoalThingSample
        {
            public string DefName;
            public bool IsFood;
            public bool Rotten;
            public int Count;
            public bool Spawned;
            public bool Burning;
            public bool Plant;
        }

        public static int CountWood(IEnumerable<GoalThingSample> samples)
        {
            if (samples == null)
            {
                return 0;
            }

            int sum = 0;
            foreach (GoalThingSample sample in samples)
            {
                if (sample == null)
                {
                    continue;
                }

                if (sample.Spawned && !sample.Burning && string.Equals(sample.DefName, "WoodLog", StringComparison.Ordinal))
                {
                    sum += sample.Count;
                }
            }

            return sum;
        }

        /// <summary>
        /// Pure mirror of AutomationsComponent's stock accounting for a rule trigger:
        /// the virtual "Food" key aggregates the whole edible stock, any other key is a
        /// concrete ThingDef defName counted by def (listerThings.ThingsMatching(ForDef(def))
        /// in the game, <see cref="CountDefStock"/> here).
        /// </summary>
        public static int CountStockByTrigger(IEnumerable<GoalThingSample> samples, string triggerDefName)
        {
            if (IsFoodResource(triggerDefName))
            {
                return CountFood(samples);
            }

            return CountDefStock(samples, triggerDefName);
        }

        /// <summary>
        /// Stock of one concrete def: spawned, not burning (same filters as the game-side
        /// ThingsMatching loop in AutomationsComponent.RunPass).
        /// </summary>
        public static int CountDefStock(IEnumerable<GoalThingSample> samples, string defName)
        {
            if (samples == null || string.IsNullOrWhiteSpace(defName))
            {
                return 0;
            }

            string wanted = defName.Trim();
            int sum = 0;
            foreach (GoalThingSample sample in samples)
            {
                if (sample == null)
                {
                    continue;
                }

                if (sample.Spawned && !sample.Burning && string.Equals(sample.DefName, wanted, StringComparison.Ordinal))
                {
                    sum += sample.Count;
                }
            }

            return sum;
        }

        public static int CountFood(IEnumerable<GoalThingSample> samples)
        {
            if (samples == null)
            {
                return 0;
            }

            int sum = 0;
            foreach (GoalThingSample sample in samples)
            {
                if (sample == null)
                {
                    continue;
                }

                if (sample.Spawned && !sample.Burning && sample.IsFood && !sample.Rotten && !sample.Plant)
                {
                    sum += sample.Count;
                }
            }

            return sum;
        }

        public sealed class GoalCorpseSample
        {
            public bool IsCorpseDef;
            public bool IsAnimal;
            public bool Wild;
            public bool Forbidden;
            public bool Dead;
            public bool Spawned;
        }

        public static int CountWildCorpses(IEnumerable<GoalCorpseSample> samples)
        {
            if (samples == null)
            {
                return 0;
            }

            int count = 0;
            foreach (GoalCorpseSample sample in samples)
            {
                if (sample == null)
                {
                    continue;
                }

                if (sample.Spawned && SelectorOps.IsWildAnimalCorpse(sample.IsCorpseDef, sample.IsAnimal, sample.Wild, sample.Forbidden, sample.Dead))
                {
                    count++;
                }
            }

            return count;
        }

        public static object BuildGoalsSnapshot(
            IEnumerable<ColonyGoal> goals,
            bool colonyEnabled,
            bool advancedMode,
            PendingGoalProposal pendingGoal,
            Func<ColonyGoal, (int stock, int carcasses, int assigned)> getStats)
        {
            var goalList = new List<object>();
            if (goals != null)
            {
                foreach (var g in goals)
                {
                    if (g == null) continue;
                    var (stock, carcasses, assigned) = getStats != null
                        ? getStats(g)
                        : (0, 0, 0);

                    goalList.Add(new
                    {
                        id = g.id,
                        resource = g.resource,
                        target = g.target,
                        enabled = g.enabled,
                        foraging_enabled = g.foragingEnabled,
                        hunting_enabled = g.huntingEnabled,
                        current_stock = stock,
                        carcasses = carcasses,
                        assigned = assigned,
                        last_pass_summary = g.lastPassSummary
                    });
                }
            }

            object pendingSnapshot = null;
            if (pendingGoal != null)
            {
                pendingSnapshot = new
                {
                    resource = pendingGoal.resource,
                    target = pendingGoal.target,
                    enabled = pendingGoal.enabled,
                    created_tick = pendingGoal.createdTick
                };
            }

            return new
            {
                goals = goalList,
                colony_enabled = colonyEnabled,
                advanced_mode = advancedMode,
                pending_goal = pendingSnapshot
            };
        }

        /// <summary>
        /// Formats food goal stock status string including carcasses count on the map.
        /// Abbreviates with ellipsis if length exceeds maxChars.
        /// </summary>
        public static string FormatFoodStockLabel(int stock, int carcasses, int maxChars = 34)
        {
            string label = $"· now: {stock} · carcasses: {carcasses} on map";
            if (label.Length > maxChars)
            {
                return label.Substring(0, maxChars - 1) + "…";
            }
            return label;
        }

        public class GoalRuleTemplate
        {
            public string selectorType;
            public string action;
            public int areaRef;
            public int radiusCells = 30;
            public bool wildOnly;
            public bool skipAggressive;
            public int limitPerPass;
            public int intervalTicks;
            public string sortMode;
            public string triggerDefName;
            public int triggerCount;
            public string name;
            public int priority;
        }

        public class GoalRuleMatch : GoalRuleTemplate
        {
        }

        public static bool IsFoodResource(string triggerDefName)
        {
            return AutomationKeys.IsVirtualFoodKey(triggerDefName);
        }

        public static List<GoalRuleTemplate> PlanGoalRuleTemplates(ColonyGoal goal)
        {
            var list = new List<GoalRuleTemplate>();
            if (goal == null || !goal.enabled || string.IsNullOrWhiteSpace(goal.resource))
            {
                return list;
            }

            string resource = goal.resource.Trim();

            if (string.Equals(resource, AutomationKeys.Wood, StringComparison.Ordinal))
            {
                list.Add(new GoalRuleTemplate
                {
                    selectorType = "plantsMature",
                    action = "CutPlant",
                    areaRef = 3, // Base
                    radiusCells = 30,
                    wildOnly = false,
                    skipAggressive = false,
                    limitPerPass = 10,
                    intervalTicks = 15000,
                    sortMode = "yield",
                    triggerDefName = AutomationKeys.Wood,
                    triggerCount = goal.target,
                    name = "Wood Chopping",
                    priority = 0
                });
            }
            else if (string.Equals(resource, AutomationKeys.Food, StringComparison.Ordinal))
            {
                // FARMING is not automated (author decision): grow-bed yields are harvested manually and enter the food counter (CountFood) on their own.

                // 1) foraging (only if foragingEnabled)
                // Foraging disabled -> the rule is not created, and an existing one is removed by SyncGoalRules (DeleteRule drops its own designations, cleanup OwnOnly).
                if (goal.foragingEnabled)
                {
                    list.Add(new GoalRuleTemplate
                    {
                        selectorType = "plantsHarvestable",
                        action = "HarvestPlant",
                        areaRef = 0, // None
                        wildOnly = true,
                        skipAggressive = false,
                        limitPerPass = 10,
                        intervalTicks = 15000,
                        sortMode = "yield",
                        triggerDefName = AutomationKeys.Food,
                        triggerCount = goal.target,
                        name = "Foraging",
                        priority = 1
                    });
                }

                // 2) hunting (only if huntingEnabled)
                if (goal.huntingEnabled)
                {
                    list.Add(new GoalRuleTemplate
                    {
                        selectorType = "animalsWild",
                        action = "Hunt",
                        areaRef = 0, // None
                        wildOnly = false,
                        skipAggressive = false,
                        limitPerPass = 4,
                        intervalTicks = 15000,
                        sortMode = "hunt",
                        triggerDefName = AutomationKeys.Food,
                        triggerCount = goal.target,
                        name = "Hunting",
                        priority = 2
                    });
                }
            }

            return list;
        }

        public static bool RuleMatchesTemplate(PipelineRule rule, GoalRuleTemplate template)
        {
            if (rule == null || template == null)
            {
                return false;
            }

            if (!string.Equals(template.selectorType, rule.source?.selectorType, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (!string.Equals(template.action, rule.action?.designationDefName, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            bool ruleWild = rule.source != null && rule.source.wildOnly;
            return template.wildOnly == ruleWild;
        }

        public static int LinkMigratedRulesToGoals(List<PipelineRule> rules, List<ColonyGoal> goals)
        {
            if (rules == null || goals == null || rules.Count == 0 || goals.Count == 0)
            {
                return 0;
            }

            int linkedCount = 0;
            foreach (PipelineRule rule in rules)
            {
                if (rule == null || rule.goalId >= 0)
                {
                    continue;
                }

                string rawTrigger = rule.trigger?.thingDefName;
                string ruleKey = AutomationKeys.NormalizeTriggerKey(rawTrigger);
                if (string.IsNullOrEmpty(ruleKey))
                {
                    continue;
                }

                foreach (ColonyGoal goal in goals)
                {
                    if (goal == null || string.IsNullOrWhiteSpace(goal.resource))
                    {
                        continue;
                    }

                    string goalKey = AutomationKeys.NormalizeTriggerKey(goal.resource);
                    bool keyMatches = string.Equals(ruleKey, goalKey, StringComparison.OrdinalIgnoreCase)
                        || (string.Equals(ruleKey, "Wood", StringComparison.OrdinalIgnoreCase) && string.Equals(goalKey, AutomationKeys.Wood, StringComparison.OrdinalIgnoreCase));

                    if (!keyMatches)
                    {
                        continue;
                    }

                    var probeGoal = new ColonyGoal
                    {
                        id = goal.id,
                        resource = goal.resource,
                        target = goal.target,
                        enabled = true,
                        foragingEnabled = true,
                        huntingEnabled = true
                    };

                    List<GoalRuleTemplate> templates = PlanGoalRuleTemplates(probeGoal);
                    bool matched = false;
                    for (int i = 0; i < templates.Count; i++)
                    {
                        GoalRuleTemplate t = templates[i];
                        if (rules.Exists(r => r != null && r != rule && r.goalId == goal.id && RuleMatchesTemplate(r, t)))
                        {
                            continue;
                        }

                        if (RuleMatchesTemplate(rule, t))
                        {
                            matched = true;
                            break;
                        }
                    }

                    if (matched)
                    {
                        rule.goalId = goal.id;
                        linkedCount++;
                        break;
                    }
                }
            }

            return linkedCount;
        }

        /// <summary>
        /// Pure helper to resolve the map tile for a goal rule or draft rule.
        /// If requestedTile >= 0, returns requestedTile; otherwise returns currentMapTile (or -1 if no map).
        /// </summary>
        public static int ResolveGoalRuleMapTile(int requestedTile, int currentMapTile)
        {
            return requestedTile >= 0 ? requestedTile : currentMapTile;
        }

        public static int SyncGoalRules(
            List<PipelineRule> rules,
            ColonyGoal goal,
            int mapTile = -1,
            Func<int> nextRuleId = null,
            Action<int> deleteRule = null)
        {
            if (rules == null || goal == null)
            {
                return 0;
            }

            List<GoalRuleTemplate> templates = PlanGoalRuleTemplates(goal);
            List<PipelineRule> existing = rules.FindAll(r => r != null && r.goalId == goal.id);

            for (int i = 0; i < existing.Count; i++)
            {
                PipelineRule r = existing[i];
                GoalRuleTemplate match = templates.Find(t => RuleMatchesTemplate(r, t));
                if (match == null)
                {
                    if (deleteRule != null)
                    {
                        deleteRule(r.id);
                    }
                    else
                    {
                        rules.Remove(r);
                    }
                }
                else
                {
                    r.enabled = goal.enabled;
                    r.priority = match.priority;
                    r.limitPerPass = match.limitPerPass;
                    r.intervalTicks = match.intervalTicks;
                    r.sortMode = match.sortMode;
                    r.name = match.name;
                    if (r.mapTile < 0 && mapTile >= 0)
                    {
                        r.mapTile = mapTile;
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

            int createdCount = 0;
            Func<int> idGen = nextRuleId ?? (() =>
            {
                int max = 0;
                for (int j = 0; j < rules.Count; j++)
                {
                    if (rules[j] != null && rules[j].id > max) max = rules[j].id;
                }
                return max + 1;
            });

            for (int i = 0; i < templates.Count; i++)
            {
                GoalRuleTemplate t = templates[i];
                bool exists = rules.Exists(r => r != null && r.goalId == goal.id && RuleMatchesTemplate(r, t));
                if (!exists)
                {
                    var newRule = new PipelineRule
                    {
                        id = idGen(),
                        goalId = goal.id,
                        name = t.name,
                        enabled = goal.enabled,
                        dryRun = false,
                        priority = t.priority,
                        intervalTicks = t.intervalTicks,
                        limitPerPass = t.limitPerPass,
                        sortMode = t.sortMode,
                        mapTile = mapTile,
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
                    createdCount++;
                }
            }

            return createdCount;
        }
    }
}
