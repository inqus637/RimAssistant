using System;
using RimAssistant.Core;
using Xunit;

namespace RimAssistant.Tests
{
    /// <summary>
    /// Units of the pure BCL helper <see cref="ColonyStartDecision"/> (the production file
    /// Source/Core/ColonyStartDecision.cs is linked into the test project, Verse-free).
    ///
    /// Caught defect (batch 16): <c>POST /api/v1/dev/start_colony</c> queued a LongEvent and
    /// BLINDLY answered <c>data = { started = true }</c>. Live proof
    /// (/tmp/Player_wedged_20261108.log, run 08.11): three consecutive calls during an ongoing generation
    /// queued several LongEvents into the queue → Player.log «Could not generate starting map
    /// because there is no any player faction base.» + «Exception from asynchronous event:
    /// System.NullReferenceException», the RPC hung for 30 s, 0 colonists — and all three answers were
    /// <c>success:true</c>. Readiness is measured, not assumed: after a successful single call
    /// <c>game_loaded=true</c> appears at about t+11 s, colonists later.
    /// </summary>
    public class ColonyStartDecisionTests
    {
        private static ColonyWorldSnapshot Snap(
            bool longEventActive = false,
            bool gameLoaded = false,
            bool worldReady = false,
            bool mapReady = false,
            int colonists = 0,
            long waitedMs = 0,
            long deadlineMs = ColonyStartDecision.DefaultWaitMs,
            bool alreadyQueued = false)
        {
            return new ColonyWorldSnapshot
            {
                LongEventActive = longEventActive,
                GameLoaded = gameLoaded,
                WorldReady = worldReady,
                MapReady = mapReady,
                Colonists = colonists,
                WaitedMs = waitedMs,
                DeadlineMs = deadlineMs,
                AlreadyQueued = alreadyQueued
            };
        }

        // ---------------------------------------------------------------- 409

        [Fact]
        public void Decide_Refuses409_WhenLongEventAlreadyRunning_BeforeWeQueuedAnything()
        {
            var s = Snap(longEventActive: true, alreadyQueued: false);
            Assert.Equal(ColonyStartOutcome.Refuse409, ColonyStartDecision.Decide(s));

            // The same refusal if the world is already loaded — the reason is exactly one: "generation is already running".
            var loadedWorld = Snap(longEventActive: true, gameLoaded: true, worldReady: true, mapReady: true, colonists: 3);
            Assert.Equal(ColonyStartOutcome.Refuse409, ColonyStartDecision.Decide(loadedWorld));
        }

        [Fact]
        public void Decide_NeverRefuses_OurOwnQueuedEvent()
        {
            var s = Snap(longEventActive: true, gameLoaded: true, worldReady: true, alreadyQueued: true);
            Assert.Equal(ColonyStartOutcome.KeepWaiting, ColonyStartDecision.Decide(s));
        }

        [Fact]
        public void Decide_NeverRefuses_WhenColonyAlreadyExistsAndNothingIsGenerating()
        {
            // Conveyor step 34b: a SECOND devquick world in the same session. The refusal "colony already exists" is forbidden.
            var secondWorld = Snap(gameLoaded: true, worldReady: true, mapReady: true, colonists: 3, alreadyQueued: false);
            Assert.NotEqual(ColonyStartOutcome.Refuse409, ColonyStartDecision.Decide(secondWorld));
            Assert.Equal(ColonyStartOutcome.Success, ColonyStartDecision.Decide(secondWorld));
        }

        [Fact]
        public void AlreadyInProgressError_UsesValidationPrefix()
        {
            Assert.StartsWith("validation:", ColonyStartDecision.AlreadyInProgressError);
            Assert.Equal("validation: world generation already in progress", ColonyStartDecision.AlreadyInProgressError);
        }

        [Fact]
        public void Refuse409_Envelope_CarriesExplicitStatusCode_OverValidationHeuristic()
        {
            var result = ApiResult<object>.Fail(ColonyStartDecision.AlreadyInProgressError, 409);
            Assert.False(result.Success);
            Assert.Equal(409, HttpStatusMapper.DetermineStatusCode(result));
        }

        // ---------------------------------------------------------------- Failed

        [Fact]
        public void Decide_Failed_WhenNoLongEventsButNoGameOrMap()
        {
            // Neither game nor map: generation finished, no colony.
            Assert.Equal(ColonyStartOutcome.Failed, ColonyStartDecision.Decide(Snap()));

            // Game exists, map does not.
            Assert.Equal(ColonyStartOutcome.Failed, ColonyStartDecision.Decide(Snap(gameLoaded: true)));

            // Game and map exist, world does not.
            Assert.Equal(ColonyStartOutcome.Failed, ColonyStartDecision.Decide(
                Snap(gameLoaded: true, mapReady: true)));

            // The failure is recorded immediately, not after waiting until the deadline.
            Assert.Equal(ColonyStartOutcome.Failed, ColonyStartDecision.Decide(
                Snap(waitedMs: 0, deadlineMs: ColonyStartDecision.DefaultWaitMs)));
            Assert.Equal(ColonyStartOutcome.Failed, ColonyStartDecision.Decide(
                Snap(waitedMs: 14000, deadlineMs: ColonyStartDecision.DefaultWaitMs)));
        }

