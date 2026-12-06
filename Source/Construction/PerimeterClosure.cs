using System;
using System.Collections.Generic;
using System.Linq;

namespace RimAssistant.Construction
{
    public sealed class PerimeterCellPlan
    {
        public int X;
        public int Z;
        public string Role;
        public string ExpectedDef;
    }

    public sealed class PerimeterCellFact
    {
        public string Kind;
        public string DefName;
    }

    public sealed class PerimeterHole
    {
        public int X;
        public int Z;
        public string Role;
        public string ExpectedDef;
        public string Reason;
        public string Blocker;
        public string Hint;
    }

    public sealed class PerimeterPlanList : List<PerimeterCellPlan>
    {
        public bool RingInferred;
        public string Note;

        public PerimeterPlanList() : base() { }
        public PerimeterPlanList(int capacity) : base(capacity) { }
        public PerimeterPlanList(IEnumerable<PerimeterCellPlan> collection) : base(collection) { }
    }

    public sealed class PerimeterReport
    {
        public int Expected;
        public int Built;
        public int InProgress;
        public int Holes;
        public bool Closed;
        public bool RingInferred;
        public string Note;
        public List<PerimeterHole> HoleList;
        public List<PerimeterCellPlan> ExpectedCells;
    }

    public static class PerimeterClosure
    {
        public const string KindBuiltWall = "built_wall";
        public const string KindBuiltDoor = "built_door";
        public const string KindBlueprint = "blueprint";
        public const string KindFrame = "frame";
        public const string KindEmpty = "empty";
        public const string KindPlant = "plant";
        public const string KindRock = "rock";
        public const string KindWater = "water";
        public const string KindRubble = "rubble";
        public const string KindItem = "item";
        public const string KindOtherBuilding = "other_building";
        public const string KindOutOfMap = "out_of_map";

        public const string RoleWall = "Wall";
        public const string RoleDoor = "Door";

        public const string StatusClosed = "closed";
        public const string StatusInProgress = "in_progress";
        public const string StatusPerimeterOpen = "perimeter_open";

        public const string NoteRingInferred = "perimeter expected from the project rect ring";
        public const string NoteRingNotInferred = "planned wall cells lie outside the rect ring; expected perimeter taken from the plan";
        public const string NoteNoPerimeter = "project has no wall or door cells; perimeter not applicable";
        public const string NoteInProgressFurniture = "perimeter not closed: cells still under construction (blueprint/frame)";

        public static string InProgressFurnitureNote(int inProgress)
        {
            return $"perimeter not closed: {inProgress} cells still under construction (blueprint/frame)";
        }

        public static bool MayPlaceFurniture(PerimeterReport report)
        {
            return report != null && report.Closed;
        }

        public static List<PerimeterCellPlan> RectRing(int minX, int minZ, int maxX, int maxZ)
        {
            int rMinX = Math.Min(minX, maxX);
            int rMaxX = Math.Max(minX, maxX);
            int rMinZ = Math.Min(minZ, maxZ);
            int rMaxZ = Math.Max(minZ, maxZ);

            var ring = new List<PerimeterCellPlan>();
            for (int x = rMinX; x <= rMaxX; x++)
            {
                for (int z = rMinZ; z <= rMaxZ; z++)
                {
                    if (x == rMinX || x == rMaxX || z == rMinZ || z == rMaxZ)
                    {
                        ring.Add(new PerimeterCellPlan
                        {
                            X = x,
                            Z = z,
                            Role = RoleWall,
                            ExpectedDef = null
                        });
                    }
                }
            }
            return ring;
        }

        public static bool RingCoversShell(IList<PerimeterCellPlan> shellCells, IList<PerimeterCellPlan> ring)
        {
            if (ring == null || ring.Count == 0) return false;
            if (shellCells == null || shellCells.Count == 0) return false;

            var ringCoords = new HashSet<(int, int)>();
            for (int i = 0; i < ring.Count; i++)
            {
                var r = ring[i];
                if (r != null)
                {
                    ringCoords.Add((r.X, r.Z));
                }
            }

            for (int i = 0; i < shellCells.Count; i++)
            {
                var s = shellCells[i];
                if (s == null || !ringCoords.Contains((s.X, s.Z)))
                {
                    return false;
                }
            }

            return true;
        }

