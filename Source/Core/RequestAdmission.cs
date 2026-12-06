using System;

namespace RimAssistant.Core
{
    /// <summary>
    /// Pure BCL admission decision helper for concurrent HTTP request throttling.
    /// Free of UnityEngine or Verse dependencies.
    /// </summary>
    public static class RequestAdmission
    {
        /// <summary>
        /// Maximum number of concurrent in-flight HTTP requests admitted for processing.
        /// </summary>
        public const int MaxConcurrentRequests = 15;

        /// <summary>
        /// Determines whether a new request should be admitted based on current in-flight count and maximum concurrent limit.
        /// </summary>
        /// <param name="inFlight">The number of currently active in-flight requests.</param>
        /// <param name="maxConcurrent">The maximum allowed concurrent requests limit.</param>
        /// <returns><c>true</c> if inFlight is non-negative and strictly less than maxConcurrent; otherwise <c>false</c>.</returns>
        public static bool ShouldAdmit(int inFlight, int maxConcurrent)
        {
            if (maxConcurrent <= 0)
            {
                return false;
            }

            if (inFlight < 0)
            {
                return false;
            }

            return inFlight < maxConcurrent;
        }
    }
}
