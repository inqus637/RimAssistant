using System;
using System.Collections.Generic;
using RimAssistant.Tools;
using Xunit;

namespace RimAssistant.Tests
{
    public class ThreatOpsTests
    {
        [Fact]
        public void AverageCoord_CountZeroOrNegative_ReturnsNull()
        {
            Assert.Null(ThreatOps.AverageCoord(100, 0));
            Assert.Null(ThreatOps.AverageCoord(100, -5));
        }

        [Fact]
        public void AverageCoord_ValidCount_RoundsToNearest()
        {
            Assert.Equal(5, ThreatOps.AverageCoord(10, 2));
            Assert.Equal(3, ThreatOps.AverageCoord(10, 3));
            Assert.Equal(4, ThreatOps.AverageCoord(11, 3));
        }

        [Fact]
        public void AggregateLords_LordWithZeroSpawned_HasNullCoordinatesAndZeroPawns()
        {
            var lords = new List<LordSample>
            {
                new LordSample
                {
                    LordJob = "LordJob_AssaultColony",
                    OwnedCount = 7,
                    SpawnedCount = 0,
                    SumX = 0,
                    SumZ = 0
                }
            };

            var result = ThreatOps.AggregateLords(lords, 5);

            Assert.Single(result);
            var row = result[0];
            Assert.Equal("LordJob_AssaultColony", row.LordJob);
            Assert.Equal(0, row.Pawns);
            Assert.Equal(7, row.PawnsOwned);
            Assert.Null(row.X);
            Assert.Null(row.Z);
        }

        [Fact]
        public void AggregateLords_NormalLord_CalculatesAverageCoordinatesFromSpawned()
        {
            var lords = new List<LordSample>
            {
                new LordSample
                {
                    LordJob = "LordJob_DefendBase",
                    OwnedCount = 4,
                    SpawnedCount = 2,
                    SumX = 50, // 50 / 2 = 25
                    SumZ = 80  // 80 / 2 = 40
                }
            };

            var result = ThreatOps.AggregateLords(lords, 5);

            Assert.Single(result);
            var row = result[0];
            Assert.Equal("LordJob_DefendBase", row.LordJob);
            Assert.Equal(2, row.Pawns);
            Assert.Equal(4, row.PawnsOwned);
            Assert.Equal(25, row.X);
            Assert.Equal(40, row.Z);
        }

        [Fact]
        public void SumSpawnedAndSumOwned_Mixture_ReportsAccurateSums()
        {
            var lords = new List<LordSample>
            {
                new LordSample { LordJob = "JobA", OwnedCount = 10, SpawnedCount = 3 },
                new LordSample { LordJob = "JobB", OwnedCount = 5, SpawnedCount = 0 },
                new LordSample { LordJob = "JobC", OwnedCount = 8, SpawnedCount = 8 }
            };

            int spawned = ThreatOps.SumSpawned(lords);
            int owned = ThreatOps.SumOwned(lords);

            Assert.Equal(11, spawned);
            Assert.Equal(23, owned);
            Assert.NotEqual(spawned, owned);
        }

        [Fact]
        public void AggregateLords_SortsBySpawnedDesc_AndTiesByNameOrdinal()
        {
            var lords = new List<LordSample>
            {
                new LordSample { LordJob = "LordJob_Z", OwnedCount = 10, SpawnedCount = 3 },
                new LordSample { LordJob = "LordJob_A", OwnedCount = 5, SpawnedCount = 5 },
                new LordSample { LordJob = "LordJob_M2", OwnedCount = 4, SpawnedCount = 3 },
                new LordSample { LordJob = "LordJob_M1", OwnedCount = 4, SpawnedCount = 3 },
                new LordSample { LordJob = "LordJob_Top", OwnedCount = 12, SpawnedCount = 8 }
            };

            var result = ThreatOps.AggregateLords(lords, 10);

            Assert.Equal(5, result.Count);
            Assert.Equal("LordJob_Top", result[0].LordJob); // 8 spawned
            Assert.Equal("LordJob_A", result[1].LordJob);   // 5 spawned
            // Ties at 3 spawned: LordJob_M1, LordJob_M2, LordJob_Z (ordinal)
            Assert.Equal("LordJob_M1", result[2].LordJob);
            Assert.Equal("LordJob_M2", result[3].LordJob);
            Assert.Equal("LordJob_Z", result[4].LordJob);
        }

        [Fact]
        public void AggregateLords_EnforcesLimit()
        {
            var lords = new List<LordSample>
            {
                new LordSample { LordJob = "Job1", SpawnedCount = 10 },
                new LordSample { LordJob = "Job2", SpawnedCount = 8 },
                new LordSample { LordJob = "Job3", SpawnedCount = 6 },
                new LordSample { LordJob = "Job4", SpawnedCount = 4 }
            };

            var result = ThreatOps.AggregateLords(lords, 2);

            Assert.Equal(2, result.Count);
            Assert.Equal("Job1", result[0].LordJob);
            Assert.Equal("Job2", result[1].LordJob);
        }

        [Fact]
        public void NullOrEmptyInputs_HandledSafely()
        {
            Assert.Equal(0, ThreatOps.SumSpawned(null));
            Assert.Equal(0, ThreatOps.SumOwned(null));
            Assert.Empty(ThreatOps.AggregateLords(null, 5));
            Assert.Empty(ThreatOps.AggregateLords(new List<LordSample>(), 5));
            Assert.Empty(ThreatOps.AggregateLords(new List<LordSample> { new LordSample { SpawnedCount = 1 } }, 0));
            Assert.Empty(ThreatOps.AggregateLords(new List<LordSample> { new LordSample { SpawnedCount = 1 } }, -1));
        }
    }
}
