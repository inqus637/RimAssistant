using System;
using System.Collections.Generic;
using System.Linq;
using RimAssistant.Construction;

namespace RimAssistant.Tools
{
    public class PlanResult
    {
        public bool Success => Errors.Count == 0;
        public List<ProjectCell> Cells { get; set; } = new List<ProjectCell>();
        public List<string> Errors { get; set; } = new List<string>();
    }

    public class MaterialRequirement
    {
        public string ThingDefName { get; set; }
        public List<string> StuffCategories { get; set; } = new List<string>();
        public int Needed { get; set; }
    }

    public class PlacementGateResult
    {
        public bool Allowed { get; set; } = true;
        public string Reason { get; set; }
        public string RequiredResearch { get; set; }
        public List<(int x, int z)> Holes { get; set; } = new List<(int x, int z)>();
    }

    public class MaterialStatus
    {
        public string ThingDefName { get; set; }
        public List<string> StuffCategories { get; set; } = new List<string>();
        public int Needed { get; set; }
        public int Available { get; set; }
        public int Deficit => Math.Max(0, Needed - Available);
    }

    public class StageProgressInfo
    {
        public ConstructionStage DerivedStage { get; set; }
        public bool PerimeterBuilt { get; set; }
        public bool InProgress { get; set; }
    }

    /// <summary>
    /// Pure BCL helper for construction project planning, materials evaluation, and enclosure validation.
    /// Completely decoupled from Unity and Verse for net8 testability.
    /// </summary>
    public static class ConstructionProjectOps
    {
        public const string MapStatusBound = "bound";
        public const string MapStatusUnboundLegacy = "unbound_legacy";
        public const string MapStatusMissing = "missing";

        public const string PlaceCallInitial = "initial";
        public const string PlaceCallPendingFurniture = "pending_furniture";
        public const string PlaceCallAlreadyPlaced = "already_placed";

        public static bool ResolveProjectMapTile(
            int projectMapTile,
            IEnumerable<int> loadedTiles,
            int fallbackTile,
            out int resolvedTile,
            out string status)
        {
            var loadedList = loadedTiles != null ? loadedTiles.ToList() : new List<int>();

            if (projectMapTile >= 0)
            {
                if (loadedList.Contains(projectMapTile))
                {
                    resolvedTile = projectMapTile;
                    status = MapStatusBound;
                    return true;
                }

                resolvedTile = -1;
                status = MapStatusMissing;
                return false;
            }

            status = MapStatusUnboundLegacy;
            if (fallbackTile >= 0 && (loadedList.Count == 0 || loadedList.Contains(fallbackTile)))
            {
                resolvedTile = fallbackTile;
                return true;
            }

            if (fallbackTile < 0 && loadedList.Count > 0)
            {
                resolvedTile = loadedList[0];
                return true;
            }

            resolvedTile = fallbackTile >= 0 ? fallbackTile : -1;
            return resolvedTile >= 0;
        }

        public static bool ProjectMapMatches(int projectMapTile, int mapTile)
        {
            if (projectMapTile < 0 || mapTile < 0)
            {
                return false;
            }
            return projectMapTile == mapTile;
        }

        public static bool ProjectMapMatches(ConstructionProject project, int mapTile)
        {
            if (project == null)
            {
                return false;
            }
            return ProjectMapMatches(project.MapTile, mapTile);
        }

        public static int ResolveMigratedMapTile(int projectMapTile, int loadMapTile, out bool needsWarning)
        {
            if (projectMapTile >= 0)
            {
                needsWarning = false;
                return projectMapTile;
            }

            needsWarning = true;
            return loadMapTile >= 0 ? loadMapTile : -1;
        }

        public static ConstructionStage DeriveStage(ConstructionStage currentStage, bool anyInProgress, bool allPerimeterBuilt, int holeCount)
        {
            ConstructionStage stage = currentStage;
            if (stage == ConstructionStage.Placed && (anyInProgress || allPerimeterBuilt))
            {
                stage = ConstructionStage.Building;
            }

            if ((stage == ConstructionStage.Building || stage == ConstructionStage.Placed) && allPerimeterBuilt && holeCount == 0)
            {
                stage = ConstructionStage.Built;
            }

            return stage;
        }

