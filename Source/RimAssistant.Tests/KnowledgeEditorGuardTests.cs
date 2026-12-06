using System;
using System.IO;
using Xunit;

namespace RimAssistant.Tests
{
    /// <summary>
    /// Guard tests for Knowledge Editor window, ModSettings integration, and Dev endpoints.
    /// Pure BCL static source code parsing tests (no Verse code in tests).
    /// </summary>
    public class KnowledgeEditorGuardTests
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
        public void WindowKnowledgeEditor_ContainsRequiredPatterns()
        {
            string editorPath = Path.Combine(SourceDir, "UI", "Window_KnowledgeEditor.cs");
            Assert.True(File.Exists(editorPath), "Window_KnowledgeEditor.cs must exist at " + editorPath);

            string content = File.ReadAllText(editorPath);

            // (1) Window_KnowledgeEditor.cs contains "GUI.TextArea" and "BeginScrollView" (multiline+scroll) and windowTitle "KnowledgeEditor"
            Assert.Contains("GUI.TextArea", content);
            Assert.Contains("BeginScrollView", content);
            Assert.Contains("windowTitle", content);
            Assert.Contains("\"KnowledgeEditor\"", content);

            // (2) contains "900f" and "700f"
            Assert.Contains("900f", content);
            Assert.Contains("700f", content);
        }

        [Fact]
        public void WindowKnowledgeEditor_PreservesSourceAndConfirmsRestore()
        {
            string editorPath = Path.Combine(SourceDir, "UI", "Window_KnowledgeEditor.cs");
            string content = File.ReadAllText(editorPath);

            // Editing a built-in seed entry must not turn it into an always-injected USER NOTE.
            Assert.Contains("TryUpsertPreservingSource", content);
            // Restore defaults overwrites same-topic entries — require a second click.
            Assert.Contains("_confirmRestore", content);
            // Persistence failures must not be reported as success.
            Assert.Contains("KnowledgeStore.Save()", content);
        }

        [Fact]
        public void AgentHttpServer_DevSaveUserNoteUsesKnowledgeGuard()
        {
            string serverPath = Path.Combine(SourceDir, "Core", "AgentHttpServer.cs");
            string content = File.ReadAllText(serverPath);

            int start = content.IndexOf("private async Task HandleDevSaveUserNoteAsync", StringComparison.Ordinal);
            Assert.True(start >= 0, "HandleDevSaveUserNoteAsync not found");
            int end = content.IndexOf("private async Task HandleDevWindowsAsync", start, StringComparison.Ordinal);
            Assert.True(end > start, "HandleDevSaveUserNoteAsync end not found");
            string body = content.Substring(start, end - start);

            Assert.Contains("KnowledgeGuard.RejectForbiddenWords", body);
        }

        [Fact]
        public void AgentHttpServer_ContainsDevEndpoints()
        {
            string serverPath = Path.Combine(SourceDir, "Core", "AgentHttpServer.cs");
            Assert.True(File.Exists(serverPath), "AgentHttpServer.cs must exist at " + serverPath);

            string content = File.ReadAllText(serverPath);

            // (3) AgentHttpServer.cs contains "dev/open_knowledge_editor" and "dev/windows"
            Assert.Contains("dev/open_knowledge_editor", content);
            Assert.Contains("dev/windows", content);
        }

        [Fact]
        public void RimAssistantMod_ContainsEditKnowledgeBase()
        {
            string modPath = Path.Combine(SourceDir, "RimAssistant_Mod.cs");
            Assert.True(File.Exists(modPath), "RimAssistant_Mod.cs must exist at " + modPath);

            string content = File.ReadAllText(modPath);

            // (4) RimAssistant_Mod.cs contains "Edit knowledge base"
            Assert.Contains("Edit knowledge base", content);
        }
    }
}
