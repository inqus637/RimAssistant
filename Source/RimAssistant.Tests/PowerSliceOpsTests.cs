using System.Collections.Generic;
using RimAssistant.Tools;
using Xunit;

namespace RimAssistant.Tests
{
    public class PowerSliceOpsTests
    {
        [Fact]
        public void Summarize_BlackoutScenario_ReportsDeficitAndOffForced()
        {
            // Generator wanting to be on, not broken, but producing 0W (e.g. out of fuel / blackout)
            var gen = new PowerCompSample("FueledGenerator", -800f, 0f, powerOn: true, wantsToBeOn: true, brokenDown: false);

            // Consumer wanting to be on, but unpowered (PowerOn = false) due to lack of generation
            var consumer = new PowerCompSample("StandingLamp", 300f, 0f, powerOn: false, wantsToBeOn: true, brokenDown: false);

            var result = PowerSliceOps.Summarize(
                new[] { gen, consumer },
                null
            );

            // Draw is nominal requested power (300W), output is 0, deficit is true, blackout is true, off_forced_count is 1
            Assert.Equal(300.0, result.DrawWatts);
            Assert.Equal(0.0, result.OutputWatts);
            Assert.True(result.Deficit);
            Assert.True(result.Blackout);
            Assert.Equal(1, result.OffForcedCount);
            Assert.Equal(1, result.GeneratorsTotal);
            Assert.Equal(0, result.GeneratorsOn);
            Assert.Equal(1, result.GeneratorsOff);
        }

        [Fact]
        public void Summarize_SwitchedOffGenerator_DoesNotContributeToOutputWatts()
        {
            var gen = new PowerCompSample("FueledGenerator", -800f, 0f, powerOn: false, wantsToBeOn: false, brokenDown: false);
            var result = PowerSliceOps.Summarize(new[] { gen }, null);

            Assert.Equal(0.0, result.OutputWatts);
            Assert.Equal(1, result.GeneratorsTotal);
            Assert.Equal(0, result.GeneratorsOn);
            Assert.Equal(1, result.GeneratorsOff);
        }

        [Fact]
        public void Summarize_SwitchedOffConsumer_DoesNotContributeToDrawWatts()
        {
            // Consumer flicked off by player
            var consumer = new PowerCompSample("ElectricStove", 350f, 0f, powerOn: false, wantsToBeOn: false, brokenDown: false);
            var result = PowerSliceOps.Summarize(new[] { consumer }, null);

            Assert.Equal(0.0, result.DrawWatts);
            Assert.False(result.Blackout);
            Assert.Equal(0, result.OffForcedCount);
        }

        [Fact]
        public void Summarize_BatteryCharge_ComputesAverageAndHandlesEmpty()
        {
            var emptyResult = PowerSliceOps.Summarize(null, new PowerBatterySample[0]);
            Assert.Equal(0.0, emptyResult.BatteryCharge);

            var nullResult = PowerSliceOps.Summarize(null, null);
            Assert.Equal(0.0, nullResult.BatteryCharge);

            var batteries = new[]
            {
                new PowerBatterySample("Battery", 0.5f),
                new PowerBatterySample("Battery", 0.8f)
            };
            var result = PowerSliceOps.Summarize(null, batteries);
            // (0.5 + 0.8) / 2 * 100 = 65.0%
            Assert.Equal(65.0, result.BatteryCharge);
        }

        [Fact]
        public void Summarize_NormalOperatingGrid_CorrectOutputAndDraw()
        {
            var gen = new PowerCompSample("SolarGenerator", -1700f, 1700f, powerOn: true, wantsToBeOn: true, brokenDown: false);
            var consumer = new PowerCompSample("TailoringBench", 250f, -250f, powerOn: true, wantsToBeOn: true, brokenDown: false);

            var result = PowerSliceOps.Summarize(new[] { gen, consumer }, null);

            Assert.Equal(1700.0, result.OutputWatts);
            Assert.Equal(250.0, result.DrawWatts);
            Assert.False(result.Deficit);
            Assert.False(result.Blackout);
            Assert.Equal(0, result.OffForcedCount);
            Assert.Equal(1, result.GeneratorsTotal);
            Assert.Equal(1, result.GeneratorsOn);
            Assert.Equal(0, result.GeneratorsOff);
        }
    }
}
