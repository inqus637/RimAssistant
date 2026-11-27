using System;
using System.IO;
using Xunit;

namespace RimAssistant.Tests
{
    /// <summary>
    /// Source-gate tests verifying Window_AIChat.cs adheres to UI defect fixes:
    /// 1. Enter key handling checks shift/delegates to ChatInputOps.ShouldSendOnKeyDown for multiline newline support.
    /// 2. Busy banner resets automatically based on AgentHttpServer.AgentBusy state.
    /// 3. DoSend busy-branch semantics are preserved (no-op on busy without clearing input text).
    /// </summary>
    public class ChatInputUiGuardTests
    {
        private static readonly string SourceDir = FindSourceDir();

        private static string FindSourceDir()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                var candidate = Path.Combine(dir.FullName, "Source");
                if (Directory.Exists(candidate))
                {
                    return candidate;
                }
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException("Source directory not found from " + AppContext.BaseDirectory);
        }

        [Fact]
        public void WindowAIChat_EnterHandler_UsesChatInputOpsAndChecksShift()
        {
            string path = Path.Combine(SourceDir, "UI", "Window_AIChat.cs");
            Assert.True(File.Exists(path), "Window_AIChat.cs must exist at " + path);
            string content = File.ReadAllText(path);

            Assert.Contains("ChatInputOps.ShouldSendOnKeyDown", content);
            Assert.Contains("ev.shift", content);
        }

        [Fact]
        public void WindowAIChat_BusyBanner_ResetsOnAgentNotBusy()
        {
            string path = Path.Combine(SourceDir, "UI", "Window_AIChat.cs");
            Assert.True(File.Exists(path), "Window_AIChat.cs must exist at " + path);
            string content = File.ReadAllText(path);

            Assert.Contains("!AgentHttpServer.AgentBusy", content);
            Assert.Contains("ChatInputOps.ShouldShowBusyBanner", content);
        }

        [Fact]
        public void WindowAIChat_DoSend_PreservesBusyBranchSemantics()
        {
            string path = Path.Combine(SourceDir, "UI", "Window_AIChat.cs");
            Assert.True(File.Exists(path), "Window_AIChat.cs must exist at " + path);
            string content = File.ReadAllText(path);

            int doSendIdx = content.IndexOf("void DoSend()", StringComparison.Ordinal);
            Assert.True(doSendIdx > 0, "DoSend method must exist");

            string doSendBody = content.Substring(doSendIdx);

            int busyCheckIdx = doSendBody.IndexOf("AgentHttpServer.AgentBusy", StringComparison.Ordinal);
            Assert.True(busyCheckIdx > 0, "DoSend must check AgentHttpServer.AgentBusy");

            int returnAfterBusyIdx = doSendBody.IndexOf("return;", busyCheckIdx, StringComparison.Ordinal);
            Assert.True(returnAfterBusyIdx > busyCheckIdx, "DoSend busy branch must return early");

            int clearTextIdx = doSendBody.IndexOf("_inputText = string.Empty;", StringComparison.Ordinal);
            Assert.True(clearTextIdx > returnAfterBusyIdx, "Input text clearing must occur only after busy check passed");
        }
    }
}
