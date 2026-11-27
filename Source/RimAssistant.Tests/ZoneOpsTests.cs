using System;
using System.Collections.Generic;
using RimAssistant.Tools;
using Xunit;

namespace RimAssistant.Tests
{
    /// <summary>
    /// Unit tests of the pure helper <see cref="ZoneOps"/> (linked into the net8 tests from ../Tools/ZoneOps.cs).
    /// They pin the vanilla RimWorld 1.6 invariants, the violation of which gave the P0 of 2026-11-06
    /// (delete_zone -> DeregisterZone without RemoveCell -> an endless storm of NullReferenceException
    /// in RimWorld.StoreUtility.TryFindBestBetterStorageFor / ListerHaulables / WorkGiver_HaulGeneral).
    /// </summary>
    public class ZoneOpsTests
    {
        private static List<(int X, int Z)> Rect(int minX, int minZ, int maxX, int maxZ)
        {
            var cells = new List<(int X, int Z)>();
            for (int x = minX; x <= maxX; x++)
            {
                for (int z = minZ; z <= maxZ; z++)
                {
                    cells.Add((x, z));
                }
            }
            return cells;
        }

        // ---------------- BuildZoneCellPlan ----------------

        [Fact]
        public void BuildZoneCellPlan_SkipsCellsAlreadyOwnedByOtherZone_VanillaZoneAtRule()
        {
            // vanilla RimWorld.Designator_ZoneAdd.DesignateMultiCell:
            //   unsetCells.RemoveAll((IntVec3 c) => base.Map.zoneManager.ZoneAt(c) != null);
            var rect = Rect(0, 0, 2, 1); // 6 cells
            var plan = ZoneOps.BuildZoneCellPlan(
                rect,
                zoneIncompatibleAt: null,
                ownedByOtherZoneAt: c => c.X == 1);

            Assert.Equal(2, plan.SkippedInOtherZone);
            Assert.Equal(0, plan.SkippedIncompatible);
            Assert.Equal(4, plan.Cells.Count);
            Assert.Null(plan.EmptyReason);
            foreach (var c in plan.Cells)
            {
                Assert.NotEqual(1, c.X);
            }
        }

        [Fact]
        public void BuildZoneCellPlan_PreservesInputOrder()
        {
            var rect = Rect(0, 0, 1, 2); // x-first traversal: (0,0)(0,1)(0,2)(1,0)(1,1)(1,2)
            var plan = ZoneOps.BuildZoneCellPlan(rect, null, null);

            Assert.Equal(rect, plan.Cells);
        }

        [Fact]
        public void BuildZoneCellPlan_OtherZoneCheckPrecedesIncompatibleCheck_EachCellCountedOnce()
        {
            // The cell falls into both categories: it is counted only as a "foreign zone",
            // otherwise area + skipped_incompatible + skipped_in_other_zone stop adding up to cells_total.
            var rect = Rect(0, 0, 1, 0); // 2 cells
            var plan = ZoneOps.BuildZoneCellPlan(
                rect,
                zoneIncompatibleAt: c => true,
                ownedByOtherZoneAt: c => c.X == 0);

            Assert.Equal(1, plan.SkippedInOtherZone);
            Assert.Equal(1, plan.SkippedIncompatible);
            Assert.Empty(plan.Cells);
            Assert.Equal(rect.Count, plan.Cells.Count + plan.SkippedIncompatible + plan.SkippedInOtherZone);
        }

        [Fact]
        public void BuildZoneCellPlan_CountsPlusCellsEqualInput()
        {
            var rect = Rect(0, 0, 3, 3); // 16 cells
            var plan = ZoneOps.BuildZoneCellPlan(
                rect,
                zoneIncompatibleAt: c => (c.X + c.Z) % 3 == 0,
                ownedByOtherZoneAt: c => c.X == 3);

            Assert.Equal(4, plan.SkippedInOtherZone);
            Assert.Equal(rect.Count, plan.Cells.Count + plan.SkippedIncompatible + plan.SkippedInOtherZone);
            Assert.NotEmpty(plan.Cells);
        }

        [Fact]
        public void BuildZoneCellPlan_NullPredicates_TreatedAsFalse()
        {
            var plan = ZoneOps.BuildZoneCellPlan(Rect(0, 0, 1, 1), null, null);

            Assert.Equal(4, plan.Cells.Count);
            Assert.Equal(0, plan.SkippedIncompatible);
            Assert.Equal(0, plan.SkippedInOtherZone);
            Assert.Null(plan.EmptyReason);
        }

        [Fact]
        public void BuildZoneCellPlan_NullRect_ReasonIsEmptyRect_AndCellsListNotNull()
        {
            var plan = ZoneOps.BuildZoneCellPlan(null, c => true, c => true);

            Assert.NotNull(plan.Cells);
            Assert.Empty(plan.Cells);
            Assert.Equal("empty_rect", plan.EmptyReason);
            Assert.Equal(0, plan.SkippedIncompatible);
            Assert.Equal(0, plan.SkippedInOtherZone);
        }

