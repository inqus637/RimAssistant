using System;
using System.Collections.Generic;
using System.Globalization;

namespace RimAssistant.Tools
{
    /// <summary>
    /// Snapshot of colony metrics fed into <see cref="ColonyPriorityOps.Evaluate"/>.
    /// Pure BCL DTO with no Verse/RimWorld dependencies.
    /// </summary>
    public sealed class ColonyPriorityInput
    {
        public int Colonists { get; set; }

        // 1. Health
        public int HostilesCount { get; set; }
        public int DownedCount { get; set; }
        public int BleedingCount { get; set; }
        public int SickCount { get; set; }
        public int WoundedCount { get; set; }
        public int ThermalIllCount { get; set; }

        // 2. Food
        public double DaysWorth { get; set; }
        public int HungryPawnCount { get; set; }
        public int FoodFarmCells { get; set; }
        public int RecommendedFarmCells { get; set; }
        public bool OpenFarmingViable { get; set; }
        public bool HasCookTable { get; set; }
        public bool HasCookBill { get; set; }
        public bool HasButcher { get; set; }

        // 3. Weapons
        public int CapableFighters { get; set; }
        public int ArmedCapable { get; set; }
        public int UnarmedCapable { get; set; }
        public int RangedArmed { get; set; }
        public bool HuntingReady { get; set; }
        public int LooseWeapons { get; set; }
        public int ForbiddenWeapons { get; set; }

        // 4. Apparel
        public int ColdExposedNow { get; set; }
        public int HeatExposedNow { get; set; }
        public int ColdRiskSeason { get; set; }
        public int HeatRiskSeason { get; set; }
        public int NakedCount { get; set; }
        public int TatteredCount { get; set; }
        public int LooseApparel { get; set; }
        public int ForbiddenApparel { get; set; }
        public bool HasTailor { get; set; }

        // 5. Mood
        public int MentalStateCount { get; set; }
        public int ExtremeBreakRisk { get; set; }
        public int MajorBreakRisk { get; set; }
        public int MinorBreakRisk { get; set; }
        public double MinMoodPct { get; set; } = 100.0;
        public int? WorstMoodPawnId { get; set; }

        // 6. Housing & Worktables
        public int RoofedBeds { get; set; }
        public int UnroofedBeds { get; set; }
        public int ColdBedrooms { get; set; }
        public int HotBedrooms { get; set; }
        public bool HasDining { get; set; }
        public bool HasJoy { get; set; }
        public bool HasCraftWeaponTable { get; set; }
        public bool HasResearchBench { get; set; }
    }

    /// <summary>
    /// Evaluated status across the 6 survival priorities plus anti-fixation guardrails.
    /// </summary>
    public sealed class ColonyPriorityVerdict
    {
        public string HealthStatus { get; set; } = ColonyPriorityOps.StatusOk;
        public string FoodStatus { get; set; } = ColonyPriorityOps.StatusOk;
        public string WeaponsStatus { get; set; } = ColonyPriorityOps.StatusOk;
        public string ApparelStatus { get; set; } = ColonyPriorityOps.StatusOk;
        public string MoodStatus { get; set; } = ColonyPriorityOps.StatusOk;
        public string HousingStatus { get; set; } = ColonyPriorityOps.StatusOk;

        public bool Starving { get; set; }
        public bool LowFood { get; set; }
        public bool FarmTargetMet { get; set; }
        public bool StopExpandingFarms { get; set; }
        public bool BasicWeaponsSufficient { get; set; }
        public List<string> MissingTables { get; set; } = new List<string>();

        public string TopPriority { get; set; } = ColonyPriorityOps.TierGrowth;
        public string TopStatus { get; set; } = ColonyPriorityOps.StatusOk;
        public string Reason { get; set; } = string.Empty;
        public List<string> Sufficient { get; set; } = new List<string>();
        public List<string> StopDoing { get; set; } = new List<string>();
    }

    /// <summary>
    /// Pure BCL evaluator for the 6-level RimWorld colony priority ladder:
    /// 1. Health -> 2. Food -> 3. Weapons -> 4. Apparel -> 5. Mood -> 6. Housing/Worktables.
    /// Enforces minimum-viable sufficiency caps so the agent does not over-invest in one
    /// tier (e.g., endless farms or weapon upgrades) while other survival needs fail.
    /// </summary>
    public static class ColonyPriorityOps
    {
        public const string StatusCritical = "critical";
        public const string StatusWarning = "warning";
        public const string StatusOk = "ok";

