using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using RimAssistant.Tools;
using Xunit;

namespace RimAssistant.Tests
{
    /// <summary>
    /// Pure BCL unit tests for CheatGate filtering and authorization logic (no Verse dependencies),
    /// plus semantic guard for ToolRegistry.Execute cheat check ordering.
    /// </summary>
    public class CheatGateTests
    {
        /// <summary>
        /// Contracted cheat domain (AGENTS.md): exactly these 8 tools may be hidden behind
        /// EnableCheats. Production catalog is parsed from Source/Tools/Cheats and must match
        /// this set, so adding a cheat tool is a deliberate contract change here, never a
        /// silent widening of the gate.
        /// </summary>
        private static readonly string[] ContractedCheatToolNames = new[]
        {
            "spawn_thing",
            "cheat_build",
            "teleport_pawn",
            "trigger_incident",
            "set_speed",
            "save_game",
            "heal_pawn",
            "spawn_pawn"
        };

        private static string[] AllowedCheatToolNames => CheatToolNames().ToArray();

        /// <summary>
        /// Tool names come from the production sources, not from a locally maintained list.
        /// The previous "whitelist of 53 base names" drifted (production is 65 base + 8 cheats)
        /// and made the count assertions tautological: they could no longer disagree with the
        /// registry because the registry was never consulted.
        /// </summary>
        private static readonly Regex ToolNameRegex = new Regex(
            @"Name\s*=>\s*""([^""]+)""", RegexOptions.Compiled);

        private static List<string> ParseToolNames(string dir, SearchOption option)
        {
            var names = new List<string>();
            foreach (var file in Directory.GetFiles(dir, "*Tool.cs", option)
                         .OrderBy(f => f, StringComparer.Ordinal))
            {
                if (string.Equals(Path.GetFileName(file), "ITool.cs", StringComparison.Ordinal))
                {
                    continue;
                }
                foreach (Match match in ToolNameRegex.Matches(File.ReadAllText(file)))
                {
                    string name = match.Groups[1].Value;
                    if (!names.Contains(name, StringComparer.Ordinal))
                    {
                        names.Add(name);
                    }
                }
            }
            return names;
        }

        private static List<string> BaseToolNames()
        {
            return ParseToolNames(FindToolsDir(), SearchOption.TopDirectoryOnly);
        }

        private static List<string> CheatToolNames()
        {
            string cheatsDir = Path.Combine(FindToolsDir(), "Cheats");
            Assert.True(Directory.Exists(cheatsDir), "Source/Tools/Cheats directory must exist");
            return ParseToolNames(cheatsDir, SearchOption.TopDirectoryOnly);
        }

        private static string FindToolsDir()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                var candidate = Path.Combine(dir.FullName, "Source", "Tools");
                if (Directory.Exists(candidate))
                {
                    return candidate;
                }
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException("Source/Tools directory not found from " + AppContext.BaseDirectory);
        }

        [Fact]
        public void ProductionCatalog_ParsedCheatsMatchContract_AndBaseSetIsDisjoint()
        {
            var parsedCheats = CheatToolNames();
            var parsedBase = BaseToolNames();

            Assert.Equal(
                ContractedCheatToolNames.OrderBy(n => n, StringComparer.Ordinal),
                parsedCheats.OrderBy(n => n, StringComparer.Ordinal));
            Assert.DoesNotContain(parsedCheats, c => !ContractedCheatToolNames.Contains(c, StringComparer.Ordinal));
            Assert.DoesNotContain(parsedBase, n => ContractedCheatToolNames.Contains(n, StringComparer.OrdinalIgnoreCase));
            Assert.True(parsedBase.Count > parsedCheats.Count,
                $"parsed base catalog ({parsedBase.Count}) looks wrong next to {parsedCheats.Count} cheats");
        }

        [Fact]
        public void VisibleNames_RealCatalog_FiltersExactlyTheCheatDomain()
        {
            var cheats = CheatToolNames();
            var baseTools = BaseToolNames();
            var all = baseTools.Concat(cheats).ToList();

            var disabled = CheatGate.VisibleNames(all, cheats, cheatsEnabled: false);
            Assert.Equal(baseTools.Count, disabled.Count);
            foreach (var cheat in cheats)
            {
                Assert.DoesNotContain(cheat, disabled);
            }
            Assert.Equal(all.Except(cheats).OrderBy(x => x, StringComparer.Ordinal),
                         disabled.OrderBy(x => x, StringComparer.Ordinal));

            var enabled = CheatGate.VisibleNames(all, cheats, cheatsEnabled: true);
            Assert.Equal(all.Count, enabled.Count);
            Assert.Equal(all.OrderBy(x => x, StringComparer.Ordinal), enabled.OrderBy(x => x, StringComparer.Ordinal));
        }

