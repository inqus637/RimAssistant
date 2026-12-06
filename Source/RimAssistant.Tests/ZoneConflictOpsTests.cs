using System;
using System.Collections.Generic;
using RimAssistant.Tools;
using Xunit;

namespace RimAssistant.Tests
{
    public class ZoneConflictOpsTests
    {
        [Fact]
        public void CollectZoneConflicts_FarmOverlapCount_CalculatedCorrectly()
        {
            // Farm zone bounded by [10, 10] .. [20, 20] (11 x 11 cells)
            var farm = new ZoneConflictOps.ZoneSample
            {
                ZoneType = "Zone_Growing",
                Label = "Potato Field",
                MinX = 10,
                MinZ = 10,
                MaxX = 20,
                MaxZ = 20,
                Cells = null
            };

            // Rect [15, 15] .. [25, 25] -> overlaps [15..20, 15..20] = 6 x 6 = 36 cells
            var conflicts = ZoneConflictOps.CollectZoneConflicts(15, 15, 25, 25, new[] { farm });

            Assert.Single(conflicts);
            Assert.Equal("Potato Field", conflicts[0].ZoneLabel);
            Assert.Equal("Zone_Growing", conflicts[0].ZoneType);
            Assert.Equal(36, conflicts[0].CellsOverlap);
        }

        [Fact]
        public void CollectZoneConflicts_LabelFallback_FallsBackToZoneType()
        {
            var zoneNullLabel = new ZoneConflictOps.ZoneSample
            {
                ZoneType = "Zone_Growing",
                Label = null,
                MinX = 0,
                MinZ = 0,
                MaxX = 5,
                MaxZ = 5
            };

            var zoneEmptyLabel = new ZoneConflictOps.ZoneSample
            {
                ZoneType = "Zone_Stockpile",
                Label = "",
                MinX = 2,
                MinZ = 2,
                MaxX = 6,
                MaxZ = 6
            };

            var conflicts = ZoneConflictOps.CollectZoneConflicts(0, 0, 10, 10, new[] { zoneNullLabel, zoneEmptyLabel });

            Assert.Equal(2, conflicts.Count);
            Assert.Contains(conflicts, c => c.ZoneLabel == "Zone_Growing" && c.ZoneType == "Zone_Growing");
            Assert.Contains(conflicts, c => c.ZoneLabel == "Zone_Stockpile" && c.ZoneType == "Zone_Stockpile");
        }

        [Fact]
        public void CollectZoneConflicts_MultipleZones_SortedByOverlapDescending()
        {
            var small = new ZoneConflictOps.ZoneSample
            {
                ZoneType = "Zone_Growing",
                Label = "Small",
                MinX = 0,
                MinZ = 0,
                MaxX = 1,
                MaxZ = 1 // 2x2 = 4 cells overlap
            };

            var huge = new ZoneConflictOps.ZoneSample
            {
                ZoneType = "Zone_Stockpile",
                Label = "Huge",
                MinX = 0,
                MinZ = 0,
                MaxX = 9,
                MaxZ = 9 // 10x10 = 100 cells overlap
            };

            var medium = new ZoneConflictOps.ZoneSample
            {
                ZoneType = "Zone_Growing",
                Label = "Medium",
                MinX = 0,
                MinZ = 0,
                MaxX = 4,
                MaxZ = 4 // 5x5 = 25 cells overlap
            };

            var conflicts = ZoneConflictOps.CollectZoneConflicts(0, 0, 9, 9, new[] { small, huge, medium });

            Assert.Equal(3, conflicts.Count);
            Assert.Equal("Huge", conflicts[0].ZoneLabel);
            Assert.Equal(100, conflicts[0].CellsOverlap);

            Assert.Equal("Medium", conflicts[1].ZoneLabel);
            Assert.Equal(25, conflicts[1].CellsOverlap);

            Assert.Equal("Small", conflicts[2].ZoneLabel);
            Assert.Equal(4, conflicts[2].CellsOverlap);
        }

