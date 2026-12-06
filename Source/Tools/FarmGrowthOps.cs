using System;

namespace RimAssistant.Tools
{
    public enum GrowthBlocker
    {
        None,
        Temperature,
        Light,
        Fertility,
        Unknown
    }

    public sealed class GrowthBlockInput
    {
        public bool HasPlants;
        public float GrowthRate;
        public float GrowthRateFactorTemperature;
        public bool HasEnoughLightToGrow;
        public float GrowthRateFactorFertility;
        public float OutdoorTemp;
        public float MinGrowthTemperature;
        public float MaxGrowthTemperature;
        public float CellAvgFertility;
        public float FertilityMin;
    }

    /// <summary>
    /// Pure BCL helper for farm zone growth diagnosis and seasonal problem detection.
    /// Completely decoupled from RimWorld/Verse for net8 testability.
    ///
    /// Rules:
    /// - HasPlants == true (zone has planted crops):
    ///     * GrowthRateFactorTemperature &lt;= 0 -> Temperature
    ///     * otherwise !HasEnoughLightToGrow -> Light
    ///     * otherwise GrowthRateFactorFertility &lt;= 0 -> Fertility
    ///     * otherwise GrowthRate &lt;= 0 -> Unknown
    ///     * otherwise None
    /// - HasPlants == false (zone is empty, evaluated by def/weather):
    ///     * OutdoorTemp &lt; MinGrowthTemperature || OutdoorTemp &gt; MaxGrowthTemperature -> Temperature
    ///     * otherwise CellAvgFertility &lt; FertilityMin -> Fertility
    ///     * otherwise None
    /// - NaN or Infinity in factors -> Unknown
    /// </summary>
    public static class FarmGrowthOps
    {
        public static GrowthBlocker Diagnose(GrowthBlockInput input)
        {
            if (input == null)
            {
                return GrowthBlocker.Unknown;
            }

            if (input.HasPlants)
            {
                if (float.IsNaN(input.GrowthRate) || float.IsInfinity(input.GrowthRate) ||
                    float.IsNaN(input.GrowthRateFactorTemperature) || float.IsInfinity(input.GrowthRateFactorTemperature) ||
                    float.IsNaN(input.GrowthRateFactorFertility) || float.IsInfinity(input.GrowthRateFactorFertility))
                {
                    return GrowthBlocker.Unknown;
                }

                if (input.GrowthRateFactorTemperature <= 0f)
                {
                    return GrowthBlocker.Temperature;
                }
                if (!input.HasEnoughLightToGrow)
                {
                    return GrowthBlocker.Light;
                }
                if (input.GrowthRateFactorFertility <= 0f)
                {
                    return GrowthBlocker.Fertility;
                }
                if (input.GrowthRate <= 0f)
                {
                    return GrowthBlocker.Unknown;
                }
                return GrowthBlocker.None;
            }
            else
            {
                if (float.IsNaN(input.OutdoorTemp) || float.IsInfinity(input.OutdoorTemp) ||
                    float.IsNaN(input.MinGrowthTemperature) || float.IsInfinity(input.MinGrowthTemperature) ||
                    float.IsNaN(input.MaxGrowthTemperature) || float.IsInfinity(input.MaxGrowthTemperature) ||
                    float.IsNaN(input.CellAvgFertility) || float.IsInfinity(input.CellAvgFertility) ||
                    float.IsNaN(input.FertilityMin) || float.IsInfinity(input.FertilityMin))
                {
                    return GrowthBlocker.Unknown;
                }

                if (input.OutdoorTemp < input.MinGrowthTemperature || input.OutdoorTemp > input.MaxGrowthTemperature)
                {
                    return GrowthBlocker.Temperature;
                }
                if (input.CellAvgFertility < input.FertilityMin)
                {
                    return GrowthBlocker.Fertility;
                }
                return GrowthBlocker.None;
            }
        }

        public static bool SeasonProblem(GrowthBlockInput input) => Diagnose(input) == GrowthBlocker.Temperature;

        public static string BlockerToString(GrowthBlocker blocker)
        {
            switch (blocker)
            {
                case GrowthBlocker.Temperature: return "temperature";
                case GrowthBlocker.Light: return "light";
                case GrowthBlocker.Fertility: return "fertility";
                case GrowthBlocker.Unknown: return "unknown";
                case GrowthBlocker.None:
                default: return "none";
            }
        }
    }
}
