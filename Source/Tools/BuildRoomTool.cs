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
    /// Places wall, door, and optional floor blueprints for a room using a cached site_id
    /// or direct attachment to an existing room_id + side. Validates materials, roof span,
    /// terrain suitability, and BFS reachability before placing anything.
    /// </summary>
    public class BuildRoomTool : ITool
    {
        public const int MaxRectCells = ConstructionWorldHelper.MaxRectCells;
        public const int MaxSampledCells = ConstructionWorldHelper.MaxSampledCells;

        private static readonly string[] SideChoices = { "north", "south", "east", "west" };

        public string Name => "build_room";

        public string Description => "Builds a room (walls, door, optional floor) at a cached site_id or attached to room_id+side; validates materials, roof span, and BFS reachability.";

        public object ParametersSchema => new
        {
            type = "object",
            properties = new
            {
                site_id = new
                {
                    type = "string",
                    description = "Cached site_id from find_build_location"
                },
                attach_to_room_id = new
                {
                    type = "integer",
                    description = "Existing room_id to attach to"
                },
                side = new
                {
                    type = "string",
                    description = "Attachment side: north, south, east, or west",
                    @enum = new[] { "north", "south", "east", "west" }
                },
                width = new
                {
                    type = "integer",
                    description = "Outer width in cells (required for attach_to_room_id)"
                },
                height = new
                {
                    type = "integer",
                    description = "Outer height in cells (required for attach_to_room_id)"
                },
                wall_material = new
                {
                    type = "string",
                    description = "Wall stuff or building defName (e.g. WoodLog, BlocksGranite)"
                },
                floor_def = new
                {
                    type = "string",
                    description = "Optional floor TerrainDef defName or 'none'"
                },
                door_side = new
                {
                    type = "string",
                    description = "Door wall side: auto, north, south, east, or west",
                    @enum = new[] { "auto", "north", "south", "east", "west" }
                },
                auto_clear = new
                {
                    type = "boolean",
                    description = "Designate trees, rocks, and chunks inside the footprint (default true)"
                },
                allow_deficit = new
                {
                    type = "boolean",
                    description = "Place blueprints even when materials are currently short (default false)"
                }
            },
            required = new[] { "wall_material" }
        };

        public async Task<string> Execute(JObject args)
        {
            string extraErr = ToolArgs.RejectExtra(args,
                "site_id", "attach_to_room_id", "side", "width", "height",
                "wall_material", "floor_def", "door_side", "auto_clear", "allow_deficit");
            if (extraErr != null)
            {
                return JsonConvert.SerializeObject(new { error = extraErr });
            }

            if (!ToolArgs.TryGetString(args?["site_id"], "site_id", out string siteId, out string siteIdErr))
            {
                return JsonConvert.SerializeObject(new { error = siteIdErr });
            }

            int? attachRoomId = null;
            if (args?["attach_to_room_id"] != null && args["attach_to_room_id"].Type != JTokenType.Null)
            {
                if (!ToolArgs.TryGetInt(args, "attach_to_room_id", out int rid, out string ridErr))
                {
                    return JsonConvert.SerializeObject(new { error = ridErr });
                }
                attachRoomId = rid;
            }

            if (!ToolArgs.TryGetChoice(args?["side"], "side", SideChoices, required: false, out string side, out string sideErr))
            {
                return JsonConvert.SerializeObject(new { error = sideErr });
            }

            bool hasSiteId = !string.IsNullOrWhiteSpace(siteId);
            bool hasAttach = attachRoomId.HasValue;
            if (hasSiteId == hasAttach)
            {
                return JsonConvert.SerializeObject(new { error = "provide either site_id or attach_to_room_id + side" });
            }

            int width = 0, height = 0;
            if (hasAttach)
            {
                if (string.IsNullOrWhiteSpace(side))
                {
                    return JsonConvert.SerializeObject(new { error = "side is required with attach_to_room_id" });
                }
                if (!ToolArgs.TryGetInt(args, "width", out width, out string wErr) || width < 3 || width > 40)
                {
                    return JsonConvert.SerializeObject(new { error = wErr ?? "width must be an integer between 3 and 40" });
                }
                if (!ToolArgs.TryGetInt(args, "height", out height, out string hErr) || height < 3 || height > 40)
                {
                    return JsonConvert.SerializeObject(new { error = hErr ?? "height must be an integer between 3 and 40" });
                }
            }

            if (!ToolArgs.TryGetString(args?["wall_material"], "wall_material", out string wallMaterial, out string wallMatErr) ||
                string.IsNullOrWhiteSpace(wallMaterial))
            {
                return JsonConvert.SerializeObject(new { error = wallMatErr ?? "wall_material is required" });
            }

            if (!ToolArgs.TryGetString(args?["floor_def"], "floor_def", out string floorDefName, out string floorErr))
            {
                return JsonConvert.SerializeObject(new { error = floorErr });
            }

            if (!ToolArgs.TryGetChoice(args?["door_side"], "door_side", ToolArgs.DoorWallChoices, required: false, out string doorSide, out string doorErr))
            {
                return JsonConvert.SerializeObject(new { error = doorErr });
            }

            bool autoClear = ToolArgs.GetBool(args, "auto_clear", true);
            bool allowDeficit = ToolArgs.GetBool(args, "allow_deficit", false);

            await MainThreadDispatcher.EnsureGameLoadedAsync().ConfigureAwait(false);
            return await MainThreadDispatcher.EnqueueAsync(() =>
            {
                var map = Find.CurrentMap;
                if (map == null)
                {
                    return JsonConvert.SerializeObject(new { error = "no map" });
                }

                int minX, minZ, maxX, maxZ;
                int sharedWallTiles = 0;

                if (hasSiteId)
                {
                    if (!BuildSiteCache.TryGet(siteId, (int)map.Tile, out var cached, out string cacheErr))
                    {
                        return JsonConvert.SerializeObject(new { error = cacheErr });
                    }
                    minX = cached.MinX;
                    minZ = cached.MinZ;
                    maxX = cached.MaxX;
                    maxZ = cached.MaxZ;
                    sharedWallTiles = cached.SharedWallTiles;
                }
                else
                {
                    var room = ConstructionWorldHelper.FindRoomById(map, attachRoomId.Value);
                    if (room == null || room.PsychologicallyOutdoors)
                    {
                        return JsonConvert.SerializeObject(new { error = $"enclosed room_id {attachRoomId.Value} not found" });
                    }

                    var rCells = room.Cells.Select(c => (c.x, c.z)).ToList();
                    var ext = room.ExtentsClose;
                    var wallSet = ConstructionWorldHelper.CollectPlayerWallCellsInRect(
                        map, ext.minX - 2, ext.minZ - 2, ext.maxX + 2, ext.maxZ + 2);

                    var attachCands = RoomAttachmentOps.BuildAttachCandidates(
                        rCells, wallSet, side, width, height, map.Size.x, map.Size.z);
                    if (attachCands.Count == 0)
                    {
                        return JsonConvert.SerializeObject(new
                        {
                            ok = false,
                            error = $"cannot attach {width}x{height} room on {side} side of room {attachRoomId.Value}"
                        });
                    }

                    minX = attachCands[0].MinX;
                    minZ = attachCands[0].MinZ;
                    maxX = attachCands[0].MaxX;
                    maxZ = attachCands[0].MaxZ;
                    sharedWallTiles = attachCands[0].SharedWallTiles;
                }

                if (!ToolArgs.TryGetValidatedRect(minX, minZ, maxX, maxZ, map.Size.x, map.Size.z, MaxRectCells, RectOverLimitMode.Reject, out var rect, out string rectErr))
                {
                    return JsonConvert.SerializeObject(new { error = rectErr });
                }
                minX = rect.MinX; minZ = rect.MinZ; maxX = rect.MaxX; maxZ = rect.MaxZ;

                // Resolve wall def & stuff
                var requestedWallDef = DefDatabase<ThingDef>.GetNamedSilentFail(wallMaterial);
                if (requestedWallDef == null)
                {
                    var wallCandidates = DefDatabase<ThingDef>.AllDefs
                        .Where(d => d != null && (d.IsWall || d.IsStuff))
                        .Select(d => d.defName);
                    return JsonConvert.SerializeObject(new
                    {
                        error = $"unknown wall_material '{wallMaterial}'",
                        did_you_mean = DefFuzzy.TopMatches(wallMaterial, wallCandidates, 3)
                    });
                }

                bool requestedIsStuff = requestedWallDef.IsStuff;
                var baseWallDef = requestedIsStuff ? DefDatabase<ThingDef>.GetNamedSilentFail("Wall") : requestedWallDef;
                if (baseWallDef == null) baseWallDef = DefDatabase<ThingDef>.GetNamedSilentFail("Wall");

                if (!requestedIsStuff && (baseWallDef == null || baseWallDef.building == null || !baseWallDef.building.isWall || baseWallDef.blueprintDef == null))
                {
                    return JsonConvert.SerializeObject(new { ok = false, error = $"'{wallMaterial}' is neither a wall building nor a stuff material" });
                }

                var baseWallCats = baseWallDef?.stuffCategories != null
                    ? baseWallDef.stuffCategories.Where(c => c != null).Select(c => c.defName).ToList()
                    : new List<string>();

                if (requestedIsStuff && (!baseWallDef.MadeFromStuff || requestedWallDef.stuffProps?.categories == null ||
                                         !requestedWallDef.stuffProps.categories.Any(c => c != null && baseWallCats.Contains(c.defName))))
                {
                    return JsonConvert.SerializeObject(new
                    {
                        ok = false,
                        error = $"'{wallMaterial}' is not applicable to '{baseWallDef.defName}' (accepted categories: {string.Join(", ", baseWallCats)})"
                    });
                }

                var wallRes = new WallMaterialResolution
                {
                    WallDefName = baseWallDef.defName,
                    StuffDefName = requestedIsStuff ? requestedWallDef.defName : null
                };

                var finalWallDef = DefDatabase<ThingDef>.GetNamedSilentFail(wallRes.WallDefName) ?? baseWallDef;
                ThingDef finalStuffDef = !string.IsNullOrEmpty(wallRes.StuffDefName)
                    ? DefDatabase<ThingDef>.GetNamedSilentFail(wallRes.StuffDefName)
                    : null;

                if (!finalWallDef.IsResearchFinished)
                {
                    return JsonConvert.SerializeObject(new
                    {
                        ok = false,
                        error = $"wall '{finalWallDef.defName}' requires unfinished research",
                        requires_research = finalWallDef.researchPrerequisites?.Where(r => !r.IsFinished).Select(r => r.defName).ToList()
                    });
                }

                // Resolve optional floor
                TerrainDef finalTerrainDef = null;
                if (!string.IsNullOrWhiteSpace(floorDefName) && !string.Equals(floorDefName, "none", StringComparison.OrdinalIgnoreCase))
                {
                    finalTerrainDef = DefDatabase<TerrainDef>.GetNamedSilentFail(floorDefName);
                    if (finalTerrainDef == null)
                    {
                        var terrainCandidates = DefDatabase<TerrainDef>.AllDefs.Where(d => d != null && d.IsFloor).Select(d => d.defName);
                        return JsonConvert.SerializeObject(new
                        {
                            error = $"unknown floor_def '{floorDefName}'",
                            did_you_mean = DefFuzzy.TopMatches(floorDefName, terrainCandidates, 3)
                        });
                    }
                    if (!finalTerrainDef.IsResearchFinished)
                    {
                        return JsonConvert.SerializeObject(new
                        {
                            ok = false,
                            error = $"floor '{finalTerrainDef.defName}' requires unfinished research"
                        });
                    }
                }

                // Growing/stockpile conflict check
                var zoneSamples = ZoneSampleCollector.Collect(map);
                var zoneConflicts = ZoneConflictOps.CollectZoneConflicts(minX, minZ, maxX, maxZ, zoneSamples);
                if (zoneConflicts.Count > 0)
                {
                    return JsonConvert.SerializeObject(new
                    {
                        ok = false,
                        error = $"rect overlaps zone '{zoneConflicts[0].ZoneLabel}' ({zoneConflicts[0].ZoneType}) on {zoneConflicts[0].CellsOverlap} cells"
                    });
                }

                // Sample window around rect for ShellPlanValidator
                var tally = MaterialInventoryScanner.Collect(map);
                var available = new Dictionary<string, int>(tally.Available, StringComparer.Ordinal);

                var doorDef = DefDatabase<ThingDef>.GetNamedSilentFail("Door");
                var boxSpec = new ShellBoxSpec
                {
                    MinX = minX,
                    MinZ = minZ,
                    MaxX = maxX,
                    MaxZ = maxZ,
                    FloorMaterial = finalTerrainDef != null ? finalTerrainDef.defName : "none",
                    Doors = !string.IsNullOrWhiteSpace(doorSide)
                        ? new List<ShellDoorSpec> { new ShellDoorSpec { Wall = doorSide, Auto = doorSide == "auto" } }
                        : null
                };

                var targetCells = new List<ShellTargetCell>();
                if (map.listerBuildings?.allBuildingsColonist != null)
                {
                    foreach (var b in map.listerBuildings.allBuildingsColonist)
                    {
                        if (targetCells.Count >= 400) break;
                        if (b is Building_Bed) targetCells.Add(new ShellTargetCell { X = b.Position.x, Z = b.Position.z, Kind = "bed" });
                        else if (b is Building_WorkTable) targetCells.Add(new ShellTargetCell { X = b.Position.x, Z = b.Position.z, Kind = "worktable" });
                    }
                }

                var anchorCells = new List<long>();
                if (map.mapPawns?.FreeColonists != null)
                {
                    foreach (var p in map.mapPawns.FreeColonists)
                    {
                        if (p != null && p.Spawned && !p.Dead && !p.Downed && anchorCells.Count < 50)
                        {
                            anchorCells.Add(ShellPlanValidator.Pack(p.Position.x, p.Position.z));
                        }
                    }
                }

                ShellPlanValidator.TryComputeSampleBounds(
                    new List<ShellBoxSpec> { boxSpec },
                    targetCells,
                    anchorCells,
                    12,
                    ShellPlanValidator.SampleBoundsMarginLadder,
                    MaxSampledCells,
                    map.Size.x,
                    map.Size.z,
                    out int sMinX, out int sMinZ, out int sMaxX, out int sMaxZ,
                    out _, out int appliedMargin, out bool clampedToMap, out int droppedTargets);

                var existingWallCells = new HashSet<long>();
                var blockedCells = new HashSet<long>();
                var blockedCellInfo = new Dictionary<long, string>();
                var blockedFloorCells = new HashSet<long>();
                var alreadyPlannedCells = new HashSet<long>();
                var walkableSnapshot = new Dictionary<long, bool>();
                string playerBuildingOverlap = null;

                for (int x = sMinX; x <= sMaxX; x++)
                {
                    for (int z = sMinZ; z <= sMaxZ; z++)
                    {
                        long key = ShellPlanValidator.Pack(x, z);
                        var c = new IntVec3(x, 0, z);
                        var edifice = c.GetEdifice(map);
                        var terrain = c.GetTerrain(map);

                        bool walkable = (edifice == null || edifice.def?.passability != Traversability.Impassable) &&
                                        (terrain == null || terrain.passability != Traversability.Impassable);
                        walkableSnapshot[key] = walkable;

                        bool inFootprint = x >= minX && x <= maxX && z >= minZ && z <= maxZ;
                        bool onRectBorder = inFootprint && (x == minX || x == maxX || z == minZ || z == maxZ);
                        bool isInterior = x > minX && x < maxX && z > minZ && z < maxZ;

                        if (edifice != null && edifice.Faction == Faction.OfPlayer &&
                            ((edifice.def?.building != null && edifice.def.building.isWall) ||
                             (onRectBorder && edifice.def?.IsDoor == true)))
                        {
                            existingWallCells.Add(key);
                        }

                        if (!autoClear && inFootprint)
                        {
                            var plant = c.GetPlant(map);
                            if (plant?.def?.plant != null && (plant.def.plant.IsTree || plant.def.passability == Traversability.Impassable))
                            {
                                blockedCells.Add(key);
                                blockedCellInfo[key] = $"tree:{plant.def.defName}";
                            }
                        }

                        var things = c.GetThingList(map);
                        if (things != null)
                        {
                            for (int i = 0; i < things.Count; i++)
                            {
                                var t = things[i];
                                if (t is Blueprint || t is Frame)
                                {
                                    if (t.Faction == Faction.OfPlayer || t.Faction == null)
                                    {
                                        alreadyPlannedCells.Add(key);
                                    }
                                }
                                else if (inFootprint && t is Building bThing && !(t is Frame))
                                {
                                    bool isReusablePlayerBorder = bThing.Faction == Faction.OfPlayer && onRectBorder &&
                                        ((bThing.def?.building != null && bThing.def.building.isWall) || bThing.def?.IsDoor == true);
                                    if (bThing.Faction == Faction.OfPlayer && !isReusablePlayerBorder && playerBuildingOverlap == null)
                                    {
                                        playerBuildingOverlap = $"rect overlaps existing colony building '{bThing.def?.defName}' at ({x},{z})";
                                    }
                                    else if (bThing.Faction != Faction.OfPlayer && !autoClear)
                                    {
                                        blockedCells.Add(key);
                                        blockedCellInfo[key] = $"occupied:{bThing.def?.defName}";
                                    }
                                }
                                else if (!autoClear && inFootprint && t?.def != null &&
                                         ((t.def.defName != null && t.def.defName.StartsWith("Chunk", StringComparison.Ordinal)) ||
                                          t.def == ThingDefOf.Filth_RubbleBuilding || t.def == ThingDefOf.Filth_RubbleRock))
                                {
                                    blockedCells.Add(key);
                                    blockedCellInfo[key] = "rubble_or_chunk";
                                }
                            }
                        }

                        if (edifice != null && edifice.def != null)
                        {
                            bool isReusablePlayerBorder = edifice.Faction == Faction.OfPlayer &&
                                ((edifice.def.building != null && edifice.def.building.isWall) ||
                                 (onRectBorder && edifice.def.IsDoor));

                            if (inFootprint && edifice.Faction == Faction.OfPlayer && !isReusablePlayerBorder && playerBuildingOverlap == null)
                            {
                                playerBuildingOverlap = $"rect overlaps existing colony building '{edifice.def.defName}' at ({x},{z})";
                            }

                            if (!isReusablePlayerBorder && (!autoClear || !inFootprint))
                            {
                                blockedCells.Add(key);
                                blockedCellInfo[key] = $"occupied:{edifice.def.defName}";
                            }
                            if (isInterior && !autoClear) blockedFloorCells.Add(key);
                        }
                    }
                }

                if (playerBuildingOverlap != null)
                {
                    return JsonConvert.SerializeObject(new
                    {
                        ok = false,
                        status = "overlaps_colony_building",
                        error = playerBuildingOverlap
                    });
                }

                var planInput = new ShellPlanInput
                {
                    Boxes = new List<ShellBoxSpec> { boxSpec },
                    Wall = ConstructionWorldHelper.CreateCostSpec(finalWallDef),
                    Floor = ConstructionWorldHelper.CreateCostSpec(finalTerrainDef),
                    Door = ConstructionWorldHelper.CreateCostSpec(doorDef),
                    WallStuffDefName = wallRes.StuffDefName,
                    WallStuffCategories = finalStuffDef?.stuffProps?.categories?.Select(c => c.defName).ToList() ?? new List<string>(),
                    ReuseExistingWalls = true,
                    ExistingWallCells = existingWallCells,
                    BlockedCells = blockedCells,
                    BlockedCellInfo = blockedCellInfo,
                    BlockedFloorCells = blockedFloorCells,
                    AlreadyPlannedCells = alreadyPlannedCells,
                    MapWidth = map.Size.x,
                    MapHeight = map.Size.z,
                    WalkableSnapshot = walkableSnapshot,
                    AnchorCells = anchorCells,
                    TargetCells = targetCells,
                    Available = available,
                    AvailableInStorage = tally.InStorage,
                    AvailableOnGround = tally.OnGround,
                    SampledMargin = appliedMargin,
                    SampledClampedToMap = clampedToMap,
                    SampleWindowMinX = sMinX,
                    SampleWindowMinZ = sMinZ,
                    SampleWindowMaxX = sMaxX,
                    SampleWindowMaxZ = sMaxZ,
                    TargetsTruncated = droppedTargets
                };

                var planResult = ShellPlanValidator.Validate(planInput);
                if (!planResult.Ok || planResult.Status == "invalid")
                {
                    return JsonConvert.SerializeObject(new
                    {
                        ok = false,
                        status = "invalid",
                        error = planResult.Errors?.FirstOrDefault() ?? "invalid build plan",
                        errors = planResult.Errors,
                        unreachable_after_build = planResult.UnreachableAfterBuild
                    });
                }

                // Terrain check before placement
                var siteSamples = new List<SiteCellSample>();
                for (int x = minX; x <= maxX; x++)
                {
                    for (int z = minZ; z <= maxZ; z++)
                    {
                        var c = new IntVec3(x, 0, z);
                        siteSamples.Add(new SiteCellSample { X = x, Z = z, Kind = SiteTerrainSampler.ClassifyTerrainKind(map, c) });
                    }
                }
                var terrainCounts = TerrainSuitability.Count(siteSamples);
                if (TerrainSuitability.TerrainRejects(terrainCounts, siteSamples.Count, "structure"))
                {
                    return JsonConvert.SerializeObject(new
                    {
                        ok = false,
                        status = "terrain_unsuitable",
                        reasons = TerrainSuitability.TerrainReasons(terrainCounts, siteSamples.Count, "structure")
                    });
                }

                // Insufficient materials check (structured response instead of failing or building blind)
                if (!allowDeficit && planResult.MaterialDeficit != null && planResult.MaterialDeficit.Count > 0)
                {
                    var alternatives = DefDatabase<ThingDef>.AllDefs
                        .Where(d => d != null && d.IsStuff && d.stuffProps?.categories != null &&
                                    d.stuffProps.categories.Any(cat => baseWallCats.Contains(cat.defName)))
                        .Select(d => new { def_name = d.defName, available = tally.GetAvailable(d.defName) })
                        .Where(x => x.available > 0)
                        .OrderByDescending(x => x.available)
                        .Take(5)
                        .ToList();

                    return JsonConvert.SerializeObject(new
                    {
                        ok = false,
                        status = "insufficient_materials",
                        missing = planResult.MaterialDeficit,
                        available_alternatives = alternatives,
                        hint = "harvest/mine materials or pick an available alternative (or pass allow_deficit: true)"
                    });
                }

                // Roof collapse check (RimWorld requires <= 6 cells from wall/column -> min(innerW, innerH) <= 12)
                bool roofRisk = RoomAttachmentOps.HasUnsupportedRoofSpan(
                    minX, minZ, maxX, maxZ, out int innerW, out int innerH, out var suggestedCols);

                // Auto-clear obstacles inside footprint before placing blueprints
                int plantsCleared = 0, rockCleared = 0, buildingsCleared = 0, hauledCleared = 0;
                if (autoClear)
                {
                    var allCells = new List<(int x, int z)>();
                    for (int x = minX; x <= maxX; x++)
                    {
                        for (int z = minZ; z <= maxZ; z++)
                        {
                            allCells.Add((x, z));
                        }
                    }
                    (plantsCleared, rockCleared, buildingsCleared, hauledCleared) =
                        ConstructionWorldHelper.DesignateObstaclesInCells(map, allCells, designateHaulForItems: true);
                }

                // Place blueprints (cells blocked by obstacles awaiting clearing are queued into PendingShellCells)
                int wallsPlaced = 0, doorsPlaced = 0, floorsPlaced = 0, blockedPlace = 0;
                var projectCells = new List<ProjectCell>();
                var pendingShellCells = new List<PendingShellCell>();

                foreach (var cell in planResult.Cells)
                {
                    var iv = new IntVec3(cell.X, 0, cell.Z);
                    if (cell.Role == "wall")
                    {
                        if (ConstructionWorldHelper.TryPlaceBuildingBlueprint(map, finalWallDef, finalStuffDef, iv, Rot4.North, out _))
                        {
                            wallsPlaced++;
                            projectCells.Add(new ProjectCell(cell.X, cell.Z, finalWallDef.defName, ConstructionRole.Wall));
                        }
                        else if (autoClear)
                        {
                            pendingShellCells.Add(new PendingShellCell(cell.X, cell.Z, finalWallDef.defName, finalStuffDef?.defName, ConstructionRole.Wall));
                        }
                        else
                        {
                            blockedPlace++;
                        }
                    }
                    else if (cell.Role == "door" && doorDef != null)
                    {
                        ThingDef doorStuff = doorDef.MadeFromStuff ? (finalStuffDef ?? GenStuff.DefaultStuffFor(doorDef)) : null;
                        if (ConstructionWorldHelper.TryPlaceBuildingBlueprint(map, doorDef, doorStuff, iv, Rot4.North, out _))
                        {
                            doorsPlaced++;
                            projectCells.Add(new ProjectCell(cell.X, cell.Z, doorDef.defName, ConstructionRole.Door));
                        }
                        else if (autoClear)
                        {
                            pendingShellCells.Add(new PendingShellCell(cell.X, cell.Z, doorDef.defName, doorStuff?.defName, ConstructionRole.Door));
                        }
                        else
                        {
                            blockedPlace++;
                        }
                    }
                    else if (cell.Role == "floor" && finalTerrainDef != null)
                    {
                        if (GenConstruct.CanPlaceBlueprintAt(finalTerrainDef, iv, Rot4.North, map).Accepted)
                        {
                            GenConstruct.PlaceBlueprintForBuild(finalTerrainDef, iv, map, Rot4.North, Faction.OfPlayer, null);
                            floorsPlaced++;
                            projectCells.Add(new ProjectCell(cell.X, cell.Z, finalTerrainDef.defName, ConstructionRole.Floor));
                        }
                        else if (autoClear)
                        {
                            pendingShellCells.Add(new PendingShellCell(cell.X, cell.Z, finalTerrainDef.defName, null, ConstructionRole.Floor));
                        }
                    }
                }

                int totalTargetCells = planResult.Cells.Count + (planResult.BlockedCells?.Count ?? 0) + planResult.AlreadyPlannedCount;
                int totalPlaced = wallsPlaced + doorsPlaced + floorsPlaced;
                var outcome = ApplyStatusOps.DeriveApplyStatus(planResult.AlreadyPlannedCount, totalTargetCells, totalPlaced, blockedPlace);
                bool ok = ApplyStatusOps.IsSuccessOutcome(outcome);
                string status = ApplyStatusOps.ToStatus(outcome);

                int? createdProjectId = null;
                if (outcome == ApplyOutcome.Planned || outcome == ApplyOutcome.PartiallyPlanned || pendingShellCells.Count > 0)
                {
                    var comp = ConstructionProjectsComponent.GetInstance();
                    int nextId = (comp?.projects != null && comp.projects.Count > 0) ? comp.projects.Max(p => p.Id) + 1 : 1;

                    var projectItems = new List<ProjectItem>();
                    int totalWalls = wallsPlaced + pendingShellCells.Count(p => p.Role == ConstructionRole.Wall);
                    int totalDoors = doorsPlaced + pendingShellCells.Count(p => p.Role == ConstructionRole.Door);
                    int totalFloors = floorsPlaced + pendingShellCells.Count(p => p.Role == ConstructionRole.Floor);
                    if (totalWalls > 0) projectItems.Add(new ProjectItem(finalWallDef.defName, ConstructionRole.Wall, totalWalls));
                    if (totalDoors > 0 && doorDef != null) projectItems.Add(new ProjectItem(doorDef.defName, ConstructionRole.Door, totalDoors));
                    if (totalFloors > 0 && finalTerrainDef != null) projectItems.Add(new ProjectItem(finalTerrainDef.defName, ConstructionRole.Floor, totalFloors));

                    var project = new ConstructionProject
                    {
                        Id = nextId,
                        Stage = ConstructionStage.Placed,
                        MapTile = (int)map.Tile,
                        Rect = new ProjectRect(minX, minZ, maxX, maxZ),
                        Items = projectItems,
                        Cells = projectCells,
                        StageErrors = new List<string>(),
                        PendingFurniture = new List<PendingFurnitureItem>(),
                        PendingShellCells = pendingShellCells,
                        CreatedTick = Find.TickManager?.TicksGame ?? 0
                    };
                    ConstructionProjectsComponent.Add(project);
                    createdProjectId = nextId;
                }

                var resp = new Dictionary<string, object>
                {
                    ["ok"] = ok,
                    ["status"] = status,
                    ["project_id"] = createdProjectId,
                    ["rect"] = new { x1 = minX, z1 = minZ, x2 = maxX, z2 = maxZ },
                    ["inner_size"] = $"{innerW}x{innerH}",
                    ["shared_wall_tiles"] = sharedWallTiles,
                    ["placed"] = new { walls = wallsPlaced, doors = doorsPlaced, floors = floorsPlaced },
                    ["pending_clear_cells"] = pendingShellCells.Count,
                    ["auto_cleared"] = new { plants = plantsCleared, rock = rockCleared, buildings = buildingsCleared, hauled = hauledCleared },
                    ["material_deficit"] = planResult.MaterialDeficit
                };

                if (pendingShellCells.Count > 0)
                {
                    resp["note"] = $"{pendingShellCells.Count} wall/door/floor cells are queued to auto-place as soon as obstacles finish clearing";
                }

                if (roofRisk)
                {
                    resp["roof_warning"] = $"inner span {innerW}x{innerH} exceeds 12x12 roof support limit; place Column at suggested positions";
                    resp["suggested_columns"] = suggestedCols.Select(c => new { x = c.x, z = c.z }).ToList();
                }

                return JsonConvert.SerializeObject(resp);
            }).ConfigureAwait(false);
        }
    }
}
