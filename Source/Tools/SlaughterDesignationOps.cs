using System;
using System.Collections.Generic;

namespace RimAssistant.Tools
{
    public enum SlaughterTargetStatus
    {
        Eligible,
        SkipOutOfBounds,
        SkipNotPlayer,
        SkipNotAnimal,
        SkipHumanlike,
        SkipDrafted,
        SkipAlreadyDesignated
    }

    public struct SlaughterCounts
    {
        public int Designated;
        public int SkippedAlreadyDesignated;
        public int SkippedNotPlayer;
        public int SkippedNotAnimal;
        public int SkippedHumanlike;
        public int SkippedDrafted;
        public int SkippedOutOfBounds;
    }

    /// <summary>
    /// Pure BCL helper for classifying pawns for slaughter designation,
    /// counting outcomes, and providing hints for animal corpse butchering.
    /// </summary>
    public static class SlaughterDesignationOps
    {
        public const string ButcherCorpseHint = "use add_bill with work_table_def TableButcher and bill_def ButcherCorpseFlesh for corpses";

        public static SlaughterTargetStatus Classify(
            bool inBounds,
            bool isPlayerFaction,
            bool isAnimal,
            bool isHumanlike,
            bool drafted,
            bool alreadyDesignated)
        {
            if (!inBounds)
            {
                return SlaughterTargetStatus.SkipOutOfBounds;
            }

            if (!isPlayerFaction)
            {
                return SlaughterTargetStatus.SkipNotPlayer;
            }

            if (!isAnimal)
            {
                return SlaughterTargetStatus.SkipNotAnimal;
            }

            if (isHumanlike)
            {
                return SlaughterTargetStatus.SkipHumanlike;
            }

            if (drafted)
            {
                return SlaughterTargetStatus.SkipDrafted;
            }

            if (alreadyDesignated)
            {
                return SlaughterTargetStatus.SkipAlreadyDesignated;
            }

            return SlaughterTargetStatus.Eligible;
        }

        public static SlaughterCounts Count(IReadOnlyList<SlaughterTargetStatus> statuses)
        {
            var counts = new SlaughterCounts();
            if (statuses == null)
            {
                return counts;
            }

            for (int i = 0; i < statuses.Count; i++)
            {
                Accumulate(ref counts, statuses[i]);
            }

            return counts;
        }

        public static void Accumulate(ref SlaughterCounts counts, SlaughterTargetStatus status)
        {
            switch (status)
            {
                case SlaughterTargetStatus.Eligible:
                    counts.Designated++;
                    break;
                case SlaughterTargetStatus.SkipAlreadyDesignated:
                    counts.SkippedAlreadyDesignated++;
                    break;
                case SlaughterTargetStatus.SkipNotPlayer:
                    counts.SkippedNotPlayer++;
                    break;
                case SlaughterTargetStatus.SkipNotAnimal:
                    counts.SkippedNotAnimal++;
                    break;
                case SlaughterTargetStatus.SkipHumanlike:
                    counts.SkippedHumanlike++;
                    break;
                case SlaughterTargetStatus.SkipDrafted:
                    counts.SkippedDrafted++;
                    break;
                case SlaughterTargetStatus.SkipOutOfBounds:
                    counts.SkippedOutOfBounds++;
                    break;
            }
        }
    }
}
