using System;
using System.Collections.Generic;
using RimAssistant.Tools;
using Xunit;

namespace RimAssistant.Tests
{
    public class GrowingZoneCropOpsTests
    {
        [Fact]
        public void Decide_EmptyCandidates_ReturnsNoCropNoteAndZeroCounters()
        {
            var d = GrowingZoneCropOps.Decide(new List<CropCandidate>());
            Assert.Null(d.ChosenDefName);
            Assert.Equal(0, d.Considered);
            Assert.Equal(0, d.RejectedAvailability);
            Assert.Equal(0, d.RejectedSiteUnfit);
            Assert.Equal(0, d.RejectedRoof);
            Assert.NotNull(d.Notes);
            Assert.NotEmpty(d.Notes);
            Assert.Contains(d.Notes, n => n.StartsWith("no crop is sowable on this site right now"));
        }

        [Fact]
        public void Decide_NullInput_DoesNotThrow()
        {
            var d = GrowingZoneCropOps.Decide(null);
            Assert.NotNull(d);
            Assert.Null(d.ChosenDefName);
            Assert.Equal(0, d.Considered);
            Assert.NotNull(d.Notes);
            Assert.NotEmpty(d.Notes);
            Assert.Contains(d.Notes, n => n.StartsWith("no crop is sowable on this site right now"));
        }

        [Fact]
        public void Decide_ResearchLockedCandidate_Rejected()
        {
            var candidates = new List<CropCandidate>
            {
                new CropCandidate
                {
                    DefName = "Plant_Devilstrand",
                    Label = "devilstrand",
                    Purpose = "Misc",
                    AvailableNow = false,
                    CellsSampled = 10,
                    CellsSowable = 10,
                    RoofConflict = false,
                    SowMinSkill = 10
                }
            };

            var d = GrowingZoneCropOps.Decide(candidates);
            Assert.Null(d.ChosenDefName);
            Assert.Equal(1, d.RejectedAvailability);
            Assert.Equal(0, d.RejectedSiteUnfit);
            Assert.Equal(0, d.RejectedRoof);
            Assert.Equal(1, d.Considered);
            Assert.NotNull(d.Notes);
            Assert.Contains(d.Notes, n => n.StartsWith("no crop is sowable on this site right now"));
        }

        [Fact]
        public void Decide_OutOfSeasonOrUnfitSite_Rejected()
        {
            var candidates = new List<CropCandidate>
            {
                new CropCandidate
                {
                    DefName = "Plant_Potato",
                    Label = "potato plant",
                    Purpose = "Food",
                    AvailableNow = true,
                    CellsSampled = 10,
                    CellsSowable = 0,
                    RoofConflict = false,
                    SowMinSkill = 0
                }
            };

            var d = GrowingZoneCropOps.Decide(candidates);
            Assert.Null(d.ChosenDefName);
            Assert.Equal(0, d.RejectedAvailability);
            Assert.Equal(1, d.RejectedSiteUnfit);
            Assert.Equal(0, d.RejectedRoof);
            Assert.Equal(1, d.Considered);
            Assert.NotNull(d.Notes);
            Assert.Contains(d.Notes, n => n.StartsWith("no crop is sowable on this site right now"));
        }

        [Fact]
        public void Decide_RoofConflict_Rejected()
        {
            var candidates = new List<CropCandidate>
            {
                new CropCandidate
                {
                    DefName = "Plant_TreeCocoa",
                    Label = "cocoa tree",
                    Purpose = "Food",
                    AvailableNow = true,
                    CellsSampled = 10,
                    CellsSowable = 10,
                    RoofConflict = true,
                    SowMinSkill = 7
                }
            };

            var d = GrowingZoneCropOps.Decide(candidates);
            Assert.Null(d.ChosenDefName);
            Assert.Equal(0, d.RejectedAvailability);
            Assert.Equal(0, d.RejectedSiteUnfit);
            Assert.Equal(1, d.RejectedRoof);
            Assert.Equal(1, d.Considered);
            Assert.NotNull(d.Notes);
            Assert.Contains(d.Notes, n => n.StartsWith("no crop is sowable on this site right now"));
        }

        [Fact]
        public void Decide_TwoSuitableCandidates_PicksDeterministicallyByDefName()
        {
            var candidates1 = new List<CropCandidate>
            {
                new CropCandidate
                {
                    DefName = "Plant_Zeta",
                    Label = "zeta plant",
                    Purpose = "Food",
                    AvailableNow = true,
                    CellsSampled = 10,
                    CellsSowable = 10,
                    RoofConflict = false,
                    SowMinSkill = 0
                },
                new CropCandidate
                {
                    DefName = "Plant_Alpha",
                    Label = "alpha plant",
                    Purpose = "Food",
                    AvailableNow = true,
                    CellsSampled = 10,
                    CellsSowable = 10,
                    RoofConflict = false,
                    SowMinSkill = 0
                }
            };

            var candidates2 = new List<CropCandidate>
            {
                new CropCandidate
                {
                    DefName = "Plant_Alpha",
                    Label = "alpha plant",
                    Purpose = "Food",
                    AvailableNow = true,
                    CellsSampled = 10,
                    CellsSowable = 10,
                    RoofConflict = false,
                    SowMinSkill = 0
                },
                new CropCandidate
                {
                    DefName = "Plant_Zeta",
                    Label = "zeta plant",
                    Purpose = "Food",
                    AvailableNow = true,
                    CellsSampled = 10,
                    CellsSowable = 10,
                    RoofConflict = false,
                    SowMinSkill = 0
                }
            };

            var d1 = GrowingZoneCropOps.Decide(candidates1);
            var d2 = GrowingZoneCropOps.Decide(candidates2);

            Assert.Equal("Plant_Alpha", d1.ChosenDefName);
            Assert.Equal("Plant_Alpha", d2.ChosenDefName);
        }

