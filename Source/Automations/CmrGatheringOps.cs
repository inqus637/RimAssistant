using System;
using System.Collections.Generic;

namespace RimAssistant.Automations
{
    /// <summary>
    /// Pure BCL gathering, safety, yield, and designation-reduction algorithms
    /// adapted from Colony Manager Redux (MIT) for RimAssistant's zero-TPS engine.
    /// Has no Verse/RimWorld/UnityEngine dependencies so it runs directly under net8.0 tests.
    /// </summary>
    public static class CmrGatheringOps
    {
        public const int DefaultRoofSupportSpacing = 5;

        // ------------------------------------------------------------------ Areas

        public static bool ApplyAreaInvert(bool inArea, bool invert)
        {
            return invert ? !inArea : inArea;
        }

        // ------------------------------------------------------------------ Forestry & Foraging

        /// <summary>
        /// CMR Utilities_Plants.IsValidForestryPlant:
        /// Any plant def is valid when clearing an area; otherwise only wood-yielding plants
        /// (harvestTag == "Wood" or harvestedThingDef == WoodLog) with positive yield.
        /// </summary>
        public static bool IsValidForestryPlantDef(
            bool clearArea,
            string harvestTag,
            bool harvestsWoodLog,
            float harvestYield)
        {
            if (clearArea)
            {
                return true;
            }

            bool woodSource = string.Equals(harvestTag, "Wood", StringComparison.Ordinal) || harvestsWoodLog;
            return woodSource && harvestYield > 0f;
        }

        /// <summary>
        /// Forestry logging candidate check: supports CMR AllowSaplings option.
        /// </summary>
        public static bool IsForestryLoggingCandidate(bool allowSaplings, bool mature, int yieldNow)
        {
            if (yieldNow <= 1)
            {
                return false;
            }

            return allowSaplings || mature;
        }

        /// <summary>
        /// CMR ManagerJob_Forestry.ShouldPlanClearCut:
        /// A cell is cut only when it has a plant with no designation, whose def is allowed,
        /// and that is neither in a plant-growing zone nor in a plant grower.
        /// </summary>
        public static bool ShouldPlanClearCut(
            bool hasPlant,
            bool alreadyDesignated,
            bool defAllowed,
            bool inGrowZone,
            bool hasPlantGrower)
        {
            return hasPlant && !alreadyDesignated && defAllowed && !inGrowZone && !hasPlantGrower;
        }

        /// <summary>
        /// CMR ManagerJob_Foraging candidate check:
        /// Supports ForceFullyMature (waits for Mature stage) and wildOnly.
        /// </summary>
        public static bool IsForagingCandidate(
            bool harvestableNow,
            int yieldNow,
            bool mature,
            bool forceFullyMature,
            bool isWild,
            bool wildOnly)
        {
            if (!harvestableNow)
            {
                return false;
            }

            if (forceFullyMature && !mature)
            {
                return false;
            }

            if (wildOnly)
            {
                return yieldNow > 1 && isWild;
            }

            return yieldNow > 0;
        }

        /// <summary>
        /// CMR Utilities_Plants.ComputeReduceCount:
        /// Given yields of existing designations in removal order (worst yield/distance first),
        /// returns how many leading designations can be removed while keeping count >= targetCount
        /// (or while total designation count exceeds maxDesignations).
        /// </summary>
        public static int ComputeReduceCount(
            int startingCount,
            IReadOnlyList<int> sortedYields,
            int startingDesignationCount,
            int targetCount,
            int maxDesignations = int.MaxValue)
        {
            if (sortedYields == null || sortedYields.Count == 0)
            {
                return 0;
            }

            int count = startingCount;
            int designationCount = startingDesignationCount;
            int removeCount = 0;

            for (; removeCount < sortedYields.Count; removeCount++)
            {
                int y = Math.Max(0, sortedYields[removeCount]);
                count -= y;
                bool stillMeetsTarget = targetCount > 0 && count >= targetCount;
                bool overCap = maxDesignations > 0 && designationCount > maxDesignations;

                if (!stillMeetsTarget && !overCap)
                {
                    break;
                }

                designationCount--;
            }

            return removeCount;
        }

        /// <summary>
        /// CMR Utilities_Plants.ComputeNumberToDesignate:
        /// Given yields in designation priority order, returns how many leading candidates
        /// should be designated to reach targetCount without exceeding maxDesignations.
        /// </summary>
        public static int ComputeNumberToDesignate(
            int startingCount,
            IReadOnlyList<int> sortedYields,
            int startingDesignationCount,
            int targetCount,
            int maxDesignations = int.MaxValue)
        {
            if (sortedYields == null || sortedYields.Count == 0)
            {
                return 0;
            }

            int count = startingCount;
            int designationCount = startingDesignationCount;
            int designateCount = 0;

            for (; designateCount < sortedYields.Count; designateCount++)
            {
                bool targetMet = targetCount > 0 && count >= targetCount;
                bool atCap = maxDesignations > 0 && designationCount >= maxDesignations;
                if (targetMet || atCap)
                {
                    break;
                }

                count += Math.Max(0, sortedYields[designateCount]);
                designationCount++;
            }

            return designateCount;
        }

