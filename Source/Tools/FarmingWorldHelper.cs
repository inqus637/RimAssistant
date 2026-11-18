using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using RimAssistant.Construction;
using RimWorld;
using Verse;

namespace RimAssistant.Tools
{
    /// <summary>
    /// Shared Verse/RimWorld helpers for farming overview, BFS farm plot creation, and farm management.
    /// Stateless (no mutable static fields).
    /// </summary>
    public static class FarmingWorldHelper
    {
        public static HashSet<IntVec3> CollectSunLampCells(Map map, bool requirePoweredNow = false)
        {
            var result = new HashSet<IntVec3>();
            var sunLampDef = DefDatabase<ThingDef>.GetNamedSilentFail("SunLamp");
            var lamps = sunLampDef != null ? map?.listerBuildings?.AllBuildingsColonistOfDef(sunLampDef) : null;
            if (lamps == null)
            {
                return result;
            }

            foreach (var lamp in lamps)
            {
                if (lamp == null || !lamp.Spawned) continue;

                var flick = lamp.GetComp<CompFlickable>();
                if (flick != null && !flick.SwitchIsOn) continue;

                var power = lamp.GetComp<CompPowerTrader>();
                if (power != null)
                {
                    if (requirePoweredNow && !power.PowerOn) continue;
                    if (!power.PowerOn && power.PowerNet == null) continue;
                }

                var lampRoom = lamp.Position.GetRoom(map);
                foreach (var c in GenRadial.RadialCellsAround(lamp.Position, 5.8f, true))
                {
                    if (!c.InBounds(map)) continue;
                    if (lampRoom != null && c.GetRoom(map) != lampRoom) continue;
                    result.Add(c);
                }
            }

            return result;
        }

        public static int GetMaxColonyGrowSkill(Map map)
        {
            int maxSkill = 0;
            var colonists = map?.mapPawns?.FreeColonists;
            if (colonists == null)
            {
                return 0;
            }

            foreach (var p in colonists)
            {
                if (p == null || p.Dead || p.Downed) continue;
                if (p.WorkTypeIsDisabled(WorkTypeDefOf.Growing)) continue;

                int level = p.skills?.GetSkill(SkillDefOf.Plants)?.Level ?? 0;
                if (level > maxSkill)
                {
                    maxSkill = level;
                }
            }

            return maxSkill;
        }

        public static float GetZoneTemperature(Zone_Growing zone, Map map)
        {
            if (zone?.Cells != null && zone.Cells.Count > 0)
            {
                if (GenTemperature.TryGetTemperatureForCell(zone.Cells[0], map, out float cellTemp))
                {
                    return cellTemp;
                }
            }
            return map?.mapTemperature != null ? map.mapTemperature.OutdoorTemp : 21f;
        }

        public static string ValidateCropForMap(
            Map map,
            string rawCropDef,
            int maxColonySkill,
            out ThingDef cropDef)
        {
            cropDef = null;
            if (string.IsNullOrWhiteSpace(rawCropDef))
            {
                return JsonConvert.SerializeObject(new { error = "crop_def is required" });
            }

            string target = rawCropDef.Trim();
            cropDef = DefDatabase<ThingDef>.GetNamedSilentFail(target);
            if (cropDef == null)
            {
                var sowable = DefDatabase<ThingDef>.AllDefs
                    .Where(d => d != null && d.category == ThingCategory.Plant && d.plant != null && d.plant.Sowable)
                    .Select(d => d.defName);
                var suggestions = DefFuzzy.TopMatches(target, sowable, 3);
                return JsonConvert.SerializeObject(new
                {
                    error = $"unknown crop_def '{target}'",
                    did_you_mean = suggestions
                });
            }

            if (cropDef.category != ThingCategory.Plant || cropDef.plant == null || !cropDef.plant.Sowable)
            {
                return JsonConvert.SerializeObject(new
                {
                    error = $"'{cropDef.defName}' is not a sowable plant",
                    status = "not_sowable"
                });
            }

            if (cropDef.plant.sowTags == null || !cropDef.plant.sowTags.Contains("Ground"))
            {
                return JsonConvert.SerializeObject(new
                {
                    error = $"'{cropDef.defName}' cannot be sown in ground growing zones (missing 'Ground' sowTag)",
                    status = "invalid_sow_tag"
                });
            }

            if (!Command_SetPlantToGrow.IsPlantAvailable(cropDef, map))
            {
                var reqs = cropDef.plant.sowResearchPrerequisites?
                    .Where(r => r != null)
                    .Select(r => r.defName)
                    .ToList() ?? new List<string>();
                return JsonConvert.SerializeObject(new
                {
                    error = $"'{cropDef.defName}' is not available yet (missing research or precept prerequisite)",
                    status = "research_locked",
                    research_prerequisites = reqs
                });
            }

            int reqSkill = cropDef.plant.sowMinSkill;
            if (maxColonySkill < reqSkill)
            {
                return JsonConvert.SerializeObject(new
                {
                    error = $"no colonist can sow '{cropDef.defName}' (requires Plants {reqSkill}, colony max {maxColonySkill})",
                    status = "no_skilled_sower",
                    required_skill = reqSkill,
                    max_colony_skill = maxColonySkill
                });
            }

            return null;
        }

