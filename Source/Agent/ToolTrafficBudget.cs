using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace RimAssistant.Agent
{
    /// <summary>
    /// Pure BCL and Newtonsoft.Json pruning of historical tool response bodies
    /// when the physical chat-completion request exceeds the context character budget.
    ///
    /// Performance and KV-cache trade-off:
    /// Replacing the content of an older tool message mutates the conversation history
    /// sent to llama.cpp. This invalidates the server's KV-prefix cache from the position
    /// of the earliest modified message to the end of the prompt, forcing llama.cpp
    /// to re-evaluate tokens for all subsequent turns.
    /// Because of this cache invalidation cost, pruning MUST NEVER be performed
    /// proactively (e.g. preemptively guessing that traffic might grow). It is permitted
    /// ONLY upon an honest budget overflow (requestChars &gt; limitChars), pruning
    /// strictly oldest-first and stopping as soon as the overflow is resolved.
    ///
    /// Fresh tool group protection:
    /// Pruning bodies of the freshest (most recent) tool_calls group is strictly prohibited.
    /// The fresh group represents the model's active working set of observations; evicting its
    /// bodies blinds the model, causing the agent loop to stall or repeat actions.
    /// Moreover, from a KV-cache perspective, modifying the tail provides zero cache benefit
    /// since modifying the suffix invalidates the tail anyway.
    /// </summary>
    public static class ToolTrafficBudget
    {
        public const string PrunedPrefix = "[tool result pruned from context: ";

        /// <summary>
        /// Generates placeholder text indicating how many characters were removed.
        /// Format: "[tool result pruned from context: {charsRemoved} chars]"
        /// </summary>
        public static string PlaceholderFor(int charsRemoved)
        {
            return $"{PrunedPrefix}{charsRemoved} chars]";
        }

        /// <summary>
        /// Checks whether the specified content starts with the pruned placeholder prefix.
        /// </summary>
        public static bool IsPruned(string content)
        {
            if (string.IsNullOrEmpty(content))
            {
                return false;
            }

            return content.StartsWith(PrunedPrefix, StringComparison.Ordinal);
        }

        /// <summary>
        /// Prunes older tool message bodies in-place, oldest-first (index 0 up to lastToolCallsIndex),
        /// until the budget overflow is resolved or no more prunable older tool bodies remain.
        /// The freshest tool group (messages appearing after the last assistant message with non-empty tool_calls)
        /// is strictly protected: candidate tool messages must have an index strictly less than lastToolCallsIndex.
        /// If no assistant message with tool_calls is present, all tool bodies are candidates.
        /// Only messages with role == "tool" are considered.
        /// Returns the total number of characters freed.
        /// </summary>
        public static int PruneToolBodiesForBudget(List<JObject> messages, int requestChars, int limitChars, out int prunedCount)
        {
            prunedCount = 0;
            if (messages == null || messages.Count == 0)
            {
                return 0;
            }

            if (limitChars <= 0 || requestChars <= limitChars)
            {
                return 0;
            }

            // Find index of the LAST message with role == "assistant" that has a non-empty "tool_calls" JArray.
            // Tool messages appearing after this index form the freshest group and are protected from pruning.
            int lastToolCallsIndex = messages.Count;
            for (int i = messages.Count - 1; i >= 0; i--)
            {
                JObject msg = messages[i];
                if (msg == null)
                {
                    continue;
                }

                if (msg.Value<string>("role") == "assistant" &&
                    msg["tool_calls"] is JArray tcArray &&
                    tcArray.Count > 0)
                {
                    lastToolCallsIndex = i;
                    break;
                }
            }

            int neededChars = requestChars - limitChars;
            int totalFreed = 0;

            for (int i = 0; i < lastToolCallsIndex; i++)
            {
                JObject msg = messages[i];
                if (msg == null)
                {
                    continue;
                }

                string role = msg.Value<string>("role");
                if (role != "tool")
                {
                    continue;
                }

                JToken contentToken = msg["content"];
                if (contentToken == null || contentToken.Type != JTokenType.String)
                {
                    continue;
                }

                string content = contentToken.Value<string>();
                if (string.IsNullOrEmpty(content) || IsPruned(content))
                {
                    continue;
                }

                int origLen = content.Length;
                string placeholder = PlaceholderFor(origLen);
                int savings = origLen - placeholder.Length;
                if (savings <= 0)
                {
                    continue;
                }

                msg["content"] = placeholder;
                totalFreed += savings;
                prunedCount++;

                if (totalFreed >= neededChars)
                {
                    break;
                }
            }

            return totalFreed;
        }
    }
}
