using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using RimAssistant.Core;

namespace RimAssistant.Agent
{
    /// <summary>
    /// Standard error constants for conversation operations.
    /// Pure BCL type.
    /// </summary>
    public static class ConversationErrors
    {
        public const string MessageTooLong = "message too long";
    }

    /// <summary>
    /// Represents a single historical conversation turn consisting of user prompt,
    /// optional tool calls made during the turn, and final assistant reply.
    /// Pure BCL type.
    /// </summary>
    public class ConversationTurn
    {
        public string UserText { get; set; }
        public string FinalText { get; set; }
        public List<string> ToolCallLines { get; set; } = new List<string>();
    }

    /// <summary>
    /// Result envelope for context budget assembly.
    /// Pure BCL type.
    /// </summary>
    public class AssembledContext
    {
        public List<JObject> Messages { get; set; } = new List<JObject>();
        public int UsedChars { get; set; }
        public bool Ok { get; set; }
        public string Error { get; set; }

        /// <summary>Serialized size of the tool schemas attached to the request (0 when unknown/not sent).</summary>
        public int ToolSchemaChars { get; set; }

        /// <summary>Part of the ceiling held for the tool schemas by this assembly.</summary>
        public int SchemaReserveChars { get; set; }
    }

    /// <summary>
    /// Assembles LLM prompt messages within a character budget using an overflow cascade.
    /// Pure BCL and Newtonsoft.Json implementation with no Verse dependencies.
    /// </summary>
    public static class ContextAssembler
    {
        public const int DefaultToolLineBudgetShortened = 120;

        /// <summary>
        /// Converts chronological chat entries into historical conversation turns.
        /// Ignores intermediate role="tool" entries as their summaries are preserved in assistant ToolCalls.
        /// </summary>
        /// <param name="entries">Chronological chat entries.</param>
        /// <returns>List of conversation turns in chronological order.</returns>
        public static List<ConversationTurn> ExtractTurns(IReadOnlyList<ChatEntry> entries)
        {
            var turns = new List<ConversationTurn>();
            if (entries == null || entries.Count == 0)
                return turns;

            ConversationTurn currentTurn = null;

            foreach (var entry in entries)
            {
                if (entry == null)
                    continue;

                string role = entry.Role?.ToLowerInvariant();

                if (role == "user")
                {
                    if (currentTurn != null)
                    {
                        turns.Add(currentTurn);
                    }

                    currentTurn = new ConversationTurn
                    {
                        UserText = entry.Content ?? string.Empty,
                        FinalText = string.Empty,
                        ToolCallLines = new List<string>()
                    };
                }
                else if (role == "assistant")
                {
                    if (currentTurn == null)
                    {
                        currentTurn = new ConversationTurn
                        {
                            UserText = string.Empty,
                            FinalText = entry.Content ?? string.Empty,
                            ToolCallLines = entry.ToolCalls != null ? new List<string>(entry.ToolCalls) : new List<string>()
                        };
                    }
                    else
                    {
                        currentTurn.FinalText = entry.Content ?? string.Empty;
                        if (entry.ToolCalls != null)
                        {
                            currentTurn.ToolCallLines = new List<string>(entry.ToolCalls);
                        }
                    }

                    turns.Add(currentTurn);
                    currentTurn = null;
                }
            }

            if (currentTurn != null)
            {
                turns.Add(currentTurn);
            }

            return turns;
        }

        /// <summary>
        /// Assembles messages for LLM completion within the specified character limit using the overflow cascade:
        /// 1. System prompt and current user prompt are always included in full.
        /// 2. If the user prompt alone (or system + user) exceeds limitChars, fails with "message too long".
        /// 3. History turns are included from newest to oldest as long as total content length &lt;= limitChars.
        /// 4. If zero turns fit, tool-call lines of candidate turns are shortened to 120 chars to attempt inclusion.
        /// </summary>
        /// <param name="systemPrompt">System prompt text.</param>
        /// <param name="currentUser">Current user prompt text.</param>
        /// <param name="historyNewestFirst">Historical conversation turns ordered newest first.</param>
        /// <param name="limitChars">Maximum total characters allowed across all message contents.</param>
        /// <returns>Assembled context with messages, character count, and status.</returns>
        public static AssembledContext Assemble(
            string systemPrompt,
            string currentUser,
            IReadOnlyList<ConversationTurn> historyNewestFirst,
            int limitChars)
        {
            return Assemble(systemPrompt, currentUser, historyNewestFirst, limitChars, 0);
        }

