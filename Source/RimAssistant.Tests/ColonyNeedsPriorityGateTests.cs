using System;
using System.IO;
using Xunit;

namespace RimAssistant.Tests
{
    /// <summary>
    /// Source-level gate tests verifying that world tools route priority evaluation and
    /// bill repeat-mode formatting through pure BCL helpers without duplication.
    /// </summary>
    public class ColonyNeedsPriorityGateTests
    {
        private static string FindToolsDir()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                string candidate = Path.Combine(dir.FullName, "Source", "Tools");
                if (Directory.Exists(candidate))
                {
                    return candidate;
                }
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException("Source/Tools directory not found from " + AppContext.BaseDirectory);
        }

        [Fact]
        public void GetColonyNeedsTool_RoutesAllSixPrioritiesThroughColonyPriorityOps()
        {
            string src = File.ReadAllText(Path.Combine(FindToolsDir(), "GetColonyNeedsTool.cs"));

            Assert.Contains("ColonyPriorityOps.Evaluate(", src);
            Assert.Contains("HuntingReadinessOps.IsReady(", src);
            Assert.Contains("FarmingOps.RecommendCells(", src);
            Assert.Contains("stop_doing", src);
            Assert.Contains("sufficient", src);
            Assert.Contains("weapons =", src);
            Assert.Contains("apparel =", src);
            Assert.Contains("mood =", src);
            Assert.Contains("housing =", src);
        }

        [Fact]
        public void BillTools_ShareBillOpsFormatRepeatMode()
        {
            string toolsDir = FindToolsDir();
            string listSrc = File.ReadAllText(Path.Combine(toolsDir, "ListWorkTablesTool.cs"));
            string updateSrc = File.ReadAllText(Path.Combine(toolsDir, "UpdateBillTool.cs"));

            Assert.Contains("BillOps.FormatRepeatMode(", listSrc);
            Assert.Contains("repeat_mode", listSrc);
            Assert.Contains("target_count", listSrc);
            Assert.Contains("suspended", listSrc);
            Assert.Contains("BillOps.FormatRepeatMode(", updateSrc);
        }

        [Fact]
        public void SummaryAndInventoryTools_ExposeMoodWeaponAndThermalReadiness()
        {
            string toolsDir = FindToolsDir();
            string summarySrc = File.ReadAllText(Path.Combine(toolsDir, "GetColonySummaryTool.cs"));
            string invSrc = File.ReadAllText(Path.Combine(toolsDir, "GetPawnInventoryTool.cs"));

            Assert.Contains("mood = mood", summarySrc);
            Assert.Contains("armed = armed", summarySrc);
            Assert.Contains("weapon = weaponDef", summarySrc);
            Assert.Contains("violent_capable", invSrc);
            Assert.Contains("comfy_temp_min", invSrc);
            Assert.Contains("comfy_temp_max", invSrc);
            Assert.Contains("has_tattered", invSrc);
            Assert.Contains("has_tainted", invSrc);
        }
    }
}
