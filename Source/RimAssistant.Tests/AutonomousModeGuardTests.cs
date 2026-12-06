using System;
using System.IO;
using Xunit;

namespace RimAssistant.Tests
{
    /// <summary>
    /// Source-level contract checks ensuring infinite autonomous mode keeps KV-cache safety
    /// (Block 4 live state only in autonomous cycles, persistent AgentSession cache, smart + fallback compaction),
    /// binds manage_notes to the active run conversation, and wires stop/world-reset/tick lifecycle hooks.
    /// </summary>
    public class AutonomousModeGuardTests
    {
        private static readonly string SourceDir = FindSourceDir();

        private static string FindSourceDir()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                string candidate = Path.Combine(dir.FullName, "Source");
                if (Directory.Exists(candidate))
                {
                    return candidate;
                }
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException("Source directory not found from " + AppContext.BaseDirectory);
        }

        private static string Read(params string[] parts)
        {
            string full = SourceDir;
            for (int i = 0; i < parts.Length; i++)
            {
                full = Path.Combine(full, parts[i]);
            }
            return File.ReadAllText(full);
        }

        [Fact]
        public void AgentLoop_CachesSessions_AttachesBlock4OnlyInAutonomousCycles_AndCompactsOnOverflow()
        {
            string loopSrc = Read("Agent", "AgentLoop.cs");

            Assert.Contains("ConversationStore.OnInvalidated += HandleConversationInvalidated;", loopSrc);
            Assert.Contains("public static void ResetAllSessions()", loopSrc);
            Assert.Contains("public static volatile string CurrentRunConversationId", loopSrc);
            Assert.Contains("public static Task<string> SendAutonomousCycleAsync(", loopSrc);
            Assert.Contains("IContextProvider liveContextProvider = autonomousCycle", loopSrc);
            Assert.Contains("new RimWorldLiveContextProvider(targetConvId)", loopSrc);
            Assert.Contains("EnableOverflowRecovery = true", loopSrc);
            Assert.Contains("RollbackIncompleteTurnOnFailure = true", loopSrc);
            Assert.DoesNotContain("TryFallbackDeterministicCompact", loopSrc);
            Assert.Contains("AgentLog.Info(\"context_compacted\"", loopSrc);
            Assert.Contains("AutonomousCoordinator.SetEnabled(false);", loopSrc);
        }

        [Fact]
        public void ManageNotesTool_RoutesThroughWorkingNotesOps_AndCurrentRunConversationId()
        {
            string toolSrc = Read("Tools", "ManageNotesTool.cs");

            Assert.Contains("ToolArgs.RejectExtra(args, \"action\", \"text\")", toolSrc);
            Assert.Contains("AgentLoop.CurrentRunConversationId ?? ConversationStore.ActiveId", toolSrc);
            Assert.Contains("WorkingNotesOps.TryApply(", toolSrc);
            Assert.Contains("ConversationStore.SetWorkingNotes(", toolSrc);
        }

        [Fact]
        public void GameComponent_And_WindowAIChat_WireAutonomousLifecycleAndToggle()
        {
            string gcSrc = Read("Core", "RimAssistant_GameComponent.cs");
            Assert.Contains("AutonomousCoordinator.SetEnabled(false);", gcSrc);
            Assert.Contains("AgentLoop.ResetAllSessions();", gcSrc);
            Assert.Contains("public override void GameComponentTick()", gcSrc);
            Assert.Contains("AutonomousCoordinator.OnMainThreadTick(", gcSrc);

            string chatSrc = Read("UI", "Window_AIChat.cs");
            Assert.Contains("AutonomousCoordinator.Enabled", chatSrc);
            Assert.Contains("Widgets.CheckboxLabeled(autoRect, \"Autonomous\"", chatSrc);
            Assert.Contains("AutonomousCoordinator.SetEnabled(autoNext", chatSrc);
            Assert.Contains("AgentLoop.Cancel(\"stop_button\")", chatSrc);
        }

        [Fact]
        public void LiveContextProvider_And_NeedsTool_SharePriorityAndAlertHelpers()
        {
            string liveSrc = Read("Agent", "RimWorldLiveContextProvider.cs");
            Assert.Contains("GetColonyNeedsTool.CollectNeedsSnapshot(", liveSrc);
            Assert.Contains("GetColonyAlertsTool.CollectCompactAlerts(", liveSrc);
            Assert.Contains("ConversationStore.GetWorkingNotes(", liveSrc);
            Assert.Contains("LiveStateOps.Format(", liveSrc);
        }
    }
}
