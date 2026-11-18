using System;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RimAssistant.Core;

namespace RimAssistant.Tools
{
    public class DeleteKnowledgeTool : ITool
    {
        public string Name => "delete_knowledge";

        public string Description => "Deletes a knowledge note by topic, including built-in guides.";

        public object ParametersSchema => new
        {
            type = "object",
            properties = new
            {
                topic = new { type = "string", description = "Topic to remove" }
            },
            required = new[] { "topic" }
        };

        public Task<string> Execute(JObject args)
        {
            string extraErr = ToolArgs.RejectExtra(args, "topic");
            if (extraErr != null)
            {
                return Task.FromResult(JsonConvert.SerializeObject(new { error = extraErr }));
            }

            string topic = args?["topic"]?.ToString();
            if (string.IsNullOrWhiteSpace(topic))
            {
                return Task.FromResult(JsonConvert.SerializeObject(new { error = "topic is required" }));
            }

            if (!KnowledgeStore.TryGet(topic, out _))
            {
                var storedTopics = KnowledgeStore.List().Select(e => e.Topic).ToList();
                string listStr = storedTopics.Count > 0 ? string.Join(", ", storedTopics) : "none";
                return Task.FromResult(JsonConvert.SerializeObject(new
                {
                    error = $"unknown topic '{topic}'; topics: {listStr}"
                }));
            }

            KnowledgeStore.Delete(topic);
            bool persisted = KnowledgeStore.Save();

            return Task.FromResult(JsonConvert.SerializeObject(new
            {
                deleted = true,
                topic = topic,
                persisted = persisted,
                warning = persisted ? null : "Deleted in memory only; failed to write the knowledge file."
            }));
        }
    }
}
