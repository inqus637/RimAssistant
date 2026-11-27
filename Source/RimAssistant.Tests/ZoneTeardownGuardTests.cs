using System;
using System.Collections.Generic;
using System.IO;
using Xunit;

namespace RimAssistant.Tests
{
    /// <summary>
    /// Source-gate/ratchet against the P0-bug of 2026-11-06: <c>delete_zone</c> called
    /// <c>map.zoneManager.DeregisterZone(zone)</c> directly, bypassing <c>Zone.RemoveCell</c>.
    /// Per the RimWorld 1.6 decompilation (<c>Verse.ZoneManager.DeregisterZone</c>) this call only does
    /// <c>allZones.Remove(z); z.PostDeregister();</c> (+ selection reset) and does NOT clean <c>zoneGrid</c> —
    /// that is done exclusively by <c>Verse.Zone.RemoveCell</c> via <c>zoneManager.ClearZoneGridCell(c)</c>.
    /// Live result: <c>map.zoneGrid</c> points at a dead zone, <c>zone.cells</c> is filled,
    /// and vanilla <c>RimWorld.StoreUtility.TryFindBestBetterStorageFor</c>
    /// (<c>foundCell2.GetSlotGroup(map).Settings.Priority</c>) falls into an endless
    /// NullReferenceException in <c>ListerHaulables</c>/<c>WorkGiver_HaulGeneral</c>.
    ///
    /// The tests are static (the game is not launched), following <see cref="MainThreadRectGuardTests"/>
    /// and <see cref="AuditToolArgsIntOrGateTests"/>.
    /// </summary>
    public class ZoneTeardownGuardTests
    {
        private static readonly string RepoDir = FindRepoDir();
        private static readonly string SourceDir = Path.Combine(RepoDir, "Source");
        private static readonly string ToolsDir = Path.Combine(SourceDir, "Tools");

        /// <summary>
        /// Ratchet: files allowed to call <c>.DeregisterZone(</c>.
        /// The only correct zone-deletion path is <c>Zone.Delete(playSound: false)</c>
        /// inside ZoneTeardown; the list must stay empty.
        /// </summary>
        private static readonly string[] DeregisterZoneAllowList = new string[0];

        private static string FindRepoDir()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (Directory.Exists(Path.Combine(dir.FullName, "Source")) &&
                    Directory.Exists(Path.Combine(dir.FullName, "Defs")))
                {
                    return dir.FullName;
                }
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException("Repo directory not found from " + AppContext.BaseDirectory);
        }

        private static string ToolPath(string fileName)
        {
            string path = Path.Combine(ToolsDir, fileName);
            Assert.True(File.Exists(path), $"Tool file must exist: {path}");
            return path;
        }

        private static string ReadToolSource(string fileName)
        {
            return File.ReadAllText(ToolPath(fileName));
        }

        /// <summary>
        /// All production files Source/** (except RimAssistant.Tests/**, bin/, obj/).
        /// </summary>
        private static IEnumerable<string> ProdSourceFiles()
        {
            string testsDir = Path.GetFullPath(Path.Combine(SourceDir, "RimAssistant.Tests"));
            foreach (var file in Directory.GetFiles(SourceDir, "*.cs", SearchOption.AllDirectories))
            {
                string full = Path.GetFullPath(file);
                if (full.StartsWith(testsDir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                if (full.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) ||
                    full.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar))
                {
                    continue;
                }
                yield return full;
            }
        }

        /// <summary>
        /// File lines without comments — so the ban catches real calls,
        /// and not a mention of the defect in an explanation.
        /// </summary>
        private static IEnumerable<string> CodeLines(string path)
        {
            foreach (var raw in File.ReadAllLines(path))
            {
                string line = raw.Trim();
                if (line.StartsWith("//", StringComparison.Ordinal) ||
                    line.StartsWith("*", StringComparison.Ordinal) ||
                    line.StartsWith("/*", StringComparison.Ordinal))
                {
                    continue;
                }
                int commentIdx = line.IndexOf("//", StringComparison.Ordinal);
                yield return commentIdx >= 0 ? line.Substring(0, commentIdx) : line;
            }
        }

        /// <summary>
        /// File text without comments — for the "this call is not here" checks.
        /// </summary>
        private static string CodeOnly(string path)
        {
            return string.Join("\n", CodeLines(path));
        }

