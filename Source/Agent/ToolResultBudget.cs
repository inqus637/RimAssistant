using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace RimAssistant.Agent
{
    /// <summary>
    /// Pure BCL and Newtonsoft.Json budget ceiling for individual tool result bodies
    /// within a physical LLM chat-completion request.
    ///
    /// Rationale for the MaxToolResultChars = 6000 constant:
    /// In the live mod configuration:
    /// - MaxIterations default is 16.
    /// - The effective built-in system prompt occupies ~1773 characters.
    /// - Serialized tool schemas occupy 26009 characters (cheats off), 28954 characters (cheats on),
    ///   or 29608 characters (cheats + knowledge-write on).
    /// - The default ContextLimitKChars is 124 -&gt; 124000 characters.
    /// - The remaining headroom for tool traffic accumulated during a run is:
    ///   ~124000 - 1773 - 29608 ~= 92600 characters.
    /// A single 6000-character tool result body allows ~15 full-sized tool results to fit into
    /// the request before pruning is triggered (92600 / 6000 ~= 15.4). This ensures a full
    /// 16-iteration loop run can usually fit without premature truncation or eviction.
    /// Furthermore, 6000 characters corresponds to ~1.5K-2K tokens and is 20x larger than
    /// the 300-char detail summary persisted to the chat buffer.
    /// </summary>
    public static class ToolResultBudget
    {
        public const int MaxToolResultChars = 6000;
        public const string TruncationMarker = "...[truncated]";
        public const string TruncatedField = "truncated";
        public const string CharsTotalField = "chars_total";

        private class StringTarget
        {
            public Func<string> Getter;
            public Action<string> Setter;
            public int Length => Getter()?.Length ?? 0;
        }

        /// <summary>
        /// Truncates a tool result string so that the serialized envelope fits within maxChars.
        /// Never throws exceptions on any input. Returns the original string without modification
        /// if toolResult is null/empty, maxChars &lt;= 0, or toolResult.Length &lt;= maxChars.
        /// For non-JSON inputs exceeding the limit, generates a neutral envelope containing
        /// 'note', 'data', 'truncated', and 'chars_total'. The 'ok' key is intentionally omitted
        /// (neither true nor false) because the success or failure of an arbitrary non-JSON tool
        /// output cannot be known, and the mod must not fabricate facts.
        /// </summary>
        public static string TruncateForRequest(string toolResult, int maxChars = MaxToolResultChars)
        {
            if (string.IsNullOrEmpty(toolResult) || maxChars <= 0 || toolResult.Length <= maxChars)
            {
                return toolResult;
            }

            try
            {
                JObject obj = null;
                string rawPayload;
                JToken originalOk = null;
                JToken originalSuccess = null;

                try
                {
                    using (var reader = new JsonTextReader(new StringReader(toolResult)) { DateParseHandling = DateParseHandling.None })
                    {
                        JToken token = JToken.ReadFrom(reader);
                        if (token is JObject jObj)
                        {
                            obj = (JObject)jObj.DeepClone();
                            originalOk = obj["ok"]?.DeepClone();
                            originalSuccess = obj["success"]?.DeepClone();
                        }
                    }
                }
                catch
                {
                    obj = null;
                }

                if (obj != null)
                {
                    if (!obj.TryGetValue("data", out JToken dataToken) || dataToken == null || dataToken.Type == JTokenType.Null)
                    {
                        rawPayload = string.Empty;
                    }
                    else if (dataToken.Type == JTokenType.String)
                    {
                        rawPayload = dataToken.Value<string>() ?? string.Empty;
                    }
                    else if (dataToken is JContainer)
                    {
                        rawPayload = dataToken.ToString(Formatting.None);
                    }
                    else
                    {
                        rawPayload = dataToken.ToString();
                    }
                }
                else
                {
                    // For non-JSON inputs, success/failure is unknown; omitting 'ok' avoids fabricating false facts.
                    obj = new JObject
                    {
                        ["note"] = "original tool result was not a JSON object",
                        ["data"] = string.Empty
                    };
                    rawPayload = toolResult;
                }

                obj[TruncatedField] = true;
                obj[CharsTotalField] = toolResult.Length;

                obj["data"] = TruncationMarker;
                string baseSerialized = obj.ToString(Formatting.None);

                if (baseSerialized.Length > maxChars)
                {
                    // 1) First, compress the largest non-data string fields in-place.
                    var targets = new List<StringTarget>();
                    CollectStringTargets(obj, targets);

                    for (int iter = 0; iter < targets.Count * 2 && obj.ToString(Formatting.None).Length > maxChars; iter++)
                    {
                        StringTarget longest = null;
                        int maxTargetLen = TruncationMarker.Length;

                        for (int i = 0; i < targets.Count; i++)
                        {
                            int len = targets[i].Length;
                            if (len > maxTargetLen)
                            {
                                maxTargetLen = len;
                                longest = targets[i];
                            }
                        }

                        if (longest == null)
                        {
                            break;
                        }

                        int curLen = longest.Length;
                        int currentObjLen = obj.ToString(Formatting.None).Length;
                        int excess = currentObjLen - maxChars;

                        int cut = Math.Min(excess, curLen - TruncationMarker.Length);
                        int newPayloadLen = Math.Max(0, curLen - cut - TruncationMarker.Length);
                        newPayloadLen = AdjustForSurrogatePair(longest.Getter(), newPayloadLen);

                        string shortened = (newPayloadLen > 0 ? longest.Getter().Substring(0, newPayloadLen) : string.Empty) + TruncationMarker;
                        longest.Setter(shortened);
                    }

                    // 2) Only if after in-place compression the skeleton STILL does not fit, use fallback envelope
                    if (obj.ToString(Formatting.None).Length > maxChars)
                    {
                        var fallbackObj = new JObject();
                        if (originalOk != null)
                        {
                            fallbackObj["ok"] = originalOk;
                        }
                        if (originalSuccess != null)
                        {
                            fallbackObj["success"] = originalSuccess;
                        }
                        if (originalOk == null && originalSuccess == null && obj["ok"] != null)
                        {
                            fallbackObj["ok"] = obj["ok"];
                        }

                        fallbackObj["error"] = "tool result envelope too large";
                        fallbackObj["data"] = TruncationMarker;
                        fallbackObj[TruncatedField] = true;
                        fallbackObj[CharsTotalField] = toolResult.Length;

                        return FitPayload(fallbackObj, toolResult, maxChars);
                    }
                }

                return FitPayload(obj, rawPayload, maxChars);
            }
            catch
            {
                int totalLen = toolResult != null ? toolResult.Length : 0;
                string okPart = string.Empty;
                if (toolResult != null)
                {
                    if (toolResult.Contains("\"ok\":true")) okPart = "\"ok\":true,";
                    else if (toolResult.Contains("\"ok\":false")) okPart = "\"ok\":false,";
                }
                return "{" + okPart + "\"note\":\"tool result envelope too large\",\"data\":\"" + TruncationMarker + "\",\"truncated\":true,\"chars_total\":" + totalLen + "}";
            }
        }

        private static void CollectStringTargets(JToken token, List<StringTarget> targets)
        {
            if (token is JObject obj)
            {
                foreach (var prop in obj.Properties())
                {
                    if (prop.Name == "data" || prop.Name == TruncatedField || prop.Name == CharsTotalField ||
                        prop.Name == "ok" || prop.Name == "success")
                    {
                        continue;
                    }

                    if (prop.Value != null && prop.Value.Type == JTokenType.String)
                    {
                        var p = prop;
                        targets.Add(new StringTarget
                        {
                            Getter = () => p.Value.Value<string>(),
                            Setter = val => p.Value = new JValue(val)
                        });
                    }
                    else if (prop.Value is JContainer)
                    {
                        CollectStringTargets(prop.Value, targets);
                    }
                }
            }
            else if (token is JArray arr)
            {
                for (int i = 0; i < arr.Count; i++)
                {
                    int idx = i;
                    if (arr[idx] != null && arr[idx].Type == JTokenType.String)
                    {
                        targets.Add(new StringTarget
                        {
                            Getter = () => arr[idx].Value<string>(),
                            Setter = val => arr[idx] = new JValue(val)
                        });
                    }
                    else if (arr[idx] is JContainer)
                    {
                        CollectStringTargets(arr[idx], targets);
                    }
                }
            }
        }

        private static string FitPayload(JObject obj, string rawPayload, int maxChars)
        {
            obj["data"] = TruncationMarker;
            string baseSerialized = obj.ToString(Formatting.None);

            if (baseSerialized.Length > maxChars)
            {
                return baseSerialized;
            }

            int low = 0;
            int high = Math.Min(rawPayload.Length, maxChars);
            string bestSerialized = baseSerialized;

            while (low <= high)
            {
                int mid = low + (high - low) / 2;
                int adjustedMid = AdjustForSurrogatePair(rawPayload, mid);

                obj["data"] = (adjustedMid > 0 ? rawPayload.Substring(0, adjustedMid) : string.Empty) + TruncationMarker;
                string candidate = obj.ToString(Formatting.None);

                if (candidate.Length <= maxChars)
                {
                    bestSerialized = candidate;
                    low = mid + 1;
                }
                else
                {
                    high = mid - 1;
                }
            }

            return bestSerialized;
        }

        private static int AdjustForSurrogatePair(string text, int length)
        {
            if (string.IsNullOrEmpty(text) || length <= 0)
            {
                return 0;
            }

            if (length >= text.Length)
            {
                return text.Length;
            }

            if (char.IsHighSurrogate(text[length - 1]))
            {
                length--;
            }

            return Math.Max(0, length);
        }
    }
}
