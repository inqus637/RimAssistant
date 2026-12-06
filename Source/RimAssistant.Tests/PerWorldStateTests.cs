using System;
using System.Collections.Generic;
using RimAssistant.Core;
using Xunit;

namespace RimAssistant.Tests
{
    /// <summary>
    /// Unit tests of the pure (BCL-only) per-world state registry <see cref="PerWorldState"/>.
    /// Cover the P1-bug (live-run 2026-11-06): the diff of <c>get_colony_alerts</c>
    /// ("against the previous call") survived a world change — after
    /// <c>POST /api/v1/dev/start_colony</c> the first call gave <c>first_call: false</c> and
    /// phantom-<c>resolved</c> from the previous world
    /// (<c>resolved: ["Alert_NeedWarmClothes:690"]</c>).
    /// Absolute values of <c>Generation</c> are not pinned: the tests run sequentially
    /// (<c>DisableTestParallelization</c>), but the generation number is a relative counter of transitions.
    /// </summary>
    public class PerWorldStateTests
    {
        private sealed class CountingOwner : IPerWorldState
        {
            public int Resets;
            public void ResetWorldState() { Resets++; }
        }

        private sealed class ThrowingOwner : IPerWorldState
        {
            // The registry is global and the tests run sequentially: throw only while the
            // flag is on, so this test does not poison ResetAll() for the neighbors.
            public bool Throw;
            public void ResetWorldState()
            {
                if (Throw)
                {
                    throw new InvalidOperationException("boom");
                }
            }
        }

        [Fact]
        public void ResetAll_Inkrementiruet_Generation_Rovno_Odin_Raz()
        {
            int before = PerWorldState.Generation;
            PerWorldState.ResetAll();
            Assert.Equal(before + 1, PerWorldState.Generation);

            PerWorldState.ResetAll();
            PerWorldState.ResetAll();
            Assert.Equal(before + 3, PerWorldState.Generation);
        }

        [Fact]
        public void Register_Null_Argumenty_Eto_NoOp_Bez_Isklyuchenij()
        {
            int before = PerWorldState.Generation;
            PerWorldState.Register((IPerWorldState)null);
            PerWorldState.Register(null, () => { });
            PerWorldState.Register("   ", () => { });
            PerWorldState.Register("PerWorldStateTests_NullAction", (Action)null);
            IReadOnlyList<string> failures = PerWorldState.ResetAll();

            Assert.Empty(failures);
            Assert.Equal(before + 1, PerWorldState.Generation);
        }

        [Fact]
        public void Register_Togo_Zhe_Ownera_Po_Ssylke_Dedupliruetsa()
        {
            var owner = new CountingOwner();
            PerWorldState.Register(owner);
            PerWorldState.Register(owner); // deduplication by reference
            Assert.Equal(0, owner.Resets);

            Assert.Empty(PerWorldState.ResetAll());
            Assert.Equal(1, owner.Resets);
        }

        [Fact]
        public void Register_Povtornogo_Imeni_Ignoriruetsa_Bez_Dublej()
        {
            int[] calls = new int[1];
            PerWorldState.Register("PerWorldStateTests_DedupName", () => calls[0]++);
            PerWorldState.Register("PerWorldStateTests_DedupName", () => calls[0] += 100);

            Assert.Empty(PerWorldState.ResetAll());
            Assert.Equal(1, calls[0]);
        }

        [Fact]
        public void Throwing_Owner_Ne_Blokiruet_Ostalnyh_i_Vozvrashchaet_Imya()
        {
            var good = new CountingOwner();
            PerWorldState.Register("PerWorldStateTests_GoodAfterThrow", good);
            var bad = new ThrowingOwner { Throw = true };
            PerWorldState.Register(bad);

            IReadOnlyList<string> failures = PerWorldState.ResetAll();
            bad.Throw = false;

            Assert.NotEmpty(failures);
            Assert.Contains("ThrowingOwner", failures);
            // a foreign exception did not cancel the rest of the resets and did not break the epoch
            Assert.Equal(1, good.Resets);

            // after the failure the registry stays working: the repeated transition is clean
            Assert.Empty(PerWorldState.ResetAll());
            Assert.Equal(2, good.Resets);
        }

