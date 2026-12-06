using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RimAssistant.Construction;
using Xunit;

namespace RimAssistant.Tests
{
    public class ProjectCellOwnershipTests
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
        public void RectOverlapProjectIds_ThreeCellIntersection_ReturnsProjectId()
        {
            // Project 1: [10..15, 10..15]
            // Target rect: [15..20, 10..12] -> overlap is line x=15, z in [10..12] (3 cells)
            var rects = new[] { (Id: 101, MinX: 10, MinZ: 10, MaxX: 15, MaxZ: 15) };
            var ids = ProjectCellOwnership.RectOverlapProjectIds(rects, 15, 10, 20, 12);

            var id = Assert.Single(ids);
            Assert.Equal(101, id);
        }

        [Fact]
        public void RectOverlapProjectIds_CornerTouch_ReturnsProjectId()
        {
            // Project 1: [0..2, 0..2]
            // Target rect: [2..4, 2..4] -> touch at (2,2)
            var rects = new[] { (Id: 42, MinX: 0, MinZ: 0, MaxX: 2, MaxZ: 2) };
            var ids = ProjectCellOwnership.RectOverlapProjectIds(rects, 2, 2, 4, 4);

            var id = Assert.Single(ids);
            Assert.Equal(42, id);
        }

        [Fact]
        public void RectOverlapProjectIds_ZeroOverlap_ReturnsEmptyList()
        {
            // Project 1: [0..2, 0..2]
            // Target rect: [3..5, 3..5] -> no overlap
            var rects = new[] { (Id: 42, MinX: 0, MinZ: 0, MaxX: 2, MaxZ: 2) };
            var ids = ProjectCellOwnership.RectOverlapProjectIds(rects, 3, 3, 5, 5);

            Assert.Empty(ids);
        }

        [Fact]
        public void RectOverlapProjectIds_InvertedCoordinatesNormalized_ReturnsProjectId()
        {
            // Project 1 with inverted coordinates: MinX=15, MaxX=10, MinZ=15, MaxZ=10
            // Target rect inverted: 20, 20 to 12, 12
            var rects = new[] { (Id: 77, MinX: 15, MinZ: 15, MaxX: 10, MaxZ: 10) };
            var ids = ProjectCellOwnership.RectOverlapProjectIds(rects, 20, 20, 12, 12);

            var id = Assert.Single(ids);
            Assert.Equal(77, id);
        }

        [Fact]
        public void RectOverlapProjectIds_EmptyOrNullInput_ReturnsEmptyList()
        {
            Assert.Empty(ProjectCellOwnership.RectOverlapProjectIds(null, 0, 0, 10, 10));
            Assert.Empty(ProjectCellOwnership.RectOverlapProjectIds(new (int, int, int, int, int)[0], 0, 0, 10, 10));
        }

        [Fact]
        public void Classify_DeduplicatesByXZ_AndPreservesInputOrderOfNewCells()
        {
            // Planned cells has duplicate (10, 10) and multiple cells
            var planned = new List<ProjectCell>
            {
                new ProjectCell(10, 10, "Wall", ConstructionRole.Wall),
                new ProjectCell(10, 11, "Wall", ConstructionRole.Wall),
                new ProjectCell(10, 10, "Wall", ConstructionRole.Wall), // duplicate
                new ProjectCell(10, 12, "Door", ConstructionRole.Door)
            };

            var owned = new List<OwnedCellKey>(); // empty owned

            var result = ProjectCellOwnership.Classify(planned, owned);

            Assert.Equal(3, result.NewCells.Count);
            Assert.Equal(10, result.NewCells[0].X);
            Assert.Equal(10, result.NewCells[0].Z);
            Assert.Equal(10, result.NewCells[1].X);
            Assert.Equal(11, result.NewCells[1].Z);
            Assert.Equal(10, result.NewCells[2].X);
            Assert.Equal(12, result.NewCells[2].Z);

            Assert.Empty(result.AlreadyPlanned);
            Assert.Empty(result.OverlappingProjectIds);
            Assert.Equal(0, result.OverlapCells);
        }

        [Fact]
        public void Classify_EmptyOwnedInput_ReturnsAllUniquePlannedAsNew()
        {
            var planned = new List<ProjectCell>
            {
                new ProjectCell(5, 5, "Bed", ConstructionRole.Furniture),
                new ProjectCell(5, 6, "Bed", ConstructionRole.Furniture)
            };

            var result = ProjectCellOwnership.Classify(planned, null);

            Assert.Equal(2, result.NewCells.Count);
            Assert.Empty(result.AlreadyPlanned);
            Assert.Empty(result.OverlappingProjectIds);
            Assert.Equal(0, result.OverlapCells);
        }

        [Fact]
        public void Classify_WithOverlap_SeparatesNewAndAlreadyPlanned_DoesNotMutateInput()
        {
            var planned = new List<ProjectCell>
            {
                new ProjectCell(10, 10, "Bed", ConstructionRole.Furniture),
                new ProjectCell(10, 11, "Bed", ConstructionRole.Furniture)
            };
            int originalPlannedCount = planned.Count;

            var owned = new List<OwnedCellKey>
            {
                new OwnedCellKey { X = 10, Z = 10, Role = "Wall", ProjectId = 5 },
                new OwnedCellKey { X = 10, Z = 10, Role = "Wall", ProjectId = 6 }, // duplicate coord in owned
                new OwnedCellKey { X = 99, Z = 99, Role = "Wall", ProjectId = 7 }
            };
            int originalOwnedCount = owned.Count;

            var result = ProjectCellOwnership.Classify(planned, owned);

            // Input must not be mutated
            Assert.Equal(originalPlannedCount, planned.Count);
            Assert.Equal(originalOwnedCount, owned.Count);

            // Output
            Assert.Single(result.NewCells);
            Assert.Equal(10, result.NewCells[0].X);
            Assert.Equal(11, result.NewCells[0].Z);

            Assert.Single(result.AlreadyPlanned);
            Assert.Equal(10, result.AlreadyPlanned[0].X);
            Assert.Equal(10, result.AlreadyPlanned[0].Z);
            Assert.Equal(5, result.AlreadyPlanned[0].ProjectId);

            Assert.Equal(1, result.OverlapCells);
            var pid = Assert.Single(result.OverlappingProjectIds);
            Assert.Equal(5, pid);
        }

        [Fact]
        public void SourceGate_ManageProjectUsesPerimeterWorldFacts()
        {
            string repoDir = FindRepoDir();
            string toolsDir = Path.Combine(repoDir, "Source", "Tools");

            string manageTool = File.ReadAllText(Path.Combine(toolsDir, "ManageProjectTool.cs"));
            Assert.Contains("PerimeterWorldFacts.FactAt(", manageTool);
        }
    }
}
