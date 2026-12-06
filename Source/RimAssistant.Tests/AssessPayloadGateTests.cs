using System;
using System.Collections.Generic;
using System.Linq;
using RimAssistant.Agent;
using RimAssistant.Construction;
using Xunit;

namespace RimAssistant.Tests
{
    /// <summary>
    /// Pure BCL tests for AssessPayloadGate ceiling enforcement, loop stability, and priority ordering.
    /// </summary>
    public class AssessPayloadGateTests
    {
        private static AssessPayloadGate.SliceTrack MakeTrack(string prefix, int count, int itemLen)
        {
            var items = new List<object>();
            var json = new List<string>();
            for (int i = 0; i < count; i++)
            {
                string s = prefix + i.ToString("D2");
                if (s.Length < itemLen)
                {
                    s = s + new string('x', itemLen - s.Length);
                }
                items.Add(s);
                json.Add("\"" + s + "\"");
            }
            return new AssessPayloadGate.SliceTrack(items, json);
        }

        // 1) NotesPushOverCeiling_ReCapAfterNotes: the note itself pushes the payload over the ceiling ->
        // after the call the final length <= maxChars, and the drop is counted into the right key
        [Fact]
        public void NotesPushOverCeiling_ReCapAfterNotes()
        {
            int maxChars = 200;
            // candidates: 2 items, each ~40 chars
            var tracks = new Dictionary<string, AssessPayloadGate.SliceTrack>(StringComparer.Ordinal)
            {
                ["candidates"] = MakeTrack("cand_", 2, 40),
                ["notes"] = MakeTrack("note_", 1, 30)
            };

            // Initial length fits: 150 <= 200
            int currentLen = 150;

            // When a drop occurs, a note of length 65 is added: 150 - (40+1) + 65 = 174
            // But if initial is 210 > 200, one cand dropped -> currentLen becomes 210 - 41 = 169.
            // Then note added (+65) -> 234 > 200!
            // Second pass must drop second cand -> 234 - 40 = 194 <= 200.
            currentLen = 210;

            var result = AssessPayloadGate.EnforceCeilingWithNotes(
                tracks,
                currentLen,
                maxChars,
                noteStr => noteStr.Length + 5, // simulate overhead + comma
                noteStr =>
                {
                    tracks["notes"].Items.Add(noteStr);
                    tracks["notes"].Json.Add("\"" + noteStr + "\"");
                },
                maxPasses: 10);

            Assert.True(result.FitsWithinCeiling);
            Assert.True(result.FinalLength <= maxChars);
            Assert.True(result.PassesExecuted >= 2);
            Assert.True(result.TotalDroppedByKey["candidates"] >= 2);
        }

        // 2) MaxPassesBounded_NoInfiniteLoop: tracks are empty, the length is deliberately > maxChars ->
        // the method returns in a finite number of steps and reports "nothing to evict"
        [Fact]
        public void MaxPassesBounded_NoInfiniteLoop()
        {
            var tracks = new Dictionary<string, AssessPayloadGate.SliceTrack>(StringComparer.Ordinal)
            {
                ["candidates"] = new AssessPayloadGate.SliceTrack(new List<object>(), new List<string>()),
                ["prep_work"] = new AssessPayloadGate.SliceTrack(new List<object>(), new List<string>())
            };

            int maxChars = 100;
            int currentLen = 500;

            var result = AssessPayloadGate.EnforceCeilingWithNotes(
                tracks,
                currentLen,
                maxChars,
                _ => 10,
                _ => { },
                maxPasses: 5);

            Assert.True(result.FullyExhausted);
            Assert.False(result.FitsWithinCeiling);
            Assert.True(result.PassesExecuted <= 5);
        }

        // 3) LiveShape_FinalLengthWithinCeiling: the live shape (obstacles 14, cost_positions 3, deficit 3,
        // notes 8, floors 16, walls 12, candidates 3, prep 2 — live measurements from /tmp/build_tools_live_results.jsonl)
        // through the helper -> final <= 5200
        [Fact]
        public void LiveShape_FinalLengthWithinCeiling()
        {
            int maxChars = 5200;
            var tracks = new Dictionary<string, AssessPayloadGate.SliceTrack>(StringComparer.Ordinal)
            {
                ["candidates"] = MakeTrack("cand_", 3, 150),
                ["floors_available_now"] = MakeTrack("floor_", 16, 25),
                ["walls_available_now"] = MakeTrack("wall_", 12, 25),
                ["shared_wall_cells"] = MakeTrack("shared_", 2, 40),
                ["obstacles"] = MakeTrack("obs_", 14, 44),
                ["deficit"] = MakeTrack("def_", 3, 168),
                ["cost_positions"] = MakeTrack("cost_", 3, 168),
                ["notes"] = MakeTrack("note_", 8, 43),
                ["prep_work"] = MakeTrack("prep_", 2, 50)
            };

            // Non-removable remainder ~2000, total raw initial ~5300
            int currentLen = 5300;

            var result = AssessPayloadGate.EnforceCeilingWithNotes(
                tracks,
                currentLen,
                maxChars,
                noteStr => noteStr.Length + 3,
                noteStr =>
                {
                    tracks["notes"].Items.Add(noteStr);
                    tracks["notes"].Json.Add("\"" + noteStr + "\"");
                },
                maxPasses: 10);

            Assert.True(result.FitsWithinCeiling);
            Assert.True(result.FinalLength <= maxChars);
        }

