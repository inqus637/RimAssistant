using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RimAssistant.Core;
using RimWorld;
using RimWorld.Planet;
using Verse;
using Verse.AI.Group;

namespace RimAssistant.Tools
{
    /// <summary>
    /// Tool providing a compact threat overview: hostile lords, incoming caravans, storyteller incidents, and weather.
    /// </summary>
    public class GetThreatSummaryTool : ITool
    {
        public string Name => "get_threat_summary";

        public string Description => "Hostile groups on the map with positions, enemy caravans heading here, pending incidents, extreme weather.";

        public object ParametersSchema => new
        {
            type = "object",
            properties = new { }
        };

        public async Task<string> Execute(JObject args)
        {
            string extraErr = ToolArgs.RejectExtra(args);
            if (extraErr != null)
            {
                return JsonConvert.SerializeObject(new { error = extraErr });
            }

            await MainThreadDispatcher.EnsureGameLoadedAsync().ConfigureAwait(false);
            return await MainThreadDispatcher.EnqueueAsync(() =>
            {
                var map = Find.CurrentMap;
                if (map == null)
                {
                    return JsonConvert.SerializeObject(new { error = "no map" });
                }

                // 1. Hostile lords
                var hostileLordsRaw = new List<LordSample>();

                if (map.lordManager?.lords != null)
                {
                    foreach (var lord in map.lordManager.lords)
                    {
                        if (lord == null) continue;
                        if (lord.faction != null && lord.faction != Faction.OfPlayer &&
                            lord.faction.RelationKindWith(Faction.OfPlayer) == FactionRelationKind.Hostile)
                        {
                            int pCount = 0;
                            int spawnedCount = 0;
                            long sumX = 0;
                            long sumZ = 0;

                            if (lord.ownedPawns != null)
                            {
                                foreach (var p in lord.ownedPawns)
                                {
                                    if (p != null)
                                    {
                                        pCount++;
                                        if (p.Spawned)
                                        {
                                            sumX += p.Position.x;
                                            sumZ += p.Position.z;
                                            spawnedCount++;
                                        }
                                    }
                                }
                            }

                            string jobName = lord.LordJob?.GetType().Name ?? "";

                            hostileLordsRaw.Add(new LordSample
                            {
                                LordJob = jobName,
                                OwnedCount = pCount,
                                SpawnedCount = spawnedCount,
                                SumX = sumX,
                                SumZ = sumZ
                            });
                        }
                    }
                }

                int hostileLordCount = hostileLordsRaw.Count;
                int hostilePawnCount = ThreatOps.SumSpawned(hostileLordsRaw);
                int hostilePawnCountOwned = ThreatOps.SumOwned(hostileLordsRaw);
                var hostileLords = ThreatOps.AggregateLords(hostileLordsRaw, 8)
                    .Select(l => (object)new
                    {
                        lord_job = l.LordJob,
                        pawns = l.Pawns,
                        pawns_owned = l.PawnsOwned,
                        x = l.X,
                        z = l.Z
                    })
                    .ToList();

                // 2. Incoming caravans
                var incomingCaravans = new List<object>();
                var caravans = Find.WorldObjects?.Caravans;
                if (caravans != null)
                {
                    var mapTile = map.Tile;
                    foreach (var c in caravans)
                    {
                        if (c == null) continue;
                        if (!c.IsPlayerControlled && c.pather != null && c.pather.Moving && c.pather.Destination == mapTile)
                        {
                            incomingCaravans.Add(new
                            {
                                pawns = c.PawnsListForReading?.Count ?? 0,
                                tile = (int)c.Tile,
                                dest_tile = (int)c.pather.Destination
                            });
                            if (incomingCaravans.Count >= 5)
                            {
                                break;
                            }
                        }
                    }
                }

                // 3. Incident queue
                var incomingIncidents = new List<object>();
                try
                {
                    var queue = Find.Storyteller?.incidentQueue;
                    if (queue != null)
                    {
                        long ticksAbs = Find.TickManager != null ? Find.TickManager.TicksAbs : 0;
                        var qList = new List<QueuedIncident>();
                        foreach (var obj in queue)
                        {
                            if (obj is QueuedIncident qi && qi.FiringIncident?.def != null)
                            {
                                qList.Add(qi);
                            }
                        }
                        incomingIncidents = qList
                            .OrderBy(qi => qi.FireTick)
                            .Take(3)
                            .Select(qi => (object)new
                            {
                                incident = qi.FiringIncident.def.defName,
                                in_days = Math.Round((qi.FireTick - ticksAbs) / 60000.0, 1)
                            })
                            .ToList();
                    }
                }
                catch
                {
                    incomingIncidents = new List<object>();
                }

                // 4. Weather and temperature
                double outdoorTemp = map.mapTemperature != null ? Math.Round((double)map.mapTemperature.OutdoorTemp, 1) : 21.0;
                bool coldDanger = outdoorTemp < 5.0;
                bool hotDanger = outdoorTemp > 35.0;

                var weatherObj = new
                {
                    weather = map.weatherManager?.curWeather?.defName,
                    outdoor_temp_c = outdoorTemp,
                    cold_danger = coldDanger,
                    hot_danger = hotDanger
                };

                return JsonConvert.SerializeObject(new
                {
                    hostile_lords = hostileLords,
                    hostile_lord_count = hostileLordCount,
                    hostile_pawn_count = hostilePawnCount,
                    hostile_pawn_count_owned = hostilePawnCountOwned,
                    pawns_counted = "spawned",
                    incoming_caravans = incomingCaravans,
                    incoming_incidents = incomingIncidents,
                    weather = weatherObj
                });
            }).ConfigureAwait(false);
        }
    }
}
