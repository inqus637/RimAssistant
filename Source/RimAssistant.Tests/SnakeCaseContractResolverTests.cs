using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RimAssistant.Core;
using Xunit;

namespace RimAssistant.Tests
{
    public class SnakeCaseContractResolverTests
    {
        private class SamplePoco
        {
            public int HttpPort { get; set; }
            public int MaxIterations { get; set; }
            public string Name { get; set; }
            public string already_snake { get; set; }
            public string APIKey { get; set; }
        }

        [Fact]
        public void SerializeObject_FormatsPropertyNamesAsSnakeCase()
        {
            var poco = new SamplePoco
            {
                HttpPort = 8766,
                MaxIterations = 8,
                Name = "ColonyAssistant",
                already_snake = "preserved_value",
                APIKey = "secret-token"
            };

            var settings = new JsonSerializerSettings
            {
                ContractResolver = new SnakeCaseContractResolver(),
                Formatting = Formatting.None
            };

            string json = JsonConvert.SerializeObject(poco, settings);
            var parsed = JObject.Parse(json);

            // Standard PascalCase -> snake_case
            Assert.True(parsed.ContainsKey("http_port"), "Expected 'http_port'");
            Assert.Equal(8766, (int)parsed["http_port"]);

            Assert.True(parsed.ContainsKey("max_iterations"), "Expected 'max_iterations'");
            Assert.Equal(8, (int)parsed["max_iterations"]);

            // Single word PascalCase
            Assert.True(parsed.ContainsKey("name"), "Expected 'name'");
            Assert.Equal("ColonyAssistant", (string)parsed["name"]);

            // Already snake_case remains intact
            Assert.True(parsed.ContainsKey("already_snake"), "Expected 'already_snake'");
            Assert.Equal("preserved_value", (string)parsed["already_snake"]);

            // Acronym edge case: character-by-character uppercase detection yields "a_p_i_key"
            Assert.True(parsed.ContainsKey("a_p_i_key"), "Expected 'a_p_i_key'");
            Assert.Equal("secret-token", (string)parsed["a_p_i_key"]);
        }
    }
}
