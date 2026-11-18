using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RimAssistant.Core;

namespace RimAssistant.Tools
{
    public class ListKnowledgeTool : ITool
    {
        public string Name => "list_knowledge";

        public string Description => "Lists knowledge topics with source (built-in guide or custom note) and size.";

        public object ParametersSchema => new
        {
            type = "object",
            properties = new { }
        };

        public Task<string> Execute(JObject args)
        {
            string extraErr = ToolArgs.RejectExtra(args);
            if (extraErr != null)
            {
                return Task.FromResult(JsonConvert.SerializeObject(new { error = extraErr }));
            }

            var list = KnowledgeStore.List();
            var resultEntries = new List<object>();

            foreach (var e in list)
            {
                resultEntries.Add(new
                {
                    topic = e.Topic,
                    source = string.Equals(e.Source, "seed", StringComparison.OrdinalIgnoreCase) ? "built-in" : "custom",
                    chars = e.Text?.Length ?? 0
                });
            }

            return Task.FromResult(JsonConvert.SerializeObject(new
            {
                entries = resultEntries
            }));
        }
    }
}
