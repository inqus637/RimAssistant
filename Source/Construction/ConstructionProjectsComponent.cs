using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using RimAssistant.Tools;
using Verse;

namespace RimAssistant.Construction
{
    /// <summary>
    /// Colony-level GameComponent for persisting and managing construction projects.
    /// Projects persist into the save as JSON (Scribe_Values.Look of string "rimAssistantConstructionProjects"),
    /// matching the AutomationsComponent pattern.
    /// </summary>
    public class ConstructionProjectsComponent : GameComponent
    {
        private readonly object _lock = new object();
        private int _tickCounter;
        public List<ConstructionProject> projects = new List<ConstructionProject>();

        public ConstructionProjectsComponent()
        {
        }

        public ConstructionProjectsComponent(Game game)
        {
        }

        public static ConstructionProjectsComponent GetInstance()
        {
            return Current.Game?.GetComponent<ConstructionProjectsComponent>();
        }

        public static ConstructionProject ById(int id)
        {
            var comp = GetInstance();
            if (comp?.projects == null) return null;
            lock (comp._lock)
            {
                return comp.projects.FirstOrDefault(p => p.Id == id);
            }
        }

        public static void Add(ConstructionProject project)
        {
            if (project == null) return;
            var comp = GetInstance();
            if (comp == null) return;
            lock (comp._lock)
            {
                if (comp.projects == null) comp.projects = new List<ConstructionProject>();
                int idx = comp.projects.FindIndex(p => p.Id == project.Id);
                if (idx >= 0)
                {
                    comp.projects[idx] = project;
                }
                else
                {
                    comp.projects.Add(project);
                }
            }
        }

        public static bool RemoveById(int id)
        {
            var comp = GetInstance();
            if (comp?.projects == null) return false;
            lock (comp._lock)
            {
                return comp.projects.RemoveAll(p => p.Id == id) > 0;
            }
        }

        public static Map ResolveMap(ConstructionProject project, out string error)
        {
            error = null;
            if (project == null)
            {
                error = "project is null";
                return null;
            }

            List<Map> maps = Find.Maps;
            if (maps == null || maps.Count == 0)
            {
                error = "no map";
                return null;
            }

            int fallbackTile = Find.CurrentMap != null ? (int)Find.CurrentMap.Tile : (maps.Count > 0 ? (int)maps[0].Tile : -1);
            var loadedTiles = maps.Select(m => (int)m.Tile);

            if (!ConstructionProjectOps.ResolveProjectMapTile(project.MapTile, loadedTiles, fallbackTile, out int targetTile, out string mapStatus))
            {
                if (string.Equals(mapStatus, ConstructionProjectOps.MapStatusMissing, StringComparison.OrdinalIgnoreCase))
                {
                    error = $"project map (tile {project.MapTile}) is not loaded";
                }
                else
                {
                    error = "no map";
                }
                return null;
            }

            if (string.Equals(mapStatus, ConstructionProjectOps.MapStatusUnboundLegacy, StringComparison.OrdinalIgnoreCase))
            {
                Log.Warning($"[RimAssistant] Construction project #{project.Id} has unassigned mapTile (-1); falling back to map tile {targetTile}.");
            }

            Map map = maps.FirstOrDefault(m => (int)m.Tile == targetTile);
            if (map == null)
            {
                error = $"project map (tile {project.MapTile}) is not loaded";
                return null;
            }

            return map;
        }

        public override void GameComponentTick()
        {
            base.GameComponentTick();
            _tickCounter++;
            if (_tickCounter % 90 != 0)
            {
                return;
            }

            List<ConstructionProject> active;
            lock (_lock)
            {
                if (projects == null || projects.Count == 0) return;
                active = projects
                    .Where(p => p != null && p.PendingShellCells != null && p.PendingShellCells.Count > 0 &&
                                p.Stage != ConstructionStage.Built && p.Stage != ConstructionStage.Verified)
                    .ToList();
            }

            foreach (var project in active)
            {
                var map = ResolveMap(project, out _);
                if (map == null) continue;

                ProcessPendingShellCells(map, project);
            }
        }

        public static int ProcessPendingShellCells(Map map, ConstructionProject project)
        {
            if (map == null || project?.PendingShellCells == null || project.PendingShellCells.Count == 0)
            {
                return 0;
            }

            int placed = 0;
            var remaining = new List<PendingShellCell>();
            if (project.Cells == null)
            {
                project.Cells = new List<ProjectCell>();
            }

            foreach (var pending in project.PendingShellCells)
            {
                if (pending == null) continue;
                if (ConstructionWorldHelper.TryPlacePendingShellCell(map, pending))
                {
                    placed++;
                    if (!project.Cells.Any(c => c != null && c.X == pending.X && c.Z == pending.Z && c.Role == pending.Role))
                    {
                        project.Cells.Add(new ProjectCell(pending.X, pending.Z, pending.DefName, pending.Role));
                    }
                }
                else
                {
                    remaining.Add(pending);
                }
            }

            project.PendingShellCells = remaining;
            return placed;
        }

        public override void ExposeData()
        {
            base.ExposeData();

            string projectsJson = null;

            if (Scribe.mode == LoadSaveMode.Saving)
            {
                lock (_lock)
                {
                    projectsJson = JsonConvert.SerializeObject(projects ?? new List<ConstructionProject>());
                }
            }

            Scribe_Values.Look(ref projectsJson, "rimAssistantConstructionProjects");

            if (Scribe.mode == LoadSaveMode.LoadingVars)
            {
                lock (_lock)
                {
                    projects = new List<ConstructionProject>();
                    if (!string.IsNullOrWhiteSpace(projectsJson))
                    {
                        try
                        {
                            projects = JsonConvert.DeserializeObject<List<ConstructionProject>>(projectsJson)
                                       ?? new List<ConstructionProject>();
                        }
                        catch (Exception ex)
                        {
                            Log.Warning("[RimAssistant] Failed to deserialize construction projects: " + ex.Message);
                            projects = new List<ConstructionProject>();
                        }
                    }

                    int loadMapTile = Find.CurrentMap != null ? (int)Find.CurrentMap.Tile : (Find.Maps != null && Find.Maps.Count > 0 ? (int)Find.Maps[0].Tile : -1);
                    foreach (var project in projects)
                    {
                        if (project == null) continue;
                        int resolvedTile = ConstructionProjectOps.ResolveMigratedMapTile(project.MapTile, loadMapTile, out bool needsWarning);
                        if (needsWarning)
                        {
                            project.MapTile = resolvedTile;
                            if (resolvedTile >= 0)
                            {
                                Log.Warning($"[RimAssistant] Construction project #{project.Id} had unassigned mapTile; migrated to map tile {resolvedTile}.");
                            }
                            else
                            {
                                Log.Warning($"[RimAssistant] Construction project #{project.Id} has unassigned mapTile (-1) and no map is available at load time.");
                            }
                        }
                    }
                }
            }
        }
    }
}
