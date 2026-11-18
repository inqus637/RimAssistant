using System;
using System.Collections.Generic;
using System.Linq;
using RimAssistant.Construction;
using RimWorld;
using Verse;

namespace RimAssistant.Tools
{
    /// <summary>
    /// Shared Verse/RimWorld helpers for construction, room inspection, obstacle designation,
    /// and blueprint placement across the refactored construction tools.
    /// Stateless (no mutable static fields).
    /// </summary>
    public static class ConstructionWorldHelper
    {
        public const int MaxRectCells = 1600;
        public const int MaxSampledCells = 12000;

        public static List<Room> CollectUniqueRooms(Map map)
        {
            var roomLookup = map?.regionAndRoomUpdater?.roomLookup;
            if (roomLookup == null || roomLookup.Count == 0)
            {
                return new List<Room>();
            }

            return roomLookup.Values
                .Where(r => r != null && !r.Dereferenced)
                .GroupBy(r => r.ID)
                .Select(g => g.First())
                .ToList();
        }

        public static Room FindRoomById(Map map, int roomId)
        {
            var roomLookup = map?.regionAndRoomUpdater?.roomLookup;
            if (roomLookup == null) return null;
            foreach (var r in roomLookup.Values)
            {
                if (r != null && !r.Dereferenced && r.ID == roomId)
                {
                    return r;
                }
            }
            return null;
        }

        public static (int x, int z) ResolveColonyCenter(Map map)
        {
            var colonists = map?.mapPawns?.FreeColonists;
            if (colonists != null && colonists.Count > 0)
            {
                int sumX = 0, sumZ = 0, count = 0;
                foreach (var p in colonists)
                {
                    if (p != null && p.Spawned)
                    {
                        sumX += p.Position.x;
                        sumZ += p.Position.z;
                        count++;
                    }
                }
                if (count > 0)
                {
                    return (sumX / count, sumZ / count);
                }
            }
            return (map.Center.x, map.Center.z);
        }

        public static (int x, int z) ResolveRoomCenter(Room room, Map map)
        {
            if (room != null)
            {
                var ext = room.ExtentsClose;
                return ((ext.minX + ext.maxX) / 2, (ext.minZ + ext.maxZ) / 2);
            }
            return ResolveColonyCenter(map);
        }

        public static List<string> FindFreeAttachSides(Room room, Map map)
        {
            var freeSides = new List<string>();
            if (room == null || map == null || room.PsychologicallyOutdoors)
            {
                return freeSides;
            }

            var ext = room.ExtentsClose;
            int minX = ext.minX - 1;
            int maxX = ext.maxX + 1;
            int minZ = ext.minZ - 1;
            int maxZ = ext.maxZ + 1;

            bool SideOpen(int sx, int sz, int ex, int ez)
            {
                int open = 0, checkedCells = 0;
                for (int x = sx; x <= ex; x++)
                {
                    for (int z = sz; z <= ez; z++)
                    {
                        var c = new IntVec3(x, 0, z);
                        if (!c.InBounds(map)) return false;
                        checkedCells++;
                        var terrain = c.GetTerrain(map);
                        var edifice = c.GetEdifice(map);
                        if (terrain != null && terrain.passability != Traversability.Impassable &&
                            (edifice == null || !(edifice.def?.building?.isNaturalRock == true || edifice.def?.mineable == true)))
                        {
                            open++;
                        }
                    }
                }
                return checkedCells > 0 && open >= Math.Max(3, checkedCells / 2);
            }

            if (SideOpen(minX, maxZ + 1, maxX, Math.Min(map.Size.z - 1, maxZ + 4))) freeSides.Add("north");
            if (SideOpen(maxX + 1, minZ, Math.Min(map.Size.x - 1, maxX + 4), maxZ)) freeSides.Add("east");
            if (SideOpen(minX, Math.Max(0, minZ - 4), maxX, minZ - 1)) freeSides.Add("south");
            if (SideOpen(Math.Max(0, minX - 4), minZ, minX - 1, maxZ)) freeSides.Add("west");
            return freeSides;
        }

        public static HashSet<long> CollectPlayerWallCellsInRect(Map map, int minX, int minZ, int maxX, int maxZ)
        {
            var set = new HashSet<long>();
            if (map == null) return set;

            int x0 = Math.Max(0, minX);
            int z0 = Math.Max(0, minZ);
            int x1 = Math.Min(map.Size.x - 1, maxX);
            int z1 = Math.Min(map.Size.z - 1, maxZ);

            for (int x = x0; x <= x1; x++)
            {
                for (int z = z0; z <= z1; z++)
                {
                    var edifice = new IntVec3(x, 0, z).GetEdifice(map);
                    if (edifice != null && edifice.Faction == Faction.OfPlayer &&
                        edifice.def?.building != null && edifice.def.building.isWall)
                    {
                        set.Add(ShellPlanValidator.Pack(x, z));
                    }
                }
            }
            return set;
        }

