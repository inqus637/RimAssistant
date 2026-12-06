using System;
using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.AI;

namespace RimAssistant.Automations
{
    public sealed class SelectorTarget
    {
        public Thing Thing;
        public IntVec3 Cell;
        public int YieldNow;
        public double Distance;
        public double DangerWeight = 1.0;
    }

    public sealed class SelectorResult
    {
        public List<SelectorTarget> Targets = new List<SelectorTarget>();
        public int DesignatedYield;
        public int StockOverride = -1;
        public string CustomLog;
        public List<Corpse> CorpsesToUnforbid = new List<Corpse>();
    }

    public sealed class SelectorContext
    {
        public Map Map;
        public List<Pawn> Colonists;
        public IntVec3 Origin;
        public HashSet<IntVec3> HomeSet;
        public HashSet<IntVec3> AreaSet;
        public bool AreaFound;
        public IntVec3 BaseCenter;
        public int BaseRadiusCells = 30;
        public List<CellRect> AncientDangerRects;

        public bool AreaAllows(PipelineRule rule, IntVec3 cell)
        {
            AutomationAreaRef areaRef = rule?.source?.areaRef ?? AutomationAreaRef.None;
            int zoneId = rule?.source?.zoneId ?? -1;
            bool invert = rule?.source?.invertArea ?? false;

            bool inside;
            switch (areaRef)
            {
                case AutomationAreaRef.Home:
                    inside = HomeSet != null && HomeSet.Contains(cell);
                    break;
                case AutomationAreaRef.Area:
                    if (!AreaFound || AreaSet == null)
                    {
                        return false;
                    }
                    inside = AreaSet.Contains(cell);
                    break;
                case AutomationAreaRef.Base:
                    inside = SelectorOps.IsWithinBaseRadius(cell.x - BaseCenter.x, cell.z - BaseCenter.z, BaseRadiusCells);
                    break;
                case AutomationAreaRef.Zone:
                    Zone zone = Map?.zoneManager?.ZoneAt(cell);
                    inside = zone != null && zone.ID == zoneId;
                    break;
                default:
                    return true;
            }

            return CmrGatheringOps.ApplyAreaInvert(inside, invert);
        }

        public bool IsReachableThing(Thing target)
        {
            if (target == null || Map == null || Colonists == null || Colonists.Count == 0)
            {
                return false;
            }

            if (Map.fogGrid.IsFogged(target.Position))
            {
                return false;
            }

            TraverseParms parms = TraverseParms.For(TraverseMode.PassDoors, Danger.Some);
            for (int i = 0; i < Colonists.Count; i++)
            {
                if (Map.reachability.CanReach(Colonists[i].Position, target, PathEndMode.Touch, parms))
                {
                    return true;
                }
            }

            return false;
        }

        public bool IsReachableCell(IntVec3 c)
        {
            if (Map == null || Colonists == null || Colonists.Count == 0)
            {
                return false;
            }

            if (Map.fogGrid.IsFogged(c))
            {
                return false;
            }

            TraverseParms parms = TraverseParms.For(TraverseMode.PassDoors, Danger.Some);
            for (int i = 0; i < Colonists.Count; i++)
            {
                if (Map.reachability.CanReach(Colonists[i].Position, c, PathEndMode.OnCell, parms))
                {
                    return true;
                }
            }

            return false;
        }
    }

    public enum LifeStage
    {
        Baby,
        Juvenile,
        Adult
    }

    internal sealed class AnimalDefAdapter
    {
        private readonly ThingDef _def;
        public AnimalDefAdapter(ThingDef def) { _def = def; }
        public string defName => _def?.defName;
        public RaceProperties race => _def?.race;
        public static implicit operator ThingDef(AnimalDefAdapter adapter) => adapter?._def;
    }

    internal sealed class AnimalCandidate
    {
        private readonly Pawn _pawn;
        public AnimalCandidate(Pawn pawn)
        {
            _pawn = pawn;
            def = new AnimalDefAdapter(pawn?.def);
        }

        public Pawn RawPawn => _pawn;
        public RaceProperties RaceProps => _pawn?.RaceProps;
        public AnimalDefAdapter def { get; }
        public IntVec3 Position => _pawn != null ? _pawn.Position : IntVec3.Invalid;
        public bool Spawned => _pawn != null && _pawn.Spawned;

        public bool IsWild()
        {
            if (_pawn == null) return false;
            return _pawn.Faction == null;
        }

        public LifeStage LifeStage
        {
            get
            {
                if (_pawn == null) return LifeStage.Baby;
                var tracker = _pawn.ageTracker;
                var race = _pawn.RaceProps;
                if (tracker != null && race != null && race.lifeStageAges != null && race.lifeStageAges.Count > 0)
                {
                    if (tracker.CurLifeStageIndex == race.lifeStageAges.Count - 1)
                    {
                        return LifeStage.Adult;
                    }
                    return LifeStage.Juvenile;
                }
                return LifeStage.Adult;
            }
        }

