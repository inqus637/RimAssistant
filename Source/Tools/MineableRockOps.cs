namespace RimAssistant.Tools
{
    /// <summary>
    /// Pure BCL helper for identifying mineable ore vs plain natural rock.
    /// In RimWorld, RockBase gives mineable=true and category=Building for all natural rocks
    /// (BuildingNaturalBase), so checking def.mineable and category alone incorrectly classifies
    /// all stone/rock walls as ore. True ores have def.building.isResourceRock == true, or their
    /// defName matches known ore naming conventions.
    /// </summary>
    public static class MineableRockOps
    {
        /// <summary>
        /// Determines whether a thing def represents a genuine mineable ore deposit rather than plain natural rock.
        /// </summary>
        public static bool IsMineableOre(bool mineable, bool isBuildingCategory, bool isResourceRock, string defName)
        {
            return mineable && isBuildingCategory && (isResourceRock || TerrainSurveyOps.IsOreDefName(defName));
        }
    }
}
