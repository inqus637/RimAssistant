using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using RimAssistant.Construction;
using Xunit;

namespace RimAssistant.Tests
{
    public class OrderBuildStatusGateTests
    {
        private static readonly string RepoDir = FindRepoDir();
        private static readonly string ToolsDir = Path.Combine(RepoDir, "Source", "Tools");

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

        // --- (a) Subline ban: regex FullyPlanned || totalPlaced == 0 ---
        [Fact]
        public void Gate_ForbiddenFullyPlannedOrTotalPlacedZero_HasZeroOccurrences()
        {
            var rxForbidden = new Regex(@"FullyPlanned\s*\|\|\s*totalPlaced\s*==\s*0");
            var toolFiles = Directory.GetFiles(ToolsDir, "*.cs", SearchOption.AllDirectories);
            foreach (var file in toolFiles)
            {
                string text = File.ReadAllText(file);
                Assert.False(rxForbidden.IsMatch(text),
                    $"Forbidden pattern 'FullyPlanned || totalPlaced == 0' found in {Path.GetFileName(file)}");
            }

            string buildRoomSource = File.ReadAllText(Path.Combine(ToolsDir, "BuildRoomTool.cs"));
            int deriveCount = Regex.Matches(buildRoomSource, @"DeriveApplyStatus\(").Count;
            Assert.True(deriveCount >= 1, "DeriveApplyStatus( must be called in BuildRoomTool.cs at least once");
        }

        // --- (b) Terrain gate: SiteTerrainSampler.ClassifyTerrainKind & TerrainSuitability before placement ---
        [Fact]
        public void Gate_TerrainSuitabilityCheck_PrecedesFirstGenConstruct()
        {
            string buildRoomSource = File.ReadAllText(Path.Combine(ToolsDir, "BuildRoomTool.cs"));
            Assert.Contains("SiteTerrainSampler.ClassifyTerrainKind(", buildRoomSource, StringComparison.Ordinal);
            Assert.Contains("TerrainSuitability.", buildRoomSource, StringComparison.Ordinal);

            int terrainUnsuitablePos = buildRoomSource.IndexOf("terrain_unsuitable", StringComparison.Ordinal);
            int firstGenConstructPos = buildRoomSource.IndexOf("GenConstruct.", StringComparison.Ordinal);

            Assert.True(terrainUnsuitablePos >= 0, "terrain_unsuitable must be present in BuildRoomTool.cs");
            Assert.True(firstGenConstructPos >= 0, "GenConstruct. must be present in BuildRoomTool.cs");
            Assert.True(terrainUnsuitablePos < firstGenConstructPos,
                $"terrain_unsuitable at {terrainUnsuitablePos} must precede first GenConstruct. at {firstGenConstructPos}");
        }

        // --- (c) Allow-list for inline classification: IsWater in Source/Tools/** ---
        [Fact]
        public void Gate_IsWaterAllowList_EnforcedForSiteTerrainClassification()
        {
            string findLocSource = File.ReadAllText(Path.Combine(ToolsDir, "FindBuildLocationTool.cs"));
            string buildRoomSource = File.ReadAllText(Path.Combine(ToolsDir, "BuildRoomTool.cs"));
            string samplerSource = File.ReadAllText(Path.Combine(ToolsDir, "SiteTerrainSampler.cs"));

            Assert.DoesNotContain("IsWater", findLocSource, StringComparison.Ordinal);
            Assert.DoesNotContain("IsWater", buildRoomSource, StringComparison.Ordinal);

            int samplerCount = Regex.Matches(samplerSource, @"\bIsWater\b").Count;
            Assert.Equal(1, samplerCount);

            var allowedFilesWithIsWater = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "SiteTerrainSampler.cs",
                "ScanAreaTool.cs"
            };

            var toolFiles = Directory.GetFiles(ToolsDir, "*.cs", SearchOption.AllDirectories);
            foreach (var file in toolFiles)
            {
                string fileName = Path.GetFileName(file);
                string text = File.ReadAllText(file);
                if (text.Contains("IsWater"))
                {
                    Assert.True(allowedFilesWithIsWater.Contains(fileName),
                        $"File '{fileName}' in Source/Tools contains 'IsWater' but is not in allow-list");
                }
            }
        }

