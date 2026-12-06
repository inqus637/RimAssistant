using System;
using System.Collections.Generic;
using System.Linq;
using RimAssistant.Agent;
using RimAssistant.Core;
using Xunit;

namespace RimAssistant.Tests
{
    /// <summary>
    /// KnowledgeIndexBlock: lazy-knowledge contract — the effective system prompt carries only
    /// the '; '-joined topic list of ALL entries (seed/agent/user), never entry bodies
    /// (full text is fetched by the agent via get_knowledge/get_playbook). Budget 600 chars,
    /// overflow trims at list boundaries with "...(+N more)"; empty store -> byte-for-byte absence.
    /// </summary>
    public class KnowledgeIndexBlockTests
    {
        [Fact]
        public void Build_NullOrNoTopics_ReturnsEmptyString()
        {
            Assert.Equal(string.Empty, KnowledgeIndexBlock.Build(null));
            Assert.Equal(string.Empty, KnowledgeIndexBlock.Build(new List<KnowledgeEntry>()));
            Assert.Equal(string.Empty, KnowledgeIndexBlock.Build(new List<KnowledgeEntry>
            {
                new KnowledgeEntry { Topic = null, Text = "no topic", Source = "user" },
                new KnowledgeEntry { Topic = "   ", Text = "blank topic", Source = "seed" }
            }));
        }

        [Fact]
        public void Build_ListsAllSources_TopicsOnly_EntryBodiesAbsent()
        {
            var entries = new List<KnowledgeEntry>
            {
                new KnowledgeEntry { Topic = "seed_topic", Text = "SEED_BODY_SECRET full seed text that must never leak into the prompt.", Source = "seed" },
                new KnowledgeEntry { Topic = "agent_topic", Text = "AGENT_BODY_SECRET full agent text that must never leak into the prompt.", Source = "agent" },
                new KnowledgeEntry { Topic = "user_topic", Text = "USER_BODY_SECRET full user note text that must never leak into the prompt.", Source = "user" }
            };

            string result = KnowledgeIndexBlock.Build(entries);

            Assert.StartsWith("\n\n### KNOWLEDGE INDEX\n// Knowledge base topics are available to the tools: full text via get_knowledge <topic> (playbook topics also via get_playbook).\n", result);
            Assert.Contains("agent_topic; seed_topic; user_topic", result);

            // Lazy loading contract: only titles — no entry bodies, no legacy USER NOTES block.
            Assert.DoesNotContain("SEED_BODY_SECRET", result);
            Assert.DoesNotContain("AGENT_BODY_SECRET", result);
            Assert.DoesNotContain("USER_BODY_SECRET", result);
            Assert.DoesNotContain("USER NOTES", result);
        }

        [Fact]
        public void Build_TopicOrdinalSorting_OrdersByOrdinal()
        {
            var entries = new List<KnowledgeEntry>
            {
                new KnowledgeEntry { Topic = "zeta", Text = "z", Source = "user" },
                new KnowledgeEntry { Topic = "Beta", Text = "B", Source = "seed" },
                new KnowledgeEntry { Topic = "alpha", Text = "a", Source = "agent" },
                new KnowledgeEntry { Topic = "Gamma", Text = "G", Source = "user" }
            };

            string result = KnowledgeIndexBlock.Build(entries);

            // Ordinal: 'B' (66) < 'G' (71) < 'a' (97) < 'z' (122)
            int posBeta = result.IndexOf("Beta", StringComparison.Ordinal);
            int posGamma = result.IndexOf("Gamma", StringComparison.Ordinal);
            int posAlpha = result.IndexOf("alpha", StringComparison.Ordinal);
            int posZeta = result.IndexOf("zeta", StringComparison.Ordinal);

            Assert.True(posBeta >= 0 && posGamma > posBeta && posAlpha > posGamma && posZeta > posAlpha,
                "topics must be sorted with StringComparer.Ordinal: " + result);
        }

        [Fact]
        public void Build_DuplicateTopics_ListedOnce()
        {
            var entries = new List<KnowledgeEntry>
            {
                new KnowledgeEntry { Topic = "rules", Text = "user copy", Source = "user" },
                new KnowledgeEntry { Topic = "rules", Text = "seed copy", Source = "seed" },
                new KnowledgeEntry { Topic = "other", Text = "x", Source = "agent" }
            };

            string result = KnowledgeIndexBlock.Build(entries);

            Assert.Equal(1, result.Split(new[] { "rules" }, StringSplitOptions.None).Length - 1);
            Assert.Contains("other", result);
        }

        [Fact]
        public void Build_BudgetOverflow_TrimsAtListBoundary_WithPlusNMore()
        {
            // 60 topics of 20 chars each — joined list far exceeds the 600-char budget.
            var entries = Enumerable.Range(0, 60)
                .Select(i => new KnowledgeEntry { Topic = $"topic_{i:D4}_abcdefghij", Text = new string('X', 500), Source = "seed" })
                .Cast<KnowledgeEntry>()
                .ToList();

            string result = KnowledgeIndexBlock.Build(entries);

            Assert.True(result.Length <= 600, $"block length {result.Length} exceeds budget 600");
            Assert.Matches(@"\.\.\.\(\+\d+ more\)$", result);

            int suffixStart = result.LastIndexOf("...(", StringComparison.Ordinal);
            string listedPart = result.Substring(result.LastIndexOf('\n') + 1, suffixStart - (result.LastIndexOf('\n') + 1));
            string[] kept = listedPart.Split(new[] { KnowledgeIndexBlock.Separator }, StringSplitOptions.None);

            // Cut at a list boundary: every kept topic is complete, suffix N counts the rest.
            Assert.All(kept, t => Assert.Matches(@"^topic_\d{4}_abcdefghij$", t));
            int keptCount = kept.Length;
            Assert.True(keptCount > 0 && keptCount < 60);
            Assert.EndsWith($"...(+{60 - keptCount} more)", result);
            Assert.Contains("topic_0000_abcdefghij", result);
            Assert.DoesNotContain("topic_0059_abcdefghij", result);
        }

        [Fact]
        public void Build_ExactlyAtBudget_NoSuffix()
        {
            // Fits entirely: no overflow marker must be present.
            var entries = new List<KnowledgeEntry>
            {
                new KnowledgeEntry { Topic = "alpha", Text = "a", Source = "user" },
                new KnowledgeEntry { Topic = "beta", Text = "b", Source = "seed" }
            };

            string result = KnowledgeIndexBlock.Build(entries);

            Assert.EndsWith("alpha; beta", result);
            Assert.DoesNotContain("more)", result);
        }
    }
}
