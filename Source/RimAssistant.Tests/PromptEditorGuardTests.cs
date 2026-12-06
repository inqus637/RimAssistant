using System;
using System.IO;
using Xunit;

namespace RimAssistant.Tests
{
    /// <summary>
    /// Guard tests for System Prompt Editor window, ModSettings integration, dev endpoints,
    /// and strict absence of dangerous server operations or forbidden word filters on user prompt.
    /// Pure BCL static source code parsing tests (no Verse code in tests).
    /// </summary>
    public class PromptEditorGuardTests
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
        public void WindowPromptEditor_ContainsRequiredPatterns()
        {
            string editorPath = Path.Combine(SourceDir, "UI", "Window_PromptEditor.cs");
            Assert.True(File.Exists(editorPath), "Window_PromptEditor.cs must exist at " + editorPath);

            string content = File.ReadAllText(editorPath);

            // (a) Window_PromptEditor.cs contains GUI.TextArea, BeginScrollView, "PromptEditor", 900f, 700f, "Reset to built-in", "Copy built-in", "20000", "CHEAT MODE IS ACTIVE"
            Assert.Contains("GUI.TextArea", content);
            Assert.Contains("BeginScrollView", content);
            Assert.Contains("PromptEditor", content);
            Assert.Contains("900f", content);
            Assert.Contains("700f", content);
            Assert.Contains("Reset to built-in", content);
            Assert.Contains("Copy built-in", content);
            Assert.Contains("20000", content);
            Assert.Contains("CHEAT MODE IS ACTIVE", content);
        }

        [Fact]
        public void RimAssistantMod_ContainsEditSystemPrompt()
        {
            string modPath = Path.Combine(SourceDir, "RimAssistant_Mod.cs");
            Assert.True(File.Exists(modPath), "RimAssistant_Mod.cs must exist at " + modPath);

            string content = File.ReadAllText(modPath);

            // (b) RimAssistant_Mod.cs contains "Edit system prompt"
            Assert.Contains("Edit system prompt", content);
        }

        [Fact]
        public void RimAssistantMod_ExposeBothEditorsWithoutScrollView()
        {
            string modPath = Path.Combine(SourceDir, "RimAssistant_Mod.cs");
            Assert.True(File.Exists(modPath), "RimAssistant_Mod.cs must exist at " + modPath);

            string content = File.ReadAllText(modPath);

            // Author decision (2026-10-23): the ModSettings page is a deterministic
            // two-column manual layout — no scroll view, no section nesting. Both editor
            // buttons are drawn unconditionally via Widgets.ButtonText on explicit rects
            // in the TOP row, before any column listing begins, so they are always
            // visible the moment the fixed-height window opens.
            Assert.DoesNotContain("BeginScrollView", content);
            Assert.DoesNotContain("BeginSection", content);

            int firstButtonDraw = content.IndexOf("Widgets.ButtonText(", StringComparison.Ordinal);
            int knowledgeBtn = content.IndexOf("Edit knowledge base", StringComparison.Ordinal);
            int promptBtn = content.IndexOf("Edit system prompt", StringComparison.Ordinal);
            int firstColumnBegin = content.IndexOf(".Begin(new Rect(", StringComparison.Ordinal);
            int firstField = content.IndexOf("TextEntry(", StringComparison.Ordinal);

            Assert.True(firstButtonDraw >= 0, "editor buttons must be drawn via Widgets.ButtonText on explicit rects");
            Assert.True(firstColumnBegin < 0 || firstButtonDraw < firstColumnBegin,
                "both editor buttons must be drawn before the first column listing.Begin");
            Assert.True(knowledgeBtn > firstButtonDraw && promptBtn > knowledgeBtn && promptBtn < firstColumnBegin,
                "both editor buttons must live in the top button row above the columns");
            Assert.True(knowledgeBtn < firstField && promptBtn < firstField,
                "editor buttons must appear before the first text field");
        }

        [Fact]
        public void WindowPromptEditor_UsesEditablePromptWithoutKnowledgeIndex()
        {
            string editorPath = Path.Combine(SourceDir, "UI", "Window_PromptEditor.cs");
            string content = File.ReadAllText(editorPath);

            // Prefill/save must not use the runtime prompt: it already contains the dynamic
            // KNOWLEDGE INDEX, and saving it as an override would freeze a topic-title snapshot.
            Assert.Contains("BuildEditableSystemPrompt", content);
            Assert.Contains("BuildBuiltinSystemPrompt", content);

            int prefill = content.IndexOf("!_prefilled", StringComparison.Ordinal);
            Assert.True(prefill >= 0, "!_prefilled not found");
            int prefillEnd = content.IndexOf(";", prefill, StringComparison.Ordinal);
            string prefillSlice = content.Substring(prefill, prefillEnd - prefill);
            Assert.DoesNotContain("BuildSystemPrompt()", prefillSlice);

            Assert.Contains("Propose improvement…", content);
            Assert.Contains("thinking…", content);
            Assert.Contains("Apply accepted", content);
            Assert.Contains("Task.Run", content);
            Assert.Contains("PromptPatch.ApplyChanges", content);
            Assert.Contains("GUI.TextField", content);
            Assert.DoesNotContain("BeginSection", content);
        }

