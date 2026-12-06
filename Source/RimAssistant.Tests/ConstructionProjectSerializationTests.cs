using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using RimAssistant.Construction;
using RimAssistant.Tools;
using Xunit;

namespace RimAssistant.Tests
{
    public class ConstructionProjectSerializationTests
    {
        private static readonly string RepoDir = FindRepoDir();
        private static readonly string SourceDir = Path.Combine(RepoDir, "Source");

        private static string FindRepoDir()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (Directory.Exists(Path.Combine(dir.FullName, "Source")) &&
                    Directory.Exists(Path.Combine(dir.FullName, "Defs")))
                {
                    return dir.FullName;
                }
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException("Repo directory not found from " + AppContext.BaseDirectory);
        }

        [Fact]
        public void ProjectsList_JsonRoundTrip_PreservesAllFields()
        {
            var originalProjects = new List<ConstructionProject>
            {
                new ConstructionProject
                {
                    Id = 1,
                    Stage = ConstructionStage.MaterialsOk,
                    MapTile = 15,
                    Rect = new ProjectRect(10, 20, 16, 24),
                    CreatedTick = 12345,
                    Items = new List<ProjectItem>
                    {
                        new ProjectItem("Wall", ConstructionRole.Wall, 20),
                        new ProjectItem("Door", ConstructionRole.Door, 1),
                        new ProjectItem("Bed", ConstructionRole.Furniture, 2),
                        new ProjectItem("WoodTile", ConstructionRole.Floor, 1)
                    },
                    Cells = new List<ProjectCell>
                    {
                        new ProjectCell(10, 20, "Wall", ConstructionRole.Wall),
                        new ProjectCell(13, 20, "Door", ConstructionRole.Door),
                        new ProjectCell(11, 21, "Bed", ConstructionRole.Furniture),
                        new ProjectCell(12, 21, "WoodTile", ConstructionRole.Floor)
                    },
                    StageErrors = new List<string> { "minor warning" },
                    PendingFurniture = new List<PendingFurnitureItem>
                    {
                        new PendingFurnitureItem(11, 21, "Bed", "perimeter not completed")
                    }
                },
                new ConstructionProject
                {
                    Id = 2,
                    Stage = ConstructionStage.Draft,
                    Rect = new ProjectRect(0, 0, 5, 5),
                    CreatedTick = 67890,
                    Items = new List<ProjectItem>(),
                    Cells = new List<ProjectCell>(),
                    StageErrors = new List<string>(),
                    PendingFurniture = new List<PendingFurnitureItem>()
                }
            };

            string json = JsonConvert.SerializeObject(originalProjects, Formatting.Indented);
            Assert.False(string.IsNullOrWhiteSpace(json));

            var deserialized = JsonConvert.DeserializeObject<List<ConstructionProject>>(json);
            Assert.NotNull(deserialized);
            Assert.Equal(2, deserialized.Count);

            var p1 = deserialized[0];
            Assert.Equal(1, p1.Id);
            Assert.Equal(ConstructionStage.MaterialsOk, p1.Stage);
            Assert.Equal(15, p1.MapTile);
            Assert.Equal(10, p1.Rect.MinX);
            Assert.Equal(20, p1.Rect.MinZ);
            Assert.Equal(16, p1.Rect.MaxX);
            Assert.Equal(24, p1.Rect.MaxZ);
            Assert.Equal(12345, p1.CreatedTick);
            Assert.Equal(-1, deserialized[1].MapTile);

            Assert.Equal(4, p1.Items.Count);
            Assert.Equal("Wall", p1.Items[0].DefName);
            Assert.Equal(ConstructionRole.Wall, p1.Items[0].Role);
            Assert.Equal(20, p1.Items[0].Count);

            Assert.Equal(4, p1.Cells.Count);
            Assert.Equal(10, p1.Cells[0].X);
            Assert.Equal(20, p1.Cells[0].Z);
            Assert.Equal("Wall", p1.Cells[0].DefName);
            Assert.Equal(ConstructionRole.Wall, p1.Cells[0].Role);

            Assert.Single(p1.StageErrors);
            Assert.Equal("minor warning", p1.StageErrors[0]);

            Assert.Single(p1.PendingFurniture);
            Assert.Equal(11, p1.PendingFurniture[0].X);
            Assert.Equal(21, p1.PendingFurniture[0].Z);
            Assert.Equal("Bed", p1.PendingFurniture[0].DefName);
            Assert.Equal("perimeter not completed", p1.PendingFurniture[0].Reason);

            // Test GetCellsByRole
            var walls = p1.GetCellsByRole(ConstructionRole.Wall);
            Assert.Single(walls);
            Assert.Equal("Wall", walls[0].DefName);

            var doors = p1.GetCellsByRole(ConstructionRole.Door);
            Assert.Single(doors);
            Assert.Equal("Door", doors[0].DefName);
        }

