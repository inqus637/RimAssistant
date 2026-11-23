using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using RimAssistant.Tools;

namespace RimAssistant.Automations
{
    /// <summary>
    /// One assignable candidate for a rule pass. <paramref name="index"/> is an opaque
    /// engine-side handle (index into the engine's parallel candidate list); the planner
    /// never sees Verse types so the decision logic is unit-testable in the net8 host.
    /// </summary>
    public sealed class AutomationCandidate
    {
        public int index;
        public int yieldNow;
        public double distance;
        public double danger = 1.0;
    }

    /// <summary>
    /// Result of one deterministic rule pass. The engine applies EXACTLY what is in
    /// <see cref="assign"/> (dry runs get an empty assign list but full log lines), so
    /// "dry_run creates no designations" is guaranteed by the planner, not by branch
    /// discipline in the Verse layer.
    /// </summary>
    public sealed class AutomationPassPlan
    {
        public bool goalMet;
        public int stockStart;
        public int stockProjected;
        public int assignedCount;
        public List<AutomationCandidate> assign = new List<AutomationCandidate>();
        public List<string> logLines = new List<string>();
    }

    /// <summary>
    /// Pure decision core of the Automations engine (zero-TPS poller math).
    /// No Verse/UnityEngine references: compiled into the net8 test assembly too.
    /// </summary>
    public static class AutomationOps
    {
        public const int LogCapacity = 200;

        /// <summary>
        /// Default interval for stock caching used by the UI / goals snapshot (approx 25s at 1x / 1500 ticks).
        /// Avoids traversing all map things every OnGUI frame.
        /// </summary>
        public const int StockCacheIntervalTicks = 1500;

        /// <summary>
        /// Tick gate: the engine early-returns every GameComponentTick unless the rule's interval elapsed.
        /// intervalTicks &lt;= 0 means "every pass opportunity".
        /// </summary>
        public static bool ShouldRunTick(int ticksGame, int lastRunTick, int intervalTicks)
        {
            if (intervalTicks <= 0)
            {
                return true;
            }

            long delta = (long)ticksGame - (long)lastRunTick;
            return delta >= intervalTicks;
        }

        /// <summary>
        /// Pure predicate for stock cache invalidation.
        /// Returns true if the cache has expired, never been populated, or if ticks rewound (world transition / load).
        /// </summary>
        public static bool ShouldRefreshStockCache(int nowTick, int lastRefreshTick, int periodTicks = StockCacheIntervalTicks)
        {
            if (periodTicks <= 0)
            {
                return true;
            }

            if (lastRefreshTick < 0 || nowTick < lastRefreshTick)
            {
                return true;
            }

            long delta = (long)nowTick - (long)lastRefreshTick;
            return delta >= periodTicks;
        }

        /// <summary>
        /// Stock accounting: on-map stock plus the projected yield already locked into
        /// designations (CM Forestry GetWoodInDesignations pattern: sum of plant.YieldNow()).
        /// </summary>
        public static int StockWithDesignated(int stock, IEnumerable<int> designatedYields)
        {
            long total = stock;
            if (designatedYields != null)
            {
                foreach (int y in designatedYields)
                {
                    if (y > 0)
                    {
                        total += y;
                    }
                }
            }

            return total > int.MaxValue ? int.MaxValue : (int)total;
        }

        /// <summary>
        /// CM sort key: yield / distance, DESC (ManagerJob_Forestry.cs:490).
        /// distance &lt;= 0 (candidate on the origin) sorts first.
        /// </summary>
        public static double CandidateScore(int yieldNow, double distance)
        {
            if (distance <= 0.0)
            {
                return double.MaxValue;
            }

            return (double)yieldNow / distance;
        }

        /// <summary>
        /// CM distance: euclidean × 2, no path cost in v0 (ManagerJob.cs:113–126).
        /// </summary>
        public static double DistanceEuclidTimes2(double dx, double dz)
        {
            return Math.Sqrt(dx * dx + dz * dz) * 2.0;
        }

