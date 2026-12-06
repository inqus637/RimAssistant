using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace RimAssistant.Tools
{
    /// <summary>
    /// Helper to read embedded markdown resources from the mod assembly.
    /// </summary>
    public static class EmbeddedKnowledge
    {
        public static string Read(string topic)
        {
            if (string.IsNullOrWhiteSpace(topic))
            {
                return string.Empty;
            }

            try
            {
                var assembly = Assembly.GetExecutingAssembly();
                string resourceName = $"RimAssistant.Knowledge.{topic.Trim()}.md";
                using (var stream = assembly.GetManifestResourceStream(resourceName))
                {
                    if (stream == null)
                    {
                        return string.Empty;
                    }
                    using (var reader = new StreamReader(stream, Encoding.UTF8))
                    {
                        return reader.ReadToEnd();
                    }
                }
            }
            catch
            {
                return string.Empty;
            }
        }
    }

    /// <summary>
    /// Tool to fetch standard operating procedure playbooks.
    /// </summary>
    public class GetPlaybookTool : ITool
    {
        public string Name => "get_playbook";

        public string Description => "Returns a step-by-step guide for a topic; without topic returns the list of topics.";

        public object ParametersSchema => new
        {
            type = "object",
            properties = new
            {
                topic = new
                {
                    type = "string",
                    description = "Topic; omit lists all",
                    @enum = KnowledgeCatalog.Topics.Select(t => t.Name).ToArray()
                }
            }
        };

        public Task<string> Execute(JObject args)
        {
            string extraErr = ToolArgs.RejectExtra(args, "topic");
            if (extraErr != null)
            {
                return Task.FromResult(JsonConvert.SerializeObject(new { error = extraErr }));
            }

            string rawTopic = args?["topic"]?.ToString();
            if (string.IsNullOrWhiteSpace(rawTopic))
            {
                var list = KnowledgeCatalog.Topics.Select(t => new
                {
                    name = t.Name,
                    description = t.OneLine
                }).ToList();
                return Task.FromResult(JsonConvert.SerializeObject(new { topics = list }));
            }

            string trimmedTopic = rawTopic.Trim();
            if (RimAssistant.Core.KnowledgeStore.TryGet(trimmedTopic, out var entry))
            {
                string source = string.Equals(entry.Source, "seed", StringComparison.OrdinalIgnoreCase) ? "built-in" : "custom";
                return Task.FromResult(JsonConvert.SerializeObject(new
                {
                    topic = entry.Topic,
                    source = source,
                    text = entry.Text
                }));
            }

            var availableTopics = RimAssistant.Core.KnowledgeStore.List().Select(e => e.Topic).ToList();
            string available = availableTopics.Count > 0 ? string.Join(", ", availableTopics) : "none";
            return Task.FromResult(JsonConvert.SerializeObject(new
            {
                error = $"unknown topic '{rawTopic}'; available: {available}"
            }));
        }
    }
}
