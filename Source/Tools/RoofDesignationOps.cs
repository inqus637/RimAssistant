using System;
using System.Collections.Generic;

namespace RimAssistant.Tools
{
    public enum RoofCellStatus
    {
        Eligible,
        OutOfBounds,
        Fogged,
        AlreadyFlagged,
        AlreadyRoofed
    }

    public struct RoofCounts
    {
        public int Designated;
        public int SkippedAlready;
        public int SkippedFogged;
        public int SkippedOutOfBounds;
        public int SkippedRoofed;
        public int NoRoofHolder;
    }

    /// <summary>
    /// Pure BCL helper for classifying map cells for roof designation operations,
    /// aggregating result counters, and producing collapse warning notes.
    /// </summary>
    public static class RoofDesignationOps
    {
        public static RoofCellStatus ClassifyCell(bool inBounds, bool fogged, bool areaFlagSet, bool roofed)
        {
            if (!inBounds)
            {
                return RoofCellStatus.OutOfBounds;
            }

            if (fogged)
            {
                return RoofCellStatus.Fogged;
            }

            if (areaFlagSet)
            {
                return RoofCellStatus.AlreadyFlagged;
            }

            if (roofed)
            {
                return RoofCellStatus.AlreadyRoofed;
            }

            return RoofCellStatus.Eligible;
        }

        public static string RoofHolderWarning(int noRoofHolderCount)
        {
            if (noRoofHolderCount <= 0)
            {
                return null;
            }

            return $"{noRoofHolderCount} cells have no roof holder within collapse range; roof work may stall — build walls under/next to the roof first";
        }

        public static RoofCounts Count(IReadOnlyList<RoofCellStatus> statuses, IReadOnlyList<bool> noRoofHolderFlags = null)
        {
            var counts = new RoofCounts();
            if (statuses == null)
            {
                return counts;
            }

            for (int i = 0; i < statuses.Count; i++)
            {
                switch (statuses[i])
                {
                    case RoofCellStatus.Eligible:
                        counts.Designated++;
                        break;
                    case RoofCellStatus.AlreadyFlagged:
                        counts.SkippedAlready++;
                        break;
                    case RoofCellStatus.Fogged:
                        counts.SkippedFogged++;
                        break;
                    case RoofCellStatus.OutOfBounds:
                        counts.SkippedOutOfBounds++;
                        break;
                    case RoofCellStatus.AlreadyRoofed:
                        counts.SkippedRoofed++;
                        break;
                }
            }

            if (noRoofHolderFlags != null)
            {
                for (int i = 0; i < noRoofHolderFlags.Count; i++)
                {
                    if (noRoofHolderFlags[i])
                    {
                        counts.NoRoofHolder++;
                    }
                }
            }

            return counts;
        }

        public static void Accumulate(ref RoofCounts counts, RoofCellStatus status, bool noRoofHolder = false)
        {
            switch (status)
            {
                case RoofCellStatus.Eligible:
                    counts.Designated++;
                    if (noRoofHolder)
                    {
                        counts.NoRoofHolder++;
                    }
                    break;
                case RoofCellStatus.AlreadyFlagged:
                    counts.SkippedAlready++;
                    break;
                case RoofCellStatus.Fogged:
                    counts.SkippedFogged++;
                    break;
                case RoofCellStatus.OutOfBounds:
                    counts.SkippedOutOfBounds++;
                    break;
                case RoofCellStatus.AlreadyRoofed:
                    counts.SkippedRoofed++;
                    break;
            }
        }
    }
}
