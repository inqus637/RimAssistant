using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json;

namespace RimAssistant.Core
{
    /// <summary>
    /// Represents a single recorded message or tool interaction in a conversation.
    /// Serialized into snake_case JSON format. Pure BCL type for unit testing.
    /// </summary>
    public class ChatEntry
    {
        /// <summary>
        /// Message sender role: "user", "assistant", "tool", or "system".
        /// </summary>
        [JsonProperty("role")]
        public string Role { get; set; }

        /// <summary>
        /// Text content of the message or truncated tool output.
        /// </summary>
        [JsonProperty("content")]
        public string Content { get; set; }

        /// <summary>
        /// Tool name when role is "tool", or null otherwise.
        /// </summary>
        [JsonProperty("tool")]
        public string Tool { get; set; }

        /// <summary>
        /// Execution status: "ok", "error", "cancelled", or null.
        /// </summary>
        [JsonProperty("status")]
        public string Status { get; set; }

        /// <summary>
        /// UTC timestamp when the entry was created.
        /// </summary>
        [JsonProperty("ts")]
        public DateTime Ts { get; set; } = DateTime.UtcNow;

        /// <summary>
        /// Compact one-liner summaries of all tool calls made during this turn (assistant only).
        /// Null when there are no tool calls.
        /// </summary>
        [JsonProperty("tool_calls", NullValueHandling = NullValueHandling.Ignore)]
        public List<string> ToolCalls { get; set; }

        /// <summary>
        /// True if this entry represents a cheat tool execution; null otherwise.
        /// </summary>
        [JsonProperty("cheat", NullValueHandling = NullValueHandling.Ignore)]
        public bool? Cheat { get; set; }

        /// <summary>
        /// Game tick when this entry was recorded (0 if outside map or not loaded).
        /// </summary>
        [JsonProperty("tick")]
        public int Tick { get; set; }
    }

    /// <summary>
    /// Represents a named conversation thread containing recorded chat entries.
    /// Pure BCL type serialized with Newtonsoft.Json.
    /// </summary>
    public class Conversation
    {
        [JsonProperty("id")]
        public string Id { get; set; } = Guid.NewGuid().ToString("N");

        [JsonProperty("title")]
        public string Title { get; set; } = string.Empty;

        [JsonProperty("created_utc")]
        public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;

        [JsonProperty("messages")]
        public List<ChatEntry> Messages { get; set; } = new List<ChatEntry>();

        [JsonProperty("summary", NullValueHandling = NullValueHandling.Ignore)]
        public string Summary { get; set; }

        [JsonProperty("working_notes", NullValueHandling = NullValueHandling.Ignore)]
        public string WorkingNotes { get; set; }
    }

    /// <summary>
    /// Thread-safe in-memory store for multiple conversation threads and active conversation management.
    /// Pure BCL implementation with no Verse or UnityEngine dependencies.
    /// </summary>
    public static class ConversationStore
    {
        public const int MaxEntriesPerConversation = 500;
        public const int MaxConversations = 50;

        /// <summary>
        /// Injected error logger delegate for reporting conversation-level loss events (e.g. dropped appends).
        /// </summary>
        public static Action<string> ErrorLogger;

        /// <summary>
        /// Notifies listeners (e.g. AgentLoop live session cache) when a conversation is cleared or deleted
        /// (passes conversation ID) or when the entire store is reset or reloaded (passes null).
        /// Always invoked outside _syncLock.
        /// </summary>
        public static Action<string> OnInvalidated;

        private static readonly ConcurrentDictionary<string, Conversation> _conversations =
            new ConcurrentDictionary<string, Conversation>(StringComparer.OrdinalIgnoreCase);

        private static readonly object _syncLock = new object();
        private static volatile string _activeId;

        static ConversationStore()
        {
            EnsureInitialized();
        }

        /// <summary>
        /// Gets the identifier of the currently active conversation.
        /// </summary>
        public static string ActiveId
        {
            get
            {
                lock (_syncLock)
                {
                    EnsureInitialized();
                    return _activeId;
                }
            }
        }

