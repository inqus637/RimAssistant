using Newtonsoft.Json.Linq;
using RimAssistant.Tools;
using Xunit;

namespace RimAssistant.Tests
{
    public class DesignateAreaOpsTests
    {
        [Fact]
        public void TryNormalizeRect_SwapsInvertedCoordinates()
        {
            // x2 < x1, z2 < z1
            bool ok = DesignateAreaOps.TryNormalizeRect(50, 60, 10, 20, out int minX, out int minZ, out int maxX, out int maxZ);
            Assert.True(ok);
            Assert.Equal(10, minX);
            Assert.Equal(20, minZ);
            Assert.Equal(50, maxX);
            Assert.Equal(60, maxZ);

            // already normalized
            ok = DesignateAreaOps.TryNormalizeRect(10, 20, 50, 60, out minX, out minZ, out maxX, out maxZ);
            Assert.True(ok);
            Assert.Equal(10, minX);
            Assert.Equal(20, minZ);
            Assert.Equal(50, maxX);
            Assert.Equal(60, maxZ);

            // mixed inverted
            ok = DesignateAreaOps.TryNormalizeRect(50, 20, 10, 60, out minX, out minZ, out maxX, out maxZ);
            Assert.True(ok);
            Assert.Equal(10, minX);
            Assert.Equal(20, minZ);
            Assert.Equal(50, maxX);
            Assert.Equal(60, maxZ);
        }

        [Fact]
        public void AreaSize_CalculatesSizesCorrectly()
        {
            // 40x40 = 1600
            int area40x40 = DesignateAreaOps.AreaSize(0, 0, 39, 39);
            Assert.Equal(1600, area40x40);

            // 1x1 = 1
            int area1x1 = DesignateAreaOps.AreaSize(5, 5, 5, 5);
            Assert.Equal(1, area1x1);

            // Inverted rect without normalization returns 0
            int unnormalized = DesignateAreaOps.AreaSize(40, 40, 1, 1);
            Assert.Equal(0, unnormalized);

            // Inverted rect after normalization
            DesignateAreaOps.TryNormalizeRect(40, 40, 1, 1, out int minX, out int minZ, out int maxX, out int maxZ);
            int normalizedArea = DesignateAreaOps.AreaSize(minX, minZ, maxX, maxZ);
            Assert.Equal(1600, normalizedArea);
        }

        [Fact]
        public void WithinAreaLimit_EnforcesBoundaries()
        {
            // Exactly 1600 (40x40) passes
            Assert.True(DesignateAreaOps.WithinAreaLimit(0, 0, 39, 39, 1600));

            // 1601 cells: 40x41 fails
            Assert.False(DesignateAreaOps.WithinAreaLimit(0, 0, 39, 40, 1600));

            // 1601x1 fails
            Assert.False(DesignateAreaOps.WithinAreaLimit(0, 0, 1600, 0, 1600));

            // 1600x1 passes
            Assert.True(DesignateAreaOps.WithinAreaLimit(0, 0, 1599, 0, 1600));
        }

        [Fact]
        public void ValidateRectArgs_ValidRect_ReturnsNullAndNormalizedBounds()
        {
            var args = JObject.Parse(@"{ ""rect"": { ""x1"": 30, ""z1"": 40, ""x2"": 10, ""z2"": 20 } }");
            string err = DesignateAreaOps.ValidateRectArgs(args, out int minX, out int minZ, out int maxX, out int maxZ);

            Assert.Null(err);
            Assert.Equal(10, minX);
            Assert.Equal(20, minZ);
            Assert.Equal(30, maxX);
            Assert.Equal(40, maxZ);
        }

