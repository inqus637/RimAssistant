using System;
using System.IO;
using System.Linq;
using Xunit;

namespace RimAssistant.Tests
{
    /// <summary>
    /// Source-gate against a return to blind success in <c>POST /api/v1/dev/start_colony</c>.
    /// The real file <c>Source/Core/AgentHttpServer.cs</c> is checked (it must read exactly that,
    /// hence there is an <see cref="Assert"/> on existence and size), and specifically the body
    /// of <c>HandleStartColonyAsync</c> + the state-snapshot method + the single read-back RPC method.
    ///
    /// The decision logic, clamps and texts live in the pure <c>Source/Core/ColonyStartDecision.cs</c>
    /// and are covered by the units <see cref="ColonyStartDecisionTests"/>; here the shape of the HTTP answer is kept
    /// (snake_case keys <c>world_ready</c>/<c>waited_ms</c>/<c>colonists</c>) and the presence of the branches.
    /// </summary>
    public class ColonyStartHonestyGateTests
    {
        private const string ServerRelativePath = "Source/Core/AgentHttpServer.cs";

        private static string ServerPath => Path.Combine(FindRepoDir(), "Source", "Core", "AgentHttpServer.cs");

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

        private static string ReadServerSource()
        {
            string path = ServerPath;
            Assert.True(File.Exists(path), "source-gate must read the real prod file: " + ServerRelativePath);
            string src = File.ReadAllText(path);
            Assert.True(src.Length > 20000, "read prod source looks truncated: " + src.Length + " chars");
            // We read exactly the file where the handlers we care about live.
            Assert.Contains("HandleStartColonyAsync", src);
            Assert.Contains("HandleLogsAsync", src);
            Assert.Contains("dev tools disabled", src);
            return src;
        }

        /// <summary>Cuts out one member definition up to the next member of the same level.</summary>
        private static string ExtractMember(string src, string signature)
        {
            int start = src.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(start >= 0, "prod source must contain member: " + signature);
            int end = src.IndexOf("\n        private ", start + signature.Length, StringComparison.Ordinal);
            Assert.True(end > start, "member must be followed by another member: " + signature);
            string body = src.Substring(start, end - start);
            Assert.True(body.Length > 100, "extracted member is suspiciously short: " + signature);
            return body;
        }

        private static string StartColonyBody() =>
            ExtractMember(ReadServerSource(), "private async Task HandleStartColonyAsync");

        [Fact]
        public void HandleStartColonyAsync_KeepsEnableDevToolsGate403()
        {
            string body = StartColonyBody();
            Assert.Contains("EnableDevTools", body);
            Assert.Contains("403", body);
            Assert.Contains("dev tools disabled", body);
        }

        [Fact]
        public void HandleStartColonyAsync_Has409Branch_ForGenerationAlreadyInProgress()
        {
            string body = StartColonyBody();
            Assert.Contains("ColonyStartOutcome.Refuse409", body);
            Assert.Contains("409", body);
            Assert.Contains("AlreadyInProgressError", body);
            // The state snapshot is taken BEFORE the queueing.
            int preFlight = body.IndexOf("ReadColonyWorldState()", StringComparison.Ordinal);
            int queue = body.IndexOf("QueueLongEvent(", StringComparison.Ordinal);
            Assert.True(preFlight >= 0 && queue > preFlight,
                "world state must be read on the main thread BEFORE QueueLongEvent");
        }

        [Fact]
        public void HandleStartColonyAsync_ReadsStateThroughPublicVerifiedVanillaApi()
        {
            string src = ReadServerSource();
            string probe = ExtractMember(src, "private static ColonyWorldSnapshot ReadColonyWorldState()");

            // The only outward-available signal of LongEventHandler in Krafs.Rimworld.Ref 1.6.4518
            // (verified by compiling a scratch project): only AnyEventNowOrWaiting.
            Assert.Contains("LongEventHandler.AnyEventNowOrWaiting", probe);
            Assert.DoesNotContain("LongEventHandler.QueueHasEventsForTag", src);
            Assert.DoesNotContain("LongEventHandler.EventsListingDebugString", src);
            Assert.DoesNotContain("LongEventHandler.currentEvent", probe);
            Assert.DoesNotContain("currentEventDelta", probe);

            Assert.Contains("Current.Game", probe);
            Assert.Contains("Find.World", probe);
            Assert.Contains("Find.CurrentMap", probe);
            Assert.Contains("FreeColonistsCount", probe);
        }

        [Fact]
        public void HandleStartColonyAsync_ReadBackIsManyShortRpc_NotOneLongOne()
        {
            string src = ReadServerSource();
            string body = StartColonyBody();
            string probe = ExtractMember(src, "private static async Task<ColonyWorldSnapshot?> ProbeColonyWorldStateAsync()");

            Assert.Contains("ProbeColonyWorldStateAsync()", body);
            Assert.Contains("while (true)", body);
            Assert.Contains("MainThreadDispatcher.RunOnMainThread", probe);
            // A hung main thread must not drag the answer past the transport budget.
            Assert.Contains("Task.WhenAny", probe);
            Assert.Contains("ProbeGuardMs", probe);
            // A world change breaks the RPC — the loop must survive it, not fall.
            Assert.DoesNotContain("throw;", probe);
            Assert.Contains("catch (Exception)", probe);
        }

        [Fact]
        public void HandleStartColonyAsync_ResponseCarriesHonestSnakeCaseKeys()
        {
            string body = StartColonyBody();
            Assert.Contains("world_ready", body);
            Assert.Contains("waited_ms", body);
            Assert.Contains("colonists", body);
            Assert.Contains("queued = true", body);
            Assert.Contains("note", body);
        }

