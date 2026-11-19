using System;

namespace RimAssistant.Core
{
    /// <summary>
    /// Pure BCL validation and mutation helper for per-conversation agent working notes.
    /// Notes stay bounded within <see cref="MaxNotesChars"/> so they remain compact in Block 4
    /// across infinite autonomous cycles and survive history compaction.
    /// </summary>
    public static class WorkingNotesOps
    {
        public const int MaxNotesChars = 1200;

        public static bool TryApply(
            string currentNotes,
            string action,
            string text,
            out string updatedNotes,
            out string error)
        {
            updatedNotes = currentNotes ?? string.Empty;
            error = null;

            if (string.IsNullOrWhiteSpace(action))
            {
                error = "action is required; allowed: set, append, clear";
                return false;
            }

            string mode = action.Trim().ToLowerInvariant();
            switch (mode)
            {
                case "clear":
                    updatedNotes = string.Empty;
                    return true;

                case "set":
                {
                    string normalized = Normalize(text);
                    if (string.IsNullOrEmpty(normalized))
                    {
                        error = "text is required for action='set'";
                        return false;
                    }

                    if (normalized.Length > MaxNotesChars)
                    {
                        error = $"notes length ({normalized.Length}) exceeds limit of {MaxNotesChars} chars; condense your notes";
                        return false;
                    }

                    updatedNotes = normalized;
                    return true;
                }

                case "append":
                {
                    string addition = Normalize(text);
                    if (string.IsNullOrEmpty(addition))
                    {
                        error = "text is required for action='append'";
                        return false;
                    }

                    string existing = Normalize(currentNotes);
                    string candidate = string.IsNullOrEmpty(existing)
                        ? addition
                        : existing + "\n" + addition;

                    if (candidate.Length > MaxNotesChars)
                    {
                        error = $"notes would reach {candidate.Length}/{MaxNotesChars} chars; rewrite concisely using action='set'";
                        return false;
                    }

                    updatedNotes = candidate;
                    return true;
                }

                default:
                    error = $"unknown action '{action}'; allowed: set, append, clear";
                    return false;
            }
        }

        private static string Normalize(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return string.Empty;
            }

            return value.Replace("\r\n", "\n").Trim();
        }
    }
}
