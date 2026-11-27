using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RimAssistant.Tools;
using Xunit;

namespace RimAssistant.Tests
{
    public class KnowledgeCatalogTests
    {
        private static readonly string[] ExpectedTopicNames = new[]
        {
            "construction_playbook",
            "defense_setup",
            "farming_playbook",
            "food_security",
            "loadout_playbook",
            "power_setup",
            "production_chain",
            "research_path",
            "survival_checklist",
            "winter_prep"
        };

        private static string FindKnowledgeDir()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                var candidate = Path.Combine(dir.FullName, "Source", "Knowledge");
                if (Directory.Exists(candidate))
                {
                    return candidate;
                }
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException("Source/Knowledge directory not found from " + AppContext.BaseDirectory);
        }

        [Fact]
        public void Topics_ContainsAllExpectedPlaybooksInAlphabeticalOrder()
        {
            Assert.Equal(10, KnowledgeCatalog.Topics.Count);

            var actualNames = KnowledgeCatalog.Topics.Select(t => t.Name).ToList();
            Assert.Equal(ExpectedTopicNames, actualNames);

            var topicDict = KnowledgeCatalog.Topics.ToDictionary(t => t.Name, t => t.OneLine);
            Assert.Equal("Colony layout stages, room sizing, materials, and build rules", topicDict["construction_playbook"]);
            Assert.Equal("Soil patch selection, crop choices, plot sizing, blight and frost response", topicDict["farming_playbook"]);
            Assert.Equal("Emergency triage order and avoiding read-tool spam", topicDict["survival_checklist"]);
            Assert.Equal("Winter checklist: food buffer, parkas/tuques, heating/vents, winter power", topicDict["winter_prep"]);
            Assert.Equal("Combat protocol: pre-raid gear, cover, drafting, post-raid undraft", topicDict["defense_setup"]);
            Assert.Equal("Weapons, climate apparel, armor meta, trait checks, and bounded gear bills", topicDict["loadout_playbook"]);
            Assert.Equal("Bill deduplication, target vs forever modes, baseline stone/meal/apparel limits", topicDict["production_chain"]);
            Assert.Equal("Continuous research priority order from Electricity to Microelectronics", topicDict["research_path"]);
            Assert.Equal("Roofed batteries, wind/solar reliability, surplus check, blackout triage", topicDict["power_setup"]);
            Assert.Equal("Food alerts, day-1 foraging, hunt weapon gate, butchery and meal targets", topicDict["food_security"]);
        }

        [Fact]
        public void IsKnown_CaseInsensitive_AndRejectsUnknown()
        {
            foreach (var topic in ExpectedTopicNames)
            {
                Assert.True(KnowledgeCatalog.IsKnown(topic));
                Assert.True(KnowledgeCatalog.IsKnown(topic.ToUpperInvariant()));
                Assert.True(KnowledgeCatalog.IsKnown("  " + topic + "  "));
            }

            Assert.False(KnowledgeCatalog.IsKnown("nonexistent_topic"));
            Assert.False(KnowledgeCatalog.IsKnown(""));
            Assert.False(KnowledgeCatalog.IsKnown("   "));
            Assert.False(KnowledgeCatalog.IsKnown(null));
        }

        [Fact]
        public void Resolve_CustomOverEmbedded_AndFallsBackOnEmptyOrNull()
        {
            // custom > embedded
            Assert.Equal("custom text", KnowledgeCatalog.Resolve("custom text", "embedded text"));
            Assert.Equal("custom", KnowledgeCatalog.Resolve("custom", "embedded"));

            // empty / whitespace -> embedded
            Assert.Equal("embedded text", KnowledgeCatalog.Resolve("", "embedded text"));
            Assert.Equal("embedded text", KnowledgeCatalog.Resolve("   ", "embedded text"));
            Assert.Equal("embedded text", KnowledgeCatalog.Resolve("\t\r\n", "embedded text"));

            // null custom -> embedded
            Assert.Equal("embedded text", KnowledgeCatalog.Resolve(null, "embedded text"));
            Assert.Null(KnowledgeCatalog.Resolve(null, null));
        }

