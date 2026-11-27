using System;
using System.Collections.Generic;
using RimAssistant.Agent;
using RimAssistant.Tools;
using Xunit;

namespace RimAssistant.Tests
{
    public class AlertLabelOpsTests
    {
        [Fact]
        public void PickText_FirstNonEmpty_Wins()
        {
            Assert.Equal("first label", AlertLabelOps.PickText("first label", "second label"));
            Assert.Equal("trimmed first", AlertLabelOps.PickText("   trimmed first   ", "second"));
        }

        [Fact]
        public void PickText_WhitespaceFirst_ReturnsSecond()
        {
            Assert.Equal("second", AlertLabelOps.PickText("", "second"));
            Assert.Equal("second", AlertLabelOps.PickText("   ", "second"));
            Assert.Equal("second", AlertLabelOps.PickText(null, "second"));
            Assert.Equal("trimmed second", AlertLabelOps.PickText("   ", "   trimmed second   "));
        }

        [Fact]
        public void PickText_BothEmptyOrNull_ReturnsEmptyString()
        {
            Assert.Equal("", AlertLabelOps.PickText(null, null));
            Assert.Equal("", AlertLabelOps.PickText("", ""));
            Assert.Equal("", AlertLabelOps.PickText("   ", "   \t\n"));
            Assert.Equal("", AlertLabelOps.PickText(null, "   "));
            Assert.Equal("", AlertLabelOps.PickText("   ", null));
        }

        [Fact]
        public void BaseKey_StripsNumericSuffix()
        {
            Assert.Equal("Alert_MinorBreakRisk", AlertLabelOps.BaseKey("Alert_MinorBreakRisk:141"));
            Assert.Equal("Alert_NeedWarmClothes", AlertLabelOps.BaseKey("Alert_NeedWarmClothes:0"));
            Assert.Equal("Alert_Complex", AlertLabelOps.BaseKey("Alert_Complex:99999"));
        }

        [Fact]
        public void BaseKey_NoSuffix_ReturnsOriginal()
        {
            Assert.Equal("Alert_NeedColonistBeds", AlertLabelOps.BaseKey("Alert_NeedColonistBeds"));
            Assert.Equal("SimpleAlert", AlertLabelOps.BaseKey("SimpleAlert"));
        }

        [Theory]
        [InlineData("Alert_X:12a", "Alert_X:12a")]
        [InlineData("Alert_X:", "Alert_X:")]
        [InlineData("Alert_X:1:2", "Alert_X:1:2")]
        [InlineData("Alert_X:a12", "Alert_X:a12")]
        [InlineData("Alert_X:12:34", "Alert_X:12:34")]
        public void BaseKey_InvalidOrMultipleColons_ReturnsOriginal(string input, string expected)
        {
            Assert.Equal(expected, AlertLabelOps.BaseKey(input));
        }

        [Fact]
        public void BaseKey_NullOrEmpty_ReturnsEmptyString()
        {
            Assert.Equal("", AlertLabelOps.BaseKey(null));
            Assert.Equal("", AlertLabelOps.BaseKey(""));
        }

        [Fact]
        public void CompareAlertKeys_GroupsSameBaseKeyTogether()
        {
            var keys = new List<string>
            {
                "Alert_NeedColonistBeds",
                "Alert_MinorBreakRisk:141",
                "Alert_AnimalPenNeeded",
                "Alert_MinorBreakRisk:5"
            };

            keys.Sort(AlertLabelOps.CompareAlertKeys);

            // "Alert_AnimalPenNeeded" < "Alert_MinorBreakRisk" < "Alert_NeedColonistBeds"
            // Both "Alert_MinorBreakRisk:141" and "Alert_MinorBreakRisk:5" share the same BaseKey
            // and must be adjacent to each other.
            Assert.Equal("Alert_AnimalPenNeeded", keys[0]);
            Assert.Equal("Alert_MinorBreakRisk:141", keys[1]);
            Assert.Equal("Alert_MinorBreakRisk:5", keys[2]);
            Assert.Equal("Alert_NeedColonistBeds", keys[3]);
        }

        [Fact]
        public void CompareAlertKeys_IsDeterministicAndReflexive()
        {
            Assert.Equal(0, AlertLabelOps.CompareAlertKeys("Alert_X:1", "Alert_X:1"));
            Assert.Equal(0, AlertLabelOps.CompareAlertKeys(null, null));
            Assert.True(AlertLabelOps.CompareAlertKeys("Alert_A", "Alert_B") < 0);
            Assert.True(AlertLabelOps.CompareAlertKeys("Alert_B", "Alert_A") > 0);
        }