        public static PerimeterPlanList BuildExpected(IList<PerimeterCellPlan> shellCells, int minX, int minZ, int maxX, int maxZ)
        {
            var dedupedShell = new List<PerimeterCellPlan>();
            var seen = new HashSet<(int, int)>();
            if (shellCells != null)
            {
                for (int i = 0; i < shellCells.Count; i++)
                {
                    var cell = shellCells[i];
                    if (cell == null) continue;
                    if (cell.Role != RoleWall && cell.Role != RoleDoor) continue;
                    if (seen.Add((cell.X, cell.Z)))
                    {
                        dedupedShell.Add(new PerimeterCellPlan
                        {
                            X = cell.X,
                            Z = cell.Z,
                            Role = cell.Role,
                            ExpectedDef = cell.ExpectedDef
                        });
                    }
                }
            }

            int rMinX = Math.Min(minX, maxX);
            int rMaxX = Math.Max(minX, maxX);
            int rMinZ = Math.Min(minZ, maxZ);
            int rMaxZ = Math.Max(minZ, maxZ);

            if (dedupedShell.Count > 0)
            {
                var ring = RectRing(rMinX, rMinZ, rMaxX, rMaxZ);
                if (RingCoversShell(dedupedShell, ring))
                {
                    var planLookup = new Dictionary<(int, int), PerimeterCellPlan>();
                    for (int i = 0; i < dedupedShell.Count; i++)
                    {
                        var c = dedupedShell[i];
                        planLookup[(c.X, c.Z)] = c;
                    }

                    var result = new PerimeterPlanList(ring.Count)
                    {
                        RingInferred = true,
                        Note = NoteRingInferred
                    };

                    for (int i = 0; i < ring.Count; i++)
                    {
                        var r = ring[i];
                        if (planLookup.TryGetValue((r.X, r.Z), out var existing))
                        {
                            result.Add(new PerimeterCellPlan
                            {
                                X = r.X,
                                Z = r.Z,
                                Role = existing.Role,
                                ExpectedDef = existing.ExpectedDef
                            });
                        }
                        else
                        {
                            result.Add(new PerimeterCellPlan
                            {
                                X = r.X,
                                Z = r.Z,
                                Role = RoleWall,
                                ExpectedDef = null
                            });
                        }
                    }

                    return result;
                }
                else
                {
                    var result = new PerimeterPlanList(dedupedShell.Count)
                    {
                        RingInferred = false,
                        Note = NoteRingNotInferred
                    };
                    for (int i = 0; i < dedupedShell.Count; i++)
                    {
                        var c = dedupedShell[i];
                        result.Add(new PerimeterCellPlan
                        {
                            X = c.X,
                            Z = c.Z,
                            Role = c.Role,
                            ExpectedDef = c.ExpectedDef
                        });
                    }
                    return result;
                }
            }
            else
            {
                bool hasInterior = (rMaxX - rMinX >= 2) && (rMaxZ - rMinZ >= 2);
                if (hasInterior)
                {
                    var ring = RectRing(rMinX, rMinZ, rMaxX, rMaxZ);
                    var result = new PerimeterPlanList(ring.Count)
                    {
                        RingInferred = true,
                        Note = NoteRingInferred
                    };
                    for (int i = 0; i < ring.Count; i++)
                    {
                        var r = ring[i];
                        result.Add(new PerimeterCellPlan
                        {
                            X = r.X,
                            Z = r.Z,
                            Role = RoleWall,
                            ExpectedDef = null
                        });
                    }
                    return result;
                }
                else
                {
                    return new PerimeterPlanList(0)
                    {
                        RingInferred = false,
                        Note = NoteNoPerimeter
                    };
                }
            }
        }

