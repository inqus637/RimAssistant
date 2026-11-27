using System;
using System.Collections.Generic;
using System.Linq;
using RimAssistant.Construction;
using RimAssistant.Tools;
using Xunit;

namespace RimAssistant.Tests
{
    public class ConstructionProjectOpsTests
    {
        [Fact]
        public void GeneratePlan_Rect7x5_ProducesExpectedLayout()
        {
            var items = new List<ProjectItem>
            {
                new ProjectItem("Wall", ConstructionRole.Wall, 20),
                new ProjectItem("Door", ConstructionRole.Door, 1),
                new ProjectItem("Bed", ConstructionRole.Furniture, 2),
                new ProjectItem("WoodTile", ConstructionRole.Floor, 1)
            };

            var plan = ConstructionProjectOps.GeneratePlan(0, 0, 6, 4, items);

            Assert.True(plan.Success, "Plan generation should succeed: " + string.Join("; ", plan.Errors));
            Assert.Empty(plan.Errors);

            var walls = plan.Cells.Where(c => c.Role == ConstructionRole.Wall).ToList();
            var doors = plan.Cells.Where(c => c.Role == ConstructionRole.Door).ToList();
            var furniture = plan.Cells.Where(c => c.Role == ConstructionRole.Furniture).ToList();
            var floors = plan.Cells.Where(c => c.Role == ConstructionRole.Floor).ToList();

            // Perimeter: 2*(7 + 5 - 2) = 20 cells
            Assert.Equal(20, walls.Count + doors.Count);
            Assert.Single(doors);
            Assert.Equal(19, walls.Count);

            // Door is not in any corner: (0,0), (6,0), (0,4), (6,4)
            var corners = new HashSet<(int, int)> { (0, 0), (6, 0), (0, 4), (6, 4) };
            Assert.False(corners.Contains((doors[0].X, doors[0].Z)), "Door must not be in a corner");

            // Furniture strictly inside perimeter: 0 < x < 6, 0 < z < 4
            Assert.Equal(2, furniture.Count);
            foreach (var f in furniture)
            {
                Assert.True(f.X > 0 && f.X < 6, $"Furniture X ({f.X}) must be strictly inside (0..6)");
                Assert.True(f.Z > 0 && f.Z < 4, $"Furniture Z ({f.Z}) must be strictly inside (0..4)");
            }

            // Floors = interior (5*3 = 15) minus furniture (2) = 13
            int interiorCount = (7 - 2) * (5 - 2);
            Assert.Equal(interiorCount - furniture.Count, floors.Count);

            // furniture ∩ (wall | door) is empty
            var perimeterCoords = walls.Concat(doors).Select(c => (c.X, c.Z)).ToHashSet();
            var furnitureCoords = furniture.Select(c => (c.X, c.Z)).ToHashSet();
            var floorCoords = floors.Select(c => (c.X, c.Z)).ToHashSet();

            Assert.Empty(furnitureCoords.Intersect(perimeterCoords));
            Assert.Empty(floorCoords.Intersect(perimeterCoords));
            Assert.Empty(furnitureCoords.Intersect(floorCoords));
        }

        [Fact]
        public void GeneratePlan_FurnitureIntersectingWall_ReportsError()
        {
            var items = new List<ProjectItem>
            {
                new ProjectItem("Wall", ConstructionRole.Wall, 20),
                new ProjectItem("Door", ConstructionRole.Door, 1),
                new ProjectItem("Bed", ConstructionRole.Furniture, 1, x: 0, z: 0) // (0,0) is perimeter corner
            };

            var plan = ConstructionProjectOps.GeneratePlan(0, 0, 6, 4, items);

            Assert.False(plan.Success);
            Assert.NotEmpty(plan.Errors);
            Assert.Contains(plan.Errors, e => e.Contains("overlaps") || e.Contains("furniture"));
        }

