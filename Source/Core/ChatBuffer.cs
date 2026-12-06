using System.Collections.Generic;

namespace RimAssistant.Core
{
    /// <summary>
    /// Backwards-compatible facade over <see cref="ConversationStore"/> representing the active conversation buffer.
    /// Retains the static API used by HTTP endpoints, in-game chat UI, and existing unit tests.
    /// Pure BCL implementation with no Verse dependencies.
    /// </summary>
    public static class ChatBuffer
    {
        /// <summary>
        /// Appends a new chat entry to the active conversation, dropping the oldest if capacity is exceeded.
        /// Returns true if appended successfully, false otherwise.
        /// </summary>
        /// <param name="entry">Chat entry to record.</param>
        public static bool Add(ChatEntry entry)
        {
            return ConversationStore.AppendToActive(entry);
        }

        /// <summary>
        /// Appends a new chat entry to the active conversation, dropping the oldest if capacity is exceeded.
        /// Returns true if appended successfully, false otherwise.
        /// </summary>
        /// <param name="entry">Chat entry to record.</param>
        public static bool Append(ChatEntry entry)
        {
            return ConversationStore.AppendToActive(entry);
        }

        /// <summary>
        /// Returns a snapshot of the last N entries in chronological order from the active conversation.
        /// </summary>
        /// <param name="limit">Maximum number of entries to return (defaults to 200).</param>
        /// <returns>A new list of chat entries in chronological order.</returns>
        public static List<ChatEntry> Snapshot(int limit = 200)
        {
            return ConversationStore.SnapshotActive(limit);
        }

        /// <summary>
        /// Clears all entries from the active conversation.
        /// </summary>
        public static void Clear()
        {
            ConversationStore.ClearActive();
        }
    }
}
