using System;
using System.Collections.Generic;
using System.Linq;

namespace RimAssistant.Tools
{
    /// <summary>
    /// Pure helper for filtering work priority dictionaries without Verse dependencies.
    /// </summary>
    public static class WorkPriorityFilterOps
    {
        /// <summary>
        /// Filters a dictionary of raw work priorities by defName.
        /// When manual priorities are enabled (enabled = true), only non-default (val != 3) priorities are returned.
        /// When manual priorities are disabled (enabled = false), only active (val != 0) priorities are returned.
        /// Output keys are ordered with StringComparer.Ordinal for stable output.
        /// </summary>
        public static Dictionary<string, int> Filter(IDictionary<string, int> rawByDefName, bool enabled)
        {
            var result = new Dictionary<string, int>(StringComparer.Ordinal);
            if (rawByDefName == null)
            {
                return result;
            }

            foreach (var kvp in rawByDefName.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            {
                if (enabled)
                {
                    if (kvp.Value != 3)
                    {
                        result[kvp.Key] = kvp.Value;
                    }
                }
                else
                {
                    if (kvp.Value != 0)
                    {
                        result[kvp.Key] = kvp.Value;
                    }
                }
            }

            return result;
        }

        /// <summary>
        /// Returns defNames of active work types (value != 0), sorted by StringComparer.Ordinal.
        /// Game semantics: In off-mode (!Find.PlaySettings.useWorkPriorities), Pawn_WorkSettings.GetPriority
        /// returns 3 for any active work type and 0 for inactive work types.
        /// Null-safe: returns empty list if raw is null or empty.
        /// </summary>
        public static List<string> ActiveDefNames(IDictionary<string, int> raw)
        {
            var list = new List<string>();
            if (raw == null)
            {
                return list;
            }

            foreach (var kvp in raw.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            {
                if (kvp.Value != 0)
                {
                    list.Add(kvp.Key);
                }
            }

            return list;
        }

        /// <summary>
        /// Returns a dictionary mapping active work type defNames (value != 0) to null, sorted by StringComparer.Ordinal.
        /// Game semantics: In off-mode (!Find.PlaySettings.useWorkPriorities), Pawn_WorkSettings.GetPriority
        /// returns 3 for any active work type and 0 for inactive work types.
        /// Serialized to JSON as null (nil), conveying active status without numeric manual levels.
        /// Null-safe: returns empty dictionary if raw is null or empty.
        /// </summary>
        public static Dictionary<string, int?> ActiveAsNullable(IDictionary<string, int> raw)
        {
            var dict = new Dictionary<string, int?>(StringComparer.Ordinal);
            if (raw == null)
            {
                return dict;
            }

            foreach (var kvp in raw.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            {
                if (kvp.Value != 0)
                {
                    dict[kvp.Key] = null;
                }
            }

            return dict;
        }
    }
}
