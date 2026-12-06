using System;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RimAssistant.Core;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimAssistant.Tools
{
    /// <summary>
    /// Tool providing current in-game clock readout: date string, season, quadrum, year, day of season, hour, and tick of day.
    /// </summary>
    public class GetGameClockTool : ITool
    {
        public string Name => "get_game_clock";

        public string Description => "Current in-game date, season, year and hour.";

        public object ParametersSchema => new
        {
            type = "object",
            properties = new { }
        };

        public async Task<string> Execute(JObject args)
        {
            string extraErr = ToolArgs.RejectExtra(args);
            if (extraErr != null)
            {
                return JsonConvert.SerializeObject(new { error = extraErr });
            }

            await MainThreadDispatcher.EnsureGameLoadedAsync().ConfigureAwait(false);
            return await MainThreadDispatcher.EnqueueAsync(() =>
            {
                var map = Find.CurrentMap;
                if (map == null)
                {
                    return JsonConvert.SerializeObject(new { error = "no map" });
                }

                Vector2 longLat = Find.WorldGrid.LongLatOf(map.Tile);
                long abs = Find.TickManager != null ? Find.TickManager.TicksAbs : 0;

                return JsonConvert.SerializeObject(new
                {
                    date = GenDate.DateReadoutStringAt(abs, longLat),
                    season = GenDate.Season(abs, longLat).ToString(),
                    quadrum = GenDate.Quadrum(abs, longLat.x).ToString(),
                    year = GenDate.Year(abs, longLat.x),
                    day_of_season = GenDate.DayOfSeason(abs, longLat.x),
                    hour = GenDate.HourInteger(abs, longLat.x),
                    tick_of_day = GenDate.DayTick(abs, longLat.x)
                });
            }).ConfigureAwait(false);
        }
    }
}
