using System;
using System.Collections.Generic;
using System.Linq;
using RimAssistant.Tools;
using Xunit;

namespace RimAssistant.Tests
{
    public class TerrainSurveyOpsTests
    {
        [Fact]
        public void ComputeTerrainHistogram_CountsFrequenciesCorrectly()
        {
            var defs = new[] { "Soil", "Sand", "Soil", "GraniteSand", "Soil", "FloorWood", "Sand" };
            var hist = TerrainSurveyOps.ComputeTerrainHistogram(defs);

            Assert.Equal(3, hist["Soil"]);
            Assert.Equal(2, hist["Sand"]);
            Assert.Equal(1, hist["GraniteSand"]);
            Assert.Equal(1, hist["FloorWood"]);
            Assert.Equal(4, hist.Count);
        }

        [Fact]
        public void ComputeTerrainHistogram_HandlesNullAndEmpty()
        {
            var histNull = TerrainSurveyOps.ComputeTerrainHistogram(null);
            Assert.NotNull(histNull);
            Assert.Empty(histNull);

            var histEmpty = TerrainSurveyOps.ComputeTerrainHistogram(Array.Empty<string>());
            Assert.NotNull(histEmpty);
            Assert.Empty(histEmpty);

            var histWithEmptyStrings = TerrainSurveyOps.ComputeTerrainHistogram(new[] { "", null, "Soil" });
            Assert.Single(histWithEmptyStrings);
            Assert.Equal(1, histWithEmptyStrings["Soil"]);
        }

        [Fact]
        public void RenderAsciiMap_RendersAllSymbolsAndRespectsLineOrder()
        {
            // 9 columns by 2 rows
            var grid = new SurveyCellType[9, 2];
            var allTypes = new[]
            {
                SurveyCellType.SandOpen,
                SurveyCellType.SoilFertile,
                SurveyCellType.Rock,
                SurveyCellType.Ore,
                SurveyCellType.Water,
                SurveyCellType.Geyser,
                SurveyCellType.Floor,
                SurveyCellType.Impassable,
                SurveyCellType.OtherCoating
            };

            for (int x = 0; x < 9; x++)
            {
                grid[x, 0] = allTypes[x];
                grid[x, 1] = allTypes[8 - x];
            }

            var rows = TerrainSurveyOps.RenderAsciiMap(grid);

            Assert.Equal(2, rows.Count);
            Assert.Equal(".,RO~GF?#", rows[0]); // z = 0 (minZ)
            Assert.Equal("#?FG~OR,.", rows[1]); // z = 1 (maxZ)
        }

        [Fact]
        public void RenderAsciiMap_ClampsDimensionsToAtMost41x41()
        {
            // Large 50x60 grid
            var grid = new SurveyCellType[50, 60];
            for (int z = 0; z < 60; z++)
            {
                for (int x = 0; x < 50; x++)
                {
                    grid[x, z] = SurveyCellType.SandOpen;
                }
            }

            var rows = TerrainSurveyOps.RenderAsciiMap(grid);

            Assert.Equal(41, rows.Count);
            foreach (var row in rows)
            {
                Assert.Equal(41, row.Length);
                Assert.All(row, c => Assert.Equal('.', c));
            }
        }

        [Fact]
        public void RenderAsciiMap_FuncOverload_RespectsBoundsAndOrder()
        {
            var rows = TerrainSurveyOps.RenderAsciiMap(
                (x, z) => (x == 5 && z == 12) ? SurveyCellType.Geyser : SurveyCellType.SoilFertile,
                minX: 4,
                minZ: 10,
                maxX: 6,
                maxZ: 12
            );

            // minZ = 10, 11, 12 -> 3 rows
            // minX = 4, 5, 6 -> 3 cols
            Assert.Equal(3, rows.Count);
            Assert.Equal(",,,", rows[0]); // z = 10
            Assert.Equal(",,,", rows[1]); // z = 11
            Assert.Equal(",G,", rows[2]); // z = 12 (geyser at x=5, z=12)
        }