        public static implicit operator Pawn(AnimalCandidate adapter) => adapter?._pawn;
        public static implicit operator Thing(AnimalCandidate adapter) => adapter?._pawn;
    }

    public delegate SelectorResult SelectorFunc(PipelineRule rule, SelectorContext context);

    /// <summary>
    /// Registry mapping selector type string to candidate gathering logic.
    /// Includes CMR-adapted Forestry (Logging + ClearArea), Foraging, Hunting, and Mining (Veins + Chunks + Ruins).
    /// </summary>
    public static class SelectorRegistry
    {
        private static readonly Dictionary<string, SelectorFunc> _selectors =
            new Dictionary<string, SelectorFunc>(StringComparer.OrdinalIgnoreCase);

        static SelectorRegistry()
        {
            Register("plantsHarvestable", SelectPlantsHarvestable);
            Register("plantsMature", SelectPlantsMature);
            Register("plantsClearArea", SelectPlantsClearArea);
            Register("zoneEmptyCells", SelectZoneEmptyCells);
            Register("oreVeins", SelectOreVeins);
            Register("stoneChunks", SelectStoneChunks);
            Register("deconstructRuins", SelectDeconstructRuins);
            Register("animalsWild", SelectAnimalsWild);
        }

        public static void Register(string selectorType, SelectorFunc func)
        {
            if (!string.IsNullOrEmpty(selectorType) && func != null)
            {
                _selectors[selectorType] = func;
            }
        }

        public static bool TryGet(string selectorType, out SelectorFunc func)
        {
            if (string.IsNullOrEmpty(selectorType))
            {
                func = null;
                return false;
            }

            return _selectors.TryGetValue(selectorType, out func);
        }

        public static bool Contains(string selectorType)
        {
            return !string.IsNullOrEmpty(selectorType) && _selectors.ContainsKey(selectorType);
        }

        // ------------------------------------------------------------- 1. plantsHarvestable (Foraging / Harvest)
        private static SelectorResult SelectPlantsHarvestable(PipelineRule rule, SelectorContext ctx)
        {
            var result = new SelectorResult();
            Map map = ctx.Map;
            if (map == null)
            {
                return result;
            }

            bool wildOnly = rule.source?.wildOnly ?? false;
            bool forceFullyMature = rule.source?.forceFullyMature ?? false;
            List<string> defNames = rule.source?.defNames;
            List<Thing> plants = map.listerThings.ThingsInGroup(ThingRequestGroup.Plant);

            for (int i = 0; i < plants.Count; i++)
            {
                Plant plant = plants[i] as Plant;
                if (plant == null || !plant.Spawned)
                {
                    continue;
                }

                bool isWild = AutomationsComponent.IsWildPlant(map, plant);
                bool designated = map.designationManager.DesignationOn(plant, DesignationDefOf.CutPlant) != null
                    || map.designationManager.DesignationOn(plant, DesignationDefOf.HarvestPlant) != null;

                if (designated)
                {
                    if ((!wildOnly || isWild)
                        && SelectorOps.MatchesDefNames(plant.def?.defName, defNames)
                        && ctx.AreaAllows(rule, plant.Position))
                    {
                        int y = plant.YieldNow();
                        if (y > 0)
                        {
                            result.DesignatedYield += y;
                        }
                    }
                    continue;
                }

                if (!ctx.AreaAllows(rule, plant.Position))
                {
                    continue;
                }

                if (!SelectorOps.MatchesDefNames(plant.def?.defName, defNames))
                {
                    continue;
                }

                bool isMature = plant.LifeStage == PlantLifeStage.Mature;
                if (!CmrGatheringOps.IsForagingCandidate(plant.HarvestableNow, plant.YieldNow(), isMature, forceFullyMature, isWild, wildOnly))
                {
                    continue;
                }

                if (!ctx.IsReachableThing(plant))
                {
                    continue;
                }

                result.Targets.Add(new SelectorTarget
                {
                    Thing = plant,
                    Cell = plant.Position,
                    YieldNow = plant.YieldNow(),
                    Distance = AutomationOps.DistanceEuclidTimes2(
                        plant.Position.x - ctx.Origin.x, plant.Position.z - ctx.Origin.z)
                });
            }

            return result;
        }