        [Fact]
        public void NoColonyLoadedError_Text_IsStableAndNotAValidationHint()
        {
            Assert.Equal("world generation finished but no colony is loaded", ColonyStartDecision.NoColonyLoadedError);
            Assert.DoesNotContain("validation", ColonyStartDecision.NoColonyLoadedError);
            Assert.DoesNotContain("not found", ColonyStartDecision.NoColonyLoadedError);
        }

        // ---------------------------------------------------------------- Success / KeepWaiting

        [Fact]
        public void Decide_Success_WhenGameWorldAndMapLoaded_AndNoLongEvents()
        {
            var s = Snap(gameLoaded: true, worldReady: true, mapReady: true, colonists: 3,
                alreadyQueued: true, waitedMs: 11000);
            Assert.Equal(ColonyStartOutcome.Success, ColonyStartDecision.Decide(s));
        }

        [Fact]
        public void Decide_KeepWaiting_WhileLongEventStillRuns()
        {
            // Generation in progress: the map is not ready yet — this is NEITHER a failure NOR readiness.
            var midGeneration = Snap(longEventActive: true, gameLoaded: true, worldReady: true,
                alreadyQueued: true, waitedMs: 4000);
            Assert.Equal(ColonyStartOutcome.KeepWaiting, ColonyStartDecision.Decide(midGeneration));

            // A long wait during an ongoing generation is still KeepWaiting:
            // the decision to exit on the deadline is made by ShouldStopWaiting.
            var lateGeneration = Snap(longEventActive: true, alreadyQueued: true,
                waitedMs: ColonyStartDecision.DefaultWaitMs);
            Assert.Equal(ColonyStartOutcome.KeepWaiting, ColonyStartDecision.Decide(lateGeneration));
        }

        // ---------------------------------------------------------------- wait_ms

        [Fact]
        public void ResolveWaitMs_MissingValue_UsesDefaultFifteenSeconds()
        {
            Assert.Equal(15000, ColonyStartDecision.DefaultWaitMs);
            Assert.Equal(15000, ColonyStartDecision.ResolveWaitMs(null));
        }

        [Fact]
        public void ClampWaitMs_ClampsToZeroThroughThirtySeconds()
        {
            Assert.Equal(0, ColonyStartDecision.MinWaitMs);
            Assert.Equal(30000, ColonyStartDecision.MaxWaitMs);

            Assert.Equal(0, ColonyStartDecision.ClampWaitMs(0));
            Assert.Equal(0, ColonyStartDecision.ClampWaitMs(-1));
            Assert.Equal(0, ColonyStartDecision.ClampWaitMs(int.MinValue));
            Assert.Equal(1, ColonyStartDecision.ClampWaitMs(1));
            Assert.Equal(5000, ColonyStartDecision.ClampWaitMs(5000));
            Assert.Equal(30000, ColonyStartDecision.ClampWaitMs(30000));
            Assert.Equal(30000, ColonyStartDecision.ClampWaitMs(30001));
            Assert.Equal(30000, ColonyStartDecision.ClampWaitMs(int.MaxValue));

            Assert.Equal(0, ColonyStartDecision.ResolveWaitMs(-1000));
            Assert.Equal(30000, ColonyStartDecision.ResolveWaitMs(999999));
            Assert.Equal(0, ColonyStartDecision.ResolveWaitMs(0));
        }

        [Fact]
        public void EffectiveDeadlineMs_NeverExceedsTransportBudget()
        {
            // The conveyor keeps a 30 s HTTP timeout: the answer must fit into ~25 s.
            Assert.Equal(20000, ColonyStartDecision.TransportWaitBudgetMs);

            Assert.Equal(0, ColonyStartDecision.EffectiveDeadlineMs(0));
            Assert.Equal(15000, ColonyStartDecision.EffectiveDeadlineMs(15000));
            Assert.Equal(20000, ColonyStartDecision.EffectiveDeadlineMs(30000));
            Assert.Equal(20000, ColonyStartDecision.EffectiveDeadlineMs(99999));

            foreach (int w in new[] { -5, 0, 1, 15000, 20000, 20001, 30000 })
            {
                Assert.True(ColonyStartDecision.EffectiveDeadlineMs(w) <= ColonyStartDecision.TransportWaitBudgetMs,
                    "deadline for wait_ms=" + w + " must fit the transport budget");
            }
        }

        [Fact]
        public void IsCappedByTransport_ReportsOnlyRealCapping()
        {
            Assert.False(ColonyStartDecision.IsCappedByTransport(15000, ColonyStartDecision.EffectiveDeadlineMs(15000)));
            Assert.True(ColonyStartDecision.IsCappedByTransport(30000, ColonyStartDecision.EffectiveDeadlineMs(30000)));
            Assert.False(ColonyStartDecision.IsCappedByTransport(0, ColonyStartDecision.EffectiveDeadlineMs(0)));
            Assert.Contains("transport budget", ColonyStartDecision.TransportCapNote(20000));
        }