        [Fact]
        public void WaterNearestDistance_ComputesManhattanDistance()
        {
            int cx = 10;
            int cz = 20;

            var waterCells = new List<(int x, int z)>
            {
                (15, 20), // dist: |15-10| + |20-20| = 5
                (10, 23), // dist: |10-10| + |23-20| = 3 (nearest)
                (14, 24)  // dist: |14-10| + |24-20| = 8
            };

            var stats = TerrainSurveyOps.ComputeWaterStats(waterCells, cx, cz);
            Assert.Equal(3, stats.Count);
            Assert.Equal(3, stats.DistanceToNearest);

            int? dist = TerrainSurveyOps.FindNearestWaterDistance(waterCells, cx, cz);
            Assert.Equal(3, dist);
        }

        [Fact]
        public void WaterNearestDistance_HandlesNullAndEmpty()
        {
            var statsNull = TerrainSurveyOps.ComputeWaterStats(null, 10, 10);
            Assert.Equal(0, statsNull.Count);
            Assert.Null(statsNull.DistanceToNearest);

            var statsEmpty = TerrainSurveyOps.ComputeWaterStats(new List<(int, int)>(), 10, 10);
            Assert.Equal(0, statsEmpty.Count);
            Assert.Null(statsEmpty.DistanceToNearest);

            Assert.Null(TerrainSurveyOps.FindNearestWaterDistance(null, 0, 0));
            Assert.Null(TerrainSurveyOps.FindNearestWaterDistance(new List<(int, int)>(), 0, 0));
        }

        [Fact]
        public void AggregateRockAndOre_CombinesCountsCorrectly()
        {
            var oreList = new[] { "MineableSteel", "MineableGold", "MineableSteel", "MineablePlasteel" };
            var agg = TerrainSurveyOps.AggregateRockAndOre(25, oreList);

            Assert.Equal(25, agg.RockCount);
            Assert.Equal(2, agg.Ore["MineableSteel"]);
            Assert.Equal(1, agg.Ore["MineableGold"]);
            Assert.Equal(1, agg.Ore["MineablePlasteel"]);
            Assert.Equal(3, agg.Ore.Count);
        }

        [Fact]
        public void IsOreDefName_IdentifiesStandardAndModdedOres()
        {
            Assert.True(TerrainSurveyOps.IsOreDefName("MineableSteel"));
            Assert.True(TerrainSurveyOps.IsOreDefName("MineableComponentsIndustrial"));
            Assert.True(TerrainSurveyOps.IsOreDefName("GoldOre"));
            Assert.True(TerrainSurveyOps.IsOreDefName("Iron_Ore_Vein"));
            Assert.True(TerrainSurveyOps.IsOreDefName("DeepCoreUranium"));

            Assert.False(TerrainSurveyOps.IsOreDefName("Granite"));
            Assert.False(TerrainSurveyOps.IsOreDefName("Sandstone"));
            Assert.False(TerrainSurveyOps.IsOreDefName("Soil"));
            Assert.False(TerrainSurveyOps.IsOreDefName(""));
            Assert.False(TerrainSurveyOps.IsOreDefName(null));
        }

        [Fact]
        public void FormatGeothermalVent_ProducesCorrectDistanceAndHint()
        {
            int cx = 100;
            int cz = 80;
            var vent = TerrainSurveyOps.FormatGeothermalVent(105, 83, cx, cz);

            Assert.Equal(105, vent.X);
            Assert.Equal(83, vent.Z);
            Assert.Equal(8, vent.Distance); // |105 - 100| + |83 - 80| = 5 + 3 = 8
            Assert.Equal("geothermal plant buildable at (105,83) — needs research GeothermalPower", vent.Hint);
        }