        // ------------------------------------------------------------- 2. plantsMature (Forestry Logging)
        private static SelectorResult SelectPlantsMature(PipelineRule rule, SelectorContext ctx)
        {
            var result = new SelectorResult();
            Map map = ctx.Map;
            if (map == null)
            {
                return result;
            }

            bool allowSaplings = rule.source?.allowSaplings ?? false;
            List<string> defNames = rule.source?.defNames;
            List<Thing> plants = map.listerThings.ThingsInGroup(ThingRequestGroup.Plant);

            for (int i = 0; i < plants.Count; i++)
            {
                Plant plant = plants[i] as Plant;
                if (plant == null || !plant.Spawned || plant.def?.plant == null)
                {
                    continue;
                }

                bool harvestsWood = plant.def.plant.harvestedThingDef == ThingDefOf.WoodLog;
                if (!CmrGatheringOps.IsValidForestryPlantDef(
                    clearArea: false,
                    plant.def.plant.harvestTag,
                    harvestsWood,
                    plant.def.plant.harvestYield))
                {
                    continue;
                }

                bool designated = map.designationManager.DesignationOn(plant, DesignationDefOf.CutPlant) != null
                    || map.designationManager.DesignationOn(plant, DesignationDefOf.HarvestPlant) != null;

                if (designated)
                {
                    if (SelectorOps.MatchesDefNames(plant.def.defName, defNames) && ctx.AreaAllows(rule, plant.Position))
                    {
                        int y = plant.YieldNow();
                        if (y > 0)
                        {
                            result.DesignatedYield += y;
                        }
                    }
                    continue;
                }

                if (!ctx.AreaAllows(rule, plant.Position))
                {
                    continue;
                }

                if (!SelectorOps.MatchesDefNames(plant.def.defName, defNames))
                {
                    continue;
                }

                bool mature = plant.LifeStage == PlantLifeStage.Mature;
                if (!CmrGatheringOps.IsForestryLoggingCandidate(allowSaplings, mature, plant.YieldNow()))
                {
                    continue;
                }

                if (!ctx.IsReachableThing(plant))
                {
                    continue;
                }

                result.Targets.Add(new SelectorTarget
                {
                    Thing = plant,
                    Cell = plant.Position,
                    YieldNow = plant.YieldNow(),
                    Distance = AutomationOps.DistanceEuclidTimes2(
                        plant.Position.x - ctx.Origin.x, plant.Position.z - ctx.Origin.z)
                });
            }

            return result;
        }

        // ------------------------------------------------------------- 2b. plantsClearArea (CMR Forestry ClearArea)
        private static SelectorResult SelectPlantsClearArea(PipelineRule rule, SelectorContext ctx)
        {
            var result = new SelectorResult();
            Map map = ctx.Map;
            if (map == null)
            {
                return result;
            }

            AutomationAreaRef areaRef = rule.source?.areaRef ?? AutomationAreaRef.None;
            if (areaRef == AutomationAreaRef.Zone && map.zoneManager?.AllZones?.Find(z => z.ID == (rule.source?.zoneId ?? -1)) == null)
            {
                result.CustomLog = SelectorOps.FormatZoneMissingLog(rule.source?.zoneId ?? -1);
                return result;
            }
            if (areaRef == AutomationAreaRef.Area && !ctx.AreaFound)
            {
                result.CustomLog = SelectorOps.FormatAreaMissingLog(rule.source?.areaLabel);
                return result;
            }

            List<string> defNames = rule.source?.defNames;
            List<Thing> plants = map.listerThings.ThingsInGroup(ThingRequestGroup.Plant);

            for (int i = 0; i < plants.Count; i++)
            {
                Plant plant = plants[i] as Plant;
                if (plant == null || !plant.Spawned || plant.def?.plant == null)
                {
                    continue;
                }

                if (!ctx.AreaAllows(rule, plant.Position))
                {
                    continue;
                }

                bool alreadyDesignated = map.designationManager.DesignationOn(plant, DesignationDefOf.CutPlant) != null
                    || map.designationManager.DesignationOn(plant, DesignationDefOf.HarvestPlant) != null;
                bool defAllowed = SelectorOps.MatchesDefNames(plant.def.defName, defNames);
                bool inGrowZone = map.zoneManager?.ZoneAt(plant.Position) is IPlantToGrowSettable;
                bool hasGrower = plant.Position.GetEdifice(map) is Building_PlantGrower;

                if (!CmrGatheringOps.ShouldPlanClearCut(
                    hasPlant: true,
                    alreadyDesignated,
                    defAllowed,
                    inGrowZone,
                    hasGrower))
                {
                    continue;
                }

                if (!ctx.IsReachableThing(plant))
                {
                    continue;
                }

                result.Targets.Add(new SelectorTarget
                {
                    Thing = plant,
                    Cell = plant.Position,
                    YieldNow = Math.Max(1, plant.YieldNow()),
                    Distance = AutomationOps.DistanceEuclidTimes2(
                        plant.Position.x - ctx.Origin.x, plant.Position.z - ctx.Origin.z)
                });
            }

            return result;
        }

