using System;
using System.IO;
using Newtonsoft.Json.Linq;
using RimAssistant.Tools;
using Xunit;

namespace RimAssistant.Tests
{
    /// <summary>
    /// Unit tests of the pure BCL rect validator <see cref="ToolArgs.TryGetValidatedRect(JObject, int, int, int, RectOverLimitMode, out RectRead, out string)"/>
    /// and the related helpers (<see cref="ToolArgs.AreaCells"/>, <see cref="ToolArgs.HasRectKeys"/>).
    /// Pins the requirements of audit item 5 (rect validation, preventing main-thread hangs from giant or invalid coordinates).
    /// </summary>
    public class RectReadValidatorTests
    {
        private static string FindRepoDir()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (Directory.Exists(Path.Combine(dir.FullName, "Source")) &&
                    Directory.Exists(Path.Combine(dir.FullName, "Templates")))
                {
                    return dir.FullName;
                }
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException("Repo directory not found from " + AppContext.BaseDirectory);
        }

        /// <summary>
        /// Item 5: Clamping coordinates to the physical map bounds [0..mapWidth-1, 0..mapHeight-1].
        /// A rectangle (-10,-10)..(500,500) on a 50x50 map is truncated to (0,0)..(49,49) with ClampedToMap = true.
        /// </summary>
        [Fact]
        public void RectRead_Klamp_K_Granicam_Karty()
        {
            bool success = ToolArgs.TryGetValidatedRect(-10, -10, 500, 500, mapWidth: 50, mapHeight: 50, maxCells: 0,
                RectOverLimitMode.Truncate, out RectRead rect, out string error);

            Assert.True(success, $"Validation failed unexpectedly: {error}");
            Assert.Null(error);
            Assert.NotNull(rect);
            Assert.Equal(0, rect.MinX);
            Assert.Equal(0, rect.MinZ);
            Assert.Equal(49, rect.MaxX);
            Assert.Equal(49, rect.MaxZ);
            Assert.True(rect.ClampedToMap);
            Assert.False(rect.ClampedByCellLimit);
            Assert.Equal(2500L, rect.CellsTotal);
        }

        /// <summary>
        /// Item 5: A rectangle entirely outside the map is rejected with an error.
        /// </summary>
        [Theory]
        [InlineData(100, 100, 200, 200)]   // Past the right/top edge
        [InlineData(-200, -200, -10, -10)] // Past the left/bottom edge
        [InlineData(50, 0, 60, 40)]        // MinX >= mapWidth
        [InlineData(0, 50, 40, 60)]        // MinZ >= mapHeight
        public void RectRead_Tselikom_Vne_Karty_Vozvrashchaet_False(int x1, int z1, int x2, int z2)
        {
            bool success = ToolArgs.TryGetValidatedRect(x1, z1, x2, z2, mapWidth: 50, mapHeight: 50, maxCells: 1600,
                RectOverLimitMode.Truncate, out RectRead rect, out string error);

            Assert.False(success);
            Assert.NotNull(error);
            Assert.Contains("outside the map", error);
            Assert.Null(rect);
        }

        /// <summary>
        /// Item 5: Deterministic truncation by maxCells while preserving the minimum corner (MinX, MinZ).
        /// For (0,0)..(99,99) (width 100, height 100, 10000 cells) with maxCells=1600:
        /// newHeight = max(1, 1600 / 100) = 16, newWidth = min(100, 1600) = 100 -> bounds (0,0)..(99,15), exactly 1600 cells.
        /// </summary>
        [Fact]
        public void RectRead_Usecenie_Po_MaxCells_Tochnye_Granitsy()
        {
            bool success = ToolArgs.TryGetValidatedRect(0, 0, 99, 99, mapWidth: 200, mapHeight: 200, maxCells: 1600,
                RectOverLimitMode.Truncate, out RectRead rect, out string error);

            Assert.True(success, $"Validation failed: {error}");
            Assert.Null(error);
            Assert.NotNull(rect);

            // Exact deterministic bounds
            Assert.Equal(0, rect.MinX);
            Assert.Equal(0, rect.MinZ);
            Assert.Equal(99, rect.MaxX);
            Assert.Equal(15, rect.MaxZ);
            Assert.Equal(1600L, rect.CellsTotal);
            Assert.True(rect.CellsTotal <= 1600L);
            Assert.True(rect.ClampedByCellLimit);
            Assert.False(rect.ClampedToMap);
        }

