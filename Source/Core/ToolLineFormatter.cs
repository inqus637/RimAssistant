using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace RimAssistant.Core
{
    /// <summary>
    /// Pure BCL and Newtonsoft.Json helper for formatting tool calls and execution results into compact one-liners.
    /// </summary>
    public static class ToolLineFormatter
    {
        public const int MaxLineLength = 160;

        /// <summary>
        /// Formats a tool call and its execution result into a compact single-line string.
        /// Example: "chop_wood(center=125,125 r=10) -> designated=77"
        /// Truncated to ~160 characters if length exceeds maximum.
        /// </summary>
        /// <param name="name">Tool name.</param>
        /// <param name="argsJson">Tool invocation arguments JSON string.</param>
        /// <param name="resultJson">Tool execution result JSON string.</param>
        /// <returns>Formatted one-line summary.</returns>
        public static string FormatToolLine(string name, string argsJson, string resultJson)
        {
            string toolName = name ?? string.Empty;
            string compactArgs = FormatArgs(argsJson);
            string compactResult = FormatResult(resultJson);

            string line = $"{toolName}({compactArgs}) -> {compactResult}";
            if (line.Length > MaxLineLength)
            {
                line = SafeTruncate.TruncateWithSuffix(line, MaxLineLength, "...");
            }
            return line;
        }

        /// <summary>
        /// Converts JSON arguments into space-separated k=v pairs.
        /// </summary>
        public static string FormatArgs(string argsJson)
        {
            if (string.IsNullOrWhiteSpace(argsJson))
                return string.Empty;

            try
            {
                var token = JToken.Parse(argsJson);
                if (token is JObject obj)
                {
                    var parts = new List<string>();
                    foreach (var prop in obj.Properties())
                    {
                        parts.Add($"{prop.Name}={FormatValue(prop.Value)}");
                    }
                    return string.Join(" ", parts);
                }
                return token.ToString(Formatting.None);
            }
            catch
            {
                return argsJson.Trim();
            }
        }

        /// <summary>
        /// Extracts primary status and significant scalar fields from tool response JSON.
        /// </summary>
        public static string FormatResult(string resultJson)
        {
            if (string.IsNullOrWhiteSpace(resultJson))
                return string.Empty;

            try
            {
                var token = JToken.Parse(resultJson);
                if (token is JObject obj)
                {
                    // Check for top-level error property
                    if (obj["error"] != null)
                    {
                        return $"error={FormatValue(obj["error"])}";
                    }

                    // Check for envelope error
                    if (obj["ok"] != null && !(bool)obj["ok"])
                    {
                        if (obj["error"] != null)
                            return $"error={FormatValue(obj["error"])}";
                        if (obj["errors"] != null)
                            return $"error={FormatValue(obj["errors"])}";
                        return "error";
                    }

                    // Target data object
                    JObject dataObj = null;
                    if (obj["data"] != null)
                    {
                        if (obj["data"] is JObject dObj)
                        {
                            dataObj = dObj;
                        }
                        else
                        {
                            return FormatValue(obj["data"]);
                        }
                    }
                    else
                    {
                        dataObj = obj;
                    }

                    // Collect scalar key=value pairs
                    var fields = new List<string>();
                    foreach (var prop in dataObj.Properties())
                    {
                        if (prop.Name == "ok" || prop.Name == "success")
                            continue;

                        if (prop.Name == "error")
                        {
                            return $"error={FormatValue(prop.Value)}";
                        }

                        if (IsScalar(prop.Value))
                        {
                            fields.Add($"{prop.Name}={FormatValue(prop.Value)}");
                        }
                        else if (prop.Value is JObject childObj && childObj["x"] != null && childObj["z"] != null && childObj.Count == 2)
                        {
                            fields.Add($"{prop.Name}={childObj["x"]},{childObj["z"]}");
                        }
                        else if (prop.Value is JArray arr)
                        {
                            fields.Add($"{prop.Name}=[{arr.Count}]");
                        }
                    }

                    if (fields.Count > 0)
                    {
                        // Take up to 3 primary scalar fields
                        return string.Join(", ", fields.Take(3));
                    }

                    if (obj["ok"] != null && (bool)obj["ok"])
                    {
                        return "ok";
                    }

                    return dataObj.ToString(Formatting.None);
                }

                if (token is JArray arrRoot)
                {
                    return $"count={arrRoot.Count}";
                }

                return token.ToString();
            }
            catch
            {
                return resultJson.Trim();
            }
        }

        private static bool IsScalar(JToken token)
        {
            if (token == null)
                return false;

            return token.Type == JTokenType.Integer
                || token.Type == JTokenType.Float
                || token.Type == JTokenType.String
                || token.Type == JTokenType.Boolean;
        }

        private static string FormatValue(JToken token)
        {
            if (token == null || token.Type == JTokenType.Null)
                return "null";

            if (token is JObject obj)
            {
                if (obj["x"] != null && obj["z"] != null && obj.Count == 2)
                {
                    return $"{obj["x"]},{obj["z"]}";
                }
                return obj.ToString(Formatting.None);
            }

            if (token is JArray arr)
            {
                return arr.ToString(Formatting.None);
            }

            if (token.Type == JTokenType.Boolean)
            {
                return token.Value<bool>() ? "true" : "false";
            }

            return token.ToString();
        }
    }
}