        private static void AssertNoCall(string path, string call)
        {
            Assert.DoesNotContain(call, CodeOnly(path));
        }

        /// <summary>
        /// Ratchet #1 (main): no production file calls <c>.DeregisterZone(</c>.
        /// </summary>
        [Fact]
        public void Prod_Ni_Odnogo_Pryamogo_Vyzova_DeregisterZone()
        {
            var offenders = new List<string>();
            foreach (var file in ProdSourceFiles())
            {
                if (Array.IndexOf(DeregisterZoneAllowList, Path.GetFileName(file)) >= 0)
                {
                    continue;
                }
                foreach (var line in CodeLines(file))
                {
                    if (line.Contains(".DeregisterZone("))
                    {
                        offenders.Add(Path.GetFileName(file) + ": " + line.Trim());
                    }
                }
            }

            Assert.Empty(offenders);
        }

        /// <summary>
        /// Ratchet #2: deletion goes through vanilla <c>Zone.Delete(playSound: false)</c> in ZoneTeardown;
        /// the insurance is per-cell <c>RemoveCell</c>; an invariant violation is logged, not thrown.
        /// </summary>
        [Fact]
        public void ZoneTeardown_Ispolzuetsya_Vanilla_Delete_Bez_DeregisterZone()
        {
            string content = ReadToolSource("ZoneTeardown.cs");

            Assert.Contains("Delete(playSound: false)", content);
            AssertNoCall(ToolPath("ZoneTeardown.cs"), ".DeregisterZone(");
            Assert.Contains("RemoveCell(", content);
            Assert.Contains("ZoneOps.DeleteDetachOrder(", content);
            Assert.Contains("TeardownViolations(", content);
            Assert.Contains("Log.Warning", content);
            // the read-back of the vanilla grids state must exist
            Assert.Contains("ZoneAt(", content);
            Assert.Contains("SlotGroupAt(", content);
            Assert.Contains("AllHaulDestinationsListForReading", content);
        }

        /// <summary>
        /// delete_zone must go through ZoneTeardown and return the grids read-back
        /// (new contract fields; the old zone_id/deleted/label are kept).
        /// </summary>
        [Fact]
        public void DeleteZoneTool_Cherez_ZoneTeardown_I_Daet_ReadBack_Gridov()
        {
            string content = ReadToolSource("DeleteZoneTool.cs");

            Assert.Contains("ZoneTeardown.DeleteZone(", content);
            AssertNoCall(ToolPath("DeleteZoneTool.cs"), ".DeregisterZone(");
            Assert.Contains("zone_id", content);
            Assert.Contains("deleted = true", content);
            Assert.Contains("cells_removed", content);
            Assert.Contains("grid_cleared", content);
            Assert.Contains("slot_grid_cleared", content);
            Assert.Contains("haul_destination_removed", content);
            Assert.Contains("teardown_ok", content);
        }

        /// <summary>
        /// Zone-creation tools must remove cells already belonging to other zones
        /// (vanilla: <c>unsetCells.RemoveAll(c => Map.zoneManager.ZoneAt(c) != null)</c>), otherwise
        /// <c>HaulDestinationManager.SetCellFor</c> overwrites a foreign groupGrid
        /// ("overwriting slot group square"), and deleting one of the zones zeroes the grid of the living one.
        /// </summary>
        [Theory]
        [InlineData("CreateStockpileTool.cs")]
        [InlineData("CreateFarmPlotTool.cs")]
        public void CreateZoneTools_Filtruyut_Kletki_Drugih_Zon(string fileName)
        {
            string content = ReadToolSource(fileName);

            Assert.Contains("ZoneOps.BuildZoneCellPlan(", content);
            Assert.Contains("ZoneAt(", content);
            Assert.Contains("skipped_in_other_zone", content);
            AssertNoCall(ToolPath(fileName), ".DeregisterZone(");
            // cells are added only from the plan
            Assert.Contains("plan.Cells", content);
            // the zone is registered BEFORE the cells are added (vanilla Designator_ZoneAdd),
            // and the cells — only through AddCell (zoneGrid + MapMeshDirty + Notify_AddedCell)
            int registerIdx = content.IndexOf("RegisterZone(", StringComparison.Ordinal);
            int addCellIdx = content.IndexOf(".AddCell(", StringComparison.Ordinal);
            Assert.True(registerIdx >= 0, fileName + " must call RegisterZone");
            Assert.True(addCellIdx >= 0, fileName + " must call AddCell");
            Assert.True(registerIdx < addCellIdx, fileName + ": RegisterZone must precede AddCell (vanilla order)");
            // a plan emptied by the overlap must refuse honestly
            Assert.Contains("zone_overlap", content);
        }