        [Fact]
        public void IsFirstCall_posle_Smeny_Mira_Daet_True()
        {
            int stored = PerWorldState.Generation;
            Assert.False(PerWorldState.IsFirstCall(stored));

            PerWorldState.ResetAll();

            Assert.True(PerWorldState.IsFirstCall(stored));
            Assert.False(PerWorldState.IsFirstCall(PerWorldState.Generation));
        }

        [Fact]
        public void IsFirstCall_Pokolenie_MinusOdin_Vsegda_FirstCall()
        {
            Assert.True(PerWorldState.IsFirstCall(-1));
        }

        [Fact]
        public void Resolved_Null_Previous_Daet_Pustoj_Spisok()
        {
            var current = new HashSet<string>(StringComparer.Ordinal) { "Alert_A:1" };

            Assert.Empty(PerWorldState.Resolved(null, current));
            Assert.Empty(PerWorldState.Resolved(null, null));
        }

        [Fact]
        public void Resolved_Daet_Klychi_Previous_Kotoryh_Net_v_Current()
        {
            var previous = new HashSet<string>(StringComparer.Ordinal)
            {
                "Alert_NeedWarmClothes:690",
                "Alert_LowFood",
                "Alert_Pollution",
            };
            var current = new HashSet<string>(StringComparer.Ordinal)
            {
                "Alert_LowFood",
                "Alert_NewThreat:12",
            };

            List<string> resolved = PerWorldState.Resolved(previous, current);

            Assert.Equal(new[] { "Alert_NeedWarmClothes:690", "Alert_Pollution" }, resolved);
        }

        [Fact]
        public void Resolved_Null_Current_Kak_Pustoe_Mnozestvo()
        {
            var previous = new HashSet<string>(StringComparer.Ordinal) { "Alert_A", "Alert_B" };

            List<string> resolved = PerWorldState.Resolved(previous, null);

            Assert.Equal(new[] { "Alert_A", "Alert_B" }, resolved);
        }

        [Fact]
        public void Resolved_Sravnivaet_Ordinal_Registr_Znachimsya()
        {
            var previous = new HashSet<string>(StringComparer.Ordinal) { "Alert_NeedWarmClothes:690" };
            var current = new HashSet<string>(StringComparer.Ordinal) { "alert_needwarmclothes:690" };

            List<string> resolved = PerWorldState.Resolved(previous, current);

            Assert.Equal(new[] { "Alert_NeedWarmClothes:690" }, resolved);
        }

        [Fact]
        public void Scenarij_Dva_Mira_Posle_Perehoda_Net_Phantom_Resolved()
        {
            // World A: the tool recorded the alerts snapshot and the generation of world A.
            var worldAKeys = new HashSet<string>(StringComparer.Ordinal) { "Alert_NeedWarmClothes:690" };
            int worldAGeneration = PerWorldState.Generation;
            Assert.False(PerWorldState.IsFirstCall(worldAGeneration));

            // World change (StartedNewGame/LoadedGame -> PerWorldState.ResetAll).
            IReadOnlyList<string> failures = PerWorldState.ResetAll();
            Assert.Empty(failures);

            // First call in world B: the snapshot of world A is stale.
            bool firstCall = worldAKeys == null || PerWorldState.IsFirstCall(worldAGeneration);
            Assert.True(firstCall);

            List<string> currentB = new List<string> { "Alert_ColdSnap" };
            List<string> resolved = firstCall
                ? new List<string>()
                : PerWorldState.Resolved(worldAKeys, new HashSet<string>(currentB, StringComparer.Ordinal));

            Assert.Empty(resolved);
        }
    }
}
