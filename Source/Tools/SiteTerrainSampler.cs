using System;
using RimAssistant.Construction;
using Verse;

namespace RimAssistant.Tools
{
    /// <summary>
    /// Shared Verse helper for sampling and classifying cell terrain suitability across construction and site assessment tools.
    /// </summary>
    public static class SiteTerrainSampler
    {
        public static bool IsFogged(Map map, IntVec3 c)
        {
            if (map == null) return false;
            return c.Fogged(map);
        }

        public static SiteCellKind ClassifyTerrainKind(Map map, IntVec3 c)
        {
            if (map == null) return SiteCellKind.Unknown;
            if (c.Fogged(map))
            {
                return SiteCellKind.Unknown;
            }

            var terrain = c.GetTerrain(map);
            var edifice = c.GetEdifice(map);

            if (terrain != null && (terrain.IsWater ||
                (terrain.defName != null && (terrain.defName.IndexOf("Water", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                             terrain.defName.IndexOf("Marsh", StringComparison.OrdinalIgnoreCase) >= 0))))
            {
                return SiteCellKind.Water;
            }
            else if ((terrain != null && terrain.IsRock) ||
                     (edifice?.def?.building?.isNaturalRock == true) ||
                     (edifice?.def?.IsNonResourceNaturalRock == true))
            {
                return SiteCellKind.Rock;
            }
            else if (map.roofGrid.RoofAt(c) != null && map.roofGrid.RoofAt(c).isNatural)
            {
                return SiteCellKind.Cave;
            }
            else
            {
                return SiteCellKind.Flat;
            }
        }
    }
}