        // ---------------------------------------------------------------- waiting deadline

        [Fact]
        public void ShouldStopWaiting_StopsAtDeadline_NotBefore()
        {
            Assert.False(ColonyStartDecision.ShouldStopWaiting(0, 15000));
            Assert.False(ColonyStartDecision.ShouldStopWaiting(14999, 15000));
            Assert.True(ColonyStartDecision.ShouldStopWaiting(15000, 15000));
            Assert.True(ColonyStartDecision.ShouldStopWaiting(15001, 15000));

            // wait_ms = 0 => do not wait at all, answer immediately.
            Assert.True(ColonyStartDecision.ShouldStopWaiting(0, 0));
        }

        [Fact]
        public void NextPollDelayMs_NeverSleepsPastTheDeadline()
        {
            Assert.Equal(300, ColonyStartDecision.PollIntervalMs);

            Assert.Equal(300, ColonyStartDecision.NextPollDelayMs(0, 15000));
            Assert.Equal(100, ColonyStartDecision.NextPollDelayMs(14900, 15000));
            Assert.Equal(1, ColonyStartDecision.NextPollDelayMs(14999, 15000));
            Assert.Equal(0, ColonyStartDecision.NextPollDelayMs(15000, 15000));
            Assert.Equal(0, ColonyStartDecision.NextPollDelayMs(16000, 15000));
            Assert.Equal(0, ColonyStartDecision.NextPollDelayMs(0, 0));
        }

        [Fact]
        public void WaitedMs_NeverExceedsRequestedWait_WhenPollingUsesNextPollDelay()
        {
            // Simulation of the polling loop without sleeping: the total sleep time does not exceed the deadline,
            // therefore the answered waited_ms does not exceed the requested wait_ms.
            foreach (int requested in new[] { 0, 1, 300, 1000, 15000, 30000 })
            {
                long deadline = ColonyStartDecision.EffectiveDeadlineMs(requested);
                long waited = 0;
                int iterations = 0;
                while (!ColonyStartDecision.ShouldStopWaiting(waited, deadline))
                {
                    int delay = ColonyStartDecision.NextPollDelayMs(waited, deadline);
                    Assert.True(delay > 0, "cycle must not spin with a zero delay inside the deadline");
                    waited += delay;
                    iterations++;
                    Assert.True(iterations < 100000, "poll loop must terminate");
                }

                Assert.True(waited <= deadline, $"waited={waited} must not exceed wait_ms={requested} (deadline={deadline})");
                Assert.True(deadline <= ColonyStartDecision.TransportWaitBudgetMs);
            }
        }

        // ---------------------------------------------------------------- terminal verdict confirmation

        [Fact]
        public void IsTerminalConfirmed_RequiresTwoIdenticalConsecutiveReadings()
        {
            Assert.Equal(2, ColonyStartDecision.TerminalConfirmations);

            Assert.False(ColonyStartDecision.IsTerminalConfirmed(ColonyStartOutcome.Failed, ColonyStartOutcome.KeepWaiting, 1));
            Assert.True(ColonyStartDecision.IsTerminalConfirmed(ColonyStartOutcome.Failed, ColonyStartOutcome.Failed, 2));
            Assert.True(ColonyStartDecision.IsTerminalConfirmed(ColonyStartOutcome.Success, ColonyStartOutcome.Success, 2));
            Assert.False(ColonyStartDecision.IsTerminalConfirmed(ColonyStartOutcome.Success, ColonyStartOutcome.Failed, 2));

            // A transitional frame (an empty queue between two vanilla LongEvents) must not
            // declare readiness or failure from a single snapshot.
            Assert.False(ColonyStartDecision.IsTerminalConfirmed(ColonyStartOutcome.Failed, ColonyStartOutcome.KeepWaiting, 1));
            Assert.False(ColonyStartDecision.IsTerminalConfirmed(ColonyStartOutcome.Success, ColonyStartOutcome.KeepWaiting, 1));
        }

        [Fact]
        public void IsTerminalConfirmed_NeverConfirmsKeepWaitingOrRefusal()
        {
            Assert.False(ColonyStartDecision.IsTerminalConfirmed(ColonyStartOutcome.KeepWaiting, ColonyStartOutcome.KeepWaiting, 9));
            Assert.False(ColonyStartDecision.IsTerminalConfirmed(ColonyStartOutcome.Refuse409, ColonyStartOutcome.Refuse409, 9));
        }

        // ---------------------------------------------------------------- notes

        [Fact]
        public void StillGeneratingNote_ReportsMeasuredWait()
        {
            Assert.Equal("still generating after 15000ms", ColonyStartDecision.StillGeneratingNote(15000));
            Assert.Equal("still generating after 0ms", ColonyStartDecision.StillGeneratingNote(0));
        }
    }
}
