using System;
using System.Collections.Generic;
using RimAssistant.Tools;
using Xunit;

namespace RimAssistant.Tests
{
    public class BuildingFunctionOpsTests
    {
        [Fact]
        public void AuditBed_Outdoor_ReturnsFalseWithOutdoorIssue()
        {
            var verdict = BuildingFunctionOps.AuditBed(
                inRoom: true,
                outdoors: true,
                hasRoof: true,
                temperatureC: 20f,
                nearbyCoveredCells: null);

            Assert.False(verdict.Functional);
            Assert.Contains(verdict.Issues, i => i.Contains("bed outdoors (mood penalty)"));
        }

        [Fact]
        public void AuditBed_NotInRoom_ReturnsFalseWithOutdoorIssue()
        {
            var verdict = BuildingFunctionOps.AuditBed(
                inRoom: false,
                outdoors: false,
                hasRoof: true,
                temperatureC: 20f,
                nearbyCoveredCells: null);

            Assert.False(verdict.Functional);
            Assert.Contains(verdict.Issues, i => i.Contains("bed outdoors (mood penalty)"));
        }

        [Fact]
        public void AuditBed_Roofless_ReturnsFalseWithRooflessIssue()
        {
            var verdict = BuildingFunctionOps.AuditBed(
                inRoom: true,
                outdoors: false,
                hasRoof: false,
                temperatureC: 20f,
                nearbyCoveredCells: null);

            Assert.False(verdict.Functional);
            Assert.Contains(verdict.Issues, i => i.Contains("bed without a roof"));
        }

        [Fact]
        public void AuditBed_ColdTemperature9_9_ReturnsFalseWithColdIssue()
        {
            var verdict = BuildingFunctionOps.AuditBed(
                inRoom: true,
                outdoors: false,
                hasRoof: true,
                temperatureC: 9.9f,
                nearbyCoveredCells: null);

            Assert.False(verdict.Functional);
            Assert.Contains(verdict.Issues, i => i.Contains("the room is cold (9.9°C)"));
        }

        [Fact]
        public void AuditBed_OkRoofRoom11C_ReturnsTrue()
        {
            var verdict = BuildingFunctionOps.AuditBed(
                inRoom: true,
                outdoors: false,
                hasRoof: true,
                temperatureC: 11.0f,
                nearbyCoveredCells: new[] { (10, 15) });

            Assert.True(verdict.Functional);
            Assert.Empty(verdict.Issues);
            Assert.Empty(verdict.Suggestions);
        }

        [Fact]
        public void AuditBed_OutsideWalls_ReturnsFalseWithOutsideWallsIssue()
        {
            var verdict = BuildingFunctionOps.AuditBed(
                inRoom: true,
                outdoors: false,
                hasRoof: true,
                temperatureC: 20f,
                nearbyCoveredCells: null,
                isEnclosed: false);

            Assert.False(verdict.Functional);
            Assert.Contains(verdict.Issues, i => i.Contains("bed outside walls"));
        }

        [Fact]
        public void AuditBed_EnclosedRoom_PreservesOriginalVerdict()
        {
            var verdict = BuildingFunctionOps.AuditBed(
                inRoom: true,
                outdoors: false,
                hasRoof: true,
                temperatureC: 18.0f,
                nearbyCoveredCells: new[] { (5, 5) },
                isEnclosed: true);

            Assert.True(verdict.Functional);
            Assert.Empty(verdict.Issues);
            Assert.Empty(verdict.Suggestions);
        }

        [Fact]
        public void AuditBed_WithIssuesAndCoveredCells_SuggestsFirstThreeCoords()
        {
            var cells = new (int x, int z)[]
            {
                (10, 20),
                (11, 20),
                (12, 20),
                (13, 20),
                (14, 20)
            };

            var verdict = BuildingFunctionOps.AuditBed(
                inRoom: false,
                outdoors: true,
                hasRoof: false,
                temperatureC: 5f,
                nearbyCoveredCells: cells);

            Assert.False(verdict.Functional);
            Assert.Equal(3, verdict.Issues.Count);
            Assert.Single(verdict.Suggestions);
            Assert.Contains("nearest roofed cells with walls: (10,20), (11,20), (12,20)", verdict.Suggestions[0]);
            Assert.DoesNotContain("(13,20)", verdict.Suggestions[0]);
        }

        [Fact]
        public void AuditBed_WithIssuesAndNoCoveredCells_SuggestsMoveToRoofedRoom()
        {
            var verdict = BuildingFunctionOps.AuditBed(
                inRoom: false,
                outdoors: true,
                hasRoof: true,
                temperatureC: 20f,
                nearbyCoveredCells: Array.Empty<(int x, int z)>());

            Assert.False(verdict.Functional);
            Assert.Single(verdict.Suggestions);
            Assert.Equal("place the bed in a roofed room (check_building_function after the move)", verdict.Suggestions[0]);
        }

        [Fact]
        public void AuditDoor_WithoutOppositePassable_ReturnsFalse()
        {
            // Only left and front are passable, not opposites
            var verdict = BuildingFunctionOps.AuditDoor(
                leftPassable: true,
                rightPassable: false,
                frontPassable: true,
                backPassable: false,
                leftSolid: false,
                rightSolid: true,
                frontSolid: false,
                backSolid: true);

            Assert.False(verdict.Functional);
            Assert.Contains(verdict.Issues, i => i.Contains("door is not in an opening (two passable opposite openings and at least one neighboring wall are needed)"));
        }

