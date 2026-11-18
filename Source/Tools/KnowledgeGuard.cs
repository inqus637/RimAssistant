using System;
using System.Text.RegularExpressions;

namespace RimAssistant.Tools
{
    /// <summary>
    /// Pure BCL guard rejecting dangerous operations in knowledge notes.
    /// Knowledge base entries are advisory notes only, never executable commands.
    /// </summary>
    public static class KnowledgeGuard
    {
        private static readonly string[] ForbiddenMarkers = new[]
        {
            "dev_console",
            "dev console",
            "devconsole",
            "console",
            "load the save",
            "load the game",
            "load_game",
            "load game",
            "load_save",
            "load save",
            "quit the game",
            "quit_game",
            "quit game",
            "save the game",
            "save_game",
            "save game",
            "kill",
            "kills",
            "killed",
            "killing",
            // Russian built-in prompt is active — cover the same forbidden operations.
            "\u0443\u0431\u0438\u0442\u044c",
            "\u0443\u0431\u0435\u0439",
            "\u0443\u0431\u0438\u0439\u0441\u0442\u0432\u043e",
            "\u0443\u0431\u0438\u0439\u0441\u0442\u0432\u0430",
            "\u0443\u0431\u0438\u0439\u0441\u0442\u0432\u0443",
            "\u0443\u0431\u0438\u0439\u0441\u0442\u0432\u043e\u043c",
            "\u0443\u0431\u0438\u0439\u0441\u0442\u0432\u0435",
            "\u0443\u0431\u0438\u0439\u0441\u0442\u0432",
            "\u043a\u043e\u043d\u0441\u043e\u043b\u044c",
            "\u0437\u0430\u0433\u0440\u0443\u0437\u0438 \u0438\u0433\u0440\u0443",
            "\u0437\u0430\u0433\u0440\u0443\u0437\u0438\u0442\u0435 \u0438\u0433\u0440\u0443",
            "\u0437\u0430\u0433\u0440\u0443\u0437\u0438\u0442\u044c \u0438\u0433\u0440\u0443",
            "\u0437\u0430\u0433\u0440\u0443\u0437\u043a\u0430 \u0438\u0433\u0440\u044b",
            "\u0437\u0430\u0433\u0440\u0443\u0437\u0438\u0442\u044c \u0441\u0435\u0439\u0432",
            "\u0441\u043e\u0445\u0440\u0430\u043d\u0438 \u0438\u0433\u0440\u0443",
            "\u0441\u043e\u0445\u0440\u0430\u043d\u0438\u0442\u0435 \u0438\u0433\u0440\u0443",
            "\u0441\u043e\u0445\u0440\u0430\u043d\u0438\u0442\u044c \u0438\u0433\u0440\u0443",
            "\u0441\u043e\u0445\u0440\u0430\u043d\u0435\u043d\u0438\u0435 \u0438\u0433\u0440\u044b",
            "\u0441\u043e\u0445\u0440\u0430\u043d\u0438\u0442\u044c \u0441\u0435\u0439\u0432",
            "\u0432\u044b\u0439\u0434\u0438 \u0438\u0437 \u0438\u0433\u0440\u044b",
            "\u0432\u044b\u0439\u0434\u0438\u0442\u0435 \u0438\u0437 \u0438\u0433\u0440\u044b",
            "\u0432\u044b\u0439\u0442\u0438 \u0438\u0437 \u0438\u0433\u0440\u044b",
            "\u0432\u044b\u0445\u043e\u0434 \u0438\u0437 \u0438\u0433\u0440\u044b"
        };

        /// <summary>
        /// Validates text for forbidden command operations.
        /// Returns null if clean; otherwise returns an informative advisory message.
        /// </summary>
        public static string RejectForbiddenWords(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return null;
            }

            string lower = text.ToLowerInvariant();
            foreach (var marker in ForbiddenMarkers)
            {
                string pattern = @"\b" + Regex.Escape(marker) + @"\b";
                if (Regex.IsMatch(lower, pattern))
                {
                    return $"knowledge text contains forbidden operation '{marker}' — knowledge is advisory notes only, never commands";
                }
            }
            return null;
        }
    }
}
