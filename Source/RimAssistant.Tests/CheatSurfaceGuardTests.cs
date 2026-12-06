using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace RimAssistant.Tests
{
    /// <summary>
    /// Guard tests verifying the cheat tools surface, argument validation, and forbidden operation absence.
    /// </summary>
    public class CheatSurfaceGuardTests
    {
        private static readonly string CheatsDir = FindCheatsDir();

        private static string FindCheatsDir()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                var candidate = Path.Combine(dir.FullName, "Source", "Tools", "Cheats");
                if (Directory.Exists(candidate))
                {
                    return candidate;
                }
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException("Source/Tools/Cheats directory not found from " + AppContext.BaseDirectory);
        }

        private static readonly HashSet<string> ExpectedCheatToolNames = new HashSet<string>(StringComparer.Ordinal)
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

        private static readonly string[] ForbiddenWordsOnSurface =
        {
            "kill", "load", "quit", "console", "resurrect", "dev_console"
        };

        private sealed class CheatToolSurface
        {
            public string File;
            public string Name;
            public string Description;
            public string Content;
        }

        private static List<CheatToolSurface> ParseCheatToolSurfaces()
        {
            var surfaces = new List<CheatToolSurface>();
            foreach (var file in Directory.GetFiles(CheatsDir, "*Tool.cs").OrderBy(f => f))
            {
                string text = File.ReadAllText(file);
                var nameMatch = Regex.Match(text, "Name\\s*=>\\s*\"([^\"]+)\"");
                var descMatch = Regex.Match(text, "Description\\s*=>\\s*\"([^\"]+)\"");

                surfaces.Add(new CheatToolSurface
                {
                    File = Path.GetFileName(file),
                    Name = nameMatch.Success ? nameMatch.Groups[1].Value : null,
                    Description = descMatch.Success ? descMatch.Groups[1].Value : null,
                    Content = text
                });
            }
            return surfaces;
        }

        [Fact]
        public void ExactlyEightCheatToolsExist()
        {
            var surfaces = ParseCheatToolSurfaces();
            Assert.Equal(8, surfaces.Count);
            var names = surfaces.Select(s => s.Name).OrderBy(n => n).ToList();
            Assert.Equal(ExpectedCheatToolNames.OrderBy(n => n).ToList(), names);
        }

        [Fact]
        public void EveryCheatToolDeclaresNameAndDescription()
        {
            var surfaces = ParseCheatToolSurfaces();
            foreach (var s in surfaces)
            {
                Assert.False(string.IsNullOrWhiteSpace(s.Name), $"{s.File} missing Name");
                Assert.False(string.IsNullOrWhiteSpace(s.Description), $"{s.File} missing Description");
            }
        }

        [Fact]
        public void NoForbiddenWordsOnCheatToolSurface()
        {
            var surfaces = ParseCheatToolSurfaces();
            foreach (var s in surfaces)
            {
                string surfaceText = (s.Name + " " + s.Description).ToLowerInvariant();
                foreach (var forbidden in ForbiddenWordsOnSurface)
                {
                    Assert.False(
                        Regex.IsMatch(surfaceText, $@"\b{forbidden}\b"),
                        $"{s.File}: forbidden word '{forbidden}' found on surface ({surfaceText})");
                }
            }
        }

        [Fact]
        public void EveryCheatToolUsesRejectExtra()
        {
            var surfaces = ParseCheatToolSurfaces();
            foreach (var s in surfaces)
            {
                Assert.True(
                    s.Content.Contains("ToolArgs.RejectExtra(args", StringComparison.Ordinal),
                    $"{s.File} does not invoke ToolArgs.RejectExtra");
            }
        }

        [Fact]
        public void ToolRegistryCheatsDeclaresRegistrationAndLookup()
        {
            string cheatsFile = Path.Combine(CheatsDir, "ToolRegistry.Cheats.cs");
            Assert.True(File.Exists(cheatsFile), "ToolRegistry.Cheats.cs must exist");

            string text = File.ReadAllText(cheatsFile);
            Assert.Contains("RegisterCheatTools()", text, StringComparison.Ordinal);
            Assert.Contains("IsCheatTool(string name)", text, StringComparison.Ordinal);
            Assert.DoesNotContain("SyncCheatTools", text, StringComparison.Ordinal);

            foreach (var name in ExpectedCheatToolNames)
            {
                Assert.Contains($"\"{name}\"", text, StringComparison.Ordinal);
            }

            string mainRegistryFile = Path.Combine(Path.GetDirectoryName(CheatsDir), "ToolRegistry.cs");
            Assert.True(File.Exists(mainRegistryFile), "ToolRegistry.cs must exist");
            string mainText = File.ReadAllText(mainRegistryFile);
            Assert.Contains("RegisterCheatTools()", mainText, StringComparison.Ordinal);
            Assert.Contains("EnableCheats", mainText, StringComparison.Ordinal);
        }
    }
}
