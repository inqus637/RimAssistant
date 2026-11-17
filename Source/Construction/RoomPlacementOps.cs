using System;
using System.Collections.Generic;
using System.Linq;

namespace RimAssistant.Construction
{
    public sealed class RoomItemPlacementSpec
    {
        public string DefName { get; set; }
        public string StuffDefName { get; set; }
        public int Count { get; set; } = 1;
        public int SizeX { get; set; } = 1;
        public int SizeZ { get; set; } = 1;
        public bool Rotatable { get; set; } = true;
        public int DefaultRot { get; set; } = 0;
        public bool HasInteractionCell { get; set; }
        public int InteractionOffsetX { get; set; }
        public int InteractionOffsetZ { get; set; }
        public bool PreferWall { get; set; } = true;
        public bool IsCooler { get; set; }
        public bool IsVent { get; set; }
    }

    public sealed class RoomCellPlacementPlan
    {
        public string DefName { get; set; }
        public string StuffDefName { get; set; }
        public int X { get; set; }
        public int Z { get; set; }
        public int Rot { get; set; }
        public int? InteractionX { get; set; }
        public int? InteractionZ { get; set; }
        public bool ReplacesWall { get; set; }
    }

    public sealed class RoomPlacementFailure
    {
        public string DefName { get; set; }
        public int Requested { get; set; }
        public int Placed { get; set; }
        public string Reason { get; set; }
    }

    public sealed class RoomWallSlot
    {
        public int WallX { get; set; }
        public int WallZ { get; set; }
        public int InsideX { get; set; }
        public int InsideZ { get; set; }
        public int OutsideX { get; set; }
        public int OutsideZ { get; set; }
        public bool OutsideWalkable { get; set; }
        public bool OutsideUnroofedOrOutdoors { get; set; }
        public bool WallOccupiedBySpecial { get; set; }
        public bool CanPlaceCooler { get; set; }
        public bool CanPlaceVent { get; set; }
    }

    public sealed class RoomPlacementBatchResult
    {
        public List<RoomCellPlacementPlan> Planned { get; set; } = new List<RoomCellPlacementPlan>();
        public List<RoomPlacementFailure> Failures { get; set; } = new List<RoomPlacementFailure>();
        public int FreeInteriorCells { get; set; }
    }

    /// <summary>
    /// Pure BCL layout engine for placing items inside an enclosed room (and Cooler/Vent in room walls),
    /// tracking batch reservations, door clearance, interaction cells, and BFS reachability.
    /// </summary>
    public static class RoomPlacementOps
    {
        private static readonly (int dx, int dz)[] Cardinals =
        {
            (0, 1), (1, 0), (0, -1), (-1, 0)
        };

        /// <summary>
        /// Rotates an offset in RimWorld Rot4 convention:
        /// 0=North:(x,z), 1=East:(z,-x), 2=South:(-x,-z), 3=West:(-z,x).
        /// </summary>
        public static (int dx, int dz) RotateOffset(int offsetX, int offsetZ, int rotInt)
        {
            switch (rotInt & 3)
            {
                case 0: return (offsetX, offsetZ);
                case 1: return (offsetZ, -offsetX);
                case 2: return (-offsetX, -offsetZ);
                case 3: return (-offsetZ, offsetX);
                default: return (offsetX, offsetZ);
            }
        }

        /// <summary>
        /// In RimWorld Building_Cooler, South.RotatedBy(rot) is the cold side and North.RotatedBy(rot) is the hot side.
        /// Given the vector from the wall cell toward the inside of the target room, returns the Rot4 that points cold inside.
        /// </summary>
        public static int CoolerRotationForColdSideVector(int dxToRoom, int dzToRoom)
        {
            if (dxToRoom == 0 && dzToRoom == -1) return 0; // North: South=(0,-1)
            if (dxToRoom == -1 && dzToRoom == 0) return 1; // East:  South=(-1,0)
            if (dxToRoom == 0 && dzToRoom == 1) return 2;  // South: South=(0,1)
            if (dxToRoom == 1 && dzToRoom == 0) return 3;  // West:  South=(1,0)
            return 0;
        }