        /// <summary>
        /// Attempts to create a new conversation thread, enforcing the MaxConversations limit.
        /// </summary>
        /// <param name="title">Optional initial title (defaults to empty string).</param>
        /// <param name="error">Output error message if creation failed, or null on success.</param>
        /// <returns>The created conversation, or null if limit reached.</returns>
        public static Conversation TryCreate(string title, out string error)
        {
            lock (_syncLock)
            {
                EnsureInitialized();
                if (_conversations.Count >= MaxConversations)
                {
                    error = $"conversation limit reached (max {MaxConversations})";
                    return null;
                }

                error = null;
                var conv = new Conversation
                {
                    Id = Guid.NewGuid().ToString("N"),
                    Title = title ?? string.Empty,
                    CreatedUtc = DateTime.UtcNow,
                    Messages = new List<ChatEntry>()
                };

                bool isFirst = _conversations.IsEmpty;
                _conversations[conv.Id] = conv;

                if (isFirst || string.IsNullOrEmpty(_activeId) || !_conversations.ContainsKey(_activeId))
                {
                    _activeId = conv.Id;
                }

                return conv;
            }
        }

        /// <summary>
        /// Creates a new conversation. If it is the first conversation, it becomes active.
        /// Wrapper over <see cref="TryCreate"/>; returns null if the 50 conversation limit is reached.
        /// </summary>
        /// <param name="title">Optional initial title (defaults to empty string).</param>
        /// <returns>The created conversation, or null if limit reached.</returns>
        public static Conversation Create(string title = null)
        {
            return TryCreate(title, out _);
        }

        /// <summary>
        /// Returns all conversations ordered chronologically by creation timestamp (oldest first).
        /// Returns deep copies to ensure callers cannot mutate the internal store state.
        /// </summary>
        public static List<Conversation> List()
        {
            lock (_syncLock)
            {
                EnsureInitialized();
                return _conversations.Values
                    .OrderBy(c => c.CreatedUtc)
                    .Select(CloneConversation)
                    .ToList();
            }
        }

        /// <summary>
        /// Returns deep copies of all conversations (messages and tool-call lists cloned)
        /// under the store lock. Safe to serialize while the agent loop is appending:
        /// live instances are never exposed. Used by the save-game path.
        /// </summary>
        public static List<Conversation> SnapshotAll()
        {
            lock (_syncLock)
            {
                EnsureInitialized();
                return _conversations.Values
                    .OrderBy(c => c.CreatedUtc)
                    .Select(CloneConversation)
                    .ToList();
            }
        }

        /// <summary>
        /// Sets the conversation with the given identifier as active.
        /// </summary>
        /// <param name="id">Conversation identifier.</param>
        /// <returns><c>true</c> if the conversation exists and was activated; otherwise, <c>false</c>.</returns>
        public static bool Select(string id)
        {
            if (string.IsNullOrEmpty(id))
                return false;

            lock (_syncLock)
            {
                if (_conversations.ContainsKey(id))
                {
                    _activeId = id;
                    return true;
                }
                return false;
            }
        }

        /// <summary>
        /// Deletes a conversation by its identifier.
        /// If the deleted conversation was active, switches active to the most recent remaining conversation.
        /// If no conversations remain, creates a new empty active conversation (never leaves 0 conversations).
        /// </summary>
        /// <param name="id">Conversation identifier to delete.</param>
        /// <returns><c>true</c> if found and deleted; otherwise, <c>false</c>.</returns>
        public static bool Delete(string id)
        {
            if (string.IsNullOrEmpty(id))
                return false;

            bool deleted = false;
            lock (_syncLock)
            {
                if (!_conversations.TryRemove(id, out _))
                {
                    return false;
                }
                deleted = true;

                if (_conversations.IsEmpty)
                {
                    var newConv = new Conversation
                    {
                        Id = Guid.NewGuid().ToString("N"),
                        Title = string.Empty,
                        CreatedUtc = DateTime.UtcNow,
                        Messages = new List<ChatEntry>()
                    };
                    _conversations[newConv.Id] = newConv;
                    _activeId = newConv.Id;
                }
                else if (string.Equals(_activeId, id, StringComparison.OrdinalIgnoreCase) || !_conversations.ContainsKey(_activeId))
                {
                    var freshest = _conversations.Values
                        .OrderByDescending(c => c.CreatedUtc)
                        .First();
                    _activeId = freshest.Id;
                }
            }

            if (deleted)
            {
                OnInvalidated?.Invoke(id);
            }
            return deleted;
        }

