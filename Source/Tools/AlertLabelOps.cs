using System;
using System.Collections.Generic;
using RimAssistant.Core;

namespace RimAssistant.Tools
{
    /// <summary>
    /// Pure BCL helper for alert text extraction, formatting, deduplication, and payload budgeting.
    ///
    /// Why Alert.Label is empty on fresh instances in RimWorld 1.6:
    /// In RimWorld 1.6, <c>RimWorld.Alert.Label</c> is implemented as:
    /// <code>
    /// public string Label
    /// {
    ///     get
    ///     {
    ///         if (!Active) return string.Empty;
    ///         return cachedLabel;
    ///     }
    /// }
    /// </code>
    /// Fresh instances instantiated via <c>Activator.CreateInstance</c> have <c>cachedActive = false</c>.
    /// The game updates <c>cachedActive</c> and <c>cachedLabel</c> only when <c>Alert.Recalculate()</c> is called:
    /// <code>
    /// public void Recalculate()
    /// {
    ///     AlertReport report = GetReport();
    ///     cachedActive = report.active;
    ///     if (report.active) cachedLabel = GetLabel();
    /// }
    /// </code>
    /// Because the tool inspects active alerts by calling <c>GetReport()</c> directly without invoking
    /// <c>Recalculate()</c>, <c>Alert.Label</c> always returns <c>string.Empty</c>. The actual label
    /// must be retrieved by calling the virtual method <c>GetLabel()</c> directly (with <c>Alert.Label</c>
    /// as fallback). Furthermore, <c>Alert.GetExplanation()</c> must be called strictly AFTER <c>GetReport()</c>,
    /// as alert subclasses populate target lists and counters (e.g. missingWarmClothesCount, anyHandlers)
    /// inside <c>GetReport()</c> or <c>CalculateTargets()</c>.
    /// </summary>
    public static class AlertLabelOps
    {
        public const int MaxAlertLabelChars = 120;
        public const int MaxAlertDescriptionChars = 400;

        public const int MaxResponsePayloadChars = 5200;
        public const int EnvelopeReserveChars = 400;
        public const int MaxAlertsPayloadChars = MaxResponsePayloadChars - EnvelopeReserveChars;

        public const string TruncationMarker = "...";
        public const string DuplicateDescriptionNote = "(duplicate explanation omitted)";

        /// <summary>
        /// Selects the first non-empty (after trim) text between <paramref name="first"/> and <paramref name="second"/>.
        /// Returns an empty string if both are null, empty, or whitespace. Null-safe.
        /// </summary>
        public static string PickText(string first, string second)
        {
            if (!string.IsNullOrEmpty(first))
            {
                string t1 = first.Trim();
                if (t1.Length > 0)
                {
                    return t1;
                }
            }

            if (!string.IsNullOrEmpty(second))
            {
                string t2 = second.Trim();
                if (t2.Length > 0)
                {
                    return t2;
                }
            }

            return string.Empty;
        }

        /// <summary>
        /// Clips text to at most <paramref name="maxChars"/> characters using <see cref="SafeTruncate.TruncateWithSuffix"/>.
        /// Null or empty input returns an empty string. <paramref name="maxChars"/> &lt;= 0 returns an empty string.
        /// Never splits surrogate pairs. Result length never exceeds <paramref name="maxChars"/>.
        /// </summary>
        public static string Clip(string text, int maxChars)
        {
            if (string.IsNullOrEmpty(text) || maxChars <= 0)
            {
                return string.Empty;
            }

            return SafeTruncate.TruncateWithSuffix(text, maxChars, TruncationMarker);
        }

        /// <summary>
        /// Strips exactly one trailing suffix consisting of ':' followed by one or more decimal digits
        /// (e.g. key:141 -> key).
        /// If there is no suffix, multiple colons, or characters after ':' are not all digits
        /// (e.g. key:12a, key:, key:1:2), returns the original string.
        /// Returns an empty string if <paramref name="alertKey"/> is null.
        /// </summary>
        public static string BaseKey(string alertKey)
        {
            if (string.IsNullOrEmpty(alertKey))
            {
                return string.Empty;
            }

            int firstColon = alertKey.IndexOf(':');
            if (firstColon < 0)
            {
                return alertKey;
            }

            int lastColon = alertKey.LastIndexOf(':');
            if (firstColon != lastColon)
            {
                return alertKey;
            }

            if (firstColon == alertKey.Length - 1)
            {
                return alertKey;
            }

            for (int i = firstColon + 1; i < alertKey.Length; i++)
            {
                char c = alertKey[i];
                if (c < '0' || c > '9')
                {
                    return alertKey;
                }
            }

            return alertKey.Substring(0, firstColon);
        }

        /// <summary>
        /// Performs an ordinal comparison of two alert keys, first by their <see cref="BaseKey"/>,
        /// and upon equality by the full key string.
        /// Provides a stable, deterministic grouping of alerts by type (e.g. grouping all pawn instances together).
        /// </summary>
        public static int CompareAlertKeys(string a, string b)
        {
            string baseA = BaseKey(a);
            string baseB = BaseKey(b);
            int cmp = string.Compare(baseA, baseB, StringComparison.Ordinal);
            if (cmp != 0)
            {
                return cmp;
            }

            return string.Compare(a ?? string.Empty, b ?? string.Empty, StringComparison.Ordinal);
        }

        /// <summary>
        /// Deduplicates alert explanation texts using an ordinal tracking set.
        /// Returns an empty string if <paramref name="description"/> is null or empty.
        /// If the trimmed description has already been emitted, returns <see cref="DuplicateDescriptionNote"/>.
        /// Otherwise adds it to <paramref name="emittedDescriptions"/> and returns the trimmed description.
        /// Null-safe when <paramref name="emittedDescriptions"/> is null.
        /// </summary>
        public static string DedupDescription(HashSet<string> emittedDescriptions, string description)
        {
            if (string.IsNullOrEmpty(description))
            {
                return string.Empty;
            }

            string trimmed = description.Trim();
            if (trimmed.Length == 0)
            {
                return string.Empty;
            }

            if (emittedDescriptions == null)
            {
                return trimmed;
            }

            if (emittedDescriptions.Contains(trimmed))
            {
                return DuplicateDescriptionNote;
            }

            emittedDescriptions.Add(trimmed);
            return trimmed;
        }
    }
}
