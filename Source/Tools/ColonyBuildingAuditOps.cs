using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;

namespace RimAssistant.Tools
{
    public sealed class ColonyAuditIssue
    {
        [JsonProperty("severity")]
        public string Severity { get; set; }

        [JsonProperty("category")]
        public string Category { get; set; }

        [JsonProperty("def_name")]
        public string DefName { get; set; }

        [JsonProperty("room_id", NullValueHandling = NullValueHandling.Ignore)]
        public int? RoomId { get; set; }

        [JsonProperty("x")]
        public int X { get; set; }

        [JsonProperty("z")]
        public int Z { get; set; }

        [JsonProperty("reason")]
        public string Reason { get; set; }
    }

    public sealed class AuditedBuildingSnapshot
    {
        public string DefName { get; set; }
        public int X { get; set; }
        public int Z { get; set; }
        public int? RoomId { get; set; }
        public bool IsBed { get; set; }
        public bool IsWorkTable { get; set; }
        public bool IsStove { get; set; }
        public bool IsButcherTable { get; set; }
        public bool IsCooler { get; set; }
        public bool Outdoors { get; set; }
        public bool HasRoof { get; set; }
        public bool CoolerColdSideInClosedRoom { get; set; }
        public bool CoolerHotSideRoofedAndEnclosed { get; set; }
        public bool RequiresPower { get; set; }
        public bool HasPowerNet { get; set; }
        public bool SwitchIsOn { get; set; } = true;
        public bool GridHasNetDeficitOrNoSource { get; set; }
        public bool HasInteractionCell { get; set; }
        public bool InteractionCellWalkable { get; set; } = true;
        public bool InteractionCellReachable { get; set; } = true;
        public float? RoomTemperatureC { get; set; }
    }

    public sealed class AuditedStockpileSnapshot
    {
        public int ZoneId { get; set; }
        public string Label { get; set; }
        public int X { get; set; }
        public int Z { get; set; }
        public bool ReachableFromColonists { get; set; }
    }

    /// <summary>
    /// Pure BCL colony-wide building audit rules for audit_colony_buildings.
    /// </summary>
    public static class ColonyBuildingAuditOps
    {
        private static readonly HashSet<string> OutdoorExemptDefs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Campfire",
            "PassiveCooler",
            "ButcherSpot",
            "CraftingSpot",
            "SolarGenerator",
            "WindTurbine",
            "GeothermalGenerator",
            "WoodFiredGenerator",
            "Telescope",
            "HorseshoesPin",
            "HoopstoneRing",
            "Grave",
            "TorchLamp",
            "Brazier",
            "PodLauncher",
            "TransportPod",
            "ShipChunk"
        };

        public static bool IsOutdoorExempt(string defName)
        {
            return !string.IsNullOrWhiteSpace(defName) && OutdoorExemptDefs.Contains(defName);
        }