        [Fact]
        public void Blockers_OnMockInventory_DetectsWoodDeficit()
        {
            var items = new List<ProjectItem>
            {
                new ProjectItem("Wall", ConstructionRole.Wall, 20)
            };

            // 20 walls * 5 woody stuff = 100 needed
            var reqs = ConstructionProjectOps.SumRequirements(items, defName =>
            {
                if (defName == "Wall")
                {
                    return (new List<(string, int)>(), 5, new List<string> { "Woody" });
                }
                return (new List<(string, int)>(), 0, new List<string>());
            });

            Assert.Single(reqs);
            Assert.Equal(100, reqs[0].Needed);

            // Mock inventory: only 20 wood on map
            var statuses = ConstructionProjectOps.EvaluateAvailability(reqs, (key, isCat) =>
            {
                if (isCat && key == "Woody") return 20;
                return 0;
            });

            Assert.Single(statuses);
            Assert.Equal(80, statuses[0].Deficit);

            var blockers = ConstructionProjectOps.CollectBlockers(statuses, new[] { "Wall" }, defName =>
            {
                return (new List<string>(), true);
            });

            Assert.NotEmpty(blockers);
            Assert.Contains(blockers, b => b.Contains("deficit") && b.Contains("80"));
        }

        [Fact]
        public void Surrogate_BedAndBedroll_IsTrue_AndEndTable_IsFalse()
        {
            Assert.True(ConstructionProjectOps.IsSurrogateFor("Bedroll", "Bed"));
            Assert.True(ConstructionProjectOps.IsSurrogateFor("Bed", "Bedroll"));
            Assert.False(ConstructionProjectOps.IsSurrogateFor("EndTable", "Bed"));
            Assert.False(ConstructionProjectOps.IsSurrogateFor("Bed", "EndTable"));
            Assert.False(ConstructionProjectOps.IsSurrogateFor(null, "Bed"));
            Assert.False(ConstructionProjectOps.IsSurrogateFor("Bed", ""));
        }

        [Fact]
        public void IsEnclosed_ClosedRoom_IsTrue()
        {
            // Closed 5x5 room from (2,2) to (6,6) on a 20x20 map
            bool IsBlockingClosed(int x, int z) =>
                (x == 2 || x == 6) && (z >= 2 && z <= 6) ||
                (z == 2 || z == 6) && (x >= 2 && x <= 6);

            bool enclosed = ConstructionProjectOps.IsEnclosed(4, 4, IsBlockingClosed, 20, 20);
            Assert.True(enclosed);
        }

        [Fact]
        public void IsEnclosed_RoomWithHole_IsFalse()
        {
            // Hole at (4,2)
            bool IsBlockingWithHole(int x, int z) =>
                ((x == 2 || x == 6) && (z >= 2 && z <= 6) ||
                 (z == 2 || z == 6) && (x >= 2 && x <= 6)) &&
                !(x == 4 && z == 2);

            bool enclosed = ConstructionProjectOps.IsEnclosed(4, 4, IsBlockingWithHole, 20, 20);
            Assert.False(enclosed);
        }

        [Fact]
        public void IsEnclosed_DoorBlocksHole_IsTrue()
        {
            // Hole closed with a built door (isBlocking is true for doors)
            bool IsBlockingWithDoor(int x, int z) =>
                (x == 2 || x == 6) && (z >= 2 && z <= 6) ||
                (z == 2 || z == 6) && (x >= 2 && x <= 6);

            bool enclosed = ConstructionProjectOps.IsEnclosed(4, 4, IsBlockingWithDoor, 20, 20);
            Assert.True(enclosed);
        }

        [Fact]
        public void IsEnclosed_OpenMapBoundary_IsFalse()
        {
            // Starting in open area outside the room
            bool IsBlockingClosed(int x, int z) =>
                (x == 2 || x == 6) && (z >= 2 && z <= 6) ||
                (z == 2 || z == 6) && (x >= 2 && x <= 6);

            bool enclosed = ConstructionProjectOps.IsEnclosed(10, 10, IsBlockingClosed, 20, 20);
            Assert.False(enclosed);
        }

