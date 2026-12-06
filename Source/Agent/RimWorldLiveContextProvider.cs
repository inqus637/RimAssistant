using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ModAgent.Abstractions;
using RimAssistant.Construction;
using RimAssistant.Core;
using RimAssistant.Tools;
using RimWorld;
using Verse;

namespace RimAssistant.Agent
{
    /// <summary>
    /// ModAgent Block 4 <see cref="IContextProvider"/> used during autonomous monitoring cycles.
    /// Gathers fresh colony telemetry on the RimWorld main thread without polluting append-only
    /// conversation history, preserving KV-cache prefix reuse across Blocks 1..3.
    /// </summary>
    public sealed class RimWorldLiveContextProvider : IContextProvider
    {
        private readonly string _conversationId;

        public RimWorldLiveContextProvider(string conversationId)
        {
            _conversationId = conversationId;
        }

        public async Task<string> GetLiveContextAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            LiveStateSnapshot snapshot = await MainThreadDispatcher.EnqueueAsync(() =>
            {
                if (Current.ProgramState != ProgramState.Playing)
                {
                    return null;
                }

                Map map = Find.CurrentMap;
                if (map == null)
                {
                    return null;
                }

                return CollectSnapshotOnMainThread(map);
            }).ConfigureAwait(false);

            cancellationToken.ThrowIfCancellationRequested();

            if (snapshot == null)
            {
                return null;
            }

            bool urgent = snapshot.PriorityVerdict?.TopStatus == ColonyPriorityOps.StatusCritical ||
                          (snapshot.PriorityInput != null && snapshot.PriorityInput.HostilesCount > 0);
            AutonomousCoordinator.ReportLiveUrgency(urgent);

            snapshot.WorkingNotes = ConversationStore.GetWorkingNotes(_conversationId);
            return LiveStateOps.Format(snapshot);
        }

        private static LiveStateSnapshot CollectSnapshotOnMainThread(Map map)
        {
            var needs = GetColonyNeedsTool.CollectNeedsSnapshot(map);

            int ticksGame = Find.TickManager != null ? Find.TickManager.TicksGame : 0;
            long absTicks = Find.TickManager != null ? Find.TickManager.TicksAbs : 0;
            UnityEngine.Vector2 longLat = Find.WorldGrid != null
                ? Find.WorldGrid.LongLatOf(map.Tile)
                : UnityEngine.Vector2.zero;

            var snap = new LiveStateSnapshot
            {
                Day = Math.Round((double)ticksGame / 60000.0, 1),
                Season = GenDate.Season(absTicks, longLat).ToString(),
                Hour = GenDate.HourInteger(absTicks, longLat.x),
                OutdoorTempC = needs.RoundedTemp,
                TempDayC = needs.RoundedTempDay,
                TempNightC = needs.RoundedTempNight,
                Weather = map.weatherManager?.curWeather?.defName ?? "Clear",
                PriorityInput = needs.PriorityInput,
                PriorityVerdict = needs.Verdict,
                Alerts = GetColonyAlertsTool.CollectCompactAlerts(LiveStateOps.MaxAlertLines, out int alertsTotal),
                AlertsTotal = alertsTotal,
                IncomingIncidents = CollectIncomingIncidents(absTicks),
                PowerOutputW = needs.PowerOutput,
                PowerDrawW = needs.PowerDraw,
                PowerDeficit = needs.PowerDeficit,
                BatteryPct = CollectAverageBatteryPct(map)
            };

            CollectMaterials(map, out int wood, out int steel, out int blocks);
            snap.WoodLog = wood;
            snap.Steel = steel;
            snap.Blocks = blocks;

            ResearchProjectDef curResearch = Find.ResearchManager?.GetProject();
            if (curResearch != null)
            {
                snap.ResearchDef = curResearch.defName;
                snap.ResearchPct = Math.Round((double)curResearch.ProgressPercent, 2);
            }

            snap.ActiveProjects = CountActiveConstructionProjects(map);
            CollectColonistDigests(map, snap);
            return snap;
        }

        private static List<string> CollectIncomingIncidents(long absTicks)
        {
            var result = new List<string>();
            try
            {
                var queue = Find.Storyteller?.incidentQueue;
                if (queue == null)
                {
                    return result;
                }

                var queued = new List<QueuedIncident>();
                foreach (var obj in queue)
                {
                    if (obj is QueuedIncident qi && qi.FiringIncident?.def != null)
                    {
                        queued.Add(qi);
                    }
                }

                foreach (var qi in queued.OrderBy(q => q.FireTick).Take(3))
                {
                    double inDays = Math.Round((qi.FireTick - absTicks) / 60000.0, 1);
                    result.Add($"{qi.FiringIncident.def.defName}({inDays:0.#}d)");
                }
            }
            catch
            {
                // Ignore storyteller queue read races; return what was gathered.
            }

            return result;
        }

