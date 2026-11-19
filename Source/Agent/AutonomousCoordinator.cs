using System;
using System.Threading;
using System.Threading.Tasks;
using RimAssistant.Core;
using Verse;

namespace RimAssistant.Agent
{
    /// <summary>
    /// Coordinates infinite autonomous monitoring cycles on top of <see cref="AgentLoop"/>.
    /// Ticked safely from <c>GameComponentTick</c> (pause-aware, tick-paced, wall-clock debounced);
    /// launches background cycles through <see cref="Task.Run"/> without touching <c>Verse.*</c> off the main thread.
    /// </summary>
    public static class AutonomousCoordinator
    {
        private static readonly object Sync = new object();
        private static volatile bool _enabled;
        private static volatile bool _cycleStarting;
        private static volatile bool _lastUrgent;
        private static volatile int _cycleCount;
        private static volatile int _consecutiveErrors;
        private static int _nextAllowedTick;
        private static int _latestObservedTick;
        private static DateTime _lastCycleCompletedUtc = DateTime.MinValue;
        private static string _targetConversationId;
        private static string _lastStatusNote = string.Empty;

        public static bool Enabled => _enabled;

        public static int CycleCount => _cycleCount;

        public static int ConsecutiveErrors => _consecutiveErrors;

        public static string LastStatusNote
        {
            get
            {
                lock (Sync)
                {
                    return _lastStatusNote ?? string.Empty;
                }
            }
        }

        public static string TargetConversationId
        {
            get
            {
                lock (Sync)
                {
                    return _targetConversationId;
                }
            }
        }

        /// <summary>
        /// Enables or disables infinite autonomous mode. Disabling also resets error backoff
        /// and prevents future cycles from starting; any in-flight run is cancelled by <see cref="AgentLoop.Cancel"/>.
        /// Returns the previous enabled state.
        /// </summary>
        public static bool SetEnabled(bool enabled, string conversationId = null)
        {
            bool previous;
            bool changed;
            lock (Sync)
            {
                previous = _enabled;
                changed = previous != enabled;

                if (!enabled)
                {
                    _enabled = false;
                    _cycleStarting = false;
                    _lastUrgent = false;
                    if (previous)
                    {
                        _lastStatusNote = "stopped";
                    }
                }
                else
                {
                    if (!string.IsNullOrEmpty(conversationId))
                    {
                        _targetConversationId = conversationId;
                    }
                    else if (string.IsNullOrEmpty(_targetConversationId))
                    {
                        _targetConversationId = ConversationStore.ActiveId;
                    }

                    if (!previous)
                    {
                        _enabled = true;
                        _consecutiveErrors = 0;
                        _nextAllowedTick = 0;
                        _lastCycleCompletedUtc = DateTime.MinValue;
                        _lastStatusNote = "started";
                    }
                }
            }

            if (changed)
            {
                AgentLog.Info(
                    enabled ? "autonomous_started" : "autonomous_stopped",
                    enabled ? $"conv={_targetConversationId ?? "none"}" : "stopped");
            }

            return previous;
        }

        internal static void ReportLiveUrgency(bool urgent)
        {
            _lastUrgent = urgent;
        }

        /// <summary>
        /// Called once per RimWorld game tick on the Unity main thread.
        /// No-ops immediately when disabled; respects game pause, tick cooldown,
        /// wall-clock cooldown, agent busy flag, and error backoff.
        /// </summary>
        public static void OnMainThreadTick(bool hasMap, bool gamePaused, int currentTick)
        {
            if (!_enabled)
            {
                return;
            }

            string targetConvId = null;
            bool shouldStart = false;

            lock (Sync)
            {
                if (!_enabled)
                {
                    return;
                }

                _latestObservedTick = currentTick;
                double elapsedWallMs = _lastCycleCompletedUtc == DateTime.MinValue
                    ? double.MaxValue
                    : (DateTime.UtcNow - _lastCycleCompletedUtc).TotalMilliseconds;

                var input = new AutonomousTriggerInput
                {
                    Enabled = _enabled,
                    GamePaused = gamePaused,
                    HasMap = hasMap,
                    AgentBusy = AgentHttpServer.AgentBusy,
                    CycleStarting = _cycleStarting,
                    CurrentTick = currentTick,
                    NextAllowedTick = _nextAllowedTick,
                    ElapsedWallMsSinceLastCycle = elapsedWallMs,
                    ConsecutiveErrors = _consecutiveErrors
                };

                if (AutonomousLoopOps.ShouldTriggerCycle(input))
                {
                    if (string.IsNullOrEmpty(_targetConversationId) ||
                        ConversationStore.Get(_targetConversationId) == null)
                    {
                        _targetConversationId = ConversationStore.ActiveId;
                    }

                    if (!string.IsNullOrEmpty(_targetConversationId))
                    {
                        _cycleStarting = true;
                        targetConvId = _targetConversationId;
                        shouldStart = true;
                    }
                }
            }

            if (shouldStart)
            {
                _ = Task.Run(() => RunCycleAsync(targetConvId, currentTick));
            }
        }

        private static async Task RunCycleAsync(string convId, int startedTick)
        {
            bool busyYield = false;
            bool errored = false;
            string errorNote = null;

            try
            {
                string reply = await AgentLoop.SendAutonomousCycleAsync(CancellationToken.None, convId).ConfigureAwait(false);
                if (AgentLoop.IsErrorReply(reply))
                {
                    errored = true;
                    errorNote = reply;
                }
            }
            catch (AgentBusyException)
            {
                busyYield = true;
            }
            catch (OperationCanceledException)
            {
                // Stopped by user or world transition.
            }
            catch (Exception ex)
            {
                errored = true;
                errorNote = ex.Message;
            }

            bool autoStopped = false;
            int totalErrors = 0;

            lock (Sync)
            {
                _cycleStarting = false;
                _lastCycleCompletedUtc = DateTime.UtcNow;

                int baseTick = Math.Max(startedTick, _latestObservedTick);
                bool urgent = _lastUrgent || busyYield;
                _nextAllowedTick = AutonomousLoopOps.ComputeNextAllowedTick(baseTick, urgent);

                if (busyYield)
                {
                    _lastStatusNote = "waiting for the chat to free up";
                }
                else if (!_enabled)
                {
                    _lastStatusNote = "stopped";
                }
                else if (errored)
                {
                    _consecutiveErrors++;
                    totalErrors = _consecutiveErrors;
                    if (_consecutiveErrors >= AutonomousLoopOps.MaxConsecutiveErrors)
                    {
                        _enabled = false;
                        autoStopped = true;
                        _lastStatusNote = $"stopped after {totalErrors} errors: {Truncate(errorNote, 80)}";
                    }
                    else
                    {
                        _lastStatusNote = $"error {totalErrors}/{AutonomousLoopOps.MaxConsecutiveErrors}";
                    }
                }
                else
                {
                    _consecutiveErrors = 0;
                    _cycleCount++;
                    _lastStatusNote = $"cycle #{_cycleCount}";
                }
            }

            if (autoStopped)
            {
                AgentLog.Error("autonomous_auto_stopped", $"after {totalErrors} consecutive errors: {errorNote}");
                Log.Warning($"[RimAssistant] Autonomous mode stopped after {totalErrors} consecutive errors: {errorNote}");
            }
        }

        private static string Truncate(string s, int maxLen)
        {
            if (string.IsNullOrEmpty(s)) return "unknown error";
            return s.Length <= maxLen ? s : s.Substring(0, maxLen) + "...";
        }
    }
}
