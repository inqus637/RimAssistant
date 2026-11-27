using System;
using System.IO;
using System.Text.RegularExpressions;
using RimAssistant.Tools;
using Xunit;

namespace RimAssistant.Tests
{
    public class DesignateAreaExtensionsGateTests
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

        private static string ReadToolSource(string fileName)
        {
            string path = Path.Combine(FindRepoDir(), "Source", "Tools", fileName);
            Assert.True(File.Exists(path), $"Tool file must exist: {path}");
            return File.ReadAllText(path);
        }

        [Fact]
        public void DesignateArea_SourceGate_ContainsRequiredExtensions()
        {
            string source = ReadToolSource("DesignateAreaTool.cs");

            Assert.Contains("RoofDesignationOps.", source, StringComparison.Ordinal);
            Assert.Contains("SlaughterDesignationOps.", source, StringComparison.Ordinal);
            Assert.Contains("HuntingReadinessOps.", source, StringComparison.Ordinal);
            Assert.Contains("HuntingReadinessOps.NotReadyNote", source, StringComparison.Ordinal);
            Assert.Contains("areaManager.BuildRoof", source, StringComparison.Ordinal);
            Assert.Contains("DesignationDefOf.Slaughter", source, StringComparison.Ordinal);
            Assert.Contains("WorkGiver_HunterHunt.HasHuntingWeapon(", source, StringComparison.Ordinal);
            Assert.Contains("hunting_ready", source, StringComparison.Ordinal);
            Assert.Contains("colonists_with_hunting_weapon", source, StringComparison.Ordinal);
        }

        [Fact]
        public void DesignateArea_SourceGate_DoesNotContainForbiddenMembers()
        {
            string source = ReadToolSource("DesignateAreaTool.cs");

            Assert.DoesNotContain("roofGrid.SetRoof", source, StringComparison.Ordinal);
            Assert.DoesNotContain("areaTypes", source, StringComparison.Ordinal);
            Assert.DoesNotContain("DesignatorDatabase", source, StringComparison.Ordinal);
            Assert.DoesNotContain("Designator_AreaBuildRoof(", source, StringComparison.Ordinal);
        }

        [Fact]
        public void DesignateArea_SourceGate_FreeColonists_OccursExactlyOnce()
        {
            string source = ReadToolSource("DesignateAreaTool.cs");
            var matches = Regex.Matches(source, @"\bFreeColonists\b");
            Assert.Single(matches);
        }

        [Fact]
        public void DesignateArea_SchemaEnum_ContainsRoofAndSlaughter()
        {
            string source = ReadToolSource("DesignateAreaTool.cs");
            var enumMatch = Regex.Match(source, @"@enum\s*=\s*new\[\]\s*\{([^}]+)\}");
            Assert.True(enumMatch.Success, "Schema @enum must be defined");
            string enumContent = enumMatch.Groups[1].Value;
            Assert.Contains("\"roof\"", enumContent, StringComparison.Ordinal);
            Assert.Contains("\"slaughter\"", enumContent, StringComparison.Ordinal);
        }

        [Fact]
        public void DesignateArea_Description_RemainsUnchanged()
        {
            string source = ReadToolSource("DesignateAreaTool.cs");
            var match = Regex.Match(source, @"Description\s*=>\s*""([^""]+)""");
            Assert.True(match.Success, "Description must be present in DesignateAreaTool.cs");
            Assert.Equal(
                "Designates mining, harvesting, hunting or deconstruction over a rect up to 40x40 cells. Deconstruct previews unless dry_run is false.",
                match.Groups[1].Value);
        }
    }
}
