using System.Collections.Generic;
using RimAssistant.UI;
using Xunit;

namespace RimAssistant.Tests
{
    public class ZoneLabelOpsTests
    {
        [Fact]
        public void Snapshot_NullEntries_ReturnsEmptyList()
        {
            List<ZoneLabelEntry> result = ZoneLabelOps.Snapshot(null, 4);

            Assert.NotNull(result);
            Assert.Empty(result);
        }

        [Fact]
        public void Snapshot_EmptyEntries_ReturnsEmptyList()
        {
            List<ZoneLabelEntry> result = ZoneLabelOps.Snapshot(new List<ZoneLabelEntry>(), 4);

            Assert.NotNull(result);
            Assert.Empty(result);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(-1)]
        [InlineData(-10)]
        public void Snapshot_ZeroOrNegativeMax_ReturnsEmptyList(int max)
        {
            var entries = new List<ZoneLabelEntry>
            {
                new ZoneLabelEntry(1, "Stockpile 1"),
                new ZoneLabelEntry(2, "Plantings 1")
            };

            List<ZoneLabelEntry> result = ZoneLabelOps.Snapshot(entries, max);

            Assert.NotNull(result);
            Assert.Empty(result);
        }

        [Fact]
        public void Snapshot_TruncatesToMax_PreservingOrder()
        {
            var entries = new List<ZoneLabelEntry>
            {
                new ZoneLabelEntry(10, "Zone A"),
                new ZoneLabelEntry(20, "Zone B"),
                new ZoneLabelEntry(30, "Zone V"),
                new ZoneLabelEntry(40, "Zone G"),
                new ZoneLabelEntry(50, "Zone D"),
                new ZoneLabelEntry(60, "Zone E")
            };

            List<ZoneLabelEntry> result = ZoneLabelOps.Snapshot(entries, 4);

            Assert.Equal(4, result.Count);
            Assert.Equal(10, result[0].id);
            Assert.Equal("Zone A", result[0].label);
            Assert.Equal(20, result[1].id);
            Assert.Equal("Zone B", result[1].label);
            Assert.Equal(30, result[2].id);
            Assert.Equal("Zone V", result[2].label);
            Assert.Equal(40, result[3].id);
            Assert.Equal("Zone G", result[3].label);
        }

        [Fact]
        public void Snapshot_FewerThanMax_ReturnsAllInOrder()
        {
            var entries = new List<ZoneLabelEntry>
            {
                new ZoneLabelEntry(1, "Main stockpile"),
                new ZoneLabelEntry(2, "Fridge")
            };

            List<ZoneLabelEntry> result = ZoneLabelOps.Snapshot(entries, 5);

            Assert.Equal(2, result.Count);
            Assert.Equal(1, result[0].id);
            Assert.Equal("Main stockpile", result[0].label);
            Assert.Equal(2, result[1].id);
            Assert.Equal("Fridge", result[1].label);
        }

        [Fact]
        public void ZoneLabelEntry_StructProperties_RetainAssignedValues()
        {
            var entry = new ZoneLabelEntry(77, "Garbage dump");

            Assert.Equal(77, entry.id);
            Assert.Equal("Garbage dump", entry.label);
        }
    }
}
