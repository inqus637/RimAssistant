using System;
using System.Collections.Generic;
using System.Linq;
using RimAssistant.Construction;
using RimAssistant.Tools;
using Xunit;

namespace RimAssistant.Tests
{
    /// <summary>
    /// Unit tests of the pure BCL core of the build-site assessment <see cref="BuildSiteAssessment"/>.
    /// They check geometry, terrain classification, prep work, the materials estimate and the verdict.
    /// </summary>
    public class BuildSiteAssessmentTests
    {
        private static List<SiteCellSample> MakeFlatCells(int minX, int minZ, int maxX, int maxZ, double fertility = 1.0)
        {
            var list = new List<SiteCellSample>();
            int x1 = Math.Min(minX, maxX);
            int x2 = Math.Max(minX, maxX);
            int z1 = Math.Min(minZ, maxZ);
            int z2 = Math.Max(minZ, maxZ);
            for (int x = x1; x <= x2; x++)
            {
                for (int z = z1; z <= z2; z++)
                {
                    list.Add(new SiteCellSample
                    {
                        X = x,
                        Z = z,
                        Kind = SiteCellKind.Flat,
                        Roofed = false,
                        Road = false,
                        FertilityKnown = true,
                        Fertility = fertility
                    });
                }
            }
            return list;
        }

        // 1) rect 12x10 -> perimeter 40, interior 80, cells_total 120
        [Fact]
        public void Rect12x10_CalculatesPerimeter40Interior80Cells120()
        {
            var input = new SiteAssessmentInput
            {
                MinX = 0,
                MinZ = 0,
                MaxX = 11,
                MaxZ = 9,
                Cells = MakeFlatCells(0, 0, 11, 9)
            };

            var result = BuildSiteAssessment.AssessSite(input);

            Assert.Equal(12, result.Cost["rect_w"]);
            Assert.Equal(10, result.Cost["rect_h"]);
            Assert.Equal(120, result.Cost["cells_total"]);
            Assert.Equal(40, result.Cost["perimeter_cells"]);
            Assert.Equal(80, result.Cost["interior_cells"]);
            Assert.Equal(40, result.ExistingWalls["perimeter_cells"]);
        }

        // 2) rect 1x1 -> perimeter 1, interior 0, floor_cells 0, without exceptions
        [Fact]
        public void Rect1x1_CalculatesPerimeter1Interior0Floor0_NoExceptions()
        {
            var input = new SiteAssessmentInput
            {
                MinX = 5,
                MinZ = 5,
                MaxX = 5,
                MaxZ = 5,
                Cells = MakeFlatCells(5, 5, 5, 5)
            };

            var result = BuildSiteAssessment.AssessSite(input);

            Assert.Equal(1, result.Cost["rect_w"]);
            Assert.Equal(1, result.Cost["rect_h"]);
            Assert.Equal(1, result.Cost["cells_total"]);
            Assert.Equal(1, result.Cost["perimeter_cells"]);
            Assert.Equal(0, result.Cost["interior_cells"]);
            Assert.Equal(0, result.Cost["floor_cells"]);
        }

        // 3) rect 2x5 -> interior 0, floor_cells 0, perimeter 10
        [Fact]
        public void Rect2x5_CalculatesPerimeter10Interior0Floor0()
        {
            var input = new SiteAssessmentInput
            {
                MinX = 0,
                MinZ = 0,
                MaxX = 1,
                MaxZ = 4,
                Cells = MakeFlatCells(0, 0, 1, 4)
            };

            var result = BuildSiteAssessment.AssessSite(input);

            Assert.Equal(2, result.Cost["rect_w"]);
            Assert.Equal(5, result.Cost["rect_h"]);
            Assert.Equal(10, result.Cost["cells_total"]);
            Assert.Equal(10, result.Cost["perimeter_cells"]);
            Assert.Equal(0, result.Cost["interior_cells"]);
            Assert.Equal(0, result.Cost["floor_cells"]);
        }

        // 4) 6 shared walls on a 12x10 perimeter -> shared_wall_cells 6, wall_cells_to_build 34, wall position Needed = 34 * PerCell
        [Fact]
        public void SharedWallsOnPerimeter_ReducesWallCellsToBuildAndNeededCost()
        {
            var shared = new List<SharedWallCell>
            {
                new SharedWallCell { X = 0, Z = 1, DefName = "Wall" },
                new SharedWallCell { X = 0, Z = 2, DefName = "Wall" },
                new SharedWallCell { X = 0, Z = 3, DefName = "Wall" },
                new SharedWallCell { X = 0, Z = 4, DefName = "Wall" },
                new SharedWallCell { X = 0, Z = 5, DefName = "Wall" },
                new SharedWallCell { X = 0, Z = 6, DefName = "Wall" }
            };

            var input = new SiteAssessmentInput
            {
                MinX = 0,
                MinZ = 0,
                MaxX = 11,
                MaxZ = 9,
                Cells = MakeFlatCells(0, 0, 11, 9),
                SharedWalls = shared,
                Wall = new DefCostSpec
                {
                    DefName = "Wall",
                    Fixed = new List<CostEntry>
                    {
                        new CostEntry { DefName = "Steel", Count = 5 }
                    }
                }
            };

            var result = BuildSiteAssessment.AssessSite(input);

            Assert.Equal(6, result.Cost["shared_wall_cells"]);
            Assert.Equal(6, result.ExistingWalls["shared_wall_cells"]);
            Assert.Equal(34, result.Cost["wall_cells_to_build"]);

            var wallPos = Assert.Single(result.Positions);
            Assert.Equal("wall", wallPos.Role);
            Assert.Equal(34, wallPos.Cells);
            Assert.Equal(5, wallPos.PerCell);
            Assert.Equal(170, wallPos.Needed); // 34 * 5
        }

        // 5) shared wall outside the perimeter -> interior_existing_walls 1, wall_cells_to_build does not decrease
        [Fact]
        public void SharedWallInsideInterior_CountsAsInteriorExistingWall_DoesNotReduceWallCellsToBuild()
        {
            var shared = new List<SharedWallCell>
            {
                new SharedWallCell { X = 5, Z = 5, DefName = "Wall" } // interior for 0..11, 0..9
            };

            var input = new SiteAssessmentInput
            {
                MinX = 0,
                MinZ = 0,
                MaxX = 11,
                MaxZ = 9,
                Cells = MakeFlatCells(0, 0, 11, 9),
                SharedWalls = shared,
                Wall = new DefCostSpec
                {
                    DefName = "Wall",
                    Fixed = new List<CostEntry> { new CostEntry { DefName = "Steel", Count = 5 } }
                }
            };

            var result = BuildSiteAssessment.AssessSite(input);

            Assert.Equal(0, result.Cost["shared_wall_cells"]);
            Assert.Equal(1, result.ExistingWalls["interior_existing_walls"]);
            Assert.Equal(40, result.Cost["wall_cells_to_build"]); // 40 did not decrease
        }

