using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using RimAssistant.Core;
using RimAssistant.Tools;

namespace RimAssistant.Agent
{
    public sealed class LivePawnDigest
    {
        public int Id { get; set; }
        public string Name { get; set; }
        public double Health { get; set; }
        public double MoodPct { get; set; }
        public double Food { get; set; }
        public string Weapon { get; set; }
        public string Job { get; set; }
        public string Flags { get; set; }
    }

    public sealed class LiveStateSnapshot
    {
        public double Day { get; set; }
        public string Season { get; set; }
        public int Hour { get; set; }
        public double OutdoorTempC { get; set; }
        public double TempDayC { get; set; }
        public double TempNightC { get; set; }
        public string Weather { get; set; }

        public ColonyPriorityInput PriorityInput { get; set; }
        public ColonyPriorityVerdict PriorityVerdict { get; set; }

        public List<string> Alerts { get; set; } = new List<string>();
        public int AlertsTotal { get; set; }
        public List<string> IncomingIncidents { get; set; } = new List<string>();

        public int WoodLog { get; set; }
        public int Steel { get; set; }
        public int Blocks { get; set; }
        public double PowerOutputW { get; set; }
        public double PowerDrawW { get; set; }
        public double BatteryPct { get; set; }
        public bool PowerDeficit { get; set; }
        public string ResearchDef { get; set; }
        public double ResearchPct { get; set; }
        public int ActiveProjects { get; set; }

        public List<LivePawnDigest> Colonists { get; set; } = new List<LivePawnDigest>();
        public int ColonistsDropped { get; set; }
        public string WorkingNotes { get; set; }
    }

    /// <summary>
    /// Pure BCL formatter for transient Block 4 live colony state and the RimWorld-tailored
    /// compaction prompt supplied to ModAgent's <c>ContextCompactor</c>.
    /// Zero Verse/Unity dependencies.
    /// </summary>
    public static class LiveStateOps
    {
        public const int MaxColonistDigestEntries = 14;
        public const int MaxAlertLines = 6;

        public const string SmartCompactionSystemPrompt =
            "You are a precise memory compactor for an autonomous RimWorld 1.6 colony AI.\n" +
            "Condense the previous summary and conversation segment into compact structured notes under 700 tokens.\n" +
            "KEEP ONLY durable operational memory:\n" +
            "1. Active Goals & Priority Plan: current multi-step builds, research focus, pending orders.\n" +
            "2. Infrastructure & Bills: room IDs/roles, farm zone IDs/crops, stockpile IDs, worktable bill IDs and repeat modes.\n" +
            "3. Colonist & Map Facts: permanent traits (NonViolent/Brawler/Nudist), weapon assignments, ore/resource veins, blockers/failures.\n" +
            "DROP stale transient state (old game ticks, old food-day counts, old pawn coordinates, old weather, old routine read-tool dumps) " +
            "because fresh live telemetry is injected at the tail of every prompt.\n" +
            "Do not invent IDs, coordinates, or facts.";