        public static DefCostSpec CreateCostSpec(BuildableDef bd)
        {
            if (bd == null) return null;
            return new DefCostSpec
            {
                DefName = bd.defName,
                Fixed = bd.costList?.Where(c => c?.thingDef != null)
                    .Select(c => new CostEntry { DefName = c.thingDef.defName, Count = c.count })
                    .ToList() ?? new List<CostEntry>(),
                StuffCount = bd.costStuffCount,
                StuffCategories = bd.stuffCategories?.Where(c => c != null)
                    .Select(c => c.defName)
                    .ToList() ?? new List<string>(),
                ResearchPrerequisites = bd.researchPrerequisites?.Where(r => r != null)
                    .Select(r => r.defName)
                    .ToList() ?? new List<string>(),
                ResearchReady = bd.IsResearchFinished
            };
        }

        public static bool HasSufficientFloorMaterials(TerrainDef td, int floorCells, Dictionary<string, int> available)
        {
            if (td == null || floorCells <= 0) return true;
            if (td.costList != null)
            {
                foreach (var c in td.costList)
                {
                    if (c?.thingDef == null) continue;
                    int need = c.count * floorCells;
                    available.TryGetValue(c.thingDef.defName, out int have);
                    if (have < need) return false;
                }
            }
            if (td.costStuffCount > 0 && td.stuffCategories != null && td.stuffCategories.Count > 0)
            {
                int need = td.costStuffCount * floorCells;
                int catAvail = 0;
                foreach (var sd in DefDatabase<ThingDef>.AllDefs)
                {
                    if (sd == null || !sd.IsStuff || sd.stuffProps?.categories == null) continue;
                    if (sd.stuffProps.categories.Any(cat => td.stuffCategories.Contains(cat)))
                    {
                        available.TryGetValue(sd.defName, out int h);
                        catAvail += h;
                    }
                }
                if (catAvail < need) return false;
            }
            return true;
        }

