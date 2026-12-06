using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using RimAssistant.Agent;
using Xunit;

namespace RimAssistant.Tests
{
    /// <summary>
    /// Static gate tests for AgentLoop SystemPrompt v9.
    /// Verifies static tool references against the tool registry, conditional assembly invariants,
    /// absence of deprecated sections, and literal character budget.
    /// </summary>
    public class PromptV9GateTests
    {
        private static readonly string AgentLoopPath = FindAgentLoopPath();
        private static readonly string PromptSourcePath = FindPromptSourcePath();
        private static readonly string ToolsDir = FindToolsDir();

        private static readonly HashSet<string> NonToolAllowlist = new HashSet<string>(StringComparer.Ordinal)
        {
            "dry_run",
            "bill_id",
            "rest_in_bed",
            "nearest_shift",
            "forbidden_count",
            "tool_calls"
        };

        private static readonly Regex ToolIdentifierRegex = new Regex(
            @"\b[a-z][a-z0-9]*(?:_[a-z0-9]+)+\b",
            RegexOptions.Compiled);

        private static string FindAgentLoopPath()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                var candidate = Path.Combine(dir.FullName, "Source", "Agent", "AgentLoop.cs");
                if (File.Exists(candidate))
                {
                    return candidate;
                }
                dir = dir.Parent;
            }
            throw new FileNotFoundException("Source/Agent/AgentLoop.cs not found from " + AppContext.BaseDirectory);
        }

        private static string FindPromptSourcePath()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                var candidate = Path.Combine(dir.FullName, "Source", "Agent", "PromptSource.cs");
                if (File.Exists(candidate))
                {
                    return candidate;
                }
                dir = dir.Parent;
            }
            throw new FileNotFoundException("Source/Agent/PromptSource.cs not found from " + AppContext.BaseDirectory);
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

        private static string ReadAgentLoopSource()
        {
            return File.ReadAllText(AgentLoopPath);
        }

        private static string ReadPromptSource()
        {
            return File.ReadAllText(PromptSourcePath);
        }

        private static List<string> ExtractStringLiteralsOfSystemPrompt(string source)
        {
            int start = source.IndexOf("const string RussianBuiltin", StringComparison.Ordinal);
            if (start < 0)
            {
                start = source.IndexOf("const string SystemPrompt", StringComparison.Ordinal);
            }
            if (start < 0)
            {
                throw new InvalidOperationException("RussianBuiltin or SystemPrompt constant declaration not found in source");
            }

            int eq = source.IndexOf('=', start);
            if (eq < 0)
            {
                throw new InvalidOperationException("SystemPrompt assignment not found in AgentLoop.cs");
            }

            var literals = new List<string>();
            int idx = eq + 1;
            while (idx < source.Length)
            {
                while (idx < source.Length && char.IsWhiteSpace(source[idx]))
                {
                    idx++;
                }

                if (idx >= source.Length)
                {
                    break;
                }

                if (source[idx] == ';')
                {
                    break;
                }

                if (source[idx] == '+')
                {
                    idx++;
                    continue;
                }

                if (source[idx] == '"')
                {
                    idx++;
                    int strStart = idx;
                    while (idx < source.Length)
                    {
                        if (source[idx] == '\\')
                        {
                            idx += 2;
                            continue;
                        }
                        if (source[idx] == '"')
                        {
                            break;
                        }
                        idx++;
                    }
                    string lit = source.Substring(strStart, idx - strStart);
                    literals.Add(lit);
                    idx++;
                    continue;
                }

                break;
            }

            return literals;
        }

        private static string ExtractSystemPromptLiteral(string source)
        {
            var rawLiterals = ExtractStringLiteralsOfSystemPrompt(source);
            return string.Concat(rawLiterals.Select(l => Regex.Unescape(l)));
        }

        private static HashSet<string> ParseAllToolNames()
        {
            var toolNames = new HashSet<string>(StringComparer.Ordinal);
            string cheatsDir = Path.Combine(ToolsDir, "Cheats");

            foreach (var dir in new[] { ToolsDir, cheatsDir })
            {
                if (!Directory.Exists(dir))
                {
                    continue;
                }

                foreach (var file in Directory.GetFiles(dir, "*.cs"))
                {
                    string text = File.ReadAllText(file);
                    if (!Regex.IsMatch(text, @":\s*ITool\b"))
                    {
                        continue;
                    }

                    var match = Regex.Match(text, @"Name\s*=>\s*""([^""]+)""");
                    if (match.Success)
                    {
                        toolNames.Add(match.Groups[1].Value);
                    }
                }
            }

            return toolNames;
        }

        private static (string target, string replacement) ParseKnowledgeReplaceArgs(string agentLoopSource)
        {
            if (agentLoopSource.Contains("PromptSource.KnowledgeTargetRu"))
            {
                return (PromptSource.KnowledgeTargetRu, PromptSource.KnowledgeReplacementRu);
            }
            var match = Regex.Match(agentLoopSource, @"builtin\.Replace\s*\(\s*""([^""]+)""\s*,\s*""([^""]+)""\s*\)");
            if (match.Success)
            {
                return (Regex.Unescape(match.Groups[1].Value), Regex.Unescape(match.Groups[2].Value));
            }
            return (PromptSource.KnowledgeTargetRu, PromptSource.KnowledgeReplacementRu);
        }

        private static Dictionary<string, string> BuildAllFourPromptVariants()
        {
            string builtin = PromptSource.RussianBuiltin;

            var (knowledgeTarget, knowledgeReplacement) = ParseKnowledgeReplaceArgs(ReadAgentLoopSource());

            string cheatsOffKnowledgeOn = builtin;
            string cheatsOffKnowledgeOff = builtin.Replace(knowledgeTarget, knowledgeReplacement);
            string cheatsOnKnowledgeOn = PromptSource.ApplyCheat(builtin);
            string cheatsOnKnowledgeOff = PromptSource.ApplyCheat(builtin).Replace(knowledgeTarget, knowledgeReplacement);

            return new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["cheats-off_knowledge-on"] = cheatsOffKnowledgeOn,
                ["cheats-off_knowledge-off"] = cheatsOffKnowledgeOff,
                ["cheats-on_knowledge-on"] = cheatsOnKnowledgeOn,
                ["cheats-on_knowledge-off"] = cheatsOnKnowledgeOff,
            };
        }

        [Fact]
        public void AllToolIdentifierTokensInAllVariantsAreValidToolsOrAllowlisted()
        {
            var toolNames = ParseAllToolNames();
            Assert.Equal(70, toolNames.Count);

            var variants = BuildAllFourPromptVariants();
            Assert.Equal(4, variants.Count);

            foreach (var kvp in variants)
            {
                string variantName = kvp.Key;
                string prompt = kvp.Value;

                var matches = ToolIdentifierRegex.Matches(prompt);
                var tokens = new HashSet<string>(matches.Cast<Match>().Select(m => m.Value), StringComparer.Ordinal);

                foreach (var token in tokens)
                {
                    bool isAllowed = NonToolAllowlist.Contains(token) || toolNames.Contains(token);
                    Assert.True(isAllowed,
                        $"Prompt variant '{variantName}' contains token '{token}' which is neither in tool registry nor allowlist.");
                }
            }
        }

        [Fact]
        public void Prompt_DoesNotContainDeprecatedSubstrings()
        {
            var variants = BuildAllFourPromptVariants();
            foreach (var kvp in variants)
            {
                string variantName = kvp.Key;
                string prompt = kvp.Value;

                Assert.DoesNotContain("Tools by domain", prompt);
                Assert.DoesNotContain("Preserve perimeter trees", prompt);
            }
        }

        [Fact]
        public void CheatsAndKnowledgeConditionalVariantsMeetInvariants()
        {
            var variants = BuildAllFourPromptVariants();

            foreach (var kvp in variants)
            {
                string name = kvp.Key;
                string prompt = kvp.Value;

                Assert.Contains("### CORE CONSTRAINTS", prompt);
                Assert.Contains("### TOOL ROUTING & WORKFLOWS", prompt);
                Assert.DoesNotContain("SURVIVAL DOCTRINE", prompt);
                Assert.Contains("Answer concisely in the user's language.", prompt);

                Assert.Contains("Colony state is NOT in this prompt", prompt);
                Assert.Contains("History is the PAST", prompt);
                Assert.DoesNotContain("get_*/scan_*", prompt);
                Assert.Contains(">2 times in row", prompt);
                Assert.Contains("take ticks", prompt);
                Assert.Contains("Batch calls", prompt);
                Assert.Contains("tool_calls", prompt);
                Assert.Contains("zone ID 0 is valid", prompt);
                Assert.Contains("propose_rule", prompt);
                Assert.Contains("get_base_overview -> audit_colony_buildings -> find_build_location -> build_room -> place_in_room", prompt);
                Assert.Contains("get_farming_overview -> create_farm_plot/manage_farm", prompt);
                Assert.Contains("get_colony_needs", prompt);

                if (name.Contains("cheats-off"))
                {
                    Assert.Contains("changing game speed", prompt);
                    Assert.Contains("spawning things", prompt);
                    Assert.DoesNotContain("CHEAT MODE IS ACTIVE", prompt);
                }
                else if (name.Contains("cheats-on"))
                {
                    Assert.DoesNotContain("changing game speed", prompt);
                    Assert.DoesNotContain("spawning things", prompt);
                    Assert.Contains("Forbidden even in cheat mode", prompt);
                    Assert.Contains("CHEAT MODE IS ACTIVE", prompt);
                    Assert.Contains("tools spawn_thing, cheat_build, teleport_pawn, trigger_incident, set_speed, save_game, heal_pawn, spawn_pawn", prompt);
                }

                if (name.Contains("knowledge-off"))
                {
                    Assert.DoesNotContain("save_knowledge", prompt);
                    Assert.DoesNotContain("list_knowledge", prompt);
                    Assert.DoesNotContain("delete_knowledge", prompt);
                    Assert.Contains("get_playbook", prompt);
                }
                else if (name.Contains("knowledge-on"))
                {
                    Assert.Contains("list_knowledge", prompt);
                    Assert.Contains("get_playbook", prompt);
                    Assert.Contains("TWO-TURN", prompt);
                    Assert.Contains("save_knowledge", prompt);
                    Assert.Contains("delete_knowledge", prompt);
                    Assert.Contains("confirmation", prompt);
                }
            }
        }

        // Budget lowered to 2200 after the core cleanup (RU 1768 / EN 1705); the 600 lower bound protects against hollowing out into emptiness.
        [Fact]
        public void BuiltinPromptLiteralLength_IsWithin600And2200Chars()
        {
            string source = ReadPromptSource();
            string unescaped = ExtractSystemPromptLiteral(source);

            Assert.True(unescaped.Length <= 2200,
                $"Builtin SystemPrompt unescaped length {unescaped.Length} must be <= 2200 characters.");
            Assert.True(unescaped.Length >= 600,
                $"Builtin SystemPrompt unescaped length {unescaped.Length} is suspiciously short (expected >= 600 characters).");

            string english = PromptSource.EnglishBuiltin;
            Assert.True(english.Length <= 2200,
                $"EnglishBuiltin unescaped length {english.Length} must be <= 2200 characters.");
            Assert.True(english.Length >= 600,
                $"EnglishBuiltin unescaped length {english.Length} is suspiciously short (expected >= 600 characters).");
        }

        [Fact]
        public void DeletedMicroChecklists_AreAbsentFromEveryVariant()
        {
            var variants = BuildAllFourPromptVariants();
            var allPrompts = new List<string>(variants.Values) { PromptSource.EnglishBuiltin };

            // "haul_items" and "forbidden_count" were removed from deletedSubstrings: these two names are no longer a micro-checklist,
            // but a mandatory reference of the new material-availability rule (a forbidden item is not hauled and is not counted as a resource).
            string[] deletedSubstrings = new[]
            {
                "SURVIVAL DOCTRINE", "Post-build audit", "Post-build", "Zone hygiene", "\u0417\u043e\u043d\u0430-\u0433\u0438\u0433\u0438\u0435\u043d\u0430",
                "nearest_shift", "SteamGeyser", "survey_terrain", "check_build_site", "plan_building_site",
                "check_building_function", "dry_run", "list_work_tables",
                "add_bill", "update_bill", "suspend_bill", "remove_bill", "reorder_bill", "clear_table_bills",
                "get_world_markets", "get_diplomacy", "get_storage_status", "Bedroll", "\u0441\u0443\u0440\u0440\u043e\u0433\u0430\u0442\u044b", "surrogates",
                "rest_in_bed", "Hydroponics", "Firefight", "Bed Rest", "SolarGenerator", "Battery", "Geothermal",
                "set_work_priority", "set_research_priority", "propose_goal", "get_goals", "draft_pawn",
                "order_pawn tend", "0.25", "2900W", "40x40", "~2 solar", "Turrets", "Heater", "Sun Lamp",
                "parkas", "dusters", "Blight"
            };

            foreach (string prompt in allPrompts)
            {
                foreach (string deleted in deletedSubstrings)
                {
                    Assert.DoesNotContain(deleted, prompt);
                }
            }
        }

        [Fact]
        public void RuAndEnBuiltins_AreSynchronousOnTheSameSemanticPoints()
        {
            string russian = PromptSource.RussianBuiltin;
            string english = PromptSource.EnglishBuiltin;

            // Syncing RU and EN markers: the construction marker is updated to assess_build_site -> order_build -> get_project_status -> verify_project,
            // a pair of markers for the forbidden rule was added.
            string[] ruMarkers = new[]
            {
                "Colony state is NOT in this prompt",
                "History is the PAST",
                ">2 times in row",
                "Fact accuracy",
                "zone ID 0 is valid",
                "take ticks",
                "Batch calls",
                "independent",
                "tool_calls",
                "get_base_overview -> audit_colony_buildings -> find_build_location -> build_room -> place_in_room",
                "pawns ignore forbidden items",
                "get_farming_overview -> create_farm_plot/manage_farm",
                "Priorities (get_colony_needs): 1.Health -> 2.Food -> 3.Weapons -> 4.Apparel -> 5.Mood -> 6.Housing/benches",
                "propose_rule",
                "TWO-TURN",
                "save_knowledge",
                "delete_knowledge",
                "confirmation",
                "get_playbook",
                "### CORE CONSTRAINTS",
                "### TOOL ROUTING & WORKFLOWS"
            };

            string[] enMarkers = new[]
            {
                "Colony state is NOT in this prompt",
                "History is the PAST",
                ">2 times in row",
                "Fact accuracy",
                "zone ID 0 is valid",
                "take ticks",
                "Batch calls",
                "independent",
                "tool_calls",
                "get_base_overview -> audit_colony_buildings -> find_build_location -> build_room -> place_in_room",
                "pawns ignore forbidden items",
                "get_farming_overview -> create_farm_plot/manage_farm",
                "Priorities (get_colony_needs): 1.Health -> 2.Food -> 3.Weapons -> 4.Apparel -> 5.Mood -> 6.Housing/benches",
                "propose_rule",
                "TWO-TURN",
                "save_knowledge",
                "delete_knowledge",
                "confirmation",
                "get_playbook",
                "### CORE CONSTRAINTS",
                "### TOOL ROUTING & WORKFLOWS"
            };

            Assert.Equal(ruMarkers.Length, enMarkers.Length);

            for (int i = 0; i < ruMarkers.Length; i++)
            {
                Assert.Contains(ruMarkers[i], russian);
                Assert.Contains(enMarkers[i], english);
            }

            Assert.Equal(russian.Split('\n').Length, english.Split('\n').Length);

            int ruBullets = russian.Split('\n').Count(l => l.StartsWith("- "));
            int enBullets = english.Split('\n').Count(l => l.StartsWith("- "));
            Assert.Equal(ruBullets, enBullets);

            int ruSections = russian.Split('\n').Count(l => l.StartsWith("### "));
            int enSections = english.Split('\n').Count(l => l.StartsWith("### "));
            Assert.Equal(ruSections, enSections);
        }
    }
}