        public static StageProgressInfo EvaluateProgress(ConstructionStage currentStage, bool anyInProgress, bool allPerimeterBuilt, int holeCount)
        {
            bool perimeterBuilt = allPerimeterBuilt && holeCount == 0;
            ConstructionStage derived = DeriveStage(currentStage, anyInProgress, allPerimeterBuilt, holeCount);
            return new StageProgressInfo
            {
                DerivedStage = derived,
                PerimeterBuilt = perimeterBuilt,
                InProgress = anyInProgress
            };
        }

        public static string ClassifyPlaceCall(ConstructionProject project)
        {
            if (project == null)
            {
                return PlaceCallInitial;
            }

            return ClassifyPlaceCall(project.Stage, project.PendingFurniture);
        }

        public static string ClassifyPlaceCall(ConstructionStage stage, IList<PendingFurnitureItem> pendingFurniture)
        {
            bool hasPendingFurniture = pendingFurniture != null && pendingFurniture.Count > 0;

            switch (stage)
            {
                case ConstructionStage.Draft:
                case ConstructionStage.MaterialsOk:
                    return PlaceCallInitial;

                case ConstructionStage.Placed:
                case ConstructionStage.Building:
                case ConstructionStage.Built:
                case ConstructionStage.Verified:
                    return hasPendingFurniture ? PlaceCallPendingFurniture : PlaceCallAlreadyPlaced;

                default:
                    return PlaceCallInitial;
            }
        }

        public static readonly IReadOnlyList<(string Required, string Surrogate)> SurrogatePairs = new List<(string Required, string Surrogate)>
        {
            ("Bed", "Bedroll")
        };

        public static bool IsSurrogateFor(string candidateDefName, string requiredDefName)
        {
            if (string.IsNullOrWhiteSpace(candidateDefName) || string.IsNullOrWhiteSpace(requiredDefName))
            {
                return false;
            }

            return SurrogatePairs.Any(pair =>
                (string.Equals(pair.Surrogate, candidateDefName, StringComparison.OrdinalIgnoreCase) &&
                 string.Equals(pair.Required, requiredDefName, StringComparison.OrdinalIgnoreCase)) ||
                (string.Equals(pair.Surrogate, requiredDefName, StringComparison.OrdinalIgnoreCase) &&
                 string.Equals(pair.Required, candidateDefName, StringComparison.OrdinalIgnoreCase)));
        }

