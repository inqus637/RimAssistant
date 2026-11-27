using System;
using System.Collections.Generic;
using System.IO;
using RimAssistant.Core;
using Xunit;

namespace RimAssistant.Tests
{
    /// <summary>
    /// Size-bounded rotation of the agent journal file: rotate strictly above the ceiling,
    /// keep exactly one .1 backup, never rotate a missing or non-positive-ceiling file.
    /// </summary>
    public class AgentJournalRotationTests : IDisposable
    {
        private readonly string _dir;

        public AgentJournalRotationTests()
        {
            _dir = Path.Combine(Path.GetTempPath(), "ra-journal-rotation-" + Guid.NewGuid().ToString("N"));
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

        private string FilePath => Path.Combine(_dir, "RimAssistant.log");
        private string BackupPath => FilePath + ".1";

        [Fact]
        public void NeedsRotation_DisabledCeiling_NeverRotates()
        {
            Assert.False(JournalRotation.NeedsRotation(long.MaxValue, 0));
            Assert.False(JournalRotation.NeedsRotation(long.MaxValue, -5));
        }

        [Fact]
        public void NeedsRotation_RotatesOnlyStrictlyAboveCeiling()
        {
            Assert.False(JournalRotation.NeedsRotation(100, 100));
            Assert.False(JournalRotation.NeedsRotation(99, 100));
            Assert.True(JournalRotation.NeedsRotation(101, 100));
        }

        [Fact]
        public void CurrentSize_MissingFile_IsZero()
        {
            Assert.Equal(0L, JournalRotation.CurrentSize(FilePath));
            Assert.Equal(0L, JournalRotation.CurrentSize(null));
        }

        [Fact]
        public void RotateIfNeeded_UnderCeiling_LeavesFileAlone()
        {
            File.WriteAllText(FilePath, "small");

            bool rotated = JournalRotation.RotateIfNeeded(FilePath, 1000);

            Assert.False(rotated);
            Assert.Equal("small", File.ReadAllText(FilePath));
            Assert.False(File.Exists(BackupPath));
        }

        [Fact]
        public void RotateIfNeeded_OverCeiling_MovesToBackup()
        {
            string old = new string('x', 500);
            File.WriteAllText(FilePath, old);

            bool rotated = JournalRotation.RotateIfNeeded(FilePath, 100);

            Assert.True(rotated);
            Assert.True(File.Exists(BackupPath));
            Assert.Equal(old, File.ReadAllText(BackupPath));
            Assert.False(File.Exists(FilePath));
        }

        [Fact]
        public void RotateIfNeeded_ReplacesExistingBackup()
        {
            File.WriteAllText(BackupPath, "stale backup");
            File.WriteAllText(FilePath, new string('y', 300));

            bool rotated = JournalRotation.RotateIfNeeded(FilePath, 100);

            Assert.True(rotated);
            Assert.Equal(new string('y', 300), File.ReadAllText(BackupPath));
        }

        [Fact]
        public void RotateIfNeeded_MissingFile_NeverRotates()
        {
            Assert.False(JournalRotation.RotateIfNeeded(FilePath, 100));
            Assert.False(File.Exists(BackupPath));
        }

        [Fact]
        public void RotateIfNeeded_DefaultCeiling_IsFiveMiB()
        {
            Assert.Equal(5L * 1024L * 1024L, JournalRotation.DefaultMaxBytes);
        }

        [Fact]
        public void RotateIfNeeded_FailedMove_RestoresActiveFileAndKeepsPreviousBackup()
        {
            // Active log over the ceiling plus an existing backup, with the ".old" staging slot
            // occupied by a non-empty directory: the backup -> .old rename then fails (rename
            // onto a non-empty directory is ENOTEMPTY on Linux/Mono), mid-rotation.
            string active = new string('A', 50);
            File.WriteAllText(FilePath, active);
            File.WriteAllText(BackupPath, "PREVIOUS");
            string oldSlot = BackupPath + ".old";
            Directory.CreateDirectory(oldSlot);
            File.WriteAllText(Path.Combine(oldSlot, "occupant"), "x");

            Assert.Throws<IOException>(() => JournalRotation.RotateIfNeeded(FilePath, 10));

            // Nothing is lost: the active log is restored and the previous backup survives.
            Assert.Equal(active, File.ReadAllText(FilePath));
            Assert.Equal("PREVIOUS", File.ReadAllText(BackupPath));
        }

        [Fact]
        public void RotateIfNeeded_StatFailure_ReportsViaHookInsteadOfSilentZero()
        {
            // An embedded NUL makes the size probe fail inside the BCL deterministically on
            // every platform, standing in for any stat/IO degradation. The rotation layer is
            // stateless (one report per failed probe); the sink folds these into its own
            // one-shot warning via _probeReported.
            string badPath = Path.Combine(_dir, "bad\0log");
            var reports = new List<string>();

            Assert.False(JournalRotation.RotateIfNeeded(badPath, 100, reports.Add));
            Assert.Single(reports);
            Assert.Contains("probe failed", reports[0]);

            // A missing file is NOT a probe failure: no report, no rotation.
            var missing = new List<string>();
            Assert.False(JournalRotation.RotateIfNeeded(Path.Combine(_dir, "missing.log"), 100, missing.Add));
            Assert.Empty(missing);
        }
    }
}
