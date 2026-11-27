using System;
using System.Collections.Generic;
using System.Linq;
using RimAssistant.Tools;
using Xunit;

namespace RimAssistant.Tests
{
    public class FarmingOpsTests
    {
        [Fact]
        public void RecommendCells_ScalesByColonistAndGrowingPeriod()
        {
            Assert.Equal(66, FarmingOps.RecommendCells(3, 60));
            Assert.Equal(84, FarmingOps.RecommendCells(3, 30));
            Assert.Equal(105, FarmingOps.RecommendCells(3, 15));
            Assert.Equal(22, FarmingOps.RecommendCells(0, 60));
        }

        [Fact]
        public void ComputeYieldEstimate_AccountsForFertilitySensitivityAndCavePlants()
        {
            // Rice on 1.40 soil (fertilitySensitivity = 1.0): effRate = 1.40, realGrowDays = 3.0 / (0.54 * 1.4) = 3.97
            var riceRich = FarmingOps.ComputeYieldEstimate(
                cells: 40,
                avgFertility: 1.40,
                growDays: 3.0f,
                harvestYield: 6.0f,
                fertilitySensitivity: 1.0f,
                harvestNutrition: 0.05f,
                isCavePlant: false);

            Assert.Equal(1.40, riceRich.EffectiveRate);
            Assert.Equal(3.97, riceRich.RealGrowDays);
            Assert.True(riceRich.DailyRawYield > 55.0);
            Assert.True(riceRich.DailyNutrition > 2.5);

            // Potato on gravel 0.70 (fertilitySensitivity = 0.4): effRate = 0.88 vs Rice 0.70
            var potatoGravel = FarmingOps.ComputeYieldEstimate(
                cells: 40,
                avgFertility: 0.70,
                growDays: 5.8f,
                harvestYield: 11.0f,
                fertilitySensitivity: 0.4f,
                harvestNutrition: 0.05f,
                isCavePlant: false);
            Assert.Equal(0.88, potatoGravel.EffectiveRate);

            // Cave mushroom grows full 24h day when dark
            var nutrifungus = FarmingOps.ComputeYieldEstimate(
                cells: 20,
                avgFertility: 1.0,
                growDays: 6.0f,
                harvestYield: 11.0f,
                fertilitySensitivity: 0.2f,
                harvestNutrition: 0.05f,
                isCavePlant: true);
            Assert.Equal(6.0, nutrifungus.RealGrowDays);
        }

        [Fact]
        public void DiagnoseZoneBlocker_ReportsDetailedStatusesByPriority()
        {
            Assert.Equal("blight", FarmingOps.DiagnoseZoneBlocker(new FarmingOps.ZoneBlockerInput
            {
                HasBlight = true,
                MaxColonyGrowSkill = 0,
                CropSowMinSkill = 8,
                ZoneTemp = -20f,
                MinGrowthTemperature = 0f,
                MaxGrowthTemperature = 58f,
                AvgFertility = 0.1f,
                FertilityMin = 0.7f
            }));

            Assert.Equal("no_skilled_sower", FarmingOps.DiagnoseZoneBlocker(new FarmingOps.ZoneBlockerInput
            {
                MaxColonyGrowSkill = 5,
                CropSowMinSkill = 8,
                ZoneTemp = 21f,
                MinGrowthTemperature = 0f,
                MaxGrowthTemperature = 58f,
                AvgFertility = 1.0f,
                FertilityMin = 0.7f
            }));

            Assert.Equal("cold", FarmingOps.DiagnoseZoneBlocker(new FarmingOps.ZoneBlockerInput
            {
                ZoneTemp = -5f,
                MinGrowthTemperature = 0f,
                MaxGrowthTemperature = 58f,
                AvgFertility = 1.0f,
                FertilityMin = 0.7f
            }));

            Assert.Equal("heat", FarmingOps.DiagnoseZoneBlocker(new FarmingOps.ZoneBlockerInput
            {
                ZoneTemp = 62f,
                MinGrowthTemperature = 0f,
                MaxGrowthTemperature = 58f,
                AvgFertility = 1.0f,
                FertilityMin = 0.7f
            }));

            Assert.Equal("dark", FarmingOps.DiagnoseZoneBlocker(new FarmingOps.ZoneBlockerInput
            {
                ZoneTemp = 21f,
                MinGrowthTemperature = 0f,
                MaxGrowthTemperature = 58f,
                RoofedWithoutSunLamp = true,
                AvgFertility = 1.0f,
                FertilityMin = 0.7f
            }));

            Assert.Equal("dark", FarmingOps.DiagnoseZoneBlocker(new FarmingOps.ZoneBlockerInput
            {
                ZoneTemp = 21f,
                MinGrowthTemperature = 0f,
                MaxGrowthTemperature = 58f,
                IsCavePlant = true,
                ExposedToLightForCavePlant = true,
                AvgFertility = 1.0f,
                FertilityMin = 0.5f
            }));

            Assert.Equal("low_fertility", FarmingOps.DiagnoseZoneBlocker(new FarmingOps.ZoneBlockerInput
            {
                ZoneTemp = 21f,
                MinGrowthTemperature = 0f,
                MaxGrowthTemperature = 58f,
                AvgFertility = 0.3f,
                FertilityMin = 0.7f
            }));

            Assert.Equal("ok", FarmingOps.DiagnoseZoneBlocker(new FarmingOps.ZoneBlockerInput
            {
                ZoneTemp = 21f,
                MinGrowthTemperature = 0f,
                MaxGrowthTemperature = 58f,
                AvgFertility = 1.0f,
                FertilityMin = 0.7f
            }));
        }

