using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using RimAssistant.Core;
using Xunit;

namespace RimAssistant.Tests
{
    public class PromptOverrideStoreTests
    {
        [Fact]
        public void ToXml_FromXml_RoundTrip_PreservesMultilineAndUnicode()
        {
            PromptOverrideStore.Reset();
            try
            {
                string text = "\u043f\u0440\u0438\u0432\u0435\u0442 — marker\n\u0432\u0442\u043e\u0440\u0430\u044f \u0441\u0442\u0440\u043e\u043a\u0430\n\u0442\u0440\u0435\u0442\u044c\u044f \u0441\u0442\u0440\u043e\u043a\u0430 \u0441 \u0441\u0438\u043c\u0432\u043e\u043b\u0430\u043c\u0438: <>&'\"";
                string xml = PromptOverrideStore.ToXml(text);
                Assert.NotNull(xml);
                Assert.Contains("<PromptOverride>", xml);

                string parsed = PromptOverrideStore.FromXml(xml);
                Assert.Equal(text, parsed);
            }
            finally
            {
                PromptOverrideStore.Reset();
            }
        }

        [Fact]
        public void FromXml_InvalidOrCorruptInput_ReturnsNull()
        {
            PromptOverrideStore.Reset();
            try
            {
                // Broken XML
                Assert.Null(PromptOverrideStore.FromXml("<<not-valid-xml>>"));
                Assert.Null(PromptOverrideStore.FromXml("<PromptOverride><unclosed>"));

                // Foreign root
                Assert.Null(PromptOverrideStore.FromXml("<ForeignRoot>content</ForeignRoot>"));
                Assert.Null(PromptOverrideStore.FromXml("<KnowledgeBase><entry topic=\"x\">y</entry></KnowledgeBase>"));

                // Empty <PromptOverride />
                Assert.Null(PromptOverrideStore.FromXml("<PromptOverride />"));
                Assert.Null(PromptOverrideStore.FromXml("<PromptOverride></PromptOverride>"));
                Assert.Null(PromptOverrideStore.FromXml("<PromptOverride>   \t\r\n   </PromptOverride>"));

                // Null and empty string
                Assert.Null(PromptOverrideStore.FromXml(null));
                Assert.Null(PromptOverrideStore.FromXml(""));
                Assert.Null(PromptOverrideStore.FromXml("   "));
            }
            finally
            {
                PromptOverrideStore.Reset();
            }
        }

        [Fact]
        public void SetAndSave_Load_RoundTrip_ViaTempFile()
        {
            PromptOverrideStore.Reset();
            string tempFile = Path.GetTempFileName();
            var errors = new List<string>();
            try
            {
                PromptOverrideStore.ConfigPathProvider = () => tempFile;
                PromptOverrideStore.ErrorLogger = err => errors.Add(err);

                string text = "Custom system prompt for colony AI:\n- rule 1: build solar panels\n- rule 2: \u043f\u0440\u0438\u0432\u0435\u0442 — marker";
                bool setSuccess = PromptOverrideStore.Set(text, out string error);
                Assert.True(setSuccess, error);
                Assert.Null(error);
                Assert.True(PromptOverrideStore.HasOverride);
                Assert.Equal(text, PromptOverrideStore.Get());

                // Reset memory state, verify it's cleared
                PromptOverrideStore.Reset();
                Assert.False(PromptOverrideStore.HasOverride);
                Assert.Null(PromptOverrideStore.Get());

                // Load from disk
                bool loadSuccess = PromptOverrideStore.Load();
                Assert.True(loadSuccess);
                Assert.True(PromptOverrideStore.HasOverride);
                Assert.Equal(text, PromptOverrideStore.Get());
                Assert.Empty(errors);
            }
            finally
            {
                PromptOverrideStore.Reset();
                PromptOverrideStore.ConfigPathProvider = null;
                PromptOverrideStore.ErrorLogger = null;
                if (File.Exists(tempFile))
                {
                    try { File.Delete(tempFile); } catch { }
                }
            }
        }

        [Fact]
        public void Set_Validation_EnforcesNonEmptyAndLengthLimits()
        {
            PromptOverrideStore.Reset();
            try
            {
                // Set(whitespace) = false with the error "prompt override cannot be empty"
                Assert.False(PromptOverrideStore.Set(null, out string errNull));
                Assert.Equal("prompt override cannot be empty", errNull);

                Assert.False(PromptOverrideStore.Set("", out string errEmpty));
                Assert.Equal("prompt override cannot be empty", errEmpty);

                Assert.False(PromptOverrideStore.Set("   \t\r\n   ", out string errWhitespace));
                Assert.Equal("prompt override cannot be empty", errWhitespace);

                // Set(20001 chars) = false with the error about the limit
                string text20001 = new string('A', 20001);
                Assert.False(PromptOverrideStore.Set(text20001, out string errTooLong));
                Assert.Contains("exceeds limit of 20000", errTooLong);

                // Set(exactly 20000) = true (persists to a real path)
                string tempFile = Path.GetTempFileName();
                try
                {
                    PromptOverrideStore.ConfigPathProvider = () => tempFile;
                    string text20000 = new string('B', 20000);
                    Assert.True(PromptOverrideStore.Set(text20000, out string errExact));
                    Assert.Null(errExact);
                    Assert.True(PromptOverrideStore.HasOverride);
                    Assert.Equal(20000, PromptOverrideStore.Get().Length);
                }
                finally
                {
                    PromptOverrideStore.ConfigPathProvider = null;
                    if (File.Exists(tempFile))
                    {
                        try { File.Delete(tempFile); } catch { }
                    }
                }
            }
            finally
            {
                PromptOverrideStore.Reset();
            }
        }

