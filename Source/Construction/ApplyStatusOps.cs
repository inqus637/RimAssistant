using System;

namespace RimAssistant.Construction
{
    public enum ApplyOutcome
    {
        PlanOnly,
        AlreadyPlanned,
        Planned,
        PartiallyPlanned,
        NothingPlanned
    }

    public static class ApplyStatusOps
    {
        public static ApplyOutcome DeriveApplyStatus(int alreadyPlannedCells, int totalTargetCells, int totalPlaced, int blockedCount)
        {
            if (alreadyPlannedCells > 0 && totalTargetCells > 0 && alreadyPlannedCells == totalTargetCells && blockedCount == 0)
            {
                return ApplyOutcome.AlreadyPlanned;
            }

            if (totalPlaced == 0)
            {
                return ApplyOutcome.NothingPlanned;
            }

            if (blockedCount > 0)
            {
                return ApplyOutcome.PartiallyPlanned;
            }

            return ApplyOutcome.Planned;
        }

        public static bool IsSuccessOutcome(ApplyOutcome o) => o != ApplyOutcome.NothingPlanned;

        public static string ToStatus(ApplyOutcome o)
        {
            switch (o)
            {
                case ApplyOutcome.PlanOnly:
                    return "plan_only";
                case ApplyOutcome.AlreadyPlanned:
                    return "already_planned";
                case ApplyOutcome.Planned:
                    return "planned";
                case ApplyOutcome.PartiallyPlanned:
                    return "partially_planned";
                case ApplyOutcome.NothingPlanned:
                    return "nothing_planned";
                default:
                    return "planned";
            }
        }
    }
}