        [Fact]
        public void FindSoilPatches_SeparatesTiersAndPicksValidConcaveSeed()
        {
            // U-shaped rich_140 patch around a rock at (10,10)-(11,10) so geometric centroid falls on rock!
            var soil = new Dictionary<(int x, int z), float>();
            // Left arm
            for (int z = 8; z <= 12; z++) soil[(9, z)] = 1.4f;
            // Right arm
            for (int z = 8; z <= 12; z++) soil[(12, z)] = 1.4f;
            // Bottom bridge
            soil[(10, 8)] = 1.4f;
            soil[(11, 8)] = 1.4f;
            // Adjacent gravel_70 next to it
            for (int z = 14; z <= 16; z++)
                for (int x = 9; x <= 11; x++)
                    soil[(x, z)] = 0.7f;

            var patches = FarmingOps.FindSoilPatches(
                centerX: 10,
                centerZ: 10,
                radius: 15,
                inBounds: (x, z) => x >= 0 && z >= 0 && x < 30 && z < 30,
                fertilityAt: (x, z) => soil.TryGetValue((x, z), out float f) ? f : 0f,
                isFreeSoil: (x, z) => soil.ContainsKey((x, z)),
                existingFarmCells: null,
                limit: 5);

            Assert.Equal(2, patches.Count);
            var rich = patches[0];
            Assert.Equal("rich_140", rich.SoilTier);
            Assert.Equal(12, rich.AvailableCells);
            // Seed must be one of the actual valid soil cells in the U-patch, never the rock hole at (10,10)/(11,10).
            Assert.True(soil.TryGetValue((rich.SeedX, rich.SeedZ), out float seedFert) && seedFert >= 1.35f);

            var gravel = patches[1];
            Assert.Equal("gravel_70", gravel.SoilTier);
            Assert.Equal(9, gravel.AvailableCells);
        }

