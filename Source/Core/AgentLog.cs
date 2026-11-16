using System;
using System.Collections.Generic;
using System.Linq;

namespace RimAssistant.Core
{
    /// <summary>
    /// Thread-safe in-memory circular log buffer for agent actions, tool calls, and diagnostics.
    /// Retains the last <see cref="Capacity"/> entries and additionally counts every entry ever
    /// written during the process session, so a consumer can tell that the returned list is only
    /// the tail of the log (<see cref="TotalLogged"/> &gt; number of returned entries).
    /// Deliberately survives world transitions: the counters are per process session, not per world.
    /// </summary>
    public static class AgentLog
    {
        /// <summary>
        /// Ring capacity: how many most recent entries the buffer is able to retain.
        /// Anything older is evicted and is only visible through <see cref="TotalLogged"/>.
        /// </summary>
        public const int MaxEntries = 2000;

        /// <summary>
        /// Default number of entries returned by <see cref="Snapshot"/> when no limit is requested.
        /// </summary>
        public const int DefaultLimit = 50;

        private static readonly Queue<AgentLogEntry> Buffer = new Queue<AgentLogEntry>(MaxEntries);
        private static readonly object SyncLock = new object();

        /// <summary>
        /// Total number of entries written since process start. Incremented exactly once per accepted
        /// write under <see cref="SyncLock"/>; never reset, not even by <see cref="Clear"/>.
        /// </summary>
        private static long _totalLogged;

        /// <summary>
        /// Sequence source: monotonic id handed to every written entry. Incremented exactly once per
        /// accepted write under <see cref="SyncLock"/>; never reset.
        /// </summary>
        private static long _lastSeq;

        /// <summary>
        /// Actual ring capacity (read-only view of <see cref="MaxEntries"/>).
        /// </summary>
        public static int Capacity => MaxEntries;

        /// <summary>
        /// How many entries have been logged in this process session, including evicted ones.
        /// </summary>
        public static long TotalLogged
        {
            get
            {
                lock (SyncLock)
                {
                    return _totalLogged;
                }
            }
        }

        /// <summary>
        /// Sequence number handed to the most recently written entry (0 while nothing was written).
        /// </summary>
        public static long LastSeq
        {
            get
            {
                lock (SyncLock)
                {
                    return _lastSeq;
                }
            }
        }

        /// <summary>
        /// Records an event with the specified kind and detail into the ring buffer.
        /// </summary>
        /// <param name="kind">Event kind ("tool_call", "llm_error", "info", "error").</param>
        /// <param name="detail">Detailed text or message.</param>
        public static void Info(string kind, string detail)
        {
            Add(new AgentLogEntry
            {
                Ts = DateTime.UtcNow,
                Kind = kind ?? "info",
                Detail = detail
            });
        }

        /// <summary>
        /// Convenience overload recording an informational event.
        /// </summary>
        /// <param name="detail">Informational message.</param>
        public static void Info(string detail)
        {
            Info("info", detail);
        }

        /// <summary>
        /// Records an error event with the specified kind and detail into the ring buffer.
        /// </summary>
        /// <param name="kind">Error event kind ("agent_error", "llm_error", etc.).</param>
        /// <param name="detail">Error details or exception message.</param>
        public static void Error(string kind, string detail)
        {
            Add(new AgentLogEntry
            {
                Ts = DateTime.UtcNow,
                Kind = kind ?? "error",
                Detail = detail
            });
        }

        /// <summary>
        /// Convenience overload recording an error event.
        /// </summary>
        /// <param name="detail">Error details or exception message.</param>
        public static void Error(string detail)
        {
            Error("error", detail);
        }

        /// <summary>
        /// Records a tool call execution entry into the ring buffer.
        /// </summary>
        /// <param name="tool">Name of the invoked tool.</param>
        /// <param name="argsJson">JSON string representing tool parameters.</param>
        /// <param name="status">Execution status ("ok" or "error").</param>
        /// <param name="detail">Status message, result summary, or error details.</param>
        /// <param name="cheat">Optional flag indicating whether this was a cheat tool call.</param>
        public static void ToolCall(string tool, string argsJson, string status, string detail, bool? cheat = null)
        {
            Add(new AgentLogEntry
            {
                Ts = DateTime.UtcNow,
                Kind = "tool_call",
                Tool = tool,
                Args = argsJson,
                Status = status,
                Detail = detail,
                Cheat = cheat
            });
        }

