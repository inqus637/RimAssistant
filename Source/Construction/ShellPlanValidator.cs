using System;
using System.Collections.Generic;
using System.Linq;

namespace RimAssistant.Construction
{
    public enum ShellDoorSide
    {
        North,
        South,
        East,
        West
    }

    public sealed class ShellDoorSpec
    {
        public string Wall;   // "north"|"south"|"east"|"west"|"auto" (case-insensitive)
        public int Offset;    // cell index along the wall, 0 = closest to the low corner of the chosen wall
        public bool Auto;
    }

    public sealed class ShellBoxSpec
    {
        public int MinX, MinZ, MaxX, MaxZ;
        public string FloorMaterial;            // null or "none" => no floor planned
        public List<ShellDoorSpec> Doors;       // null/empty => one auto door (see the auto rule)
    }

    public sealed class ShellPlanInput
    {
        public List<ShellBoxSpec> Boxes;
        public DefCostSpec Wall;              // building-def (Wall) with StuffCount/StuffCategories/Research*
        public DefCostSpec Floor;             // TerrainDef spec (may be null if there is no floor)
        public DefCostSpec Door;              // Door spec
        public string WallStuffDefName;       // "WoodLog"|"Steel"|"StoneBlocks"... or null => Wall without stuff
        public List<string> WallStuffCategories;    // stuff categories ("Woody", "Metallic"...) for the stuff-def
        public bool ReuseExistingWalls = true;
        public HashSet<long> ExistingWallCells;     // packed (x,z) of already standing walls/doors
        public HashSet<long> BlockedCells;          // packed (x,z) cells where placement is impossible (tree/rubble/rock/foreign wall/foreign blueprint)
        public Dictionary<long, string> BlockedCellInfo;  // cell -> "tree:Oak"/"rubble"/"rock"/"wall:UnfinishedWall" etc.
        public HashSet<long> BlockedFloorCells;     // interior cells where a floor cannot be placed (standing building/workbench)
        public int MapWidth, MapHeight;
        public Dictionary<long, bool> WalkableSnapshot;  // passability map AFTER construction, cell -> walkable (the wrapper builds the snapshot; a missing cell = impassable)
        public List<long> AnchorCells;                  // packed (x,z) anchor cells (pawn positions; empty => fallback, see BFS)
        public List<ShellTargetCell> TargetCells;       // BFS targets
        public Dictionary<string, int> Available;       // available material (whole map, like vanilla): defName -> amount
        public Dictionary<string, int> AvailableInStorage;  // same, but split: items in storage
        public Dictionary<string, int> AvailableOnGround;   // same, but split: items on the ground (haul needed)
        public int TargetsTruncated;
        public HashSet<long> AlreadyPlannedCells;
        public int SampledMargin;
        public bool SampledClampedToMap;
        public int SampleWindowMinX, SampleWindowMinZ, SampleWindowMaxX, SampleWindowMaxZ;
    }

    public sealed class ShellTargetCell
    {
        public int X, Z;
        public string Kind;   // "bed"|"worktable"|"stockpile"|"growing"
    }

    public sealed class ShellPlanCell
    {
        public int X, Z;
        public string Role;   // "wall"|"door"|"floor"
        public string DefName;
    }

    public sealed class ShellPlanResult
    {
        public bool Ok;
        public string Status;              // "ok"|"partial"|"invalid" (the wrapper turns these into planned|partially_planned|plan_only)
        public List<string> Errors = new List<string>();
        public List<string> Hints = new List<string>();
        public List<ShellPlanCell> Cells = new List<ShellPlanCell>();
        public List<ShellPlanCell> BlockedCells = new List<ShellPlanCell>();           // plan cells that are NOT placed (with Role/DefName)
        public List<ShellPlanCell> AlreadyPlanned = new List<ShellPlanCell>();
        public int AlreadyPlannedCount;
        public bool FullyPlanned;
        public Dictionary<string, int> BlockedReasons = new Dictionary<string, int>();      // "tree"|"rubble"|"rock"|"wall"|"unknown" -> count
        public List<string> PrepWork = new List<string>();
        public List<CostPosition> Positions = new List<CostPosition>();
        public Dictionary<string, int> MaterialNeed = new Dictionary<string, int>();
        public Dictionary<string, int> MaterialHave = new Dictionary<string, int>();
        public Dictionary<string, int> MaterialDeficit = new Dictionary<string, int>();
        public int WallCellsToBuild, SharedWallCells, DoorCells, FloorCells, CellsTotal;
        public List<string> UnreachableAfterBuild = new List<string>();         // "kind (x,z)"
        public List<string> AlreadyUnreachable = new List<string>();
        public List<string> ReachabilityUnverified = new List<string>();
        public int TargetsConsidered;
        public int TargetsUnverified;
        public int TargetsTruncated;
        public int AnchorsInSlice;
        public bool ReachabilityChecked;
        public bool ReachabilityWindowLimited;
        public Dictionary<string, int> Boxes = new Dictionary<string, int>();             // "box_0".. -> cells in the box (deterministic)
    }

    /// <summary>
    /// Pure (BCL-only) core for validating and computing the shell build plan (order_build).
    /// </summary>
    public static class ShellPlanValidator
    {
        public const int SampleBoundsMarginCells = 8;
        public static readonly int[] SampleBoundsMarginLadder = { SampleBoundsMarginCells, 4, 2, 0 };

        public static long Pack(int x, int z)
        {
            return ((long)x << 32) ^ (uint)z;
        }

        public static (int x, int z) Unpack(long key)
        {
            int x = (int)(key >> 32);
            int z = (int)(uint)key;
            return (x, z);
        }

