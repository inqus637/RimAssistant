using System;

namespace RimAssistant.Core
{
    /// <summary>
    /// Pure BCL helper for UTF-16 surrogate-safe text truncation.
    /// Ensures that surrogate pairs are never split, preventing dangling high/low surrogates
    /// and Unicode replacement characters (U+FFFD).
    /// </summary>
    public static class SafeTruncate
    {
        /// <summary>
        /// Truncates text to at most <paramref name="maxChars"/> UTF-16 code units,
        /// never splitting a surrogate pair or leaving a dangling surrogate.
        /// If the cut position falls between a high and low surrogate, the boundary shifts back by 1 character.
        /// </summary>
        /// <param name="text">The source string to truncate.</param>
        /// <param name="maxChars">Maximum allowed character count.</param>
        /// <returns>Truncated string without dangling surrogates.</returns>
        public static string Cut(string text, int maxChars)
        {
            if (string.IsNullOrEmpty(text) || maxChars <= 0)
                return string.Empty;

            if (text.Length <= maxChars)
                return text;

            int cutLen = maxChars;

            // If the character immediately preceding the cutoff is a high surrogate,
            // its corresponding low surrogate would be excluded, splitting the pair.
            if (char.IsHighSurrogate(text[cutLen - 1]))
            {
                cutLen--;
            }
            // If the character preceding cutoff is a low surrogate but not preceded by a high surrogate,
            // it is an orphaned low surrogate.
            else if (char.IsLowSurrogate(text[cutLen - 1]))
            {
                if (cutLen < 2 || !char.IsHighSurrogate(text[cutLen - 2]))
                {
                    cutLen--;
                }
            }

            if (cutLen <= 0)
                return string.Empty;

            return text.Substring(0, cutLen);
        }

        /// <summary>
        /// Truncates text so that the total result length (including suffix) does not exceed <paramref name="maxChars"/>.
        /// Suffix is preserved intact. If <paramref name="maxChars"/> is less than suffix length,
        /// returns <see cref="Cut(string, int)"/>.
        /// </summary>
        /// <param name="text">The source string to truncate.</param>
        /// <param name="maxChars">Maximum allowed character count for the combined string.</param>
        /// <param name="suffix">The suffix to append (defaults to "...").</param>
        /// <returns>Truncated string with suffix, guaranteed not to exceed maxChars.</returns>
        public static string TruncateWithSuffix(string text, int maxChars, string suffix = "...")
        {
            if (string.IsNullOrEmpty(text) || maxChars <= 0)
                return string.Empty;

            if (text.Length <= maxChars)
                return text;

            if (suffix == null)
                suffix = string.Empty;

            if (maxChars < suffix.Length)
            {
                return Cut(text, maxChars);
            }

            int maxBodyChars = maxChars - suffix.Length;
            string body = Cut(text, maxBodyChars);
            return body + suffix;
        }
    }
}
