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
    /// Compact colony overview for construction decisions: rooms, building materials,
    /// 8 compass environment sectors, active construction projects, and critical alerts.
    /// </summary>
    public class GetBaseOverviewTool : ITool
    {
        public const int MaxResponsePayloadChars = 5200;
        public const int EnvelopeReserveChars = 1400;
        public const int RoomsPayloadChars = 1700;
        public const int SectorsPayloadChars = 900;
        public const int ProjectsPayloadChars = 600;
        public const int AlertsPayloadChars = 600;
        public const int SectorSampleRadius = 48;
        public const int SectorSampleStep = 4;

        public string Name => "get_base_overview";

        public string Description => "Colony construction overview: rooms with attachable sides, materials, nearby wood/rock, 8 environment sectors, active projects, and critical alerts.";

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

                var center = ConstructionWorldHelper.ResolveColonyCenter(map);

                // 1. Rooms
                var uniqueRooms = ConstructionWorldHelper.CollectUniqueRooms(map)
                    .Where(r => !r.PsychologicallyOutdoors)
                    .OrderByDescending(r => r.CellCount)
                    .ThenBy(r => r.ID)
                    .ToList();

                var roomDtos = new List<BaseOverviewRoomDto>(uniqueRooms.Count);
                foreach (var r in uniqueRooms)
                {
                    var ext = r.ExtentsClose;
                    var furnitureCounts = new Dictionary<string, int>(StringComparer.Ordinal);
                    int beds = 0;

                    if (r.ContainedAndAdjacentThings != null)
                    {
                        foreach (var t in r.ContainedAndAdjacentThings)
                        {
                            if (!(t is Building b) || b.def == null) continue;
                            if (b.def.building != null && b.def.building.isWall) continue;
                            if (b.def.IsDoor) continue;
                            if (!r.ContainsCell(b.Position)) continue;

                            if (b is Building_Bed) beds++;
                            string defName = b.def.defName;
                            furnitureCounts.TryGetValue(defName, out int cur);
                            furnitureCounts[defName] = cur + 1;
                        }
                    }

                    roomDtos.Add(new BaseOverviewRoomDto
                    {
                        RoomId = r.ID,
                        Role = r.Role?.defName ?? "None",
                        CellCount = r.CellCount,
                        InnerSize = $"{ext.Width}x{ext.Height}",
                        Enclosed = !r.PsychologicallyOutdoors,
                        TemperatureC = Math.Round((double)r.Temperature, 1),
                        Beds = beds,
                        Furniture = furnitureCounts,
                        FreeAttachSides = ConstructionWorldHelper.FindFreeAttachSides(r, map)
                    });
                }

                var roomsSlice = BaseOverviewOps.SliceSection(roomDtos, RoomsPayloadChars);

                // 2. Building resources + nearby trees & rock chunks
                var tally = MaterialInventoryScanner.Collect(map);
                var materialStocks = new Dictionary<string, object>(StringComparer.Ordinal);

                void AddMaterial(string defName)
                {
                    int total = tally.GetAvailable(defName);
                    int inStorage = tally.GetInStorage(defName);
                    int onGround = tally.GetOnGround(defName);
                    if (total > 0 || defName == "WoodLog" || defName == "Steel")
                    {
                        materialStocks[defName] = new
                        {
                            total = total,
                            in_storage = inStorage,
                            on_ground = onGround
                        };
                    }
                }

                AddMaterial("WoodLog");
                AddMaterial("Steel");
                foreach (var kv in tally.Available.OrderBy(k => k.Key, StringComparer.Ordinal))
                {
                    if (kv.Key != null && kv.Key.StartsWith("Blocks", StringComparison.Ordinal))
                    {
                        AddMaterial(kv.Key);
                    }
                }

                int nearbyTrees = 0;
                int nearbyChunks = 0;
                int nearbyRadius = 35;
                int minRx = Math.Max(0, center.x - nearbyRadius);
                int maxRx = Math.Min(map.Size.x - 1, center.x + nearbyRadius);
                int minRz = Math.Max(0, center.z - nearbyRadius);
                int maxRz = Math.Min(map.Size.z - 1, center.z + nearbyRadius);

                for (int x = minRx; x <= maxRx; x += 2)
                {
                    for (int z = minRz; z <= maxRz; z += 2)
                    {
                        var c = new IntVec3(x, 0, z);
                        var plant = c.GetPlant(map);
                        if (plant?.def?.plant != null && plant.def.plant.IsTree && !plant.def.plant.isStump)
                        {
                            nearbyTrees += 4; // extrapolate 2x2 sample cell
                        }
                        var things = c.GetThingList(map);
                        if (things != null)
                        {
                            for (int i = 0; i < things.Count; i++)
                            {
                                var t = things[i];
                                if (t?.def?.defName != null && t.def.defName.StartsWith("Chunk", StringComparison.Ordinal))
                                {
                                    nearbyChunks += 4;
                                }
                            }
                        }
                    }
                }

                // 3. 8 Environment sectors around base (bounded sample grid)
                var sectorMap = new Dictionary<string, BaseOverviewSectorDto>(StringComparer.Ordinal);
                foreach (string dir in BaseOverviewOps.SectorOrder)
                {
                    sectorMap[dir] = new BaseOverviewSectorDto { Dir = dir };
                }

                int sx0 = Math.Max(0, center.x - SectorSampleRadius);
                int sx1 = Math.Min(map.Size.x - 1, center.x + SectorSampleRadius);
                int sz0 = Math.Max(0, center.z - SectorSampleRadius);
                int sz1 = Math.Min(map.Size.z - 1, center.z + SectorSampleRadius);

                for (int x = sx0; x <= sx1; x += SectorSampleStep)
                {
                    for (int z = sz0; z <= sz1; z += SectorSampleStep)
                    {
                        int dx = x - center.x;
                        int dz = z - center.z;
                        if (Math.Abs(dx) < 8 && Math.Abs(dz) < 8) continue;

                        string dir = BaseOverviewOps.ClassifyCompassSector(dx, dz);
                        var sec = sectorMap[dir];
                        var cell = new IntVec3(x, 0, z);
                        if (cell.Fogged(map)) continue;

                        var kind = SiteTerrainSampler.ClassifyTerrainKind(map, cell);
                        if (kind == SiteCellKind.Rock) sec.Mountains++;
                        else if (kind == SiteCellKind.Water) sec.Water++;
                        else
                        {
                            float fert = cell.GetFertility(map);
                            if (fert >= 1.35f) sec.FertileSoil++;
                        }

                        var edifice = cell.GetEdifice(map);
                        if (edifice != null && edifice.Faction != Faction.OfPlayer &&
                            edifice.def?.building != null && edifice.def.building.isWall)
                        {
                            sec.Ruins++;
                        }
                    }
                }

                var geysers = map.listerThings?.ThingsOfDef(ThingDefOf.SteamGeyser);
                if (geysers != null)
                {
                    foreach (var g in geysers)
                    {
                        if (g == null || !g.Spawned) continue;
                        string dir = BaseOverviewOps.ClassifyCompassSector(g.Position.x - center.x, g.Position.z - center.z);
                        sectorMap[dir].Geysers++;
                    }
                }

                var sectorList = BaseOverviewOps.SectorOrder.Select(d => sectorMap[d]).ToList();
                var sectorsSlice = BaseOverviewOps.SliceSection(sectorList, SectorsPayloadChars);

                // 4. Active construction projects
                var comp = ConstructionProjectsComponent.GetInstance();
                int currentTile = (int)map.Tile;
                var activeProjects = (comp?.projects ?? new List<ConstructionProject>())
                    .Where(p => p != null && p.MapTile == currentTile &&
                                p.Stage != ConstructionStage.Built && p.Stage != ConstructionStage.Verified)
                    .Select(p => new
                    {
                        project_id = p.Id,
                        stage = p.Stage.ToString(),
                        rect = p.Rect != null ? new { x1 = p.Rect.MinX, z1 = p.Rect.MinZ, x2 = p.Rect.MaxX, z2 = p.Rect.MaxZ } : null,
                        cells_planned = p.Cells?.Count ?? 0
                    })
                    .ToList();

                var projectsSlice = BaseOverviewOps.SliceSection(activeProjects, ProjectsPayloadChars);

                // 5. Critical alerts (beds, roof, power, game alerts)
                var criticalAlerts = new List<string>();
                int colonistCount = map.mapPawns?.FreeColonistsCount ?? 0;
                int bedCount = 0;
                int unroofedBeds = 0;
                if (map.listerBuildings?.allBuildingsColonist != null)
                {
                    foreach (var b in map.listerBuildings.allBuildingsColonist)
                    {
                        if (b is Building_Bed)
                        {
                            bedCount++;
                            if (map.roofGrid.RoofAt(b.Position) == null || (b.GetRoom()?.PsychologicallyOutdoors ?? true))
                            {
                                unroofedBeds++;
                            }
                        }
                    }
                }
                if (bedCount < colonistCount)
                {
                    criticalAlerts.Add($"insufficient_beds: {bedCount}/{colonistCount} colonists");
                }
                if (unroofedBeds > 0)
                {
                    criticalAlerts.Add($"unroofed_or_outdoor_beds: {unroofedBeds}");
                }

                if (map.powerNetManager?.AllNetsListForReading != null)
                {
                    foreach (var net in map.powerNetManager.AllNetsListForReading)
                    {
                        if (net == null) continue;
                        if (net.CurrentEnergyGainRate() < 0f && net.CurrentStoredEnergy() <= 0.1f)
                        {
                            criticalAlerts.Add("power_grid_deficit_empty_batteries");
                            break;
                        }
                    }
                }

                var alertsSlice = BaseOverviewOps.SliceSection(criticalAlerts, AlertsPayloadChars);

                return JsonConvert.SerializeObject(new
                {
                    colony_center = new { x = center.x, z = center.z },
                    map_size = new { x = map.Size.x, z = map.Size.z },
                    rooms = roomsSlice.Items,
                    rooms_returned = roomsSlice.AcceptedCount,
                    rooms_total = roomsSlice.TotalCount,
                    rooms_dropped = roomsSlice.Dropped,
                    resources = new
                    {
                        materials = materialStocks,
                        nearby_trees_est = nearbyTrees,
                        nearby_rock_chunks_est = nearbyChunks
                    },
                    environment_sectors = sectorsSlice.Items,
                    active_projects = projectsSlice.Items,
                    active_projects_total = projectsSlice.TotalCount,
                    active_projects_dropped = projectsSlice.Dropped,
                    critical_alerts = alertsSlice.Items,
                    critical_alerts_total = alertsSlice.TotalCount
                });
            }).ConfigureAwait(false);
        }
    }
}