        [Fact]
        public void EvaluatePlacementGate_OutsideProject_ReturnsAllow()
        {
            // Null project -> allow
            var resNull = ConstructionProjectOps.EvaluatePlacementGate(
                project: null,
                targetX: 10,
                targetZ: 10,
                candidateDefName: "Bed",
                builtCell: (x, z) => true);
            Assert.True(resNull.Allowed);

            // Target outside project rect/cells -> allow
            var project = new ConstructionProject
            {
                Rect = new ProjectRect(5, 5, 9, 9)
            };
            var resOutside = ConstructionProjectOps.EvaluatePlacementGate(
                project: project,
                targetX: 20,
                targetZ: 20,
                candidateDefName: "Bed",
                builtCell: (x, z) => false);
            Assert.True(resOutside.Allowed);
        }

        [Fact]
        public void EvaluatePlacementGate_BedrollInBedProject_ReturnsDenyWithRequiredResearch()
        {
            var project = new ConstructionProject
            {
                Rect = new ProjectRect(5, 5, 9, 9),
                Items = new List<ProjectItem>
                {
                    new ProjectItem("Bed", ConstructionRole.Furniture, 1)
                }
            };

            var result = ConstructionProjectOps.EvaluatePlacementGate(
                project: project,
                targetX: 7,
                targetZ: 7,
                candidateDefName: "Bedroll",
                builtCell: (x, z) => true);

            Assert.False(result.Allowed);
            Assert.Equal("ComplexFurniture", result.RequiredResearch);
            Assert.Contains("bedroll is forbidden in the project, run the ComplexFurniture research", result.Reason);
        }

        [Fact]
        public void EvaluatePlacementGate_PerimeterWithHole_ReturnsDenyWithHoles()
        {
            var plan = ConstructionProjectOps.GeneratePlan(5, 5, 9, 9, new[]
            {
                new ProjectItem("Wall", ConstructionRole.Wall, 1),
                new ProjectItem("Door", ConstructionRole.Door, 1),
                new ProjectItem("Bed", ConstructionRole.Furniture, 1, 7, 7)
            });

            var project = new ConstructionProject
            {
                Rect = new ProjectRect(5, 5, 9, 9),
                Cells = plan.Cells,
                Items = new List<ProjectItem>
                {
                    new ProjectItem("Bed", ConstructionRole.Furniture, 1, 7, 7)
                }
            };

            // Hole at (7, 5) — South door/wall is missing
            bool BuiltCellWithHole(int x, int z) => !(x == 7 && z == 5);

            var result = ConstructionProjectOps.EvaluatePlacementGate(
                project: project,
                targetX: 7,
                targetZ: 7,
                candidateDefName: "Bed",
                builtCell: BuiltCellWithHole,
                requiredDefName: (x, z) => x == 7 && z == 7 ? "Bed" : null,
                mapWidth: 20,
                mapHeight: 20);

            Assert.False(result.Allowed);
            Assert.Contains("perimeter not closed", result.Reason);
            Assert.Contains(result.Holes, h => h.x == 7 && h.z == 5);
        }

        [Fact]
        public void EvaluatePlacementGate_PerimeterClosed_ReturnsAllow()
        {
            var plan = ConstructionProjectOps.GeneratePlan(5, 5, 9, 9, new[]
            {
                new ProjectItem("Wall", ConstructionRole.Wall, 1),
                new ProjectItem("Door", ConstructionRole.Door, 1),
                new ProjectItem("Bed", ConstructionRole.Furniture, 1, 7, 7)
            });

            var project = new ConstructionProject
            {
                Rect = new ProjectRect(5, 5, 9, 9),
                Cells = plan.Cells,
                Items = new List<ProjectItem>
                {
                    new ProjectItem("Bed", ConstructionRole.Furniture, 1, 7, 7)
                }
            };

            // All perimeter cells built
            bool AllBuilt(int x, int z) =>
                (x == 5 || x == 9) && (z >= 5 && z <= 9) ||
                (z == 5 || z == 9) && (x >= 5 && x <= 9);

            var result = ConstructionProjectOps.EvaluatePlacementGate(
                project: project,
                targetX: 7,
                targetZ: 7,
                candidateDefName: "Bed",
                builtCell: AllBuilt,
                requiredDefName: (x, z) => x == 7 && z == 7 ? "Bed" : null,
                mapWidth: 20,
                mapHeight: 20);

            Assert.True(result.Allowed);
            Assert.Empty(result.Holes);
        }