        public static bool TryComputeSampleBounds(
            List<ShellBoxSpec> boxes,
            List<ShellTargetCell> targets,
            List<long> anchors,
            int inflate,
            int[] marginLadder,
            int maxCells,
            int mapWidth,
            int mapHeight,
            out int minX,
            out int minZ,
            out int maxX,
            out int maxZ,
            out bool expanded,
            out int appliedMargin,
            out bool clampedToMap,
            out int droppedTargets)
        {
            if (boxes == null || boxes.Count == 0)
            {
                minX = 0;
                minZ = 0;
                maxX = 0;
                maxZ = 0;
                expanded = false;
                appliedMargin = 0;
                clampedToMap = false;
                droppedTargets = CountDroppedTargets(targets, minX, minZ, maxX, maxZ);
                return false;
            }

            int bMinX = int.MaxValue, bMinZ = int.MaxValue;
            int bMaxX = int.MinValue, bMaxZ = int.MinValue;
            bool anyBox = false;

            foreach (var b in boxes)
            {
                if (b == null) continue;
                anyBox = true;
                int bx1 = Math.Min(b.MinX, b.MaxX);
                int bx2 = Math.Max(b.MinX, b.MaxX);
                int bz1 = Math.Min(b.MinZ, b.MaxZ);
                int bz2 = Math.Max(b.MinZ, b.MaxZ);
                if (bx1 < bMinX) bMinX = bx1;
                if (bx2 > bMaxX) bMaxX = bx2;
                if (bz1 < bMinZ) bMinZ = bz1;
                if (bz2 > bMaxZ) bMaxZ = bz2;
            }

            if (!anyBox)
            {
                minX = 0;
                minZ = 0;
                maxX = 0;
                maxZ = 0;
                expanded = false;
                appliedMargin = 0;
                clampedToMap = false;
                droppedTargets = CountDroppedTargets(targets, minX, minZ, maxX, maxZ);
                return false;
            }

            int inf = Math.Max(0, inflate);
            int baseMinX = bMinX - inf;
            int baseMinZ = bMinZ - inf;
            int baseMaxX = bMaxX + inf;
            int baseMaxZ = bMaxZ + inf;

            if (mapWidth > 0 && mapHeight > 0)
            {
                baseMinX = Math.Max(0, Math.Min(baseMinX, mapWidth - 1));
                baseMinZ = Math.Max(0, Math.Min(baseMinZ, mapHeight - 1));
                baseMaxX = Math.Max(0, Math.Min(baseMaxX, mapWidth - 1));
                baseMaxZ = Math.Max(0, Math.Min(baseMaxZ, mapHeight - 1));
            }

            int uMinX = bMinX;
            int uMinZ = bMinZ;
            int uMaxX = bMaxX;
            int uMaxZ = bMaxZ;

            if (targets != null)
            {
                foreach (var t in targets)
                {
                    if (t == null) continue;
                    if (t.X < uMinX) uMinX = t.X;
                    if (t.X > uMaxX) uMaxX = t.X;
                    if (t.Z < uMinZ) uMinZ = t.Z;
                    if (t.Z > uMaxZ) uMaxZ = t.Z;
                }
            }

            if (anchors != null)
            {
                foreach (var a in anchors)
                {
                    (int ax, int az) = Unpack(a);
                    if (ax < uMinX) uMinX = ax;
                    if (ax > uMaxX) uMaxX = ax;
                    if (az < uMinZ) uMinZ = az;
                    if (az > uMaxZ) uMaxZ = az;
                }
            }

            uMinX -= 1;
            uMinZ -= 1;
            uMaxX += 1;
            uMaxZ += 1;

            var ladder = (marginLadder != null && marginLadder.Length > 0)
                ? marginLadder
                : SampleBoundsMarginLadder;

            bool found = false;
            int chosenMinX = 0, chosenMinZ = 0, chosenMaxX = 0, chosenMaxZ = 0;
            int chosenMargin = 0;

            foreach (int m in ladder)
            {
                int cMinX = uMinX - m;
                int cMinZ = uMinZ - m;
                int cMaxX = uMaxX + m;
                int cMaxZ = uMaxZ + m;

                if (mapWidth > 0 && mapHeight > 0)
                {
                    cMinX = Math.Max(0, Math.Min(cMinX, mapWidth - 1));
                    cMinZ = Math.Max(0, Math.Min(cMinZ, mapHeight - 1));
                    cMaxX = Math.Max(0, Math.Min(cMaxX, mapWidth - 1));
                    cMaxZ = Math.Max(0, Math.Min(cMaxZ, mapHeight - 1));
                }

                long cWidth = (long)cMaxX - cMinX + 1;
                long cHeight = (long)cMaxZ - cMinZ + 1;
                long cArea = cWidth * cHeight;

                if (maxCells <= 0 || cArea <= maxCells)
                {
                    chosenMinX = cMinX;
                    chosenMinZ = cMinZ;
                    chosenMaxX = cMaxX;
                    chosenMaxZ = cMaxZ;
                    chosenMargin = m;
                    found = true;
                    break;
                }
            }

            if (found)
            {
                minX = chosenMinX;
                minZ = chosenMinZ;
                maxX = chosenMaxX;
                maxZ = chosenMaxZ;
                expanded = true;
                appliedMargin = chosenMargin;
                droppedTargets = 0;
            }
            else
            {
                minX = baseMinX;
                minZ = baseMinZ;
                maxX = baseMaxX;
                maxZ = baseMaxZ;
                expanded = false;
                appliedMargin = 0;
                droppedTargets = CountDroppedTargets(targets, minX, minZ, maxX, maxZ);
            }

            clampedToMap = (mapWidth > 0 && mapHeight > 0) &&
                (minX == 0 || minZ == 0 || maxX == mapWidth - 1 || maxZ == mapHeight - 1);

            return true;
        }

        public static bool TryComputeSampleBounds(
            List<ShellBoxSpec> boxes,
            List<ShellTargetCell> targets,
            List<long> anchors,
            int inflate,
            int maxCells,
            int mapWidth,
            int mapHeight,
            out int minX,
            out int minZ,
            out int maxX,
            out int maxZ,
            out bool expanded,
            out int droppedTargets)
        {
            return TryComputeSampleBounds(
                boxes,
                targets,
                anchors,
                inflate,
                SampleBoundsMarginLadder,
                maxCells,
                mapWidth,
                mapHeight,
                out minX,
                out minZ,
                out maxX,
                out maxZ,
                out expanded,
                out _,
                out _,
                out droppedTargets);
        }

        /// <summary>
        /// Formats a description line for the passability sampling window and the applied stock.
        /// </summary>
        public static string DescribeSampleWindow(int minX, int minZ, int maxX, int maxZ, int margin) =>
            $"sampled area ({minX},{minZ})-({maxX},{maxZ}), margin {margin}";

        private static int CountDroppedTargets(List<ShellTargetCell> targets, int minX, int minZ, int maxX, int maxZ)
        {
            if (targets == null || targets.Count == 0) return 0;
            int dropped = 0;
            foreach (var t in targets)
            {
                if (t == null) continue;
                if (t.X < minX || t.X > maxX || t.Z < minZ || t.Z > maxZ)
                {
                    dropped++;
                }
            }
            return dropped;
        }