        public const string TierHealth = "health";
        public const string TierFood = "food";
        public const string TierWeapons = "weapons";
        public const string TierApparel = "apparel";
        public const string TierMood = "mood";
        public const string TierHousing = "housing";
        public const string TierGrowth = "growth";
        public const string TierNone = "none";

        public static ColonyPriorityVerdict Evaluate(ColonyPriorityInput input)
        {
            if (input == null)
            {
                return new ColonyPriorityVerdict
                {
                    TopPriority = TierNone,
                    TopStatus = StatusOk,
                    Reason = "no colony data"
                };
            }

            if (input.Colonists <= 0)
            {
                string healthEmpty = input.HostilesCount > 0 ? StatusCritical : StatusOk;
                return new ColonyPriorityVerdict
                {
                    HealthStatus = healthEmpty,
                    BasicWeaponsSufficient = true,
                    TopPriority = input.HostilesCount > 0 ? TierHealth : TierNone,
                    TopStatus = healthEmpty,
                    Reason = input.HostilesCount > 0 ? "active hostiles with no colonists" : "no colonists"
                };
            }

            var verdict = new ColonyPriorityVerdict();

            // 1. Health
            string healthReason = null;
            if (input.HostilesCount > 0)
            {
                verdict.HealthStatus = StatusCritical;
                healthReason = $"{input.HostilesCount} hostile(s) on map: defend colony";
            }
            else if (input.BleedingCount > 0 || input.DownedCount > 0 || input.ThermalIllCount > 0)
            {
                verdict.HealthStatus = StatusCritical;
                healthReason = "medical/thermal emergency: tend wounded or stabilize temp";
            }
            else if (input.SickCount > 0 || input.WoundedCount > 0)
            {
                verdict.HealthStatus = StatusWarning;
                healthReason = "colonist(s) need tending (order_pawn tend)";
            }

            // 2. Food (bounded by farm capacity + days_worth so colony never over-farms)
            verdict.Starving = input.DaysWorth < 2.0 || input.HungryPawnCount > 0;
            verdict.LowFood = input.DaysWorth < 5.0;
            verdict.FarmTargetMet = input.RecommendedFarmCells > 0 && input.FoodFarmCells >= input.RecommendedFarmCells;
            verdict.StopExpandingFarms = verdict.FarmTargetMet || !input.OpenFarmingViable || input.DaysWorth >= 6.0;

            string foodReason = null;
            if (verdict.Starving)
            {
                verdict.FoodStatus = StatusCritical;
                foodReason = verdict.StopExpandingFarms
                    ? "food <2d: forage/hunt/butcher/cook now; do not add more farms"
                    : $"food <2d: forage/hunt/cook now and plant 1 plot up to {input.RecommendedFarmCells} cells";
            }
            else if ((input.DaysWorth >= 5.0 && (input.HasCookBill || input.DaysWorth >= 7.0)) ||
                     (input.OpenFarmingViable && verdict.FarmTargetMet && input.HasCookTable && input.HasCookBill && input.DaysWorth >= 2.0))
            {
                verdict.FoodStatus = StatusOk;
            }
            else
            {
                verdict.FoodStatus = StatusWarning;
                if (verdict.FarmTargetMet && (!input.HasCookTable || !input.HasCookBill))
                {
                    foodReason = $"farms covered ({input.FoodFarmCells}/{input.RecommendedFarmCells}); add stove/campfire target cook bill";
                }
                else if (input.OpenFarmingViable && !verdict.FarmTargetMet)
                {
                    foodReason = $"low food (<5d): plant up to {input.RecommendedFarmCells} cells + cook target bill, then move on";
                }
                else
                {
                    foodReason = "low food (<5d): hunt/forage and set target cook bill";
                }
            }

            // 3. Weapons (any working weapon per fighter + 1 hunting ranged weapon is sufficient)
            verdict.BasicWeaponsSufficient = input.CapableFighters <= 0 ||
                (input.UnarmedCapable <= 0 && (input.HuntingReady || input.RangedArmed > 0));

            string weaponsReason = null;
            if (input.CapableFighters > 0 && (input.ArmedCapable <= 0 || (input.HostilesCount > 0 && input.UnarmedCapable > 0)))
            {
                verdict.WeaponsStatus = StatusCritical;
                weaponsReason = BuildUnarmedReason(input);
            }
            else if (input.CapableFighters > 0 && input.UnarmedCapable > 0)
            {
                verdict.WeaponsStatus = StatusWarning;
                weaponsReason = BuildUnarmedReason(input);
            }
            else if (input.CapableFighters > 0 && !input.HuntingReady && input.RangedArmed <= 0)
            {
                verdict.WeaponsStatus = StatusWarning;
                weaponsReason = "fighters armed melee-only; equip/craft 1 basic ranged weapon for hunting";
            }

            // 4. Apparel (temperature safety & coverage)
            string apparelReason = null;
            if (input.ColdExposedNow > 0)
            {
                verdict.ApparelStatus = StatusCritical;
                apparelReason = $"{input.ColdExposedNow} pawn(s) below comfy temp now: equip warm gear or target parka/tuque bill";
            }
            else if (input.HeatExposedNow > 0)
            {
                verdict.ApparelStatus = StatusCritical;
                apparelReason = $"{input.HeatExposedNow} pawn(s) above comfy temp now: equip/tailor dusters & hats";
            }
            else if (input.NakedCount > 0)
            {
                verdict.ApparelStatus = StatusCritical;
                apparelReason = $"{input.NakedCount} naked pawn(s): equip loose clothes or target basic shirt/pants";
            }
            else if (input.ColdRiskSeason > 0)
            {
                verdict.ApparelStatus = StatusWarning;
                apparelReason = $"{input.ColdRiskSeason} pawn(s) vulnerable to night/winter cold: target parka/tuque (1/pawn)";
            }
            else if (input.HeatRiskSeason > 0)
            {
                verdict.ApparelStatus = StatusWarning;
                apparelReason = $"{input.HeatRiskSeason} pawn(s) vulnerable to daytime heat: target duster/hat (1/pawn)";
            }
            else if (input.TatteredCount > 0)
            {
                verdict.ApparelStatus = StatusWarning;
                apparelReason = $"{input.TatteredCount} pawn(s) in tattered gear (<50% HP): replace via target bill";
            }

            // 5. Mood (break prevention)
            string moodReason = null;
            if (input.MentalStateCount > 0 || input.ExtremeBreakRisk > 0 || input.MajorBreakRisk > 0)
            {
                verdict.MoodStatus = StatusCritical;
                string who = input.WorstMoodPawnId.HasValue ? $" (worst pawn {input.WorstMoodPawnId.Value})" : string.Empty;
                moodReason = $"break risk: {input.ExtremeBreakRisk} extreme, {input.MajorBreakRisk} major, {input.MentalStateCount} broken{who}";
            }
            else if (input.MinorBreakRisk > 0 || input.MinMoodPct < 40.0)
            {
                verdict.MoodStatus = StatusWarning;
                string who = input.WorstMoodPawnId.HasValue ? $"pawn {input.WorstMoodPawnId.Value}" : "worst pawn";
                moodReason = $"low mood (min {Math.Round(input.MinMoodPct).ToString(CultureInfo.InvariantCulture)}%): inspect {who} & fix beds/table/joy";
            }

            // 6. Housing & Worktables (supporting 1..5)
            if (!input.HasCookTable)
            {
                verdict.MissingTables.Add("cook");
            }
            if (!input.HasButcher)
            {
                verdict.MissingTables.Add("butcher");
            }
            if (!input.HasCraftWeaponTable && input.CapableFighters > 0 &&
                (input.UnarmedCapable > 0 || (!input.HuntingReady && input.RangedArmed <= 0)) &&
                input.LooseWeapons <= 0)
            {
                verdict.MissingTables.Add("craft");
            }
            if (!input.HasTailor && verdict.ApparelStatus != StatusOk && input.LooseApparel <= 0)
            {
                verdict.MissingTables.Add("tailor");
            }
            if (!input.HasResearchBench)
            {
                verdict.MissingTables.Add("research");
            }

            string housingReason = null;
            if (input.RoofedBeds < input.Colonists || input.UnroofedBeds > 0)
            {
                verdict.HousingStatus = StatusCritical;
                housingReason = $"beds shortfall ({input.RoofedBeds}/{input.Colonists} roofed, {input.UnroofedBeds} outdoor): build roofed shelter & beds";
            }
            else if (input.ColdBedrooms > 0)
            {
                verdict.HousingStatus = StatusWarning;
                housingReason = $"{input.ColdBedrooms} cold bedroom(s) <10C: add heater/campfire/vents";
            }
            else if (input.HotBedrooms > 0)
            {
                verdict.HousingStatus = StatusWarning;
                housingReason = $"{input.HotBedrooms} hot bedroom(s) >32C: add cooler/passive cooler";
            }
            else if (!input.HasDining || !input.HasJoy)
            {
                verdict.HousingStatus = StatusWarning;
                housingReason = !input.HasDining && !input.HasJoy
                    ? "missing dining table/chairs and recreation building"
                    : (!input.HasDining ? "missing dining table/chairs (ate without table penalty)" : "missing recreation building");
            }
            else if (verdict.MissingTables.Count > 0)
            {
                verdict.HousingStatus = StatusWarning;
                housingReason = "missing worktable(s): " + string.Join(", ", verdict.MissingTables);
            }

            var tiers = new (string Name, string Status, string Reason)[]
            {
                (TierHealth, verdict.HealthStatus, healthReason),
                (TierFood, verdict.FoodStatus, foodReason),
                (TierWeapons, verdict.WeaponsStatus, weaponsReason),
                (TierApparel, verdict.ApparelStatus, apparelReason),
                (TierMood, verdict.MoodStatus, moodReason),
                (TierHousing, verdict.HousingStatus, housingReason)
            };

            foreach (var t in tiers)
            {
                if (t.Status == StatusOk)
                {
                    verdict.Sufficient.Add(t.Name);
                }
            }

            if (!PickFirstWithStatus(tiers, StatusCritical, verdict) &&
                !PickFirstWithStatus(tiers, StatusWarning, verdict))
            {
                verdict.TopPriority = TierGrowth;
                verdict.TopStatus = StatusOk;
                verdict.Reason = "all 6 survival priorities ok; safe for research, upgrades, and expansion";
            }

            if (verdict.TopPriority != TierGrowth)
            {
                if (verdict.StopExpandingFarms && (verdict.FoodStatus == StatusOk || verdict.FarmTargetMet))
                {
                    verdict.StopDoing.Add("expand_farms");
                }
                if (verdict.BasicWeaponsSufficient && verdict.WeaponsStatus == StatusOk)
                {
                    verdict.StopDoing.Add("upgrade_weapons");
                }
                if (verdict.ApparelStatus == StatusOk)
                {
                    verdict.StopDoing.Add("extra_apparel");
                }
                if (input.RoofedBeds >= input.Colonists && input.UnroofedBeds == 0 &&
                    input.ColdBedrooms == 0 && input.HotBedrooms == 0 &&
                    input.HasDining && input.HasJoy)
                {
                    verdict.StopDoing.Add("luxury_rooms");
                }
            }

            return verdict;
        }

        private static bool PickFirstWithStatus(
            (string Name, string Status, string Reason)[] tiers,
            string targetStatus,
            ColonyPriorityVerdict verdict)
        {
            foreach (var t in tiers)
            {
                if (t.Status == targetStatus)
                {
                    verdict.TopPriority = t.Name;
                    verdict.TopStatus = t.Status;
                    verdict.Reason = t.Reason ?? t.Name;
                    return true;
                }
            }
            return false;
        }

        private static string BuildUnarmedReason(ColonyPriorityInput input)
        {
            if (input.LooseWeapons > 0)
            {
                string prefix = input.ForbiddenWeapons > 0 ? "unforbid & " : string.Empty;
                return $"{input.UnarmedCapable} unarmed fighter(s); {prefix}equip loose weapon(s) ({input.LooseWeapons} on map)";
            }

            return $"{input.UnarmedCapable} unarmed fighter(s); craft basic weapon target={input.UnarmedCapable}, then move on";
        }
    }
}
