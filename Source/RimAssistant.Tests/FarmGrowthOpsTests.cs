using RimAssistant.Tools;
using Xunit;

namespace RimAssistant.Tests
{
    public class FarmGrowthOpsTests
    {
        [Fact]
        public void EmptyZone_BelowMinTemperature_ReportsTemperatureAndSeasonProblem()
        {
            var input = new GrowthBlockInput
            {
                HasPlants = false,
                OutdoorTemp = -10f,
                MinGrowthTemperature = 0f,
                MaxGrowthTemperature = 58f,
                CellAvgFertility = 1.0f,
                FertilityMin = 0.5f
            };

            var blocker = FarmGrowthOps.Diagnose(input);
            Assert.Equal(GrowthBlocker.Temperature, blocker);
            Assert.True(FarmGrowthOps.SeasonProblem(input));
            Assert.Equal("temperature", FarmGrowthOps.BlockerToString(blocker));
        }

        [Fact]
        public void EmptyZone_NormalConditions_ReportsNoneAndNoSeasonProblem()
        {
            var input = new GrowthBlockInput
            {
                HasPlants = false,
                OutdoorTemp = 21f,
                MinGrowthTemperature = 0f,
                MaxGrowthTemperature = 58f,
                CellAvgFertility = 1.0f,
                FertilityMin = 0.5f
            };

            var blocker = FarmGrowthOps.Diagnose(input);
            Assert.Equal(GrowthBlocker.None, blocker);
            Assert.False(FarmGrowthOps.SeasonProblem(input));
            Assert.Equal("none", FarmGrowthOps.BlockerToString(blocker));
        }

        [Fact]
        public void EmptyZone_LowFertility_ReportsFertilityBlocker()
        {
            var input = new GrowthBlockInput
            {
                HasPlants = false,
                OutdoorTemp = 21f,
                MinGrowthTemperature = 0f,
                MaxGrowthTemperature = 58f,
                CellAvgFertility = 0.3f,
                FertilityMin = 0.5f
            };

            var blocker = FarmGrowthOps.Diagnose(input);
            Assert.Equal(GrowthBlocker.Fertility, blocker);
            Assert.False(FarmGrowthOps.SeasonProblem(input));
            Assert.Equal("fertility", FarmGrowthOps.BlockerToString(blocker));
        }

        [Fact]
        public void PlantedZone_ZeroTemperatureFactor_ReportsTemperature()
        {
            var input = new GrowthBlockInput
            {
                HasPlants = true,
                GrowthRate = 0.0f,
                GrowthRateFactorTemperature = 0.0f,
                HasEnoughLightToGrow = true,
                GrowthRateFactorFertility = 1.0f
            };

            var blocker = FarmGrowthOps.Diagnose(input);
            Assert.Equal(GrowthBlocker.Temperature, blocker);
            Assert.True(FarmGrowthOps.SeasonProblem(input));
            Assert.Equal("temperature", FarmGrowthOps.BlockerToString(blocker));
        }

        [Fact]
        public void PlantedZone_NotEnoughLight_ReportsLightAndNotSeasonProblem()
        {
            var input = new GrowthBlockInput
            {
                HasPlants = true,
                GrowthRate = 0.0f,
                GrowthRateFactorTemperature = 1.0f,
                HasEnoughLightToGrow = false,
                GrowthRateFactorFertility = 1.0f
            };

            var blocker = FarmGrowthOps.Diagnose(input);
            Assert.Equal(GrowthBlocker.Light, blocker);
            Assert.False(FarmGrowthOps.SeasonProblem(input));
            Assert.Equal("light", FarmGrowthOps.BlockerToString(blocker));
        }

        [Fact]
        public void PlantedZone_ZeroFertilityFactor_ReportsFertility()
        {
            var input = new GrowthBlockInput
            {
                HasPlants = true,
                GrowthRate = 0.0f,
                GrowthRateFactorTemperature = 1.0f,
                HasEnoughLightToGrow = true,
                GrowthRateFactorFertility = 0.0f
            };

            var blocker = FarmGrowthOps.Diagnose(input);
            Assert.Equal(GrowthBlocker.Fertility, blocker);
            Assert.False(FarmGrowthOps.SeasonProblem(input));
            Assert.Equal("fertility", FarmGrowthOps.BlockerToString(blocker));
        }

        [Fact]
        public void PlantedZone_ZeroGrowthRateWithAllFactorsPositive_ReportsUnknown()
        {
            var input = new GrowthBlockInput
            {
                HasPlants = true,
                GrowthRate = 0.0f,
                GrowthRateFactorTemperature = 1.0f,
                HasEnoughLightToGrow = true,
                GrowthRateFactorFertility = 1.0f
            };

            var blocker = FarmGrowthOps.Diagnose(input);
            Assert.Equal(GrowthBlocker.Unknown, blocker);
            Assert.False(FarmGrowthOps.SeasonProblem(input));
            Assert.Equal("unknown", FarmGrowthOps.BlockerToString(blocker));
        }

        [Fact]
        public void PlantedZone_GrowthRateNaN_ReportsUnknown()
        {
            var input = new GrowthBlockInput
            {
                HasPlants = true,
                GrowthRate = float.NaN,
                GrowthRateFactorTemperature = 1.0f,
                HasEnoughLightToGrow = true,
                GrowthRateFactorFertility = 1.0f
            };

            var blocker = FarmGrowthOps.Diagnose(input);
            Assert.Equal(GrowthBlocker.Unknown, blocker);
            Assert.False(FarmGrowthOps.SeasonProblem(input));
            Assert.Equal("unknown", FarmGrowthOps.BlockerToString(blocker));
        }

        [Fact]
        public void NullInput_ReportsUnknown()
        {
            Assert.Equal(GrowthBlocker.Unknown, FarmGrowthOps.Diagnose(null));
            Assert.False(FarmGrowthOps.SeasonProblem(null));
        }
    }
}
