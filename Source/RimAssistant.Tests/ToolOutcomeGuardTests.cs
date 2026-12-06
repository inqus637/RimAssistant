using System;
using System.IO;
using Xunit;

namespace RimAssistant.Tests
{
    /// <summary>
    /// Source-gate tests for ToolOutcome and dev tools gating invariants (items 25 and 26).
    /// Enforces:
    /// 1. dev/exec_tool in AgentHttpServer.cs uses ToolOutcome.IsOk, emits tool_ok and status in data,
    ///    and maintains success: true (HTTP 200) envelope for conveyor smoke_test compatibility;
    /// 2. HandleAutomationsPostAsync has the 'dev tools disabled' 403 gate before reading body;
    /// 3. HandleAutomationsGetAsync and HandleGoalsGetAsync do NOT contain the dev gate (ratchet against accidental closure of GET).
    /// </summary>
    public class ToolOutcomeGuardTests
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

        private static string ReadServerSource()
        {
            string serverPath = Path.Combine(SourceDir, "Core", "AgentHttpServer.cs");
            Assert.True(File.Exists(serverPath), $"AgentHttpServer.cs must exist at {serverPath}");
            return File.ReadAllText(serverPath);
        }

        private static string ExtractMethod(string content, string methodHeader, string nextMethodHeader)
        {
            int start = content.IndexOf(methodHeader, StringComparison.Ordinal);
            Assert.True(start >= 0, $"Method header '{methodHeader}' not found in AgentHttpServer.cs");

            int end = string.IsNullOrEmpty(nextMethodHeader)
                ? content.Length
                : content.IndexOf(nextMethodHeader, start + methodHeader.Length, StringComparison.Ordinal);
            Assert.True(end > start, $"Next method header '{nextMethodHeader}' not found following '{methodHeader}'");

            return content.Substring(start, end - start);
        }

        [Fact]
        public void HandleDevExecTool_ContainsToolOk_ToolOutcomeIsOk_AndPreservesHttp200()
        {
            string content = ReadServerSource();
            string methodBody = ExtractMethod(content,
                "private async Task HandleDevExecToolAsync",
                "private class ActionDispatchResult");

            // Must invoke ToolOutcome.IsOk and ToolOutcome.StatusOf
            Assert.Contains("ToolOutcome.IsOk", methodBody);
            Assert.Contains("ToolOutcome.StatusOf", methodBody);

            // Must include tool_ok and status in data DTO
            Assert.Contains("tool_ok =", methodBody);
            Assert.Contains("status =", methodBody);

            // Must preserve original fields: tool, cheat, result
            Assert.Contains("tool = name", methodBody);
            Assert.Contains("cheat = isCheat", methodBody);
            Assert.Contains("result = parsedResult", methodBody);

            // Must preserve transport success (ApiResult.Ok with data) for conveyor compatibility
            Assert.Contains("ApiResult<object>.Ok(data)", methodBody);

            // Must contain architectural justification comment referencing smoke_test or conveyor
            Assert.Contains("smoke_test.py", methodBody);
        }

        [Fact]
        public void HandleAutomationsPost_ContainsDevToolsDisabledGate()
        {
            string content = ReadServerSource();
            string methodBody = ExtractMethod(content,
                "private async Task HandleAutomationsPostAsync",
                null);

            // Dev tools gate must be present
            Assert.Contains("EnableDevTools", methodBody);
            Assert.Contains("\"dev tools disabled\"", methodBody);
            Assert.Contains("403", methodBody);

            // Gate must occur before reading body
            int gateIdx = methodBody.IndexOf("\"dev tools disabled\"", StringComparison.Ordinal);
            int readBodyIdx = methodBody.IndexOf("ReadRequestBodyAsync", StringComparison.Ordinal);
            Assert.True(gateIdx >= 0, "'dev tools disabled' check must exist");
            Assert.True(readBodyIdx >= 0, "ReadRequestBodyAsync must exist");
            Assert.True(gateIdx < readBodyIdx, "Dev tools gate must precede reading request body");
        }

        [Fact]
        public void AutomationsAndGoalsGet_DoNotContainDevGate_RatchetAgainstAccidentalGating()
        {
            string content = ReadServerSource();

            string getAutomations = ExtractMethod(content,
                "private async Task HandleAutomationsGetAsync",
                "private async Task HandleGoalsGetAsync");

            string getGoals = ExtractMethod(content,
                "private async Task HandleGoalsGetAsync",
                "private async Task HandleAutomationsPostAsync");

            // GET /api/v1/automations must NOT have dev gate
            Assert.DoesNotContain("EnableDevTools", getAutomations);
            Assert.DoesNotContain("dev tools disabled", getAutomations);

            // GET /api/v1/goals must NOT have dev gate
            Assert.DoesNotContain("EnableDevTools", getGoals);
            Assert.DoesNotContain("dev tools disabled", getGoals);
        }
    }
}
