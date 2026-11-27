using RimAssistant.Tools;
using Xunit;

namespace RimAssistant.Tests
{
    public class CellMetricsOpsTests
    {
        [Fact]
        public void ZeroDistance_ReturnsZero()
        {
            Assert.Equal(0, CellMetricsOps.Chebyshev(0, 0, 0, 0));
            Assert.Equal(0, CellMetricsOps.Chebyshev(15, -42, 15, -42));
            Assert.Equal(0, CellMetricsOps.Manhattan(0, 0, 0, 0));
            Assert.Equal(0, CellMetricsOps.Manhattan(15, -42, 15, -42));
        }

        [Fact]
        public void Symmetry_HoldsForBothMetrics()
        {
            int ax = -3, az = 8, bx = 12, bz = -4;
            Assert.Equal(CellMetricsOps.Chebyshev(ax, az, bx, bz), CellMetricsOps.Chebyshev(bx, bz, ax, az));
            Assert.Equal(CellMetricsOps.Manhattan(ax, az, bx, bz), CellMetricsOps.Manhattan(bx, bz, ax, az));
        }

        [Fact]
        public void ControlPoints_ChebyshevAndManhattan()
        {
            // Point (0,0) to (3,4)
            // dx = 3, dz = 4
            // Chebyshev: max(3, 4) = 4
            // Manhattan: 3 + 4 = 7
            Assert.Equal(4, CellMetricsOps.Chebyshev(0, 0, 3, 4));
            Assert.Equal(7, CellMetricsOps.Manhattan(0, 0, 3, 4));

            // Point (10, 10) to (15, 12)
            // dx = 5, dz = 2
            // Chebyshev: max(5, 2) = 5
            // Manhattan: 5 + 2 = 7
            Assert.Equal(5, CellMetricsOps.Chebyshev(10, 10, 15, 12));
            Assert.Equal(7, CellMetricsOps.Manhattan(10, 10, 15, 12));
        }

        [Fact]
        public void NegativeCoordinates_HandledCorrectly()
        {
            // From (-5, -2) to (3, 4)
            // dx = |3 - (-5)| = 8, dz = |4 - (-2)| = 6
            // Chebyshev: max(8, 6) = 8
            // Manhattan: 8 + 6 = 14
            Assert.Equal(8, CellMetricsOps.Chebyshev(-5, -2, 3, 4));
            Assert.Equal(14, CellMetricsOps.Manhattan(-5, -2, 3, 4));

            // Both points in negative space: (-10, -20) to (-4, -13)
            // dx = |-4 - (-10)| = 6, dz = |-13 - (-20)| = 7
            // Chebyshev: max(6, 7) = 7
            // Manhattan: 6 + 7 = 13
            Assert.Equal(7, CellMetricsOps.Chebyshev(-10, -20, -4, -13));
            Assert.Equal(13, CellMetricsOps.Manhattan(-10, -20, -4, -13));
        }
    }
}