        [Fact]
        public void EvaluatePlacementGate_DraftStageProject_AppliesGates()
        {
            var plan = ConstructionProjectOps.GeneratePlan(5, 5, 9, 9, new[]
            {
                new ProjectItem("Wall", ConstructionRole.Wall, 1),
                new ProjectItem("Door", ConstructionRole.Door, 1),
                new ProjectItem("Bed", ConstructionRole.Furniture, 1, 7, 7)
            });

            var project = new ConstructionProject
            {
                Stage = ConstructionStage.Draft,
                Rect = new ProjectRect(5, 5, 9, 9),
                Cells = plan.Cells,
                Items = new List<ProjectItem>
                {
                    new ProjectItem("Bed", ConstructionRole.Furniture, 1, 7, 7)
                }
            };

            // Bedroll on any cell inside rect of project with Item Bed is rejected
            var bedrollResult = ConstructionProjectOps.EvaluatePlacementGate(
                project: project,
                targetX: 7,
                targetZ: 7,
                candidateDefName: "Bedroll",
                builtCell: (x, z) => true);

            Assert.False(bedrollResult.Allowed);
            Assert.Equal("ComplexFurniture", bedrollResult.RequiredResearch);
            Assert.Contains("bedroll is forbidden in the project", bedrollResult.Reason);

            // Bed (furniture cell) with unbuilt perimeter (builtCell returns false) is rejected with holes
            var bedResult = ConstructionProjectOps.EvaluatePlacementGate(
                project: project,
                targetX: 7,
                targetZ: 7,
                candidateDefName: "Bed",
                builtCell: (x, z) => false,
                mapWidth: 20,
                mapHeight: 20);

            Assert.False(bedResult.Allowed);
            Assert.Contains("perimeter not closed", bedResult.Reason);
            Assert.NotEmpty(bedResult.Holes);
        }

        [Fact]
        public void CheckVerification_AllBuiltAndEnclosedAndAlertClean_ReturnsEmpty()
        {
            var furnitureCells = new List<ProjectCell>
            {
                new ProjectCell(7, 7, "Bed", ConstructionRole.Furniture)
            };

            var failures = ConstructionProjectOps.CheckVerification(
                furnitureCells,
                isBuilt: c => true,
                isEnclosed: c => true,
                activeBedAlert: false);

            Assert.Empty(failures);
        }

        [Fact]
        public void CheckVerification_FurnitureNotBuilt_ReturnsFail()
        {
            var furnitureCells = new List<ProjectCell>
            {
                new ProjectCell(7, 7, "Bed", ConstructionRole.Furniture)
            };

            var failures = ConstructionProjectOps.CheckVerification(
                furnitureCells,
                isBuilt: c => false,
                isEnclosed: c => true,
                activeBedAlert: false);

            Assert.NotEmpty(failures);
            Assert.Contains(failures, f => f.Contains("is not built"));
        }

        [Fact]
        public void CheckVerification_EnclosureFalse_ReturnsFail()
        {
            var furnitureCells = new List<ProjectCell>
            {
                new ProjectCell(7, 7, "Bed", ConstructionRole.Furniture)
            };

            var failures = ConstructionProjectOps.CheckVerification(
                furnitureCells,
                isBuilt: c => true,
                isEnclosed: c => false,
                activeBedAlert: false);

            Assert.NotEmpty(failures);
            Assert.Contains(failures, f => f.Contains("is not enclosed"));
        }

