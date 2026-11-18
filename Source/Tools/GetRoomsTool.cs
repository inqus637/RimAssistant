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
    /// Queries map rooms with cell count, role, temperature, beds, storage, prison status, and bounds.
    /// Provides point and rect selectors (up to 4096 cells = 64x64, preventing main-thread stalls)
    /// alongside role and min_beds filters. Responses are self-budgeted (MaxResponsePayloadChars = 5200)
    /// with limit capped between default 40 and max 200, returning honest truncation counters.
    /// </summary>
    public class GetRoomsTool : ITool
    {
        private const int MaxResponsePayloadChars = 5200;
        private const int EnvelopeReserveChars = 400;
        private const int RoomsPayloadChars = MaxResponsePayloadChars - EnvelopeReserveChars;
        public const int MaxRectCells = 4096;

        public string Name => "get_rooms";

        public string Description => "Lists map rooms with size, role, temperature, beds and bounds. Selectors: point, rect up to 4096 cells, role, min_beds.";

        public object ParametersSchema => new
        {
            type = "object",
            properties = new
            {
                point = new
                {
                    type = "object",
                    description = "Single room at a cell.",
                    properties = new
                    {
                        x = new { type = "integer" },
                        z = new { type = "integer" }
                    }
                },
                rect = new
                {
                    type = "object",
                    description = "Rooms intersecting this area; capped at 4096 cells, larger is truncated.",
                    properties = new
                    {
                        x1 = new { type = "integer" },
                        z1 = new { type = "integer" },
                        x2 = new { type = "integer" },
                        z2 = new { type = "integer" }
                    }
                },
                role = new
                {
                    type = "string",
                    description = "RoomRoleDef defName filter, case-sensitive; an unknown role returns the available roles."
                },
                min_beds = new
                {
                    type = "integer",
                    description = "Only rooms with at least this many beds."
                },
                limit = new
                {
                    type = "integer",
                    description = "Max rooms to return; default 40, capped at 200."
                }
            }
        };

        public async Task<string> Execute(JObject args)
        {
            string extraErr = ToolArgs.RejectExtra(args, "point", "rect", "role", "min_beds", "limit");
            if (extraErr != null)
            {
                return JsonConvert.SerializeObject(new { error = extraErr });
            }

            bool hasPoint = false;
            int pointX = 0;
            int pointZ = 0;

            JToken pointToken = args?["point"];
            if (pointToken != null && pointToken.Type != JTokenType.Null && pointToken.Type != JTokenType.Undefined)
            {
                if (!(pointToken is JObject pointObj))
                {
                    return JsonConvert.SerializeObject(new { error = RoomQueryOps.PointMustBeObjectError });
                }

                if (!ToolArgs.TryGetInt(pointObj, "x", out pointX, out string xErr))
                {
                    return JsonConvert.SerializeObject(new { error = xErr });
                }

                if (!ToolArgs.TryGetInt(pointObj, "z", out pointZ, out string zErr))
                {
                    return JsonConvert.SerializeObject(new { error = zErr });
                }

                hasPoint = true;
            }

            bool hasRect = ToolArgs.HasRectKeys(args);
            if (hasPoint && hasRect)
            {
                return JsonConvert.SerializeObject(new { error = RoomQueryOps.SelectorsExclusiveError });
            }

            int minBeds = ToolArgs.IntOr(args?["min_beds"], 0);
            if (minBeds < 0)
            {
                return JsonConvert.SerializeObject(new { error = RoomQueryOps.MinBedsMustNotBeNegativeError });
            }

            int limit = RoomQueryOps.ResolveLimit(ToolArgs.IntOr(args?["limit"], 0));
            string role = args?["role"]?.Value<string>();

            await MainThreadDispatcher.EnsureGameLoadedAsync().ConfigureAwait(false);
            return await MainThreadDispatcher.EnqueueAsync(() =>
            {
                if (!string.IsNullOrEmpty(role))
                {
                    var allDefs = DefDatabase<RoomRoleDef>.AllDefsListForReading;
                    bool found = false;
                    if (allDefs != null)
                    {
                        for (int i = 0; i < allDefs.Count; i++)
                        {
                            if (string.Equals(allDefs[i].defName, role, StringComparison.Ordinal))
                            {
                                found = true;
                                break;
                            }
                        }
                    }

                    if (!found)
                    {
                        var defNames = allDefs != null
                            ? allDefs.Select(d => d.defName)
                            : Enumerable.Empty<string>();
                        return JsonConvert.SerializeObject(new { error = RoomQueryOps.UnknownRoleError(role, defNames) });
                    }
                }

                var map = Find.CurrentMap;
                if (map == null)
                {
                    return JsonConvert.SerializeObject(new { error = "no map" });
                }

                RectRead validatedRect = default;
                if (hasRect)
                {
                    if (!ToolArgs.TryGetValidatedRect(args, map.Size.x, map.Size.z, MaxRectCells, RectOverLimitMode.Truncate, out validatedRect, out string rectErr))
                    {
                        return JsonConvert.SerializeObject(new { error = rectErr });
                    }
                }

                var roomLookup = map.regionAndRoomUpdater?.roomLookup;
                if (roomLookup == null || roomLookup.Count == 0)
                {
                    var emptyResp = new Dictionary<string, object>
                    {
                        ["total_rooms"] = 0,
                        ["total_cells"] = 0,
                        ["count"] = 0,
                        ["rooms"] = new List<object>(),
                        ["rooms_total"] = 0,
                        ["rooms_returned"] = 0,
                        ["rooms_dropped"] = 0,
                        ["rooms_truncated"] = false,
                        ["reason"] = RoomQueryOps.NoRoomsReason()
                    };
                    if (hasPoint)
                    {
                        emptyResp["point"] = new { x = pointX, z = pointZ };
                    }
                    else if (hasRect)
                    {
                        emptyResp["rect"] = new
                        {
                            min_x = validatedRect.MinX,
                            min_z = validatedRect.MinZ,
                            max_x = validatedRect.MaxX,
                            max_z = validatedRect.MaxZ
                        };
                        emptyResp["rect_clamped"] = validatedRect.ClampedToMap || validatedRect.ClampedByCellLimit;
                        emptyResp["cells_total"] = validatedRect.CellsTotal;
                    }
                    return JsonConvert.SerializeObject(emptyResp);
                }

                var uniqueRooms = roomLookup.Values
                    .Where(r => r != null && !r.Dereferenced)
                    .GroupBy(r => r.ID)
                    .Select(g => g.First())
                    .ToList();

                int totalRooms = uniqueRooms.Count;
                int totalCells = uniqueRooms.Sum(r => r.CellCount);

                if (hasPoint)
                {
                    if (!RoomQueryOps.TryPointInBounds(pointX, pointZ, map.Size.x, map.Size.z, out string boundsErr))
                    {
                        return JsonConvert.SerializeObject(new { error = boundsErr });
                    }

                    var r = Verse.RegionAndRoomQuery.RoomAt(new IntVec3(pointX, 0, pointZ), map, RegionType.Set_All);
                    if (r == null || r.Dereferenced)
                    {
                        return JsonConvert.SerializeObject(new Dictionary<string, object>
                        {
                            ["total_rooms"] = totalRooms,
                            ["total_cells"] = totalCells,
                            ["count"] = 0,
                            ["rooms"] = new List<object>(),
                            ["rooms_total"] = 0,
                            ["rooms_returned"] = 0,
                            ["rooms_dropped"] = 0,
                            ["rooms_truncated"] = false,
                            ["point"] = new { x = pointX, z = pointZ },
                            ["reason"] = RoomQueryOps.NoRoomAtPointReason(pointX, pointZ)
                        });
                    }

                    var snapshot = BuildSnapshot(r);
                    var filtered = RoomQueryOps.Filter(new[] { snapshot }, role, minBeds);
                    if (filtered.Count == 0)
                    {
                        return JsonConvert.SerializeObject(new Dictionary<string, object>
                        {
                            ["total_rooms"] = totalRooms,
                            ["total_cells"] = totalCells,
                            ["count"] = 0,
                            ["rooms"] = new List<object>(),
                            ["rooms_total"] = 0,
                            ["rooms_returned"] = 0,
                            ["rooms_dropped"] = 0,
                            ["rooms_truncated"] = false,
                            ["point"] = new { x = pointX, z = pointZ },
                            ["reason"] = RoomQueryOps.PointFilterMismatchReason(snapshot)
                        });
                    }

                    var roomDto = ToDto(snapshot);
                    return JsonConvert.SerializeObject(new Dictionary<string, object>
                    {
                        ["total_rooms"] = totalRooms,
                        ["total_cells"] = totalCells,
                        ["count"] = 1,
                        ["rooms"] = new List<object> { roomDto },
                        ["rooms_total"] = 1,
                        ["rooms_returned"] = 1,
                        ["rooms_dropped"] = 0,
                        ["rooms_truncated"] = false,
                        ["point"] = new { x = pointX, z = pointZ }
                    });
                }

                List<RoomQueryOps.RoomSnapshot> candidateSnapshots;
                if (hasRect)
                {
                    var foundSnapshots = new List<RoomQueryOps.RoomSnapshot>();
                    var seenIds = new HashSet<int>();
                    for (int x = validatedRect.MinX; x <= validatedRect.MaxX; x++)
                    {
                        for (int z = validatedRect.MinZ; z <= validatedRect.MaxZ; z++)
                        {
                            var r = Verse.RegionAndRoomQuery.RoomAt(new IntVec3(x, 0, z), map, RegionType.Set_All);
                            if (r == null || r.Dereferenced)
                            {
                                continue;
                            }

                            if (seenIds.Add(r.ID))
                            {
                                foundSnapshots.Add(BuildSnapshot(r));
                            }
                        }
                    }

                    candidateSnapshots = foundSnapshots;
                }
                else
                {
                    var allSnapshots = new List<RoomQueryOps.RoomSnapshot>(uniqueRooms.Count);
                    for (int i = 0; i < uniqueRooms.Count; i++)
                    {
                        allSnapshots.Add(BuildSnapshot(uniqueRooms[i]));
                    }

                    candidateSnapshots = RoomQueryOps.DedupeById(allSnapshots);
                }

                var matchedSnapshots = RoomQueryOps.Filter(candidateSnapshots, role, minBeds);
                int roomsTotal = matchedSnapshots.Count;

                var orderedSnapshots = RoomQueryOps.OrderRooms(matchedSnapshots);
                // Historical compact cap was Take(40); now dynamic limit (default RoomQueryOps.DefaultRoomLimit = 40, max 200)
                var limitedSnapshots = orderedSnapshots.Take(limit).ToList();

                var dtos = limitedSnapshots.Select(ToDto).ToList();
                var slice = ToolPayloadBudget.SelectPrefix(
                    dtos,
                    item => JsonConvert.SerializeObject(item),
                    RoomsPayloadChars);

                var finalRooms = slice.Items;
                int roomsReturned = slice.AcceptedCount;
                int roomsDropped = roomsTotal - roomsReturned;
                bool roomsTruncated = roomsDropped > 0;

                var notes = new List<string>();
                if (roomsTruncated)
                {
                    notes.Add(RoomQueryOps.TruncationNote(roomsDropped, roomsTotal));
                }

                if (roomsTotal > 0 && roomsTotal < totalRooms)
                {
                    notes.Add(RoomQueryOps.FilterNote(roomsTotal, totalRooms));
                }

                int droppedByLimit = roomsTotal - limitedSnapshots.Count;
                int droppedByBudget = limitedSnapshots.Count - roomsReturned;
                if (droppedByLimit > 0 && droppedByLimit >= droppedByBudget)
                {
                    notes.Add($"room limit {limit} applied");
                }

                var response = new Dictionary<string, object>
                {
                    ["total_rooms"] = totalRooms,
                    ["total_cells"] = totalCells,
                    ["count"] = roomsReturned,
                    ["rooms"] = finalRooms,
                    ["rooms_total"] = roomsTotal,
                    ["rooms_returned"] = roomsReturned,
                    ["rooms_dropped"] = roomsDropped,
                    ["rooms_truncated"] = roomsTruncated
                };

                if (roomsTotal == 0)
                {
                    response["reason"] = RoomQueryOps.NoMatchReason();
                }

                if (hasRect)
                {
                    response["rect"] = new
                    {
                        min_x = validatedRect.MinX,
                        min_z = validatedRect.MinZ,
                        max_x = validatedRect.MaxX,
                        max_z = validatedRect.MaxZ
                    };
                    response["rect_clamped"] = validatedRect.ClampedToMap || validatedRect.ClampedByCellLimit;
                    response["cells_total"] = validatedRect.CellsTotal;
                }

                if (notes.Count > 0)
                {
                    response["notes"] = notes;
                }

                return JsonConvert.SerializeObject(response);
            }).ConfigureAwait(false);
        }

        private static RoomQueryOps.RoomSnapshot BuildSnapshot(Room r)
        {
            if (r == null)
            {
                return null;
            }

            int beds = 0;
            if (r.ContainedBeds != null)
            {
                beds = r.ContainedBeds.Count();
            }

            bool storage = false;
            if (r.ContainedAndAdjacentThings != null)
            {
                storage = r.ContainedAndAdjacentThings.Any(t => t is Building_Storage);
            }

            var ext = r.ExtentsClose;
            return new RoomQueryOps.RoomSnapshot
            {
                Id = r.ID,
                CellCount = r.CellCount,
                Temperature = (float)Math.Round((double)r.Temperature, 1),
                Role = r.Role?.defName,
                RoleLabel = r.Role == null ? null : r.Role.label,
                RegionId = r.FirstRegion == null ? -1 : r.FirstRegion.id,
                RegionCount = r.RegionCount,
                Beds = beds,
                Storage = storage,
                Prison = r.IsPrisonCell,
                Outdoors = r.PsychologicallyOutdoors,
                MinX = ext.minX,
                MinZ = ext.minZ,
                MaxX = ext.maxX,
                MaxZ = ext.maxZ
            };
        }

        private static object ToDto(RoomQueryOps.RoomSnapshot s)
        {
            return new
            {
                id = s.Id,
                cell_count = s.CellCount,
                temperature = s.Temperature,
                role = s.Role,
                role_label = s.RoleLabel,
                region_id = s.RegionId,
                region_count = s.RegionCount,
                beds = s.Beds,
                storage = s.Storage,
                prison = s.Prison,
                outdoors = s.Outdoors,
                extents = new
                {
                    min_x = s.MinX,
                    min_z = s.MinZ,
                    max_x = s.MaxX,
                    max_z = s.MaxZ
                }
            };
        }
    }
}