        /// <summary>
        /// Records a dev call execution entry into the ring buffer.
        /// </summary>
        /// <param name="action">Name of the invoked dev action.</param>
        /// <param name="argsJson">JSON string representing parameters.</param>
        /// <param name="status">Execution status ("ok" or "error").</param>
        /// <param name="detail">Status message, result summary, or error details.</param>
        public static void DevCall(string action, string argsJson, string status, string detail)
        {
            Add(new AgentLogEntry
            {
                Ts = DateTime.UtcNow,
                Kind = "dev_call",
                Tool = action,
                Args = argsJson,
                Status = status,
                Detail = detail
            });
        }

        /// <summary>
        /// Returns a snapshot of the last N entries in chronological order (from older to newer).
        /// The snapshot is always the newest tail of the log: entries older than the ring capacity
        /// are already evicted and cannot be returned. Compare <see cref="TotalLogged"/> with the
        /// returned count to know whether the beginning of the session is missing.
        /// A limit above <see cref="Capacity"/> behaves exactly like the whole ring.
        /// </summary>
        /// <param name="limit">Maximum number of entries to return (defaults to <see cref="DefaultLimit"/>).</param>
        /// <returns>A list of log entries in chronological order.</returns>
        public static List<AgentLogEntry> Snapshot(int limit = DefaultLimit)
        {
            if (limit <= 0)
            {
                limit = DefaultLimit;
            }

            lock (SyncLock)
            {
                if (Buffer.Count == 0)
                {
                    return new List<AgentLogEntry>();
                }

                int count = Math.Min(limit, Buffer.Count);
                int skip = Buffer.Count - count;
                return Buffer.Skip(skip).Take(count).ToList();
            }
        }

        /// <summary>
        /// Builds the honest /api/v1/logs payload: the tail snapshot together with the ring capacity
        /// and the total number of entries written this session, all read under one lock so the
        /// counters and the returned entries cannot drift apart.
        /// A limit at or above <see cref="Capacity"/> is clamped to the capacity — asking for more
        /// than the ring can hold behaves exactly like asking for the whole ring.
        /// </summary>
        /// <param name="limit">Maximum number of entries to return (defaults to <see cref="DefaultLimit"/>).</param>
        public static AgentLogsResponse SnapshotPayload(int limit = DefaultLimit)
        {
            if (limit <= 0)
            {
                limit = DefaultLimit;
            }
            if (limit > MaxEntries)
            {
                limit = MaxEntries;
            }

            var payload = new AgentLogsResponse { Capacity = MaxEntries };
            lock (SyncLock)
            {
                int count = Math.Min(limit, Buffer.Count);
                int skip = Buffer.Count - count;
                payload.Entries = Buffer.Skip(skip).Take(count).ToList();
                payload.TotalLogged = _totalLogged;
                payload.Returned = payload.Entries.Count;
            }
            return payload;
        }

        /// <summary>
        /// Clears the ring buffer only. Counters (<see cref="TotalLogged"/>, <see cref="LastSeq"/>)
        /// stay monotonic for the whole process session: they are the honesty signal of the ring,
        /// resetting them would make "the tail is all we have" unreadable again.
        /// </summary>
        public static void Clear()
        {
            lock (SyncLock)
            {
                Buffer.Clear();
            }
        }

        private static void Add(AgentLogEntry entry)
        {
            if (entry == null)
                return;

            lock (SyncLock)
            {
                // Exactly one sequence step and exactly one counter increment per accepted write,
                // taken under the same lock as the ring mutation, so snapshot deltas are consistent.
                _lastSeq++;
                _totalLogged++;
                entry.Seq = _lastSeq;

                if (Buffer.Count >= MaxEntries)
                {
                    Buffer.Dequeue();
                }
                Buffer.Enqueue(entry);
            }
        }
    }

    /// <summary>
    /// Payload of GET /api/v1/logs: the ring tail plus the counters that admit how much of the
    /// session the tail really covers. Serialized as
    /// { "entries": [...], "capacity": N, "total_logged": N, "returned": N }.
    /// </summary>
    public class AgentLogsResponse
    {
        public List<AgentLogEntry> Entries { get; set; } = new List<AgentLogEntry>();

        /// <summary>Ring capacity: the maximum number of most recent entries that can be retained.</summary>
        public int Capacity { get; set; }

        /// <summary>Entries written in this process session, including evicted ones.</summary>
        public long TotalLogged { get; set; }

        /// <summary>How many entries this response actually carries (== entries.Count).</summary>
        public int Returned { get; set; }
    }
}
