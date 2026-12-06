using System;
using RimAssistant.Core;
using Xunit;

namespace RimAssistant.Tests
{
    public class RpcCallPolicyTests
    {
        [Fact]
        public void Decide_CallerCancelled_ReturnsCancelled_EvenWhenEpochDiffers()
        {
            var now = new DateTime(2026, 11, 6, 12, 0, 0, DateTimeKind.Utc);
            var enqueuedAt = now.AddSeconds(-100);

            var decision = RpcCallPolicy.Decide(
                callEpoch: 1,
                currentEpoch: 2,
                enqueuedAtUtc: enqueuedAt,
                nowUtc: now,
                timeoutSeconds: 30.0,
                callerCancelled: true);

            Assert.Equal(RpcDecision.Cancelled, decision);
        }

        [Fact]
        public void Decide_CallerCancelled_ReturnsCancelled_WhenSameEpoch()
        {
            var now = new DateTime(2026, 11, 6, 12, 0, 0, DateTimeKind.Utc);
            var enqueuedAt = now.AddSeconds(-5);

            var decision = RpcCallPolicy.Decide(
                callEpoch: 1,
                currentEpoch: 1,
                enqueuedAtUtc: enqueuedAt,
                nowUtc: now,
                timeoutSeconds: 30.0,
                callerCancelled: true);

            Assert.Equal(RpcDecision.Cancelled, decision);
        }

        [Fact]
        public void Decide_StaleEpoch_ReturnsAbandoned_WhenNotCancelled()
        {
            var now = new DateTime(2026, 11, 6, 12, 0, 0, DateTimeKind.Utc);
            var enqueuedAt = now.AddSeconds(-2);

            var decision = RpcCallPolicy.Decide(
                callEpoch: 1,
                currentEpoch: 2,
                enqueuedAtUtc: enqueuedAt,
                nowUtc: now,
                timeoutSeconds: 30.0,
                callerCancelled: false);

            Assert.Equal(RpcDecision.Abandoned, decision);
        }

        [Fact]
        public void Decide_StaleEpoch_ReturnsAbandoned_EvenWhenAgeExceedsTimeout()
        {
            var now = new DateTime(2026, 11, 6, 12, 0, 0, DateTimeKind.Utc);
            var enqueuedAt = now.AddSeconds(-60);

            var decision = RpcCallPolicy.Decide(
                callEpoch: 1,
                currentEpoch: 2,
                enqueuedAtUtc: enqueuedAt,
                nowUtc: now,
                timeoutSeconds: 30.0,
                callerCancelled: false);

            Assert.Equal(RpcDecision.Abandoned, decision);
        }

        [Fact]
        public void Decide_Timeout_ReturnsTimeout_WhenAgeExceedsTimeout()
        {
            var now = new DateTime(2026, 11, 6, 12, 0, 0, DateTimeKind.Utc);
            var enqueuedAt = now.AddSeconds(-30.1);

            var decision = RpcCallPolicy.Decide(
                callEpoch: 3,
                currentEpoch: 3,
                enqueuedAtUtc: enqueuedAt,
                nowUtc: now,
                timeoutSeconds: 30.0,
                callerCancelled: false);

            Assert.Equal(RpcDecision.Timeout, decision);
        }

        [Fact]
        public void Decide_FreshCall_SameEpoch_ReturnsExecute()
        {
            var now = new DateTime(2026, 11, 6, 12, 0, 0, DateTimeKind.Utc);
            var enqueuedAt = now.AddSeconds(-5);

            var decision = RpcCallPolicy.Decide(
                callEpoch: 3,
                currentEpoch: 3,
                enqueuedAtUtc: enqueuedAt,
                nowUtc: now,
                timeoutSeconds: 30.0,
                callerCancelled: false);

            Assert.Equal(RpcDecision.Execute, decision);
        }

        [Fact]
        public void Decide_ExactTimeoutBoundary_ReturnsExecute()
        {
            var now = new DateTime(2026, 11, 6, 12, 0, 0, DateTimeKind.Utc);
            var enqueuedAt = now.AddSeconds(-30.0);

            var decision = RpcCallPolicy.Decide(
                callEpoch: 3,
                currentEpoch: 3,
                enqueuedAtUtc: enqueuedAt,
                nowUtc: now,
                timeoutSeconds: 30.0,
                callerCancelled: false);

            Assert.Equal(RpcDecision.Execute, decision);
        }

        [Fact]
        public void Decide_CallerCancelled_ReturnsCancelled_RegardlessOfEpochAndAge_SameEpochVeryOld()
        {
            var now = new DateTime(2026, 11, 6, 12, 0, 0, DateTimeKind.Utc);
            // Age is 500 seconds (far exceeds 30.0s timeout) and same epoch
            var enqueuedAt = now.AddSeconds(-500);

            var decision = RpcCallPolicy.Decide(
                callEpoch: 5,
                currentEpoch: 5,
                enqueuedAtUtc: enqueuedAt,
                nowUtc: now,
                timeoutSeconds: 30.0,
                callerCancelled: true);

            Assert.Equal(RpcDecision.Cancelled, decision);
        }

        [Fact]
        public void Decide_CancellationBeatsAbandoned_WhenShiftedEpochAndCallerCancelled()
        {
            var now = new DateTime(2026, 11, 6, 12, 0, 0, DateTimeKind.Utc);
            // Fresh call (1 second old), but shifted epoch
            var enqueuedAt = now.AddSeconds(-1);

            var decision = RpcCallPolicy.Decide(
                callEpoch: 1,
                currentEpoch: 2,
                enqueuedAtUtc: enqueuedAt,
                nowUtc: now,
                timeoutSeconds: 30.0,
                callerCancelled: true);

            Assert.Equal(RpcDecision.Cancelled, decision);
        }

        [Fact]
        public void Decide_CancellationBeatsTimeout_WhenAgeExceedsTimeoutAndCallerCancelled()
        {
            var now = new DateTime(2026, 11, 6, 12, 0, 0, DateTimeKind.Utc);
            // Age is 120s which exceeds 30s timeout, same epoch
            var enqueuedAt = now.AddSeconds(-120);

            var decision = RpcCallPolicy.Decide(
                callEpoch: 3,
                currentEpoch: 3,
                enqueuedAtUtc: enqueuedAt,
                nowUtc: now,
                timeoutSeconds: 30.0,
                callerCancelled: true);

            Assert.Equal(RpcDecision.Cancelled, decision);
        }

        [Fact]
        public void ComputeEffectiveTimeout_SmallFrameJitter_DoesNotExtendTimeout()
        {
            Assert.Equal(30.0, RpcCallPolicy.ComputeEffectiveTimeout(30.0, 0.0));
            Assert.Equal(30.0, RpcCallPolicy.ComputeEffectiveTimeout(30.0, 1.5));
            Assert.Equal(30.0, RpcCallPolicy.ComputeEffectiveTimeout(30.0, 2.0));
        }

        [Fact]
        public void ComputeEffectiveTimeout_LargeUnfocusedSuspendGap_ExtendsTimeout()
        {
            double eff = RpcCallPolicy.ComputeEffectiveTimeout(30.0, 45.0);
            Assert.Equal(75.0, eff);

            var now = new DateTime(2026, 12, 2, 0, 0, 0, DateTimeKind.Utc);
            var enqueuedAt = now.AddSeconds(-40.0);
            Assert.Equal(RpcDecision.Execute, RpcCallPolicy.Decide(1, 1, enqueuedAt, now, eff, callerCancelled: false));
        }
    }
}