        // 6) prep_work: 14 trees -> "chop 14 trees (call chop_wood)"; 6 rubble -> "clear 6 rubble";
        // 2 walls (interior) -> "deconstruct 2 walls (designate_area dry_run)"; 3 items -> "haul 3 items (call haul_items)";
        // 4 rock cells -> "mine 4 rock cells (call designate_area)"; the line order is fixed:
        // trees, plants, rubble, rock, walls, items, zones
        [Fact]
        public void PrepWork_FormatsAndOrdersWorksDeterministically()
        {
            var cells = MakeFlatCells(0, 0, 11, 9);
            // Make 4 rock cells in the interior
            for (int i = 0; i < 4; i++)
            {
                cells[i + 15].Kind = SiteCellKind.Rock;
            }

            var obstacles = new List<SiteObstacle>();
            for (int i = 0; i < 14; i++)
            {
                obstacles.Add(new SiteObstacle { X = 1 + (i % 8), Z = 1 + (i / 8), Kind = ObstacleKind.Tree, DefName = "Plant_TreeOak" });
            }
            for (int i = 0; i < 6; i++)
            {
                obstacles.Add(new SiteObstacle { X = 2 + i, Z = 3, Kind = ObstacleKind.Rubble, DefName = "Filth_RubbleBuilding" });
            }
            // 2 walls in the interior
            obstacles.Add(new SiteObstacle { X = 5, Z = 5, Kind = ObstacleKind.Wall, DefName = "Wall" });
            obstacles.Add(new SiteObstacle { X = 6, Z = 5, Kind = ObstacleKind.Wall, DefName = "Wall" });

            // 3 items
            for (int i = 0; i < 3; i++)
            {
                obstacles.Add(new SiteObstacle { X = 7 + i, Z = 6, Kind = ObstacleKind.Item, DefName = "MealSurvivalPack" });
            }

            var input = new SiteAssessmentInput
            {
                MinX = 0,
                MinZ = 0,
                MaxX = 11,
                MaxZ = 9,
                Cells = cells,
                Obstacles = obstacles
            };

            var result = BuildSiteAssessment.AssessSite(input);

            Assert.Equal(5, result.PrepWork.Count);
            Assert.Equal("chop 14 trees (call chop_wood)", result.PrepWork[0]);
            Assert.Equal("clear 6 rubble", result.PrepWork[1]);
            Assert.Equal("mine 4 rock cells (call designate_area)", result.PrepWork[2]);
            Assert.Equal("deconstruct 2 walls (designate_area dry_run)", result.PrepWork[3]);
            Assert.Equal("haul 3 items (call haul_items)", result.PrepWork[4]);
        }

        // 7) stuff arithmetic: Wall.StuffCount=5, perimeter 40, shared 6 -> Needed 170;
        // options WoodLog 40 / Steel 12 -> chosen WoodLog, Have 40, Missing 130
        [Fact]
        public void StuffArithmetic_ChoosesHighestAvailableStuffOption()
        {
            var shared = new List<SharedWallCell>();
            for (int z = 1; z <= 6; z++)
            {
                shared.Add(new SharedWallCell { X = 0, Z = z, DefName = "Wall" });
            }

            var input = new SiteAssessmentInput
            {
                MinX = 0,
                MinZ = 0,
                MaxX = 11,
                MaxZ = 9,
                Cells = MakeFlatCells(0, 0, 11, 9),
                SharedWalls = shared,
                Wall = new DefCostSpec
                {
                    DefName = "Wall",
                    StuffCount = 5,
                    StuffCategories = new List<string> { "Woody", "Metallic" }
                },
                WallStuffOptions = new List<StuffOption>
                {
                    new StuffOption { DefName = "WoodLog", Available = 40 },
                    new StuffOption { DefName = "Steel", Available = 12 }
                }
            };

            var result = BuildSiteAssessment.AssessSite(input);

            var pos = Assert.Single(result.Positions);
            Assert.Equal("wall", pos.Role);
            Assert.Equal("Wall", pos.DefName);
            Assert.Equal("WoodLog", pos.ItemDefName);
            Assert.Equal(34, pos.Cells);
            Assert.Equal(5, pos.PerCell);
            Assert.Equal(170, pos.Needed);
            Assert.Equal(40, pos.Have);
            Assert.Equal(130, pos.Missing);
            Assert.Contains("chosen WoodLog", pos.Note);
            Assert.Contains("stuff categories: Woody, Metallic", pos.Note);
        }

        // 8) fixed door position: costList Steel 40, DoorCount 1 -> Needed 40, Have 10, Missing 30
        [Fact]
        public void FixedDoorPosition_CalculatesNeededHaveMissing()
        {
            var input = new SiteAssessmentInput
            {
                MinX = 0,
                MinZ = 0,
                MaxX = 11,
                MaxZ = 9,
                Cells = MakeFlatCells(0, 0, 11, 9),
                Wall = new DefCostSpec { DefName = "Wall", Fixed = new List<CostEntry>() },
                Door = new DefCostSpec
                {
                    DefName = "Door",
                    Fixed = new List<CostEntry>
                    {
                        new CostEntry { DefName = "Steel", Count = 40 }
                    }
                },
                DoorCount = 1,
                Available = new Dictionary<string, int> { { "Steel", 10 } }
            };

            var result = BuildSiteAssessment.AssessSite(input);

            Assert.Equal(1, result.Cost["doors"]);
            var doorPos = Assert.Single(result.Positions, p => p.Role == "door");
            Assert.Equal("Steel", doorPos.ItemDefName);
            Assert.Equal(1, doorPos.Cells);
            Assert.Equal(40, doorPos.PerCell);
            Assert.Equal(40, doorPos.Needed);
            Assert.Equal(10, doorPos.Have);
            Assert.Equal(30, doorPos.Missing);
        }

        // 9) floor: interior 80, Concrete costList Steel 1 -> Needed 80
        [Fact]
        public void FloorCost_CalculatesInteriorCellsTimesCost()
        {
            var input = new SiteAssessmentInput
            {
                MinX = 0,
                MinZ = 0,
                MaxX = 11,
                MaxZ = 9,
                Cells = MakeFlatCells(0, 0, 11, 9),
                Floor = new DefCostSpec
                {
                    DefName = "Concrete",
                    Fixed = new List<CostEntry>
                    {
                        new CostEntry { DefName = "Steel", Count = 1 }
                    }
                },
                Available = new Dictionary<string, int> { { "Steel", 100 } }
            };

            var result = BuildSiteAssessment.AssessSite(input);

            Assert.Equal(80, result.Cost["floor_cells"]);
            var floorPos = Assert.Single(result.Positions);
            Assert.Equal("floor", floorPos.Role);
            Assert.Equal("Concrete", floorPos.DefName);
            Assert.Equal("Steel", floorPos.ItemDefName);
            Assert.Equal(80, floorPos.Cells);
            Assert.Equal(1, floorPos.PerCell);
            Assert.Equal(80, floorPos.Needed);
            Assert.Equal(100, floorPos.Have);
            Assert.Equal(0, floorPos.Missing);
        }