        // ------------------------------------------------------------- 3. zoneEmptyCells (Sow / Monitor)
        private static SelectorResult SelectZoneEmptyCells(PipelineRule rule, SelectorContext ctx)
        {
            var result = new SelectorResult();
            Map map = ctx.Map;
            if (map == null)
            {
                return result;
            }

            ThingDef seedOverride = null;
            if (rule.source?.defNames != null && rule.source.defNames.Count > 0)
            {
                seedOverride = AutomationsComponent.ResolveTargetDef(rule.source.defNames[0], null);
            }
            if (seedOverride == null)
            {
                seedOverride = AutomationsComponent.ResolveTargetDef(rule.trigger?.thingDefName, null);
            }

            int growing = 0;
            int sowableEmpty = 0;
            bool allowSowOffSeen = false;
            bool seasonBlockedSeen = false;

            AutomationAreaRef areaRef = rule.source?.areaRef ?? AutomationAreaRef.None;
            int zoneId = rule.source?.zoneId ?? -1;

            foreach (Zone zone in map.zoneManager.AllZones)
            {
                Zone_Growing growingZone = zone as Zone_Growing;
                if (growingZone == null || growingZone.PlantDefToGrow == null)
                {
                    continue;
                }

                if (areaRef == AutomationAreaRef.Zone)
                {
                    if (zone.ID != zoneId)
                    {
                        continue;
                    }
                }
                else if (areaRef == AutomationAreaRef.Home && !AutomationsComponent.ZoneTouchesHomeSet(map, zone, ctx.HomeSet))
                {
                    continue;
                }

                if (!growingZone.allowSow)
                {
                    allowSowOffSeen = true;
                    continue;
                }

                ThingDef seedDef = seedOverride ?? growingZone.PlantDefToGrow;
                if (seedDef == null || seedDef.plant == null || !seedDef.plant.Sowable)
                {
                    continue;
                }

                foreach (IntVec3 c in growingZone.Cells)
                {
                    Plant existing = c.GetPlant(map);
                    if (existing != null)
                    {
                        if (seedOverride == null || existing.def == seedDef)
                        {
                            growing++;
                        }
                        continue;
                    }

                    if (c.GetEdifice(map) != null)
                    {
                        continue;
                    }

                    if (seedDef.plant.interferesWithRoof && c.Roofed(map))
                    {
                        continue;
                    }

                    if (!PlantUtility.GrowthSeasonNow(c, map, seedDef))
                    {
                        seasonBlockedSeen = true;
                        continue;
                    }

                    if (!ctx.IsReachableCell(c))
                    {
                        continue;
                    }

                    sowableEmpty++;
                    result.Targets.Add(new SelectorTarget
                    {
                        Cell = c,
                        YieldNow = 1,
                        Distance = AutomationOps.DistanceEuclidTimes2(
                            c.x - ctx.Origin.x, c.z - ctx.Origin.z)
                    });
                }
            }

            result.StockOverride = growing;

            string why;
            if (allowSowOffSeen)
            {
                why = " · BLOCKER: sowing forbidden in zone";
            }
            else if (seasonBlockedSeen && sowableEmpty == 0)
            {
                why = " · season unsuitable for sowing";
            }
            else
            {
                why = " · empty cells to sow: " + sowableEmpty;
            }

            result.CustomLog = why;
            return result;
        }

        private static IEnumerable<IntVec3> GetBaseCells(Map map, IntVec3 center, int radius)
        {
            if (map == null || radius < 0) yield break;
            int minX = Math.Max(0, center.x - radius);
            int maxX = Math.Min(map.Size.x - 1, center.x + radius);
            int minZ = Math.Max(0, center.z - radius);
            int maxZ = Math.Min(map.Size.z - 1, center.z + radius);
            for (int x = minX; x <= maxX; x++)
            {
                for (int z = minZ; z <= maxZ; z++)
                {
                    yield return new IntVec3(x, 0, z);
                }
            }
        }

