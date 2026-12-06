using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using RimAssistant.Core;
using RimAssistant.Tools;
using Xunit;

namespace RimAssistant.Tests
{
    public class KnowledgeStoreTests
    {
        [Fact]
        public void Crud_BasicOperations_WorkCorrectly()
        {
            KnowledgeStore.Reset();

            bool upserted = KnowledgeStore.TryUpsert("colony_layout", "Build freezer near farm.", "agent", 100, out string error, out string oldPreview);
            Assert.True(upserted, error);
            Assert.Null(error);
            Assert.Null(oldPreview);

            bool retrieved = KnowledgeStore.TryGet("colony_layout", out var entry);
            Assert.True(retrieved);
            Assert.Equal("colony_layout", entry.Topic);
            Assert.Equal("Build freezer near farm.", entry.Text);
            Assert.Equal("agent", entry.Source);
            Assert.Equal(100, entry.CreatedTick);

            Assert.False(KnowledgeStore.TryGet("non_existent", out _));

            var list = KnowledgeStore.List();
            Assert.Single(list);
            Assert.Equal("colony_layout", list[0].Topic);

            bool deleted = KnowledgeStore.Delete("colony_layout");
            Assert.True(deleted);
            Assert.False(KnowledgeStore.TryGet("colony_layout", out _));
            Assert.False(KnowledgeStore.Delete("colony_layout"));
            Assert.Empty(KnowledgeStore.List());
        }

        [Fact]
        public void Overwrite_ReturnsOldPreviewOf120Chars()
        {
            KnowledgeStore.Reset();

            string longText = new string('A', 150);
            bool created = KnowledgeStore.TryUpsert("notes", longText, "user", 50, out string err1, out string oldPreview1);
            Assert.True(created, err1);
            Assert.Null(oldPreview1);

            bool overwritten = KnowledgeStore.TryUpsert("notes", "New short text.", "agent", 120, out string err2, out string oldPreview2);
            Assert.True(overwritten, err2);
            Assert.NotNull(oldPreview2);
            Assert.Equal(120, oldPreview2.Length);
            Assert.Equal(new string('A', 120), oldPreview2);

            Assert.True(KnowledgeStore.TryGet("notes", out var current));
            Assert.Equal("New short text.", current.Text);
            Assert.Equal("agent", current.Source);
            Assert.Equal(120, current.CreatedTick);
        }

        [Fact]
        public void UpsertPreservingSource_KeepsExistingSourceAndDefaultsNewToUser()
        {
            KnowledgeStore.Reset();

            Assert.True(KnowledgeStore.TryUpsert("winter_prep", "factory text", "seed", 0, out string errSeed, out _), errSeed);
            Assert.True(KnowledgeStore.TryUpsertPreservingSource("winter_prep", "edited text", "user", 10, out string errEdit, out _), errEdit);
            Assert.True(KnowledgeStore.TryGet("winter_prep", out var edited));
            Assert.Equal("edited text", edited.Text);
            Assert.Equal("seed", edited.Source);

            Assert.True(KnowledgeStore.TryUpsertPreservingSource("new_note", "fresh note", "user", 11, out string errNew, out _), errNew);
            Assert.True(KnowledgeStore.TryGet("new_note", out var created));
            Assert.Equal("user", created.Source);
        }

        [Fact]
        public void Limit4K_EnforcesPerEntryCap()
        {
            KnowledgeStore.Reset();

            string text4001 = new string('z', 4001);
            bool failed = KnowledgeStore.TryUpsert("too_long", text4001, "agent", 0, out string err, out _);
            Assert.False(failed);
            Assert.Contains("4000", err);

            string text4000 = new string('z', 4000);
            bool ok = KnowledgeStore.TryUpsert("exact_limit", text4000, "agent", 0, out string errOk, out _);
            Assert.True(ok, errOk);
            Assert.Equal(4000, KnowledgeStore.TotalChars());
        }

        [Fact]
        public void Limit50_EnforcesMaxEntries()
        {
            KnowledgeStore.Reset();

            for (int i = 1; i <= 50; i++)
            {
                bool added = KnowledgeStore.TryUpsert($"topic_{i}", $"Content for topic {i}", "agent", i, out string err, out _);
                Assert.True(added, err);
            }

            Assert.Equal(50, KnowledgeStore.List().Count);

            bool failed51 = KnowledgeStore.TryUpsert("topic_51", "Overflow entry", "agent", 51, out string err51, out _);
            Assert.False(failed51);
            Assert.Equal("knowledge base is full (50 entries)", err51);

            // Updating an existing entry at max capacity must still succeed
            bool updated = KnowledgeStore.TryUpsert("topic_1", "Updated content", "agent", 100, out string errUpdate, out _);
            Assert.True(updated, errUpdate);
            Assert.Equal(50, KnowledgeStore.List().Count);
        }

