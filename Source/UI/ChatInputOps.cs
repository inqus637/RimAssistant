using System;

namespace RimAssistant.UI
{
    /// <summary>
    /// Pure BCL helper methods for chat window input handling and busy banner state.
    /// Free of UnityEngine and Verse dependencies to allow direct testing.
    /// </summary>
    public static class ChatInputOps
    {
        /// <summary>
        /// Determines whether a KeyDown event should trigger message sending.
        /// Enter (without Shift) triggers send when not renaming.
        /// Shift+Enter preserves multiline editing and does not trigger send.
        /// Any key while renaming does not trigger chat sending.
        /// Non-Enter keys do not trigger send.
        /// </summary>
        public static bool ShouldSendOnKeyDown(bool isEnterOrKeypadEnter, bool shiftDown, bool renaming)
        {
            if (renaming)
                return false;

            if (!isEnterOrKeypadEnter)
                return false;

            if (shiftDown)
                return false;

            return true;
        }

        /// <summary>
        /// Determines whether the "Agent busy" banner should be displayed.
        /// The banner is displayed only if it was requested AND the agent is currently busy.
        /// Once the agent becomes idle, the banner automatically drops.
        /// </summary>
        public static bool ShouldShowBusyBanner(bool bannerRequested, bool agentBusy)
        {
            return bannerRequested && agentBusy;
        }
    }
}