        /// <summary>
        /// Sort candidates in-place by the specified mode:
        /// "score": CandidateScore (yield/distance) DESC (default);
        /// "distance": distance ASC, then yield DESC;
        /// "yield": yield DESC, then distance ASC;
        /// "hunt": priority = (1.0 / (distance + 1.0)) / danger DESC, ties by distance ASC then index ASC.
        /// index ASC as deterministic tiebreaker across all modes.
        /// </summary>
        public static void SortCandidates(List<AutomationCandidate> candidates, string sortMode = "score")
        {
            if (candidates == null || candidates.Count <= 1)
            {
                return;
            }

            string mode = (sortMode ?? "score").Trim().ToLowerInvariant();
            if (mode == "distance")
            {
                candidates.Sort((a, b) =>
                {
                    int c = a.distance.CompareTo(b.distance);
                    if (c != 0) return c;
                    int cy = b.yieldNow.CompareTo(a.yieldNow);
                    if (cy != 0) return cy;
                    return a.index.CompareTo(b.index);
                });
            }
            else if (mode == "yield")
            {
                candidates.Sort((a, b) =>
                {
                    int cy = b.yieldNow.CompareTo(a.yieldNow);
                    if (cy != 0) return cy;
                    int cd = a.distance.CompareTo(b.distance);
                    if (cd != 0) return cd;
                    return a.index.CompareTo(b.index);
                });
            }
            else if (mode == "hunt")
            {
                candidates.Sort((a, b) =>
                {
                    double pa = (1.0 / (a.distance + 1.0)) / (a.danger <= 0.0 ? 1.0 : a.danger);
                    double pb = (1.0 / (b.distance + 1.0)) / (b.danger <= 0.0 ? 1.0 : b.danger);
                    int c = pb.CompareTo(pa);
                    if (c != 0) return c;
                    int cd = a.distance.CompareTo(b.distance);
                    if (cd != 0) return cd;
                    return a.index.CompareTo(b.index);
                });
            }
            else
            {
                candidates.Sort((a, b) =>
                {
                    double sa = CandidateScore(a.yieldNow, a.distance);
                    double sb = CandidateScore(b.yieldNow, b.distance);
                    int c = sb.CompareTo(sa);
                    return c != 0 ? c : a.index.CompareTo(b.index);
                });
            }
        }

        public static void SortCandidatesDescending(List<AutomationCandidate> candidates)
        {
            SortCandidates(candidates, "score");
        }

        /// <summary>limitPerPass is clamped into [1, hard cap from ModSettings].</summary>
        public static int ClampLimitPerPass(int requested, int cap)
        {
            int c = Math.Max(1, cap);
            return Math.Min(Math.Max(requested, 1), c);
        }

        public static int ClampIntervalTicks(int requested, int defaultIntervalTicks)
        {
            if (requested <= 0)
            {
                return Math.Max(1, defaultIntervalTicks);
            }

            return requested;
        }

        /// <summary>
        /// One rule pass plan:
        /// - stock (already including designated yields) ≥ target → goalMet, nothing assigned;
        /// - targetCount &lt;= 0 → no threshold ("ripe → reap"): assign up to limitPerPass;
        /// - otherwise greedy over sorted candidates until projected stock
        ///   reaches the target or the per-pass limit is hit.
        /// dryRun produces identical log/projection but an EMPTY assign list.
        /// </summary>
        public static AutomationPassPlan PlanPass(
            int stock,
            IReadOnlyList<AutomationCandidate> candidates,
            int targetCount,
            int limitPerPass,
            bool dryRun,
            string ruleLabel,
            string sortMode = "score")
        {
            var plan = new AutomationPassPlan { stockStart = stock, stockProjected = stock };
            string label = string.IsNullOrEmpty(ruleLabel) ? "rule" : ruleLabel;

            if (targetCount > 0 && stock >= targetCount)
            {
                plan.goalMet = true;
                plan.logLines.Add(label + " | skip (goal met) | stock " + stock + "/" + targetCount);
                return plan;
            }

            var sorted = candidates == null
                ? new List<AutomationCandidate>()
                : new List<AutomationCandidate>(candidates);
            SortCandidates(sorted, sortMode);

            int limit = Math.Max(0, limitPerPass);
            foreach (AutomationCandidate cand in sorted)
            {
                if (plan.assign.Count >= limit)
                {
                    break;
                }

                if (targetCount > 0 && plan.stockProjected >= targetCount)
                {
                    break;
                }

                plan.assign.Add(cand);
                plan.stockProjected += Math.Max(0, cand.yieldNow);
            }

            plan.assignedCount = plan.assign.Count;

            if (dryRun)
            {
                plan.logLines.Add(label + " | would assign " + plan.assignedCount +
                    " (dry-run) | stock " + plan.stockStart + "/" + DescribeTarget(targetCount));
                plan.assign.Clear();
            }
            else
            {
                plan.logLines.Add(label + " | assigned " + plan.assignedCount +
                    " | stock " + plan.stockStart + "/" + DescribeTarget(targetCount));
            }

            return plan;
        }

