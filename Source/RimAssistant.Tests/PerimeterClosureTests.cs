using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RimAssistant.Construction;
using Xunit;

namespace RimAssistant.Tests
{
    public class PerimeterClosureTests
    {
        private static string FindRepoDir()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (Directory.Exists(Path.Combine(dir.FullName, "Source")))
                {
                    return dir.FullName;
                }
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException("Repo directory not found from " + AppContext.BaseDirectory);
        }

        [Fact]
        public void ScenarioA_SingleHole_TreeBlocksOneCell_ReturnsPerimeterOpenWithHoleDetails()
        {
            // Ring 6x4: x in [135..140], z in [141..144] (16 cells)
            var ring = PerimeterClosure.RectRing(135, 141, 140, 144);
            Assert.Equal(16, ring.Count);

            var report = PerimeterClosure.Evaluate(ring, cell =>
            {
                if (cell.X == 139 && cell.Z == 144)
                {
                    return new PerimeterCellFact
                    {
                        Kind = PerimeterClosure.KindPlant,
                        DefName = "Plant_TreePoplar"
                    };
                }
                return new PerimeterCellFact
                {
                    Kind = PerimeterClosure.KindBuiltWall,
                    DefName = "Wall"
                };
            });

            Assert.False(report.Closed);
            Assert.Equal(1, report.Holes);
            Assert.Equal(15, report.Built);
            Assert.Equal(0, report.InProgress);
            Assert.Equal(16, report.Expected);

            var hole = Assert.Single(report.HoleList);
            Assert.Equal(139, hole.X);
            Assert.Equal(144, hole.Z);
            Assert.Equal("plant Plant_TreePoplar blocks (139,144)", hole.Reason);
            Assert.Equal("plant", hole.Blocker);
            Assert.Equal("call designate_area kind=harvest or chop_wood", hole.Hint);
            Assert.Equal("perimeter_open", PerimeterClosure.ClosureStatus(report));
        }

        [Fact]
        public void ScenarioB_HoleAndBlueprint_InProgressAndHoleCounted()
        {
            var ring = PerimeterClosure.RectRing(135, 141, 140, 144);
            Assert.Equal(16, ring.Count);

            var report = PerimeterClosure.Evaluate(ring, cell =>
            {
                if (cell.X == 139 && cell.Z == 144)
                {
                    return new PerimeterCellFact
                    {
                        Kind = PerimeterClosure.KindPlant,
                        DefName = "Plant_TreePoplar"
                    };
                }
                if (cell.X == 135 && cell.Z == 141)
                {
                    return new PerimeterCellFact
                    {
                        Kind = PerimeterClosure.KindBlueprint,
                        DefName = "Wall"
                    };
                }
                return new PerimeterCellFact
                {
                    Kind = PerimeterClosure.KindBuiltWall,
                    DefName = "Wall"
                };
            });

            Assert.False(report.Closed);
            Assert.Equal(1, report.Holes);
            Assert.Equal(1, report.InProgress);
            Assert.Equal(14, report.Built);
            Assert.Equal("perimeter_open", PerimeterClosure.ClosureStatus(report));
        }

        [Fact]
        public void ScenarioC_AllBuilt_ReturnsClosed()
        {
            var ring = PerimeterClosure.RectRing(135, 141, 140, 144);
            var report = PerimeterClosure.Evaluate(ring, _ => new PerimeterCellFact
            {
                Kind = PerimeterClosure.KindBuiltWall,
                DefName = "Wall"
            });

            Assert.True(report.Closed);
            Assert.Equal(16, report.Built);
            Assert.Equal(0, report.Holes);
            Assert.Equal(0, report.InProgress);
            Assert.Empty(report.HoleList);
            Assert.Equal("closed", PerimeterClosure.ClosureStatus(report));
        }

        [Fact]
        public void ScenarioD_DoorCountsAsBuiltClosure()
        {
            var ring = PerimeterClosure.RectRing(135, 141, 140, 144);
            var report = PerimeterClosure.Evaluate(ring, cell =>
            {
                if (cell.X == 135 && cell.Z == 141)
                {
                    return new PerimeterCellFact
                    {
                        Kind = PerimeterClosure.KindBuiltDoor,
                        DefName = "Door"
                    };
                }
                return new PerimeterCellFact
                {
                    Kind = PerimeterClosure.KindBuiltWall,
                    DefName = "Wall"
                };
            });

            Assert.True(report.Closed);
            Assert.Equal(16, report.Built);
            Assert.Equal(0, report.Holes);
            Assert.Equal("closed", PerimeterClosure.ClosureStatus(report));
        }

