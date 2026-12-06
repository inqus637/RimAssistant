using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RimAssistant.Construction;
using RimAssistant.Core;
using RimWorld;
using Verse;

namespace RimAssistant.Tools
{
    /// <summary>
    /// Searches nearby open ground and attachable room sides for suitable build sites,
    /// caching ranked candidates under short site_id tokens in PerWorldState-backed BuildSiteCache.
    /// </summary>
    public class FindBuildLocationTool : ITool
    {
        public const int MaxRectCells = ConstructionWorldHelper.MaxRectCells;
        public const int MaxSampledCells = ConstructionWorldHelper.MaxSampledCells;
        public const int MaxCandidatesEvaluated = 120;
        public const int MaxReturnedCandidates = 4;

        private static readonly string[] PurposeChoices = { "room", "freezer", "outdoor_power", "storage" };

        public string Name => "find_build_location";

        public string Description => "Finds top 3-4 buildable site candidates (open ground or attached to a room) and caches them under short site_id tokens.";

        public object ParametersSchema => new
        {
            type = "object",
            properties = new
            {
                purpose = new
                {
                    type = "string",
                    description = "Site purpose: room, freezer, outdoor_power, or storage",
                    @enum = new[] { "room", "freezer", "outdoor_power", "storage" }
                },
                width = new
                {
                    type = "integer",
                    description = "Outer width in cells (3..40)"
                },
                height = new
                {
                    type = "integer",
                    description = "Outer height in cells (3..40)"
                },
                near_room_id = new
                {
                    type = "integer",
                    description = "Optional room_id to search near or attach to"
                }
            },
            required = new[] { "purpose", "width", "height" }
        };

        private sealed class EvaluatedCandidate
        {
            public CachedBuildSite CacheEntry;
            public double Score;
            public int DistToAnchor;
            public int EdgeMargin;
            public List<string> Pros = new List<string>();
            public List<string> Cons = new List<string>();
        }

