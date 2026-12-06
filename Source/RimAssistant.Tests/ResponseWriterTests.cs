using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RimAssistant.Core;
using Xunit;

namespace RimAssistant.Tests
{
    public class ResponseWriterTests
    {
        [Fact]
        public void ResponseWriter_JsonSettings_ExposedAndReadOnly()
        {
            Assert.NotNull(ResponseWriter.JsonSettings);
            Assert.NotNull(ResponseWriter.JsonSettings.ContractResolver);
            Assert.Equal(NullValueHandling.Ignore, ResponseWriter.JsonSettings.NullValueHandling);
        }

        [Fact]
        public void ApiResult_OkNull_SerializesWithDataNull_AndPreservesEnvelopeKeysInSnakeCase()
        {
            var result = ApiResult<object>.Ok(null);

            string json = JsonConvert.SerializeObject(result, ResponseWriter.JsonSettings);
            var obj = JObject.Parse(json);

            // "data" MUST be present and have null value
            Assert.True(obj.ContainsKey("data"), "JSON must contain 'data' key even when payload is null");
            Assert.Equal(JTokenType.Null, obj["data"].Type);

            // Standard envelope fields present in snake_case
            Assert.True(obj.ContainsKey("success"), "JSON must contain 'success' key");
            Assert.True((bool)obj["success"]);

            Assert.True(obj.ContainsKey("errors"), "JSON must contain 'errors' key");
            Assert.Equal(JTokenType.Array, obj["errors"].Type);
            Assert.Empty((JArray)obj["errors"]);

            Assert.True(obj.ContainsKey("timestamp"), "JSON must contain 'timestamp' key");
            Assert.Equal(JTokenType.Date, obj["timestamp"].Type);

            // [JsonIgnore] StatusCode must NOT be serialized
            Assert.False(obj.ContainsKey("status_code"), "JSON must not contain 'status_code'");
            Assert.False(obj.ContainsKey("StatusCode"), "JSON must not contain 'StatusCode'");
        }

        [Fact]
        public void ChatEntry_WithNullToolCallsAndCheat_OmitsThoseKeys()
        {
            var entry = new ChatEntry
            {
                Role = "assistant",
                Content = "Hello colony!",
                ToolCalls = null,
                Cheat = null,
                Tick = 1234
            };

            string json = JsonConvert.SerializeObject(entry, ResponseWriter.JsonSettings);
            var obj = JObject.Parse(json);

            Assert.False(obj.ContainsKey("tool_calls"), "tool_calls must be omitted when null");
            Assert.False(obj.ContainsKey("cheat"), "cheat must be omitted when null");

            Assert.True(obj.ContainsKey("role"));
            Assert.Equal("assistant", (string)obj["role"]);
            Assert.True(obj.ContainsKey("content"));
            Assert.Equal("Hello colony!", (string)obj["content"]);
            Assert.True(obj.ContainsKey("tick"));
            Assert.Equal(1234, (int)obj["tick"]);
        }

        [Fact]
        public void ChatEntry_WithNonNullToolCallsAndCheat_IncludesThoseKeys()
        {
            var entry = new ChatEntry
            {
                Role = "assistant",
                Content = "Executing action",
                ToolCalls = new List<string> { "chop_wood(center=100,100)" },
                Cheat = true,
                Tick = 5000
            };

            string json = JsonConvert.SerializeObject(entry, ResponseWriter.JsonSettings);
            var obj = JObject.Parse(json);

            Assert.True(obj.ContainsKey("tool_calls"), "tool_calls must be present when not null");
            Assert.Single((JArray)obj["tool_calls"]);
            Assert.True(obj.ContainsKey("cheat"), "cheat must be present when true");
            Assert.True((bool)obj["cheat"]);
        }
    }
}
