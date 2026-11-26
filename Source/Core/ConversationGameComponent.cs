using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Verse;

namespace RimAssistant.Core
{
    /// <summary>
    /// GameComponent responsible for persisting conversation threads and active conversation state
    /// into RimWorld save files via Scribe.
    /// </summary>
    public class ConversationGameComponent : GameComponent
    {
        public ConversationGameComponent()
        {
        }

        public ConversationGameComponent(Game game)
        {
        }

        public override void StartedNewGame()
        {
            base.StartedNewGame();
            ConversationStore.Reset();
            Log.Message("[RimAssistant] New game: conversations reset.");
        }

        public override void ExposeData()
        {
            base.ExposeData();

            List<string> convJsons = null;
            string activeId = null;

            if (Scribe.mode == LoadSaveMode.Saving)
            {
                // SnapshotAll deep-copies under the store lock: the agent loop may be
                // appending to live conversations concurrently (serialize-outside-lock
                // raced with List<T> mutation and could abort the save mid-ExposeData).
                var list = ConversationStore.SnapshotAll();
                convJsons = new List<string>(list.Count);
                foreach (var conv in list)
                {
                    convJsons.Add(JsonConvert.SerializeObject(conv));
                }
                activeId = ConversationStore.ActiveId;
            }

            Scribe_Collections.Look(ref convJsons, "conversations", LookMode.Value);
            Scribe_Values.Look(ref activeId, "activeConversationId");

            if (Scribe.mode == LoadSaveMode.LoadingVars)
            {
                var loadedConvs = new List<Conversation>();
                if (convJsons != null)
                {
                    foreach (string json in convJsons)
                    {
                        if (string.IsNullOrWhiteSpace(json))
                            continue;

                        try
                        {
                            var conv = JsonConvert.DeserializeObject<Conversation>(json);
                            if (conv != null && !string.IsNullOrEmpty(conv.Id))
                            {
                                loadedConvs.Add(conv);
                            }
                        }
                        catch (Exception ex)
                        {
                            Log.Warning($"[RimAssistant] Failed to deserialize conversation: {ex.Message}");
                        }
                    }
                }

                ConversationStore.Load(loadedConvs, activeId);
            }
        }
    }
}