        // --- (d) Pure units for ApplyStatusOps ---
        [Fact]
        public void ApplyStatusOps_PlanOnly_WhenApplyFalse()
        {
            var outcome = ApplyOutcome.PlanOnly;
            Assert.Equal("plan_only", ApplyStatusOps.ToStatus(outcome));
            Assert.True(ApplyStatusOps.IsSuccessOutcome(outcome));
        }

        [Fact]
        public void ApplyStatusOps_AlreadyPlanned_WhenFullyPlanned()
        {
            var outcome = ApplyStatusOps.DeriveApplyStatus(alreadyPlannedCells: 16, totalTargetCells: 16, totalPlaced: 0, blockedCount: 0);
            Assert.Equal(ApplyOutcome.AlreadyPlanned, outcome);
            Assert.Equal("already_planned", ApplyStatusOps.ToStatus(outcome));
            Assert.True(ApplyStatusOps.IsSuccessOutcome(outcome));
        }

        [Fact]
        public void ApplyStatusOps_NothingPlanned_WhenZeroPlacedAndNotPlannedOrExisting()
        {
            var outcome = ApplyStatusOps.DeriveApplyStatus(alreadyPlannedCells: 0, totalTargetCells: 16, totalPlaced: 0, blockedCount: 16);
            Assert.Equal(ApplyOutcome.NothingPlanned, outcome);
            Assert.Equal("nothing_planned", ApplyStatusOps.ToStatus(outcome));
            Assert.False(ApplyStatusOps.IsSuccessOutcome(outcome));
        }

        [Fact]
        public void ApplyStatusOps_PartiallyPlanned_WhenTotalPlacedPositiveAndBlocked()
        {
            var outcome = ApplyStatusOps.DeriveApplyStatus(alreadyPlannedCells: 0, totalTargetCells: 16, totalPlaced: 5, blockedCount: 11);
            Assert.Equal(ApplyOutcome.PartiallyPlanned, outcome);
            Assert.Equal("partially_planned", ApplyStatusOps.ToStatus(outcome));
            Assert.True(ApplyStatusOps.IsSuccessOutcome(outcome));
        }

        [Fact]
        public void ApplyStatusOps_Planned_WhenTotalPlacedPositiveAndNotBlocked()
        {
            var outcome = ApplyStatusOps.DeriveApplyStatus(alreadyPlannedCells: 0, totalTargetCells: 5, totalPlaced: 5, blockedCount: 0);
            Assert.Equal(ApplyOutcome.Planned, outcome);
            Assert.Equal("planned", ApplyStatusOps.ToStatus(outcome));
            Assert.True(ApplyStatusOps.IsSuccessOutcome(outcome));
        }

        [Fact]
        public void ApplyStatusOps_AlreadyPlanned_WhenExistingProjectFoundEvenIfZeroPlaced()
        {
            var outcome = ApplyStatusOps.DeriveApplyStatus(alreadyPlannedCells: 20, totalTargetCells: 20, totalPlaced: 0, blockedCount: 0);
            Assert.Equal(ApplyOutcome.AlreadyPlanned, outcome);
            Assert.Equal("already_planned", ApplyStatusOps.ToStatus(outcome));
            Assert.True(ApplyStatusOps.IsSuccessOutcome(outcome));
        }

        [Fact]
        public void ApplyStatusOps_IsSuccessOutcome_FalseOnlyForNothingPlanned()
        {
            Assert.False(ApplyStatusOps.IsSuccessOutcome(ApplyOutcome.NothingPlanned));
            Assert.True(ApplyStatusOps.IsSuccessOutcome(ApplyOutcome.PlanOnly));
            Assert.True(ApplyStatusOps.IsSuccessOutcome(ApplyOutcome.AlreadyPlanned));
            Assert.True(ApplyStatusOps.IsSuccessOutcome(ApplyOutcome.Planned));
            Assert.True(ApplyStatusOps.IsSuccessOutcome(ApplyOutcome.PartiallyPlanned));
        }

        [Fact]
        public void FullyPlannedEquivalent_FullCoverage()
        {
            var outcome = ApplyStatusOps.DeriveApplyStatus(
                alreadyPlannedCells: 16,
                totalTargetCells: 16,
                totalPlaced: 0,
                blockedCount: 0);

            Assert.Equal(ApplyOutcome.AlreadyPlanned, outcome);
            Assert.Equal("already_planned", ApplyStatusOps.ToStatus(outcome));
            Assert.True(ApplyStatusOps.IsSuccessOutcome(outcome));
        }