        public static ShellPlanResult Validate(ShellPlanInput input)
        {
            var result = new ShellPlanResult();

            if (input == null || input.Boxes == null || input.Boxes.Count == 0)
            {
                result.Ok = false;
                result.Status = "invalid";
                result.Errors.Add("no boxes in plan");
                return result;
            }

            if (input.Boxes.Count > 8)
            {
                result.Ok = false;
                result.Status = "invalid";
                result.Errors.Add($"too many boxes: {input.Boxes.Count}; maximum is 8");
                return result;
            }

            // 1. Normalization and minimum box size validation
            var normalizedBoxes = new List<(int minX, int minZ, int maxX, int maxZ, int w, int h, ShellBoxSpec spec)>();
            bool hasDegenerate = false;

            for (int i = 0; i < input.Boxes.Count; i++)
            {
                var box = input.Boxes[i];
                if (box == null)
                {
                    result.Errors.Add($"box {i} must be at least 3x3 cells");
                    hasDegenerate = true;
                    continue;
                }

                int bMinX = Math.Min(box.MinX, box.MaxX);
                int bMaxX = Math.Max(box.MinX, box.MaxX);
                int bMinZ = Math.Min(box.MinZ, box.MaxZ);
                int bMaxZ = Math.Max(box.MinZ, box.MaxZ);
                int w = bMaxX - bMinX + 1;
                int h = bMaxZ - bMinZ + 1;

                result.Boxes[$"box_{i}"] = w * h;

                if (w < 3 || h < 3)
                {
                    result.Errors.Add($"box {i} must be at least 3x3 cells");
                    hasDegenerate = true;
                }
                else
                {
                    normalizedBoxes.Add((bMinX, bMinZ, bMaxX, bMaxZ, w, h, box));
                }
            }

            if (hasDegenerate)
            {
                result.Ok = false;
                result.Status = "invalid";
                return result;
            }

            // 2. Total plan cell count limit
            var unionFootprint = new HashSet<long>();
            foreach (var b in normalizedBoxes)
            {
                for (int x = b.minX; x <= b.maxX; x++)
                {
                    for (int z = b.minZ; z <= b.maxZ; z++)
                    {
                        unionFootprint.Add(Pack(x, z));
                    }
                }
            }

            if (unionFootprint.Count > 4000)
            {
                result.Ok = false;
                result.Status = "invalid";
                result.Errors.Add($"plan too large: {unionFootprint.Count} cells; maximum is 4000");
                return result;
            }

            result.CellsTotal = unionFootprint.Count;

            // 3. Overlap validation between boxes
            bool hasOverlap = false;
            for (int i = 0; i < normalizedBoxes.Count; i++)
            {
                var bi = normalizedBoxes[i];
                for (int j = i + 1; j < normalizedBoxes.Count; j++)
                {
                    var bj = normalizedBoxes[j];

                    // Interior intersection
                    int oxMin = Math.Max(bi.minX + 1, bj.minX + 1);
                    int oxMax = Math.Min(bi.maxX - 1, bj.maxX - 1);
                    int ozMin = Math.Max(bi.minZ + 1, bj.minZ + 1);
                    int ozMax = Math.Min(bi.maxZ - 1, bj.maxZ - 1);

                    if (oxMin <= oxMax && ozMin <= ozMax)
                    {
                        result.Errors.Add($"boxes {i} and {j} overlap at ({oxMin},{ozMin})");
                        hasOverlap = true;
                    }

                    // The wall of box i crosses interior box j
                    if (CheckWallThroughInterior(bi, bj, out int wx1, out int wz1))
                    {
                        result.Errors.Add($"wall of box {i} runs through interior of box {j} at ({wx1},{wz1})");
                        hasOverlap = true;
                    }

                    // The wall of box j crosses interior box i
                    if (CheckWallThroughInterior(bj, bi, out int wx2, out int wz2))
                    {
                        result.Errors.Add($"wall of box {j} runs through interior of box {i} at ({wx2},{wz2})");
                        hasOverlap = true;
                    }
                }
            }

            if (hasOverlap)
            {
                result.Ok = false;
                result.Status = "invalid";
                return result;
            }

            // Interference accounting helpers
            void RecordBlocked(long key)
            {
                string raw = "unknown";
                if (input.BlockedCellInfo != null && input.BlockedCellInfo.TryGetValue(key, out string info) && !string.IsNullOrEmpty(info))
                {
                    int colon = info.IndexOf(':');
                    raw = colon >= 0 ? info.Substring(0, colon).Trim() : info.Trim();
                }

                string cat = NormalizeBlockedCategory(raw);
                result.BlockedReasons[cat] = result.BlockedReasons.TryGetValue(cat, out int cur) ? cur + 1 : 1;
            }

            void RecordBlockedReason(string category)
            {
                string cat = NormalizeBlockedCategory(category);
                result.BlockedReasons[cat] = result.BlockedReasons.TryGetValue(cat, out int cur) ? cur + 1 : 1;
            }

            // 4. Doors
            var assignedDoorCoords = new HashSet<long>();
            var plannedDoors = new List<ShellPlanCell>();
            var blockedDoors = new List<ShellPlanCell>();

            for (int i = 0; i < normalizedBoxes.Count; i++)
            {
                var b = normalizedBoxes[i];
                var doorSpecs = b.spec.Doors;
                if (doorSpecs == null || doorSpecs.Count == 0)
                {
                    doorSpecs = new List<ShellDoorSpec>
                    {
                        new ShellDoorSpec { Wall = "auto", Auto = true }
                    };
                }

                foreach (var dSpec in doorSpecs)
                {
                    if (dSpec == null) continue;

                    bool isAuto = dSpec.Auto || string.Equals(dSpec.Wall, "auto", StringComparison.OrdinalIgnoreCase);
                    if (isAuto)
                    {
                        if (TryPickAutoDoor(b, input, assignedDoorCoords, out int adX, out int adZ))
                        {
                            long adKey = Pack(adX, adZ);
                            assignedDoorCoords.Add(adKey);
                            string doorDef = input.Door?.DefName ?? "Door";
                            if (input.AlreadyPlannedCells != null && input.AlreadyPlannedCells.Contains(adKey))
                            {
                                result.AlreadyPlanned.Add(new ShellPlanCell { X = adX, Z = adZ, Role = "door", DefName = doorDef });
                                result.AlreadyPlannedCount++;
                            }
                            else
                            {
                                plannedDoors.Add(new ShellPlanCell { X = adX, Z = adZ, Role = "door", DefName = doorDef });
                            }
                        }
                        else
                        {
                            result.Errors.Add($"no free door cell on box {i}; perimeter is fully blocked");
                        }
                    }
                    else
                    {
                        string wallLower = (dSpec.Wall ?? "").Trim().ToLowerInvariant();
                        if (wallLower != "north" && wallLower != "south" && wallLower != "east" && wallLower != "west")
                        {
                            result.Errors.Add($"unknown door wall '{dSpec.Wall}'; allowed: north, south, east, west, auto");
                            continue;
                        }

                        int wallLen = (wallLower == "north" || wallLower == "south") ? b.w : b.h;
                        int offset = dSpec.Offset;

                        if (offset < 0 || offset >= wallLen)
                        {
                            result.Errors.Add($"door {wallLower} offset {offset} is outside the wall; valid offsets are 0..{wallLen - 1}");
                            continue;
                        }

                        if (offset == 0)
                        {
                            result.Errors.Add($"door {wallLower} offset {offset} is a corner; use offset >= 1");
                            continue;
                        }

                        if (offset == wallLen - 1)
                        {
                            result.Errors.Add($"door {wallLower} offset {offset} is a corner; use offset <= {wallLen - 2}");
                            continue;
                        }

                        // Door cell coordinates
                        int dx = 0, dz = 0;
                        switch (wallLower)
                        {
                            case "south":
                                dx = b.minX + offset;
                                dz = b.minZ;
                                break;
                            case "north":
                                dx = b.minX + offset;
                                dz = b.maxZ;
                                break;
                            case "east":
                                dx = b.maxX;
                                dz = b.minZ + offset;
                                break;
                            case "west":
                                dx = b.minX;
                                dz = b.minZ + offset;
                                break;
                        }

                        long dKey = Pack(dx, dz);
                        if (!assignedDoorCoords.Add(dKey))
                        {
                            result.Errors.Add($"duplicate door at ({dx},{dz})");
                            continue;
                        }

                        if (input.ExistingWallCells != null && input.ExistingWallCells.Contains(dKey))
                        {
                            result.Errors.Add($"door ({dx},{dz}) is an existing wall; move the door or deconstruct it first");
                            continue;
                        }

                        string doorDef = input.Door?.DefName ?? "Door";
                        if (input.AlreadyPlannedCells != null && input.AlreadyPlannedCells.Contains(dKey))
                        {
                            result.AlreadyPlanned.Add(new ShellPlanCell { X = dx, Z = dz, Role = "door", DefName = doorDef });
                            result.AlreadyPlannedCount++;
                        }
                        else if (input.BlockedCells != null && input.BlockedCells.Contains(dKey))
                        {
                            blockedDoors.Add(new ShellPlanCell { X = dx, Z = dz, Role = "door", DefName = doorDef });
                            RecordBlocked(dKey);
                        }
                        else
                        {
                            plannedDoors.Add(new ShellPlanCell { X = dx, Z = dz, Role = "door", DefName = doorDef });
                        }
                    }
                }
            }

            // 5. Perimeter and walls
            var perimeterCounts = new Dictionary<long, int>();
            foreach (var b in normalizedBoxes)
            {
                for (int x = b.minX; x <= b.maxX; x++)
                {
                    long kSouth = Pack(x, b.minZ);
                    perimeterCounts[kSouth] = perimeterCounts.TryGetValue(kSouth, out int cS) ? cS + 1 : 1;

                    long kNorth = Pack(x, b.maxZ);
                    perimeterCounts[kNorth] = perimeterCounts.TryGetValue(kNorth, out int cN) ? cN + 1 : 1;
                }

                for (int z = b.minZ + 1; z <= b.maxZ - 1; z++)
                {
                    long kWest = Pack(b.minX, z);
                    perimeterCounts[kWest] = perimeterCounts.TryGetValue(kWest, out int cW) ? cW + 1 : 1;

                    long kEast = Pack(b.maxX, z);
                    perimeterCounts[kEast] = perimeterCounts.TryGetValue(kEast, out int cE) ? cE + 1 : 1;
                }
            }

            string wallDefName = input.Wall?.DefName ?? "Wall";
            var plannedWalls = new List<ShellPlanCell>();
            var blockedWalls = new List<ShellPlanCell>();

            foreach (var kvp in perimeterCounts)
            {
                long key = kvp.Key;
                int count = kvp.Value;
                (int px, int pz) = Unpack(key);

                if (assignedDoorCoords.Contains(key))
                {
                    // Cell occupied by a door
                    continue;
                }

                bool isExisting = input.ExistingWallCells != null && input.ExistingWallCells.Contains(key);
                bool isReusedExisting = isExisting && input.ReuseExistingWalls;
                bool isSharedBetweenBoxes = count > 1;

                if (isReusedExisting)
                {
                    result.SharedWallCells++;
                    // Already standing — do not build again
                    continue;
                }

                if (isSharedBetweenBoxes)
                {
                    result.SharedWallCells++;
                }

                if (input.AlreadyPlannedCells != null && input.AlreadyPlannedCells.Contains(key))
                {
                    result.AlreadyPlanned.Add(new ShellPlanCell { X = px, Z = pz, Role = "wall", DefName = wallDefName });
                    result.AlreadyPlannedCount++;
                    continue;
                }

                if (input.BlockedCells != null && input.BlockedCells.Contains(key))
                {
                    blockedWalls.Add(new ShellPlanCell { X = px, Z = pz, Role = "wall", DefName = wallDefName });
                    RecordBlocked(key);
                }
                else
                {
                    plannedWalls.Add(new ShellPlanCell { X = px, Z = pz, Role = "wall", DefName = wallDefName });
                    result.WallCellsToBuild++;
                }
            }

            result.Cells.AddRange(plannedWalls);
            result.Cells.AddRange(plannedDoors);
            result.DoorCells = plannedDoors.Count;

            result.BlockedCells.AddRange(blockedWalls);
            result.BlockedCells.AddRange(blockedDoors);

            // 6. Floor (Interior)
            var plannedFloors = new List<ShellPlanCell>();
            var blockedFloors = new List<ShellPlanCell>();

            for (int i = 0; i < normalizedBoxes.Count; i++)
            {
                var b = normalizedBoxes[i];
                bool hasFloor = !string.IsNullOrEmpty(b.spec.FloorMaterial) &&
                                !string.Equals(b.spec.FloorMaterial, "none", StringComparison.OrdinalIgnoreCase);

                if (!hasFloor)
                {
                    continue;
                }

                if (input.Floor == null || string.IsNullOrEmpty(input.Floor.DefName))
                {
                    result.Errors.Add("unknown floor material");
                    continue;
                }

                string floorDefName = input.Floor.DefName;

                for (int x = b.minX + 1; x <= b.maxX - 1; x++)
                {
                    for (int z = b.minZ + 1; z <= b.maxZ - 1; z++)
                    {
                        long fKey = Pack(x, z);

                        if (input.AlreadyPlannedCells != null && input.AlreadyPlannedCells.Contains(fKey))
                        {
                            result.AlreadyPlanned.Add(new ShellPlanCell { X = x, Z = z, Role = "floor", DefName = floorDefName });
                            result.AlreadyPlannedCount++;
                        }
                        else if (input.BlockedFloorCells != null && input.BlockedFloorCells.Contains(fKey))
                        {
                            blockedFloors.Add(new ShellPlanCell { X = x, Z = z, Role = "floor", DefName = floorDefName });
                            RecordBlockedReason("occupied");
                        }
                        else if (input.BlockedCells != null && input.BlockedCells.Contains(fKey))
                        {
                            blockedFloors.Add(new ShellPlanCell { X = x, Z = z, Role = "floor", DefName = floorDefName });
                            RecordBlocked(fKey);
                        }
                        else
                        {
                            plannedFloors.Add(new ShellPlanCell { X = x, Z = z, Role = "floor", DefName = floorDefName });
                            result.FloorCells++;
                        }
                    }
                }
            }

            result.Cells.AddRange(plannedFloors);
            result.BlockedCells.AddRange(blockedFloors);

            // 7. Preparatory works (PrepWork) in canonical order
            BuildPrepWork(result.BlockedReasons, result.PrepWork);

            // 8. Cost and materials
            ComputeMaterialsAndCosts(input, result);

            // 9. Passability check (BFS)
            CheckReachability(input, result, normalizedBoxes);

            // Status
            result.FullyPlanned = (result.Cells.Count == 0 && result.AlreadyPlannedCount > 0 && result.BlockedCells.Count == 0 && result.Errors.Count == 0);

            if (result.Errors.Count > 0)
            {
                result.Ok = false;
                result.Status = "invalid";
            }
            else if (result.BlockedCells.Count > 0)
            {
                result.Ok = true;
                result.Status = "partial";
            }
            else
            {
                result.Ok = true;
                result.Status = "ok";
            }

            return result;
        }

