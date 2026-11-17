using System;

namespace RimAssistant.Construction
{
    public static class PlacementIdempotence
    {
        public const string StateFree = "free";
        public const string StatePlayerBlueprint = "player_blueprint";
        public const string StatePlayerFrame = "player_frame";
        public const string StateBuilt = "built";
        public const string StateOtherFaction = "other_faction";

        public static string Classify(bool inBounds, bool hasPlayerBlueprint, bool hasPlayerFrame, bool hasBuiltEdifice, bool hasOtherFactionEdifice)
        {
            if (!inBounds)
            {
                return StateFree;
            }

            if (hasPlayerBlueprint)
            {
                return StatePlayerBlueprint;
            }

            if (hasPlayerFrame)
            {
                return StatePlayerFrame;
            }

            if (hasBuiltEdifice)
            {
                return StateBuilt;
            }

            if (hasOtherFactionEdifice)
            {
                return StateOtherFaction;
            }

            return StateFree;
        }

        public static bool ShouldSkip(string state)
        {
            return string.Equals(state, StatePlayerBlueprint, StringComparison.Ordinal) ||
                   string.Equals(state, StatePlayerFrame, StringComparison.Ordinal) ||
                   string.Equals(state, StateBuilt, StringComparison.Ordinal);
        }

        public static string SkipNote(int skipped, int total)
        {
            return $"{skipped} of {total} cells already have a blueprint or build: skipped (skipped_already_planned)";
        }
    }
}
