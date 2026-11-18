using System;
using System.Collections.Generic;
using System.Linq;

#if !NET5_0_OR_GREATER
namespace System.Runtime.CompilerServices
{
    internal static class IsExternalInit { }
}
#endif

namespace RimAssistant.Tools
{
    /// <summary>
    /// Represents a standard operating procedure topic and its brief summary.
    /// </summary>
    public sealed record KnowledgeTopic(string Name, string OneLine);

    /// <summary>
    /// Pure BCL catalog of built-in standard operating procedure (SoP) playbooks.
    /// Completely decoupled from RimWorld/Verse.
    /// </summary>
    public static class KnowledgeCatalog
    {
        /// <summary>
        /// Built-in playbook topics in alphabetical order.
        /// </summary>
        public static IReadOnlyList<KnowledgeTopic> Topics { get; } = new List<KnowledgeTopic>
        {
            new KnowledgeTopic("construction_playbook", "Colony layout stages, room sizing, materials, and build rules"),
            new KnowledgeTopic("defense_setup", "Combat protocol: pre-raid gear, cover, drafting, post-raid undraft"),
            new KnowledgeTopic("farming_playbook", "Soil patch selection, crop choices, plot sizing, blight and frost response"),
            new KnowledgeTopic("food_security", "Food alerts, day-1 foraging, hunt weapon gate, butchery and meal targets"),
            new KnowledgeTopic("loadout_playbook", "Weapons, climate apparel, armor meta, trait checks, and bounded gear bills"),
            new KnowledgeTopic("power_setup", "Roofed batteries, wind/solar reliability, surplus check, blackout triage"),
            new KnowledgeTopic("production_chain", "Bill deduplication, target vs forever modes, baseline stone/meal/apparel limits"),
            new KnowledgeTopic("research_path", "Continuous research priority order from Electricity to Microelectronics"),
            new KnowledgeTopic("survival_checklist", "Emergency triage order and avoiding read-tool spam"),
            new KnowledgeTopic("winter_prep", "Winter checklist: food buffer, parkas/tuques, heating/vents, winter power")
        }.AsReadOnly();

        /// <summary>
        /// Checks if a topic is known (case-insensitive, trims whitespace).
        /// </summary>
        public static bool IsKnown(string topic)
        {
            if (string.IsNullOrWhiteSpace(topic))
            {
                return false;
            }

            string trimmed = topic.Trim();
            foreach (var t in Topics)
            {
                if (string.Equals(t.Name, trimmed, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Returns customText if non-empty after trim, otherwise falls back to embeddedText. Null-safe.
        /// </summary>
        public static string Resolve(string customText, string embeddedText)
        {
            if (!string.IsNullOrWhiteSpace(customText))
            {
                return customText;
            }
            return embeddedText;
        }
    }
}
