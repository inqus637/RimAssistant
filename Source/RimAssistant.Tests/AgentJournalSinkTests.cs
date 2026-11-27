using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using RimAssistant.Core;
using Xunit;

namespace RimAssistant.Tests
{
    /// <summary>
    /// Append-only journal sink: UTF-8 lines without BOM, directory creation, size-triggered
    /// rotation, swallowed IO errors with a one-shot host hook, and thread-safe concurrent
    /// appends (agent loop and HTTP handlers write from background threads).
    /// </summary>
    public class AgentJournalSinkTests : IDisposable
    {
        private readonly string _dir;

        public AgentJournalSinkTests()
        {
            _dir = Path.Combine(Path.GetTempPath(), "ra-journal-sink-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
        }

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(_dir))
                {
                    Directory.Delete(_dir, true);
                }
            }
            catch
            {
                // best effort cleanup
            }
        }

        private string FilePath => Path.Combine(_dir, "nested", "RimAssistant.log");

        [Fact]
        public void Append_CreatesDirectoriesAndWritesOneLinePerAppend()
        {
            var sink = new JournalFileSink(FilePath);

            sink.Append("first line");
            sink.Append("second line");

            string[] lines = File.ReadAllLines(FilePath);
            Assert.Equal(2, lines.Length);
            Assert.Equal("first line", lines[0]);
            Assert.Equal("second line", lines[1]);
        }

        [Fact]
        public void Append_WritesUtf8WithoutBom()
        {
            var sink = new JournalFileSink(FilePath);

            sink.Append("2026-12-06 02:44:56.123 [INFO] \u0436\u0443\u0440\u043d\u0430\u043b");

            byte[] bytes = File.ReadAllBytes(FilePath);
            Assert.False(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF,
                "journal file must not start with a UTF-8 BOM");
            string content = File.ReadAllText(FilePath, Encoding.UTF8);
            Assert.Contains("\u0436\u0443\u0440\u043d\u0430\u043b", content);
        }

        [Fact]
        public void Append_EmptyOrNullLine_IsIgnored()
        {
            var sink = new JournalFileSink(FilePath);

            sink.Append(null);
            sink.Append(string.Empty);

            Assert.False(File.Exists(FilePath));
        }

        [Fact]
        public void Append_RotatesWhenFileGrowsPastCeiling()
        {
            string backupPath = FilePath + ".1";
            // 49-byte lines x 10 with a 300-byte ceiling: exactly one rotation happens (after
            // the file passes 300 bytes), so every line must survive in backup + active file.
            int lineCount = 10;
            var sink = new JournalFileSink(FilePath, maxBytes: 300);

            for (int i = 0; i < lineCount; i++)
            {
                sink.Append("line-" + i.ToString("00") + "-" + new string('p', 40));
            }

            Assert.True(File.Exists(backupPath), "rotated backup must exist after exceeding the ceiling");
            long currentSize = new FileInfo(FilePath).Length;
            Assert.True(currentSize <= 300, "active file " + currentSize + " bytes exceeds the ceiling");

            // No line is lost across the rotation boundary: every appended line lives in
            // exactly one of the two files.
            var allLines = new List<string>();
            allLines.AddRange(File.ReadAllLines(backupPath));
            allLines.AddRange(File.ReadAllLines(FilePath));
            Assert.Equal(lineCount, allLines.Count);
            Assert.Equal(lineCount, allLines.Distinct().Count());
        }

        [Fact]
        public void Append_RepeatedRotations_KeepOnlyOneGenerationOfBackup()
        {
            string backupPath = FilePath + ".1";
            // With a tiny ceiling several rotations happen; each one replaces the previous .1,
            // so old generations are dropped on purpose (bounded disk usage, not an audit log).
            var sink = new JournalFileSink(FilePath, maxBytes: 100);

            for (int i = 0; i < 30; i++)
            {
                sink.Append("line-" + i.ToString("00") + "-" + new string('p', 40));
            }

            Assert.True(File.Exists(backupPath));
            // The active file may hold at most one over-ceiling line between checks
            // (rotation runs before each append), so it stays far below the 1470 bytes written.
            Assert.True(new FileInfo(FilePath).Length <= 150,
                "active file grew to " + new FileInfo(FilePath).Length + " bytes");
        }

        [Fact]
        public void Append_IoFailure_IsSwallowedAndReportedOnce()
        {
            // A directory sitting at the file path makes every append throw.
            Directory.CreateDirectory(FilePath);

            var failures = new List<string>();
            var sink = new JournalFileSink(FilePath, onError: failures.Add);

            sink.Append("line 1");
            sink.Append("line 2");
            sink.Append("line 3");

            Assert.Single(failures);
            Assert.Contains("agent journal write failed", failures[0]);
        }

        [Fact]
        public void Append_IoFailure_WithoutHook_StaysSilent()
        {
            Directory.CreateDirectory(FilePath);
            var sink = new JournalFileSink(FilePath);

            sink.Append("line 1"); // must not throw
        }

        [Fact]
        public void Append_ConcurrentWriters_LoseNoLines()
        {
            var sink = new JournalFileSink(FilePath);
            const int writers = 4;
            const int perWriter = 25;

            Parallel.Invoke(Enumerable.Range(0, writers)
                .Select(w => (Action)(() =>
                {
                    for (int i = 0; i < perWriter; i++)
                    {
                        sink.Append("w" + w + "-line" + i.ToString("00"));
                    }
                }))
                .ToArray());

            string[] lines = File.ReadAllLines(FilePath);
            Assert.Equal(writers * perWriter, lines.Length);
            Assert.Equal(writers * perWriter, lines.Distinct().Count());
        }

        [Fact]
        public void Append_SanitizedFacadeMessage_LandsAsExactlyOneBoundedLine()
        {
            // Mirrors the AgentJournal.Write pipeline (sanitize -> Format -> Append) without the
            // Verse-dependent facade: a multiline, unbounded raw message must reach the file as
            // exactly one line with the timestamp/level prefix, truncated at the entry ceiling.
            var sink = new JournalFileSink(FilePath);
            string raw = "boom\nsecond line\tthird" + new string('z', 5000);
            string line = JournalLineFormatter.Format(
                new DateTime(2026, 12, 6, 2, 44, 56, 123),
                "ERROR",
                JournalLineFormatter.SanitizeEntry(raw));

            sink.Append(line);
            sink.Append("after");

            string[] lines = File.ReadAllLines(FilePath);
            Assert.Equal(2, lines.Length);
            string prefix = "2026-12-06 02:44:56.123 [ERROR] ";
            Assert.StartsWith(prefix, lines[0]);
            Assert.True(lines[0].Length <= prefix.Length + JournalLineFormatter.DefaultMaxEntryChars,
                "entry line length " + lines[0].Length + " exceeds the bounded ceiling");
            Assert.Equal("after", lines[1]);
        }
    }
}
