using System;
using System.IO;
using Xunit;

namespace RimAssistant.Tests
{
    public class LookupDefsCandidateGateTests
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

        private static string ReadToolSource() => File.ReadAllText(Path.Combine(RepoDir, "Source", "Tools", "LookupDefsTool.cs"));

        private static int Count(string text, string needle)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(needle))
                return 0;
            int count = 0;
            int index = 0;
            while ((index = text.IndexOf(needle, index, StringComparison.Ordinal)) != -1)
            {
                count++;
                index += needle.Length;
            }
            return count;
        }

        [Fact]
        public void LookupDefsTool_BuildingsCandidates_IncludeDesignationCategoryDefs()
        {
            string src = ReadToolSource();
            Assert.Contains("d.designationCategory != null", src);
            Assert.Equal(1, Count(src, "d.designationCategory"));
        }

        [Fact]
        public void LookupDefsTool_BuildingsCandidates_DoNotRequireCost()
        {
            string src = ReadToolSource();
            Assert.DoesNotContain("(d.costList != null || d.costStuffCount > 0)", src);
        }

        [Fact]
        public void LookupDefsTool_BuildingsCandidates_KeepNaturalRockExclusion()
        {
            string src = ReadToolSource();
            Assert.Contains("!d.building.isNaturalRock", src);
        }

        [Fact]
        public void LookupDefsTool_CostFilterNotDuplicatedInOtherBranches()
        {
            string src = ReadToolSource();
            Assert.Equal(1, Count(src, "costList != null ||"));
        }
    }
}
