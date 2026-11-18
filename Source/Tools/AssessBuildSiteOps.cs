using System;
using System.Collections.Generic;
using System.Linq;
using RimAssistant.Construction;

namespace RimAssistant.Tools
{
    /// <summary>
    /// Pure BCL helpers for formatting and ranking in assess_build_site tool.
    /// Completely decoupled from Verse, RimWorld, and UnityEngine.
    /// </summary>
    public static class AssessBuildSiteOps
    {
        /// <summary>
        /// Maps ObstacleKind enum to lowercase snake_case category name.
        /// </summary>
        public static string ObstacleKindToString(ObstacleKind kind)
        {
            switch (kind)
            {
                case ObstacleKind.Tree: return "tree";
                case ObstacleKind.Plant: return "plant";
                case ObstacleKind.Rubble: return "rubble";
                case ObstacleKind.RockChunk: return "rock_chunk";
                case ObstacleKind.Wall: return "wall";
                case ObstacleKind.Door: return "door";
                case ObstacleKind.BuildingOwn: return "building_own";
                case ObstacleKind.BuildingOther: return "building_other";
                case ObstacleKind.Item: return "item";
                case ObstacleKind.ZoneOtherCell: return "zone_other_cell";
                case ObstacleKind.ZoneOverlap: return "zone_overlap";
                default: return "unknown";
            }
        }

        /// <summary>
        /// Calculates bounding rectangle coordinates given center point and size.
        /// </summary>
        public static (int minX, int minZ, int maxX, int maxZ) CalculateCenterRect(int centerX, int centerZ, int w, int h)
        {
            int minX = centerX - w / 2;
            int maxX = minX + w - 1;
            int minZ = centerZ - h / 2;
            int maxZ = minZ + h - 1;
            return (minX, minZ, maxX, maxZ);
        }

        /// <summary>
        /// Formats a single cost position into an anonymous object matching the snake_case API contract.
        /// </summary>
        public static object FormatCostPosition(CostPosition pos)
        {
            if (pos == null) return null;
            return new
            {
                role = pos.Role,
                def_name = pos.DefName,
                item_def_name = pos.ItemDefName,
                cells = pos.Cells,
                per_cell = pos.PerCell,
                needed = pos.Needed,
                have = pos.Have,
                missing = pos.Missing,
                note = pos.Note
            };
        }

        /// <summary>
        /// Formats a site candidate into an anonymous object matching the snake_case API contract.
        /// </summary>
        public static object FormatCandidate(int x1, int z1, int x2, int z2, double score, string[] reasons, string verdict, int prepWorkCount, int deficitTotal)
        {
            return new
            {
                rect = new { x1, z1, x2, z2 },
                score = Math.Round(score, 3),
                reasons = reasons ?? Array.Empty<string>(),
                verdict = verdict ?? "ok",
                prep_work_count = prepWorkCount,
                deficit_total = deficitTotal
            };
        }
    }
}
