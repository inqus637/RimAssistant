using System;
using System.Collections.Generic;

namespace RimAssistant.Tools
{
    public class CropCandidate
    {
        public string DefName;
        public string Label;
        public string Purpose;
        public bool AvailableNow;
        public int CellsSampled;
        public int CellsSowable;
        public bool RoofConflict;
        public int SowMinSkill;
    }

    public class CropDecision
    {
        public string ChosenDefName;
        public string ChosenLabel;
        public string ChosenPurpose;
        public int Considered;
        public int RejectedAvailability;
        public int RejectedSiteUnfit;
        public int RejectedRoof;
        public int CellsSampled;
        public int CellsSowable;
        public int SowMinSkill;
        public List<string> Notes;
    }

    /// <summary>
    /// Pure BCL helper for deterministic crop selection when creating a Zone_Growing.
    /// Evaluates candidate plant defs against research availability, roof interference,
    /// soil suitability, and seasonal temperature without depending on Verse/RimWorld types.
    /// </summary>
    public static class GrowingZoneCropOps
    {
        public const string NoteChosenFormat = "crop {0} chosen: sowable on this site right now ({1}, {2}/{3} sampled cells)";
        public const string NotePartialCellsFormat = "only {0} of {1} sampled cells can be sown now: vanilla gates CanNowPlantAt/GrowthSeasonNow reject the rest";
        public const string NoteSowMinSkillFormat = "sowing {0} requires plant skill {1}";
        public const string NoteNoCropFormat = "no crop is sowable on this site right now: {0} candidates blocked by research/availability, {1} by site (soil/temperature); the zone keeps the vanilla fallback crop (Zone_Growing.PlantDefToGrow returns Plant_Potato, or Plant_Toxipotato on fully polluted soil)";
        public const string VegetationNoteFormat = "vegetation on {0} of {1} sampled cells; vanilla sowers cut blocking plants before sowing (WorkGiver_GrowerSow.JobOnCell: JobMaker.MakeJob(JobDefOf.CutPlant, thing3))";

        public static string VegetationNote(int vegetatedCells, int sampledCells)
        {
            return string.Format(VegetationNoteFormat, vegetatedCells, sampledCells);
        }

        public static CropDecision Decide(IReadOnlyList<CropCandidate> candidates)
        {
            if (candidates == null || candidates.Count == 0)
            {
                return new CropDecision
                {
                    ChosenDefName = null,
                    ChosenLabel = null,
                    ChosenPurpose = null,
                    Considered = 0,
                    RejectedAvailability = 0,
                    RejectedSiteUnfit = 0,
                    RejectedRoof = 0,
                    CellsSampled = 0,
                    CellsSowable = 0,
                    SowMinSkill = 0,
                    Notes = new List<string>
                    {
                        string.Format(NoteNoCropFormat, 0, 0)
                    }
                };
            }

            int considered = 0;
            int rejectedAvailability = 0;
            int rejectedSiteUnfit = 0;
            int rejectedRoof = 0;
            int fallbackCellsSampled = 0;

            var eligible = new List<CropCandidate>();

            for (int i = 0; i < candidates.Count; i++)
            {
                var c = candidates[i];
                if (c == null)
                {
                    continue;
                }

                considered++;
                if (fallbackCellsSampled == 0 && c.CellsSampled > 0)
                {
                    fallbackCellsSampled = c.CellsSampled;
                }

                if (!c.AvailableNow)
                {
                    rejectedAvailability++;
                }
                else if (c.RoofConflict)
                {
                    rejectedRoof++;
                }
                else if (c.CellsSowable <= 0)
                {
                    rejectedSiteUnfit++;
                }
                else
                {
                    eligible.Add(c);
                }
            }

            if (eligible.Count == 0)
            {
                return new CropDecision
                {
                    ChosenDefName = null,
                    ChosenLabel = null,
                    ChosenPurpose = null,
                    Considered = considered,
                    RejectedAvailability = rejectedAvailability,
                    RejectedSiteUnfit = rejectedSiteUnfit,
                    RejectedRoof = rejectedRoof,
                    CellsSampled = fallbackCellsSampled,
                    CellsSowable = 0,
                    SowMinSkill = 0,
                    Notes = new List<string>
                    {
                        string.Format(NoteNoCropFormat, rejectedAvailability, rejectedSiteUnfit)
                    }
                };
            }

            // Deterministic priority ordering matching vanilla Command_SetPlantToGrow.GetPlantListPriority:
            // 1. Purpose: Food (4) > Health (3) > Beauty (2) > Misc/Unknown (1)
            // 2. CellsSowable descending
            // 3. Ordinal string comparison on DefName ascending
            eligible.Sort((a, b) =>
            {
                int pA = GetPurposePriority(a.Purpose);
                int pB = GetPurposePriority(b.Purpose);
                if (pA != pB)
                {
                    return pB.CompareTo(pA);
                }

                if (a.CellsSowable != b.CellsSowable)
                {
                    return b.CellsSowable.CompareTo(a.CellsSowable);
                }

                return string.Compare(a.DefName, b.DefName, StringComparison.Ordinal);
            });

            var chosen = eligible[0];
            var notes = new List<string>
            {
                string.Format(NoteChosenFormat, chosen.DefName, chosen.Purpose, chosen.CellsSowable, chosen.CellsSampled)
            };

            if (chosen.CellsSampled > 0 && chosen.CellsSowable < chosen.CellsSampled)
            {
                notes.Add(string.Format(NotePartialCellsFormat, chosen.CellsSowable, chosen.CellsSampled));
            }

            if (chosen.SowMinSkill > 0)
            {
                notes.Add(string.Format(NoteSowMinSkillFormat, chosen.DefName, chosen.SowMinSkill));
            }

            return new CropDecision
            {
                ChosenDefName = chosen.DefName,
                ChosenLabel = chosen.Label,
                ChosenPurpose = chosen.Purpose,
                Considered = considered,
                RejectedAvailability = rejectedAvailability,
                RejectedSiteUnfit = rejectedSiteUnfit,
                RejectedRoof = rejectedRoof,
                CellsSampled = chosen.CellsSampled,
                CellsSowable = chosen.CellsSowable,
                SowMinSkill = chosen.SowMinSkill,
                Notes = notes
            };
        }

        private static int GetPurposePriority(string purpose)
        {
            if (string.Equals(purpose, "Food", StringComparison.OrdinalIgnoreCase))
            {
                return 4;
            }
            if (string.Equals(purpose, "Health", StringComparison.OrdinalIgnoreCase))
            {
                return 3;
            }
            if (string.Equals(purpose, "Beauty", StringComparison.OrdinalIgnoreCase))
            {
                return 2;
            }
            return 1;
        }
    }
}
