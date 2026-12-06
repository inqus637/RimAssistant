using System;
using System.Globalization;
using Newtonsoft.Json.Linq;

namespace RimAssistant.Tools
{
    /// <summary>
    /// Pure BCL helper for bill operations, validation, and parsing.
    /// Completely decoupled from RimWorld/Verse.
    /// </summary>
    public static class BillOps
    {
        /// <summary>
        /// Parses numeric bill ID from unique load ID (number after the last underscore).
        /// Returns -1 if missing, empty, or unparseable.
        /// </summary>
        public static int ParseBillId(string uniqueLoadId)
        {
            if (string.IsNullOrEmpty(uniqueLoadId))
            {
                return -1;
            }

            int lastUnderscore = uniqueLoadId.LastIndexOf('_');
            if (lastUnderscore < 0 || lastUnderscore >= uniqueLoadId.Length - 1)
            {
                return -1;
            }

            string idPart = uniqueLoadId.Substring(lastUnderscore + 1);
            if (int.TryParse(idPart, NumberStyles.Integer, CultureInfo.InvariantCulture, out int result))
            {
                return result;
            }

            return -1;
        }

        /// <summary>
        /// Validates reorder direction.
        /// Returns null if valid (up, down, top, bottom - case-insensitive),
        /// otherwise returns error string.
        /// </summary>
        public static string ValidateDirection(string direction)
        {
            if (string.Equals(direction, "up", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(direction, "down", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(direction, "top", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(direction, "bottom", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            return $"unknown direction '{direction}'; allowed: up, down, top, bottom";
        }

        /// <summary>
        /// Determines whether clear_table_bills actually executes deletion.
        /// Returns true ONLY if args contains dry_run with boolean value false.
        /// </summary>
        public static bool ClearExecutes(JObject args)
        {
            if (args == null)
            {
                return false;
            }

            JToken token = args["dry_run"];
            if (token == null || token.Type != JTokenType.Boolean)
            {
                return false;
            }

            return !token.Value<bool>();
        }

        /// <summary>
        /// Validates repeat mode.
        /// Returns null if valid (count, target, forever - case-insensitive),
        /// otherwise returns error string.
        /// </summary>
        public static string ValidateRepeatMode(string mode)
        {
            if (string.Equals(mode, "count", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(mode, "target", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(mode, "forever", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            return $"unknown repeat_mode '{mode}'; allowed: count, target, forever";
        }

        /// <summary>
        /// Formats RimWorld BillRepeatModeDef flags into the tool API's canonical repeat_mode string.
        /// </summary>
        public static string FormatRepeatMode(bool isRepeatCount, bool isTargetCount, bool isForever, string defName)
        {
            if (isRepeatCount) return "count";
            if (isTargetCount) return "target";
            if (isForever) return "forever";
            return !string.IsNullOrEmpty(defName) ? defName : "unknown";
        }
    }
}
