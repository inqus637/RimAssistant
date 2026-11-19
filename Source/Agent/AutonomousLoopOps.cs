using System;

namespace RimAssistant.Agent
{
    public sealed class AutonomousTriggerInput
    {
        public bool Enabled { get; set; }
        public bool GamePaused { get; set; }
        public bool HasMap { get; set; }
        public bool AgentBusy { get; set; }
        public bool CycleStarting { get; set; }
        public int CurrentTick { get; set; }
        public int NextAllowedTick { get; set; }
        public double ElapsedWallMsSinceLastCycle { get; set; }
        public int ConsecutiveErrors { get; set; }
    }

    /// <summary>
    /// Pure BCL policy helper for infinite autonomous colony loop scheduling,
    /// backoff, and per-cycle iteration budgeting.
    /// </summary>
    public static class AutonomousLoopOps
    {
        public const int NormalCooldownTicks = 600;
        public const int UrgentCooldownTicks = 120;
        public const double MinWallClockCooldownMs = 3000.0;
        public const int MaxIterationsPerCycle = 12;
        public const int MaxConsecutiveErrors = 5;

        public const string AutonomousPromptPrefix = "[Auto-cycle]";

        /// <summary>
        /// Constant continuation prompt so appended user messages stay uniform and tiny
        /// without injecting volatile colony telemetry into append-only history (KV-cache safe).
        /// </summary>
        public const string ConstantAutonomousPrompt =
            "[Auto-cycle] Assess [Colony Live State] by priorities, take the needed actions without extra reads and update manage_notes when the plan changes.";

        public static bool ShouldTriggerCycle(AutonomousTriggerInput input)
        {
            if (input == null) return false;
            if (!input.Enabled) return false;
            if (input.GamePaused || !input.HasMap) return false;
            if (input.AgentBusy || input.CycleStarting) return false;
            if (input.ConsecutiveErrors >= MaxConsecutiveErrors) return false;
            if (input.CurrentTick < input.NextAllowedTick) return false;

            double requiredWallMs = ComputeRequiredWallCooldownMs(input.ConsecutiveErrors);
            return input.ElapsedWallMsSinceLastCycle >= requiredWallMs;
        }

        public static double ComputeRequiredWallCooldownMs(int consecutiveErrors)
        {
            if (consecutiveErrors <= 0)
            {
                return MinWallClockCooldownMs;
            }

            int shift = Math.Min(4, consecutiveErrors);
            return Math.Min(60000.0, 10000.0 * (1 << (shift - 1)));
        }

        public static int ComputeNextAllowedTick(int currentTick, bool urgent)
        {
            int delta = urgent ? UrgentCooldownTicks : NormalCooldownTicks;
            return currentTick + delta;
        }

        public static int EffectiveCycleMaxIterations(int configuredMaxIterations)
        {
            if (configuredMaxIterations <= 0)
            {
                return MaxIterationsPerCycle;
            }

            return Math.Min(configuredMaxIterations, MaxIterationsPerCycle);
        }
    }
}