        /// <summary>
        /// Evaluates whether placing a building blueprint at the given coordinates is allowed
        /// within the context of an active construction project.
        /// </summary>
        public static PlacementGateResult EvaluatePlacementGate(
            ConstructionProject project,
            int targetX,
            int targetZ,
            string candidateDefName,
            Func<int, int, bool> builtCell,
            Func<int, int, string> requiredDefName = null,
            int mapWidth = 250,
            int mapHeight = 250)
        {
            if (project == null)
            {
                return new PlacementGateResult { Allowed = true };
            }

            bool inRect = project.Rect != null &&
                          targetX >= project.Rect.MinX && targetX <= project.Rect.MaxX &&
                          targetZ >= project.Rect.MinZ && targetZ <= project.Rect.MaxZ;
            bool inCells = project.Cells != null && project.Cells.Any(c => c.X == targetX && c.Z == targetZ);

            if (!inRect && !inCells)
            {
                return new PlacementGateResult { Allowed = true };
            }

            // Surrogate ban: if project contains Item with required def (e.g. Bed),
            // candidate def matching surrogate (e.g. Bedroll) is forbidden on any cell of the project.
            if (!string.IsNullOrEmpty(candidateDefName))
            {
                foreach (var pair in SurrogatePairs)
                {
                    if (string.Equals(candidateDefName, pair.Surrogate, StringComparison.OrdinalIgnoreCase))
                    {
                        bool hasRequired = (project.Items != null && project.Items.Any(i => string.Equals(i.DefName, pair.Required, StringComparison.OrdinalIgnoreCase)))
                                           || (project.Cells != null && project.Cells.Any(c => string.Equals(c.DefName, pair.Required, StringComparison.OrdinalIgnoreCase)));
                        if (hasRequired)
                        {
                            string research = string.Equals(pair.Required, "Bed", StringComparison.OrdinalIgnoreCase)
                                ? "ComplexFurniture"
                                : pair.Required;
                            return new PlacementGateResult
                            {
                                Allowed = false,
                                Reason = $"{pair.Surrogate.ToLowerInvariant()} is forbidden in the project, run the {research} research",
                                RequiredResearch = research
                            };
                        }
                    }
                }
            }

            // Furniture-context gate: if target cell is planned as furniture in the project,
            // perimeter must be fully built and enclosed.
            var projectCell = project.Cells?.FirstOrDefault(c => c.X == targetX && c.Z == targetZ);
            string reqDef = requiredDefName != null ? requiredDefName(targetX, targetZ) : projectCell?.DefName;

            bool isFurniture = false;
            if (projectCell != null && projectCell.Role == ConstructionRole.Furniture)
            {
                isFurniture = true;
            }
            else if (!string.IsNullOrEmpty(reqDef) && project.Items != null &&
                     project.Items.Any(i => i.Role == ConstructionRole.Furniture && string.Equals(i.DefName, reqDef, StringComparison.OrdinalIgnoreCase)))
            {
                isFurniture = true;
            }

            if (!isFurniture)
            {
                return new PlacementGateResult { Allowed = true };
            }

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

            int minX = project.Rect != null ? project.Rect.MinX : 0;
            int minZ = project.Rect != null ? project.Rect.MinZ : 0;
            int maxX = project.Rect != null ? project.Rect.MaxX : 0;
            int maxZ = project.Rect != null ? project.Rect.MaxZ : 0;

            var expected = PerimeterClosure.BuildExpected(shellCells, minX, minZ, maxX, maxZ);
            var report = PerimeterClosure.Evaluate(expected, p =>
            {
                bool isBuilt = builtCell != null && builtCell(p.X, p.Z);
                return new PerimeterCellFact
                {
                    Kind = isBuilt ? PerimeterClosure.KindBuiltWall : PerimeterClosure.KindEmpty
                };
            });

            var holes = report.HoleList.Select(h => (h.X, h.Z)).ToList();

            bool enclosed = (holes.Count == 0) && (builtCell == null || IsEnclosed(targetX, targetZ, builtCell, mapWidth, mapHeight));

            if (!enclosed)
            {
                return new PlacementGateResult
                {
                    Allowed = false,
                    Reason = "perimeter not closed",
                    Holes = holes
                };
            }

            return new PlacementGateResult { Allowed = true };
        }

        public enum PlanScope { ShellAndRequestedItems, RequestedItemsOnly }

        /// <summary>
        /// Generates a deterministic construction plan for a rectangular room.
        /// Perimeter is walls with doors on sides (not corners, starting from south side center outwards).
        /// Interior contains furniture (strictly within enclosed perimeter) and floors for remaining cells.
        /// </summary>
        public static PlanResult GeneratePlan(int minX, int minZ, int maxX, int maxZ, IEnumerable<ProjectItem> items)
        {
            return GeneratePlanScoped(minX, minZ, maxX, maxZ, items, PlanScope.ShellAndRequestedItems);
        }