        /// <summary>
        /// Item 5: Determinism: a repeated call with identical input data
        /// yields identical coordinates, area and clamp flags.
        /// </summary>
        [Fact]
        public void RectRead_Determinirovannost_Identichnye_Granitsy()
        {
            var args = new JObject
            {
                ["rect"] = new JObject
                {
                    ["x1"] = 10,
                    ["z1"] = 20,
                    ["x2"] = 109,
                    ["z2"] = 119
                }
            };

            bool first = ToolArgs.TryGetValidatedRect(args, mapWidth: 300, mapHeight: 300, maxCells: 1600,
                RectOverLimitMode.Truncate, out RectRead rect1, out string err1);
            bool second = ToolArgs.TryGetValidatedRect(args, mapWidth: 300, mapHeight: 300, maxCells: 1600,
                RectOverLimitMode.Truncate, out RectRead rect2, out string err2);

            Assert.True(first);
            Assert.True(second);
            Assert.Null(err1);
            Assert.Null(err2);
            Assert.Equal(rect1.MinX, rect2.MinX);
            Assert.Equal(rect1.MinZ, rect2.MinZ);
            Assert.Equal(rect1.MaxX, rect2.MaxX);
            Assert.Equal(rect1.MaxZ, rect2.MaxZ);
            Assert.Equal(rect1.CellsTotal, rect2.CellsTotal);
            Assert.Equal(rect1.ClampedToMap, rect2.ClampedToMap);
            Assert.Equal(rect1.ClampedByCellLimit, rect2.ClampedByCellLimit);
        }

        /// <summary>
        /// Item 5: Width over the limit: rectangle (0,0)..(9999,0) (width 10000, height 1).
        /// newHeight = max(1, 1600 / 10000) = 1, newWidth = min(10000, 1600) = 1600 -> bounds (0,0)..(1599,0), area 1600.
        /// </summary>
        [Fact]
        public void RectRead_Shirina_Bolshe_Limita_Usecenie_Po_X()
        {
            bool success = ToolArgs.TryGetValidatedRect(0, 0, 9999, 0, mapWidth: 0, mapHeight: 0, maxCells: 1600,
                RectOverLimitMode.Truncate, out RectRead rect, out string error);

            Assert.True(success, $"Validation failed: {error}");
            Assert.Null(error);
            Assert.NotNull(rect);
            Assert.Equal(0, rect.MinX);
            Assert.Equal(0, rect.MinZ);
            Assert.Equal(1599, rect.MaxX);
            Assert.Equal(0, rect.MaxZ);
            Assert.Equal(1600L, rect.CellsTotal);
            Assert.True(rect.ClampedByCellLimit);
        }

        /// <summary>
        /// Item 5: If maxCells &lt;= 0, the cell ceiling is not applied, even if the area is large.
        /// </summary>
        [Theory]
        [InlineData(0)]
        [InlineData(-1)]
        [InlineData(-100)]
        public void RectRead_MaxCells_Menshe_Ravno_Nulya_Ne_Ogranichivaet(int maxCells)
        {
            bool success = ToolArgs.TryGetValidatedRect(0, 0, 99, 99, mapWidth: 0, mapHeight: 0, maxCells: maxCells,
                RectOverLimitMode.Truncate, out RectRead rect, out string error);

            Assert.True(success);
            Assert.Null(error);
            Assert.NotNull(rect);
            Assert.Equal(0, rect.MinX);
            Assert.Equal(0, rect.MinZ);
            Assert.Equal(99, rect.MaxX);
            Assert.Equal(99, rect.MaxZ);
            Assert.Equal(10000L, rect.CellsTotal);
            Assert.False(rect.ClampedByCellLimit);
        }

