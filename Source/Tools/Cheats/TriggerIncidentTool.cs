using System;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RimAssistant.Core;
using RimWorld;
using Verse;

namespace RimAssistant.Tools.Cheats
{
    /// <summary>
    /// Cheat tool to force-trigger a storyteller incident on the current map.
    /// </summary>
    public class TriggerIncidentTool : ITool
    {
        public string Name => "trigger_incident";

        public string Description => "Triggers a storyteller incident on the map (default: enemy raid).";

        public object ParametersSchema => new
        {
            type = "object",
            properties = new
            {
                incident_def = new
                {
                    type = "string",
                    description = "IncidentDef defName (default RaidEnemy)"
                }
            }
        };

        public async Task<string> Execute(JObject args)
        {
            string extraErr = ToolArgs.RejectExtra(args, "incident_def");
            if (extraErr != null)
            {
                return JsonConvert.SerializeObject(new { error = extraErr });
            }

            string incidentDefName = args?["incident_def"]?.ToString();
            if (string.IsNullOrWhiteSpace(incidentDefName))
            {
                incidentDefName = "RaidEnemy";
            }

            await MainThreadDispatcher.EnsureGameLoadedAsync().ConfigureAwait(false);
            return await MainThreadDispatcher.EnqueueAsync(() =>
            {
                Map map = Find.CurrentMap;
                if (map == null)
                {
                    return JsonConvert.SerializeObject(new { error = "no map" });
                }

                IncidentDef incident = DefDatabase<IncidentDef>.GetNamedSilentFail(incidentDefName);
                if (incident == null)
                {
                    return JsonConvert.SerializeObject(new { error = $"unknown incident_def '{incidentDefName}'" });
                }

                IncidentParms parms = StorytellerUtility.DefaultParmsNow(incident.category, map);
                parms.forced = true;
                parms.target = map;

                bool executed = incident.Worker.TryExecute(parms);

                return JsonConvert.SerializeObject(new
                {
                    incident = incident.defName,
                    executed = executed
                });
            }).ConfigureAwait(false);
        }
    }
}
