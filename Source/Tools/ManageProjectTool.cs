using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RimAssistant.Construction;
using RimAssistant.Core;
using RimWorld;
using Verse;

namespace RimAssistant.Tools
{
    /// <summary>
    /// Manages construction projects: inspect completion status and blockers, cancel remaining blueprints,
    /// or unblock forbidden materials and obstacle clearing designations.
    /// </summary>
    public class ManageProjectTool : ITool
    {
        private static readonly string[] ActionChoices = { "status", "cancel", "unblock" };

        public string Name => "manage_project";

        public string Description => "Manages a construction project by project_id: status (progress/holes/deficits), cancel (remove blueprints), or unblock (unforbid needed materials and clear obstacles).";

        public object ParametersSchema => new
        {
            type = "object",
            properties = new
            {
                project_id = new
                {
                    type = "integer",
                    description = "Target construction project_id"
                },
                action = new
                {
                    type = "string",
                    description = "Action: status, cancel, or unblock",
                    @enum = new[] { "status", "cancel", "unblock" }
                }
            },
            required = new[] { "project_id", "action" }
        };

        public async Task<string> Execute(JObject args)
        {
            string extraErr = ToolArgs.RejectExtra(args, "project_id", "action");
            if (extraErr != null)
            {
                return JsonConvert.SerializeObject(new { error = extraErr });
            }

            if (!ToolArgs.TryGetInt(args, "project_id", out int projectId, out string idErr) || projectId <= 0)
            {
                return JsonConvert.SerializeObject(new { error = idErr ?? "valid project_id is required" });
            }

            if (!ToolArgs.TryGetChoice(args?["action"], "action", ActionChoices, required: true, out string action, out string actErr))
            {
                return JsonConvert.SerializeObject(new { error = actErr });
            }

            await MainThreadDispatcher.EnsureGameLoadedAsync().ConfigureAwait(false);
            return await MainThreadDispatcher.EnqueueAsync(() =>
            {
                var project = ConstructionProjectsComponent.ById(projectId);
                if (project == null)
                {
                    return JsonConvert.SerializeObject(new { error = $"project #{projectId} not found" });
                }

                var map = ConstructionProjectsComponent.ResolveMap(project, out string mapErr);
                if (map == null)
                {
                    return JsonConvert.SerializeObject(new { error = mapErr });
                }

                if (action == "cancel")
                {
                    int canceledBlueprints = 0;
                    if (project.Cells != null)
                    {
                        foreach (var pc in project.Cells)
                        {
                            var iv = new IntVec3(pc.X, 0, pc.Z);
                            if (!iv.InBounds(map)) continue;
                            var things = iv.GetThingList(map);
                            if (things == null) continue;
                            for (int i = things.Count - 1; i >= 0; i--)
                            {
                                var t = things[i];
                                if ((t is Blueprint || t is Frame) && t.Faction == Faction.OfPlayer)
                                {
                                    t.Destroy(DestroyMode.Cancel);
                                    canceledBlueprints++;
                                }
                            }
                        }
                    }

                    project.PendingShellCells?.Clear();
                    ConstructionProjectsComponent.RemoveById(projectId);
                    return JsonConvert.SerializeObject(new
                    {
                        ok = true,
                        action = "cancel",
                        project_id = projectId,
                        canceled_blueprints = canceledBlueprints
                    });
                }

                // First retry placing any PendingShellCells whose obstacles have already been cleared
                int newlyPlacedPending = ConstructionProjectsComponent.ProcessPendingShellCells(map, project);

                // Evaluate perimeter + deficits for both 'status' and 'unblock'
                var shellCells = new List<PerimeterCellPlan>();
                if (project.Cells != null)
                {
                    foreach (var cell in project.Cells)
                    {
                        if (cell.Role == ConstructionRole.Wall || cell.Role == ConstructionRole.Door)
                        {
                            shellCells.Add(new PerimeterCellPlan
                            {
                                X = cell.X,
                                Z = cell.Z,
                                Role = cell.Role.ToString(),
                                ExpectedDef = cell.DefName
                            });
                        }
                    }
                }
                if (project.PendingShellCells != null)
                {
                    foreach (var pending in project.PendingShellCells)
                    {
                        if (pending.Role == ConstructionRole.Wall || pending.Role == ConstructionRole.Door)
                        {
                            shellCells.Add(new PerimeterCellPlan
                            {
                                X = pending.X,
                                Z = pending.Z,
                                Role = pending.Role.ToString(),
                                ExpectedDef = pending.DefName
                            });
                        }
                    }
                }

                int minX = project.Rect?.MinX ?? 0;
                int minZ = project.Rect?.MinZ ?? 0;
                int maxX = project.Rect?.MaxX ?? 0;
                int maxZ = project.Rect?.MaxZ ?? 0;

                var expected = PerimeterClosure.BuildExpected(shellCells, minX, minZ, maxX, maxZ);
                var report = PerimeterClosure.Evaluate(expected, p => PerimeterWorldFacts.FactAt(map, new IntVec3(p.X, 0, p.Z)));

                var tally = MaterialInventoryScanner.Collect(map);
                var requirements = ConstructionProjectOps.SumRequirements(project.Items, dName =>
                {
                    var td = DefDatabase<ThingDef>.GetNamedSilentFail(dName);
                    if (td != null)
                    {
                        var costs = td.CostList?.Select(c => (c.thingDef.defName, c.count)).ToList() ?? new List<(string, int)>();
                        var cats = td.stuffCategories?.Select(c => c.defName).ToList() ?? new List<string>();
                        return (costs, td.costStuffCount, cats);
                    }
                    var tr = DefDatabase<TerrainDef>.GetNamedSilentFail(dName);
                    if (tr != null)
                    {
                        var costs = tr.costList?.Select(c => (c.thingDef.defName, c.count)).ToList() ?? new List<(string, int)>();
                        return (costs, 0, new List<string>());
                    }
                    return (new List<(string, int)>(), 0, new List<string>());
                });

                var statuses = ConstructionProjectOps.EvaluateAvailability(requirements, (key, isCat) =>
                {
                    if (!isCat) return tally.GetAvailable(key);
                    int sum = 0;
                    foreach (var sd in DefDatabase<ThingDef>.AllDefs)
                    {
                        if (sd != null && sd.IsStuff && sd.stuffProps?.categories != null &&
                            sd.stuffProps.categories.Any(cat => cat.defName == key))
                        {
                            sum += tally.GetAvailable(sd.defName);
                        }
                    }
                    return sum;
                });

                var deficits = statuses.Where(s => s.Deficit > 0).ToList();

                if (action == "unblock")
                {
                    int unforbidStacks = 0;
                    int unforbidUnits = 0;

                    var neededDefNames = new HashSet<string>(
                        deficits.Where(d => !string.IsNullOrEmpty(d.ThingDefName)).Select(d => d.ThingDefName),
                        StringComparer.Ordinal);
                    var neededCats = new HashSet<string>(
                        deficits.SelectMany(d => d.StuffCategories ?? Enumerable.Empty<string>()),
                        StringComparer.Ordinal);

                    if (neededDefNames.Count > 0 || neededCats.Count > 0)
                    {
                        var center = new IntVec3((minX + maxX) / 2, 0, (minZ + maxZ) / 2);
                        var forbiddenCandidates = (map.listerThings?.AllThings ?? new List<Thing>())
                            .Where(t => t != null && t.Spawned && t.IsForbidden(Faction.OfPlayer) && !t.IsBurning() &&
                                        t.def?.category == ThingCategory.Item &&
                                        (neededDefNames.Contains(t.def.defName) ||
                                         (t.def.IsStuff && t.def.stuffProps?.categories != null &&
                                          t.def.stuffProps.categories.Any(c => neededCats.Contains(c.defName)))))
                            .OrderBy(t => t.Position.DistanceToSquared(center))
                            .ToList();

                        int maxUnitsToUnforbid = Math.Max(75, deficits.Sum(d => d.Deficit) * 2);
                        foreach (var item in forbiddenCandidates)
                        {
                            if (unforbidUnits >= maxUnitsToUnforbid) break;
                            item.SetForbidden(false, false);
                            unforbidStacks++;
                            unforbidUnits += item.stackCount;
                        }
                    }

                    var holeCoords = report.HoleList.Select(h => (h.X, h.Z))
                        .Concat((project.PendingShellCells ?? new List<PendingShellCell>()).Select(p => (p.X, p.Z)))
                        .Distinct()
                        .ToList();
                    var (plants, rock, buildings, hauled) =
                        ConstructionWorldHelper.DesignateObstaclesInCells(map, holeCoords, designateHaulForItems: true);

                    newlyPlacedPending += ConstructionProjectsComponent.ProcessPendingShellCells(map, project);

                    return JsonConvert.SerializeObject(new
                    {
                        ok = true,
                        action = "unblock",
                        project_id = projectId,
                        unforbidden_stacks = unforbidStacks,
                        unforbidden_units = unforbidUnits,
                        placed_pending_cells = newlyPlacedPending,
                        pending_clear_cells = project.PendingShellCells?.Count ?? 0,
                        obstacles_designated = new { plants, rock, buildings, hauled },
                        remaining_holes = report.Holes
                    });
                }

                // action == "status"
                int pendingClearCount = project.PendingShellCells?.Count ?? 0;
                int expectedTotal = Math.Max(1, expected.Count);
                int builtCount = Math.Max(0, expected.Count - report.Holes - report.InProgress);
                int percentComplete = (int)Math.Round(100.0 * builtCount / expectedTotal);
                if (report.Closed && pendingClearCount == 0 && project.Stage != ConstructionStage.Built && project.Stage != ConstructionStage.Verified)
                {
                    project.TryTransitionTo(ConstructionStage.Built, out _);
                }

                return JsonConvert.SerializeObject(new
                {
                    ok = true,
                    action = "status",
                    project_id = projectId,
                    stage = project.Stage.ToString(),
                    completion_pct = percentComplete,
                    perimeter_closed = report.Closed && pendingClearCount == 0,
                    perimeter_built = builtCount,
                    perimeter_in_progress = report.InProgress,
                    pending_clear_cells = pendingClearCount,
                    perimeter_holes = report.HoleList.Take(12).Select(h => new
                    {
                        x = h.X,
                        z = h.Z,
                        role = h.Role,
                        reason = h.Reason,
                        blocker = h.Blocker
                    }),
                    material_deficits = deficits.Select(d => new
                    {
                        def_name = d.ThingDefName,
                        stuff_categories = d.StuffCategories,
                        needed = d.Needed,
                        available = d.Available,
                        deficit = d.Deficit
                    })
                });
            }).ConfigureAwait(false);
        }
    }
}