        [Fact]
        public void CheckVerification_BedProject_WithActiveNeedColonistBeds_ReturnsFail()
        {
            var furnitureCells = new List<ProjectCell>
            {
                new ProjectCell(7, 7, "Bed", ConstructionRole.Furniture)
            };

            var failures = ConstructionProjectOps.CheckVerification(
                furnitureCells,
                isBuilt: c => true,
                isEnclosed: c => true,
                activeBedAlert: true,
                bedAlertLabel: "NeedColonistBeds");

            Assert.NotEmpty(failures);
            Assert.Contains(failures, f => f.Contains("NeedColonistBeds"));
        }

        [Fact]
        public void CheckVerification_NonBedProject_WithActiveNeedColonistBeds_PassesClean()
        {
            var furnitureCells = new List<ProjectCell>
            {
                new ProjectCell(7, 7, "Table2x2c", ConstructionRole.Furniture)
            };

            var failures = ConstructionProjectOps.CheckVerification(
                furnitureCells,
                isBuilt: c => true,
                isEnclosed: c => true,
                activeBedAlert: true);

            Assert.Empty(failures);
        }

        [Fact]
        public void CheckVerification_WithPerimeterHoles_ReportsHoles()
        {
            var furnitureCells = new List<ProjectCell>
            {
                new ProjectCell(7, 7, "Bed", ConstructionRole.Furniture)
            };

            var holes = new List<(int x, int z)> { (5, 5) };

            var failures = ConstructionProjectOps.CheckVerification(
                furnitureCells,
                isBuilt: c => true,
                isEnclosed: c => true,
                activeBedAlert: false,
                bedAlertLabel: "NeedColonistBeds",
                perimeterHoles: holes);

            Assert.NotEmpty(failures);
            Assert.Contains(failures, f => f.Contains("hole"));
        }

        [Fact]
        public void ResolveProjectMapTile_Bound_ReturnsTrueAndResolvedTile()
        {
            var loadedTiles = new[] { 10, 20, 30 };
            bool ok = ConstructionProjectOps.ResolveProjectMapTile(
                projectMapTile: 20,
                loadedTiles: loadedTiles,
                fallbackTile: 10,
                out int resolvedTile,
                out string status);

            Assert.True(ok);
            Assert.Equal(20, resolvedTile);
            Assert.Equal(ConstructionProjectOps.MapStatusBound, status);
        }

        [Fact]
        public void ResolveProjectMapTile_UnboundLegacy_WithFallback_ReturnsTrueAndFallbackTile()
        {
            var loadedTiles = new[] { 10, 20 };
            bool ok = ConstructionProjectOps.ResolveProjectMapTile(
                projectMapTile: -1,
                loadedTiles: loadedTiles,
                fallbackTile: 20,
                out int resolvedTile,
                out string status);

            Assert.True(ok);
            Assert.Equal(20, resolvedTile);
            Assert.Equal(ConstructionProjectOps.MapStatusUnboundLegacy, status);
        }

        [Fact]
        public void ResolveProjectMapTile_UnboundLegacy_NoFallback_ReturnsFalseAndMinusOne()
        {
            var loadedTiles = new List<int>();
            bool ok = ConstructionProjectOps.ResolveProjectMapTile(
                projectMapTile: -1,
                loadedTiles: loadedTiles,
                fallbackTile: -1,
                out int resolvedTile,
                out string status);

            Assert.False(ok);
            Assert.Equal(-1, resolvedTile);
            Assert.Equal(ConstructionProjectOps.MapStatusUnboundLegacy, status);
        }

        [Fact]
        public void ResolveProjectMapTile_Missing_DoesNotMaskMismatchWithFallback_ReturnsFalseAndMinusOne()
        {
            // Project is bound to tile 99, but loaded maps are only [10, 20], with active fallback map 10.
            // MUST reject with missing and not silently resolve to fallback 10!
            var loadedTiles = new[] { 10, 20 };
            bool ok = ConstructionProjectOps.ResolveProjectMapTile(
                projectMapTile: 99,
                loadedTiles: loadedTiles,
                fallbackTile: 10,
                out int resolvedTile,
                out string status);

            Assert.False(ok);
            Assert.Equal(-1, resolvedTile);
            Assert.Equal(ConstructionProjectOps.MapStatusMissing, status);
        }

