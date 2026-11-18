using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RimAssistant.Agent;
using RimAssistant.Construction;
using RimAssistant.Core;
using RimWorld;
using Verse;

namespace RimAssistant.Tools
{
    /// <summary>
    /// Unified stateless farming overview: colony capacity, climate/growing season,
    /// existing growing zones with blocker &amp; yield estimates, and top fertile soil patches.
    /// </summary>
    public class GetFarmingOverviewTool : ITool
    {
        public string Name => "get_farming_overview";

        public string Description => "Farming overview: skill, food, season, zones with yield/blockers, fertile patches.";

        public object ParametersSchema => new
        {
            type = "object",
            properties = new
            {
                search_radius = new
                {
                    type = "integer",
                    description = "Scan radius 1..40",
                    @default = 40
                }
            }
        };

        public async Task<string> Execute(JObject args)
        {
            string extraErr = ToolArgs.RejectExtra(args, "search_radius");
            if (extraErr != null)
            {
                return JsonConvert.SerializeObject(new { error = extraErr });
            }

            int searchRadius = ToolArgs.GetInt(args, "search_radius", FarmingOps.MaxSearchRadius, 1, FarmingOps.MaxSearchRadius);

            await MainThreadDispatcher.EnsureGameLoadedAsync().ConfigureAwait(false);
            return await MainThreadDispatcher.EnqueueAsync(() =>
            {
                var map = Find.CurrentMap;
                if (map == null)
                {
                    return JsonConvert.SerializeObject(new { error = "no map" });
                }

                var colonists = map.mapPawns?.FreeColonists;
                int colonistCount = colonists?.Count ?? 0;
                int maxPlantsSkill = FarmingWorldHelper.GetMaxColonyGrowSkill(map);

                float totalNutrition = map.resourceCounter?.TotalHumanEdibleNutrition ?? 0f;
                double dailyConsumption = Math.Max(1.0, 0.75 * colonistCount);
                double foodDays = Math.Round(totalNutrition / dailyConsumption, 1);

                float outdoorTemp = map.mapTemperature != null ? map.mapTemperature.OutdoorTemp : 21f;
                float seasonalTemp = map.mapTemperature != null ? map.mapTemperature.SeasonalTemp : 21f;
                var season = GenLocalDate.Season(map);
                int growingPeriodDays = GenTemperature.TwelfthsInAverageTemperatureRange(map.Tile, 6f, 42f).Count * 5;
                int recommendedCells = FarmingOps.RecommendCells(colonistCount, growingPeriodDays);

                bool frostRisk = outdoorTemp < 6f || (seasonalTemp - TemperatureTuning.DailyTempVariationAmplitude) < 2f;
                bool heatRisk = outdoorTemp > 38f || (seasonalTemp + TemperatureTuning.DailyTempVariationAmplitude) > 42f;

                var sunLampCells = FarmingWorldHelper.CollectSunLampCells(map, requirePoweredNow: false);
                var sunLampPoweredCells = FarmingWorldHelper.CollectSunLampCells(map, requirePoweredNow: true);
                int hour = GenLocalDate.HourInteger(map);
                bool dayGrowthWindow = hour >= 6 && hour < 19;

                var growingZones = new List<Zone_Growing>();
                var allFarmCells = new List<(int X, int Z)>();
                if (map.zoneManager?.AllZones != null)
                {
                    foreach (var z in map.zoneManager.AllZones)
                    {
                        if (z is Zone_Growing zg)
                        {
                            growingZones.Add(zg);
                            if (zg.Cells != null)
                            {
                                foreach (var cell in zg.Cells)
                                {
                                    allFarmCells.Add((cell.x, cell.z));
                                }
                            }
                        }
                    }
                }

                var plantsByZone = new Dictionary<int, List<Plant>>();
                foreach (var zg in growingZones)
                {
                    plantsByZone[zg.ID] = new List<Plant>();
                }

                if (map.listerThings?.AllThings != null)
                {
                    foreach (var t in map.listerThings.AllThings)
                    {
                        if (t is Plant p && p.Spawned)
                        {
                            if (map.zoneManager?.ZoneAt(p.Position) is Zone_Growing zg &&
                                plantsByZone.TryGetValue(zg.ID, out var list))
                            {
                                list.Add(p);
                            }
                        }
                    }
                }

                var zoneDtos = new List<object>();
                double totalDailyNutrition = 0.0;

                foreach (var zg in growingZones)
                {
                    var zonePlants = plantsByZone[zg.ID];
                    int readyCount = 0;
                    int growingCount = 0;
                    bool hasBlight = false;
                    Plant firstPlant = null;

                    for (int i = 0; i < zonePlants.Count; i++)
                    {
                        var p = zonePlants[i];
                        if (firstPlant == null) firstPlant = p;
                        if (p.Blighted) hasBlight = true;
                        if (p.HarvestableNow) readyCount++;
                        else growingCount++;
                    }

                    double avgFert = 0.0;
                    int roofedCount = 0;
                    int lampCoveredCount = 0;
                    int cellCount = zg.CellCount;

                    if (zg.Cells != null && zg.Cells.Count > 0)
                    {
                        double sumFert = 0.0;
                        for (int i = 0; i < zg.Cells.Count; i++)
                        {
                            var c = zg.Cells[i];
                            sumFert += map.fertilityGrid.FertilityAt(c);
                            if (c.Roofed(map))
                            {
                                roofedCount++;
                            }
                            if (sunLampCells.Contains(c))
                            {
                                lampCoveredCount++;
                            }
                        }
                        avgFert = Math.Round(sumFert / zg.Cells.Count, 2);
                    }

                    var cropDef = zg.GetPlantDefToGrow();
                    bool isCavePlant = cropDef?.plant != null && (cropDef.plant.cavePlant || cropDef.plant.diesToLight);
                    float zoneTemp = FarmingWorldHelper.GetZoneTemperature(zg, map);

                    bool roofedWithoutLamp = cellCount > 0 && (roofedCount == cellCount) && lampCoveredCount == 0;
                    if (!isCavePlant && dayGrowthWindow && cellCount > 0 && roofedCount == cellCount && sunLampPoweredCells.Count == 0 && lampCoveredCount > 0)
                    {
                        roofedWithoutLamp = true;
                    }
                    bool exposedToLightForCave = cellCount > 0 && (roofedCount < cellCount || lampCoveredCount > 0 || (firstPlant != null && firstPlant.DyingBecauseExposedToLight));

                    string blocker = FarmingOps.DiagnoseZoneBlocker(new FarmingOps.ZoneBlockerInput
                    {
                        HasBlight = hasBlight,
                        MaxColonyGrowSkill = maxPlantsSkill,
                        CropSowMinSkill = cropDef?.plant?.sowMinSkill ?? 0,
                        HasPlants = firstPlant != null,
                        GrowthRate = firstPlant?.GrowthRate ?? 0f,
                        GrowthRateFactorTemp = firstPlant?.GrowthRateFactor_Temperature ?? 1f,
                        GrowthRateFactorLight = firstPlant?.GrowthRateFactor_Light ?? 1f,
                        GrowthRateFactorFertility = firstPlant?.GrowthRateFactor_Fertility ?? 1f,
                        ZoneTemp = zoneTemp,
                        MinGrowthTemperature = cropDef?.plant?.minGrowthTemperature ?? 0f,
                        MaxGrowthTemperature = cropDef?.plant?.maxGrowthTemperature ?? 58f,
                        AvgFertility = avgFert,
                        FertilityMin = cropDef?.plant?.fertilityMin ?? 0.5f,
                        IsCavePlant = isCavePlant,
                        RoofedWithoutSunLamp = roofedWithoutLamp,
                        ExposedToLightForCavePlant = exposedToLightForCave
                    });

                    float harvestedNutrition = cropDef?.plant?.harvestedThingDef != null
                        ? cropDef.plant.harvestedThingDef.GetStatValueAbstract(StatDefOf.Nutrition)
                        : 0f;

                    var yieldEst = cropDef?.plant != null
                        ? FarmingOps.ComputeYieldEstimate(
                            cellCount,
                            avgFert,
                            cropDef.plant.growDays,
                            cropDef.plant.harvestYield,
                            cropDef.plant.fertilitySensitivity,
                            harvestedNutrition,
                            isCavePlant)
                        : new FarmingOps.YieldEstimate();

                    totalDailyNutrition += yieldEst.DailyNutrition;

                    zoneDtos.Add(new
                    {
                        zone_id = zg.ID,
                        label = zg.label ?? "",
                        crop_def = cropDef?.defName ?? "",
                        cells = cellCount,
                        avg_fertility = avgFert,
                        ready_count = readyCount,
                        growing_count = growingCount,
                        allow_sow = zg.allowSow,
                        blocker = blocker,
                        effective_rate = yieldEst.EffectiveRate,
                        real_grow_days = yieldEst.RealGrowDays,
                        daily_raw_yield = yieldEst.DailyRawYield,
                        daily_nutrition = yieldEst.DailyNutrition
                    });
                }

                var baseCenter = ConstructionWorldHelper.ResolveColonyCenter(map);
                var patches = FarmingOps.FindSoilPatches(
                    baseCenter.x,
                    baseCenter.z,
                    searchRadius,
                    (x, z) => new IntVec3(x, 0, z).InBounds(map),
                    (x, z) => map.fertilityGrid.FertilityAt(new IntVec3(x, 0, z)),
                    (x, z) =>
                    {
                        var c = new IntVec3(x, 0, z);
                        if (c.Fogged(map)) return false;
                        if (map.zoneManager?.ZoneAt(c) != null) return false;
                        var t = c.GetTerrain(map);
                        if (t == null || SiteTerrainSampler.ClassifyTerrainKind(map, c) == SiteCellKind.Water) return false;
                        if (c.GetEdifice(map) != null || FarmingWorldHelper.HasZoneIncompatibleThing(map, c)) return false;
                        if (c.Roofed(map) && !sunLampCells.Contains(c)) return false;
                        return true;
                    },
                    allFarmCells,
                    limit: 5);

                var patchDtos = patches.Select(p => new
                {
                    seed_x = p.SeedX,
                    seed_z = p.SeedZ,
                    soil_tier = p.SoilTier,
                    avg_fertility = p.AvgFertility,
                    available_cells = p.AvailableCells,
                    distance_to_base = p.DistanceToBase,
                    min_dist_to_existing_farm = p.MinDistToExistingFarm,
                    blight_isolated = p.BlightIsolated
                }).ToList();

                bool openFarmingViable = patches.Count > 0 && growingPeriodDays >= 10;
                string hint = null;
                if (!openFarmingViable)
                {
                    hint = growingPeriodDays < 10
                        ? "Short/zero outdoor growing season: use hunting/foraging (designate_area), or build a sun-lit greenhouse/hydroponics once power spare >= 3000W."
                        : "No fertile soil patches in range: consider foraging/hunting (designate_area) or hydroponics.";
                }

                // Budget large zone/patch lists within ToolPayloadBudget ceiling.
                const int zoneBudget = 2400;
                var zoneSlice = ToolPayloadBudget.SelectPrefix(
                    zoneDtos,
                    item => JsonConvert.SerializeObject(item),
                    zoneBudget);

                return JsonConvert.SerializeObject(new
                {
                    colony = new
                    {
                        colonists = colonistCount,
                        max_plants_skill = maxPlantsSkill,
                        food_days = foodDays,
                        daily_food_need_nutrition = Math.Round(dailyConsumption, 2),
                        estimated_farm_daily_nutrition = Math.Round(totalDailyNutrition, 2),
                        recommended_cells = recommendedCells
                    },
                    climate = new
                    {
                        outdoor_temp_c = Math.Round(outdoorTemp, 1),
                        seasonal_temp_c = Math.Round(seasonalTemp, 1),
                        season = season.ToString(),
                        growing_period_days = growingPeriodDays,
                        frost_risk = frostRisk,
                        heat_risk = heatRisk
                    },
                    zones = zoneSlice.Items,
                    zones_omitted = zoneSlice.Dropped,
                    patches = patchDtos,
                    open_farming_viable = openFarmingViable,
                    hint = hint
                });
            }).ConfigureAwait(false);
        }
    }
}
