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
    /// Tool providing power grid balance, generators, batteries, and unpowered devices.
    /// In the response, off_forced_count represents the total count of unpowered devices wanting power,
    /// while off_forced is a preview list capped at 8 items (off_forced_truncated indicates whether the list was truncated).
    /// </summary>
    public class GetPowerStatusTool : ITool
    {
        public string Name => "get_power_status";

        public string Description => "Power grid state: output, draw, battery charge, generators, unpowered devices.";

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
                var generatorComps = new List<CompPowerTrader>();
                var offForcedList = new List<object>();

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

                    if (runtime > 0 || rated < 0)
                    {
                        generatorComps.Add(comp);
                    }

                    if (!powerOn && wantsToBeOn && !brokenDown)
                    {
                        if (offForcedList.Count < 8)
                        {
                            offForcedList.Add(new
                            {
                                def_name = comp.parent.def?.defName ?? ""
                            });
                        }
                    }
                }

                var generators = generatorComps
                    .OrderByDescending(c => c.PowerOutput)
                    .Take(8)
                    .Select(c => (object)new
                    {
                        def_name = c.parent.def?.defName ?? "",
                        output_watts = Math.Round((double)c.PowerOutput, 1),
                        on = c.PowerOn
                    })
                    .ToList();

                var batterySamples = new List<PowerBatterySample>();
                var batteries = new List<object>();
                if (map.listerBuildings?.allBuildingsColonist != null)
                {
                    foreach (var b in map.listerBuildings.allBuildingsColonist)
                    {
                        if (b == null) continue;
                        var batt = b.TryGetComp<CompPowerBattery>();
                        if (batt != null)
                        {
                            float pct = batt.StoredEnergyPct;
                            batterySamples.Add(new PowerBatterySample(b.def?.defName ?? "", pct));
                            if (batteries.Count < 8)
                            {
                                batteries.Add(new
                                {
                                    def_name = b.def?.defName ?? "",
                                    stored_pct = Math.Round((double)(pct * 100f)),
                                    charged = pct > 0.05f
                                });
                            }
                        }
                    }
                }

                var summary = PowerSliceOps.Summarize(compSamples, batterySamples);

                // Note: off_forced_count is the full count; off_forced is the preview list truncated to 8 items.
                return JsonConvert.SerializeObject(new
                {
                    output_watts = summary.OutputWatts,
                    draw_watts = summary.DrawWatts,
                    deficit = summary.Deficit,
                    generators = generators,
                    batteries = batteries,
                    off_forced = offForcedList,
                    off_forced_count = summary.OffForcedCount,
                    off_forced_truncated = offForcedList.Count < summary.OffForcedCount,
                    generators_total = summary.GeneratorsTotal,
                    generators_on = summary.GeneratorsOn,
                    generators_off = summary.GeneratorsOff,
                    battery_charge = summary.BatteryCharge,
                    blackout = summary.Blackout
                });
            }).ConfigureAwait(false);
        }
    }
}
