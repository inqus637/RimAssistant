using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using RimAssistant.Core;

namespace RimAssistant.UI
{
    public enum ChatBlockKind
    {
        Paragraph = 0,
        Heading = 1,
        ListItem = 2,
        Table = 3,
        CodeBlock = 4,
        Divider = 5
    }

    public sealed class ChatRenderBlock
    {
        public ChatBlockKind Kind { get; set; }
        public int Level { get; set; }
        public int Indent { get; set; }
        public string Marker { get; set; }
        public string RichText { get; set; }
        public string PlainText { get; set; }
        public string Language { get; set; }
        public bool HasHeader { get; set; }
        public List<string[]> TableRows { get; set; }
        public List<string[]> RichTableRows { get; set; }
    }

    /// <summary>
    /// Pure BCL Markdown-to-IMGUI block parser and clipboard text formatter for the chat UI.
    /// Converts headings, tables, dividers, lists, fenced code blocks, and inline spans
    /// into structured blocks and balanced Unity RichText strings.
    /// </summary>
    public static class ChatMarkdownOps
    {
        private static readonly Regex TableSeparatorRegex =
            new Regex(@"^\s*\|?(\s*:?-{2,}:?\s*\|)+\s*:?-{2,}:?\s*\|?\s*$", RegexOptions.Compiled);

        private static readonly Regex NumberedListRegex =
            new Regex(@"^(\s*)(\d+[\.\)])\s+(.*)$", RegexOptions.Compiled);

        private static readonly Regex BulletListRegex =
            new Regex(@"^(\s*)[-\*•]\s+(.*)$", RegexOptions.Compiled);

        private static readonly Regex HeadingRegex =
            new Regex(@"^(#{1,4})\s+(.*)$", RegexOptions.Compiled);

        private static readonly Regex DividerRegex =
            new Regex(@"^\s*([-*_])\1{2,}\s*$", RegexOptions.Compiled);