        private static bool CheckWallThroughInterior(
            (int minX, int minZ, int maxX, int maxZ, int w, int h, ShellBoxSpec spec) bWall,
            (int minX, int minZ, int maxX, int maxZ, int w, int h, ShellBoxSpec spec) bInt,
            out int hitX, out int hitZ)
        {
            hitX = 0;
            hitZ = 0;

            // South wall: z = bWall.minZ, x in [bWall.minX..bWall.maxX]
            if (bWall.minZ > bInt.minZ && bWall.minZ < bInt.maxZ)
            {
                int xLo = Math.Max(bWall.minX, bInt.minX + 1);
                int xHi = Math.Min(bWall.maxX, bInt.maxX - 1);
                if (xLo <= xHi)
                {
                    hitX = xLo;
                    hitZ = bWall.minZ;
                    return true;
                }
            }

            // North wall: z = bWall.maxZ, x in [bWall.minX..bWall.maxX]
            if (bWall.maxZ > bInt.minZ && bWall.maxZ < bInt.maxZ)
            {
                int xLo = Math.Max(bWall.minX, bInt.minX + 1);
                int xHi = Math.Min(bWall.maxX, bInt.maxX - 1);
                if (xLo <= xHi)
                {
                    hitX = xLo;
                    hitZ = bWall.maxZ;
                    return true;
                }
            }

            // West wall: x = bWall.minX, z in [bWall.minZ..bWall.maxZ]
            if (bWall.minX > bInt.minX && bWall.minX < bInt.maxX)
            {
                int zLo = Math.Max(bWall.minZ, bInt.minZ + 1);
                int zHi = Math.Min(bWall.maxZ, bInt.maxZ - 1);
                if (zLo <= zHi)
                {
                    hitX = bWall.minX;
                    hitZ = zLo;
                    return true;
                }
            }

            // East wall: x = bWall.maxX, z in [bWall.minZ..bWall.maxZ]
            if (bWall.maxX > bInt.minX && bWall.maxX < bInt.maxX)
            {
                int zLo = Math.Max(bWall.minZ, bInt.minZ + 1);
                int zHi = Math.Min(bWall.maxZ, bInt.maxZ - 1);
                if (zLo <= zHi)
                {
                    hitX = bWall.maxX;
                    hitZ = zLo;
                    return true;
                }
            }

            return false;
        }