        /// <summary>
        /// Own-designation cleanup trigger: only when the goal is OVERFULFILLED
        /// (strictly above target — reaching the target exactly must not strip coverage).
        /// Invalid-record pruning is independent and always allowed.
        /// </summary>
        public static bool ShouldRemoveAllOwn(int stockBase, int targetCount)
        {
            return targetCount > 0 && stockBase > targetCount;
        }

        /// <summary>
        /// CMR-style gradual designation reduction: sorts existing own designations worst-first
        /// (lowest yield/distance score first) and picks the prefix that can be removed while
        /// keeping <paramref name="totalStock"/> >= <paramref name="targetCount"/>.
        /// Never returns removals when <paramref name="dryRun"/> is true.
        /// </summary>
        public static List<AutomationCandidate> PlanReduceDesignations(
            int totalStock,
            IReadOnlyList<AutomationCandidate> existingOwn,
            int targetCount,
            bool dryRun,
            int maxDesignations = int.MaxValue)
        {
            var removals = new List<AutomationCandidate>();
            if (dryRun || existingOwn == null || existingOwn.Count == 0 || targetCount <= 0)
            {
                return removals;
            }

            if (totalStock <= targetCount && existingOwn.Count <= maxDesignations)
            {
                return removals;
            }

            var sorted = new List<AutomationCandidate>(existingOwn);
            // Worst score first (lowest yield/distance, breaking ties by largest distance then index)
            sorted.Sort((a, b) =>
            {
                double sa = CandidateScore(a.yieldNow, a.distance);
                double sb = CandidateScore(b.yieldNow, b.distance);
                int c = sa.CompareTo(sb);
                if (c != 0) return c;
                int cd = b.distance.CompareTo(a.distance);
                return cd != 0 ? cd : a.index.CompareTo(b.index);
            });

            var yields = new List<int>(sorted.Count);
            for (int i = 0; i < sorted.Count; i++)
            {
                yields.Add(sorted[i].yieldNow);
            }

            int removeCount = CmrGatheringOps.ComputeReduceCount(
                totalStock,
                yields,
                sorted.Count,
                targetCount,
                maxDesignations);

            for (int i = 0; i < removeCount && i < sorted.Count; i++)
            {
                removals.Add(sorted[i]);
            }

            return removals;
        }

        /// <summary>
        /// Pure predicate for designation cleanup pass:
        /// Cleanup is strictly disallowed during dryRun (preview) passes to preserve immutability.
        /// In live passes (!dryRun), cleanup is only performed when action.cleanup is OwnOnly.
        /// </summary>
        public static bool ShouldCleanRuleDesignations(bool dryRun, CleanupPolicy policy)
        {
            if (dryRun)
            {
                return false;
            }

            return policy == CleanupPolicy.OwnOnly;
        }

        public static bool ShouldCleanRuleDesignations(bool dryRun, CleanupPolicy? policy)
        {
            return policy.HasValue && ShouldCleanRuleDesignations(dryRun, policy.Value);
        }

        /// <summary>Ring buffer for the decision log (last LogCapacity lines).</summary>
        public static void AppendLogLine(List<string> log, string line, int capacity = LogCapacity)
        {
            if (log == null || line == null)
            {
                return;
            }

            log.Add(line);
            int cap = Math.Max(1, capacity);
            while (log.Count > cap)
            {
                log.RemoveAt(0);
            }
        }

        private static string DescribeTarget(int targetCount)
        {
            return targetCount > 0 ? targetCount.ToString() : "no-threshold";
        }

