using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RimAssistant.Agent;
using RimAssistant.Core;
using RimWorld;
using Verse;

namespace RimAssistant.Tools
{
    /// <summary>
    /// Tool providing a list of pawns filtered by kind with brief or full state details.
    /// </summary>
    public class GetPawnsTool : ITool
    {
        /// <summary>
        /// Character budget for the "pawns" array. Live measurement (builds 2026-11-06/08, dev/exec_tool,
        /// compact JSON): get_pawns {"kind":"all","limit":50} = 7797 chars with the "pawns" array alone at
        /// 7636 chars for 48 pawns, i.e. ~159 chars per pawn (details=brief). limit=100 returned the same
        /// 7636 chars, so the count cap is not the binding constraint - the byte budget is.
        ///
        /// MaxResponsePayloadChars = 5200 stays strictly below ToolResultBudget.MaxToolResultChars (6000):
        /// the pawn envelope (kind/details/count/total/truncated/limit + the new returned/total/dropped
        /// counters + note) is ~250 chars, and the remaining ~550 chars are the HTTP envelope headroom, so
        /// the last-line truncator no longer fires on this tool. With EnvelopeReserveChars = 250 the array
        /// budget is 4950 chars, which holds 30 whole pawn records of the live ~159-char size
        /// (the 31st would need 4961 chars), with pawns_returned/pawns_total/dropped telling the model
        /// what is missing, instead of a blind mid-array cut at 6000.
        ///
        /// "limit" is NOT changed: it stays a count cap (default 30, 1..100); this budget is layered on top.
        /// </summary>
        private const int MaxResponsePayloadChars = 5200;
        private const int EnvelopeReserveChars = 250;

        public string Name => "get_pawns";

        public string Description => "Lists pawns on the map filtered by kind (colonists, animals, hostiles, all); full details for up to 3 pawns.";

        public object ParametersSchema => new
        {
            type = "object",
            properties = new
            {
                kind = new
                {
                    type = "string",
                    description = "Pawn group to list",
                    @enum = new[] { "colonists", "animals", "hostiles", "pawns", "all" },
                    @default = "colonists"
                },
                details = new
                {
                    type = "string",
                    description = "'full' needs <= 3 pawns",
                    @enum = new[] { "brief", "full" },
                    @default = "brief"
                },
                limit = new
                {
                    type = "integer",
                    description = "Max pawns (1..100)",
                    @default = 30
                }
            }
        };

