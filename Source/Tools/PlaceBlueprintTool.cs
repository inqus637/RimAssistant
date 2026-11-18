using System.Collections.Generic;
using System;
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
    /// Tool to place a construction blueprint for a building at given coordinates or nearest available cell.
    /// </summary>
    public class PlaceBlueprintTool : ITool
    {
        public string Name => "place_blueprint";

        public string Description => "Places a building blueprint at a cell; relocates within radius 5 if occupied; warns when the material does not apply to the building.";

        public object ParametersSchema => new
        {
            type = "object",
            properties = new
            {
                def_name = new
                {
                    type = "string",
                    description = "Building defName, case-sensitive"
                },
                x = new
                {
                    type = "integer",
                    description = "Target X cell"
                },
                z = new
                {
                    type = "integer",
                    description = "Target Z cell"
                },
                stuff_def_name = new
                {
                    type = "string",
                    description = "Stuff defName, else default stuff"
                }
            },
            required = new[] { "def_name", "x", "z" }
        };

        public async Task<string> Execute(JObject args)
        {
            string extraErr = ToolArgs.RejectExtra(args, "def_name", "x", "z", "stuff_def_name");
            if (extraErr != null)
            {
                return JsonConvert.SerializeObject(new { error = extraErr });
            }

            string defName = args?["def_name"]?.Value<string>();
            if (string.IsNullOrWhiteSpace(defName))
            {
                return JsonConvert.SerializeObject(new { error = "def_name is required" });
            }

            if (!ToolArgs.TryGetInt(args, "x", out int x, out string xErr))
            {
                return JsonConvert.SerializeObject(new { error = xErr });
            }

            if (!ToolArgs.TryGetInt(args, "z", out int z, out string zErr))
            {
                return JsonConvert.SerializeObject(new { error = zErr });
            }

            string stuffDefName = args?["stuff_def_name"]?.Value<string>();

            await MainThreadDispatcher.EnsureGameLoadedAsync().ConfigureAwait(false);
            return await MainThreadDispatcher.EnqueueAsync(() =>
            {
                var map = Find.CurrentMap;
                if (map == null)
                {
                    return JsonConvert.SerializeObject(new { error = "no map" });
                }

                var def = DefDatabase<ThingDef>.GetNamedSilentFail(defName);
                if (def == null)
                {
                    var didYouMean = DefFuzzy.TopMatches(defName, DefDatabase<ThingDef>.AllDefs.Where(d => d.building != null).Select(d => d.defName), 3);
                    return JsonConvert.SerializeObject(new
                    {
                        error = $"unknown def_name: {defName}",
                        did_you_mean = didYouMean
                    });
                }

                if (def.blueprintDef == null)
                {
                    return JsonConvert.SerializeObject(new { error = "def has no blueprint" });
                }

                var (stuffName, stuffWarning) = StuffResolver.Resolve(def.defName, def.MadeFromStuff, stuffDefName);
                ThingDef stuff = null;
                if (stuffName != null)
                {
                    stuff = DefDatabase<ThingDef>.GetNamedSilentFail(stuffName);
                }
                if (stuff == null && def.MadeFromStuff)
                {
                    stuff = GenStuff.DefaultStuffFor(def);
                }

                var targetCell = new IntVec3(x, 0, z);

                // Construction project gate (Stage B):
                // Look for a project in any stage whose rect contains targetCell.
                var comp = ConstructionProjectsComponent.GetInstance();
                ConstructionProject activeProject = null;
                if (comp?.projects != null)
                {
                    activeProject = comp.projects.FirstOrDefault(p =>
                        p.Rect != null &&
                        x >= p.Rect.MinX && x <= p.Rect.MaxX &&
                        z >= p.Rect.MinZ && z <= p.Rect.MaxZ);
                }

                if (activeProject != null)
                {
                    Func<int, int, bool> builtCell = (cx, cz) =>
                    {
                        var iv = new IntVec3(cx, 0, cz);
                        if (!iv.InBounds(map)) return false;
                        Building edifice = iv.GetEdifice(map);
                        if (edifice == null || edifice is Frame) return false;
                        var bDef = edifice.def;
                        if (bDef == null) return false;
                        return (bDef.building != null && bDef.building.isWall) || bDef.IsDoor;
                    };

                    // Enforces ConstructionProjectOps.SurrogatePairs (bedroll is forbidden in the project) and furniture enclosure gate.
                    var gateResult = ConstructionProjectOps.EvaluatePlacementGate(
                        activeProject,
                        x,
                        z,
                        defName,
                        builtCell,
                        mapWidth: map.Size.x,
                        mapHeight: map.Size.z);

                    if (!gateResult.Allowed)
                    {
                        if (gateResult.RequiredResearch != null)
                        {
                            return JsonConvert.SerializeObject(new
                            {
                                placed = false,
                                error = gateResult.Reason,
                                reason = gateResult.Reason,
                                required_research = gateResult.RequiredResearch
                            });
                        }

                        return JsonConvert.SerializeObject(new
                        {
                            placed = false,
                            x = x,
                            z = z,
                            def_name = defName,
                            reason = gateResult.Reason,
                            holes = gateResult.Holes.Select(h => new { x = h.x, z = h.z })
                        });
                    }
                }

                var zoneSamples = new List<ZoneConflictOps.ZoneSample>();
                if (map.zoneManager?.AllZones != null)
                {
                    foreach (var zone in map.zoneManager.AllZones)
                    {
                        if (zone == null) continue;
                        var cells = new List<(int X, int Z)>(zone.CellCount);
                        if (zone.Cells != null)
                        {
                            foreach (var c in zone.Cells)
                            {
                                cells.Add((c.x, c.z));
                            }
                        }
                        zoneSamples.Add(new ZoneConflictOps.ZoneSample
                        {
                            ZoneType = zone is Zone_Growing ? "Zone_Growing" : zone.GetType().Name,
                            Label = zone.label,
                            Cells = cells
                        });
                    }
                }

                int placeRotInt = def.blueprintDef.defaultPlacingRot.AsInt;
                Rot4 placeRot = new Rot4(placeRotInt);

                var occupiedRect = FootprintOps.RectFor(def.size.x, def.size.z, targetCell.x, targetCell.z, placeRotInt);
                var conflicts = ZoneConflictOps.CollectZoneConflicts(
                    occupiedRect.MinX, occupiedRect.MinZ, occupiedRect.MaxX, occupiedRect.MaxZ, zoneSamples);
                var growingConflict = conflicts.FirstOrDefault(c => c.ZoneType == "Zone_Growing");

                bool isZoneOrFloor = (def.thingClass != null && typeof(Zone).IsAssignableFrom(def.thingClass)) ||
                                     def.surfaceType != SurfaceType.None ||
                                     (def.category == ThingCategory.Building && def.defName != null && def.defName.StartsWith("Zone_"));

                if (isZoneOrFloor && growingConflict != null)
                {
                    var shift = ZoneConflictOps.SuggestShift(
                        occupiedRect.MinX, occupiedRect.MinZ, occupiedRect.MaxX, occupiedRect.MaxZ, zoneSamples);
                    object nearestShift = shift.HasValue ? new { dx = shift.Value.dx, dz = shift.Value.dz } : null;
                    return JsonConvert.SerializeObject(new
                    {
                        placed = false,
                        x = x,
                        z = z,
                        def_name = defName,
                        reason = $"overlaps the farm \"{growingConflict.ZoneLabel}\" by {growingConflict.CellsOverlap} cells",
                        nearest_shift = nearestShift
                    });
                }

                string wallWarning = null;
                bool isWall = !isZoneOrFloor && (def.building != null && def.building.isWall);
                if (isWall && growingConflict != null)
                {
                    wallWarning = $"the wall overlaps the farm {growingConflict.ZoneLabel}";
                }

                // Check requested cell footprint BEFORE any MakeThing / GenConstruct / GenPlace calls
                var requestedFootprint = FootprintOps.CellsFor(def.size.x, def.size.z, x, z, placeRotInt);

                bool EvaluateCellFacts(int cx, int cz, out FootprintOccupant occupant, out string blockerKind, out string blockerDefName)
                {
                    occupant = FootprintOccupant.None;
                    blockerKind = null;
                    blockerDefName = null;

                    var iv = new IntVec3(cx, 0, cz);
                    if (!iv.InBounds(map))
                    {
                        return false;
                    }

                    Building edifice = iv.GetEdifice(map);
                    bool isEdifice = edifice != null && edifice.def != null && edifice.def.building != null && edifice.def.building.isEdifice;
                    string edificeDefName = edifice?.def?.defName;

                    bool isBlueprintOrFrame = false;
                    bool isPlant = false;
                    bool isItemOrHaulable = false;

                    if (edifice is Frame edFrame)
                    {
                        isBlueprintOrFrame = true;
                        blockerKind = "frame";
                        blockerDefName = edFrame.def?.entityDefToBuild != null ? edFrame.def.entityDefToBuild.defName : edFrame.def?.defName;
                    }

                    var thingList = iv.GetThingList(map);
                    if (thingList != null)
                    {
                        for (int i = 0; i < thingList.Count; i++)
                        {
                            var t = thingList[i];
                            if (t == null) continue;

                            if (!isBlueprintOrFrame)
                            {
                                if (t is Blueprint bp)
                                {
                                    isBlueprintOrFrame = true;
                                    blockerKind = "blueprint";
                                    blockerDefName = bp.def?.entityDefToBuild != null ? bp.def.entityDefToBuild.defName : bp.def?.defName;
                                }
                                else if (t is Frame fr)
                                {
                                    isBlueprintOrFrame = true;
                                    blockerKind = "frame";
                                    blockerDefName = fr.def?.entityDefToBuild != null ? fr.def.entityDefToBuild.defName : fr.def?.defName;
                                }
                            }

                            if (t.def != null)
                            {
                                if (t.def.category == ThingCategory.Plant)
                                {
                                    isPlant = true;
                                }
                                if (t.def.EverHaulable || t.def.category == ThingCategory.Item)
                                {
                                    isItemOrHaulable = true;
                                }
                            }
                        }
                    }

                    occupant = FootprintOps.ClassifyOccupant(isBlueprintOrFrame, isPlant, isItemOrHaulable, isEdifice);
                    if (occupant == FootprintOccupant.BuiltEdifice && blockerDefName == null)
                    {
                        blockerDefName = edificeDefName ?? "Edifice";
                    }
                    return true;
                }

                bool EvaluateFootprintObstacles(List<FootprintCell> footprintCells,
                    out FootprintOccupant worstOccupant,
                    out string refusalError,
                    out List<object> overlappingCells)
                {
                    worstOccupant = FootprintOccupant.None;
                    refusalError = null;
                    overlappingCells = new List<object>();

                    for (int i = 0; i < footprintCells.Count; i++)
                    {
                        var c = footprintCells[i];
                        EvaluateCellFacts(c.X, c.Z, out FootprintOccupant occ, out string bKind, out string bDef);
                        string status = FootprintOps.RefusalStatus(occ);
                        if (status != null)
                        {
                            if (worstOccupant == FootprintOccupant.None)
                            {
                                worstOccupant = occ;
                                if (occ == FootprintOccupant.BuiltEdifice)
                                {
                                    refusalError = FootprintOps.BlockedError(bDef ?? "Edifice", c.X, c.Z);
                                }
                                else
                                {
                                    refusalError = FootprintOps.ReservedError(bKind ?? "blueprint", bDef ?? "building", c.X, c.Z);
                                }
                            }

                            overlappingCells.Add(new
                            {
                                x = c.X,
                                z = c.Z,
                                def_name = bDef ?? "unknown"
                            });
                        }
                    }

                    return worstOccupant != FootprintOccupant.None;
                }

                if (EvaluateFootprintObstacles(requestedFootprint, out FootprintOccupant reqWorst, out string reqRefusalError, out List<object> reqOverlapping))
                {
                    string status = FootprintOps.RefusalStatus(reqWorst);
                    var slicedFootprint = FootprintOps.LimitCells(requestedFootprint, FootprintOps.MaxFootprintCells);
                    var slicedOverlapping = FootprintOps.LimitCells(reqOverlapping, 8);

                    var responseDict = new Dictionary<string, object>
                    {
                        ["placed"] = false,
                        ["ok"] = false,
                        ["status"] = status,
                        ["error"] = reqRefusalError,
                        ["def_name"] = defName,
                        ["x"] = x,
                        ["z"] = z,
                        ["footprint"] = slicedFootprint.Slice.Select(c => new { x = c.X, z = c.Z })
                    };

                    if (slicedFootprint.Truncated)
                    {
                        responseDict["footprint_returned"] = slicedFootprint.Returned;
                        responseDict["footprint_total"] = slicedFootprint.Total;
                    }

                    responseDict["overlapping_cells"] = slicedOverlapping.Slice;
                    if (slicedOverlapping.Truncated)
                    {
                        responseDict["overlapping_returned"] = slicedOverlapping.Returned;
                        responseDict["overlapping_total"] = slicedOverlapping.Total;
                    }

                    return JsonConvert.SerializeObject(responseDict);
                }

                bool IsFootprintFreeOfObstacles(List<FootprintCell> footprintCells)
                {
                    for (int i = 0; i < footprintCells.Count; i++)
                    {
                        var c = footprintCells[i];
                        EvaluateCellFacts(c.X, c.Z, out FootprintOccupant occ, out _, out _);
                        if (FootprintOps.RefusalStatus(occ) != null)
                        {
                            return false;
                        }
                    }
                    return true;
                }

                IntVec3 placementCell = targetCell;
                bool foundSpot = false;
                string movedReason = null;

                if (targetCell.InBounds(map) && GenConstruct.CanPlaceBlueprintAt(def, targetCell, placeRot, map, stuffDef: stuff).Accepted)
                {
                    foundSpot = true;
                    placementCell = targetCell;
                }
                else
                {
                    for (int r = 1; r <= 5; r++)
                    {
                        foreach (var cell in GenRadial.RadialCellsAround(targetCell, r, true))
                        {
                            if (cell.InBounds(map) && GenConstruct.CanPlaceBlueprintAt(def, cell, placeRot, map, stuffDef: stuff).Accepted)
                            {
                                var candFootprint = FootprintOps.CellsFor(def.size.x, def.size.z, cell.x, cell.z, placeRotInt);
                                if (IsFootprintFreeOfObstacles(candFootprint))
                                {
                                    foundSpot = true;
                                    placementCell = cell;
                                    movedReason = "original spot occupied";
                                    break;
                                }
                            }
                        }
                        if (foundSpot)
                        {
                            break;
                        }
                    }
                }

                if (!foundSpot)
                {
                    return JsonConvert.SerializeObject(new
                    {
                        placed = false,
                        x = x,
                        z = z,
                        def_name = defName,
                        reason = "cannot place at given position"
                    });
                }

                Thing blueprint = ThingMaker.MakeThing(def.blueprintDef);
                var bpBuild = blueprint as Blueprint_Build;
                if (bpBuild != null && stuff != null)
                {
                    bpBuild.stuffToUse = stuff;
                }
                blueprint.SetFactionDirect(Faction.OfPlayer);
                Thing placedThing = null;
                bool success = GenPlace.TryPlaceThing(blueprint, placementCell, map, ThingPlaceMode.Direct, out placedThing);

                if (!success)
                {
                    return JsonConvert.SerializeObject(new
                    {
                        placed = false,
                        x = placementCell.x,
                        z = placementCell.z,
                        def_name = defName,
                        reason = "TryPlaceThing failed"
                    });
                }

                string finalWarning = wallWarning;
                if (stuffWarning != null)
                {
                    finalWarning = finalWarning != null ? $"{finalWarning}; {stuffWarning}" : stuffWarning;
                }

                List<FootprintCell> actualFootprintCells;
                if (placedThing != null)
                {
                    var rect = placedThing.OccupiedRect();
                    actualFootprintCells = new List<FootprintCell>(rect.Width * rect.Height);
                    for (int az = rect.minZ; az <= rect.maxZ; az++)
                    {
                        for (int ax = rect.minX; ax <= rect.maxX; ax++)
                        {
                            actualFootprintCells.Add(new FootprintCell(ax, az));
                        }
                    }
                }
                else
                {
                    actualFootprintCells = FootprintOps.CellsFor(def.size.x, def.size.z, placementCell.x, placementCell.z, placeRotInt);
                }

                var successFootprintSlice = FootprintOps.LimitCells(actualFootprintCells, FootprintOps.MaxFootprintCells);
                var successFootprintObjects = successFootprintSlice.Slice.Select(c => new { x = c.X, z = c.Z }).ToList();

                bool footprintMoved = actualFootprintCells.Count != requestedFootprint.Count;
                if (!footprintMoved)
                {
                    for (int i = 0; i < requestedFootprint.Count; i++)
                    {
                        if (!actualFootprintCells[i].Equals(requestedFootprint[i]))
                        {
                            footprintMoved = true;
                            break;
                        }
                    }
                }

                int finalActualX = placedThing != null ? placedThing.Position.x : placementCell.x;
                int finalActualZ = placedThing != null ? placedThing.Position.z : placementCell.z;

                var successDict = new Dictionary<string, object>
                {
                    ["placed"] = true,
                    ["x"] = footprintMoved ? x : placementCell.x,
                    ["z"] = footprintMoved ? z : placementCell.z
                };

                if (footprintMoved)
                {
                    successDict["moved_to"] = new { x = finalActualX, z = finalActualZ };
                }

                successDict["def_name"] = defName;

                if (movedReason != null)
                {
                    successDict["reason"] = movedReason;
                }

                if (finalWarning != null)
                {
                    successDict["warning"] = finalWarning;
                }

                successDict["footprint"] = successFootprintObjects;
                if (successFootprintSlice.Truncated)
                {
                    successDict["footprint_returned"] = successFootprintSlice.Returned;
                    successDict["footprint_total"] = successFootprintSlice.Total;
                }

                return JsonConvert.SerializeObject(successDict);
            }).ConfigureAwait(false);
        }
    }
}