        [Fact]
        public void Set_SaveFailure_RollsBackAndReturnsError()
        {
            PromptOverrideStore.Reset();
            try
            {
                PromptOverrideStore.ConfigPathProvider = () => throw new IOException("disk full");
                PromptOverrideStore.ErrorLogger = _ => { };

                bool ok = PromptOverrideStore.Set("new override", out string error);

                Assert.False(ok);
                Assert.NotNull(error);
                Assert.Contains("persist", error);
                Assert.False(PromptOverrideStore.HasOverride);
                Assert.Null(PromptOverrideStore.Get());
            }
            finally
            {
                PromptOverrideStore.Reset();
                PromptOverrideStore.ConfigPathProvider = null;
                PromptOverrideStore.ErrorLogger = null;
            }
        }

        [Fact]
        public void Clear_SaveFailure_RestoresPreviousOverride()
        {
            PromptOverrideStore.Reset();
            string tempFile = Path.GetTempFileName();
            try
            {
                PromptOverrideStore.ConfigPathProvider = () => tempFile;
                Assert.True(PromptOverrideStore.Set("kept override", out string setErr), setErr);

                PromptOverrideStore.ConfigPathProvider = () => throw new IOException("disk full");
                PromptOverrideStore.ErrorLogger = _ => { };

                bool ok = PromptOverrideStore.Clear();

                Assert.False(ok);
                Assert.True(PromptOverrideStore.HasOverride);
                Assert.Equal("kept override", PromptOverrideStore.Get());
            }
            finally
            {
                PromptOverrideStore.Reset();
                PromptOverrideStore.ConfigPathProvider = null;
                PromptOverrideStore.ErrorLogger = null;
                if (File.Exists(tempFile))
                {
                    try { File.Delete(tempFile); } catch { }
                }
            }
        }

        [Fact]
        public void Clear_RemovesOverrideInMemoryAndPersistsEmptyFile()
        {
            PromptOverrideStore.Reset();
            string tempFile = Path.GetTempFileName();
            try
            {
                PromptOverrideStore.ConfigPathProvider = () => tempFile;

                bool setOk = PromptOverrideStore.Set("Some override prompt", out _);
                Assert.True(setOk);
                Assert.True(PromptOverrideStore.HasOverride);

                // Clear -> HasOverride false, the file on disk without text
                bool clearOk = PromptOverrideStore.Clear();
                Assert.True(clearOk);
                Assert.False(PromptOverrideStore.HasOverride);
                Assert.Null(PromptOverrideStore.Get());

                // Load() after Clear -> HasOverride false
                PromptOverrideStore.Reset();
                Assert.False(PromptOverrideStore.HasOverride);

                bool loadOk = PromptOverrideStore.Load();
                Assert.True(loadOk);
                Assert.False(PromptOverrideStore.HasOverride);
                Assert.Null(PromptOverrideStore.Get());
            }
            finally
            {
                PromptOverrideStore.Reset();
                PromptOverrideStore.ConfigPathProvider = null;
                PromptOverrideStore.ErrorLogger = null;
                if (File.Exists(tempFile))
                {
                    try { File.Delete(tempFile); } catch { }
                }
            }
        }

        [Fact]
        public void Load_EmptyOrMissingFile_ResultsInNoOverride()
        {
            PromptOverrideStore.Reset();
            string tempFile = Path.GetTempFileName();
            try
            {
                PromptOverrideStore.ConfigPathProvider = () => tempFile;

                // 1. Empty file -> Load() -> HasOverride false
                File.WriteAllText(tempFile, "");
                bool loadEmpty = PromptOverrideStore.Load();
                Assert.True(loadEmpty);
                Assert.False(PromptOverrideStore.HasOverride);
                Assert.Null(PromptOverrideStore.Get());

                // 2. File with spaces -> Load() -> HasOverride false
                File.WriteAllText(tempFile, "   \r\n   ");
                bool loadWhitespace = PromptOverrideStore.Load();
                Assert.True(loadWhitespace);
                Assert.False(PromptOverrideStore.HasOverride);
                Assert.Null(PromptOverrideStore.Get());

                // 3. Missing file -> Load() -> HasOverride false
                File.Delete(tempFile);
                bool loadMissing = PromptOverrideStore.Load();
                Assert.False(loadMissing);
                Assert.False(PromptOverrideStore.HasOverride);
                Assert.Null(PromptOverrideStore.Get());

                // 4. ConfigPathProvider == null -> Load() -> HasOverride false
                PromptOverrideStore.ConfigPathProvider = null;
                bool loadNullProvider = PromptOverrideStore.Load();
                Assert.False(loadNullProvider);
                Assert.False(PromptOverrideStore.HasOverride);
            }
            finally
            {
                PromptOverrideStore.Reset();
                PromptOverrideStore.ConfigPathProvider = null;
                PromptOverrideStore.ErrorLogger = null;
                if (File.Exists(tempFile))
                {
                    try { File.Delete(tempFile); } catch { }
                }
            }
        }