        [Fact]
        public void MarkdownFiles_AllExist_AndMeetCriteria()
        {
            string knowledgeDir = FindKnowledgeDir();

            foreach (var name in ExpectedTopicNames)
            {
                string filePath = Path.Combine(knowledgeDir, name + ".md");
                Assert.True(File.Exists(filePath), $"File {filePath} must exist");

                string content = File.ReadAllText(filePath);
                Assert.False(string.IsNullOrWhiteSpace(content), $"{filePath} must not be empty");
                Assert.True(content.Length <= 2500, $"{filePath} length {content.Length} must be <= 2500");
            }

            Assert.False(File.Exists(Path.Combine(knowledgeDir, "trade_route.md")),
                "trade_route.md should remain removed while caravan creation tools do not exist");

            string winterPrepContent = File.ReadAllText(Path.Combine(knowledgeDir, "winter_prep.md"));
            Assert.Contains("get_farming_overview", winterPrepContent);

            string survivalChecklistContent = File.ReadAllText(Path.Combine(knowledgeDir, "survival_checklist.md"));
            Assert.Contains("get_colony_alerts", survivalChecklistContent);
            Assert.Contains("get_colony_needs", survivalChecklistContent);
            Assert.Contains("1. Health", survivalChecklistContent);
            Assert.Contains("6. Housing", survivalChecklistContent);
            Assert.Contains("STOP", survivalChecklistContent);
        }

        private const int PlaybookSeedMinChars = 200;
        private const int PlaybookSeedMaxChars = 1150;

        [Fact]
        public void SeedStubFiles_LengthWithinPerTopicBudget()
        {
            string knowledgeDir = FindKnowledgeDir();
            foreach (var name in ExpectedTopicNames)
            {
                string filePath = Path.Combine(knowledgeDir, name + ".md");
                string content = File.ReadAllText(filePath);
                Assert.True(content.Length >= PlaybookSeedMinChars,
                            $"{name} must not be shorter than {PlaybookSeedMinChars} chars (got {content.Length})");
                Assert.True(content.Length <= PlaybookSeedMaxChars,
                            $"{name} is {content.Length} chars (limit {PlaybookSeedMaxChars})");
            }
        }

        [Fact]
        public void SeedStubFiles_PassKnowledgeGuard()
        {
            string knowledgeDir = FindKnowledgeDir();
            foreach (var name in ExpectedTopicNames)
            {
                string filePath = Path.Combine(knowledgeDir, name + ".md");
                string content = File.ReadAllText(filePath);
                string rejection = KnowledgeGuard.RejectForbiddenWords(content);
                Assert.Null(rejection);
            }
        }

        [Fact]
        public void SeedStubFiles_StartWithHeader_AndNameTheirVerifyingTool()
        {
            string knowledgeDir = FindKnowledgeDir();
            var expectedMarkers = new Dictionary<string, string>
            {
                { "construction_playbook", "get_base_overview" },
                { "defense_setup", "get_threat_summary" },
                { "farming_playbook", "get_farming_overview" },
                { "food_security", "get_farming_overview" },
                { "loadout_playbook", "get_pawn_details" },
                { "power_setup", "get_power_status" },
                { "production_chain", "list_work_tables" },
                { "research_path", "get_research_status" },
                { "survival_checklist", "get_colony_alerts" },
                { "winter_prep", "get_farming_overview" }
            };

            foreach (var name in ExpectedTopicNames)
            {
                string filePath = Path.Combine(knowledgeDir, name + ".md");
                string content = File.ReadAllText(filePath);

                using (var reader = new StringReader(content))
                {
                    string firstLine = reader.ReadLine();
                    Assert.NotNull(firstLine);
                    Assert.StartsWith("# ", firstLine);
                }

                Assert.True(expectedMarkers.ContainsKey(name), $"Missing expected marker for {name}");
                string marker = expectedMarkers[name];
                Assert.Contains(marker, content);
            }
        }
    }
}