        /// <summary>
        /// Same cascade as above with one additional budget hold: the serialized tool schemas
        /// that ride on every tool-calling request. The schemas are dropped from the space
        /// available to history before the cascade starts, so old turns fall away earlier —
        /// the cascade order, the 120-char tool-line shortening and the "message too long"
        /// outcome are unchanged. When the ceiling cannot hold prompt + schemas + a minimal
        /// history headroom, nothing is reserved (see ContextBudget.EffectiveSchemaReserve) and
        /// the overbooked request is reported through ContextBudget.RequestChars instead.
        /// </summary>
        /// <param name="toolSchemaChars">Real serialized JSON size of GetOpenAiTools().</param>
        public static AssembledContext Assemble(
            string systemPrompt,
            string currentUser,
            IReadOnlyList<ConversationTurn> historyNewestFirst,
            int limitChars,
            int toolSchemaChars)
        {
            string sys = systemPrompt ?? string.Empty;
            string curUser = currentUser ?? string.Empty;

            int baseChars = sys.Length + curUser.Length;

            // Cascade step (c): if user message alone (or base context) exceeds the limit, fail immediately.
            if (curUser.Length > limitChars || baseChars > limitChars)
            {
                return new AssembledContext
                {
                    Messages = new List<JObject>(),
                    UsedChars = baseChars,
                    Ok = false,
                    Error = ConversationErrors.MessageTooLong,
                    ToolSchemaChars = toolSchemaChars,
                    SchemaReserveChars = 0
                };
            }

            int schemaReserve = ContextBudget.EffectiveSchemaReserve(limitChars, baseChars, toolSchemaChars);
            int budgetForHistory = limitChars - baseChars - schemaReserve;
            var candidateTurns = new List<(string userContent, string assistantContent)>();
            int historyChars = 0;

            if (historyNewestFirst != null && historyNewestFirst.Count > 0)
            {
                // Cascade step (a): drop oldest turns that exceed available budget
                foreach (var turn in historyNewestFirst)
                {
                    if (turn == null)
                        continue;

                    string uText = turn.UserText ?? string.Empty;
                    string aText = BuildAssistantContent(turn, maxToolLineLen: 0);
                    int turnChars = uText.Length + aText.Length;

                    if (historyChars + turnChars <= budgetForHistory)
                    {
                        candidateTurns.Add((uText, aText));
                        historyChars += turnChars;
                    }
                    else
                    {
                        break;
                    }
                }

                // Cascade step (b): if zero turns could fit, shorten tool lines to 120 chars and retry
                if (candidateTurns.Count == 0)
                {
                    historyChars = 0;
                    foreach (var turn in historyNewestFirst)
                    {
                        if (turn == null)
                            continue;

                        string uText = turn.UserText ?? string.Empty;
                        string aText = BuildAssistantContent(turn, maxToolLineLen: DefaultToolLineBudgetShortened);
                        int turnChars = uText.Length + aText.Length;

                        if (historyChars + turnChars <= budgetForHistory)
                        {
                            candidateTurns.Add((uText, aText));
                            historyChars += turnChars;
                        }
                        else
                        {
                            break;
                        }
                    }
                }
            }

            // Assemble messages: system, then included history oldest -> newest, then current user
            var messages = new List<JObject>
            {
                new JObject
                {
                    ["role"] = "system",
                    ["content"] = sys
                }
            };

            for (int i = candidateTurns.Count - 1; i >= 0; i--)
            {
                messages.Add(new JObject
                {
                    ["role"] = "user",
                    ["content"] = candidateTurns[i].userContent
                });

                messages.Add(new JObject
                {
                    ["role"] = "assistant",
                    ["content"] = candidateTurns[i].assistantContent
                });
            }

            messages.Add(new JObject
            {
                ["role"] = "user",
                ["content"] = curUser
            });

            int totalUsedChars = 0;
            foreach (var msg in messages)
            {
                totalUsedChars += msg["content"]?.ToString().Length ?? 0;
            }

            return new AssembledContext
            {
                Messages = messages,
                UsedChars = totalUsedChars,
                Ok = true,
                Error = null,
                ToolSchemaChars = toolSchemaChars,
                SchemaReserveChars = schemaReserve
            };
        }

        private static string BuildAssistantContent(ConversationTurn turn, int maxToolLineLen = 0)
        {
            var lines = new List<string>();

            if (turn.ToolCallLines != null)
            {
                foreach (var rawLine in turn.ToolCallLines)
                {
                    if (string.IsNullOrWhiteSpace(rawLine))
                        continue;

                    string line = rawLine;
                    if (maxToolLineLen > 0 && line.Length > maxToolLineLen)
                    {
                        line = SafeTruncate.TruncateWithSuffix(line, maxToolLineLen, "...");
                    }
                    lines.Add(line);
                }
            }

            if (!string.IsNullOrWhiteSpace(turn.FinalText))
            {
                lines.Add(turn.FinalText);
            }

            return string.Join("\n", lines);
        }
    }
}