        [Fact]
        public void ProjectMapMatches_CorrectlyComparesTilesAndHandlesNegatives()
        {
            Assert.True(ConstructionProjectOps.ProjectMapMatches(10, 10));
            // Mismatch with another map is not masked:
            Assert.False(ConstructionProjectOps.ProjectMapMatches(10, 20));
            Assert.False(ConstructionProjectOps.ProjectMapMatches(-1, 10));
            Assert.False(ConstructionProjectOps.ProjectMapMatches(10, -1));
            Assert.False(ConstructionProjectOps.ProjectMapMatches(-1, -1));

            var projBound = new RimAssistant.Construction.ConstructionProject { MapTile = 10 };
            Assert.True(ConstructionProjectOps.ProjectMapMatches(projBound, 10));
            Assert.False(ConstructionProjectOps.ProjectMapMatches(projBound, 20));

            var projUnbound = new RimAssistant.Construction.ConstructionProject { MapTile = -1 };
            Assert.False(ConstructionProjectOps.ProjectMapMatches(projUnbound, 10));

            Assert.False(ConstructionProjectOps.ProjectMapMatches((RimAssistant.Construction.ConstructionProject)null, 10));
        }

        [Theory]
        [InlineData(ConstructionStage.Placed, false, false, 2, ConstructionStage.Placed, false, false)]
        [InlineData(ConstructionStage.Placed, true, false, 2, ConstructionStage.Building, false, true)]
        [InlineData(ConstructionStage.Placed, false, true, 1, ConstructionStage.Building, false, false)]
        [InlineData(ConstructionStage.Placed, false, true, 0, ConstructionStage.Built, true, false)]
        [InlineData(ConstructionStage.Placed, true, true, 0, ConstructionStage.Built, true, true)]
        [InlineData(ConstructionStage.Building, true, false, 1, ConstructionStage.Building, false, true)]
        [InlineData(ConstructionStage.Building, false, true, 0, ConstructionStage.Built, true, false)]
        [InlineData(ConstructionStage.Draft, true, true, 0, ConstructionStage.Draft, true, true)]
        [InlineData(ConstructionStage.MaterialsOk, true, true, 0, ConstructionStage.MaterialsOk, true, true)]
        [InlineData(ConstructionStage.Built, false, true, 0, ConstructionStage.Built, true, false)]
        [InlineData(ConstructionStage.Verified, false, true, 0, ConstructionStage.Verified, true, false)]
        public void EvaluateProgress_And_DeriveStage_ValidateExpectedProgression(
            ConstructionStage currentStage,
            bool anyInProgress,
            bool allPerimeterBuilt,
            int holeCount,
            ConstructionStage expectedDerived,
            bool expectedPerimeterBuilt,
            bool expectedInProgress)
        {
            var derived = ConstructionProjectOps.DeriveStage(currentStage, anyInProgress, allPerimeterBuilt, holeCount);
            Assert.Equal(expectedDerived, derived);

            var info = ConstructionProjectOps.EvaluateProgress(currentStage, anyInProgress, allPerimeterBuilt, holeCount);
            Assert.Equal(expectedDerived, info.DerivedStage);
            Assert.Equal(expectedPerimeterBuilt, info.PerimeterBuilt);
            Assert.Equal(expectedInProgress, info.InProgress);
        }

