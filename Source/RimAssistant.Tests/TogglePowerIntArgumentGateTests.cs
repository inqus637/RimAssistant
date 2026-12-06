using Newtonsoft.Json.Linq;
using RimAssistant.Tools;
using Xunit;

namespace RimAssistant.Tests
{
    /// <summary>
    /// Pins the last soft integer in Source/Tools: toggle_power reads building_id through
    /// ToolArgs.TryGetInt (strict JTokenType.Integer, doctrine of b9f4c58), keeps the canonical
    /// refusal text, and keeps the "building_id and on are required" guard first.
    /// bool strictness is intentionally NOT introduced here (args["on"].Value<bool>() stays).
    /// </summary>
    public class TogglePowerIntArgumentGateTests
    {
        [Fact]
        public void TogglePowerTool_ReadsBuildingIdThroughToolArgsTryGetInt()
        {
            string source = ToolPayloadConstants.ToolSource("TogglePowerTool.cs");

            Assert.Contains("ToolArgs.TryGetInt(args, \"building_id\", out int buildingId", source, System.StringComparison.Ordinal);
            Assert.DoesNotContain("int.TryParse(args[\"building_id\"]", source, System.StringComparison.Ordinal);
            Assert.Contains("error = buildingIdErr", source, System.StringComparison.Ordinal);

            // bool handling deliberately unchanged (no bool strictness introduced in this batch).
            Assert.Contains("args[\"on\"] == null || args[\"on\"].Type != JTokenType.Boolean", source, System.StringComparison.Ordinal);
            Assert.Contains("args[\"on\"].Value<bool>()", source, System.StringComparison.Ordinal);
            Assert.Contains("on must be a boolean", source, System.StringComparison.Ordinal);
        }

        [Fact]
        public void TogglePowerTool_RequiredGuard_StillPrecedesStrictIntegerRead()
        {
            string source = ToolPayloadConstants.ToolSource("TogglePowerTool.cs");

            int requiredGuard = source.IndexOf("building_id and on are required", System.StringComparison.Ordinal);
            int strictRead = source.IndexOf("ToolArgs.TryGetInt(args, \"building_id\"", System.StringComparison.Ordinal);

            Assert.True(requiredGuard >= 0, "toggle_power must keep the required-arguments guard");
            Assert.True(strictRead >= 0, "toggle_power must read building_id through ToolArgs.TryGetInt");
            Assert.True(requiredGuard < strictRead, "the required-arguments guard must stay before the strict integer read");
        }

        [Fact]
        public void ToolArgs_TryGetInt_StringOne_IsRefusedWithCanonicalText()
        {
            // Conscious consequence of the doctrine: "1" as a JSON string is no longer accepted.
            var args = JObject.Parse("{\"building_id\":\"1\",\"on\":true}");

            bool ok = ToolArgs.TryGetInt(args, "building_id", out int value, out string error);

            Assert.False(ok);
            Assert.Equal(0, value);
            Assert.Equal("building_id must be an integer", error);
        }

        [Fact]
        public void ToolArgs_TryGetInt_RealInteger_IsAccepted()
        {
            var args = JObject.Parse("{\"building_id\":1234567890,\"on\":false}");

            bool ok = ToolArgs.TryGetInt(args, "building_id", out int value, out string error);

            Assert.True(ok);
            Assert.Equal(1234567890, value);
            Assert.Null(error);
        }
    }
}