        [Fact]
        public void CollectZoneConflicts_ZeroOverlap_ReturnsEmptyList()
        {
            var zone = new ZoneConflictOps.ZoneSample
            {
                ZoneType = "Zone_Growing",
                Label = "Far Away",
                MinX = 100,
                MinZ = 100,
                MaxX = 110,
                MaxZ = 110
            };

            var conflicts = ZoneConflictOps.CollectZoneConflicts(0, 0, 10, 10, new[] { zone });

            Assert.Empty(conflicts);
        }

        [Fact]
        public void CollectZoneConflicts_CellsSetIntersection_NotBounds()
        {
            // Bounding box [0, 0] .. [10, 10] (would be 36 cells overlap with [5..10, 5..10])
            // But Cells list contains only 3 cells: (0, 0), (1, 1), (2, 2)
            var sparseZone = new ZoneConflictOps.ZoneSample
            {
                ZoneType = "Zone_Growing",
                Label = "Sparse",
                MinX = 0,
                MinZ = 0,
                MaxX = 10,
                MaxZ = 10,
                Cells = new List<(int X, int Z)>
                {
                    (0, 0),
                    (1, 1),
                    (2, 2)
                }
            };

            // Rect [5, 5] .. [10, 10] overlaps bounding box, but contains 0 cells from sparseZone.Cells
            var noOverlap = ZoneConflictOps.CollectZoneConflicts(5, 5, 10, 10, new[] { sparseZone });
            Assert.Empty(noOverlap);

            // Rect [0, 0] .. [1, 1] contains cells (0, 0) and (1, 1) -> 2 cells overlap
            var twoOverlap = ZoneConflictOps.CollectZoneConflicts(0, 0, 1, 1, new[] { sparseZone });
            Assert.Single(twoOverlap);
            Assert.Equal(2, twoOverlap[0].CellsOverlap);
        }

        [Fact]
        public void SuggestShift_FindsMinimalShiftRightFromFarm()
        {
            // Farm at [0, 0] .. [10, 10]
            var farm = new ZoneConflictOps.ZoneSample
            {
                ZoneType = "Zone_Growing",
                Label = "Corn",
                MinX = 0,
                MinZ = 0,
                MaxX = 10,
                MaxZ = 10
            };

            // Rect at [8, 0] .. [15, 10]
            // Overlap along X is [8..10]
            // Shift +X: dx = +3 moves rect to [11..18], clearing farm X max 10. Distance = 3.
            // Shift -X: requires dx <= -16 (Distance >= 16)
            // Shift +/-Z: requires |dz| >= 11 (Distance >= 11)
            // Expected minimal shift: dx = 3, dz = 0
            var shift = ZoneConflictOps.SuggestShift(8, 0, 15, 10, new[] { farm });

            Assert.NotNull(shift);
            Assert.Equal(3, shift.Value.dx);
            Assert.Equal(0, shift.Value.dz);
        }

        [Fact]
        public void SuggestShift_ReturnsNull_WhenFarmCoversRadius40BothAxes()
        {
            // Farm spanning [-50, -50] .. [50, 50]
            var giantFarm = new ZoneConflictOps.ZoneSample
            {
                ZoneType = "Zone_Growing",
                Label = "Giant Farm",
                MinX = -50,
                MinZ = -50,
                MaxX = 50,
                MaxZ = 50
            };

            // Rect centered at [0, 0] .. [5, 5]
            // Any shift up to 40 in any direction (+-40 X or +-40 Z) will still fall entirely inside [-50..50, -50..50]
            var shift = ZoneConflictOps.SuggestShift(0, 0, 5, 5, new[] { giantFarm });

            Assert.Null(shift);
        }

        [Fact]
        public void SuggestShift_IgnoresNonGrowingZones()
        {
            var farm = new ZoneConflictOps.ZoneSample
            {
                ZoneType = "Zone_Growing",
                Label = "Farm",
                MinX = 0,
                MinZ = 0,
                MaxX = 10,
                MaxZ = 10
            };

            var stockpile = new ZoneConflictOps.ZoneSample
            {
                ZoneType = "Zone_Stockpile",
                Label = "Stockpile",
                MinX = 0,
                MinZ = 0,
                MaxX = 50,
                MaxZ = 50
            };

            // Rect at [8, 0] .. [15, 10]
            // Shift +X by 3 clears the farm, even though it still overlaps the stockpile.
            // Since non-growing zones are ignored, shift (3, 0) should be suggested.
            var shift = ZoneConflictOps.SuggestShift(8, 0, 15, 10, new[] { farm, stockpile });

            Assert.NotNull(shift);
            Assert.Equal(3, shift.Value.dx);
            Assert.Equal(0, shift.Value.dz);
        }

