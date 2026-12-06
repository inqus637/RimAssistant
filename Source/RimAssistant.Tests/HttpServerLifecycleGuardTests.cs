using System;
using System.IO;
using Xunit;

namespace RimAssistant.Tests
{
    /// <summary>
    /// Source-gate tests for audit items 22 and 24 (following MainThreadRectGuardTests):
    /// Checks the honest HTTP-server lifecycle, the localhost+127.0.0.1 prefixes,
    /// the port pre-check and the safe settings rollback on a restart failure.
    /// </summary>
    public class HttpServerLifecycleGuardTests
    {
        private static readonly string RepoDir = FindRepoDir();
        private static readonly string SourceDir = Path.Combine(RepoDir, "Source");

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

        [Fact]
        public void AgentHttpServer_StartReturnsBool_AndLogsHttpBindError()
        {
            string serverPath = Path.Combine(SourceDir, "Core", "AgentHttpServer.cs");
            Assert.True(File.Exists(serverPath), $"AgentHttpServer.cs must exist at {serverPath}");

            string content = File.ReadAllText(serverPath);

            // Start returns bool
            Assert.Contains("public bool Start()", content);

            // HttpListenerException logs http_bind to AgentLog
            Assert.Contains("AgentLog.Error(\"http_bind\"", content);

            // Prefixes are obtained via HttpPrefixPolicy
            Assert.Contains("HttpPrefixPolicy.PrefixesFor", content);
        }

        [Fact]
        public void AgentHttpServer_DevRestartHandler_ProbesPortBeforeWritingSettings_AndHasRollback()
        {
            string serverPath = Path.Combine(SourceDir, "Core", "AgentHttpServer.cs");
            Assert.True(File.Exists(serverPath), $"AgentHttpServer.cs must exist at {serverPath}");

            string content = File.ReadAllText(serverPath);

            int restartMethodIdx = content.IndexOf("private async Task HandleDevRestartServerAsync", StringComparison.Ordinal);
            Assert.True(restartMethodIdx >= 0, "private async Task HandleDevRestartServerAsync must exist in AgentHttpServer.cs");

            int nextMethodIdx = content.IndexOf("private async Task HandleDevExecToolAsync", restartMethodIdx, StringComparison.Ordinal);
            Assert.True(nextMethodIdx > restartMethodIdx, "HandleDevExecToolAsync must follow HandleDevRestartServerAsync");

            string restartMethod = content.Substring(restartMethodIdx, nextMethodIdx - restartMethodIdx);

            // HttpBindProbe.PortAvailable check
            int probeIdx = restartMethod.IndexOf("HttpBindProbe.PortAvailable", StringComparison.Ordinal);
            Assert.True(probeIdx >= 0, "HttpBindProbe.PortAvailable must be called in HandleDevRestartServerAsync");

            // WriteSettings must be called after probe
            int writeSettingsIdx = restartMethod.IndexOf("WriteSettings", StringComparison.Ordinal);
            Assert.True(writeSettingsIdx >= 0, "WriteSettings must be present in HandleDevRestartServerAsync");
            Assert.True(probeIdx < writeSettingsIdx, "HttpBindProbe.PortAvailable must be called BEFORE WriteSettings");

            // Must contain validation 400 error message
            Assert.Contains("validation: port", restartMethod);
            Assert.Contains("is not available", restartMethod);

            // Must contain rollback branch
            Assert.Contains("previousPort", restartMethod);
            Assert.Contains("rolled back to port", restartMethod);
        }

        [Fact]
        public void RimAssistant_Mod_ServerStarted_AssignedFromIsRunning_NotConstantTrue()
        {
            string modPath = Path.Combine(SourceDir, "RimAssistant_Mod.cs");
            Assert.True(File.Exists(modPath), $"RimAssistant_Mod.cs must exist at {modPath}");

            string content = File.ReadAllText(modPath);

            // _serverStarted assigned from AgentHttpServer.IsRunning
            Assert.Contains("_serverStarted = AgentHttpServer.IsRunning;", content);

            // _serverStarted is NOT assigned constant true
            Assert.DoesNotContain("_serverStarted = true;", content);
        }
    }
}