        /// <summary>
        /// Renames an existing conversation.
        /// </summary>
        /// <param name="id">Conversation identifier.</param>
        /// <param name="title">New title.</param>
        /// <returns><c>true</c> if renamed; <c>false</c> if conversation was not found.</returns>
        public static bool Rename(string id, string title)
        {
            if (string.IsNullOrEmpty(id))
                return false;

            lock (_syncLock)
            {
                if (_conversations.TryGetValue(id, out var conv))
                {
                    conv.Title = title ?? string.Empty;
                    return true;
                }
                return false;
            }
        }

        /// <summary>
        /// Appends a chat entry to the conversation with the specified identifier.
        /// Enforces the 500-entry ring buffer and auto-generates title on the first user message.
        /// Returns true if appended successfully, or false if conversation was not found or entry is null.
        /// </summary>
        public static bool Append(string convId, ChatEntry entry)
        {
            if (entry == null)
                return false;

            bool appended;
            lock (_syncLock)
            {
                EnsureInitialized();
                if (!string.IsNullOrEmpty(convId) && _conversations.TryGetValue(convId, out var conv))
                {
                    AppendInternal(conv, entry);
                    appended = true;
                }
                else
                {
                    appended = false;
                }
            }

            if (!appended)
            {
                string role = entry.Role ?? string.Empty;
                ErrorLogger?.Invoke($"conversation append dropped: conversation {convId} not found (role={role})");
            }

            return appended;
        }

        /// <summary>
        /// Appends a chat entry to the currently active conversation.
        /// Returns true if appended successfully, or false if active conversation was not found or entry is null.
        /// </summary>
        public static bool AppendToActive(ChatEntry entry)
        {
            if (entry == null)
                return false;

            string activeId;
            bool appended = false;
            lock (_syncLock)
            {
                EnsureInitialized();
                activeId = _activeId;
                if (!string.IsNullOrEmpty(activeId) && _conversations.TryGetValue(activeId, out var conv))
                {
                    AppendInternal(conv, entry);
                    appended = true;
                }
            }

            if (!appended)
            {
                string role = entry.Role ?? string.Empty;
                ErrorLogger?.Invoke($"conversation append dropped: conversation {activeId} not found (role={role})");
            }

            return appended;
        }

        /// <summary>
        /// Alias for <see cref="AppendToActive"/>.
        /// </summary>
        public static bool Append(ChatEntry entry) => AppendToActive(entry);

        /// <summary>
        /// Gets the compacted conversation summary for the specified conversation, or null if none.
        /// </summary>
        public static string GetSummary(string id)
        {
            if (string.IsNullOrEmpty(id))
            {
                return null;
            }

            lock (_syncLock)
            {
                EnsureInitialized();
                return _conversations.TryGetValue(id, out var conv) ? conv.Summary : null;
            }
        }

        /// <summary>
        /// Updates the compacted conversation summary for the specified conversation.
        /// </summary>
        public static bool SetSummary(string id, string summary)
        {
            if (string.IsNullOrEmpty(id))
            {
                return false;
            }

            lock (_syncLock)
            {
                EnsureInitialized();
                if (_conversations.TryGetValue(id, out var conv))
                {
                    conv.Summary = string.IsNullOrWhiteSpace(summary) ? null : summary;
                    return true;
                }
                return false;
            }
        }

        /// <summary>
        /// Gets the bounded working notes stored for the specified conversation, or empty string if none.
        /// </summary>
        public static string GetWorkingNotes(string id)
        {
            if (string.IsNullOrEmpty(id))
            {
                return string.Empty;
            }

            lock (_syncLock)
            {
                EnsureInitialized();
                return _conversations.TryGetValue(id, out var conv) ? (conv.WorkingNotes ?? string.Empty) : string.Empty;
            }
        }

