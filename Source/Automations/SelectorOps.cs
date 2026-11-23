using System;
using System.Collections.Generic;

namespace RimAssistant.Automations
{
    /// <summary>
    /// Pure BCL predicates and helper routines for automation selectors and actions.
    /// Has no Verse or RimWorld dependencies so it can be directly tested under net8.0.
    /// </summary>
    public static class SelectorOps
    {
        public static readonly string[] AllowedActions =
        {
            "CutPlant", "HarvestPlant", "Mine", "Haul", "Deconstruct", "Monitor", "Hunt"
        };

        public static readonly string[] KnownSelectors =
        {
            "plantsHarvestable", "plantsMature", "plantsClearArea", "zoneEmptyCells",
            "oreVeins", "stoneChunks", "deconstructRuins", "animalsWild"
        };

        public static bool IsAllowedAction(string actionName)
        {
            if (string.IsNullOrWhiteSpace(actionName))
            {
                return false;
            }

            for (int i = 0; i < AllowedActions.Length; i++)
            {
                if (string.Equals(AllowedActions[i], actionName.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Pure mapping of action name to canonical designation def name.
        /// Monitor produces no designation (null).
        /// Unknown actions or null/empty strings produce null.
        /// </summary>
        public static string DesignationNameForAction(string action)
        {
            if (string.IsNullOrWhiteSpace(action))
            {
                return null;
            }

            string trimmed = action.Trim();
            if (string.Equals(trimmed, "CutPlant", StringComparison.OrdinalIgnoreCase))
            {
                return "CutPlant";
            }

            if (string.Equals(trimmed, "HarvestPlant", StringComparison.OrdinalIgnoreCase))
            {
                return "HarvestPlant";
            }

            if (string.Equals(trimmed, "Mine", StringComparison.OrdinalIgnoreCase))
            {
                return "Mine";
            }

            if (string.Equals(trimmed, "Haul", StringComparison.OrdinalIgnoreCase))
            {
                return "Haul";
            }

            if (string.Equals(trimmed, "Deconstruct", StringComparison.OrdinalIgnoreCase))
            {
                return "Deconstruct";
            }

            if (string.Equals(trimmed, "Hunt", StringComparison.OrdinalIgnoreCase))
            {
                return "Hunt";
            }

            if (string.Equals(trimmed, "Monitor", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            return null;
        }

        /// <summary>
        /// Alias for <see cref="DesignationNameForAction(string)"/>.
        /// </summary>
        public static string DesignationDefNameForAction(string action)
        {
            return DesignationNameForAction(action);
        }

        /// <summary>
        /// Pure helper that deduces designation name strictly from rule's action.
        /// Ignores selectorType completely to avoid mismatched designation cleanup.
        /// </summary>
        public static string DesignationDefNameForRule(PipelineRule rule)
        {
            return DesignationDefNameForAction(rule?.action?.designationDefName);
        }

        public static bool IsKnownSelector(string selectorType)
        {
            if (string.IsNullOrWhiteSpace(selectorType))
            {
                return false;
            }

            for (int i = 0; i < KnownSelectors.Length; i++)
            {
                if (string.Equals(KnownSelectors[i], selectorType.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>v0 Wood predicate: plant must be mature and yield > 1.</summary>
        public static bool IsMaturePlant(bool mature, int yieldNow)
        {
            return mature && yieldNow > 1;
        }

        /// <summary>
        /// v0 Food/Harvest predicate:
        /// when wildOnly is true: plant must be harvestable, yield > 1, and wild;
        /// when wildOnly is false: plant must be harvestable and yield > 0.
        /// </summary>
        public static bool IsHarvestablePlant(bool harvestableNow, int yieldNow, bool isWild, bool wildOnly)
        {
            if (!harvestableNow)
            {
                return false;
            }

            if (wildOnly)
            {
                return yieldNow > 1 && isWild;
            }

            return yieldNow > 0;
        }

        public static bool MatchesDefNames(string defName, IEnumerable<string> defNamesFilter)
        {
            if (defNamesFilter == null)
            {
                return true;
            }

            bool hasFilter = false;
            foreach (string filter in defNamesFilter)
            {
                if (string.IsNullOrWhiteSpace(filter))
                {
                    continue;
                }

                hasFilter = true;
                if (string.Equals(filter.Trim(), defName, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return !hasFilter;
        }

        public static bool IsOreDefName(string defName)
        {
            if (string.IsNullOrEmpty(defName))
            {
                return false;
            }

            return defName.IndexOf("Ore", StringComparison.OrdinalIgnoreCase) >= 0
                || defName.IndexOf("DeepCore", StringComparison.OrdinalIgnoreCase) >= 0
                || defName.StartsWith("Mineable", StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsOreDeposit(bool resourceDeposit, IEnumerable<string> defNamesFilter, string defName = null)
        {
            if (!resourceDeposit)
            {
                return false;
            }

            return MatchesDefNames(defName, defNamesFilter);
        }

        public static bool IsOreCandidate(bool isMineableBuilding, bool isResourceRockOrOre, string defName, IEnumerable<string> defNamesFilter)
        {
            if (!isMineableBuilding || !isResourceRockOrOre)
            {
                return false;
            }

            return MatchesDefNames(defName, defNamesFilter);
        }

        /// <summary>
        /// Calculates danger multiplier for hunting targets based on predator status and manhunter chance:
        /// (1.0 + Math.Max(0.0, manhunterOnDamageChance)) * (predator ? 1.5 : 1.0).
        /// </summary>
        public static double HuntDangerWeight(bool predator, double manhunterOnDamageChance)
        {
            return (1.0 + Math.Max(0.0, manhunterOnDamageChance)) * (predator ? 1.5 : 1.0);
        }

        /// <summary>
        /// Wild animal candidate predicate for hunting.
        /// When skipAggressive is true, filters out dangerous animals (dangerWeight &gt; 1.0).
        /// </summary>
        public static bool IsWildAnimalCandidate(bool isAnimal, bool wild, bool adult, double dangerWeight, bool skipAggressive)
        {
            return isAnimal && wild && adult && (!skipAggressive || dangerWeight <= 1.0);
        }

        /// <summary>
        /// Pure predicate for wild animal corpses on the map:
        /// true only if isCorpseDef && isAnimal && wild && !forbidden && dead.
        /// </summary>
        public static bool IsWildAnimalCorpse(bool isCorpseDef, bool isAnimal, bool wild, bool forbidden, bool dead)
        {
            return isCorpseDef && isAnimal && wild && !forbidden && dead;
        }

        public static bool IsWithinBaseRadius(int dx, int dz, int radiusCells)
        {
            if (radiusCells < 0)
            {
                return false;
            }

            return Math.Max(Math.Abs(dx), Math.Abs(dz)) <= radiusCells;
        }

        public static (int x, int z) BaseCenterFromBounds(int minX, int minZ, int maxX, int maxZ)
        {
            return ((minX + maxX) / 2, (minZ + maxZ) / 2);
        }

        /// <summary>
        /// Pure predicate determining whether cell enumeration should expand to the entire map.
        /// When a specific zone was requested (areaRef == Zone), it must NEVER fall back to whole map,
        /// even if the zone is missing/deleted, preventing unintended whole-map operations.
        /// Explicit whole-map is only permitted when areaRef == None.
        /// </summary>
        public static bool ShouldFallbackToWholeMap(AutomationAreaRef areaRef, bool zoneFound)
        {
            if (areaRef == AutomationAreaRef.Zone || areaRef == AutomationAreaRef.Area)
            {
                return false;
            }

            if (areaRef == AutomationAreaRef.Home || areaRef == AutomationAreaRef.Base)
            {
                return false;
            }

            return areaRef == AutomationAreaRef.None;
        }

        public static string FormatZoneMissingLog(int zoneId)
        {
            return " · zone #" + zoneId + " not found (zone_missing)";
        }

        public static string FormatAreaMissingLog(string areaLabel)
        {
            return " · area '" + (areaLabel ?? string.Empty) + "' not found (area_missing)";
        }

        public static string CategoryForSelector(string selectorType)
        {
            if (string.IsNullOrWhiteSpace(selectorType))
            {
                return "other";
            }

            string s = selectorType.Trim();
            if (string.Equals(s, "animalsWild", StringComparison.OrdinalIgnoreCase))
            {
                return "hunting";
            }

            if (string.Equals(s, "plantsHarvestable", StringComparison.OrdinalIgnoreCase))
            {
                return "foraging";
            }

            if (string.Equals(s, "plantsMature", StringComparison.OrdinalIgnoreCase)
                || string.Equals(s, "plantsClearArea", StringComparison.OrdinalIgnoreCase))
            {
                return "forestry";
            }

            if (string.Equals(s, "oreVeins", StringComparison.OrdinalIgnoreCase)
                || string.Equals(s, "stoneChunks", StringComparison.OrdinalIgnoreCase)
                || string.Equals(s, "deconstructRuins", StringComparison.OrdinalIgnoreCase))
            {
                return "mining";
            }

            return "other";
        }
    }
}
