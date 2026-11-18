using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RimAssistant.Agent;
using RimAssistant.Core;

namespace RimAssistant.Tools
{
    /// <summary>
    /// Saves, appends, or clears bounded per-conversation working notes that persist across
    /// save/load, context compaction, and infinite autonomous monitoring cycles.
    /// </summary>
    public class ManageNotesTool : ITool
    {
        public string Name => "manage_notes";

        public string Description => "Saves, appends, or clears persistent conversation working notes (max 1200 chars).";

        public object ParametersSchema => new
        {
            type = "object",
            properties = new
            {
                action = new
                {
                    type = "string",
                    @enum = new[] { "set", "append", "clear" },
                    description = "Note update mode: set, append, or clear"
                },
                text = new
                {
                    type = "string",
                    description = "Concise note body for set or append"
                }
            },
            required = new[] { "action" }
        };

        public Task<string> Execute(JObject args)
        {
            string extraErr = ToolArgs.RejectExtra(args, "action", "text");
            if (extraErr != null)
            {
                return Task.FromResult(JsonConvert.SerializeObject(new { ok = false, error = extraErr }));
            }

            string action = args?["action"]?.ToString();
            string text = args?["text"]?.ToString();
            string convId = AgentLoop.CurrentRunConversationId ?? ConversationStore.ActiveId;

            string current = ConversationStore.GetWorkingNotes(convId);
            if (!WorkingNotesOps.TryApply(current, action, text, out string updated, out string error))
            {
                return Task.FromResult(JsonConvert.SerializeObject(new { ok = false, error = error }));
            }

            if (!ConversationStore.SetWorkingNotes(convId, updated))
            {
                return Task.FromResult(JsonConvert.SerializeObject(new
                {
                    ok = false,
                    error = "active conversation not found"
                }));
            }

            return Task.FromResult(JsonConvert.SerializeObject(new
            {
                ok = true,
                action = action.Trim().ToLowerInvariant(),
                notes_chars = updated.Length,
                max_chars = WorkingNotesOps.MaxNotesChars,
                notes = updated
            }));
        }
    }
}
