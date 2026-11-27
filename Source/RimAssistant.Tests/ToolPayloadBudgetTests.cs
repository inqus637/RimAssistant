using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using RimAssistant.Agent;
using Xunit;

namespace RimAssistant.Tests
{
    /// <summary>
    /// Behavior tests for ToolPayloadBudget: the tool-side array budget.
    /// Pins: budget is respected, counters (accepted/total/dropped/chars) are exact,
    /// empty input is a valid result, the accepted set is always a prefix in input order,
    /// repeated runs are stable, and measurement uses the final JSON representation.
    /// </summary>
    public class ToolPayloadBudgetTests
    {
        private static string Element(int length)
        {
            // {"p":"ppp..."} with exact total length
            Assert.True(length >= 8, "synthetic element must fit the frame");
            int pad = length - 8;
            return "{\"p\":\"" + new string('p', pad) + "\"}";
        }

        private static string ArrayText(IEnumerable<string> jsonElements)
        {
            return "[" + string.Join(",", jsonElements) + "]";
        }

        [Fact]
        public void Budget_Respected_CountersAndChars_AreExact()
        {
            var elements = Enumerable.Range(0, 6).Select(_ => Element(10)).ToList();

            // 2 brackets + 10 + (1 separator + 10) * 2 = 34 fits into 44; a 4th element would be 45.
            var slice = ToolPayloadBudget.SelectSerializedPrefix(elements, 44);

            Assert.Equal(6, slice.TotalCount);
            Assert.Equal(3, slice.AcceptedCount);
            Assert.Equal(3, slice.Dropped);
            Assert.Equal(34, slice.Chars);
            Assert.Equal(34, ArrayText(slice.Json).Length);
            Assert.True(slice.Truncated);
            Assert.True(slice.FitsBudget);
            Assert.False(slice.AcceptedOversizedElement);
        }

        [Fact]
        public void Budget_SingleElementLargerThanBudget_AcceptsExactlyOneAndFlagsOversized()
        {
            var elements = new List<string> { Element(100), Element(10), Element(10) };

            var slice = ToolPayloadBudget.SelectSerializedPrefix(elements, 40);

            Assert.Equal(3, slice.TotalCount);
            Assert.Equal(1, slice.AcceptedCount);
            Assert.Equal(2, slice.Dropped);
            Assert.Equal(102, slice.Chars);
            Assert.Equal(102, ArrayText(slice.Json).Length);
            Assert.True(slice.Truncated);
            Assert.False(slice.FitsBudget);
            Assert.True(slice.AcceptedOversizedElement);
        }

        [Fact]
        public void EmptyInput_ReturnsZeroElementsWithoutThrowing()
        {
            var slice = ToolPayloadBudget.SelectSerializedPrefix(new List<string>(), 600);

            Assert.Empty(slice.Items);
            Assert.Empty(slice.Json);
            Assert.Equal(0, slice.AcceptedCount);
            Assert.Equal(0, slice.TotalCount);
            Assert.Equal(0, slice.Dropped);
            Assert.Equal(2, slice.Chars);
            Assert.Equal("[]", ArrayText(slice.Json));
            Assert.False(slice.Truncated);
            Assert.True(slice.FitsBudget);
            Assert.False(slice.AcceptedOversizedElement);
        }

        [Fact]
        public void NullSequence_ReturnsEmptySliceWithoutThrowing()
        {
            var slice = ToolPayloadBudget.SelectSerializedPrefix(null, 600);

            Assert.Equal(0, slice.AcceptedCount);
            Assert.Equal(0, slice.TotalCount);
            Assert.Equal(2, slice.Chars);
            Assert.False(slice.Truncated);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(-5)]
        public void NoRoomForBrackets_AcceptsNothingAndReportsTruncation(int budget)
        {
            var elements = Enumerable.Range(0, 4).Select(_ => Element(10)).ToList();

            var slice = ToolPayloadBudget.SelectSerializedPrefix(elements, budget);

            Assert.Equal(4, slice.TotalCount);
            Assert.Equal(0, slice.AcceptedCount);
            Assert.Equal(4, slice.Dropped);
            Assert.Equal(2, slice.Chars);
            Assert.True(slice.Truncated);
            Assert.False(slice.FitsBudget);
            Assert.False(slice.AcceptedOversizedElement);
        }

        [Fact]
        public void ReserveChars_CarvesMarginOutOfBudget_BeforeFilling()
        {
            var elements = Enumerable.Range(0, 8).Select(_ => Element(10)).ToList();

            var plain = ToolPayloadBudget.SelectSerializedPrefix(elements, 44);
            var withReserve = ToolPayloadBudget.SelectSerializedPrefix(elements, 44, 22);

            Assert.Equal(22, withReserve.EffectiveBudgetChars);
            Assert.Equal(3, plain.AcceptedCount);
            Assert.Equal(1, withReserve.AcceptedCount);
            Assert.Equal(12, withReserve.Chars);
            Assert.Equal(7, withReserve.Dropped);
        }

