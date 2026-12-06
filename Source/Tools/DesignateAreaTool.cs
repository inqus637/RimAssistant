using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RimAssistant.Core;
using RimWorld;
using Verse;

namespace RimAssistant.Tools
{
    /// <summary>
    /// Tool to batch-place designations (mine, harvest, hunt, deconstruct) over a rectangular map area.
    /// </summary>
    public class DesignateAreaTool : ITool
    {
        public string Name => "designate_area";

        public string Description => "Designates mining, harvesting, hunting or deconstruction over a rect up to 40x40 cells. Deconstruct previews unless dry_run is false.";

        public object ParametersSchema => new
        {
            type = "object",
            properties = new
            {
                kind = new
                {
                    type = "string",
                    description = "Designation kind",
                    @enum = new[] { "mine", "harvest", "hunt", "deconstruct", "roof", "slaughter" }
                },
                rect = new
                {
                    type = "object",
                    description = "Bounding rect",
                    properties = new
                    {
                        x1 = new { type = "integer" },
                        z1 = new { type = "integer" },
                        x2 = new { type = "integer" },
                        z2 = new { type = "integer" }
                    },
                    required = new[] { "x1", "z1", "x2", "z2" }
                },
                dry_run = new
                {
                    type = "boolean",
                    description = "Default preview for deconstruct"
                }
            },
            required = new[] { "kind", "rect" }
        };