        public static PlanResult GeneratePlanScoped(int minX, int minZ, int maxX, int maxZ, IEnumerable<ProjectItem> items, PlanScope scope)
        {
            var result = new PlanResult();

            int rMinX = Math.Min(minX, maxX);
            int rMaxX = Math.Max(minX, maxX);
            int rMinZ = Math.Min(minZ, maxZ);
            int rMaxZ = Math.Max(minZ, maxZ);

            int width = rMaxX - rMinX + 1;
            int height = rMaxZ - rMinZ + 1;

            if (width < 3 || height < 3)
            {
                result.Errors.Add("Room size must be at least 3x3 cells");
                return result;
            }

            var itemList = items?.ToList() ?? new List<ProjectItem>();

            var wallItem = itemList.FirstOrDefault(i => i.Role == ConstructionRole.Wall);
            string wallDef = wallItem?.DefName ?? "Wall";

            var doorItems = itemList.Where(i => i.Role == ConstructionRole.Door).ToList();
            int totalDoorsNeeded = doorItems.Sum(d => Math.Max(1, d.Count));

            var floorItem = itemList.FirstOrDefault(i => i.Role == ConstructionRole.Floor);
            string floorDef = (scope == PlanScope.ShellAndRequestedItems) ? (floorItem?.DefName ?? "Concrete") : floorItem?.DefName;

            var furnitureItems = itemList.Where(i => i.Role == ConstructionRole.Furniture).ToList();

            bool wantWall = (scope == PlanScope.ShellAndRequestedItems) || (wallItem != null);
            bool wantDoor = doorItems.Count > 0;
            bool wantFloor = (scope == PlanScope.ShellAndRequestedItems) || (floorItem != null);

            // 1. Collect perimeter non-corner side candidate cells for doors
            // Deterministic order: South side (center to edges), then East, North, West
            var doorCandidates = new List<(int x, int z)>();

            // South side: z = rMinZ, x from rMinX + 1 to rMaxX - 1
            int southMidX = (rMinX + rMaxX) / 2;
            var southCells = Enumerable.Range(rMinX + 1, width - 2)
                .OrderBy(x => Math.Abs(x - southMidX))
                .ThenBy(x => x)
                .Select(x => (x, rMinZ));
            doorCandidates.AddRange(southCells);

            // East side: x = rMaxX, z from rMinZ + 1 to rMaxZ - 1
            int eastMidZ = (rMinZ + rMaxZ) / 2;
            var eastCells = Enumerable.Range(rMinZ + 1, height - 2)
                .OrderBy(z => Math.Abs(z - eastMidZ))
                .ThenBy(z => z)
                .Select(z => (rMaxX, z));
            doorCandidates.AddRange(eastCells);

            // North side: z = rMaxZ, x from rMinX + 1 to rMaxX - 1
            int northMidX = (rMinX + rMaxX) / 2;
            var northCells = Enumerable.Range(rMinX + 1, width - 2)
                .OrderBy(x => Math.Abs(x - northMidX))
                .ThenBy(x => x)
                .Select(x => (x, rMaxZ));
            doorCandidates.AddRange(northCells);

            // West side: x = rMinX, z from rMinZ + 1 to rMaxZ - 1
            int westMidZ = (rMinZ + rMaxZ) / 2;
            var westCells = Enumerable.Range(rMinZ + 1, height - 2)
                .OrderBy(z => Math.Abs(z - westMidZ))
                .ThenBy(z => z)
                .Select(z => (rMinX, z));
            doorCandidates.AddRange(westCells);

            if (wantDoor && totalDoorsNeeded > doorCandidates.Count)
            {
                result.Errors.Add($"Not enough space on the perimeter sides for doors: {totalDoorsNeeded} required, {doorCandidates.Count} available");
            }

            // Assign door cells
            var doorCellsSet = new HashSet<(int x, int z)>();
            var doorCellsList = new List<ProjectCell>();

            if (wantDoor)
            {
                var doorDefsToAssign = new List<string>();
                foreach (var di in doorItems)
                {
                    int c = Math.Max(1, di.Count);
                    for (int i = 0; i < c; i++)
                    {
                        doorDefsToAssign.Add(di.DefName);
                    }
                }

                int doorSlots = Math.Min(totalDoorsNeeded, doorCandidates.Count);
                for (int i = 0; i < doorSlots; i++)
                {
                    var pt = doorCandidates[i];
                    doorCellsSet.Add(pt);
                    string dDef = i < doorDefsToAssign.Count ? doorDefsToAssign[i] : (doorItems.FirstOrDefault()?.DefName ?? "Door");
                    doorCellsList.Add(new ProjectCell(pt.x, pt.z, dDef, ConstructionRole.Door));
                }
            }

            // All perimeter cells
            var perimeterSet = new HashSet<(int x, int z)>();
            var wallCellsList = new List<ProjectCell>();

            for (int x = rMinX; x <= rMaxX; x++)
            {
                for (int z = rMinZ; z <= rMaxZ; z++)
                {
                    bool isPerimeter = (x == rMinX || x == rMaxX || z == rMinZ || z == rMaxZ);
                    if (!isPerimeter) continue;

                    perimeterSet.Add((x, z));
                    if (wantWall && !doorCellsSet.Contains((x, z)))
                    {
                        wallCellsList.Add(new ProjectCell(x, z, wallDef, ConstructionRole.Wall));
                    }
                }
            }

            if (wantWall)
            {
                result.Cells.AddRange(wallCellsList);
            }
            if (wantDoor)
            {
                result.Cells.AddRange(doorCellsList);
            }

            // 2. Interior cells via flood-fill from (rMinX + 1, rMinZ + 1)
            var insideSet = new HashSet<(int x, int z)>();
            var queue = new Queue<(int x, int z)>();
            var visited = new HashSet<(int x, int z)>();

            var startInside = (rMinX + 1, rMinZ + 1);
            queue.Enqueue(startInside);
            visited.Add(startInside);

            while (queue.Count > 0)
            {
                var cur = queue.Dequeue();
                insideSet.Add(cur);

                var neighbors = new[]
                {
                    (cur.x + 1, cur.z),
                    (cur.x - 1, cur.z),
                    (cur.x, cur.z + 1),
                    (cur.x, cur.z - 1)
                };

                foreach (var n in neighbors)
                {
                    if (n.Item1 > rMinX && n.Item1 < rMaxX && n.Item2 > rMinZ && n.Item2 < rMaxZ)
                    {
                        if (!perimeterSet.Contains(n) && visited.Add(n))
                        {
                            queue.Enqueue(n);
                        }
                    }
                }
            }

            // 3. Furniture placement
            var availableInside = new HashSet<(int x, int z)>(insideSet);
            var furnitureCellsList = new List<ProjectCell>();

            foreach (var fi in furnitureItems)
            {
                if (fi.X.HasValue && fi.Z.HasValue)
                {
                    var pt = (fi.X.Value, fi.Z.Value);
                    if (perimeterSet.Contains(pt) || !insideSet.Contains(pt))
                    {
                        result.Errors.Add($"Furniture cell ({pt.Item1},{pt.Item2}) overlaps a wall or door or lies outside the room");
                    }
                    else
                    {
                        availableInside.Remove(pt);
                        furnitureCellsList.Add(new ProjectCell(pt.Item1, pt.Item2, fi.DefName, ConstructionRole.Furniture));
                    }
                }
            }

            var autoFurniture = new List<string>();
            foreach (var fi in furnitureItems)
            {
                if (!fi.X.HasValue || !fi.Z.HasValue)
                {
                    int c = Math.Max(1, fi.Count);
                    for (int i = 0; i < c; i++)
                    {
                        autoFurniture.Add(fi.DefName);
                    }
                }
            }

            if (autoFurniture.Count > availableInside.Count)
            {
                result.Errors.Add($"Not enough space inside the perimeter for furniture: {autoFurniture.Count} required, {availableInside.Count} available");
            }

            var orderedInside = availableInside.OrderBy(c => c.z).ThenBy(c => c.x).ToList();
            int assignCount = Math.Min(autoFurniture.Count, orderedInside.Count);
            for (int i = 0; i < assignCount; i++)
            {
                var pt = orderedInside[i];
                availableInside.Remove(pt);
                furnitureCellsList.Add(new ProjectCell(pt.x, pt.z, autoFurniture[i], ConstructionRole.Furniture));
            }

            result.Cells.AddRange(furnitureCellsList);

            // 4. Floors — all remaining interior cells
            if (wantFloor && floorDef != null)
            {
                var floorCellsList = availableInside
                    .OrderBy(c => c.z)
                    .ThenBy(c => c.x)
                    .Select(pt => new ProjectCell(pt.x, pt.z, floorDef, ConstructionRole.Floor));
                result.Cells.AddRange(floorCellsList);
            }

            return result;
        }