        [Theory]
        [InlineData(ConstructionStage.Draft, "null", ConstructionProjectOps.PlaceCallInitial)]
        [InlineData(ConstructionStage.Draft, "empty", ConstructionProjectOps.PlaceCallInitial)]
        [InlineData(ConstructionStage.Draft, "has_items", ConstructionProjectOps.PlaceCallInitial)]
        [InlineData(ConstructionStage.MaterialsOk, "null", ConstructionProjectOps.PlaceCallInitial)]
        [InlineData(ConstructionStage.MaterialsOk, "empty", ConstructionProjectOps.PlaceCallInitial)]
        [InlineData(ConstructionStage.MaterialsOk, "has_items", ConstructionProjectOps.PlaceCallInitial)]
        [InlineData(ConstructionStage.Placed, "null", ConstructionProjectOps.PlaceCallAlreadyPlaced)]
        [InlineData(ConstructionStage.Placed, "empty", ConstructionProjectOps.PlaceCallAlreadyPlaced)]
        [InlineData(ConstructionStage.Placed, "has_items", ConstructionProjectOps.PlaceCallPendingFurniture)]
        [InlineData(ConstructionStage.Building, "null", ConstructionProjectOps.PlaceCallAlreadyPlaced)]
        [InlineData(ConstructionStage.Building, "empty", ConstructionProjectOps.PlaceCallAlreadyPlaced)]
        [InlineData(ConstructionStage.Building, "has_items", ConstructionProjectOps.PlaceCallPendingFurniture)]
        [InlineData(ConstructionStage.Built, "null", ConstructionProjectOps.PlaceCallAlreadyPlaced)]
        [InlineData(ConstructionStage.Built, "empty", ConstructionProjectOps.PlaceCallAlreadyPlaced)]
        [InlineData(ConstructionStage.Built, "has_items", ConstructionProjectOps.PlaceCallPendingFurniture)]
        [InlineData(ConstructionStage.Verified, "null", ConstructionProjectOps.PlaceCallAlreadyPlaced)]
        [InlineData(ConstructionStage.Verified, "empty", ConstructionProjectOps.PlaceCallAlreadyPlaced)]
        [InlineData(ConstructionStage.Verified, "has_items", ConstructionProjectOps.PlaceCallPendingFurniture)]
        public void ClassifyPlaceCall_AllStageAndPendingFurnitureCombinations_ClassifiedCorrectly(
            ConstructionStage stage,
            string furnitureMode,
            string expectedCallKind)
        {
            List<PendingFurnitureItem> pending = null;
            if (furnitureMode == "empty")
            {
                pending = new List<PendingFurnitureItem>();
            }
            else if (furnitureMode == "has_items")
            {
                pending = new PendingFurnitureItem[]
                {
                    new PendingFurnitureItem(5, 5, "Bed", "reason")
                }.ToList();
            }

            var project = new ConstructionProject
            {
                Stage = stage,
                PendingFurniture = pending
            };

            string resultFromProject = ConstructionProjectOps.ClassifyPlaceCall(project);
            string resultFromArgs = ConstructionProjectOps.ClassifyPlaceCall(stage, pending);

            Assert.Equal(expectedCallKind, resultFromProject);
            Assert.Equal(expectedCallKind, resultFromArgs);
        }

        [Fact]
        public void ClassifyPlaceCall_NullProject_ReturnsInitial()
        {
            Assert.Equal(ConstructionProjectOps.PlaceCallInitial, ConstructionProjectOps.ClassifyPlaceCall(null));
        }

        [Theory]
        [InlineData(ConstructionStage.Built, ConstructionStage.Placed, false)]
        [InlineData(ConstructionStage.Verified, ConstructionStage.Placed, false)]
        [InlineData(ConstructionStage.Building, ConstructionStage.Placed, false)]
        [InlineData(ConstructionStage.Draft, ConstructionStage.Placed, true)]
        [InlineData(ConstructionStage.MaterialsOk, ConstructionStage.Placed, true)]
        [InlineData(ConstructionStage.Placed, ConstructionStage.Placed, true)]
        public void CanTransitionTo_PlacementTransitions_FollowRules(ConstructionStage from, ConstructionStage to, bool expectedAllowed)
        {
            var project = new ConstructionProject { Stage = from };
            Assert.Equal(expectedAllowed, project.CanTransitionTo(to));
        }

