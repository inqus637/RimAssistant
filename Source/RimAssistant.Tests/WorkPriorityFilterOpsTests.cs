using System.Collections.Generic;
using System.Linq;
using RimAssistant.Tools;
using Xunit;

namespace RimAssistant.Tests
{
    public class WorkPriorityFilterOpsTests
    {
        [Fact]
        public void Filter_EnabledTrue_FiltersOutThree_KeepsOthers()
        {
            var raw = new Dictionary<string, int>
            {
                ["Doctor"] = 1,
                ["Cooking"] = 2,
                ["Hauling"] = 3,
                ["Cleaning"] = 4,
                ["Mining"] = 0
            };

            var filtered = WorkPriorityFilterOps.Filter(raw, enabled: true);

            // enabled=true cuts threes (1, 2, 4, 0 pass)
            Assert.False(filtered.ContainsKey("Hauling"));
            Assert.Equal(1, filtered["Doctor"]);
            Assert.Equal(2, filtered["Cooking"]);
            Assert.Equal(4, filtered["Cleaning"]);
            Assert.Equal(0, filtered["Mining"]);
            Assert.Equal(4, filtered.Count);

            // Stable Ordinal key order
            var expectedOrder = new[] { "Cleaning", "Cooking", "Doctor", "Mining" };
            Assert.Equal(expectedOrder, filtered.Keys.ToArray());
        }

        [Fact]
        public void Filter_EnabledFalse_FiltersOutZero_KeepsOthers()
        {
            var raw = new Dictionary<string, int>
            {
                ["Doctor"] = 1,
                ["Cooking"] = 2,
                ["Hauling"] = 3,
                ["Cleaning"] = 4,
                ["Mining"] = 0
            };

            var filtered = WorkPriorityFilterOps.Filter(raw, enabled: false);

            // enabled=false cuts zeros (3 passes, 1, 2, 4 also pass)
            Assert.False(filtered.ContainsKey("Mining"));
            Assert.Equal(1, filtered["Doctor"]);
            Assert.Equal(2, filtered["Cooking"]);
            Assert.Equal(3, filtered["Hauling"]);
            Assert.Equal(4, filtered["Cleaning"]);
            Assert.Equal(4, filtered.Count);

            // Stable Ordinal key order
            var expectedOrder = new[] { "Cleaning", "Cooking", "Doctor", "Hauling" };
            Assert.Equal(expectedOrder, filtered.Keys.ToArray());
        }

        [Fact]
        public void Filter_NullOrEmpty_ReturnsEmptyDictionary()
        {
            var fromNull = WorkPriorityFilterOps.Filter(null, enabled: true);
            Assert.NotNull(fromNull);
            Assert.Empty(fromNull);

            var fromEmpty = WorkPriorityFilterOps.Filter(new Dictionary<string, int>(), enabled: false);
            Assert.NotNull(fromEmpty);
            Assert.Empty(fromEmpty);
        }

        [Fact]
        public void ActiveDefNames_OffMode_ReturnsActiveSortedOrdinal()
        {
            var raw = new Dictionary<string, int>
            {
                ["Cleaning"] = 3,
                ["Cooking"] = 3,
                ["Art"] = 0
            };

            var active = WorkPriorityFilterOps.ActiveDefNames(raw);

            Assert.Equal(new[] { "Cleaning", "Cooking" }, active);

            // Null and empty safety
            Assert.Empty(WorkPriorityFilterOps.ActiveDefNames(null));
            Assert.Empty(WorkPriorityFilterOps.ActiveDefNames(new Dictionary<string, int>()));
        }

        [Fact]
        public void ActiveAsNullable_OffMode_ReturnsActiveWithNullValues()
        {
            var raw = new Dictionary<string, int>
            {
                ["Cleaning"] = 3,
                ["Cooking"] = 3,
                ["Art"] = 0
            };

            var active = WorkPriorityFilterOps.ActiveAsNullable(raw);

            Assert.Equal(2, active.Count);
            Assert.True(active.ContainsKey("Cleaning"));
            Assert.True(active.ContainsKey("Cooking"));
            Assert.False(active.ContainsKey("Art"));
            Assert.Null(active["Cleaning"]);
            Assert.Null(active["Cooking"]);
            Assert.Equal(new[] { "Cleaning", "Cooking" }, active.Keys.ToArray());

            // Null and empty safety
            Assert.Empty(WorkPriorityFilterOps.ActiveAsNullable(null));
            Assert.Empty(WorkPriorityFilterOps.ActiveAsNullable(new Dictionary<string, int>()));
        }
    }
}