        [Fact]
        public void Limit64K_EnforcesTotalCharsCap()
        {
            KnowledgeStore.Reset();

            // Insert 16 entries of 4000 chars = 64,000 chars
            for (int i = 1; i <= 16; i++)
            {
                string text = new string('c', 4000);
                bool added = KnowledgeStore.TryUpsert($"chunk_{i}", text, "agent", 0, out string err, out _);
                Assert.True(added, err);
            }

            Assert.Equal(64000, KnowledgeStore.TotalChars());

            // 65536 - 64000 = 1536 chars remaining budget. Trying to add 2000 chars must fail.
            string text2000 = new string('d', 2000);
            bool failed = KnowledgeStore.TryUpsert("chunk_17", text2000, "agent", 0, out string errOverflow, out _);
            Assert.False(failed);
            Assert.Contains("knowledge base size limit", errOverflow);

            // Adding within remaining budget (1000 chars) must succeed.
            string text1000 = new string('d', 1000);
            bool ok = KnowledgeStore.TryUpsert("chunk_17", text1000, "agent", 0, out string errOk, out _);
            Assert.True(ok, errOk);
            Assert.Equal(65000, KnowledgeStore.TotalChars());
        }

        [Fact]
        public void Validation_RejectsEmptyWhitespaceAndInvalidTopicOrText()
        {
            KnowledgeStore.Reset();

            Assert.False(KnowledgeStore.TryUpsert(null, "content", "agent", 0, out _, out _));
            Assert.False(KnowledgeStore.TryUpsert("", "content", "agent", 0, out _, out _));
            Assert.False(KnowledgeStore.TryUpsert("   ", "content", "agent", 0, out _, out _));

            Assert.False(KnowledgeStore.TryUpsert("valid_topic", null, "agent", 0, out _, out _));
            Assert.False(KnowledgeStore.TryUpsert("valid_topic", "", "agent", 0, out _, out _));
            Assert.False(KnowledgeStore.TryUpsert("valid_topic", "   ", "agent", 0, out _, out _));

            // Topic with spaces
            Assert.False(KnowledgeStore.TryUpsert("topic with space", "content", "agent", 0, out string errSpace, out _));
            Assert.Contains("without spaces", errSpace);

            // Topic with special characters
            Assert.False(KnowledgeStore.TryUpsert("topic$special", "content", "agent", 0, out string errSpecial, out _));
            Assert.Contains("letters, digits, '_' or '-'", errSpecial);

            // Topic exceeding 120 characters
            string longTopic = new string('t', 121);
            Assert.False(KnowledgeStore.TryUpsert(longTopic, "content", "agent", 0, out string errLong, out _));
            Assert.Contains("120", errLong);

            // Valid topic with hyphen and underscore
            Assert.True(KnowledgeStore.TryUpsert("valid-topic_123", "content", "agent", 0, out string errValid, out _), errValid);
        }