        // 10) clean flat site, materials sufficient -> verdict "ok", Deficit empty
        [Fact]
        public void CleanFlatSiteWithSufficientMaterials_GivesVerdictOkAndEmptyDeficit()
        {
            var input = new SiteAssessmentInput
            {
                MinX = 0,
                MinZ = 0,
                MaxX = 9,
                MaxZ = 9,
                Cells = MakeFlatCells(0, 0, 9, 9),
                Wall = new DefCostSpec
                {
                    DefName = "Wall",
                    Fixed = new List<CostEntry> { new CostEntry { DefName = "WoodLog", Count = 5 } }
                },
                Available = new Dictionary<string, int> { { "WoodLog", 1000 } }
            };

            var result = BuildSiteAssessment.AssessSite(input);

            Assert.Equal("ok", result.Verdict);
            Assert.Empty(result.Reasons);
            Assert.Empty(result.PrepWork);
            Assert.Empty(result.Deficit);
        }

        // 11) trees present -> verdict "ok_with_prep", Reasons empty
        [Fact]
        public void TreesPresent_GivesVerdictOkWithPrep()
        {
            var input = new SiteAssessmentInput
            {
                MinX = 0,
                MinZ = 0,
                MaxX = 9,
                MaxZ = 9,
                Cells = MakeFlatCells(0, 0, 9, 9),
                Obstacles = new List<SiteObstacle>
                {
                    new SiteObstacle { X = 5, Z = 5, Kind = ObstacleKind.Tree, DefName = "Plant_TreePine" }
                }
            };

            var result = BuildSiteAssessment.AssessSite(input);

            Assert.Equal("ok_with_prep", result.Verdict);
            Assert.Empty(result.Reasons);
            Assert.Single(result.PrepWork);
            Assert.Contains("chop 1 trees", result.PrepWork[0]);
        }

        // 12) 1 water cell -> not_suitable + Reason "water: 1 cells"
        [Fact]
        public void WaterCell_GivesVerdictNotSuitableWithWaterReason()
        {
            var cells = MakeFlatCells(0, 0, 9, 9);
            cells[10].Kind = SiteCellKind.Water;

            var input = new SiteAssessmentInput
            {
                MinX = 0,
                MinZ = 0,
                MaxX = 9,
                MaxZ = 9,
                Cells = cells
            };

            var result = BuildSiteAssessment.AssessSite(input);

            Assert.Equal("not_suitable", result.Verdict);
            Assert.Contains("water: 1 cells", result.Reasons);
        }

        // 13) rockShare exactly 0.25 -> NOT not_suitable; 0.26 -> not_suitable with Reason "rock:"
        [Fact]
        public void RockShareThreshold_BoundaryCheck25Vs26Percent()
        {
            // 100 cells (10x10)
            var cells25 = MakeFlatCells(0, 0, 9, 9);
            for (int i = 0; i < 25; i++)
            {
                cells25[i].Kind = SiteCellKind.Rock;
            }

            var input25 = new SiteAssessmentInput
            {
                MinX = 0,
                MinZ = 0,
                MaxX = 9,
                MaxZ = 9,
                Cells = cells25
            };

            var result25 = BuildSiteAssessment.AssessSite(input25);
            Assert.NotEqual("not_suitable", result25.Verdict);
            Assert.DoesNotContain(result25.Reasons, r => r.StartsWith("rock:"));

            var cells26 = MakeFlatCells(0, 0, 9, 9);
            for (int i = 0; i < 26; i++)
            {
                cells26[i].Kind = SiteCellKind.Rock;
            }

            var input26 = new SiteAssessmentInput
            {
                MinX = 0,
                MinZ = 0,
                MaxX = 9,
                MaxZ = 9,
                Cells = cells26
            };

            var result26 = BuildSiteAssessment.AssessSite(input26);
            Assert.Equal("not_suitable", result26.Verdict);
            Assert.Contains(result26.Reasons, r => r.StartsWith("rock:"));
        }

        // 14) growing: FertilityAvg 0.10 -> not_suitable + "fertility too low"; 0.60 -> ok
        [Fact]
        public void GrowingPurpose_ChecksFertilityThreshold()
        {
            var inputLow = new SiteAssessmentInput
            {
                MinX = 0,
                MinZ = 0,
                MaxX = 9,
                MaxZ = 9,
                Purpose = "growing",
                Cells = MakeFlatCells(0, 0, 9, 9, fertility: 0.10)
            };

            var resultLow = BuildSiteAssessment.AssessSite(inputLow);
            Assert.Equal("not_suitable", resultLow.Verdict);
            Assert.Contains(resultLow.Reasons, r => r.StartsWith("fertility too low: avg 0.1 < 0.25"));

            var inputGood = new SiteAssessmentInput
            {
                MinX = 0,
                MinZ = 0,
                MaxX = 9,
                MaxZ = 9,
                Purpose = "growing",
                Cells = MakeFlatCells(0, 0, 9, 9, fertility: 0.60)
            };

            var resultGood = BuildSiteAssessment.AssessSite(inputGood);
            Assert.Equal("ok", resultGood.Verdict);
            Assert.Empty(resultGood.Reasons);
        }

        // 15) structure rect 2x5 -> not_suitable + "no interior cells"
        [Fact]
        public void StructurePurpose_Rect2x5_GivesNotSuitableNoInteriorCells()
        {
            var input = new SiteAssessmentInput
            {
                MinX = 0,
                MinZ = 0,
                MaxX = 1,
                MaxZ = 4,
                Purpose = "structure",
                Cells = MakeFlatCells(0, 0, 1, 4)
            };

            var result = BuildSiteAssessment.AssessSite(input);

            Assert.Equal("not_suitable", result.Verdict);
            Assert.Contains("no interior cells: structure needs at least 3x3", result.Reasons);
        }

        // 16) null-input and empty Cells -> not_suitable + "no cells in site", Terrain/Occupancy/Cost filled with zeros, lists not null
        [Fact]
        public void NullInputAndEmptyCells_ReturnsNotSuitableWithNoCellsInSiteReason()
        {
            var resultNull = BuildSiteAssessment.AssessSite(null);
            Assert.Equal("not_suitable", resultNull.Verdict);
            Assert.Equal(new[] { "no cells in site" }, resultNull.Reasons);
            Assert.NotNull(resultNull.PrepWork);
            Assert.NotNull(resultNull.Notes);
            Assert.NotNull(resultNull.Positions);
            Assert.NotNull(resultNull.Deficit);
            Assert.NotNull(resultNull.MaterialsAvailable);
            Assert.Equal(0, resultNull.Terrain["total"]);
            Assert.Equal(0, resultNull.Occupancy["trees"]);
            Assert.Equal(0, resultNull.Cost["cells_total"]);
            Assert.Equal(0, resultNull.ExistingWalls["perimeter_cells"]);
            Assert.Empty(resultNull.OccupancyDefNames["trees"]);

            var resultEmptyCells = BuildSiteAssessment.AssessSite(new SiteAssessmentInput { Cells = new List<SiteCellSample>() });
            Assert.Equal("not_suitable", resultEmptyCells.Verdict);
            Assert.Equal(new[] { "no cells in site" }, resultEmptyCells.Reasons);
            Assert.Equal(0, resultEmptyCells.Cost["cells_total"]);
        }