        public static List<ColonyAuditIssue> Evaluate(
            IReadOnlyList<AuditedBuildingSnapshot> buildings,
            IReadOnlyList<AuditedStockpileSnapshot> stockpiles)
        {
            var issues = new List<ColonyAuditIssue>();
            var stovesByRoom = new Dictionary<int, AuditedBuildingSnapshot>();
            var butchersByRoom = new Dictionary<int, AuditedBuildingSnapshot>();

            if (buildings != null)
            {
                foreach (var b in buildings)
                {
                    if (b == null) continue;

                    if (b.IsBed)
                    {
                        if (b.Outdoors || !b.HasRoof)
                        {
                            issues.Add(new ColonyAuditIssue
                            {
                                Severity = "critical",
                                Category = "unroofed_or_outdoor_bed",
                                DefName = b.DefName,
                                RoomId = b.RoomId,
                                X = b.X,
                                Z = b.Z,
                                Reason = b.Outdoors
                                    ? "bed is outdoors (mood and temperature penalty)"
                                    : "bed is unroofed"
                            });
                        }
                        else if (b.RoomTemperatureC.HasValue && b.RoomTemperatureC.Value < 10f)
                        {
                            issues.Add(new ColonyAuditIssue
                            {
                                Severity = "warning",
                                Category = "cold_bedroom",
                                DefName = b.DefName,
                                RoomId = b.RoomId,
                                X = b.X,
                                Z = b.Z,
                                Reason = $"bedroom is cold ({b.RoomTemperatureC.Value:0.#}C < 10C)"
                            });
                        }
                    }

                    if (b.IsWorkTable && !IsOutdoorExempt(b.DefName) && (b.Outdoors || !b.HasRoof))
                    {
                        issues.Add(new ColonyAuditIssue
                        {
                            Severity = "warning",
                            Category = "unroofed_or_outdoor_worktable",
                            DefName = b.DefName,
                            RoomId = b.RoomId,
                            X = b.X,
                            Z = b.Z,
                            Reason = b.Outdoors
                                ? "worktable is outdoors (work speed penalty)"
                                : "worktable is unroofed (rain/speed penalty)"
                        });
                    }

                    if (b.IsCooler)
                    {
                        if (!b.CoolerColdSideInClosedRoom)
                        {
                            issues.Add(new ColonyAuditIssue
                            {
                                Severity = "critical",
                                Category = "cooler_reversed_or_open",
                                DefName = b.DefName,
                                RoomId = b.RoomId,
                                X = b.X,
                                Z = b.Z,
                                Reason = "cooler cold side does not face into an enclosed room"
                            });
                        }
                        if (b.CoolerHotSideRoofedAndEnclosed)
                        {
                            issues.Add(new ColonyAuditIssue
                            {
                                Severity = "critical",
                                Category = "cooler_hot_side_trapped",
                                DefName = b.DefName,
                                RoomId = b.RoomId,
                                X = b.X,
                                Z = b.Z,
                                Reason = "cooler hot exhaust side is roofed inside an enclosed room"
                            });
                        }
                    }

                    if (b.RequiresPower)
                    {
                        if (!b.SwitchIsOn)
                        {
                            issues.Add(new ColonyAuditIssue
                            {
                                Severity = "warning",
                                Category = "unpowered_switched_off",
                                DefName = b.DefName,
                                RoomId = b.RoomId,
                                X = b.X,
                                Z = b.Z,
                                Reason = "powered building is switched off"
                            });
                        }
                        else if (!b.HasPowerNet)
                        {
                            issues.Add(new ColonyAuditIssue
                            {
                                Severity = "critical",
                                Category = "unpowered_no_grid",
                                DefName = b.DefName,
                                RoomId = b.RoomId,
                                X = b.X,
                                Z = b.Z,
                                Reason = "building is not connected to any power net (place PowerConduit within 6 cells)"
                            });
                        }
                        else if (b.GridHasNetDeficitOrNoSource)
                        {
                            issues.Add(new ColonyAuditIssue
                            {
                                Severity = "warning",
                                Category = "unpowered_grid_deficit",
                                DefName = b.DefName,
                                RoomId = b.RoomId,
                                X = b.X,
                                Z = b.Z,
                                Reason = "connected power grid has no active power or is in deficit"
                            });
                        }
                    }

                    if (b.HasInteractionCell && (!b.InteractionCellWalkable || !b.InteractionCellReachable))
                    {
                        issues.Add(new ColonyAuditIssue
                        {
                            Severity = "critical",
                            Category = "blocked_interaction_cell",
                            DefName = b.DefName,
                            RoomId = b.RoomId,
                            X = b.X,
                            Z = b.Z,
                            Reason = !b.InteractionCellWalkable
                                ? "building interaction cell is blocked"
                                : "building interaction cell is unreachable by colonists"
                        });
                    }

                    if (!b.Outdoors && b.RoomId.HasValue)
                    {
                        if (b.IsStove && !stovesByRoom.ContainsKey(b.RoomId.Value))
                        {
                            stovesByRoom[b.RoomId.Value] = b;
                        }
                        if (b.IsButcherTable && !butchersByRoom.ContainsKey(b.RoomId.Value))
                        {
                            butchersByRoom[b.RoomId.Value] = b;
                        }
                    }
                }
            }

            foreach (var kv in stovesByRoom)
            {
                if (butchersByRoom.TryGetValue(kv.Key, out var butcher))
                {
                    var stove = kv.Value;
                    issues.Add(new ColonyAuditIssue
                    {
                        Severity = "critical",
                        Category = "stove_and_butcher_same_room",
                        DefName = $"{stove.DefName}+{butcher.DefName}",
                        RoomId = kv.Key,
                        X = butcher.X,
                        Z = butcher.Z,
                        Reason = "stove and TableButcher are in the same room (cleanliness penalty causes food poisoning)"
                    });
                }
            }

            if (stockpiles != null)
            {
                foreach (var sp in stockpiles)
                {
                    if (sp == null || sp.ReachableFromColonists) continue;
                    issues.Add(new ColonyAuditIssue
                    {
                        Severity = "warning",
                        Category = "unreachable_stockpile",
                        DefName = sp.Label ?? "Stockpile",
                        RoomId = null,
                        X = sp.X,
                        Z = sp.Z,
                        Reason = $"stockpile zone_id={sp.ZoneId} is unreachable by colonists"
                    });
                }
            }

            return issues;
        }
    }
}
