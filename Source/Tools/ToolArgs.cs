using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace RimAssistant.Tools
{
    /// <summary>
    /// Modes for handling rectangles that exceed maximum cell count limits.
    /// </summary>
    public enum RectOverLimitMode
    {
        /// <summary>
        /// Deterministically truncates the rectangle to fit within the cell ceiling, preserving the min corner.
        /// </summary>
        Truncate,

        /// <summary>
        /// Rejects the rectangle and returns an error without altering coordinates.
        /// </summary>
        Reject
    }

    /// <summary>
    /// Validated rectangle parameters with inclusive, normalized coordinates (Min &lt;= Max)
    /// and clamping diagnostic flags.
    /// </summary>
    public sealed class RectRead
    {
        public int MinX;
        public int MinZ;
        public int MaxX;
        public int MaxZ;
        public long CellsTotal;
        public bool ClampedToMap;
        public bool ClampedByCellLimit;
    }

    /// <summary>
    /// Pure BCL helper for extracting and validating tool invocation arguments from JSON.
    /// Completely decoupled from RimWorld/Verse.
    /// </summary>
    public static class ToolArgs
    {
        public const string RectMustBeObjectError = "rect must be an object with integer x1, z1, x2, z2";
        public const string RectRequiresCoordinatesError = "rect requires integer x1, z1, x2, z2";
        public const string RectCoordinatesMustBeIntegersError = "rect coordinates must be integers";

        public const string TextMustBeStringError = "{0} must be a string";
        public const string ChoiceInvalidPrefixFormat = "invalid {0} '{1}': must be one of ";
        public const string ChoiceRequiredFormat = "{0} is required: must be one of ";

        public static readonly IReadOnlyList<string> NearAnchorChoices = new[] { "colony_center", "farm", "stockpile" };
        public static readonly IReadOnlyList<string> SitePurposeChoices = new[] { "growing", "outdoor_power", "storage", "structure" };
        public static readonly IReadOnlyList<string> DoorWallChoices = new[] { "auto", "east", "north", "south", "west" };

        /// <summary>
        /// Reads an optional string property from a JSON token.
        /// Semantics:
        /// - Missing token or JSON-null/undefined =&gt; value=null, error=null (success).
        /// - Non-string token (Object/Array/Integer/Float/Boolean) =&gt; value=null, error="{key} must be a string".
        /// - Empty or whitespace string =&gt; value=null, error=null (treated as unspecified).
        /// - Valid string =&gt; outputs raw string value as-is, error=null.
        /// Never throws.
        /// </summary>
        public static bool TryGetString(JToken token, string key, out string value, out string error)
        {
            value = null;
            error = null;

            if (token == null || token.Type == JTokenType.Null || token.Type == JTokenType.Undefined)
            {
                return true;
            }

            if (token.Type != JTokenType.String)
            {
                error = string.Format(TextMustBeStringError, key);
                return false;
            }

            string raw = token.Value<string>();
            if (string.IsNullOrWhiteSpace(raw))
            {
                return true;
            }

            value = raw;
            return true;
        }

        /// <summary>
        /// Reads a string value from a JSON token and validates it against a closed list of choices.
        /// Semantics:
        /// - Type validation delegates to <see cref="TryGetString"/>.
        /// - Matched value is compared against <paramref name="allowed"/> using Ordinal comparison.
        /// - If match found =&gt; outputs canonical element from <paramref name="allowed"/>, error=null.
        /// - If not matched =&gt; error="invalid {key} '{raw}': must be one of " + string.Join(", ", allowed).
        /// - If required=true and value is not specified =&gt; error="{key} is required: must be one of " + string.Join(", ", allowed).
        /// - If allowed is null or empty =&gt; error="{key} must be a string".
        /// Never throws.
        /// </summary>
        public static bool TryGetChoice(JToken token, string key, IReadOnlyList<string> allowed, bool required, out string value, out string error)
        {
            value = null;
            error = null;

            if (allowed == null || allowed.Count == 0)
            {
                error = string.Format(TextMustBeStringError, key);
                return false;
            }

            if (!TryGetString(token, key, out string raw, out string strErr))
            {
                error = strErr;
                return false;
            }

            if (raw == null)
            {
                if (required)
                {
                    error = string.Format(ChoiceRequiredFormat, key) + string.Join(", ", allowed);
                    return false;
                }

                return true;
            }

            for (int i = 0; i < allowed.Count; i++)
            {
                if (string.Equals(allowed[i], raw, StringComparison.Ordinal))
                {
                    value = allowed[i];
                    return true;
                }
            }

            error = string.Format(ChoiceInvalidPrefixFormat, key, raw) + string.Join(", ", allowed);
            return false;
        }

        /// <summary>
        /// Retrieves an integer property from a JSON object.
        /// Semantics:
        /// - If <paramref name="args"/> is null, <paramref name="name"/> is null/empty, or the property is missing/null/unparseable,
        ///   returns <paramref name="fallback"/> clamped to [<paramref name="min"/>, <paramref name="max"/>].
        /// - If the property exists and parses as an integer:
        ///   - Below <paramref name="min"/>: clamped to <paramref name="min"/>.
        ///   - Above <paramref name="max"/>: clamped to <paramref name="max"/>.
        ///   - Within range: returns the parsed integer value.
        /// </summary>
        /// <param name="args">The JSON object containing arguments.</param>
        /// <param name="name">The property name to read.</param>
        /// <param name="fallback">Fallback value to return if the property is missing or invalid.</param>
        /// <param name="min">Inclusive lower bound.</param>
        /// <param name="max">Inclusive upper bound.</param>
        /// <returns>Validated and clamped integer value.</returns>
        public static int GetInt(JObject args, string name, int fallback, int min, int max)
        {
            if (min > max)
            {
                int tmp = min;
                min = max;
                max = tmp;
            }

            if (args == null || string.IsNullOrEmpty(name))
            {
                return Clamp(fallback, min, max);
            }

            JToken token = args[name];
            if (token == null || token.Type == JTokenType.Null || token.Type == JTokenType.Undefined)
            {
                return Clamp(fallback, min, max);
            }

            try
            {
                int value = token.Value<int>();
                return Clamp(value, min, max);
            }
            catch
            {
                return Clamp(fallback, min, max);
            }
        }

        /// <summary>
        /// Reads an integer value from a JSON token with semantics equivalent to <see cref="GetInt"/>.
        /// Convertible types are converted via <c>token.Value&lt;int&gt;()</c> exactly as in <see cref="GetInt"/>
        /// (including string "12" -&gt; 12, double 3.7 -&gt; 4, boolean true -&gt; 1).
        /// Returns <paramref name="fallback"/> only when the token is null, <see cref="JTokenType.Null"/>,
        /// <see cref="JTokenType.Undefined"/>, or unconvertible to an integer (such as JObject, JArray, or invalid strings).
        /// Never throws.
        /// </summary>
        /// <param name="token">The JSON token to read from (may be null).</param>
        /// <param name="fallback">Fallback value to return on null/missing/unconvertible tokens.</param>
        /// <returns>Converted integer value or <paramref name="fallback"/>.</returns>
        public static int IntOr(JToken token, int fallback)
        {
            if (token == null || token.Type == JTokenType.Null || token.Type == JTokenType.Undefined)
            {
                return fallback;
            }

            try
            {
                return token.Value<int>();
            }
            catch
            {
                return fallback;
            }
        }

        /// <summary>
        /// Reads a required integer from a JSON token with strict integer typing (no loose conversions).
        /// Returns false with error "{key} is required" when the token is null, JTokenType.Null, or JTokenType.Undefined.
        /// Returns false with error "{key} must be an integer" when the token is not an integer or overflows 32-bit int.
        /// Never throws.
        /// </summary>
        public static bool TryGetInt(JToken token, string key, out int value, out string error)
        {
            value = 0;
            if (token == null || token.Type == JTokenType.Null || token.Type == JTokenType.Undefined)
            {
                error = $"{key} is required";
                return false;
            }

            if (token.Type != JTokenType.Integer)
            {
                error = $"{key} must be an integer";
                return false;
            }

            try
            {
                value = token.Value<int>();
                error = null;
                return true;
            }
            catch
            {
                value = 0;
                error = $"{key} must be an integer";
                return false;
            }
        }

        /// <summary>
        /// Reads a required integer property from a JSON object.
        /// When args is null or key is null/empty, returns false with error "{key} is required".
        /// Otherwise delegates to <see cref="TryGetInt(JToken, string, out int, out string)"/> with args[key].
        /// Never throws.
        /// </summary>
        public static bool TryGetInt(JObject args, string key, out int value, out string error)
        {
            if (args == null || string.IsNullOrEmpty(key))
            {
                value = 0;
                error = $"{key} is required";
                return false;
            }

            return TryGetInt(args[key], key, out value, out error);
        }

        /// <summary>
        /// Reads a required numeric (float or integer) value from a JSON token without clamping.
        /// Rejects NaN and Infinity values.
        /// Returns false with error "{key} is required" when the token is null, JTokenType.Null, or JTokenType.Undefined.
        /// Returns false with error "{key} must be a number" when the token is not a number or is NaN/Infinity.
        /// Never throws.
        /// </summary>
        /// <param name="token">The JSON token to read from.</param>
        /// <param name="key">The argument name used for descriptive error messages.</param>
        /// <param name="value">Outputs the parsed float value, or 0 on failure.</param>
        /// <param name="error">Outputs descriptive error message, or null on success.</param>
        /// <returns>True if parsing succeeded; otherwise false.</returns>
        public static bool TryGetNumber(JToken token, string key, out float value, out string error)
        {
            value = 0f;
            if (token == null || token.Type == JTokenType.Null || token.Type == JTokenType.Undefined)
            {
                error = $"{key} is required";
                return false;
            }

            if (token.Type != JTokenType.Integer && token.Type != JTokenType.Float)
            {
                error = $"{key} must be a number";
                return false;
            }

            try
            {
                float f = token.Value<float>();
                if (float.IsNaN(f) || float.IsInfinity(f))
                {
                    value = 0f;
                    error = $"{key} must be a number";
                    return false;
                }

                value = f;
                error = null;
                return true;
            }
            catch
            {
                value = 0f;
                error = $"{key} must be a number";
                return false;
            }
        }

        /// <summary>
        /// Calculates the number of cells in the rectangular area [minX..maxX, minZ..maxZ] as a 64-bit integer.
        /// Invariant: Uses 64-bit arithmetic to avoid 32-bit integer overflow before bounding checks are applied.
        /// If minX &gt; maxX or minZ &gt; maxZ (unnormalized or inverted), returns 0.
        /// </summary>
        public static long AreaCells(int minX, int minZ, int maxX, int maxZ)
        {
            long width = (long)maxX - minX + 1;
            long height = (long)maxZ - minZ + 1;
            if (width <= 0 || height <= 0)
            {
                return 0L;
            }
            return width * height;
        }

        /// <summary>
        /// Single canonical predicate for checking whether a JSON arguments object contains a rectangle selector.
        /// Used by tools with alternative selectors (e.g., point/radius vs rect) so branching does not depend on key naming conventions.
        /// Returns true if <paramref name="args"/> contains a "rect" property or any of the flat bounding coordinates
        /// (min_x/min_z/max_x/max_z or x1/z1/x2/z2) supported by <see cref="TryGetValidatedRect(JObject, int, int, int, RectOverLimitMode, out RectRead, out string)"/>.
        /// </summary>
        /// <param name="args">The JSON arguments object to inspect.</param>
        /// <returns>True if rectangle selector keys are present, false otherwise.</returns>
        public static bool HasRectKeys(JObject args)
        {
            if (args == null)
            {
                return false;
            }

            return args["rect"] != null ||
                   args["min_x"] != null || args["min_z"] != null || args["max_x"] != null || args["max_z"] != null ||
                   args["x1"] != null || args["z1"] != null || args["x2"] != null || args["z2"] != null;
        }

        /// <summary>
        /// Validates, normalizes, clamps to map boundaries, and enforces cell limits on a bounding rectangle.
        /// Invariant: Single canonical validator across all tools to prevent unbounded main-thread sweeps.
        /// Defaults to <see cref="RectOverLimitMode.Truncate"/>.
        /// </summary>
        public static bool TryGetValidatedRect(JObject args, int mapWidth, int mapHeight, int maxCells, out RectRead rect, out string error)
        {
            return TryGetValidatedRect(args, mapWidth, mapHeight, maxCells, RectOverLimitMode.Truncate, out rect, out error);
        }

        /// <summary>
        /// Validates, normalizes, clamps to map boundaries, and enforces cell limits on a bounding rectangle.
        /// Invariants:
        /// - Single canonical validator across all rect tools to prevent unbounded map sweeps on the main Unity thread.
        /// - Arithmetic uses 64-bit integers (<see cref="long"/>) to prevent overflow on arbitrary LLM coordinate inputs.
        /// - In <see cref="RectOverLimitMode.Truncate"/>, truncation is fully deterministic: preserving the min corner
        ///   (MinX, MinZ) and truncating height first (height = max(1, maxCells / width)), then width (width = min(width, maxCells)).
        ///   This avoids non-deterministic or random subregion selection.
        /// Supports either nested "rect" object or flat coordinate properties (min_x/min_z/max_x/max_z or x1/z1/x2/z2).
        /// </summary>
        public static bool TryGetValidatedRect(JObject args, int mapWidth, int mapHeight, int maxCells, RectOverLimitMode mode, out RectRead rect, out string error)
        {
            rect = null;
            error = null;

            if (args == null)
            {
                error = "arguments object is required";
                return false;
            }

            if (!HasRectKeys(args))
            {
                error = "rect object with integer x1, z1, x2, z2 is required";
                return false;
            }

            JObject rectObj = null;
            if (args["rect"] != null)
            {
                if (args["rect"] is JObject obj)
                {
                    rectObj = obj;
                }
                else
                {
                    error = RectMustBeObjectError;
                    return false;
                }
            }
            else
            {
                rectObj = args;
            }

            JToken tX1 = rectObj["x1"] ?? rectObj["min_x"];
            JToken tZ1 = rectObj["z1"] ?? rectObj["min_z"];
            JToken tX2 = rectObj["x2"] ?? rectObj["max_x"];
            JToken tZ2 = rectObj["z2"] ?? rectObj["max_z"];

            if (tX1 == null || tZ1 == null || tX2 == null || tZ2 == null ||
                tX1.Type == JTokenType.Null || tZ1.Type == JTokenType.Null ||
                tX2.Type == JTokenType.Null || tZ2.Type == JTokenType.Null)
            {
                error = RectRequiresCoordinatesError;
                return false;
            }

            if (tX1.Type != JTokenType.Integer || tZ1.Type != JTokenType.Integer ||
                tX2.Type != JTokenType.Integer || tZ2.Type != JTokenType.Integer)
            {
                error = RectCoordinatesMustBeIntegersError;
                return false;
            }

            int rawX1, rawZ1, rawX2, rawZ2;
            try
            {
                rawX1 = tX1.Value<int>();
                rawZ1 = tZ1.Value<int>();
                rawX2 = tX2.Value<int>();
                rawZ2 = tZ2.Value<int>();
            }
            catch (Exception ex)
            {
                error = $"invalid rect coordinates: {ex.Message}";
                return false;
            }

            return TryGetValidatedRect(rawX1, rawZ1, rawX2, rawZ2, mapWidth, mapHeight, maxCells, mode, out rect, out error);
        }

        /// <summary>
        /// Validates, normalizes, clamps to map boundaries, and enforces cell limits on explicit coordinates.
        /// Useful for callers that already extracted coordinates on a background thread and validate on the main thread
        /// where map dimensions are available.
        /// Invariants:
        /// - Single canonical validator across all rect tools to prevent unbounded map sweeps on the main Unity thread.
        /// - 64-bit integer arithmetic (<see cref="long"/>) prevents overflow when calculating area.
        /// - Deterministic truncation preserves (MinX, MinZ), truncating height first then width.
        /// </summary>
        public static bool TryGetValidatedRect(int minX, int minZ, int maxX, int maxZ, int mapWidth, int mapHeight, int maxCells, RectOverLimitMode mode, out RectRead rect, out string error)
        {
            rect = null;
            error = null;

            int curMinX = Math.Min(minX, maxX);
            int curMaxX = Math.Max(minX, maxX);
            int curMinZ = Math.Min(minZ, maxZ);
            int curMaxZ = Math.Max(minZ, maxZ);

            bool clampedToMap = false;

            if (mapWidth > 0 && mapHeight > 0)
            {
                if (curMaxX < 0 || curMinX >= mapWidth || curMaxZ < 0 || curMinZ >= mapHeight)
                {
                    error = "rect is outside the map";
                    return false;
                }

                int clampedMinX = Math.Max(0, curMinX);
                int clampedMaxX = Math.Min(mapWidth - 1, curMaxX);
                int clampedMinZ = Math.Max(0, curMinZ);
                int clampedMaxZ = Math.Min(mapHeight - 1, curMaxZ);

                if (clampedMinX != curMinX || clampedMaxX != curMaxX ||
                    clampedMinZ != curMinZ || clampedMaxZ != curMaxZ)
                {
                    clampedToMap = true;
                }

                curMinX = clampedMinX;
                curMaxX = clampedMaxX;
                curMinZ = clampedMinZ;
                curMaxZ = clampedMaxZ;
            }

            long width = (long)curMaxX - curMinX + 1;
            long height = (long)curMaxZ - curMinZ + 1;
            long area = width * height;

            bool clampedByCellLimit = false;

            if (maxCells > 0 && area > maxCells)
            {
                if (mode == RectOverLimitMode.Reject)
                {
                    rect = new RectRead
                    {
                        MinX = curMinX,
                        MinZ = curMinZ,
                        MaxX = curMaxX,
                        MaxZ = curMaxZ,
                        CellsTotal = area,
                        ClampedToMap = clampedToMap,
                        ClampedByCellLimit = false
                    };
                    error = (maxCells == 1600)
                        ? $"area too large: {area} cells; maximum is {maxCells} (40x40)"
                        : $"area too large: {area} cells; maximum is {maxCells}";
                    return false;
                }

                long newHeight = Math.Max(1L, (long)maxCells / width);
                long newWidth = Math.Min(width, (long)maxCells);

                curMaxX = curMinX + (int)newWidth - 1;
                curMaxZ = curMinZ + (int)newHeight - 1;
                clampedByCellLimit = true;
                area = newWidth * newHeight;
            }

            rect = new RectRead
            {
                MinX = curMinX,
                MinZ = curMinZ,
                MaxX = curMaxX,
                MaxZ = curMaxZ,
                CellsTotal = area,
                ClampedToMap = clampedToMap,
                ClampedByCellLimit = clampedByCellLimit
            };

            return true;
        }

        /// <summary>
        /// Attempts to parse bounding rectangle coordinates (min_x, min_z, max_x, max_z).
        /// Supports either a nested "rect" object: { rect: { min_x, min_z, max_x, max_z } }
        /// or direct properties on <paramref name="args"/>: { min_x, min_z, max_x, max_z }.
        /// Returns true only if all four coordinates are present and valid integers; otherwise returns false and sets all outputs to 0.
        /// </summary>
        /// <param name="args">The JSON object containing tool arguments or rect definition.</param>
        /// <param name="minX">Output min_x coordinate.</param>
        /// <param name="minZ">Output min_z coordinate.</param>
        /// <param name="maxX">Output max_x coordinate.</param>
        /// <param name="maxZ">Output max_z coordinate.</param>
        /// <returns>True if all four rectangle coordinates were found and parsed, false otherwise.</returns>
        public static bool TryGetRect(JObject args, out int minX, out int minZ, out int maxX, out int maxZ)
        {
            minX = minZ = maxX = maxZ = 0;
            if (args == null)
            {
                return false;
            }

            JObject target = args;
            if (args["rect"] is JObject rectObj)
            {
                target = rectObj;
            }
            else if (args["rect"] != null)
            {
                return false;
            }

            JToken tokenMinX = target["min_x"];
            JToken tokenMinZ = target["min_z"];
            JToken tokenMaxX = target["max_x"];
            JToken tokenMaxZ = target["max_z"];

            if (tokenMinX == null || tokenMinZ == null || tokenMaxX == null || tokenMaxZ == null)
            {
                return false;
            }

            if (tokenMinX.Type == JTokenType.Null || tokenMinZ.Type == JTokenType.Null ||
                tokenMaxX.Type == JTokenType.Null || tokenMaxZ.Type == JTokenType.Null)
            {
                return false;
            }

            try
            {
                minX = tokenMinX.Value<int>();
                minZ = tokenMinZ.Value<int>();
                maxX = tokenMaxX.Value<int>();
                maxZ = tokenMaxZ.Value<int>();
                return true;
            }
            catch
            {
                minX = minZ = maxX = maxZ = 0;
                return false;
            }
        }

        /// <summary>
        /// Reads required rectangle coordinates (x1, z1, x2, z2) without map clamping or min/max normalization.
        /// Supports either a nested "rect" object: { rect: { x1, z1, x2, z2 } } or flat properties on <paramref name="args"/>: { x1, z1, x2, z2 }.
        /// Does NOT support min_x/min_z/max_x/max_z aliases.
        /// Sets all out coordinates to 0 on failure.
        /// Never throws.
        /// </summary>
        public static bool TryGetRequiredRectCoordinates(JObject args, out int x1, out int z1, out int x2, out int z2, out string error)
        {
            x1 = z1 = x2 = z2 = 0;
            error = null;

            if (args == null)
            {
                error = RectRequiresCoordinatesError;
                return false;
            }

            JObject source;
            if (args["rect"] != null)
            {
                if (args["rect"] is JObject rectObj)
                {
                    source = rectObj;
                }
                else
                {
                    error = RectMustBeObjectError;
                    return false;
                }
            }
            else
            {
                source = args;
            }

            JToken tX1 = source["x1"];
            JToken tZ1 = source["z1"];
            JToken tX2 = source["x2"];
            JToken tZ2 = source["z2"];

            if (tX1 == null || tZ1 == null || tX2 == null || tZ2 == null ||
                tX1.Type == JTokenType.Null || tZ1.Type == JTokenType.Null ||
                tX2.Type == JTokenType.Null || tZ2.Type == JTokenType.Null ||
                tX1.Type == JTokenType.Undefined || tZ1.Type == JTokenType.Undefined ||
                tX2.Type == JTokenType.Undefined || tZ2.Type == JTokenType.Undefined)
            {
                error = RectRequiresCoordinatesError;
                return false;
            }

            if (tX1.Type != JTokenType.Integer || tZ1.Type != JTokenType.Integer ||
                tX2.Type != JTokenType.Integer || tZ2.Type != JTokenType.Integer)
            {
                error = RectCoordinatesMustBeIntegersError;
                return false;
            }

            try
            {
                x1 = tX1.Value<int>();
                z1 = tZ1.Value<int>();
                x2 = tX2.Value<int>();
                z2 = tZ2.Value<int>();
                return true;
            }
            catch
            {
                x1 = z1 = x2 = z2 = 0;
                error = RectCoordinatesMustBeIntegersError;
                return false;
            }
        }

        /// <summary>
        /// Retrieves a boolean property from a JSON object.
        /// Returns <paramref name="fallback"/> when the property is missing, null,
        /// or not a JSON boolean (never throws — invalid values fail closed to the
        /// fallback instead of surfacing a raw conversion exception to the LLM).
        /// </summary>
        public static bool GetBool(JObject args, string name, bool fallback)
        {
            if (args == null || string.IsNullOrEmpty(name))
            {
                return fallback;
            }

            JToken token = args[name];
            if (token == null || token.Type != JTokenType.Boolean)
            {
                return fallback;
            }

            return token.Value<bool>();
        }

        /// <summary>
        /// Validates that all properties in <paramref name="args"/> are present in <paramref name="allowed"/>.
        /// Comparison is exact and case-sensitive.
        /// Returns null if args is null or all properties are allowed.
        /// Returns an error string "unexpected argument(s): &lt;names&gt;; allowed: &lt;allowed list&gt;" otherwise.
        /// </summary>
        /// <param name="args">The JSON object containing arguments.</param>
        /// <param name="allowed">Allowed property names.</param>
        /// <returns>Null if valid, error message string otherwise.</returns>
        public static string RejectExtra(JObject args, params string[] allowed)
        {
            if (args == null)
            {
                return null;
            }

            var allowedSet = new HashSet<string>(allowed ?? Array.Empty<string>(), StringComparer.Ordinal);
            var unexpected = new List<string>();

            foreach (var prop in args.Properties())
            {
                if (!allowedSet.Contains(prop.Name))
                {
                    unexpected.Add(prop.Name);
                }
            }

            if (unexpected.Count == 0)
            {
                return null;
            }

            string unexpStr = string.Join(", ", unexpected);
            string allowedStr = string.Join(", ", allowed ?? Array.Empty<string>());
            return $"unexpected argument(s): {unexpStr}; allowed: {allowedStr}";
        }

        private static int Clamp(int value, int min, int max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }
    }
}
