using System;
using System.Collections.Generic;
using System.Linq;

namespace RimAssistant.Tools
{
    /// <summary>
    /// Pure BCL helper for room queries, filtering, sorting, and budgeting.
    /// Free of Verse dependencies so it is fully testable in isolation.
    /// </summary>
    public static class RoomQueryOps
    {
        public const string PointMustBeObjectError = "point must be an object";
        public const string PointRequiresCoordinatesError = "point requires integer x and z";
        public const string PointOutsideMapError = "point is outside the map";
        public const string SelectorsExclusiveError = "provide either point or rect, not both";
        public const string MinBedsMustNotBeNegativeError = "min_beds must be 0 or greater";
        public const int DefaultRoomLimit = 40;
        public const int MaxRoomLimit = 200;

        public sealed class RoomSnapshot
        {
            public int Id;
            public int CellCount;
            public float Temperature;
            public string Role;
            public string RoleLabel;
            public int RegionId;
            public int RegionCount;
            public int Beds;
            public bool Storage;
            public bool Prison;
            public bool Outdoors;
            public int MinX;
            public int MinZ;
            public int MaxX;
            public int MaxZ;
        }

        public static List<RoomSnapshot> DedupeById(IEnumerable<RoomSnapshot> rooms)
        {
            var result = new List<RoomSnapshot>();
            if (rooms == null)
            {
                return result;
            }

            var seen = new HashSet<int>();
            foreach (var r in rooms)
            {
                if (r == null)
                {
                    continue;
                }

                if (seen.Add(r.Id))
                {
                    result.Add(r);
                }
            }

            return result;
        }

        public static List<RoomSnapshot> OrderRooms(IEnumerable<RoomSnapshot> rooms)
        {
            if (rooms == null)
            {
                return new List<RoomSnapshot>();
            }

            return rooms
                .Where(r => r != null)
                .OrderByDescending(r => r.CellCount)
                .ThenBy(r => r.Id)
                .ToList();
        }

        public static List<RoomSnapshot> Filter(IEnumerable<RoomSnapshot> rooms, string role, int minBeds)
        {
            var result = new List<RoomSnapshot>();
            if (rooms == null)
            {
                return result;
            }

            bool filterRole = !string.IsNullOrEmpty(role);
            foreach (var r in rooms)
            {
                if (r == null)
                {
                    continue;
                }

                if (filterRole && !string.Equals(r.Role, role, StringComparison.Ordinal))
                {
                    continue;
                }

                if (minBeds > 0 && r.Beds < minBeds)
                {
                    continue;
                }

                result.Add(r);
            }

            return result;
        }

        public static int ResolveLimit(int requested)
        {
            if (requested <= 0)
            {
                return DefaultRoomLimit;
            }

            if (requested > MaxRoomLimit)
            {
                return MaxRoomLimit;
            }

            return requested;
        }

        public static bool TryPointInBounds(int x, int z, int mapWidth, int mapHeight, out string error)
        {
            if (x >= 0 && z >= 0 && x < mapWidth && z < mapHeight)
            {
                error = null;
                return true;
            }

            error = PointOutsideMapError;
            return false;
        }

        public static string NoRoomsReason()
        {
            return "no rooms on the map: region and room data is not populated yet";
        }

        public static string NoRoomAtPointReason(int x, int z)
        {
            return $"no room at ({x},{z}): the cell is not inside any room";
        }

        public static string PointFilterMismatchReason(RoomSnapshot room)
        {
            string role = string.IsNullOrEmpty(room?.Role) ? "none" : room.Role;
            int beds = room == null ? 0 : room.Beds;
            return $"the room at this cell has role {role} and {beds} beds, which does not match the filters";
        }

        public static string NoMatchReason()
        {
            return "no rooms match the filters";
        }

        public static string UnknownRoleError(string role, IEnumerable<string> availableRoles, int maxListed = 25)
        {
            var sorted = (availableRoles ?? Enumerable.Empty<string>())
                .Where(r => !string.IsNullOrEmpty(r))
                .Distinct(StringComparer.Ordinal)
                .OrderBy(r => r, StringComparer.Ordinal)
                .ToList();

            string listStr;
            if (sorted.Count > maxListed && maxListed >= 0)
            {
                int extra = sorted.Count - maxListed;
                listStr = string.Join(", ", sorted.Take(maxListed)) + $" (+{extra} more)";
            }
            else
            {
                listStr = string.Join(", ", sorted);
            }

            return $"unknown room role \"{role}\"; available room roles: {listStr}";
        }

        public static string TruncationNote(int dropped, int total)
        {
            return $"rooms truncated: {dropped} of {total} not listed; narrow with rect, role or min_beds";
        }

        public static string FilterNote(int matched, int totalRooms)
        {
            return $"filters matched {matched} of {totalRooms} map rooms";
        }
    }
}