        public static bool IsInsideWindTurbineExclusionZone(Map map, int minX, int minZ, int maxX, int maxZ)
        {
            if (map?.listerBuildings?.allBuildingsColonist == null) return false;
            var candRect = new CellRect(minX, minZ, maxX - minX + 1, maxZ - minZ + 1);

            foreach (var b in map.listerBuildings.allBuildingsColonist)
            {
                if (b?.def == null || b.def.defName != "WindTurbine") continue;
                foreach (var exRect in WindTurbineUtility.CalculateWindCells(b.Position, b.Rotation, b.def.size))
                {
                    if (candRect.Contains(exRect))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        public static (int plants, int rock, int buildings, int hauled) DesignateObstaclesInCells(
            Map map,
            IEnumerable<(int x, int z)> cells,
            bool designateHaulForItems)
        {
            int plants = 0, rock = 0, buildings = 0, hauled = 0;
            if (map == null || cells == null) return (0, 0, 0, 0);

            foreach (var (x, z) in cells)
            {
                var pos = new IntVec3(x, 0, z);
                if (!pos.InBounds(map)) continue;

                var plant = pos.GetPlant(map);
                if (plant != null && plant.def != null && !plant.def.plant.isStump)
                {
                    bool isTree = plant.def.plant != null && plant.def.plant.IsTree;
                    var desDef = (isTree && plant.HarvestableNow)
                        ? DesignationDefOf.HarvestPlant
                        : DesignationDefOf.CutPlant;
                    if (map.designationManager.DesignationOn(plant, desDef) == null)
                    {
                        map.designationManager.AddDesignation(new Designation(plant, desDef));
                        plants++;
                    }
                }

                var edifice = pos.GetEdifice(map);
                if (edifice != null && edifice.def != null)
                {
                    if ((edifice.def.building != null && edifice.def.building.isNaturalRock) || edifice.def.mineable)
                    {
                        if (map.designationManager.DesignationAt(pos, DesignationDefOf.Mine) == null)
                        {
                            map.designationManager.AddDesignation(new Designation(pos, DesignationDefOf.Mine));
                            rock++;
                        }
                    }
                    else if (edifice.def.building != null && edifice.def.building.isWall && edifice.Faction != Faction.OfPlayer)
                    {
                        if (map.designationManager.DesignationOn(edifice, DesignationDefOf.Deconstruct) == null)
                        {
                            map.designationManager.AddDesignation(new Designation(edifice, DesignationDefOf.Deconstruct));
                            buildings++;
                        }
                    }
                    else if (edifice.Faction != Faction.OfPlayer && !(edifice is Frame))
                    {
                        if (edifice.def.Minifiable)
                        {
                            if (map.designationManager.DesignationOn(edifice, DesignationDefOf.Uninstall) == null)
                            {
                                map.designationManager.AddDesignation(new Designation(edifice, DesignationDefOf.Uninstall));
                                buildings++;
                            }
                        }
                        else if (edifice.def.blueprintDef != null || edifice.def.destroyable)
                        {
                            if (map.designationManager.DesignationOn(edifice, DesignationDefOf.Deconstruct) == null)
                            {
                                map.designationManager.AddDesignation(new Designation(edifice, DesignationDefOf.Deconstruct));
                                buildings++;
                            }
                        }
                    }
                }

                // Also designate non-edifice non-player buildings (e.g. ancient fences, pipes, lamps)
                var cellThings = pos.GetThingList(map);
                if (cellThings != null)
                {
                    for (int i = 0; i < cellThings.Count; i++)
                    {
                        if (cellThings[i] is Building nonEdBld && nonEdBld != edifice &&
                            !(nonEdBld is Frame) && nonEdBld.Faction != Faction.OfPlayer &&
                            nonEdBld.def != null && nonEdBld.def.destroyable)
                        {
                            if (map.designationManager.DesignationOn(nonEdBld, DesignationDefOf.Deconstruct) == null)
                            {
                                map.designationManager.AddDesignation(new Designation(nonEdBld, DesignationDefOf.Deconstruct));
                                buildings++;
                            }
                        }
                    }
                }

                if (designateHaulForItems)
                {
                    var things = pos.GetThingList(map);
                    if (things != null)
                    {
                        for (int i = 0; i < things.Count; i++)
                        {
                            var t = things[i];
                            if (t == null || t.def == null) continue;
                            if (t.def.EverHaulable && t.def.category == ThingCategory.Item)
                            {
                                if (t.IsForbidden(Faction.OfPlayer))
                                {
                                    t.SetForbidden(false, false);
                                }
                                if (map.designationManager.DesignationOn(t, DesignationDefOf.Haul) == null)
                                {
                                    map.designationManager.AddDesignation(new Designation(t, DesignationDefOf.Haul));
                                    hauled++;
                                }
                            }
                        }
                    }
                }
            }

            return (plants, rock, buildings, hauled);
        }

        public static bool TryPlaceBuildingBlueprint(
            Map map,
            ThingDef def,
            ThingDef stuff,
            IntVec3 cell,
            Rot4 rot,
            out string error)
        {
            error = null;
            if (map == null || def == null || def.blueprintDef == null)
            {
                error = "invalid building def";
                return false;
            }
            if (!cell.InBounds(map))
            {
                error = "out of bounds";
                return false;
            }

            ThingDef stuffToUse = stuff;
            if (def.MadeFromStuff && stuffToUse == null)
            {
                stuffToUse = GenStuff.DefaultStuffFor(def);
            }

            var report = GenConstruct.CanPlaceBlueprintAt(def, cell, rot, map, stuffDef: stuffToUse);
            if (!report.Accepted)
            {
                error = string.IsNullOrWhiteSpace(report.Reason) ? "placement rejected" : report.Reason;
                return false;
            }

            Thing bp = ThingMaker.MakeThing(def.blueprintDef);
            if (bp is Blueprint_Build bpBuild && stuffToUse != null)
            {
                bpBuild.stuffToUse = stuffToUse;
            }
            bp.SetFactionDirect(Faction.OfPlayer);
            bp.Rotation = rot;

            if (!GenPlace.TryPlaceThing(bp, cell, map, ThingPlaceMode.Direct))
            {
                error = "TryPlaceThing failed";
                return false;
            }

            return true;
        }

        public static bool TryPlacePendingShellCell(Map map, PendingShellCell pending)
        {
            if (map == null || pending == null || string.IsNullOrWhiteSpace(pending.DefName))
            {
                return false;
            }

            var cell = new IntVec3(pending.X, 0, pending.Z);
            if (!cell.InBounds(map))
            {
                return false;
            }

            if (pending.Role == ConstructionRole.Floor)
            {
                var terrainDef = DefDatabase<TerrainDef>.GetNamedSilentFail(pending.DefName);
                if (terrainDef == null) return false;
                if (cell.GetTerrain(map) == terrainDef) return true;
                if (!GenConstruct.CanPlaceBlueprintAt(terrainDef, cell, Rot4.North, map).Accepted)
                {
                    return false;
                }
                GenConstruct.PlaceBlueprintForBuild(terrainDef, cell, map, Rot4.North, Faction.OfPlayer, null);
                return true;
            }

            var buildingDef = DefDatabase<ThingDef>.GetNamedSilentFail(pending.DefName);
            if (buildingDef == null || buildingDef.blueprintDef == null) return false;

            // If an identical player building/blueprint/frame is already at this cell, treat as resolved
            var edifice = cell.GetEdifice(map);
            if (edifice != null && edifice.Faction == Faction.OfPlayer && edifice.def == buildingDef)
            {
                return true;
            }
            var things = cell.GetThingList(map);
            if (things != null)
            {
                for (int i = 0; i < things.Count; i++)
                {
                    var t = things[i];
                    if ((t is Blueprint bp && bp.def?.entityDefToBuild == buildingDef) ||
                        (t is Frame fr && fr.def?.entityDefToBuild == buildingDef))
                    {
                        return true;
                    }
                }
            }

            ThingDef stuff = !string.IsNullOrWhiteSpace(pending.StuffDefName)
                ? DefDatabase<ThingDef>.GetNamedSilentFail(pending.StuffDefName)
                : null;
            if (stuff == null && buildingDef.MadeFromStuff)
            {
                stuff = GenStuff.DefaultStuffFor(buildingDef);
            }

            return TryPlaceBuildingBlueprint(map, buildingDef, stuff, cell, Rot4.North, out _);
        }
    }
}