        // 4) WorstCase_FinalLengthWithinCeilingAndCountersConsistent: the worst case (materials 12 non-zero defs,
        // candidates 12, obstacles 30, notes 10) through the helper -> final <= 5200 AND for each budget key returned + dropped == total
        [Fact]
        public void WorstCase_FinalLengthWithinCeilingAndCountersConsistent()
        {
            int maxChars = 5200;
            var tracks = new Dictionary<string, AssessPayloadGate.SliceTrack>(StringComparer.Ordinal)
            {
                ["candidates"] = MakeTrack("cand_", 12, 150),
                ["floors_available_now"] = MakeTrack("floor_", 20, 30),
                ["walls_available_now"] = MakeTrack("wall_", 15, 30),
                ["shared_wall_cells"] = MakeTrack("shared_", 5, 40),
                ["obstacles"] = MakeTrack("obs_", 30, 44),
                ["deficit"] = MakeTrack("def_", 6, 168),
                ["cost_positions"] = MakeTrack("cost_", 6, 168),
                ["notes"] = MakeTrack("note_", 10, 43),
                ["prep_work"] = MakeTrack("prep_", 8, 50)
            };

            var originalTotals = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var kvp in tracks)
            {
                originalTotals[kvp.Key] = kvp.Value.Items.Count;
            }

            int currentLen = 6500; // heavy initial length

            var result = AssessPayloadGate.EnforceCeilingWithNotes(
                tracks,
                currentLen,
                maxChars,
                noteStr => noteStr.Length + 3,
                noteStr =>
                {
                    tracks["notes"].Items.Add(noteStr);
                    tracks["notes"].Json.Add("\"" + noteStr + "\"");
                },
                maxPasses: 10);

            Assert.True(result.FitsWithinCeiling);
            Assert.True(result.FinalLength <= maxChars);

            // Counter consistency: returned + dropped == total
            foreach (var kvp in tracks)
            {
                string key = kvp.Key;
                int returned = kvp.Value.Items.Count;
                int dropped = result.TotalDroppedByKey[key];
                int total = originalTotals[key];
                if (key == "notes")
                {
                    int serviceNotesAdded = result.TotalDroppedByKey.Values.Count(v => v > 0);
                    total += serviceNotesAdded;
                }

                Assert.Equal(total, returned + dropped);
            }
        }

        // 5) DeficitAndCostPositionsEvictedLast: when the budget is short the first evicted are
        // candidates/floors/walls/shared/obstacles, and deficit and cost_positions remain
        [Fact]
        public void DeficitAndCostPositionsEvictedLast()
        {
            int maxChars = 3000;
            var tracks = new Dictionary<string, AssessPayloadGate.SliceTrack>(StringComparer.Ordinal)
            {
                ["candidates"] = MakeTrack("cand_", 5, 150),
                ["floors_available_now"] = MakeTrack("floor_", 10, 25),
                ["walls_available_now"] = MakeTrack("wall_", 10, 25),
                ["shared_wall_cells"] = MakeTrack("shared_", 4, 30),
                ["obstacles"] = MakeTrack("obs_", 10, 44),
                ["deficit"] = MakeTrack("def_", 2, 168),
                ["cost_positions"] = MakeTrack("cost_", 2, 168),
                ["notes"] = MakeTrack("note_", 3, 40),
                ["prep_work"] = MakeTrack("prep_", 2, 40)
            };

            // Length enough to require trimming candidates and some floors/walls, but not deficit or cost_positions
            int currentLen = 3500;

            var result = AssessPayloadGate.EnforceCeilingWithNotes(
                tracks,
                currentLen,
                maxChars,
                noteStr => noteStr.Length + 3,
                noteStr =>
                {
                    tracks["notes"].Items.Add(noteStr);
                    tracks["notes"].Json.Add("\"" + noteStr + "\"");
                },
                maxPasses: 10);

            Assert.True(result.FitsWithinCeiling);

            // candidates were dropped first
            Assert.True(result.TotalDroppedByKey["candidates"] > 0);

            // deficit and cost_positions were NOT touched
            Assert.Equal(0, result.TotalDroppedByKey["deficit"]);
            Assert.Equal(0, result.TotalDroppedByKey["cost_positions"]);
            Assert.Equal(0, result.TotalDroppedByKey["notes"]);
            Assert.Equal(0, result.TotalDroppedByKey["prep_work"]);
        }

        // 6) ZoneOverlaps_SliceInvariant_ReturnedPlusDroppedEqualsTotal: the check of the invariant returned + dropped == total
        [Fact]
        public void ZoneOverlaps_SliceInvariant_ReturnedPlusDroppedEqualsTotal()
        {
            var zoneOverlaps = new List<object>
            {
                new { zone_id = 1, zone_name = "Stockpile 1", kind = "Zone_Stockpile", cells = 3 },
                new { zone_id = 2, zone_name = "Growing 1", kind = "Zone_Growing", cells = 5 }
            };

            var slice = ToolPayloadBudget.SelectPrefix(zoneOverlaps, o => Newtonsoft.Json.JsonConvert.SerializeObject(o), budgetChars: 250);

            Assert.Equal(slice.TotalCount, slice.AcceptedCount + slice.Dropped);
        }
    }
}
