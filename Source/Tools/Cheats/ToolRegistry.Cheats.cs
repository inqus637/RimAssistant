using System;
using System.Collections.Generic;
using RimAssistant.Tools.Cheats;

namespace RimAssistant.Tools
{
    public static partial class ToolRegistry
    {
        private static readonly HashSet<string> CheatToolNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "spawn_thing",
            "cheat_build",
            "teleport_pawn",
            "trigger_incident",
            "set_speed",
            "save_game",
            "heal_pawn",
            "spawn_pawn"
        };

        /// <summary>
        /// Checks whether the specified tool name belongs to the cheat toolset.
        /// </summary>
        public static bool IsCheatTool(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            return CheatToolNames.Contains(name);
        }

        static partial void RegisterCheatTools()
        {
            Register(new SpawnThingTool());
            Register(new CheatBuildTool());
            Register(new TeleportPawnTool());
            Register(new TriggerIncidentTool());
            Register(new SetSpeedTool());
            Register(new SaveGameTool());
            Register(new HealPawnTool());
            Register(new SpawnPawnTool());
        }
    }
}