        [Fact]
        public void ScenarioE_TruncatedPlan_InferredRingFromRect()
        {
            var fullRing = PerimeterClosure.RectRing(135, 141, 140, 144);
            Assert.Equal(16, fullRing.Count);

            // 15 of 16 cells (cell 139,144 skipped)
            var shellCells = fullRing.Where(c => !(c.X == 139 && c.Z == 144)).ToList();
            Assert.Equal(15, shellCells.Count);

            var expected = PerimeterClosure.BuildExpected(shellCells, 135, 141, 140, 144);

            Assert.Equal(16, expected.Count);
            Assert.True(expected.RingInferred);
            Assert.Equal(PerimeterClosure.NoteRingInferred, expected.Note);

            // Expectation contains cell (139,144)
            Assert.Contains(expected, c => c.X == 139 && c.Z == 144);
        }

        [Fact]
        public void ScenarioF_LShapePlan_PlannedCellsOutsideRectRing_ReturnsPlan()
        {
            // Cells form an L-shaped perimeter with cells not on the bounding rect ring
            var shellCells = new List<PerimeterCellPlan>
            {
                new PerimeterCellPlan { X = 0, Z = 0, Role = PerimeterClosure.RoleWall, ExpectedDef = "Wall" },
                new PerimeterCellPlan { X = 0, Z = 1, Role = PerimeterClosure.RoleWall, ExpectedDef = "Wall" },
                new PerimeterCellPlan { X = 0, Z = 2, Role = PerimeterClosure.RoleWall, ExpectedDef = "Wall" },
                new PerimeterCellPlan { X = 1, Z = 0, Role = PerimeterClosure.RoleWall, ExpectedDef = "Wall" },
                new PerimeterCellPlan { X = 2, Z = 0, Role = PerimeterClosure.RoleWall, ExpectedDef = "Wall" },
                new PerimeterCellPlan { X = 1, Z = 1, Role = PerimeterClosure.RoleWall, ExpectedDef = "Wall" } // Interior cell for rect (0,0,2,2)
            };

            var expected = PerimeterClosure.BuildExpected(shellCells, 0, 0, 2, 2);

            Assert.False(expected.RingInferred);
            Assert.Equal(PerimeterClosure.NoteRingNotInferred, expected.Note);
            Assert.Equal(shellCells.Count, expected.Count);
            for (int i = 0; i < shellCells.Count; i++)
            {
                Assert.Equal(shellCells[i].X, expected[i].X);
                Assert.Equal(shellCells[i].Z, expected[i].Z);
            }
        }

        [Fact]
        public void ScenarioG_NoShellCells_RectWithInterior_InfersRing()
        {
            var expected = PerimeterClosure.BuildExpected(new List<PerimeterCellPlan>(), 0, 0, 4, 4);

            Assert.Equal(16, expected.Count);
            Assert.True(expected.RingInferred);
            Assert.Equal(PerimeterClosure.NoteRingInferred, expected.Note);
            Assert.All(expected, c => Assert.Equal(PerimeterClosure.RoleWall, c.Role));
        }

        [Fact]
        public void ScenarioH_NoShellCells_RectWithoutInterior_ReturnsEmptyAndClosed()
        {
            var expected1 = PerimeterClosure.BuildExpected(null, 0, 0, 0, 0);
            Assert.Empty(expected1);
            Assert.Equal(PerimeterClosure.NoteNoPerimeter, expected1.Note);

            var report1 = PerimeterClosure.Evaluate(expected1, _ => null);
            Assert.True(report1.Closed);
            Assert.Equal(PerimeterClosure.NoteNoPerimeter, report1.Note);

            var expected2 = PerimeterClosure.BuildExpected(new List<PerimeterCellPlan>(), 0, 0, 1, 1);
            Assert.Empty(expected2);
            Assert.Equal(PerimeterClosure.NoteNoPerimeter, expected2.Note);

            var report2 = PerimeterClosure.Evaluate(expected2, _ => null);
            Assert.True(report2.Closed);
            Assert.Equal(PerimeterClosure.NoteNoPerimeter, report2.Note);
        }