        [Fact]
        public void BuildZoneCellPlan_EmptyRect_ReasonIsEmptyRect()
        {
            var plan = ZoneOps.BuildZoneCellPlan(new List<(int X, int Z)>(), c => true, c => true);

            Assert.Empty(plan.Cells);
            Assert.Equal("empty_rect", plan.EmptyReason);
        }

        [Fact]
        public void BuildZoneCellPlan_AllIncompatible_ReasonIsIncompatible()
        {
            var plan = ZoneOps.BuildZoneCellPlan(Rect(0, 0, 1, 1), c => true, c => false);

            Assert.Empty(plan.Cells);
            Assert.Equal("incompatible", plan.EmptyReason);
        }

        [Fact]
        public void BuildZoneCellPlan_AllOwnedByOtherZones_ReasonIsInOtherZone()
        {
            var plan = ZoneOps.BuildZoneCellPlan(Rect(0, 0, 1, 1), c => false, c => true);

            Assert.Empty(plan.Cells);
            Assert.Equal(4, plan.SkippedInOtherZone);
            Assert.Equal("in_other_zone", plan.EmptyReason);
        }

        [Fact]
        public void BuildZoneCellPlan_MixedBothCategories_EmptyReasonPrefersIncompatible()
        {
            var plan = ZoneOps.BuildZoneCellPlan(Rect(0, 0, 1, 0), c => c.X == 0, c => c.X == 1);

            Assert.Empty(plan.Cells);
            Assert.Equal("incompatible", plan.EmptyReason);
        }

        // ---------------- DeleteDetachOrder ----------------

        [Theory]
        [InlineData(0)]
        [InlineData(-1)]
        [InlineData(-7)]
        public void DeleteDetachOrder_NonPositiveCount_ReturnsEmpty(int count)
        {
            Assert.Empty(ZoneOps.DeleteDetachOrder(count));
        }

        [Fact]
        public void DeleteDetachOrder_IsTailFirst_LikeVanillaZoneDelete()
        {
            // vanilla Verse.Zone.Delete(bool playSound):
            //   while (cells.Count > 0) { RemoveCell(cells[cells.Count - 1]); }
            Assert.Equal(new[] { 0 }, ZoneOps.DeleteDetachOrder(1));
            Assert.Equal(new[] { 3, 2, 1, 0 }, ZoneOps.DeleteDetachOrder(4));
        }

        [Fact]
        public void DeleteDetachOrder_SimulatingVanillaLoop_EmptiesTheCellList()
        {
            var cells = new List<string> { "a", "b", "c", "d", "e" };
            int[] detachOrder = ZoneOps.DeleteDetachOrder(cells.Count);
            var detached = new List<string>();

            // Each index is the "last remaining" one, so the removal order matches the vanilla
            // while (cells.Count > 0) RemoveCell(cells[cells.Count - 1]) and does not break from mutations.
            for (int i = 0; i < detachOrder.Length; i++)
            {
                Assert.Equal(cells.Count - 1, detachOrder[i]);
                detached.Add(cells[cells.Count - 1]);
                cells.RemoveAt(cells.Count - 1);
            }

            Assert.Empty(cells);
            Assert.Equal(new[] { "e", "d", "c", "b", "a" }, detached);
        }

        // ---------------- TeardownViolations ----------------

        [Fact]
        public void TeardownViolations_VanillaConsistentState_HasNoViolations()
        {
            var violations = ZoneOps.TeardownViolations(
                cellsLeftInZone: 0,
                stillRegisteredInZoneManager: false,
                stillHaulDestinationOnMap: false);

            Assert.Empty(violations);
        }

        [Fact]
        public void TeardownViolations_ReflectsP0BugState_CellsLeftAfterDeregisterZone()
        {
            // Literally the state after the old delete_zone: the zone is struck from allZones and from the
            // haul lists, but zone.cells stayed filled (and zoneGrid points at the dead zone).
            var violations = ZoneOps.TeardownViolations(
                cellsLeftInZone: 16,
                stillRegisteredInZoneManager: false,
                stillHaulDestinationOnMap: false);

            Assert.Single(violations);
            Assert.Equal("zone.cells still has 16 cells after delete", violations[0]);
        }

        [Fact]
        public void TeardownViolations_EveryStructureStillReferencingZone_IsReported()
        {
            var violations = ZoneOps.TeardownViolations(
                cellsLeftInZone: 4,
                stillRegisteredInZoneManager: true,
                stillHaulDestinationOnMap: true);

            Assert.Equal(3, violations.Count);
            Assert.Contains("zone.cells still has 4 cells after delete", violations);
            Assert.Contains("zone still registered in zoneManager.allZones", violations);
            Assert.Contains("zone still registered as map haul destination", violations);
        }

        [Fact]
        public void TeardownViolations_NegativeCellsLeft_IsStillViolation()
        {
            var violations = ZoneOps.TeardownViolations(-1, false, false);

            Assert.Single(violations);
            Assert.Contains("zone.cells still has -1 cells after delete", violations);
        }
    }
}