        public static string Format(LiveStateSnapshot snap)
        {
            if (snap == null)
            {
                return string.Empty;
            }

            var inv = CultureInfo.InvariantCulture;
            var pi = snap.PriorityInput ?? new ColonyPriorityInput();
            var pv = snap.PriorityVerdict ?? ColonyPriorityOps.Evaluate(pi);

            var sb = new StringBuilder(1600);
            sb.AppendLine("[Colony Live State]");
            sb.Append("Time: Day ").Append(snap.Day.ToString("0.0", inv))
              .Append(" (").Append(snap.Season ?? "Unknown").Append(", ").Append(snap.Hour).Append("h)")
              .Append(" | Temp: ").Append(snap.OutdoorTempC.ToString("0.#", inv))
              .Append("C (day ").Append(snap.TempDayC.ToString("0.#", inv))
              .Append("C / night ").Append(snap.TempNightC.ToString("0.#", inv)).Append("C)")
              .Append(" | Weather: ").Append(snap.Weather ?? "Clear")
              .AppendLine();

            sb.Append("Priority: TOP=").Append(pv.TopPriority)
              .Append(" [").Append(pv.TopStatus).Append("] -> ").Append(pv.Reason)
              .AppendLine();

            sb.Append("Tiers:")
              .Append(" health=").Append(pv.HealthStatus)
              .Append(" food=").Append(pv.FoodStatus)
              .Append('(').Append(pi.DaysWorth.ToString("0.#", inv)).Append("d,farm=")
              .Append(pi.FoodFarmCells).Append('/').Append(pi.RecommendedFarmCells).Append(')')
              .Append(" weapons=").Append(pv.WeaponsStatus)
              .Append('(').Append(pi.ArmedCapable).Append('/').Append(pi.CapableFighters)
              .Append(",hunt=").Append(pi.HuntingReady ? "yes" : "no").Append(')')
              .Append(" apparel=").Append(pv.ApparelStatus)
              .Append(" mood=").Append(pv.MoodStatus)
              .Append("(min=").Append(Math.Round(pi.MinMoodPct).ToString(inv)).Append("%)")
              .Append(" housing=").Append(pv.HousingStatus)
              .Append("(beds=").Append(pi.RoofedBeds).Append('/').Append(pi.Colonists).Append(')')
              .AppendLine();

            if (pv.StopDoing != null && pv.StopDoing.Count > 0)
            {
                sb.Append("StopDoing: ").Append(string.Join(", ", pv.StopDoing)).AppendLine();
            }

            if (snap.Alerts != null && snap.Alerts.Count > 0)
            {
                sb.Append("Alerts(").Append(snap.AlertsTotal > 0 ? snap.AlertsTotal : snap.Alerts.Count).Append("): ")
                  .Append(string.Join("; ", snap.Alerts));
                if (snap.AlertsTotal > snap.Alerts.Count)
                {
                    sb.Append(" (+").Append(snap.AlertsTotal - snap.Alerts.Count).Append(" more)");
                }
                sb.AppendLine();
            }
            else
            {
                sb.AppendLine("Alerts(0): none");
            }

            string incidents = (snap.IncomingIncidents != null && snap.IncomingIncidents.Count > 0)
                ? string.Join(", ", snap.IncomingIncidents)
                : "none";
            sb.Append("Threats: hostiles=").Append(pi.HostilesCount)
              .Append(" | Incoming: ").Append(incidents)
              .AppendLine();

            sb.Append("Resources: WoodLog=").Append(snap.WoodLog)
              .Append(" Steel=").Append(snap.Steel)
              .Append(" Blocks=").Append(snap.Blocks)
              .Append(" | LooseGear: weapons=").Append(pi.LooseWeapons)
              .Append("(forb=").Append(pi.ForbiddenWeapons).Append(')')
              .Append(" apparel=").Append(pi.LooseApparel)
              .Append("(forb=").Append(pi.ForbiddenApparel).Append(')')
              .AppendLine();

            string resStr = string.IsNullOrWhiteSpace(snap.ResearchDef)
                ? "IDLE"
                : $"{snap.ResearchDef} ({Math.Round(snap.ResearchPct * 100.0).ToString(inv)}%)";
            sb.Append("Power: ").Append(Math.Round(snap.PowerOutputW).ToString(inv)).Append('/')
              .Append(Math.Round(snap.PowerDrawW).ToString(inv)).Append("W")
              .Append("(bat=").Append(Math.Round(snap.BatteryPct * 100.0).ToString(inv))
              .Append("%,deficit=").Append(snap.PowerDeficit ? "true" : "false").Append(')')
              .Append(" | Research: ").Append(resStr)
              .Append(" | ActiveProjects: ").Append(snap.ActiveProjects)
              .AppendLine();

            if (snap.Colonists != null && snap.Colonists.Count > 0)
            {
                sb.Append("Colonists(").Append(pi.Colonists > 0 ? pi.Colonists : snap.Colonists.Count).AppendLine("):");
                foreach (var c in snap.Colonists)
                {
                    if (c == null) continue;
                    sb.Append("- id=").Append(c.Id)
                      .Append(' ').Append(c.Name ?? "Pawn")
                      .Append(" hp=").Append(c.Health.ToString("0.00", inv))
                      .Append(" mood=").Append(Math.Round(c.MoodPct).ToString(inv)).Append('%')
                      .Append(" food=").Append(c.Food.ToString("0.00", inv))
                      .Append(" eq=").Append(string.IsNullOrEmpty(c.Weapon) ? "NONE" : c.Weapon)
                      .Append(" job=").Append(string.IsNullOrEmpty(c.Job) ? "Idle" : c.Job);
                    if (!string.IsNullOrEmpty(c.Flags))
                    {
                        sb.Append(" [").Append(c.Flags).Append(']');
                    }
                    sb.AppendLine();
                }

                if (snap.ColonistsDropped > 0)
                {
                    sb.Append("...(+").Append(snap.ColonistsDropped).AppendLine(" more colonists)");
                }
            }

            if (!string.IsNullOrWhiteSpace(snap.WorkingNotes))
            {
                sb.AppendLine("[Agent Working Notes]");
                sb.AppendLine(snap.WorkingNotes.Trim());
            }

            sb.Append("[Monitoring Guidance] Live State covers routine needs/alerts/threats/power/clock/weather/pawns/research. Use drill-down tools (get_base_overview, get_farming_overview, get_zone_analysis, list_work_tables, get_pawn_details, get_pawn_inventory, get_research_status) only when needed to act, and use manage_notes to keep durable plans/facts.");
            return sb.ToString();
        }
    }
}
