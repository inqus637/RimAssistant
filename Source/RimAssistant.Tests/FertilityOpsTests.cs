using System;
using System.Collections.Generic;
using RimAssistant.Tools;
using Xunit;

namespace RimAssistant.Tests
{
    public class FertilityOpsTests
    {
        [Fact]
        public void FindSpots_TwoSpotsDifferentSize_LargestFirst()
        {
            var grid = new Dictionary<(int x, int z), float>();

            // Spot A: 3 cells at (5,5), (5,6), (5,7) with fertility 0.8
            grid[(5, 5)] = 0.8f;
            grid[(5, 6)] = 0.8f;
            grid[(5, 7)] = 0.8f;

            // Spot B: 5 cells at (10,10) to (10,14) with fertility 0.9
            for (int z = 10; z <= 14; z++)
            {
                grid[(10, z)] = 0.9f;
            }

            Func<int, int, float> fertilityAt = (x, z) =>
            {
                return grid.TryGetValue((x, z), out float val) ? val : 0.1f;
            };

            Func<int, int, bool> inBounds = (x, z) => x >= 0 && x <= 20 && z >= 0 && z <= 20;

            var (spots, totalScanned) = FertilityOps.FindSpots(
                fertilityAt,
                inBounds,
                cx: 8,
                cz: 8,
                radius: 10,
                minFertility: 0.5f,
                limit: 5
            );

            Assert.Equal(2, spots.Count);
            // Larger area first
            Assert.Equal(5, spots[0].AreaCells);
            Assert.Equal(10, spots[0].X);
            Assert.Equal(12, spots[0].Z); // (10+11+12+13+14)/5 = 12
            Assert.Equal(0.9, spots[0].AvgFertility);
            Assert.Equal(Math.Abs(10 - 8) + Math.Abs(12 - 8), spots[0].DistanceManhattan);

            // Second spot
            Assert.Equal(3, spots[1].AreaCells);
            Assert.Equal(5, spots[1].X);
            Assert.Equal(6, spots[1].Z); // (5+6+7)/3 = 6
            Assert.Equal(0.8, spots[1].AvgFertility);
            Assert.Equal(Math.Abs(5 - 8) + Math.Abs(6 - 8), spots[1].DistanceManhattan);

            Assert.True(totalScanned > 0);
        }

        [Fact]
        public void FindSpots_MinFertilityThreshold_FiltersOutLowFertilityCells()
        {
            var grid = new Dictionary<(int x, int z), float>
            {
                [(5, 5)] = 0.4f,
                [(5, 6)] = 0.6f,
                [(5, 7)] = 0.8f
            };

            Func<int, int, float> fertilityAt = (x, z) =>
                grid.TryGetValue((x, z), out float val) ? val : 0.0f;

            // With threshold 0.5, (5,5) is excluded; (5,6) and (5,7) are kept
            var (spots, _) = FertilityOps.FindSpots(
                fertilityAt,
                (x, z) => true,
                cx: 5,
                cz: 6,
                radius: 5,
                minFertility: 0.5f,
                limit: 5
            );

            Assert.Single(spots);
            Assert.Equal(2, spots[0].AreaCells);
            Assert.Equal(0.7, spots[0].AvgFertility);

            // With threshold 0.9, all cells excluded
            var (spotsNone, _) = FertilityOps.FindSpots(
                fertilityAt,
                (x, z) => true,
                cx: 5,
                cz: 6,
                radius: 5,
                minFertility: 0.9f,
                limit: 5
            );
            Assert.Empty(spotsNone);
        }

        [Fact]
        public void FindSpots_Limit_RestrictsReturnedSpotsCount()
        {
            var grid = new Dictionary<(int x, int z), float>
            {
                [(2, 2)] = 1.0f,
                [(6, 6)] = 1.0f,
                [(10, 10)] = 1.0f
            };

            Func<int, int, float> fertilityAt = (x, z) =>
                grid.TryGetValue((x, z), out float val) ? val : 0.0f;

            var (spots, _) = FertilityOps.FindSpots(
                fertilityAt,
                (x, z) => true,
                cx: 5,
                cz: 5,
                radius: 10,
                minFertility: 0.5f,
                limit: 2
            );

            Assert.Equal(2, spots.Count);
        }

        [Fact]
        public void FindSpots_EmptyGrid_ReturnsZeroSpotsAndPositiveTotalScanned()
        {
            var (spots, totalScanned) = FertilityOps.FindSpots(
                (x, z) => 0.0f,
                (x, z) => true,
                cx: 10,
                cz: 10,
                radius: 5,
                minFertility: 0.5f,
                limit: 5
            );

            Assert.Empty(spots);
            Assert.Equal(11 * 11, totalScanned);
            Assert.True(totalScanned > 0);
        }