        private static bool TryPickAutoDoor(
            (int minX, int minZ, int maxX, int maxZ, int w, int h, ShellBoxSpec spec) b,
            ShellPlanInput input,
            HashSet<long> assignedDoorCoords,
            out int doorX, out int doorZ)
        {
            doorX = 0;
            doorZ = 0;

            // Sides in order: South, East, North, West
            var sides = new List<(string side, int len, int minX, int minZ, int maxX, int maxZ)>
            {
                ("south", b.w, b.minX, b.minZ, b.maxX, b.minZ),
                ("east", b.h, b.maxX, b.minZ, b.maxX, b.maxZ),
                ("north", b.w, b.minX, b.maxZ, b.maxX, b.maxZ),
                ("west", b.h, b.minX, b.minZ, b.minX, b.maxZ)
            };

            foreach (var s in sides)
            {
                double mid = (s.len - 1) / 2.0;
                var candidateOffsets = Enumerable.Range(1, s.len - 2)
                    .OrderBy(off => Math.Abs(off - mid))
                    .ThenBy(off => off);

                foreach (int off in candidateOffsets)
                {
                    int cx = 0, cz = 0;
                    switch (s.side)
                    {
                        case "south":
                            cx = b.minX + off;
                            cz = b.minZ;
                            break;
                        case "east":
                            cx = b.maxX;
                            cz = b.minZ + off;
                            break;
                        case "north":
                            cx = b.minX + off;
                            cz = b.maxZ;
                            break;
                        case "west":
                            cx = b.minX;
                            cz = b.minZ + off;
                            break;
                    }

                    long key = Pack(cx, cz);
                    if (input.ExistingWallCells != null && input.ExistingWallCells.Contains(key)) continue;
                    if (input.BlockedCells != null && input.BlockedCells.Contains(key)) continue;
                    if (assignedDoorCoords.Contains(key)) continue;

                    doorX = cx;
                    doorZ = cz;
                    return true;
                }
            }

            return false;
        }

