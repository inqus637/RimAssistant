using System;

namespace RimAssistant.Core
{
    /// <summary>
    /// Lifecycle decision outcomes for queued RPC calls.
    /// </summary>
    public enum RpcDecision
    {
        Execute,
        Timeout,
        Abandoned,
        Cancelled
    }

    /// <summary>
    /// Pure BCL decision helper for queued RPC calls lifecycle evaluation.
    /// Free of UnityEngine or Verse dependencies.
    /// </summary>
    public static class RpcCallPolicy
    {
        /// <summary>
        /// Evaluates the decision for a queued RPC call based on caller cancellation,
        /// game epoch match, and queue wait duration.
        /// Priority:
        /// 1. callerCancelled -> Cancelled
        /// 2. callEpoch != currentEpoch -> Abandoned
        /// 3. age > timeoutSeconds -> Timeout
        /// 4. otherwise -> Execute
        /// </summary>
        public static RpcDecision Decide(
            long callEpoch,
            long currentEpoch,
            DateTime enqueuedAtUtc,
            DateTime nowUtc,
            double timeoutSeconds,
            bool callerCancelled)
        {
            if (callerCancelled)
            {
                return RpcDecision.Cancelled;
            }

            if (callEpoch != currentEpoch)
            {
                return RpcDecision.Abandoned;
            }

            if ((nowUtc - enqueuedAtUtc).TotalSeconds > timeoutSeconds)
            {
                return RpcDecision.Timeout;
            }

            return RpcDecision.Execute;
        }

        /// <summary>
        /// Extends the RPC queue timeout by any duration where Unity's Update loop itself was
        /// suspended (e.g. unfocused window without RunInBackground) so calls are not falsely
        /// rejected the instant the window wakes up.
        /// </summary>
        public static double ComputeEffectiveTimeout(double baseTimeoutSeconds, double suspendedPumpSeconds)
        {
            if (suspendedPumpSeconds <= 2.0)
                return baseTimeoutSeconds;

            return baseTimeoutSeconds + suspendedPumpSeconds;
        }
    }
}