        // 17) zero available material (Available null/empty) -> Missing == Needed, verdict unchanged, Notes about the deficit present
        [Fact]
        public void ZeroAvailableMaterials_MissingEqualsNeeded_VerdictUnchanged_NotesRecordShortage()
        {
            var input = new SiteAssessmentInput
            {
                MinX = 0,
                MinZ = 0,
                MaxX = 9,
                MaxZ = 9,
                Cells = MakeFlatCells(0, 0, 9, 9),
                Wall = new DefCostSpec
                {
                    DefName = "Wall",
                    Fixed = new List<CostEntry>
                    {
                        new CostEntry { DefName = "Steel", Count = 5 }
                    }
                },
                Available = null // no available material
            };

            var result = BuildSiteAssessment.AssessSite(input);

            Assert.Equal("ok", result.Verdict); // the verdict does not change due to the deficit
            var pos = Assert.Single(result.Positions);
            Assert.Equal(pos.Needed, pos.Missing);
            Assert.Equal(0, pos.Have);
            Assert.Single(result.Deficit);
            Assert.Contains(result.Notes, n => n.StartsWith("materials short: Steel missing"));
        }

        // 18) shared wall with OutsideIsBuiltOrRoofed=true -> Notes contains a warning about merging rooms into one
        [Fact]
        public void SharedWallWithOutsideBuiltOrRoofed_EmitsMergeRoomWarningInNotes()
        {
            var input = new SiteAssessmentInput
            {
                MinX = 0,
                MinZ = 0,
                MaxX = 9,
                MaxZ = 9,
                Cells = MakeFlatCells(0, 0, 9, 9),
                SharedWalls = new List<SharedWallCell>
                {
                    new SharedWallCell
                    {
                        X = 0,
                        Z = 5,
                        DefName = "Wall",
                        OutsideIsBuiltOrRoofed = true
                    }
                }
            };

            var result = BuildSiteAssessment.AssessSite(input);

            Assert.Contains(result.Notes, n => n.Contains("borders built/roofed area; may merge rooms into one"));
        }

        // 19) inverted rect: Min > Max is normalized correctly
        [Fact]
        public void InvertedRect_NormalizesCoordinatesCorrectly()
        {
            var input = new SiteAssessmentInput
            {
                MinX = 9,
                MinZ = 9,
                MaxX = 0,
                MaxZ = 0,
                Cells = MakeFlatCells(0, 0, 9, 9)
            };

            var result = BuildSiteAssessment.AssessSite(input);

            Assert.Equal(10, result.Cost["rect_w"]);
            Assert.Equal(10, result.Cost["rect_h"]);
            Assert.Equal(100, result.Cost["cells_total"]);
            Assert.Equal(36, result.Cost["perimeter_cells"]);
            Assert.Equal(64, result.Cost["interior_cells"]);
        }

        // 20) unknown purpose -> not_suitable + unknown purpose '{p}'
        [Fact]
        public void UnknownPurpose_EmitsUnknownPurposeReason()
        {
            var input = new SiteAssessmentInput
            {
                MinX = 0,
                MinZ = 0,
                MaxX = 9,
                MaxZ = 9,
                Purpose = "swimming_pool",
                Cells = MakeFlatCells(0, 0, 9, 9)
            };

            var result = BuildSiteAssessment.AssessSite(input);

            Assert.Equal("not_suitable", result.Verdict);
            Assert.Contains("unknown purpose 'swimming_pool'", result.Reasons);
        }

        // 21) growing: overlap with a foreign zone -> growing zone overlap: N cells
        [Fact]
        public void GrowingZoneOverlap_EmitsGrowingZoneOverlapReason()
        {
            var obstacles = new List<SiteObstacle>
            {
                new SiteObstacle { X = 2, Z = 2, Kind = ObstacleKind.ZoneOtherCell },
                new SiteObstacle { X = 3, Z = 3, Kind = ObstacleKind.ZoneOtherCell }
            };

            var input = new SiteAssessmentInput
            {
                MinX = 0,
                MinZ = 0,
                MaxX = 9,
                MaxZ = 9,
                Purpose = "growing",
                Cells = MakeFlatCells(0, 0, 9, 9, fertility: 1.0),
                Obstacles = obstacles
            };

            var result = BuildSiteAssessment.AssessSite(input);

            Assert.Equal("not_suitable", result.Verdict);
            Assert.Contains("growing zone overlap: 2 cells", result.Reasons);
        }

        // 22) stuff: with equal Available the minimal by Ordinal defName wins
        [Fact]
        public void StuffOptionTie_BreaksTieByOrdinal()
        {
            var input = new SiteAssessmentInput
            {
                MinX = 0,
                MinZ = 0,
                MaxX = 9,
                MaxZ = 9,
                Cells = MakeFlatCells(0, 0, 9, 9),
                Wall = new DefCostSpec
                {
                    DefName = "Wall",
                    StuffCount = 5
                },
                WallStuffOptions = new List<StuffOption>
                {
                    new StuffOption { DefName = "WoodLog", Available = 50 },
                    new StuffOption { DefName = "Steel", Available = 50 },
                    new StuffOption { DefName = "Gold", Available = 50 }
                }
            };

            var result = BuildSiteAssessment.AssessSite(input);

            var wallPos = Assert.Single(result.Positions);
            // "Gold" < "Steel" < "WoodLog" by Ordinal
            Assert.Equal("Gold", wallPos.ItemDefName);
            Assert.Equal(50, wallPos.Have);
        }

        // 23) DoorCount > 0 with Wall == null -> doors need walls and Cost["doors"] == 0
        [Fact]
        public void DoorWithoutWall_DoesNotAccountDoorCount_EmitsNote()
        {
            var input = new SiteAssessmentInput
            {
                MinX = 0,
                MinZ = 0,
                MaxX = 9,
                MaxZ = 9,
                Cells = MakeFlatCells(0, 0, 9, 9),
                Wall = null,
                Door = new DefCostSpec { DefName = "Door", Fixed = new List<CostEntry> { new CostEntry { DefName = "WoodLog", Count = 25 } } },
                DoorCount = 2
            };

            var result = BuildSiteAssessment.AssessSite(input);

            Assert.Equal(0, result.Cost["doors"]);
            Assert.Contains("doors need walls", result.Notes);
            Assert.DoesNotContain(result.Positions, p => p.Role == "door");
        }

        // 24) StuffCount > 0, but options null/empty -> placeholder "stuff" and Note
        [Fact]
        public void NoStuffOptionsAvailable_EmitsNoteAndPlaceholder()
        {
            var input = new SiteAssessmentInput
            {
                MinX = 0,
                MinZ = 0,
                MaxX = 9,
                MaxZ = 9,
                Cells = MakeFlatCells(0, 0, 9, 9),
                Wall = new DefCostSpec
                {
                    DefName = "Wall",
                    StuffCount = 5
                },
                WallStuffOptions = null
            };

            var result = BuildSiteAssessment.AssessSite(input);

            var wallPos = Assert.Single(result.Positions);
            Assert.Equal("stuff", wallPos.ItemDefName);
            Assert.Equal(0, wallPos.Have);
            Assert.Equal(wallPos.Needed, wallPos.Missing);
            Assert.Equal("no stuff options available on map", wallPos.Note);
            Assert.Contains("no wall stuff available on map", result.Notes);
        }

