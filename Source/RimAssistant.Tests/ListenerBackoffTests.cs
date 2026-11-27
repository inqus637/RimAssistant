using RimAssistant.Core;
using Xunit;

namespace RimAssistant.Tests
{
    /// <summary>
    /// Unit tests of the pure exponential-backoff and error-throttling helper <see cref="ListenerBackoff"/>.
    /// Pins the requirements of the Listener cycle (P2) block (protection of the Player.log red-text gate
    /// from error spam in an infinite loop on socket failures or listener shutdown).
    /// </summary>
    public class ListenerBackoffTests
    {
        /// <summary>
        /// Listener cycle (P2): With no failures or a non-positive counter the delay is strictly 0 ms.
        /// </summary>
        [Theory]
        [InlineData(0)]
        [InlineData(-1)]
        [InlineData(-100)]
        public void DelayMs_Nulevye_I_Otritsatelnye_Sboi_Vozvrashchayut_Nol(int consecutiveFailures)
        {
            int delay = ListenerBackoff.DelayMs(consecutiveFailures);
            Assert.Equal(0, delay);
        }

        /// <summary>
        /// Listener cycle (P2): The first failure in a series (n = 1) gives a delay equal to the InitialDelayMs constant (25 ms).
        /// </summary>
        [Fact]
        public void DelayMs_Pervyj_Sboj_Raven_InitialDelayMs()
        {
            int delay = ListenerBackoff.DelayMs(1);
            Assert.Equal(ListenerBackoff.InitialDelayMs, delay);
            Assert.Equal(25, delay);
        }

        /// <summary>
        /// Listener cycle (P2): Monotonic non-increasing growth is forbidden — DelayMs(n) does not decrease over n = 1..40.
        /// For each step n &lt;= 39 the check DelayMs(n) &lt;= DelayMs(n + 1) is performed.
        /// </summary>
        [Fact]
        public void DelayMs_Monotonno_Ne_Ubyvaet_Dlya_Vseh_N()
        {
            for (int n = 1; n < 40; n++)
            {
                int current = ListenerBackoff.DelayMs(n);
                int next = ListenerBackoff.DelayMs(n + 1);

                Assert.True(current <= next, $"Monotonicity violated at n={n}: DelayMs({n})={current} > DelayMs({n+1})={next}");
                Assert.True(current >= 0, $"Delay must be non-negative at n={n}: {current}");
            }
        }

        /// <summary>
        /// Listener cycle (P2): The ceiling DelayMs(40) == MaxDelayMs (5000 ms) and never more.
        /// Boundary and extremely large values of n are checked to avoid 32-bit bit overflow (1 &lt;&lt; shift).
        /// </summary>
        [Theory]
        [InlineData(9)]
        [InlineData(10)]
        [InlineData(20)]
        [InlineData(40)]
        [InlineData(100)]
        [InlineData(1000)]
        [InlineData(int.MaxValue)]
        public void DelayMs_Potolok_MaxDelayMs_I_Otsutstvie_Perepolneniya(int n)
        {
            int delay = ListenerBackoff.DelayMs(n);
            Assert.Equal(ListenerBackoff.MaxDelayMs, delay);
            Assert.Equal(5000, delay);
            Assert.True(delay <= ListenerBackoff.MaxDelayMs);
            Assert.True(delay > 0);
        }

        /// <summary>
        /// Listener cycle (P2): Error logging throttling ShouldLogError:
        /// 1) The first failure in a series -> true (the error must be recorded).
        /// 2) The second failure immediately after (delta &lt; ErrorLogIntervalMs) -> false (spam suppression).
        /// 3) The next failure after &gt;= ErrorLogIntervalMs -> true (re-notification after the window).
        /// </summary>
        [Fact]
        public void ShouldLogError_Pervyj_Sboj_I_Interval_Trottlinga()
        {
            long t0 = 1_000_000L;

            // 1. The first failure in a series is always logged
            bool logFirst = ListenerBackoff.ShouldLogError(consecutiveFailures: 1, nowMs: t0, lastLogMs: 0);
            Assert.True(logFirst);

            // 2. The second failure immediately after (50 ms later with an interval of 5000 ms) is suppressed
            long t1 = t0 + 50L;
            bool logSecond = ListenerBackoff.ShouldLogError(consecutiveFailures: 2, nowMs: t1, lastLogMs: t0);
            Assert.False(logSecond);

            // 3. A failure after 4999 ms is still suppressed
            long tAlmost = t0 + ListenerBackoff.ErrorLogIntervalMs - 1;
            bool logAlmost = ListenerBackoff.ShouldLogError(consecutiveFailures: 3, nowMs: tAlmost, lastLogMs: t0);
            Assert.False(logAlmost);

            // 4. A failure after exactly ErrorLogIntervalMs (5000 ms) is allowed
            long tExact = t0 + ListenerBackoff.ErrorLogIntervalMs;
            bool logExact = ListenerBackoff.ShouldLogError(consecutiveFailures: 4, nowMs: tExact, lastLogMs: t0);
            Assert.True(logExact);

            // 5. A failure after more time (> 5000 ms) is allowed
            long tLater = t0 + 10_000L;
            bool logLater = ListenerBackoff.ShouldLogError(consecutiveFailures: 5, nowMs: tLater, lastLogMs: t0);
            Assert.True(logLater);
        }

        /// <summary>
        /// Listener cycle (P2): ShouldLogError returns false for a non-positive failure counter.
        /// </summary>
        [Theory]
        [InlineData(0)]
        [InlineData(-1)]
        public void ShouldLogError_Nulevye_I_Otritsatelnye_Sboi_False(int consecutiveFailures)
        {
            bool shouldLog = ListenerBackoff.ShouldLogError(consecutiveFailures, nowMs: 1000, lastLogMs: 0);
            Assert.False(shouldLog);
        }
    }
}
