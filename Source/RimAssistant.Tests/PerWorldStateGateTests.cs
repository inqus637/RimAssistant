using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace RimAssistant.Tests
{
    /// <summary>
    /// Source-gate/ratchet against the P1-bug (live-run 2026-11-06): <c>get_colony_alerts</c>
    /// held the diff between calls in <c>private static HashSet&lt;string&gt; _lastKeys</c>,
    /// which nobody reset on world change. Live: after
    /// <c>POST /api/v1/dev/start_colony</c> the first <c>get_colony_alerts</c> returned
    /// <c>first_call: false</c> and <c>resolved: ["Alert_NeedWarmClothes:690"]</c> — alerts
    /// of an already nonexistent world.
    ///
    /// Invariant: ANY mutable static state in <c>Source/Tools/**</c> MUST be
    /// registered in the clean registry <c>PerWorldState</c> (RimAssistant_GameComponent.
    /// StartedNewGame/LoadedGame calls <c>PerWorldState.ResetAll()</c> immediately after
    /// <c>MainThreadDispatcher.NotifyWorldTransition</c>). The ratchet exception list
    /// must only shrink.
    ///
    /// The tests are static (the game is not launched), following <c>ZoneTeardownGuardTests</c>
    /// and <c>MainThreadRectGuardTests</c>.
    /// </summary>
    public class PerWorldStateGateTests
    {
        private static readonly string RepoDir = FindRepoDir();
        private static readonly string SourceDir = Path.Combine(RepoDir, "Source");
        private static readonly string ToolsDir = Path.Combine(SourceDir, "Tools");
        private static readonly string CoreDir = Path.Combine(SourceDir, "Core");

        /// <summary>
        /// Ratchet: files in <c>Source/Tools/**</c> allowed to have a mutable static field
        /// WITHOUT registration in <c>PerWorldState</c>. The list must stay empty:
        /// tool per-world state is either registered in the registry or absent.
        /// </summary>
        private static readonly string[] MutableStaticStateAllowList = new string[0];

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

        private static IEnumerable<string> ToolSourceFiles()
        {
            foreach (var file in Directory.GetFiles(ToolsDir, "*.cs", SearchOption.AllDirectories))
            {
                string full = Path.GetFullPath(file);
                if (full.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) ||
                    full.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar))
                {
                    continue;
                }
                yield return full;
            }
        }

        /// <summary>
        /// File lines without comments — so the gate catches real declarations,
        /// and not a mention of the defect in an explanation.
        /// </summary>
        private static IEnumerable<string> CodeLines(string path)
        {
            foreach (var raw in File.ReadAllLines(path))
            {
                string line = raw.Trim();
                if (line.StartsWith("//", StringComparison.Ordinal) ||
                    line.StartsWith("*", StringComparison.Ordinal) ||
                    line.StartsWith("/*", StringComparison.Ordinal))
                {
                    continue;
                }
                int commentIdx = line.IndexOf("//", StringComparison.Ordinal);
                yield return commentIdx >= 0 ? line.Substring(0, commentIdx).Trim() : line;
            }
        }

        private static string CodeOnly(string path)
        {
            return string.Join("\n", CodeLines(path));
        }

        /// <summary>
        /// Declaration of a mutable static field: <c>[modifiers] static [volatile] Type name;</c>
        /// or <c>... = initializer;</c>. Excluded readonly/const, methods, constructors and
        /// expression-bodied properties (the segment before <c>=</c> has <c>(</c> or <c>=&gt;</c>).
        /// </summary>
        private static bool IsMutableStaticFieldDeclaration(string line)
        {
            if (!line.Contains("static "))
            {
                return false;
            }
            if (line.Contains("static readonly") || line.Contains("const "))
            {
                return false;
            }
            if (line.Contains("=>"))
            {
                return false; // expression-bodied property: private static bool X => ...
            }

            int eq = line.IndexOf('=');
            string decl = (eq >= 0 ? line.Substring(0, eq) : line).Trim();
            if (decl.EndsWith(";", StringComparison.Ordinal))
            {
                decl = decl.Substring(0, decl.Length - 1).Trim();
            }
            if (decl.Contains("(") || decl.Contains("=>") || decl.Contains(" operator "))
            {
                return false;
            }
            if (Regex.IsMatch(decl, @"^(?:static\s+)?(?:private|internal|public|protected)\b"))
            {
                // ok, access modifiers are present
            }

            return Regex.IsMatch(
                decl,
                @"^(?:(?:private|internal|public|protected)\s+)?static\s+(?:volatile\s+)?(?!class\b|struct\b|enum\b|interface\b|void\b|partial\b|async\b|extern\b|unsafe\b|operator\b)[\w<>,\.\?\[\]]+\s+\w+$");
        }

        private static string ReadCoreSource(string fileName)
        {
            string path = Path.Combine(CoreDir, fileName);
            Assert.True(File.Exists(path), "Core file must exist: " + path);
            return File.ReadAllText(path);
        }

        private static string ReadToolSource(string fileName)
        {
            string path = Path.Combine(ToolsDir, fileName);
            Assert.True(File.Exists(path), "Tool file must exist: " + path);
            return File.ReadAllText(path);
        }

        /// <summary>
        /// Ratchet #1 (main): there are no mutable static fields in Source/Tools/**
        /// that are not registered in PerWorldState. Every offender must contain
        /// <c>PerWorldState.Register(</c>.
        /// </summary>
        [Fact]
        public void Tools_Mutable_Static_Polya_Zaregistrirovany_v_PerWorldState()
        {
            var offenders = new List<string>();
            foreach (var file in ToolSourceFiles())
            {
                string fileName = Path.GetFileName(file);
                if (Array.IndexOf(MutableStaticStateAllowList, fileName) >= 0)
                {
                    continue;
                }

                var fields = new List<string>();
                foreach (var line in CodeLines(file))
                {
                    if (IsMutableStaticFieldDeclaration(line))
                    {
                        fields.Add(line);
                    }
                }
                if (fields.Count == 0)
                {
                    continue;
                }

                string code = CodeOnly(file);
                if (!code.Contains("PerWorldState.Register("))
                {
                    offenders.Add(fileName + " -> " + string.Join(" | ", fields));
                }
            }

            Assert.Empty(offenders);
        }

        /// <summary>
        /// Ratchet #2: no tool redeclares a static alerts cache —
        /// the only owner of this state is already registered (insurance against
        /// the bug returning elsewhere).
        /// </summary>
        [Fact]
        public void Tools_Ne_Dublikirujut_Alert_Sostoyanie()
        {
            int ownersWithAlertKeysState = 0;
            foreach (var file in ToolSourceFiles())
            {
                string code = CodeOnly(file);
                if (code.Contains("_lastKeys"))
                {
                    ownersWithAlertKeysState++;
                    Assert.True(code.Contains("PerWorldState.Register("),
                        Path.GetFileName(file) + " holds alert diff state and must register it in PerWorldState");
                }
            }

            Assert.Equal(1, ownersWithAlertKeysState);
        }

        /// <summary>
        /// The alerts tool MUST: have <c>ResetWorldState</c>, register it,
        /// store the snapshot generation and decide "is this the first call" via the registry,
        /// and not via <c>_lastKeys == null</c>.
        /// </summary>
        [Fact]
        public void GetColonyAlertsTool_Registriruetsya_I_Shrafnit_Generaciyu()
        {
            string content = ReadToolSource("GetColonyAlertsTool.cs");

            Assert.Contains("private static void ResetWorldState()", content);
            Assert.Contains("PerWorldState.Register(nameof(GetColonyAlertsTool), ResetWorldState)", content);
            Assert.Contains("_lastKeysGeneration", content);
            Assert.Contains("PerWorldState.Generation", content);
            Assert.Contains("PerWorldState.IsFirstCall(", content);
            Assert.Contains("PerWorldState.Resolved(", content);
            // the snapshot must be preserved TOGETHER with the generation directly in the RPC body. The declaration
            // `_lastKeysGeneration = -1` does NOT satisfy these checks: without the generation write
            // IsFirstCall is always true and the alerts diff silently stops working.
            Assert.Contains("_lastKeys = currentKeys;", content);
            Assert.Contains("int gen = PerWorldState.Generation;", content);
            int snapshotIdx = content.IndexOf("_lastKeys = currentKeys;", StringComparison.Ordinal);
            int genWriteIdx = content.IndexOf("_lastKeysGeneration = gen;", StringComparison.Ordinal);
            Assert.True(genWriteIdx > snapshotIdx,
                "GetColonyAlertsTool must persist the snapshot generation right after the snapshot");
            // the "is this the first call" decision — strictly by generation, not only by the null snapshot
            Assert.Contains("_lastKeys == null || PerWorldState.IsFirstCall(gen)", content);
            // resolved must be muted by the first call: otherwise a stale snapshot of another world
            // will return phantom-resolved even with an honest first_call: true
            Assert.DoesNotContain("resolved = PerWorldState.Resolved(", content);
            Assert.Contains("firstCall", content);
        }

        /// <summary>
        /// Both world transitions (new game and save load) MUST reset the tools' state
        /// ONCE, AFTER NotifyWorldTransition (the RPC epoch comes first).
        /// The literal NotifyWorldTransition strings are kept — they are referenced by
        /// MainThreadWorldTransitionGuardTests.
        /// </summary>
        [Theory]
        [InlineData("public override void StartedNewGame()", "MainThreadDispatcher.NotifyWorldTransition(\"new_game\");", "ResetPerWorldToolState(\"new_game\");")]
        [InlineData("public override void LoadedGame()", "MainThreadDispatcher.NotifyWorldTransition(\"loaded_game\");", "ResetPerWorldToolState(\"loaded_game\");")]
        public void GameComponent_Sbrasyvaet_PerWorldState_Posle_Epohi(string signature, string epochCall, string resetCall)
        {
            string content = ReadCoreSource("RimAssistant_GameComponent.cs");

            int sigIdx = content.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(sigIdx >= 0, "missing method: " + signature);
            int epochIdx = content.IndexOf(epochCall, sigIdx, StringComparison.Ordinal);
            int resetIdx = content.IndexOf(resetCall, sigIdx, StringComparison.Ordinal);

            Assert.True(epochIdx >= 0, signature + " must keep " + epochCall);
            Assert.True(resetIdx >= 0, signature + " must call " + resetCall);
            Assert.True(epochIdx < resetIdx, signature + ": world transition epoch must precede per-world state reset");
            // the reset must stay inside the transition method (before the next override signature)
            int nextOverride = content.IndexOf("public override void", sigIdx + signature.Length, StringComparison.Ordinal);
            Assert.True(nextOverride < 0 || resetIdx < nextOverride,
                signature + ": reset must stay inside the transition method body");
        }

        /// <summary>
        /// The reset is called exactly once per transition, failure logging is in GameComponent
        /// (the clean PerWorldState must not log).
        /// </summary>
        [Fact]
        public void GameComponent_Zovet_ResetAll_I_Logiruet_Sboy()
        {
            string content = ReadCoreSource("RimAssistant_GameComponent.cs");

            Assert.Contains("private static void ResetPerWorldToolState(string reason)", content);
            Assert.Contains("PerWorldState.ResetAll()", content);
            Assert.Contains("per-world state reset failed in", content);
            Assert.Contains("Log.Warning", content);

            int resetDefIdx = content.IndexOf("private static void ResetPerWorldToolState(string reason)", StringComparison.Ordinal);
            Assert.True(resetDefIdx >= 0);
            string body = content.Substring(resetDefIdx);
            // one ResetAll per wrapper method, not two per transition
            Assert.Equal(1, body.Split(new[] { "PerWorldState.ResetAll()" }, StringSplitOptions.None).Length - 1);
        }

        /// <summary>
        /// The registry must stay pure BCL — otherwise it will not link into the net8 tests
        /// and will drag Verse.* into the reset from GameComponent.
        /// </summary>
        [Fact]
        public void PerWorldState_Chistyj_Helper_Bez_Verse()
        {
            string path = Path.Combine(CoreDir, "PerWorldState.cs");
            Assert.True(File.Exists(path), "PerWorldState.cs must exist at " + path);
            string content = File.ReadAllText(path);

            Assert.DoesNotContain("using Verse", content);
            Assert.DoesNotContain("using RimWorld", content);
            Assert.DoesNotContain("UnityEngine", content);
            Assert.DoesNotContain("Log.Warning", content);

            Assert.Contains("public interface IPerWorldState", content);
            Assert.Contains("void ResetWorldState();", content);
            Assert.Contains("public static int Generation", content);
            Assert.Contains("public static void Register(string ownerName, Action onWorldReset)", content);
            Assert.Contains("public static void Register(IPerWorldState owner)", content);
            Assert.Contains("public static IReadOnlyList<string> ResetAll()", content);
            Assert.Contains("public static bool IsFirstCall(int storedGeneration)", content);
            Assert.Contains("public static List<string> Resolved(ICollection<string> previous, ICollection<string> current)", content);

            // only system usings
            foreach (var line in CodeLines(path))
            {
                if (line.StartsWith("using ", StringComparison.Ordinal))
                {
                    Assert.True(line.StartsWith("using System", StringComparison.Ordinal),
                        "PerWorldState.cs must be BCL-only, found: " + line);
                }
            }
        }

        /// <summary>
        /// The clean registry is connected to the test csproj — otherwise the unit tests for it do not build.
        /// </summary>
        [Fact]
        public void PerWorldState_Prilinkovan_K_Testovomu_Csproj()
        {
            string csproj = Path.Combine(SourceDir, "RimAssistant.Tests", "RimAssistant.Tests.csproj");
            Assert.True(File.Exists(csproj), "test csproj must exist at " + csproj);
            Assert.Contains("../Core/PerWorldState.cs", File.ReadAllText(csproj));
        }
    }
}