        /// <summary>
        /// Item 5 and Item 6: 64-bit area arithmetic:
        /// For (0,0)..(50000,50000) the width and height are 50001, area 50001 * 50001 = 2500100001L.
        /// In a 32-bit int this value would overflow to negative (-1794867295).
        /// AreaCells(0,0,50000,50000) == 2500100001L and TryGetValidatedRect for the same rect with maxCells = 0
        /// preserves CellsTotal == 2500100001L.
        /// </summary>
        [Fact]
        public void RectRead_Area_Long_Bez_Perepolneniya()
        {
            long area = ToolArgs.AreaCells(0, 0, 50000, 50000);
            Assert.Equal(2500100001L, area);

            bool success = ToolArgs.TryGetValidatedRect(0, 0, 50000, 50000, mapWidth: 0, mapHeight: 0, maxCells: 0,
                RectOverLimitMode.Truncate, out RectRead rect, out string error);

            Assert.True(success);
            Assert.Null(error);
            Assert.NotNull(rect);
            Assert.Equal(2500100001L, rect.CellsTotal);
            Assert.True(rect.CellsTotal > 0L);
        }

        /// <summary>
        /// Item 5: An invalid rect (null args, empty object, non-number, rect not an object, missing keys)
        /// returns false with a non-null error without throwing exceptions.
        /// </summary>
        [Fact]
        public void RectRead_Nevalidnye_Argumenty_Vozvrashchayut_False_Bez_Isklyucheniy()
        {
            // Null args
            Assert.False(ToolArgs.TryGetValidatedRect(null, 50, 50, 1600, out RectRead r1, out string err1));
            Assert.NotNull(err1);
            Assert.Contains("arguments object is required", err1);
            Assert.Null(r1);

            // Empty object (no rect keys)
            Assert.False(ToolArgs.TryGetValidatedRect(new JObject(), 50, 50, 1600, out RectRead r2, out string err2));
            Assert.NotNull(err2);
            Assert.Null(r2);

            // rect is not an object (a string instead of JObject)
            var notObjArgs = new JObject { ["rect"] = "not_an_object" };
            Assert.False(ToolArgs.TryGetValidatedRect(notObjArgs, 50, 50, 1600, out RectRead r3, out string err3));
            Assert.NotNull(err3);
            Assert.Contains("rect must be an object", err3);
            Assert.Null(r3);

            // Missing coordinates (not all 4 keys)
            var missingCoords = new JObject
            {
                ["rect"] = new JObject
                {
                    ["x1"] = 0,
                    ["z1"] = 0,
                    ["x2"] = 10
                    // z2 is missing
                }
            };
            Assert.False(ToolArgs.TryGetValidatedRect(missingCoords, 50, 50, 1600, out RectRead r4, out string err4));
            Assert.NotNull(err4);
            Assert.Contains("rect requires integer x1, z1, x2, z2", err4);
            Assert.Null(r4);

            // Non-number in coordinates
            var nonIntCoords = new JObject
            {
                ["rect"] = new JObject
                {
                    ["x1"] = "invalid_string",
                    ["z1"] = 0,
                    ["x2"] = 10,
                    ["z2"] = 10
                }
            };
            Assert.False(ToolArgs.TryGetValidatedRect(nonIntCoords, 50, 50, 1600, out RectRead r5, out string err5));
            Assert.NotNull(err5);
            Assert.Contains("rect coordinates must be integers", err5);
            Assert.Null(r5);
        }

        /// <summary>
        /// Item 5: RectOverLimitMode.Reject mode: on area overflow it returns false with the error "area too large".
        /// If the map sizes are given, the clamp to the map is performed before the limit check; if not given (0, 0),
        /// the bounds are taken as-is.
        /// </summary>
        [Fact]
        public void RectRead_Reject_Rezhim_Pretyshenie_Ploshchadi_Vozvrashchaet_Oshibku()
        {
            var args = new JObject
            {
                ["x1"] = 0,
                ["z1"] = 0,
                ["x2"] = 99,
                ["z2"] = 99
            }; // 10000 cells

            // Without map sizes
            bool successNoMap = ToolArgs.TryGetValidatedRect(args, mapWidth: 0, mapHeight: 0, maxCells: 1600,
                RectOverLimitMode.Reject, out RectRead rNoMap, out string errNoMap);

            Assert.False(successNoMap);
            Assert.NotNull(errNoMap);
            Assert.Contains("area too large", errNoMap);
            Assert.NotNull(rNoMap);
            Assert.Equal(10000L, rNoMap.CellsTotal);
            Assert.False(rNoMap.ClampedToMap);

            // With map sizes: rect (-10, -10)..(99, 99) is clamped to (0, 0)..(49, 49) = 2500 cells
            var argsWithClamp = new JObject
            {
                ["x1"] = -10,
                ["z1"] = -10,
                ["x2"] = 99,
                ["z2"] = 99
            };
            bool successMap = ToolArgs.TryGetValidatedRect(argsWithClamp, mapWidth: 50, mapHeight: 50, maxCells: 1600,
                RectOverLimitMode.Reject, out RectRead rMap, out string errMap);

            Assert.False(successMap);
            Assert.NotNull(errMap);
            Assert.Contains("area too large", errMap);
            Assert.NotNull(rMap);
            Assert.True(rMap.ClampedToMap);
            Assert.Equal(2500L, rMap.CellsTotal);
        }

