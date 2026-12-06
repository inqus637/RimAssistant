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
using Verse.AI;

namespace RimAssistant.Tools
{
    /// <summary>
    /// Colony-wide building and room audit returning only real objective issues:
    /// unroofed/outdoor beds or worktables, stove+butcher in same room, reversed/trapped coolers,
    /// unpowered buildings (with root cause), blocked interaction cells, and unreachable stockpiles.
    /// </summary>
    public class AuditColonyBuildingsTool : ITool
    {
        public const int MaxResponsePayloadChars = 5200;
        public const int IssuesPayloadChars = 4000;

        public string Name => "audit_colony_buildings";

        public string Description => "Audits all colony buildings and stockpiles for objective problems: outdoor beds/worktables, stove+butcher co-location, cooler orientation/exhaust, power issues, and blocked access.";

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

                var colonists = map.mapPawns?.FreeColonists?.Where(p => p != null && p.Spawned && !p.Dead && !p.Downed).ToList()
                                ?? new List<Pawn>();

                bool ReachableByColonist(IntVec3 target)
                {
                    if (!target.InBounds(map)) return false;
                    if (colonists.Count == 0) return true;
                    for (int i = 0; i < colonists.Count; i++)
                    {
                        if (colonists[i].CanReach(target, PathEndMode.Touch, Danger.Some))
                        {
                            return true;
                        }
                    }
                    return false;
                }

                var snapshots = new List<AuditedBuildingSnapshot>();
                if (map.listerBuildings?.allBuildingsColonist != null)
                {
                    foreach (var b in map.listerBuildings.allBuildingsColonist)
                    {
                        if (b == null || !b.Spawned || b.def == null) continue;

                        bool isBed = b is Building_Bed;
                        bool isWorkTable = b is Building_WorkTable;
                        bool isCooler = b is Building_Cooler;
                        bool isStove = b.def.defName == "FueledStove" || b.def.defName == "ElectricStove";
                        bool isButcher = b.def.defName == "TableButcher";

                        var powerComp = b.TryGetComp<CompPowerTrader>();
                        bool requiresPower = powerComp != null && powerComp.Props != null && powerComp.Props.PowerConsumption > 0f;
                        bool hasPowerNet = powerComp?.PowerNet != null;
                        bool switchIsOn = FlickUtility.WantsToBeOn(b);
                        bool gridDeficit = hasPowerNet && !powerComp.PowerOn && switchIsOn && !b.IsBrokenDown();

                        bool hasInter = b.def.hasInteractionCell;
                        bool interWalkable = true;
                        bool interReachable = true;
                        if (hasInter)
                        {
                            var ic = b.InteractionCell;
                            interWalkable = ic.InBounds(map) && ic.Standable(map) && !ic.Impassable(map);
                            interReachable = interWalkable && ReachableByColonist(ic);
                        }

                        var room = b.GetRoom();
                        bool coldInRoom = false;
                        bool hotTrapped = false;
                        if (isCooler)
                        {
                            var coldCell = b.Position + IntVec3.South.RotatedBy(b.Rotation);
                            var hotCell = b.Position + IntVec3.North.RotatedBy(b.Rotation);
                            var coldRoom = coldCell.InBounds(map) ? coldCell.GetRoom(map) : null;
                            var hotRoom = hotCell.InBounds(map) ? hotCell.GetRoom(map) : null;

                            coldInRoom = coldRoom != null && !coldRoom.PsychologicallyOutdoors;
                            hotTrapped = hotCell.InBounds(map) && map.roofGrid.RoofAt(hotCell) != null &&
                                         hotRoom != null && !hotRoom.PsychologicallyOutdoors;
                        }

                        bool hasRoof = true;
                        if (isBed || isWorkTable)
                        {
                            hasRoof = true;
                            foreach (var cell in b.OccupiedRect())
                            {
                                if (map.roofGrid.RoofAt(cell) == null)
                                {
                                    hasRoof = false;
                                    break;
                                }
                            }
                        }

                        snapshots.Add(new AuditedBuildingSnapshot
                        {
                            DefName = b.def.defName,
                            X = b.Position.x,
                            Z = b.Position.z,
                            RoomId = room?.ID,
                            IsBed = isBed,
                            IsWorkTable = isWorkTable,
                            IsStove = isStove,
                            IsButcherTable = isButcher,
                            IsCooler = isCooler,
                            Outdoors = room?.PsychologicallyOutdoors ?? true,
                            HasRoof = hasRoof,
                            CoolerColdSideInClosedRoom = coldInRoom,
                            CoolerHotSideRoofedAndEnclosed = hotTrapped,
                            RequiresPower = requiresPower,
                            HasPowerNet = hasPowerNet,
                            SwitchIsOn = switchIsOn,
                            GridHasNetDeficitOrNoSource = gridDeficit,
                            HasInteractionCell = hasInter,
                            InteractionCellWalkable = interWalkable,
                            InteractionCellReachable = interReachable,
                            RoomTemperatureC = room?.Temperature
                        });
                    }
                }

                var stockpiles = new List<AuditedStockpileSnapshot>();
                if (map.zoneManager?.AllZones != null)
                {
                    foreach (var z in map.zoneManager.AllZones)
                    {
                        if (!(z is Zone_Stockpile sp) || sp.Cells == null || sp.Cells.Count == 0) continue;
                        var sampleCell = sp.Cells[0];
                        bool reachable = false;
                        int step = Math.Max(1, sp.Cells.Count / 4);
                        for (int i = 0; i < sp.Cells.Count; i += step)
                        {
                            if (ReachableByColonist(sp.Cells[i]))
                            {
                                reachable = true;
                                break;
                            }
                        }
                        stockpiles.Add(new AuditedStockpileSnapshot
                        {
                            ZoneId = sp.ID,
                            Label = sp.label,
                            X = sampleCell.x,
                            Z = sampleCell.z,
                            ReachableFromColonists = reachable
                        });
                    }
                }

                var allIssues = ColonyBuildingAuditOps.Evaluate(snapshots, stockpiles)
                    .OrderBy(i => i.Severity == "critical" ? 0 : 1)
                    .ThenBy(i => i.Category, StringComparer.Ordinal)
                    .ToList();

                var slice = ToolPayloadBudget.SelectPrefix(
                    allIssues,
                    item => JsonConvert.SerializeObject(item),
                    IssuesPayloadChars);

                return JsonConvert.SerializeObject(new
                {
                    ok = allIssues.Count == 0,
                    issues_total = slice.TotalCount,
                    issues_returned = slice.AcceptedCount,
                    issues_dropped = slice.Dropped,
                    issues = slice.Items
                });
            }).ConfigureAwait(false);
        }
    }
}
