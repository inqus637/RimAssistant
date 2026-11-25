using System;
using System.Collections.Generic;

namespace RimAssistant.UI
{
    /// <summary>
    /// Value type representation of a map zone for UI button lists.
    /// Compatible with both net472 and net8.0 without System.ValueTuple dependencies.
    /// </summary>
    public struct ZoneLabelEntry
    {
        public int id;
        public string label;

        public ZoneLabelEntry(int id, string label)
        {
            this.id = id;
            this.label = label;
        }
    }

    /// <summary>
    /// Pure helper for preparing visible zone buttons in the Automations tab.
    /// Free of Verse dependencies for direct net8 unit testing.
    /// </summary>
    public static class ZoneLabelOps
    {
        public static List<ZoneLabelEntry> Snapshot(IEnumerable<ZoneLabelEntry> entries, int max = 4)
        {
            var result = new List<ZoneLabelEntry>();
            if (entries == null || max <= 0)
            {
                return result;
            }

            int count = 0;
            foreach (var entry in entries)
            {
                if (count >= max)
                {
                    break;
                }
                result.Add(entry);
                count++;
            }

            return result;
        }
    }
}