        // ------------------------------------------------------------- 4. oreVeins (Mine with CMR safety)
        private static SelectorResult SelectOreVeins(PipelineRule rule, SelectorContext ctx)
        {
            var result = new SelectorResult();
            Map map = ctx.Map;
            if (map == null)
            {
                return result;
            }

            List<string> defNames = rule.source?.defNames;
            AutomationAreaRef areaRef = rule.source?.areaRef ?? AutomationAreaRef.None;
            bool invertArea = rule.source?.invertArea ?? false;

            IEnumerable<IntVec3> cellSource;
            if (areaRef == AutomationAreaRef.Home && ctx.HomeSet != null && !invertArea)
            {
                cellSource = ctx.HomeSet;
            }
            else if (areaRef == AutomationAreaRef.Area)
            {
                if (!ctx.AreaFound)
                {
                    if (!SelectorOps.ShouldFallbackToWholeMap(areaRef, false))
                    {
                        result.CustomLog = SelectorOps.FormatAreaMissingLog(rule.source?.areaLabel);
                        return result;
                    }
                    cellSource = map.AllCells;
                }
                else
                {
                    cellSource = invertArea ? (IEnumerable<IntVec3>)map.AllCells : ctx.AreaSet;
                }
            }
            else if (areaRef == AutomationAreaRef.Base && !invertArea)
            {
                cellSource = GetBaseCells(map, ctx.BaseCenter, ctx.BaseRadiusCells);
            }
            else if (areaRef == AutomationAreaRef.Zone)
            {
                int zoneId = rule.source?.zoneId ?? -1;
                Zone zone = (zoneId >= 0 && map.zoneManager?.AllZones != null)
                    ? map.zoneManager.AllZones.Find(z => z.ID == zoneId)
                    : null;
                bool zoneFound = zone != null;
                if (!zoneFound)
                {
                    if (!SelectorOps.ShouldFallbackToWholeMap(areaRef, zoneFound))
                    {
                        result.CustomLog = SelectorOps.FormatZoneMissingLog(zoneId);
                        return result;
                    }

                    cellSource = map.AllCells;
                }
                else
                {
                    cellSource = invertArea ? (IEnumerable<IntVec3>)map.AllCells : zone.Cells;
                }
            }
            else
            {
                cellSource = map.AllCells;
            }

            bool checkRoofSupport = rule.source?.checkRoofSupport ?? true;
            bool checkRoofAdvanced = rule.source?.checkRoofSupportAdvanced ?? false;
            bool mineThickRoofs = rule.source?.mineThickRoofs ?? true;
            bool checkRoomDivision = rule.source?.checkRoomDivision ?? true;
            float mineYieldFactor = Find.Storyteller?.difficulty?.mineYieldFactor ?? 1f;
            ThingDef triggerDef = AutomationsComponent.ResolveTargetDef(rule.trigger?.thingDefName, null);

            foreach (IntVec3 c in cellSource)
            {
                if (!c.InBounds(map) || map.fogGrid.IsFogged(c))
                {
                    continue;
                }

                if (!ctx.AreaAllows(rule, c))
                {
                    continue;
                }

                Building edifice = c.GetEdifice(map);
                if (edifice == null || edifice.def == null || !edifice.def.mineable || edifice.def.category != ThingCategory.Building)
                {
                    continue;
                }

                bool isNaturalRock = edifice.def.building?.isNaturalRock == true;
                bool isResource = edifice.def.building?.isResourceRock == true || SelectorOps.IsOreDefName(edifice.def.defName);
                bool hasExplicitDefs = defNames != null && defNames.Count > 0;
                if (!hasExplicitDefs && !SelectorOps.IsOreCandidate(true, isResource, edifice.def.defName, defNames))
                {
                    continue;
                }
                if (hasExplicitDefs && (!isNaturalRock || !SelectorOps.MatchesDefNames(edifice.def.defName, defNames)))
                {
                    continue;
                }

                int yieldNow = ComputeMineralYield(edifice.def, triggerDef, mineYieldFactor);
                if (yieldNow <= 0)
                {
                    yieldNow = edifice.def.building?.mineableYield ?? 1;
                }

                if (map.designationManager.DesignationAt(c, DesignationDefOf.Mine) != null)
                {
                    result.DesignatedYield += yieldNow;
                    continue;
                }

                // CMR mining safety checks: thick roof, basic/advanced roof support, room divider
                bool? isThickRoof = map.roofGrid.RoofAt(c)?.isThickRoof;
                if (!CmrGatheringOps.IsAllowedToMineRoof(mineThickRoofs, isThickRoof))
                {
                    continue;
                }

                if (checkRoofSupport && !checkRoofAdvanced && CmrGatheringOps.IsRoofSupportBasic(c.x, c.z))
                {
                    continue;
                }

                if (checkRoomDivision && IsRoomDivider(map, c))
                {
                    continue;
                }

                if (checkRoofSupport && checkRoofAdvanced && WouldCollapseIfMined(map, c))
                {
                    continue;
                }

                if (!ctx.IsReachableThing(edifice) && !ctx.IsReachableCell(c))
                {
                    continue;
                }

                result.Targets.Add(new SelectorTarget
                {
                    Thing = edifice,
                    Cell = c,
                    YieldNow = yieldNow,
                    Distance = AutomationOps.DistanceEuclidTimes2(
                        c.x - ctx.Origin.x, c.z - ctx.Origin.z)
                });
            }

            return result;
        }

