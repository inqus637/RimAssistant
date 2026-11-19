using System;

namespace RimAssistant.Core
{
    /// <summary>
    /// What to do with a <c>POST /api/v1/dev/start_colony</c> request based on a game state snapshot.
    /// </summary>
    public enum ColonyStartOutcome
    {
        /// <summary>The world transition/generation was already running BEFORE our enqueue — 409 refusal.</summary>
        Refuse409,

        /// <summary>Generation is still running and there is time to wait — keep polling.</summary>
        KeepWaiting,

        /// <summary>The world is ready: game, world and map are loaded, no LongEvents remain.</summary>
        Success,

        /// <summary>LongEvents are empty and there is no colony — generation ended in failure.</summary>
        Failed
    }

    /// <summary>
    /// Verse-free world state snapshot captured on the main thread. Plain fields so the decision
    /// can be verified by units without the game.
    /// </summary>
    public struct ColonyWorldSnapshot
    {
        /// <summary>At least one LongEvent is running or waiting in the queue (<c>LongEventHandler.AnyEventNowOrWaiting</c>).</summary>
        public bool LongEventActive;

        /// <summary><c>Current.Game != null</c>.</summary>
        public bool GameLoaded;

        /// <summary><c>Find.World != null</c>.</summary>
        public bool WorldReady;

        /// <summary><c>Find.CurrentMap != null</c>.</summary>
        public bool MapReady;

        /// <summary>Colonist count (<c>Find.CurrentMap.mapPawns.FreeColonistsCount</c>), 0 if there is nothing to count.</summary>
        public int Colonists;

        /// <summary>How many milliseconds we have already waited for this answer.</summary>
        public long WaitedMs;

        /// <summary>How many milliseconds we are allowed to wait for this answer.</summary>
        public long DeadlineMs;

        /// <summary>True after this request has already enqueued its own LongEvent.</summary>
        public bool AlreadyQueued;
    }

    /// <summary>
    /// Pure BCL decision helper for <c>dev/start_colony</c>: instead of a blind <c>started: true</c>
    /// the answer is derived from the actual world state.
    ///
    /// Live defect (run 08.11, /tmp/Player_wedged_20261108.log): three calls in a row during
    /// an ongoing generation enqueued several LongEvents, Player.log showed «Could not
    /// generate starting map because there is no any player faction base.» and «Exception from
    /// asynchronous event: System.NullReferenceException», then the RPC hung for 30 s with 0 colonists —
    /// and yet all three answers were <c>success:true</c>.
    ///
    /// Verified vanilla API (Krafs.Rimworld.Ref 1.6.4518, confirmed by compilation outside the repo):
    /// from the LongEventHandler state only <c>AnyEventNowOrWaiting</c> is reachable outside
    /// (public static); <c>currentEvent</c> is a private field, <c>currentEventDelta</c> and
    /// <c>EventsListingDebugString</c> are absent in this build, and there is no <c>QueueHasEventsForTag</c>.
    /// </summary>
    public static class ColonyStartDecision
    {
        /// <summary>How long to wait for readiness by default when <c>wait_ms</c> is not passed.</summary>
        public const int DefaultWaitMs = 15000;

        /// <summary>Lower bound of <c>wait_ms</c>: 0 = do not wait, answer immediately.</summary>
        public const int MinWaitMs = 0;

        /// <summary>Upper bound of the <c>wait_ms</c> parameter.</summary>
        public const int MaxWaitMs = 30000;

        /// <summary>
        /// Transport ceiling for waiting inside a single HTTP response: the conveyor calls the endpoint with
        /// a 30 s HTTP timeout, so the total response time must stay within ~25 s
        /// (accounting for RPC and serialization overhead).
        /// </summary>
        public const int TransportWaitBudgetMs = 20000;

        /// <summary>Pause between short read-back RPCs.</summary>
        public const int PollIntervalMs = 300;

        /// <summary>How long to wait for one read-back RPC before treating it as hung.</summary>
        public const int ProbeGuardMs = 4000;

        public const string AlreadyInProgressError = "validation: world generation already in progress";
        public const string NoColonyLoadedError = "world generation finished but no colony is loaded";

        /// <summary>Clamps the requested wait into the [<see cref="MinWaitMs"/>, <see cref="MaxWaitMs"/>] range.</summary>
        public static int ClampWaitMs(int waitMs)
        {
            if (waitMs < MinWaitMs)
                return MinWaitMs;
            if (waitMs > MaxWaitMs)
                return MaxWaitMs;
            return waitMs;
        }