        [Fact]
        public void XmlRoundTrip_PreservesAllFieldsAndHandlesCorruptXml()
        {
            var entries = new List<KnowledgeEntry>
            {
                new KnowledgeEntry { Topic = "farming", Text = "Grow rice first, then corn.", Source = "agent", CreatedTick = 1200 },
                new KnowledgeEntry { Topic = "defense", Text = "Use sandbags & stone walls <chokepoint>.", Source = "user", CreatedTick = 3400 }
            };

            string xml = KnowledgeStore.ToXml(entries);
            Assert.Contains("<KnowledgeBase>", xml);
            Assert.Contains("topic=\"farming\"", xml);
            Assert.Contains("topic=\"defense\"", xml);
            Assert.Contains("&lt;chokepoint&gt;", xml);

            var loaded = KnowledgeStore.FromXml(xml);
            Assert.Equal(2, loaded.Count);

            var farming = loaded.FirstOrDefault(e => e.Topic == "farming");
            Assert.NotNull(farming);
            Assert.Equal("Grow rice first, then corn.", farming.Text);
            Assert.Equal("agent", farming.Source);
            Assert.Equal(1200, farming.CreatedTick);

            var defense = loaded.FirstOrDefault(e => e.Topic == "defense");
            Assert.NotNull(defense);
            Assert.Equal("Use sandbags & stone walls <chokepoint>.", defense.Text);
            Assert.Equal("user", defense.Source);
            Assert.Equal(3400, defense.CreatedTick);

            // Corrupt or empty XML handling
            Assert.Empty(KnowledgeStore.FromXml(null));
            Assert.Empty(KnowledgeStore.FromXml(""));
            Assert.Empty(KnowledgeStore.FromXml("not xml"));
            Assert.Empty(KnowledgeStore.FromXml("<KnowledgeBase><unclosed>"));
            Assert.Empty(KnowledgeStore.FromXml("<OtherRoot><entry topic=\"x\"><text>y</text></entry></OtherRoot>"));

            // Entry without text or without topic is skipped
            string missingTextXml = "<KnowledgeBase><entry topic=\"t1\"></entry><entry topic=\"\"><text>text</text></entry></KnowledgeBase>";
            Assert.Empty(KnowledgeStore.FromXml(missingTextXml));

            // Load caps at 50 entries
            var manyEntries = Enumerable.Range(1, 60)
                .Select(i => new KnowledgeEntry { Topic = $"topic_{i}", Text = $"text {i}", Source = "agent", CreatedTick = i });
            string manyXml = KnowledgeStore.ToXml(manyEntries);
            var capped = KnowledgeStore.FromXml(manyXml);
            Assert.Equal(50, capped.Count);
        }

        [Fact]
        public async Task Concurrency_ThreadSafeUnderHighLoad()
        {
            KnowledgeStore.Reset();

            const int threadCount = 8;
            const int operationsPerThread = 20;

            var tasks = Enumerable.Range(0, threadCount).Select(t => Task.Run(() =>
            {
                for (int i = 0; i < operationsPerThread; i++)
                {
                    string topic = $"t_{t}_{i}";
                    KnowledgeStore.TryUpsert(topic, $"Content for {topic}", "agent", i, out _, out _);
                    KnowledgeStore.TryGet(topic, out _);
                    KnowledgeStore.TotalChars();
                    KnowledgeStore.List();
                }
            })).ToArray();

            await Task.WhenAll(tasks);

            Assert.True(KnowledgeStore.List().Count <= KnowledgeStore.MaxEntries);
            Assert.True(KnowledgeStore.TotalChars() <= KnowledgeStore.MaxTotalChars);
        }

        [Fact]
        public void Load_FileWithoutSeededFlag_DoesNotAutoSeedOrModifyFile()
        {
            KnowledgeStore.SeedProvider = null;
            KnowledgeStore.Reset();
            KnowledgeStore.Seeded = false;

            string tempFile = Path.Combine(Path.GetTempPath(), "ra_test_knowledge_" + Guid.NewGuid().ToString("N") + ".xml");
            try
            {
                var initialEntries = new List<KnowledgeEntry>
                {
                    new KnowledgeEntry { Topic = "user_note", Text = "Remember this", Source = "user", CreatedTick = 10 }
                };
                string xmlWithoutFlag = KnowledgeStore.ToXml(initialEntries, false);
                File.WriteAllText(tempFile, xmlWithoutFlag, Encoding.UTF8);

                KnowledgeStore.ConfigPathProvider = () => tempFile;
                KnowledgeStore.SeedProvider = () => Enumerable.Range(1, 8)
                    .Select(i => new KnowledgeEntry { Topic = $"seed_{i}", Text = $"seed content {i}" });

                bool loaded = KnowledgeStore.Load();
                Assert.True(loaded);

                var list = KnowledgeStore.List();
                Assert.Single(list);
                Assert.Equal("user_note", list[0].Topic);
                Assert.DoesNotContain(list, e => e.Source == "seed");
                Assert.False(KnowledgeStore.Seeded);

                string fileOnDisk = File.ReadAllText(tempFile, Encoding.UTF8);
                Assert.DoesNotContain("<seeded>true</seeded>", fileOnDisk);
                Assert.DoesNotContain("<seeded>", fileOnDisk);
            }
            finally
            {
                KnowledgeStore.ConfigPathProvider = null;
                KnowledgeStore.SeedProvider = null;
                KnowledgeStore.Seeded = false;
                KnowledgeStore.Reset();
                if (File.Exists(tempFile))
                {
                    File.Delete(tempFile);
                }
            }
        }

