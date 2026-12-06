using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace RimAssistant.Agent
{
    /// <summary>
    /// Pure BCL accounting for the physical chat-completion request that leaves the mod:
    /// conversation messages (system + history + current user), the serialized tool schemas
    /// attached to every tool-calling call, and the tool results accumulated inside one
    /// AgentLoop run. No Verse dependencies.
    ///
    /// Measurement of the real registry (2026-11-05, game 1.6.4871, cheats off,
    /// knowledge-write off, 63 tools exposed; the same serialization RequestBuilder performs,
    /// JArray.FromObject(GetOpenAiTools()).ToString(Formatting.None)):
    ///   tool schemas = 26009 chars, tool descriptions alone = 5614 chars
    ///   (6182 chars with the hidden cheat and knowledge-write tools, which is the number
    ///   ToolDescriptionGateTests pins). With cheats on the blob grows to 28954 chars,
    ///   with cheats and knowledge-write on to 29608 chars.
    /// The measurement was taken on the built dll through an off-game probe
    /// (JToken.FromObject(tool).ToString(Formatting.None) per tool, summed 25945 for 63 tools;
    /// the blob adds the two brackets and the 62 separators) after the parameter-description
    /// compression of 2026-11-05, which cut 4032 chars (29977 -> 25945 per-tool sum,
    /// 30041 -> 26009 blob) without touching any tool name, parameter name, type, enum,
    /// required list or default.
    /// The schema blob is therefore ~4x the pinned description sum and is a fifth of the 124K
    /// default budget, which is why it must be measured instead of estimated. The default is
    /// paired with llama.cpp n_ctx >= 65536 tokens: 124K chars is ~31-39K tokens, and a smaller
    /// server context truncates the request (tracked via AgentLoop.LastFinishReason and
    /// context_truncated event on finish_reason="length").
    /// </summary>
    public static class ContextBudget
    {
        public const int CharsPerKChar = 1000;

        /// <summary>
        /// ModSettings.ContextLimitKChars factory default. Kept valid by the derived floor.
        /// 124K chars ~= 31-39K tokens, so the llama.cpp server must run n_ctx >= 65536;
        /// below that the server truncates the request (tracked via AgentLoop.LastFinishReason
        /// and context_truncated event on finish_reason="length"). MinimumContextKChars() and
        /// MaxContextKChars are unchanged by this value.
        /// </summary>
        public const int DefaultContextKChars = 124;

        /// <summary>Upper bound of the ModSettings numeric field (unchanged).</summary>
        public const int MaxContextKChars = 512;

        /// <summary>
        /// Slack the budget must leave for what the cascade cannot see: the JSON envelope,
        /// role keys, assistant tool_call wrappers ("id"/"type"/"function"/"arguments").
        /// </summary>
        public const int MinReserveChars = 512;

        /// <summary>
        /// A schema reservation is only taken when at least this much of the ceiling stays
        /// available for history. Below that the configured ceiling cannot hold the mod's own
        /// tool surface, and silently dropping every history turn would be worse than
        /// reporting the overflow: see EffectiveSchemaReserve.
        /// </summary>
        public const int MinHistoryHeadroomChars = 1024;

        /// <summary>
        /// Serialized size of the default tool surface, measured from production sources
        /// (see the class remark; measured 2026-11-10, default surface 65 tools, blob 29255; cheats on 32200; cheats+knowledge 32854).
        /// Guarded by ContextBudgetTests so it cannot rot into a fiction; the runtime always uses the measured value,
        /// this one only feeds the static floor used by settings and the UI.
        /// </summary>
        public const int PinnedToolSchemaChars = 27543;

        /// <summary>
        /// Real serialized size of the tool schemas as they are embedded into the request
        /// payload by RequestBuilder (payload["tools"] = JArray.FromObject(tools)).
        /// </summary>
        public static int SerializedToolSchemaChars(IEnumerable<object> tools)
        {
            if (tools == null)
            {
                return 0;
            }

            var array = new JArray();
            foreach (object tool in tools)
            {
                array.Add(JToken.FromObject(tool));
            }

            if (array.Count == 0)
            {
                return 0;
            }

            return array.ToString(Formatting.None).Length;
        }

        /// <summary>
        /// Chars that always occupy the request regardless of the cascade: the effective
        /// system prompt, the KNOWLEDGE INDEX budget and the JSON slack.
        /// </summary>
        public static int ConversationFloorChars(int systemPromptChars, int knowledgeIndexChars, int reserveChars)
        {
            return Positive(systemPromptChars) + Positive(knowledgeIndexChars) + Positive(reserveChars);
        }

        /// <summary>
        /// Chars the request costs before a single history turn is added: conversation floor
        /// plus the serialized tool schemas. A ContextLimitKChars below this value cannot be
        /// satisfied by any cascade — the ceiling is already overbooked by the tool surface.
        /// </summary>
        public static int RequestFloorChars(int systemPromptChars, int toolSchemaChars, int knowledgeIndexChars, int reserveChars)
        {
            return ConversationFloorChars(systemPromptChars, knowledgeIndexChars, reserveChars) + Positive(toolSchemaChars);
        }

        /// <summary>
        /// Production-derived lower bound for ModSettings.ContextLimitKChars, in K chars:
        /// the longest built-in system prompt plus the KNOWLEDGE INDEX budget plus slack.
        /// Replaces the old "1" floor, which allowed settings under which every request is
        /// rejected by ContextAssembler with "message too long".
        /// </summary>
        public static int MinimumContextKChars()
        {
            int promptChars = Math.Max(PromptSource.RussianBuiltin.Length, PromptSource.EnglishBuiltin.Length);
            return MinimumKChars(ConversationFloorChars(promptChars, KnowledgeIndexBlock.MaxBlockChars, MinReserveChars));
        }

        /// <summary>Rounds a char floor up to whole K chars (never below 1).</summary>
        public static int MinimumKChars(int floorChars)
        {
            if (floorChars <= 0)
            {
                return 1;
            }

            return (floorChars + CharsPerKChar - 1) / CharsPerKChar;
        }

        /// <summary>
        /// Clamps a stored/typed ContextLimitKChars value: unset (0/negative) falls back to the
        /// factory default, anything below the derived floor is raised to it, the ceiling stays
        /// untouched.
        /// </summary>
        public static int ClampKChars(int value)
        {
            int min = MinimumContextKChars();
            if (value <= 0)
            {
                return Math.Max(DefaultContextKChars, min);
            }

            if (value > MaxContextKChars)
            {
                return MaxContextKChars;
            }

            return Math.Max(value, min);
        }

        /// <summary>
        /// How many chars of the ceiling are held for the tool schemas in this request.
        /// The reservation is mandatory whenever the ceiling can hold prompt + schemas +
        /// headroom for history; when the ceiling is below that, the schemas alone already
        /// overbook it, so nothing is reserved and the overflow is reported through
        /// RequestChars instead of eating the whole conversation.
        /// </summary>
        public static int EffectiveSchemaReserve(int limitChars, int mandatoryChars, int toolSchemaChars)
        {
            if (limitChars <= 0 || toolSchemaChars <= 0)
            {
                return 0;
            }

            int room = limitChars - Positive(mandatoryChars) - Positive(toolSchemaChars);
            if (room < MinHistoryHeadroomChars)
            {
                return 0;
            }

            return Positive(toolSchemaChars);
        }

        /// <summary>
        /// Physical size of the request: cascade-fitted conversation + chars appended while the
        /// tool loop was running + the serialized schemas attached to this call.
        /// </summary>
        public static int RequestChars(int conversationChars, int toolSchemaChars, int appendedChars)
        {
            return Positive(conversationChars) + Positive(toolSchemaChars) + Positive(appendedChars);
        }

        private static int Positive(int value)
        {
            return value > 0 ? value : 0;
        }
    }
}
