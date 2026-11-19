using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace RimAssistant.Agent
{
    public sealed class PromptChange
    {
        public int Index;
        public string Old;
        public string New;
        public string Reason;
    }

    public static class PromptPatch
    {
        public const int MaxChanges = 5;

        public static string BuildInstruction()
        {
            return "Return STRICTLY a JSON array of system prompt changes of the format [{\"section\":\"...\",\"old\":\"...\",\"new\":\"...\",\"reason\":\"...\"}] with no text around it. old is the exact quotable fragment of the current prompt (byte-for-byte, including line breaks). No more than 5 changes. Do NOT change and do NOT propose changing the dry_run rule, security rules, the two-turn save_knowledge contract, or the kill/load/quit/console bans. If there is nothing to change, return [].";
        }

        public static List<JObject> BuildMessages(string currentPrompt, string hint)
        {
            string userHint = string.IsNullOrWhiteSpace(hint) ? "improve the wording without changing the meaning" : hint.Trim();
            string userContent = (currentPrompt ?? string.Empty) + "\n\n### TASK\nAuthor hint: " + userHint;

            return new List<JObject>
            {
                new JObject
                {
                    ["role"] = "system",
                    ["content"] = BuildInstruction()
                },
                new JObject
                {
                    ["role"] = "user",
                    ["content"] = userContent
                }
            };
        }

        public static (List<PromptChange> changes, string parseError) ParseChanges(string rawJson)
        {
            if (string.IsNullOrWhiteSpace(rawJson))
            {
                return (new List<PromptChange>(), "parse_error: empty input");
            }

            string text = rawJson.Trim();

            if (text.StartsWith("```json", StringComparison.OrdinalIgnoreCase))
            {
                text = text.Substring(7);
                int endFence = text.LastIndexOf("```", StringComparison.Ordinal);
                if (endFence >= 0)
                {
                    text = text.Substring(0, endFence);
                }
                text = text.Trim();
            }
            else if (text.StartsWith("```", StringComparison.Ordinal))
            {
                text = text.Substring(3);
                int endFence = text.LastIndexOf("```", StringComparison.Ordinal);
                if (endFence >= 0)
                {
                    text = text.Substring(0, endFence);
                }
                text = text.Trim();
            }

            int firstBracket = text.IndexOf('[');
            int lastBracket = text.LastIndexOf(']');
            if (firstBracket >= 0 && lastBracket > firstBracket)
            {
                text = text.Substring(firstBracket, lastBracket - firstBracket + 1);
            }

            JArray array;
            try
            {
                array = JArray.Parse(text);
            }
            catch (Exception ex)
            {
                return (new List<PromptChange>(), "parse_error: " + ex.Message);
            }

            var list = new List<PromptChange>();
            foreach (var token in array)
            {
                if (!(token is JObject obj))
                    continue;

                string oldVal = obj["old"]?.ToString();
                string newVal = obj["new"]?.ToString();

                if (string.IsNullOrEmpty(oldVal) || string.IsNullOrEmpty(newVal))
                    continue;

                string reason = obj["reason"]?.ToString() ?? string.Empty;

                list.Add(new PromptChange
                {
                    Index = list.Count,
                    Old = oldVal,
                    New = newVal,
                    Reason = reason
                });

                if (list.Count >= MaxChanges)
                    break;
            }

            return (list, null);
        }

        public static (string newText, List<string> skipped) ApplyChanges(string bodyText, List<PromptChange> accepted)
        {
            string current = bodyText ?? string.Empty;
            var skipped = new List<string>();

            if (accepted == null || accepted.Count == 0)
            {
                return (current, skipped);
            }

            var ordered = accepted.OrderBy(c => c.Index);
            foreach (var change in ordered)
            {
                if (change == null || string.IsNullOrEmpty(change.Old))
                {
                    skipped.Add("old not found: (empty)");
                    continue;
                }

                int idx = current.IndexOf(change.Old, StringComparison.Ordinal);
                if (idx < 0)
                {
                    string snippet = change.Old.Length <= 40 ? change.Old : change.Old.Substring(0, 40);
                    skipped.Add("old not found: " + snippet);
                    continue;
                }

                current = current.Substring(0, idx) + (change.New ?? string.Empty) + current.Substring(idx + change.Old.Length);
            }

            return (current, skipped);
        }
    }
}