        public static PerimeterReport Evaluate(IList<PerimeterCellPlan> expectedCells, Func<PerimeterCellPlan, PerimeterCellFact> factOf)
        {
            var report = new PerimeterReport
            {
                Expected = expectedCells != null ? expectedCells.Count : 0,
                Built = 0,
                InProgress = 0,
                Holes = 0,
                Closed = true,
                RingInferred = false,
                Note = null,
                HoleList = new List<PerimeterHole>(),
                ExpectedCells = expectedCells != null ? new List<PerimeterCellPlan>(expectedCells) : new List<PerimeterCellPlan>()
            };

            if (expectedCells is PerimeterPlanList planList)
            {
                report.RingInferred = planList.RingInferred;
                report.Note = planList.Note;
            }
            else if (expectedCells == null || expectedCells.Count == 0)
            {
                report.Note = NoteNoPerimeter;
            }

            if (expectedCells == null || expectedCells.Count == 0)
            {
                report.Closed = true;
                return report;
            }

            for (int i = 0; i < expectedCells.Count; i++)
            {
                var cell = expectedCells[i];
                var fact = factOf != null ? factOf(cell) : null;
                if (fact == null)
                {
                    fact = new PerimeterCellFact { Kind = KindEmpty };
                }

                string kind = fact.Kind ?? KindEmpty;

                if (IsBuiltKind(kind))
                {
                    report.Built++;
                }
                else if (IsUnderConstructionKind(kind))
                {
                    report.InProgress++;
                }
                else
                {
                    report.Holes++;
                    report.HoleList.Add(new PerimeterHole
                    {
                        X = cell.X,
                        Z = cell.Z,
                        Role = cell.Role,
                        ExpectedDef = cell.ExpectedDef,
                        Reason = HoleReason(cell, fact),
                        Blocker = kind,
                        Hint = BlockerHint(kind)
                    });
                }
            }

            report.Closed = (report.Holes == 0 && report.InProgress == 0);
            return report;
        }

        public static bool IsBuiltKind(string kind)
        {
            return string.Equals(kind, KindBuiltWall, StringComparison.Ordinal) ||
                   string.Equals(kind, KindBuiltDoor, StringComparison.Ordinal);
        }

        public static bool IsUnderConstructionKind(string kind)
        {
            return string.Equals(kind, KindBlueprint, StringComparison.Ordinal) ||
                   string.Equals(kind, KindFrame, StringComparison.Ordinal);
        }

        public static string HoleReason(PerimeterCellPlan cell, PerimeterCellFact fact)
        {
            int x = cell != null ? cell.X : 0;
            int z = cell != null ? cell.Z : 0;
            string kind = fact?.Kind ?? KindEmpty;
            string defName = fact?.DefName;

            switch (kind)
            {
                case KindOutOfMap:
                    return $"cell ({x},{z}) is outside the map";

                case KindEmpty:
                    if (cell != null && string.Equals(cell.Role, RoleDoor, StringComparison.Ordinal))
                    {
                        return $"no Door built at ({x},{z})";
                    }
                    return $"no Wall built at ({x},{z})";

                case KindPlant:
                case KindRock:
                case KindWater:
                case KindRubble:
                case KindItem:
                case KindOtherBuilding:
                    if (!string.IsNullOrWhiteSpace(defName))
                    {
                        return $"{kind} {defName} blocks ({x},{z})";
                    }
                    return $"{kind} blocks ({x},{z})";

                default:
                    return $"unknown world state at ({x},{z})";
            }
        }

        public static string BlockerHint(string kind)
        {
            if (kind == null) return null;
            switch (kind)
            {
                case KindPlant:
                    return "call designate_area kind=harvest or chop_wood";
                case KindRock:
                    return "call designate_area kind=mine";
                case KindWater:
                    return "move the site away from water";
                case KindItem:
                    return "call haul_items";
                case KindRubble:
                case KindOtherBuilding:
                    return "clear the cell before placing the blueprint";
                case KindEmpty:
                    return "call place_blueprint";
                case KindOutOfMap:
                    return "move the site inside the map";
                case KindBuiltWall:
                case KindBuiltDoor:
                case KindBlueprint:
                case KindFrame:
                default:
                    return null;
            }
        }

        public static string ClosureStatus(PerimeterReport report)
        {
            if (report == null || report.Closed)
            {
                return StatusClosed;
            }
            if (report.Holes == 0)
            {
                return StatusInProgress;
            }
            return StatusPerimeterOpen;
        }
    }
}
