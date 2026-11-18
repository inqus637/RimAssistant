using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RimAssistant.Core;
using RimWorld;
using Verse;
using Verse.AI;

namespace RimAssistant.Tools
{
    /// <summary>
    /// Tool to order a colonist pawn to perform an action ('goto', 'harvest', 'tend', 'deconstruct', 'build', 'rest_in_bed', 'equip', 'haul_to_stockpile')
    /// on a target point, thing, item, or stockpile on the current map.
    /// </summary>
    public class OrderPawnTool : ITool
    {
        public string Name => "order_pawn";

        public string Description => "Orders a colonist to do one of: goto, harvest, tend, deconstruct, build, rest_in_bed, equip, haul_to_stockpile. Takes game ticks to take effect.";

        public object ParametersSchema => new
        {
            type = "object",
            properties = new
            {
                pawn_id = new
                {
                    type = "integer",
                    description = "Pawn thingIDNumber"
                },
                kind = new
                {
                    type = "string",
                    description = "Pawn order kind",
                    @enum = new[] { "goto", "harvest", "tend", "deconstruct", "build", "rest_in_bed", "equip", "haul_to_stockpile" }
                },
                target_point = new
                {
                    type = "object",
                    description = "Target map cell",
                    properties = new
                    {
                        x = new { type = "integer" },
                        z = new { type = "integer" }
                    },
                    required = new[] { "x", "z" }
                },
                target_thing_id = new
                {
                    type = "integer",
                    description = "Target/patient thingIDNumber"
                },
                item_def = new
                {
                    type = "string",
                    description = "Item defName (equip)"
                },
                item_id = new
                {
                    type = "integer",
                    description = "Item thingIDNumber (equip/haul)"
                },
                zone_id = new
                {
                    type = "integer",
                    description = "Stockpile zone (haul)"
                }
            },
            required = new[] { "pawn_id", "kind" }
        };