        public async Task<string> Execute(JObject args)
        {
            string extraErr = ToolArgs.RejectExtra(args, "kind", "details", "limit");
            if (extraErr != null)
            {
                return JsonConvert.SerializeObject(new { error = extraErr });
            }

            string rawKind = args?["kind"]?.ToString();
            string kind = string.IsNullOrWhiteSpace(rawKind) ? "colonists" : rawKind.Trim().ToLowerInvariant();
            if (kind != "colonists" && kind != "animals" && kind != "hostiles" && kind != "pawns" && kind != "all")
            {
                return JsonConvert.SerializeObject(new
                {
                    error = $"unknown kind '{rawKind}'; allowed: colonists, animals, hostiles, pawns, all"
                });
            }

            string rawDetails = args?["details"]?.ToString();
            string details = string.IsNullOrWhiteSpace(rawDetails) ? "brief" : rawDetails.Trim().ToLowerInvariant();
            if (details != "brief" && details != "full")
            {
                return JsonConvert.SerializeObject(new
                {
                    error = $"unknown details '{rawDetails}'; allowed: brief, full"
                });
            }

            int limit = ToolArgs.GetInt(args, "limit", 30, 1, 100);

            await MainThreadDispatcher.EnsureGameLoadedAsync().ConfigureAwait(false);
            return await MainThreadDispatcher.EnqueueAsync(() =>
            {
                var map = Find.CurrentMap;
                if (map == null)
                {
                    return JsonConvert.SerializeObject(new { error = "no map" });
                }

                var allPawns = map.mapPawns?.AllPawns;
                IEnumerable<Pawn> spawnedPawns = allPawns != null
                    ? allPawns.Where(p => p != null && p.Spawned)
                    : Enumerable.Empty<Pawn>();

                var playerFaction = Faction.OfPlayer;

                IEnumerable<Pawn> filtered;
                switch (kind)
                {
                    case "colonists":
                        filtered = spawnedPawns.Where(p =>
                            p.Faction == playerFaction &&
                            !p.IsPrisonerOfColony &&
                            p.RaceProps?.Humanlike == true
                        );
                        break;
                    case "animals":
                        filtered = spawnedPawns.Where(p => p.RaceProps?.Animal == true);
                        break;
                    case "hostiles":
                        filtered = spawnedPawns.Where(p =>
                            p.Faction != null &&
                            p.Faction != playerFaction &&
                            playerFaction != null &&
                            p.Faction.RelationKindWith(playerFaction) == FactionRelationKind.Hostile
                        );
                        break;
                    case "pawns":
                        filtered = spawnedPawns.Where(p => p.RaceProps?.Humanlike == true);
                        break;
                    case "all":
                        filtered = spawnedPawns;
                        break;
                    default:
                        filtered = Enumerable.Empty<Pawn>();
                        break;
                }

                var matching = filtered.OrderBy(p => p.thingIDNumber).ToList();
                int matchingCount = matching.Count;

                if (details == "full" && matchingCount > 3)
                {
                    return JsonConvert.SerializeObject(new
                    {
                        error = $"details=full requires at most 3 matching pawns, got {matchingCount}; use details=brief or narrow kind"
                    });
                }

                var compact = WorldSliceFormatters.CompactList(matching, limit);
                var selectedPawns = compact.Items;
                bool isFull = details == "full";
                var pawnCandidates = new List<object>(selectedPawns.Count);

                foreach (var p in selectedPawns)
                {
                    string factionName;
                    if (p.Faction != null)
                    {
                        factionName = p.Faction.Name ?? p.Faction.def?.defName ?? "none";
                    }
                    else
                    {
                        factionName = "none";
                    }

                    string pawnName = p.Name?.ToStringShort ?? p.LabelShort ?? "";
                    string kindDefName = p.kindDef?.defName ?? "";
                    string raceDefName = p.def?.defName ?? "";
                    string mentalState = p.InMentalState ? p.MentalStateDef?.defName : null;

                    if (isFull)
                    {
                        float healthPercent = 1f;
                        if (p.health?.summaryHealth != null)
                        {
                            healthPercent = p.health.summaryHealth.SummaryHealthPercent;
                        }
                        else if (p.MaxHitPoints > 0)
                        {
                            healthPercent = (float)p.HitPoints / p.MaxHitPoints;
                        }
                        double health = Math.Round((double)healthPercent, 2);

                        var needs = new List<object>();
                        if (p.needs?.AllNeeds != null)
                        {
                            foreach (var need in p.needs.AllNeeds)
                            {
                                if (need == null || need.def == null || float.IsNaN(need.CurLevel) || float.IsInfinity(need.CurLevel))
                                {
                                    continue;
                                }

                                needs.Add(new
                                {
                                    def = need.def.defName,
                                    level = Math.Round((double)need.CurLevel, 2)
                                });
                            }
                        }

                        var skills = new List<object>();
                        if (p.skills?.skills != null)
                        {
                            foreach (var skill in p.skills.skills)
                            {
                                if (skill == null || skill.Level <= 0 || skill.def == null)
                                {
                                    continue;
                                }

                                skills.Add(new
                                {
                                    def = skill.def.defName,
                                    level = skill.Level
                                });
                            }
                        }

                        pawnCandidates.Add(new
                        {
                            id = p.thingIDNumber,
                            name = pawnName,
                            kind = kindDefName,
                            race = raceDefName,
                            faction = factionName,
                            x = p.Position.x,
                            z = p.Position.z,
                            downed = p.Downed,
                            drafted = p.Drafted,
                            prisoner = p.IsPrisonerOfColony,
                            mental_state = mentalState,
                            health = health,
                            needs = needs,
                            skills = skills
                        });
                    }
                    else
                    {
                        pawnCandidates.Add(new
                        {
                            id = p.thingIDNumber,
                            name = pawnName,
                            kind = kindDefName,
                            race = raceDefName,
                            faction = factionName,
                            x = p.Position.x,
                            z = p.Position.z,
                            downed = p.Downed,
                            drafted = p.Drafted,
                            prisoner = p.IsPrisonerOfColony,
                            mental_state = mentalState
                        });
                    }
                }

                // The count cap (limit) is applied first, the byte budget on top of it: whole records only,
                // never a half pawn, and the counters say exactly what was dropped.
                var pawnSlice = ToolPayloadBudget.SelectPrefix(
                    pawnCandidates,
                    pawn => JsonConvert.SerializeObject(pawn),
                    MaxResponsePayloadChars,
                    EnvelopeReserveChars);
                var pawnsList = pawnSlice.Items;

                int total = compact.TotalCount;
                int count = pawnsList.Count;
                bool truncated = compact.Truncated || pawnSlice.Truncated;
                int pawnsReturned = pawnSlice.AcceptedCount;
                int pawnsTotal = compact.TotalCount;
                int dropped = pawnsTotal - pawnsReturned;

                var response = new Dictionary<string, object>
                {
                    ["kind"] = kind,
                    ["details"] = details,
                    ["count"] = count,
                    ["total"] = total,
                    ["truncated"] = truncated,
                    ["limit"] = limit,
                    ["pawns_returned"] = pawnsReturned,
                    ["pawns_total"] = pawnsTotal,
                    ["dropped"] = dropped
                };

                if (pawnSlice.Truncated)
                {
                    response["note"] = $"pawns truncated to fit {pawnSlice.EffectiveBudgetChars} chars";
                }

                response["pawns"] = pawnsList;

                return JsonConvert.SerializeObject(response);
            }).ConfigureAwait(false);
        }
    }
}
