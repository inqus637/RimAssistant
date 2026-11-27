using System;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace RimAssistant.Tests
{
    /// <summary>
    /// Source-gate tests verifying that the default LLM model name is unified across production sources
    /// via RimAssistantSettings.DefaultLlmModel, and that obsolete literals do not linger in production code.
    /// </summary>
    public class AuditLlmModelDefaultGateTests
    {
        private static readonly string RepoDir = FindRepoDir();
        private static readonly string SourceDir = Path.Combine(RepoDir, "Source");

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
        public void RimAssistantSettings_DefaultLlmModel_ConstantEqualsExpectedValue()
        {
            string settingsPath = Path.Combine(SourceDir, "RimAssistantSettings.cs");
            Assert.True(File.Exists(settingsPath), "RimAssistantSettings.cs must exist at " + settingsPath);

            string content = File.ReadAllText(settingsPath);
            var match = Regex.Match(content, @"public\s+const\s+string\s+DefaultLlmModel\s*=\s*""([^""]+)""\s*;");
            Assert.True(match.Success, "RimAssistantSettings must declare public const string DefaultLlmModel = \"...\";");
            Assert.Equal("qwen4-35b-a3b", match.Groups[1].Value);
        }

        [Fact]
        public void ProductionCode_DoesNotContain_ObsoleteLlmModelLiteral()
        {
            string testsDir = Path.Combine(SourceDir, "RimAssistant.Tests");
            string oldLiteral = "qwen3.8-flash-next" + "-nvfp4-nvfp4";

            var csFiles = Directory.EnumerateFiles(SourceDir, "*.cs", SearchOption.AllDirectories);
            int checkedFilesCount = 0;

            foreach (string file in csFiles)
            {
                // Skip files under Source/RimAssistant.Tests
                if (file.StartsWith(testsDir, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string content = File.ReadAllText(file);
                Assert.False(content.Contains(oldLiteral), $"Obsolete model literal '{oldLiteral}' found in {file}");
                checkedFilesCount++;
            }

            Assert.True(checkedFilesCount > 50, $"Expected to check multiple production .cs files, checked: {checkedFilesCount}");
        }

        [Theory]
        [InlineData("RimAssistantSettings.cs")]
        [InlineData("Agent/LlmClient.cs")]
        [InlineData("Core/AgentHttpServer.cs")]
        public void ProductionFiles_Contain_DefaultLlmModel_Identifier(string relativePath)
        {
            string filePath = Path.Combine(SourceDir, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(filePath), "Production file must exist: " + filePath);

            string content = File.ReadAllText(filePath);
            Assert.Contains("DefaultLlmModel", content);
        }
    }
}