        [Fact]
        public void ScenarioI_RectRing_NormalizesInvertedCoords_NoDuplicateCorners()
        {
            var ring = PerimeterClosure.RectRing(4, 4, 0, 0);
            Assert.Equal(16, ring.Count);

            // Uniqueness check of all cells
            var set = new HashSet<(int, int)>();
            foreach (var c in ring)
            {
                Assert.True(set.Add((c.X, c.Z)), $"Duplicate cell at ({c.X},{c.Z})");
            }

            // Deterministic order check: x ASC, then z ASC
            for (int i = 1; i < ring.Count; i++)
            {
                var prev = ring[i - 1];
                var curr = ring[i];
                Assert.True(curr.X > prev.X || (curr.X == prev.X && curr.Z > prev.Z),
                    $"Not ordered: ({prev.X},{prev.Z}) before ({curr.X},{curr.Z})");
            }
        }

        [Fact]
        public void ScenarioK_RingCoversShell_EmptyRingAndOutsideCell()
        {
            var validRing = PerimeterClosure.RectRing(0, 0, 3, 3);
            var shellOnRing = new List<PerimeterCellPlan>
            {
                new PerimeterCellPlan { X = 0, Z = 0 },
                new PerimeterCellPlan { X = 3, Z = 3 }
            };
            var shellOutside = new List<PerimeterCellPlan>
            {
                new PerimeterCellPlan { X = 0, Z = 0 },
                new PerimeterCellPlan { X = 1, Z = 1 } // inside ring 0..3x0..3, not on the boundary
            };

            Assert.False(PerimeterClosure.RingCoversShell(shellOnRing, null));
            Assert.False(PerimeterClosure.RingCoversShell(shellOnRing, new List<PerimeterCellPlan>()));
            Assert.False(PerimeterClosure.RingCoversShell(shellOutside, validRing));
            Assert.True(PerimeterClosure.RingCoversShell(shellOnRing, validRing));
        }

        [Fact]
        public void ScenarioL_HoleReasonAndBlockerHint_AllKinds()
        {
            var cellWall = new PerimeterCellPlan { X = 10, Z = 20, Role = PerimeterClosure.RoleWall };
            var cellDoor = new PerimeterCellPlan { X = 10, Z = 20, Role = PerimeterClosure.RoleDoor };

            // out_of_map
            var fOut = new PerimeterCellFact { Kind = PerimeterClosure.KindOutOfMap };
            Assert.Equal("cell (10,20) is outside the map", PerimeterClosure.HoleReason(cellWall, fOut));
            Assert.Equal("move the site inside the map", PerimeterClosure.BlockerHint(fOut.Kind));

            // empty Wall
            var fEmpty = new PerimeterCellFact { Kind = PerimeterClosure.KindEmpty };
            Assert.Equal("no Wall built at (10,20)", PerimeterClosure.HoleReason(cellWall, fEmpty));
            Assert.Equal("call place_blueprint", PerimeterClosure.BlockerHint(fEmpty.Kind));

            // empty Door
            Assert.Equal("no Door built at (10,20)", PerimeterClosure.HoleReason(cellDoor, fEmpty));

            // plant
            var fPlant = new PerimeterCellFact { Kind = PerimeterClosure.KindPlant, DefName = "Plant_TreeOak" };
            Assert.Equal("plant Plant_TreeOak blocks (10,20)", PerimeterClosure.HoleReason(cellWall, fPlant));
            Assert.Equal("call designate_area kind=harvest or chop_wood", PerimeterClosure.BlockerHint(fPlant.Kind));

            // rock with defName
            var fRock = new PerimeterCellFact { Kind = PerimeterClosure.KindRock, DefName = "Granite" };
            Assert.Equal("rock Granite blocks (10,20)", PerimeterClosure.HoleReason(cellWall, fRock));
            Assert.Equal("call designate_area kind=mine", PerimeterClosure.BlockerHint(fRock.Kind));

            // rock without defName
            var fRockNoDef = new PerimeterCellFact { Kind = PerimeterClosure.KindRock };
            Assert.Equal("rock blocks (10,20)", PerimeterClosure.HoleReason(cellWall, fRockNoDef));

            // water
            var fWater = new PerimeterCellFact { Kind = PerimeterClosure.KindWater, DefName = "WaterDeep" };
            Assert.Equal("water WaterDeep blocks (10,20)", PerimeterClosure.HoleReason(cellWall, fWater));
            Assert.Equal("move the site away from water", PerimeterClosure.BlockerHint(fWater.Kind));

            // rubble
            var fRubble = new PerimeterCellFact { Kind = PerimeterClosure.KindRubble, DefName = "RubbleBuilding" };
            Assert.Equal("rubble RubbleBuilding blocks (10,20)", PerimeterClosure.HoleReason(cellWall, fRubble));
            Assert.Equal("clear the cell before placing the blueprint", PerimeterClosure.BlockerHint(fRubble.Kind));

            // item
            var fItem = new PerimeterCellFact { Kind = PerimeterClosure.KindItem, DefName = "WoodLog" };
            Assert.Equal("item WoodLog blocks (10,20)", PerimeterClosure.HoleReason(cellWall, fItem));
            Assert.Equal("call haul_items", PerimeterClosure.BlockerHint(fItem.Kind));

            // other_building
            var fOther = new PerimeterCellFact { Kind = PerimeterClosure.KindOtherBuilding, DefName = "Campfire" };
            Assert.Equal("other_building Campfire blocks (10,20)", PerimeterClosure.HoleReason(cellWall, fOther));
            Assert.Equal("clear the cell before placing the blueprint", PerimeterClosure.BlockerHint(fOther.Kind));

            // unknown
            var fUnknown = new PerimeterCellFact { Kind = "something_strange" };
            Assert.Equal("unknown world state at (10,20)", PerimeterClosure.HoleReason(cellWall, fUnknown));
            Assert.Null(PerimeterClosure.BlockerHint(fUnknown.Kind));

            // built / blueprint hints are null
            Assert.Null(PerimeterClosure.BlockerHint(PerimeterClosure.KindBuiltWall));
            Assert.Null(PerimeterClosure.BlockerHint(PerimeterClosure.KindBuiltDoor));
            Assert.Null(PerimeterClosure.BlockerHint(PerimeterClosure.KindBlueprint));
            Assert.Null(PerimeterClosure.BlockerHint(PerimeterClosure.KindFrame));
        }