        [Fact]
        public void HandleStartColonyAsync_MustNotReturnBlindSuccess()
        {
            string body = StartColonyBody();
            // The original defect: blindly `var data = new { started = true };`.
            Assert.DoesNotContain("new { started = true }", body);
            Assert.DoesNotContain("started = true }", body);
        }

        [Fact]
        public void HandleStartColonyAsync_HasHonestFailureAndStillGeneratingBranches()
        {
            string body = StartColonyBody();
            Assert.Contains("ColonyStartOutcome.Failed", body);
            Assert.Contains("NoColonyLoadedError", body);
            Assert.Contains("StillGeneratingNote", body);
            Assert.Contains("ShouldStopWaiting", body);
            Assert.Contains("Success = false", body);
            // The failure must be readable in /logs.
            Assert.Contains("AgentLog.DevCall(\"start_colony\", argsJson, \"error\"", body);
            Assert.Contains("AgentLog.DevCall(\"start_colony\", argsJson, \"pending\"", body);
            Assert.Contains("AgentLog.DevCall(\"start_colony\", argsJson, \"ok\"", body);
            Assert.Contains("AgentLog.DevCall(\"start_colony\", argsJson, \"refused\"", body);
        }

        [Fact]
        public void HandleStartColonyAsync_UsesPureDecisionHelper_NotInlineGuessing()
        {
            string body = StartColonyBody();
            Assert.Contains("ColonyStartDecision.Decide", body);
            Assert.Contains("ColonyStartDecision.EffectiveDeadlineMs", body);
            Assert.Contains("ColonyStartDecision.ResolveWaitMs", body);
            Assert.Contains("ColonyStartDecision.IsTerminalConfirmed", body);
            Assert.Contains("ColonyStartDecision.NextPollDelayMs", body);
        }

        [Fact]
        public void ColonyStartDecision_Source_IsVerseFree_AndLinkedIntoTests()
        {
            string path = Path.Combine(FindRepoDir(), "Source", "Core", "ColonyStartDecision.cs");
            Assert.True(File.Exists(path), "pure helper must exist: Source/Core/ColonyStartDecision.cs");
            string src = File.ReadAllText(path);

            Assert.DoesNotContain("using Verse;", src);
            Assert.DoesNotContain("using RimWorld;", src);
            Assert.DoesNotContain("UnityEngine", src);
            // The only using is System: the decision must remain checkable without the game.
            int usingCount = src.Split('\n').Count(l => l.TrimStart().StartsWith("using ", StringComparison.Ordinal));
            Assert.Equal(1, usingCount);
            Assert.Contains("using System;", src);
            Assert.Contains("public enum ColonyStartOutcome", src);
            Assert.Contains("Refuse409", src);
            Assert.Contains("KeepWaiting", src);
            Assert.Contains("Success", src);
            Assert.Contains("Failed", src);

            string testsProj = Path.Combine(FindRepoDir(), "Source", "RimAssistant.Tests", "RimAssistant.Tests.csproj");
            Assert.Contains("<Compile Include=\"../Core/ColonyStartDecision.cs\"", File.ReadAllText(testsProj));
        }

        [Fact]
        public void AgentLogAndEntry_ProdSources_AreVerseFree_BecauseTestsUnitTestThem()
        {
            string repo = FindRepoDir();
            foreach (string rel in new[] { "Source/Core/AgentLog.cs", "Source/Core/AgentLogEntry.cs" })
            {
                string path = Path.Combine(repo, rel.Replace('/', Path.DirectorySeparatorChar));
                Assert.True(File.Exists(path), "expected prod file: " + rel);
                string src = File.ReadAllText(path);
                Assert.DoesNotContain("Verse", src);
                Assert.DoesNotContain("RimWorld", src);
                Assert.DoesNotContain("UnityEngine", src);
            }
        }
    }

    /// <summary>
    /// Source-gate for <c>GET /api/v1/logs</c> (batch 14): the answer must remain
    /// "just the ring tail" — a ring buffer of 500 entries and <c>data = { entries }</c>
    /// made the gate "/logs without errors" falsely green.
    /// The ring behavior and the set of JSON keys are covered by the units on the class itself
    /// (<see cref="AgentLogHonestyTests"/>), here the shape of the handler is kept.
    /// </summary>
    public class LogsHonestyGateTests
    {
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

        private static string ReadServerSource()
        {
            string path = Path.Combine(FindRepoDir(), "Source", "Core", "AgentHttpServer.cs");
            Assert.True(File.Exists(path), "source-gate must read the real prod file: Source/Core/AgentHttpServer.cs");
            string src = File.ReadAllText(path);
            Assert.True(src.Length > 20000, "read prod source looks truncated: " + src.Length + " chars");
            Assert.Contains("HandleLogsAsync", src);
            return src;
        }

        [Fact]
        public void HandleLogsAsync_ReportsCapacityTotalLoggedAndReturned()
        {
            string src = ReadServerSource();
            int start = src.IndexOf("private async Task HandleLogsAsync", StringComparison.Ordinal);
            Assert.True(start >= 0, "HandleLogsAsync must exist");
            int end = src.IndexOf("\n        private ", start + 10, StringComparison.Ordinal);
            string body = src.Substring(start, end - start);

            Assert.Contains("AgentLog.SnapshotPayload", body);
            Assert.Contains("AgentLog.Capacity", body);
            Assert.Contains("AgentLog.DefaultLimit", body);
            Assert.DoesNotContain("new { entries }", body);
        }
    }
}
