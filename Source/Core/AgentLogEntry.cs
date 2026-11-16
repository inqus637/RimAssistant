using System;
using Newtonsoft.Json;

namespace RimAssistant.Core
{
    /// <summary>
    /// Represents a recorded entry in the agent ring buffer.
    /// Serialized into snake_case JSON format.
    /// </summary>
    public class AgentLogEntry
    {
        /// <summary>
        /// Monotonic per-process sequence number handed out by <see cref="AgentLog"/> when the entry
        /// was written. Serialized as "seq". Strictly increasing and gapless across the ring tail, so
        /// a consumer can prove that entries between two visible records were not silently dropped
        /// and can detect that older records were evicted (seq of the first visible entry &gt; 1).
        /// </summary>
        public long Seq { get; set; }

        public DateTime Ts { get; set; } = DateTime.UtcNow;
        public string Kind { get; set; }
        public string Tool { get; set; }
        public string Args { get; set; }
        public string Status { get; set; }
        public string Detail { get; set; }

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public bool? Cheat { get; set; }
    }
}