        /// <summary>
        /// Aggregates material requirements for the specified project items.
        /// Fixed items are summed by defName; madeFromStuff items are summed by their stuffCategories union.
        /// </summary>
        public static List<MaterialRequirement> SumRequirements(
            IEnumerable<ProjectItem> items,
            Func<string, (IReadOnlyList<(string defName, int count)> costList, int costStuffCount, IReadOnlyList<string> stuffCategories)> defInfoProvider)
        {
            var fixedCosts = new Dictionary<string, int>(StringComparer.Ordinal);
            var stuffCosts = new Dictionary<string, int>(StringComparer.Ordinal);
            var stuffCategoryMap = new Dictionary<string, List<string>>(StringComparer.Ordinal);

            if (items != null && defInfoProvider != null)
            {
                foreach (var item in items)
                {
                    if (string.IsNullOrWhiteSpace(item.DefName)) continue;
                    int count = Math.Max(1, item.Count);

                    var (costList, costStuffCount, stuffCategories) = defInfoProvider(item.DefName);

                    if (costList != null)
                    {
                        foreach (var cost in costList)
                        {
                            if (string.IsNullOrWhiteSpace(cost.defName)) continue;
                            fixedCosts.TryGetValue(cost.defName, out int existing);
                            fixedCosts[cost.defName] = existing + (cost.count * count);
                        }
                    }

                    if (costStuffCount > 0 && stuffCategories != null && stuffCategories.Count > 0)
                    {
                        var sortedCats = stuffCategories.OrderBy(c => c, StringComparer.Ordinal).ToList();
                        string key = string.Join(",", sortedCats);
                        stuffCosts.TryGetValue(key, out int existingStuff);
                        stuffCosts[key] = existingStuff + (costStuffCount * count);
                        stuffCategoryMap[key] = sortedCats;
                    }
                }
            }

            var requirements = new List<MaterialRequirement>();

            foreach (var kvp in fixedCosts.OrderBy(k => k.Key, StringComparer.Ordinal))
            {
                requirements.Add(new MaterialRequirement
                {
                    ThingDefName = kvp.Key,
                    StuffCategories = new List<string>(),
                    Needed = kvp.Value
                });
            }

            foreach (var kvp in stuffCosts.OrderBy(k => k.Key, StringComparer.Ordinal))
            {
                requirements.Add(new MaterialRequirement
                {
                    ThingDefName = null,
                    StuffCategories = stuffCategoryMap[kvp.Key],
                    Needed = kvp.Value
                });
            }

            return requirements;
        }

