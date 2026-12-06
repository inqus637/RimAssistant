using System;
using System.IO;
using Xunit;

namespace RimAssistant.Tests
{
    /// <summary>
    /// Source-gate tests verifying admission control and end-to-end cancellation invariants
    /// across AgentHttpServer.cs, MainThreadDispatcher.cs, and AgentLoop.cs.
    /// Patterned after MainThreadRectGuardTests.
    /// </summary>
    public class RequestAdmissionGuardTests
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

        private static string ReadAgentSource(string fileName)
        {
            string path = Path.Combine(SourceDir, "Agent", fileName);
            Assert.True(File.Exists(path), $"Source file must exist: {path}");
            return File.ReadAllText(path);
        }

        [Fact]
        public void AgentHttpServer_Has_Semaphore_On_MaxConcurrentRequests_And_Busy_Envelope_And_Release_In_Finally()
        {
            string serverSrc = ReadCoreSource("AgentHttpServer.cs");

            // 1. Semaphore on RequestAdmission.MaxConcurrentRequests
            Assert.Contains("RequestAdmission.MaxConcurrentRequests", serverSrc);
            Assert.Contains("SemaphoreSlim", serverSrc);

            int handlerIdx = serverSrc.IndexOf("async Task HandleRequestAsync(HttpListenerContext context)", StringComparison.Ordinal);
            Assert.True(handlerIdx > 0, "AgentHttpServer must contain HandleRequestAsync");

            string handlerMethod = serverSrc.Substring(handlerIdx);

            // 2. Non-blocking Wait(0) check at beginning of HandleRequestAsync
            Assert.Contains(".Wait(0)", handlerMethod);

            // 3. 503 response with "server busy: too many concurrent requests"
            Assert.Contains("server busy: too many concurrent requests", handlerMethod);
            Assert.Contains("503", handlerMethod);

            // 4. Release in finally block
            int finallyIdx = handlerMethod.IndexOf("finally", StringComparison.Ordinal);
            Assert.True(finallyIdx > 0, "HandleRequestAsync must contain a finally block");

            string finallyBlock = handlerMethod.Substring(finallyIdx);
            Assert.Contains(".Release()", finallyBlock);
        }

        [Fact]
        public void MainThreadDispatcher_Has_BeginCallerScope_And_RpcCall_Stores_Token_And_Cancelled_Does_Not_Call_Action()
        {
            string dispatcherSrc = ReadCoreSource("MainThreadDispatcher.cs");

            // 1. MainThreadDispatcher ambient scope methods
            Assert.Contains("public static IDisposable BeginCallerScope(CancellationToken token)", dispatcherSrc);
            Assert.Contains("public static CancellationToken CurrentCallerToken", dispatcherSrc);

            // 2. RpcCall stores CallerToken
            Assert.Contains("public CancellationToken CallerToken { get; }", dispatcherSrc);

            // 3. Update() uses callerCancelled and handles Cancelled decision
            int updateStart = dispatcherSrc.IndexOf("public void Update()", StringComparison.Ordinal);
            Assert.True(updateStart > 0, "MainThreadDispatcher must contain Update()");

            int methodEnd = dispatcherSrc.IndexOf("public static Task RunOnMainThread", updateStart, StringComparison.Ordinal);
            Assert.True(methodEnd > updateStart, "RunOnMainThread must follow Update()");

            string updateMethod = dispatcherSrc.Substring(updateStart, methodEnd - updateStart);

            Assert.Contains("callerCancelled: call.CallerToken.IsCancellationRequested", updateMethod);
            Assert.Contains("RpcDecision.Cancelled", updateMethod);
            Assert.Contains("RPC call cancelled by caller before execution", updateMethod);
            Assert.Contains("call.SetException(new OperationCanceledException", updateMethod);
            Assert.Contains("Log.Warning(", updateMethod);

            // 4. Cancelled branch must not invoke call.Action()
            int cancelledBranchIdx = updateMethod.IndexOf("decision == RpcDecision.Cancelled", StringComparison.Ordinal);
            Assert.True(cancelledBranchIdx > 0, "Update must check decision == RpcDecision.Cancelled");

            int actionCallIdx = updateMethod.IndexOf("call.Action();", cancelledBranchIdx, StringComparison.Ordinal);
            Assert.True(actionCallIdx > cancelledBranchIdx, "call.Action() must be after the Cancelled guard");

            // Inside Cancelled branch, 'continue;' must be present before call.Action()
            int continueIdx = updateMethod.IndexOf("continue;", cancelledBranchIdx, StringComparison.Ordinal);
            Assert.True(continueIdx > cancelledBranchIdx && continueIdx < actionCallIdx,
                "Cancelled branch must continue before calling call.Action()");
        }

        [Fact]
        public void AgentLoop_Wraps_Turn_In_BeginCallerScope_And_Returns_Cancelled()
        {
            string loopSrc = ReadAgentSource("AgentLoop.cs");

            // 1. BeginCallerScope(token) exists and is called inside SendMessageAsync
            Assert.Contains("MainThreadDispatcher.BeginCallerScope(token)", loopSrc);

            int sendMsgIdx = loopSrc.IndexOf("SendMessageAsync(string userMessage, CancellationToken ct, string conversationId)", StringComparison.Ordinal);
            Assert.True(sendMsgIdx > 0, "AgentLoop must contain SendMessageAsync");

            int scopeIdx = loopSrc.IndexOf("MainThreadDispatcher.BeginCallerScope(token)", sendMsgIdx, StringComparison.Ordinal);
            Assert.True(scopeIdx > sendMsgIdx, "BeginCallerScope(token) must be called inside SendMessageAsync");

            // 2. Scope wraps tool executions
            int toolExecIdx = loopSrc.IndexOf("ToolRegistry.Execute(", sendMsgIdx, StringComparison.Ordinal);
            Assert.True(toolExecIdx > scopeIdx, "ToolRegistry.Execute must be invoked inside BeginCallerScope");

            // 3. Catch OperationCanceledException and return "Cancelled."
            Assert.Contains("catch (OperationCanceledException)", loopSrc);
            Assert.Contains("return \"Cancelled.\";", loopSrc);
        }

        [Fact]
        public void MainThreadDispatcher_NotifyWorldTransition_Logs_Only_When_Count_Greater_Than_Zero()
        {
            string dispatcherSrc = ReadCoreSource("MainThreadDispatcher.cs");

            int notifyIdx = dispatcherSrc.IndexOf("public static void NotifyWorldTransition(string reason)", StringComparison.Ordinal);
            Assert.True(notifyIdx > 0, "MainThreadDispatcher must contain NotifyWorldTransition");

            int nextMethodIdx = dispatcherSrc.IndexOf("public Task EnqueueInstance", notifyIdx, StringComparison.Ordinal);
            string notifyMethod = dispatcherSrc.Substring(notifyIdx, nextMethodIdx - notifyIdx);

            Assert.Contains("if (count > 0)", notifyMethod);
            int ifIdx = notifyMethod.IndexOf("if (count > 0)", StringComparison.Ordinal);
            int agentLogIdx = notifyMethod.IndexOf("AgentLog.Error(\"rpc_abandoned\"", StringComparison.Ordinal);
            int warningIdx = notifyMethod.IndexOf("Log.Warning(", StringComparison.Ordinal);

            Assert.True(agentLogIdx > ifIdx, "AgentLog.Error must be guarded by if (count > 0)");
            Assert.True(warningIdx > ifIdx, "Log.Warning must be guarded by if (count > 0)");
        }
    }
}
