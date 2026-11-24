using System;
using System.Collections.Generic;
using RimAssistant.Agent;

namespace RimAssistant.Core
{
    /// <summary>
    /// Pure BCL helper mapping API envelopes to standard HTTP status codes.
    /// Honors explicit StatusCode if specified, otherwise uses string heuristics based on error message patterns.
    /// </summary>
    public static class HttpStatusMapper
    {
        /// <summary>
        /// Determines the appropriate HTTP status code for an <see cref="ApiResult"/>.
        /// Returns explicit <see cref="ApiResult.StatusCode"/> if set.
        /// Returns 200 for null or successful results.
        /// Returns 400 if any error matches frozen constant <see cref="ConversationErrors.MessageTooLong"/> (Ordinal).
        /// Returns 404 if any error message contains "not found" (OrdinalIgnoreCase).
        /// Returns 400 if any error message contains "validation" (OrdinalIgnoreCase).
        /// Otherwise returns 500 for failed results.
        /// </summary>
        /// <param name="result">The API result envelope.</param>
        /// <returns>HTTP status code (200, 400, 404, or 500, or explicit StatusCode).</returns>
        public static int DetermineStatusCode(ApiResult result)
        {
            if (result == null)
            {
                return 200;
            }

            if (result.StatusCode.HasValue)
            {
                return result.StatusCode.Value;
            }

            if (result.Success)
            {
                return 200;
            }

            return MatchErrorStatusCode(result.Errors);
        }

        /// <summary>
        /// Determines the appropriate HTTP status code for an <see cref="ApiResult{T}"/>.
        /// Returns explicit <see cref="ApiResult{T}.StatusCode"/> if set.
        /// Returns 200 for null or successful results.
        /// Returns 400 if any error matches frozen constant <see cref="ConversationErrors.MessageTooLong"/> (Ordinal).
        /// Returns 404 if any error message contains "not found" (OrdinalIgnoreCase).
        /// Returns 400 if any error message contains "validation" (OrdinalIgnoreCase).
        /// Otherwise returns 500 for failed results.
        /// </summary>
        /// <typeparam name="T">Payload data type.</typeparam>
        /// <param name="result">The typed API result envelope.</param>
        /// <returns>HTTP status code (200, 400, 404, or 500, or explicit StatusCode).</returns>
        public static int DetermineStatusCode<T>(ApiResult<T> result)
        {
            if (result == null)
            {
                return 200;
            }

            if (result.StatusCode.HasValue)
            {
                return result.StatusCode.Value;
            }

            if (result.Success)
            {
                return 200;
            }

            return MatchErrorStatusCode(result.Errors);
        }

        private static int MatchErrorStatusCode(IEnumerable<string> errors)
        {
            if (errors != null)
            {
                foreach (string error in errors)
                {
                    if (error == null)
                        continue;

                    if (error.IndexOf(ConversationErrors.MessageTooLong, StringComparison.Ordinal) >= 0)
                        return 400;

                    if (error.IndexOf("not found", StringComparison.OrdinalIgnoreCase) >= 0)
                        return 404;

                    if (error.IndexOf("validation", StringComparison.OrdinalIgnoreCase) >= 0)
                        return 400;
                }
            }

            return 500;
        }
    }
}
