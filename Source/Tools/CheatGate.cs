using System;
using System.Collections.Generic;
using System.Linq;

namespace RimAssistant.Tools
{
    /// <summary>
    /// Pure BCL gate helper for filtering tools against cheat authorization settings.
    /// Free of Verse, Newtonsoft, and RimWorld dependencies so it can be linked directly
    /// into isolated net8 test assemblies.
    /// </summary>
    public static class CheatGate
    {
        /// <summary>
        /// Filters a sequence of tool names based on cheat authorization.
        /// When cheats are disabled, any name matching a cheat tool (case-insensitive) is excluded.
        /// When cheats are enabled, all names are preserved.
        /// </summary>
        public static List<string> VisibleNames(IEnumerable<string> allNames, ICollection<string> cheatNames, bool cheatsEnabled)
        {
            if (allNames == null)
            {
                return new List<string>();
            }

            if (cheatsEnabled || cheatNames == null || cheatNames.Count == 0)
            {
                return allNames.ToList();
            }

            var cheatSet = cheatNames as HashSet<string>;
            if (cheatSet == null || cheatSet.Comparer != StringComparer.OrdinalIgnoreCase)
            {
                cheatSet = new HashSet<string>(cheatNames, StringComparer.OrdinalIgnoreCase);
            }

            return allNames.Where(n => !cheatSet.Contains(n)).ToList();
        }

        /// <summary>
        /// Checks whether a specific tool name is allowed under current cheat authorization.
        /// If cheats are enabled, all tools are allowed.
        /// If cheats are disabled, names present in cheatNames (case-insensitive) are rejected (return false),
        /// while all other names return true.
        /// </summary>
        public static bool IsAllowed(string name, ICollection<string> cheatNames, bool cheatsEnabled)
        {
            if (cheatsEnabled)
            {
                return true;
            }

            if (string.IsNullOrEmpty(name) || cheatNames == null || cheatNames.Count == 0)
            {
                return true;
            }

            var cheatSet = cheatNames as HashSet<string>;
            if (cheatSet != null && cheatSet.Comparer == StringComparer.OrdinalIgnoreCase)
            {
                return !cheatSet.Contains(name);
            }

            foreach (var cheat in cheatNames)
            {
                if (string.Equals(cheat, name, StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }

            return true;
        }
    }
}