        [Fact]
        public void AcceptedSet_IsAlwaysAPrefix_InInputOrder()
        {
            var elements = new List<string>
            {
                Element(30), Element(30), Element(30), Element(30), Element(30)
            };

            var slice = ToolPayloadBudget.SelectSerializedPrefix(elements, 70);

            Assert.Equal(2, slice.AcceptedCount);
            Assert.Equal(elements[0], slice.Items[0]);
            Assert.Equal(elements[1], slice.Items[1]);
            Assert.Equal(new[] { elements[0], elements[1] }, slice.Json);
            Assert.Equal(2 + 30 + 1 + 30, slice.Chars);
        }

        [Fact]
        public void ThreeRepeats_AreIdentical()
        {
            var elements = new List<string>
            {
                Element(590), Element(590), Element(590), Element(590),
                Element(590), Element(590), Element(590), Element(590),
                Element(590), Element(590)
            };

            string firstJson = null;
            int firstCount = 0;
            int firstChars = 0;

            for (int run = 0; run < 3; run++)
            {
                var slice = ToolPayloadBudget.SelectSerializedPrefix(elements, 4800);
                string joined = string.Join("|", slice.Json);

                if (firstJson == null)
                {
                    firstJson = joined;
                    firstCount = slice.AcceptedCount;
                    firstChars = slice.Chars;
                }
                else
                {
                    Assert.Equal(firstJson, joined);
                    Assert.Equal(firstCount, slice.AcceptedCount);
                    Assert.Equal(firstChars, slice.Chars);
                }
            }
        }

        [Fact]
        public void Projector_MeasuresFinalJsonRepresentation_NotDotNetToString()
        {
            var records = Enumerable.Range(0, 10).Select(i => new
            {
                thing_id = 1000 + i,
                def_name = "MealSurvivalPack",
                count = 12,
                stack_size = 75,
                forbidden = false,
                x = 101 + i,
                z = 98
            }).ToList();

            var slice = ToolPayloadBudget.SelectPrefix<object>(
                records,
                record => JsonConvert.SerializeObject(record),
                400);

            string expectedArray = "[" + string.Join(",", slice.Json) + "]";
            Assert.Equal(expectedArray.Length, slice.Chars);
            Assert.Equal(JsonConvert.SerializeObject(slice.Items), expectedArray);

            // The projector sees real JSON: quotes, key names and numbers are all counted.
            Assert.Equal(JsonConvert.SerializeObject(records[0]), slice.Json[0]);
            int jsonLength = JsonConvert.SerializeObject(records[0]).Length;
            Assert.Equal(jsonLength, slice.Json[0].Length);

            Assert.InRange(slice.AcceptedCount, 1, 10);
            Assert.True(slice.Chars <= 400);
        }

        [Fact]
        public void NullElement_ProjectsAsJsonNull()
        {
            // Elements are already-serialized JSON: "abc", a missing value, "de".
            var elements = new List<string> { "\"abc\"", null, "\"de\"" };

            var slice = ToolPayloadBudget.SelectSerializedPrefix(elements, 100);

            Assert.Equal(3, slice.AcceptedCount);
            Assert.Equal("null", slice.Json[1]);
            Assert.Equal("[\"abc\",null,\"de\"]", ArrayText(slice.Json));
            Assert.Equal(17, slice.Chars);
        }

        [Fact]
        public void NullProjector_DoesNotThrow_AndStillMeasuresText()
        {
            var records = new List<object> { 1, 22, 333 };

            var slice = ToolPayloadBudget.SelectPrefix<object>(records, null, 100);

            Assert.Equal(3, slice.AcceptedCount);
            Assert.Equal(new[] { "1", "22", "333" }, slice.Json);
            Assert.Equal(2 + 1 + 1 + 2 + 1 + 3, slice.Chars);
        }

        [Fact]
        public void BudgetBoundary_ExactlyFits_IsAccepted()
        {
            var elements = Enumerable.Range(0, 3).Select(_ => Element(10)).ToList();

            // 2 + 10 + 11 + 11 = 34
            var exact = ToolPayloadBudget.SelectSerializedPrefix(elements, 34);
            Assert.Equal(3, exact.AcceptedCount);
            Assert.Equal(34, exact.Chars);
            Assert.True(exact.FitsBudget);
            Assert.False(exact.Truncated);

            var oneLess = ToolPayloadBudget.SelectSerializedPrefix(elements, 33);
            Assert.Equal(2, oneLess.AcceptedCount);
            Assert.Equal(23, oneLess.Chars);
            Assert.True(oneLess.Truncated);
        }
    }
}