        public static int VentRotationForWallVector(int dxToRoom, int dzToRoom)
        {
            // Vent passes air between North and South sides of its rotation (0/2 = vertical airflow, 1/3 = horizontal).
            if (dxToRoom != 0 && dzToRoom == 0) return 1; // East/West airflow
            return 0; // North/South airflow
        }

        public static RoomPlacementBatchResult PlanPlacements(
            HashSet<long> roomCells,
            HashSet<long> initialBlockedSolidCells,
            HashSet<long> initialReservedInteractionCells,
            HashSet<long> doorClearanceCells,
            HashSet<long> wallNeighborCells,
            List<(int x, int z)> bfsAnchorCells,
            List<RoomWallSlot> wallSlots,
            IReadOnlyList<RoomItemPlacementSpec> items,
            Func<string, int, int, int, bool> canPlaceAt)
        {
            var result = new RoomPlacementBatchResult();
            if (roomCells == null || roomCells.Count == 0 || items == null)
            {
                return result;
            }

            var solidReserved = initialBlockedSolidCells != null
                ? new HashSet<long>(initialBlockedSolidCells)
                : new HashSet<long>();

            var interactionReserved = initialReservedInteractionCells != null
                ? new HashSet<long>(initialReservedInteractionCells)
                : new HashSet<long>();

            var clearance = doorClearanceCells != null
                ? new HashSet<long>(doorClearanceCells)
                : new HashSet<long>();

            var usedWallSlots = new HashSet<long>();

            var orderedInterior = new List<(int x, int z, bool nearWall)>(roomCells.Count);
            foreach (long key in roomCells)
            {
                var (x, z) = ShellPlanValidator.Unpack(key);
                bool nearWall = wallNeighborCells != null && wallNeighborCells.Contains(key);
                orderedInterior.Add((x, z, nearWall));
            }

            orderedInterior = orderedInterior
                .OrderByDescending(c => c.nearWall)
                .ThenBy(c => c.z)
                .ThenBy(c => c.x)
                .ToList();

            // Place wall-mounted items (Cooler, Vent) first so interior wall-hugging furniture does not block them.
            var orderedSpecs = items
                .Where(s => s != null && !string.IsNullOrWhiteSpace(s.DefName) && s.Count > 0)
                .OrderByDescending(s => s.IsCooler || s.IsVent)
                .ToList();

            foreach (var spec in orderedSpecs)
            {
                if (spec.IsCooler || spec.IsVent)
                {
                    int placedWallItems = 0;
                    if (wallSlots != null)
                    {
                        foreach (var slot in wallSlots)
                        {
                            if (placedWallItems >= spec.Count) break;
                            if (slot == null || slot.WallOccupiedBySpecial) continue;

                            long wallKey = ShellPlanValidator.Pack(slot.WallX, slot.WallZ);
                            if (usedWallSlots.Contains(wallKey)) continue;

                            if (spec.IsCooler && (!slot.CanPlaceCooler || !slot.OutsideUnroofedOrOutdoors))
                            {
                                continue;
                            }
                            if (spec.IsVent && (!slot.CanPlaceVent || !slot.OutsideWalkable))
                            {
                                continue;
                            }

                            long insideKey = ShellPlanValidator.Pack(slot.InsideX, slot.InsideZ);
                            if (solidReserved.Contains(insideKey))
                            {
                                continue;
                            }

                            int dxToRoom = slot.InsideX - slot.WallX;
                            int dzToRoom = slot.InsideZ - slot.WallZ;
                            int rot = spec.IsCooler
                                ? CoolerRotationForColdSideVector(dxToRoom, dzToRoom)
                                : VentRotationForWallVector(dxToRoom, dzToRoom);

                            if (canPlaceAt != null && !canPlaceAt(spec.DefName, slot.WallX, slot.WallZ, rot))
                            {
                                continue;
                            }

                            usedWallSlots.Add(wallKey);
                            solidReserved.Add(wallKey);
                            interactionReserved.Add(insideKey);
                            result.Planned.Add(new RoomCellPlacementPlan
                            {
                                DefName = spec.DefName,
                                StuffDefName = spec.StuffDefName,
                                X = slot.WallX,
                                Z = slot.WallZ,
                                Rot = rot,
                                ReplacesWall = true
                            });
                            placedWallItems++;
                        }
                    }

                    if (placedWallItems < spec.Count)
                    {
                        string reason = spec.IsCooler
                            ? "no suitable exterior unroofed wall slot for Cooler (cold inside, hot outdoors)"
                            : "no suitable wall slot adjacent to another walkable room or outdoors for Vent";
                        result.Failures.Add(new RoomPlacementFailure
                        {
                            DefName = spec.DefName,
                            Requested = spec.Count,
                            Placed = placedWallItems,
                            Reason = reason
                        });
                    }
                    continue;
                }

                // Regular interior items
                int[] rots = spec.Rotatable
                    ? BuildRotOrder(spec.DefaultRot)
                    : new[] { spec.DefaultRot & 3 };

                var candidates = spec.PreferWall
                    ? orderedInterior
                    : orderedInterior.OrderBy(c => c.nearWall).ThenBy(c => c.z).ThenBy(c => c.x).ToList();

                int placedCount = 0;
                for (int n = 0; n < spec.Count; n++)
                {
                    bool placedOne = false;
                    foreach (var cell in candidates)
                    {
                        foreach (int rot in rots)
                        {
                            if (!TryValidateCandidate(
                                    spec, cell.x, cell.z, rot,
                                    roomCells, solidReserved, interactionReserved, clearance,
                                    bfsAnchorCells, canPlaceAt,
                                    out List<FootprintCell> footprint, out int? interX, out int? interZ))
                            {
                                continue;
                            }

                            foreach (var fc in footprint)
                            {
                                solidReserved.Add(ShellPlanValidator.Pack(fc.X, fc.Z));
                            }
                            if (interX.HasValue && interZ.HasValue)
                            {
                                interactionReserved.Add(ShellPlanValidator.Pack(interX.Value, interZ.Value));
                            }

                            result.Planned.Add(new RoomCellPlacementPlan
                            {
                                DefName = spec.DefName,
                                StuffDefName = spec.StuffDefName,
                                X = cell.x,
                                Z = cell.z,
                                Rot = rot,
                                InteractionX = interX,
                                InteractionZ = interZ,
                                ReplacesWall = false
                            });
                            placedCount++;
                            placedOne = true;
                            break;
                        }
                        if (placedOne) break;
                    }

                    if (!placedOne)
                    {
                        break;
                    }
                }

                if (placedCount < spec.Count)
                {
                    result.Failures.Add(new RoomPlacementFailure
                    {
                        DefName = spec.DefName,
                        Requested = spec.Count,
                        Placed = placedCount,
                        Reason = "no_space"
                    });
                }
            }

            int freeCount = 0;
            foreach (long key in roomCells)
            {
                if (!solidReserved.Contains(key) && !clearance.Contains(key))
                {
                    freeCount++;
                }
            }
            result.FreeInteriorCells = freeCount;
            return result;
        }

