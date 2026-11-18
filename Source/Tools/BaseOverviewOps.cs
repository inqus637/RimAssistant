using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using RimAssistant.Agent;

namespace RimAssistant.Tools
{
    public sealed class BaseOverviewRoomDto
    {
        [JsonProperty("room_id")]
        public int RoomId { get; set; }

        [JsonProperty("role")]
        public string Role { get; set; }

        [JsonProperty("cell_count")]
        public int CellCount { get; set; }

        [JsonProperty("inner_size")]
        public string InnerSize { get; set; }

        [JsonProperty("enclosed")]
        public bool Enclosed { get; set; }

        [JsonProperty("temperature_c")]
        public double TemperatureC { get; set; }

        [JsonProperty("beds")]
        public int Beds { get; set; }

        [JsonProperty("furniture")]
        public Dictionary<string, int> Furniture { get; set; }

        [JsonProperty("free_attach_sides")]
        public List<string> FreeAttachSides { get; set; }
    }

    public sealed class BaseOverviewSectorDto
    {
        [JsonProperty("dir")]
        public string Dir { get; set; }

        [JsonProperty("mountains")]
        public int Mountains { get; set; }

        [JsonProperty("fertile_soil")]
        public int FertileSoil { get; set; }

        [JsonProperty("water")]
        public int Water { get; set; }

        [JsonProperty("geysers")]
        public int Geysers { get; set; }

        [JsonProperty("ruins")]
        public int Ruins { get; set; }
    }

    /// <summary>
    /// Pure BCL helpers for get_base_overview: 8-sector compass classification and ToolPayloadBudget slicing.
    /// </summary>
    public static class BaseOverviewOps
    {
        public const int MaxResponsePayloadChars = 5200;
        public const int EnvelopeReserveChars = 1400;
        public const int RoomsPayloadChars = 1700;
        public const int SectorsPayloadChars = 900;
        public const int ProjectsPayloadChars = 600;
        public const int AlertsPayloadChars = 600;

        public static readonly string[] SectorOrder = { "N", "NE", "E", "SE", "S", "SW", "W", "NW" };

        /// <summary>
        /// Maps delta (dx = x - cx, dz = z - cz) in RimWorld coordinates (+X East, +Z North)
        /// to one of the 8 compass directions.
        /// </summary>
        public static string ClassifyCompassSector(int dx, int dz)
        {
            if (dx == 0 && dz == 0) return "N";
            double angleRad = Math.Atan2(dx, dz); // 0 = North (+Z), +pi/2 = East (+X)
            double deg = angleRad * (180.0 / Math.PI);
            if (deg < 0) deg += 360.0;
            int idx = (int)Math.Floor((deg + 22.5) / 45.0) & 7;
            return SectorOrder[idx];
        }

        public static ToolPayloadBudget.Slice<T> SliceSection<T>(IEnumerable<T> items, int budgetChars)
        {
            return ToolPayloadBudget.SelectPrefix(
                items,
                item => JsonConvert.SerializeObject(item),
                budgetChars,
                reserveChars: 0);
        }
    }
}
