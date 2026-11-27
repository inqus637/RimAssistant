using System;
using System.IO;
using Xunit;

namespace RimAssistant.Tests
{
    /// <summary>
    /// Source-guard tests verifying that ClipboardHelper is integrated across all 3 editor windows
    /// and that the ImGui partial is excluded from the unit test project.
    /// </summary>
    public class ClipboardUiGuardTests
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
        public void WindowAIChat_ContainsHandleClipboardEventAndHint()
        {
            string path = Path.Combine(SourceDir, "UI", "Window_AIChat.cs");
            Assert.True(File.Exists(path), "Window_AIChat.cs must exist at " + path);
            string content = File.ReadAllText(path);

            Assert.Contains("ClipboardHelper.HandleClipboardEvent", content);
            Assert.Contains("Ctrl+C/V/X", content);
        }

        [Fact]
        public void WindowPromptEditor_ContainsHandleClipboardEventAndHint()
        {
            string path = Path.Combine(SourceDir, "UI", "Window_PromptEditor.cs");
            Assert.True(File.Exists(path), "Window_PromptEditor.cs must exist at " + path);
            string content = File.ReadAllText(path);

            Assert.Contains("ClipboardHelper.HandleClipboardEvent", content);
            Assert.Contains("Ctrl+C/V/X", content);
        }

        [Fact]
        public void WindowKnowledgeEditor_ContainsHandleClipboardEventAndHint()
        {
            string path = Path.Combine(SourceDir, "UI", "Window_KnowledgeEditor.cs");
            Assert.True(File.Exists(path), "Window_KnowledgeEditor.cs must exist at " + path);
            string content = File.ReadAllText(path);

            Assert.Contains("ClipboardHelper.HandleClipboardEvent", content);
            Assert.Contains("Ctrl+C/V/X", content);
        }

        [Fact]
        public void TestsCsproj_DoesNotLinkClipboardHelperImGui()
        {
            string csprojPath = Path.Combine(SourceDir, "RimAssistant.Tests", "RimAssistant.Tests.csproj");
            Assert.True(File.Exists(csprojPath), "RimAssistant.Tests.csproj must exist at " + csprojPath);
            string content = File.ReadAllText(csprojPath);

            Assert.Contains("ClipboardHelper.cs", content);
            Assert.DoesNotContain("ClipboardHelper.ImGui", content);
        }

        [Fact]
        public void ImGuiPartial_HasLinuxModifierFallback()
        {
            string path = Path.Combine(SourceDir, "UI", "ClipboardHelper.ImGui.cs");
            Assert.True(File.Exists(path), "ClipboardHelper.ImGui.cs must exist at " + path);
            string content = File.ReadAllText(path);

            Assert.Contains("Input.GetKey(KeyCode.LeftControl)", content);
            Assert.Contains("'\\u0003'", content);
            Assert.Contains("'\\u0016'", content);
            Assert.Contains("'\\u0018'", content);
            Assert.Contains("wl-paste", content);
            Assert.Contains("wl-copy", content);
            Assert.Contains("ResolveShortcut", content);
        }
    }
}