        [Fact]
        public void NotEquivalent_MixedAlreadyAndToPlace()
        {
            // 10 placed out of 16 targets (6 already planned), no blocks -> Planned
            var outcomePlanned = ApplyStatusOps.DeriveApplyStatus(
                alreadyPlannedCells: 6,
                totalTargetCells: 16,
                totalPlaced: 10,
                blockedCount: 0);

            Assert.Equal(ApplyOutcome.Planned, outcomePlanned);
            Assert.Equal("planned", ApplyStatusOps.ToStatus(outcomePlanned));
            Assert.True(ApplyStatusOps.IsSuccessOutcome(outcomePlanned));

            // 10 placed out of 16 targets, but blockedCount > 0 -> PartiallyPlanned
            var outcomePartial = ApplyStatusOps.DeriveApplyStatus(
                alreadyPlannedCells: 6,
                totalTargetCells: 16,
                totalPlaced: 10,
                blockedCount: 1);

            Assert.Equal(ApplyOutcome.PartiallyPlanned, outcomePartial);
            Assert.Equal("partially_planned", ApplyStatusOps.ToStatus(outcomePartial));
            Assert.True(ApplyStatusOps.IsSuccessOutcome(outcomePartial));
        }

        [Fact]
        public void NotEquivalent_AlreadyPlusPlanBlocked()
        {
            // alreadyPlanned=14, totalTarget=16 (2 blocked), totalPlaced=0, blockedCount=2 -> NothingPlanned
            // (this is exactly current FullyPlanned == false behavior)
            var outcome = ApplyStatusOps.DeriveApplyStatus(
                alreadyPlannedCells: 14,
                totalTargetCells: 16,
                totalPlaced: 0,
                blockedCount: 2);

            Assert.Equal(ApplyOutcome.NothingPlanned, outcome);
            Assert.Equal("nothing_planned", ApplyStatusOps.ToStatus(outcome));
            Assert.False(ApplyStatusOps.IsSuccessOutcome(outcome));
        }

        [Fact]
        public void AlreadyPlannedNeverWhenPartial()
        {
            // When alreadyPlannedCells < totalTargetCells and totalPlaced > 0,
            // status is never "already_planned"
            int[][] cases = new int[][]
            {
                new[] { 5, 10, 5, 0 },
                new[] { 5, 10, 3, 2 },
                new[] { 0, 10, 8, 2 },
                new[] { 0, 10, 10, 0 },
                new[] { 9, 10, 1, 0 },
                new[] { 9, 10, 1, 1 },
            };

            foreach (var c in cases)
            {
                var outcome = ApplyStatusOps.DeriveApplyStatus(
                    alreadyPlannedCells: c[0],
                    totalTargetCells: c[1],
                    totalPlaced: c[2],
                    blockedCount: c[3]);

                Assert.NotEqual(ApplyOutcome.AlreadyPlanned, outcome);
                Assert.NotEqual("already_planned", ApplyStatusOps.ToStatus(outcome));
            }
        }

        [Fact]
        public void ApplyStatusOps_ToStatus_IsStableForAllOutcomes()
        {
            var expected = new Dictionary<ApplyOutcome, string>
            {
                [ApplyOutcome.PlanOnly] = "plan_only",
                [ApplyOutcome.AlreadyPlanned] = "already_planned",
                [ApplyOutcome.Planned] = "planned",
                [ApplyOutcome.PartiallyPlanned] = "partially_planned",
                [ApplyOutcome.NothingPlanned] = "nothing_planned"
            };

            foreach (var kvp in expected)
            {
                Assert.Equal(kvp.Value, ApplyStatusOps.ToStatus(kvp.Key));
            }
        }

        [Fact]
        public void ApplyStatusOps_HasExactlyFiveOutcomes()
        {
            Assert.Equal(5, Enum.GetValues(typeof(ApplyOutcome)).Length);
        }