        [Fact]
        public void FindSoilPatches_PrioritizesBlightIsolationFromExistingFarms()
        {
            var soil = new Dictionary<(int x, int z), float>();
            // Near rich patch next to existing farm (dist 1)
            for (int x = 5; x <= 6; x++)
                for (int z = 10; z <= 17; z++)
                    soil[(x, z)] = 1.4f;
            // Far isolated rich patch (dist 8)
            for (int x = 15; x <= 18; x++)
                for (int z = 10; z <= 13; z++)
                    soil[(x, z)] = 1.4f;

            var existingFarm = new List<(int X, int Z)> { (4, 10), (4, 11), (4, 12), (4, 13) };

            var patches = FarmingOps.FindSoilPatches(
                centerX: 4,
                centerZ: 10,
                radius: 20,
                inBounds: (x, z) => true,
                fertilityAt: (x, z) => soil.TryGetValue((x, z), out float f) ? f : 0f,
                isFreeSoil: (x, z) => soil.ContainsKey((x, z)),
                existingFarmCells: existingFarm,
                limit: 5);

            Assert.Equal(2, patches.Count);
            Assert.True(patches[0].BlightIsolated);
            Assert.False(patches[1].BlightIsolated);
        }

        [Fact]
        public void SelectPlotCellsBfs_PrefersSeedFertilityTierAndReturnsContiguousCells()
        {
            var soil = new Dictionary<(int x, int z), float>();
            // 10 rich cells
            for (int x = 10; x <= 11; x++)
                for (int z = 10; z <= 14; z++)
                    soil[(x, z)] = 1.4f;
            // Surrounded by normal soil
            for (int x = 8; x <= 13; x++)
                for (int z = 8; z <= 16; z++)
                    if (!soil.ContainsKey((x, z))) soil[(x, z)] = 1.0f;

            var cells = FarmingOps.SelectPlotCellsBfs(
                seedX: 10,
                seedZ: 12,
                targetCells: 8,
                inBounds: (x, z) => true,
                isValidSoil: (x, z) => soil.ContainsKey((x, z)),
                fertilityAt: (x, z) => soil.TryGetValue((x, z), out float f) ? f : 0f);

            Assert.Equal(8, cells.Count);
            Assert.All(cells, c => Assert.Equal(1.4f, soil[c]));
        }

        [Fact]
        public void SelectPlotCellsBfs_InvalidSeedReturnsEmpty()
        {
            var cells = FarmingOps.SelectPlotCellsBfs(
                seedX: 5,
                seedZ: 5,
                targetCells: 20,
                inBounds: (x, z) => true,
                isValidSoil: (x, z) => false,
                fertilityAt: (x, z) => 0f);

            Assert.Empty(cells);
        }

        [Fact]
        public void PlanExpandAndShrink_MaintainSingleConnectedComponent()
        {
            var valid = new HashSet<(int X, int Z)>();
            for (int x = 0; x < 10; x++)
                for (int z = 0; z < 10; z++)
                    valid.Add((x, z));

            var initial = new List<(int X, int Z)>();
            for (int x = 2; x <= 4; x++)
                for (int z = 2; z <= 4; z++)
                    initial.Add((x, z));

            var added = FarmingOps.PlanExpandCellsBfs(
                initial,
                addCount: 7,
                inBounds: (x, z) => true,
                isValidSoil: (x, z) => valid.Contains((x, z)),
                fertilityAt: (x, z) => 1.0f);

            Assert.Equal(7, added.Count);
            var grown = new HashSet<(int X, int Z)>(initial.Concat(added));
            Assert.Equal(16, grown.Count);

            var removed = FarmingOps.PlanShrinkCells(grown.ToList(), targetCells: 6);
            Assert.Equal(10, removed.Count);
            var shrunk = new HashSet<(int X, int Z)>(grown);
            foreach (var r in removed) shrunk.Remove(r);
            Assert.Equal(6, shrunk.Count);

            // Check single 4-connected component
            var first = shrunk.First();
            var visited = new HashSet<(int X, int Z)> { first };
            var q = new Queue<(int X, int Z)>();
            q.Enqueue(first);
            int[] dx = { 1, -1, 0, 0 };
            int[] dz = { 0, 0, 1, -1 };
            while (q.Count > 0)
            {
                var c = q.Dequeue();
                for (int i = 0; i < 4; i++)
                {
                    var nb = (c.X + dx[i], c.Z + dz[i]);
                    if (shrunk.Contains(nb) && visited.Add(nb)) q.Enqueue(nb);
                }
            }
            Assert.Equal(shrunk.Count, visited.Count);
        }
    }
}
