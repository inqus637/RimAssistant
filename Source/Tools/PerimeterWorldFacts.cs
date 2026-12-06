using System;
using RimAssistant.Construction;
using RimWorld;
using Verse;

namespace RimAssistant.Tools
{
    public static class PerimeterWorldFacts
    {
        public static PerimeterCellFact FactAt(Map map, IntVec3 c)
        {
            if (map == null || !c.InBounds(map))
            {
                return new PerimeterCellFact { Kind = PerimeterClosure.KindOutOfMap };
            }

            Building edifice = c.GetEdifice(map);
            if (edifice != null && !(edifice is Frame))
            {
                var bDef = edifice.def;
                if (bDef != null)
                {
                    if (bDef.building != null && bDef.building.isWall)
                    {
                        return new PerimeterCellFact { Kind = PerimeterClosure.KindBuiltWall, DefName = bDef.defName };
                    }
                    if (bDef.IsDoor)
                    {
                        return new PerimeterCellFact { Kind = PerimeterClosure.KindBuiltDoor, DefName = bDef.defName };
                    }
                    return new PerimeterCellFact { Kind = PerimeterClosure.KindOtherBuilding, DefName = bDef.defName };
                }
                return new PerimeterCellFact { Kind = PerimeterClosure.KindOtherBuilding };
            }

            if (edifice is Frame frame)
            {
                return new PerimeterCellFact { Kind = PerimeterClosure.KindFrame, DefName = frame.def?.entityDefToBuild?.defName };
            }

            var things = c.GetThingList(map);
            if (things != null)
            {
                for (int i = 0; i < things.Count; i++)
                {
                    if (things[i] is Blueprint bp)
                    {
                        return new PerimeterCellFact { Kind = PerimeterClosure.KindBlueprint, DefName = bp.def?.entityDefToBuild?.defName };
                    }
                }

                for (int i = 0; i < things.Count; i++)
                {
                    var t = things[i];
                    if (t is Plant plant && plant.def != null)
                    {
                        return new PerimeterCellFact { Kind = PerimeterClosure.KindPlant, DefName = plant.def.defName };
                    }
                }

                for (int i = 0; i < things.Count; i++)
                {
                    var t = things[i];
                    if (t is Building b && b.def != null)
                    {
                        if (b.def.building != null && (b.def.building.isNaturalRock || b.def.IsNonResourceNaturalRock))
                        {
                            return new PerimeterCellFact { Kind = PerimeterClosure.KindRock, DefName = b.def.defName };
                        }
                        if (b.def.defName != null && b.def.defName.IndexOf("Rubble", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            return new PerimeterCellFact { Kind = PerimeterClosure.KindRubble, DefName = b.def.defName };
                        }
                    }
                }

                for (int i = 0; i < things.Count; i++)
                {
                    var t = things[i];
                    if (t.def != null && t.def.category == ThingCategory.Item)
                    {
                        return new PerimeterCellFact { Kind = PerimeterClosure.KindItem, DefName = t.def.defName };
                    }
                }
            }

            if (SiteTerrainSampler.ClassifyTerrainKind(map, c) == SiteCellKind.Water)
            {
                return new PerimeterCellFact { Kind = PerimeterClosure.KindWater, DefName = c.GetTerrain(map)?.defName };
            }

            if (things != null)
            {
                for (int i = 0; i < things.Count; i++)
                {
                    var t = things[i];
                    if (t != null && !(t is Mote))
                    {
                        return new PerimeterCellFact { Kind = PerimeterClosure.KindOtherBuilding, DefName = t.def?.defName };
                    }
                }
            }

            return new PerimeterCellFact { Kind = PerimeterClosure.KindEmpty };
        }
    }
}
