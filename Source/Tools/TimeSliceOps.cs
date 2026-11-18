using System;

namespace RimAssistant.Tools
{
    /// <summary>
    /// Pure helper for calculations related to time, day cycles, and ticks without Verse dependencies.
    /// </summary>
    public static class TimeSliceOps
    {
        /// <summary>
        /// Calculates remaining ticks until the start of the next in-game day.
        /// Result is clamped to [0, ticksPerDay].
        /// When dayTick == 0 (representing midnight / exact start of day),
        /// returns ticksPerDay, indicating a full day cycle remains until the next midnight.
        /// </summary>
        public static int TicksToNextDay(int dayTick, int ticksPerDay)
        {
            if (ticksPerDay <= 0) return 0;
            if (dayTick < 0) dayTick = 0;
            if (dayTick > ticksPerDay) dayTick = ticksPerDay;

            if (dayTick == 0) return ticksPerDay;
            return ticksPerDay - dayTick;
        }
    }
}