        public static List<MaterialStatus> EvaluateAvailability(
            IEnumerable<MaterialRequirement> requirements,
            Func<string, int> defCountProvider,
            Func<string, int> categoryCountProvider)
        {
            return EvaluateAvailability(requirements, (key, isCategory) =>
            {
                if (isCategory)
                {
                    return categoryCountProvider != null ? categoryCountProvider(key) : 0;
                }
                return defCountProvider != null ? defCountProvider(key) : 0;
            });
        }

        public static List<MaterialStatus> EvaluateAvailability(
            IEnumerable<MaterialRequirement> requirements,
            Func<string, bool, int> inventoryProvider)
        {
            var statuses = new List<MaterialStatus>();
            if (requirements == null) return statuses;

            foreach (var req in requirements)
            {
                int available = 0;
                if (!string.IsNullOrEmpty(req.ThingDefName))
                {
                    available = inventoryProvider != null ? inventoryProvider(req.ThingDefName, false) : 0;
                }
                else if (req.StuffCategories != null && req.StuffCategories.Count > 0)
                {
                    available = req.StuffCategories.Sum(cat => inventoryProvider != null ? inventoryProvider(cat, true) : 0);
                }

                statuses.Add(new MaterialStatus
                {
                    ThingDefName = req.ThingDefName,
                    StuffCategories = req.StuffCategories ?? new List<string>(),
                    Needed = req.Needed,
                    Available = available
                });
            }

            return statuses;
        }

