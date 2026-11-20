using System;
using System.IO;
using System.Text;
using System.Xml;

namespace RimAssistant.Core
{
    /// <summary>
    /// Thread-safe in-memory store for custom system prompt override with XML persistence.
    /// Pure BCL implementation matching the KnowledgeStore pattern.
    /// </summary>
    public static class PromptOverrideStore
    {
        public const int MaxChars = 20000;

        private static readonly object Lock = new object();
        private static string _overrideText = null;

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
        /// Returns true if an override prompt is currently configured and non-whitespace.
        /// </summary>
        public static bool HasOverride
        {
            get
            {
                lock (Lock)
                {
                    return !string.IsNullOrWhiteSpace(_overrideText);
                }
            }
        }

        /// <summary>
        /// Returns the current prompt override text, or null if none is set.
        /// </summary>
        public static string Get()
        {
            lock (Lock)
            {
                return _overrideText;
            }
        }

        /// <summary>
        /// Validates, stores in memory, and persists a prompt override to disk.
        /// </summary>
        public static bool Set(string text, out string error)
        {
            error = null;

            if (string.IsNullOrWhiteSpace(text))
            {
                error = "prompt override cannot be empty";
                return false;
            }

            if (text.Length > MaxChars)
            {
                error = $"prompt override length ({text.Length}) exceeds limit of {MaxChars} characters";
                return false;
            }

            lock (Lock)
            {
                string previous = _overrideText;
                _overrideText = text;
                if (!Save())
                {
                    _overrideText = previous;
                    error = "failed to persist prompt override (config path unavailable or write error)";
                    return false;
                }
                return true;
            }
        }

        /// <summary>
        /// Clears the prompt override in memory and persists the cleared state to disk.
        /// Restores the previous override if persistence fails.
        /// </summary>
        public static bool Clear()
        {
            lock (Lock)
            {
                string previous = _overrideText;
                _overrideText = null;
                if (!Save())
                {
                    _overrideText = previous;
                    return false;
                }
                return true;
            }
        }

        /// <summary>
        /// Clears the prompt override in memory without writing to disk. Intended for unit tests.
        /// </summary>
        public static void Reset()
        {
            lock (Lock)
            {
                _overrideText = null;
            }
        }

        /// <summary>
        /// Serializes the prompt override text to XML with explicit UTF-8 declaration and indentation.
        /// </summary>
        public static string ToXml(string text)
        {
            var doc = new XmlDocument();
            var root = doc.CreateElement("PromptOverride");
            if (!string.IsNullOrWhiteSpace(text))
            {
                root.InnerText = text;
            }
            doc.AppendChild(root);

            var settings = new XmlWriterSettings
            {
                Indent = true,
                Encoding = Encoding.UTF8
            };

            using (var sw = new Utf8StringWriter())
            using (var writer = XmlWriter.Create(sw, settings))
            {
                doc.Save(writer);
                return sw.ToString();
            }
        }

        /// <summary>
        /// Tolerant parser for prompt override XML. Returns null on invalid syntax, foreign root, or empty content.
        /// </summary>
        public static string FromXml(string xml)
        {
            return FromXml(xml, out _);
        }

        /// <summary>
        /// Tolerant parser for prompt override XML. Returns null on invalid syntax, foreign root, or empty content.
        /// Outputs parseError=true when a non-empty document is unparseable or has a foreign root
        /// (empty content under our own root is a valid "no override", not corruption).
        /// </summary>
        public static string FromXml(string xml, out bool parseError)
        {
            parseError = false;
            if (string.IsNullOrWhiteSpace(xml))
            {
                return null;
            }

            try
            {
                var doc = new XmlDocument();
                doc.LoadXml(xml);
                var root = doc.DocumentElement;
                if (root == null || !string.Equals(root.Name, "PromptOverride", StringComparison.OrdinalIgnoreCase))
                {
                    parseError = true;
                    return null;
                }

                string text = root.InnerText;
                if (string.IsNullOrWhiteSpace(text))
                {
                    return null;
                }

                return text;
            }
            catch
            {
                parseError = true;
                return null;
            }
        }

        /// <summary>
        /// Saves the current prompt override text to the configured file path.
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

                    string dir = Path.GetDirectoryName(path);
                    if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    {
                        Directory.CreateDirectory(dir);
                    }

                    string xml = ToXml(_overrideText);
                    AtomicFile.WriteAllText(path, xml, Encoding.UTF8);
                    return true;
                }
                catch (Exception ex)
                {
                    ErrorLogger?.Invoke($"Failed to save prompt override: {ex.Message}");
                    return false;
                }
            }
        }

        /// <summary>
        /// Loads prompt override text from the configured file path into the store.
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
                    if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                    {
                        _overrideText = null;
                        return false;
                    }

                    string xml = File.ReadAllText(path, Encoding.UTF8);
                    _overrideText = FromXml(xml, out bool parseError);
                    if (parseError)
                    {
                        // Preserve the corrupt file instead of silently discarding it (review #4).
                        try
                        {
                            AtomicFile.MoveAside(path);
                            ErrorLogger?.Invoke($"prompt override file was corrupt; preserved as {path}.bak and reset to builtin");
                        }
                        catch (Exception moveEx)
                        {
                            ErrorLogger?.Invoke($"prompt override file is corrupt and could not be preserved: {moveEx.Message}");
                        }
                        _overrideText = null;
                    }
                    return true;
                }
                catch (Exception ex)
                {
                    ErrorLogger?.Invoke($"Failed to load prompt override: {ex.Message}");
                    return false;
                }
            }
        }

        private sealed class Utf8StringWriter : StringWriter
        {
            public override Encoding Encoding => Encoding.UTF8;
        }
    }
}