        private static int[] BuildRotOrder(int defaultRot)
        {
            int d = defaultRot & 3;
            var list = new List<int>(4) { d };
            for (int i = 0; i < 4; i++)
            {
                if (i != d) list.Add(i);
            }
            return list.ToArray();
        }

        private static bool TryValidateCandidate(
            RoomItemPlacementSpec spec,
            int x,
            int z,
            int rot,
            HashSet<long> roomCells,
            HashSet<long> solidReserved,
            HashSet<long> interactionReserved,
            HashSet<long> doorClearance,
            List<(int x, int z)> bfsAnchorCells,
            Func<string, int, int, int, bool> canPlaceAt,
            out List<FootprintCell> footprint,
            out int? interX,
            out int? interZ)
        {
            interX = null;
            interZ = null;
            footprint = FootprintOps.CellsFor(spec.SizeX, spec.SizeZ, x, z, rot);
            var ownSet = new HashSet<long>();

            for (int i = 0; i < footprint.Count; i++)
            {
                var fc = footprint[i];
                long key = ShellPlanValidator.Pack(fc.X, fc.Z);
                if (!roomCells.Contains(key))
                {
                    return false;
                }
                if (solidReserved.Contains(key) || interactionReserved.Contains(key) || doorClearance.Contains(key))
                {
                    return false;
                }
                ownSet.Add(key);
            }

            if (spec.HasInteractionCell)
            {
                var (ox, oz) = RotateOffset(spec.InteractionOffsetX, spec.InteractionOffsetZ, rot);
                int ix = x + ox;
                int iz = z + oz;
                long iKey = ShellPlanValidator.Pack(ix, iz);

                if (!roomCells.Contains(iKey) || ownSet.Contains(iKey) || solidReserved.Contains(iKey))
                {
                    return false;
                }

                if (bfsAnchorCells != null && bfsAnchorCells.Count > 0 &&
                    !IsReachableInsideRoom(ix, iz, roomCells, solidReserved, ownSet, bfsAnchorCells))
                {
                    return false;
                }

                interX = ix;
                interZ = iz;
            }
            else if (bfsAnchorCells != null && bfsAnchorCells.Count > 0)
            {
                // Ensure the item has at least one walkable neighbor reachable from doors so pawns can reach it.
                bool anyAdjacentReachable = false;
                for (int i = 0; i < footprint.Count && !anyAdjacentReachable; i++)
                {
                    var fc = footprint[i];
                    foreach (var (dx, dz) in Cardinals)
                    {
                        int nx = fc.X + dx;
                        int nz = fc.Z + dz;
                        long nKey = ShellPlanValidator.Pack(nx, nz);
                        if (!roomCells.Contains(nKey) || solidReserved.Contains(nKey) || ownSet.Contains(nKey))
                        {
                            continue;
                        }
                        if (IsReachableInsideRoom(nx, nz, roomCells, solidReserved, ownSet, bfsAnchorCells))
                        {
                            anyAdjacentReachable = true;
                            break;
                        }
                    }
                }
                if (!anyAdjacentReachable)
                {
                    return false;
                }
            }

            if (canPlaceAt != null && !canPlaceAt(spec.DefName, x, z, rot))
            {
                return false;
            }

            return true;
        }