        /// <summary>
        /// BFS check starting from (startX, startZ).
        /// isBlocking is true for constructed walls and doors.
        /// If flood-fill reaches any map boundary cell (0 or mapWidth-1/mapHeight-1), returns false.
        /// Otherwise returns true (the space is fully enclosed).
        /// </summary>
        public static bool IsEnclosed(int startX, int startZ, Func<int, int, bool> isBlocking, int mapWidth, int mapHeight)
        {
            if (startX < 0 || startX >= mapWidth || startZ < 0 || startZ >= mapHeight)
            {
                return false;
            }

            if (isBlocking != null && isBlocking(startX, startZ))
            {
                return true;
            }

            var visited = new bool[mapWidth, mapHeight];
            var queue = new Queue<(int x, int z)>();

            queue.Enqueue((startX, startZ));
            visited[startX, startZ] = true;

            while (queue.Count > 0)
            {
                var (cx, cz) = queue.Dequeue();

                if (cx == 0 || cx == mapWidth - 1 || cz == 0 || cz == mapHeight - 1)
                {
                    return false;
                }

                var neighbors = new[]
                {
                    (cx + 1, cz),
                    (cx - 1, cz),
                    (cx, cz + 1),
                    (cx, cz - 1)
                };

                foreach (var (nx, nz) in neighbors)
                {
                    if (nx < 0 || nx >= mapWidth || nz < 0 || nz >= mapHeight)
                    {
                        return false;
                    }

                    if (visited[nx, nz]) continue;
                    visited[nx, nz] = true;

                    if (isBlocking != null && isBlocking(nx, nz))
                    {
                        // Door or wall blocks flood fill here — do not enqueue
                        continue;
                    }

                    queue.Enqueue((nx, nz));
                }
            }

            return true;
        }

        public static List<string> CollectBlockers(
            IEnumerable<MaterialStatus> materialStatuses,
            Func<string, (IReadOnlyList<string> researchNames, bool isFinished)> researchProvider)
        {
            return CollectBlockers(materialStatuses, null, researchProvider);
        }

        public static List<string> CollectBlockers(
            IEnumerable<MaterialStatus> materialStatuses,
            IEnumerable<string> itemDefNames,
            Func<string, (IReadOnlyList<string> researchNames, bool isFinished)> researchProvider)
        {
            var blockers = new List<string>();

            if (materialStatuses != null)
            {
                foreach (var status in materialStatuses)
                {
                    if (status.Deficit > 0)
                    {
                        string label = !string.IsNullOrEmpty(status.ThingDefName)
                            ? status.ThingDefName
                            : string.Join("/", status.StuffCategories ?? new List<string>());
                        blockers.Add($"material deficit {label}: missing {status.Deficit} (need {status.Needed}, have {status.Available})");
                    }
                }
            }

            if (researchProvider != null)
            {
                var defsToCheck = new HashSet<string>(StringComparer.Ordinal);
                if (itemDefNames != null)
                {
                    foreach (var d in itemDefNames)
                    {
                        if (!string.IsNullOrWhiteSpace(d)) defsToCheck.Add(d);
                    }
                }
                if (materialStatuses != null)
                {
                    foreach (var s in materialStatuses)
                    {
                        if (!string.IsNullOrWhiteSpace(s.ThingDefName)) defsToCheck.Add(s.ThingDefName);
                    }
                }

                var seenResearch = new HashSet<string>(StringComparer.Ordinal);
                foreach (var defName in defsToCheck)
                {
                    var (researchNames, isFinished) = researchProvider(defName);
                    if (!isFinished && researchNames != null)
                    {
                        foreach (var r in researchNames)
                        {
                            if (!string.IsNullOrWhiteSpace(r) && seenResearch.Add(r))
                            {
                                blockers.Add($"research not completed: {r}");
                            }
                        }
                    }
                }
            }

            return blockers;
        }

