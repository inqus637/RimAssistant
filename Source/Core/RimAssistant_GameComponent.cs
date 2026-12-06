using System;
using RimAssistant.Agent;
using RimAssistant.UI;
using UnityEngine;
using Verse;

namespace RimAssistant.Core
{
    /// <summary>
    /// GameComponent managing per-frame main-thread game lifecycle hooks,
    /// including detecting the user-configured hotkey to open or focus the AI chat window.
    /// <para>
    /// NOTE: We parse <see cref="RimAssistantSettings.ChatHotkey"/> to a <see cref="UnityEngine.KeyCode"/>
    /// directly instead of using a <c>KeyBindingDef</c> to avoid DefOf load-order issues seen in iteration 2.
    /// </para>
    /// </summary>
    public class RimAssistant_GameComponent : GameComponent
    {
        private string _cachedHotkeyStr;
        private KeyCode _cachedKeyCode = KeyCode.None;

        public RimAssistant_GameComponent()
        {
        }

        public RimAssistant_GameComponent(Game game)
        {
        }

        public override void StartedNewGame()
        {
            base.StartedNewGame();
            MainThreadDispatcher.NotifyWorldTransition("new_game");
            ResetPerWorldToolState("new_game");
        }

        public override void LoadedGame()
        {
            base.LoadedGame();
            MainThreadDispatcher.NotifyWorldTransition("loaded_game");
            ResetPerWorldToolState("loaded_game");
        }

        private static void ResetPerWorldToolState(string reason)
        {
            AutonomousCoordinator.SetEnabled(false);
            AgentLoop.ResetAllSessions();

            var failed = PerWorldState.ResetAll();
            for (int i = 0; i < failed.Count; i++)
            {
                string name = failed[i];
                Log.Warning("[RimAssistant] per-world state reset failed in " + name);
            }
        }

        public override void GameComponentTick()
        {
            base.GameComponentTick();
            if (!AutonomousCoordinator.Enabled)
            {
                return;
            }

            bool hasMap = Find.CurrentMap != null;
            bool paused = Find.TickManager == null || Find.TickManager.Paused;
            int ticksGame = Find.TickManager != null ? Find.TickManager.TicksGame : 0;
            AutonomousCoordinator.OnMainThreadTick(hasMap, paused, ticksGame);
        }

        public override void GameComponentUpdate()
        {
            base.GameComponentUpdate();

            string hotkeyStr = RimAssistant_Mod.Settings?.ChatHotkey;
            if (hotkeyStr != _cachedHotkeyStr)
            {
                _cachedHotkeyStr = hotkeyStr;
                if (!string.IsNullOrWhiteSpace(hotkeyStr) && Enum.TryParse<KeyCode>(hotkeyStr.Trim(), true, out KeyCode parsed))
                {
                    _cachedKeyCode = parsed;
                }
                else
                {
                    _cachedKeyCode = KeyCode.None;
                }
            }

            if (_cachedKeyCode != KeyCode.None && Input.GetKeyDown(_cachedKeyCode))
            {
                Window_AIChat.OpenOrFocus();
            }
        }
    }
}
