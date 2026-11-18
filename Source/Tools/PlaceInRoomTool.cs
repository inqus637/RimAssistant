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
    /// Places furniture, worktables, beds, coolers, and vents inside an enclosed room (or in its walls),
    /// validating rotations, door clearance, interaction cells, and BFS reachability.
    /// </summary>
    public class PlaceInRoomTool : ITool
    {
        public string Name => "place_in_room";

        public string Description => "Places furniture, worktables, beds, coolers, and vents inside an enclosed room_id with rotation, door clearance, and interaction-cell BFS checks.";

        public object ParametersSchema => new
        {
            type = "object",
            properties = new
            {
                room_id = new
                {
                    type = "integer",
                    description = "Target enclosed room_id"
                },
                items = new
                {
                    type = "array",
                    description = "Items to place: [{def_name, count?, stuff_def?}]",
                    items = new
                    {
                        type = "object",
                        properties = new
                        {
                            def_name = new { type = "string", description = "ThingDef defName, case-sensitive" },
                            count = new { type = "integer", description = "Quantity (default 1)" },
                            stuff_def = new { type = "string", description = "Optional stuff defName" }
                        },
                        required = new[] { "def_name" }
                    }
                }
            },
            required = new[] { "room_id", "items" }
        };

        public async Task<string> Execute(JObject args)
        {
            string extraErr = ToolArgs.RejectExtra(args, "room_id", "items");
            if (extraErr != null)
            {
                return JsonConvert.SerializeObject(new { error = extraErr });
            }

            if (!ToolArgs.TryGetInt(args, "room_id", out int roomId, out string roomErr))
            {
                return JsonConvert.SerializeObject(new { error = roomErr });
            }

            if (!(args?["items"] is JArray itemsArr) || itemsArr.Count == 0)
            {
                return JsonConvert.SerializeObject(new { error = "items array is required and cannot be empty" });
            }

            var parsedSpecs = new List<(string defName, int count, string stuffDef)>();
            for (int i = 0; i < itemsArr.Count; i++)
            {
                if (!(itemsArr[i] is JObject itemObj))
                {
                    return JsonConvert.SerializeObject(new { error = $"items[{i}] must be an object" });
                }
                string itemExtra = ToolArgs.RejectExtra(itemObj, "def_name", "count", "stuff_def");
                if (itemExtra != null)
                {
                    return JsonConvert.SerializeObject(new { error = $"items[{i}]: {itemExtra}" });
                }
                if (!ToolArgs.TryGetString(itemObj["def_name"], "def_name", out string defName, out string defErr) ||
                    string.IsNullOrWhiteSpace(defName))
                {
                    return JsonConvert.SerializeObject(new { error = defErr ?? $"items[{i}].def_name is required" });
                }

                int count = 1;
                if (itemObj["count"] != null && itemObj["count"].Type != JTokenType.Null)
                {
                    if (!ToolArgs.TryGetInt(itemObj, "count", out count, out string cErr) || count < 1 || count > 50)
                    {
                        return JsonConvert.SerializeObject(new { error = cErr ?? $"items[{i}].count must be between 1 and 50" });
                    }
                }

                if (!ToolArgs.TryGetString(itemObj["stuff_def"], "stuff_def", out string stuffDef, out string sErr))
                {
                    return JsonConvert.SerializeObject(new { error = sErr });
                }

                parsedSpecs.Add((defName, count, stuffDef));
            }

            await MainThreadDispatcher.EnsureGameLoadedAsync().ConfigureAwait(false);
            return await MainThreadDispatcher.EnqueueAsync(() =>
            {
                var map = Find.CurrentMap;
                if (map == null)
                {
                    return JsonConvert.SerializeObject(new { error = "no map" });
                }

                var room = ConstructionWorldHelper.FindRoomById(map, roomId);
                if (room == null)
                {
                    return JsonConvert.SerializeObject(new { error = $"room_id {roomId} not found" });
                }

                if (room.PsychologicallyOutdoors)
                {
                    return JsonConvert.SerializeObject(new
                    {
                        ok = false,
                        status = "room_not_enclosed",
                        room_id = roomId,
                        error = "room is not enclosed yet; wait until perimeter walls and doors are built"
                    });
                }

                // Resolve ThingDefs and stuff before planning
                var resolvedDefs = new Dictionary<string, ThingDef>(StringComparer.Ordinal);
                var resolvedStuff = new Dictionary<string, ThingDef>(StringComparer.Ordinal);
                var specs = new List<RoomItemPlacementSpec>();

                foreach (var entry in parsedSpecs)
                {
                    var def = DefDatabase<ThingDef>.GetNamedSilentFail(entry.defName);
                    if (def == null)
                    {
                        var candidates = DefDatabase<ThingDef>.AllDefs
                            .Where(d => d != null && d.building != null && d.blueprintDef != null)
                            .Select(d => d.defName);
                        return JsonConvert.SerializeObject(new
                        {
                            error = $"unknown def_name '{entry.defName}'",
                            did_you_mean = DefFuzzy.TopMatches(entry.defName, candidates, 3)
                        });
                    }
                    if (def.blueprintDef == null)
                    {
                        return JsonConvert.SerializeObject(new { error = $"'{entry.defName}' has no blueprintDef" });
                    }
                    if (!def.IsResearchFinished)
                    {
                        return JsonConvert.SerializeObject(new
                        {
                            ok = false,
                            error = $"'{entry.defName}' requires unfinished research",
                            requires_research = def.researchPrerequisites?.Where(r => !r.IsFinished).Select(r => r.defName).ToList()
                        });
                    }

                    var (stuffName, _) = StuffResolver.Resolve(def.defName, def.MadeFromStuff, entry.stuffDef);
                    ThingDef stuff = stuffName != null ? DefDatabase<ThingDef>.GetNamedSilentFail(stuffName) : null;
                    if (stuff == null && def.MadeFromStuff)
                    {
                        stuff = GenStuff.DefaultStuffFor(def);
                    }

                    string specKey = $"{def.defName}|{stuff?.defName ?? ""}";
                    resolvedDefs[def.defName] = def;
                    if (stuff != null) resolvedStuff[specKey] = stuff;

                    bool isCooler = string.Equals(def.defName, "Cooler", StringComparison.OrdinalIgnoreCase);
                    bool isVent = string.Equals(def.defName, "Vent", StringComparison.OrdinalIgnoreCase);

                    specs.Add(new RoomItemPlacementSpec
                    {
                        DefName = def.defName,
                        StuffDefName = stuff?.defName,
                        Count = entry.count,
                        SizeX = def.size.x,
                        SizeZ = def.size.z,
                        Rotatable = def.rotatable,
                        DefaultRot = def.defaultPlacingRot.AsInt,
                        HasInteractionCell = def.hasInteractionCell,
                        InteractionOffsetX = def.interactionCellOffset.x,
                        InteractionOffsetZ = def.interactionCellOffset.z,
                        PreferWall = true,
                        IsCooler = isCooler,
                        IsVent = isVent
                    });
                }

                // Collect room interior facts
                var roomCells = new HashSet<long>();
                foreach (var c in room.Cells)
                {
                    roomCells.Add(ShellPlanValidator.Pack(c.x, c.z));
                }

                var blockedSolid = new HashSet<long>();
                var reservedInter = new HashSet<long>();
                var doorClearance = new HashSet<long>();
                var wallNeighbors = new HashSet<long>();
                var bfsAnchors = new List<(int x, int z)>();
                var wallSlotMap = new Dictionary<long, RoomWallSlot>();

                IntVec3[] cardinals = { IntVec3.North, IntVec3.East, IntVec3.South, IntVec3.West };

                foreach (var c in room.Cells)
                {
                    long key = ShellPlanValidator.Pack(c.x, c.z);

                    var things = c.GetThingList(map);
                    if (things != null)
                    {
                        for (int i = 0; i < things.Count; i++)
                        {
                            var t = things[i];
                            if (t?.def == null) continue;

                            if (t is Building b)
                            {
                                if (b.def.building != null && b.def.building.isEdifice)
                                {
                                    blockedSolid.Add(key);
                                    if (b.def.hasInteractionCell)
                                    {
                                        var ic = b.InteractionCell;
                                        reservedInter.Add(ShellPlanValidator.Pack(ic.x, ic.z));
                                    }
                                }
                            }
                            else if (t is Blueprint bp && bp.def?.entityDefToBuild is ThingDef buildDef)
                            {
                                if (buildDef.surfaceType == SurfaceType.None && buildDef.building != null)
                                {
                                    blockedSolid.Add(key);
                                    if (buildDef.hasInteractionCell)
                                    {
                                        var ic = ThingUtility.InteractionCellWhenAt(buildDef, bp.Position, bp.Rotation, map);
                                        reservedInter.Add(ShellPlanValidator.Pack(ic.x, ic.z));
                                    }
                                }
                            }
                            else if (t is Frame fr && fr.def?.entityDefToBuild is ThingDef frDef)
                            {
                                if (frDef.surfaceType == SurfaceType.None && frDef.building != null)
                                {
                                    blockedSolid.Add(key);
                                }
                            }
                        }
                    }

                    // Check adjacent perimeter cells for doors, walls, and wall slots (Cooler/Vent)
                    foreach (var dir in cardinals)
                    {
                        var adj = c + dir;
                        if (!adj.InBounds(map)) continue;
                        long adjKey = ShellPlanValidator.Pack(adj.x, adj.z);
                        if (roomCells.Contains(adjKey)) continue;

                        var adjEdifice = adj.GetEdifice(map);
                        if (adjEdifice != null && adjEdifice.def != null)
                        {
                            if (adjEdifice.def.IsDoor)
                            {
                                doorClearance.Add(key);
                                bfsAnchors.Add((c.x, c.z));
                            }
                            else if (adjEdifice.def.building != null && adjEdifice.def.building.isWall)
                            {
                                wallNeighbors.Add(key);

                                if (!wallSlotMap.ContainsKey(adjKey))
                                {
                                    var outside = adj + dir;
                                    if (outside.InBounds(map) && !roomCells.Contains(ShellPlanValidator.Pack(outside.x, outside.z)))
                                    {
                                        bool outWalkable = outside.Standable(map) && !outside.Impassable(map);
                                        var outRoom = outside.GetRoom(map);
                                        bool outUnroofedOrOutdoors = map.roofGrid.RoofAt(outside) == null ||
                                                                     (outRoom != null && outRoom.PsychologicallyOutdoors);

                                        bool hasSpecialOnWall = false;
                                        var wallThings = adj.GetThingList(map);
                                        if (wallThings != null)
                                        {
                                            for (int wi = 0; wi < wallThings.Count; wi++)
                                            {
                                                var wt = wallThings[wi];
                                                if (wt is Blueprint wbp && !(wbp.def?.entityDefToBuild is ThingDef wbd && wbd.building?.isWall == true))
                                                {
                                                    hasSpecialOnWall = true;
                                                }
                                                else if (wt is Frame wfr && !(wfr.def?.entityDefToBuild is ThingDef wfd && wfd.building?.isWall == true))
                                                {
                                                    hasSpecialOnWall = true;
                                                }
                                            }
                                        }

                                        bool wallAcceptsPassThrough = adjEdifice.Faction == Faction.OfPlayer;
                                        wallSlotMap[adjKey] = new RoomWallSlot
                                        {
                                            WallX = adj.x,
                                            WallZ = adj.z,
                                            InsideX = c.x,
                                            InsideZ = c.z,
                                            OutsideX = outside.x,
                                            OutsideZ = outside.z,
                                            OutsideWalkable = outWalkable,
                                            OutsideUnroofedOrOutdoors = outUnroofedOrOutdoors,
                                            WallOccupiedBySpecial = hasSpecialOnWall || !wallAcceptsPassThrough,
                                            CanPlaceCooler = wallAcceptsPassThrough && outUnroofedOrOutdoors,
                                            CanPlaceVent = wallAcceptsPassThrough && outWalkable
                                        };
                                    }
                                }
                            }
                        }
                    }
                }

                if (bfsAnchors.Count == 0)
                {
                    foreach (var c in room.Cells)
                    {
                        if (!blockedSolid.Contains(ShellPlanValidator.Pack(c.x, c.z)))
                        {
                            bfsAnchors.Add((c.x, c.z));
                            break;
                        }
                    }
                }

                bool CanPlaceOnMap(string defName, int x, int z, int rot)
                {
                    if (!resolvedDefs.TryGetValue(defName, out var def)) return false;
                    var cell = new IntVec3(x, 0, z);
                    if (!cell.InBounds(map)) return false;

                    var spec = specs.FirstOrDefault(s => s.DefName == defName);
                    string specKey = $"{defName}|{spec?.StuffDefName ?? ""}";
                    resolvedStuff.TryGetValue(specKey, out var stuff);

                    return GenConstruct.CanPlaceBlueprintAt(def, cell, new Rot4(rot), map, stuffDef: stuff).Accepted;
                }

                var planResult = RoomPlacementOps.PlanPlacements(
                    roomCells,
                    blockedSolid,
                    reservedInter,
                    doorClearance,
                    wallNeighbors,
                    bfsAnchors,
                    wallSlotMap.Values.ToList(),
                    specs,
                    CanPlaceOnMap);

                var placedOutput = new List<object>();
                foreach (var p in planResult.Planned)
                {
                    var def = resolvedDefs[p.DefName];
                    string specKey = $"{p.DefName}|{p.StuffDefName ?? ""}";
                    resolvedStuff.TryGetValue(specKey, out var stuff);
                    var iv = new IntVec3(p.X, 0, p.Z);

                    if (ConstructionWorldHelper.TryPlaceBuildingBlueprint(map, def, stuff, iv, new Rot4(p.Rot), out string placeErr))
                    {
                        placedOutput.Add(new
                        {
                            def_name = p.DefName,
                            x = p.X,
                            z = p.Z,
                            rot = p.Rot,
                            interaction_cell = p.InteractionX.HasValue ? new { x = p.InteractionX.Value, z = p.InteractionZ.Value } : null,
                            replaces_wall = p.ReplacesWall
                        });
                    }
                    else
                    {
                        planResult.Failures.Add(new RoomPlacementFailure
                        {
                            DefName = p.DefName,
                            Requested = 1,
                            Placed = 0,
                            Reason = placeErr ?? "placement_failed"
                        });
                    }
                }

                if (placedOutput.Count == 0 && planResult.Failures.Count > 0)
                {
                    return JsonConvert.SerializeObject(new
                    {
                        ok = false,
                        status = "no_space",
                        room_id = roomId,
                        free_interior_cells = planResult.FreeInteriorCells,
                        failed = planResult.Failures.Select(f => new
                        {
                            def_name = f.DefName,
                            requested = f.Requested,
                            placed = f.Placed,
                            reason = f.Reason
                        })
                    });
                }

                return JsonConvert.SerializeObject(new
                {
                    ok = planResult.Failures.Count == 0,
                    status = planResult.Failures.Count == 0 ? "placed" : "partially_placed",
                    room_id = roomId,
                    placed = placedOutput,
                    failed = planResult.Failures.Select(f => new
                    {
                        def_name = f.DefName,
                        requested = f.Requested,
                        placed = f.Placed,
                        reason = f.Reason
                    }),
                    free_interior_cells = planResult.FreeInteriorCells
                });
            }).ConfigureAwait(false);
        }
    }
}
