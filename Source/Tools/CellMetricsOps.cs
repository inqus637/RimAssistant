using System;

namespace RimAssistant.Tools
{
    /// <summary>
    /// Pure BCL helper for spatial grid distance metrics.
    /// Completely decoupled from RimWorld/Verse for net8 testability.
    /// </summary>
    public static class CellMetricsOps
    {
        /// <summary>
        /// Calculates Chebyshev (chessboard / L-infinity) distance between (ax, az) and (bx, bz):
        /// max(|ax - bx|, |az - bz|). Represents minimum king moves on an 8-connected grid.
        /// </summary>
        public static int Chebyshev(int ax, int az, int bx, int bz)
        {
            return Math.Max(Math.Abs(ax - bx), Math.Abs(az - bz));
        }

        /// <summary>
        /// Calculates Manhattan (taxicab / L1) distance between (ax, az) and (bx, bz):
        /// |ax - bx| + |az - bz|. Represents minimum moves on a 4-connected grid.
        /// </summary>
        public static int Manhattan(int ax, int az, int bx, int bz)
        {
            return Math.Abs(ax - bx) + Math.Abs(az - bz);
        }
    }
}