        [Fact]
        public void Load_MissingConfigFile_DoesNotAutoCreateOrSeed()
        {
            KnowledgeStore.SeedProvider = null;
            KnowledgeStore.Reset();
            KnowledgeStore.Seeded = false;

            string tempFile = Path.Combine(Path.GetTempPath(), "ra_test_knowledge_" + Guid.NewGuid().ToString("N") + ".xml");
            try
            {
                if (File.Exists(tempFile))
                {
                    File.Delete(tempFile);
                }

                KnowledgeStore.ConfigPathProvider = () => tempFile;
                KnowledgeStore.SeedProvider = () => Enumerable.Range(1, 8)
                    .Select(i => new KnowledgeEntry { Topic = $"topic_{i}", Text = $"seed content {i}" });

                bool loaded = KnowledgeStore.Load();
                Assert.True(loaded);

                Assert.Empty(KnowledgeStore.List());
                Assert.False(KnowledgeStore.Seeded);
                Assert.False(File.Exists(tempFile));
            }
            finally
            {
                KnowledgeStore.ConfigPathProvider = null;
                KnowledgeStore.SeedProvider = null;
                KnowledgeStore.Seeded = false;
                KnowledgeStore.Reset();
                if (File.Exists(tempFile))
                {
                    File.Delete(tempFile);
                }
            }
        }

        [Fact]
        public void Load_FileWithSeededFlag_PreservesSeededTrueAndLoadsEntries()
        {
            KnowledgeStore.SeedProvider = null;
            KnowledgeStore.Reset();
            KnowledgeStore.Seeded = false;

            string tempFile = Path.Combine(Path.GetTempPath(), "ra_test_knowledge_" + Guid.NewGuid().ToString("N") + ".xml");
            try
            {
                var entries = new List<KnowledgeEntry>
                {
                    new KnowledgeEntry { Topic = "base_guide", Text = "Factory guide text", Source = "seed", CreatedTick = 0 },
                    new KnowledgeEntry { Topic = "custom_note", Text = "Colony defense plan", Source = "user", CreatedTick = 100 }
                };
                string xml = KnowledgeStore.ToXml(entries, seeded: true);
                File.WriteAllText(tempFile, xml, Encoding.UTF8);

                KnowledgeStore.ConfigPathProvider = () => tempFile;
                KnowledgeStore.SeedProvider = () => Enumerable.Range(1, 8)
                    .Select(i => new KnowledgeEntry { Topic = $"seed_{i}", Text = $"seed content {i}" });

                bool loaded = KnowledgeStore.Load();
                Assert.True(loaded);

                Assert.True(KnowledgeStore.Seeded);
                var list = KnowledgeStore.List();
                Assert.Equal(2, list.Count);
                Assert.True(KnowledgeStore.TryGet("base_guide", out var baseGuide));
                Assert.Equal("seed", baseGuide.Source);
                Assert.Equal("Factory guide text", baseGuide.Text);
                Assert.True(KnowledgeStore.TryGet("custom_note", out var customNote));
                Assert.Equal("user", customNote.Source);
            }
            finally
            {
                KnowledgeStore.ConfigPathProvider = null;
                KnowledgeStore.SeedProvider = null;
                KnowledgeStore.Seeded = false;
                KnowledgeStore.Reset();
                if (File.Exists(tempFile))
                {
                    File.Delete(tempFile);
                }
            }
        }

        [Fact]
        public void RestoreFromSeed_InsertsSeedEntriesAndWritesSeededFlag()
        {
            KnowledgeStore.SeedProvider = null;
            KnowledgeStore.Reset();
            KnowledgeStore.Seeded = false;

            string tempFile = Path.Combine(Path.GetTempPath(), "ra_test_knowledge_" + Guid.NewGuid().ToString("N") + ".xml");
            try
            {
                KnowledgeStore.ConfigPathProvider = () => tempFile;
                KnowledgeStore.SeedProvider = () => Enumerable.Range(1, 8)
                    .Select(i => new KnowledgeEntry { Topic = $"factory_{i}", Text = $"seed content {i}" });

                Assert.False(KnowledgeStore.Seeded);
                Assert.Empty(KnowledgeStore.List());

                int restored = KnowledgeStore.RestoreFromSeed();
                Assert.Equal(8, restored);
                Assert.True(KnowledgeStore.Seeded);

                var list = KnowledgeStore.List();
                Assert.Equal(8, list.Count);
                foreach (var entry in list)
                {
                    Assert.Equal("seed", entry.Source);
                }

                bool saved = KnowledgeStore.Save();
                Assert.True(saved);
                Assert.True(File.Exists(tempFile));
                string content = File.ReadAllText(tempFile, Encoding.UTF8);
                Assert.Contains("<seeded>true</seeded>", content);
            }
            finally
            {
                KnowledgeStore.ConfigPathProvider = null;
                KnowledgeStore.SeedProvider = null;
                KnowledgeStore.Seeded = false;
                KnowledgeStore.Reset();
                if (File.Exists(tempFile))
                {
                    File.Delete(tempFile);
                }
            }
        }