        /// <summary>
        /// Updates the bounded working notes stored for the specified conversation.
        /// </summary>
        public static bool SetWorkingNotes(string id, string notes)
        {
            if (string.IsNullOrEmpty(id))
            {
                return false;
            }

            lock (_syncLock)
            {
                EnsureInitialized();
                if (_conversations.TryGetValue(id, out var conv))
                {
                    conv.WorkingNotes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
                    return true;
                }
                return false;
            }
        }

        /// <summary>
        /// Returns a snapshot of the last N entries in chronological order for the given conversation.
        /// Returns deep copies of entries to protect the store from concurrent background mutations.
        /// </summary>
        /// <param name="convId">Conversation identifier.</param>
        /// <param name="limit">Maximum number of entries to return (defaults to 200).</param>
        public static List<ChatEntry> Snapshot(string convId, int limit = 200)
        {
            if (limit <= 0)
            {
                limit = 200;
            }

            if (string.IsNullOrEmpty(convId))
            {
                return new List<ChatEntry>();
            }

            lock (_syncLock)
            {
                EnsureInitialized();
                if (!_conversations.TryGetValue(convId, out var conv) || conv.Messages == null || conv.Messages.Count == 0)
                {
                    return new List<ChatEntry>();
                }

                int count = Math.Min(limit, conv.Messages.Count);
                int skip = conv.Messages.Count - count;
                return conv.Messages.Skip(skip).Take(count).Select(CloneEntry).ToList();
            }
        }

        /// <summary>
        /// Returns a snapshot of the last N entries in chronological order for the currently active conversation.
        /// </summary>
        public static List<ChatEntry> SnapshotActive(int limit = 200)
        {
            lock (_syncLock)
            {
                EnsureInitialized();
                return Snapshot(_activeId, limit);
            }
        }

        /// <summary>
        /// Clears all messages from the conversation with the specified identifier.
        /// </summary>
        /// <param name="id">Conversation identifier.</param>
        public static void Clear(string id)
        {
            if (string.IsNullOrEmpty(id))
                return;

            bool cleared = false;
            lock (_syncLock)
            {
                EnsureInitialized();
                if (_conversations.TryGetValue(id, out var conv))
                {
                    if (conv.Messages != null)
                    {
                        conv.Messages.Clear();
                    }
                    conv.Summary = null;
                    conv.WorkingNotes = null;
                    cleared = true;
                }
            }

            if (cleared)
            {
                OnInvalidated?.Invoke(id);
            }
        }

        /// <summary>
        /// Clears all messages from the currently active conversation.
        /// </summary>
        public static void ClearActive()
        {
            string targetId;
            lock (_syncLock)
            {
                EnsureInitialized();
                targetId = _activeId;
            }
            Clear(targetId);
        }

        /// <summary>
        /// Gets a conversation by identifier, or null if not found.
        /// Live handle, only for the UI thread; hand out Snapshot* externally.
        /// </summary>
        public static Conversation Get(string id)
        {
            if (string.IsNullOrEmpty(id))
                return null;

            lock (_syncLock)
            {
                _conversations.TryGetValue(id, out var conv);
                return conv;
            }
        }

        /// <summary>
        /// Gets the currently active conversation.
        /// Live handle, only for the UI thread; hand out Snapshot* externally.
        /// </summary>
        public static Conversation GetActive()
        {
            lock (_syncLock)
            {
                EnsureInitialized();
                _conversations.TryGetValue(_activeId, out var conv);
                return conv;
            }
        }

