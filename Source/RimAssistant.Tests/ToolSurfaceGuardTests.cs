using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using RimAssistant.Tools;
using Xunit;

namespace RimAssistant.Tests
{
    /// <summary>
    /// Protective guard for the agent tool surface (pattern: rimorcllm test_tool_surface_guard).
    /// The tool registry is Verse-bound and cannot be instantiated in a net8 test host,
    /// so the guard parses the tool sources statically: every ITool implementation's
    /// Name/Description must be visible, forbidden operations must be absent from the
    /// whole tool surface (names, descriptions, schema property names), and the
    /// whitelist of tool names must stay exactly as contracted.
    /// </summary>
    public class ToolSurfaceGuardTests
    {
        private static readonly string ToolsDir = FindToolsDir();

        private static string FindToolsDir()
        {
            // Test assembly runs from bin/.../ — walk up to the repo, then into Source/Tools.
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

        /// <summary>
        /// Full contracted whitelist of agent tool names (64 base tools).
        /// Any new tool must be added here deliberately (guard fails otherwise).
        /// </summary>
        private static readonly HashSet<string> AllowedToolNames = new HashSet<string>(StringComparer.Ordinal)
        {
            // iteration 1
            "get_colony_summary", "chop_wood", "place_blueprint", "scan_area",
            // iteration 4: zones
            "create_stockpile", "update_stockpile", "delete_zone",
            "remove_designation", "get_zones",
            // farming refactor: 3 unified stateless farming tools
            "get_farming_overview", "create_farm_plot", "manage_farm",
            // iteration 4: production
            "list_work_tables", "add_bill",
            // iteration 4: work priorities
            "set_work_priority",
            // iteration 4: pawn orders
            "order_pawn",
            // iteration 4: research
            "set_research_target", "get_research_status",
            // iteration 4: needs
            "get_colony_needs",
            // iteration 5: overview wave
            "get_colony_alerts", "get_pawns", "lookup_defs",
            "get_threat_summary", "get_weather",
            "get_game_clock", "scan_ore",
            // iteration 6: bill tools
            "update_bill", "suspend_bill", "remove_bill", "reorder_bill", "clear_table_bills",
            // iteration 6
            "get_storage_status", "toggle_power", "get_power_status",
            // iteration 7: pawn orders wave
            "set_time_assignment", "set_work_priority_batch",
            "get_pawn_inventory", "get_pawn_details", "get_social_state",
            "draft_pawn",
            // iteration 8: world and colony state wave
            "get_rooms",
            // iteration 8: area and forbidden wave
            "designate_area", "set_forbidden",
            // iteration 9: knowledge playbooks
            "get_playbook",
            // iteration 11: knowledge and self-learning tools
            "save_knowledge", "get_knowledge", "list_knowledge", "delete_knowledge",
            // autonomous working notes
            "manage_notes",
            // iteration 24: automations
            "propose_rule",
            // iteration 26: colony goals
            "get_goals", "propose_goal",
            // iteration 32: research priority
            "set_research_priority",
            // iteration 33: zone analysis and hauling
            "get_zone_analysis", "haul_items",
            // construction refactor: 7 unified construction tools
            "get_base_overview", "find_build_location", "build_room",
            "place_in_room", "modify_room", "manage_project", "audit_colony_buildings"
        };

        /// <summary>
        /// Contracted whitelist of cheat tool names (8 cheat tools).
        /// Registered only when EnableCheats is true.
        /// </summary>
        private static readonly HashSet<string> AllowedCheatToolNames = new HashSet<string>(StringComparer.Ordinal)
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

        private static readonly string CheatsDir = Path.Combine(ToolsDir, "Cheats");

        /// <summary>
        /// Dangerous operations that must NEVER appear on the base agent tool surface
        /// (neither as a tool name, nor inside a description).
        /// </summary>
        private static readonly string[] ForbiddenOperations =
        {
            "kill", "speed", "quit", "save", "load", "console", "spawn",
        };

        /// <summary>
        /// Dangerous operations forbidden on the cheat tool surface.
        /// </summary>
        private static readonly string[] ForbiddenCheatOperations =
        {
            "kill", "resurrect", "dev_console", "load", "quit"
        };

        private sealed class ToolSurface
        {
            public string File;
            public string Name;
            public string Description;
        }

        private static List<ToolSurface> ParseToolSurfaces(string directory)
        {
            var surfaces = new List<ToolSurface>();
            if (!Directory.Exists(directory))
            {
                return surfaces;
            }

            foreach (var file in Directory.GetFiles(directory, "*.cs").OrderBy(f => f))
            {
                string text = File.ReadAllText(file);
                if (!Regex.IsMatch(text, @":\s*ITool\b"))
                {
                    continue;
                }

                var nameMatch = Regex.Match(text, "Name\\s*=>\\s*\"([^\"]+)\"");
                var descMatch = Regex.Match(text, "Description\\s*=>\\s*((?:\"(?:[^\"\\\\]|\\\\.)*\"\\s*\\+?\\s*)+)");

                surfaces.Add(new ToolSurface
                {
                    File = Path.GetFileName(file),
                    Name = nameMatch.Success ? nameMatch.Groups[1].Value : null,
                    Description = descMatch.Success ? JoinLiterals(descMatch.Groups[1].Value) : null,
                });
            }
            return surfaces;
        }

        private static List<ToolSurface> ParseBaseToolSurfaces() => ParseToolSurfaces(ToolsDir);
        private static List<ToolSurface> ParseCheatToolSurfaces() => ParseToolSurfaces(CheatsDir);

        private static string JoinLiterals(string concatenated)
        {
            var matches = Regex.Matches(concatenated, "\"((?:[^\"\\\\]|\\\\.)*)\"");
            return string.Concat(matches.Select(m => m.Groups[1].Value));
        }

        [Fact]
        public void EveryToolSourceDeclaresNameAndDescription()
        {
            var baseSurfaces = ParseBaseToolSurfaces();
            Assert.NotEmpty(baseSurfaces);
            foreach (var s in baseSurfaces)
            {
                Assert.True(!string.IsNullOrEmpty(s.Name), $"{s.File}: no Name => \"...\" literal found");
                Assert.True(!string.IsNullOrEmpty(s.Description), $"{s.File}: no Description => \"...\" literal found");
            }

            var cheatSurfaces = ParseCheatToolSurfaces();
            Assert.NotEmpty(cheatSurfaces);
            foreach (var s in cheatSurfaces)
            {
                Assert.True(!string.IsNullOrEmpty(s.Name), $"{s.File}: no Name => \"...\" literal found");
                Assert.True(!string.IsNullOrEmpty(s.Description), $"{s.File}: no Description => \"...\" literal found");
            }
        }

        [Fact]
        public void ToolNamesMatchContractedWhitelistExactly()
        {
            var names = ParseBaseToolSurfaces().Select(s => s.Name).ToList();
            Assert.Equal(names.Count, names.Distinct().Count()); // no duplicate tool names
            Assert.True(
                names.OrderBy(n => n).SequenceEqual(AllowedToolNames.OrderBy(n => n)),
                "tool surface drifted from the contracted whitelist. found: " +
                string.Join(", ", names.OrderBy(n => n)) +
                " | expected: " + string.Join(", ", AllowedToolNames.OrderBy(n => n)));
        }

        [Fact]
        public void NoForbiddenOperationOnToolSurface()
        {
            foreach (var s in ParseBaseToolSurfaces())
            {
                string haystack = (s.Name + " " + s.Description).ToLowerInvariant();
                foreach (var forbidden in ForbiddenOperations)
                {
                    // Word-boundary match: "update_stockpile" contains "date", not "kill";
                    // "download"/"payload" must not trip "load" — \b handles both.
                    Assert.False(
                        Regex.IsMatch(haystack, $@"\b{forbidden}\b"),
                        $"{s.File}: forbidden operation '{forbidden}' found on tool surface (name/description)");
                }
            }
        }

        [Fact]
        public void CheatSurfaceIsWhitelistOnly()
        {
            var cheatSurfaces = ParseCheatToolSurfaces();
            var names = cheatSurfaces.Select(s => s.Name).ToList();
            Assert.Equal(AllowedCheatToolNames.Count, names.Count);
            Assert.Equal(names.Count, names.Distinct().Count()); // no duplicate tool names
            Assert.True(
                names.OrderBy(n => n).SequenceEqual(AllowedCheatToolNames.OrderBy(n => n)),
                "cheat tool surface drifted from the contracted whitelist. found: " +
                string.Join(", ", names.OrderBy(n => n)) +
                " | expected: " + string.Join(", ", AllowedCheatToolNames.OrderBy(n => n)));

            foreach (var s in cheatSurfaces)
            {
                string haystack = (s.Name + " " + s.Description).ToLowerInvariant();
                foreach (var forbidden in ForbiddenCheatOperations)
                {
                    Assert.False(
                        Regex.IsMatch(haystack, $@"\b{forbidden}\b"),
                        $"{s.File}: forbidden cheat operation '{forbidden}' found on cheat tool surface");
                }
            }
        }

        [Fact]
        public void AbsoluteProhibitionsHold()
        {
            var allSurfaces = ParseBaseToolSurfaces().Concat(ParseCheatToolSurfaces()).ToList();
            var allNames = allSurfaces.Select(s => s.Name).ToList();

            // Absolute prohibition: neither in base nor in cheat catalog are there
            // kill, dev_console, load_game, or quit_game tools.
            foreach (var name in allNames)
            {
                Assert.False(Regex.IsMatch(name, @"\b(kill|dev_console|load_game|quit_game)\b"),
                    $"absolute forbidden tool name found: {name}");
            }

            // No mutations of DefDatabase or forbidden dev console phrases across all tool files.
            var allCsFiles = Directory.GetFiles(ToolsDir, "*.cs")
                .Concat(Directory.GetFiles(CheatsDir, "*.cs"));
            foreach (var file in allCsFiles)
            {
                string text = File.ReadAllText(file);
                Assert.False(text.Contains("DefDatabase<Def>"),
                    $"{Path.GetFileName(file)} contains forbidden DefDatabase<Def>");
                Assert.False(text.Contains("dev/console"),
                    $"{Path.GetFileName(file)} contains forbidden dev/console");
            }

            // ToolRegistry.cs gates Schemas/GetOpenAiTools/Execute on Settings.EnableCheats.
            string mainRegistry = File.ReadAllText(Path.Combine(ToolsDir, "ToolRegistry.cs"));
            Assert.True(
                Regex.IsMatch(mainRegistry, @"Settings\?\.EnableCheats\s*==\s*true"),
                "ToolRegistry.cs does not gate tools on Settings.EnableCheats");

            // ToolRegistry.cs static ctor invokes RegisterCheatTools, which unconditionally registers all 8 cheat tools.
            var staticCtorMatch = Regex.Match(mainRegistry, @"static\s+ToolRegistry\s*\(\)\s*\{(?<body>[\s\S]*?)\}\s*public");
            string staticCtorBody = staticCtorMatch.Success ? staticCtorMatch.Groups["body"].Value : mainRegistry;
            Assert.Contains("RegisterCheatTools()", staticCtorBody);

            string cheatsRegistry = File.ReadAllText(Path.Combine(CheatsDir, "ToolRegistry.Cheats.cs"));
            var registerCheatMatch = Regex.Match(cheatsRegistry, @"void\s+RegisterCheatTools\s*\(\)\s*\{(?<body>[\s\S]*?)\}");
            string registerCheatBody = registerCheatMatch.Success ? registerCheatMatch.Groups["body"].Value : cheatsRegistry;

            foreach (var cheat in ParseCheatToolSurfaces())
            {
                string className = Path.GetFileNameWithoutExtension(cheat.File);
                Assert.True(
                    registerCheatBody.Contains($"new {className}()"),
                    $"RegisterCheatTools must register cheat tool {className}");
            }
        }

        [Fact]
        public void RegistryRegistersEveryToolSource()
        {
            string registry = File.ReadAllText(Path.Combine(ToolsDir, "ToolRegistry.cs"));
            string cheatsRegistry = File.ReadAllText(Path.Combine(CheatsDir, "ToolRegistry.Cheats.cs"));

            // ToolRegistry static ctor must Register(new XTool()) for every base ITool file.
            foreach (var s in ParseBaseToolSurfaces())
            {
                string className = Path.GetFileNameWithoutExtension(s.File);
                Assert.True(
                    Regex.IsMatch(registry, $@"Register\(new {Regex.Escape(className)}\(\)\)"),
                    $"ToolRegistry does not register {className}");
            }

            // RegisterCheatTools must Register(new XTool()) for every cheat ITool file.
            var registerMatch = Regex.Match(cheatsRegistry, @"void\s+RegisterCheatTools\s*\(\)\s*\{(?<body>[\s\S]*?)\}");
            string registerBody = registerMatch.Success ? registerMatch.Groups["body"].Value : cheatsRegistry;

            foreach (var s in ParseCheatToolSurfaces())
            {
                string className = Path.GetFileNameWithoutExtension(s.File);
                Assert.True(
                    Regex.IsMatch(registerBody, $@"Register\(new {Regex.Escape(className)}\(\)\)"),
                    $"RegisterCheatTools does not register {className}");
            }
        }

        [Fact]
        public void ToolArgsRejectExtra_RejectsUnknownAndInvalidArguments()
        {
            // The guard contract: every tool validates its arguments via ToolArgs.RejectExtra,
            // so extra/unknown attributes never reach game code.
            var args = JObject.Parse(@"{""zone_id"": 3, ""kill"": true}");
            string err = ToolArgs.RejectExtra(args, "zone_id");
            Assert.NotNull(err);
            Assert.Contains("kill", err);
            Assert.Null(ToolArgs.RejectExtra(JObject.Parse(@"{""zone_id"": 3}"), "zone_id"));
        }

        /// <summary>
        /// Review finding #6: the RejectExtra contract was only unit-tested via the
        /// helper and source-guarded for cheat tools — a new base tool could silently
        /// skip argument validation. Every *Tool.cs in Source/Tools must call it.
        /// </summary>
        [Fact]
        public void EveryBaseTool_CallsRejectExtra()
        {
            var toolFiles = Directory.GetFiles(ToolsDir, "*Tool.cs")
                .Where(f => !string.Equals(Path.GetFileName(f), "ITool.cs", StringComparison.Ordinal))
                .OrderBy(f => f).ToList();
            Assert.True(toolFiles.Count >= 53, $"expected >=53 base tool files, found {toolFiles.Count}");

            foreach (var file in toolFiles)
            {
                string source = File.ReadAllText(file);
                Assert.True(
                    source.Contains("ToolArgs.RejectExtra(args", StringComparison.Ordinal),
                    $"{Path.GetFileName(file)} does not call ToolArgs.RejectExtra — every base tool must validate its arguments");
            }
        }

        /// <summary>
        /// Iteration-5 guard: lookup_defs must expose ONLY the whitelisted reference
        /// categories — never jobs, interactions, or whole-defdatabase dumps.
        /// </summary>
        [Fact]
        public void LookupDefsExposesOnlyWhitelistedCategories()
        {
            string source = File.ReadAllText(Path.Combine(ToolsDir, "LookupDefsTool.cs"));

            var allowed = new[] { "recipes", "buildings", "plants", "items", "animals",
                                  "worktags", "research", "apparel", "trade" };
            foreach (var category in allowed)
            {
                Assert.True(
                    source.Contains($"\"{category}\"", StringComparison.Ordinal),
                    $"lookup_defs whitelist lost category '{category}'");
            }

            // Forbidden def surfaces: raw job/interaction defs and catch-all dumps.
            foreach (var forbidden in new[] { "JobDef", "InteractionDef", "ThoughtDef",
                                              "StatDef", "ThingDefOf", "DefDatabase<Def>" })
            {
                Assert.False(
                    source.Contains(forbidden, StringComparison.Ordinal),
                    $"lookup_defs touches forbidden def surface '{forbidden}'");
            }

            // Only the nine DefDatabase<T> types the whitelist implies may be queried.
            var queried = System.Text.RegularExpressions.Regex
                .Matches(source, @"DefDatabase<(\w+)>")
                .Select(m => m.Groups[1].Value)
                .Distinct()
                .ToList();
            var allowedTypes = new HashSet<string>(StringComparer.Ordinal)
            {
                "RecipeDef", "ThingDef", "WorkTypeDef", "ResearchProjectDef",
            };
            foreach (var t in queried)
            {
                Assert.True(allowedTypes.Contains(t),
                    $"lookup_defs queries unexpected DefDatabase<{t}>");
            }
            Assert.NotEmpty(queried);
        }

        /// <summary>
        /// Iteration-7 guard: draft_pawn is a legitimate combat call-up ONLY. It must
        /// never expose health editing (the RIMAPI edit/status endpoint mixes draft with
        /// kill/resurrect — that flag stays off our surface entirely).
        /// </summary>
        [Fact]
        public void DraftPawnHasNoHealthOrKillFields()
        {
            string source = File.ReadAllText(Path.Combine(ToolsDir, "DraftPawnTool.cs"));

            // The tool toggles draft state and nothing else.
            Assert.Contains("RejectExtra(args, \"pawn_id\", \"drafted\")", source, StringComparison.Ordinal);
            Assert.Contains("drafter.Drafted", source, StringComparison.Ordinal);

            // No kill/resurrect/health-editing fields may appear anywhere in the tool.
            foreach (var forbidden in new[] { "kill", "resurrect", "revive", "hitpoints", "HitPoints", "damage", "Damage" })
            {
                Assert.False(
                    Regex.IsMatch(source, $@"\b{forbidden}\b", RegexOptions.IgnoreCase),
                    $"draft_pawn touches forbidden field '{forbidden}'");
            }
            // "health" as an argument/field name is forbidden (comments about health checks
            // are fine only via pawn.Downed — assert no "health" schema property exists).
            Assert.False(
                Regex.IsMatch(source, @"[""']health[""']\s*=", RegexOptions.IgnoreCase),
                "draft_pawn exposes a health argument/property");
        }

        /// <summary>
        /// Iteration-7 guard: order_pawn must validate kind against the extended whitelist
        /// in BOTH the schema enum and the runtime check, and the unknown-kind error must
        /// list every allowed kind.
        /// </summary>
        [Fact]
        public void OrderPawnValidatesExtendedKindWhitelist()
        {
            string source = File.ReadAllText(Path.Combine(ToolsDir, "OrderPawnTool.cs"));

            foreach (var kind in new[] { "goto", "harvest", "tend", "deconstruct", "build",
                                         "rest_in_bed", "equip", "haul_to_stockpile" })
            {
                Assert.True(
                    source.Contains($"\"{kind}\"", StringComparison.Ordinal),
                    $"order_pawn lost kind '{kind}'");
            }
            Assert.Contains("unknown kind", source, StringComparison.Ordinal);
            Assert.Contains("allowed: goto, harvest, tend, deconstruct, build, rest_in_bed, equip, haul_to_stockpile",
                source, StringComparison.Ordinal);
            // The new kinds must reject the legacy target arguments.
            Assert.Contains("rest_in_bed takes no target", source, StringComparison.Ordinal);
            Assert.Contains("equip requires item_def or item_id", source, StringComparison.Ordinal);
            Assert.Contains("haul_to_stockpile requires item_id", source, StringComparison.Ordinal);
        }

        /// <summary>
        /// Iteration-7 guard: get_pawn_details must cap its mood output — top-N sources
        /// only, never a full thought dump (ThoughtDef surface stays off the tool).
        /// </summary>
        [Fact]
        public void GetPawnDetailsCapsMoodOutput()
        {
            string source = File.ReadAllText(Path.Combine(ToolsDir, "GetPawnDetailsTool.cs"));

            // Mood sources must be capped (Take(N) with N <= 5) and needs filtered (< 0.5).
            var takes = Regex.Matches(source, @"Take\((\d+)\)")
                .Select(m => int.Parse(m.Groups[1].Value)).ToList();
            Assert.NotEmpty(takes);
            Assert.All(takes, n => Assert.True(n <= 5, $"get_pawn_details Take({n}) exceeds the compact cap"));
            Assert.Contains("0.5f", source, StringComparison.Ordinal);   // needs < 0.5 filter
            Assert.Contains("mood_sources", source, StringComparison.Ordinal);
            // No full-thought dump field may exist.
            foreach (var forbidden in new[] { "thoughts_full", "all_thoughts", "ThoughtDef" })
            {
                Assert.False(
                    source.Contains(forbidden, StringComparison.Ordinal),
                    $"get_pawn_details touches full-thought surface '{forbidden}'");
            }
        }

        /// <summary>
        /// Iteration-7 guard: the batch priority tool must report per-pawn partial success
        /// (results with ok/error per pawn), never an all-or-nothing failure.
        /// </summary>
        [Fact]
        public void SetWorkPriorityBatchReportsPartialSuccess()
        {
            string source = File.ReadAllText(Path.Combine(ToolsDir, "SetWorkPriorityBatchTool.cs"));
            Assert.Contains("ok_count", source, StringComparison.Ordinal);
            Assert.Contains("error_count", source, StringComparison.Ordinal);
            Assert.Contains("results", source, StringComparison.Ordinal);
            Assert.Contains("not found", source, StringComparison.Ordinal);
            Assert.Contains("is disabled for pawn", source, StringComparison.Ordinal);
        }

        /// <summary>
        /// Iteration-5 guard: get_pawns must validate kind against the contracted
        /// enum in BOTH the schema and the runtime check, and cap details=full.
        /// </summary>
        [Fact]
        public void GetPawnsValidatesKindAndDetails()
        {
            string source = File.ReadAllText(Path.Combine(ToolsDir, "GetPawnsTool.cs"));

            foreach (var kind in new[] { "colonists", "animals", "hostiles", "pawns", "all" })
            {
                Assert.True(
                    source.Contains($"\"{kind}\"", StringComparison.Ordinal),
                    $"get_pawns lost kind '{kind}'");
            }
            // Runtime rejection must list the allowed kinds in its error message.
            Assert.Contains("allowed: colonists, animals, hostiles, pawns, all", source, StringComparison.Ordinal);
            Assert.Contains("unknown kind", source, StringComparison.Ordinal);
            Assert.Contains("unknown details", source, StringComparison.Ordinal);
            // details=full must stay capped to at most 3 pawns.
            Assert.Contains("at most 3", source, StringComparison.Ordinal);
            // RejectExtra contract on its own argument set.
            Assert.Contains("RejectExtra(args, \"kind\", \"details\", \"limit\")", source, StringComparison.Ordinal);
        }

        /// <summary>
        /// Iteration-8 guard: designate_area validates kind whitelist, rejects extra args,
        /// enforces area limits via DesignateAreaOps, and forbids dangerous designations (MineVein/RemoveAll).
        /// </summary>
        [Fact]
        public void DesignateAreaValidatesKindWhitelist()
        {
            string source = File.ReadAllText(Path.Combine(ToolsDir, "DesignateAreaTool.cs"));
            string opsSource = File.ReadAllText(Path.Combine(ToolsDir, "DesignateAreaOps.cs"));
            string combined = source + "\n" + opsSource;

            foreach (var kind in new[] { "mine", "harvest", "hunt", "deconstruct" })
            {
                Assert.True(
                    source.Contains($"\"{kind}\"", StringComparison.Ordinal),
                    $"designate_area whitelist lost kind '{kind}'");
            }

            Assert.Contains("unknown kind", source, StringComparison.Ordinal);
            Assert.Contains("allowed: mine, harvest, hunt, deconstruct", source, StringComparison.Ordinal);
            Assert.Contains("area too large", combined, StringComparison.Ordinal);
            Assert.Contains("RejectExtra(args, \"kind\", \"rect\", \"dry_run\", \"x1\", \"z1\", \"x2\", \"z2\")", source, StringComparison.Ordinal);

            Assert.DoesNotContain("DesignationDefOf.MineVein", combined, StringComparison.Ordinal);
            Assert.DoesNotContain("RemoveAllDesignationsOn", combined, StringComparison.Ordinal);

            // Mine is a cell-indexed designation (TargetType.Cell). DesignationOn(Thing, Mine)
            // causes RimWorld 1.6 to write Log.Error("Designations of type Mine are indexed by location only...")
            // and return null. DesignationAt(cell, Mine) must be used instead.
            Assert.DoesNotContain("DesignationOn(mineable", source, StringComparison.Ordinal);
        }

        /// <summary>
        /// Iteration-8 guard: designate_area defaults dry_run to true for deconstruct and reports would_designate.
        /// </summary>
        [Fact]
        public void DesignateAreaDeconstructDryRunDefault()
        {
            string source = File.ReadAllText(Path.Combine(ToolsDir, "DesignateAreaTool.cs"));

            Assert.Contains("lowerKind == \"deconstruct\"", source, StringComparison.Ordinal);
            Assert.Contains("dryRunDefault", source, StringComparison.Ordinal);
            Assert.Matches(@"dryRunDefault\s*=\s*\(?lowerKind\s*==\s*""deconstruct""", source);
            Assert.Contains("would_designate", source, StringComparison.Ordinal);
        }

        /// <summary>
        /// Iteration-8 guard: set_forbidden requires exactly one selector (rect or thing_ids),
        /// validates integer thing_ids, rejects extra arguments, calls SetForbidden without warnOnFail,
        /// and has no faction gate.
        /// </summary>
        [Fact]
        public void SetForbiddenSelectorContract()
        {
            string source = File.ReadAllText(Path.Combine(ToolsDir, "SetForbiddenTool.cs"));

            Assert.Contains("exactly one selector", source, StringComparison.Ordinal);
            Assert.Contains("thing_ids must be an array of integers", source, StringComparison.Ordinal);
            Assert.Contains("RejectExtra(args, \"rect\", \"thing_ids\", \"forbidden\", \"x1\", \"z1\", \"x2\", \"z2\")", source, StringComparison.Ordinal);
            Assert.Contains("SetForbidden(forbidden, warnOnFail: false)", source, StringComparison.Ordinal);

            Assert.DoesNotContain("Faction.OfPlayer", source, StringComparison.Ordinal);
        }

        /// <summary>
        /// Iteration-8 guard: read tools enforce compact caps and required query methods.
        /// </summary>
        [Fact]
        public void WorldReadToolsCompactCaps()
        {
            string roomsSource = File.ReadAllText(Path.Combine(ToolsDir, "GetRoomsTool.cs"));

            Assert.Contains("Take(40)", roomsSource, StringComparison.Ordinal);
        }
    }
}