        [Fact]
        public void FindSpots_RadiusGreaterThan24_AlwaysUsesStep1()
        {
            // For radius 25, full grid is scanned with step 1: (25*2 + 1) * (25*2 + 1) = 51 * 51 = 2601
            // Two cells at (9, 9) and (11, 9) have a gap at (10, 9), so under 4-neighbor connectivity
            // they are NOT connected and form 2 distinct spots with AreaCells == 1.
            var grid = new Dictionary<(int x, int z), float>
            {
                [(9, 9)] = 0.9f,
                [(11, 9)] = 0.9f
            };

            Func<int, int, float> fertilityAt = (x, z) =>
                grid.TryGetValue((x, z), out float val) ? val : 0.1f;

            var (spots, totalScanned) = FertilityOps.FindSpots(
                fertilityAt,
                (x, z) => true,
                cx: 10,
                cz: 10,
                radius: 25,
                minFertility: 0.5f,
                limit: 5
            );

            // Scanned cells: 51 * 51 = 2601
            Assert.Equal(51 * 51, totalScanned);
            Assert.Equal(2, spots.Count);
            Assert.Equal(1, spots[0].AreaCells);
            Assert.Equal(1, spots[1].AreaCells);

            // Adjacent cells at (9, 9) and (10, 9) form a single connected cluster with AreaCells == 2
            var adjacentGrid = new Dictionary<(int x, int z), float>
            {
                [(9, 9)] = 0.9f,
                [(10, 9)] = 0.9f
            };
            Func<int, int, float> adjacentFertilityAt = (x, z) =>
                adjacentGrid.TryGetValue((x, z), out float val) ? val : 0.1f;

            var (adjacentSpots, adjacentScanned) = FertilityOps.FindSpots(
                adjacentFertilityAt,
                (x, z) => true,
                cx: 10,
                cz: 10,
                radius: 25,
                minFertility: 0.5f,
                limit: 5
            );
            Assert.Equal(51 * 51, adjacentScanned);
            Assert.Single(adjacentSpots);
            Assert.Equal(2, adjacentSpots[0].AreaCells);
            Assert.Equal(10, adjacentSpots[0].X); // (9+10)/2 rounded = 10
            Assert.Equal(9, adjacentSpots[0].Z);
        }

        [Fact]
        public void FindSpots_SmallFertileSpotInsideLargeRadius_FoundWithoutSubsampling()
        {
            // Single fertile cell at (12, 13) with fertility 0.9 near center (10, 10) with radius 30.
            // Under old step=2 logic, (12, 13) was skipped due to sampling grid parity.
            // With step=1, it is guaranteed to be detected.
            var grid = new Dictionary<(int x, int z), float>
            {
                [(12, 13)] = 0.9f
            };

            Func<int, int, float> fertilityAt = (x, z) =>
                grid.TryGetValue((x, z), out float val) ? val : 0.1f;

            var (spots, totalScanned) = FertilityOps.FindSpots(
                fertilityAt,
                (x, z) => true,
                cx: 10,
                cz: 10,
                radius: 30,
                minFertility: 0.5f,
                limit: 5
            );

            Assert.Equal(61 * 61, totalScanned);
            Assert.Single(spots);
            Assert.Equal(1, spots[0].AreaCells);
            Assert.Equal(12, spots[0].X);
            Assert.Equal(13, spots[0].Z);
            Assert.Equal(5, spots[0].DistanceManhattan); // |12 - 10| + |13 - 10| = 2 + 3 = 5
            Assert.Equal(0.9, spots[0].AvgFertility);
        }

        [Fact]
        public void ComputeStats_MinAvgMaxShare()
        {
            Assert.Null(FertilityOps.ComputeStats(null));
            Assert.Null(FertilityOps.ComputeStats(Array.Empty<float>()));

            var vals = new float[] { 0.1f, 0.5f, 0.9f };
            var stats = FertilityOps.ComputeStats(vals);

            Assert.NotNull(stats);
            Assert.Equal(3, stats.Value.Count);
            Assert.Equal(0.1, stats.Value.Min);
            Assert.Equal(0.5, stats.Value.Avg);
            Assert.Equal(0.9, stats.Value.Max);
            Assert.Equal(0.67, stats.Value.ShareAtLeast05);

            var lowVals = new float[] { 0.1f, 0.2f };
            var lowStats = FertilityOps.ComputeStats(lowVals);
            Assert.NotNull(lowStats);
            Assert.Equal(0.0, lowStats.Value.ShareAtLeast05);
        }

        [Fact]
        public void LowFertilityWarning_Threshold025()
        {
            // Below 0.25 -> warning string with formatted average
            string warn024 = FertilityOps.LowFertilityWarning(0.24);
            Assert.NotNull(warn024);
            Assert.Equal("low_fertility: avg=0.24 \u2014 plants will grow ~10x slower; consider get_farming_overview or hydroponics", warn024);

            string warn010 = FertilityOps.LowFertilityWarning(0.1);
            Assert.NotNull(warn010);
            Assert.Equal("low_fertility: avg=0.10 \u2014 plants will grow ~10x slower; consider get_farming_overview or hydroponics", warn010);

            // At or above 0.25 -> null
            Assert.Null(FertilityOps.LowFertilityWarning(0.25));
            Assert.Null(FertilityOps.LowFertilityWarning(0.50));
            Assert.Null(FertilityOps.LowFertilityWarning(1.0));
        }
    }
}
