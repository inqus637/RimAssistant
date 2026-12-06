using System.Collections.Generic;
using RimAssistant.Tools;
using Xunit;

namespace RimAssistant.Tests
{
    /// <summary>
    /// Tests of protection against 32-bit integer overflow in zone analysis <see cref="ZoneAnalysisOps.Analyze(ZoneAnalysisInput)"/>.
    /// Pins audit item 6: the CellsTotal and CellsUncovered properties moved to 64-bit <see cref="long"/>,
    /// preventing a false zeroing of CellsUncovered on large rectangles (when int overflowed to a negative number,
    /// leading to the agent's false conclusion "everything is covered with stockpiles").
    /// </summary>
    public class ZoneAnalysisOverflowTests
    {
        /// <summary>
        /// Item 6: Rectangle (0,0)..(50000,50000) gives area (50001 * 50001) = 2500100001 cells.
        /// In int32 this value equals -1794867295, which made Math.Max(0, CellsTotal - covered) give 0.
        /// With long: CellsTotal == 2500100001L, CellsUncovered == CellsTotal (NOT 0) and CellsTotal > 0.
        /// </summary>
        [Fact]
        public void ZoneAnalysis_Long_Overflow_CellsTotal_I_CellsUncovered_Ne_Obnuljayutsya()
        {
            var input = new ZoneAnalysisInput
            {
                X1 = 0,
                Z1 = 0,
                X2 = 50000,
                Z2 = 50000,
                StockpileCells = null
            };

            ZoneAnalysisResult result = ZoneAnalysisOps.Analyze(input);

            Assert.Equal(2500100001L, result.CellsTotal);
            Assert.Equal(2500100001L, result.CellsUncovered);
            Assert.Equal(result.CellsTotal, result.CellsUncovered);
            Assert.NotEqual(0L, result.CellsUncovered);
            Assert.True(result.CellsTotal > 0L);
            Assert.Equal(0, result.CellsCoveredByStockpile);
        }

        /// <summary>
        /// Item 6: Partial stockpile coverage on a giant rectangle:
        /// A stockpile of 2 cells decreases CellsUncovered by exactly 2 without overflow.
        /// </summary>
        [Fact]
        public void ZoneAnalysis_Long_Overflow_S_Pokrytiem_Sklada()
        {
            var input = new ZoneAnalysisInput
            {
                X1 = 0,
                Z1 = 0,
                X2 = 50000,
                Z2 = 50000,
                StockpileCells = new List<IntVec>
                {
                    new IntVec(10, 10),
                    new IntVec(20, 20)
                }
            };

            ZoneAnalysisResult result = ZoneAnalysisOps.Analyze(input);

            Assert.Equal(2500100001L, result.CellsTotal);
            Assert.Equal(2, result.CellsCoveredByStockpile);
            Assert.Equal(2500099999L, result.CellsUncovered);
            Assert.True(result.CellsUncovered > 0L);
        }
    }
}