        [Fact]
        public void VisibleNames_FullCatalog_FiltersCheatsWhenDisabled_AndIncludesAllWhenEnabled()
        {
            var names = new[] { "get_pawns", "chop_wood", "add_bill", "scan_area" }
                .Concat(ContractedCheatToolNames).ToList();
            var cheats = ContractedCheatToolNames.ToList();

            var disabled = CheatGate.VisibleNames(names, cheats, cheatsEnabled: false);
            Assert.Equal(names.Count - cheats.Count, disabled.Count);
            foreach (var cheat in ContractedCheatToolNames)
            {
                Assert.DoesNotContain(cheat, disabled);
            }

            var enabled = CheatGate.VisibleNames(names, cheats, cheatsEnabled: true);
            Assert.Equal(names.Count, enabled.Count);
            Assert.Equal(names.OrderBy(x => x, StringComparer.Ordinal), enabled.OrderBy(x => x, StringComparer.Ordinal));
        }

        [Fact]
        public void IsAllowed_BasicChecks_ReturnsExpected()
        {
            var cheats = AllowedCheatToolNames.ToList();

            Assert.False(CheatGate.IsAllowed("spawn_thing", cheats, cheatsEnabled: false));
            Assert.True(CheatGate.IsAllowed("spawn_thing", cheats, cheatsEnabled: true));
            Assert.True(CheatGate.IsAllowed("get_pawns", cheats, cheatsEnabled: false));
        }

        [Fact]
        public void CaseInsensitivity_IsAllowedAndVisibleNames_HandledCorrectly()
        {
            var cheats = AllowedCheatToolNames.ToList();

            // IsAllowed with different casing of cheat name
            Assert.False(CheatGate.IsAllowed("SPAWN_THING", cheats, cheatsEnabled: false));
            Assert.False(CheatGate.IsAllowed("Spawn_Thing", cheats, cheatsEnabled: false));
            Assert.False(CheatGate.IsAllowed("sPaWn_ThInG", cheats, cheatsEnabled: false));

            // VisibleNames filters out mixed-case cheat names in allNames
            var allWithMixedCase = new List<string> { "get_pawns", "Spawn_Thing", "CHEAT_BUILD", "chop_wood" };
            var visible = CheatGate.VisibleNames(allWithMixedCase, cheats, cheatsEnabled: false);
            Assert.Equal(2, visible.Count);
            Assert.Contains("get_pawns", visible);
            Assert.Contains("chop_wood", visible);
            Assert.DoesNotContain("Spawn_Thing", visible);
            Assert.DoesNotContain("CHEAT_BUILD", visible);

            // VisibleNames when cheatNames collection itself has mixed casing
            var mixedCheats = new List<string> { "SpAwN_ThInG" };
            var filtered = CheatGate.VisibleNames(new[] { "spawn_thing", "get_pawns" }, mixedCheats, cheatsEnabled: false);
            Assert.Single(filtered);
            Assert.Equal("get_pawns", filtered[0]);
        }

        [Theory]
        [InlineData("spawn_thing")]
        [InlineData("cheat_build")]
        [InlineData("teleport_pawn")]
        [InlineData("trigger_incident")]
        [InlineData("set_speed")]
        [InlineData("save_game")]
        [InlineData("heal_pawn")]
        [InlineData("spawn_pawn")]
        public void AllEightCheatNames_IndividuallyRejectedWhenCheatsDisabled(string cheatName)
        {
            var cheatsList = AllowedCheatToolNames.ToList();
            var cheatsSet = new HashSet<string>(AllowedCheatToolNames, StringComparer.OrdinalIgnoreCase);

            // Both List and HashSet implementations must reject the cheat name
            Assert.False(CheatGate.IsAllowed(cheatName, cheatsList, cheatsEnabled: false));
            Assert.False(CheatGate.IsAllowed(cheatName, cheatsSet, cheatsEnabled: false));

            // When cheats enabled -> allowed
            Assert.True(CheatGate.IsAllowed(cheatName, cheatsList, cheatsEnabled: true));
            Assert.True(CheatGate.IsAllowed(cheatName, cheatsSet, cheatsEnabled: true));
        }

