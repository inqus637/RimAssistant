using RimWorld;

namespace RimAssistant.UI
{
    /// <summary>
    /// Worker for the RimAssistant bottom-bar main button.
    /// Overrides <see cref="Activate"/> directly to open or focus the AI chat window,
    /// avoiding tab-window lifecycle expectations and null-reference issues.
    /// </summary>
    public class MainButtonWorker_AiChat : MainButtonWorker
    {
        public MainButtonWorker_AiChat()
        {
        }

        public override bool Visible => true;

        public override void Activate()
        {
            Window_AIChat.OpenOrFocus();
        }
    }
}