        [Fact]
        public void CompareAlertKeys_PrioritizesBaseKeyOverFullStringOrdinal()
        {
            // Full string ordinal order: "Alert_A2:1" < "Alert_A:9" because '2' (50) < ':' (58).
            // BaseKey order: "Alert_A" < "Alert_A2".
            // CompareAlertKeys must prioritize BaseKey, so "Alert_A:9" < "Alert_A2:1".
            Assert.True(AlertLabelOps.CompareAlertKeys("Alert_A:9", "Alert_A2:1") < 0);
            Assert.True(AlertLabelOps.CompareAlertKeys("Alert_A2:1", "Alert_A:9") > 0);

            var keys = new List<string> { "Alert_A2:1", "Alert_A:9" };
            keys.Sort(AlertLabelOps.CompareAlertKeys);
            Assert.Equal("Alert_A:9", keys[0]);
            Assert.Equal("Alert_A2:1", keys[1]);
        }

        [Fact]
        public void Clip_ShortString_Unchanged()
        {
            string text = "Short label";
            Assert.Equal(text, AlertLabelOps.Clip(text, 50));
        }

        [Fact]
        public void Clip_LongString_TruncatedWithMarker()
        {
            string longText = "This is a very long alert description that exceeds maximum characters allowed";
            int maxChars = 30;
            string clipped = AlertLabelOps.Clip(longText, maxChars);

            Assert.True(clipped.Length <= maxChars);
            Assert.EndsWith(AlertLabelOps.TruncationMarker, clipped);
        }

        [Fact]
        public void Clip_NullOrEmptyOrZeroMax_ReturnsEmptyString()
        {
            Assert.Equal("", AlertLabelOps.Clip(null, 50));
            Assert.Equal("", AlertLabelOps.Clip("", 50));
            Assert.Equal("", AlertLabelOps.Clip("hello", 0));
            Assert.Equal("", AlertLabelOps.Clip("hello", -5));
        }

        [Fact]
        public void Clip_PreservesSurrogatePairs()
        {
            // Emoji 🐱 is "\uD83D\uDC31" (2 UTF-16 code units)
            string textWithEmoji = "cat:\uD83D\uDC31tail";
            // Truncation with marker "..."
            string clipped = AlertLabelOps.Clip(textWithEmoji, 7);
            Assert.True(clipped.Length <= 7);
            Assert.EndsWith(AlertLabelOps.TruncationMarker, clipped);
            // Verify no dangling surrogate in the body
            string body = clipped.Substring(0, clipped.Length - AlertLabelOps.TruncationMarker.Length);
            foreach (char c in body)
            {
                Assert.False(char.IsSurrogate(c));
            }
        }

        [Fact]
        public void DedupDescription_FirstReturnsText_SecondReturnsDuplicateNote()
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            string desc = "Colonists lack warm clothing for approaching cold.";

            string first = AlertLabelOps.DedupDescription(set, desc);
            string second = AlertLabelOps.DedupDescription(set, desc);
            string trimmedSame = AlertLabelOps.DedupDescription(set, "   " + desc + "   ");

            Assert.Equal(desc, first);
            Assert.Equal(AlertLabelOps.DuplicateDescriptionNote, second);
            Assert.Equal(AlertLabelOps.DuplicateDescriptionNote, trimmedSame);
        }

        [Fact]
        public void DedupDescription_EmptyOrNull_ReturnsEmptyString()
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            Assert.Equal("", AlertLabelOps.DedupDescription(set, null));
            Assert.Equal("", AlertLabelOps.DedupDescription(set, ""));
            Assert.Equal("", AlertLabelOps.DedupDescription(set, "   \t  "));
        }

        [Fact]
        public void DedupDescription_NullSet_DoesNotThrow()
        {
            string desc = "Valid description";
            string result = AlertLabelOps.DedupDescription(null, desc);
            Assert.Equal(desc, result);
        }

        [Fact]
        public void Constants_PayloadBudgetIdentitiesAndBounds()
        {
            Assert.Equal(5200, AlertLabelOps.MaxAlertsPayloadChars + AlertLabelOps.EnvelopeReserveChars);
            Assert.InRange(AlertLabelOps.MaxAlertsPayloadChars, 201, 5200);
            Assert.InRange(AlertLabelOps.EnvelopeReserveChars, 201, 5200);
            Assert.True(AlertLabelOps.MaxAlertDescriptionChars >= 240);
            Assert.True(AlertLabelOps.MaxAlertLabelChars >= 40);
            Assert.False(string.IsNullOrWhiteSpace(AlertLabelOps.TruncationMarker));
            Assert.False(string.IsNullOrWhiteSpace(AlertLabelOps.DuplicateDescriptionNote));
        }

        [Fact]
        public void Constants_ToolResultBudgetRemains6000()
        {
            Assert.Equal(6000, ToolResultBudget.MaxToolResultChars);
        }
    }
}