        public static bool HasZoneIncompatibleThing(Map map, IntVec3 cell)
        {
            var things = map?.thingGrid?.ThingsListAt(cell);
            if (things == null) return false;

            for (int i = 0; i < things.Count; i++)
            {
                var thing = things[i];
                if (thing?.def != null && !thing.def.CanOverlapZones)
                {
                    return true;
                }
            }

            return false;
        }

        public static bool IsCellEligibleForCrop(
            Map map,
            IntVec3 cell,
            ThingDef cropDef,
            bool allowRoofed,
            HashSet<IntVec3> sunLampCells,
            bool requireFreeZone = true)
        {
            if (map == null || cropDef?.plant == null) return false;
            if (!cell.InBounds(map) || cell.Fogged(map)) return false;

            if (requireFreeZone && map.zoneManager?.ZoneAt(cell) != null)
            {
                return false;
            }

            var terrain = cell.GetTerrain(map);
            if (terrain == null || SiteTerrainSampler.ClassifyTerrainKind(map, cell) == SiteCellKind.Water)
            {
                return false;
            }

            if (cell.GetEdifice(map) != null || HasZoneIncompatibleThing(map, cell))
            {
                return false;
            }

            float minFert = cropDef.plant.fertilityMin;
            if (map.fertilityGrid.FertilityAt(cell) < minFert)
            {
                return false;
            }

            bool roofed = cell.Roofed(map);
            if (roofed && cropDef.plant.interferesWithRoof)
            {
                return false;
            }

            if (cropDef.plant.cavePlant || cropDef.plant.diesToLight)
            {
                return roofed && (sunLampCells == null || !sunLampCells.Contains(cell));
            }

            return !roofed || allowRoofed || (sunLampCells != null && sunLampCells.Contains(cell));
        }

        public static int DesignateBlockingVegetationCut(Map map, IEnumerable<IntVec3> cells, ThingDef cropDef)
        {
            if (map?.designationManager == null || cells == null)
            {
                return 0;
            }

            int designated = 0;
            foreach (var cell in cells)
            {
                if (!cell.InBounds(map)) continue;
                var things = map.thingGrid.ThingsListAt(cell);
                if (things == null) continue;

                for (int i = 0; i < things.Count; i++)
                {
                    if (!(things[i] is Plant plant) || !plant.Spawned || plant.def?.plant == null) continue;
                    if (plant.def == cropDef) continue;

                    bool blocking = plant.def.plant.IsTree || plant.def.blockPlants;
                    if (!blocking) continue;

                    if (map.designationManager.DesignationOn(plant, DesignationDefOf.CutPlant) == null)
                    {
                        map.designationManager.AddDesignation(new Designation(plant, DesignationDefOf.CutPlant));
                        designated++;
                    }
                }
            }

            return designated;
        }
    }
}
