using System;
using Newtonsoft.Json.Linq;
using RimAssistant.Tools;
using Xunit;

namespace RimAssistant.Tests
{
    /// <summary>
    /// Pure unit tests for <see cref="ToolOutcome"/>.
    /// Verifies extraction of tool execution outcome and status from JSON tokens and raw strings.
    /// </summary>
    public class ToolOutcomeTests
    {
        [Fact]
        public void IsOk_ExplicitFalseInObject_ReturnsFalse()
        {
            var token = JObject.Parse("{\"ok\":false,\"error\":\"x\"}");
            Assert.False(ToolOutcome.IsOk(token));
            Assert.False(ToolOutcome.IsOk("{\"ok\":false,\"error\":\"x\"}"));
        }

        [Fact]
        public void IsOk_ExplicitTrueInObject_ReturnsTrue()
        {
            var token = JObject.Parse("{\"ok\":true,\"data\":{}}");
            Assert.True(ToolOutcome.IsOk(token));
            Assert.True(ToolOutcome.IsOk("{\"ok\":true,\"data\":{}}"));
        }

        [Fact]
        public void IsOk_OkFieldAbsent_ReturnsTrue()
        {
            var token = JObject.Parse("{\"data\":{\"value\":42}}");
            Assert.True(ToolOutcome.IsOk(token));
            Assert.True(ToolOutcome.IsOk("{\"data\":{\"value\":42}}"));

            var emptyObj = new JObject();
            Assert.True(ToolOutcome.IsOk(emptyObj));
        }

        [Fact]
        public void IsOk_NonJsonObjectToken_ReturnsTrue()
        {
            Assert.True(ToolOutcome.IsOk((JToken)null));
            Assert.True(ToolOutcome.IsOk(new JValue("plain string")));
            Assert.True(ToolOutcome.IsOk(new JValue(12345)));
            Assert.True(ToolOutcome.IsOk(new JArray("item1", "item2")));
        }

        [Fact]
        public void IsOk_NonJsonOrMalformedString_ReturnsTrue()
        {
            Assert.True(ToolOutcome.IsOk((string)null));
            Assert.True(ToolOutcome.IsOk(""));
            Assert.True(ToolOutcome.IsOk("   "));
            Assert.True(ToolOutcome.IsOk("not a json string at all"));
            Assert.True(ToolOutcome.IsOk("{invalid-json:"));
        }

        [Fact]
        public void IsOk_OkFieldNull_ReturnsTrue()
        {
            var token = JObject.Parse("{\"ok\":null,\"data\":123}");
            Assert.True(ToolOutcome.IsOk(token));
        }

        [Theory]
        [InlineData(true, "ok")]
        [InlineData(false, "error")]
        public void StatusOf_ReturnsExpectedString(bool ok, string expectedStatus)
        {
            Assert.Equal(expectedStatus, ToolOutcome.StatusOf(ok));
        }
    }
}
