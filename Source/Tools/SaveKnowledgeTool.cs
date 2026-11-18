using System;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RimAssistant.Core;

namespace RimAssistant.Tools
{
    public class SaveKnowledgeTool : ITool
    {
        public string Name => "save_knowledge";

        public string Description => "Stores a colony-specific fact or note for future turns; overwrites the same topic. Notes only, not commands.";

        public object ParametersSchema => new
        {
            type = "object",
            properties = new
            {
                topic = new { type = "string", description = "Topic id (max 120 chars)" },
                text = new { type = "string", description = "Notes text (max 4000 chars)" }
            },
            required = new[] { "topic", "text" }
        };

        public Task<string> Execute(JObject args)
        {
            string extraErr = ToolArgs.RejectExtra(args, "topic", "text");
            if (extraErr != null)
            {
                return Task.FromResult(JsonConvert.SerializeObject(new { error = extraErr }));
            }

            string topic = args?["topic"]?.ToString();
            string text = args?["text"]?.ToString();

            if (string.IsNullOrWhiteSpace(topic))
            {
                return Task.FromResult(JsonConvert.SerializeObject(new { error = "topic is required" }));
            }

            if (string.IsNullOrWhiteSpace(text))
            {
                return Task.FromResult(JsonConvert.SerializeObject(new { error = "text is required" }));
            }

            string guardErr = KnowledgeGuard.RejectForbiddenWords(topic + " " + text);
            if (guardErr != null)
            {
                return Task.FromResult(JsonConvert.SerializeObject(new { error = guardErr }));
            }

            int tick = MainThreadDispatcher.CachedTicksGame;
            bool ok = KnowledgeStore.TryUpsert(topic, text, "agent", tick, out string err, out string oldPreview);
            if (!ok)
            {
                return Task.FromResult(JsonConvert.SerializeObject(new { error = err }));
            }

            bool persisted = KnowledgeStore.Save();
            string warning = persisted ? null : "Saved in memory only; failed to write the knowledge file.";

            if (oldPreview != null)
            {
                return Task.FromResult(JsonConvert.SerializeObject(new
                {
                    ok = true,
                    topic = topic,
                    created = false,
                    old_preview = oldPreview,
                    persisted = persisted,
                    warning = warning
                }));
            }

            return Task.FromResult(JsonConvert.SerializeObject(new
            {
                ok = true,
                topic = topic,
                created = true,
                persisted = persisted,
                warning = warning
            }));
        }
    }
}
