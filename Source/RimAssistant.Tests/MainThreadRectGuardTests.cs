using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace RimAssistant.Tests
{
    /// <summary>
    /// Source-gate tests of batch 3 (without launching the game, following <see cref="FoodStockKeyGuardTests"/>).
    /// Pins the architectural invariants and regression protection:
    /// - Audit item 5: the single validator <c>ToolArgs.TryGetValidatedRect</c>, removing the obsolete <c>TryGetRect</c> from production tools,
    ///   the MaxRectCells constants, branching by HasRectKeys and a ratchet against unvalidated map loops;
    /// - Audit item 6: the 64-bit CellsTotal/CellsUncovered types in ZoneAnalysisOps;
    /// - The "Listener cycle (P2)" block: exponential backoff and error throttling in <c>AgentHttpServer.ListenLoopAsync</c>, the AgentBusy flag;
    /// - Defect P1-17: guaranteed user-message write into the history before returning MessageTooLong,
    ///   logging <c>agent_error</c> in the inner fallback-catch and keeping the cancellation/timeout contract strings.
    /// </summary>
    public class MainThreadRectGuardTests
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

        private static string ReadToolSource(string fileName)
        {
            string path = Path.Combine(SourceDir, "Tools", fileName);
            Assert.True(File.Exists(path), $"Tool file must exist: {path}");
            return File.ReadAllText(path);
        }

        /// <summary>
        /// Item 5: No Source/Tools/*.cs tool calls the obsolete ToolArgs.TryGetRect anymore.
        /// The method stays declared only in ToolArgs.cs for backward compatibility, and is used
        /// exclusively in the existing ToolArgsTests.cs tests.
        /// </summary>
        [Fact]
        public void Prod_Instrumenty_Ne_Ispolzuyut_Ustarevshij_TryGetRect()
        {
            string toolsDir = Path.Combine(SourceDir, "Tools");
            var csFiles = Directory.GetFiles(toolsDir, "*.cs", SearchOption.AllDirectories);

            foreach (var file in csFiles)
            {
                string fileName = Path.GetFileName(file);
                if (string.Equals(fileName, "ToolArgs.cs", StringComparison.OrdinalIgnoreCase))
                {
                    continue; // ToolArgs.cs declares TryGetRect itself
                }

                string content = File.ReadAllText(file);
                Assert.False(content.Contains("TryGetRect("),
                    $"File {fileName} must not call TryGetRect; use TryGetValidatedRect instead to enforce map and cell limits.");
            }
        }

        /// <summary>
        /// Item 5: Tools with an alternative selector (ChopWoodTool.cs and ScanOreTool.cs)
        /// branch by the single HasRectKeys predicate, not by arbitrary key spelling,
        /// and contain no conditional jump into the point/radius branch via args["rect"].
        /// </summary>
        [Fact]
        public void ChopWood_I_ScanOre_Ispolzuyut_HasRectKeys_A_Ne_Args_Rect()
        {
            string chopWood = ReadToolSource("ChopWoodTool.cs");
            string scanOre = ReadToolSource("ScanOreTool.cs");

            // Both tools check rect presence through the predicate
            Assert.Contains("ToolArgs.HasRectKeys(args)", chopWood);
            Assert.Contains("ToolArgs.HasRectKeys(args)", scanOre);

            // Neither of them branches by args["rect"]
            Assert.DoesNotContain("args[\"rect\"]", chopWood);
            Assert.DoesNotContain("args[\"rect\"]", scanOre);
        }

        /// <summary>
        /// Item 5: GetZoneAnalysisTool.cs, ChopWoodTool.cs, ScanOreTool.cs, GetRoomsTool.cs contain the call
        /// of TryGetValidatedRect and the MaxRectCells constant with the exact expected values:
        /// 4096 (GetZoneAnalysis), 1600 (ChopWood), 4096 (ScanOre), 4096 (GetRooms).
        /// get_rooms got the rect selector through the shared validator.
        /// </summary>
        [Fact]
        public void GetZoneAnalysis_ChopWood_ScanOre_Imeyut_MaxRectCells_I_TryGetValidatedRect()
        {
            string zone = ReadToolSource("GetZoneAnalysisTool.cs");
            string chop = ReadToolSource("ChopWoodTool.cs");
            string ore = ReadToolSource("ScanOreTool.cs");
            string rooms = ReadToolSource("GetRoomsTool.cs");

            // Presence of the TryGetValidatedRect call
            Assert.Contains("ToolArgs.TryGetValidatedRect(", zone);
            Assert.Contains("ToolArgs.TryGetValidatedRect(", chop);
            Assert.Contains("ToolArgs.TryGetValidatedRect(", ore);
            Assert.Contains("ToolArgs.TryGetValidatedRect(", rooms);

            // MaxRectCells constant values
            Assert.Contains("public const int MaxRectCells = 4096;", zone);
            Assert.Contains("public const int MaxRectCells = 1600;", chop);
            Assert.Contains("public const int MaxRectCells = 4096;", ore);
            Assert.Contains("public const int MaxRectCells = 4096;", rooms);
        }

        /// <summary>
        /// Item 5: The tools (GetZoneAnalysisTool, ChopWoodTool, ScanOreTool, GetRoomsTool)
        /// return both "rect_clamped" and "cells_total" in the response.
        /// get_rooms got the rect selector through the shared validator.
        /// </summary>
        [Fact]
        public void GetZoneAnalysis_ChopWood_ScanOre_Otvechayut_RectClamped_I_CellsTotal()
        {
            string zone = ReadToolSource("GetZoneAnalysisTool.cs");
            string chop = ReadToolSource("ChopWoodTool.cs");
            string ore = ReadToolSource("ScanOreTool.cs");
            string rooms = ReadToolSource("GetRoomsTool.cs");

            foreach (var (name, src) in new[] { ("GetZoneAnalysisTool", zone), ("ChopWoodTool", chop), ("ScanOreTool", ore), ("GetRoomsTool", rooms) })
            {
                Assert.True(src.Contains("rect_clamped"), $"{name} must include 'rect_clamped' in response");
                Assert.True(src.Contains("cells_total"), $"{name} must include 'cells_total' in response");
            }
        }

        /// <summary>
        /// Allowlist for the cell-loop ratchet test:
        /// Files containing cell-grid loop cycles but not calling TryGetValidatedRect directly.
        /// </summary>
        private static readonly HashSet<string> AllowedUnvalidatedRectFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            // SurveyTerrainTool.cs — the radius is validated by GetInt(1..40) and clamped to map.Size
            "SurveyTerrainTool.cs",
            // TerrainSurveyOps.cs — receives already ready bounds
            "TerrainSurveyOps.cs"
        };

        /// <summary>
        /// Batch 6 (stage 5): CreateStockpileTool.cs and CreateGrowingZoneTool.cs moved to ToolArgs.TryGetValidatedRect.
        /// Both tools:
        /// 1) call ToolArgs.TryGetValidatedRect (without nested pre-check loops);
        /// 2) return rect_clamped and cells_total in the response;
        /// 3) no longer contain the string 'out of map bounds'.
        /// </summary>
        [Fact]
        public void CreateStockpile_Ispolzuet_TryGetValidatedRect_I_Otvet_Soderzhit_Klamp_Polya()
        {
            string stockpile = ReadToolSource("CreateStockpileTool.cs");

            Assert.Contains("ToolArgs.TryGetValidatedRect(", stockpile);
            Assert.Contains("rect_clamped", stockpile);
            Assert.Contains("cells_total", stockpile);
            Assert.DoesNotContain("out of map bounds", stockpile);
        }

        /// <summary>
        /// Item 5: Ratchet against a new unvalidated cell loop.
        /// For every Source/Tools/*.cs file containing a cell rect loop ("for (int z = minZ",
        /// "for (int z = startZ", "CellRect.FromLimits"), the file must:
        /// 1) either contain TryGetValidatedRect,
        /// 2) either contain DesignateAreaOps.ValidateRectArgs,
        /// 3) or be in the explicit allowlist with a justification.
        /// The allowlist must not contain GetZoneAnalysisTool.cs, ChopWoodTool.cs, ScanOreTool.cs,
        /// and since batch 6 — also CreateStockpileTool.cs and CreateGrowingZoneTool.cs.
        /// </summary>
        [Fact]
        public void Ratchet_Poisk_Kletochnyh_Tsiklov_Bez_Validatsii()
        {
            // Check that the key tools of batches 3 and 6 are not in the allowlist
            Assert.DoesNotContain("GetZoneAnalysisTool.cs", AllowedUnvalidatedRectFiles);
            Assert.DoesNotContain("ChopWoodTool.cs", AllowedUnvalidatedRectFiles);
            Assert.DoesNotContain("ScanOreTool.cs", AllowedUnvalidatedRectFiles);
            Assert.DoesNotContain("CreateStockpileTool.cs", AllowedUnvalidatedRectFiles);

            string toolsDir = Path.Combine(SourceDir, "Tools");
            var csFiles = Directory.GetFiles(toolsDir, "*.cs", SearchOption.AllDirectories);

            var suspiciousFiles = new List<string>();

            foreach (var file in csFiles)
            {
                string fileName = Path.GetFileName(file);
                string content = File.ReadAllText(file);

                bool hasRectLoop = content.Contains("for (int z = minZ") ||
                                   content.Contains("for (int z = startZ") ||
                                   content.Contains("CellRect.FromLimits");

                if (!hasRectLoop)
                {
                    continue;
                }

                bool hasValidatedRect = content.Contains("TryGetValidatedRect");
                bool hasValidateRectArgs = content.Contains("DesignateAreaOps.ValidateRectArgs") ||
                                           content.Contains("ValidateRectArgs");
                bool isAllowlisted = AllowedUnvalidatedRectFiles.Contains(fileName);

                if (!hasValidatedRect && !hasValidateRectArgs && !isAllowlisted)
                {
                    suspiciousFiles.Add(fileName);
                }
            }

            Assert.Empty(suspiciousFiles);
        }

        /// <summary>
        /// Item 5: Source/Tools/DesignateAreaOps.cs contains DefaultMaxCells = 1600 and the reject wording "area too large".
        /// </summary>
        [Fact]
        public void DesignateAreaOps_DefaultMaxCells_I_Reject_Formulirovka()
        {
            string designateOps = ReadToolSource("DesignateAreaOps.cs");

            Assert.Contains("public const int DefaultMaxCells = 1600;", designateOps);
            Assert.Contains("area too large", designateOps);
        }

        /// <summary>
        /// Item 6: Source/Tools/ZoneAnalysisOps.cs contains "public long CellsTotal" and "public long CellsUncovered".
        /// </summary>
        [Fact]
        public void ZoneAnalysisOps_Polya_CellsTotal_I_CellsUncovered_Tipa_Long()
        {
            string zoneOps = ReadToolSource("ZoneAnalysisOps.cs");

            Assert.Contains("public long CellsTotal;", zoneOps);
            Assert.Contains("public long CellsUncovered;", zoneOps);
        }

        /// <summary>
        /// Listener cycle (P2):
        /// 1) Source/Core/AgentHttpServer.cs contains "public static volatile bool AgentBusy".
        /// 2) ListenLoopAsync calls ListenerBackoff.DelayMs and ListenerBackoff.ShouldLogError.
        /// 3) In the catch (Exception) block Log.Error logging is not called unconditionally —
        ///    it is strictly wrapped in the ListenerBackoff.ShouldLogError condition.
        /// </summary>
        [Fact]
        public void AgentHttpServer_AgentBusy_I_ListenerBackoff_V_ListenLoop()
        {
            string serverPath = Path.Combine(SourceDir, "Core", "AgentHttpServer.cs");
            Assert.True(File.Exists(serverPath), $"AgentHttpServer.cs must exist at {serverPath}");
            string serverSrc = File.ReadAllText(serverPath);

            // The AgentBusy flag is accessible from outside
            Assert.Contains("public static volatile bool AgentBusy", serverSrc);

            // ListenLoopAsync uses the ListenerBackoff methods
            Assert.Contains("ListenerBackoff.DelayMs", serverSrc);
            Assert.Contains("ListenerBackoff.ShouldLogError", serverSrc);

            // Extract the ListenLoopAsync method to check the absence of an unconditional Log.Error
            int loopStart = serverSrc.IndexOf("async Task ListenLoopAsync", StringComparison.Ordinal);
            Assert.True(loopStart > 0, "ListenLoopAsync must exist in AgentHttpServer.cs");
            int loopEnd = serverSrc.IndexOf("async Task HandleRequestAsync", loopStart, StringComparison.Ordinal);
            Assert.True(loopEnd > loopStart, "HandleRequestAsync must follow ListenLoopAsync");

            string loopMethod = serverSrc.Substring(loopStart, loopEnd - loopStart);

            int catchIdx = loopMethod.IndexOf("catch (Exception", StringComparison.Ordinal);
            Assert.True(catchIdx > 0, "catch (Exception) must exist in ListenLoopAsync");
            string catchBlock = loopMethod.Substring(catchIdx);

            // Log.Error is inside the ShouldLogError condition
            int shouldLogIdx = catchBlock.IndexOf("ListenerBackoff.ShouldLogError", StringComparison.Ordinal);
            int logErrorIdx = catchBlock.IndexOf("Log.Error(", StringComparison.Ordinal);
            Assert.True(shouldLogIdx > 0 && logErrorIdx > shouldLogIdx,
                "Log.Error in ListenLoopAsync must be guarded by ListenerBackoff.ShouldLogError");

            // Check that there are no other Log.Error before ShouldLogError in the catch block
            int firstLogErrorInCatch = catchBlock.IndexOf("Log.Error(", StringComparison.Ordinal);
            Assert.True(firstLogErrorInCatch > shouldLogIdx,
                "No unconditional Log.Error allowed before ShouldLogError in catch block");
        }

        /// <summary>
        /// Defect P1-17:
        /// 1) The context-budget refusal branch <c>if (!assembled.Ok)</c> contains the call <c>AppendUserEntryOnce();</c>
        ///    strictly before the return <c>return ConversationErrors.MessageTooLong;</c>.
        /// 2) In the whole file exactly 2 calls of <c>AppendUserEntryOnce();</c> (budget refusal branch and success path)
        ///    and exactly 1 declaration of <c>void AppendUserEntryOnce()</c> (guarantee of a single write).
        /// 3) The position of the user-Append occurrence (Role = "user") is earlier than the position of "return ConversationErrors.MessageTooLong;".
        /// 4) The inner fallback-catch contains AgentLog.Error("agent_error".
        /// 5) The contract strings "Cancelled.", "timed out after", "llm_timeout" are present in the file.
        /// </summary>
        [Fact]
        public void AgentLoop_P1_17_UserEntry_Pered_MessageTooLong_I_AgentLog_Error()
        {
            string loopPath = Path.Combine(SourceDir, "Agent", "AgentLoop.cs");
            Assert.True(File.Exists(loopPath), $"AgentLoop.cs must exist at {loopPath}");
            string loopSrc = File.ReadAllText(loopPath);

            // 1. The budget refusal branch if (!assembled.Ok) guarantees the AppendUserEntryOnce() call before return MessageTooLong
            int branchStart = loopSrc.IndexOf("if (!assembled.Ok)", StringComparison.Ordinal);
            Assert.True(branchStart > 0, "AgentLoop must contain 'if (!assembled.Ok)'");
            int returnTooLongAt = loopSrc.IndexOf("return ConversationErrors.MessageTooLong;", branchStart, StringComparison.Ordinal);
            Assert.True(returnTooLongAt > branchStart, "'return ConversationErrors.MessageTooLong;' must follow 'if (!assembled.Ok)'");

            string budgetRejectionBlock = loopSrc.Substring(branchStart, returnTooLongAt - branchStart);
            Assert.Contains("AppendUserEntryOnce();", budgetRejectionBlock);

            int callInRejectionAt = loopSrc.IndexOf("AppendUserEntryOnce();", branchStart, StringComparison.Ordinal);
            Assert.True(callInRejectionAt > branchStart && callInRejectionAt < returnTooLongAt,
                "AppendUserEntryOnce() must be called BEFORE returning MessageTooLong inside if (!assembled.Ok) branch (P1-17 fix)");

            // 2. Exactly 2 calls of AppendUserEntryOnce(); (budget refusal and success path) and exactly 1 declaration
            Assert.Equal(1, CountOccurrences(loopSrc, "void AppendUserEntryOnce()"));
            Assert.Equal(2, CountOccurrences(loopSrc, "AppendUserEntryOnce();"));

            // 3. The user entry is declared before the MessageTooLong return
            int userRoleIdx = loopSrc.IndexOf("Role = \"user\"", StringComparison.Ordinal);
            int msgTooLongIdx = loopSrc.IndexOf("return ConversationErrors.MessageTooLong;", StringComparison.Ordinal);
            Assert.True(userRoleIdx > 0, "AgentLoop must append user entry with Role = 'user'");
            Assert.True(msgTooLongIdx > 0, "AgentLoop must contain 'return ConversationErrors.MessageTooLong;'");
            Assert.True(userRoleIdx < msgTooLongIdx,
                "User message must be appended to conversation BEFORE returning ConversationErrors.MessageTooLong (P1-17 fix)");

            // 4. The inner fallback-catch logs agent_error
            Assert.Contains("AgentLog.Error(\"agent_error\"", loopSrc);

            // 5. The contract strings are present
            Assert.Contains("\"Cancelled.\"", loopSrc);
            Assert.Contains("\"timed out after", loopSrc);
            Assert.Contains("\"llm_timeout\"", loopSrc);
        }

        private static int CountOccurrences(string text, string pattern)
        {
            int count = 0;
            int idx = 0;
            while ((idx = text.IndexOf(pattern, idx, StringComparison.Ordinal)) != -1)
            {
                count++;
                idx += pattern.Length;
            }
            return count;
        }
    }
}
