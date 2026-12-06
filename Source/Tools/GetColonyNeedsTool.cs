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
    /// Tool providing a compact overview of the 6 colony survival priorities
    /// (health, food, weapons, apparel, mood risk, housing/worktables) with
    /// sufficiency / anti-fixation signals alongside power and environment metrics.
    /// </summary>
    public class GetColonyNeedsTool : ITool
    {
        public string Name => "get_colony_needs";

        public string Description => "Colony survival priorities & stress: health, food, weapons, apparel, mood risk, housing, power, climate.";

        public object ParametersSchema => new
        {
            type = "object",
            properties = new { }
        };

        public async Task<string> Execute(JObject args)
        {
            string extraErr = ToolArgs.RejectExtra(args);
            if (extraErr != null)
            {
                return JsonConvert.SerializeObject(new { error = extraErr });
            }

            await MainThreadDispatcher.EnsureGameLoadedAsync().ConfigureAwait(false);
            return await MainThreadDispatcher.EnqueueAsync(() =>
            {
                var map = Find.CurrentMap;
                if (map == null)
                {
                    return JsonConvert.SerializeObject(new { error = "no map" });
                }

                NeedsSnapshot s = CollectNeedsSnapshot(map);
                ColonyPriorityInput priorityInput = s.PriorityInput;
                ColonyPriorityVerdict verdict = s.Verdict;
                PawnMetricsSnapshot pawnMetrics = s.PawnMetrics;
                BuildingMetricsSnapshot buildingMetrics = s.BuildingMetrics;

                int ticksGame = Find.TickManager?.TicksGame ?? 0;
                double day = Math.Round((double)ticksGame / 60000.0, 1);

                return JsonConvert.SerializeObject(new
                {
                    priority = new
                    {
                        top = verdict.TopPriority,
                        status = verdict.TopStatus,
                        reason = verdict.Reason,
                        sufficient = verdict.Sufficient,
                        stop_doing = verdict.StopDoing
                    },
                    health = new
                    {
                        wounded = pawnMetrics.Wounded,
                        downed_count = pawnMetrics.DownedCount,
                        sick_count = pawnMetrics.SickCount,
                        bleeding_count = pawnMetrics.BleedingCount,
                        thermal_ill_count = pawnMetrics.ThermalIllCount,
                        status = verdict.HealthStatus
                    },
                    food = new
                    {
                        nutrition_total = s.RoundedNutrition,
                        days_worth = s.RoundedDaysWorth,
                        starving = verdict.Starving,
                        low_food = verdict.LowFood,
                        farm_cells = s.FoodFarmCells,
                        recommended_cells = s.RecommendedCells,
                        farm_target_met = verdict.FarmTargetMet,
                        has_cook_bill = buildingMetrics.HasCookBill,
                        status = verdict.FoodStatus
                    },
                    weapons = new
                    {
                        capable = pawnMetrics.CapableFighters,
                        armed = pawnMetrics.ArmedCapable,
                        unarmed = pawnMetrics.UnarmedCapable,
                        ranged_armed = pawnMetrics.RangedArmed,
                        hunting_ready = priorityInput.HuntingReady,
                        loose_weapons = s.LooseWeapons,
                        forbidden_weapons = s.ForbiddenWeapons,
                        status = verdict.WeaponsStatus
                    },
                    apparel = new
                    {
                        cold_unprotected = pawnMetrics.ColdExposedNow,
                        heat_unprotected = pawnMetrics.HeatExposedNow,
                        cold_risk_season = pawnMetrics.ColdRiskSeason,
                        heat_risk_season = pawnMetrics.HeatRiskSeason,
                        naked = pawnMetrics.NakedCount,
                        tattered = pawnMetrics.TatteredCount,
                        loose_apparel = s.LooseApparel,
                        forbidden_apparel = s.ForbiddenApparel,
                        status = verdict.ApparelStatus
                    },
                    mood = new
                    {
                        mental_state_count = pawnMetrics.MentalStateCount,
                        extreme_risk = pawnMetrics.ExtremeBreakRisk,
                        major_risk = pawnMetrics.MajorBreakRisk,
                        minor_risk = pawnMetrics.MinorBreakRisk,
                        min_mood_pct = Math.Round(pawnMetrics.MinMoodPct),
                        worst_pawn_id = pawnMetrics.WorstMoodPawnId,
                        status = verdict.MoodStatus
                    },
                    housing = new
                    {
                        roofed_beds = buildingMetrics.RoofedBeds,
                        unroofed_beds = buildingMetrics.UnroofedBeds,
                        colonists = s.ColonistCount,
                        cold_bedrooms = buildingMetrics.ColdBedrooms,
                        hot_bedrooms = buildingMetrics.HotBedrooms,
                        has_dining = priorityInput.HasDining,
                        has_joy = buildingMetrics.HasJoy,
                        missing_tables = verdict.MissingTables,
                        status = verdict.HousingStatus
                    },
                    needs = new
                    {
                        hungriest = pawnMetrics.Hungriest,
                        exhausted = pawnMetrics.Exhausted
                    },
                    power = new
                    {
                        output = s.PowerOutput,
                        draw = s.PowerDraw,
                        deficit = s.PowerDeficit
                    },
                    threats = new
                    {
                        hostiles_count = s.HostilesCount,
                        mental_state_count = pawnMetrics.MentalStateCount
                    },
                    environment = new
                    {
                        outdoor_temp_c = s.RoundedTemp,
                        temp_day = s.RoundedTempDay,
                        temp_night = s.RoundedTempNight,
                        cold_danger = s.ColdDanger,
                        hot_danger = s.HotDanger
                    },
                    time = new
                    {
                        day = day
                    }
                });
            }).ConfigureAwait(false);
        }

        internal sealed class NeedsSnapshot
        {
            public ColonyPriorityInput PriorityInput;
            public ColonyPriorityVerdict Verdict;
            public double RoundedTemp;
            public double RoundedTempDay;
            public double RoundedTempNight;
            public bool ColdDanger;
            public bool HotDanger;
            public double RoundedNutrition;
            public double RoundedDaysWorth;
            public int FoodFarmCells;
            public int RecommendedCells;
            public double PowerOutput;
            public double PowerDraw;
            public bool PowerDeficit;
            public int HostilesCount;
            public int LooseWeapons;
            public int ForbiddenWeapons;
            public int LooseApparel;
            public int ForbiddenApparel;
            public int ColonistCount;
            public PawnMetricsSnapshot PawnMetrics;
            public BuildingMetricsSnapshot BuildingMetrics;
        }

        internal static NeedsSnapshot CollectNeedsSnapshot(Map map)
        {
            var freeColonists = map.mapPawns?.FreeColonists;
            int colonistCount = freeColonists?.Count ?? 0;

            float outdoorTemp = map.mapTemperature != null ? map.mapTemperature.OutdoorTemp : 21f;
            float seasonalTemp = map.mapTemperature != null ? map.mapTemperature.SeasonalTemp : 21f;
            float tempDay = seasonalTemp + TemperatureTuning.DailyTempVariationAmplitude;
            float tempNight = seasonalTemp - TemperatureTuning.DailyTempVariationAmplitude;
            double roundedTemp = Math.Round((double)outdoorTemp, 1);
            double roundedTempDay = Math.Round((double)tempDay, 1);
            double roundedTempNight = Math.Round((double)tempNight, 1);

            float totalNutrition = map.resourceCounter?.TotalHumanEdibleNutrition ?? 0f;
            double dailyConsumption = Math.Max(1.0, 0.75 * colonistCount);
            double roundedNutrition = Math.Round((double)totalNutrition, 1);
            double roundedDaysWorth = Math.Round(totalNutrition / dailyConsumption, 1);
            int growingPeriodDays = GenTemperature.TwelfthsInAverageTemperatureRange(map.Tile, 6f, 42f).Count * 5;
            int recommendedCells = FarmingOps.RecommendCells(colonistCount, growingPeriodDays);
            bool openFarmingViable = growingPeriodDays >= 10;
            int foodFarmCells = CountFoodFarmCells(map);

            ComputePower(map, out double powerOutput, out double powerDraw, out bool powerDeficit);
            int hostilesCount = CountHostiles(map);

            var pawnMetrics = CollectPawnMetrics(freeColonists, outdoorTemp, tempDay, tempNight);
            CountLooseGear(map, ThingRequestGroup.Weapon, t => t.def.IsWeapon, out int looseWeapons, out int forbiddenWeapons);
            CountLooseGear(map, ThingRequestGroup.Apparel, t => t.def.IsApparel, out int looseApparel, out int forbiddenApparel);
            var buildingMetrics = CollectBuildingMetrics(map);

            var priorityInput = new ColonyPriorityInput
            {
                Colonists = colonistCount,
                HostilesCount = hostilesCount,
                DownedCount = pawnMetrics.DownedCount,
                BleedingCount = pawnMetrics.BleedingCount,
                SickCount = pawnMetrics.SickCount,
                WoundedCount = pawnMetrics.WoundedCount,
                ThermalIllCount = pawnMetrics.ThermalIllCount,
                DaysWorth = roundedDaysWorth,
                HungryPawnCount = pawnMetrics.HungryPawnCount,
                FoodFarmCells = foodFarmCells,
                RecommendedFarmCells = recommendedCells,
                OpenFarmingViable = openFarmingViable,
                HasCookTable = buildingMetrics.HasCookTable,
                HasCookBill = buildingMetrics.HasCookBill,
                HasButcher = buildingMetrics.HasButcher,
                CapableFighters = pawnMetrics.CapableFighters,
                ArmedCapable = pawnMetrics.ArmedCapable,
                UnarmedCapable = pawnMetrics.UnarmedCapable,
                RangedArmed = pawnMetrics.RangedArmed,
                HuntingReady = HuntingReadinessOps.IsReady(colonistCount, pawnMetrics.HuntersWithWeapon),
                LooseWeapons = looseWeapons,
                ForbiddenWeapons = forbiddenWeapons,
                ColdExposedNow = pawnMetrics.ColdExposedNow,
                HeatExposedNow = pawnMetrics.HeatExposedNow,
                ColdRiskSeason = pawnMetrics.ColdRiskSeason,
                HeatRiskSeason = pawnMetrics.HeatRiskSeason,
                NakedCount = pawnMetrics.NakedCount,
                TatteredCount = pawnMetrics.TatteredCount,
                LooseApparel = looseApparel,
                ForbiddenApparel = forbiddenApparel,
                HasTailor = buildingMetrics.HasTailor,
                MentalStateCount = pawnMetrics.MentalStateCount,
                ExtremeBreakRisk = pawnMetrics.ExtremeBreakRisk,
                MajorBreakRisk = pawnMetrics.MajorBreakRisk,
                MinorBreakRisk = pawnMetrics.MinorBreakRisk,
                MinMoodPct = pawnMetrics.MinMoodPct,
                WorstMoodPawnId = pawnMetrics.WorstMoodPawnId,
                RoofedBeds = buildingMetrics.RoofedBeds,
                UnroofedBeds = buildingMetrics.UnroofedBeds,
                ColdBedrooms = buildingMetrics.ColdBedrooms,
                HotBedrooms = buildingMetrics.HotBedrooms,
                HasDining = buildingMetrics.HasTable && buildingMetrics.HasChair,
                HasJoy = buildingMetrics.HasJoy,
                HasCraftWeaponTable = buildingMetrics.HasCraftWeaponTable,
                HasResearchBench = buildingMetrics.HasResearchBench
            };

            return new NeedsSnapshot
            {
                PriorityInput = priorityInput,
                Verdict = ColonyPriorityOps.Evaluate(priorityInput),
                RoundedTemp = roundedTemp,
                RoundedTempDay = roundedTempDay,
                RoundedTempNight = roundedTempNight,
                ColdDanger = roundedTemp < 5.0,
                HotDanger = roundedTemp > 35.0,
                RoundedNutrition = roundedNutrition,
                RoundedDaysWorth = roundedDaysWorth,
                FoodFarmCells = foodFarmCells,
                RecommendedCells = recommendedCells,
                PowerOutput = powerOutput,
                PowerDraw = powerDraw,
                PowerDeficit = powerDeficit,
                HostilesCount = hostilesCount,
                LooseWeapons = looseWeapons,
                ForbiddenWeapons = forbiddenWeapons,
                LooseApparel = looseApparel,
                ForbiddenApparel = forbiddenApparel,
                ColonistCount = colonistCount,
                PawnMetrics = pawnMetrics,
                BuildingMetrics = buildingMetrics
            };
        }

        internal sealed class PawnMetricsSnapshot
        {
            public List<object> Wounded = new List<object>();
            public int DownedCount;
            public int SickCount;
            public int BleedingCount;
            public int WoundedCount;
            public int ThermalIllCount;
            public int HungryPawnCount;
            public object Hungriest;
            public object Exhausted;
            public int CapableFighters;
            public int ArmedCapable;
            public int UnarmedCapable;
            public int RangedArmed;
            public int HuntersWithWeapon;
            public int ColdExposedNow;
            public int HeatExposedNow;
            public int ColdRiskSeason;
            public int HeatRiskSeason;
            public int NakedCount;
            public int TatteredCount;
            public int MentalStateCount;
            public int ExtremeBreakRisk;
            public int MajorBreakRisk;
            public int MinorBreakRisk;
            public double MinMoodPct = 100.0;
            public int? WorstMoodPawnId;
        }

        private static PawnMetricsSnapshot CollectPawnMetrics(
            IReadOnlyList<Pawn> freeColonists,
            float outdoorTemp,
            float tempDay,
            float tempNight)
        {
            var snap = new PawnMetricsSnapshot();
            if (freeColonists == null || freeColonists.Count == 0)
            {
                return snap;
            }

            var woundedList = new List<(Pawn pawn, double health)>();
            Pawn minFoodPawn = null;
            float minFoodVal = float.MaxValue;
            Pawn minRestPawn = null;
            float minRestVal = float.MaxValue;

            foreach (var p in freeColonists)
            {
                if (p == null) continue;

                if (p.Downed) snap.DownedCount++;
                if (p.health != null && p.health.HasHediffsNeedingTend()) snap.SickCount++;
                if (p.health?.hediffSet != null)
                {
                    if (p.health.hediffSet.BleedRateTotal > 0.01f) snap.BleedingCount++;
                    var hediffs = p.health.hediffSet.hediffs;
                    if (hediffs != null)
                    {
                        for (int i = 0; i < hediffs.Count; i++)
                        {
                            var hd = hediffs[i];
                            if (hd?.def == null) continue;
                            if ((hd.def == HediffDefOf.Hypothermia || hd.def == HediffDefOf.Heatstroke) && hd.Severity >= 0.04f)
                            {
                                snap.ThermalIllCount++;
                                break;
                            }
                            if (hd.def == HediffDefOf.Malnutrition && hd.Severity >= 0.2f)
                            {
                                snap.ThermalIllCount++;
                                break;
                            }
                        }
                    }
                }

                double h = 1.0;
                if (p.health?.summaryHealth != null)
                {
                    h = Math.Round((double)p.health.summaryHealth.SummaryHealthPercent, 2);
                }
                else if (p.MaxHitPoints > 0)
                {
                    h = Math.Round((double)p.HitPoints / (double)p.MaxHitPoints, 2);
                }
                if (h < 0.85) snap.WoundedCount++;
                if (h < 0.7) woundedList.Add((p, h));

                if (p.needs?.food != null)
                {
                    float f = p.needs.food.CurLevel;
                    if (f < 0.25f) snap.HungryPawnCount++;
                    if (minFoodPawn == null || f < minFoodVal)
                    {
                        minFoodVal = f;
                        minFoodPawn = p;
                    }
                }

                if (p.needs?.rest != null)
                {
                    float r = p.needs.rest.CurLevel;
                    if (minRestPawn == null || r < minRestVal)
                    {
                        minRestVal = r;
                        minRestPawn = p;
                    }
                }

                // Weapons
                bool violentCapable = !p.WorkTagIsDisabled(WorkTags.Violent);
                if (violentCapable)
                {
                    snap.CapableFighters++;
                    ThingWithComps primary = p.equipment?.Primary;
                    bool hasPrimaryWeapon = primary != null && (primary.def?.IsWeapon ?? false);
                    bool hasAnyWeapon = hasPrimaryWeapon ||
                        (p.equipment?.AllEquipmentListForReading?.Any(e => e?.def?.IsWeapon == true) == true);
                    if (hasAnyWeapon)
                    {
                        snap.ArmedCapable++;
                        if (hasPrimaryWeapon && primary.def.IsRangedWeapon)
                        {
                            snap.RangedArmed++;
                        }
                    }
                    else
                    {
                        snap.UnarmedCapable++;
                    }
                }

                if (WorkGiver_HunterHunt.HasHuntingWeapon(p))
                {
                    snap.HuntersWithWeapon++;
                }

                // Apparel & thermal protection
                float comfyMin = p.GetStatValue(StatDefOf.ComfyTemperatureMin);
                float comfyMax = p.GetStatValue(StatDefOf.ComfyTemperatureMax);
                if (outdoorTemp < comfyMin - 0.5f) snap.ColdExposedNow++;
                if (outdoorTemp > comfyMax + 0.5f) snap.HeatExposedNow++;
                if (tempNight < comfyMin - 2.0f) snap.ColdRiskSeason++;
                if (tempDay > comfyMax + 2.0f) snap.HeatRiskSeason++;

                var worn = p.apparel?.WornApparel;
                bool isNudist = p.story?.traits?.HasTrait(TraitDefOf.Nudist) ?? false;
                if (!isNudist && (worn == null || worn.Count == 0))
                {
                    snap.NakedCount++;
                }
                if (worn != null && worn.Any(a => a != null && a.MaxHitPoints > 0 && (float)a.HitPoints / a.MaxHitPoints < 0.5f))
                {
                    snap.TatteredCount++;
                }

                // Mood & mental break risk
                if (p.InMentalState) snap.MentalStateCount++;
                var mb = p.mindState?.mentalBreaker;
                if (mb != null)
                {
                    if (mb.BreakExtremeIsImminent) snap.ExtremeBreakRisk++;
                    else if (mb.BreakMajorIsImminent) snap.MajorBreakRisk++;
                    else if (mb.BreakMinorIsImminent) snap.MinorBreakRisk++;
                }
                if (p.needs?.mood != null)
                {
                    double moodPct = p.needs.mood.CurLevelPercentage * 100.0;
                    if (!snap.WorstMoodPawnId.HasValue || moodPct < snap.MinMoodPct)
                    {
                        snap.MinMoodPct = moodPct;
                        snap.WorstMoodPawnId = p.thingIDNumber;
                    }
                }
            }

            snap.Wounded = woundedList
                .OrderBy(x => x.health)
                .Take(5)
                .Select(x => (object)new
                {
                    id = x.pawn.thingIDNumber,
                    name = x.pawn.Name?.ToStringShort ?? x.pawn.LabelShort ?? x.pawn.thingIDNumber.ToString(),
                    health = x.health
                })
                .ToList();

            if (minFoodPawn != null)
            {
                snap.Hungriest = new
                {
                    id = minFoodPawn.thingIDNumber,
                    food = Math.Round((double)minFoodVal, 2)
                };
            }

            if (minRestPawn != null)
            {
                snap.Exhausted = new
                {
                    id = minRestPawn.thingIDNumber,
                    rest = Math.Round((double)minRestVal, 2)
                };
            }

            return snap;
        }

        private static int CountFoodFarmCells(Map map)
        {
            if (map?.zoneManager?.AllZones == null) return 0;
            int total = 0;
            foreach (var z in map.zoneManager.AllZones)
            {
                if (z is Zone_Growing zg)
                {
                    var crop = zg.GetPlantDefToGrow();
                    if (crop?.plant?.harvestedThingDef != null && crop.plant.harvestedThingDef.IsIngestible)
                    {
                        total += zg.CellCount;
                    }
                }
            }
            return total;
        }

        private static void CountLooseGear(
            Map map,
            ThingRequestGroup group,
            Func<Thing, bool> predicate,
            out int total,
            out int forbidden)
        {
            total = 0;
            forbidden = 0;
            var items = map?.listerThings?.ThingsInGroup(group);
            if (items == null) return;

            for (int i = 0; i < items.Count; i++)
            {
                var t = items[i];
                if (t == null || !t.Spawned || t.Destroyed || t.def == null || !predicate(t)) continue;
                total++;
                if (t.IsForbidden(Faction.OfPlayer))
                {
                    forbidden++;
                }
            }
        }

        internal sealed class BuildingMetricsSnapshot
        {
            public int RoofedBeds;
            public int UnroofedBeds;
            public int ColdBedrooms;
            public int HotBedrooms;
            public bool HasTable;
            public bool HasChair;
            public bool HasJoy;
            public bool HasCookTable;
            public bool HasCookBill;
            public bool HasButcher;
            public bool HasTailor;
            public bool HasCraftWeaponTable;
            public bool HasResearchBench;
        }

        private static BuildingMetricsSnapshot CollectBuildingMetrics(Map map)
        {
            var snap = new BuildingMetricsSnapshot();
            var buildings = map?.listerBuildings?.allBuildingsColonist;
            if (buildings == null) return snap;

            foreach (var b in buildings)
            {
                if (b == null || !b.Spawned || b.def == null) continue;
                string defName = b.def.defName ?? string.Empty;

                if (b is Building_Bed bed && bed.ForOwnerType == BedOwnerType.Colonist && !bed.Medical)
                {
                    int slots = Math.Max(1, bed.SleepingSlotsCount);
                    var room = bed.GetRoom();
                    bool roofedAndIndoors = bed.Position.Roofed(map) && room != null && !room.PsychologicallyOutdoors;
                    if (roofedAndIndoors)
                    {
                        snap.RoofedBeds += slots;
                        if (room.Temperature < 10f) snap.ColdBedrooms++;
                        else if (room.Temperature > 32f) snap.HotBedrooms++;
                    }
                    else
                    {
                        snap.UnroofedBeds += slots;
                    }
                }

                if (b.def.IsTable || b.def.surfaceType == SurfaceType.Eat)
                {
                    snap.HasTable = true;
                }
                if (b.def.building != null)
                {
                    if (b.def.building.isSittable) snap.HasChair = true;
                    if (b.def.building.joyKind != null) snap.HasJoy = true;
                }

                if (defName == "FueledStove" || defName == "ElectricStove" || defName == "Campfire")
                {
                    snap.HasCookTable = true;
                    if (b is Building_WorkTable wt && wt.BillStack?.Bills != null)
                    {
                        foreach (var bill in wt.BillStack.Bills)
                        {
                            if (bill == null || bill.suspended) continue;
                            bool producesFood = bill.recipe?.products != null &&
                                bill.recipe.products.Any(pr => pr?.thingDef != null && pr.thingDef.IsIngestible);
                            string rName = bill.recipe?.defName ?? string.Empty;
                            if (producesFood || rName.Contains("Cook") || rName.Contains("Pemmican"))
                            {
                                snap.HasCookBill = true;
                                break;
                            }
                        }
                    }
                }
                else if (defName == "TableButcher" || defName == "ButcherSpot")
                {
                    snap.HasButcher = true;
                }
                else if (defName == "HandTailoringBench" || defName == "ElectricTailoringBench")
                {
                    snap.HasTailor = true;
                }
                else if (defName == "CraftingSpot" || defName == "FueledSmithy" || defName == "ElectricSmithy" || defName == "TableMachining")
                {
                    snap.HasCraftWeaponTable = true;
                }
                else if (defName == "SimpleResearchBench" || defName == "HiTechResearchBench")
                {
                    snap.HasResearchBench = true;
                }
            }

            return snap;
        }

        private static void ComputePower(Map map, out double powerOutput, out double powerDraw, out bool powerDeficit)
        {
            float totalPowerOutput = 0f;
            float totalPowerDraw = 0f;

            if (map.powerNetManager?.AllNetsListForReading != null && map.powerNetManager.AllNetsListForReading.Count > 0)
            {
                foreach (var net in map.powerNetManager.AllNetsListForReading)
                {
                    if (net?.powerComps == null) continue;
                    foreach (var comp in net.powerComps)
                    {
                        if (comp == null || !comp.PowerOn) continue;
                        if (comp.PowerOutput > 0) totalPowerOutput += comp.PowerOutput;
                        else if (comp.PowerOutput < 0) totalPowerDraw += -comp.PowerOutput;
                    }
                }
            }
            else if (map.listerBuildings?.allBuildingsColonist != null)
            {
                foreach (var b in map.listerBuildings.allBuildingsColonist)
                {
                    var comp = b?.TryGetComp<CompPowerTrader>();
                    if (comp != null && comp.PowerOn)
                    {
                        if (comp.PowerOutput > 0) totalPowerOutput += comp.PowerOutput;
                        else if (comp.PowerOutput < 0) totalPowerDraw += -comp.PowerOutput;
                    }
                }
            }

            powerOutput = Math.Round((double)totalPowerOutput, 1);
            powerDraw = Math.Round((double)totalPowerDraw, 1);
            powerDeficit = powerDraw > powerOutput;
        }

        private static int CountHostiles(Map map)
        {
            if (map.mapPawns?.AllPawns == null) return 0;
            return map.mapPawns.AllPawns.Count(p =>
                p != null &&
                p.Spawned &&
                p.Faction != Faction.OfPlayer &&
                (GenHostility.HostileTo(p, Faction.OfPlayer) || (p.InMentalState && p.MentalStateDef != null && p.MentalStateDef.IsAggro))
            );
        }
    }
}