        [Fact]
        public void ValidateRectArgs_NestedAndFlatKeys_BothAccepted()
        {
            // Nested object
            var nested = JObject.Parse(@"{ ""rect"": { ""x1"": 1, ""z1"": 2, ""x2"": 5, ""z2"": 6 } }");
            string err1 = DesignateAreaOps.ValidateRectArgs(nested, out int minX1, out int minZ1, out int maxX1, out int maxZ1);
            Assert.Null(err1);
            Assert.Equal(1, minX1);
            Assert.Equal(2, minZ1);
            Assert.Equal(5, maxX1);
            Assert.Equal(6, maxZ1);

            // Flat keys
            var flat = JObject.Parse(@"{ ""x1"": 1, ""z1"": 2, ""x2"": 5, ""z2"": 6 }");
            string err2 = DesignateAreaOps.ValidateRectArgs(flat, out int minX2, out int minZ2, out int maxX2, out int maxZ2);
            Assert.Null(err2);
            Assert.Equal(1, minX2);
            Assert.Equal(2, minZ2);
            Assert.Equal(5, maxX2);
            Assert.Equal(6, maxZ2);
        }

        [Fact]
        public void ValidateRectArgs_MinMaxVariantKeys_Accepted()
        {
            // Nested min_x/min_z/max_x/max_z
            var nested = JObject.Parse(@"{ ""rect"": { ""min_x"": 10, ""min_z"": 20, ""max_x"": 15, ""max_z"": 25 } }");
            string err1 = DesignateAreaOps.ValidateRectArgs(nested, out int minX1, out int minZ1, out int maxX1, out int maxZ1);
            Assert.Null(err1);
            Assert.Equal(10, minX1);
            Assert.Equal(20, minZ1);
            Assert.Equal(15, maxX1);
            Assert.Equal(25, maxZ1);

            // Flat min_x/min_z/max_x/max_z (flat parser checks x1/z1/x2/z2 present or rect present)
            var flatWithRectObj = JObject.Parse(@"{ ""rect"": { ""min_x"": 5, ""min_z"": 5, ""max_x"": 8, ""max_z"": 8 } }");
            string err2 = DesignateAreaOps.ValidateRectArgs(flatWithRectObj, out int minX2, out int minZ2, out int maxX2, out int maxZ2);
            Assert.Null(err2);
            Assert.Equal(5, minX2);
            Assert.Equal(5, minZ2);
            Assert.Equal(8, maxX2);
            Assert.Equal(8, maxZ2);
        }

        [Fact]
        public void ValidateRectArgs_NonIntegerCoordinates_ReturnsMustBeIntegersError()
        {
            var args = JObject.Parse(@"{ ""rect"": { ""x1"": ""not_int"", ""z1"": 1, ""x2"": 5, ""z2"": 5 } }");
            string err = DesignateAreaOps.ValidateRectArgs(args, out _, out _, out _, out _);

            Assert.NotNull(err);
            Assert.Contains("must be integers", err);
        }

        [Fact]
        public void ValidateRectArgs_MissingRect_ReturnsError()
        {
            var emptyArgs = new JObject();
            string errEmpty = DesignateAreaOps.ValidateRectArgs(emptyArgs, out _, out _, out _, out _);
            Assert.NotNull(errEmpty);
            Assert.Contains("required", errEmpty);

            string errNull = DesignateAreaOps.ValidateRectArgs(null, out _, out _, out _, out _);
            Assert.NotNull(errNull);
            Assert.Contains("required", errNull);

            var incompleteArgs = JObject.Parse(@"{ ""rect"": { ""x1"": 1 } }");
            string errIncomplete = DesignateAreaOps.ValidateRectArgs(incompleteArgs, out _, out _, out _, out _);
            Assert.NotNull(errIncomplete);
            Assert.Contains("requires integer", errIncomplete);
        }

        [Fact]
        public void ValidateRectArgs_Area41x40_ReturnsAreaTooLargeError()
        {
            // width 41 (0..40), height 40 (0..39) -> 1640 cells
            var args = JObject.Parse(@"{ ""rect"": { ""x1"": 0, ""z1"": 0, ""x2"": 40, ""z2"": 39 } }");
            string err = DesignateAreaOps.ValidateRectArgs(args, out _, out _, out _, out _);

            Assert.NotNull(err);
            Assert.Equal("area too large: 1640 cells; maximum is 1600 (40x40)", err);
        }
    }
}