        public static List<ChatRenderBlock> ParseBlocks(string markdown)
        {
            var blocks = new List<ChatRenderBlock>();
            if (string.IsNullOrEmpty(markdown))
                return blocks;

            string normalized = markdown.Replace("\r\n", "\n").Replace("\r", "\n");
            string[] lines = normalized.Split('\n');
            int i = 0;

            while (i < lines.Length)
            {
                string line = lines[i];
                string trimmed = line.Trim();

                if (trimmed.Length == 0)
                {
                    i++;
                    continue;
                }

                // 1. Fenced code block
                if (trimmed.StartsWith("```", StringComparison.Ordinal))
                {
                    string lang = trimmed.Substring(3).Trim();
                    var codeSb = new StringBuilder();
                    i++;
                    while (i < lines.Length && !lines[i].Trim().StartsWith("```", StringComparison.Ordinal))
                    {
                        if (codeSb.Length > 0)
                            codeSb.Append('\n');
                        codeSb.Append(lines[i]);
                        i++;
                    }
                    if (i < lines.Length && lines[i].Trim().StartsWith("```", StringComparison.Ordinal))
                        i++;

                    string codeText = codeSb.ToString();
                    blocks.Add(new ChatRenderBlock
                    {
                        Kind = ChatBlockKind.CodeBlock,
                        Language = lang,
                        PlainText = codeText,
                        RichText = codeText
                    });
                    continue;
                }

                // 2. Horizontal divider (---, ***, ___)
                if (DividerRegex.IsMatch(trimmed))
                {
                    blocks.Add(new ChatRenderBlock { Kind = ChatBlockKind.Divider });
                    i++;
                    continue;
                }

                // 3. Heading (#, ##, ###, ####)
                Match headingMatch = HeadingRegex.Match(trimmed);
                if (headingMatch.Success)
                {
                    string text = headingMatch.Groups[2].Value.Trim();
                    blocks.Add(new ChatRenderBlock
                    {
                        Kind = ChatBlockKind.Heading,
                        Level = headingMatch.Groups[1].Value.Length,
                        PlainText = text,
                        RichText = "<b>" + FormatInlineToUnityRichText(text) + "</b>"
                    });
                    i++;
                    continue;
                }

                // 4. Markdown table (2+ consecutive pipe lines, or 1 pipe line followed by separator)
                if (LooksLikeTableRow(trimmed) && i + 1 < lines.Length && (IsTableSeparator(lines[i + 1]) || LooksLikeTableRow(lines[i + 1].Trim())))
                {
                    var plainRows = new List<string[]>();
                    var richRows = new List<string[]>();
                    bool hasHeader = false;
                    int maxCols = 0;

                    while (i < lines.Length && (LooksLikeTableRow(lines[i].Trim()) || IsTableSeparator(lines[i])))
                    {
                        if (IsTableSeparator(lines[i]))
                        {
                            if (plainRows.Count == 1)
                                hasHeader = true;
                            i++;
                            continue;
                        }

                        string[] cells = SplitTableRow(lines[i]);
                        maxCols = Math.Max(maxCols, cells.Length);
                        plainRows.Add(cells);

                        var richCells = new string[cells.Length];
                        for (int c = 0; c < cells.Length; c++)
                        {
                            string formatted = FormatInlineToUnityRichText(cells[c]);
                            richCells[c] = (hasHeader && plainRows.Count == 1)
                                ? formatted
                                : formatted;
                        }
                        richRows.Add(richCells);
                        i++;
                    }

                    if (maxCols > 0 && plainRows.Count > 0)
                    {
                        for (int r = 0; r < plainRows.Count; r++)
                        {
                            string[] row = plainRows[r];
                            if (row.Length < maxCols)
                            {
                                Array.Resize(ref row, maxCols);
                                string[] resizedRich = new string[maxCols];
                                Array.Copy(richRows[r], resizedRich, richRows[r].Length);
                                for (int c = 0; c < maxCols; c++)
                                {
                                    row[c] = row[c] ?? string.Empty;
                                    resizedRich[c] = resizedRich[c] ?? string.Empty;
                                }
                                plainRows[r] = row;
                                richRows[r] = resizedRich;
                            }

                            if (hasHeader && r == 0)
                            {
                                for (int c = 0; c < maxCols; c++)
                                {
                                    richRows[0][c] = "<b>" + richRows[0][c] + "</b>";
                                }
                            }
                        }

                        blocks.Add(new ChatRenderBlock
                        {
                            Kind = ChatBlockKind.Table,
                            HasHeader = hasHeader,
                            TableRows = plainRows,
                            RichTableRows = richRows
                        });
                        continue;
                    }
                }

                // 5. Bullet or numbered list item
                Match bulletMatch = BulletListRegex.Match(line);
                if (bulletMatch.Success)
                {
                    int indent = bulletMatch.Groups[1].Value.Length / 2;
                    string itemText = bulletMatch.Groups[2].Value.Trim();
                    blocks.Add(new ChatRenderBlock
                    {
                        Kind = ChatBlockKind.ListItem,
                        Indent = indent,
                        Marker = "•",
                        PlainText = itemText,
                        RichText = FormatInlineToUnityRichText(itemText)
                    });
                    i++;
                    continue;
                }

                Match numMatch = NumberedListRegex.Match(line);
                if (numMatch.Success)
                {
                    int indent = numMatch.Groups[1].Value.Length / 2;
                    string marker = numMatch.Groups[2].Value;
                    string itemText = numMatch.Groups[3].Value.Trim();
                    blocks.Add(new ChatRenderBlock
                    {
                        Kind = ChatBlockKind.ListItem,
                        Indent = indent,
                        Marker = marker,
                        PlainText = itemText,
                        RichText = FormatInlineToUnityRichText(itemText)
                    });
                    i++;
                    continue;
                }

                // 6. Paragraph (collect contiguous plain lines)
                var paraSb = new StringBuilder();
                while (i < lines.Length)
                {
                    string cur = lines[i];
                    string curTrim = cur.Trim();
                    if (curTrim.Length == 0
                        || curTrim.StartsWith("```", StringComparison.Ordinal)
                        || DividerRegex.IsMatch(curTrim)
                        || HeadingRegex.IsMatch(curTrim)
                        || BulletListRegex.IsMatch(cur)
                        || NumberedListRegex.IsMatch(cur)
                        || (LooksLikeTableRow(curTrim) && i + 1 < lines.Length && (IsTableSeparator(lines[i + 1]) || LooksLikeTableRow(lines[i + 1].Trim()))))
                    {
                        break;
                    }

                    if (paraSb.Length > 0)
                        paraSb.Append('\n');
                    paraSb.Append(curTrim);
                    i++;
                }

                string paraText = paraSb.ToString();
                blocks.Add(new ChatRenderBlock
                {
                    Kind = ChatBlockKind.Paragraph,
                    PlainText = paraText,
                    RichText = FormatInlineToUnityRichText(paraText)
                });
            }

            return blocks;
        }