        [Fact]
        public void EmptyOrNullCheatNames_OrCheatsEnabled_FiltersNothing()
        {
            // Documented contract of the pure helper: without a cheat list it cannot filter.
            // This is fail-open BY DESIGN, so the safety net lives in
            // ProductionCheatCatalog_IsNeverEmpty_FailOpenCannotHideCheats below: the list the
            // registry passes is parsed from Source/Tools/Cheats and must stay non-empty.
            var baseTools = BaseToolNames();
            var cheats = CheatToolNames();
            var all = baseTools.Concat(cheats).ToList();

            var resNullCheats = CheatGate.VisibleNames(all, null, cheatsEnabled: false);
            Assert.Equal(all.Count, resNullCheats.Count);
            Assert.True(CheatGate.IsAllowed("spawn_thing", null, cheatsEnabled: false));

            var resEmptyCheats = CheatGate.VisibleNames(all, new string[0], cheatsEnabled: false);
            Assert.Equal(all.Count, resEmptyCheats.Count);
            Assert.True(CheatGate.IsAllowed("spawn_thing", new string[0], cheatsEnabled: false));

            var enabled = CheatGate.VisibleNames(all, cheats, cheatsEnabled: true);
            Assert.Equal(all.Count, enabled.Count);
            Assert.True(CheatGate.IsAllowed("spawn_thing", cheats, cheatsEnabled: true));

            Assert.True(CheatGate.IsAllowed(null, cheats, cheatsEnabled: false));
            Assert.True(CheatGate.IsAllowed("", cheats, cheatsEnabled: false));

            var resNullAll = CheatGate.VisibleNames(null, cheats, cheatsEnabled: false);
            Assert.NotNull(resNullAll);
            Assert.Empty(resNullAll);
        }

        [Fact]
        public void ProductionCheatCatalog_IsNeverEmpty_FailOpenCannotHideCheats()
        {
            var cheats = CheatToolNames();
            Assert.NotEmpty(cheats);
            foreach (var cheat in cheats)
            {
                Assert.False(CheatGate.IsAllowed(cheat, cheats, cheatsEnabled: false),
                    $"{cheat} must be rejected when EnableCheats=false");
            }
            var visible = CheatGate.VisibleNames(cheats, cheats, cheatsEnabled: false);
            Assert.Empty(visible);
        }

        [Fact]
        public void ToolRegistryExecute_SemanticsGuard_GatePrecedesToolsLookup()
        {
            string toolsDir = FindToolsDir();
            string registryFile = Path.Combine(toolsDir, "ToolRegistry.cs");
            Assert.True(File.Exists(registryFile), "ToolRegistry.cs must exist at " + registryFile);

            string content = File.ReadAllText(registryFile);

            // Locate Execute method body
            var executeMatch = Regex.Match(
                content,
                @"public\s+static\s+async\s+Task<string>\s+Execute\s*\([^)]*\)\s*\{(?<body>[\s\S]*?)\n\s*\}\s*\}",
                RegexOptions.Singleline);
            Assert.True(executeMatch.Success, "Execute method not found in ToolRegistry.cs");
            string body = executeMatch.Groups["body"].Value;

            // Verify gate check pattern: IsCheatTool(name) && !CheatsEnabled
            var gateRegex = new Regex(
                @"if\s*\(\s*IsCheatTool\s*\(\s*name\s*\)\s*&&\s*!CheatsEnabled\s*\)\s*\{\s*return\s+JsonConvert\.SerializeObject\s*\(\s*new\s*\{\s*ok\s*=\s*false,\s*error\s*=\s*\$""Unknown tool '\{name\}'\.""\s*\}\s*\);\s*\}",
                RegexOptions.Singleline);
            var gateMatch = gateRegex.Match(body);
            Assert.True(gateMatch.Success, "Cheat gate condition (IsCheatTool(name) && !CheatsEnabled -> 'Unknown tool') not found in Execute body");

            // Verify TryGetValue lookup pattern
            var lookupRegex = new Regex(@"Tools\.TryGetValue\s*\(", RegexOptions.Singleline);
            var lookupMatch = lookupRegex.Match(body);
            Assert.True(lookupMatch.Success, "Tools.TryGetValue lookup not found in Execute body");

            // Order guarantee: gate check MUST precede Tools.TryGetValue
            Assert.True(
                gateMatch.Index < lookupMatch.Index,
                $"Cheat gate check (index {gateMatch.Index}) must appear BEFORE Tools.TryGetValue (index {lookupMatch.Index}) in ToolRegistry.Execute");
        }
    }
}