        // --- (e) D9c gates on the text of BuildRoomTool.cs ---
        [Fact]
        public void TerrainRefusalIsLiveGate()
        {
            string buildRoomSource = File.ReadAllText(Path.Combine(ToolsDir, "BuildRoomTool.cs"));
            Assert.Contains("if (TerrainSuitability.TerrainRejects(", buildRoomSource, StringComparison.Ordinal);

            Assert.False(Regex.IsMatch(buildRoomSource, @"if\s*\(\s*false\s*&&"),
                "BuildRoomTool.cs must not contain 'if (false &&'");
            Assert.False(Regex.IsMatch(buildRoomSource, @"&&\s*false\b"),
                "BuildRoomTool.cs must not contain '&& false'");
            Assert.False(Regex.IsMatch(buildRoomSource, @"!\s*TerrainSuitability\.TerrainRejects"),
                "BuildRoomTool.cs must not negate TerrainSuitability.TerrainRejects");

            int terrainUnsuitablePos = buildRoomSource.IndexOf("terrain_unsuitable", StringComparison.Ordinal);
            int firstGenConstructPos = buildRoomSource.IndexOf("GenConstruct.", StringComparison.Ordinal);
            int compPos = buildRoomSource.IndexOf("ConstructionProjectsComponent", StringComparison.Ordinal);

            Assert.True(terrainUnsuitablePos >= 0, "terrain_unsuitable must be present");
            Assert.True(firstGenConstructPos >= 0, "GenConstruct. must be present");
            Assert.True(compPos >= 0, "ConstructionProjectsComponent must be present");

            Assert.True(terrainUnsuitablePos < firstGenConstructPos,
                $"terrain_unsuitable ({terrainUnsuitablePos}) must precede first GenConstruct. ({firstGenConstructPos})");
            Assert.True(terrainUnsuitablePos < compPos,
                $"terrain_unsuitable ({terrainUnsuitablePos}) must precede ConstructionProjectsComponent ({compPos})");
        }

        [Fact]
        public void DeriveApplyStatusUsesCountersGate()
        {
            string buildRoomSource = File.ReadAllText(Path.Combine(ToolsDir, "BuildRoomTool.cs"));
            Assert.Contains("ApplyStatusOps.DeriveApplyStatus(planResult.AlreadyPlannedCount", buildRoomSource, StringComparison.Ordinal);

            Assert.False(Regex.IsMatch(buildRoomSource, @"DeriveApplyStatus\s*\(([^)]*\|\|[^)]*)\)"),
                "DeriveApplyStatus must not contain '||' in its argument list");
            Assert.False(Regex.IsMatch(buildRoomSource, @"DeriveApplyStatus\s*\([^)]*(FullyPlanned|existingProject|existingProjectFound)"),
                "DeriveApplyStatus must not accept FullyPlanned, existingProject, or existingProjectFound");
        }

        [Fact]
        public void NoFakeExistingProjectGate()
        {
            string buildRoomSource = File.ReadAllText(Path.Combine(ToolsDir, "BuildRoomTool.cs"));
            Assert.False(Regex.IsMatch(buildRoomSource, @"(existingProject|hasExistingProject|existingProjectFound)\s*=\s*[^;]*\|\|[^;]*==\s*0\s*;"),
                "BuildRoomTool.cs must not construct fake existing project boolean via || or == 0");
        }

        [Fact]
        public void OkComesFromOutcomeGate()
        {
            string buildRoomSource = File.ReadAllText(Path.Combine(ToolsDir, "BuildRoomTool.cs"));
            Assert.False(Regex.IsMatch(buildRoomSource, @"\[""ok""\]\s*=\s*true"),
                "BuildRoomTool.cs must not contain hardcoded [\"ok\"] = true");
            Assert.Contains("[\"ok\"] = ok", buildRoomSource, StringComparison.Ordinal);
        }

        [Fact]
        public void EarlyCoreRefusalPrecedesStatusDerivation()
        {
            string buildRoomSource = File.ReadAllText(Path.Combine(ToolsDir, "BuildRoomTool.cs"));
            int invalidPos = buildRoomSource.IndexOf("planResult.Status == \"invalid\"", StringComparison.Ordinal);
            int derivePos = buildRoomSource.IndexOf("ApplyStatusOps.DeriveApplyStatus(", StringComparison.Ordinal);

            Assert.True(invalidPos >= 0, "planResult.Status == \"invalid\" must be present");
            Assert.True(derivePos >= 0, "ApplyStatusOps.DeriveApplyStatus( must be present");
            Assert.True(invalidPos < derivePos,
                $"planResult.Status == \"invalid\" ({invalidPos}) must precede ApplyStatusOps.DeriveApplyStatus ({derivePos})");
        }

