using System;
using System.IO;
using System.Text;
using RimAssistant.Core;
using Xunit;

namespace RimAssistant.Tests
{
    /// <summary>
    /// Crash-safe write contract for config stores (review finding #4):
    /// a truncated mid-write must never replace the live file, and MoveAside
    /// must preserve a corrupt file for recovery.
    /// </summary>
    public class AtomicFileTests : IDisposable
    {
        private readonly string _dir;

        public AtomicFileTests()
        {
            _dir = Path.Combine(Path.GetTempPath(), "rimassistant_atomicfile_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
        }

        public void Dispose()
        {
            try { Directory.Delete(_dir, recursive: true); } catch { }
        }

        private string P(string name) => Path.Combine(_dir, name);

        [Fact]
        public void WriteAllText_NewFile_WritesContentWithoutTmpLeftover()
        {
            string path = P("new.xml");
            AtomicFile.WriteAllText(path, "<root/>", Encoding.UTF8);

            Assert.Equal("<root/>", File.ReadAllText(path, Encoding.UTF8));
            Assert.False(File.Exists(path + ".tmp"));
        }

        [Fact]
        public void WriteAllText_ExistingFile_ReplacesContentAtomically()
        {
            string path = P("replace.xml");
            File.WriteAllText(path, "old", Encoding.UTF8);

            AtomicFile.WriteAllText(path, "new", Encoding.UTF8);

            Assert.Equal("new", File.ReadAllText(path, Encoding.UTF8));
            Assert.False(File.Exists(path + ".tmp"));
        }

        [Fact]
        public void WriteAllText_NullContents_WritesEmptyFile()
        {
            string path = P("null.xml");
            AtomicFile.WriteAllText(path, null, Encoding.UTF8);

            Assert.True(File.Exists(path));
            Assert.Equal(string.Empty, File.ReadAllText(path, Encoding.UTF8));
        }

        [Fact]
        public void WriteAllText_EmptyPath_Throws()
        {
            Assert.Throws<ArgumentException>(() => AtomicFile.WriteAllText("  ", "x", Encoding.UTF8));
            Assert.Throws<ArgumentNullException>(() => AtomicFile.WriteAllText(P("a.xml"), "x", null));
        }

        [Fact]
        public void MoveAside_ExistingFile_RenamesToBak_ReplacingOldBak()
        {
            string path = P("corrupt.xml");
            File.WriteAllText(path, "broken", Encoding.UTF8);
            File.WriteAllText(path + ".bak", "older", Encoding.UTF8);

            AtomicFile.MoveAside(path);

            Assert.False(File.Exists(path));
            Assert.Equal("broken", File.ReadAllText(path + ".bak", Encoding.UTF8));
        }

        [Fact]
        public void MoveAside_MissingFile_IsNoOp()
        {
            string path = P("missing.xml");
            AtomicFile.MoveAside(path);

            Assert.False(File.Exists(path));
            Assert.False(File.Exists(path + ".bak"));
        }
    }
}
