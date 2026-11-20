using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;

namespace RimAssistant.Core
{
    /// <summary>
    /// Represents an individual knowledge entry stored in the colony knowledge base.
    /// Pure BCL data transfer object.
    /// </summary>
    public sealed class KnowledgeEntry
    {
        public string Topic;
        public string Text;
        public int CreatedTick;
        public string Source; // "agent" | "user"
    }

    /// <summary>
    /// Thread-safe in-memory store for colony-specific knowledge and procedures.
    /// Pure BCL implementation with XML persistence capabilities.
    /// </summary>
    public static class KnowledgeStore
    {
        public const int MaxEntries = 50;
        public const int MaxEntryChars = 4000;
        public const int MaxTotalChars = 65536;

        private static readonly object Lock = new object();
        private static readonly Dictionary<string, KnowledgeEntry> Entries =
            new Dictionary<string, KnowledgeEntry>(StringComparer.OrdinalIgnoreCase);

        private static bool _seeded;

        /// <summary>
        /// Indicates whether the initial seed migration of embedded playbooks has occurred.
        /// Thread-safe flag synchronized under the same lock as Entries.
        /// </summary>
        public static bool Seeded
        {
            get
            {
                lock (Lock)
                {
                    return _seeded;
                }
            }
            set
            {
                lock (Lock)
                {
                    _seeded = value;
                }
            }
        }

        /// <summary>
        /// Delegate providing factory seed entries for initial migration into the store.
        /// Injected from outside before Load is called.
        /// </summary>
        public static Func<IEnumerable<KnowledgeEntry>> SeedProvider;

        /// <summary>
        /// Delegate providing the absolute path to the XML storage file.
        /// Injected from Verse code on the main thread during initialization.
        /// </summary>
        public static Func<string> ConfigPathProvider;

        /// <summary>
        /// Injected logger action for file I/O errors.
        /// </summary>
        public static Action<string> ErrorLogger;

        /// <summary>
        /// Attempts to insert or overwrite a knowledge entry with validation.
        /// </summary>
        public static bool TryUpsert(string topic, string text, string source, int tick, out string error, out string oldPreview)
        {
            return TryUpsertCore(topic, text, source, false, tick, out error, out oldPreview);
        }

        /// <summary>
        /// Upserts an entry while preserving the Source of an existing entry.
        /// New entries use <paramref name="fallbackSource"/> (the knowledge editor passes "user").
        /// </summary>
        public static bool TryUpsertPreservingSource(string topic, string text, string fallbackSource, int tick, out string error, out string oldPreview)
        {
            return TryUpsertCore(topic, text, fallbackSource, true, tick, out error, out oldPreview);
        }

        private static bool TryUpsertCore(string topic, string text, string source, bool preserveExistingSource, int tick, out string error, out string oldPreview)
        {
            error = null;
            oldPreview = null;

            if (string.IsNullOrWhiteSpace(topic))
            {
                error = "topic cannot be empty";
                return false;
            }

            if (topic.Length > 120)
            {
                error = "topic exceeds 120 characters";
                return false;
            }

            foreach (char c in topic)
            {
                if (!char.IsLetterOrDigit(c) && c != '_' && c != '-')
                {
                    error = "topic must contain only letters, digits, '_' or '-' without spaces";
                    return false;
                }
            }

            if (string.IsNullOrWhiteSpace(text))
            {
                error = "text cannot be empty";
                return false;
            }

            if (text.Length > MaxEntryChars)
            {
                error = $"text length ({text.Length}) exceeds limit of {MaxEntryChars} characters";
                return false;
            }

            lock (Lock)
            {
                bool exists = Entries.TryGetValue(topic, out var existing);
                if (!exists && Entries.Count >= MaxEntries)
                {
                    error = "knowledge base is full (50 entries)";
                    return false;
                }

                int currentTotal = Entries.Values.Sum(e => e.Text?.Length ?? 0);
                int newTotal = currentTotal - (existing?.Text?.Length ?? 0) + text.Length;
                if (newTotal > MaxTotalChars)
                {
                    error = $"knowledge base size limit ({MaxTotalChars} chars) exceeded";
                    return false;
                }

                if (existing != null)
                {
                    oldPreview = existing.Text.Length > 120 ? existing.Text.Substring(0, 120) : existing.Text;
                }

                string effectiveSource = preserveExistingSource
                    && existing != null
                    && !string.IsNullOrWhiteSpace(existing.Source)
                        ? existing.Source
                        : (string.IsNullOrWhiteSpace(source) ? "agent" : source);

                Entries[topic] = new KnowledgeEntry
                {
                    Topic = topic,
                    Text = text,
                    Source = effectiveSource,
                    CreatedTick = tick
                };

                return true;
            }
        }

