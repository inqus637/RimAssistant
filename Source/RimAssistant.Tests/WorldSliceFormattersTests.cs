using System.Collections.Generic;
using RimAssistant.Tools;
using Xunit;

namespace RimAssistant.Tests
{
    public class WorldSliceFormattersTests
    {
        [Fact]
        public void GroupCompact_NullOrEmpty_ReturnsEmptyList()
        {
            Assert.Empty(WorldSliceFormatters.GroupCompact((IEnumerable<string>)null));
            Assert.Empty(WorldSliceFormatters.GroupCompact(new string[0]));
            Assert.Empty(WorldSliceFormatters.GroupCompact((IEnumerable<KeyValuePair<string, int>>)null));
            Assert.Empty(WorldSliceFormatters.GroupCompact(new KeyValuePair<string, int>[0]));
        }

        [Fact]
        public void GroupCompact_Strings_GroupsAndFormatsCorrectly()
        {
            var defs = new[] { "Steel", "ComponentIndustrial", "Steel", "WoodLog", "Steel" };
            var result = WorldSliceFormatters.GroupCompact(defs);

            Assert.Equal(3, result.Count);
            Assert.Equal("Steel x3", result[0]);
            Assert.Equal("ComponentIndustrial x1", result[1]);
            Assert.Equal("WoodLog x1", result[2]);
        }

        [Fact]
        public void GroupCompact_WithCounts_AggregatesAndFormats()
        {
            var pairs = new[]
            {
                new KeyValuePair<string, int>("Steel", 75),
                new KeyValuePair<string, int>("WoodLog", 100),
                new KeyValuePair<string, int>("Steel", 25)
            };
            var result = WorldSliceFormatters.GroupCompact(pairs);

            Assert.Equal(2, result.Count);
            Assert.Equal("Steel x100", result[0]);
            Assert.Equal("WoodLog x100", result[1]);
        }

        [Fact]
        public void CompactList_UnderCap_ReturnsAllWithoutTruncation()
        {
            var items = new List<int> { 1, 2, 3 };
            var slice = WorldSliceFormatters.CompactList(items, 5);

            Assert.False(slice.Truncated);
            Assert.Equal(3, slice.TotalCount);
            Assert.Equal(items, slice.Items);
        }

        [Fact]
        public void CompactList_OverCap_ReturnsTruncatedSubset()
        {
            var items = new List<int> { 1, 2, 3, 4, 5 };
            var slice = WorldSliceFormatters.CompactList(items, 3);

            Assert.True(slice.Truncated);
            Assert.Equal(5, slice.TotalCount);
            Assert.Equal(new[] { 1, 2, 3 }, slice.Items);
        }

        [Fact]
        public void CompactList_FortyOneItems_CapsAtFortyWithTruncatedFlag()
        {
            var items = new List<int>();
            for (int i = 0; i < 41; i++)
            {
                items.Add(i);
            }

            var slice = WorldSliceFormatters.CompactList(items, 40);

            Assert.True(slice.Truncated);
            Assert.Equal(41, slice.TotalCount);
            Assert.Equal(40, slice.Items.Count);
        }

        [Fact]
        public void CompactList_Null_ReturnsEmpty()
        {
            var slice = WorldSliceFormatters.CompactList<string>(null, 10);
            Assert.False(slice.Truncated);
            Assert.Equal(0, slice.TotalCount);
            Assert.Empty(slice.Items);
        }

        [Fact]
        public void FormatMarket_FormatsSummaryCorrectly()
        {
            Assert.Equal(string.Empty, WorldSliceFormatters.FormatMarket(null));

            var record = new WorldSliceFormatters.MarketRecord
            {
                Name = "Oasis",
                Faction = "Outlanders",
                Relation = "neutral",
                Goodwill = 20,
                TraderKind = "Base_Outlander",
                Tile = 42,
                DistanceTiles = 15.3,
                CanTradeNow = true
            };

            string line = WorldSliceFormatters.FormatMarket(record);
            Assert.Contains("Oasis", line);
            Assert.Contains("Outlanders", line);
            Assert.Contains("neutral/20", line);
            Assert.Contains("Base_Outlander", line);
            Assert.Contains("tile=42", line);
            Assert.Contains("dist=15.3t", line);
            Assert.Contains("can_trade=True", line);
        }

        [Fact]
        public void FormatCaravan_FormatsSummaryCorrectly()
        {
            Assert.Equal(string.Empty, WorldSliceFormatters.FormatCaravan(null));

            var record = new WorldSliceFormatters.CaravanRecord
            {
                Id = 10,
                Name = "Alpha Caravan",
                IsPlayer = true,
                Faction = "PlayerColony",
                Tile = 100,
                Moving = true,
                DestinationTile = 150,
                EtaDays = 2.4,
                MassUsage = 45.5,
                MassCapacity = 120.0
            };

            string line = WorldSliceFormatters.FormatCaravan(record);
            Assert.Contains("Alpha Caravan", line);
            Assert.Contains("id=10", line);
            Assert.Contains("player", line);
            Assert.Contains("tile=100", line);
            Assert.Contains("moving=True", line);
            Assert.Contains("dest=150", line);
            Assert.Contains("eta=2.4d", line);
            Assert.Contains("mass=45.5/120.0", line);
        }

        [Fact]
        public void FormatDiplomacy_FormatsSummaryCorrectly()
        {
            Assert.Equal(string.Empty, WorldSliceFormatters.FormatDiplomacy(null));

            var record = new WorldSliceFormatters.DiplomacyRecord
            {
                Name = "Rough Tribe",
                DefName = "TribeRough",
                Relation = "hostile",
                Goodwill = -80,
                CanTradeNow = false
            };

            string line = WorldSliceFormatters.FormatDiplomacy(record);
            Assert.Contains("Rough Tribe", line);
            Assert.Contains("TribeRough", line);
            Assert.Contains("hostile", line);
            Assert.Contains("goodwill=-80", line);
            Assert.Contains("can_trade=False", line);
        }

        [Fact]
        public void FormatRoom_FormatsSummaryCorrectly()
        {
            Assert.Equal(string.Empty, WorldSliceFormatters.FormatRoom(null));

            var record = new WorldSliceFormatters.RoomRecord
            {
                Id = 7,
                CellCount = 36,
                Temperature = 21.4,
                Role = "Barracks",
                Prison = false,
                Beds = 4,
                Storage = true,
                Outdoors = false
            };

            string line = WorldSliceFormatters.FormatRoom(record);
            Assert.Contains("Room #7", line);
            Assert.Contains("role=Barracks", line);
            Assert.Contains("cells=36", line);
            Assert.Contains("temp=21.4C", line);
            Assert.Contains("beds=4", line);
            Assert.Contains("prison=False", line);
            Assert.Contains("storage=True", line);
            Assert.Contains("outdoors=False", line);
        }
    }
}
