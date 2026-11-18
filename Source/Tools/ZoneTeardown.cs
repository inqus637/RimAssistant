using System;
using System.Collections.Generic;
using RimWorld;
using Verse;

namespace RimAssistant.Tools
{
    /// <summary>
    /// The only allowed zone deletion point in the project.
    ///
    /// Why you must not call <c>map.zoneManager.DeregisterZone(zone)</c> directly (P0 2026-11-06):
    /// per RimWorld 1.6 decompilation <c>Verse.ZoneManager.DeregisterZone</c> only does
    /// <c>allZones.Remove(z); z.PostDeregister();</c> (+ deselect) and does NOT touch
    /// <c>zoneGrid</c> — it is cleaned exclusively by <c>Verse.Zone.RemoveCell</c> via
    /// <c>zoneManager.ClearZoneGridCell(c)</c>. After a direct deregister <c>map.zoneGrid</c>
    /// keeps pointing at the dead zone and <c>zone.cells</c> stays populated, and vanilla
    /// <c>RimWorld.StoreUtility.TryFindBestBetterStorageFor</c>
    /// (<c>foundCell2.GetSlotGroup(map).Settings.Priority</c>) falls into an endless
    /// NullReferenceException storm in <c>ListerHaulables</c>/<c>WorkGiver_HaulGeneral</c>.
    ///
    /// The vanilla path is <c>Verse.Zone.Delete(bool playSound)</c>:
    /// <c>while (cells.Count &gt; 0) RemoveCell(cells[cells.Count - 1]);</c>, where
    /// <c>Zone_Stockpile.RemoveCell</c> = <c>base.RemoveCell(c)</c> (zoneGrid + MapMeshDirty)
    /// + <c>slotGroup.Notify_LostCell(c)</c> (<c>HaulDestinationManager.ClearCellFor</c> +
    /// <c>listerHaulables/listerMergeables.RecalcAllInCell</c>), then automatic
    /// <c>Deregister()</c> at <c>cells.Count == 0</c> and <c>Find.Selector.Deselect(this)</c>.
    /// </summary>
    public static class ZoneTeardown
    {
        public sealed class Result
        {
            public int CellsRemoved;
            public bool GridCleared;              // ZoneAt(c) == null for all removed cells
            public bool SlotGridCleared;          // map.haulDestinationManager.SlotGroupAt(c) == null for all removed cells
            public bool HaulDestinationRemoved;   // the zone is no longer in map.haulDestinationManager.AllHaulDestinationsListForReading
            public IReadOnlyList<string> Violations;
        }

        public static Result DeleteZone(Map map, Zone zone)
        {
            if (zone == null)
            {
                return new Result
                {
                    CellsRemoved = 0,
                    GridCleared = true,
                    SlotGridCleared = true,
                    HaulDestinationRemoved = true,
                    Violations = new string[0]
                };
            }

            int initialCellCount = zone.CellCount;
            var cellsSnapshot = zone.Cells != null ? new List<IntVec3>(zone.Cells) : new List<IntVec3>();

            // Vanilla zone deletion path: Zone.Delete(bool) removes cells tail-first via
            // RemoveCell (zoneGrid + slot group + mapDrawer + lister recalc) and itself
            // deregisters the zone when cells run out. playSound: false — an HTTP call has no camera.
            zone.Delete(playSound: false);

            // Safety net: if cells remain for some reason, we remove them with the same vanilla
            // operation in the same order (ZoneOps.DeleteDetachOrder), not via map lists.
            if (zone.CellCount > 0)
            {
                int[] detachOrder = ZoneOps.DeleteDetachOrder(cellsSnapshot.Count);
                for (int i = 0; i < detachOrder.Length; i++)
                {
                    var c = cellsSnapshot[detachOrder[i]];
                    if (zone.ContainsCell(c))
                    {
                        zone.RemoveCell(c);
                    }
                }
            }

            if (map != null && map.zoneManager != null && map.zoneManager.AllZones.Contains(zone))
            {
                zone.Deregister();
            }

            bool gridCleared = true;
            if (map != null && map.zoneManager != null)
            {
                for (int i = 0; i < cellsSnapshot.Count; i++)
                {
                    if (map.zoneManager.ZoneAt(cellsSnapshot[i]) != null)
                    {
                        gridCleared = false;
                        break;
                    }
                }
            }

            bool slotGridCleared = true;
            if (map != null && map.haulDestinationManager != null)
            {
                for (int i = 0; i < cellsSnapshot.Count; i++)
                {
                    if (map.haulDestinationManager.SlotGroupAt(cellsSnapshot[i]) != null)
                    {
                        slotGridCleared = false;
                        break;
                    }
                }
            }

            bool stillHaulDestinationOnMap = false;
            if (zone is IHaulDestination haulDest && map != null && map.haulDestinationManager != null)
            {
                var destinations = map.haulDestinationManager.AllHaulDestinationsListForReading;
                if (destinations != null && destinations.Contains(haulDest))
                {
                    stillHaulDestinationOnMap = true;
                }
            }
            bool haulDestinationRemoved = !stillHaulDestinationOnMap;

            bool stillRegisteredInZoneManager = map != null && map.zoneManager != null && map.zoneManager.AllZones.Contains(zone);
            var violations = ZoneOps.TeardownViolations(zone.CellCount, stillRegisteredInZoneManager, stillHaulDestinationOnMap);

            if (violations.Count > 0)
            {
                Log.Warning("RimAssistant zone teardown inconsistent: " + string.Join("; ", violations));
            }

            int cellsRemoved = Math.Max(0, initialCellCount - zone.CellCount);

            return new Result
            {
                CellsRemoved = cellsRemoved,
                GridCleared = gridCleared,
                SlotGridCleared = slotGridCleared,
                HaulDestinationRemoved = haulDestinationRemoved,
                Violations = violations
            };
        }
    }
}
