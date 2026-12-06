using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace RimAssistant.Core
{
    /// <summary>
    /// Pure formatting helpers for the RimAssistant agent journal (the optional detailed
    /// log file written when <c>EnableLogging</c> is on). Every entry is a single line:
    /// <c>2026-12-06 02:44:56.123 [INFO] tool get_pawns(...) -&gt; ok, 412 chars, 35 ms</c>.
    /// Multi-line payloads (exceptions, pretty JSON) are collapsed to one line and truncated
    /// so the journal stays grep-friendly and bounded. Deliberately free of Verse/RimWorld/Unity
    /// references so the test project (net8.0) can cover format and rotation.
    /// </summary>
    public static class JournalLineFormatter
    {
        /// <summary>Local-time timestamp pattern used by every journal line.</summary>
        public const string TimestampFormat = "yyyy-MM-dd HH:mm:ss.fff";

        /// <summary>Default truncation ceiling for one embedded field (tool args, previews).</summary>
        public const int DefaultMaxFieldChars = 1200;

        /// <summary>Truncation ceiling for exception/failure payloads (stack traces included).</summary>
        public const int DefaultMaxErrorChars = 2000;

        /// <summary>Truncation ceiling for short previews appended to a line.</summary>
        public const int DefaultMaxPreviewChars = 300;

        /// <summary>
        /// Hard ceiling for any entry body passed through <c>AgentJournal.Write</c>: every facade
        /// entry is collapsed to a single line and bounded here. Sized just above the largest
        /// pre-formatted bounded line (<see cref="FormatLlmFailure"/>: prefix + <see cref="DefaultMaxErrorChars"/>
        /// + ellipsis ≈ 2013 chars) so already-bounded builder output is never re-truncated.
        /// </summary>
        public const int DefaultMaxEntryChars = 2048;

        private const string TruncationSuffix = "...";

        /// <summary>
        /// Formats one journal line: local timestamp, bracketed level tag, message.
        /// The timestamp is rendered with the invariant culture so the format is stable
        /// regardless of the machine locale.
        /// </summary>
        public static string Format(DateTime localTimestamp, string level, string message)
        {
            string timestamp = localTimestamp.ToString(TimestampFormat, CultureInfo.InvariantCulture);
            string normalizedLevel = NormalizeLevel(level);
            string body = message ?? string.Empty;
            return timestamp + " [" + normalizedLevel + "] " + body;
        }

        /// <summary>
        /// Normalizes a level tag to upper invariant form; blank input defaults to <c>INFO</c>.
        /// </summary>
        public static string NormalizeLevel(string level)
        {
            if (string.IsNullOrWhiteSpace(level))
            {
                return "INFO";
            }

            return level.Trim().ToUpperInvariant();
        }

        /// <summary>
        /// Collapses CR/LF/tab runs into single spaces (journal entries are one line each) and
        /// truncates surrogate-safely so the result never exceeds <paramref name="maxChars"/>.
        /// </summary>
        public static string CollapseToSingleLine(string text, int maxChars)
        {
            if (string.IsNullOrEmpty(text) || maxChars <= 0)
            {
                return string.Empty;
            }

            string collapsed = text
                .Replace("\r\n", " ")
                .Replace('\r', ' ')
                .Replace('\n', ' ')
                .Replace('\t', ' ');

            return SafeTruncate.TruncateWithSuffix(collapsed, maxChars, TruncationSuffix);
        }

        /// <summary>
        /// Formats a tool execution entry, e.g.
        /// <c>tool get_pawns({}) -&gt; ok, 412 chars, 35 ms</c>. Error entries append the
        /// envelope error text as a bounded preview.
        /// </summary>
        public static string FormatToolCall(string tool, string argsJson, string status, string detail, int resultChars, long durationMs)
        {
            string name = string.IsNullOrWhiteSpace(tool) ? "?" : tool.Trim();
            string args = CollapseToSingleLine(argsJson, DefaultMaxFieldChars);
            string normalizedStatus = string.IsNullOrWhiteSpace(status) ? "ok" : status.Trim().ToLowerInvariant();

            var line = new StringBuilder();
            line.Append("tool ").Append(name).Append('(').Append(args).Append(") -> ")
                .Append(normalizedStatus).Append(", ").Append(resultChars).Append(" chars, ")
                .Append(durationMs).Append(" ms");

            if (!string.IsNullOrEmpty(detail) && !normalizedStatus.Equals("ok", StringComparison.Ordinal))
            {
                line.Append(" | ").Append(CollapseToSingleLine(detail, DefaultMaxPreviewChars));
            }

            return line.ToString();
        }

        /// <summary>
        /// Formats an LLM request summary (counts and sizes only — never message bodies).
        /// </summary>
        public static string FormatLlmRequest(string model, int messageCount, int messagesChars, int toolCount, int toolsSchemaChars)
        {
            string normalizedModel = string.IsNullOrWhiteSpace(model) ? "?" : model.Trim();
            return "llm request: model=" + normalizedModel +
                   ", messages=" + messageCount + " (" + messagesChars + " chars)" +
                   ", tools=" + toolCount + " (schemas " + toolsSchemaChars + " chars)";
        }

        /// <summary>
        /// Formats an LLM response summary: finish reason, content size, tool-call count and a
        /// bounded single-line preview of the content.
        /// </summary>
        public static string FormatLlmResponse(string finishReason, string content, int toolCallCount)
        {
            string reason = string.IsNullOrWhiteSpace(finishReason) ? "?" : finishReason.Trim();
            string body = content ?? string.Empty;
            string preview = CollapseToSingleLine(body, DefaultMaxPreviewChars);
            return "llm response: finish_reason=" + reason +
                   ", content=" + body.Length + " chars" +
                   ", tool_calls=" + toolCallCount +
                   ", preview: " + preview;
        }

        /// <summary>
        /// Formats an LLM failure line; the error payload is collapsed and bounded.
        /// </summary>
        public static string FormatLlmFailure(string error)
        {
            return "llm failure: " + CollapseToSingleLine(error, DefaultMaxErrorChars);
        }

        /// <summary>
        /// Collapses a raw facade message (may contain newlines from exception/provider text and
        /// may be arbitrarily long) into one bounded line. Idempotent for the output of the
        /// Format* builders above, whose lines stay under <see cref="DefaultMaxEntryChars"/>.
        /// </summary>
        public static string SanitizeEntry(string message)
        {
            return CollapseToSingleLine(message ?? string.Empty, DefaultMaxEntryChars);
        }
    }

    /// <summary>
    /// Size-bounded rotation for the agent journal file: once the active log exceeds the
    /// configured size, it is moved to <c>&lt;file&gt;.1</c> (replacing any previous backup)
    /// and a fresh active file starts on the next append. Pure BCL so it is unit-testable.
    /// </summary>
    public static class JournalRotation
    {
        /// <summary>Default ceiling: 5 MiB per journal file before rotation kicks in.</summary>
        public const long DefaultMaxBytes = 5L * 1024L * 1024L;

        /// <summary>
        /// Rotation decision. A non-positive <paramref name="maxBytes"/> disables rotation
        /// entirely (unbounded file); otherwise rotation happens only when the file is
        /// strictly larger than the ceiling.
        /// </summary>
        public static bool NeedsRotation(long currentSizeBytes, long maxBytes)
        {
            return maxBytes > 0 && currentSizeBytes > maxBytes;
        }

        /// <summary>
        /// Rotates <paramref name="filePath"/> to <c>&lt;filePath&gt;.1</c> when it exceeds
        /// <paramref name="maxBytes"/>, replacing any existing backup. The active file is staged
        /// under a temp name and the previous backup is moved out of the way first, so a failed
        /// rotation restores both generations instead of losing either one. IO failures propagate
        /// to the caller (the journal sink swallows them); a missing file never rotates.
        /// <paramref name="onProbeFailure"/> (optional) is invoked when the file size cannot be
        /// probed at all (rotation then stays disabled for this file until a probe succeeds).
        /// </summary>
        public static bool RotateIfNeeded(string filePath, long maxBytes = DefaultMaxBytes, Action<string> onProbeFailure = null)
        {
            if (string.IsNullOrEmpty(filePath))
            {
                return false;
            }

            long currentSize;
            if (!TryCurrentSize(filePath, out currentSize))
            {
                if (onProbeFailure != null)
                {
                    onProbeFailure("agent journal rotation: journal file size probe failed; rotation skipped until the probe works again");
                }

                return false;
            }

            if (!NeedsRotation(currentSize, maxBytes))
            {
                return false;
            }

            string backupPath = filePath + ".1";
            string stagingPath = filePath + ".rot";
            string previousBackupPath = backupPath + ".old";

            // Leftovers of an interrupted rotation are best-effort cleaned before starting.
            TryDelete(stagingPath);
            TryDelete(previousBackupPath);

            // Stage the active file under a temp name: it is never destroyed before its
            // replacement exists, and every failure path below restores it.
            File.Move(filePath, stagingPath);
            try
            {
                bool hadBackup = File.Exists(backupPath);
                if (hadBackup)
                {
                    File.Move(backupPath, previousBackupPath);
                }

                File.Move(stagingPath, backupPath);

                if (hadBackup)
                {
                    TryDelete(previousBackupPath);
                }
            }
            catch
            {
                // Never lose the active log or the previous backup on a failed rotation.
                TryMoveBack(stagingPath, filePath);
                TryMoveBack(previousBackupPath, backupPath);
                throw;
            }

            return true;
        }

        private static void TryDelete(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch
            {
                // Best effort: a leftover staging file must not block rotation.
            }
        }

        private static void TryMoveBack(string from, string to)
        {
            try
            {
                if (File.Exists(from) && !File.Exists(to))
                {
                    File.Move(from, to);
                }
            }
            catch
            {
                // Best effort restore inside the failure path.
            }
        }

        /// <summary>
        /// Current file size in bytes; 0 when the file does not exist.
        /// </summary>
        public static long CurrentSize(string filePath)
        {
            long size;
            TryCurrentSize(filePath, out size);
            return size;
        }

        /// <summary>
        /// File size probe: <c>true</c> with the size (0 for a missing file) when the stat
        /// succeeded, <c>false</c> when the size cannot be determined at all (invalid path,
        /// permission/IO error). Callers can use the failure signal to surface a degraded
        /// rotation instead of silently treating an unstat-able file as empty.
        /// </summary>
        public static bool TryCurrentSize(string filePath, out long sizeBytes)
        {
            sizeBytes = 0L;
            if (string.IsNullOrEmpty(filePath))
            {
                // No path means no file to probe; treated as "no file", not as a failure.
                return true;
            }

            try
            {
                var info = new FileInfo(filePath);
                sizeBytes = info.Exists ? info.Length : 0L;
                return true;
            }
            catch
            {
                return false;
            }
        }
    }

    /// <summary>
    /// Thread-safe append-only sink for the agent journal file. Every append rotates when the
    /// file grew past the size ceiling, then appends one UTF-8 line (no BOM). IO failures are
    /// swallowed: the journal must never break the agent loop or the game. The first failure is
    /// reported once through <c>onError</c> so the host can surface a single warning; later
    /// failures stay silent to avoid spamming the host log. A degraded rotation size probe (the
    /// file cannot be statted, rotation disabled) is reported once through the same hook.
    /// </summary>
    public sealed class JournalFileSink
    {
        private static readonly Encoding Utf8NoBom = new UTF8Encoding(false);

        private readonly object _sync = new object();
        private readonly string _filePath;
        private readonly long _maxBytes;
        private readonly Action<string> _onError;
        private bool _errorReported;
        private bool _probeReported;

        public JournalFileSink(string filePath, long maxBytes = JournalRotation.DefaultMaxBytes, Action<string> onError = null)
        {
            _filePath = filePath ?? throw new ArgumentNullException(nameof(filePath));
            _maxBytes = maxBytes;
            _onError = onError;
        }

        /// <summary>Absolute (or provider-supplied) path of the active journal file.</summary>
        public string FilePath => _filePath;

        /// <summary>
        /// Appends one line (the caller supplies the already-formatted line; a newline is added
        /// by the sink). Never throws: any IO problem is routed to the one-shot error hook.
        /// </summary>
        public void Append(string line)
        {
            if (string.IsNullOrEmpty(line))
            {
                return;
            }

            lock (_sync)
            {
                try
                {
                    string directory = Path.GetDirectoryName(_filePath);
                    if (!string.IsNullOrEmpty(directory))
                    {
                        Directory.CreateDirectory(directory);
                    }

                    JournalRotation.RotateIfNeeded(_filePath, _maxBytes, ReportProbeFailure);
                    File.AppendAllText(_filePath, line + Environment.NewLine, Utf8NoBom);
                }
                catch (Exception ex)
                {
                    ReportError(ex);
                }
            }
        }

        private void ReportError(Exception ex)
        {
            if (_errorReported)
            {
                return;
            }

            _errorReported = true;
            InvokeErrorHook("agent journal write failed: " + (ex == null ? "unknown error" : ex.Message));
        }

        /// <summary>
        /// One-shot notice that the rotation size probe is failing: the journal keeps appending,
        /// but rotation stays disabled until the probe works again, so the host hears about it
        /// once instead of on every append.
        /// </summary>
        private void ReportProbeFailure(string message)
        {
            if (_probeReported)
            {
                return;
            }

            _probeReported = true;
            InvokeErrorHook(message);
        }

        private void InvokeErrorHook(string message)
        {
            if (_onError == null)
            {
                return;
            }

            try
            {
                _onError(message);
            }
            catch
            {
                // The host's warning hook must not be able to break the journal either.
            }
        }
    }
}
