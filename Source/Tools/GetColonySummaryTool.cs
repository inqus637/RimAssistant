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
    /// Colony summary tool providing resources, pawns, power status, active threats, and game time.
    /// </summary>
    public class GetColonySummaryTool : ITool
    {
        public string Name => "get_colony_summary";

        public string Description => "Colony overview: top resources, colonists, power grid, threats, game time.";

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

                // 1. Resources: top 15 resources from map.resourceCounter.AllCountedAmounts + total nutrition
                var resourceItems = new List<object>();
                if (map.resourceCounter?.AllCountedAmounts != null)
                {
                    resourceItems = map.resourceCounter.AllCountedAmounts
                        .OrderByDescending(kv => kv.Value)
                        .Take(15)
                        .Select(kv => (object)new
                        {
                            def_name = kv.Key?.defName ?? "unknown",
                            count = kv.Value
                        })
                        .ToList();
                }

                float totalNutrition = map.resourceCounter?.TotalHumanEdibleNutrition ?? 0f;

                bool useWorkPriorities = Find.PlaySettings != null && Find.PlaySettings.useWorkPriorities;

                // 2. Pawns: map.mapPawns.FreeColonists
                var pawnList = new List<object>();
                if (map.mapPawns?.FreeColonists != null)
                {
                    pawnList = map.mapPawns.FreeColonists
                        .Select(p =>
                        {
                            float healthSummary = 1f;
                            if (p.health?.summaryHealth != null)
                            {
                                healthSummary = (float)Math.Round(p.health.summaryHealth.SummaryHealthPercent, 2);
                            }
                            else if (p.MaxHitPoints > 0)
                            {
                                healthSummary = (float)Math.Round((double)p.HitPoints / p.MaxHitPoints, 2);
                            }

                            double? food = p.needs?.food != null ? (double?)Math.Round((double)p.needs.food.CurLevel, 2) : null;
                            double? rest = p.needs?.rest != null ? (double?)Math.Round((double)p.needs.rest.CurLevel, 2) : null;
                            double? recreation = p.needs?.joy != null ? (double?)Math.Round((double)p.needs.joy.CurLevel, 2) : null;
                            double? mood = p.needs?.mood != null ? (double?)Math.Round((double)p.needs.mood.CurLevel, 2) : null;

                            ThingWithComps primaryEq = p.equipment?.Primary;
                            string weaponDef = (primaryEq != null && (primaryEq.def?.IsWeapon ?? false))
                                ? primaryEq.def.defName
                                : null;
                            bool armed = weaponDef != null ||
                                (p.equipment?.AllEquipmentListForReading?.Any(e => e?.def?.IsWeapon == true) == true);

                            object workPriorities = null;
                            if (p.workSettings != null && p.workSettings.EverWork)
                            {
                                var rawPriorities = new Dictionary<string, int>(StringComparer.Ordinal);
                                var allWorkDefs = DefDatabase<WorkTypeDef>.AllDefs;
                                if (allWorkDefs != null)
                                {
                                    foreach (var wt in allWorkDefs)
                                    {
                                        if (wt != null)
                                        {
                                            rawPriorities[wt.defName] = p.workSettings.GetPriority(wt);
                                        }
                                    }
                                }

                                if (useWorkPriorities)
                                {
                                    workPriorities = WorkPriorityFilterOps.Filter(rawPriorities, true);
                                }
                                else
                                {
                                    workPriorities = WorkPriorityFilterOps.ActiveAsNullable(rawPriorities);
                                }
                            }

                            return (object)new
                            {
                                id = p.thingIDNumber,
                                name = p.Name?.ToStringShort ?? p.LabelShort,
                                kind = p.kindDef?.label ?? "colonist",
                                health_summary = healthSummary,
                                x = p.Position.x,
                                z = p.Position.z,
                                drafted = p.Drafted,
                                armed = armed,
                                weapon = weaponDef,
                                needs = new
                                {
                                    food = food,
                                    rest = rest,
                                    recreation = recreation,
                                    mood = mood
                                },
                                work_priorities = workPriorities
                            };
                        })
                        .ToList();
                }

                // 3. Energy: calculate total power output and draw using PowerSliceOps
                var powerComps = new List<CompPowerTrader>();
                var seenComps = new HashSet<CompPowerTrader>();

                if (map.powerNetManager?.AllNetsListForReading != null && map.powerNetManager.AllNetsListForReading.Count > 0)
                {
                    foreach (var net in map.powerNetManager.AllNetsListForReading)
                    {
                        if (net?.powerComps == null) continue;
                        foreach (var comp in net.powerComps)
                        {
                            if (comp != null && comp.parent != null && seenComps.Add(comp))
                            {
                                powerComps.Add(comp);
                            }
                        }
                    }
                }
                else if (map.listerBuildings?.allBuildingsColonist != null)
                {
                    foreach (var b in map.listerBuildings.allBuildingsColonist)
                    {
                        var comp = b?.TryGetComp<CompPowerTrader>();
                        if (comp != null && comp.parent != null && seenComps.Add(comp))
                        {
                            powerComps.Add(comp);
                        }
                    }
                }

                var compSamples = new List<PowerCompSample>(powerComps.Count);
                foreach (var comp in powerComps)
                {
                    float rated = comp.Props != null ? comp.Props.PowerConsumption : 0f;
                    float runtime = comp.PowerOutput;
                    bool powerOn = comp.PowerOn;
                    bool wantsToBeOn = FlickUtility.WantsToBeOn(comp.parent);
                    bool brokenDown = comp.parent.IsBrokenDown();

                    compSamples.Add(new PowerCompSample(
                        comp.parent.def?.defName ?? "",
                        rated,
                        runtime,
                        powerOn,
                        wantsToBeOn,
                        brokenDown
                    ));
                }

                var batterySamples = new List<PowerBatterySample>();
                if (map.listerBuildings?.allBuildingsColonist != null)
                {
                    foreach (var b in map.listerBuildings.allBuildingsColonist)
                    {
                        if (b == null) continue;
                        var batt = b.TryGetComp<CompPowerBattery>();
                        if (batt != null)
                        {
                            batterySamples.Add(new PowerBatterySample(b.def?.defName ?? "", batt.StoredEnergyPct));
                        }
                    }
                }

                var powerSummary = PowerSliceOps.Summarize(compSamples, batterySamples);

                // 4. Threats: hostile spawned pawns not belonging to player faction
                int threatCount = 0;
                if (map.mapPawns?.AllPawns != null)
                {
                    threatCount = map.mapPawns.AllPawns.Count(p =>
                        p != null &&
                        p.Spawned &&
                        p.Faction != Faction.OfPlayer &&
                        (GenHostility.HostileTo(p, Faction.OfPlayer) || (p.InMentalState && p.MentalStateDef != null && p.MentalStateDef.IsAggro))
                    );
                }

                // 5. Time: ticks and days
                int ticksGame = Find.TickManager != null ? Find.TickManager.TicksGame : 0;
                long absTicks = Find.TickManager != null ? Find.TickManager.TicksAbs : 0;
                UnityEngine.Vector2 longLat = Find.WorldGrid != null ? Find.WorldGrid.LongLatOf(map.Tile) : UnityEngine.Vector2.zero;
                int dayTick = GenDate.DayTick(absTicks, longLat.x);
                int ticksToDay = TimeSliceOps.TicksToNextDay(dayTick, GenDate.TicksPerDay);
                double daysTotal = Math.Round((double)ticksGame / 60000.0, 2);

                return JsonConvert.SerializeObject(new
                {
                    priorities_mode = useWorkPriorities ? "on" : "off",
                    resources = new
                    {
                        items = resourceItems,
                        total_nutrition = Math.Round(totalNutrition, 1)
                    },
                    pawns = pawnList,
                    energy = new
                    {
                        total_power_output = powerSummary.OutputWatts,
                        total_power_draw = powerSummary.DrawWatts,
                        blackout = powerSummary.Blackout
                    },
                    threats = threatCount,
                    time = new
                    {
                        ticks_game = ticksGame,
                        ticks_to_day = ticksToDay,
                        days_total = daysTotal
                    }
                });
            }).ConfigureAwait(false);
        }
    }
}
