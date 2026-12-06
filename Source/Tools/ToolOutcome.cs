using System;
using Newtonsoft.Json.Linq;

namespace RimAssistant.Tools
{
    /// <summary>
    /// Pure helper for extracting tool execution outcome and status from JSON envelopes.
    /// Free of Verse/RimWorld dependencies; safe for background threads and unit tests.
    /// </summary>
    public static class ToolOutcome
    {
        /// <summary>
        /// Determines whether a tool result indicates success.
        /// Returns true if result is null or not a JSON object, or if the 'ok' property is absent.
        /// Returns false only if 'ok' is explicitly false.
        /// </summary>
        public static bool IsOk(JToken resultJson)
        {
            if (resultJson == null || !(resultJson is JObject obj))
            {
                return true;
            }

            JToken okToken = obj["ok"];
            if (okToken == null || okToken.Type == JTokenType.Null)
            {
                return true;
            }

            if (okToken.Type == JTokenType.Boolean)
            {
                return okToken.Value<bool>();
            }

            if (okToken.Type == JTokenType.String && bool.TryParse(okToken.Value<string>(), out bool parsedBool))
            {
                return parsedBool;
            }

            return true;
        }

        /// <summary>
        /// Convenience overload for raw JSON string inputs.
        /// Non-JSON or malformed string inputs return true.
        /// </summary>
        public static bool IsOk(string rawJson)
        {
            if (string.IsNullOrWhiteSpace(rawJson))
            {
                return true;
            }

            try
            {
                JToken token = JToken.Parse(rawJson);
                return IsOk(token);
            }
            catch
            {
                return true;
            }
        }

        /// <summary>
        /// Converts boolean outcome to the standard status string ("ok" or "error").
        /// </summary>
        public static string StatusOf(bool ok)
        {
            return ok ? "ok" : "error";
        }
    }
}