        [Fact]
        public void Load_CorruptFile_PreservedAsBak_NoOverride()
        {
            PromptOverrideStore.Reset();
            string tempFile = Path.Combine(Path.GetTempPath(), "ra_test_prompt_" + Guid.NewGuid().ToString("N") + ".xml");
            string logged = null;
            try
            {
                File.WriteAllText(tempFile, "<PromptOverride><unclosed>", Encoding.UTF8);
                PromptOverrideStore.ConfigPathProvider = () => tempFile;
                PromptOverrideStore.ErrorLogger = msg => logged = msg;

                bool loaded = PromptOverrideStore.Load();
                Assert.True(loaded);

                // No override, corrupt content preserved for recovery
                Assert.False(PromptOverrideStore.HasOverride);
                Assert.False(File.Exists(tempFile));
                Assert.True(File.Exists(tempFile + ".bak"));
                Assert.Equal("<PromptOverride><unclosed>", File.ReadAllText(tempFile + ".bak", Encoding.UTF8));
                Assert.NotNull(logged);
                Assert.Contains(".bak", logged);
            }
            finally
            {
                PromptOverrideStore.Reset();
                PromptOverrideStore.ConfigPathProvider = null;
                PromptOverrideStore.ErrorLogger = null;
                foreach (var f in new[] { tempFile, tempFile + ".bak" })
                {
                    if (File.Exists(f))
                    {
                        try { File.Delete(f); } catch { }
                    }
                }
            }
        }

        [Fact]
        public void RoundTrip_RussianTextAndEmoji_PreservedAcrossSaveAndLoad_WithUtf8XmlDeclaration()
        {
            PromptOverrideStore.Reset();
            string tempFile = Path.Combine(Path.GetTempPath(), "ra_test_prompt_ru_" + Guid.NewGuid().ToString("N") + ".xml");
            try
            {
                PromptOverrideStore.ConfigPathProvider = () => tempFile;

                string promptText = "\u0421\u0438\u0441\u0442\u0435\u043c\u043d\u044b\u0439 \u043f\u0440\u043e\u043c\u043f\u0442 \u043a\u043e\u043b\u043e\u043d\u0438\u0438: 🌾 \u0443\u0440\u043e\u0436\u0430\u0439, 🌲 \u043b\u0435\u0441, ⚔️ \u043e\u0431\u043e\u0440\u043e\u043d\u0430, 🏥 \u0433\u043e\u0441\u043f\u0438\u0442\u0430\u043b\u044c.\n" +
                                    "\u0412\u0442\u043e\u0440\u043e\u0435 \u0443\u043a\u0430\u0437\u0430\u043d\u0438\u0435: \u043f\u0435\u0448\u043a\u0438 \u043e\u0442\u0434\u044b\u0445\u0430\u044e\u0442 \u043d\u043e\u0447\u044c\u044e 🌙. \u041d\u0435 \u0440\u0443\u0431\u0438\u0442\u044c \u0441\u0432\u044f\u0449\u0435\u043d\u043d\u044b\u0435 \u0434\u0435\u0440\u0435\u0432\u044c\u044f!";
                bool setOk = PromptOverrideStore.Set(promptText, out string error);
                Assert.True(setOk, error);

                // Check raw bytes and text on disk
                Assert.True(File.Exists(tempFile));
                string diskContent = File.ReadAllText(tempFile, Encoding.UTF8);
                Assert.Contains("encoding=\"utf-8\"", diskContent);
                Assert.Contains("🌾 \u0443\u0440\u043e\u0436\u0430\u0439", diskContent);

                // Reset memory and load back
                PromptOverrideStore.Reset();
                Assert.False(PromptOverrideStore.HasOverride);

                bool loadOk = PromptOverrideStore.Load();
                Assert.True(loadOk);
                Assert.True(PromptOverrideStore.HasOverride);
                Assert.Equal(promptText, PromptOverrideStore.Get());
            }
            finally
            {
                PromptOverrideStore.Reset();
                PromptOverrideStore.ConfigPathProvider = null;
                if (File.Exists(tempFile))
                {
                    try { File.Delete(tempFile); } catch { }
                }
            }
        }
    }
}