        /// <summary>Parameter parsing: a missing value (null) means the default, otherwise a range clamp.</summary>
        public static int ResolveWaitMs(int? rawWaitMs)
        {
            return ClampWaitMs(rawWaitMs ?? DefaultWaitMs);
        }

        /// <summary>
        /// The actual wait deadline inside the response: the requested wait, but no more than
        /// the transport ceiling. Never less than <see cref="MinWaitMs"/>.
        /// </summary>
        public static int EffectiveDeadlineMs(int waitMs)
        {
            int clamped = ClampWaitMs(waitMs);
            return clamped < TransportWaitBudgetMs ? clamped : TransportWaitBudgetMs;
        }

        /// <summary>Flag that the transport ceiling ate part of the requested wait.</summary>
        public static bool IsCappedByTransport(int waitMs, int deadlineMs)
        {
            return deadlineMs < ClampWaitMs(waitMs);
        }

        /// <summary>
        /// Decision based on the state snapshot.
        /// <list type="bullet">
        /// <item><description>Refusal only for "generation already running" and only if the own LongEvent has not been enqueued yet
        /// (otherwise a second devquick world in the same session would be impossible).</description></item>
        /// <item><description>Readiness = game + world + map loaded and no active/waiting LongEvents remain.</description></item>
        /// <item><description>No LongEvents and no world/map — an honest failure, not waiting until the deadline.</description></item>
        /// <item><description>Otherwise — keep waiting (the deadline exit decision is made by <see cref="ShouldStopWaiting"/>).</description></item>
        /// </list>
        /// </summary>
        public static ColonyStartOutcome Decide(ColonyWorldSnapshot snapshot)
        {
            bool worldLoaded = snapshot.GameLoaded && snapshot.WorldReady && snapshot.MapReady;

            // "Generation already running" is the only reason for 409. Checked BEFORE enqueueing.
            if (!snapshot.AlreadyQueued && snapshot.LongEventActive)
            {
                return ColonyStartOutcome.Refuse409;
            }

            if (!snapshot.LongEventActive)
            {
                if (worldLoaded)
                {
                    return ColonyStartOutcome.Success;
                }
                // Generation ended (queue empty) but there is no colony — we cannot lie about success.
                return ColonyStartOutcome.Failed;
            }

            return ColonyStartOutcome.KeepWaiting;
        }

        /// <summary>Whether it is time to stop waiting: the wait budget is used up or the deadline arrived.</summary>
        public static bool ShouldStopWaiting(long waitedMs, long deadlineMs)
        {
            return waitedMs >= deadlineMs;
        }

        /// <summary>
        /// How many identical snapshots in a row are needed to declare a terminal state.
        /// Needed because of the vanilla conveyor: <c>PageUtility.InitGameStart()</c> itself enqueues
        /// a second LongEvent ("DevquickStarting"), and between the two events a frame occurs where
        /// the queue is temporarily empty and the map is not ready yet. One such frame must not produce
        /// neither false readiness nor false failure.
        /// </summary>
        public const int TerminalConfirmations = 2;

        /// <summary>
        /// Whether the terminal decision is confirmed: the same outcome repeats
        /// <see cref="TerminalConfirmations"/> times in a row (snapshots are taken by separate RPCs).
        /// </summary>
        public static bool IsTerminalConfirmed(ColonyStartOutcome outcome, ColonyStartOutcome previousOutcome, int sameOutcomeInARow)
        {
            if (outcome == ColonyStartOutcome.KeepWaiting || outcome == ColonyStartOutcome.Refuse409)
            {
                return false;
            }
            return outcome == previousOutcome && sameOutcomeInARow >= TerminalConfirmations;
        }

        /// <summary>
        /// How many more milliseconds to sleep before the next read-back: the step must not exceed the deadline,
        /// so the response <c>waited_ms</c> does not exceed the requested wait by more than one poll.
        /// </summary>
        public static int NextPollDelayMs(long waitedMs, long deadlineMs)
        {
            long remaining = deadlineMs - waitedMs;
            if (remaining <= 0)
            {
                return 0;
            }
            return remaining < PollIntervalMs ? (int)remaining : PollIntervalMs;
        }

        /// <summary>Honest "generation still running" note for a response that keeps the transport success.</summary>
        public static string StillGeneratingNote(long waitedMs)
        {
            return "still generating after " + waitedMs + "ms";
        }

        /// <summary>Note that the transport ceiling shortened the requested wait.</summary>
        public static string TransportCapNote(int deadlineMs)
        {
            return "wait_ms capped to " + deadlineMs + "ms transport budget";
        }
    }
}
