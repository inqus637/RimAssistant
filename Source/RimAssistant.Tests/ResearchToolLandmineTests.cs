using System;
using System.IO;
using Xunit;

namespace RimAssistant.Tests
{
    public class ResearchToolLandmineTests
    {
        private static readonly string ToolsDir = FindToolsDir();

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
        public void SetResearchPriorityTool_ContainsRealSetCurrentProject_AndNoFakeLandmines()
        {
            string path = Path.Combine(ToolsDir, "SetResearchPriorityTool.cs");
            Assert.True(File.Exists(path), "SetResearchPriorityTool.cs must exist at " + path);

            string content = File.ReadAllText(path);
            Assert.Contains("SetCurrentProject", content);

            Assert.DoesNotContain("return true", content, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("not implemented", content, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("ProjectQueue", content);
        }
    }
}
