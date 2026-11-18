using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RimAssistant.Core;
using RimWorld;
using Verse;

namespace RimAssistant.Tools
{
    /// <summary>
    /// Modifies an existing room: removes or replaces items (dry_run by default),
    /// upgrades floor terrain, or connects two adjacent rooms with a door or vent.
    /// </summary>
    public class ModifyRoomTool : ITool
    {
        private static readonly string[] ActionChoices = { "remove_items", "replace_items", "upgrade_floor", "connect_room" };
        private static readonly string[] ConnectKindChoices = { "door", "vent" };

        public string Name => "modify_room";

        public string Description => "Modifies an existing room: remove_items, replace_items (dry_run default true), upgrade_floor, or connect_room with door/vent.";

        public object ParametersSchema => new
        {
            type = "object",
            properties = new
            {
                room_id = new
                {
                    type = "integer",
                    description = "Target room_id"
                },
                action = new
                {
                    type = "string",
                    description = "Modification action: remove_items, replace_items, upgrade_floor, connect_room",
                    @enum = new[] { "remove_items", "replace_items", "upgrade_floor", "connect_room" }
                },
                def_name = new
                {
                    type = "string",
                    description = "Existing building defName (for remove_items / replace_items)"
                },
                new_def_name = new
                {
                    type = "string",
                    description = "Replacement building defName (for replace_items)"
                },
                stuff_def = new
                {
                    type = "string",
                    description = "Optional stuff defName for replacement or door"
                },
                floor_def = new
                {
                    type = "string",
                    description = "Floor TerrainDef defName (for upgrade_floor)"
                },
                target_room_id = new
                {
                    type = "integer",
                    description = "Adjacent room_id (for connect_room)"
                },
                kind = new
                {
                    type = "string",
                    description = "Connection kind: door or vent (for connect_room)",
                    @enum = new[] { "door", "vent" }
                },
                dry_run = new
                {
                    type = "boolean",
                    description = "Preview destructive changes without applying (default true for remove_items/replace_items)"
                }
            },
            required = new[] { "room_id", "action" }
        };