        /// <summary>
        /// Item 5: BCL purity: Source/Tools/ToolArgs.cs and Source/Tools/DesignateAreaOps.cs
        /// contain no dependencies on Verse, RimWorld, UnityEngine and Verse. / IntVec3-style references in the code.
        /// </summary>
        [Theory]
        [InlineData("Source/Tools/ToolArgs.cs")]
        [InlineData("Source/Tools/DesignateAreaOps.cs")]
        public void RectRead_ToolArgs_I_DesignateAreaOps_Ne_Ispolzuyut_Verse(string relativePath)
        {
            string fullPath = Path.Combine(FindRepoDir(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(fullPath), $"File must exist at {fullPath}");

            string[] lines = File.ReadAllLines(fullPath);

            foreach (string rawLine in lines)
            {
                string trimmed = rawLine.Trim();
                // Skip comment lines (XML docs may contain a mention of Verse in text)
                if (trimmed.StartsWith("//") || trimmed.StartsWith("*") || trimmed.StartsWith("/*"))
                {
                    continue;
                }

                Assert.DoesNotContain("using Verse", trimmed);
                Assert.DoesNotContain("using RimWorld", trimmed);
                Assert.DoesNotContain("using UnityEngine", trimmed);
                Assert.DoesNotContain("Verse.", trimmed);
                Assert.DoesNotContain("IntVec3", trimmed);
            }
        }

        /// <summary>
        /// Item 5: All argument formats (nested {rect:{...}} and flat, x1/z1/x2/z2 and min_x/min_z/max_x/max_z)
        /// are parsed equivalently by the validator and yield identical bounds.
        /// </summary>
        [Fact]
        public void RectRead_Vse_Formaty_Klyuchey_Ekvivalentny()
        {
            var nestedMinMax = JObject.Parse("{\"rect\": {\"min_x\": 10, \"min_z\": 20, \"max_x\": 30, \"max_z\": 40}}");
            var flatMinMax = JObject.Parse("{\"min_x\": 10, \"min_z\": 20, \"max_x\": 30, \"max_z\": 40}");
            var nestedXZ = JObject.Parse("{\"rect\": {\"x1\": 10, \"z1\": 20, \"x2\": 30, \"z2\": 40}}");
            var flatXZ = JObject.Parse("{\"x1\": 10, \"z1\": 20, \"x2\": 30, \"z2\": 40}");

            var inputs = new[] { nestedMinMax, flatMinMax, nestedXZ, flatXZ };

            foreach (var input in inputs)
            {
                bool ok = ToolArgs.TryGetValidatedRect(input, 100, 100, 1600, out RectRead r, out string err);
                Assert.True(ok, $"Failed for {input}: {err}");
                Assert.Null(err);
                Assert.NotNull(r);
                Assert.Equal(10, r.MinX);
                Assert.Equal(20, r.MinZ);
                Assert.Equal(30, r.MaxX);
                Assert.Equal(40, r.MaxZ);
                Assert.Equal(441L, r.CellsTotal);
            }
        }

        /// <summary>
        /// Pure predicate HasRectKeys: true for the nested rect and for each of the flat spellings;
        /// false for null args, an empty object and foreign keys.
        /// </summary>
        [Fact]
        public void HasRectKeys_Povedenie_Predikata()
        {
            // False cases
            Assert.False(ToolArgs.HasRectKeys(null));
            Assert.False(ToolArgs.HasRectKeys(new JObject()));
            Assert.False(ToolArgs.HasRectKeys(new JObject { ["target"] = "colony", ["radius"] = 10 }));
            Assert.False(ToolArgs.HasRectKeys(new JObject { ["x"] = 10, ["z"] = 10 }));

            // True cases: nested rect
            Assert.True(ToolArgs.HasRectKeys(new JObject { ["rect"] = new JObject { ["x1"] = 0 } }));

            // True cases: flat keys min_x/min_z/max_x/max_z
            Assert.True(ToolArgs.HasRectKeys(new JObject { ["min_x"] = 0 }));
            Assert.True(ToolArgs.HasRectKeys(new JObject { ["min_z"] = 0 }));
            Assert.True(ToolArgs.HasRectKeys(new JObject { ["max_x"] = 10 }));
            Assert.True(ToolArgs.HasRectKeys(new JObject { ["max_z"] = 10 }));

            // True cases: flat keys x1/z1/x2/z2
            Assert.True(ToolArgs.HasRectKeys(new JObject { ["x1"] = 0 }));
            Assert.True(ToolArgs.HasRectKeys(new JObject { ["z1"] = 0 }));
            Assert.True(ToolArgs.HasRectKeys(new JObject { ["x2"] = 10 }));
            Assert.True(ToolArgs.HasRectKeys(new JObject { ["z2"] = 10 }));
        }

        /// <summary>
        /// Batch 6 (stage 5): A giant rectangle (0,0)-(50000,50000) on a 250x250 map with maxCells = 0
        /// is clamped to (0,0)-(249,249), cells_total = 62500, ClampedToMap = true, ClampedByCellLimit = false.
        /// The test checks that the validation is performed instantly by O(1) BCL arithmetic without loops over 2.5e9 cells.
        /// </summary>
        [Fact]
        public void RectRead_Gigantskiy_Rect_Klampitsya_K_Karte_250x250_Bez_Obhoda_Kletok()
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();

            bool success = ToolArgs.TryGetValidatedRect(0, 0, 50000, 50000, mapWidth: 250, mapHeight: 250, maxCells: 0,
                RectOverLimitMode.Truncate, out RectRead rect, out string error);

            sw.Stop();

            Assert.True(success, $"Validation failed: {error}");
            Assert.Null(error);
            Assert.NotNull(rect);
            Assert.Equal(0, rect.MinX);
            Assert.Equal(0, rect.MinZ);
            Assert.Equal(249, rect.MaxX);
            Assert.Equal(249, rect.MaxZ);
            Assert.Equal(62500L, rect.CellsTotal);
            Assert.True(rect.ClampedToMap);
            Assert.False(rect.ClampedByCellLimit);

            // 2.5e9 iterations would take tens of seconds; O(1) is performed practically instantly
            Assert.True(sw.ElapsedMilliseconds < 100, $"Validation took too long ({sw.ElapsedMilliseconds}ms), expected O(1)");
        }

        /// <summary>
        /// Batch 6 (stage 5): A rectangle entirely outside the map with maxCells = 0 returns false and the error 'rect is outside the map'.
        /// </summary>
        [Theory]
        [InlineData(250, 0, 300, 100)]       // MinX >= mapWidth
        [InlineData(-500, 0, -1, 100)]       // MaxX < 0
        [InlineData(0, 250, 100, 300)]       // MinZ >= mapHeight
        [InlineData(0, -500, 100, -1)]       // MaxZ < 0
        [InlineData(50000, 50000, 60000, 60000)] // Entirely far outside the map
        public void RectRead_Polnostyu_Vne_Karty_Otkaz_Rect_Is_Outside_The_Map(int minX, int minZ, int maxX, int maxZ)
        {
            bool success = ToolArgs.TryGetValidatedRect(minX, minZ, maxX, maxZ, mapWidth: 250, mapHeight: 250, maxCells: 0,
                RectOverLimitMode.Truncate, out RectRead rect, out string error);

            Assert.False(success);
            Assert.Equal("rect is outside the map", error);
            Assert.Null(rect);
        }
    }
}
