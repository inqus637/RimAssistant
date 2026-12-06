using System;
using System.Collections.Generic;

namespace RimAssistant.Construction
{
    /// <summary>
    /// Result of ceiling enforcement including final payload length, total drops by key,
    /// passes executed, and whether all eligible items were exhausted.
    /// </summary>
    public sealed class CeilingResult
    {
        public int FinalLength;
        public Dictionary<string, int> TotalDroppedByKey;
        public int PassesExecuted;
        public bool FullyExhausted;
        public bool FitsWithinCeiling;
    }

    /// <summary>
    /// Pure BCL helper that enforces prioritization and character ceilings for assess_build_site payload.
    /// Free of Verse, RimWorld, and Newtonsoft.Json dependencies.
    /// </summary>
    public static class AssessPayloadGate
    {
        /// <summary>
        /// Fixed priority order for element eviction when payload exceeds budget ceiling.
        /// Keys earlier in the list are dropped before keys later in the list.
        /// </summary>
        public static readonly string[] EvictionPriority = new[]
        {
            "candidates",
            "floors_available_now",
            "walls_available_now",
            "shared_wall_cells",
            "obstacles",
            "deficit",
            "cost_positions",
            "notes",
            "prep_work"
        };

        /// <summary>
        /// Tracks mutable items and exact item JSON string representations for one sliceable key.
        /// </summary>
        public sealed class SliceTrack
        {
            public System.Collections.IList Items;
            public List<string> Json;

            public SliceTrack(System.Collections.IList items, List<string> json)
            {
                Items = items;
                Json = json;
            }
        }

        /// <summary>
        /// Calculates the character reduction if the last element of the list is dropped.
        /// If count > 1: jsonLen + 1 (for comma).
        /// If count == 1: jsonLen (only item in brackets).
        /// If count == 0: 0.
        /// </summary>
        public static int ElementCharCost(int count, int jsonLength)
        {
            if (count <= 0) return 0;
            if (count == 1) return jsonLength;
            return jsonLength + 1; // 1 for comma
        }

        /// <summary>
        /// Sequentially trims items in eviction priority order using exact arithmetic delta calculation.
        /// Avoids full JSON re-serialization in loop passes.
        /// </summary>
        /// <param name="tracksByKey">Tracked lists and json string representations by eviction key.</param>
        /// <param name="currentPayloadLength">Current serialized compact payload length.</param>
        /// <param name="maxChars">Budget ceiling.</param>
        /// <param name="newPayloadLength">Resulting payload length after trimming.</param>
        /// <returns>Dictionary of dropped item counts by key.</returns>
        public static Dictionary<string, int> EnforceCeilingArithmetic(
            Dictionary<string, SliceTrack> tracksByKey,
            int currentPayloadLength,
            int maxChars,
            out int newPayloadLength)
        {
            var droppedByKey = new Dictionary<string, int>(StringComparer.Ordinal);
            newPayloadLength = currentPayloadLength;
            if (tracksByKey == null) return droppedByKey;

            foreach (var key in EvictionPriority)
            {
                droppedByKey[key] = 0;
            }

            int payloadLen = currentPayloadLength;
            if (payloadLen <= maxChars)
            {
                return droppedByKey;
            }

            foreach (var key in EvictionPriority)
            {
                if (!tracksByKey.TryGetValue(key, out var track) || track == null || track.Items == null || track.Json == null)
                {
                    continue;
                }

                while (track.Items.Count > 0 && payloadLen > maxChars)
                {
                    int lastIndex = track.Items.Count - 1;
                    int jsonLen = lastIndex < track.Json.Count ? (track.Json[lastIndex]?.Length ?? 0) : 0;
                    int delta = ElementCharCost(track.Items.Count, jsonLen);

                    track.Items.RemoveAt(lastIndex);
                    if (lastIndex < track.Json.Count)
                    {
                        track.Json.RemoveAt(lastIndex);
                    }

                    payloadLen -= delta;
                    droppedByKey[key]++;
                }

                if (payloadLen <= maxChars)
                {
                    break;
                }
            }

            newPayloadLength = payloadLen;
            return droppedByKey;
        }

