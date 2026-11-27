using System;
using RimAssistant.Core;
using Xunit;

namespace RimAssistant.Tests
{
    public class ToolLineFormatterTests
    {
        [Fact]
        public void FormatArgs_ConvertsJsonObjectToCompactSpaceSeparatedKeyValuePairs()
        {
            string json = "{\"center\": \"125,125\", \"r\": 10, \"dry_run\": false}";
            string formatted = ToolLineFormatter.FormatArgs(json);

            Assert.Equal("center=125,125 r=10 dry_run=false", formatted);
        }

        [Fact]
        public void FormatArgs_FormatsCoordinatesObjectCompactly()
        {
            string json = "{\"target\": {\"x\": 100, \"z\": 200}}";
            string formatted = ToolLineFormatter.FormatArgs(json);

            Assert.Equal("target=100,200", formatted);
        }

        [Fact]
        public void FormatArgs_EmptyOrWhitespaceOrNull_ReturnsEmpty()
        {
            Assert.Equal(string.Empty, ToolLineFormatter.FormatArgs(null));
            Assert.Equal(string.Empty, ToolLineFormatter.FormatArgs(string.Empty));
            Assert.Equal(string.Empty, ToolLineFormatter.FormatArgs("   "));
        }

        [Fact]
        public void FormatArgs_MalformedJson_ReturnsTrimmedFallbackWithoutException()
        {
            string broken = "{not a valid json: 123";
            string formatted = ToolLineFormatter.FormatArgs(broken);

            Assert.Equal(broken, formatted);
        }

        [Fact]
        public void FormatResult_ExtractsDataFieldsWithPreservedIdsAndCoordinates()
        {
            string json = "{\"ok\": true, \"data\": {\"zone_id\": 42, \"pawn_id\": 101, \"pos\": {\"x\": 50, \"z\": 60}}}";
            string formatted = ToolLineFormatter.FormatResult(json);

            Assert.Equal("zone_id=42, pawn_id=101, pos=50,60", formatted);
        }

        [Fact]
        public void FormatResult_StandardOkDataDesignated()
        {
            string json = "{\"ok\": true, \"data\": {\"designated\": 77}}";
            string formatted = ToolLineFormatter.FormatResult(json);

            Assert.Equal("designated=77", formatted);
        }

        [Fact]
        public void FormatResult_ErrorPropertyInRoot_FormatsError()
        {
            string json = "{\"error\": \"unknown defName: Steel\"}";
            string formatted = ToolLineFormatter.FormatResult(json);

            Assert.Equal("error=unknown defName: Steel", formatted);
        }

        [Fact]
        public void FormatResult_EnvelopeOkFalse_ExtractsError()
        {
            string json = "{\"ok\": false, \"error\": \"build site blocked\"}";
            string formatted = ToolLineFormatter.FormatResult(json);

            Assert.Equal("error=build site blocked", formatted);
        }

        [Fact]
        public void FormatResult_EmptyOrOkWithoutData_ReturnsOk()
        {
            string json = "{\"ok\": true}";
            string formatted = ToolLineFormatter.FormatResult(json);

            Assert.Equal("ok", formatted);
        }

        [Fact]
        public void FormatResult_ArrayResult_FormatsCount()
        {
            string json = "[{\"id\": 1}, {\"id\": 2}, {\"id\": 3}]";
            string formatted = ToolLineFormatter.FormatResult(json);

            Assert.Equal("count=3", formatted);
        }

        [Fact]
        public void FormatResult_MalformedJson_ReturnsTrimmedFallbackWithoutException()
        {
            string broken = "raw non-json text";
            string formatted = ToolLineFormatter.FormatResult(broken);

            Assert.Equal(broken, formatted);
        }

        [Fact]
        public void FormatToolLine_CombinesToolNameArgsAndResult()
        {
            string name = "chop_wood";
            string args = "{\"center\": \"125,125\", \"r\": 10}";
            string result = "{\"ok\": true, \"data\": {\"designated\": 77}}";

            string line = ToolLineFormatter.FormatToolLine(name, args, result);

            Assert.Equal("chop_wood(center=125,125 r=10) -> designated=77", line);
        }

        [Fact]
        public void FormatToolLine_ExceedingMaxLineLength_TruncatedToMax160WithEllipsis()
        {
            string name = "place_blueprint";
            string veryLongArgs = "{\"def\": \"" + new string('a', 120) + "\", \"x\": 10, \"z\": 20}";
            string veryLongResult = "{\"ok\": true, \"data\": {\"detail\": \"" + new string('b', 120) + "\"}}";

            string line = ToolLineFormatter.FormatToolLine(name, veryLongArgs, veryLongResult);

            Assert.True(line.Length <= ToolLineFormatter.MaxLineLength);
            Assert.Equal(ToolLineFormatter.MaxLineLength, line.Length);
            Assert.EndsWith("...", line);
        }

        [Fact]
        public void FormatToolLine_NullOrEmptyInputs_HandledSafely()
        {
            string line = ToolLineFormatter.FormatToolLine(null, null, null);
            Assert.Equal("() -> ", line);
        }

        [Fact]
        public void FormatToolLine_MalformedJson_DoesNotCrash()
        {
            string line = ToolLineFormatter.FormatToolLine("bad_tool", "{broken", "not json");
            Assert.Equal("bad_tool({broken) -> not json", line);
        }
    }
}