        /// <summary>
        /// Pure verification check for a completed construction project.
        /// Verifies that all furniture cells are built and enclosed, perimeter has no holes,
        /// and project-relevant alerts (e.g. NeedColonistBeds when beds are planned) are inactive.
        /// </summary>
        public static List<string> CheckVerification(
            IEnumerable<ProjectCell> furnitureCells,
            Func<ProjectCell, bool> isBuilt,
            Func<ProjectCell, bool> isEnclosed,
            bool activeBedAlert,
            string bedAlertLabel = "NeedColonistBeds",
            IEnumerable<(int x, int z)> perimeterHoles = null)
        {
            var failures = new List<string>();

            if (perimeterHoles != null)
            {
                foreach (var hole in perimeterHoles)
                {
                    failures.Add($"hole in the perimeter at ({hole.x},{hole.z})");
                }
            }

            if (furnitureCells != null)
            {
                foreach (var cell in furnitureCells)
                {
                    if (isBuilt == null || !isBuilt(cell))
                    {
                        failures.Add($"furniture {cell.DefName} at ({cell.X},{cell.Z}) is not built");
                    }

                    if (isEnclosed == null || !isEnclosed(cell))
                    {
                        failures.Add($"furniture cell ({cell.X},{cell.Z}) is not enclosed by the perimeter");
                    }
                }
            }

            bool hasBed = furnitureCells != null && furnitureCells.Any(c => string.Equals(c.DefName, "Bed", StringComparison.OrdinalIgnoreCase));
            if (hasBed && activeBedAlert)
            {
                string label = !string.IsNullOrWhiteSpace(bedAlertLabel) ? bedAlertLabel : "NeedColonistBeds";
                failures.Add($"an alert is active: {label}");
            }

            return failures;
        }

        public static List<string> CheckVerification(
            ConstructionProject project,
            Func<ProjectCell, bool> isBuilt,
            Func<ProjectCell, bool> isEnclosed,
            bool activeBedAlert,
            string bedAlertLabel = "NeedColonistBeds",
            IEnumerable<(int x, int z)> perimeterHoles = null)
        {
            if (project == null) return new List<string> { "project is null" };

            var furnCells = project.Cells?.Where(c => c.Role == ConstructionRole.Furniture).ToList() ?? new List<ProjectCell>();
            bool hasBed = (project.Items != null && project.Items.Any(i => i.Role == ConstructionRole.Furniture && string.Equals(i.DefName, "Bed", StringComparison.OrdinalIgnoreCase))) ||
                          furnCells.Any(c => string.Equals(c.DefName, "Bed", StringComparison.OrdinalIgnoreCase));

            var failures = new List<string>();

            if (perimeterHoles != null)
            {
                foreach (var hole in perimeterHoles)
                {
                    failures.Add($"hole in the perimeter at ({hole.x},{hole.z})");
                }
            }

            foreach (var cell in furnCells)
            {
                if (isBuilt == null || !isBuilt(cell))
                {
                    failures.Add($"furniture {cell.DefName} at ({cell.X},{cell.Z}) is not built");
                }

                if (isEnclosed == null || !isEnclosed(cell))
                {
                    failures.Add($"furniture cell ({cell.X},{cell.Z}) is not enclosed by the perimeter");
                }
            }

            if (hasBed && activeBedAlert)
            {
                string label = !string.IsNullOrWhiteSpace(bedAlertLabel) ? bedAlertLabel : "NeedColonistBeds";
                failures.Add($"an alert is active: {label}");
            }

            return failures;
        }

        public static List<string> CheckVerification(
            IEnumerable<ProjectCell> furnitureCells,
            Func<int, int, string, bool> isBuilt,
            Func<int, int, bool> isEnclosed,
            bool activeBedAlert,
            string bedAlertLabel = "NeedColonistBeds",
            IEnumerable<(int x, int z)> perimeterHoles = null)
        {
            return CheckVerification(
                furnitureCells,
                c => isBuilt != null && isBuilt(c.X, c.Z, c.DefName),
                c => isEnclosed != null && isEnclosed(c.X, c.Z),
                activeBedAlert,
                bedAlertLabel,
                perimeterHoles);
        }

        public static List<string> CheckVerification(
            IEnumerable<ProjectCell> furnitureCells,
            Func<int, int, bool> isBuilt,
            Func<int, int, bool> isEnclosed,
            bool activeBedAlert,
            string bedAlertLabel = "NeedColonistBeds",
            IEnumerable<(int x, int z)> perimeterHoles = null)
        {
            return CheckVerification(
                furnitureCells,
                c => isBuilt != null && isBuilt(c.X, c.Z),
                c => isEnclosed != null && isEnclosed(c.X, c.Z),
                activeBedAlert,
                bedAlertLabel,
                perimeterHoles);
        }
    }
}