        /// <summary>
        /// Pure JSON parser and validator for conveyor rule proposals (used by both propose_rule tool and HTTP /api/v1/automations).
        /// </summary>
        public static bool TryParsePipelineProposal(JObject args, out PendingRuleProposal proposal, out string error)
        {
            proposal = null;
            error = null;

            if (args == null)
            {
                error = "trigger, source, and action are required";
                return false;
            }

            // Top-level extra fields check
            string topExtra = ToolArgs.RejectExtra(args, "name", "trigger", "source", "action", "limit", "sort");
            if (topExtra != null)
            {
                error = topExtra;
                return false;
            }

            // Trigger validation
            if (args["trigger"] == null || args["trigger"].Type == JTokenType.Null)
            {
                error = "trigger is required";
                return false;
            }
            if (args["trigger"].Type != JTokenType.Object)
            {
                error = "trigger must be an object";
                return false;
            }
            var trigObj = (JObject)args["trigger"];
            string trigExtra = ToolArgs.RejectExtra(trigObj, "mode", "thing_def", "count");
            if (trigExtra != null)
            {
                error = trigExtra;
                return false;
            }

            string modeStr = trigObj["mode"]?.Value<string>();
            if (string.IsNullOrWhiteSpace(modeStr))
            {
                error = "trigger.mode is required: must be one of stock, always";
                return false;
            }
            modeStr = modeStr.Trim().ToLowerInvariant();
            PipelineTriggerMode modeVal;
            if (modeStr == "stock")
            {
                modeVal = PipelineTriggerMode.Stock;
            }
            else if (modeStr == "always")
            {
                modeVal = PipelineTriggerMode.Always;
            }
            else
            {
                error = $"invalid trigger.mode '{modeStr}': must be one of stock, always";
                return false;
            }

            string thingDef = trigObj["thing_def"]?.Value<string>()?.Trim();
            if (string.IsNullOrWhiteSpace(thingDef))
            {
                thingDef = null;
            }

            if (trigObj["count"] == null || trigObj["count"].Type == JTokenType.Null)
            {
                error = "trigger.count is required";
                return false;
            }
            if (!int.TryParse(trigObj["count"].ToString(), out int countVal))
            {
                error = "trigger.count must be an integer";
                return false;
            }
            if (countVal < 0 || countVal > 100000)
            {
                error = "trigger.count must be between 0 and 100000";
                return false;
            }
            if (modeVal == PipelineTriggerMode.Stock && countVal <= 0)
            {
                error = "trigger.count must be greater than 0 for stock mode";
                return false;
            }

            // Source validation
            if (args["source"] == null || args["source"].Type == JTokenType.Null)
            {
                error = "source is required";
                return false;
            }
            if (args["source"].Type != JTokenType.Object)
            {
                error = "source must be an object";
                return false;
            }
            var srcObj = (JObject)args["source"];
            string srcExtra = ToolArgs.RejectExtra(srcObj, "selector", "area", "zone_id", "area_label", "invert_area", "def_names", "wild_only");
            if (srcExtra != null)
            {
                error = srcExtra;
                return false;
            }

            string selectorStr = srcObj["selector"]?.Value<string>();
            if (!RuleValidation.TryResolveSelector(selectorStr, out string canonicalSelector, out error))
            {
                return false;
            }

            AutomationAreaRef areaVal = AutomationAreaRef.None;
            string areaStr = srcObj["area"]?.Value<string>();
            if (!string.IsNullOrWhiteSpace(areaStr))
            {
                areaStr = areaStr.Trim().ToLowerInvariant();
                if (areaStr == "none")
                {
                    areaVal = AutomationAreaRef.None;
                }
                else if (areaStr == "home")
                {
                    areaVal = AutomationAreaRef.Home;
                }
                else if (areaStr == "zone")
                {
                    areaVal = AutomationAreaRef.Zone;
                }
                else if (areaStr == "base")
                {
                    areaVal = AutomationAreaRef.Base;
                }
                else if (areaStr == "area")
                {
                    areaVal = AutomationAreaRef.Area;
                }
                else
                {
                    error = $"invalid area '{areaStr}': must be one of none, home, zone, base, area";
                    return false;
                }
            }

            string areaLabelVal = srcObj["area_label"]?.Value<string>()?.Trim();
            if (string.IsNullOrWhiteSpace(areaLabelVal))
            {
                areaLabelVal = null;
            }

            bool invertAreaVal = false;
            if (srcObj["invert_area"] != null && srcObj["invert_area"].Type != JTokenType.Null)
            {
                if (srcObj["invert_area"].Type == JTokenType.Boolean)
                {
                    invertAreaVal = srcObj["invert_area"].Value<bool>();
                }
                else if (bool.TryParse(srcObj["invert_area"].ToString(), out bool invB))
                {
                    invertAreaVal = invB;
                }
                else
                {
                    error = "invert_area must be a boolean";
                    return false;
                }
            }

            int zoneIdVal = -1;
            if (srcObj["zone_id"] != null && srcObj["zone_id"].Type != JTokenType.Null)
            {
                if (!int.TryParse(srcObj["zone_id"].ToString(), out zoneIdVal))
                {
                    error = "zone_id must be an integer";
                    return false;
                }
            }

            var defNames = new List<string>();
            if (srcObj["def_names"] != null && srcObj["def_names"].Type != JTokenType.Null)
            {
                if (srcObj["def_names"] is JArray arr)
                {
                    foreach (var item in arr)
                    {
                        if (item != null && item.Type == JTokenType.String)
                        {
                            string defStr = item.Value<string>();
                            if (!string.IsNullOrWhiteSpace(defStr))
                            {
                                defNames.Add(defStr.Trim());
                            }
                        }
                        else if (item != null && item.Type != JTokenType.Null)
                        {
                            string defStr = item.ToString().Trim();
                            if (!string.IsNullOrWhiteSpace(defStr))
                            {
                                defNames.Add(defStr);
                            }
                        }
                    }
                }
                else
                {
                    error = "def_names must be an array of strings";
                    return false;
                }
            }

            bool wildOnlyVal = false;
            if (srcObj["wild_only"] != null && srcObj["wild_only"].Type != JTokenType.Null)
            {
                if (srcObj["wild_only"].Type == JTokenType.Boolean)
                {
                    wildOnlyVal = srcObj["wild_only"].Value<bool>();
                }
                else if (bool.TryParse(srcObj["wild_only"].ToString(), out bool b))
                {
                    wildOnlyVal = b;
                }
                else
                {
                    error = "wild_only must be a boolean";
                    return false;
                }
            }

            // Action validation
            if (args["action"] == null || args["action"].Type == JTokenType.Null)
            {
                error = "action is required";
                return false;
            }
            if (args["action"].Type != JTokenType.Object)
            {
                error = "action must be an object";
                return false;
            }
            var actObj = (JObject)args["action"];
            string actExtra = ToolArgs.RejectExtra(actObj, "designation", "cleanup");
            if (actExtra != null)
            {
                error = actExtra;
                return false;
            }

            string designationStr = actObj["designation"]?.Value<string>();
            if (!RuleValidation.TryResolveAction(designationStr, out string canonicalDesignation, out error))
            {
                return false;
            }

            CleanupPolicy cleanupVal = CleanupPolicy.OwnOnly;
            string cleanupStr = actObj["cleanup"]?.Value<string>();
            if (!string.IsNullOrWhiteSpace(cleanupStr))
            {
                cleanupStr = cleanupStr.Trim().ToLowerInvariant();
                if (cleanupStr == "own_only")
                {
                    cleanupVal = CleanupPolicy.OwnOnly;
                }
                else if (cleanupStr == "none")
                {
                    cleanupVal = CleanupPolicy.None;
                }
                else
                {
                    error = $"invalid cleanup '{cleanupStr}': must be one of own_only, none";
                    return false;
                }
            }

            // Limit validation
            int limitVal = 10;
            if (args["limit"] != null && args["limit"].Type != JTokenType.Null)
            {
                if (!int.TryParse(args["limit"].ToString(), out limitVal) || limitVal < 1)
                {
                    error = "limit must be a positive integer";
                    return false;
                }
            }

            // Sort validation
            string sortVal = "score";
            string sortStr = args["sort"]?.Value<string>();
            if (!string.IsNullOrWhiteSpace(sortStr))
            {
                sortStr = sortStr.Trim().ToLowerInvariant();
                if (sortStr == "score" || sortStr == "distance" || sortStr == "yield" || sortStr == "hunt")
                {
                    sortVal = sortStr;
                }
                else
                {
                    error = $"invalid sort '{sortStr}': must be one of score, distance, yield, hunt";
                    return false;
                }
            }

            string nameStr = args["name"]?.Value<string>();
            string finalName = !string.IsNullOrWhiteSpace(nameStr) ? nameStr.Trim() : "Rule from chat";

            proposal = new PendingRuleProposal
            {
                name = finalName,
                trigger = new TriggerDef
                {
                    mode = modeVal,
                    thingDefName = thingDef,
                    count = countVal
                },
                source = new SourceDef
                {
                    selectorType = canonicalSelector,
                    areaRef = areaVal,
                    zoneId = zoneIdVal,
                    areaLabel = areaLabelVal,
                    invertArea = invertAreaVal,
                    defNames = defNames,
                    wildOnly = wildOnlyVal
                },
                action = new ActionDef
                {
                    designationDefName = canonicalDesignation,
                    cleanup = cleanupVal
                },
                limitPerPass = limitVal,
                sortMode = sortVal,
                note = "awaiting player approval in the Automations tab"
            };

            return true;
        }
    }
}