        private static string NormalizeBlockedCategory(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "unknown";
            string r = raw.ToLowerInvariant();
            if (r == "tree" || r == "trees") return "tree";
            if (r == "impassable" || r == "impassable_plant" || r == "impassable_plants") return "impassable_plant";
            if (r == "rubble") return "rubble";
            if (r == "rock") return "rock";
            if (r == "chunk" || r == "chunks" || r == "rock_chunk" || r == "rock_chunks") return "chunk";
            if (r == "item" || r == "items") return "item";
            if (r == "wall" || r == "walls") return "wall";
            if (r == "building" || r == "buildings" || r == "building_own" || r == "building_other" || r == "occupied") return "occupied";
            return r;
        }

        private static void BuildPrepWork(Dictionary<string, int> reasons, List<string> prepWork)
        {
            int GetCount(params string[] cats)
            {
                int sum = 0;
                foreach (var c in cats)
                {
                    if (reasons.TryGetValue(c, out int v)) sum += v;
                }
                return sum;
            }

            int rubble = GetCount("rubble");
            if (rubble > 0) prepWork.Add($"clear {rubble} rubble");

            int trees = GetCount("tree");
            if (trees > 0) prepWork.Add($"chop {trees} trees (call chop_wood)");

            int impassable = GetCount("impassable_plant", "impassable");
            if (impassable > 0) prepWork.Add($"clear {impassable} impassable plants (call designate_area)");

            int rock = GetCount("rock");
            if (rock > 0) prepWork.Add($"mine {rock} rock cells (call designate_area)");

            int items = GetCount("item", "chunk");
            if (items > 0) prepWork.Add($"haul {items} items (call haul_items)");

            int walls = GetCount("wall");
            if (walls > 0) prepWork.Add($"deconstruct {walls} walls (designate_area dry_run)");

            int buildings = GetCount("occupied", "building");
            if (buildings > 0) prepWork.Add($"uninstall {buildings} buildings (designate_area dry_run)");
        }

        private static void ComputeMaterialsAndCosts(ShellPlanInput input, ShellPlanResult result)
        {
            // Research
            if (input.Wall != null && !input.Wall.ResearchReady &&
                input.Wall.ResearchPrerequisites != null && input.Wall.ResearchPrerequisites.Count > 0)
            {
                result.Errors.Add($"wall '{input.Wall.DefName}' requires {string.Join(", ", input.Wall.ResearchPrerequisites)} (not researched)");
                result.Ok = false;
            }

            if (result.FloorCells > 0 && input.Floor != null && !input.Floor.ResearchReady &&
                input.Floor.ResearchPrerequisites != null && input.Floor.ResearchPrerequisites.Count > 0)
            {
                result.Errors.Add($"floor '{input.Floor.DefName}' requires {string.Join(", ", input.Floor.ResearchPrerequisites)} (not researched)");
                result.Ok = false;
            }

            if (result.DoorCells > 0 && input.Door != null && !input.Door.ResearchReady &&
                input.Door.ResearchPrerequisites != null && input.Door.ResearchPrerequisites.Count > 0)
            {
                result.Errors.Add($"door '{input.Door.DefName}' requires {string.Join(", ", input.Door.ResearchPrerequisites)} (not researched)");
                result.Ok = false;
            }

            // Stuff validation for walls
            if (!string.IsNullOrEmpty(input.WallStuffDefName))
            {
                if (input.WallStuffCategories == null || input.WallStuffCategories.Count == 0)
                {
                    result.Errors.Add($"cannot resolve stuff category for '{input.WallStuffDefName}'");
                    result.Ok = false;
                }
                else
                {
                    bool validStuff = input.Wall != null && input.Wall.StuffCategories != null &&
                        input.WallStuffCategories.Any(sc => input.Wall.StuffCategories.Any(wc => string.Equals(wc, sc, StringComparison.OrdinalIgnoreCase)));

                    if (!validStuff)
                    {
                        string accepts = (input.Wall?.StuffCategories != null && input.Wall.StuffCategories.Count > 0)
                            ? string.Join(", ", input.Wall.StuffCategories)
                            : "";
                        result.Errors.Add($"{input.WallStuffDefName} is not a valid wall material; wall '{input.Wall?.DefName}' accepts: {accepts}");
                        result.Ok = false;
                    }
                }
            }

            // Cost entries
            var positions = result.Positions;

            // 1. Walls
            if (input.Wall != null && result.WallCellsToBuild > 0)
            {
                if (input.Wall.Fixed != null)
                {
                    foreach (var fe in input.Wall.Fixed)
                    {
                        if (fe == null || string.IsNullOrEmpty(fe.DefName)) continue;
                        int needed = fe.Count * result.WallCellsToBuild;
                        int have = GetHave(input.Available, fe.DefName);
                        int missing = Math.Max(0, needed - have);
                        positions.Add(new CostPosition
                        {
                            Role = "wall",
                            DefName = input.Wall.DefName,
                            ItemDefName = fe.DefName,
                            Cells = result.WallCellsToBuild,
                            PerCell = fe.Count,
                            Needed = needed,
                            Have = have,
                            Missing = missing
                        });
                    }
                }

                if (input.Wall.StuffCount > 0)
                {
                    string stuffDef = input.WallStuffDefName ?? "stuff";
                    int needed = input.Wall.StuffCount * result.WallCellsToBuild;
                    int have = GetHave(input.Available, stuffDef);
                    int missing = Math.Max(0, needed - have);
                    positions.Add(new CostPosition
                    {
                        Role = "wall",
                        DefName = input.Wall.DefName,
                        ItemDefName = stuffDef,
                        Cells = result.WallCellsToBuild,
                        PerCell = input.Wall.StuffCount,
                        Needed = needed,
                        Have = have,
                        Missing = missing
                    });
                }
            }

            // 2. Doors
            if (input.Door != null && result.DoorCells > 0)
            {
                if (input.Door.Fixed != null)
                {
                    foreach (var fe in input.Door.Fixed)
                    {
                        if (fe == null || string.IsNullOrEmpty(fe.DefName)) continue;
                        int needed = fe.Count * result.DoorCells;
                        int have = GetHave(input.Available, fe.DefName);
                        int missing = Math.Max(0, needed - have);
                        positions.Add(new CostPosition
                        {
                            Role = "door",
                            DefName = input.Door.DefName,
                            ItemDefName = fe.DefName,
                            Cells = result.DoorCells,
                            PerCell = fe.Count,
                            Needed = needed,
                            Have = have,
                            Missing = missing
                        });
                    }
                }

                if (input.Door.StuffCount > 0)
                {
                    string stuffDef = input.WallStuffDefName ?? "stuff";
                    int needed = input.Door.StuffCount * result.DoorCells;
                    int have = GetHave(input.Available, stuffDef);
                    int missing = Math.Max(0, needed - have);
                    positions.Add(new CostPosition
                    {
                        Role = "door",
                        DefName = input.Door.DefName,
                        ItemDefName = stuffDef,
                        Cells = result.DoorCells,
                        PerCell = input.Door.StuffCount,
                        Needed = needed,
                        Have = have,
                        Missing = missing
                    });
                }
            }

            // 3. Floor
            if (input.Floor != null && result.FloorCells > 0)
            {
                if (input.Floor.Fixed != null)
                {
                    foreach (var fe in input.Floor.Fixed)
                    {
                        if (fe == null || string.IsNullOrEmpty(fe.DefName)) continue;
                        int needed = fe.Count * result.FloorCells;
                        int have = GetHave(input.Available, fe.DefName);
                        int missing = Math.Max(0, needed - have);
                        positions.Add(new CostPosition
                        {
                            Role = "floor",
                            DefName = input.Floor.DefName,
                            ItemDefName = fe.DefName,
                            Cells = result.FloorCells,
                            PerCell = fe.Count,
                            Needed = needed,
                            Have = have,
                            Missing = missing
                        });
                    }
                }

                if (input.Floor.StuffCount > 0)
                {
                    string stuffDef = "stuff";
                    int needed = input.Floor.StuffCount * result.FloorCells;
                    int have = GetHave(input.Available, stuffDef);
                    int missing = Math.Max(0, needed - have);
                    positions.Add(new CostPosition
                    {
                        Role = "floor",
                        DefName = input.Floor.DefName,
                        ItemDefName = stuffDef,
                        Cells = result.FloorCells,
                        PerCell = input.Floor.StuffCount,
                        Needed = needed,
                        Have = have,
                        Missing = missing
                    });
                }
            }

            // Aggregation of MaterialNeed / MaterialHave / MaterialDeficit
            foreach (var pos in positions)
            {
                if (string.IsNullOrEmpty(pos.ItemDefName)) continue;
                string item = pos.ItemDefName;
                result.MaterialNeed[item] = result.MaterialNeed.TryGetValue(item, out int curN) ? curN + pos.Needed : pos.Needed;
                result.MaterialHave[item] = pos.Have;
            }

            foreach (var kvp in result.MaterialNeed)
            {
                string item = kvp.Key;
                int needed = kvp.Value;
                int have = result.MaterialHave.TryGetValue(item, out int h) ? h : 0;
                int def = Math.Max(0, needed - have);
                result.MaterialDeficit[item] = def;
                if (def > 0)
                {
                    result.Hints.Add(MaterialAvailabilityOps.FormatShortage(item, def));
                }
                else if (input.AvailableOnGround != null &&
                         input.AvailableOnGround.TryGetValue(item, out int onGround) &&
                         onGround > 0)
                {
                    result.Hints.Add(MaterialAvailabilityOps.FormatGroundHint(item, onGround));
                }
            }
        }

