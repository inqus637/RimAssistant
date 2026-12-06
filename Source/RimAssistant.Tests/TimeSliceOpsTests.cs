using RimAssistant.Tools;
using Xunit;

namespace RimAssistant.Tests
{
    public class TimeSliceOpsTests
    {
        [Fact]
        public void TicksToNextDay_AtMidnightZero_ReturnsTicksPerDay()
        {
            int result = TimeSliceOps.TicksToNextDay(0, 60000);
            Assert.Equal(60000, result);
        }

        [Fact]
        public void TicksToNextDay_AtAlmostMidnight_ReturnsOne()
        {
            int result = TimeSliceOps.TicksToNextDay(59999, 60000);
            Assert.Equal(1, result);
        }

        [Fact]
        public void TicksToNextDay_Midday_ReturnsRemainingHalf()
        {
            int result = TimeSliceOps.TicksToNextDay(30000, 60000);
            Assert.Equal(30000, result);
        }

        [Fact]
        public void TicksToNextDay_NegativeDayTick_ClampsToMidnight()
        {
            int result = TimeSliceOps.TicksToNextDay(-500, 60000);
            Assert.Equal(60000, result);
        }

        [Fact]
        public void TicksToNextDay_DayTickExceedingDay_ClampsToZero()
        {
            int result = TimeSliceOps.TicksToNextDay(70000, 60000);
            Assert.Equal(0, result);
        }

        [Fact]
        public void TicksToNextDay_InvalidTicksPerDay_ReturnsZero()
        {
            int result = TimeSliceOps.TicksToNextDay(100, 0);
            Assert.Equal(0, result);

            result = TimeSliceOps.TicksToNextDay(100, -10);
            Assert.Equal(0, result);
        }
    }
}