        /// <summary>
        /// create_stockpile must finish the creation with vanilla
        /// <c>slotGroup.RemoveHaulDesignationOnStoredThings()</c>
        /// (the end of RimWorld.Designator_ZoneAdd.DesignateMultiCell).
        /// </summary>
        [Fact]
        public void CreateStockpileTool_Zakonicaet_Create_Vanilla_RemoveHaulDesignation()
        {
            string content = ReadToolSource("CreateStockpileTool.cs");
            Assert.Contains("slotGroup.RemoveHaulDesignationOnStoredThings()", content);
        }

        /// <summary>
        /// Landmines: bypasses around AddCell/RemoveCell/ZoneTeardown are forbidden.
        /// </summary>
        [Theory]
        [InlineData(".cells.Add(")]
        [InlineData(".cells.Remove(")]
        [InlineData("AllZones.Add(")]
        [InlineData("AddZoneGridCell(")]
        [InlineData("ClearZoneGridCell(")]
        [InlineData("SetCellFor(")]
        [InlineData("ClearCellFor(")]
        [InlineData("RemoveHaulDestination(")]
        [InlineData("AddHaulDestination(")]
        public void Prod_Zapreshcheny_Pryamye_Pravki_ZoneCellBookkeeping(string banned)
        {
            foreach (var file in ProdSourceFiles())
            {
                string fileName = Path.GetFileName(file);
                if (string.Equals(fileName, "ZoneTeardown.cs", StringComparison.OrdinalIgnoreCase))
                {
                    continue; // the only file that fixes the zone accounting
                }
                foreach (var line in CodeLines(file))
                {
                    Assert.False(line.Contains(banned),
                        $"{fileName} must not touch zone/haul bookkeeping directly ('{banned}'); use Zone.AddCell / Zone.RemoveCell / ZoneTeardown.");
                }
            }
        }

        /// <summary>
        /// The clean ZoneOps helper must stay BCL-only (otherwise it will not link into the net8 tests).
        /// </summary>
        [Fact]
        public void ZoneOps_Chistyj_Helper_Bez_Verse()
        {
            string path = Path.Combine(ToolsDir, "ZoneOps.cs");
            Assert.True(File.Exists(path), "ZoneOps.cs must exist at " + path);
            string content = File.ReadAllText(path);

            Assert.DoesNotContain("using Verse", content);
            Assert.DoesNotContain("using RimWorld", content);
            Assert.DoesNotContain("UnityEngine", content);
            Assert.Contains("public static ZoneCellPlan BuildZoneCellPlan(", content);
            Assert.Contains("public static int[] DeleteDetachOrder(", content);
            Assert.Contains("public static IReadOnlyList<string> TeardownViolations(", content);
        }

        /// <summary>
        /// ZoneOps is connected to the test csproj — otherwise the unit tests for it do not build.
        /// </summary>
        [Fact]
        public void ZoneOps_Prilinkovan_K_Testovomu_Csproj()
        {
            string csproj = Path.Combine(SourceDir, "RimAssistant.Tests", "RimAssistant.Tests.csproj");
            Assert.True(File.Exists(csproj), "test csproj must exist at " + csproj);
            string content = File.ReadAllText(csproj);
            Assert.Contains("../Tools/ZoneOps.cs", content);
        }

        /// <summary>
        /// Tools that only read about zones must not mutate zones
        /// (insurance against the same class of error returning somewhere else).
        /// </summary>
        [Theory]
        [InlineData("UpdateStockpileTool.cs")]
        [InlineData("HaulItemsTool.cs")]
        public void ReadOnly_ZoneTools_Ne_Mutiruyut_Zony(string fileName)
        {
            string content = ReadToolSource(fileName);

            AssertNoCall(ToolPath(fileName), ".DeregisterZone(");
            Assert.DoesNotContain(".AddCell(", content);
            Assert.DoesNotContain(".RemoveCell(", content);
            Assert.DoesNotContain("RegisterZone(", content);
            Assert.DoesNotContain("Delete(playSound", content);
        }
    }
}
