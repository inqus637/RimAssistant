using System;

namespace RimAssistant.Automations
{
    /// <summary>
    /// Pure trigger/source key vocabulary for automation rules (no Verse — compiled into
    /// the unit-test project, so production defaults and their tests share one source).
    /// <para>
    /// Fact-check RimWorld 1.6.4871, read-only Core defs under
    /// /mnt/storag/SteamLibrary/steamapps/common/RimWorld/Data/Core/Defs:
    /// </para>
    /// <list>
    /// <item>NO ThingDef with defName "Meal" exists anywhere in Core. Food ThingDefs are
    /// MealSurvivalPack, MealNutrientPaste, MealSimple, MealFine, MealFine_Veg, MealFine_Meat,
    /// MealLavish, MealLavish_Veg, MealLavish_Meat, Kibble, Pemmican
    /// (ThingDefs_Items/Items_Food.xml) plus raw crops (ThingDefs_Items/Items_Resource_RawPlant.xml).</item>
    /// <item>NO ThingDef "Food" exists either: the single <c>&lt;defName&gt;Food&lt;/defName&gt;</c>
    /// in Core is a NeedDef (NeedDefs/Needs.xml). So "Food" is never resolvable through
    /// DefDatabase&lt;ThingDef&gt; and must stay a VIRTUAL aggregate stock key.</item>
    /// </list>
    /// The virtual "Food" key means "aggregate of every ingestible non-rotten non-plant thing
    /// on the map" and is counted by <see cref="GoalOps.CountFood"/> (entry point:
    /// <see cref="IsVirtualFoodKey"/> / <see cref="GoalOps.IsFoodResource"/>).
    /// </summary>
    public static class AutomationKeys
    {
        /// <summary>Virtual aggregate food-stock key (not a ThingDef — see class docs).</summary>
        public const string Food = "Food";

        /// <summary>Real wood ThingDef (ThingDefs_Items/Items_Resource_Stuff.xml).</summary>
        public const string Wood = "WoodLog";

        /// <summary>
        /// Dead key shipped in pre-fix defaults, templates and v0 migration. RimWorld has no
        /// such ThingDef, so <c>DefDatabase&lt;ThingDef&gt;.GetNamedSilentFail("Meal")</c> is null
        /// and the stock counter stayed 0. Kept only so saved rules get repaired on load.
        /// </summary>
        public const string LegacyMeal = "Meal";

        /// <summary>True when the key is the virtual aggregate food key (trimmed, case-sensitive).</summary>
        public static bool IsVirtualFoodKey(string key)
        {
            return key != null && string.Equals(key.Trim(), Food, StringComparison.Ordinal);
        }

        /// <summary>
        /// Normalizes a stored trigger key: trims it and repairs the legacy "Meal" key to the
        /// virtual "Food" key. Any other name is returned unchanged (it is a real ThingDef
        /// defName chosen by the player or the agent).
        /// </summary>
        public static string NormalizeTriggerKey(string key)
        {
            if (string.IsNullOrWhiteSpace(key))
            {
                return null;
            }

            string trimmed = key.Trim();
            if (string.Equals(trimmed, LegacyMeal, StringComparison.OrdinalIgnoreCase))
            {
                return Food;
            }

            return trimmed;
        }
    }
}
