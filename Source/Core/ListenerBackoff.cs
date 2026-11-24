using System;

namespace RimAssistant.Core
{
    /// <summary>
    /// Pure BCL helper for calculating exponential backoff delays and error log rate-limiting
    /// in the HTTP server listener loop (<see cref="AgentHttpServer.ListenLoopAsync"/>).
    /// Prevents tight-loop error spamming (e.g. during socket exhaustion or systematic accept failures)
    /// to avoid failing the Player.log red-text gate in conveyor CI runs.
    /// Pure BCL (System only): contains no dependencies on Verse.*, Log.* (UnityEngine), Thread.Sleep,
    /// or Task.Delay so that it remains strictly deterministic, side-effect free, and fully testable in net8.0 unit tests.
    /// </summary>
    public static class ListenerBackoff
    {
        /// <summary>
        /// Initial delay in milliseconds applied after the first failure in a series.
        /// Throttles retry attempts while keeping recovery responsive. Pure BCL constant.
        /// </summary>
        public const int InitialDelayMs = 25;

        /// <summary>
        /// Maximum delay ceiling in milliseconds for exponential backoff to prevent unbounded waits. Pure BCL constant.
        /// </summary>
        public const int MaxDelayMs = 5000;

        /// <summary>
        /// Minimum interval in milliseconds between repeated error log entries during an ongoing failure series.
        /// Throttles Log.Error spam to satisfy the Player.log red-text gate. Pure BCL constant.
        /// </summary>
        public const int ErrorLogIntervalMs = 5000;

        /// <summary>
        /// Calculates the backoff delay in milliseconds for a given count of consecutive failures.
        /// Returns 0 for non-positive failure counts (consecutiveFailures &lt;= 0).
        /// For positive counts, scales exponentially as InitialDelayMs * 2^(consecutiveFailures - 1)
        /// capped at MaxDelayMs, guarding against integer overflow and ensuring monotonic growth up to the ceiling.
        /// Pure BCL calculation: no async delays or thread sleeps.
        /// </summary>
        /// <param name="consecutiveFailures">Number of consecutive failures in the current series.</param>
        /// <returns>Delay in milliseconds, bounded between 0 and <see cref="MaxDelayMs"/>.</returns>
        public static int DelayMs(int consecutiveFailures)
        {
            if (consecutiveFailures <= 0)
            {
                return 0;
            }

            // InitialDelayMs * 2^(n - 1).
            // For n = 1: 25 * 1 = 25.
            // For n = 8: 25 * 128 = 3200.
            // For n = 9: 25 * 256 = 6400 >= MaxDelayMs (5000).
            // For n >= 9 or large values, cap to avoid integer overflow and maintain monotonic growth up to MaxDelayMs.
            if (consecutiveFailures >= 9)
            {
                return MaxDelayMs;
            }

            int shift = consecutiveFailures - 1;
            int delay = InitialDelayMs * (1 << shift);
            return Math.Min(delay, MaxDelayMs);
        }

        /// <summary>
        /// Determines whether a failure should trigger a log error event, throttling Log.Error spam
        /// to protect the Player.log red-text gate.
        /// Returns true for the first failure in a series (consecutiveFailures == 1) or if no log has been recorded yet (lastLogMs &lt;= 0).
        /// For subsequent failures, returns true only after at least ErrorLogIntervalMs has elapsed since lastLogMs.
        /// Pure BCL calculation: relies solely on timestamps provided by the caller.
        /// </summary>
        /// <param name="consecutiveFailures">Number of consecutive failures in the current series.</param>
        /// <param name="nowMs">Current timestamp in milliseconds.</param>
        /// <param name="lastLogMs">Timestamp in milliseconds of the last logged error, or &lt;= 0 if not logged yet.</param>
        /// <returns>True if the error should be logged; false if throttled.</returns>
        public static bool ShouldLogError(int consecutiveFailures, long nowMs, long lastLogMs)
        {
            if (consecutiveFailures <= 0)
            {
                return false;
            }

            if (consecutiveFailures == 1 || lastLogMs <= 0)
            {
                return true;
            }

            return (nowMs - lastLogMs) >= ErrorLogIntervalMs;
        }
    }
}
