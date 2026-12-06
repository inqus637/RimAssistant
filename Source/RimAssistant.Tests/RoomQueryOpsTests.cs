using System;
using System.Collections.Generic;
using System.Linq;
using RimAssistant.Tools;
using Xunit;

namespace RimAssistant.Tests
{
    public class RoomQueryOpsTests
    {
        [Fact]
        public void OrderRooms_SortsByCellCountDesc_ThenByIdAsc_AndHandlesNulls()
        {
            var r1 = new RoomQueryOps.RoomSnapshot { Id = 2, CellCount = 100 };
            var r2 = new RoomQueryOps.RoomSnapshot { Id = 1, CellCount = 100 };
            var r3 = new RoomQueryOps.RoomSnapshot { Id = 5, CellCount = 250 };
            var r4 = new RoomQueryOps.RoomSnapshot { Id = 3, CellCount = 50 };

            var ordered = RoomQueryOps.OrderRooms(new[] { r1, null, r2, r3, r4 });

            Assert.Equal(4, ordered.Count);
            Assert.Equal(5, ordered[0].Id);
            Assert.Equal(1, ordered[1].Id);
            Assert.Equal(2, ordered[2].Id);
            Assert.Equal(3, ordered[3].Id);

            Assert.Empty(RoomQueryOps.OrderRooms(null));
        }

        [Fact]
        public void DedupeById_RetainsFirstOccurrenceOfDuplicateIds()
        {
            var r1 = new RoomQueryOps.RoomSnapshot { Id = 10, Role = "First" };
            var r2 = new RoomQueryOps.RoomSnapshot { Id = 10, Role = "Duplicate" };
            var r3 = new RoomQueryOps.RoomSnapshot { Id = 20, Role = "Other" };

            var deduped = RoomQueryOps.DedupeById(new[] { r1, r2, null, r3 });

            Assert.Equal(2, deduped.Count);
            Assert.Equal("First", deduped[0].Role);
            Assert.Equal(20, deduped[1].Id);

            Assert.Empty(RoomQueryOps.DedupeById(null));
        }

        [Fact]
        public void Filter_RoleFilterIsCaseSensitive_AndEmptyRoleMatchesAll()
        {
            var r1 = new RoomQueryOps.RoomSnapshot { Id = 1, Role = "Bedroom", Beds = 1 };
            var r2 = new RoomQueryOps.RoomSnapshot { Id = 2, Role = "bedroom", Beds = 1 };
            var r3 = new RoomQueryOps.RoomSnapshot { Id = 3, Role = "Barracks", Beds = 2 };
            var r4 = new RoomQueryOps.RoomSnapshot { Id = 4, Role = null, Beds = 0 };

            var list = new[] { r1, r2, r3, r4 };

            var bedroomOnly = RoomQueryOps.Filter(list, "Bedroom", 0);
            Assert.Single(bedroomOnly);
            Assert.Equal(1, bedroomOnly[0].Id);

            var lowerOnly = RoomQueryOps.Filter(list, "bedroom", 0);
            Assert.Single(lowerOnly);
            Assert.Equal(2, lowerOnly[0].Id);

            var allNullRole = RoomQueryOps.Filter(list, null, 0);
            Assert.Equal(4, allNullRole.Count);

            var allEmptyRole = RoomQueryOps.Filter(list, string.Empty, 0);
            Assert.Equal(4, allEmptyRole.Count);

            Assert.Empty(RoomQueryOps.Filter(null, "Bedroom", 0));
        }

        [Fact]
        public void Filter_MinBedsFilterIsInclusive()
        {
            var r1 = new RoomQueryOps.RoomSnapshot { Id = 1, Beds = 0 };
            var r2 = new RoomQueryOps.RoomSnapshot { Id = 2, Beds = 1 };
            var r3 = new RoomQueryOps.RoomSnapshot { Id = 3, Beds = 2 };
            var r4 = new RoomQueryOps.RoomSnapshot { Id = 4, Beds = 5 };

            var list = new[] { r1, r2, r3, r4 };

            var atLeastTwo = RoomQueryOps.Filter(list, null, 2);
            Assert.Equal(2, atLeastTwo.Count);
            Assert.Equal(new[] { 3, 4 }, atLeastTwo.Select(r => r.Id).ToArray());

            var allZeroBeds = RoomQueryOps.Filter(list, null, 0);
            Assert.Equal(4, allZeroBeds.Count);
        }

        [Theory]
        [InlineData(0, 40)]
        [InlineData(-5, 40)]
        [InlineData(7, 7)]
        [InlineData(40, 40)]
        [InlineData(150, 150)]
        [InlineData(200, 200)]
        [InlineData(500, 200)]
        public void ResolveLimit_ClampsToDefaultAndMax(int requested, int expected)
        {
            Assert.Equal(expected, RoomQueryOps.ResolveLimit(requested));
        }

