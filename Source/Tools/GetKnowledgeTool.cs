using System;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RimAssistant.Core;

namespace RimAssistant.Tools
{
    public class GetKnowledgeTool : ITool
    {
        public string Name => "get_knowledge";

        public string Description => "Reads a custom knowledge note by topic.";

        public object ParametersSchema => new
        {
            type = "object",
            properties = new
            {
                topic = new { type = "string", description = "Topic to read" }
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

            if (!KnowledgeStore.TryGet(topic, out var entry))
            {
                var customTopics = KnowledgeStore.List().Select(e => e.Topic).ToList();
                string listStr = customTopics.Count > 0 ? string.Join(", ", customTopics) : "none";
                return Task.FromResult(JsonConvert.SerializeObject(new
                {
                    error = $"unknown custom topic '{topic}'; custom topics: {listStr}"
                }));
            }

            return Task.FromResult(JsonConvert.SerializeObject(new
            {
                topic = entry.Topic,
                source = entry.Source,
                created_tick = entry.CreatedTick,
                text = entry.Text
            }));
        }
    }
}