        public async Task<string> Execute(JObject args)
        {
            string extraErr = ToolArgs.RejectExtra(args, "pawn_id", "kind", "target_point", "target_thing_id", "item_def", "item_id", "zone_id");
            if (extraErr != null)
            {
                return JsonConvert.SerializeObject(new { error = extraErr });
            }

            if (!ToolArgs.TryGetInt(args, "pawn_id", out int pawnId, out string pawnIdErr))
            {
                return JsonConvert.SerializeObject(new { error = pawnIdErr });
            }

            string rawKind = args["kind"]?.Value<string>();
            if (string.IsNullOrWhiteSpace(rawKind))
            {
                return JsonConvert.SerializeObject(new { error = "kind is required; allowed: goto, harvest, tend, deconstruct, build, rest_in_bed, equip, haul_to_stockpile" });
            }

            string kind = rawKind.Trim().ToLowerInvariant();
            if (kind != "goto" && kind != "harvest" && kind != "tend" && kind != "deconstruct" && kind != "build" &&
                kind != "rest_in_bed" && kind != "equip" && kind != "haul_to_stockpile")
            {
                return JsonConvert.SerializeObject(new { error = $"unknown kind '{rawKind}'; allowed: goto, harvest, tend, deconstruct, build, rest_in_bed, equip, haul_to_stockpile" });
            }

            bool hasPoint = args["target_point"] != null && args["target_point"].Type != JTokenType.Null;
            bool hasThingId = args["target_thing_id"] != null && args["target_thing_id"].Type != JTokenType.Null;
            bool hasItemDef = args["item_def"] != null && args["item_def"].Type != JTokenType.Null && !string.IsNullOrWhiteSpace(args["item_def"].Value<string>());
            bool hasItemId = args["item_id"] != null && args["item_id"].Type != JTokenType.Null;
            bool hasZoneId = args["zone_id"] != null && args["zone_id"].Type != JTokenType.Null;

            if (kind == "rest_in_bed")
            {
                if (hasPoint || hasThingId)
                {
                    return JsonConvert.SerializeObject(new { error = "rest_in_bed takes no target" });
                }
            }
            else if (kind == "equip")
            {
                if (hasPoint || hasThingId)
                {
                    return JsonConvert.SerializeObject(new { error = "equip does not use target_point / target_thing_id" });
                }
                if (hasItemDef == hasItemId)
                {
                    return JsonConvert.SerializeObject(new { error = "equip requires item_def or item_id (exactly one)" });
                }
            }
            else if (kind == "haul_to_stockpile")
            {
                if (hasPoint || hasThingId)
                {
                    return JsonConvert.SerializeObject(new { error = "haul_to_stockpile does not use target_point / target_thing_id" });
                }
                if (!hasItemId)
                {
                    return JsonConvert.SerializeObject(new { error = "haul_to_stockpile requires item_id" });
                }
            }
            else
            {
                if (hasPoint == hasThingId)
                {
                    return JsonConvert.SerializeObject(new { error = "provide exactly one of target_point / target_thing_id" });
                }

                if (kind == "goto" && hasThingId)
                {
                    return JsonConvert.SerializeObject(new { error = "goto requires target_point" });
                }
            }

            int pointX = 0, pointZ = 0;
            if (hasPoint)
            {
                if (!(args["target_point"] is JObject pointObj))
                {
                    return JsonConvert.SerializeObject(new { error = "target_point object with integer x and z is required" });
                }

                if (!ToolArgs.TryGetInt(pointObj, "x", out pointX, out string xErr))
                {
                    return JsonConvert.SerializeObject(new { error = xErr });
                }

                if (!ToolArgs.TryGetInt(pointObj, "z", out pointZ, out string zErr))
                {
                    return JsonConvert.SerializeObject(new { error = zErr });
                }
            }

            int targetThingId = 0;
            if (hasThingId)
            {
                if (!ToolArgs.TryGetInt(args, "target_thing_id", out targetThingId, out string targetThingIdErr))
                {
                    return JsonConvert.SerializeObject(new { error = targetThingIdErr });
                }
            }

            int itemId = 0;
            if (hasItemId)
            {
                if (!ToolArgs.TryGetInt(args, "item_id", out itemId, out string itemIdErr))
                {
                    return JsonConvert.SerializeObject(new { error = itemIdErr });
                }
            }

            string itemDef = null;
            if (hasItemDef)
            {
                itemDef = args["item_def"].Value<string>()?.Trim();
            }

            int? zoneId = null;
            if (hasZoneId)
            {
                if (!ToolArgs.TryGetInt(args, "zone_id", out int parsedZoneId, out string zoneIdErr))
                {
                    return JsonConvert.SerializeObject(new { error = zoneIdErr });
                }
                zoneId = parsedZoneId;
            }

            await MainThreadDispatcher.EnsureGameLoadedAsync().ConfigureAwait(false);
            return await MainThreadDispatcher.EnqueueAsync(() =>
            {
                var map = Find.CurrentMap;
                if (map == null)
                {
                    return JsonConvert.SerializeObject(new { error = "no map" });
                }

                var pawn = map.mapPawns?.AllPawnsSpawned?.FirstOrDefault(p => p != null && p.thingIDNumber == pawnId);
                if (pawn == null)
                {
                    return JsonConvert.SerializeObject(new { error = $"pawn {pawnId} not found" });
                }

                if (!pawn.IsColonist)
                {
                    return JsonConvert.SerializeObject(new { error = $"pawn {pawnId} is not a colonist" });
                }

                if (pawn.Downed || pawn.Dead)
                {
                    return JsonConvert.SerializeObject(new { error = $"pawn {pawnId} cannot take orders" });
                }

                if (kind == "rest_in_bed")
                {
                    Building_Bed bed = pawn.ownership?.OwnedBed;
                    if (bed != null && (bed.Map != map || bed.Destroyed || bed.Medical || bed.ForOwnerType != BedOwnerType.Colonist))
                    {
                        bed = null;
                    }

                    if (bed == null)
                    {
                        var bedThings = map.listerThings?.ThingsInGroup(ThingRequestGroup.Bed);
                        IEnumerable<Thing> allBeds = bedThings != null && bedThings.Count > 0
                            ? (IEnumerable<Thing>)bedThings
                            : map.listerThings?.AllThings;

                        var beds = allBeds?
                            .OfType<Building_Bed>()
                            .Where(b => b != null && !b.Destroyed && !b.Medical && b.ForOwnerType == BedOwnerType.Colonist && b.AnyUnoccupiedSleepingSlot)
                            .OrderByDescending(b => b.AnyUnownedSleepingSlot)
                            .ToList();

                        bed = beds?.FirstOrDefault();
                    }

                    if (bed == null)
                    {
                        string pName = !string.IsNullOrEmpty(pawn.LabelShort) ? pawn.LabelShort : pawn.Name?.ToStringShort ?? pawnId.ToString();
                        return JsonConvert.SerializeObject(new { error = $"no free bed available for pawn {pName}" });
                    }

                    if (!bed.IsOwner(pawn))
                    {
                        pawn.ownership?.ClaimBedIfNonMedical(bed);
                    }

                    Job restJob = JobMaker.MakeJob(JobDefOf.LayDown, bed);
                    bool restOk = pawn.jobs != null && pawn.jobs.TryTakeOrderedJob(restJob);
                    if (!restOk)
                    {
                        return JsonConvert.SerializeObject(new { error = $"pawn {pawnId} could not accept the order" });
                    }

                    return JsonConvert.SerializeObject(new
                    {
                        pawn_id = pawnId,
                        kind = kind,
                        job_def = restJob.def?.defName ?? "LayDown",
                        bed_id = bed.thingIDNumber,
                        bed_def = bed.def?.defName
                    });
                }

                if (kind == "equip")
                {
                    Thing equipThing;
                    if (hasItemId)
                    {
                        equipThing = map.listerThings?.AllThings?.FirstOrDefault(t => t != null && !t.Destroyed && t.thingIDNumber == itemId);
                        if (equipThing == null)
                        {
                            return JsonConvert.SerializeObject(new { error = $"thing {itemId} not found" });
                        }
                    }
                    else
                    {
                        var candidates = map.listerThings?.AllThings?
                            .Where(t => t != null && !t.Destroyed && t.def?.defName == itemDef && !t.IsForbidden(pawn))
                            .OrderByDescending(t => (t.def?.IsApparel ?? false) || (t.def?.IsWeapon ?? false))
                            .ToList();

                        equipThing = candidates?.FirstOrDefault();
                        if (equipThing == null)
                        {
                            return JsonConvert.SerializeObject(new { error = $"no item with def {itemDef} found on map" });
                        }
                    }

                    JobDef equipJobDef;
                    // Order matters: EquipmentUtility.CanEquip returns TRUE for apparel
                    // too (live run #22: Apparel_BasicShirt got an Equip job), so the
                    // apparel branch must be checked first.
                    if ((equipThing.def?.IsApparel ?? false) && ApparelUtility.HasPartsToWear(pawn, equipThing.def))
                    {
                        equipJobDef = JobDefOf.Wear;
                    }
                    else if (EquipmentUtility.CanEquip(equipThing, pawn))
                    {
                        equipJobDef = JobDefOf.Equip;
                    }
                    else
                    {
                        string pName = !string.IsNullOrEmpty(pawn.LabelShort) ? pawn.LabelShort : pawn.Name?.ToStringShort ?? pawnId.ToString();
                        return JsonConvert.SerializeObject(new { error = $"item {equipThing.def?.defName} cannot be equipped or worn by pawn {pName}" });
                    }

                    Job equipJob = JobMaker.MakeJob(equipJobDef, equipThing);
                    bool equipOk = pawn.jobs != null && pawn.jobs.TryTakeOrderedJob(equipJob);
                    if (!equipOk)
                    {
                        return JsonConvert.SerializeObject(new { error = $"pawn {pawnId} could not accept the order" });
                    }

                    return JsonConvert.SerializeObject(new
                    {
                        pawn_id = pawnId,
                        kind = kind,
                        job_def = equipJobDef.defName,
                        item_id = equipThing.thingIDNumber,
                        item_def = equipThing.def?.defName
                    });
                }

                if (kind == "haul_to_stockpile")
                {
                    Thing item = map.listerThings?.AllThings?.FirstOrDefault(t => t != null && !t.Destroyed && t.thingIDNumber == itemId);
                    if (item == null)
                    {
                        return JsonConvert.SerializeObject(new { error = $"thing {itemId} not found" });
                    }

                    if (item.def == null || !(item.def.EverHaulable || item.def.alwaysHaulable))
                    {
                        return JsonConvert.SerializeObject(new { error = $"thing {itemId} is not haulable" });
                    }

                    Zone_Stockpile targetStockpile = null;
                    if (zoneId.HasValue)
                    {
                        targetStockpile = map.zoneManager?.AllZones?.OfType<Zone_Stockpile>().FirstOrDefault(z => z.ID == zoneId.Value);
                        if (targetStockpile == null)
                        {
                            return JsonConvert.SerializeObject(new { error = $"stockpile zone {zoneId.Value} not found" });
                        }

                        if (!targetStockpile.Accepts(item) || (targetStockpile.settings != null && !targetStockpile.settings.AllowedToAccept(item)))
                        {
                            return JsonConvert.SerializeObject(new { error = $"item {item.def.defName} is not allowed in stockpile {zoneId.Value}" });
                        }
                    }

                    Job haulJob = HaulAIUtility.HaulToStorageJob(pawn, item, forced: true);

                    if (targetStockpile != null)
                    {
                        IntVec3 dest = (haulJob != null && haulJob.targetB.IsValid) ? haulJob.targetB.Cell : (haulJob != null && haulJob.targetA.IsValid ? haulJob.targetA.Cell : IntVec3.Invalid);
                        bool inTarget = dest.IsValid && (targetStockpile.ContainsCell(dest) || map.zoneManager.ZoneAt(dest) == targetStockpile);

                        if (!inTarget)
                        {
                            haulJob = null;
                            var cells = targetStockpile.Cells;
                            if (cells != null)
                            {
                                for (int i = 0; i < cells.Count; i++)
                                {
                                    if (StoreUtility.IsGoodStoreCell(cells[i], map, item, pawn, pawn.Faction))
                                    {
                                        haulJob = HaulAIUtility.HaulToCellStorageJob(pawn, item, cells[i], fitInStoreCell: false);
                                        if (haulJob != null) break;
                                    }
                                }
                            }
                        }

                        if (haulJob == null)
                        {
                            return JsonConvert.SerializeObject(new { error = $"no free cell in stockpile {zoneId.Value} for this item" });
                        }
                    }
                    else
                    {
                        if (haulJob == null)
                        {
                            return JsonConvert.SerializeObject(new { error = $"no free stockpile cell for item {item.def.defName}" });
                        }
                    }

                    bool haulOk = pawn.jobs != null && pawn.jobs.TryTakeOrderedJob(haulJob);
                    if (!haulOk)
                    {
                        return JsonConvert.SerializeObject(new { error = $"pawn {pawnId} could not accept the order" });
                    }

                    IntVec3 destCell = haulJob.targetB.IsValid ? haulJob.targetB.Cell : haulJob.targetA.Cell;
                    int? resolvedZoneId = targetStockpile?.ID;
                    if (!resolvedZoneId.HasValue && destCell.IsValid)
                    {
                        var zAtCell = map.zoneManager?.ZoneAt(destCell) as Zone_Stockpile;
                        if (zAtCell != null)
                        {
                            resolvedZoneId = zAtCell.ID;
                        }
                    }

                    var res = new JObject
                    {
                        ["pawn_id"] = pawnId,
                        ["kind"] = kind,
                        ["job_def"] = haulJob.def?.defName ?? "HaulToCell",
                        ["item_id"] = item.thingIDNumber,
                        ["destination"] = new JObject
                        {
                            ["x"] = destCell.x,
                            ["z"] = destCell.z
                        },
                        ["destination_cell"] = new JObject
                        {
                            ["x"] = destCell.x,
                            ["z"] = destCell.z
                        }
                    };
                    if (resolvedZoneId.HasValue)
                    {
                        res["zone_id"] = resolvedZoneId.Value;
                    }
                    return res.ToString(Formatting.None);
                }

                IntVec3 cell = IntVec3.Invalid;
                if (hasPoint)
                {
                    cell = new IntVec3(pointX, 0, pointZ);
                    if (!cell.InBounds(map))
                    {
                        return JsonConvert.SerializeObject(new { error = $"point ({pointX}, {pointZ}) out of map bounds" });
                    }
                }

                Thing targetThing = null;
                if (hasThingId)
                {
                    targetThing = map.listerThings?.AllThings?.FirstOrDefault(t => t != null && t.thingIDNumber == targetThingId);
                    if (targetThing == null)
                    {
                        targetThing = map.mapPawns?.AllPawnsSpawned?.FirstOrDefault(p => p != null && p.thingIDNumber == targetThingId);
                    }
                    if (targetThing == null)
                    {
                        return JsonConvert.SerializeObject(new { error = $"thing {targetThingId} not found" });
                    }
                }

                JobDef jobDef;
                LocalTargetInfo target;

                switch (kind)
                {
                    case "goto":
                        jobDef = JobDefOf.Goto;
                        target = cell;
                        break;

                    case "harvest":
                        jobDef = JobDefOf.HarvestDesignated;
                        if (hasThingId)
                        {
                            bool hasDes = map.designationManager.DesignationOn(targetThing, DesignationDefOf.HarvestPlant) != null ||
                                         map.designationManager.DesignationAt(targetThing.Position, DesignationDefOf.HarvestPlant) != null;
                            if (!hasDes)
                            {
                                return JsonConvert.SerializeObject(new { error = $"thing {targetThing.thingIDNumber} has no harvest designation" });
                            }
                            target = targetThing;
                        }
                        else
                        {
                            var thingList = cell.GetThingList(map);
                            var harvestThing = thingList?.FirstOrDefault(t => t != null && map.designationManager.DesignationOn(t, DesignationDefOf.HarvestPlant) != null);
                            if (harvestThing == null && map.designationManager.DesignationAt(cell, DesignationDefOf.HarvestPlant) != null)
                            {
                                harvestThing = cell.GetPlant(map) ?? thingList?.FirstOrDefault(t => t != null && t.def?.category == ThingCategory.Plant);
                            }
                            if (harvestThing == null)
                            {
                                var plant = cell.GetPlant(map) ?? thingList?.FirstOrDefault(t => t != null && t.def?.category == ThingCategory.Plant) ?? thingList?.FirstOrDefault();
                                if (plant != null)
                                {
                                    return JsonConvert.SerializeObject(new { error = $"thing {plant.thingIDNumber} has no harvest designation" });
                                }
                                return JsonConvert.SerializeObject(new { error = $"no harvestable thing at ({pointX}, {pointZ})" });
                            }
                            target = harvestThing;
                        }
                        break;

                    case "tend":
                        jobDef = JobDefOf.TendPatient;
                        Pawn patient;
                        if (hasThingId)
                        {
                            patient = targetThing as Pawn;
                            if (patient == null)
                            {
                                return JsonConvert.SerializeObject(new { error = $"thing {targetThing.thingIDNumber} is not a pawn" });
                            }
                        }
                        else
                        {
                            patient = cell.GetThingList(map)?.OfType<Pawn>().FirstOrDefault();
                            if (patient == null)
                            {
                                return JsonConvert.SerializeObject(new { error = $"no pawn at ({pointX}, {pointZ})" });
                            }
                        }

                        bool needsTreatment = (patient.health?.HasHediffsNeedingTend() ?? false) ||
                                              (patient.health?.hediffSet?.hediffs?.Any(h => h != null && h.TendableNow()) ?? false);
                        if (!needsTreatment)
                        {
                            return JsonConvert.SerializeObject(new { error = $"pawn {patient.thingIDNumber} needs no treatment" });
                        }
                        target = patient;
                        break;

                    case "deconstruct":
                        jobDef = JobDefOf.Deconstruct;
                        if (hasThingId)
                        {
                            bool hasDes = map.designationManager.DesignationOn(targetThing, DesignationDefOf.Deconstruct) != null ||
                                         map.designationManager.DesignationAt(targetThing.Position, DesignationDefOf.Deconstruct) != null;
                            if (!hasDes)
                            {
                                return JsonConvert.SerializeObject(new { error = $"thing {targetThing.thingIDNumber} has no deconstruct designation" });
                            }
                            target = targetThing;
                        }
                        else
                        {
                            var thingList = cell.GetThingList(map);
                            var deconstructThing = thingList?.FirstOrDefault(t => t != null && map.designationManager.DesignationOn(t, DesignationDefOf.Deconstruct) != null);
                            if (deconstructThing == null && map.designationManager.DesignationAt(cell, DesignationDefOf.Deconstruct) != null)
                            {
                                deconstructThing = cell.GetFirstBuilding(map) ?? thingList?.FirstOrDefault(t => t is Building);
                            }
                            if (deconstructThing == null)
                            {
                                var b = cell.GetFirstBuilding(map) ?? thingList?.FirstOrDefault(t => t is Building) ?? thingList?.FirstOrDefault();
                                if (b != null)
                                {
                                    return JsonConvert.SerializeObject(new { error = $"thing {b.thingIDNumber} has no deconstruct designation" });
                                }
                                return JsonConvert.SerializeObject(new { error = $"no deconstructible thing at ({pointX}, {pointZ})" });
                            }
                            target = deconstructThing;
                        }
                        break;

                    case "build":
                        jobDef = DefDatabase<JobDef>.GetNamedSilentFail("Build") ?? JobDefOf.FinishFrame;
                        if (hasThingId)
                        {
                            if (!(targetThing is Frame frame))
                            {
                                return JsonConvert.SerializeObject(new { error = $"thing {targetThing.thingIDNumber} is not a buildable frame" });
                            }
                            target = frame;
                        }
                        else
                        {
                            var thingList = cell.GetThingList(map);
                            var frame = thingList?.OfType<Frame>().FirstOrDefault();
                            if (frame == null)
                            {
                                var candidate = thingList?.FirstOrDefault();
                                if (candidate != null)
                                {
                                    return JsonConvert.SerializeObject(new { error = $"thing {candidate.thingIDNumber} is not a buildable frame" });
                                }
                                return JsonConvert.SerializeObject(new { error = $"no buildable frame at ({pointX}, {pointZ})" });
                            }
                            target = frame;
                        }
                        break;

                    default:
                        return JsonConvert.SerializeObject(new { error = $"unhandled kind '{kind}'" });
                }

                Job job = JobMaker.MakeJob(jobDef, target);
                bool ok = pawn.jobs != null && pawn.jobs.TryTakeOrderedJob(job);
                if (!ok)
                {
                    return JsonConvert.SerializeObject(new { error = $"pawn {pawnId} could not accept the order" });
                }

                object targetDto = hasPoint
                    ? (object)new { point = new { x = pointX, z = pointZ } }
                    : new { thing_id = targetThingId };

                return JsonConvert.SerializeObject(new
                {
                    pawn_id = pawnId,
                    kind = kind,
                    job_def = jobDef.defName,
                    target = targetDto
                });
            }).ConfigureAwait(false);
        }
    }
}
