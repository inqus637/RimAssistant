using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RimAssistant.Core;
using RimWorld;
using Verse;

namespace RimAssistant.Tools.Cheats
{
    /// <summary>
    /// Cheat tool to save the active game.
    /// </summary>
    public class SaveGameTool : ITool
    {
        public string Name => "save_game";

        public string Description => "Saves the current game to disk.";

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
                if (Current.Game == null || Current.Game.Info == null)
                {
                    return JsonConvert.SerializeObject(new { error = "no active game" });
                }

                if (GameDataSaveLoader.SavingIsTemporarilyDisabled)
                {
                    return JsonConvert.SerializeObject(new { error = "saving is temporarily disabled" });
                }

                string gameName;
                if (Current.Game.Info.permadeathMode && !string.IsNullOrEmpty(Current.Game.Info.permadeathModeUniqueName))
                {
                    gameName = Current.Game.Info.permadeathModeUniqueName;
                }
                else if (Faction.OfPlayer != null && Faction.OfPlayer.HasName)
                {
                    gameName = Faction.OfPlayer.Name;
                }
                else
                {
                    gameName = SaveGameFilesUtility.UnusedDefaultFileName(Faction.OfPlayer?.def?.LabelCap ?? "Colony");
                }

                gameName = GenFile.SanitizedFileName(gameName);
                if (string.IsNullOrWhiteSpace(gameName))
                {
                    gameName = "Colony";
                }

                GameDataSaveLoader.SaveGame(gameName);

                return JsonConvert.SerializeObject(new
                {
                    saved = true,
                    game_name = gameName
                });
            }).ConfigureAwait(false);
        }
    }
}