        public async Task<string> Execute(JObject args)
        {
            string extraErr = ToolArgs.RejectExtra(args, "purpose", "width", "height", "near_room_id");
            if (extraErr != null)
            {
                return JsonConvert.SerializeObject(new { error = extraErr });
            }

            if (!ToolArgs.TryGetChoice(args?["purpose"], "purpose", PurposeChoices, required: true, out string purpose, out string purposeErr))
            {
                return JsonConvert.SerializeObject(new { error = purposeErr });
            }

            if (!ToolArgs.TryGetInt(args, "width", out int width, out string wErr) || width < 3 || width > 40)
            {
                return JsonConvert.SerializeObject(new { error = wErr ?? "width must be an integer between 3 and 40" });
            }

            if (!ToolArgs.TryGetInt(args, "height", out int height, out string hErr) || height < 3 || height > 40)
            {
                return JsonConvert.SerializeObject(new { error = hErr ?? "height must be an integer between 3 and 40" });
            }

            int? nearRoomId = null;
            if (args?["near_room_id"] != null && args["near_room_id"].Type != JTokenType.Null)
            {
                if (!ToolArgs.TryGetInt(args, "near_room_id", out int rid, out string ridErr))
                {
                    return JsonConvert.SerializeObject(new { error = ridErr });
                }
                nearRoomId = rid;
            }

            await MainThreadDispatcher.EnsureGameLoadedAsync().ConfigureAwait(false);
            return await MainThreadDispatcher.EnqueueAsync(() =>
            {
                var map = Find.CurrentMap;
                if (map == null)
                {
                    return JsonConvert.SerializeObject(new { error = "no map" });
                }

                Room anchorRoom = null;
                if (nearRoomId.HasValue)
                {
                    anchorRoom = ConstructionWorldHelper.FindRoomById(map, nearRoomId.Value);
                    if (anchorRoom == null)
                    {
                        return JsonConvert.SerializeObject(new { error = $"near_room_id {nearRoomId.Value} not found" });
                    }
                }

                var anchor = anchorRoom != null
                    ? ConstructionWorldHelper.ResolveRoomCenter(anchorRoom, map)
                    : ConstructionWorldHelper.ResolveColonyCenter(map);

                var zoneSamples = ZoneSampleCollector.Collect(map);
                var rawCandidates = new List<(int minX, int minZ, int maxX, int maxZ, string desc, int? attachRoomId, string attachSide, int sharedWalls)>();
                var seenRects = new HashSet<(int, int, int, int)>();

                // 1. Room attachment candidates (for enclosed purposes)
                if (purpose != "outdoor_power")
                {
                    var roomsToAttach = new List<Room>();
                    if (anchorRoom != null && !anchorRoom.PsychologicallyOutdoors)
                    {
                        roomsToAttach.Add(anchorRoom);
                    }
                    else
                    {
                        roomsToAttach.AddRange(ConstructionWorldHelper.CollectUniqueRooms(map)
                            .Where(r => !r.PsychologicallyOutdoors)
                            .OrderByDescending(r => r.CellCount)
                            .Take(4));
                    }

                    foreach (var room in roomsToAttach)
                    {
                        var rCells = room.Cells.Select(c => (c.x, c.z)).ToList();
                        var ext = room.ExtentsClose;
                        var wallSet = ConstructionWorldHelper.CollectPlayerWallCellsInRect(
                            map, ext.minX - 2, ext.minZ - 2, ext.maxX + 2, ext.maxZ + 2);

                        foreach (string side in new[] { "north", "east", "south", "west" })
                        {
                            var attachCands = RoomAttachmentOps.BuildAttachCandidates(
                                rCells, wallSet, side, width, height, map.Size.x, map.Size.z);
                            foreach (var ac in attachCands.Take(2))
                            {
                                var key = (ac.MinX, ac.MinZ, ac.MaxX, ac.MaxZ);
                                if (seenRects.Add(key))
                                {
                                    rawCandidates.Add((ac.MinX, ac.MinZ, ac.MaxX, ac.MaxZ,
                                        $"attached_{side}_of: room_{room.ID}", room.ID, side, ac.SharedWallTiles));
                                }
                            }
                        }
                    }
                }

                // 2. Open-ground candidates around anchor, ordered closest-first so central meadow spots are evaluated before map edges
                var nearSpots = PlanSiteOps.GenerateRectCandidates(anchor.x, anchor.z, width, height, radius: 16, step: 2);
                var outerSpots = PlanSiteOps.GenerateRectCandidates(anchor.x, anchor.z, width, height, radius: 28, step: 4);
                var openSpots = nearSpots
                    .Concat(outerSpots)
                    .Distinct()
                    .OrderBy(s =>
                    {
                        int scx = s.minX + s.w / 2;
                        int scz = s.minZ + s.h / 2;
                        return (scx - anchor.x) * (scx - anchor.x) + (scz - anchor.z) * (scz - anchor.z);
                    })
                    .ToList();

                foreach (var spot in openSpots)
                {
                    int maxX = spot.minX + spot.w - 1;
                    int maxZ = spot.minZ + spot.h - 1;
                    var key = (spot.minX, spot.minZ, maxX, maxZ);
                    if (seenRects.Add(key))
                    {
                        rawCandidates.Add((spot.minX, spot.minZ, maxX, maxZ, "open_ground", null, null, 0));
                    }
                }

                var wallDef = DefDatabase<ThingDef>.GetNamedSilentFail("Wall");
                var evaluated = new List<EvaluatedCandidate>();
                int sampledCellsBudget = 0;

                foreach (var cand in rawCandidates.Take(MaxCandidatesEvaluated))
                {
                    if (!ToolArgs.TryGetValidatedRect(
                            cand.minX, cand.minZ, cand.maxX, cand.maxZ,
                            map.Size.x, map.Size.z, MaxRectCells, RectOverLimitMode.Reject,
                            out var rect, out _))
                    {
                        continue;
                    }

                    int area = (rect.MaxX - rect.MinX + 1) * (rect.MaxZ - rect.MinZ + 1);
                    if (sampledCellsBudget + area > MaxSampledCells)
                    {
                        break;
                    }
                    sampledCellsBudget += area;

                    var zoneConflicts = ZoneConflictOps.CollectZoneConflicts(rect.MinX, rect.MinZ, rect.MaxX, rect.MaxZ, zoneSamples);
                    if (zoneConflicts.Any(zc => zc.ZoneType == "Zone_Growing" || zc.ZoneType == "Zone_Stockpile"))
                    {
                        continue;
                    }

                    if (ConstructionWorldHelper.IsInsideWindTurbineExclusionZone(map, rect.MinX, rect.MinZ, rect.MaxX, rect.MaxZ))
                    {
                        continue;
                    }

                    int unbuildable = 0;
                    int richSoil = 0;
                    int trees = 0;
                    int rocks = 0;
                    int chunksOrRubble = 0;
                    int existingEdifices = 0;
                    int fogged = 0;

                    for (int x = rect.MinX; x <= rect.MaxX; x++)
                    {
                        for (int z = rect.MinZ; z <= rect.MaxZ; z++)
                        {
                            var c = new IntVec3(x, 0, z);
                            if (c.Fogged(map)) { fogged++; continue; }

                            bool onBorder = x == rect.MinX || x == rect.MaxX || z == rect.MinZ || z == rect.MaxZ;
                            var terrain = c.GetTerrain(map);
                            var edifice = c.GetEdifice(map);

                            if (terrain == null || terrain.passability == Traversability.Impassable)
                            {
                                unbuildable++;
                                continue;
                            }

                            if (purpose != "storage" && wallDef != null &&
                                !GenConstruct.CanBuildOnTerrain(wallDef, c, map, Rot4.North))
                            {
                                unbuildable++;
                                continue;
                            }

                            if (c.GetFertility(map) >= 1.35f) richSoil++;

                            var plant = c.GetPlant(map);
                            if (plant?.def?.plant != null && plant.def.plant.IsTree && !plant.def.plant.isStump)
                            {
                                trees++;
                            }

                            if (edifice != null && edifice.def != null)
                            {
                                bool isSharedPlayerWallOrDoor = cand.attachRoomId.HasValue && onBorder &&
                                    edifice.Faction == Faction.OfPlayer &&
                                    ((edifice.def.building != null && edifice.def.building.isWall) || edifice.def.IsDoor);
                                if (!isSharedPlayerWallOrDoor)
                                {
                                    if ((edifice.def.building != null && edifice.def.building.isNaturalRock) || edifice.def.mineable)
                                    {
                                        rocks++;
                                    }
                                    else
                                    {
                                        existingEdifices++;
                                    }
                                }
                            }

                            var things = c.GetThingList(map);
                            if (things != null)
                            {
                                for (int i = 0; i < things.Count; i++)
                                {
                                    var t = things[i];
                                    if (t?.def == null) continue;
                                    if (t is Blueprint || t is Frame)
                                    {
                                        existingEdifices++;
                                    }
                                    else if (t is Building bThing && bThing != edifice)
                                    {
                                        bool isSharedWall = cand.attachRoomId.HasValue && onBorder &&
                                            bThing.Faction == Faction.OfPlayer &&
                                            ((bThing.def.building != null && bThing.def.building.isWall) || bThing.def.IsDoor);
                                        if (!isSharedWall)
                                        {
                                            existingEdifices++;
                                        }
                                    }
                                    else if ((t.def.defName != null && t.def.defName.StartsWith("Chunk", StringComparison.Ordinal)) ||
                                             t.def == ThingDefOf.Filth_RubbleBuilding || t.def == ThingDefOf.Filth_RubbleRock)
                                    {
                                        chunksOrRubble++;
                                    }
                                }
                            }
                        }
                    }

                    if (fogged > 0 || unbuildable > 0 || existingEdifices > 0 || rocks > 2)
                    {
                        continue;
                    }

                    int edgeMargin = Math.Min(
                        Math.Min(rect.MinX, map.Size.x - 1 - rect.MaxX),
                        Math.Min(rect.MinZ, map.Size.z - 1 - rect.MaxZ));

                    if (edgeMargin < 5)
                    {
                        continue;
                    }

                    int cx = (rect.MinX + rect.MaxX) / 2;
                    int cz = (rect.MinZ + rect.MaxZ) / 2;
                    int dist = Math.Abs(cx - anchor.x) + Math.Abs(cz - anchor.z);
                    int prepWork = trees + rocks + chunksOrRubble;

                    double score = 100.0;
                    score += cand.sharedWalls * 2.5;
                    score -= dist * 0.6;
                    score -= trees * 4.0;
                    score -= chunksOrRubble * 2.5;
                    score -= rocks * 15.0;
                    score -= richSoil * 0.4;

                    var pros = new List<string>();
                    var cons = new List<string>();

                    if (cand.sharedWalls > 0) pros.Add($"reuses {cand.sharedWalls} shared wall tiles");
                    if (prepWork == 0) pros.Add("clear flat ground");
                    else pros.Add($"low prep work ({prepWork} items)");
                    if (dist <= 16) pros.Add($"close to anchor ({dist} cells)");

                    if (trees > 0) cons.Add($"{trees} trees to cut");
                    if (rocks > 0) cons.Add($"{rocks} rock tiles to mine");
                    if (chunksOrRubble > 0) cons.Add($"{chunksOrRubble} chunks/rubble to clear");
                    if (richSoil > 0) cons.Add($"covers {richSoil} fertile soil cells");
                    if (edgeMargin < 12) cons.Add($"near map edge ({edgeMargin} cells)");

                    evaluated.Add(new EvaluatedCandidate
                    {
                        CacheEntry = new CachedBuildSite
                        {
                            MinX = rect.MinX,
                            MinZ = rect.MinZ,
                            MaxX = rect.MaxX,
                            MaxZ = rect.MaxZ,
                            Purpose = purpose,
                            LocationDesc = cand.desc,
                            AttachRoomId = cand.attachRoomId,
                            AttachSide = cand.attachSide,
                            SharedWallTiles = cand.sharedWalls,
                            PrepWorkCount = prepWork
                        },
                        Score = Math.Round(score, 1),
                        DistToAnchor = dist,
                        EdgeMargin = edgeMargin,
                        Pros = pros,
                        Cons = cons
                    });
                }

                var top = evaluated
                    .OrderByDescending(e => e.Score)
                    .ThenBy(e => e.DistToAnchor)
                    .Take(MaxReturnedCandidates)
                    .ToList();

                var cachedList = BuildSiteCache.StoreBatch((int)map.Tile, top.Select(t => t.CacheEntry));

                var formatted = top.Select((e, idx) => new
                {
                    site_id = cachedList[idx].SiteId,
                    location_desc = cachedList[idx].LocationDesc,
                    rect = new
                    {
                        x1 = cachedList[idx].MinX,
                        z1 = cachedList[idx].MinZ,
                        x2 = cachedList[idx].MaxX,
                        z2 = cachedList[idx].MaxZ
                    },
                    shared_wall_tiles = cachedList[idx].SharedWallTiles,
                    prep_work = cachedList[idx].PrepWorkCount,
                    distances = new
                    {
                        to_anchor = e.DistToAnchor,
                        to_map_edge = e.EdgeMargin
                    },
                    score = e.Score,
                    pros = e.Pros,
                    cons = e.Cons
                }).ToList();

                return JsonConvert.SerializeObject(new
                {
                    purpose = purpose,
                    size = new { width, height },
                    candidates = formatted,
                    count = formatted.Count
                });
            }).ConfigureAwait(false);
        }
    }
}