        private static int GetHave(Dictionary<string, int> available, string defName)
        {
            if (available != null && available.TryGetValue(defName, out int count))
            {
                return count;
            }
            return 0;
        }

        private static void CheckReachability(
            ShellPlanInput input,
            ShellPlanResult result,
            List<(int minX, int minZ, int maxX, int maxZ, int w, int h, ShellBoxSpec spec)> boxes)
        {
            if (input == null)
            {
                return;
            }

            result.TargetsTruncated = input.TargetsTruncated;
            result.ReachabilityWindowLimited = input.SampledMargin <= 0 || input.SampledClampedToMap || result.TargetsTruncated > 0;

            if (input.WalkableSnapshot == null)
            {
                if (input.AnchorCells == null || input.AnchorCells.Count == 0)
                {
                    result.Hints.Add("reachability not checked: no anchor cells supplied");
                }
                result.ReachabilityChecked = false;
                return;
            }

            // Compute AnchorsInSlice = the number of AnchorCells for which WalkableSnapshot.ContainsKey(key) AND the value is walkable
            int anchorsInSlice = 0;
            if (input.AnchorCells != null)
            {
                foreach (var a in input.AnchorCells)
                {
                    if (input.WalkableSnapshot.TryGetValue(a, out bool w) && w)
                    {
                        anchorsInSlice++;
                    }
                }
            }
            result.AnchorsInSlice = anchorsInSlice;

            if (input.TargetCells == null || input.TargetCells.Count == 0)
            {
                if (input.AnchorCells == null || input.AnchorCells.Count == 0)
                {
                    result.Hints.Add("reachability not checked: no anchor cells supplied");
                }
                result.ReachabilityChecked = false;
                return;
            }

            // Targets = TargetCells lying OUTSIDE the footprint of the planned boxes
            var eligibleTargets = new List<ShellTargetCell>();
            foreach (var tc in input.TargetCells)
            {
                if (tc == null) continue;
                bool insideFootprint = boxes.Any(b => tc.X >= b.minX && tc.X <= b.maxX && tc.Z >= b.minZ && tc.Z <= b.maxZ);
                if (!insideFootprint)
                {
                    eligibleTargets.Add(tc);
                }
            }

            if (eligibleTargets.Count == 0)
            {
                if (input.AnchorCells == null || input.AnchorCells.Count == 0)
                {
                    result.Hints.Add("reachability not checked: no anchor cells supplied");
                }
                result.ReachabilityChecked = false;
                return;
            }

            // Target split: inside the slice (WalkableSnapshot.ContainsKey) vs outside the slice
            var inSliceTargets = new List<ShellTargetCell>();
            foreach (var target in eligibleTargets)
            {
                long targetKey = Pack(target.X, target.Z);
                if (input.WalkableSnapshot.ContainsKey(targetKey))
                {
                    inSliceTargets.Add(target);
                }
                else
                {
                    result.ReachabilityUnverified.Add($"{target.Kind} ({target.X},{target.Z}) (outside sampled area)");
                    result.TargetsUnverified++;
                }
            }

            // Anchor check
            if (input.AnchorCells == null || input.AnchorCells.Count == 0)
            {
                result.Hints.Add("reachability not checked: no anchor cells supplied");
                result.ReachabilityChecked = false;
                result.TargetsConsidered = 0;
                return;
            }

            if (anchorsInSlice == 0)
            {
                result.Hints.Add("reachability not checked: no colonist anchor inside sampled area");
                result.ReachabilityChecked = false;
                result.TargetsConsidered = 0;
                return;
            }

            if (inSliceTargets.Count == 0)
            {
                result.ReachabilityChecked = false;
                result.TargetsConsidered = 0;
                return;
            }

            // preBuild = a copy of WalkableSnapshot with an ExistingWallCells overlay (=false).
            // BlockedCells is a placement ban on the site, not a walking obstacle (trees/rubble are passable).
            var preBuildWalkable = new Dictionary<long, bool>(input.WalkableSnapshot);
            if (input.ExistingWallCells != null)
            {
                foreach (var ek in input.ExistingWallCells)
                {
                    if (preBuildWalkable.ContainsKey(ek))
                    {
                        preBuildWalkable[ek] = false;
                    }
                }
            }

            // postBuild = the same, plus cells with role == "wall" => false and role == "door" => true
            var postBuildWalkable = new Dictionary<long, bool>(preBuildWalkable);
            foreach (var c in result.Cells)
            {
                long cKey = Pack(c.X, c.Z);
                if (postBuildWalkable.ContainsKey(cKey))
                {
                    if (c.Role == "wall") postBuildWalkable[cKey] = false;
                    else if (c.Role == "door") postBuildWalkable[cKey] = true;
                }
            }
            foreach (var c in result.AlreadyPlanned)
            {
                long cKey = Pack(c.X, c.Z);
                if (postBuildWalkable.ContainsKey(cKey))
                {
                    if (c.Role == "wall") postBuildWalkable[cKey] = false;
                    else if (c.Role == "door") postBuildWalkable[cKey] = true;
                }
            }

            // 4-connected BFS from all AnchorCells
            var preVisited = RunBfs(input.AnchorCells, preBuildWalkable, input.MapWidth, input.MapHeight);
            var postVisited = RunBfs(input.AnchorCells, postBuildWalkable, input.MapWidth, input.MapHeight);

            result.ReachabilityChecked = true;
            result.TargetsConsidered = inSliceTargets.Count;

            foreach (var target in inSliceTargets)
            {
                long targetKey = Pack(target.X, target.Z);
                if (!preVisited.Contains(targetKey))
                {
                    result.AlreadyUnreachable.Add($"{target.Kind} ({target.X},{target.Z})");
                    if (result.ReachabilityWindowLimited)
                    {
                        result.Hints.Add($"cannot reach {target.Kind} ({target.X},{target.Z}) within the sampled area (before this order)");
                    }
                    else
                    {
                        result.Hints.Add($"already unreachable before this order: {target.Kind} ({target.X},{target.Z})");
                    }
                }
                else if (!postVisited.Contains(targetKey))
                {
                    result.UnreachableAfterBuild.Add($"{target.Kind} ({target.X},{target.Z})");
                    result.Errors.Add($"unreachable after build: {target.Kind} at ({target.X},{target.Z})");
                    result.Ok = false;

                    FindDoorMoveHint(input, result, boxes, target, postBuildWalkable);
                }
            }
        }

