using System;
using System.Collections.Generic;
using RimAssistant.Automations;

namespace RimAssistant.UI
{
    public enum AutomationsTabKind
    {
        Overview = 0,
        Hunting = 1,
        Forestry = 2,
        Foraging = 3,
        Mining = 4,
        AllRules = 5
    }

    public readonly struct ProgressBarMetrics
    {
        public readonly float FillSpan;
        public readonly float ExpectedSpan;
        public readonly float MarkOffset;

        public ProgressBarMetrics(float fillSpan, float expectedSpan, float markOffset)
        {
            FillSpan = fillSpan;
            ExpectedSpan = expectedSpan;
            MarkOffset = markOffset;
        }
    }

    /// <summary>
    /// Pure BCL helpers for the CMR-inspired Automations UI:
    /// category tab mapping, progress bar geometry, checklist filtering, and tab presets.
    /// Compiled into net8.0 tests with zero Verse/UnityEngine dependencies.
    /// </summary>
    public static class AutomationsUiHelpers
    {
        public static AutomationsTabKind TabForSelector(string selectorType)
        {
            string cat = SelectorOps.CategoryForSelector(selectorType);
            switch (cat)
            {
                case "hunting":
                    return AutomationsTabKind.Hunting;
                case "forestry":
                    return AutomationsTabKind.Forestry;
                case "foraging":
                    return AutomationsTabKind.Foraging;
                case "mining":
                    return AutomationsTabKind.Mining;
                default:
                    return AutomationsTabKind.AllRules;
            }
        }

        public static bool RuleMatchesTab(PipelineRule rule, AutomationsTabKind tab)
        {
            if (rule == null)
            {
                return false;
            }

            if (tab == AutomationsTabKind.AllRules)
            {
                return true;
            }

            return TabForSelector(rule.source?.selectorType) == tab;
        }

        /// <summary>
        /// Computes fill/expected/mark spans for a horizontal or vertical threshold bar (adapted from CMR Trigger).
        /// </summary>
        public static ProgressBarMetrics ComputeProgressMetrics(int current, int expectedAdditional, int target, float availableSpan)
        {
            if (availableSpan <= 0f)
            {
                return new ProgressBarMetrics(0f, 0f, 0f);
            }

            int safeCurrent = Math.Max(0, current);
            int safeExpected = Math.Max(0, expectedAdditional);
            int safeTarget = Math.Max(1, target);
            int maxScale = Math.Max(safeTarget, Math.Max(safeCurrent + safeExpected, 1));
            float scale = maxScale > safeTarget ? maxScale : safeTarget * 1.15f;

            float fill = Math.Min(availableSpan, (safeCurrent / scale) * availableSpan);
            float expected = Math.Min(availableSpan, ((safeCurrent + safeExpected) / scale) * availableSpan);
            float mark = Math.Min(availableSpan - 1f, (safeTarget / scale) * availableSpan);

            return new ProgressBarMetrics(fill, expected, mark);
        }

