using System;
using System.Collections.Generic;
using System.Linq;

namespace RimAssistant.Tools
{
    /// <summary>
    /// Pure BCL formatting and compactification helpers for world slices (markets, caravans, diplomacy, rooms).
    /// Safe for use in unit tests without Verse/RimWorld dependencies.
    /// </summary>
    public static class WorldSliceFormatters
    {
        public class MarketRecord
        {
            public string Name;
            public string Faction;
            public string Relation;
            public int Goodwill;
            public string TraderKind;
            public bool Orbital;
            public int Tile;
            public double? DistanceTiles;
            public bool CanTradeNow;
            public List<string> Sells = new List<string>();
            public List<string> Buys = new List<string>();
        }

        public class CaravanRecord
        {
            public int Id;
            public string Name;
            public bool IsPlayer;
            public string Faction;
            public int Tile;
            public bool Moving;
            public int? DestinationTile;
            public double? EtaDays;
            public List<string> Pawns = new List<string>();
            public List<string> Items = new List<string>();
            public double MassUsage;
            public double MassCapacity;
        }

        public class DiplomacyRecord
        {
            public string Name;
            public string DefName;
            public string Relation;
            public int Goodwill;
            public bool CanTradeNow;
        }

        public class RoomRecord
        {
            public int Id;
            public int CellCount;
            public double Temperature;
            public string Role;
            public bool Prison;
            public int Beds;
            public bool Storage;
            public bool Outdoors;
        }

        public class CompactSlice<T>
        {
            public List<T> Items { get; set; } = new List<T>();
            public int TotalCount { get; set; }
            public bool Truncated { get; set; }
        }

        /// <summary>
        /// Groups occurrences of def strings into compact "def xN" format preserving first-seen order.
        /// </summary>
        public static List<string> GroupCompact(IEnumerable<string> defs)
        {
            if (defs == null) return new List<string>();

            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            var order = new List<string>();

            foreach (var d in defs)
            {
                if (string.IsNullOrEmpty(d)) continue;
                if (counts.TryGetValue(d, out int current))
                {
                    counts[d] = current + 1;
                }
                else
                {
                    counts[d] = 1;
                    order.Add(d);
                }
            }

            var result = new List<string>(order.Count);
            foreach (var key in order)
            {
                result.Add($"{key} x{counts[key]}");
            }
            return result;
        }

        /// <summary>
        /// Groups def items with explicit stack counts into "def xN" format preserving first-seen order.
        /// </summary>
        public static List<string> GroupCompact(IEnumerable<KeyValuePair<string, int>> defCounts)
        {
            if (defCounts == null) return new List<string>();

            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            var order = new List<string>();

            foreach (var pair in defCounts)
            {
                if (string.IsNullOrEmpty(pair.Key)) continue;
                if (counts.TryGetValue(pair.Key, out int current))
                {
                    counts[pair.Key] = current + pair.Value;
                }
                else
                {
                    counts[pair.Key] = pair.Value;
                    order.Add(pair.Key);
                }
            }

            var result = new List<string>(order.Count);
            foreach (var key in order)
            {
                result.Add($"{key} x{counts[key]}");
            }
            return result;
        }

        /// <summary>
        /// Caps an enumerable collection to maxCount elements and reports total count and truncated flag.
        /// </summary>
        public static CompactSlice<T> CompactList<T>(IEnumerable<T> source, int maxCount)
        {
            if (source == null)
            {
                return new CompactSlice<T>
                {
                    Items = new List<T>(),
                    TotalCount = 0,
                    Truncated = false
                };
            }

            var list = source.ToList();
            int total = list.Count;
            if (maxCount > 0 && list.Count > maxCount)
            {
                return new CompactSlice<T>
                {
                    Items = list.Take(maxCount).ToList(),
                    TotalCount = total,
                    Truncated = true
                };
            }

            return new CompactSlice<T>
            {
                Items = list,
                TotalCount = total,
                Truncated = false
            };
        }

        /// <summary>
        /// Formats a single market record into a readable one-line summary.
        /// </summary>
        public static string FormatMarket(MarketRecord record)
        {
            if (record == null) return string.Empty;
            string distStr = record.DistanceTiles.HasValue
                ? $", dist={record.DistanceTiles.Value.ToString("F1", System.Globalization.CultureInfo.InvariantCulture)}t"
                : "";
            return $"{record.Name} ({record.Faction}, {record.Relation}/{record.Goodwill}) - {record.TraderKind}, tile={record.Tile}{distStr}, can_trade={record.CanTradeNow}";
        }

        /// <summary>
        /// Formats a single caravan record into a readable one-line summary.
        /// </summary>
        public static string FormatCaravan(CaravanRecord record)
        {
            if (record == null) return string.Empty;
            string playerStr = record.IsPlayer ? ", player" : "";
            string movingStr = record.Moving
                ? $", dest={record.DestinationTile?.ToString() ?? "unknown"}{(record.EtaDays.HasValue ? $", eta={record.EtaDays.Value.ToString("F1", System.Globalization.CultureInfo.InvariantCulture)}d" : "")}"
                : "";
            string massStr = $"mass={record.MassUsage.ToString("F1", System.Globalization.CultureInfo.InvariantCulture)}/{record.MassCapacity.ToString("F1", System.Globalization.CultureInfo.InvariantCulture)}";
            return $"{record.Name} (id={record.Id}, {record.Faction}{playerStr}) tile={record.Tile}, moving={record.Moving}{movingStr}, {massStr}";
        }

        /// <summary>
        /// Formats a single diplomacy record into a readable one-line summary.
        /// </summary>
        public static string FormatDiplomacy(DiplomacyRecord record)
        {
            if (record == null) return string.Empty;
            return $"{record.Name} ({record.DefName}): {record.Relation} (goodwill={record.Goodwill}), can_trade={record.CanTradeNow}";
        }

        /// <summary>
        /// Formats a single room record into a readable one-line summary.
        /// </summary>
        public static string FormatRoom(RoomRecord record)
        {
            if (record == null) return string.Empty;
            string roleStr = string.IsNullOrEmpty(record.Role) ? "none" : record.Role;
            string tempStr = record.Temperature.ToString("F1", System.Globalization.CultureInfo.InvariantCulture);
            return $"Room #{record.Id}: role={roleStr}, cells={record.CellCount}, temp={tempStr}C, beds={record.Beds}, prison={record.Prison}, storage={record.Storage}, outdoors={record.Outdoors}";
        }
    }
}