        // 25) cells outside the rect are marked in Notes and not counted in Terrain
        [Fact]
        public void CellsOutsideRect_RecordedInNotesAndIgnoredInTerrain()
        {
            var cells = MakeFlatCells(0, 0, 9, 9); // 100 cells
            cells.Add(new SiteCellSample { X = 50, Z = 50, Kind = SiteCellKind.Flat }); // outside the rect
            cells.Add(new SiteCellSample { X = -10, Z = 5, Kind = SiteCellKind.Flat }); // outside the rect

            var input = new SiteAssessmentInput
            {
                MinX = 0,
                MinZ = 0,
                MaxX = 9,
                MaxZ = 9,
                Cells = cells
            };

            var result = BuildSiteAssessment.AssessSite(input);

            Assert.Equal(100, result.Terrain["total"]);
            Assert.Contains("cells outside rect: 2", result.Notes);
            Assert.Contains("cells sampled 102 != rect area 100", result.Notes);
        }

        // 26) a standing perimeter wall with another defName -> kept, mismatch note, deconstruct NOT added
        [Fact]
        public void PerimeterWallDefMismatch_EmitsMismatchNote_DoesNotDeconstruct()
        {
            var input = new SiteAssessmentInput
            {
                MinX = 0,
                MinZ = 0,
                MaxX = 9,
                MaxZ = 9,
                Cells = MakeFlatCells(0, 0, 9, 9),
                Wall = new DefCostSpec { DefName = "Wall" },
                SharedWalls = new List<SharedWallCell>
                {
                    new SharedWallCell { X = 0, Z = 5, DefName = "WoodWall" }
                }
            };

            var result = BuildSiteAssessment.AssessSite(input);

            Assert.Equal(1, result.Cost["shared_wall_cells"]);
            Assert.Contains("existing wall 'WoodWall' at perimeter kept; wall material Wall may not match", result.Notes);
            Assert.DoesNotContain(result.PrepWork, p => p.Contains("deconstruct"));
        }

        // 27) empty or null Purpose is treated as structure by default without errors
        [Fact]
        public void DefaultPurposeWhenNullOrEmpty_DefaultsToStructureWithoutReasons()
        {
            var inputNull = new SiteAssessmentInput
            {
                MinX = 0,
                MinZ = 0,
                MaxX = 9,
                MaxZ = 9,
                Purpose = null,
                Cells = MakeFlatCells(0, 0, 9, 9)
            };

            var resultNull = BuildSiteAssessment.AssessSite(inputNull);
            Assert.Equal("ok", resultNull.Verdict);
            Assert.Empty(resultNull.Reasons);

            var inputEmpty = new SiteAssessmentInput
            {
                MinX = 0,
                MinZ = 0,
                MaxX = 9,
                MaxZ = 9,
                Purpose = "",
                Cells = MakeFlatCells(0, 0, 9, 9)
            };

            var resultEmpty = BuildSiteAssessment.AssessSite(inputEmpty);
            Assert.Equal("ok", resultEmpty.Verdict);
            Assert.Empty(resultEmpty.Reasons);
        }

        // 28) core constants are pinned
        [Fact]
        public void Constants_PinnedByTests()
        {
            Assert.Equal(0.25, BuildSiteAssessment.MaxRockShareForStructure);
            Assert.Equal(0.25, BuildSiteAssessment.MinFertilityForGrowing);
            Assert.Equal(3, BuildSiteAssessment.MinStructureInteriorSide);
        }

        // 29) fogged/unknown cells are counted in terrain["unknown"] and do not break the verdict
        [Fact]
        public void UnknownCells_CountedInTerrainUnknown_DoNotBreakVerdict()
        {
            var cells = MakeFlatCells(0, 0, 9, 9);
            for (int i = 0; i < 5; i++)
            {
                cells[i].Kind = SiteCellKind.Unknown;
                cells[i].FertilityKnown = false;
            }

            var input = new SiteAssessmentInput
            {
                MinX = 0,
                MinZ = 0,
                MaxX = 9,
                MaxZ = 9,
                Cells = cells
            };

            var result = BuildSiteAssessment.AssessSite(input);
            Assert.Equal(5, result.Terrain["unknown"]);
            Assert.Equal(95, result.Terrain["flat"]);
            Assert.Equal(100, result.Terrain["total"]);
            Assert.Equal("ok", result.Verdict);
            Assert.Empty(result.Reasons);
        }

        // 30) floor with ResearchPrerequisites=["Stonecutting"], ResearchReady=false blocks the build
        [Fact]
        public void FloorWithUnfinishedResearch_BlocksSiteAndPutsResearchFirst()
        {
            var input = new SiteAssessmentInput
            {
                MinX = 0,
                MinZ = 0,
                MaxX = 9,
                MaxZ = 9,
                Cells = MakeFlatCells(0, 0, 9, 9),
                Wall = new DefCostSpec { DefName = "Wall", ResearchReady = true },
                Floor = new DefCostSpec
                {
                    DefName = "Concrete",
                    ResearchPrerequisites = new List<string> { "Stonecutting" },
                    ResearchReady = false
                }
            };

            var result = BuildSiteAssessment.AssessSite(input);

            Assert.Equal("not_suitable", result.Verdict);
            Assert.NotEmpty(result.Reasons);
            Assert.Equal("floor 'Concrete' requires Stonecutting (not researched)", result.Reasons[0]);
            Assert.NotEmpty(result.PrepWork);
            Assert.Equal("research Stonecutting (call set_research_target)", result.PrepWork[0]);
            Assert.Contains("Concrete", result.ResearchBlockedDefs);
        }

        // 31) ResearchReady=true or empty prerequisites with ResearchReady=false do not block the build
        [Fact]
        public void FinishedOrEmptyResearch_DoesNotBlockSite()
        {
            var inputFinished = new SiteAssessmentInput
            {
                MinX = 0,
                MinZ = 0,
                MaxX = 9,
                MaxZ = 9,
                Cells = MakeFlatCells(0, 0, 9, 9),
                Floor = new DefCostSpec
                {
                    DefName = "Concrete",
                    ResearchPrerequisites = new List<string> { "Stonecutting" },
                    ResearchReady = true
                }
            };

            var resultFinished = BuildSiteAssessment.AssessSite(inputFinished);
            Assert.Equal("ok", resultFinished.Verdict);
            Assert.Empty(resultFinished.Reasons);
            Assert.Empty(resultFinished.PrepWork);
            Assert.Empty(resultFinished.ResearchBlockedDefs);

            var inputEmptyPrereqs = new SiteAssessmentInput
            {
                MinX = 0,
                MinZ = 0,
                MaxX = 9,
                MaxZ = 9,
                Cells = MakeFlatCells(0, 0, 9, 9),
                Floor = new DefCostSpec
                {
                    DefName = "Concrete",
                    ResearchPrerequisites = new List<string>(),
                    ResearchReady = false
                }
            };

            var resultEmpty = BuildSiteAssessment.AssessSite(inputEmptyPrereqs);
            Assert.Equal("ok", resultEmpty.Verdict);
            Assert.Empty(resultEmpty.Reasons);
            Assert.Empty(resultEmpty.PrepWork);
            Assert.Empty(resultEmpty.ResearchBlockedDefs);
        }