        [Fact]
        public void Decide_FoodPurposeBeatsMisc()
        {
            var candidates = new List<CropCandidate>
            {
                new CropCandidate
                {
                    DefName = "Plant_Cotton",
                    Label = "cotton plant",
                    Purpose = "Misc",
                    AvailableNow = true,
                    CellsSampled = 20,
                    CellsSowable = 20,
                    RoofConflict = false,
                    SowMinSkill = 0
                },
                new CropCandidate
                {
                    DefName = "Plant_Rice",
                    Label = "rice plant",
                    Purpose = "Food",
                    AvailableNow = true,
                    CellsSampled = 20,
                    CellsSowable = 10,
                    RoofConflict = false,
                    SowMinSkill = 0
                }
            };

            var d = GrowingZoneCropOps.Decide(candidates);
            Assert.Equal("Plant_Rice", d.ChosenDefName);
        }

        [Fact]
        public void Decide_MoreSowableCellsWinsOnEqualPurpose()
        {
            var candidates = new List<CropCandidate>
            {
                new CropCandidate
                {
                    DefName = "Plant_Corn",
                    Label = "corn plant",
                    Purpose = "Food",
                    AvailableNow = true,
                    CellsSampled = 20,
                    CellsSowable = 12,
                    RoofConflict = false,
                    SowMinSkill = 0
                },
                new CropCandidate
                {
                    DefName = "Plant_Rice",
                    Label = "rice plant",
                    Purpose = "Food",
                    AvailableNow = true,
                    CellsSampled = 20,
                    CellsSowable = 18,
                    RoofConflict = false,
                    SowMinSkill = 0
                }
            };

            var d = GrowingZoneCropOps.Decide(candidates);
            Assert.Equal("Plant_Rice", d.ChosenDefName);
        }

        [Fact]
        public void Decide_ChoosesFoodAndWritesChosenNote()
        {
            var candidates = new List<CropCandidate>
            {
                new CropCandidate
                {
                    DefName = "Plant_Rice",
                    Label = "rice plant",
                    Purpose = "Food",
                    AvailableNow = true,
                    CellsSampled = 10,
                    CellsSowable = 10,
                    RoofConflict = false,
                    SowMinSkill = 0
                }
            };

            var d = GrowingZoneCropOps.Decide(candidates);
            Assert.Equal("Plant_Rice", d.ChosenDefName);
            Assert.NotNull(d.Notes);
            Assert.Contains(d.Notes, n => n.StartsWith("crop Plant_Rice chosen"));
        }

        [Fact]
        public void Decide_PartialCells_IncludesPartialNote()
        {
            var candidates = new List<CropCandidate>
            {
                new CropCandidate
                {
                    DefName = "Plant_Rice",
                    Label = "rice plant",
                    Purpose = "Food",
                    AvailableNow = true,
                    CellsSampled = 10,
                    CellsSowable = 6,
                    RoofConflict = false,
                    SowMinSkill = 0
                }
            };

            var d = GrowingZoneCropOps.Decide(candidates);
            Assert.Equal("Plant_Rice", d.ChosenDefName);
            Assert.Contains(d.Notes, n => n.StartsWith("only 6 of 10 sampled cells can be sown now"));
        }

        [Fact]
        public void Decide_MinSkill_IncludesSkillNote()
        {
            var candidates = new List<CropCandidate>
            {
                new CropCandidate
                {
                    DefName = "Plant_Healroot",
                    Label = "healroot",
                    Purpose = "Health",
                    AvailableNow = true,
                    CellsSampled = 10,
                    CellsSowable = 10,
                    RoofConflict = false,
                    SowMinSkill = 8
                }
            };

            var d = GrowingZoneCropOps.Decide(candidates);
            Assert.Equal("Plant_Healroot", d.ChosenDefName);
            Assert.Contains(d.Notes, n => n.StartsWith("sowing Plant_Healroot requires plant skill 8"));
        }

        [Fact]
        public void VegetationNote_FormattedFromConstant()
        {
            Assert.Equal(string.Format(GrowingZoneCropOps.VegetationNoteFormat, 3, 10), GrowingZoneCropOps.VegetationNote(3, 10));
            Assert.Contains("WorkGiver_GrowerSow", GrowingZoneCropOps.VegetationNote(3, 10));
        }
    }
}