        private static int ComputeMineralYield(ThingDef mineralDef, ThingDef triggerDef, float mineYieldFactor)
        {
            ThingDef yielded = mineralDef?.building?.mineableThing;
            if (yielded == null)
            {
                return 0;
            }

            float dropChance = mineralDef.building.mineableDropChance;
            bool isChunk = yielded.IsWithinCategory(ThingCategoryDefOf.Chunks);
            if (isChunk)
            {
                int chunkYield = CountChunkProducts(yielded, triggerDef);
                return CmrGatheringOps.CalculateMineralYield(true, chunkYield, dropChance, 0f, 0f, chunkYield > 0);
            }

            bool counted = triggerDef == null || yielded == triggerDef;
            return CmrGatheringOps.CalculateMineralYield(false, 0, dropChance, mineralDef.building.mineableYield, mineYieldFactor, counted);
        }

        private static int CountChunkProducts(ThingDef chunkDef, ThingDef triggerDef)
        {
            if (chunkDef == null)
            {
                return 0;
            }

            int sum = 0;
            if (chunkDef.butcherProducts != null)
            {
                for (int i = 0; i < chunkDef.butcherProducts.Count; i++)
                {
                    ThingDefCountClass tc = chunkDef.butcherProducts[i];
                    if (tc?.thingDef != null && (triggerDef == null || tc.thingDef == triggerDef))
                    {
                        sum += tc.count;
                    }
                }
            }
            if (chunkDef.smeltProducts != null)
            {
                for (int i = 0; i < chunkDef.smeltProducts.Count; i++)
                {
                    ThingDefCountClass tc = chunkDef.smeltProducts[i];
                    if (tc?.thingDef != null && (triggerDef == null || tc.thingDef == triggerDef))
                    {
                        sum += tc.count;
                    }
                }
            }
            return sum;
        }

        private static bool IsRoomDivider(Map map, IntVec3 position)
        {
            Room firstRoom = null;
            for (int i = 0; i < 8; i++)
            {
                IntVec3 adj = position + GenAdj.AdjacentCells[i];
                if (!adj.InBounds(map) || adj.Fogged(map) || adj.Impassable(map))
                {
                    continue;
                }

                Room r = adj.GetRoom(map);
                if (r == null)
                {
                    continue;
                }

                if (firstRoom == null)
                {
                    firstRoom = r;
                }
                else if (r != firstRoom)
                {
                    return true;
                }
            }

            return false;
        }

        private static bool WouldCollapseIfMined(Map map, IntVec3 supportCell)
        {
            int radialCount = RoofCollapseUtility.RoofSupportRadialCellsCount;
            CellIndices indices = map.cellIndices;
            Building[] edifices = map.edificeGrid.InnerArray;

            for (int i = radialCount - 1; i >= 0; i--)
            {
                IntVec3 roofCell = supportCell + GenRadial.RadialPattern[i];
                if (!roofCell.InBounds(map) || !roofCell.Roofed(map))
                {
                    continue;
                }

                bool hasOtherSupport = false;
                for (int j = 0; j < radialCount; j++)
                {
                    IntVec3 cand = roofCell + GenRadial.RadialPattern[j];
                    if (cand == supportCell || !cand.InBounds(map))
                    {
                        continue;
                    }

                    Building b = edifices[indices.CellToIndex(cand)];
                    if (b != null && b.def.holdsRoof
                        && map.designationManager.DesignationAt(cand, DesignationDefOf.Mine) == null
                        && map.designationManager.DesignationOn(b, DesignationDefOf.Deconstruct) == null)
                    {
                        hasOtherSupport = true;
                        break;
                    }
                }

                if (!hasOtherSupport)
                {
                    return true;
                }
            }

            return false;
        }

        // ------------------------------------------------------------- 4b. stoneChunks (Haul chunks)
        private static SelectorResult SelectStoneChunks(PipelineRule rule, SelectorContext ctx)
        {
            var result = new SelectorResult();
            Map map = ctx.Map;
            if (map == null)
            {
                return result;
            }

            ThingDef triggerDef = AutomationsComponent.ResolveTargetDef(rule.trigger?.thingDefName, null);
            List<string> defNames = rule.source?.defNames;
            List<Thing> chunks = map.listerThings.ThingsInGroup(ThingRequestGroup.Chunk);

            for (int i = 0; i < chunks.Count; i++)
            {
                Thing chunk = chunks[i];
                if (chunk == null || !chunk.Spawned || chunk.IsInAnyStorage())
                {
                    continue;
                }

                int yieldNow = CountChunkProducts(chunk.def, triggerDef);
                if (yieldNow <= 0)
                {
                    continue;
                }

                if (map.designationManager.DesignationOn(chunk, DesignationDefOf.Haul) != null)
                {
                    if (ctx.AreaAllows(rule, chunk.Position) && SelectorOps.MatchesDefNames(chunk.def.defName, defNames))
                    {
                        result.DesignatedYield += yieldNow;
                    }
                    continue;
                }

                if (chunk.IsForbidden(Faction.OfPlayer)
                    || map.reservationManager.IsReserved(chunk)
                    || !ctx.AreaAllows(rule, chunk.Position)
                    || !SelectorOps.MatchesDefNames(chunk.def.defName, defNames)
                    || !ctx.IsReachableThing(chunk))
                {
                    continue;
                }

                result.Targets.Add(new SelectorTarget
                {
                    Thing = chunk,
                    Cell = chunk.Position,
                    YieldNow = yieldNow,
                    Distance = AutomationOps.DistanceEuclidTimes2(
                        chunk.Position.x - ctx.Origin.x, chunk.Position.z - ctx.Origin.z)
                });
            }

            return result;
        }