        /// <summary>
        /// Empty defNames means "all allowed" in PipelineRule.
        /// </summary>
        public static bool IsDefAllowed(IReadOnlyList<string> defNames, string defName)
        {
            if (string.IsNullOrEmpty(defName))
            {
                return false;
            }

            if (defNames == null || defNames.Count == 0)
            {
                return true;
            }

            for (int i = 0; i < defNames.Count; i++)
            {
                if (string.Equals(defNames[i], defName, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Toggles a single defName inside a rule's defNames whitelist.
        /// When defNames was empty ("all allowed") and the user unchecks one item,
        /// expands defNames to all candidate defs except the unchecked one.
        /// </summary>
        public static void SetDefAllowed(List<string> defNames, IEnumerable<string> allCandidateDefs, string defName, bool allow)
        {
            if (defNames == null || string.IsNullOrEmpty(defName))
            {
                return;
            }

            if (defNames.Count == 0 && !allow && allCandidateDefs != null)
            {
                foreach (string cand in allCandidateDefs)
                {
                    if (!string.IsNullOrEmpty(cand)
                        && !string.Equals(cand, defName, StringComparison.Ordinal)
                        && !ContainsExact(defNames, cand))
                    {
                        defNames.Add(cand);
                    }
                }
                return;
            }

            if (allow)
            {
                if (defNames.Count > 0 && !ContainsExact(defNames, defName))
                {
                    defNames.Add(defName);
                }
            }
            else
            {
                defNames.RemoveAll(d => string.Equals(d, defName, StringComparison.Ordinal));
                if (defNames.Count == 0)
                {
                    // Sentinel so "uncheck last item" stays empty-allowed=none instead of snapping back to all-allowed
                    defNames.Add("__none__");
                }
            }
        }

        private static bool ContainsExact(List<string> list, string val)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i], val, StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return false;
        }

        public static PipelineRule CreateDefaultRuleForTab(AutomationsTabKind tab, int nextId, int mapTile = -1, string preset = null)
        {
            switch (tab)
            {
                case AutomationsTabKind.Hunting:
                    return new PipelineRule
                    {
                        id = nextId,
                        name = "Hunting",
                        enabled = true,
                        intervalTicks = 15000,
                        limitPerPass = 6,
                        mapTile = mapTile,
                        sortMode = "hunt",
                        trigger = new TriggerDef { mode = PipelineTriggerMode.Stock, thingDefName = AutomationKeys.Food, count = 300, countAllOnMap = true },
                        source = new SourceDef
                        {
                            selectorType = "animalsWild",
                            areaRef = AutomationAreaRef.None,
                            unforbidCorpses = true,
                            huntingResource = "meat"
                        },
                        action = new ActionDef { designationDefName = "Hunt", cleanup = CleanupPolicy.OwnOnly }
                    };

                case AutomationsTabKind.Forestry:
                    if (string.Equals(preset, "clear", StringComparison.OrdinalIgnoreCase))
                    {
                        return new PipelineRule
                        {
                            id = nextId,
                            name = "Area Clearing",
                            enabled = true,
                            intervalTicks = 15000,
                            limitPerPass = 20,
                            mapTile = mapTile,
                            sortMode = "distance",
                            trigger = new TriggerDef { mode = PipelineTriggerMode.Always, count = 0 },
                            source = new SourceDef { selectorType = "plantsClearArea", areaRef = AutomationAreaRef.Home },
                            action = new ActionDef { designationDefName = "CutPlant", cleanup = CleanupPolicy.OwnOnly }
                        };
                    }
                    return new PipelineRule
                    {
                        id = nextId,
                        name = "Wood Chopping",
                        enabled = true,
                        intervalTicks = 15000,
                        limitPerPass = 12,
                        mapTile = mapTile,
                        sortMode = "score",
                        trigger = new TriggerDef { mode = PipelineTriggerMode.Stock, thingDefName = AutomationKeys.Wood, count = 350, countAllOnMap = true },
                        source = new SourceDef { selectorType = "plantsMature", areaRef = AutomationAreaRef.Base, radiusCells = 35 },
                        action = new ActionDef { designationDefName = "CutPlant", cleanup = CleanupPolicy.OwnOnly }
                    };

                case AutomationsTabKind.Foraging:
                    return new PipelineRule
                    {
                        id = nextId,
                        name = "Foraging",
                        enabled = true,
                        intervalTicks = 15000,
                        limitPerPass = 12,
                        mapTile = mapTile,
                        sortMode = "score",
                        trigger = new TriggerDef { mode = PipelineTriggerMode.Stock, thingDefName = AutomationKeys.Food, count = 300, countAllOnMap = true },
                        source = new SourceDef { selectorType = "plantsHarvestable", areaRef = AutomationAreaRef.None, wildOnly = true, forceFullyMature = true },
                        action = new ActionDef { designationDefName = "HarvestPlant", cleanup = CleanupPolicy.OwnOnly }
                    };

                case AutomationsTabKind.Mining:
                    if (string.Equals(preset, "chunks", StringComparison.OrdinalIgnoreCase))
                    {
                        return new PipelineRule
                        {
                            id = nextId,
                            name = "Debris Hauling",
                            enabled = true,
                            intervalTicks = 15000,
                            limitPerPass = 15,
                            mapTile = mapTile,
                            sortMode = "distance",
                            trigger = new TriggerDef { mode = PipelineTriggerMode.Stock, thingDefName = "BlocksGranite", count = 200, countAllOnMap = true },
                            source = new SourceDef { selectorType = "stoneChunks", areaRef = AutomationAreaRef.None },
                            action = new ActionDef { designationDefName = "Haul", cleanup = CleanupPolicy.OwnOnly }
                        };
                    }
                    if (string.Equals(preset, "ruins", StringComparison.OrdinalIgnoreCase))
                    {
                        return new PipelineRule
                        {
                            id = nextId,
                            name = "Ruins Demolition",
                            enabled = true,
                            intervalTicks = 15000,
                            limitPerPass = 12,
                            mapTile = mapTile,
                            sortMode = "score",
                            trigger = new TriggerDef { mode = PipelineTriggerMode.Stock, thingDefName = "Steel", count = 300, countAllOnMap = true },
                            source = new SourceDef { selectorType = "deconstructRuins", areaRef = AutomationAreaRef.None, checkRoofSupport = true, checkRoomDivision = true },
                            action = new ActionDef { designationDefName = "Deconstruct", cleanup = CleanupPolicy.OwnOnly }
                        };
                    }
                    return new PipelineRule
                    {
                        id = nextId,
                        name = "Ore Mining",
                        enabled = true,
                        intervalTicks = 15000,
                        limitPerPass = 15,
                        mapTile = mapTile,
                        sortMode = "score",
                        trigger = new TriggerDef { mode = PipelineTriggerMode.Stock, thingDefName = "Steel", count = 300, countAllOnMap = true },
                        source = new SourceDef
                        {
                            selectorType = "oreVeins",
                            areaRef = AutomationAreaRef.None,
                            checkRoofSupport = true,
                            checkRoomDivision = true,
                            mineThickRoofs = true
                        },
                        action = new ActionDef { designationDefName = "Mine", cleanup = CleanupPolicy.OwnOnly }
                    };

                default:
                    return AutomationTemplates.CreateEmptyRule(nextId, mapTile);
            }
        }
    }
}