        public static Dictionary<string, int> EnforceCeilingArithmetic(
            Dictionary<string, SliceTrack> tracksByKey,
            int currentPayloadLength,
            int maxChars)
        {
            return EnforceCeilingArithmetic(tracksByKey, currentPayloadLength, maxChars, out _);
        }

        /// <summary>
        /// Enforces payload ceiling in a loop: evicts items by EvictionPriority, adds service notes via addNote,
        /// and repeats eviction if newly added service notes push the payload over ceiling again.
        /// Guaranteed bounded to maxPasses.
        /// </summary>
        public static CeilingResult EnforceCeilingWithNotes(
            Dictionary<string, SliceTrack> tracks,
            int currentLen,
            int maxChars,
            Func<string, int> noteCharCost,
            Action<string> addNote,
            int maxPasses)
        {
            var totalDropped = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var key in EvictionPriority)
            {
                totalDropped[key] = 0;
            }

            var notedKeys = new HashSet<string>(StringComparer.Ordinal);
            int passes = 0;
            int payloadLen = currentLen;
            bool exhausted = false;

            while (passes < maxPasses && payloadLen > maxChars)
            {
                passes++;
                var droppedPass = EnforceCeilingArithmetic(tracks, payloadLen, maxChars, out int reducedLen);
                payloadLen = reducedLen;
                bool anyDropped = false;
                var addedNotes = new List<string>();

                foreach (var kvp in droppedPass)
                {
                    if (kvp.Value > 0)
                    {
                        anyDropped = true;
                        totalDropped[kvp.Key] += kvp.Value;
                        if (notedKeys.Add(kvp.Key))
                        {
                            string msg = $"payload capped to {maxChars} chars; dropped: {kvp.Key}";
                            addedNotes.Add(msg);
                        }
                    }
                }

                if (anyDropped)
                {
                    // Add service notes
                    foreach (var noteStr in addedNotes)
                    {
                        int delta = noteCharCost != null ? noteCharCost(noteStr) : 0;
                        payloadLen += delta;
                        if (addNote != null)
                        {
                            addNote(noteStr);
                        }
                    }
                }
                else
                {
                    exhausted = true;
                    break;
                }

                if (payloadLen <= maxChars)
                {
                    break;
                }
            }

            if (payloadLen > maxChars && !exhausted)
            {
                bool hasRemaining = false;
                if (tracks != null)
                {
                    foreach (var track in tracks.Values)
                    {
                        if (track != null && track.Items != null && track.Items.Count > 0)
                        {
                            hasRemaining = true;
                            break;
                        }
                    }
                }
                exhausted = !hasRemaining;
            }

            return new CeilingResult
            {
                FinalLength = payloadLen,
                TotalDroppedByKey = totalDropped,
                PassesExecuted = passes,
                FullyExhausted = exhausted,
                FitsWithinCeiling = payloadLen <= maxChars
            };
        }

        /// <summary>
        /// Legacy / test-convenience overload taking IList and a length callback, if needed.
        /// </summary>
        public static Dictionary<string, int> EnforceCeiling(
            Dictionary<string, System.Collections.IList> itemsByKey,
            Func<int> getPayloadLength,
            int maxChars)
        {
            var droppedByKey = new Dictionary<string, int>(StringComparer.Ordinal);
            if (itemsByKey == null || getPayloadLength == null) return droppedByKey;

            foreach (var key in EvictionPriority)
            {
                droppedByKey[key] = 0;
            }

            if (getPayloadLength() <= maxChars)
            {
                return droppedByKey;
            }

            foreach (var key in EvictionPriority)
            {
                if (!itemsByKey.TryGetValue(key, out var list) || list == null || list.Count == 0)
                {
                    continue;
                }

                while (list.Count > 0 && getPayloadLength() > maxChars)
                {
                    list.RemoveAt(list.Count - 1);
                    droppedByKey[key]++;
                }

                if (getPayloadLength() <= maxChars)
                {
                    break;
                }
            }

            return droppedByKey;
        }
    }
}