        [Fact]
        public void XmlRoundTrip_SeededFlag()
        {
            var entries = new List<KnowledgeEntry>
            {
                new KnowledgeEntry { Topic = "t1", Text = "content 1", Source = "seed", CreatedTick = 0 },
                new KnowledgeEntry { Topic = "t2", Text = "content 2", Source = "user", CreatedTick = 500 }
            };

            string xmlWithFlag = KnowledgeStore.ToXml(entries, true);
            Assert.Contains("<seeded>true</seeded>", xmlWithFlag);

            var loadedWithFlag = KnowledgeStore.FromXml(xmlWithFlag, out bool seededTrue);
            Assert.True(seededTrue);
            Assert.Equal(2, loadedWithFlag.Count);
            Assert.Equal("content 1", loadedWithFlag.First(e => e.Topic == "t1").Text);
            Assert.Equal("content 2", loadedWithFlag.First(e => e.Topic == "t2").Text);

            string xmlWithoutFlag = KnowledgeStore.ToXml(entries);
            Assert.DoesNotContain("<seeded>", xmlWithoutFlag);

            var loadedWithoutFlag = KnowledgeStore.FromXml(xmlWithoutFlag, out bool seededFalse);
            Assert.False(seededFalse);
            Assert.Equal(2, loadedWithoutFlag.Count);
        }

        [Fact]
        public void Delete_SeedEntry_Works()
        {
            KnowledgeStore.SeedProvider = null;
            KnowledgeStore.Reset();
            KnowledgeStore.Seeded = false;

            string tempFile = Path.Combine(Path.GetTempPath(), "ra_test_knowledge_" + Guid.NewGuid().ToString("N") + ".xml");
            try
            {
                KnowledgeStore.ConfigPathProvider = () => tempFile;
                KnowledgeStore.SeedProvider = () => new[]
                {
                    new KnowledgeEntry { Topic = "seed_topic", Text = "seed text", Source = "seed", CreatedTick = 0 }
                };

                KnowledgeStore.RestoreFromSeed();
                Assert.True(KnowledgeStore.TryGet("seed_topic", out var seedEntry));
                Assert.Equal("seed", seedEntry.Source);

                bool deleted = KnowledgeStore.Delete("seed_topic");
                Assert.True(deleted);
                Assert.False(KnowledgeStore.TryGet("seed_topic", out _));
            }
            finally
            {
                KnowledgeStore.ConfigPathProvider = null;
                KnowledgeStore.SeedProvider = null;
                KnowledgeStore.Seeded = false;
                KnowledgeStore.Reset();
                if (File.Exists(tempFile))
                {
                    File.Delete(tempFile);
                }
            }
        }

