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
    /// Guard tests for AgentLoop SystemPrompt v9.
    /// Statically parses Source/Agent/AgentLoop.cs (following the guard test pattern)
    /// to verify the presence of required sections, required markers,
    /// literal length bounds (2000..5200 chars), byte-for-byte StandardProhibition match,
    /// and absence of forbidden operations in the SURVIVAL DOCTRINE section.
    /// </summary>
    public class PromptV9Tests
    {
        private static readonly string AgentLoopPath = FindAgentLoopPath();
        private static readonly string PromptSourcePath = FindPromptSourcePath();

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
                // skip whitespace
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
                    // Terminating semicolon of constant assignment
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
                    idx++; // skip closing quote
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

        [Fact]
        public void AgentLoop_ContainsRequiredSections()
        {
            string prompt = PromptSource.RussianBuiltin;
            Assert.Contains("### CORE CONSTRAINTS", prompt);
            Assert.Contains("### TOOL ROUTING & WORKFLOWS", prompt);
            Assert.DoesNotContain("SURVIVAL DOCTRINE", prompt);
        }

        [Fact]
        public void AgentLoop_ContainsRequiredMarkers()
        {
            string prompt = PromptSource.RussianBuiltin;
            // get_colony_alerts, get_colony_needs, get_threat_summary were removed (the "Colony overview" line was removed as a checklist that code executes),
            // the construction chain is updated to assess_build_site -> order_build -> get_project_status -> verify_project,
            // markers of the new forbidden rule were added: set_forbidden, haul_items.
            string[] requiredMarkers = new[]
            {
                "lookup_defs",
                "get_base_overview -> audit_colony_buildings -> find_build_location -> build_room -> place_in_room",
                "set_forbidden",
                "haul_items",
                "place_blueprint",
                "get_farming_overview -> create_farm_plot/manage_farm",
                "zone ID 0 is valid",
                "propose_rule",
                "get_pawns",
                "tool_calls",
                "get_playbook",
                "get_knowledge",
                "save_knowledge",
                "delete_knowledge",
                "History is the PAST",
                "take ticks",
                "Batch calls",
                "confirmation",
                "Answer concisely in the user's language."
            };

            foreach (var marker in requiredMarkers)
            {
                Assert.Contains(marker, prompt);
            }
        }

        [Fact]
        public void SystemPrompt_LiteralLengthWithinBounds()
        {
            string source = ReadPromptSource();
            var rawLiterals = ExtractStringLiteralsOfSystemPrompt(source);
            string rawConcat = string.Concat(rawLiterals);
            string unescaped = ExtractSystemPromptLiteral(source);

            Assert.NotEmpty(rawLiterals);
            Assert.True(rawConcat.Length <= 2200, $"SystemPrompt raw literal length {rawConcat.Length} exceeds maximum allowed 2200 characters.");
            Assert.True(unescaped.Length <= 2200, $"SystemPrompt unescaped length {unescaped.Length} exceeds maximum allowed 2200 characters.");
            Assert.True(unescaped.Length >= 600, $"SystemPrompt length {unescaped.Length} is suspiciously short (expected >= 600 characters).");
        }

        [Fact]
        public void RoutingSection_DoesNotContainForbiddenOperationWords()
        {
            string prompt = PromptSource.RussianBuiltin;

            int sectionIndex = prompt.IndexOf("### TOOL ROUTING & WORKFLOWS", StringComparison.Ordinal);
            Assert.True(sectionIndex >= 0, "routing section missing");

            string section = prompt.Substring(sectionIndex);

            // The SURVIVAL DOCTRINE section is removed from the core, and the byte-exact StandardProhibition ban
            // lives in CORE CONSTRAINTS and is not subject to this check.
            // The word "save" is NOT checked by a separate regex: in the routing block it is legitimate
            // only inside the two-turn contract about save_knowledge («asks to save or delete knowledge»).
            string[] forbiddenWords = new[]
            {
                "kill", "spawn", "load", "quit", "console", "speed"
            };

            string[] forbiddenRussianStems = new[]
            {
                "\u0443\u0431\u0438\u0439\u0441\u0442\u0432", "\u043a\u043e\u043d\u0441\u043e\u043b\u044c", "\u0441\u043a\u043e\u0440\u043e\u0441\u0442"
            };

            string[] forbiddenPlainSubstrings = new[]
            {
                "save_game", "load_game", "quit_game", "dev_console",
                "spawn_thing", "spawn_pawn", "set_speed", "heal_pawn"
            };

            string lower = section.ToLowerInvariant();
            foreach (var forbidden in forbiddenWords)
            {
                Assert.False(Regex.IsMatch(lower, $@"\b{forbidden}\b"),
                    $"Forbidden word '{forbidden}' found in TOOL ROUTING & WORKFLOWS section.");
            }

            foreach (var stem in forbiddenRussianStems)
            {
                Assert.False(Regex.IsMatch(lower, stem),
                    $"Forbidden Russian stem '{stem}' found in TOOL ROUTING & WORKFLOWS section.");
            }

            foreach (var plain in forbiddenPlainSubstrings)
            {
                Assert.DoesNotContain(plain, lower);
            }
        }

        [Fact]
        public void BuildSystemPrompt_StandardProhibitionMatchesByteForByte()
        {
            string promptSource = ReadPromptSource();
            var stdProhibitionMatch = Regex.Match(promptSource, @"const string StandardProhibition\s*=\s*""([^""]+)"";");
            Assert.True(stdProhibitionMatch.Success, "StandardProhibition constant not found in PromptSource");

            string standardProhibition = stdProhibitionMatch.Groups[1].Value;
            string prompt = PromptSource.RussianBuiltin;
            Assert.Contains(standardProhibition, prompt);
        }

        [Fact]
        public void AgentLoop_ReferencesRussianBuiltin()
        {
            string agentLoopSource = ReadAgentLoopSource();
            Assert.Contains("PromptSource.RussianBuiltin", agentLoopSource);
        }
    }
}