        [Fact]
        public void FormatGeothermalVents_SortsByDistanceAscending()
        {
            int cx = 50;
            int cz = 50;
            var vents = new List<(int x, int z)>
            {
                (60, 50), // dist: 10
                (51, 51), // dist: 2
                (55, 52)  // dist: 7
            };

            var formatted = TerrainSurveyOps.FormatGeothermalVents(vents, cx, cz);

            Assert.Equal(3, formatted.Count);
            Assert.Equal(2, formatted[0].Distance);
            Assert.Equal(51, formatted[0].X);
            Assert.Equal(7, formatted[1].Distance);
            Assert.Equal(10, formatted[2].Distance);
        }

        [Fact]
        public void ClassifyCell_FollowsExpectedPrecedence()
        {
            // Geyser takes highest precedence
            var ctGeyser = TerrainSurveyOps.ClassifyCell(
                isGeyser: true, isOre: true, isRock: true, isWater: true, isFloor: true,
                isImpassable: true, fertility: 1.0f, terrainDefName: "Soil");
            Assert.Equal(SurveyCellType.Geyser, ctGeyser);
            Assert.Equal('G', TerrainSurveyOps.ToChar(ctGeyser));

            // Ore takes precedence over rock/water
            var ctOre = TerrainSurveyOps.ClassifyCell(
                isGeyser: false, isOre: true, isRock: true, isWater: false, isFloor: false,
                isImpassable: false, fertility: 0f, terrainDefName: "MineableSteel");
            Assert.Equal(SurveyCellType.Ore, ctOre);
            Assert.Equal('O', TerrainSurveyOps.ToChar(ctOre));

            // Rock
            var ctRock = TerrainSurveyOps.ClassifyCell(
                isGeyser: false, isOre: false, isRock: true, isWater: false, isFloor: false,
                isImpassable: false, fertility: 0f, terrainDefName: "Granite");
            Assert.Equal(SurveyCellType.Rock, ctRock);
            Assert.Equal('R', TerrainSurveyOps.ToChar(ctRock));

            // Water
            var ctWater = TerrainSurveyOps.ClassifyCell(
                isGeyser: false, isOre: false, isRock: false, isWater: true, isFloor: false,
                isImpassable: false, fertility: 0f, terrainDefName: "WaterShallow");
            Assert.Equal(SurveyCellType.Water, ctWater);
            Assert.Equal('~', TerrainSurveyOps.ToChar(ctWater));

            // Floor
            var ctFloor = TerrainSurveyOps.ClassifyCell(
                isGeyser: false, isOre: false, isRock: false, isWater: false, isFloor: true,
                isImpassable: false, fertility: 0f, terrainDefName: "FloorWood");
            Assert.Equal(SurveyCellType.Floor, ctFloor);
            Assert.Equal('F', TerrainSurveyOps.ToChar(ctFloor));

            // Soil / fertile
            var ctSoil = TerrainSurveyOps.ClassifyCell(
                isGeyser: false, isOre: false, isRock: false, isWater: false, isFloor: false,
                isImpassable: false, fertility: 1.0f, terrainDefName: "Soil");
            Assert.Equal(SurveyCellType.SoilFertile, ctSoil);
            Assert.Equal(',', TerrainSurveyOps.ToChar(ctSoil));

            // Sand
            var ctSand = TerrainSurveyOps.ClassifyCell(
                isGeyser: false, isOre: false, isRock: false, isWater: false, isFloor: false,
                isImpassable: false, fertility: 0.1f, terrainDefName: "Sand");
            Assert.Equal(SurveyCellType.SandOpen, ctSand);
            Assert.Equal('.', TerrainSurveyOps.ToChar(ctSand));
        }

        [Fact]
        public void ComputeShare_HandlesEdgeCases()
        {
            Assert.Equal(0.0, TerrainSurveyOps.ComputeShare(0, 0));
            Assert.Equal(0.0, TerrainSurveyOps.ComputeShare(5, -1));
            Assert.Equal(0.5, TerrainSurveyOps.ComputeShare(5, 10));
            Assert.Equal(0.33, TerrainSurveyOps.ComputeShare(1, 3));
            Assert.Equal(1.0, TerrainSurveyOps.ComputeShare(10, 10));
        }
    }
}
