using System;
using System.Collections.Generic;
using System.Linq;

namespace RimAssistant.Tools
{
    /// <summary>
    /// Sample data for a lord (hostile group) for threat summary calculations.
    /// Pure BCL, no Verse/RimWorld dependencies.
    /// </summary>
    public sealed class LordSample
    {
        public string LordJob;
        public int OwnedCount;
        public int SpawnedCount;
        public long SumX;
        public long SumZ;
    }

    /// <summary>
    /// Formatted aggregation row for a lord in threat summary.
    /// </summary>
    public sealed class LordRow
    {
        public string LordJob;
        public int Pawns;
        public int PawnsOwned;
        public int? X;
        public int? Z;
    }

    /// <summary>
    /// Pure BCL helper for aggregating hostile lord threat metrics.
    /// </summary>
    public static class ThreatOps
    {
        /// <summary>
        /// Calculates the average coordinate, returning null if count is &lt;= 0,
        /// or rounded to the nearest integer.
        /// </summary>
        public static int? AverageCoord(long sum, int count)
        {
            if (count <= 0)
            {
                return null;
            }
            return (int)Math.Round((double)sum / count, MidpointRounding.AwayFromZero);
        }

        /// <summary>
        /// Calculates the total number of spawned pawns across all lords.
        /// </summary>
        public static int SumSpawned(IEnumerable<LordSample> lords)
        {
            if (lords == null) return 0;
            return lords.Where(l => l != null).Sum(l => l.SpawnedCount);
        }

        /// <summary>
        /// Calculates the total number of owned pawns across all lords.
        /// </summary>
        public static int SumOwned(IEnumerable<LordSample> lords)
        {
            if (lords == null) return 0;
            return lords.Where(l => l != null).Sum(l => l.OwnedCount);
        }

        /// <summary>
        /// Aggregates hostile lords: sorted by SpawnedCount DESC (ties: LordJob ORDINAL ASC),
        /// limited to at most <paramref name="limit"/> entries.
        /// </summary>
        public static List<LordRow> AggregateLords(IEnumerable<LordSample> lords, int limit)
        {
            if (lords == null || limit <= 0)
            {
                return new List<LordRow>();
            }

            return lords
                .Where(l => l != null)
                .OrderByDescending(l => l.SpawnedCount)
                .ThenBy(l => l.LordJob ?? string.Empty, StringComparer.Ordinal)
                .Take(limit)
                .Select(l => new LordRow
                {
                    LordJob = l.LordJob ?? string.Empty,
                    Pawns = l.SpawnedCount,
                    PawnsOwned = l.OwnedCount,
                    X = AverageCoord(l.SumX, l.SpawnedCount),
                    Z = AverageCoord(l.SumZ, l.SpawnedCount)
                })
                .ToList();
        }
    }
}