        // 32) several blocked defs: the reason lists all prerequisites comma-separated, prep lines are deduplicated in the order wall -> floor -> door
        [Fact]
        public void MultipleResearchBlockedDefs_ListsAllPrereqsAndDeduplicatesPrepWorkInOrder()
        {
            var input = new SiteAssessmentInput
            {
                MinX = 0,
                MinZ = 0,
                MaxX = 9,
                MaxZ = 9,
                Cells = MakeFlatCells(0, 0, 9, 9),
                Wall = new DefCostSpec
                {
                    DefName = "ReinforcedWall",
                    ResearchPrerequisites = new List<string> { "Smithing", "Stonecutting" },
                    ResearchReady = false
                },
                Floor = new DefCostSpec
                {
                    DefName = "SterileTile",
                    ResearchPrerequisites = new List<string> { "SterileMaterials", "Stonecutting" },
                    ResearchReady = false
                },
                Door = new DefCostSpec
                {
                    DefName = "Autodoor",
                    ResearchPrerequisites = new List<string> { "Autodoors" },
                    ResearchReady = false
                },
                DoorCount = 1
            };

            var result = BuildSiteAssessment.AssessSite(input);

            Assert.Equal("not_suitable", result.Verdict);
            Assert.Equal(3, result.ResearchBlockedDefs.Count);
            Assert.Equal("ReinforcedWall", result.ResearchBlockedDefs[0]);
            Assert.Equal("SterileTile", result.ResearchBlockedDefs[1]);
            Assert.Equal("Autodoor", result.ResearchBlockedDefs[2]);

            Assert.Equal("wall 'ReinforcedWall' requires Smithing, Stonecutting (not researched)", result.Reasons[0]);
            Assert.Equal("floor 'SterileTile' requires SterileMaterials, Stonecutting (not researched)", result.Reasons[1]);
            Assert.Equal("door 'Autodoor' requires Autodoors (not researched)", result.Reasons[2]);

            var expectedPrep = new[]
            {
                "research Smithing (call set_research_target)",
                "research Stonecutting (call set_research_target)",
                "research SterileMaterials (call set_research_target)",
                "research Autodoors (call set_research_target)"
            };

            for (int i = 0; i < expectedPrep.Length; i++)
            {
                Assert.Equal(expectedPrep[i], result.PrepWork[i]);
            }
        }

        // 33) CollectBuildableNow on a fixture of 19 real Core floors returns exactly 16 defNames without Concrete, PavedTile, SterileTile
        [Fact]
        public void CollectBuildableNow_Core19FloorsFixture_Returns16ResearchedFloorsInOrdinalOrder()
        {
            var coreFloors = new List<DefBuildableNowInput>
            {
                new DefBuildableNowInput { DefName = "Bridge", HasCost = true, ResearchPrerequisites = null, ResearchReady = true },
                new DefBuildableNowInput { DefName = "Concrete", HasCost = true, ResearchPrerequisites = new List<string> { "Stonecutting" }, ResearchReady = false },
                new DefBuildableNowInput { DefName = "FlagstoneGranite", HasCost = true, ResearchPrerequisites = null, ResearchReady = true },
                new DefBuildableNowInput { DefName = "FlagstoneLimestone", HasCost = true, ResearchPrerequisites = null, ResearchReady = true },
                new DefBuildableNowInput { DefName = "FlagstoneMarble", HasCost = true, ResearchPrerequisites = null, ResearchReady = true },
                new DefBuildableNowInput { DefName = "FlagstoneSandstone", HasCost = true, ResearchPrerequisites = null, ResearchReady = true },
                new DefBuildableNowInput { DefName = "FlagstoneSlate", HasCost = true, ResearchPrerequisites = null, ResearchReady = true },
                new DefBuildableNowInput { DefName = "GoldTile", HasCost = true, ResearchPrerequisites = null, ResearchReady = true },
                new DefBuildableNowInput { DefName = "MetalTile", HasCost = true, ResearchPrerequisites = null, ResearchReady = true },
                new DefBuildableNowInput { DefName = "PavedTile", HasCost = true, ResearchPrerequisites = new List<string> { "Stonecutting" }, ResearchReady = false },
                new DefBuildableNowInput { DefName = "SilverTile", HasCost = true, ResearchPrerequisites = null, ResearchReady = true },
                new DefBuildableNowInput { DefName = "SterileTile", HasCost = true, ResearchPrerequisites = new List<string> { "SterileMaterials" }, ResearchReady = false },
                new DefBuildableNowInput { DefName = "StrawMatting", HasCost = true, ResearchPrerequisites = null, ResearchReady = true },
                new DefBuildableNowInput { DefName = "TileGranite", HasCost = true, ResearchPrerequisites = null, ResearchReady = true },
                new DefBuildableNowInput { DefName = "TileLimestone", HasCost = true, ResearchPrerequisites = null, ResearchReady = true },
                new DefBuildableNowInput { DefName = "TileMarble", HasCost = true, ResearchPrerequisites = null, ResearchReady = true },
                new DefBuildableNowInput { DefName = "TileSandstone", HasCost = true, ResearchPrerequisites = null, ResearchReady = true },
                new DefBuildableNowInput { DefName = "TileSlate", HasCost = true, ResearchPrerequisites = null, ResearchReady = true },
                new DefBuildableNowInput { DefName = "WoodPlankFloor", HasCost = true, ResearchPrerequisites = null, ResearchReady = true },
            };

            var buildable = BuildSiteAssessment.CollectBuildableNow(coreFloors);

            var expected = new List<string>
            {
                "Bridge",
                "FlagstoneGranite",
                "FlagstoneLimestone",
                "FlagstoneMarble",
                "FlagstoneSandstone",
                "FlagstoneSlate",
                "GoldTile",
                "MetalTile",
                "SilverTile",
                "StrawMatting",
                "TileGranite",
                "TileLimestone",
                "TileMarble",
                "TileSandstone",
                "TileSlate",
                "WoodPlankFloor"
            };

            Assert.Equal(16, buildable.Count);
            Assert.DoesNotContain("Concrete", buildable);
            Assert.DoesNotContain("PavedTile", buildable);
            Assert.DoesNotContain("SterileTile", buildable);
            Assert.Equal(expected, buildable);
        }

        // 34) ResolveWallMaterial: the stuff def WoodLog resolves to the wall Wall with stuff WoodLog
        [Fact]
        public void ResolveWallMaterial_StuffWoodLog_ResolvesToWallWithStuff()
        {
            var coreCategories = new List<string> { "Metallic", "Woody", "Stony" };
            var res = BuildSiteAssessment.ResolveWallMaterial("WoodLog", true, null, coreCategories, "Wall");

            Assert.Null(res.Error);
            Assert.Equal("Wall", res.WallDefName);
            Assert.Equal("WoodLog", res.StuffDefName);
        }

        // 35) ResolveWallMaterial: the building def Wall is built directly without stuff
        [Fact]
        public void ResolveWallMaterial_BuildingWall_ResolvesToBuildingWithoutStuff()
        {
            var coreCategories = new List<string> { "Metallic", "Woody", "Stony" };
            var res = BuildSiteAssessment.ResolveWallMaterial("Wall", false, null, coreCategories, "Wall");

            Assert.Null(res.Error);
            Assert.Equal("Wall", res.WallDefName);
            Assert.Null(res.StuffDefName);
        }