        [Fact]
        public void AgentLoop_SeparatesEditablePromptFromKnowledgeIndex()
        {
            string loopPath = Path.Combine(SourceDir, "Agent", "AgentLoop.cs");
            string content = File.ReadAllText(loopPath);

            Assert.Contains("public static string BuildEditableSystemPrompt", content);
            Assert.Contains("public static string BuildBuiltinSystemPrompt", content);

            // Lazy-knowledge contract: the effective prompt = editable body (built-in or
            // override, both cheat modes) + read-only KnowledgeIndexBlock appended at the end;
            // the editable body itself never contains the index (saving an override must not
            // freeze topic titles) and the full-text USER NOTES injection is gone for good.
            Assert.DoesNotContain("UserNotesBlock", content);

            int sysStart = content.IndexOf("public static string BuildSystemPrompt", StringComparison.Ordinal);
            int editableStart = content.IndexOf("public static string BuildEditableSystemPrompt", StringComparison.Ordinal);
            Assert.True(sysStart >= 0 && editableStart > sysStart, "BuildSystemPrompt block not found");
            string sysBody = content.Substring(sysStart, editableStart - sysStart);
            Assert.Contains("BuildEditableSystemPrompt()", sysBody);
            Assert.Contains("KnowledgeIndexBlock.Build", sysBody);
            Assert.True(sysBody.IndexOf("KnowledgeIndexBlock.Build", StringComparison.Ordinal)
                        < sysBody.IndexOf("prompt += knowledgeIndex", StringComparison.Ordinal),
                "index must be appended after the editable body");

            int end = content.IndexOf("private static volatile string _cancelSource", editableStart, StringComparison.Ordinal);
            Assert.True(end > editableStart, "BuildEditableSystemPrompt block not found");
            string editableBody = content.Substring(editableStart, end - editableStart);
            Assert.DoesNotContain("KnowledgeIndexBlock", editableBody);
        }

        [Fact]
        public void AgentHttpServer_HasNoFixedChatTimeoutThatLooksLikeCancel()
        {
            string serverPath = Path.Combine(SourceDir, "Core", "AgentHttpServer.cs");
            string content = File.ReadAllText(serverPath);

            int start = content.IndexOf("private async Task HandleChatAsync", StringComparison.Ordinal);
            Assert.True(start >= 0, "HandleChatAsync not found");
            int end = content.IndexOf("private async Task HandleChatStopAsync", start, StringComparison.Ordinal);
            Assert.True(end > start, "HandleChatAsync end not found");
            string body = content.Substring(start, end - start);

            // Per-call LLM timeout (LlmTimeoutSeconds) is authoritative and maps to TimeoutException.
            // A fixed outer cancel preempts it and is misclassified as user cancellation.
            Assert.DoesNotContain("FromSeconds(300)", body);
            Assert.DoesNotContain("timed out after 300", body);
            Assert.Contains("await chatTask", body);
        }

        [Fact]
        public void AgentHttpServer_ContainsPromptDevEndpoints()
        {
            string serverPath = Path.Combine(SourceDir, "Core", "AgentHttpServer.cs");
            Assert.True(File.Exists(serverPath), "AgentHttpServer.cs must exist at " + serverPath);

            string content = File.ReadAllText(serverPath);

            // (c) AgentHttpServer.cs contains dev/open_prompt_editor, dev/prompt/set, dev/prompt
            Assert.Contains("dev/open_prompt_editor", content);
            Assert.Contains("dev/prompt/set", content);
            Assert.Contains("dev/prompt", content);
        }

        [Fact]
        public void AgentHttpServer_DoesNotContainDangerousOperations()
        {
            string serverPath = Path.Combine(SourceDir, "Core", "AgentHttpServer.cs");
            Assert.True(File.Exists(serverPath), "AgentHttpServer.cs must exist at " + serverPath);

            string content = File.ReadAllText(serverPath);

            // (d) GUARD: AgentHttpServer.cs does NOT contain forbidden operations (Environment.Exit, File.Delete, Process.Start, "kill")
            Assert.DoesNotContain("Environment.Exit", content);
            Assert.DoesNotContain("File.Delete", content);
            Assert.DoesNotContain("Process.Start", content);
            Assert.DoesNotContain("kill", content, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void WindowPromptEditor_DoesNotFilterUserPromptWithRejectForbiddenWords()
        {
            string editorPath = Path.Combine(SourceDir, "UI", "Window_PromptEditor.cs");
            Assert.True(File.Exists(editorPath), "Window_PromptEditor.cs must exist at " + editorPath);

            string content = File.ReadAllText(editorPath);

            // (e) Window_PromptEditor.cs does NOT contain RejectForbiddenWords (the guard is NOT applied to the user prompt)
            Assert.DoesNotContain("RejectForbiddenWords", content);
        }
    }
}