        public async Task<string> Execute(JObject args)
        {
            string extraErr = ToolArgs.RejectExtra(args, "kind", "rect", "dry_run", "x1", "z1", "x2", "z2");
            if (extraErr != null)
            {
                return JsonConvert.SerializeObject(new { error = extraErr });
            }

            string kind = args?["kind"]?.Value<string>();
            if (string.IsNullOrWhiteSpace(kind))
            {
                return JsonConvert.SerializeObject(new { error = "kind is required; allowed: mine, harvest, hunt, deconstruct, roof, slaughter" });
            }

            string lowerKind = kind.ToLowerInvariant();
            if (lowerKind != "mine" && lowerKind != "harvest" && lowerKind != "hunt" && lowerKind != "deconstruct" && lowerKind != "roof" && lowerKind != "slaughter")
            {
                return JsonConvert.SerializeObject(new { error = $"unknown kind '{kind}'; allowed: mine, harvest, hunt, deconstruct, roof, slaughter" });
            }

            string rectErr = DesignateAreaOps.ValidateRectArgs(args, out int minX, out int minZ, out int maxX, out int maxZ);
            if (rectErr != null)
            {
                return JsonConvert.SerializeObject(new { error = rectErr });
            }

            bool dryRunDefault = (lowerKind == "deconstruct");
            bool dryRun = ToolArgs.GetBool(args, "dry_run", dryRunDefault);

            await MainThreadDispatcher.EnsureGameLoadedAsync().ConfigureAwait(false);
            return await MainThreadDispatcher.EnqueueAsync(() =>
            {
                var map = Find.CurrentMap;
                if (map == null)
                {
                    return JsonConvert.SerializeObject(new { error = "no map" });
                }

                if (lowerKind == "slaughter")
                {
                    int slaughterDesignated = 0;
                    int slaughterWouldDesignate = 0;
                    int slaughterSkippedAlready = 0;
                    int slaughterSkippedNotPlayer = 0;
                    var slaughterTargetNames = new List<string>();

                    var pawns = map.mapPawns.AllPawnsSpawned;
                    if (pawns != null)
                    {
                        for (int i = 0; i < pawns.Count; i++)
                        {
                            var p = pawns[i];
                            if (p == null)
                            {
                                continue;
                            }

                            bool inBounds = p.Position.InBounds(map) &&
                                            p.Position.x >= minX && p.Position.x <= maxX &&
                                            p.Position.z >= minZ && p.Position.z <= maxZ;
                            bool isPlayer = p.Faction == Faction.OfPlayer;
                            bool isAnimal = p.RaceProps != null && p.RaceProps.Animal;
                            bool isHumanlike = p.RaceProps != null && p.RaceProps.Humanlike;
                            bool drafted = p.Drafted;
                            bool alreadyDesignated = map.designationManager.DesignationOn(p, DesignationDefOf.Slaughter) != null;

                            var status = SlaughterDesignationOps.Classify(inBounds, isPlayer, isAnimal, isHumanlike, drafted, alreadyDesignated);
                            if (status == SlaughterTargetStatus.Eligible)
                            {
                                if (slaughterTargetNames.Count < 10)
                                {
                                    slaughterTargetNames.Add(!string.IsNullOrEmpty(p.LabelShort) ? p.LabelShort : (p.def != null ? p.def.defName : "pawn"));
                                }

                                if (dryRun)
                                {
                                    slaughterWouldDesignate++;
                                }
                                else
                                {
                                    map.designationManager.AddDesignation(new Designation(p, DesignationDefOf.Slaughter));
                                    if (map.designationManager.DesignationOn(p, DesignationDefOf.Slaughter) != null)
                                    {
                                        slaughterDesignated++;
                                    }
                                }
                            }
                            else if (inBounds)
                            {
                                if (status == SlaughterTargetStatus.SkipAlreadyDesignated)
                                {
                                    slaughterSkippedAlready++;
                                }
                                else if (status == SlaughterTargetStatus.SkipNotPlayer)
                                {
                                    slaughterSkippedNotPlayer++;
                                }
                            }
                        }
                    }

                    var slaughterResp = new JObject
                    {
                        ["kind"] = "slaughter",
                        ["designated"] = dryRun ? 0 : slaughterDesignated,
                        ["skipped_already_designated"] = slaughterSkippedAlready,
                        ["skipped_already"] = slaughterSkippedAlready,
                        ["skipped_not_player"] = slaughterSkippedNotPlayer,
                        ["dry_run"] = dryRun,
                        ["target_names"] = JArray.FromObject(slaughterTargetNames),
                        ["rect"] = JObject.FromObject(new { min_x = minX, min_z = minZ, max_x = maxX, max_z = maxZ }),
                        ["hint"] = SlaughterDesignationOps.ButcherCorpseHint
                    };
                    if (dryRun)
                    {
                        slaughterResp["would_designate"] = slaughterWouldDesignate;
                    }
                    return slaughterResp.ToString(Formatting.None);
                }

                bool huntingReady = false;
                int colonistsWithWeapon = 0;
                if (lowerKind == "hunt")
                {
                    var freeColonists = map.mapPawns.FreeColonists;
                    int colonistCount = freeColonists != null ? freeColonists.Count : 0;
                    for (int i = 0; i < colonistCount; i++)
                    {
                        var colonist = freeColonists[i];
                        if (colonist != null && WorkGiver_HunterHunt.HasHuntingWeapon(colonist))
                        {
                            colonistsWithWeapon++;
                        }
                    }
                    huntingReady = HuntingReadinessOps.IsReady(colonistCount, colonistsWithWeapon);
                }

                Area_BuildRoof area = null;
                if (lowerKind == "roof")
                {
                    area = map.areaManager.BuildRoof;
                    if (area == null)
                    {
                        return JsonConvert.SerializeObject(new { error = "build-roof area unavailable" });
                    }
                }

                int designated = 0;
                int wouldDesignate = 0;
                int skippedNoTarget = 0;
                int skippedAlready = 0;
                int skippedOutOfBounds = 0;
                int skippedFogged = 0;
                int skippedRoofed = 0;
                int noRoofHolder = 0;
                var targetNames = new List<string>();

                var visitedBuildings = new HashSet<Building>();
                var visitedPawns = new HashSet<Pawn>();

                for (int z = minZ; z <= maxZ; z++)
                {
                    for (int x = minX; x <= maxX; x++)
                    {
                        var cell = new IntVec3(x, 0, z);
                        if (!cell.InBounds(map))
                        {
                            if (lowerKind == "roof")
                            {
                                skippedOutOfBounds++;
                            }
                            continue; // clip out-of-bounds cells
                        }

                        if (lowerKind == "roof")
                        {
                            bool fogged = cell.Fogged(map);
                            bool areaFlagSet = area[cell];
                            bool roofed = map.roofGrid.Roofed(cell);
                            bool roofHolderNearby = RoofCollapseUtility.WithinRangeOfRoofHolder(cell, map);

                            var status = RoofDesignationOps.ClassifyCell(true, fogged, areaFlagSet, roofed);
                            switch (status)
                            {
                                case RoofCellStatus.Eligible:
                                    if (!roofHolderNearby)
                                    {
                                        noRoofHolder++;
                                    }
                                    if (dryRun)
                                    {
                                        wouldDesignate++;
                                    }
                                    else
                                    {
                                        area[cell] = true;
                                        if (area[cell])
                                        {
                                            designated++;
                                        }
                                    }
                                    break;
                                case RoofCellStatus.AlreadyFlagged:
                                    skippedAlready++;
                                    break;
                                case RoofCellStatus.Fogged:
                                    skippedFogged++;
                                    break;
                                case RoofCellStatus.AlreadyRoofed:
                                    skippedRoofed++;
                                    break;
                            }
                            continue;
                        }

                        var thingList = cell.GetThingList(map);

                        switch (lowerKind)
                        {
                            case "mine":
                            {
                                Thing mineable = null;
                                if (thingList != null)
                                {
                                    for (int i = 0; i < thingList.Count; i++)
                                    {
                                        var t = thingList[i];
                                        if (t != null && t.def != null && t.def.mineable)
                                        {
                                            mineable = t;
                                            break;
                                        }
                                    }
                                }

                                if (mineable == null)
                                {
                                    skippedNoTarget++;
                                }
                                else if (map.designationManager.DesignationAt(cell, DesignationDefOf.Mine) != null)
                                {
                                    skippedAlready++;
                                }
                                else
                                {
                                    if (targetNames.Count < 10)
                                    {
                                        targetNames.Add(!string.IsNullOrEmpty(mineable.LabelShort) ? mineable.LabelShort : mineable.def.defName);
                                    }

                                    if (dryRun)
                                    {
                                        wouldDesignate++;
                                    }
                                    else
                                    {
                                        map.designationManager.AddDesignation(new Designation(cell, DesignationDefOf.Mine));
                                        designated++;
                                    }
                                }
                                break;
                            }

                            case "harvest":
                            {
                                Plant harvestPlant = null;
                                if (thingList != null)
                                {
                                    for (int i = 0; i < thingList.Count; i++)
                                    {
                                        if (thingList[i] is Plant p && p.def.plant != null && p.HarvestableNow)
                                        {
                                            harvestPlant = p;
                                            break;
                                        }
                                    }
                                }

                                if (harvestPlant == null)
                                {
                                    skippedNoTarget++;
                                }
                                else if (map.designationManager.DesignationOn(harvestPlant, DesignationDefOf.HarvestPlant) != null)
                                {
                                    skippedAlready++;
                                }
                                else
                                {
                                    if (targetNames.Count < 10)
                                    {
                                        targetNames.Add(!string.IsNullOrEmpty(harvestPlant.LabelShort) ? harvestPlant.LabelShort : harvestPlant.def.defName);
                                    }

                                    if (dryRun)
                                    {
                                        wouldDesignate++;
                                    }
                                    else
                                    {
                                        map.designationManager.AddDesignation(new Designation(harvestPlant, DesignationDefOf.HarvestPlant));
                                        designated++;
                                    }
                                }
                                break;
                            }

                            case "hunt":
                            {
                                Pawn huntPawn = null;
                                bool alreadyHunt = false;

                                if (thingList != null)
                                {
                                    for (int i = 0; i < thingList.Count; i++)
                                    {
                                        if (thingList[i] is Pawn p && p.AnimalOrWildMan() && !p.IsPrisonerInPrisonCell() &&
                                            (p.Faction == null || !p.Faction.def.humanlikeFaction))
                                        {
                                            if (visitedPawns.Contains(p))
                                            {
                                                continue;
                                            }

                                            if (map.designationManager.DesignationOn(p, DesignationDefOf.Hunt) != null)
                                            {
                                                alreadyHunt = true;
                                                visitedPawns.Add(p);
                                                break;
                                            }

                                            huntPawn = p;
                                            visitedPawns.Add(p);
                                            break;
                                        }
                                    }
                                }

                                if (huntPawn != null)
                                {
                                    if (targetNames.Count < 10)
                                    {
                                        targetNames.Add(!string.IsNullOrEmpty(huntPawn.LabelShort) ? huntPawn.LabelShort : huntPawn.def.defName);
                                    }

                                    if (dryRun)
                                    {
                                        wouldDesignate++;
                                    }
                                    else
                                    {
                                        map.designationManager.AddDesignation(new Designation(huntPawn, DesignationDefOf.Hunt));
                                        designated++;
                                    }
                                }
                                else if (alreadyHunt)
                                {
                                    skippedAlready++;
                                }
                                else
                                {
                                    skippedNoTarget++;
                                }
                                break;
                            }

                            case "deconstruct":
                            {
                                Building targetBuilding = null;
                                bool alreadyDeconstruct = false;
                                bool multiCellVisited = false;

                                if (thingList != null)
                                {
                                    for (int i = 0; i < thingList.Count; i++)
                                    {
                                        if (thingList[i] is Building b && b.def.category == ThingCategory.Building)
                                        {
                                            if (visitedBuildings.Contains(b))
                                            {
                                                multiCellVisited = true;
                                                break;
                                            }

                                            if (map.designationManager.DesignationOn(b, DesignationDefOf.Deconstruct) != null ||
                                                map.designationManager.DesignationOn(b, DesignationDefOf.Uninstall) != null)
                                            {
                                                alreadyDeconstruct = true;
                                                visitedBuildings.Add(b);
                                                break;
                                            }

                                            if (b.DeconstructibleBy(Faction.OfPlayer).Accepted)
                                            {
                                                targetBuilding = b;
                                                visitedBuildings.Add(b);
                                                break;
                                            }
                                        }
                                    }
                                }

                                if (multiCellVisited)
                                {
                                    // Cell belongs to an already processed multi-cell building; do not re-count
                                    break;
                                }

                                if (targetBuilding != null)
                                {
                                    if (targetNames.Count < 10)
                                    {
                                        targetNames.Add(!string.IsNullOrEmpty(targetBuilding.LabelShort) ? targetBuilding.LabelShort : targetBuilding.def.defName);
                                    }

                                    if (dryRun)
                                    {
                                        wouldDesignate++;
                                    }
                                    else
                                    {
                                        map.designationManager.AddDesignation(new Designation(targetBuilding, DesignationDefOf.Deconstruct));
                                        designated++;
                                    }
                                }
                                else if (alreadyDeconstruct)
                                {
                                    skippedAlready++;
                                }
                                else
                                {
                                    skippedNoTarget++;
                                }
                                break;
                            }
                        }
                    }
                }

                if (lowerKind == "roof")
                {
                    int activeCells = area.TrueCount;
                    string note = RoofDesignationOps.RoofHolderWarning(noRoofHolder);

                    var resp = new JObject
                    {
                        ["kind"] = "roof",
                        ["designated"] = dryRun ? 0 : designated,
                        ["skipped_already"] = skippedAlready,
                        ["skipped_out_of_bounds"] = skippedOutOfBounds,
                        ["skipped_fogged"] = skippedFogged,
                        ["skipped_roofed"] = skippedRoofed,
                        ["no_roof_holder"] = noRoofHolder,
                        ["dry_run"] = dryRun,
                        ["area_true_count"] = activeCells,
                        ["active_cells"] = activeCells,
                        ["rect"] = JObject.FromObject(new { min_x = minX, min_z = minZ, max_x = maxX, max_z = maxZ })
                    };
                    if (dryRun)
                    {
                        resp["would_designate"] = wouldDesignate;
                    }
                    if (note != null)
                    {
                        resp["note"] = note;
                    }
                    return resp.ToString(Formatting.None);
                }

                if (lowerKind == "hunt")
                {
                    var resp = new JObject
                    {
                        ["kind"] = "hunt",
                        ["designated"] = dryRun ? 0 : designated,
                        ["skipped_no_target"] = skippedNoTarget,
                        ["skipped_already"] = skippedAlready,
                        ["hunting_ready"] = huntingReady,
                        ["colonists_with_hunting_weapon"] = colonistsWithWeapon,
                        ["dry_run"] = dryRun,
                        ["target_names"] = JArray.FromObject(targetNames),
                        ["rect"] = JObject.FromObject(new { min_x = minX, min_z = minZ, max_x = maxX, max_z = maxZ })
                    };
                    if (dryRun)
                    {
                        resp["would_designate"] = wouldDesignate;
                    }
                    if (!huntingReady)
                    {
                        resp["note"] = HuntingReadinessOps.NotReadyNote;
                    }
                    return resp.ToString(Formatting.None);
                }

                if (dryRun)
                {
                    return JsonConvert.SerializeObject(new
                    {
                        kind = lowerKind,
                        designated = 0,
                        would_designate = wouldDesignate,
                        skipped_no_target = skippedNoTarget,
                        skipped_already = skippedAlready,
                        dry_run = true,
                        target_names = targetNames,
                        rect = new { min_x = minX, min_z = minZ, max_x = maxX, max_z = maxZ }
                    });
                }

                return JsonConvert.SerializeObject(new
                {
                    kind = lowerKind,
                    designated = designated,
                    skipped_no_target = skippedNoTarget,
                    skipped_already = skippedAlready,
                    dry_run = false,
                    target_names = targetNames,
                    rect = new { min_x = minX, min_z = minZ, max_x = maxX, max_z = maxZ }
                });
            }).ConfigureAwait(false);
        }
    }
}