        // ------------------------------------------------------------- 4c. deconstructRuins (Deconstruct non-player structures)
        private static SelectorResult SelectDeconstructRuins(PipelineRule rule, SelectorContext ctx)
        {
            var result = new SelectorResult();
            Map map = ctx.Map;
            if (map == null)
            {
                return result;
            }

            ThingDef triggerDef = AutomationsComponent.ResolveTargetDef(rule.trigger?.thingDefName, null);
            List<string> defNames = rule.source?.defNames;
            bool checkRoofSupport = rule.source?.checkRoofSupport ?? true;
            bool checkRoomDivision = rule.source?.checkRoomDivision ?? true;
            bool deconstructAncient = rule.source?.deconstructAncientDangerWhenFogged ?? false;
            List<CellRect> ancientRects = ctx.AncientDangerRects;

            List<Thing> buildings = map.listerThings.ThingsInGroup(ThingRequestGroup.BuildingArtificial);
            for (int i = 0; i < buildings.Count; i++)
            {
                Building b = buildings[i] as Building;
                if (b == null || !b.Spawned || b.Faction == Faction.OfPlayer || b.Position.Fogged(map))
                {
                    continue;
                }

                if (b.def?.building == null || !b.def.building.IsDeconstructible || b.def.resourcesFractionWhenDeconstructed <= 0f)
                {
                    continue;
                }

                int yieldNow = CountBuildingRefund(b, triggerDef);
                if (yieldNow <= 0)
                {
                    continue;
                }

                if (map.designationManager.DesignationOn(b, DesignationDefOf.Deconstruct) != null)
                {
                    if (ctx.AreaAllows(rule, b.Position) && SelectorOps.MatchesDefNames(b.def.defName, defNames))
                    {
                        result.DesignatedYield += yieldNow;
                    }
                    continue;
                }

                if (b.IsForbidden(Faction.OfPlayer)
                    || !ctx.AreaAllows(rule, b.Position)
                    || !SelectorOps.MatchesDefNames(b.def.defName, defNames))
                {
                    continue;
                }

                if (checkRoofSupport && CmrGatheringOps.IsRoofSupportBasic(b.Position.x, b.Position.z))
                {
                    continue;
                }

                if (checkRoomDivision && IsRoomDivider(map, b.Position))
                {
                    continue;
                }

                if (ancientRects != null && ancientRects.Count > 0)
                {
                    bool skipAncient = false;
                    for (int j = 0; j < ancientRects.Count; j++)
                    {
                        CellRect rect = ancientRects[j];
                        if (CmrGatheringOps.ShouldSkipAncientDanger(rect.CenterCell.Fogged(map), deconstructAncient, rect.Contains(b.Position)))
                        {
                            skipAncient = true;
                            break;
                        }
                    }
                    if (skipAncient)
                    {
                        continue;
                    }
                }

                if (!ctx.IsReachableThing(b))
                {
                    continue;
                }

                result.Targets.Add(new SelectorTarget
                {
                    Thing = b,
                    Cell = b.Position,
                    YieldNow = yieldNow,
                    Distance = AutomationOps.DistanceEuclidTimes2(
                        b.Position.x - ctx.Origin.x, b.Position.z - ctx.Origin.z)
                });
            }

            return result;
        }

        private static int CountBuildingRefund(Building building, ThingDef triggerDef)
        {
            List<ThingDefCountClass> costs = building.CostListAdjusted();
            if (costs == null || costs.Count == 0)
            {
                return 0;
            }

            float frac = building.def.resourcesFractionWhenDeconstructed;
            int sum = 0;
            for (int i = 0; i < costs.Count; i++)
            {
                ThingDefCountClass tc = costs[i];
                if (tc?.thingDef != null && (triggerDef == null || tc.thingDef == triggerDef))
                {
                    sum += Math.Max(0, (int)Math.Round(tc.count * frac));
                }
            }
            return sum;
        }

