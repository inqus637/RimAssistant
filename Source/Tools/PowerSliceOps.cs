using System;
using System.Collections.Generic;
using System.Linq;

namespace RimAssistant.Tools
{
    /// <summary>
    /// Sample data for a power-trading component (building with CompPowerTrader).
    /// </summary>
    public struct PowerCompSample
    {
        public string DefName { get; }
        public float RatedPower { get; }   // CompProperties_Power.PowerConsumption (&lt;0 generator, &gt;0 consumer)
        public float RuntimePower { get; } // CompPowerTrader.PowerOutput (&gt;0 output, &lt;0 draw)
        public bool PowerOn { get; }
        public bool WantsToBeOn { get; }
        public bool BrokenDown { get; }

        public PowerCompSample(string defName, float ratedPower, float runtimePower, bool powerOn, bool wantsToBeOn, bool brokenDown)
        {
            DefName = defName;
            RatedPower = ratedPower;
            RuntimePower = runtimePower;
            PowerOn = powerOn;
            WantsToBeOn = wantsToBeOn;
            BrokenDown = brokenDown;
        }
    }

    /// <summary>
    /// Sample data for a battery component (building with CompPowerBattery).
    /// </summary>
    public struct PowerBatterySample
    {
        public string DefName { get; }
        public float StoredPct { get; }

        public PowerBatterySample(string defName, float storedPct)
        {
            DefName = defName;
            StoredPct = storedPct;
        }
    }

    /// <summary>
    /// Aggregated power state result.
    /// </summary>
    public class PowerSliceResult
    {
        public double OutputWatts { get; set; }
        public double DrawWatts { get; set; }
        public bool Deficit { get; set; }
        public int GeneratorsTotal { get; set; }
        public int GeneratorsOn { get; set; }
        public int GeneratorsOff { get; set; }
        public int OffForcedCount { get; set; }
        public bool Blackout { get; set; }
        public double BatteryCharge { get; set; }
    }

    /// <summary>
    /// Pure helper for calculating power grid balance, generators, consumers, and batteries without Verse dependencies.
    /// Rules:
    /// - generator := RatedPower &lt; 0 || RuntimePower &gt; 0;
    /// - GeneratorsTotal, GeneratorsOn (generator and PowerOn &amp;&amp; RuntimePower &gt; 0), GeneratorsOff = Total - On;
    /// - OutputWatts = sum of potential of generators that CAN work (WantsToBeOn &amp;&amp; !BrokenDown): Math.Max(RuntimePower, -RatedPower);
    ///   generators that are switched off (WantsToBeOn == false) or broken down (BrokenDown == true) or not producing (RuntimePower &lt;= 0)
    ///   do not contribute to OutputWatts, but are counted in GeneratorsOff;
    /// - DrawWatts = sum of RatedPower for consumers (RatedPower &gt; 0) that want to be on (WantsToBeOn == true),
    ///   INDEPENDENT of PowerOn (nominal demand: devices want power during blackout even when unpowered);
    /// - OffForcedCount = number of components with WantsToBeOn &amp;&amp; !PowerOn &amp;&amp; !BrokenDown;
    /// - Blackout = OffForcedCount &gt; 0;
    /// - Deficit = DrawWatts &gt; OutputWatts;
    /// - BatteryCharge = average StoredPct * 100 across batteries (0 if no batteries), rounded to 1 decimal place.
    /// </summary>
    public static class PowerSliceOps
    {
        /// <summary>
        /// Summarizes power components and batteries into a PowerSliceResult.
        /// </summary>
        public static PowerSliceResult Summarize(IEnumerable<PowerCompSample> comps, IEnumerable<PowerBatterySample> batteries)
        {
            float totalOutput = 0f;
            float totalDraw = 0f;
            int genTotal = 0;
            int genOn = 0;
            int offForced = 0;

            if (comps != null)
            {
                foreach (var c in comps)
                {
                    bool isGenerator = c.RatedPower < 0 || c.RuntimePower > 0;
                    if (isGenerator)
                    {
                        genTotal++;
                        if (c.PowerOn && c.RuntimePower > 0)
                        {
                            genOn++;
                        }

                        if (c.WantsToBeOn && !c.BrokenDown)
                        {
                            if (c.RuntimePower > 0)
                            {
                                totalOutput += Math.Max(c.RuntimePower, -c.RatedPower);
                            }
                        }
                    }
                    else if (c.RatedPower > 0)
                    {
                        if (c.WantsToBeOn)
                        {
                            totalDraw += c.RatedPower;
                        }
                    }

                    if (c.WantsToBeOn && !c.PowerOn && !c.BrokenDown)
                    {
                        offForced++;
                    }
                }
            }

            int genOff = genTotal - genOn;
            double outWatts = Math.Round((double)totalOutput, 1);
            double drawWatts = Math.Round((double)totalDraw, 1);
            bool deficit = drawWatts > outWatts;
            bool blackout = offForced > 0;

            double batteryCharge = 0.0;
            if (batteries != null)
            {
                int battCount = 0;
                float sumPct = 0f;
                foreach (var b in batteries)
                {
                    sumPct += b.StoredPct;
                    battCount++;
                }

                if (battCount > 0)
                {
                    batteryCharge = Math.Round((double)((sumPct / battCount) * 100f), 1);
                }
            }

            return new PowerSliceResult
            {
                OutputWatts = outWatts,
                DrawWatts = drawWatts,
                Deficit = deficit,
                GeneratorsTotal = genTotal,
                GeneratorsOn = genOn,
                GeneratorsOff = genOff,
                OffForcedCount = offForced,
                Blackout = blackout,
                BatteryCharge = batteryCharge
            };
        }
    }
}