        [Fact]
        public void TryPointInBounds_ValidatesMapCoordinates()
        {
            int width = 100;
            int height = 100;

            Assert.True(RoomQueryOps.TryPointInBounds(0, 0, width, height, out string err1));
            Assert.Null(err1);

            Assert.True(RoomQueryOps.TryPointInBounds(99, 99, width, height, out string err2));
            Assert.Null(err2);

            Assert.False(RoomQueryOps.TryPointInBounds(-1, 50, width, height, out string err3));
            Assert.Equal(RoomQueryOps.PointOutsideMapError, err3);

            Assert.False(RoomQueryOps.TryPointInBounds(50, -1, width, height, out string err4));
            Assert.Equal(RoomQueryOps.PointOutsideMapError, err4);

            Assert.False(RoomQueryOps.TryPointInBounds(100, 50, width, height, out string err5));
            Assert.Equal(RoomQueryOps.PointOutsideMapError, err5);

            Assert.False(RoomQueryOps.TryPointInBounds(50, 100, width, height, out string err6));
            Assert.Equal(RoomQueryOps.PointOutsideMapError, err6);
        }

        [Fact]
        public void Constants_PinErrorMessages()
        {
            Assert.Equal("point must be an object", RoomQueryOps.PointMustBeObjectError);
            Assert.Equal("point requires integer x and z", RoomQueryOps.PointRequiresCoordinatesError);
            Assert.Equal("point is outside the map", RoomQueryOps.PointOutsideMapError);
            Assert.Equal("provide either point or rect, not both", RoomQueryOps.SelectorsExclusiveError);
            Assert.Equal("min_beds must be 0 or greater", RoomQueryOps.MinBedsMustNotBeNegativeError);
            Assert.Equal(40, RoomQueryOps.DefaultRoomLimit);
            Assert.Equal(200, RoomQueryOps.MaxRoomLimit);
        }

        [Fact]
        public void NoRoomsReason_ReturnsExactExpectedString()
        {
            Assert.Equal(
                "no rooms on the map: region and room data is not populated yet",
                RoomQueryOps.NoRoomsReason());
        }

        [Fact]
        public void NoRoomAtPointReason_ContainsCoordinates_AndNoMadeUpRoom()
        {
            string reason = RoomQueryOps.NoRoomAtPointReason(3, 5);
            Assert.Contains("(3,5)", reason);
            Assert.Equal("no room at (3,5): the cell is not inside any room", reason);
        }

        [Fact]
        public void PointFilterMismatchReason_HandlesNullRoleAsNone_AndIncludesBeds()
        {
            var roomWithNullRole = new RoomQueryOps.RoomSnapshot { Role = null, Beds = 3 };
            Assert.Equal(
                "the room at this cell has role none and 3 beds, which does not match the filters",
                RoomQueryOps.PointFilterMismatchReason(roomWithNullRole));

            var roomWithRole = new RoomQueryOps.RoomSnapshot { Role = "DiningRoom", Beds = 0 };
            Assert.Equal(
                "the room at this cell has role DiningRoom and 0 beds, which does not match the filters",
                RoomQueryOps.PointFilterMismatchReason(roomWithRole));
        }

        [Fact]
        public void NoMatchReason_ReturnsExactExpectedString()
        {
            Assert.Equal("no rooms match the filters", RoomQueryOps.NoMatchReason());
        }

        [Fact]
        public void UnknownRoleError_FormatsRole_SortsOrdinal_AndAppliesMaxListed()
        {
            var smallList = new[] { "DiningRoom", "Barracks", "Bedroom" };
            string smallErr = RoomQueryOps.UnknownRoleError("InvalidRole", smallList);
            Assert.Equal(
                "unknown room role \"InvalidRole\"; available room roles: Barracks, Bedroom, DiningRoom",
                smallErr);

            var largeList = Enumerable.Range(1, 28).Select(i => $"Role{i:D2}").ToList();
            string largeErr = RoomQueryOps.UnknownRoleError("BadRole", largeList, 25);
            Assert.Contains("unknown room role \"BadRole\"; available room roles:", largeErr);
            Assert.Contains("Role01, Role02", largeErr);
            Assert.Contains("Role25 (+3 more)", largeErr);
            Assert.DoesNotContain("Role26", largeErr);
        }

        [Fact]
        public void TruncationNote_FormatsDroppedAndTotal()
        {
            Assert.Equal(
                "rooms truncated: 10 of 50 not listed; narrow with rect, role or min_beds",
                RoomQueryOps.TruncationNote(10, 50));
        }

        [Fact]
        public void FilterNote_FormatsMatchedAndTotalRooms()
        {
            Assert.Equal(
                "filters matched 5 of 42 map rooms",
                RoomQueryOps.FilterNote(5, 42));
        }
    }
}