        [Fact]
        public void ScenarioM_Evaluate_NullInputs_ReturnsEmptyReportWithoutThrowing()
        {
            var report = PerimeterClosure.Evaluate(null, null);

            Assert.NotNull(report);
            Assert.Equal(0, report.Expected);
            Assert.Equal(0, report.Built);
            Assert.Equal(0, report.InProgress);
            Assert.Equal(0, report.Holes);
            Assert.True(report.Closed);
            Assert.NotNull(report.HoleList);
            Assert.Empty(report.HoleList);
            Assert.NotNull(report.ExpectedCells);
            Assert.Empty(report.ExpectedCells);
            Assert.Equal("closed", PerimeterClosure.ClosureStatus(report));
        }

        [Fact]
        public void Evaluate_AllBlueprints_ClosedIsFalse_StatusIsInProgress()
        {
            var ring = PerimeterClosure.RectRing(135, 141, 140, 144);
            Assert.Equal(16, ring.Count);

            var report = PerimeterClosure.Evaluate(ring, cell => new PerimeterCellFact
            {
                Kind = PerimeterClosure.KindBlueprint,
                DefName = "Wall"
            });

            Assert.Equal(16, report.Expected);
            Assert.Equal(0, report.Built);
            Assert.Equal(16, report.InProgress);
            Assert.Equal(0, report.Holes);
            Assert.False(report.Closed);
            Assert.Equal(PerimeterClosure.StatusInProgress, PerimeterClosure.ClosureStatus(report));
        }

        [Fact]
        public void Evaluate_15BuiltAnd1Frame_ClosedIsFalse_StatusIsInProgress()
        {
            var ring = PerimeterClosure.RectRing(135, 141, 140, 144);
            Assert.Equal(16, ring.Count);

            var report = PerimeterClosure.Evaluate(ring, cell =>
            {
                if (cell.X == 135 && cell.Z == 141)
                {
                    return new PerimeterCellFact
                    {
                        Kind = PerimeterClosure.KindFrame,
                        DefName = "Wall"
                    };
                }
                return new PerimeterCellFact
                {
                    Kind = PerimeterClosure.KindBuiltWall,
                    DefName = "Wall"
                };
            });

            Assert.Equal(16, report.Expected);
            Assert.Equal(15, report.Built);
            Assert.Equal(1, report.InProgress);
            Assert.Equal(0, report.Holes);
            Assert.False(report.Closed);
            Assert.Equal("in_progress", PerimeterClosure.ClosureStatus(report));
        }