        [Fact]
        public void ConstructionProjectsComponent_SourceGuard_ContainsScribeAndLifecycle()
        {
            string compPath = Path.Combine(SourceDir, "Construction", "ConstructionProjectsComponent.cs");
            Assert.True(File.Exists(compPath), "ConstructionProjectsComponent.cs must exist at " + compPath);

            string content = File.ReadAllText(compPath);
            Assert.Contains("Scribe_Values.Look", content);
            Assert.Contains("LoadSaveMode.Saving", content);
            Assert.Contains("LoadSaveMode.LoadingVars", content);
            Assert.Contains("rimAssistantConstructionProjects", content);
            Assert.Contains("GameComponent", content);
            Assert.Contains("GetInstance", content);
            Assert.Contains("Add(", content);
            Assert.Contains("RemoveById(", content);
            Assert.Contains("ById(", content);
        }

        [Fact]
        public void Project_StageTransitions_ValidateCorrectProgression()
        {
            var project = new ConstructionProject
            {
                Id = 1,
                Stage = ConstructionStage.Draft
            };

            Assert.True(project.CanTransitionTo(ConstructionStage.MaterialsOk));
            Assert.True(project.TryTransitionTo(ConstructionStage.MaterialsOk, out string err));
            Assert.Null(err);
            Assert.Equal(ConstructionStage.MaterialsOk, project.Stage);

            Assert.True(project.TryTransitionTo(ConstructionStage.Placed, out err));
            Assert.Null(err);
            Assert.Equal(ConstructionStage.Placed, project.Stage);

            Assert.True(project.TryTransitionTo(ConstructionStage.Building, out err));
            Assert.Null(err);
            Assert.Equal(ConstructionStage.Building, project.Stage);

            Assert.True(project.TryTransitionTo(ConstructionStage.Built, out err));
            Assert.Null(err);
            Assert.Equal(ConstructionStage.Built, project.Stage);

            Assert.True(project.TryTransitionTo(ConstructionStage.Verified, out err));
            Assert.Null(err);
            Assert.Equal(ConstructionStage.Verified, project.Stage);

            // Cannot transition with stage errors to Built or Verified
            project.Stage = ConstructionStage.Building;
            project.StageErrors.Add("error on placement");
            Assert.False(project.TryTransitionTo(ConstructionStage.Built, out string errorWithActiveErrors));
            Assert.Contains("active stage errors", errorWithActiveErrors);
        }

        [Fact]
        public void ConstructionProject_LegacyJsonWithoutMapTile_DeserializesWithMinusOneAndMigrates()
        {
            string legacyJson = "[{\"Id\": 1, \"Stage\": 0, \"Rect\": {\"MinX\": 0, \"MinZ\": 0, \"MaxX\": 5, \"MaxZ\": 5}}]";
            var projects = JsonConvert.DeserializeObject<List<ConstructionProject>>(legacyJson);
            Assert.NotNull(projects);
            Assert.Single(projects);

            var p = projects[0];
            Assert.Equal(-1, p.MapTile);

            // Migration when map is available at load time
            int resolved = ConstructionProjectOps.ResolveMigratedMapTile(p.MapTile, loadMapTile: 12, out bool needsWarning);
            Assert.True(needsWarning);
            Assert.Equal(12, resolved);

            // Migration when no map is available at load time
            resolved = ConstructionProjectOps.ResolveMigratedMapTile(p.MapTile, loadMapTile: -1, out needsWarning);
            Assert.True(needsWarning);
            Assert.Equal(-1, resolved);

            // Non-legacy project with valid MapTile does not trigger warning
            resolved = ConstructionProjectOps.ResolveMigratedMapTile(projectMapTile: 5, loadMapTile: 12, out needsWarning);
            Assert.False(needsWarning);
            Assert.Equal(5, resolved);
        }

        [Fact]
        public void ConstructionProjectsComponent_SourceGuard_ContainsMapTileMigrationAndResolver()
        {
            string compPath = Path.Combine(SourceDir, "Construction", "ConstructionProjectsComponent.cs");
            Assert.True(File.Exists(compPath), "ConstructionProjectsComponent.cs must exist at " + compPath);

            string content = File.ReadAllText(compPath);
            Assert.Contains("MapTile", content);
            Assert.Contains("loadMapTile", content);
            Assert.Contains("Log.Warning", content);
            Assert.Contains("had unassigned mapTile; migrated to map tile", content);
            Assert.Contains("has unassigned mapTile (-1) and no map is available at load time", content);
            Assert.Contains("ResolveMap(", content);
            Assert.Contains("project map (tile", content);
            Assert.Contains("is not loaded", content);
        }

        [Fact]
        public void ConstructionTools_SourceGuard_NoDirectStageAssignment()
        {
            string toolsDir = Path.Combine(SourceDir, "Tools");

            string manageTool = File.ReadAllText(Path.Combine(toolsDir, "ManageProjectTool.cs"));
            Assert.False(Regex.IsMatch(manageTool, @"\bproject\.Stage\s*=[^=]"), "ManageProjectTool must not directly assign project.Stage");
            Assert.Contains("TryTransitionTo", manageTool);
        }

        [Fact]
        public void ConstructionTools_SourceGuard_ResolveMapFromProject()
        {
            string toolsDir = Path.Combine(SourceDir, "Tools");

            string manageTool = File.ReadAllText(Path.Combine(toolsDir, "ManageProjectTool.cs"));
            string buildTool = File.ReadAllText(Path.Combine(toolsDir, "BuildRoomTool.cs"));

            Assert.Contains("ConstructionProjectsComponent.ResolveMap(", manageTool);
            Assert.Contains("MapTile = (int)map.Tile", buildTool);
        }
    }
}
