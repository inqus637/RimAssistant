using System.Collections.Generic;
using RimAssistant.Core;
using RimAssistant.UI;
using Xunit;

namespace RimAssistant.Tests
{
    public class ChatMarkdownOpsTests
    {
        [Fact]
        public void ParseBlocks_ParsesTableHeadingDividerListAndParagraph()
        {
            string md =
                "| Action | Result |\n" +
                "|----------|-----------|\n" +
                "| Stockpile | `zone_id=0`, 113 cells |\n" +
                "| Chopping | 4 trees |\n" +
                "\n" +
                "---\n" +
                "\n" +
                "## What to do next:\n" +
                "\n" +
                "1. **Wait** — colonists will start sowing\n" +
                "- Hunting is not *yet* needed\n";

            List<ChatRenderBlock> blocks = ChatMarkdownOps.ParseBlocks(md);

            Assert.Contains(blocks, b => b.Kind == ChatBlockKind.Table
                && b.HasHeader
                && b.TableRows.Count == 3
                && b.TableRows[0][0] == "Action"
                && b.RichTableRows[1][1].Contains("<color=#8CD6FF>zone_id=0</color>"));

            Assert.Contains(blocks, b => b.Kind == ChatBlockKind.Divider);
            Assert.Contains(blocks, b => b.Kind == ChatBlockKind.Heading && b.Level == 2 && b.RichText.StartsWith("<b>"));
            Assert.Contains(blocks, b => b.Kind == ChatBlockKind.ListItem && b.Marker == "1." && b.RichText.Contains("<b>Wait</b>"));
            Assert.Contains(blocks, b => b.Kind == ChatBlockKind.ListItem && b.Marker == "•" && b.RichText.Contains("<i>yet</i>"));
        }

        [Fact]
        public void ParseBlocks_ParsesFencedCodeBlock()
        {
            string md = "Example:\n```json\n{\"zone_id\": 0}\n```\nDone.";
            List<ChatRenderBlock> blocks = ChatMarkdownOps.ParseBlocks(md);

            Assert.Equal(3, blocks.Count);
            Assert.Equal(ChatBlockKind.Paragraph, blocks[0].Kind);
            Assert.Equal(ChatBlockKind.CodeBlock, blocks[1].Kind);
            Assert.Equal("json", blocks[1].Language);
            Assert.Equal("{\"zone_id\": 0}", blocks[1].PlainText);
            Assert.Equal(ChatBlockKind.Paragraph, blocks[2].Kind);
        }

        [Fact]
        public void FormatInlineToUnityRichText_UnclosedMarkersStaySafe()
        {
            string raw = "plain *text and `code without closing and **bold";
            string formatted = ChatMarkdownOps.FormatInlineToUnityRichText(raw);

            Assert.Equal(raw, formatted);
        }

        [Fact]
        public void FormatConversationForCopy_SkipsToolNoiseAndIncludesUserAndAssistant()
        {
            var entries = new List<ChatEntry>
            {
                new ChatEntry { Role = "user", Content = "Check the stockpile" },
                new ChatEntry { Role = "tool", Tool = "get_zones", Status = "ok", Content = "{}" },
                new ChatEntry { Role = "assistant", Content = "Stockpile ready" }
            };

            string copied = ChatMarkdownOps.FormatConversationForCopy(entries);
            Assert.Contains("You:\nCheck the stockpile", copied);
            Assert.Contains("RimAssistant:\nStockpile ready", copied);
            Assert.DoesNotContain("get_zones", copied);
        }
    }
}
