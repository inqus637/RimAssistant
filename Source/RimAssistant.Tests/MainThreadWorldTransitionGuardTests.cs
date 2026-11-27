using System;
using System.IO;
using Xunit;

namespace RimAssistant.Tests
{
    /// <summary>
    /// Source-gate tests verifying game epoch and world transition invariants
    /// in production sources (MainThreadDispatcher.cs, RimAssistant_GameComponent.cs).
    /// </summary>
    public class MainThreadWorldTransitionGuardTests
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

        private static string ReadCoreSource(string fileName)
        {
            string path = Path.Combine(SourceDir, "Core", fileName);
            Assert.True(File.Exists(path), $"Source file must exist: {path}");
            return File.ReadAllText(path);
        }

        [Fact]
        public void MainThreadDispatcher_Update_Uses_RpcCallPolicyDecide_Before_Action()
        {
            string dispatcherSrc = ReadCoreSource("MainThreadDispatcher.cs");

            // Update() uses RpcCallPolicy.Decide
            Assert.Contains("RpcCallPolicy.Decide(", dispatcherSrc);

            int updateStart = dispatcherSrc.IndexOf("public void Update()", StringComparison.Ordinal);
            Assert.True(updateStart > 0, "MainThreadDispatcher must contain Update() method");

            int decideIdx = dispatcherSrc.IndexOf("RpcCallPolicy.Decide(", updateStart, StringComparison.Ordinal);
            Assert.True(decideIdx > updateStart, "RpcCallPolicy.Decide must be invoked inside Update()");

            int actionIdx = dispatcherSrc.IndexOf("call.Action();", updateStart, StringComparison.Ordinal);
            Assert.True(actionIdx > decideIdx, "call.Action() must NOT be called before epoch/timeout check via RpcCallPolicy.Decide()");
        }

        [Fact]
        public void MainThreadDispatcher_RpcCall_Captures_GameEpoch()
        {
            string dispatcherSrc = ReadCoreSource("MainThreadDispatcher.cs");

            // RpcCall declares GameEpoch property
            Assert.Contains("public long GameEpoch { get; }", dispatcherSrc);

            // Static epoch counter and public property exist
            Assert.Contains("private static long _gameEpoch;", dispatcherSrc);
            Assert.Contains("public static long GameEpoch", dispatcherSrc);

            // EnqueueInstance passes GameEpoch
            Assert.Contains("new RpcCall(action, tcs, DateTime.UtcNow, GameEpoch);", dispatcherSrc);
        }

        [Fact]
        public void MainThreadDispatcher_NotifyWorldTransition_DrainsQueue_Via_SetException()
        {
            string dispatcherSrc = ReadCoreSource("MainThreadDispatcher.cs");

            Assert.Contains("public static void NotifyWorldTransition(string reason)", dispatcherSrc);
            Assert.Contains("_queue.TryDequeue(out var c)", dispatcherSrc);
            Assert.Contains("c.SetException(new InvalidOperationException(\"RPC call abandoned: game world changed before execution\"));", dispatcherSrc);
            Assert.Contains("AgentLog.Error(\"rpc_abandoned\",", dispatcherSrc);
            Assert.Contains("Log.Warning(", dispatcherSrc);
        }

        [Fact]
        public void RimAssistant_GameComponent_NotifiesWorldTransition_And_HasNoGameDeinit()
        {
            string compSrc = ReadCoreSource("RimAssistant_GameComponent.cs");

            Assert.Contains("public override void StartedNewGame()", compSrc);
            Assert.Contains("MainThreadDispatcher.NotifyWorldTransition(\"new_game\");", compSrc);

            Assert.Contains("public override void LoadedGame()", compSrc);
            Assert.Contains("MainThreadDispatcher.NotifyWorldTransition(\"loaded_game\");", compSrc);

            // RimWorld 1.6 GameComponent does not have GameDeinit
            Assert.DoesNotContain("GameDeinit", compSrc);
        }
    }
}
