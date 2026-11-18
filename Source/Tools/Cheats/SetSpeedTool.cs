using System;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RimAssistant.Core;
using Verse;

namespace RimAssistant.Tools.Cheats
{
    /// <summary>
    /// Cheat tool to set the current game time speed.
    /// </summary>
    public class SetSpeedTool : ITool
    {
        public string Name => "set_speed";

        public string Description => "Sets game speed: 0 paused, 1 normal, 2 fast, 3 ultrafast.";

        public object ParametersSchema => new
        {
            type = "object",
            properties = new
            {
                speed = new
                {
                    type = "integer",
                    description = "Speed index 0=paused, 3=superfast"
                }
            },
            required = new[] { "speed" }
        };

        public async Task<string> Execute(JObject args)
        {
            string extraErr = ToolArgs.RejectExtra(args, "speed");
            if (extraErr != null)
            {
                return JsonConvert.SerializeObject(new { error = extraErr });
            }

            if (!ToolArgs.TryGetInt(args, "speed", out int speed, out string speedErr))
            {
                return JsonConvert.SerializeObject(new { error = speedErr });
            }

            if (speed < 0 || speed > 3)
            {
                return JsonConvert.SerializeObject(new { error = "speed must be between 0 and 3" });
            }

            await MainThreadDispatcher.EnsureGameLoadedAsync().ConfigureAwait(false);
            return await MainThreadDispatcher.EnqueueAsync(() =>
            {
                if (Find.TickManager == null)
                {
                    return JsonConvert.SerializeObject(new { error = "tick manager not available" });
                }

                Find.TickManager.CurTimeSpeed = (TimeSpeed)speed;
                TimeSpeed current = Find.TickManager.CurTimeSpeed;

                return JsonConvert.SerializeObject(new
                {
                    speed = (int)current,
                    speed_name = current.ToString()
                });
            }).ConfigureAwait(false);
        }
    }
}