        [Fact]
        public void SourceGate_ToolsUsePerimeterClosure_AndContainExpectedFields()
        {
            string repoDir = FindRepoDir();
            string toolsDir = Path.Combine(repoDir, "Source", "Tools");

            string manageTool = File.ReadAllText(Path.Combine(toolsDir, "ManageProjectTool.cs"));
            string opsTool = File.ReadAllText(Path.Combine(toolsDir, "ConstructionProjectOps.cs"));

            Assert.Contains("PerimeterClosure.BuildExpected(", manageTool);
            Assert.Contains("PerimeterClosure.Evaluate(", manageTool);

            Assert.Contains("PerimeterClosure.BuildExpected(", opsTool);
            Assert.Contains("PerimeterClosure.Evaluate(", opsTool);

            Assert.Contains("perimeter_built", manageTool);
            Assert.Contains("perimeter_in_progress", manageTool);
        }

        [Fact]
        public void MayPlaceFurniture_All16Blueprints_ReturnsFalse_AndStatusIsInProgress()
        {
            var ring = PerimeterClosure.RectRing(135, 141, 140, 144);
            Assert.Equal(16, ring.Count);

            var report = PerimeterClosure.Evaluate(ring, cell => new PerimeterCellFact
            {
                Kind = PerimeterClosure.KindBlueprint,
                DefName = "Wall"
            });

            Assert.False(PerimeterClosure.MayPlaceFurniture(report));
            Assert.Equal(0, report.Holes);
            Assert.Equal(16, report.InProgress);
            Assert.Equal(0, report.Built);
            Assert.False(report.Closed);
            Assert.Equal(PerimeterClosure.StatusInProgress, PerimeterClosure.ClosureStatus(report));
        }

        [Fact]
        public void MayPlaceFurniture_15BuiltAnd1Frame_ReturnsFalse()
        {
            var ring = PerimeterClosure.RectRing(135, 141, 140, 144);
            var report = PerimeterClosure.Evaluate(ring, cell =>
            {
                if (cell.X == 135 && cell.Z == 141)
                {
                    return new PerimeterCellFact
                    {
                        Kind = PerimeterClosure.KindFrame,
                        DefName = "Wall"
                    };
                }
                return new PerimeterCellFact
                {
                    Kind = PerimeterClosure.KindBuiltWall,
                    DefName = "Wall"
                };
            });

            Assert.False(PerimeterClosure.MayPlaceFurniture(report));
            Assert.Equal(0, report.Holes);
            Assert.Equal(1, report.InProgress);
            Assert.Equal(15, report.Built);
            Assert.False(report.Closed);
            Assert.Equal(PerimeterClosure.StatusInProgress, PerimeterClosure.ClosureStatus(report));
        }

        [Fact]
        public void MayPlaceFurniture_AllBuilt_ReturnsTrue_AndNullReturnsFalse()
        {
            var ring = PerimeterClosure.RectRing(135, 141, 140, 144);
            var report = PerimeterClosure.Evaluate(ring, cell => new PerimeterCellFact
            {
                Kind = PerimeterClosure.KindBuiltWall,
                DefName = "Wall"
            });

            Assert.True(report.Closed);
            Assert.True(PerimeterClosure.MayPlaceFurniture(report));
            Assert.False(PerimeterClosure.MayPlaceFurniture(null));
        }

        [Fact]
        public void InProgressFurnitureNote_FormatsLiteralExpectedString()
        {
            string note = PerimeterClosure.InProgressFurnitureNote(16);
            Assert.Equal("perimeter not closed: 16 cells still under construction (blueprint/frame)", note);
        }

        [Fact]
        public void SourceGate_ManageProjectTool_UsesPerimeterClosure()
        {
            string repoDir = FindRepoDir();
            string manageTool = File.ReadAllText(Path.Combine(repoDir, "Source", "Tools", "ManageProjectTool.cs"));
            string closureSrc = File.ReadAllText(Path.Combine(repoDir, "Source", "Construction", "PerimeterClosure.cs"));

            Assert.DoesNotContain("perimeterReport.Holes == 0", manageTool);
            Assert.Contains("PerimeterClosure.Evaluate(", manageTool);

            Assert.Contains("MayPlaceFurniture", closureSrc);
            Assert.Contains("InProgressFurnitureNote", closureSrc);
        }
    }
}
