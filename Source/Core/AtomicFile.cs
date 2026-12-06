using System;
using System.IO;
using System.Text;

namespace RimAssistant.Core
{
    /// <summary>
    /// Pure BCL helpers for crash-safe config persistence.
    /// Writes go to a .tmp sibling and are swapped in atomically so a crash
    /// mid-write can never truncate the live file; MoveAside preserves a
    /// corrupt file as .bak instead of letting loaders overwrite it.
    /// </summary>
    public static class AtomicFile
    {
        /// <summary>
        /// Writes <paramref name="contents"/> to <paramref name="path"/> atomically:
        /// write to path.tmp, then File.Replace (existing file) or File.Move (new file).
        /// On any failure the .tmp sibling is removed and the exception propagates.
        /// </summary>
        public static void WriteAllText(string path, string contents, Encoding encoding)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                throw new ArgumentException("path is required", nameof(path));
            }
            if (encoding == null)
            {
                throw new ArgumentNullException(nameof(encoding));
            }

            string tmp = path + ".tmp";
            File.WriteAllText(tmp, contents ?? string.Empty, encoding);
            try
            {
                if (File.Exists(path))
                {
                    File.Replace(tmp, path, null);
                }
                else
                {
                    File.Move(tmp, path);
                }
            }
            catch
            {
                try
                {
                    if (File.Exists(tmp))
                    {
                        File.Delete(tmp);
                    }
                }
                catch
                {
                    // Best-effort tmp cleanup only
                }
                throw;
            }
        }

        /// <summary>
        /// Moves an existing file aside to path+suffix (replacing any previous backup),
        /// preserving its content for manual recovery. No-op when the source is missing.
        /// </summary>
        public static void MoveAside(string path, string suffix = ".bak")
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                return;
            }

            string bak = path + suffix;
            if (File.Exists(bak))
            {
                File.Delete(bak);
            }
            File.Move(path, bak);
        }
    }
}
