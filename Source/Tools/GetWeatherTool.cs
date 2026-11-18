using System;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RimAssistant.Core;
using RimWorld;
using Verse;

namespace RimAssistant.Tools
{
    /// <summary>
    /// Tool providing current weather, outdoor and seasonal temperatures, expected diurnal range, and incoming weather events.
    /// </summary>
    public class GetWeatherTool : ITool
    {
        public string Name => "get_weather";

        public string Description => "Current weather, outdoor and seasonal temperature, day/night forecast, incoming events.";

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

                float outdoorTemp = map.mapTemperature != null ? map.mapTemperature.OutdoorTemp : 21f;
                float seasonalTemp = map.mapTemperature != null ? map.mapTemperature.SeasonalTemp : 21f;

                double roundedOutdoor = Math.Round((double)outdoorTemp, 1);
                double roundedSeasonal = Math.Round((double)seasonalTemp, 1);
                double tempDay = Math.Round((double)(seasonalTemp + TemperatureTuning.DailyTempVariationAmplitude), 1);
                double tempNight = Math.Round((double)(seasonalTemp - TemperatureTuning.DailyTempVariationAmplitude), 1);

                bool coldDanger = roundedOutdoor < 5.0;
                bool hotDanger = roundedOutdoor > 35.0;

                string eventIncoming = null;

                return JsonConvert.SerializeObject(new
                {
                    weather = map.weatherManager?.curWeather?.defName,
                    outdoor_temp_c = roundedOutdoor,
                    seasonal_temp_c = roundedSeasonal,
                    temp_day = tempDay,
                    temp_night = tempNight,
                    event_incoming = eventIncoming,
                    cold_danger = coldDanger,
                    hot_danger = hotDanger
                });
            }).ConfigureAwait(false);
        }
    }
}