        [Fact]
        public void GeneratePlanScoped_RequestedItemsOnly_FurnitureOnly_CreatesOnlyFurnitureCells()
        {
            // items=[Bed×2] → Cells.Count == 2, 0 Wall, 0 Door, 0 Floor
            var items = new[]
            {
                new ProjectItem("Bed", ConstructionRole.Furniture, 2)
            };

            var plan = ConstructionProjectOps.GeneratePlanScoped(10, 10, 15, 15, items, ConstructionProjectOps.PlanScope.RequestedItemsOnly);

            Assert.Empty(plan.Errors);
            Assert.Equal(2, plan.Cells.Count);
            Assert.Equal(0, plan.Cells.Count(c => c.Role == ConstructionRole.Wall));
            Assert.Equal(0, plan.Cells.Count(c => c.Role == ConstructionRole.Door));
            Assert.Equal(0, plan.Cells.Count(c => c.Role == ConstructionRole.Floor));
            Assert.Equal(2, plan.Cells.Count(c => c.Role == ConstructionRole.Furniture));
        }

        [Fact]
        public void GeneratePlanScoped_RequestedItemsOnly_WallAndDoor_CreatesRingWithoutFloors()
        {
            // rect 6x4: perimeter has 16 cells (x in [10..15], z in [10..13])
            // items=[Wall×16, Door×1] → ring without floors (1 door, 15 walls, 0 floors)
            var items = new[]
            {
                new ProjectItem("Wall", ConstructionRole.Wall, 16),
                new ProjectItem("Door", ConstructionRole.Door, 1)
            };

            var plan = ConstructionProjectOps.GeneratePlanScoped(10, 10, 15, 13, items, ConstructionProjectOps.PlanScope.RequestedItemsOnly);

            Assert.Empty(plan.Errors);
            Assert.Equal(16, plan.Cells.Count);
            Assert.Equal(15, plan.Cells.Count(c => c.Role == ConstructionRole.Wall));
            Assert.Equal(1, plan.Cells.Count(c => c.Role == ConstructionRole.Door));
            Assert.Equal(0, plan.Cells.Count(c => c.Role == ConstructionRole.Floor));
            Assert.Equal(0, plan.Cells.Count(c => c.Role == ConstructionRole.Furniture));
        }

        [Fact]
        public void GeneratePlanScoped_RequestedItemsOnly_FloorOnly_CreatesOnlyInteriorFloorCells()
        {
            // rect 5x5: perimeter is 16 cells, interior is 3x3 = 9 cells
            // items=[Floor] with rect 5×5 → interior floor only, 0 walls
            var items = new[]
            {
                new ProjectItem("Concrete", ConstructionRole.Floor, 1)
            };

            var plan = ConstructionProjectOps.GeneratePlanScoped(10, 10, 14, 14, items, ConstructionProjectOps.PlanScope.RequestedItemsOnly);

            Assert.Empty(plan.Errors);
            Assert.Equal(9, plan.Cells.Count);
            Assert.Equal(0, plan.Cells.Count(c => c.Role == ConstructionRole.Wall));
            Assert.Equal(0, plan.Cells.Count(c => c.Role == ConstructionRole.Door));
            Assert.Equal(9, plan.Cells.Count(c => c.Role == ConstructionRole.Floor));
            Assert.Equal(0, plan.Cells.Count(c => c.Role == ConstructionRole.Furniture));
        }

        [Fact]
        public void GeneratePlanScoped_RequestedItemsOnly_SmallRect_ReturnsMin3x3Error()
        {
            // items=[Bed×2] with rect 2×2 → 3×3 error (size validation kept)
            var items = new[]
            {
                new ProjectItem("Bed", ConstructionRole.Furniture, 2)
            };

            var plan = ConstructionProjectOps.GeneratePlanScoped(10, 10, 11, 11, items, ConstructionProjectOps.PlanScope.RequestedItemsOnly);

            var err = Assert.Single(plan.Errors);
            Assert.Contains("Room size must be at least 3x3 cells", err);
            Assert.Empty(plan.Cells);
        }
    }
}
