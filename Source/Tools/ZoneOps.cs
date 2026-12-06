using System;
using System.Collections.Generic;

namespace RimAssistant.Tools
{
    /// <summary>
    /// Pure (BCL-only, no Verse/RimWorld) contract for zone bookkeeping operations —
    /// porting vanilla RimWorld 1.6 invariants into a testable form.
    /// Prod code must follow the same order: <c>ZoneManager.RegisterZone</c> -&gt;
    /// <c>Zone.AddCell</c> (zoneGrid + MapMeshDirty + <c>SlotGroup.Notify_AddedCell</c>) on creation
    /// and <c>Zone.Delete(playSound: false)</c> (cell-by-cell <c>RemoveCell</c> -&gt;
    /// <c>ClearZoneGridCell</c> + <c>SlotGroup.Notify_LostCell</c> + auto-<c>Deregister</c>) on deletion.
    /// Direct edits of <c>allZones</c>/<c>zoneGrid</c>/<c>groupGrid</c> are forbidden
    /// (gate <c>ZoneTeardownGuardTests</c>).
    /// </summary>
    public static class ZoneOps
    {
        public sealed class ZoneCellPlan
        {
            public List<(int X, int Z)> Cells;      // cells that can actually be given to the new zone
            public int SkippedIncompatible;         // the cell is occupied by a thing with def.CanOverlapZones == false
            public int SkippedInOtherZone;          // the cell already belongs to another zone (vanilla ZoneAt(c) != null)
            public string EmptyReason;              // null if Cells is not empty
        }

        public static ZoneCellPlan BuildZoneCellPlan(
            IReadOnlyList<(int X, int Z)> rectCells,
            Func<(int X, int Z), bool> zoneIncompatibleAt,
            Func<(int X, int Z), bool> ownedByOtherZoneAt)
        {
            var plan = new ZoneCellPlan
            {
                Cells = new List<(int X, int Z)>()
            };

            if (rectCells == null || rectCells.Count == 0)
            {
                plan.EmptyReason = "empty_rect";
                return plan;
            }

            for (int i = 0; i < rectCells.Count; i++)
            {
                var c = rectCells[i];
                if (ownedByOtherZoneAt != null && ownedByOtherZoneAt(c))
                {
                    plan.SkippedInOtherZone++;
                }
                else if (zoneIncompatibleAt != null && zoneIncompatibleAt(c))
                {
                    plan.SkippedIncompatible++;
                }
                else
                {
                    plan.Cells.Add(c);
                }
            }

            if (plan.Cells.Count > 0)
            {
                plan.EmptyReason = null;
            }
            else if (plan.SkippedIncompatible > 0)
            {
                plan.EmptyReason = "incompatible";
            }
            else
            {
                plan.EmptyReason = "in_other_zone";
            }

            return plan;
        }

        public static int[] DeleteDetachOrder(int cellCount)
        {
            if (cellCount <= 0)
            {
                return new int[0];
            }

            var order = new int[cellCount];
            for (int i = 0; i < cellCount; i++)
            {
                order[i] = cellCount - 1 - i;
            }
            return order;
        }

        public static IReadOnlyList<string> TeardownViolations(int cellsLeftInZone, bool stillRegisteredInZoneManager, bool stillHaulDestinationOnMap)
        {
            var violations = new List<string>();
            if (cellsLeftInZone != 0)
            {
                violations.Add($"zone.cells still has {cellsLeftInZone} cells after delete");
            }
            if (stillRegisteredInZoneManager)
            {
                violations.Add("zone still registered in zoneManager.allZones");
            }
            if (stillHaulDestinationOnMap)
            {
                violations.Add("zone still registered as map haul destination");
            }
            return violations;
        }
    }
}
