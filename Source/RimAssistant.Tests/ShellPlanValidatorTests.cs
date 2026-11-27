using System;
using System.Collections.Generic;
using System.Linq;
using RimAssistant.Construction;
using Xunit;

namespace RimAssistant.Tests
{
    public class ShellPlanValidatorTests
    {
        private sealed class ParsedMap
        {
            public int Width;
            public int Height;
            public HashSet<long> ExistingWallCells = new HashSet<long>();
            public HashSet<long> BlockedCells = new HashSet<long>();
            public Dictionary<long, string> BlockedCellInfo = new Dictionary<long, string>();
            public HashSet<long> BlockedFloorCells = new HashSet<long>();
            public HashSet<long> AlreadyPlannedCells = new HashSet<long>();
            public Dictionary<long, bool> WalkableSnapshot = new Dictionary<long, bool>();
            public List<long> AnchorCells = new List<long>();
            public List<ShellTargetCell> TargetCells = new List<ShellTargetCell>();
            public int SampledMargin = ShellPlanValidator.SampleBoundsMarginCells;
            public bool SampledClampedToMap;
            public int SampleWindowMinX, SampleWindowMinZ, SampleWindowMaxX, SampleWindowMaxZ;

            public ShellPlanInput CreateInput(
                List<ShellBoxSpec> boxes,
                DefCostSpec wall = null,
                DefCostSpec floor = null,
                DefCostSpec door = null,
                string wallStuff = null,
                List<string> wallStuffCategories = null)
            {
                if (wallStuff != null && wallStuffCategories == null)
                {
                    if (string.Equals(wallStuff, "WoodLog", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(wallStuff, "Woody", StringComparison.OrdinalIgnoreCase))
                    {
                        wallStuffCategories = new List<string> { "Woody" };
                    }
                    else if (string.Equals(wallStuff, "Steel", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(wallStuff, "Metallic", StringComparison.OrdinalIgnoreCase))
                    {
                        wallStuffCategories = new List<string> { "Metallic" };
                    }
                    else if (string.Equals(wallStuff, "Gold", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(wallStuff, "Precious", StringComparison.OrdinalIgnoreCase))
                    {
                        wallStuffCategories = new List<string> { "Precious" };
                    }
                    else if (wallStuff.StartsWith("Blocks", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(wallStuff, "Stony", StringComparison.OrdinalIgnoreCase))
                    {
                        wallStuffCategories = new List<string> { "Stony" };
                    }
                }

                return new ShellPlanInput
                {
                    Boxes = boxes,
                    Wall = wall ?? DefaultWallSpec(),
                    Floor = floor ?? DefaultFloorSpec(),
                    Door = door ?? DefaultDoorSpec(),
                    WallStuffDefName = wallStuff,
                    WallStuffCategories = wallStuffCategories,
                    ReuseExistingWalls = true,
                    ExistingWallCells = ExistingWallCells,
                    BlockedCells = BlockedCells,
                    BlockedCellInfo = BlockedCellInfo,
                    BlockedFloorCells = BlockedFloorCells,
                    AlreadyPlannedCells = AlreadyPlannedCells,
                    MapWidth = Width,
                    MapHeight = Height,
                    WalkableSnapshot = WalkableSnapshot,
                    AnchorCells = AnchorCells,
                    TargetCells = TargetCells,
                    SampledMargin = SampledMargin,
                    SampledClampedToMap = SampledClampedToMap,
                    SampleWindowMinX = SampleWindowMinX,
                    SampleWindowMinZ = SampleWindowMinZ,
                    SampleWindowMaxX = SampleWindowMaxX,
                    SampleWindowMaxZ = SampleWindowMaxZ
                };
            }
        }

        private static DefCostSpec DefaultWallSpec()
        {
            return new DefCostSpec
            {
                DefName = "Wall",
                StuffCount = 5,
                StuffCategories = new List<string> { "Woody", "Stony", "Metallic" },
                ResearchReady = true
            };
        }

        private static DefCostSpec DefaultFloorSpec()
        {
            return new DefCostSpec
            {
                DefName = "Concrete",
                Fixed = new List<CostEntry> { new CostEntry { DefName = "Steel", Count = 1 } },
                ResearchReady = true
            };
        }

        private static DefCostSpec DefaultDoorSpec()
        {
            return new DefCostSpec
            {
                DefName = "Door",
                StuffCount = 25,
                StuffCategories = new List<string> { "Woody", "Stony", "Metallic" },
                ResearchReady = true
            };
        }

        private static ParsedMap Parse(string[] rows)
        {
            var map = new ParsedMap();
            if (rows == null || rows.Length == 0) return map;

            map.Height = rows.Length;
            map.Width = rows[0].Length;

            for (int z = 0; z < rows.Length; z++)
            {
                string row = rows[z];
                for (int x = 0; x < row.Length; x++)
                {
                    char c = row[x];
                    long key = ShellPlanValidator.Pack(x, z);

                    switch (c)
                    {
                        case '.':
                            map.WalkableSnapshot[key] = true;
                            break;
                        case '#':
                            map.ExistingWallCells.Add(key);
                            map.WalkableSnapshot[key] = false;
                            break;
                        case 'T':
                            map.BlockedCells.Add(key);
                            map.BlockedCellInfo[key] = "tree:Oak";
                            map.WalkableSnapshot[key] = false;
                            break;
                        case 'R':
                            map.BlockedCells.Add(key);
                            map.BlockedCellInfo[key] = "rubble";
                            map.WalkableSnapshot[key] = true;
                            break;
                        case 'K':
                            map.BlockedCells.Add(key);
                            map.BlockedCellInfo[key] = "rock";
                            map.WalkableSnapshot[key] = false;
                            break;
                        case 'W':
                            map.BlockedCells.Add(key);
                            map.BlockedCellInfo[key] = "building:Other";
                            map.BlockedFloorCells.Add(key);
                            map.WalkableSnapshot[key] = false;
                            break;
                        case 'B':
                            map.TargetCells.Add(new ShellTargetCell { X = x, Z = z, Kind = "bed" });
                            map.WalkableSnapshot[key] = true;
                            break;
                        case 'X':
                            map.TargetCells.Add(new ShellTargetCell { X = x, Z = z, Kind = "worktable" });
                            map.WalkableSnapshot[key] = true;
                            break;
                        case 'S':
                            map.TargetCells.Add(new ShellTargetCell { X = x, Z = z, Kind = "stockpile" });
                            map.WalkableSnapshot[key] = true;
                            break;
                        case 'G':
                            map.TargetCells.Add(new ShellTargetCell { X = x, Z = z, Kind = "growing" });
                            map.WalkableSnapshot[key] = true;
                            break;
                        case '~':
                            map.WalkableSnapshot[key] = false;
                            break;
                        case 'A':
                            map.AnchorCells.Add(key);
                            map.WalkableSnapshot[key] = true;
                            break;
                        default:
                            map.WalkableSnapshot[key] = true;
                            break;
                    }
                }
            }

            return map;
        }

        // 1. Perimeter and corners of a correct 5x5 (WallCellsToBuild=15, DoorCells=1, FloorCells=9, CellsTotal=25)
        [Fact]
        public void Validate_Correct5x5_GeometryAndCounts()
        {
            var map = Parse(new[]
            {
                ".......",
                ".......",
                ".......",
                ".......",
                ".......",
                ".......",
                "......."
            });

            var boxes = new List<ShellBoxSpec>
            {
                new ShellBoxSpec
                {
                    MinX = 1, MinZ = 1, MaxX = 5, MaxZ = 5,
                    FloorMaterial = "Concrete"
                }
            };

            var input = map.CreateInput(boxes);
            var result = ShellPlanValidator.Validate(input);

            Assert.True(result.Ok);
            Assert.Equal("ok", result.Status);
            Assert.Empty(result.Errors);

            // 5x5 perimeter = 16 cells. With 1 auto-door: 15 walls to build + 1 door = 16 perimeter.
            Assert.Equal(15, result.WallCellsToBuild);
            Assert.Equal(1, result.DoorCells);
            Assert.Equal(9, result.FloorCells);
            Assert.Equal(25, result.CellsTotal);
            Assert.Equal(0, result.SharedWallCells);

            // All 4 corners must be walls
            var corners = new[] { (1, 1), (5, 1), (1, 5), (5, 5) };
            foreach (var (cx, cz) in corners)
            {
                var cornerCell = result.Cells.FirstOrDefault(c => c.X == cx && c.Z == cz);
                Assert.NotNull(cornerCell);
                Assert.Equal("wall", cornerCell.Role);
            }
        }

        // 2. 1x1 and 2x5 => minimum error
        [Fact]
        public void Validate_DegenerateBoxes_MinimumSizeError()
        {
            var map = Parse(new[] { "......." });

            var boxes = new List<ShellBoxSpec>
            {
                new ShellBoxSpec { MinX = 2, MinZ = 2, MaxX = 2, MaxZ = 2 },
                new ShellBoxSpec { MinX = 0, MinZ = 0, MaxX = 1, MaxZ = 4 }
            };

            var input = map.CreateInput(boxes);
            var result = ShellPlanValidator.Validate(input);

            Assert.False(result.Ok);
            Assert.Equal("invalid", result.Status);
            Assert.Contains("box 0 must be at least 3x3 cells", result.Errors);
            Assert.Contains("box 1 must be at least 3x3 cells", result.Errors);
        }

        // 3. Empty boxes => no boxes in plan
        [Fact]
        public void Validate_EmptyBoxes_NoBoxesError()
        {
            var input = new ShellPlanInput { Boxes = new List<ShellBoxSpec>() };
            var result = ShellPlanValidator.Validate(input);

            Assert.False(result.Ok);
            Assert.Equal("invalid", result.Status);
            Assert.Contains("no boxes in plan", result.Errors);
        }

        // 4. Null-input without exceptions
        [Fact]
        public void Validate_NullInput_NoException()
        {
            var result = ShellPlanValidator.Validate(null);

            Assert.NotNull(result);
            Assert.False(result.Ok);
            Assert.Equal("invalid", result.Status);
            Assert.Contains("no boxes in plan", result.Errors);
        }

        // 5. Offset 0 => text ... is a corner; use offset >= 1
        [Fact]
        public void Validate_DoorOffset0_CornerError()
        {
            var map = Parse(new[] { "......." });
            var boxes = new List<ShellBoxSpec>
            {
                new ShellBoxSpec
                {
                    MinX = 1, MinZ = 1, MaxX = 5, MaxZ = 5,
                    Doors = new List<ShellDoorSpec>
                    {
                        new ShellDoorSpec { Wall = "south", Offset = 0 }
                    }
                }
            };

            var input = map.CreateInput(boxes);
            var result = ShellPlanValidator.Validate(input);

            Assert.False(result.Ok);
            Assert.Contains("door south offset 0 is a corner; use offset >= 1", result.Errors);
        }

        // 6. Offset past the wall end => outside the wall; valid offsets are ...
        [Fact]
        public void Validate_DoorOffsetPastEnd_OutsideWallError()
        {
            var map = Parse(new[] { "......." });
            var boxes = new List<ShellBoxSpec>
            {
                new ShellBoxSpec
                {
                    MinX = 1, MinZ = 1, MaxX = 5, MaxZ = 5,
                    Doors = new List<ShellDoorSpec>
                    {
                        new ShellDoorSpec { Wall = "south", Offset = 5 }
                    }
                }
            };

            var input = map.CreateInput(boxes);
            var result = ShellPlanValidator.Validate(input);

            Assert.False(result.Ok);
            Assert.Contains("door south offset 5 is outside the wall; valid offsets are 0..4", result.Errors);
        }

        // 7. Door "not on the selected wall" (east wall 3x3 has the only valid offset 1; offset 2 => corner/outside)
        [Fact]
        public void Validate_DoorNotOnSelectedWall_OutsideOrCornerError()
        {
            var map = Parse(new[] { "......." });
            var boxes = new List<ShellBoxSpec>
            {
                new ShellBoxSpec
                {
                    MinX = 0, MinZ = 0, MaxX = 2, MaxZ = 2,
                    Doors = new List<ShellDoorSpec>
                    {
                        new ShellDoorSpec { Wall = "east", Offset = 2 }
                    }
                }
            };

            var input = map.CreateInput(boxes);
            var result = ShellPlanValidator.Validate(input);

            Assert.False(result.Ok);
            // On a 3x3 wall offset 2 is the second corner, only offset 1 is allowed for a door
            Assert.Contains("door east offset 2 is a corner; use offset <= 1", result.Errors);

            // And offset 3 is physically outside the wall
            boxes[0].Doors = new List<ShellDoorSpec> { new ShellDoorSpec { Wall = "east", Offset = 3 } };
            result = ShellPlanValidator.Validate(map.CreateInput(boxes));
            Assert.Contains("door east offset 3 is outside the wall; valid offsets are 0..2", result.Errors);
        }

        // 8. Auto-door deterministically at the south center
        [Fact]
        public void Validate_AutoDoor_DeterministicOnSouthCenter()
        {
            var map = Parse(new[] { "......." });
            var boxes = new List<ShellBoxSpec>
            {
                new ShellBoxSpec { MinX = 1, MinZ = 1, MaxX = 5, MaxZ = 5 }
            };

            var input = map.CreateInput(boxes);
            var result = ShellPlanValidator.Validate(input);

            Assert.True(result.Ok);
            // 5x5 from (1,1) to (5,5): South side z=1, middle x=(1+5)/2=3
            var door = result.Cells.FirstOrDefault(c => c.Role == "door");
            Assert.NotNull(door);
            Assert.Equal(3, door.X);
            Assert.Equal(1, door.Z);
        }

        // 9. Two boxes with a shared wall => the wall is not doubled + SharedWallCells == 1 (or 5)
        [Fact]
        public void Validate_TwoBoxes_SharedWallNotDuplicated()
        {
            var map = Parse(new[] { "........." });

            // Scenario 1: two 5x5 boxes touch exactly at one corner (4, 4)
            // Perimeter(A) = 16, Perimeter(B) = 16, shared cell = 1 -> SharedWallCells == 1, unique perimeter = 16+16-1 = 31
            var boxesCorner = new List<ShellBoxSpec>
            {
                new ShellBoxSpec { MinX = 0, MinZ = 0, MaxX = 4, MaxZ = 4 },
                new ShellBoxSpec { MinX = 4, MinZ = 4, MaxX = 8, MaxZ = 8 }
            };

            var resCorner = ShellPlanValidator.Validate(map.CreateInput(boxesCorner));
            Assert.True(resCorner.Ok);
            Assert.Equal(1, resCorner.SharedWallCells);

            // Cell (4,4) enters Cells exactly once
            int cell44Count = resCorner.Cells.Count(c => c.X == 4 && c.Z == 4);
            Assert.Equal(1, cell44Count);

            // Scenario 2: two 5x5 boxes touch along the whole wall at x=4 from z=0 to z=4 (5 cells)
            // Perimeter(A) = 16, Perimeter(B) = 16, shared cells = 5 -> SharedWallCells == 5, unique perimeter = 16+16-5 = 27
            var boxesSide = new List<ShellBoxSpec>
            {
                new ShellBoxSpec { MinX = 0, MinZ = 0, MaxX = 4, MaxZ = 4 },
                new ShellBoxSpec { MinX = 4, MinZ = 0, MaxX = 8, MaxZ = 4 }
            };

            var resSide = ShellPlanValidator.Validate(map.CreateInput(boxesSide));
            Assert.True(resSide.Ok);
            Assert.Equal(5, resSide.SharedWallCells);

            // No cell of the wall x=4 is doubled
            for (int z = 0; z <= 4; z++)
            {
                int count = resSide.Cells.Count(c => c.X == 4 && c.Z == z);
                Assert.True(count <= 1, $"Cell (4,{z}) duplicated: {count}");
            }
        }

        // 10. L-shaped configuration => the floor fills both wings without holes
        [Fact]
        public void Validate_LShapedConfiguration_FloorFillsBothWings()
        {
            var map = Parse(new[] { "......." });

            // Wing 1: 7x4 from (0,0) to (6,3); interior x in 1..5, z in 1..2 (10 cells)
            // Wing 2: 4x4 from (0,3) to (3,6); interior x in 1..2, z in 4..5 (4 cells)
            var boxes = new List<ShellBoxSpec>
            {
                new ShellBoxSpec { MinX = 0, MinZ = 0, MaxX = 6, MaxZ = 3, FloorMaterial = "Concrete" },
                new ShellBoxSpec { MinX = 0, MinZ = 3, MaxX = 3, MaxZ = 6, FloorMaterial = "Concrete" }
            };

            var input = map.CreateInput(boxes);
            var result = ShellPlanValidator.Validate(input);

            Assert.True(result.Ok);
            Assert.Equal(14, result.FloorCells); // 10 + 4 = 14 floor cells
            var floorCells = result.Cells.Where(c => c.Role == "floor").ToList();
            Assert.Equal(14, floorCells.Count);

            // Check that the floor exists in both wings
            Assert.Contains(floorCells, c => c.X == 5 && c.Z == 1); // right edge of wing 1
            Assert.Contains(floorCells, c => c.X == 1 && c.Z == 5); // top edge of wing 2
        }

        // 11. Flood fill does not leak through a closed perimeter
        [Fact]
        public void Validate_FloodFill_DoesNotLeakThroughClosedPerimeter()
        {
            var map = Parse(new[] { "......." });
            var boxes = new List<ShellBoxSpec>
            {
                new ShellBoxSpec { MinX = 1, MinZ = 1, MaxX = 5, MaxZ = 5, FloorMaterial = "Concrete" }
            };

            var input = map.CreateInput(boxes);
            var result = ShellPlanValidator.Validate(input);

            Assert.True(result.Ok);
            Assert.Equal(9, result.FloorCells);

            // All floor cells are strictly inside (2..4, 2..4)
            foreach (var cell in result.Cells.Where(c => c.Role == "floor"))
            {
                Assert.InRange(cell.X, 2, 4);
                Assert.InRange(cell.Z, 2, 4);
            }
        }

        // 12. BFS: a ring of walls cuts off the bed (B outside the patch, anchor A outside the ring, the only passage is the door) => unreachable error + hint move the door to
        [Fact]
        public void Validate_BFS_RingCutsOffBed_ErrorAndHint()
        {
            // ASCII fixture 1: the box wall cuts bed B off from anchor A
            // z grows upward along the rows from 0 to 6
            // z=0: water (impassable)
            // z=1: A at (0,1), wall # at (3,1), B at (6,1)
            // z=2: wall # at (3,2)
            // z=3..5: the box [2..4, 3..5] blocks the corridor
            // z=6: water (impassable)
            var map = Parse(new[]
            {
                "~~~~~~~",
                "A..#..B",
                "...#...",
                ".......",
                ".......",
                ".......",
                "~~~~~~~"
            });

            // A 3x3 box at [2..4, 3..5].
            // Door 1 on West (2, 4) lets the colonist inside.
            // Door 2 on North (3, 5) runs into water, and the East wall (x=4) is solid.
            var boxes = new List<ShellBoxSpec>
            {
                new ShellBoxSpec
                {
                    MinX = 2, MinZ = 3, MaxX = 4, MaxZ = 5,
                    Doors = new List<ShellDoorSpec>
                    {
                        new ShellDoorSpec { Wall = "west", Offset = 1 },
                        new ShellDoorSpec { Wall = "north", Offset = 1 }
                    }
                }
            };

            var input = map.CreateInput(boxes);
            var result = ShellPlanValidator.Validate(input);

            Assert.False(result.Ok);
            Assert.Contains("unreachable after build: bed at (6,1)", result.Errors);
            Assert.Contains("bed (6,1)", result.UnreachableAfterBuild);

            // The hint must suggest moving the door to the East wall (cell (4,4))
            Assert.Contains(result.Hints, h => h.Contains("move the door to (4,4) on wall east"));
        }

        // 13. The same box with a door opposite the anchor => Ok=true
        [Fact]
        public void Validate_BFS_DoorFacingAnchor_Ok()
        {
            // ASCII fixture 2: the same map, but the box door on the East wall connects the corridor
            var map = Parse(new[]
            {
                "~~~~~~~",
                "A..#..B",
                "...#...",
                ".......",
                ".......",
                ".......",
                "~~~~~~~"
            });

            var boxes = new List<ShellBoxSpec>
            {
                new ShellBoxSpec
                {
                    MinX = 2, MinZ = 3, MaxX = 4, MaxZ = 5,
                    Doors = new List<ShellDoorSpec>
                    {
                        new ShellDoorSpec { Wall = "west", Offset = 1 },
                        new ShellDoorSpec { Wall = "east", Offset = 1 }
                    }
                }
            };

            var input = map.CreateInput(boxes);
            var result = ShellPlanValidator.Validate(input);

            Assert.True(result.Ok);
            Assert.Equal("ok", result.Status);
            Assert.Empty(result.Errors);
            Assert.Empty(result.UnreachableAfterBuild);
        }

        // 13b. BFS treats a planned door on an originally impassable cell as passable.
        // Without the line 'else if (c.Role == "door") postBuildWalkable[...] = true;'
        // target B behind the box becomes unreachable, since the only path between the halves of the map
        // runs through the planned doors on cells '~' (WalkableSnapshot=false).
        [Fact]
        public void Validate_BFS_PlannedDoorOnBlockedCell_TreatedAsWalkable()
        {
            var map = Parse(new[]
            {
                "...#...",
                "...#...",
                ".......",
                "A.~.~.B",
                ".......",
                "...#...",
                "...#..."
            });

            var boxes = new List<ShellBoxSpec>
            {
                new ShellBoxSpec
                {
                    MinX = 2, MinZ = 2, MaxX = 4, MaxZ = 4,
                    Doors = new List<ShellDoorSpec>
                    {
                        new ShellDoorSpec { Wall = "west", Offset = 1 },
                        new ShellDoorSpec { Wall = "east", Offset = 1 }
                    }
                }
            };

            var input = map.CreateInput(boxes);
            var result = ShellPlanValidator.Validate(input);

            Assert.True(result.Ok);
            Assert.Empty(result.UnreachableAfterBuild);
            Assert.DoesNotContain(result.Errors, e => e.Contains("unreachable after build"));
        }

        // 14. BFS does not check a target lying inside the build footprint (B inside the ring, anchor outside, entrance blocked => Ok=true)
        [Fact]
        public void Validate_BFS_TargetInsideFootprint_Ignored()
        {
            // Anchor A outside (0, 0). The box 2..4, 2..4.
            // Bed B inside at (3, 3).
            // The door on the north wall (3, 4), but the cell right behind the door (3, 5) is blocked by wall '#'.
            // Thus the entrance into the box from outside is cut off.
            // If B inside the box were checked by BFS, it would be unreachable.
            // But since B is inside the footprint, it is ignored and the result is Ok=true.
            var map = Parse(new[]
            {
                "A......",
                ".......",
                ".......",
                "...B...",
                ".......",
                "...#...",
                "......."
            });

            var boxes = new List<ShellBoxSpec>
            {
                new ShellBoxSpec
                {
                    MinX = 2, MinZ = 2, MaxX = 4, MaxZ = 4,
                    Doors = new List<ShellDoorSpec>
                    {
                        new ShellDoorSpec { Wall = "north", Offset = 1 }
                    }
                }
            };

            var input = map.CreateInput(boxes);
            var result = ShellPlanValidator.Validate(input);

            Assert.True(result.Ok);
            Assert.Empty(result.UnreachableAfterBuild);
            Assert.DoesNotContain(result.Errors, e => e.Contains("unreachable after build"));
        }

        // 15. Stuff Woody/Stony/Metallic are accepted for Wall, foreign stuff => error ... is not a valid wall material; wall 'Wall' accepts: ...
        [Fact]
        public void Validate_WallStuff_AcceptedAndRejected()
        {
            var map = Parse(new[] { "......." });
            var boxes = new List<ShellBoxSpec>
            {
                new ShellBoxSpec { MinX = 1, MinZ = 1, MaxX = 4, MaxZ = 4 }
            };

            // Allowed stuff (WoodLog with the Woody category)
            var inputOk = map.CreateInput(boxes, wallStuff: "WoodLog", wallStuffCategories: new List<string> { "Woody" });
            var resultOk = ShellPlanValidator.Validate(inputOk);
            Assert.True(resultOk.Ok);

            // Disallowed stuff (Gold with the Precious category)
            var inputFail = map.CreateInput(boxes, wallStuff: "Gold", wallStuffCategories: new List<string> { "Precious" });
            var resultFail = ShellPlanValidator.Validate(inputFail);
            Assert.False(resultFail.Ok);
            Assert.Contains("Gold is not a valid wall material; wall 'Wall' accepts: Woody, Stony, Metallic", resultFail.Errors);

            // Empty stuff categories => honest error cannot resolve stuff category
            var inputUnresolved = map.CreateInput(boxes, wallStuff: "WoodLog", wallStuffCategories: new List<string>());
            var resultUnresolved = ShellPlanValidator.Validate(inputUnresolved);
            Assert.False(resultUnresolved.Ok);
            Assert.Contains("cannot resolve stuff category for 'WoodLog'", resultUnresolved.Errors);
        }

        // 16. Research-locked floor => floor 'Concrete' requires Stonecutting (not researched) and Ok=false
        [Fact]
        public void Validate_ResearchLockedFloor_ErrorAndNotOk()
        {
            var map = Parse(new[] { "......." });
            var boxes = new List<ShellBoxSpec>
            {
                new ShellBoxSpec { MinX = 1, MinZ = 1, MaxX = 4, MaxZ = 4, FloorMaterial = "Concrete" }
            };

            var floorSpec = new DefCostSpec
            {
                DefName = "Concrete",
                Fixed = new List<CostEntry> { new CostEntry { DefName = "Steel", Count = 1 } },
                ResearchPrerequisites = new List<string> { "Stonecutting" },
                ResearchReady = false
            };

            var input = map.CreateInput(boxes, floor: floorSpec);
            var result = ShellPlanValidator.Validate(input);

            Assert.False(result.Ok);
            Assert.Contains("floor 'Concrete' requires Stonecutting (not researched)", result.Errors);
        }

        // 17. floor:"none" and FloorMaterial=null => FloorCells=0 and no floor position
        [Fact]
        public void Validate_FloorNoneOrNull_NoFloorCells()
        {
            var map = Parse(new[] { "......." });
            var boxes = new List<ShellBoxSpec>
            {
                new ShellBoxSpec { MinX = 0, MinZ = 0, MaxX = 3, MaxZ = 3, FloorMaterial = "none" },
                new ShellBoxSpec { MinX = 3, MinZ = 0, MaxX = 6, MaxZ = 3, FloorMaterial = null }
            };

            var input = map.CreateInput(boxes);
            var result = ShellPlanValidator.Validate(input);

            Assert.True(result.Ok);
            Assert.Equal(0, result.FloorCells);
            Assert.DoesNotContain(result.Positions, p => p.Role == "floor");
        }

        // 18. An obstacle on the wall => Status="partial", BlockedReasons["tree"]==N, prep chop N trees (call chop_wood)
        [Fact]
        public void Validate_BlockedCellOnWall_PartialAndPrepWork()
        {
            // Tree 'T' on the cell (3, 1) where a wall is planned
            var map = Parse(new[]
            {
                ".......",
                "...T...",
                ".......",
                "......."
            });

            var boxes = new List<ShellBoxSpec>
            {
                new ShellBoxSpec
                {
                    MinX = 1, MinZ = 1, MaxX = 5, MaxZ = 5,
                    Doors = new List<ShellDoorSpec>
                    {
                        new ShellDoorSpec { Wall = "north", Offset = 2 }
                    }
                }
            };

            var input = map.CreateInput(boxes);
            var result = ShellPlanValidator.Validate(input);

            Assert.True(result.Ok);
            Assert.Equal("partial", result.Status);
            Assert.True(result.BlockedCells.Count > 0);
            Assert.Equal(1, result.BlockedReasons["tree"]);
            Assert.Contains("chop 1 trees (call chop_wood)", result.PrepWork);
            Assert.Contains(result.BlockedCells, c => c.X == 3 && c.Z == 1 && c.Role == "wall");
        }

        // 19. A deficit does not break Ok, but gives the hint materials short: ...
        [Fact]
        public void Validate_MaterialDeficit_HintOnlyOkPreserved()
        {
            var map = Parse(new[] { "......." });
            var boxes = new List<ShellBoxSpec>
            {
                new ShellBoxSpec
                {
                    MinX = 1, MinZ = 1, MaxX = 4, MaxZ = 4,
                    Doors = new List<ShellDoorSpec> { new ShellDoorSpec { Wall = "south", Offset = 1 } }
                }
            };

            var input = map.CreateInput(boxes, wallStuff: "Woody");
            // 4x4 perimeter 12 - 1 door = 11 walls * 5 WoodLog = 55. In stock 30.
            input.Available = new Dictionary<string, int>
            {
                { "Woody", 30 }
            };

            var result = ShellPlanValidator.Validate(input);

            Assert.True(result.Ok);
            Assert.Equal("ok", result.Status);
            Assert.True(result.MaterialDeficit["Woody"] > 0);
            Assert.Contains(result.Hints, h => h.StartsWith("materials short: Woody missing"));
        }

        // 20. Pack/Unpack at negative coordinates
        [Fact]
        public void Validate_PackUnpack_NegativeCoordinates()
        {
            var cases = new (int x, int z)[]
            {
                (-10, -20),
                (-1, 0),
                (0, -1),
                (100, -200),
                (-5000, 5000),
                (int.MinValue / 2, int.MaxValue / 2)
            };

            foreach (var (x, z) in cases)
            {
                long packed = ShellPlanValidator.Pack(x, z);
                (int ux, int uz) = ShellPlanValidator.Unpack(packed);
                Assert.Equal(x, ux);
                Assert.Equal(z, uz);
            }
        }

        // 21. ReuseExistingWalls=false => the shared wall counts as new
        [Fact]
        public void Validate_ReuseExistingWallsFalse_CountedAsNew()
        {
            // A map with a standing wall '#' at x=1 from z=1 to z=3
            var map = Parse(new[]
            {
                ".....",
                ".#...",
                ".#...",
                ".#...",
                "....."
            });

            var boxes = new List<ShellBoxSpec>
            {
                new ShellBoxSpec
                {
                    MinX = 1, MinZ = 1, MaxX = 3, MaxZ = 3,
                    Doors = new List<ShellDoorSpec> { new ShellDoorSpec { Wall = "east", Offset = 1 } }
                }
            };

            // With ReuseExistingWalls = true the 3 existing walls are reused
            var inputReuse = map.CreateInput(boxes);
            inputReuse.ReuseExistingWalls = true;
            var resReuse = ShellPlanValidator.Validate(inputReuse);
            Assert.Equal(3, resReuse.SharedWallCells);
            // Perimeter 8 - 1 door - 3 existing = 4 to build
            Assert.Equal(4, resReuse.WallCellsToBuild);

            // With ReuseExistingWalls = false they are built anew
            var inputNoReuse = map.CreateInput(boxes);
            inputNoReuse.ReuseExistingWalls = false;
            var resNoReuse = ShellPlanValidator.Validate(inputNoReuse);
            Assert.Equal(0, resNoReuse.SharedWallCells);
            Assert.Equal(7, resNoReuse.WallCellsToBuild);
        }

        // 22. Two doors on one cell => duplicate door at ({x},{z})
        [Fact]
        public void Validate_DuplicateDoor_Rejected()
        {
            var map = Parse(new[] { "......." });
            var boxes = new List<ShellBoxSpec>
            {
                new ShellBoxSpec
                {
                    MinX = 1, MinZ = 1, MaxX = 4, MaxZ = 4,
                    Doors = new List<ShellDoorSpec>
                    {
                        new ShellDoorSpec { Wall = "south", Offset = 1 },
                        new ShellDoorSpec { Wall = "south", Offset = 1 }
                    }
                }
            };

            var input = map.CreateInput(boxes);
            var result = ShellPlanValidator.Validate(input);

            Assert.False(result.Ok);
            Assert.Contains("duplicate door at (2,1)", result.Errors);
        }

        // 23. A door on an existing wall => door ({x},{z}) is an existing wall; move the door or deconstruct it first
        [Fact]
        public void Validate_DoorOnExistingWall_Rejected()
        {
            var map = Parse(new[]
            {
                ".....",
                "..#..",
                "....."
            });

            var boxes = new List<ShellBoxSpec>
            {
                new ShellBoxSpec
                {
                    MinX = 1, MinZ = 1, MaxX = 3, MaxZ = 3,
                    Doors = new List<ShellDoorSpec>
                    {
                        new ShellDoorSpec { Wall = "south", Offset = 1 }
                    }
                }
            };

            var input = map.CreateInput(boxes);
            var result = ShellPlanValidator.Validate(input);

            Assert.False(result.Ok);
            Assert.Contains("door (2,1) is an existing wall; move the door or deconstruct it first", result.Errors);
        }

        // 24. Box intersection by area => boxes {i} and {j} overlap at ({x},{z})
        [Fact]
        public void Validate_OverlappingBoxes_Rejected()
        {
            var map = Parse(new[] { "........." });
            var boxes = new List<ShellBoxSpec>
            {
                new ShellBoxSpec { MinX = 0, MinZ = 0, MaxX = 5, MaxZ = 5 },
                new ShellBoxSpec { MinX = 3, MinZ = 3, MaxX = 7, MaxZ = 7 }
            };

            var input = map.CreateInput(boxes);
            var result = ShellPlanValidator.Validate(input);

            Assert.False(result.Ok);
            Assert.Contains("boxes 0 and 1 overlap at (4,4)", result.Errors);
        }

        // 25. A box wall runs through another's interior => wall of box {i} runs through interior of box {j} at ({x},{z})
        [Fact]
        public void Validate_WallThroughInterior_Rejected()
        {
            var map = Parse(new[] { "........." });
            var boxes = new List<ShellBoxSpec>
            {
                new ShellBoxSpec { MinX = 2, MinZ = 0, MaxX = 4, MaxZ = 6 }, // vertical
                new ShellBoxSpec { MinX = 0, MinZ = 2, MaxX = 6, MaxZ = 4 }  // horizontal
            };

            var input = map.CreateInput(boxes);
            var result = ShellPlanValidator.Validate(input);

            Assert.False(result.Ok);
            Assert.Contains(result.Errors, e => e.StartsWith("wall of box") && e.Contains("runs through interior of box"));
        }

        // 26. More than 8 boxes => too many boxes: N; maximum is 8
        [Fact]
        public void Validate_TooManyBoxes_Rejected()
        {
            var boxes = Enumerable.Range(0, 9)
                .Select(i => new ShellBoxSpec { MinX = i * 4, MinZ = 0, MaxX = i * 4 + 2, MaxZ = 2 })
                .ToList();

            var input = new ShellPlanInput { Boxes = boxes };
            var result = ShellPlanValidator.Validate(input);

            Assert.False(result.Ok);
            Assert.Contains("too many boxes: 9; maximum is 8", result.Errors);
        }

        // 27. Unknown wall for a door => unknown door wall 'X'; allowed: north, south, east, west, auto
        [Fact]
        public void Validate_UnknownDoorWall_Rejected()
        {
            var map = Parse(new[] { "......." });
            var boxes = new List<ShellBoxSpec>
            {
                new ShellBoxSpec
                {
                    MinX = 1, MinZ = 1, MaxX = 4, MaxZ = 4,
                    Doors = new List<ShellDoorSpec>
                    {
                        new ShellDoorSpec { Wall = "diagonal", Offset = 1 }
                    }
                }
            };

            var input = map.CreateInput(boxes);
            var result = ShellPlanValidator.Validate(input);

            Assert.False(result.Ok);
            Assert.Contains("unknown door wall 'diagonal'; allowed: north, south, east, west, auto", result.Errors);
        }

        // 28. A building on a floor cell => uninstall 1 buildings (designate_area dry_run)
        [Fact]
        public void Validate_BlockedFloorCell_OccupiedPrepWork()
        {
            // Building 'W' inside the room at (2, 2)
            var map = Parse(new[]
            {
                ".....",
                ".....",
                "..W..",
                ".....",
                "....."
            });

            var boxes = new List<ShellBoxSpec>
            {
                new ShellBoxSpec
                {
                    MinX = 1, MinZ = 1, MaxX = 3, MaxZ = 3,
                    FloorMaterial = "Concrete"
                }
            };

            var input = map.CreateInput(boxes);
            var result = ShellPlanValidator.Validate(input);

            Assert.True(result.Ok);
            Assert.Equal("partial", result.Status);
            Assert.True(result.BlockedCells.Count > 0);
            Assert.Contains("uninstall 1 buildings (designate_area dry_run)", result.PrepWork);
        }

        // 29. Auto-door on a fully blocked perimeter => no free door cell on box {i}; perimeter is fully blocked
        [Fact]
        public void Validate_NoFreeDoorCell_PerimeterFullyBlocked()
        {
            // A map where the rock 'K' blocks all door candidates on the 3x3 perimeter: (2,1), (3,2), (2,3), (1,2)
            var map = Parse(new[]
            {
                ".....",
                "..K..",
                ".K.K.",
                "..K..",
                "....."
            });

            var boxes = new List<ShellBoxSpec>
            {
                new ShellBoxSpec { MinX = 1, MinZ = 1, MaxX = 3, MaxZ = 3 }
            };

            var input = map.CreateInput(boxes);
            var result = ShellPlanValidator.Validate(input);

            Assert.False(result.Ok);
            Assert.Contains("no free door cell on box 0; perimeter is fully blocked", result.Errors);
        }

        // 30. BFS without colonist anchors => Hint reachability not checked: no anchor cells supplied
        [Fact]
        public void Validate_BFS_NoAnchorCells_HintRecorded()
        {
            var map = Parse(new[] { "......." });
            map.AnchorCells.Clear();

            var boxes = new List<ShellBoxSpec>
            {
                new ShellBoxSpec { MinX = 1, MinZ = 1, MaxX = 4, MaxZ = 4 }
            };

            var input = map.CreateInput(boxes);
            var result = ShellPlanValidator.Validate(input);

            Assert.True(result.Ok);
            Assert.Contains("reachability not checked: no anchor cells supplied", result.Hints);
        }

        private static Dictionary<long, bool> ClipSnapshot(ParsedMap map, int minX, int minZ, int maxX, int maxZ)
        {
            var clipped = new Dictionary<long, bool>();
            foreach (var kvp in map.WalkableSnapshot)
            {
                (int x, int z) = ShellPlanValidator.Unpack(kvp.Key);
                if (x >= minX && x <= maxX && z >= minZ && z <= maxZ)
                {
                    clipped[kvp.Key] = kvp.Value;
                }
            }
            return clipped;
        }

        // 31. Target outside the slice => Ok=true, no refusal, ReachabilityUnverified contains the target with (outside sampled area), TargetsUnverified == 1
        [Fact]
        public void Validate_BFS_TargetOutsideSlice_RecordedInUnverified()
        {
            var lines = new string[15];
            for (int i = 0; i < 15; i++) lines[i] = new string('.', 15);
            var map = Parse(lines);
            map.AnchorCells.Add(ShellPlanValidator.Pack(1, 1));
            map.TargetCells.Add(new ShellTargetCell { X = 12, Z = 12, Kind = "bed" });

            var boxes = new List<ShellBoxSpec>
            {
                new ShellBoxSpec { MinX = 1, MinZ = 1, MaxX = 3, MaxZ = 3 }
            };

            var input = map.CreateInput(boxes);
            input.WalkableSnapshot = ClipSnapshot(map, 0, 0, 5, 5);

            var result = ShellPlanValidator.Validate(input);

            Assert.True(result.Ok);
            Assert.Empty(result.Errors);
            Assert.Equal(1, result.TargetsUnverified);
            Assert.Contains("bed (12,12) (outside sampled area)", result.ReachabilityUnverified);
        }

        // 32. A bed already isolated before the order in the slice => no refusal, AlreadyUnreachable contains the target, Ok=true
        [Fact]
        public void Validate_BFS_TargetAlreadyUnreachableBeforeBuild_RecordedInAlreadyUnreachable()
        {
            var map = Parse(new[]
            {
                "~~~~~~~~~~~~",
                "A...#..B...~",
                "....#......~",
                "....#......~",
                "....#......~",
                "....#......~",
                "~~~~~~~~~~~~"
            });

            var boxes = new List<ShellBoxSpec>
            {
                new ShellBoxSpec { MinX = 1, MinZ = 2, MaxX = 3, MaxZ = 4 }
            };

            var input = map.CreateInput(boxes);
            input.WalkableSnapshot = ClipSnapshot(map, 0, 0, 9, 6);

            var result = ShellPlanValidator.Validate(input);

            Assert.True(result.Ok);
            Assert.Empty(result.Errors);
            Assert.Contains("bed (7,1)", result.AlreadyUnreachable);
            Assert.Contains("already unreachable before this order: bed (7,1)", result.Hints);
        }

        // 33. A real cut-off inside the slice => refusal + unreachable after build + hint move the door to
        [Fact]
        public void Validate_BFS_TrueCutoffInsideSlice_FailsWithDoorMoveHint()
        {
            var map = Parse(new[]
            {
                "~~~~~~~~~~~~~~~",
                "A..#..B........",
                "...#...........",
                "...............",
                "...............",
                "...............",
                "~~~~~~~~~~~~~~~",
                "...............",
                "...............",
                "...............",
                "...............",
                "...............",
                "...............",
                "...............",
                "..............."
            });

            var boxes = new List<ShellBoxSpec>
            {
                new ShellBoxSpec
                {
                    MinX = 2, MinZ = 3, MaxX = 4, MaxZ = 5,
                    Doors = new List<ShellDoorSpec>
                    {
                        new ShellDoorSpec { Wall = "west", Offset = 1 },
                        new ShellDoorSpec { Wall = "north", Offset = 1 }
                    }
                }
            };

            var input = map.CreateInput(boxes);
            input.WalkableSnapshot = ClipSnapshot(map, 0, 0, 8, 7);

            var result = ShellPlanValidator.Validate(input);

            Assert.False(result.Ok);
            Assert.Contains("unreachable after build: bed at (6,1)", result.Errors);
            Assert.Contains("bed (6,1)", result.UnreachableAfterBuild);
            Assert.Contains(result.Hints, h => h.Contains("move the door to (4,4) on wall east"));
        }

        // 34. Anchor outside the slice (AnchorsInSlice == 0) => no refusal, hint no colonist anchor inside sampled area, ReachabilityChecked == false
        [Fact]
        public void Validate_BFS_AnchorOutsideSlice_ReachabilityNotCheckedHint()
        {
            var lines = new string[15];
            for (int i = 0; i < 15; i++) lines[i] = new string('.', 15);
            var map = Parse(lines);
            map.AnchorCells.Clear();
            map.AnchorCells.Add(ShellPlanValidator.Pack(12, 12));
            map.TargetCells.Add(new ShellTargetCell { X = 10, Z = 10, Kind = "bed" });

            var boxes = new List<ShellBoxSpec>
            {
                new ShellBoxSpec { MinX = 1, MinZ = 1, MaxX = 3, MaxZ = 3 }
            };

            var input = map.CreateInput(boxes);
            input.WalkableSnapshot = ClipSnapshot(map, 0, 0, 5, 5);

            var result = ShellPlanValidator.Validate(input);

            Assert.True(result.Ok);
            Assert.Equal(0, result.AnchorsInSlice);
            Assert.False(result.ReachabilityChecked);
            Assert.Contains("reachability not checked: no colonist anchor inside sampled area", result.Hints);
            Assert.Empty(result.Errors);
        }

        // 35. Anchor outside the slice + target inside the slice => no refusal, TargetsConsidered == 0
        [Fact]
        public void Validate_BFS_AnchorOutsideSlice_TargetInsideSlice_TargetsConsideredZero()
        {
            var lines = new string[15];
            for (int i = 0; i < 15; i++) lines[i] = new string('.', 15);
            var map = Parse(lines);
            map.AnchorCells.Clear();
            map.AnchorCells.Add(ShellPlanValidator.Pack(12, 12));
            map.TargetCells.Add(new ShellTargetCell { X = 4, Z = 4, Kind = "bed" });

            var boxes = new List<ShellBoxSpec>
            {
                new ShellBoxSpec { MinX = 1, MinZ = 1, MaxX = 3, MaxZ = 3 }
            };

            var input = map.CreateInput(boxes);
            input.WalkableSnapshot = ClipSnapshot(map, 0, 0, 6, 6);

            var result = ShellPlanValidator.Validate(input);

            Assert.True(result.Ok);
            Assert.Equal(0, result.TargetsConsidered);
            Assert.False(result.ReachabilityChecked);
            Assert.Contains("reachability not checked: no colonist anchor inside sampled area", result.Hints);
        }

        // 36. preBuild/postBuild in one slice: a target reachable in preBuild and cut off by our walls => refusal; the same target already cut off by an existing wall => no refusal
        [Fact]
        public void Validate_BFS_PreBuildVsPostBuild_DistinguishesPreExistingCutoffFromNewCutoff()
        {
            // Case A: a clean corridor is cut off by our walls => refusal
            var mapA = Parse(new[]
            {
                "~~~~~~~",
                "A..#..B",
                "...#...",
                ".......",
                ".......",
                ".......",
                "~~~~~~~"
            });
            var boxesA = new List<ShellBoxSpec>
            {
                new ShellBoxSpec
                {
                    MinX = 2, MinZ = 3, MaxX = 4, MaxZ = 5,
                    Doors = new List<ShellDoorSpec>
                    {
                        new ShellDoorSpec { Wall = "west", Offset = 1 },
                        new ShellDoorSpec { Wall = "north", Offset = 1 }
                    }
                }
            };
            var inputA = mapA.CreateInput(boxesA);
            var resultA = ShellPlanValidator.Validate(inputA);
            Assert.False(resultA.Ok);
            Assert.Contains("unreachable after build: bed at (6,1)", resultA.Errors);

            // Case B: the same map and the same order, but target B is already cut off by an existing wall '#' at (5,1) and (6,2) => no refusal
            var mapB = Parse(new[]
            {
                "~~~~~~~",
                "A..#.#B",
                "...#.##",
                ".......",
                ".......",
                ".......",
                "~~~~~~~"
            });
            var inputB = mapB.CreateInput(boxesA);
            var resultB = ShellPlanValidator.Validate(inputB);
            Assert.True(resultB.Ok);
            Assert.Contains("bed (6,1)", resultB.AlreadyUnreachable);
            Assert.DoesNotContain(resultB.Errors, e => e.Contains("unreachable after build"));
        }

        // 37. TargetsTruncated = 7 on input => result.TargetsTruncated == 7, no refusal
        [Fact]
        public void Validate_BFS_TargetsTruncated_EchoedInResult()
        {
            var map = Parse(new[] { "......." });
            map.AnchorCells.Add(ShellPlanValidator.Pack(1, 1));
            var boxes = new List<ShellBoxSpec>
            {
                new ShellBoxSpec { MinX = 1, MinZ = 1, MaxX = 3, MaxZ = 3 }
            };

            var input = map.CreateInput(boxes);
            input.TargetsTruncated = 7;

            var result = ShellPlanValidator.Validate(input);

            Assert.True(result.Ok);
            Assert.Equal(7, result.TargetsTruncated);
        }

        // 38. Counters: 3 targets outside the footprint, 1 in the slice, 2 outside => TargetsConsidered == 1, TargetsUnverified == 2
        [Fact]
        public void Validate_BFS_TargetCounters_InSliceAndOutsideSlice()
        {
            var lines = new string[20];
            for (int i = 0; i < 20; i++) lines[i] = new string('.', 20);
            var map = Parse(lines);
            map.AnchorCells.Add(ShellPlanValidator.Pack(0, 0));
            map.TargetCells.Add(new ShellTargetCell { X = 5, Z = 5, Kind = "bed" });
            map.TargetCells.Add(new ShellTargetCell { X = 12, Z = 12, Kind = "bed" });
            map.TargetCells.Add(new ShellTargetCell { X = 15, Z = 15, Kind = "worktable" });

            var boxes = new List<ShellBoxSpec>
            {
                new ShellBoxSpec { MinX = 1, MinZ = 1, MaxX = 3, MaxZ = 3 }
            };

            var input = map.CreateInput(boxes);
            input.WalkableSnapshot = ClipSnapshot(map, 0, 0, 6, 6);

            var result = ShellPlanValidator.Validate(input);

            Assert.True(result.Ok);
            Assert.Equal(1, result.TargetsConsidered);
            Assert.Equal(2, result.TargetsUnverified);
            Assert.Equal(2, result.ReachabilityUnverified.Count);
            Assert.Contains("bed (12,12) (outside sampled area)", result.ReachabilityUnverified);
            Assert.Contains("worktable (15,15) (outside sampled area)", result.ReachabilityUnverified);
        }

        // 39. TryComputeSampleBounds: the expanded rect fits => expanded == true and the rect covers targets and anchors
        [Fact]
        public void TryComputeSampleBounds_ExpandedFits_ReturnsExpanded()
        {
            var boxes = new List<ShellBoxSpec>
            {
                new ShellBoxSpec { MinX = 5, MinZ = 5, MaxX = 7, MaxZ = 7 }
            };
            var targets = new List<ShellTargetCell>
            {
                new ShellTargetCell { X = 3, Z = 3, Kind = "bed" },
                new ShellTargetCell { X = 10, Z = 10, Kind = "worktable" }
            };
            var anchors = new List<long>
            {
                ShellPlanValidator.Pack(2, 2),
                ShellPlanValidator.Pack(9, 9)
            };

            bool ok = ShellPlanValidator.TryComputeSampleBounds(
                boxes, targets, anchors,
                inflate: 1, maxCells: 500, mapWidth: 100, mapHeight: 100,
                out int minX, out int minZ, out int maxX, out int maxZ,
                out bool expanded, out int droppedTargets);

            Assert.True(ok);
            Assert.True(expanded);
            Assert.Equal(0, droppedTargets);
            Assert.True(minX <= 2 - 1);
            Assert.True(minZ <= 2 - 1);
            Assert.True(maxX >= 10 + 1);
            Assert.True(maxZ >= 10 + 1);
        }

        // 40. TryComputeSampleBounds: does not fit => expanded == false, rect = base +inflate, droppedTargets matches the targets outside the rect
        [Fact]
        public void TryComputeSampleBounds_ExpandedDoesNotFit_ReturnsBaseWithDroppedTargets()
        {
            var boxes = new List<ShellBoxSpec>
            {
                new ShellBoxSpec { MinX = 5, MinZ = 5, MaxX = 7, MaxZ = 7 }
            };
            var targets = new List<ShellTargetCell>
            {
                new ShellTargetCell { X = 4, Z = 4, Kind = "bed" },      // inside [3..9, 3..9]
                new ShellTargetCell { X = 50, Z = 50, Kind = "stockpile" } // outside the rect
            };
            var anchors = new List<long>
            {
                ShellPlanValidator.Pack(5, 5)
            };

            bool ok = ShellPlanValidator.TryComputeSampleBounds(
                boxes, targets, anchors,
                inflate: 2, maxCells: 60, mapWidth: 100, mapHeight: 100,
                out int minX, out int minZ, out int maxX, out int maxZ,
                out bool expanded, out int droppedTargets);

            Assert.True(ok);
            Assert.False(expanded);
            Assert.Equal(3, minX);
            Assert.Equal(3, minZ);
            Assert.Equal(9, maxX);
            Assert.Equal(9, maxZ);
            Assert.Equal(1, droppedTargets);
        }

        // 41. TryComputeSampleBounds: empty/zero inputs => without exceptions
        [Fact]
        public void TryComputeSampleBounds_EmptyOrNullInputs_NoException()
        {
            // Null boxes => false
            bool ok1 = ShellPlanValidator.TryComputeSampleBounds(
                null, null, null, 1, 100, 10, 10,
                out _, out _, out _, out _, out bool exp1, out int drop1);
            Assert.False(ok1);
            Assert.False(exp1);
            Assert.Equal(0, drop1);

            // Empty boxes => false
            bool ok2 = ShellPlanValidator.TryComputeSampleBounds(
                new List<ShellBoxSpec>(), null, null, 1, 100, 10, 10,
                out _, out _, out _, out _, out _, out _);
            Assert.False(ok2);

            // maxCells <= 0 => unlimited cell cap, chooses candidate with margin ladder
            var boxes = new List<ShellBoxSpec> { new ShellBoxSpec { MinX = 2, MinZ = 2, MaxX = 4, MaxZ = 4 } };
            bool ok3 = ShellPlanValidator.TryComputeSampleBounds(
                boxes, null, null, 1, -1, 10, 10,
                out int minX3, out int minZ3, out int maxX3, out int maxZ3, out bool exp3, out _);
            Assert.True(ok3);
            Assert.True(exp3);

            // maxCells = 1 (too small) => returns base rect, expanded = false
            bool ok4 = ShellPlanValidator.TryComputeSampleBounds(
                boxes, null, null, 1, 1, 10, 10,
                out int minX4, out int minZ4, out int maxX4, out int maxZ4, out bool exp4, out _);
            Assert.True(ok4);
            Assert.False(exp4);
            Assert.Equal(1, minX4);
            Assert.Equal(1, minZ4);
            Assert.Equal(5, maxX4);
            Assert.Equal(5, maxZ4);
        }

        // 42. TryComputeSampleBounds: clamping to the map (targets and boxes at the edge do not push the rect beyond the bounds)
        [Fact]
        public void TryComputeSampleBounds_MapClamp_KeepsRectWithinBounds()
        {
            var boxes = new List<ShellBoxSpec>
            {
                new ShellBoxSpec { MinX = 0, MinZ = 0, MaxX = 2, MaxZ = 2 }
            };
            var targets = new List<ShellTargetCell>
            {
                new ShellTargetCell { X = 0, Z = 0, Kind = "bed" }
            };

            bool ok = ShellPlanValidator.TryComputeSampleBounds(
                boxes, targets, null,
                inflate: 5, maxCells: 200, mapWidth: 10, mapHeight: 10,
                out int minX, out int minZ, out int maxX, out int maxZ,
                out _, out _);

            Assert.True(ok);
            Assert.True(minX >= 0);
            Assert.True(minZ >= 0);
            Assert.True(maxX <= 9);
            Assert.True(maxZ <= 9);
        }

        // 43. TryComputeSampleBounds: determinism of the repeated call
        [Fact]
        public void TryComputeSampleBounds_IsDeterministic()
        {
            var boxes = new List<ShellBoxSpec>
            {
                new ShellBoxSpec { MinX = 4, MinZ = 4, MaxX = 8, MaxZ = 8 }
            };
            var targets = new List<ShellTargetCell>
            {
                new ShellTargetCell { X = 2, Z = 2, Kind = "bed" },
                new ShellTargetCell { X = 12, Z = 12, Kind = "worktable" }
            };
            var anchors = new List<long>
            {
                ShellPlanValidator.Pack(3, 3)
            };

            ShellPlanValidator.TryComputeSampleBounds(
                boxes, targets, anchors, 2, 300, 50, 50,
                out int minX1, out int minZ1, out int maxX1, out int maxZ1, out bool exp1, out int drop1);

            ShellPlanValidator.TryComputeSampleBounds(
                boxes, targets, anchors, 2, 300, 50, 50,
                out int minX2, out int minZ2, out int maxX2, out int maxZ2, out bool exp2, out int drop2);

            Assert.Equal(minX1, minX2);
            Assert.Equal(minZ1, minZ2);
            Assert.Equal(maxX1, maxX2);
            Assert.Equal(maxZ1, maxZ2);
            Assert.Equal(exp1, exp2);
            Assert.Equal(drop1, drop2);
        }

        // 44. Partial placement: rubble on the perimeter gives Status="partial", but Ok=true
        [Fact]
        public void Validate_PartialPlacement_StillOkWithPartialStatus()
        {
            var map = Parse(new[]
            {
                ".......",
                "..R....",
                ".......",
                "......."
            });

            var boxes = new List<ShellBoxSpec>
            {
                new ShellBoxSpec
                {
                    MinX = 1, MinZ = 1, MaxX = 4, MaxZ = 4,
                    Doors = new List<ShellDoorSpec> { new ShellDoorSpec { Wall = "north", Offset = 1 } }
                }
            };

            var input = map.CreateInput(boxes);
            var result = ShellPlanValidator.Validate(input);

            Assert.True(result.Ok);
            Assert.Equal("partial", result.Status);
            Assert.True(result.BlockedCells.Count > 0);
            Assert.Contains(result.BlockedCells, c => c.X == 2 && c.Z == 1 && c.Role == "wall");
            Assert.Equal(1, result.BlockedReasons["rubble"]);
        }

        // 45. BFS: ExistingWallCells blocks the only path to the target => lands in AlreadyUnreachable, Ok=true
        [Fact]
        public void Validate_BFS_ExistingWallCells_BlocksPath_RecordedInAlreadyUnreachable()
        {
            var map = Parse(new[]
            {
                "A...B...",
                "~~~~~~~~",
                "........",
                "........",
                "........",
                "........",
                "........",
                "........"
            });

            var boxes = new List<ShellBoxSpec>
            {
                new ShellBoxSpec
                {
                    MinX = 2, MinZ = 3, MaxX = 5, MaxZ = 6,
                    Doors = new List<ShellDoorSpec> { new ShellDoorSpec { Wall = "north", Offset = 1 } }
                }
            };

            var input = map.CreateInput(boxes);
            // (2,0) is WalkableSnapshot = true, but we add it to ExistingWallCells
            input.ExistingWallCells.Add(ShellPlanValidator.Pack(2, 0));

            var result = ShellPlanValidator.Validate(input);

            Assert.True(result.Ok);
            Assert.Empty(result.UnreachableAfterBuild);
            Assert.Contains("bed (4,0)", result.AlreadyUnreachable);
            Assert.Contains(result.Hints, h => h.Contains("already unreachable before this order: bed (4,0)"));
        }

        // 46. BFS: Natural rock blocks both placement (BlockedCells) and walking (WalkableSnapshot=false), unlike a tree. A target behind the rock lands in AlreadyUnreachable, Ok=true
        [Fact]
        public void Validate_BFS_NaturalRockCell_RecordedInAlreadyUnreachable()
        {
            var map = Parse(new[]
            {
                "A...B...",
                "~~~~~~~~",
                "........",
                "........",
                "........",
                "........",
                "........",
                "........"
            });

            var boxes = new List<ShellBoxSpec>
            {
                new ShellBoxSpec
                {
                    MinX = 2, MinZ = 3, MaxX = 5, MaxZ = 6,
                    Doors = new List<ShellDoorSpec> { new ShellDoorSpec { Wall = "north", Offset = 1 } }
                }
            };

            var input = map.CreateInput(boxes);
            long rockKey = ShellPlanValidator.Pack(2, 0);
            input.WalkableSnapshot[rockKey] = false;
            input.BlockedCells.Add(rockKey);
            input.BlockedCellInfo[rockKey] = "rock";

            var result = ShellPlanValidator.Validate(input);

            Assert.True(result.Ok);
            Assert.Empty(result.UnreachableAfterBuild);
            Assert.Contains("bed (4,0)", result.AlreadyUnreachable);
            Assert.Contains(result.Hints, h => h.Contains("already unreachable before this order: bed (4,0)"));
        }

        [Fact]
        public void Validate_AlreadyPlannedCells_PartiallyCovered_ReducesCostAndCountsCorrectly()
        {
            var map = new ParsedMap { Width = 10, Height = 10 };
            var boxes = new List<ShellBoxSpec>
            {
                new ShellBoxSpec
                {
                    MinX = 1, MinZ = 1, MaxX = 5, MaxZ = 4,
                    Doors = new List<ShellDoorSpec>
                    {
                        new ShellDoorSpec { Wall = "north", Offset = 1 },
                        new ShellDoorSpec { Wall = "south", Offset = 1 }
                    }
                }
            };

            // 5x4 perimeter: 14 cells. 2 doors -> 12 walls.
            // Add 4 south/east wall cells to AlreadyPlannedCells
            map.AlreadyPlannedCells.Add(ShellPlanValidator.Pack(1, 1));
            map.AlreadyPlannedCells.Add(ShellPlanValidator.Pack(3, 1));
            map.AlreadyPlannedCells.Add(ShellPlanValidator.Pack(4, 1));
            map.AlreadyPlannedCells.Add(ShellPlanValidator.Pack(5, 1));

            var input = map.CreateInput(boxes, wallStuff: "WoodLog");
            var result = ShellPlanValidator.Validate(input);

            Assert.True(result.Ok);
            Assert.Equal("ok", result.Status);
            Assert.False(result.FullyPlanned);
            Assert.Equal(4, result.AlreadyPlannedCount);
            Assert.Equal(4, result.AlreadyPlanned.Count);
            Assert.Equal(8, result.WallCellsToBuild);
            Assert.Equal(2, result.DoorCells);
            Assert.Equal(10, result.Cells.Count);

            // Wall cost only for 8 cells: 8 * 5 = 40 WoodLog
            var wallPos = result.Positions.FirstOrDefault(p => p.Role == "wall");
            Assert.NotNull(wallPos);
            Assert.Equal(8, wallPos.Cells);
            Assert.Equal(40, wallPos.Needed);
        }

        [Fact]
        public void Validate_AlreadyPlannedCells_FullyCovered_FullyPlannedTrueAndZeroMaterialNeed()
        {
            var map = new ParsedMap { Width = 10, Height = 10 };
            var boxes = new List<ShellBoxSpec>
            {
                new ShellBoxSpec
                {
                    MinX = 1, MinZ = 1, MaxX = 4, MaxZ = 4,
                    Doors = new List<ShellDoorSpec>
                    {
                        new ShellDoorSpec { Wall = "south", Offset = 1 }
                    }
                }
            };

            // 4x4 perimeter = 12 cells (11 walls, 1 door). Add all 12 cells.
            for (int x = 1; x <= 4; x++)
            {
                map.AlreadyPlannedCells.Add(ShellPlanValidator.Pack(x, 1)); // south (including door at 2,1)
                map.AlreadyPlannedCells.Add(ShellPlanValidator.Pack(x, 4)); // north
            }
            map.AlreadyPlannedCells.Add(ShellPlanValidator.Pack(1, 2));
            map.AlreadyPlannedCells.Add(ShellPlanValidator.Pack(1, 3));
            map.AlreadyPlannedCells.Add(ShellPlanValidator.Pack(4, 2));
            map.AlreadyPlannedCells.Add(ShellPlanValidator.Pack(4, 3));

            var input = map.CreateInput(boxes, wallStuff: "WoodLog");
            var result = ShellPlanValidator.Validate(input);

            Assert.True(result.Ok);
            Assert.Equal("ok", result.Status);
            Assert.True(result.FullyPlanned);
            Assert.Empty(result.Cells);
            Assert.Equal(12, result.AlreadyPlannedCount);
            Assert.Equal(12, result.AlreadyPlanned.Count);
            Assert.Equal(0, result.WallCellsToBuild);
            Assert.Equal(0, result.DoorCells);
            Assert.Empty(result.Positions);
            Assert.Empty(result.MaterialNeed);
        }

        [Fact]
        public void Validate_AlreadyPlannedCells_WithFloor_PartiallyCovered()
        {
            var map = new ParsedMap { Width = 10, Height = 10 };
            var boxes = new List<ShellBoxSpec>
            {
                new ShellBoxSpec
                {
                    MinX = 1, MinZ = 1, MaxX = 4, MaxZ = 4,
                    FloorMaterial = "WoodPlank",
                    Doors = new List<ShellDoorSpec>
                    {
                        new ShellDoorSpec { Wall = "south", Offset = 1 }
                    }
                }
            };

            // Interior has 4 cells: (2,2), (2,3), (3,2), (3,3)
            // Add 2 floor cells and 3 wall cells
            map.AlreadyPlannedCells.Add(ShellPlanValidator.Pack(2, 2));
            map.AlreadyPlannedCells.Add(ShellPlanValidator.Pack(2, 3));
            map.AlreadyPlannedCells.Add(ShellPlanValidator.Pack(1, 2));
            map.AlreadyPlannedCells.Add(ShellPlanValidator.Pack(1, 3));
            map.AlreadyPlannedCells.Add(ShellPlanValidator.Pack(1, 4));

            var input = map.CreateInput(boxes, wallStuff: "WoodLog");
            var result = ShellPlanValidator.Validate(input);

            Assert.True(result.Ok);
            Assert.False(result.FullyPlanned);
            Assert.Equal(5, result.AlreadyPlannedCount);
            Assert.Equal(2, result.FloorCells); // 4 - 2 = 2
            Assert.Equal(8, result.WallCellsToBuild); // 11 - 3 = 8
            Assert.Equal(2, result.AlreadyPlanned.Count(c => c.Role == "floor"));
            Assert.Equal(3, result.AlreadyPlanned.Count(c => c.Role == "wall"));
        }

        [Fact]
        public void Validate_AlreadyPlannedCells_NullOrEmpty_StandardBehavior()
        {
            var map = new ParsedMap { Width = 10, Height = 10 };
            var boxes = new List<ShellBoxSpec>
            {
                new ShellBoxSpec
                {
                    MinX = 1, MinZ = 1, MaxX = 4, MaxZ = 4,
                    Doors = new List<ShellDoorSpec>
                    {
                        new ShellDoorSpec { Wall = "south", Offset = 1 }
                    }
                }
            };

            // Test with null
            var inputNull = map.CreateInput(boxes, wallStuff: "WoodLog");
            inputNull.AlreadyPlannedCells = null;
            var resultNull = ShellPlanValidator.Validate(inputNull);

            Assert.True(resultNull.Ok);
            Assert.False(resultNull.FullyPlanned);
            Assert.Equal(0, resultNull.AlreadyPlannedCount);
            Assert.Empty(resultNull.AlreadyPlanned);
            Assert.Equal(11, resultNull.WallCellsToBuild);
            Assert.Equal(1, resultNull.DoorCells);

            // Test with empty
            var inputEmpty = map.CreateInput(boxes, wallStuff: "WoodLog");
            inputEmpty.AlreadyPlannedCells = new HashSet<long>();
            var resultEmpty = ShellPlanValidator.Validate(inputEmpty);

            Assert.True(resultEmpty.Ok);
            Assert.False(resultEmpty.FullyPlanned);
            Assert.Equal(0, resultEmpty.AlreadyPlannedCount);
            Assert.Empty(resultEmpty.AlreadyPlanned);
            Assert.Equal(11, resultEmpty.WallCellsToBuild);
            Assert.Equal(1, resultEmpty.DoorCells);
        }

        [Fact]
        public void Validate_AlreadyPlannedCells_SharedWallBetweenBoxes_NotCountedTwice()
        {
            var map = new ParsedMap { Width = 10, Height = 10 };
            var boxes = new List<ShellBoxSpec>
            {
                new ShellBoxSpec
                {
                    MinX = 1, MinZ = 1, MaxX = 4, MaxZ = 4,
                    Doors = new List<ShellDoorSpec>
                    {
                        new ShellDoorSpec { Wall = "north", Offset = 1 }
                    }
                },
                new ShellBoxSpec
                {
                    MinX = 4, MinZ = 1, MaxX = 7, MaxZ = 4,
                    Doors = new List<ShellDoorSpec>
                    {
                        new ShellDoorSpec { Wall = "north", Offset = 1 }
                    }
                }
            };

            // Shared wall at x=4, z in [1..4]: 4 cells
            map.AlreadyPlannedCells.Add(ShellPlanValidator.Pack(4, 1));
            map.AlreadyPlannedCells.Add(ShellPlanValidator.Pack(4, 2));
            map.AlreadyPlannedCells.Add(ShellPlanValidator.Pack(4, 3));
            map.AlreadyPlannedCells.Add(ShellPlanValidator.Pack(4, 4));

            var input = map.CreateInput(boxes, wallStuff: "WoodLog");
            var result = ShellPlanValidator.Validate(input);

            Assert.True(result.Ok);
            Assert.False(result.FullyPlanned);
            Assert.Equal(4, result.AlreadyPlannedCount);
            Assert.Equal(4, result.AlreadyPlanned.Count);
            Assert.Equal(4, result.AlreadyPlanned.Select(c => ShellPlanValidator.Pack(c.X, c.Z)).Distinct().Count());
            Assert.Equal(4, result.SharedWallCells);
        }

        [Fact]
        public void TryComputeSampleBounds_MarginApplied_IncludedInBounds()
        {
            var boxes = new List<ShellBoxSpec>
            {
                new ShellBoxSpec { MinX = 50, MinZ = 50, MaxX = 60, MaxZ = 60 }
            };

            bool ok = ShellPlanValidator.TryComputeSampleBounds(
                boxes, null, null,
                inflate: 12,
                marginLadder: ShellPlanValidator.SampleBoundsMarginLadder,
                maxCells: 50000,
                mapWidth: 200,
                mapHeight: 200,
                out int minX, out int minZ, out int maxX, out int maxZ,
                out bool expanded, out int appliedMargin, out bool clampedToMap, out int droppedTargets);

            Assert.True(ok);
            Assert.True(expanded);
            Assert.Equal(8, appliedMargin);
            Assert.False(clampedToMap);
            Assert.Equal(0, droppedTargets);
            Assert.Equal(41, minX);
            Assert.Equal(41, minZ);
            Assert.Equal(69, maxX);
            Assert.Equal(69, maxZ);
        }

        [Fact]
        public void TryComputeSampleBounds_MarginShrinksWhenCapTight()
        {
            var boxes = new List<ShellBoxSpec>
            {
                new ShellBoxSpec { MinX = 50, MinZ = 50, MaxX = 60, MaxZ = 60 }
            };
            var targets = new List<ShellTargetCell>
            {
                new ShellTargetCell { X = 70, Z = 70, Kind = "bed" }
            };

            // union is [49..71, 49..71], size 23x23.
            // m=8 => 39x39 = 1521 cells.
            // m=4 => 31x31 = 961 cells.
            bool ok = ShellPlanValidator.TryComputeSampleBounds(
                boxes, targets, null,
                inflate: 12,
                marginLadder: ShellPlanValidator.SampleBoundsMarginLadder,
                maxCells: 1000,
                mapWidth: 200,
                mapHeight: 200,
                out int minX, out int minZ, out int maxX, out int maxZ,
                out bool expanded, out int appliedMargin, out bool clampedToMap, out int droppedTargets);

            Assert.True(ok);
            Assert.True(expanded);
            Assert.Equal(4, appliedMargin);
            Assert.Equal(0, droppedTargets);
            Assert.True(minX <= 70 && maxX >= 70 && minZ <= 70 && maxZ >= 70);
        }

        [Fact]
        public void TryComputeSampleBounds_MarginZero_TargetsNotDropped()
        {
            var boxes = new List<ShellBoxSpec>
            {
                new ShellBoxSpec { MinX = 50, MinZ = 50, MaxX = 60, MaxZ = 60 }
            };
            var targets = new List<ShellTargetCell>
            {
                new ShellTargetCell { X = 70, Z = 70, Kind = "bed" }
            };

            // union is [49..71, 49..71], size 23x23 = 529 cells.
            bool ok = ShellPlanValidator.TryComputeSampleBounds(
                boxes, targets, null,
                inflate: 12,
                marginLadder: ShellPlanValidator.SampleBoundsMarginLadder,
                maxCells: 529,
                mapWidth: 200,
                mapHeight: 200,
                out int minX, out int minZ, out int maxX, out int maxZ,
                out bool expanded, out int appliedMargin, out bool clampedToMap, out int droppedTargets);

            Assert.True(ok);
            Assert.True(expanded);
            Assert.Equal(0, appliedMargin);
            Assert.Equal(0, droppedTargets);
            Assert.Equal(49, minX);
            Assert.Equal(49, minZ);
            Assert.Equal(71, maxX);
            Assert.Equal(71, maxZ);
        }

        [Fact]
        public void TryComputeSampleBounds_CapBelowUnion_FallsBackToBaseAndCountsDropped()
        {
            var boxes = new List<ShellBoxSpec>
            {
                new ShellBoxSpec { MinX = 50, MinZ = 50, MaxX = 60, MaxZ = 60 }
            };
            var targets = new List<ShellTargetCell>
            {
                new ShellTargetCell { X = 70, Z = 70, Kind = "bed" }
            };

            bool ok = ShellPlanValidator.TryComputeSampleBounds(
                boxes, targets, null,
                inflate: 2,
                marginLadder: ShellPlanValidator.SampleBoundsMarginLadder,
                maxCells: 500,
                mapWidth: 200,
                mapHeight: 200,
                out int minX, out int minZ, out int maxX, out int maxZ,
                out bool expanded, out int appliedMargin, out bool clampedToMap, out int droppedTargets);

            Assert.True(ok);
            Assert.False(expanded);
            Assert.Equal(0, appliedMargin);
            Assert.Equal(1, droppedTargets);
            Assert.Equal(48, minX);
            Assert.Equal(48, minZ);
            Assert.Equal(62, maxX);
            Assert.Equal(62, maxZ);
        }

        [Fact]
        public void TryComputeSampleBounds_ClampedToMap_Flag()
        {
            var boxes = new List<ShellBoxSpec>
            {
                new ShellBoxSpec { MinX = 0, MinZ = 50, MaxX = 10, MaxZ = 60 }
            };

            bool ok = ShellPlanValidator.TryComputeSampleBounds(
                boxes, null, null,
                inflate: 5,
                marginLadder: ShellPlanValidator.SampleBoundsMarginLadder,
                maxCells: 10000,
                mapWidth: 200,
                mapHeight: 200,
                out int minX, out int minZ, out int maxX, out int maxZ,
                out bool expanded, out int appliedMargin, out bool clampedToMap, out int droppedTargets);

            Assert.True(ok);
            Assert.True(clampedToMap);
            Assert.Equal(0, minX);
        }

        [Fact]
        public void Validate_BFS_MarginRescue_NotFalselyAlreadyUnreachable()
        {
            var boxes = new List<ShellBoxSpec>
            {
                new ShellBoxSpec
                {
                    MinX = 50, MinZ = 50, MaxX = 54, MaxZ = 54,
                    Doors = new List<ShellDoorSpec> { new ShellDoorSpec { Wall = "south", Offset = 2 } }
                }
            };
            var target = new ShellTargetCell { X = 52, Z = 60, Kind = "stockpile" };
            var targets = new List<ShellTargetCell> { target };
            var anchors = new List<long> { ShellPlanValidator.Pack(52, 51) };

            // 1. Ladder {0} (thin window):
            ShellPlanValidator.TryComputeSampleBounds(
                boxes, targets, anchors,
                inflate: 12,
                marginLadder: new[] { 0 },
                maxCells: 12000,
                mapWidth: 100,
                mapHeight: 100,
                out int minX0, out int minZ0, out int maxX0, out int maxZ0,
                out bool exp0, out int margin0, out bool clamped0, out int dropped0);

            Assert.Equal(0, margin0);

            // 2. Ladder {8, 4, 2, 0} (generous margin):
            ShellPlanValidator.TryComputeSampleBounds(
                boxes, targets, anchors,
                inflate: 12,
                marginLadder: ShellPlanValidator.SampleBoundsMarginLadder,
                maxCells: 12000,
                mapWidth: 100,
                mapHeight: 100,
                out int minX8, out int minZ8, out int maxX8, out int maxZ8,
                out bool exp8, out int margin8, out bool clamped8, out int dropped8);

            Assert.Equal(8, margin8);
            Assert.True(minX8 < minX0);

            // Build walkable layout:
            // When using thin window {0}:
            var mapThin = new ParsedMap
            {
                Width = 100,
                Height = 100,
                SampledMargin = margin0,
                SampledClampedToMap = clamped0,
                SampleWindowMinX = minX0,
                SampleWindowMinZ = minZ0,
                SampleWindowMaxX = maxX0,
                SampleWindowMaxZ = maxZ0
            };
            mapThin.TargetCells.Add(target);
            mapThin.AnchorCells.AddRange(anchors);

            for (int x = minX0; x <= maxX0; x++)
            {
                for (int z = minZ0; z <= maxZ0; z++)
                {
                    bool isWallObstacle = (z == 56);
                    mapThin.WalkableSnapshot[ShellPlanValidator.Pack(x, z)] = !isWallObstacle;
                }
            }

            var inputThin = mapThin.CreateInput(boxes);
            var resultThin = ShellPlanValidator.Validate(inputThin);

            Assert.True(resultThin.ReachabilityWindowLimited);
            Assert.Contains("stockpile (52,60)", resultThin.AlreadyUnreachable);

            // When using generous ladder {8, 4, 2, 0}:
            var mapWide = new ParsedMap
            {
                Width = 100,
                Height = 100,
                SampledMargin = margin8,
                SampledClampedToMap = clamped8,
                SampleWindowMinX = minX8,
                SampleWindowMinZ = minZ8,
                SampleWindowMaxX = maxX8,
                SampleWindowMaxZ = maxZ8
            };
            mapWide.TargetCells.Add(target);
            mapWide.AnchorCells.AddRange(anchors);

            for (int x = minX8; x <= maxX8; x++)
            {
                for (int z = minZ8; z <= maxZ8; z++)
                {
                    bool isWallObstacle = (z == 56 && x >= minX0 && x <= maxX0);
                    mapWide.WalkableSnapshot[ShellPlanValidator.Pack(x, z)] = !isWallObstacle;
                }
            }

            var inputWide = mapWide.CreateInput(boxes);
            var resultWide = ShellPlanValidator.Validate(inputWide);

            Assert.True(resultWide.ReachabilityChecked);
            Assert.Empty(resultWide.AlreadyUnreachable);
            Assert.Empty(resultWide.UnreachableAfterBuild);
            Assert.False(resultWide.ReachabilityWindowLimited);
            Assert.True(resultWide.Ok);
        }

        [Fact]
        public void Validate_BFS_WindowLimited_UsesCautiousWording()
        {
            var map = new ParsedMap { Width = 50, Height = 50, SampledMargin = 0 };
            var boxes = new List<ShellBoxSpec>
            {
                new ShellBoxSpec { MinX = 10, MinZ = 10, MaxX = 14, MaxZ = 14 }
            };
            var target = new ShellTargetCell { X = 20, Z = 20, Kind = "stockpile" };
            map.TargetCells.Add(target);
            map.AnchorCells.Add(ShellPlanValidator.Pack(12, 12));

            for (int x = 10; x <= 22; x++)
            {
                for (int z = 10; z <= 22; z++)
                {
                    map.WalkableSnapshot[ShellPlanValidator.Pack(x, z)] = true;
                }
            }
            map.WalkableSnapshot[ShellPlanValidator.Pack(19, 20)] = false;
            map.WalkableSnapshot[ShellPlanValidator.Pack(21, 20)] = false;
            map.WalkableSnapshot[ShellPlanValidator.Pack(20, 19)] = false;
            map.WalkableSnapshot[ShellPlanValidator.Pack(20, 21)] = false;

            var input = map.CreateInput(boxes);
            input.SampledMargin = 0;

            var result = ShellPlanValidator.Validate(input);

            Assert.True(result.ReachabilityWindowLimited);
            Assert.Contains("stockpile (20,20)", result.AlreadyUnreachable);
            Assert.Contains(result.Hints, h => h.Contains("cannot reach stockpile (20,20) within the sampled area (before this order)"));
            Assert.DoesNotContain(result.Hints, h => h.StartsWith("already unreachable before this order:", StringComparison.Ordinal));
        }

        [Fact]
        public void Validate_BFS_NotWindowLimited_UsesPlainWording()
        {
            var map = new ParsedMap { Width = 50, Height = 50, SampledMargin = 8, SampledClampedToMap = false };
            var boxes = new List<ShellBoxSpec>
            {
                new ShellBoxSpec { MinX = 10, MinZ = 10, MaxX = 14, MaxZ = 14 }
            };
            var target = new ShellTargetCell { X = 20, Z = 20, Kind = "stockpile" };
            map.TargetCells.Add(target);
            map.AnchorCells.Add(ShellPlanValidator.Pack(12, 12));

            for (int x = 10; x <= 22; x++)
            {
                for (int z = 10; z <= 22; z++)
                {
                    map.WalkableSnapshot[ShellPlanValidator.Pack(x, z)] = true;
                }
            }
            map.WalkableSnapshot[ShellPlanValidator.Pack(19, 20)] = false;
            map.WalkableSnapshot[ShellPlanValidator.Pack(21, 20)] = false;
            map.WalkableSnapshot[ShellPlanValidator.Pack(20, 19)] = false;
            map.WalkableSnapshot[ShellPlanValidator.Pack(20, 21)] = false;

            var input = map.CreateInput(boxes);
            input.SampledMargin = 8;
            input.SampledClampedToMap = false;
            input.TargetsTruncated = 0;

            var result = ShellPlanValidator.Validate(input);

            Assert.False(result.ReachabilityWindowLimited);
            Assert.Contains("stockpile (20,20)", result.AlreadyUnreachable);
            Assert.Contains(result.Hints, h => h.StartsWith("already unreachable before this order: stockpile (20,20)", StringComparison.Ordinal));
            Assert.DoesNotContain(result.Hints, h => h.Contains("within the sampled area (before this order)"));
        }

        [Fact]
        public void DescribeSampleWindow_FormatsRectAndMargin()
        {
            string formatted = ShellPlanValidator.DescribeSampleWindow(3, 11, 24, 19, 8);
            Assert.Equal("sampled area (3,11)-(24,19), margin 8", formatted);
        }

        [Fact]
        public void DescribeSampleWindow_MarginZero_PrintedExplicitly()
        {
            string formatted = ShellPlanValidator.DescribeSampleWindow(0, 0, 10, 10, 0);
            Assert.Equal("sampled area (0,0)-(10,10), margin 0", formatted);
            Assert.EndsWith("margin 0", formatted, StringComparison.Ordinal);
        }

        [Fact]
        public void DescribeSampleWindow_CoordinateOrder()
        {
            string formatted = ShellPlanValidator.DescribeSampleWindow(1, 2, 3, 4, 5);
            Assert.Equal("sampled area (1,2)-(3,4), margin 5", formatted);

            Assert.NotEqual("sampled area (2,1)-(3,4), margin 5", formatted);
            Assert.NotEqual("sampled area (1,2)-(4,3), margin 5", formatted);
            Assert.NotEqual("sampled area (3,4)-(1,2), margin 5", formatted);
            Assert.NotEqual("sampled area (1,4)-(3,2), margin 5", formatted);
        }

        // D5: Walkability BFS ignores placement-only BlockedCells
        [Fact]
        public void Validate_BFS_PlacementBlockedCell_IsWalkableForBfs()
        {
            var map = Parse(new[]
            {
                "A...B...",
                "~~~~~~~~",
                "........",
                "........",
                "........",
                "........",
                "........",
                "........"
            });

            var boxes = new List<ShellBoxSpec>
            {
                new ShellBoxSpec
                {
                    MinX = 2, MinZ = 3, MaxX = 5, MaxZ = 6,
                    Doors = new List<ShellDoorSpec> { new ShellDoorSpec { Wall = "north", Offset = 1 } }
                }
            };

            var input = map.CreateInput(boxes);
            // (2,0) is passable in the snapshot (tree/rubble/item), but closed for placement
            input.WalkableSnapshot[ShellPlanValidator.Pack(2, 0)] = true;
            input.BlockedCells.Add(ShellPlanValidator.Pack(2, 0));

            var result = ShellPlanValidator.Validate(input);

            Assert.True(result.Ok);
            Assert.True(result.ReachabilityChecked);
            Assert.True(result.TargetsConsidered > 0);
            Assert.Empty(result.AlreadyUnreachable);
            Assert.Empty(result.UnreachableAfterBuild);
        }

        [Fact]
        public void Validate_BFS_SnapshotImpassable_StillYieldsAlreadyUnreachable()
        {
            var map = Parse(new[]
            {
                "A...B...",
                "~~~~~~~~",
                "........",
                "........",
                "........",
                "........",
                "........",
                "........"
            });

            var boxes = new List<ShellBoxSpec>
            {
                new ShellBoxSpec
                {
                    MinX = 2, MinZ = 3, MaxX = 5, MaxZ = 6,
                    Doors = new List<ShellDoorSpec> { new ShellDoorSpec { Wall = "north", Offset = 1 } }
                }
            };

            var input = map.CreateInput(boxes);
            input.SampledMargin = 8;
            input.SampledClampedToMap = false;
            input.TargetsTruncated = 0;
            // (2,0) is impassable in the snapshot (natural rock / building)
            input.WalkableSnapshot[ShellPlanValidator.Pack(2, 0)] = false;

            var result = ShellPlanValidator.Validate(input);

            Assert.True(result.Ok);
            Assert.True(result.ReachabilityChecked);
            Assert.True(result.TargetsConsidered > 0);
            Assert.False(result.ReachabilityWindowLimited);
            Assert.Contains("bed (4,0)", result.AlreadyUnreachable);
            Assert.Contains(result.Hints, h => h.StartsWith("already unreachable before this order: bed (4,0)", StringComparison.Ordinal));
            Assert.Empty(result.UnreachableAfterBuild);
        }

        [Fact]
        public void Validate_BFS_BlockedCellsStillBlockPlacement()
        {
            var map = new ParsedMap { Width = 15, Height = 15 };
            for (int x = 0; x < 15; x++)
            {
                for (int z = 0; z < 15; z++)
                {
                    map.WalkableSnapshot[ShellPlanValidator.Pack(x, z)] = true;
                }
            }

            var boxes = new List<ShellBoxSpec>
            {
                new ShellBoxSpec
                {
                    MinX = 2, MinZ = 2, MaxX = 6, MaxZ = 6,
                    Doors = new List<ShellDoorSpec> { new ShellDoorSpec { Wall = "north", Offset = 2 } }
                }
            };

            var input = map.CreateInput(boxes);
            long blockedKey = ShellPlanValidator.Pack(4, 2);
            input.BlockedCells.Add(blockedKey);
            input.BlockedCellInfo[blockedKey] = "tree:Oak";

            var result = ShellPlanValidator.Validate(input);

            Assert.True(result.BlockedCells.Count > 0);
            Assert.Contains(result.BlockedCells, c => c.X == 4 && c.Z == 2 && c.Role == "wall");
            Assert.DoesNotContain(result.Cells, c => c.X == 4 && c.Z == 2);
        }

        [Fact]
        public void Validate_BFS_ExistingWallOverlay_NoOpWhenSnapshotAlreadyFalse()
        {
            var mapA = Parse(new[]
            {
                "A...B...",
                "~~~~~~~~",
                "........",
                "........",
                "........",
                "........",
                "........",
                "........"
            });
            var boxes = new List<ShellBoxSpec>
            {
                new ShellBoxSpec
                {
                    MinX = 2, MinZ = 3, MaxX = 5, MaxZ = 6,
                    Doors = new List<ShellDoorSpec> { new ShellDoorSpec { Wall = "north", Offset = 1 } }
                }
            };

            var inputA = mapA.CreateInput(boxes);
            inputA.SampledMargin = 8;
            inputA.SampledClampedToMap = false;
            inputA.TargetsTruncated = 0;
            long obstKey = ShellPlanValidator.Pack(2, 0);
            inputA.WalkableSnapshot[obstKey] = false;
            inputA.ExistingWallCells.Add(obstKey);

            var mapB = Parse(new[]
            {
                "A...B...",
                "~~~~~~~~",
                "........",
                "........",
                "........",
                "........",
                "........",
                "........"
            });
            var inputB = mapB.CreateInput(boxes);
            inputB.SampledMargin = 8;
            inputB.SampledClampedToMap = false;
            inputB.TargetsTruncated = 0;
            inputB.WalkableSnapshot[obstKey] = false;

            var resultA = ShellPlanValidator.Validate(inputA);
            var resultB = ShellPlanValidator.Validate(inputB);

            Assert.Equal(resultA.ReachabilityChecked, resultB.ReachabilityChecked);
            Assert.Equal(resultA.TargetsConsidered, resultB.TargetsConsidered);
            Assert.Equal(resultA.AlreadyUnreachable, resultB.AlreadyUnreachable);
            Assert.Equal(resultA.UnreachableAfterBuild, resultB.UnreachableAfterBuild);
            Assert.Equal(resultA.Ok, resultB.Ok);
            Assert.Contains("bed (4,0)", resultA.AlreadyUnreachable);
            Assert.Contains("bed (4,0)", resultB.AlreadyUnreachable);
        }

        [Fact]
        public void Validate_BFS_MixedBlockedKinds_TargetBehindThemReachable()
        {
            var map = Parse(new[]
            {
                "A......B",
                "~~~~~~~~",
                "........",
                "........",
                "........",
                "........",
                "........",
                "........"
            });

            var boxes = new List<ShellBoxSpec>
            {
                new ShellBoxSpec
                {
                    MinX = 2, MinZ = 3, MaxX = 5, MaxZ = 6,
                    Doors = new List<ShellDoorSpec> { new ShellDoorSpec { Wall = "north", Offset = 1 } }
                }
            };

            var input = map.CreateInput(boxes);
            for (int x = 2; x <= 5; x++)
            {
                long k = ShellPlanValidator.Pack(x, 0);
                input.WalkableSnapshot[k] = true;
                input.BlockedCells.Add(k);
            }

            var result = ShellPlanValidator.Validate(input);

            Assert.True(result.Ok);
            Assert.True(result.ReachabilityChecked);
            Assert.True(result.TargetsConsidered > 0);
            Assert.Empty(result.AlreadyUnreachable);
            Assert.Empty(result.UnreachableAfterBuild);
        }

        [Fact]
        public void Validate_DoorRefusal_PopulatesBlockedCellsEvidence()
        {
            var map = new ParsedMap { Width = 8, Height = 8 };
            for (int x = 0; x < 8; x++)
            {
                for (int z = 0; z < 8; z++)
                {
                    map.WalkableSnapshot[ShellPlanValidator.Pack(x, z)] = true;
                }
            }

            var boxes = new List<ShellBoxSpec>
            {
                new ShellBoxSpec
                {
                    MinX = 1, MinZ = 1, MaxX = 5, MaxZ = 5,
                    Doors = new List<ShellDoorSpec> { new ShellDoorSpec { Wall = "auto", Auto = true } }
                }
            };

            for (int x = 1; x <= 5; x++)
            {
                for (int z = 1; z <= 5; z++)
                {
                    if (x == 1 || x == 5 || z == 1 || z == 5)
                    {
                        long k = ShellPlanValidator.Pack(x, z);
                        map.BlockedCells.Add(k);
                        map.BlockedCellInfo[k] = "tree:Oak";
                    }
                }
            }

            var input = map.CreateInput(boxes);
            var result = ShellPlanValidator.Validate(input);

            Assert.False(result.Ok);
            Assert.Equal("invalid", result.Status);
            Assert.Contains(result.Errors, e => e.Contains("perimeter is fully blocked"));
            Assert.NotEmpty(result.BlockedCells);
            Assert.Contains(result.BlockedCells, c => c.Role == "wall");
            Assert.True(result.BlockedReasons.ContainsKey("tree"));
            Assert.Contains(result.PrepWork, p => p.Contains("chop") && p.Contains("trees"));
        }

        [Fact]
        public void Validate_BFS_PostBuild_UsesPlannedWalls_NotExistingWalls()
        {
            var map = Parse(new[]
            {
                "~~~~~~~~~~",
                "~~~~~~~~~~",
                "~~~~~~~~~~",
                ".A......B.",
                "~~~~~~~~~~",
                "~~~~~~~~~~",
                "~~~~~~~~~~"
            });

            // (a) Wall without door crosses corridor -> bed at (8,3) becomes unreachable after build
            var boxesA = new List<ShellBoxSpec>
            {
                new ShellBoxSpec
                {
                    MinX = 3, MinZ = 2, MaxX = 6, MaxZ = 4,
                    Doors = new List<ShellDoorSpec> { new ShellDoorSpec { Wall = "north", Offset = 1 } }
                }
            };
            var inputA = map.CreateInput(boxesA);
            var resultA = ShellPlanValidator.Validate(inputA);

            Assert.False(resultA.Ok);
            Assert.Contains("bed (8,3)", resultA.UnreachableAfterBuild);
            Assert.Empty(resultA.AlreadyUnreachable);

            // (b) Wall with doors on west and east preserves walkway through corridor -> bed remains reachable
            var boxesB = new List<ShellBoxSpec>
            {
                new ShellBoxSpec
                {
                    MinX = 3, MinZ = 2, MaxX = 6, MaxZ = 4,
                    Doors = new List<ShellDoorSpec>
                    {
                        new ShellDoorSpec { Wall = "west", Offset = 1 },
                        new ShellDoorSpec { Wall = "east", Offset = 1 }
                    }
                }
            };
            var inputB = map.CreateInput(boxesB);
            var resultB = ShellPlanValidator.Validate(inputB);

            Assert.True(resultB.Ok);
            Assert.Empty(resultB.UnreachableAfterBuild);
            Assert.Empty(resultB.AlreadyUnreachable);

            // (c) Existing wall placed in the only corridor (where WalkableSnapshot is true)
            // makes target unreachable BEFORE the order -> recorded in AlreadyUnreachable
            var inputC = map.CreateInput(boxesA);
            inputC.ExistingWallCells.Add(ShellPlanValidator.Pack(2, 3));
            var resultC = ShellPlanValidator.Validate(inputC);

            Assert.True(resultC.Ok);
            Assert.Contains("bed (8,3)", resultC.AlreadyUnreachable);
            Assert.Empty(resultC.UnreachableAfterBuild);

            // (d) postBuildWalkable inherits existing walls from preBuildWalkable:
            // Bypass on z=1 has an existing wall (WalkableSnapshot=true), main corridor on z=3 has planned box.
            // Before build: reachable via z=3 -> AlreadyUnreachable is empty.
            // After build: unreachable (z=3 blocked by planned wall, z=1 blocked by existing wall).
            // Under mutation `postBuildWalkable = new Dictionary(input.WalkableSnapshot)`, z=1 would remain walkable after build and fail this assert.
            var mapD = Parse(new[]
            {
                "~~~~~~~~~~",
                ".A......B.",
                ".~~~~~~~~.",
                "..........",
                "~~~~~~~~~~",
                "~~~~~~~~~~",
                "~~~~~~~~~~"
            });

            var boxesD = new List<ShellBoxSpec>
            {
                new ShellBoxSpec
                {
                    MinX = 3, MinZ = 3, MaxX = 6, MaxZ = 5,
                    Doors = new List<ShellDoorSpec> { new ShellDoorSpec { Wall = "north", Offset = 1 } }
                }
            };

            var inputD = mapD.CreateInput(boxesD);
            inputD.ExistingWallCells.Add(ShellPlanValidator.Pack(4, 1));
            var resultD = ShellPlanValidator.Validate(inputD);

            Assert.False(resultD.Ok);
            Assert.Contains("bed (8,1)", resultD.UnreachableAfterBuild);
            Assert.Empty(resultD.AlreadyUnreachable);
        }

        // 47. Material only on the ground, deficit: Available=75, InStorage=0, OnGround=75, needed 16*5=80 -> "materials short: WoodLog missing 5"
        [Fact]
        public void Validate_MaterialOnlyOnGround_DeficitProducesShortageHint()
        {
            var map = Parse(new[] { "......." });
            var boxes = new List<ShellBoxSpec>
            {
                new ShellBoxSpec
                {
                    MinX = 1, MinZ = 1, MaxX = 5, MaxZ = 6,
                    FloorMaterial = "none",
                    Doors = new List<ShellDoorSpec>
                    {
                        new ShellDoorSpec { Wall = "south", Offset = 2 },
                        new ShellDoorSpec { Wall = "north", Offset = 2 }
                    }
                }
            };

            var input = map.CreateInput(boxes, wallStuff: "WoodLog");
            input.Door = null; // exclude the Door cost, exactly 16 walls * 5 = 80 WoodLog remain
            input.Available = new Dictionary<string, int>(StringComparer.Ordinal)
            {
                { "WoodLog", 75 }
            };
            input.AvailableInStorage = new Dictionary<string, int>(StringComparer.Ordinal)
            {
                { "WoodLog", 0 }
            };
            input.AvailableOnGround = new Dictionary<string, int>(StringComparer.Ordinal)
            {
                { "WoodLog", 75 }
            };

            var result = ShellPlanValidator.Validate(input);

            Assert.True(result.Ok);
            Assert.Equal(80, result.MaterialNeed["WoodLog"]);
            Assert.Equal(75, result.MaterialHave["WoodLog"]);
            Assert.Equal(5, result.MaterialDeficit["WoodLog"]);
            Assert.Contains("materials short: WoodLog missing 5", result.Hints);
        }

        // 48. Material on the ground, no deficit: Available=200/InStorage=0/OnGround=200, needed 80 -> MaterialDeficit==0, Hints do NOT contain "materials short", BUT there is a hint with the words "outside storage" and "haul_items"
        [Fact]
        public void Validate_MaterialOnGround_NoDeficit_ProducesGroundHaulHint()
        {
            var map = Parse(new[] { "......." });
            var boxes = new List<ShellBoxSpec>
            {
                new ShellBoxSpec
                {
                    MinX = 1, MinZ = 1, MaxX = 5, MaxZ = 6,
                    FloorMaterial = "none",
                    Doors = new List<ShellDoorSpec>
                    {
                        new ShellDoorSpec { Wall = "south", Offset = 2 },
                        new ShellDoorSpec { Wall = "north", Offset = 2 }
                    }
                }
            };

            var input = map.CreateInput(boxes, wallStuff: "WoodLog");
            input.Door = null;
            input.Available = new Dictionary<string, int>(StringComparer.Ordinal)
            {
                { "WoodLog", 200 }
            };
            input.AvailableInStorage = new Dictionary<string, int>(StringComparer.Ordinal)
            {
                { "WoodLog", 0 }
            };
            input.AvailableOnGround = new Dictionary<string, int>(StringComparer.Ordinal)
            {
                { "WoodLog", 200 }
            };

            var result = ShellPlanValidator.Validate(input);

            Assert.True(result.Ok);
            Assert.Equal(80, result.MaterialNeed["WoodLog"]);
            Assert.Equal(200, result.MaterialHave["WoodLog"]);
            Assert.Equal(0, result.MaterialDeficit["WoodLog"]);
            Assert.DoesNotContain(result.Hints, h => h.Contains("materials short"));
            Assert.Contains(result.Hints, h => h.Contains("outside storage") && h.Contains("haul_items"));
        }

        // 49. Backward compatibility: AvailableInStorage=null -> no old hint lines about the ground
        [Fact]
        public void Validate_AvailableInStorageNull_BackwardCompatibility_NoGroundHints()
        {
            var map = Parse(new[] { "......." });
            var boxes = new List<ShellBoxSpec>
            {
                new ShellBoxSpec
                {
                    MinX = 1, MinZ = 1, MaxX = 5, MaxZ = 6,
                    FloorMaterial = "none",
                    Doors = new List<ShellDoorSpec>
                    {
                        new ShellDoorSpec { Wall = "south", Offset = 2 },
                        new ShellDoorSpec { Wall = "north", Offset = 2 }
                    }
                }
            };

            var input = map.CreateInput(boxes, wallStuff: "WoodLog");
            input.Door = null;
            input.Available = new Dictionary<string, int>(StringComparer.Ordinal)
            {
                { "WoodLog", 200 }
            };
            input.AvailableInStorage = null;
            input.AvailableOnGround = null;

            var result = ShellPlanValidator.Validate(input);

            Assert.True(result.Ok);
            Assert.Equal(0, result.MaterialDeficit["WoodLog"]);
            Assert.DoesNotContain(result.Hints, h => h.Contains("materials short"));
            Assert.DoesNotContain(result.Hints, h => h.Contains("outside storage"));
        }
    }
}