        // 36) ResolveWallMaterial: a Gold-like stuff outside the Core wall categories gives an error
        [Fact]
        public void ResolveWallMaterial_StuffGoldOutsideCategories_ReturnsError()
        {
            var coreCategories = new List<string> { "Metallic", "Woody", "Stony" };
            var res = BuildSiteAssessment.ResolveWallMaterial("Gold", true, null, coreCategories, "Wall");

            Assert.NotNull(res.Error);
            Assert.Equal("Gold is not a valid wall material; wall 'Wall' accepts: Metallic, Woody, Stony", res.Error);
        }

        // 37) ClassifyPlantCell: grass, bushes, flowers -> null (does not block, is overlapped)
        [Fact]
        public void ClassifyPlantCell_Grass_ReturnsNull()
        {
            string res = BuildSiteAssessment.ClassifyPlantCell(hasPlant: true, isTree: false, isStump: false, impassablePassability: false);
            Assert.Null(res);
        }

        // 38) ClassifyPlantCell: a living tree -> "tree" (blocks, requires chop_wood)
        [Fact]
        public void ClassifyPlantCell_Tree_ReturnsTree()
        {
            string res = BuildSiteAssessment.ClassifyPlantCell(hasPlant: true, isTree: true, isStump: false, impassablePassability: false);
            Assert.Equal("tree", res);
        }

        // 39) ClassifyPlantCell: a tree stump -> null (does not block)
        [Fact]
        public void ClassifyPlantCell_Stump_ReturnsNull()
        {
            string res = BuildSiteAssessment.ClassifyPlantCell(hasPlant: true, isTree: true, isStump: true, impassablePassability: false);
            Assert.Null(res);
        }

        // 40) ClassifyPlantCell: an impassable plant -> "impassable_plant" (blocks)
        [Fact]
        public void ClassifyPlantCell_ImpassablePlant_ReturnsImpassablePlant()
        {
            string res = BuildSiteAssessment.ClassifyPlantCell(hasPlant: true, isTree: false, isStump: false, impassablePassability: true);
            Assert.Equal("impassable_plant", res);
        }

        // 41) ClassifyPlantCell: no plant -> null
        [Fact]
        public void ClassifyPlantCell_NoPlant_ReturnsNull()
        {
            string res = BuildSiteAssessment.ClassifyPlantCell(hasPlant: false, isTree: false, isStump: false, impassablePassability: false);
            Assert.Null(res);
        }

        // 42) ClassifyPlantCell: a living tree has priority over impassable
        [Fact]
        public void ClassifyPlantCell_TreeHasPriorityOverImpassable()
        {
            string res = BuildSiteAssessment.ClassifyPlantCell(hasPlant: true, isTree: true, isStump: false, impassablePassability: true);
            Assert.Equal("tree", res);
        }

        // 43) PickAffordableFloor: the first materials-suitable candidate
        [Fact]
        public void PickAffordableFloor_ReturnsFirstAffordable()
        {
            var candidates = new List<string> { "GoldTile", "SilverTile", "Concrete", "WoodFloor" };
            string picked = BuildSiteAssessment.PickAffordableFloor(candidates, name => name == "Concrete" || name == "WoodFloor");
            Assert.Equal("Concrete", picked);
        }

        // 44) PickAffordableFloor: no candidate passes the materials check -> null
        [Fact]
        public void PickAffordableFloor_NoneAffordable_ReturnsNull()
        {
            var candidates = new List<string> { "GoldTile", "SilverTile" };
            string picked = BuildSiteAssessment.PickAffordableFloor(candidates, _ => false);
            Assert.Null(picked);
        }

        // 45) PickAffordableFloor: empty or null list -> null
        [Fact]
        public void PickAffordableFloor_EmptyList_ReturnsNull()
        {
            var empty = new List<string>();
            string picked = BuildSiteAssessment.PickAffordableFloor(empty, _ => true);
            Assert.Null(picked);

            string pickedNull = BuildSiteAssessment.PickAffordableFloor((IReadOnlyList<string>)null, _ => true);
            Assert.Null(pickedNull);
        }

        // 46) rect 7x7 with 1 door: the door cell is not a wall cell (the same rule as in ShellPlanValidator),
        // therefore wall_cells_to_build subtracts actualDoors from perimeter_cells.
        [Fact]
        public void Rect7x7_OneDoor_WallCellsToBuildSubtractsDoor()
        {
            var input = new SiteAssessmentInput
            {
                MinX = 0,
                MinZ = 0,
                MaxX = 6,
                MaxZ = 6,
                Cells = MakeFlatCells(0, 0, 6, 6),
                Wall = new DefCostSpec
                {
                    DefName = "Wall",
                    StuffCount = 5,
                    StuffCategories = new List<string> { "Woody", "Stony" }
                },
                WallStuffOptions = new List<StuffOption>
                {
                    new StuffOption { DefName = "WoodLog", Available = 0 }
                },
                Door = new DefCostSpec
                {
                    DefName = "Door",
                    StuffCount = 25,
                    StuffCategories = new List<string> { "Woody" }
                },
                DoorStuffOptions = new List<StuffOption>
                {
                    new StuffOption { DefName = "WoodLog", Available = 0 }
                },
                DoorCount = 1
            };

            var result = BuildSiteAssessment.AssessSite(input);

            Assert.Equal(24, result.Cost["perimeter_cells"]);
            Assert.Equal(1, result.Cost["doors"]);
            Assert.Equal(23, result.Cost["wall_cells_to_build"]);

            var wallPos = Assert.Single(result.Positions, p => p.Role == "wall");
            Assert.Equal(23, wallPos.Cells);
            Assert.Equal(5, wallPos.PerCell);
            Assert.Equal(115, wallPos.Needed);
            Assert.Equal("WoodLog", wallPos.ItemDefName);

            var doorPos = Assert.Single(result.Positions, p => p.Role == "door");
            Assert.Equal(1, doorPos.Cells);
            Assert.Equal(25, doorPos.PerCell);
            Assert.Equal(25, doorPos.Needed);

            Assert.Equal(140, result.Positions.Where(p => p.ItemDefName == "WoodLog").Sum(p => p.Needed));
        }

