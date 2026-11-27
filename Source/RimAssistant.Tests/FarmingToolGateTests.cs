using System;
using System.IO;
using Xunit;

namespace RimAssistant.Tests
{
    public class FarmingToolGateTests
    {
        private static readonly string RepoDir = FindRepoDir();
        private static readonly string ToolsDir = Path.Combine(RepoDir, "Source", "Tools");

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

        private static string ReadTool(string fileName) => File.ReadAllText(Path.Combine(ToolsDir, fileName));

        [Fact]
        public void CreateFarmPlotTool_UsesVanillaSetterReadBackAndBfsValidation()
        {
            string src = ReadTool("CreateFarmPlotTool.cs");
            string helper = ReadTool("FarmingWorldHelper.cs");

            Assert.Contains("FarmingOps.SelectPlotCellsBfs(", src);
            Assert.Contains("ZoneOps.BuildZoneCellPlan(", src);
            Assert.Contains("zone.SetPlantDefToGrow(", src);
            Assert.Contains("zone.GetPlantDefToGrow()", src);
            Assert.Contains("no_valid_soil_at_seed", src);

            Assert.Contains("Command_SetPlantToGrow.IsPlantAvailable(", helper);
            Assert.Contains("interferesWithRoof", helper);
            Assert.Contains("CanOverlapZones", helper);
            Assert.Contains("DesignationDefOf.CutPlant", helper);
            Assert.DoesNotContain(".DeregisterZone(", src + helper);
        }

        [Fact]
        public void GetFarmingOverviewTool_UsesTwelfthsGrowingPeriodAndPayloadBudget()
        {
            string src = ReadTool("GetFarmingOverviewTool.cs");

            Assert.Contains("GenTemperature.TwelfthsInAverageTemperatureRange(", src);
            Assert.Contains("ToolPayloadBudget.SelectPrefix(", src);
            Assert.Contains("FarmingOps.FindSoilPatches(", src);
            Assert.Contains("FarmingOps.DiagnoseZoneBlocker(", src);
            Assert.Contains("FarmingOps.ComputeYieldEstimate(", src);
            Assert.Contains("open_farming_viable", src);
        }

        [Fact]
        public void ManageFarmTool_UsesSafeTeardownHarvestableNowAndAllowsZeroZoneId()
        {
            string src = ReadTool("ManageFarmTool.cs");

            Assert.Contains("ZoneTeardown.DeleteZone(", src);
            Assert.Contains("plant.HarvestableNow", src);
            Assert.Contains("plant.Blighted", src);
            Assert.Contains("zone.RemoveCell(", src);
            Assert.DoesNotContain(".DeregisterZone(", src);
            Assert.DoesNotContain("zoneId > 0", src);
            Assert.DoesNotContain("zoneId == 0", src);
        }
    }
}