        private static bool IsReachableInsideRoom(
            int targetX,
            int targetZ,
            HashSet<long> roomCells,
            HashSet<long> solidReserved,
            HashSet<long> ownFootprint,
            List<(int x, int z)> anchors)
        {
            long targetKey = ShellPlanValidator.Pack(targetX, targetZ);
            var visited = new HashSet<long>();
            var queue = new Queue<(int x, int z)>();

            for (int i = 0; i < anchors.Count; i++)
            {
                var a = anchors[i];
                long aKey = ShellPlanValidator.Pack(a.x, a.z);
                if (aKey == targetKey) return true;
                if (visited.Add(aKey))
                {
                    queue.Enqueue(a);
                }
            }

            while (queue.Count > 0)
            {
                var (cx, cz) = queue.Dequeue();
                foreach (var (dx, dz) in Cardinals)
                {
                    int nx = cx + dx;
                    int nz = cz + dz;
                    long nKey = ShellPlanValidator.Pack(nx, nz);
                    if (nKey == targetKey) return true;
                    if (!roomCells.Contains(nKey) || solidReserved.Contains(nKey) || ownFootprint.Contains(nKey))
                    {
                        continue;
                    }
                    if (visited.Add(nKey))
                    {
                        queue.Enqueue((nx, nz));
                    }
                }
            }

            return false;
        }
    }
}