        /// <summary>
        /// Reads a knowledge entry by topic.
        /// </summary>
        public static bool TryGet(string topic, out KnowledgeEntry entry)
        {
            lock (Lock)
            {
                if (topic != null && Entries.TryGetValue(topic, out var found))
                {
                    entry = new KnowledgeEntry
                    {
                        Topic = found.Topic,
                        Text = found.Text,
                        Source = found.Source,
                        CreatedTick = found.CreatedTick
                    };
                    return true;
                }
                entry = null;
                return false;
            }
        }

        /// <summary>
        /// Removes a custom knowledge entry by topic.
        /// </summary>
        public static bool Delete(string topic)
        {
            lock (Lock)
            {
                if (topic == null) return false;
                return Entries.Remove(topic);
            }
        }

        /// <summary>
        /// Returns an independent copy of all stored entries sorted by topic.
        /// </summary>
        public static List<KnowledgeEntry> List()
        {
            lock (Lock)
            {
                return Entries.Values
                    .Select(e => new KnowledgeEntry
                    {
                        Topic = e.Topic,
                        Text = e.Text,
                        Source = e.Source,
                        CreatedTick = e.CreatedTick
                    })
                    .OrderBy(e => e.Topic, StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }
        }

        /// <summary>
        /// Returns the sum of characters across all knowledge entries.
        /// </summary>
        public static int TotalChars()
        {
            lock (Lock)
            {
                return Entries.Values.Sum(e => e.Text?.Length ?? 0);
            }
        }

        /// <summary>
        /// Clears all stored knowledge entries.
        /// </summary>
        public static void Reset()
        {
            lock (Lock)
            {
                Entries.Clear();
            }
        }

        /// <summary>
        /// Serializes a collection of knowledge entries to XML without seeded flag.
        /// </summary>
        public static string ToXml(IEnumerable<KnowledgeEntry> entries)
        {
            return ToXml(entries, false);
        }

        /// <summary>
        /// Serializes a collection of knowledge entries to XML, optionally including the seeded flag.
        /// </summary>
        public static string ToXml(IEnumerable<KnowledgeEntry> entries, bool seeded)
        {
            var doc = new XmlDocument();
            var root = doc.CreateElement("KnowledgeBase");
            doc.AppendChild(root);

            if (seeded)
            {
                var seededEl = doc.CreateElement("seeded");
                seededEl.InnerText = "true";
                root.AppendChild(seededEl);
            }

            if (entries != null)
            {
                foreach (var entry in entries)
                {
                    if (entry == null || string.IsNullOrWhiteSpace(entry.Topic) || string.IsNullOrWhiteSpace(entry.Text))
                    {
                        continue;
                    }

                    var el = doc.CreateElement("entry");
                    el.SetAttribute("topic", entry.Topic);
                    el.SetAttribute("source", entry.Source ?? "agent");
                    el.SetAttribute("created_tick", entry.CreatedTick.ToString(CultureInfo.InvariantCulture));

                    var textEl = doc.CreateElement("text");
                    textEl.InnerText = entry.Text;
                    el.AppendChild(textEl);

                    root.AppendChild(el);
                }
            }

            using (var sw = new Utf8StringWriter())
            using (var writer = XmlWriter.Create(sw, new XmlWriterSettings { Indent = true, OmitXmlDeclaration = false, Encoding = Encoding.UTF8 }))
            {
                doc.Save(writer);
                return sw.ToString();
            }
        }

        private sealed class Utf8StringWriter : StringWriter
        {
            public override Encoding Encoding => Encoding.UTF8;
        }

        /// <summary>
        /// Parses XML into a list of knowledge entries.
        /// Tolerant to missing or corrupted elements; caps entries to MaxEntries without truncating text.
        /// </summary>
        public static List<KnowledgeEntry> FromXml(string xml)
        {
            return FromXml(xml, out _, out _);
        }

        /// <summary>
        /// Parses XML into a list of knowledge entries and outputs whether the seeded flag was present.
        /// Corrupt or empty XML yields an empty list and seeded=false.
        /// </summary>
        public static List<KnowledgeEntry> FromXml(string xml, out bool seeded)
        {
            return FromXml(xml, out seeded, out _);
        }

        /// <summary>
        /// Parses XML into a list of knowledge entries, outputting the seeded flag and
        /// whether the document itself was corrupt (unparseable XML or a foreign root
        /// element in a non-empty file). An empty/whitespace document is not corruption.
        /// </summary>
        public static List<KnowledgeEntry> FromXml(string xml, out bool seeded, out bool parseError)
        {
            seeded = false;
            parseError = false;
            var list = new List<KnowledgeEntry>();
            if (string.IsNullOrWhiteSpace(xml))
            {
                return list;
            }

            try
            {
                var doc = new XmlDocument();
                doc.LoadXml(xml);
                var root = doc.DocumentElement;
                if (root == null || !string.Equals(root.Name, "KnowledgeBase", StringComparison.OrdinalIgnoreCase))
                {
                    // Non-empty document without our root: the file is not ours or is corrupt.
                    parseError = true;
                    return list;
                }

                var seededNode = root.SelectSingleNode("seeded");
                if (seededNode != null && string.Equals(seededNode.InnerText?.Trim(), "true", StringComparison.OrdinalIgnoreCase))
                {
                    seeded = true;
                }

                var nodes = root.SelectNodes("entry");
                if (nodes == null)
                {
                    return list;
                }

                foreach (XmlNode node in nodes)
                {
                    if (list.Count >= MaxEntries)
                    {
                        break;
                    }

                    if (node is XmlElement el)
                    {
                        string topic = el.GetAttribute("topic");
                        string source = el.GetAttribute("source");
                        string tickStr = el.GetAttribute("created_tick");
                        int.TryParse(tickStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out int tick);

                        var textNode = el.SelectSingleNode("text");
                        string text = textNode?.InnerText;

                        if (string.IsNullOrWhiteSpace(topic) || string.IsNullOrWhiteSpace(text))
                        {
                            continue;
                        }

                        list.Add(new KnowledgeEntry
                        {
                            Topic = topic,
                            Text = text,
                            Source = string.IsNullOrWhiteSpace(source) ? "agent" : source,
                            CreatedTick = tick
                        });
                    }
                }
            }
            catch
            {
                seeded = false;
                parseError = true;
                return new List<KnowledgeEntry>();
            }

            return list;
        }

        /// <summary>
        /// Saves knowledge entries to the configured path.
        /// </summary>
        public static bool Save()
        {
            lock (Lock)
            {
                try
                {
                    if (ConfigPathProvider == null)
                    {
                        return false;
                    }
                    string path = ConfigPathProvider();
                    if (string.IsNullOrWhiteSpace(path))
                    {
                        return false;
                    }
                    return SaveLocked(path);
                }
                catch (Exception ex)
                {
                    ErrorLogger?.Invoke($"Failed to save knowledge base: {ex.Message}");
                    return false;
                }
            }
        }

        private static bool SaveLocked(string path)
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }
            string xml = ToXml(Entries.Values, _seeded);
            AtomicFile.WriteAllText(path, xml, Encoding.UTF8);
            return true;
        }