        private static double CollectAverageBatteryPct(Map map)
        {
            var buildings = map.listerBuildings?.allBuildingsColonist;
            if (buildings == null || buildings.Count == 0)
            {
                return 0.0;
            }

            double sum = 0.0;
            int count = 0;
            for (int i = 0; i < buildings.Count; i++)
            {
                var b = buildings[i];
                var batt = b?.TryGetComp<CompPowerBattery>();
                if (batt == null) continue;
                sum += batt.StoredEnergyPct;
                count++;
            }

            return count > 0 ? Math.Round(sum / count, 2) : 0.0;
        }

        private static void CollectMaterials(Map map, out int wood, out int steel, out int blocks)
        {
            var tally = MaterialInventoryScanner.Collect(map);
            wood = tally.GetAvailable("WoodLog");
            steel = tally.GetAvailable("Steel");
            blocks = 0;
            foreach (var kv in tally.Available)
            {
                if (kv.Key != null && kv.Key.StartsWith("Blocks", StringComparison.Ordinal))
                {
                    blocks += kv.Value;
                }
            }
        }

        private static int CountActiveConstructionProjects(Map map)
        {
            var comp = ConstructionProjectsComponent.GetInstance();
            if (comp?.projects == null)
            {
                return 0;
            }

            int tile = (int)map.Tile;
            int count = 0;
            for (int i = 0; i < comp.projects.Count; i++)
            {
                var p = comp.projects[i];
                if (p != null &&
                    p.MapTile == tile &&
                    p.Stage != ConstructionStage.Built &&
                    p.Stage != ConstructionStage.Verified)
                {
                    count++;
                }
            }

            return count;
        }

        private static void CollectColonistDigests(Map map, LiveStateSnapshot snap)
        {
            var colonists = map.mapPawns?.FreeColonists;
            if (colonists == null || colonists.Count == 0)
            {
                return;
            }

            var ordered = new List<(int UrgencyScore, LivePawnDigest Digest)>(colonists.Count);
            for (int i = 0; i < colonists.Count; i++)
            {
                Pawn p = colonists[i];
                if (p == null) continue;

                double health = p.health?.summaryHealth != null
                    ? Math.Round((double)p.health.summaryHealth.SummaryHealthPercent, 2)
                    : (p.MaxHitPoints > 0 ? Math.Round((double)p.HitPoints / p.MaxHitPoints, 2) : 1.0);
                double moodPct = p.needs?.mood != null
                    ? Math.Round((double)p.needs.mood.CurLevel * 100.0, 0)
                    : 100.0;
                double food = p.needs?.food != null
                    ? Math.Round((double)p.needs.food.CurLevel, 2)
                    : 1.0;

                ThingWithComps primary = p.equipment?.Primary;
                string weapon = (primary != null && (primary.def?.IsWeapon ?? false))
                    ? primary.def.defName
                    : null;

                var flags = new List<string>(4);
                int urgency = 0;
                if (p.Downed) { flags.Add("DOWN"); urgency += 100; }
                if (p.health?.hediffSet != null && p.health.hediffSet.BleedRateTotal > 0.01f) { flags.Add("BLEED"); urgency += 90; }
                if (p.InMentalState) { flags.Add("MENTAL"); urgency += 80; }
                if (p.mindState?.mentalBreaker != null)
                {
                    if (p.mindState.mentalBreaker.BreakExtremeIsImminent) { flags.Add("EXTREME_BRK"); urgency += 60; }
                    else if (p.mindState.mentalBreaker.BreakMajorIsImminent) { flags.Add("MAJOR_BRK"); urgency += 40; }
                }
                if (p.WorkTagIsDisabled(WorkTags.Violent)) { flags.Add("NV"); }
                else if (weapon == null) { urgency += 20; }
                if (p.Drafted) { flags.Add("DRAFTED"); }
                if (food < 0.25) { urgency += 30; }
                if (health < 0.85) { urgency += 25; }

                ordered.Add((urgency, new LivePawnDigest
                {
                    Id = p.thingIDNumber,
                    Name = p.Name?.ToStringShort ?? p.LabelShort ?? $"#{p.thingIDNumber}",
                    Health = health,
                    MoodPct = moodPct,
                    Food = food,
                    Weapon = weapon,
                    Job = p.CurJob?.def?.defName ?? p.CurJobDef?.defName ?? "Idle",
                    Flags = flags.Count > 0 ? string.Join(",", flags) : null
                }));
            }

            ordered.Sort((a, b) =>
            {
                int cmp = b.UrgencyScore.CompareTo(a.UrgencyScore);
                return cmp != 0 ? cmp : a.Digest.Id.CompareTo(b.Digest.Id);
            });

            int take = Math.Min(LiveStateOps.MaxColonistDigestEntries, ordered.Count);
            for (int i = 0; i < take; i++)
            {
                snap.Colonists.Add(ordered[i].Digest);
            }
            snap.ColonistsDropped = Math.Max(0, ordered.Count - take);
        }
    }
}