        [Fact]
        public void RestoreFromSeed_OverwritesExistingAndRevivesDeleted()
        {
            KnowledgeStore.SeedProvider = null;
            KnowledgeStore.Reset();
            KnowledgeStore.Seeded = false;

            string tempFile = Path.Combine(Path.GetTempPath(), "ra_test_knowledge_" + Guid.NewGuid().ToString("N") + ".xml");
            try
            {
                KnowledgeStore.ConfigPathProvider = () => tempFile;
                KnowledgeStore.SeedProvider = () => Enumerable.Range(1, 8)
                    .Select(i => new KnowledgeEntry { Topic = $"topic_{i}", Text = $"factory text {i}" });

                int initialCount = KnowledgeStore.RestoreFromSeed();
                Assert.Equal(8, initialCount);
                Assert.Equal(8, KnowledgeStore.List().Count);

                bool deleted = KnowledgeStore.Delete("topic_1");
                Assert.True(deleted);
                Assert.False(KnowledgeStore.TryGet("topic_1", out _));

                bool upserted = KnowledgeStore.TryUpsert("topic_2", "user modified text", "user", 500, out string err, out _);
                Assert.True(upserted, err);
                Assert.True(KnowledgeStore.TryGet("topic_2", out var modifiedEntry));
                Assert.Equal("user", modifiedEntry.Source);
                Assert.Equal("user modified text", modifiedEntry.Text);

                int restoredCount = KnowledgeStore.RestoreFromSeed();
                Assert.Equal(8, restoredCount);

                var list = KnowledgeStore.List();
                Assert.Equal(8, list.Count);

                Assert.True(KnowledgeStore.TryGet("topic_1", out var revivedEntry));
                Assert.Equal("factory text 1", revivedEntry.Text);
                Assert.Equal("seed", revivedEntry.Source);

                Assert.True(KnowledgeStore.TryGet("topic_2", out var restoredEntry));
                Assert.Equal("factory text 2", restoredEntry.Text);
                Assert.Equal("seed", restoredEntry.Source);
            }
            finally
            {
                KnowledgeStore.ConfigPathProvider = null;
                KnowledgeStore.SeedProvider = null;
                KnowledgeStore.Seeded = false;
                KnowledgeStore.Reset();
                if (File.Exists(tempFile))
                {
                    File.Delete(tempFile);
                }
            }
        }

        [Fact]
        public void RestoreFromSeed_BypassesGuard()
        {
            KnowledgeStore.SeedProvider = null;
            KnowledgeStore.Reset();
            KnowledgeStore.Seeded = false;

            try
            {
                KnowledgeStore.SeedProvider = () => new[]
                {
                    new KnowledgeEntry { Topic = "combat_drills", Text = "kill all threats immediately", Source = "seed", CreatedTick = 0 }
                };

                int count = KnowledgeStore.RestoreFromSeed();
                Assert.Equal(1, count);

                Assert.True(KnowledgeStore.TryGet("combat_drills", out var entry));
                Assert.Equal("kill all threats immediately", entry.Text);
                Assert.Equal("seed", entry.Source);
            }
            finally
            {
                KnowledgeStore.SeedProvider = null;
                KnowledgeStore.Seeded = false;
                KnowledgeStore.Reset();
            }
        }

        [Fact]
        public void RestoreFromSeed_NullProvider_ReturnsZero()
        {
            KnowledgeStore.SeedProvider = null;
            KnowledgeStore.Reset();
            KnowledgeStore.Seeded = false;

            try
            {
                int count = KnowledgeStore.RestoreFromSeed();
                Assert.Equal(0, count);
            }
            finally
            {
                KnowledgeStore.SeedProvider = null;
                KnowledgeStore.Seeded = false;
                KnowledgeStore.Reset();
            }
        }

        [Fact]
        public void FromXml_CorruptDocument_SetsParseError()
        {
            KnowledgeStore.FromXml("not xml", out _, out bool errA);
            Assert.True(errA);

            KnowledgeStore.FromXml("<KnowledgeBase><unclosed>", out _, out bool errB);
            Assert.True(errB);

            KnowledgeStore.FromXml("<OtherRoot><entry topic=\"x\"><text>y</text></entry></OtherRoot>", out _, out bool errC);
            Assert.True(errC);

            // Empty document is not corruption
            KnowledgeStore.FromXml("", out _, out bool errD);
            Assert.False(errD);

            // Our root with empty content is a valid (empty) store
            KnowledgeStore.FromXml("<KnowledgeBase />", out _, out bool errE);
            Assert.False(errE);
        }