        [Fact]
        public void CollectZoneConflicts_ZoneId_TransferredCorrectly()
        {
            var zone = new ZoneConflictOps.ZoneSample
            {
                ZoneId = 42,
                ZoneType = "Zone_Stockpile",
                Label = "Test Storage",
                MinX = 0,
                MinZ = 0,
                MaxX = 5,
                MaxZ = 5
            };

            var conflicts = ZoneConflictOps.CollectZoneConflicts(0, 0, 2, 2, new[] { zone });

            Assert.Single(conflicts);
            Assert.Equal(42, conflicts[0].ZoneId);
            Assert.Equal("Test Storage", conflicts[0].ZoneLabel);
            Assert.Equal("Zone_Stockpile", conflicts[0].ZoneType);
        }

        [Fact]
        public void CollectZoneConflicts_EqualOverlap_DeterministicOrdinalSort()
        {
            var zoneZ = new ZoneConflictOps.ZoneSample
            {
                ZoneId = 1,
                ZoneType = "Zone_Stockpile",
                Label = "Zone Z",
                MinX = 0,
                MinZ = 0,
                MaxX = 2,
                MaxZ = 2 // 3x3 = 9 cells
            };

            var zoneA = new ZoneConflictOps.ZoneSample
            {
                ZoneId = 2,
                ZoneType = "Zone_Stockpile",
                Label = "Zone A",
                MinX = 0,
                MinZ = 0,
                MaxX = 2,
                MaxZ = 2 // 3x3 = 9 cells
            };

            // Input ordered Z first, then A
            var conflicts = ZoneConflictOps.CollectZoneConflicts(0, 0, 2, 2, new[] { zoneZ, zoneA });

            Assert.Equal(2, conflicts.Count);
            Assert.Equal("Zone A", conflicts[0].ZoneLabel);
            Assert.Equal(2, conflicts[0].ZoneId);
            Assert.Equal("Zone Z", conflicts[1].ZoneLabel);
            Assert.Equal(1, conflicts[1].ZoneId);
        }

        [Fact]
        public void OverlapNote_FormattedCorrectly()
        {
            string note = ZoneConflictOps.OverlapNote(3, "Stockpile 1", "Zone_Stockpile", 5);
            Assert.Equal("the perimeter/interior overlaps zone \"Stockpile 1\" (Zone_Stockpile) by 5 cells (zone_id 3)", note);
        }

        [Fact]
        public void OverlapHint_FormattedCorrectly_WithShift()
        {
            string hint = ZoneConflictOps.OverlapHint(3, 2, -1);
            Assert.Equal("delete_zone with zone_id 3 or shift the site by dx=2, dz=-1", hint);
        }

        [Fact]
        public void OverlapHint_FormattedCorrectly_WithoutShift()
        {
            string hint = ZoneConflictOps.OverlapHint(3, 0, 0);
            Assert.Equal("delete_zone with zone_id 3 or move the site away from the zone", hint);
        }

        [Theory]
        [InlineData("ok", 0, "ok")]
        [InlineData("ok_with_prep", 0, "ok_with_prep")]
        [InlineData("not_suitable", 0, "not_suitable")]
        [InlineData("ok", 1, "not_suitable")]
        [InlineData("ok_with_prep", 1, "not_suitable")]
        [InlineData("not_suitable", 10, "not_suitable")]
        public void DecideVerdictWithZones_EnforcesNotSuitableOnOverlap(string baseVerdict, int overlapCells, string expectedVerdict)
        {
            string verdict = ZoneConflictOps.DecideVerdictWithZones(baseVerdict, overlapCells);
            Assert.Equal(expectedVerdict, verdict);
        }
    }
}