        public async Task<string> Execute(JObject args)
        {
            string extraErr = ToolArgs.RejectExtra(args,
                "room_id", "action", "def_name", "new_def_name", "stuff_def",
                "floor_def", "target_room_id", "kind", "dry_run");
            if (extraErr != null)
            {
                return JsonConvert.SerializeObject(new { error = extraErr });
            }

            if (!ToolArgs.TryGetInt(args, "room_id", out int roomId, out string roomErr))
            {
                return JsonConvert.SerializeObject(new { error = roomErr });
            }

            if (!ToolArgs.TryGetChoice(args?["action"], "action", ActionChoices, required: true, out string action, out string actErr))
            {
                return JsonConvert.SerializeObject(new { error = actErr });
            }

            if (!ToolArgs.TryGetString(args?["def_name"], "def_name", out string defName, out string defErr) ||
                !ToolArgs.TryGetString(args?["new_def_name"], "new_def_name", out string newDefName, out defErr) ||
                !ToolArgs.TryGetString(args?["stuff_def"], "stuff_def", out string stuffDefName, out defErr) ||
                !ToolArgs.TryGetString(args?["floor_def"], "floor_def", out string floorDefName, out defErr))
            {
                return JsonConvert.SerializeObject(new { error = defErr });
            }

            if (!ToolArgs.TryGetChoice(args?["kind"], "kind", ConnectKindChoices, required: false, out string connectKind, out string kindErr))
            {
                return JsonConvert.SerializeObject(new { error = kindErr });
            }

            int? targetRoomId = null;
            if (args?["target_room_id"] != null && args["target_room_id"].Type != JTokenType.Null)
            {
                if (!ToolArgs.TryGetInt(args, "target_room_id", out int tid, out string tidErr))
                {
                    return JsonConvert.SerializeObject(new { error = tidErr });
                }
                targetRoomId = tid;
            }

            bool dryRun = ToolArgs.GetBool(args, "dry_run", true);

            await MainThreadDispatcher.EnsureGameLoadedAsync().ConfigureAwait(false);
            return await MainThreadDispatcher.EnqueueAsync(() =>
            {
                var map = Find.CurrentMap;
                if (map == null)
                {
                    return JsonConvert.SerializeObject(new { error = "no map" });
                }

                var room = ConstructionWorldHelper.FindRoomById(map, roomId);
                if (room == null || room.Dereferenced)
                {
                    return JsonConvert.SerializeObject(new { error = $"room_id {roomId} not found" });
                }

                if (action == "remove_items" || action == "replace_items")
                {
                    if (string.IsNullOrWhiteSpace(defName))
                    {
                        return JsonConvert.SerializeObject(new { error = "def_name is required for " + action });
                    }

                    ThingDef newDef = null;
                    ThingDef newStuff = null;
                    if (action == "replace_items")
                    {
                        if (string.IsNullOrWhiteSpace(newDefName))
                        {
                            return JsonConvert.SerializeObject(new { error = "new_def_name is required for replace_items" });
                        }
                        newDef = DefDatabase<ThingDef>.GetNamedSilentFail(newDefName);
                        if (newDef == null || newDef.blueprintDef == null)
                        {
                            return JsonConvert.SerializeObject(new { error = $"unknown or unbuildable new_def_name '{newDefName}'" });
                        }
                        if (!newDef.IsResearchFinished)
                        {
                            return JsonConvert.SerializeObject(new { ok = false, error = $"'{newDefName}' requires unfinished research" });
                        }
                        var (sName, _) = StuffResolver.Resolve(newDef.defName, newDef.MadeFromStuff, stuffDefName);
                        newStuff = sName != null ? DefDatabase<ThingDef>.GetNamedSilentFail(sName) : null;
                        if (newStuff == null && newDef.MadeFromStuff) newStuff = GenStuff.DefaultStuffFor(newDef);
                    }

                    var matchedTargets = new List<(Thing thing, IntVec3 pos, Rot4 rot, bool isBlueprint)>();
                    var seen = new HashSet<Thing>();

                    foreach (var c in room.Cells)
                    {
                        var things = c.GetThingList(map);
                        if (things == null) continue;
                        for (int i = 0; i < things.Count; i++)
                        {
                            var t = things[i];
                            if (t == null || !seen.Add(t)) continue;

                            if (t is Blueprint bp && bp.def?.entityDefToBuild?.defName == defName && bp.Faction == Faction.OfPlayer)
                            {
                                matchedTargets.Add((bp, bp.Position, bp.Rotation, true));
                            }
                            else if (t is Building b && !(t is Frame) && b.def?.defName == defName && b.Faction == Faction.OfPlayer)
                            {
                                matchedTargets.Add((b, b.Position, b.Rotation, false));
                            }
                        }
                    }

                    if (dryRun)
                    {
                        return JsonConvert.SerializeObject(new
                        {
                            ok = true,
                            dry_run = true,
                            action = action,
                            room_id = roomId,
                            matched_count = matchedTargets.Count,
                            targets = matchedTargets.Select(m => new { def_name = defName, x = m.pos.x, z = m.pos.z, is_blueprint = m.isBlueprint }),
                            hint = "pass dry_run: false to apply"
                        });
                    }

                    int removed = 0;
                    int replaced = 0;
                    foreach (var m in matchedTargets)
                    {
                        if (m.isBlueprint)
                        {
                            m.thing.Destroy(DestroyMode.Cancel);
                            removed++;
                        }
                        else if (m.thing is Building b)
                        {
                            if (b.def.Minifiable)
                            {
                                if (map.designationManager.DesignationOn(b, DesignationDefOf.Uninstall) == null)
                                {
                                    map.designationManager.AddDesignation(new Designation(b, DesignationDefOf.Uninstall));
                                    removed++;
                                }
                            }
                            else if (b.def.destroyable)
                            {
                                if (b.def.CostListAdjusted(b.Stuff)?.Count == 0 && b.def.costStuffCount == 0)
                                {
                                    // Free spot (e.g. SleepingSpot / CraftingSpot) can be removed immediately
                                    b.Destroy(DestroyMode.Deconstruct);
                                }
                                else if (map.designationManager.DesignationOn(b, DesignationDefOf.Deconstruct) == null)
                                {
                                    map.designationManager.AddDesignation(new Designation(b, DesignationDefOf.Deconstruct));
                                }
                                removed++;
                            }
                        }

                        if (action == "replace_items" && newDef != null)
                        {
                            if (ConstructionWorldHelper.TryPlaceBuildingBlueprint(map, newDef, newStuff, m.pos, m.rot, out _))
                            {
                                replaced++;
                            }
                        }
                    }

                    return JsonConvert.SerializeObject(new
                    {
                        ok = true,
                        dry_run = false,
                        action = action,
                        room_id = roomId,
                        removed_or_designated = removed,
                        replaced_blueprints = replaced
                    });
                }

                if (action == "upgrade_floor")
                {
                    if (string.IsNullOrWhiteSpace(floorDefName))
                    {
                        return JsonConvert.SerializeObject(new { error = "floor_def is required for upgrade_floor" });
                    }
                    var terrainDef = DefDatabase<TerrainDef>.GetNamedSilentFail(floorDefName);
                    if (terrainDef == null || !terrainDef.IsFloor)
                    {
                        var floorNames = DefDatabase<TerrainDef>.AllDefs.Where(d => d != null && d.IsFloor).Select(d => d.defName);
                        return JsonConvert.SerializeObject(new
                        {
                            error = $"unknown floor_def '{floorDefName}'",
                            did_you_mean = DefFuzzy.TopMatches(floorDefName, floorNames, 3)
                        });
                    }
                    if (!terrainDef.IsResearchFinished)
                    {
                        return JsonConvert.SerializeObject(new { ok = false, error = $"floor '{floorDefName}' requires unfinished research" });
                    }

                    int placed = 0;
                    int skipped = 0;
                    foreach (var c in room.Cells)
                    {
                        if (c.GetTerrain(map) == terrainDef) continue;
                        if (GenConstruct.CanPlaceBlueprintAt(terrainDef, c, Rot4.North, map).Accepted)
                        {
                            GenConstruct.PlaceBlueprintForBuild(terrainDef, c, map, Rot4.North, Faction.OfPlayer, null);
                            placed++;
                        }
                        else
                        {
                            skipped++;
                        }
                    }

                    return JsonConvert.SerializeObject(new
                    {
                        ok = placed > 0 || skipped == 0,
                        action = action,
                        room_id = roomId,
                        floor_def = floorDefName,
                        placed_blueprints = placed,
                        skipped_cells = skipped
                    });
                }

                // connect_room
                if (!targetRoomId.HasValue)
                {
                    return JsonConvert.SerializeObject(new { error = "target_room_id is required for connect_room" });
                }
                if (string.IsNullOrWhiteSpace(connectKind))
                {
                    return JsonConvert.SerializeObject(new { error = "kind ('door' or 'vent') is required for connect_room" });
                }

                var targetRoom = ConstructionWorldHelper.FindRoomById(map, targetRoomId.Value);
                if (targetRoom == null || targetRoom.Dereferenced)
                {
                    return JsonConvert.SerializeObject(new { error = $"target_room_id {targetRoomId.Value} not found" });
                }

                string targetDefName = connectKind == "vent" ? "Vent" : "Door";
                var connectDef = DefDatabase<ThingDef>.GetNamedSilentFail(targetDefName);
                if (connectDef == null)
                {
                    return JsonConvert.SerializeObject(new { error = $"def '{targetDefName}' not found" });
                }

                var (cStuffName, _) = StuffResolver.Resolve(connectDef.defName, connectDef.MadeFromStuff, stuffDefName);
                ThingDef connectStuff = cStuffName != null ? DefDatabase<ThingDef>.GetNamedSilentFail(cStuffName) : null;
                if (connectStuff == null && connectDef.MadeFromStuff) connectStuff = GenStuff.DefaultStuffFor(connectDef);

                var sharedWallCandidates = new List<(IntVec3 wallCell, int rot)>();
                foreach (var cell in room.Cells)
                {
                    // Check 2-step across horizontal or vertical wall
                    foreach (var dir in new[] { IntVec3.North, IntVec3.East, IntVec3.South, IntVec3.West })
                    {
                        var wallCell = cell + dir;
                        var farCell = wallCell + dir;
                        if (!wallCell.InBounds(map) || !farCell.InBounds(map)) continue;
                        if (farCell.GetRoom(map)?.ID != targetRoom.ID) continue;

                        var edifice = wallCell.GetEdifice(map);
                        if (edifice == null || edifice.Faction != Faction.OfPlayer ||
                            edifice.def?.building == null || !edifice.def.building.isWall)
                        {
                            continue;
                        }

                        int rotInt = (dir == IntVec3.East || dir == IntVec3.West) ? 1 : 0;
                        if (GenConstruct.CanPlaceBlueprintAt(connectDef, wallCell, new Rot4(rotInt), map, stuffDef: connectStuff).Accepted)
                        {
                            sharedWallCandidates.Add((wallCell, rotInt));
                        }
                    }
                }

                if (sharedWallCandidates.Count == 0)
                {
                    return JsonConvert.SerializeObject(new
                    {
                        ok = false,
                        action = action,
                        room_id = roomId,
                        target_room_id = targetRoomId.Value,
                        error = $"no shared player wall found between room {roomId} and room {targetRoomId.Value}"
                    });
                }

                var chosen = sharedWallCandidates[sharedWallCandidates.Count / 2];
                if (!ConstructionWorldHelper.TryPlaceBuildingBlueprint(map, connectDef, connectStuff, chosen.wallCell, new Rot4(chosen.rot), out string connErr))
                {
                    return JsonConvert.SerializeObject(new { ok = false, error = connErr });
                }

                return JsonConvert.SerializeObject(new
                {
                    ok = true,
                    action = action,
                    kind = connectKind,
                    room_id = roomId,
                    target_room_id = targetRoomId.Value,
                    x = chosen.wallCell.x,
                    z = chosen.wallCell.z
                });
            }).ConfigureAwait(false);
        }
    }
}
