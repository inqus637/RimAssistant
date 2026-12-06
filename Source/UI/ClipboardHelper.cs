using System;

namespace RimAssistant.UI
{
    public enum ClipboardShortcut
    {
        None = 0,
        Copy = 1,
        Paste = 2,
        Cut = 3,
        SelectAll = 4
    }

    /// <summary>
    /// Pure BCL text manipulation helper for clipboard copy, cut, paste, and layout-aware shortcuts.
    /// Free of UnityEngine dependencies to allow linking into unit test projects.
    /// </summary>
    public static partial class ClipboardHelper
    {
        public static string NormalizeLineEndings(string text)
        {
            return string.IsNullOrEmpty(text)
                ? string.Empty
                : text.Replace("\r\n", "\n").Replace("\r", "\n");
        }

        /// <summary>
        /// Resolves a keydown event to a clipboard/selection shortcut, supporting Latin and Cyrillic layouts
        /// (Latin Ctrl+V/C/X/A plus the Cyrillic-layout equivalents of the same keys) as well as Shift+Insert.
        /// Pure BCL helper without UnityEngine dependency.
        /// </summary>
        public static ClipboardShortcut ResolveShortcut(bool ctrlDown, bool shiftDown, string keyName, char character)
        {
            if (shiftDown && !ctrlDown && string.Equals(keyName, "Insert", StringComparison.Ordinal))
                return ClipboardShortcut.Paste;

            if (shiftDown && !ctrlDown && string.Equals(keyName, "Delete", StringComparison.Ordinal))
                return ClipboardShortcut.Cut;

            if (ctrlDown && string.Equals(keyName, "Insert", StringComparison.Ordinal))
                return ClipboardShortcut.Copy;

            if (!ctrlDown)
                return ClipboardShortcut.None;

            if (string.Equals(keyName, "V", StringComparison.OrdinalIgnoreCase)
                || character == '\u0016'
                || character == 'v' || character == 'V'
                || character == '\u043c' || character == '\u041c')
            {
                return ClipboardShortcut.Paste;
            }

            if (string.Equals(keyName, "C", StringComparison.OrdinalIgnoreCase)
                || character == '\u0003'
                || character == 'c' || character == 'C'
                || character == '\u0441' || character == '\u0421')
            {
                return ClipboardShortcut.Copy;
            }

            if (string.Equals(keyName, "X", StringComparison.OrdinalIgnoreCase)
                || character == '\u0018'
                || character == 'x' || character == 'X'
                || character == '\u0447' || character == '\u0427')
            {
                return ClipboardShortcut.Cut;
            }

            if (string.Equals(keyName, "A", StringComparison.OrdinalIgnoreCase)
                || character == '\u0001'
                || character == 'a' || character == 'A'
                || character == '\u0444' || character == '\u0424')
            {
                return ClipboardShortcut.SelectAll;
            }

            return ClipboardShortcut.None;
        }

        /// <summary>
        /// Applies paste content into text replacing the selection range [selStart, selEnd].
        /// Normalizes \r\n and \r in paste into \n.
        /// Clamps selStart and selEnd to [0, text.Length] and ensures selStart &lt;= selEnd.
        /// Returns updated text and new caret position (selStart + paste.Length).
        /// Null inputs are treated as empty strings.
        /// </summary>
        public static (string Text, int Caret) ApplyPaste(string text, int selStart, int selEnd, string paste)
        {
            if (text == null)
                text = string.Empty;

            if (paste == null)
                paste = string.Empty;
            else
                paste = paste.Replace("\r\n", "\n").Replace("\r", "\n");

            int len = text.Length;
            int s0 = Math.Max(0, Math.Min(selStart, len));
            int s1 = Math.Max(0, Math.Min(selEnd, len));
            if (s0 > s1)
            {
                int tmp = s0;
                s0 = s1;
                s1 = tmp;
            }

            string resultText = text.Substring(0, s0) + paste + text.Substring(s1);
            int caret = s0 + paste.Length;
            return (resultText, caret);
        }

        /// <summary>
        /// Applies copy or cut to text.
        /// With selection (selStart != selEnd):
        ///   Copied = selected text;
        ///   if cut: Text without selection, Caret = selStart;
        ///   if not cut: Text unchanged, Caret = selStart.
        /// Without selection (selStart == selEnd):
        ///   if not cut (Copy): Copied = entire line (substring between \n boundaries) containing caret, Text and Caret unchanged;
        ///   if cut (Cut): no-op: Copied = "", Text unchanged, Caret = selStart.
        /// Null text is treated as empty string.
        /// </summary>
        public static (string Copied, string Text, int Caret) ApplyCopyCut(string text, int selStart, int selEnd, bool cut)
        {
            if (text == null)
                text = string.Empty;

            int len = text.Length;
            int s0 = Math.Max(0, Math.Min(selStart, len));
            int s1 = Math.Max(0, Math.Min(selEnd, len));
            if (s0 > s1)
            {
                int tmp = s0;
                s0 = s1;
                s1 = tmp;
            }

            if (s0 != s1)
            {
                string copied = text.Substring(s0, s1 - s0);
                if (cut)
                {
                    string newText = text.Substring(0, s0) + text.Substring(s1);
                    return (copied, newText, s0);
                }
                else
                {
                    return (copied, text, s0);
                }
            }

            // Without selection (s0 == s1)
            if (cut)
            {
                // No-op for cut without selection
                return (string.Empty, text, s0);
            }

            // Copy without selection: entire line containing caret (substring between \n boundaries)
            int lineStart = 0;
            if (s0 > 0 && len > 0)
            {
                int prevN = text.LastIndexOf('\n', Math.Min(s0 - 1, len - 1));
                lineStart = (prevN == -1) ? 0 : prevN + 1;
            }

            int nextN = (s0 < len) ? text.IndexOf('\n', s0) : -1;
            int lineEnd = (nextN == -1) ? len : nextN;
            if (lineEnd < lineStart)
                lineEnd = lineStart;

            string line = text.Substring(lineStart, lineEnd - lineStart);
            return (line, text, s0);
        }
    }
}