        // 47) stuff with InStorage=0/OnGround=200 at rect 7x7+1 door (needed 115) -> the wall position has Have==200, Missing==0,
        // Note contains "outside storage" and "haul_items", PrepWork has "haul 200 items (call haul_items)" exactly once,
        // MaterialsInStorage["WoodLog"]==0, MaterialsOnGround["WoodLog"]==200, MaterialsAvailable["WoodLog"]==200 and HoldsInvariant()
        [Fact]
        public void Rect7x7_StuffOnGroundOnly_DecidesAvailableAndAddsHaulPrep()
        {
            var input = new SiteAssessmentInput
            {
                MinX = 0,
                MinZ = 0,
                MaxX = 6,
                MaxZ = 6,
                Cells = MakeFlatCells(0, 0, 6, 6),
                Wall = new DefCostSpec
                {
                    DefName = "Wall",
                    StuffCount = 5,
                    StuffCategories = new List<string> { "Woody", "Stony" }
                },
                WallStuffOptions = new List<StuffOption>
                {
                    new StuffOption { DefName = "WoodLog", InStorage = 0, OnGround = 200 }
                },
                Door = new DefCostSpec
                {
                    DefName = "Door",
                    StuffCount = 25,
                    StuffCategories = new List<string> { "Woody" }
                },
                DoorStuffOptions = new List<StuffOption>
                {
                    new StuffOption { DefName = "WoodLog", InStorage = 0, OnGround = 200 }
                },
                DoorCount = 1
            };

            var result = BuildSiteAssessment.AssessSite(input);

            var wallPos = Assert.Single(result.Positions, p => p.Role == "wall");
            Assert.Equal(115, wallPos.Needed);
            Assert.Equal(200, wallPos.Have);
            Assert.Equal(0, wallPos.Missing);
            Assert.NotNull(wallPos.Note);
            Assert.Contains("outside storage", wallPos.Note);
            Assert.Contains("haul_items", wallPos.Note);

            Assert.Single(result.PrepWork, p => p == "haul 200 items (call haul_items)");

            Assert.Equal(0, result.MaterialsInStorage["WoodLog"]);
            Assert.Equal(200, result.MaterialsOnGround["WoodLog"]);
            Assert.Equal(200, result.MaterialsAvailable["WoodLog"]);

            var tally = new MaterialTally
            {
                Available = result.MaterialsAvailable,
                InStorage = result.MaterialsInStorage,
                OnGround = result.MaterialsOnGround
            };
            Assert.True(MaterialAvailabilityOps.HoldsInvariant(tally));
        }

        // 48) stuff only in storage (InStorage=200, OnGround=0) -> Note WITHOUT "outside storage", no haul line about stuff in PrepWork
        [Fact]
        public void Rect7x7_StuffInStorageOnly_NoteWithoutOutsideStorageAndNoHaulPrep()
        {
            var input = new SiteAssessmentInput
            {
                MinX = 0,
                MinZ = 0,
                MaxX = 6,
                MaxZ = 6,
                Cells = MakeFlatCells(0, 0, 6, 6),
                Wall = new DefCostSpec
                {
                    DefName = "Wall",
                    StuffCount = 5,
                    StuffCategories = new List<string> { "Woody", "Stony" }
                },
                WallStuffOptions = new List<StuffOption>
                {
                    new StuffOption { DefName = "WoodLog", InStorage = 200, OnGround = 0 }
                },
                Door = new DefCostSpec
                {
                    DefName = "Door",
                    StuffCount = 25,
                    StuffCategories = new List<string> { "Woody" }
                },
                DoorStuffOptions = new List<StuffOption>
                {
                    new StuffOption { DefName = "WoodLog", InStorage = 200, OnGround = 0 }
                },
                DoorCount = 1
            };

            var result = BuildSiteAssessment.AssessSite(input);

            var wallPos = Assert.Single(result.Positions, p => p.Role == "wall");
            Assert.Equal(115, wallPos.Needed);
            Assert.Equal(200, wallPos.Have);
            Assert.Equal(0, wallPos.Missing);
            Assert.NotNull(wallPos.Note);
            Assert.DoesNotContain("outside storage", wallPos.Note);

            Assert.DoesNotContain(result.PrepWork, p => p.StartsWith("haul ", StringComparison.Ordinal));

            Assert.Equal(200, result.MaterialsInStorage["WoodLog"]);
            Assert.Equal(0, result.MaterialsOnGround["WoodLog"]);
            Assert.Equal(200, result.MaterialsAvailable["WoodLog"]);

            var tally = new MaterialTally
            {
                Available = result.MaterialsAvailable,
                InStorage = result.MaterialsInStorage,
                OnGround = result.MaterialsOnGround
            };
            Assert.True(MaterialAvailabilityOps.HoldsInvariant(tally));
        }

        // 49) D11: zeros are not written to the dictionaries (zero defs are absent in all three dictionaries, a non-zero one is present in all three),
        // and the invariant in_storage + on_ground == available holds for every written key.
        [Fact]
        public void ZeroAvailableDefs_OmittedFromAllThreeDictionaries_NonZeroPresentInAllThree_HoldsInvariant()
        {
            var input = new SiteAssessmentInput
            {
                MinX = 0,
                MinZ = 0,
                MaxX = 6,
                MaxZ = 6,
                Cells = MakeFlatCells(0, 0, 6, 6),
                Wall = new DefCostSpec
                {
                    DefName = "Wall",
                    StuffCount = 5,
                    StuffCategories = new List<string> { "Woody" }
                },
                WallStuffOptions = new List<StuffOption>
                {
                    new StuffOption { DefName = "WoodLog", InStorage = 0, OnGround = 0, Available = 0 }
                },
                Floor = new DefCostSpec
                {
                    DefName = "Concrete",
                    Fixed = new List<CostEntry>
                    {
                        new CostEntry { DefName = "Steel", Count = 1 }
                    }
                },
                Available = new Dictionary<string, int>
                {
                    { "WoodLog", 0 },
                    { "Steel", 75 }
                }
            };

            var result = BuildSiteAssessment.AssessSite(input);

            // WoodLog is selected as wall stuff and is present in positions with Have = 0
            Assert.Contains(result.Positions, p => p.ItemDefName == "WoodLog" && p.Have == 0);

            // WoodLog has 0 available -> must NOT be present in any of the three dictionaries
            Assert.False(result.MaterialsAvailable.ContainsKey("WoodLog"));
            Assert.False(result.MaterialsInStorage.ContainsKey("WoodLog"));
            Assert.False(result.MaterialsOnGround.ContainsKey("WoodLog"));

            // Steel is costList for floor and has 75 available -> MUST be present in all three dictionaries
            Assert.Contains(result.Positions, p => p.ItemDefName == "Steel" && p.Have == 75);
            Assert.True(result.MaterialsAvailable.ContainsKey("Steel"));
            Assert.True(result.MaterialsInStorage.ContainsKey("Steel"));
            Assert.True(result.MaterialsOnGround.ContainsKey("Steel"));

            Assert.Equal(75, result.MaterialsAvailable["Steel"]);
            Assert.Equal(75, result.MaterialsInStorage["Steel"]);
            Assert.Equal(0, result.MaterialsOnGround["Steel"]);

            // Invariant: in_storage + on_ground == available for every recorded key
            foreach (var key in result.MaterialsAvailable.Keys)
            {
                Assert.True(result.MaterialsInStorage.ContainsKey(key));
                Assert.True(result.MaterialsOnGround.ContainsKey(key));
                Assert.Equal(result.MaterialsAvailable[key], result.MaterialsInStorage[key] + result.MaterialsOnGround[key]);
            }
        }

        [Fact]
        public void ObstacleKindToString_MapsZoneOverlapAndUnknownCorrectly()
        {
            Assert.Equal("zone_overlap", AssessBuildSiteOps.ObstacleKindToString(ObstacleKind.ZoneOverlap));
            Assert.Equal("unknown", AssessBuildSiteOps.ObstacleKindToString((ObstacleKind)999));
            Assert.Equal("zone_other_cell", AssessBuildSiteOps.ObstacleKindToString(ObstacleKind.ZoneOtherCell));
            Assert.Equal("tree", AssessBuildSiteOps.ObstacleKindToString(ObstacleKind.Tree));
        }
    }
}