        /// <summary>
        /// Restores conversation store from a collection of loaded conversations.
        /// Used when loading saves or resetting state.
        /// </summary>
        public static void Load(IEnumerable<Conversation> conversations, string activeId = null)
        {
            lock (_syncLock)
            {
                _conversations.Clear();

                if (conversations != null)
                {
                    foreach (var conv in conversations)
                    {
                        if (conv != null && !string.IsNullOrEmpty(conv.Id))
                        {
                            if (conv.Messages == null)
                            {
                                conv.Messages = new List<ChatEntry>();
                            }
                            else if (conv.Messages.Count > MaxEntriesPerConversation)
                            {
                                conv.Messages = conv.Messages.Skip(conv.Messages.Count - MaxEntriesPerConversation).ToList();
                            }
                            _conversations[conv.Id] = conv;
                        }
                    }
                }

                if (_conversations.IsEmpty)
                {
                    var newConv = new Conversation
                    {
                        Id = Guid.NewGuid().ToString("N"),
                        Title = string.Empty,
                        CreatedUtc = DateTime.UtcNow,
                        Messages = new List<ChatEntry>()
                    };
                    _conversations[newConv.Id] = newConv;
                    _activeId = newConv.Id;
                }
                else
                {
                    if (!string.IsNullOrEmpty(activeId) && _conversations.ContainsKey(activeId))
                    {
                        _activeId = activeId;
                    }
                    else
                    {
                        _activeId = _conversations.Values.OrderBy(c => c.CreatedUtc).First().Id;
                    }
                }
            }

            OnInvalidated?.Invoke(null);
        }

        /// <summary>
        /// Resets the store to a single empty conversation.
        /// </summary>
        public static void Reset()
        {
            lock (_syncLock)
            {
                _conversations.Clear();
                _activeId = null;
                EnsureInitialized();
            }

            OnInvalidated?.Invoke(null);
        }

        /// <summary>
        /// Generates a compact title from the first ~40 characters of message text, cut on word boundary.
        /// </summary>
        public static string GenerateTitle(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return string.Empty;

            string cleaned = Regex.Replace(text.Trim(), @"\s+", " ");

            if (cleaned.Length <= 40)
                return cleaned;

            string sub = SafeTruncate.Cut(cleaned, 40);
            int lastSpace = sub.LastIndexOf(' ');
            if (lastSpace > 0)
            {
                sub = SafeTruncate.Cut(sub, lastSpace).TrimEnd();
            }

            return sub + "...";
        }

        private static void EnsureInitialized()
        {
            if (_conversations.IsEmpty)
            {
                var conv = new Conversation
                {
                    Id = Guid.NewGuid().ToString("N"),
                    Title = string.Empty,
                    CreatedUtc = DateTime.UtcNow,
                    Messages = new List<ChatEntry>()
                };
                _conversations[conv.Id] = conv;
                _activeId = conv.Id;
            }
            else if (string.IsNullOrEmpty(_activeId) || !_conversations.ContainsKey(_activeId))
            {
                _activeId = _conversations.Values.OrderBy(c => c.CreatedUtc).First().Id;
            }
        }

        private static Conversation CloneConversation(Conversation conv)
        {
            return new Conversation
            {
                Id = conv.Id,
                Title = conv.Title,
                CreatedUtc = conv.CreatedUtc,
                Messages = conv.Messages == null
                    ? new List<ChatEntry>()
                    : conv.Messages.Select(CloneEntry).ToList(),
                Summary = conv.Summary,
                WorkingNotes = conv.WorkingNotes
            };
        }

        private static ChatEntry CloneEntry(ChatEntry e)
        {
            return new ChatEntry
            {
                Role = e.Role,
                Content = e.Content,
                Tool = e.Tool,
                Status = e.Status,
                Ts = e.Ts,
                ToolCalls = e.ToolCalls == null ? null : new List<string>(e.ToolCalls),
                Cheat = e.Cheat,
                Tick = e.Tick
            };
        }

        private static void AppendInternal(Conversation conv, ChatEntry entry)
        {
            if (conv == null || entry == null)
                return;

            if (string.Equals(entry.Role, "user", StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(conv.Title) || conv.Title == "New conversation")
                {
                    if (!string.IsNullOrWhiteSpace(entry.Content))
                    {
                        conv.Title = GenerateTitle(entry.Content);
                    }
                }
            }

            if (conv.Messages == null)
            {
                conv.Messages = new List<ChatEntry>();
            }

            if (conv.Messages.Count >= MaxEntriesPerConversation)
            {
                conv.Messages.RemoveAt(0);
            }
            conv.Messages.Add(entry);
        }
    }
}