        /// <summary>
        /// Loads knowledge entries and the seeded flag from the configured path into the store.
        /// Automatic seed migration is disabled by design; factory topics now only return
        /// via the explicit KnowledgeStore.RestoreFromSeed() path used by the editor
        /// 'Restore defaults' button and POST /api/v1/dev/restore_knowledge_defaults.
        /// </summary>
        public static bool Load()
        {
            lock (Lock)
            {
                try
                {
                    if (ConfigPathProvider == null)
                    {
                        return false;
                    }
                    string path = ConfigPathProvider();
                    if (string.IsNullOrWhiteSpace(path))
                    {
                        return false;
                    }

                    if (File.Exists(path))
                    {
                        string xml = File.ReadAllText(path, Encoding.UTF8);
                        var loaded = FromXml(xml, out bool fileSeeded, out bool parseError);
                        if (parseError)
                        {
                            // Preserve the corrupt file for recovery instead of silently
                            // overwriting user knowledge with seed defaults (review #4).
                            try
                            {
                                AtomicFile.MoveAside(path);
                                ErrorLogger?.Invoke($"knowledge base file was corrupt; preserved as {path}.bak");
                            }
                            catch (Exception moveEx)
                            {
                                ErrorLogger?.Invoke($"knowledge base file is corrupt and could not be preserved: {moveEx.Message}");
                            }
                            Entries.Clear();
                            _seeded = false;
                        }
                        else
                        {
                            Entries.Clear();
                            foreach (var entry in loaded)
                            {
                                Entries[entry.Topic] = entry;
                            }
                            _seeded = fileSeeded;
                        }
                    }
                    else
                    {
                        Entries.Clear();
                        _seeded = false;
                    }

                    return true;
                }
                catch (Exception ex)
                {
                    ErrorLogger?.Invoke($"Failed to load knowledge base: {ex.Message}");
                    return false;
                }
            }
        }

        /// <summary>
        /// Restores all factory seed knowledge entries from SeedProvider into the store.
        /// Overwrites existing entries with the same topic and marks them with Source="seed".
        /// Does not perform validation or size limit checks. Calling Save() is caller's responsibility.
        /// </summary>
        /// <returns>The number of seed entries restored into the store.</returns>
        public static int RestoreFromSeed()
        {
            lock (Lock)
            {
                if (SeedProvider == null)
                {
                    return 0;
                }

                var seeds = SeedProvider();
                if (seeds == null)
                {
                    return 0;
                }

                int count = 0;
                foreach (var seed in seeds)
                {
                    if (seed == null || string.IsNullOrWhiteSpace(seed.Topic))
                    {
                        continue;
                    }

                    Entries[seed.Topic] = new KnowledgeEntry
                    {
                        Topic = seed.Topic,
                        Text = seed.Text,
                        Source = "seed",
                        CreatedTick = 0
                    };
                    count++;
                }

                _seeded = true;
                return count;
            }
        }
    }
}