        // ------------------------------------------------------------------ Hunting

        /// <summary>
        /// Estimates meat or leather yield from RimWorld MeatAmount / LeatherAmount stats.
        /// Falls back to 1 when stats are non-positive so progress math never stalls.
        /// </summary>
        public static int EstimateAnimalYield(double meatAmount, double leatherAmount, string huntingResource)
        {
            bool leather = string.Equals(huntingResource?.Trim(), "leather", StringComparison.OrdinalIgnoreCase);
            int raw = (int)Math.Floor(leather ? leatherAmount : meatAmount);
            return raw > 0 ? raw : 1;
        }

        /// <summary>
        /// CMR ManagerJob_Hunting.ShouldUnforbidCorpse:
        /// Unforbidding disallowed animal corpses is gated separately from humanlike corpses
        /// so enabling "unforbid all animals" never sweeps up human corpses.
        /// </summary>
        public static bool ShouldUnforbidCorpse(
            bool unforbidAllCorpses,
            bool unforbidHumanCorpses,
            bool isAllowedAnimal,
            bool isHumanlike)
        {
            return (unforbidAllCorpses || isAllowedAnimal) && (unforbidHumanCorpses || !isHumanlike);
        }

        public static bool CanUnforbidCorpse(
            bool inAnyStorage,
            bool forbidden,
            bool fresh,
            bool unforbidAllCorpses,
            bool unforbidHumanCorpses,
            bool isAllowedAnimal,
            bool isHumanlike)
        {
            if (inAnyStorage || !forbidden || !fresh)
            {
                return false;
            }

            return ShouldUnforbidCorpse(unforbidAllCorpses, unforbidHumanCorpses, isAllowedAnimal, isHumanlike);
        }

        // ------------------------------------------------------------------ Mining & Resources

        /// <summary>
        /// CMR ManagerJob_Mining.IsARoofSupport_Basic:
        /// Leaves a regular grid of rock pillars every <paramref name="spacing"/> cells.
        /// </summary>
        public static bool IsRoofSupportBasic(int x, int z, int spacing = DefaultRoofSupportSpacing)
        {
            if (spacing <= 0)
            {
                return false;
            }

            int mx = ((x % spacing) + spacing) % spacing;
            int mz = ((z % spacing) + spacing) % spacing;
            return mx == 0 && mz == 0;
        }

        /// <summary>
        /// CMR ManagerJob_Mining.WouldCollapse:
        /// A roofed cell collapses when no cell within roof support radius holds roof.
        /// </summary>
        public static bool WouldCollapse(bool targetRoofed, IEnumerable<bool> nearbyCellsHoldRoof)
        {
            if (!targetRoofed)
            {
                return false;
            }

            if (nearbyCellsHoldRoof == null)
            {
                return true;
            }

            foreach (bool holds in nearbyCellsHoldRoof)
            {
                if (holds)
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// CMR ManagerJob_Mining.IsAllowedToMineRoof:
        /// Null roofIsThick means no roof (always allowed).
        /// </summary>
        public static bool IsAllowedToMineRoof(bool mineThickRoofs, bool? roofIsThick)
        {
            return mineThickRoofs || roofIsThick != true;
        }

        /// <summary>
        /// CMR ManagerJob_Mining.CalculateMineralYield.
        /// </summary>
        public static int CalculateMineralYield(
            bool isChunk,
            int chunkProductCount,
            float dropChance,
            float mineableYield,
            float mineYieldFactor,
            bool counted)
        {
            if (dropChance <= 0f)
            {
                return 0;
            }

            if (isChunk)
            {
                return counted ? Math.Max(0, (int)(chunkProductCount * dropChance)) : 0;
            }

            return counted ? Math.Max(0, (int)(mineableYield * mineYieldFactor * dropChance)) : 0;
        }

        public static bool ShouldSkipAncientDanger(
            bool centerCellFogged,
            bool deconstructWhenFogged,
            bool containsCell)
        {
            if (deconstructWhenFogged || !centerCellFogged)
            {
                return false;
            }

            return containsCell;
        }

        public static bool ShouldEnableDrills(bool controlDeepDrills, int stockTotal, int targetCount)
        {
            if (!controlDeepDrills)
            {
                return false;
            }

            return targetCount <= 0 || stockTotal < targetCount;
        }
    }
}