        /// <summary>
        /// Converts inline Markdown (**bold**, __bold__, *italic*, `code`) into balanced Unity RichText tags.
        /// </summary>
        public static string FormatInlineToUnityRichText(string text)
        {
            if (string.IsNullOrEmpty(text))
                return string.Empty;

            var sb = new StringBuilder(text.Length + 24);
            int i = 0;
            int n = text.Length;

            while (i < n)
            {
                // Inline code: `...`
                if (text[i] == '`')
                {
                    int close = text.IndexOf('`', i + 1);
                    if (close > i + 1 && text.IndexOf('\n', i + 1, close - i - 1) == -1)
                    {
                        sb.Append("<color=#8CD6FF>");
                        sb.Append(text, i + 1, close - i - 1);
                        sb.Append("</color>");
                        i = close + 1;
                        continue;
                    }
                }

                // Bold: **...** or __...__
                if (i + 1 < n && ((text[i] == '*' && text[i + 1] == '*') || (text[i] == '_' && text[i + 1] == '_')))
                {
                    string marker = text.Substring(i, 2);
                    int close = text.IndexOf(marker, i + 2, StringComparison.Ordinal);
                    if (close > i + 2)
                    {
                        sb.Append("<b>");
                        sb.Append(FormatInlineToUnityRichText(text.Substring(i + 2, close - i - 2)));
                        sb.Append("</b>");
                        i = close + 2;
                        continue;
                    }
                }

                // Italic: *...* (require non-space after opening * and before closing *)
                if (text[i] == '*' && i + 1 < n && !char.IsWhiteSpace(text[i + 1]))
                {
                    int close = text.IndexOf('*', i + 1);
                    if (close > i + 1 && !char.IsWhiteSpace(text[close - 1])
                        && text.IndexOf('\n', i + 1, close - i - 1) == -1)
                    {
                        sb.Append("<i>");
                        sb.Append(text, i + 1, close - i - 1);
                        sb.Append("</i>");
                        i = close + 1;
                        continue;
                    }
                }

                sb.Append(text[i]);
                i++;
            }

            return sb.ToString();
        }

        public static string FormatEntryForCopy(ChatEntry entry)
        {
            if (entry == null)
                return string.Empty;

            string role = entry.Role?.ToLowerInvariant() ?? string.Empty;
            if (role == "tool")
            {
                return $"[tool: {entry.Tool} | {entry.Status}]\n{entry.Content ?? string.Empty}".Trim();
            }

            return entry.Content ?? string.Empty;
        }

        public static string FormatConversationForCopy(IEnumerable<ChatEntry> entries)
        {
            if (entries == null)
                return string.Empty;

            var sb = new StringBuilder();
            foreach (ChatEntry e in entries)
            {
                if (e == null)
                    continue;

                string role = e.Role?.ToLowerInvariant() ?? "system";
                if (role == "tool")
                    continue;

                if (sb.Length > 0)
                    sb.AppendLine().AppendLine();

                string label = role == "user" ? "You" : role == "assistant" ? "RimAssistant" : (e.Role ?? "system");
                sb.Append(label).AppendLine(":");
                sb.Append(e.Content ?? string.Empty);
            }

            return sb.ToString();
        }

        public static string FormatSingleLinePreview(string text, int maxChars = 110)
        {
            if (string.IsNullOrEmpty(text))
                return string.Empty;

            string oneLine = text.Replace("\r", " ").Replace("\n", " ").Trim();
            if (oneLine.Length <= maxChars)
                return oneLine;

            return oneLine.Substring(0, Math.Max(1, maxChars - 1)) + "…";
        }

        private static bool LooksLikeTableRow(string trimmed)
        {
            if (trimmed.Length < 2)
                return false;

            int pipeCount = 0;
            for (int i = 0; i < trimmed.Length; i++)
            {
                if (trimmed[i] == '|')
                    pipeCount++;
            }

            return trimmed.StartsWith("|", StringComparison.Ordinal) ? pipeCount >= 2 : pipeCount >= 2;
        }

        private static bool IsTableSeparator(string line)
        {
            return !string.IsNullOrEmpty(line) && TableSeparatorRegex.IsMatch(line);
        }

        private static string[] SplitTableRow(string line)
        {
            string trimmed = line.Trim();
            if (trimmed.StartsWith("|", StringComparison.Ordinal))
                trimmed = trimmed.Substring(1);
            if (trimmed.EndsWith("|", StringComparison.Ordinal))
                trimmed = trimmed.Substring(0, trimmed.Length - 1);

            string[] raw = trimmed.Split('|');
            for (int i = 0; i < raw.Length; i++)
            {
                raw[i] = raw[i].Trim();
            }
            return raw;
        }
    }
}
