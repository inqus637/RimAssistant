using System;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RimAssistant.Core;
using RimWorld;
using Verse;

namespace RimAssistant.Tools
{
    /// <summary>
    /// Tool to toggle the power switch of a colonist building.
    /// </summary>
    public class TogglePowerTool : ITool
    {
        public string Name => "toggle_power";

        public string Description => "Switches a colonist building's power on or off.";

        public object ParametersSchema => new
        {
            type = "object",
            properties = new
            {
                building_id = new
                {
                    type = "integer",
                    description = "Building thingIDNumber"
                },
                on = new
                {
                    type = "boolean",
                    description = "Power on if true"
                }
            },
            required = new[] { "building_id", "on" }
        };

        public async Task<string> Execute(JObject args)
        {
            string extraErr = ToolArgs.RejectExtra(args, "building_id", "on");
            if (extraErr != null)
            {
                return JsonConvert.SerializeObject(new { error = extraErr });
            }

            if (args == null || args["building_id"] == null || args["on"] == null)
            {
                return JsonConvert.SerializeObject(new { error = "building_id and on are required" });
            }

            // Strict integer read (doctrine of b9f4c58): "5" as a JSON string is refused, no loose
            // conversion. The refusal texts come from ToolArgs.TryGetInt and are byte-identical to the
            // canonical ones this tool used to hand-write ("building_id must be an integer"); a JSON null
            // now answers the canonical "building_id is required".
            if (!ToolArgs.TryGetInt(args, "building_id", out int buildingId, out string buildingIdErr))
            {
                return JsonConvert.SerializeObject(new { error = buildingIdErr });
            }

            if (args["on"] == null || args["on"].Type != JTokenType.Boolean)
            {
                return JsonConvert.SerializeObject(new { error = "on must be a boolean" });
            }
            bool powerOn = args["on"].Value<bool>();

            await MainThreadDispatcher.EnsureGameLoadedAsync().ConfigureAwait(false);
            return await MainThreadDispatcher.EnqueueAsync(() =>
            {
                var map = Find.CurrentMap;
                if (map == null)
                {
                    return JsonConvert.SerializeObject(new { error = "no map" });
                }

                var building = map.listerBuildings?.allBuildingsColonist?.FirstOrDefault(b => b != null && b.thingIDNumber == buildingId);
                if (building == null)
                {
                    return JsonConvert.SerializeObject(new { error = $"building {buildingId} not found" });
                }

                var comp = building.TryGetComp<CompFlickable>();
                if (comp == null)
                {
                    return JsonConvert.SerializeObject(new { error = $"building {buildingId} has no flickable power component" });
                }

                comp.SwitchIsOn = powerOn;

                return JsonConvert.SerializeObject(new
                {
                    building_id = buildingId,
                    def_name = building.def.defName,
                    on = comp.SwitchIsOn
                });
            }).ConfigureAwait(false);
        }
    }
}