        private static HashSet<long> RunBfs(List<long> anchors, Dictionary<long, bool> walkable, int mapWidth, int mapHeight)
        {
            var visited = new HashSet<long>();
            var queue = new Queue<long>();

            if (anchors != null)
            {
                foreach (var a in anchors)
                {
                    if (walkable.TryGetValue(a, out bool w) && w)
                    {
                        if (visited.Add(a)) queue.Enqueue(a);
                    }
                }
            }

            while (queue.Count > 0)
            {
                long curKey = queue.Dequeue();
                (int cx, int cz) = Unpack(curKey);

                var neighbors = new (int x, int z)[]
                {
                    (cx + 1, cz),
                    (cx - 1, cz),
                    (cx, cz + 1),
                    (cx, cz - 1)
                };

                foreach (var n in neighbors)
                {
                    if (mapWidth > 0 && mapHeight > 0)
                    {
                        if (n.x < 0 || n.x >= mapWidth || n.z < 0 || n.z >= mapHeight) continue;
                    }

                    long nKey = Pack(n.x, n.z);
                    if (visited.Contains(nKey)) continue;

                    if (walkable.TryGetValue(nKey, out bool isWalkable) && isWalkable)
                    {
                        visited.Add(nKey);
                        queue.Enqueue(nKey);
                    }
                }
            }

            return visited;
        }

        private static void FindDoorMoveHint(
            ShellPlanInput input,
            ShellPlanResult result,
            List<(int minX, int minZ, int maxX, int maxZ, int w, int h, ShellBoxSpec spec)> boxes,
            ShellTargetCell target,
            Dictionary<long, bool> baseWalkable)
        {
            long targetKey = Pack(target.X, target.Z);

            var plannedDoorKeys = new HashSet<long>();
            foreach (var c in result.Cells)
            {
                if (c.Role == "door") plannedDoorKeys.Add(Pack(c.X, c.Z));
            }

            // Enumeration: deterministic order North, South, East, West, then offset
            var sideOrder = new string[] { "north", "south", "east", "west" };

            foreach (var b in boxes)
            {
                foreach (var side in sideOrder)
                {
                    int len = (side == "north" || side == "south") ? b.w : b.h;

                    for (int off = 1; off <= len - 2; off++)
                    {
                        int candX = 0, candZ = 0;
                        switch (side)
                        {
                            case "north":
                                candX = b.minX + off;
                                candZ = b.maxZ;
                                break;
                            case "south":
                                candX = b.minX + off;
                                candZ = b.minZ;
                                break;
                            case "east":
                                candX = b.maxX;
                                candZ = b.minZ + off;
                                break;
                            case "west":
                                candX = b.minX;
                                candZ = b.minZ + off;
                                break;
                        }

                        long candKey = Pack(candX, candZ);
                        if (!baseWalkable.ContainsKey(candKey)) continue;
                        if (input.ExistingWallCells != null && input.ExistingWallCells.Contains(candKey)) continue;
                        if (input.BlockedCells != null && input.BlockedCells.Contains(candKey)) continue;
                        if (plannedDoorKeys.Contains(candKey)) continue;

                        // Check reachability by making candKey a door (walkable = true)
                        var testWalkable = new Dictionary<long, bool>(baseWalkable);
                        testWalkable[candKey] = true;

                        var testVisited = RunBfs(input.AnchorCells, testWalkable, input.MapWidth, input.MapHeight);
                        if (testVisited.Contains(targetKey))
                        {
                            result.Hints.Add($"move the door to ({candX},{candZ}) on wall {side}");
                            return;
                        }
                    }
                }
            }

            result.Hints.Add($"no door position on the planned walls reaches {target.Kind} at ({target.X},{target.Z}); shift the box or leave a gap");
        }
    }
}
