using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using RimAssistant.Core;

namespace RimAssistant.Agent
{
    /// <summary>
    /// Pure BCL helper building the read-only KNOWLEDGE INDEX block for the effective system
    /// prompt: a '; '-joined list of ALL knowledge topics (seed/agent/user), never entry bodies.
    /// The agent pulls full entry text lazily via get_knowledge/get_playbook tools.
    /// Hard budget: whole block &lt;= 600 chars — overflow trims the topic list at list
    /// boundaries and appends "...(+N more)". No entries -> string.Empty (the block is
    /// absent from the prompt byte-for-byte).
    /// </summary>
    public static class KnowledgeIndexBlock
    {
        public const int MaxBlockChars = 600;
        public const string Header = "\n\n### KNOWLEDGE INDEX\n";
        public const string Usage = "// Knowledge base topics are available to the tools: full text via get_knowledge <topic> (playbook topics also via get_playbook).\n";
        public const string Separator = "; ";

        public static string Build(IEnumerable<KnowledgeEntry> entries)
        {
            if (entries == null)
            {
                return string.Empty;
            }

            List<string> topics = entries
                .Where(e => e != null && !string.IsNullOrWhiteSpace(e.Topic))
                .Select(e => e.Topic)
                .Distinct(StringComparer.Ordinal)
                .OrderBy(t => t, StringComparer.Ordinal)
                .ToList();

            if (topics.Count == 0)
            {
                return string.Empty;
            }

            string prefix = Header + Usage;
            string all = string.Join(Separator, topics);
            if (prefix.Length + all.Length <= MaxBlockChars)
            {
                return prefix + all;
            }

            // Overflow: keep the maximal prefix of the ordinal-sorted list that still fits
            // together with the "...(+N more)" tail; the cut is always at a list boundary.
            int included = 0;
            int partLen = 0;
            while (included < topics.Count)
            {
                int add = (included == 0 ? 0 : Separator.Length) + topics[included].Length;
                int suffixLen = OverflowSuffixLength(topics.Count - included - 1);
                if (prefix.Length + partLen + add + suffixLen > MaxBlockChars)
                {
                    break;
                }
                partLen += add;
                included++;
            }

            var sb = new StringBuilder(prefix);
            sb.Append(string.Join(Separator, topics.Take(included)));
            sb.Append(BuildOverflowSuffix(topics.Count - included));
            return sb.ToString();
        }

        private static string BuildOverflowSuffix(int remaining)
        {
            return $"...(+{remaining} more)";
        }

        private static int OverflowSuffixLength(int remaining)
        {
            return BuildOverflowSuffix(remaining).Length;
        }
    }
}