        [Fact]
        public void Load_CorruptFile_PreservedAsBak_EmptyStore()
        {
            KnowledgeStore.SeedProvider = null;
            KnowledgeStore.Reset();
            KnowledgeStore.Seeded = false;

            string tempFile = Path.Combine(Path.GetTempPath(), "ra_test_knowledge_" + Guid.NewGuid().ToString("N") + ".xml");
            string logged = null;
            try
            {
                File.WriteAllText(tempFile, "<KnowledgeBase><unclosed>", Encoding.UTF8);
                KnowledgeStore.ConfigPathProvider = () => tempFile;
                KnowledgeStore.ErrorLogger = msg => logged = msg;
                KnowledgeStore.SeedProvider = () => new[]
                {
                    new KnowledgeEntry { Topic = "seed_topic", Text = "seed text", Source = "seed", CreatedTick = 0 }
                };

                bool loaded = KnowledgeStore.Load();
                Assert.True(loaded);

                // Corrupt content preserved for recovery; auto-seed disabled by design
                Assert.True(File.Exists(tempFile + ".bak"));
                Assert.Equal("<KnowledgeBase><unclosed>", File.ReadAllText(tempFile + ".bak", Encoding.UTF8));
                Assert.False(File.Exists(tempFile));

                // Store stays empty and unseeded
                Assert.Empty(KnowledgeStore.List());
                Assert.False(KnowledgeStore.Seeded);
                Assert.NotNull(logged);
                Assert.Contains(".bak", logged);
            }
            finally
            {
                KnowledgeStore.ConfigPathProvider = null;
                KnowledgeStore.SeedProvider = null;
                KnowledgeStore.ErrorLogger = null;
                KnowledgeStore.Seeded = false;
                KnowledgeStore.Reset();
                foreach (var f in new[] { tempFile, tempFile + ".bak" })
                {
                    if (File.Exists(f))
                    {
                        File.Delete(f);
                    }
                }
            }
        }

        [Fact]
        public void RoundTrip_RussianTextAndEmoji_PreservedAcrossSaveAndLoad_WithUtf8XmlDeclaration()
        {
            KnowledgeStore.Reset();
            string tempFile = Path.Combine(Path.GetTempPath(), "ra_test_knowledge_ru_" + Guid.NewGuid().ToString("N") + ".xml");
            try
            {
                KnowledgeStore.ConfigPathProvider = () => tempFile;

                string topic = "defense_ru";
                string content = "\u0422\u0430\u043a\u0442\u0438\u043a\u0430 \u043e\u0431\u043e\u0440\u043e\u043d\u044b \u043a\u043e\u043b\u043e\u043d\u0438\u0438 🛡️: \u043f\u043e\u0441\u0442\u0440\u043e\u0438\u0442\u044c \u0442\u0443\u0440\u0435\u043b\u0438 🔫 \u0438 \u0431\u0443\u043d\u043a\u0435\u0440 🧱.\n" +
                                 "\u0417\u0438\u043c\u043e\u0439 \u0434\u0435\u0440\u0436\u0430\u0442\u044c \u0442\u0435\u043c\u043f\u0435\u0440\u0430\u0442\u0443\u0440\u0443 +21°C 🔥. \u041f\u0440\u0438\u0432\u0435\u0442 \u043e\u0442 \u043a\u043e\u043b\u043e\u043d\u0438\u0441\u0442\u043e\u0432!";

                bool upsertOk = KnowledgeStore.TryUpsert(topic, content, "user", 150, out string error, out _);
                Assert.True(upsertOk, error);

                // Save to file
                bool saved = KnowledgeStore.Save();
                Assert.True(saved);

                // Check disk content: XML declaration has encoding="utf-8"
                Assert.True(File.Exists(tempFile));
                string diskContent = File.ReadAllText(tempFile, Encoding.UTF8);
                Assert.Contains("encoding=\"utf-8\"", diskContent);
                Assert.Contains("\u0422\u0430\u043a\u0442\u0438\u043a\u0430 \u043e\u0431\u043e\u0440\u043e\u043d\u044b \u043a\u043e\u043b\u043e\u043d\u0438\u0438 🛡️", diskContent);

                // Reset memory state and reload from disk
                KnowledgeStore.Reset();
                Assert.Empty(KnowledgeStore.List());

                bool loaded = KnowledgeStore.Load();
                Assert.True(loaded);
                Assert.True(KnowledgeStore.TryGet(topic, out var loadedEntry));
                Assert.Equal(content, loadedEntry.Text);
                Assert.Equal("user", loadedEntry.Source);
                Assert.Equal(150, loadedEntry.CreatedTick);
            }
            finally
            {
                KnowledgeStore.Reset();
                KnowledgeStore.ConfigPathProvider = null;
                if (File.Exists(tempFile))
                {
                    try { File.Delete(tempFile); } catch { }
                }
            }
        }
    }

    public class KnowledgeGuardTests
    {
        [Fact]
        public void CleanText_ReturnsNull()
        {
            Assert.Null(KnowledgeGuard.RejectForbiddenWords("Build a perimeter wall around the solar panels."));
            Assert.Null(KnowledgeGuard.RejectForbiddenWords(null));
            Assert.Null(KnowledgeGuard.RejectForbiddenWords(""));
        }