        // --- (e) Pure units for TerrainSuitability ---
        [Fact]
        public void TerrainSuitability_25WaterCells_RejectsWithExpectedReason()
        {
            var cells = new List<SiteCellSample>();
            for (int i = 0; i < 25; i++)
            {
                cells.Add(new SiteCellSample { X = i, Z = 0, Kind = SiteCellKind.Water });
            }

            var counts = TerrainSuitability.Count(cells);
            Assert.Equal(25, counts.Total);
            Assert.Equal(25, counts.Water);

            var reasons = TerrainSuitability.TerrainReasons(counts, 25, "structure");
            Assert.Contains("water: 25 cells", reasons);
            Assert.True(TerrainSuitability.TerrainRejects(counts, 25, "structure"));
        }

        [Fact]
        public void TerrainSuitability_24FlatAnd1Water_Rejects()
        {
            var cells = new List<SiteCellSample>();
            for (int i = 0; i < 24; i++)
            {
                cells.Add(new SiteCellSample { X = i, Z = 0, Kind = SiteCellKind.Flat });
            }
            cells.Add(new SiteCellSample { X = 24, Z = 0, Kind = SiteCellKind.Water });

            var counts = TerrainSuitability.Count(cells);
            Assert.Equal(25, counts.Total);
            Assert.Equal(24, counts.Flat);
            Assert.Equal(1, counts.Water);

            var reasons = TerrainSuitability.TerrainReasons(counts, 25, "structure");
            Assert.Contains("water: 1 cells", reasons);
            Assert.True(TerrainSuitability.TerrainRejects(counts, 25, "structure"));
        }

        [Fact]
        public void TerrainSuitability_AllFlat_DoesNotReject()
        {
            var cells = new List<SiteCellSample>();
            for (int i = 0; i < 25; i++)
            {
                cells.Add(new SiteCellSample { X = i, Z = 0, Kind = SiteCellKind.Flat });
            }

            var counts = TerrainSuitability.Count(cells);
            Assert.Equal(25, counts.Total);
            Assert.Equal(25, counts.Flat);
            Assert.Equal(0, counts.Water);

            var reasons = TerrainSuitability.TerrainReasons(counts, 25, "structure");
            Assert.Empty(reasons);
            Assert.False(TerrainSuitability.TerrainRejects(counts, 25, "structure"));
        }

        [Fact]
        public void TerrainSuitability_Rock40PercentOf25_RejectsWithPercentageReason()
        {
            var cells = new List<SiteCellSample>();
            for (int i = 0; i < 15; i++)
            {
                cells.Add(new SiteCellSample { X = i, Z = 0, Kind = SiteCellKind.Flat });
            }
            for (int i = 0; i < 10; i++)
            {
                cells.Add(new SiteCellSample { X = 15 + i, Z = 0, Kind = SiteCellKind.Rock });
            }

            var counts = TerrainSuitability.Count(cells);
            Assert.Equal(25, counts.Total);
            Assert.Equal(10, counts.Rock);

            var reasons = TerrainSuitability.TerrainReasons(counts, 25, "structure");
            Assert.Contains("rock: 10 cells (40%)", reasons);
            Assert.True(TerrainSuitability.TerrainRejects(counts, 25, "structure"));
        }

        [Fact]
        public void TerrainSuitability_EmptyOrZeroTotal_ReturnsFalseWithoutExceptions()
        {
            var emptyCounts = TerrainSuitability.Count(new List<SiteCellSample>());
            Assert.Equal(0, emptyCounts.Total);

            var reasonsZero = TerrainSuitability.TerrainReasons(emptyCounts, 0, "structure");
            Assert.Empty(reasonsZero);
            Assert.False(TerrainSuitability.TerrainRejects(emptyCounts, 0, "structure"));

            var nullCountsReasons = TerrainSuitability.TerrainReasons(null, 0, "structure");
            Assert.Empty(nullCountsReasons);
            Assert.False(TerrainSuitability.TerrainRejects(null, 0, "structure"));

            var nullListCounts = TerrainSuitability.Count(null);
            Assert.NotNull(nullListCounts);
            Assert.Equal(0, nullListCounts.Total);
        }
    }
}
