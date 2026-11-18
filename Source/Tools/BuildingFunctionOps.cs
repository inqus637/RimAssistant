using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace RimAssistant.Tools
{
    /// <summary>
    /// Pure BCL helper for auditing building function and utility.
    /// Completely decoupled from RimWorld/Verse/UnityEngine for net8 testability.
    /// </summary>
    public static class BuildingFunctionOps
    {
        public sealed class Verdict
        {
            public bool Functional;
            public List<string> Issues = new List<string>();
            public List<string> Suggestions = new List<string>();
        }

        /// <summary>
        /// Audits bed placement: checks if it is inside a room, roofed, has comfortable temperature (&gt;= 10°C),
        /// and provides alternative covered positions if issues are found.
        /// </summary>
        public static Verdict AuditBed(
            bool inRoom,
            bool outdoors,
            bool hasRoof,
            float? temperatureC,
            IReadOnlyList<(int x, int z)> nearbyCoveredCells,
            bool isEnclosed = true)
        {
            var verdict = new Verdict();

            if (!inRoom || outdoors)
            {
                verdict.Issues.Add("bed outdoors (mood penalty)");
            }
            if (!hasRoof)
            {
                verdict.Issues.Add("bed without a roof");
            }
            if (!isEnclosed)
            {
                verdict.Issues.Add("bed outside walls");
            }
            if (temperatureC.HasValue && temperatureC.Value < 10f)
            {
                string tempStr = Math.Round(temperatureC.Value, 1).ToString("0.#", CultureInfo.InvariantCulture);
                verdict.Issues.Add($"the room is cold ({tempStr}°C)");
            }

            if (verdict.Issues.Count > 0)
            {
                verdict.Functional = false;
                if (nearbyCoveredCells != null && nearbyCoveredCells.Count > 0)
                {
                    var coords = nearbyCoveredCells.Take(3).Select(c => $"({c.x},{c.z})");
                    verdict.Suggestions.Add("nearest roofed cells with walls: " + string.Join(", ", coords));
                }
                else
                {
                    verdict.Suggestions.Add("place the bed in a roofed room (check_building_function after the move)");
                }
            }
            else
            {
                verdict.Functional = true;
            }

            return verdict;
        }

        /// <summary>
        /// Audits door placement: requires at least one pair of opposing passable sides
        /// (left/right or front/back) and at least one solid adjacent neighbor (wall/structure).
        /// </summary>
        public static Verdict AuditDoor(
            bool leftPassable,
            bool rightPassable,
            bool frontPassable,
            bool backPassable,
            bool leftSolid,
            bool rightSolid,
            bool frontSolid,
            bool backSolid)
        {
            var verdict = new Verdict();

            bool hasOppositePassable = (leftPassable && rightPassable) || (frontPassable && backPassable);
            bool hasSolidNeighbor = leftSolid || rightSolid || frontSolid || backSolid;

            if (!hasOppositePassable || !hasSolidNeighbor)
            {
                verdict.Functional = false;
                verdict.Issues.Add("door is not in an opening (two passable opposite openings and at least one neighboring wall are needed)");
            }
            else
            {
                verdict.Functional = true;
            }

            return verdict;
        }

        /// <summary>
        /// Audits wall placement: wall is always functional, but solitary walls get a suggestion to continue wall line.
        /// </summary>
        public static Verdict AuditWall(bool hasAdjacentBuilding)
        {
            var verdict = new Verdict
            {
                Functional = true
            };

            if (!hasAdjacentBuilding)
            {
                verdict.Suggestions.Add("the wall stands alone — continue the wall line");
            }

            return verdict;
        }

        /// <summary>
        /// Audits stockpile: checks reachability from home area and overlap with growing zones.
        /// </summary>
        public static Verdict AuditStockpile(bool anyCellReachableFromHome, int farmOverlapCells)
        {
            var verdict = new Verdict();

            if (!anyCellReachableFromHome)
            {
                verdict.Issues.Add("the stockpile is unreachable from the home zone");
            }

            if (farmOverlapCells > 0)
            {
                verdict.Issues.Add($"the stockpile overlaps the farm by {farmOverlapCells} cells");
                verdict.Suggestions.Add("move the stockpile (nearest_shift from create_stockpile)");
            }

            verdict.Functional = verdict.Issues.Count == 0;
            return verdict;
        }

        /// <summary>
        /// Audits growing zone fertility against threshold.
        /// </summary>
        public static Verdict AuditGrowing(float avgFertility, float threshold)
        {
            var verdict = new Verdict();

            if (avgFertility < threshold)
            {
                float fVal = avgFertility <= 2.0f ? avgFertility * 100f : avgFertility;
                float tVal = threshold <= 2.0f ? threshold * 100f : threshold;
                string fStr = fVal.ToString("0.#", CultureInfo.InvariantCulture);
                string tStr = tVal.ToString("0.#", CultureInfo.InvariantCulture);

                verdict.Issues.Add($"fertility is low ({fStr}% against the {tStr}% threshold)");
                verdict.Suggestions.Add("use get_farming_overview to find the best cells");
                verdict.Functional = false;
            }
            else
            {
                verdict.Functional = true;
            }

            return verdict;
        }

        /// <summary>
        /// Audits table accessibility: checks reachability from home area center.
        /// </summary>
        public static Verdict AuditTable(bool reachableFromHomeCenter)
        {
            var verdict = new Verdict();

            if (!reachableFromHomeCenter)
            {
                verdict.Issues.Add("the table is unavailable to colonists (no passable route from the home zone)");
                verdict.Suggestions.Add("check the walls/doors around the table (check_building_function on doors)");
                verdict.Functional = false;
            }
            else
            {
                verdict.Functional = true;
            }

            return verdict;
        }
    }
}