        [Fact]
        public void AuditDoor_InPassageWithSolidNeighbor_ReturnsTrue()
        {
            // Front & Back are passable (corridor), Left is solid wall
            var verdict = BuildingFunctionOps.AuditDoor(
                leftPassable: false,
                rightPassable: false,
                frontPassable: true,
                backPassable: true,
                leftSolid: true,
                rightSolid: false,
                frontSolid: false,
                backSolid: false);

            Assert.True(verdict.Functional);
            Assert.Empty(verdict.Issues);
            Assert.Empty(verdict.Suggestions);
        }

        [Fact]
        public void AuditDoor_OppositePassableWithoutSolidNeighbor_ReturnsFalse()
        {
            // Left & Right passable, but standing in open field with no solid neighbors
            var verdict = BuildingFunctionOps.AuditDoor(
                leftPassable: true,
                rightPassable: true,
                frontPassable: false,
                backPassable: false,
                leftSolid: false,
                rightSolid: false,
                frontSolid: false,
                backSolid: false);

            Assert.False(verdict.Functional);
            Assert.Contains(verdict.Issues, i => i.Contains("door is not in an opening (two passable opposite openings and at least one neighboring wall are needed)"));
        }

        [Fact]
        public void AuditWall_SolitaryWall_ReturnsTrueWithWarningSuggestion()
        {
            var verdict = BuildingFunctionOps.AuditWall(hasAdjacentBuilding: false);

            Assert.True(verdict.Functional);
            Assert.Empty(verdict.Issues);
            Assert.Single(verdict.Suggestions);
            Assert.Equal("the wall stands alone — continue the wall line", verdict.Suggestions[0]);
        }

        [Fact]
        public void AuditWall_WithAdjacentBuilding_ReturnsTrueWithoutSuggestions()
        {
            var verdict = BuildingFunctionOps.AuditWall(hasAdjacentBuilding: true);

            Assert.True(verdict.Functional);
            Assert.Empty(verdict.Issues);
            Assert.Empty(verdict.Suggestions);
        }

        [Fact]
        public void AuditStockpile_UnreachableFromHome_ReturnsFalse()
        {
            var verdict = BuildingFunctionOps.AuditStockpile(anyCellReachableFromHome: false, farmOverlapCells: 0);

            Assert.False(verdict.Functional);
            Assert.Contains(verdict.Issues, i => i.Contains("the stockpile is unreachable from the home zone"));
            Assert.Empty(verdict.Suggestions);
        }

        [Fact]
        public void AuditStockpile_FarmOverlap_ReturnsFalse()
        {
            var verdict = BuildingFunctionOps.AuditStockpile(anyCellReachableFromHome: true, farmOverlapCells: 5);

            Assert.False(verdict.Functional);
            Assert.Contains(verdict.Issues, i => i.Contains("the stockpile overlaps the farm by 5 cells"));
            Assert.Single(verdict.Suggestions);
            Assert.Equal("move the stockpile (nearest_shift from create_stockpile)", verdict.Suggestions[0]);
        }

        [Fact]
        public void AuditStockpile_Ok_ReturnsTrue()
        {
            var verdict = BuildingFunctionOps.AuditStockpile(anyCellReachableFromHome: true, farmOverlapCells: 0);

            Assert.True(verdict.Functional);
            Assert.Empty(verdict.Issues);
            Assert.Empty(verdict.Suggestions);
        }

        [Fact]
        public void AuditGrowing_LowFertility_ReturnsFalseWithFindGrowingSpot()
        {
            var verdict = BuildingFunctionOps.AuditGrowing(avgFertility: 0.6f, threshold: 0.8f);

            Assert.False(verdict.Functional);
            Assert.Contains(verdict.Issues, i => i.Contains("fertility is low (60% against the 80% threshold)"));
            Assert.Single(verdict.Suggestions);
            Assert.Equal("use get_farming_overview to find the best cells", verdict.Suggestions[0]);
        }

        [Fact]
        public void AuditGrowing_OkFertility_ReturnsTrue()
        {
            var verdict = BuildingFunctionOps.AuditGrowing(avgFertility: 1.0f, threshold: 0.8f);

            Assert.True(verdict.Functional);
            Assert.Empty(verdict.Issues);
            Assert.Empty(verdict.Suggestions);
        }

        [Fact]
        public void AuditTable_UnreachableFromHome_ReturnsFalse()
        {
            var verdict = BuildingFunctionOps.AuditTable(reachableFromHomeCenter: false);

            Assert.False(verdict.Functional);
            Assert.Contains(verdict.Issues, i => i.Contains("the table is unavailable to colonists (no passable route from the home zone)"));
            Assert.Single(verdict.Suggestions);
            Assert.Equal("check the walls/doors around the table (check_building_function on doors)", verdict.Suggestions[0]);
        }

        [Fact]
        public void AuditTable_ReachableFromHome_ReturnsTrue()
        {
            var verdict = BuildingFunctionOps.AuditTable(reachableFromHomeCenter: true);

            Assert.True(verdict.Functional);
            Assert.Empty(verdict.Issues);
            Assert.Empty(verdict.Suggestions);
        }
    }
}
