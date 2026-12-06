using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace RimAssistant.Tests
{
    public class BedrollSurrogateGuardTests
    {
        private static readonly string RepoDir = FindRepoDir();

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

        [Fact]
        public void ToolsAndUiFiles_ContainingBedroll_MustEnforceSurrogateBanInProjectContext()
        {
            var scanDirs = new List<string>
            {
                Path.Combine(RepoDir, "Source", "Tools")
            };

            string uiDir = Path.Combine(RepoDir, "Source", "UI");
            if (Directory.Exists(uiDir))
            {
                scanDirs.Add(uiDir);
            }

            var csFiles = scanDirs
                .SelectMany(d => Directory.GetFiles(d, "*.cs", SearchOption.AllDirectories))
                .ToList();

            Assert.NotEmpty(csFiles);

            foreach (var file in csFiles)
            {
                string text = File.ReadAllText(file);
                if (text.Contains("Bedroll", StringComparison.OrdinalIgnoreCase))
                {
                    bool hasSurrogateBan = text.Contains("SurrogatePairs") ||
                                          text.Contains("bedroll is forbidden in the project");

                    Assert.True(
                        hasSurrogateBan,
                        $"{Path.GetFileName(file)} contains 'Bedroll' but does not enforce surrogate ban in project context (missing 'SurrogatePairs' or 'bedroll is forbidden in the project')");
                }
            }
        }

        [Fact]
        public void PlaceBlueprintTool_DoesNotFilterProjectByStage()
        {
            string path = Path.Combine(RepoDir, "Source", "Tools", "PlaceBlueprintTool.cs");
            Assert.True(File.Exists(path), "PlaceBlueprintTool.cs must exist at " + path);
            string text = File.ReadAllText(path);
            Assert.DoesNotContain("Stage == ConstructionStage.Placed", text);
        }
    }
}