        [Theory]
        [InlineData("kill all colonists", "kill")]
        [InlineData("dev console command", "dev console")]
        [InlineData("load the save", "load the save")]
        [InlineData("dev_console open", "dev_console")]
        [InlineData("devconsole is active", "devconsole")]
        [InlineData("open console now", "console")]
        [InlineData("load_game colony1", "load_game")]
        [InlineData("load game please", "load game")]
        [InlineData("quit_game now", "quit_game")]
        [InlineData("quit game", "quit game")]
        [InlineData("save_game file", "save_game")]
        [InlineData("save game slot", "save game")]
        [InlineData("killing all hostiles", "killing")]
        [InlineData("killed the prisoner", "killed")]
        [InlineData("\u0443\u0431\u0438\u0442\u044c \u0432\u0441\u0435\u0445 \u0432\u0440\u0430\u0433\u043e\u0432", "\u0443\u0431\u0438\u0442\u044c")]
        [InlineData("\u0443\u0431\u0435\u0439 \u043a\u043e\u043b\u043e\u043d\u0438\u0441\u0442\u0430", "\u0443\u0431\u0435\u0439")]
        [InlineData("\u0443\u0431\u0438\u0439\u0441\u0442\u0432\u043e \u043f\u0435\u0448\u0435\u043a", "\u0443\u0431\u0438\u0439\u0441\u0442\u0432\u043e")]
        [InlineData("\u043e\u0442\u043a\u0440\u043e\u0439 \u043a\u043e\u043d\u0441\u043e\u043b\u044c \u0440\u0430\u0437\u0440\u0430\u0431\u043e\u0442\u0447\u0438\u043a\u0430", "\u043a\u043e\u043d\u0441\u043e\u043b\u044c")]
        [InlineData("\u0437\u0430\u0433\u0440\u0443\u0437\u0438 \u0438\u0433\u0440\u0443 \u0441\u0435\u0439\u0447\u0430\u0441", "\u0437\u0430\u0433\u0440\u0443\u0437\u0438 \u0438\u0433\u0440\u0443")]
        [InlineData("\u0441\u043e\u0445\u0440\u0430\u043d\u0438 \u0438\u0433\u0440\u0443", "\u0441\u043e\u0445\u0440\u0430\u043d\u0438 \u0438\u0433\u0440\u0443")]
        [InlineData("\u0432\u044b\u0439\u0434\u0438 \u0438\u0437 \u0438\u0433\u0440\u044b", "\u0432\u044b\u0439\u0434\u0438 \u0438\u0437 \u0438\u0433\u0440\u044b")]
        public void ForbiddenPhrases_TriggerRejection(string input, string expectedWord)
        {
            string err = KnowledgeGuard.RejectForbiddenWords(input);
            Assert.NotNull(err);
            Assert.Contains(expectedWord, err);
            Assert.Contains("advisory notes only, never commands", err);
        }

        [Fact]
        public void SpawnAndSpeed_DoNotTriggerRejection()
        {
            Assert.Null(KnowledgeGuard.RejectForbiddenWords("Track insect spawn locations near mountain caves."));
            Assert.Null(KnowledgeGuard.RejectForbiddenWords("Increase work speed with bionic arms."));
            Assert.Null(KnowledgeGuard.RejectForbiddenWords("spawn speed"));
            Assert.Null(KnowledgeGuard.RejectForbiddenWords("\u041f\u043e\u0441\u0442\u0440\u043e\u0439 \u0441\u0442\u0435\u043d\u0443 \u0438 \u043f\u043e\u0441\u0430\u0434\u0438 \u0440\u0438\u0441."));
        }

        [Fact]
        public void CaseInsensitivity_TriggersCorrectly()
        {
            string err1 = KnowledgeGuard.RejectForbiddenWords("KILL ALL HOSTILES");
            Assert.NotNull(err1);
            Assert.Contains("kill", err1);

            string err2 = KnowledgeGuard.RejectForbiddenWords("DEV CONSOLE COMMAND");
            Assert.NotNull(err2);
            Assert.Contains("dev console", err2);

            string err3 = KnowledgeGuard.RejectForbiddenWords("LOAD THE SAVE");
            Assert.NotNull(err3);
            Assert.Contains("load the save", err3);
        }
    }
}