        // ------------------------------------------------------------- 5. animalsWild (Hunt with CMR yield & corpse logic)
        private static SelectorResult SelectAnimalsWild(PipelineRule rule, SelectorContext ctx)
        {
            var result = new SelectorResult();
            Map map = ctx?.Map;
            if (map == null)
            {
                return result;
            }

            bool skipAggressive = rule?.source?.skipAggressive ?? false;
            string huntingResource = rule?.source?.huntingResource ?? "meat";
            bool unforbidCorpses = rule?.source?.unforbidCorpses ?? true;
            bool unforbidAllCorpses = rule?.source?.unforbidAllCorpses ?? false;
            bool unforbidHumanCorpses = rule?.source?.unforbidHumanCorpses ?? false;
            List<string> defNames = rule?.source?.defNames;

            IReadOnlyList<Pawn> pawns = map.mapPawns?.AllPawnsSpawned;
            if (pawns != null)
            {
                for (int i = 0; i < pawns.Count; i++)
                {
                    Pawn rawPawn = pawns[i];
                    if (rawPawn == null || !rawPawn.Spawned || rawPawn.Dead)
                    {
                        continue;
                    }

                    AnimalCandidate pawn = new AnimalCandidate(rawPawn);

                    bool isAnimal = pawn.RaceProps != null && pawn.RaceProps.Animal;
                    bool wild = pawn.IsWild();
                    bool adult = pawn.LifeStage == LifeStage.Adult;
                    double dangerWeight = SelectorOps.HuntDangerWeight(
                        pawn.def.race?.predator ?? false,
                        pawn.def.race?.manhunterOnDamageChance ?? 0.0);

                    if (!SelectorOps.IsWildAnimalCandidate(isAnimal, wild, adult, dangerWeight, skipAggressive))
                    {
                        continue;
                    }

                    if (!ctx.AreaAllows(rule, pawn.Position))
                    {
                        continue;
                    }

                    if (!SelectorOps.MatchesDefNames(pawn.def.defName, defNames))
                    {
                        continue;
                    }

                    int estimatedYield = CmrGatheringOps.EstimateAnimalYield(
                        rawPawn.GetStatValue(StatDefOf.MeatAmount),
                        rawPawn.GetStatValue(StatDefOf.LeatherAmount),
                        huntingResource);

                    if (map.designationManager.DesignationOn(pawn, DesignationDefOf.Hunt) != null)
                    {
                        result.DesignatedYield += estimatedYield;
                        continue;
                    }

                    if (!ctx.IsReachableThing(pawn))
                    {
                        continue;
                    }

                    result.Targets.Add(new SelectorTarget
                    {
                        Thing = pawn,
                        Cell = pawn.Position,
                        YieldNow = estimatedYield,
                        Distance = AutomationOps.DistanceEuclidTimes2(
                            pawn.Position.x - ctx.Origin.x, pawn.Position.z - ctx.Origin.z),
                        DangerWeight = dangerWeight
                    });
                }
            }

            // CMR corpse accounting + unforbid candidates (only fresh corpses in hunting grounds)
            List<Thing> corpses = map.listerThings?.ThingsInGroup(ThingRequestGroup.Corpse);
            if (corpses != null)
            {
                Faction playerFaction = Faction.OfPlayer;
                for (int i = 0; i < corpses.Count; i++)
                {
                    Corpse corpse = corpses[i] as Corpse;
                    Pawn inner = corpse?.InnerPawn;
                    if (corpse == null || !corpse.Spawned || inner == null)
                    {
                        continue;
                    }

                    if (!ctx.AreaAllows(rule, corpse.Position) || corpse.GetRotStage() != RotStage.Fresh)
                    {
                        continue;
                    }

                    bool isAnimal = inner.RaceProps != null && inner.RaceProps.Animal;
                    bool isHumanlike = inner.RaceProps != null && inner.RaceProps.Humanlike;
                    bool isAllowedAnimal = isAnimal && SelectorOps.MatchesDefNames(inner.def?.defName, defNames);

                    if (isAllowedAnimal && !(playerFaction != null && corpse.IsForbidden(playerFaction)))
                    {
                        result.DesignatedYield += CmrGatheringOps.EstimateAnimalYield(
                            inner.GetStatValue(StatDefOf.MeatAmount),
                            inner.GetStatValue(StatDefOf.LeatherAmount),
                            huntingResource);
                    }

                    if (unforbidCorpses && playerFaction != null)
                    {
                        bool inStorage = corpse.IsInAnyStorage();
                        bool forbidden = corpse.IsForbidden(playerFaction);
                        if (CmrGatheringOps.CanUnforbidCorpse(
                            inStorage,
                            forbidden,
                            fresh: true,
                            unforbidAllCorpses,
                            unforbidHumanCorpses,
                            isAllowedAnimal,
                            isHumanlike))
                        {
                            result.CorpsesToUnforbid.Add(corpse);
                            if (isAllowedAnimal)
                            {
                                result.DesignatedYield += CmrGatheringOps.EstimateAnimalYield(
                                    inner.GetStatValue(StatDefOf.MeatAmount),
                                    inner.GetStatValue(StatDefOf.LeatherAmount),
                                    huntingResource);
                            }
                        }
                    }
                }
            }

            return result;
        }
    }
}
