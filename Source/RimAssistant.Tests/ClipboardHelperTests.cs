using RimAssistant.UI;
using Xunit;

namespace RimAssistant.Tests
{
    public class ClipboardHelperTests
    {
        [Fact]
        public void ApplyPaste_EmptySelection_InsertsAtCaretPosition()
        {
            string original = "hello world";
            var result = ClipboardHelper.ApplyPaste(original, 5, 5, " brave");

            Assert.Equal("hello brave world", result.Text);
            Assert.Equal(11, result.Caret);
        }

        [Fact]
        public void ApplyPaste_WithSelection_ReplacesSelectedRange()
        {
            string original = "hello world";
            var result = ClipboardHelper.ApplyPaste(original, 0, 5, "hi");

            Assert.Equal("hi world", result.Text);
            Assert.Equal(2, result.Caret);
        }

        [Fact]
        public void ApplyPaste_SelectionInMiddle_ReplacesOnlyRange()
        {
            string original = "the quick brown fox";
            var result = ClipboardHelper.ApplyPaste(original, 4, 9, "slow");

            Assert.Equal("the slow brown fox", result.Text);
            Assert.Equal(8, result.Caret);
        }

        [Fact]
        public void ApplyPaste_MultilinePaste_PreservesNewlines()
        {
            string original = "prefix-";
            var result = ClipboardHelper.ApplyPaste(original, 7, 7, "line1\nline2\nline3");

            Assert.Equal("prefix-line1\nline2\nline3", result.Text);
            Assert.Equal(7 + "line1\nline2\nline3".Length, result.Caret);
        }

        [Fact]
        public void ApplyPaste_NormalizesCrLfAndSingleCr_ToLf()
        {
            string paste = "alpha\r\nbeta\rgamma\ndelta";
            var result = ClipboardHelper.ApplyPaste("", 0, 0, paste);

            Assert.Equal("alpha\nbeta\ngamma\ndelta", result.Text);
            Assert.Equal("alpha\nbeta\ngamma\ndelta".Length, result.Caret);
        }

        [Fact]
        public void ApplyPaste_ClampsOutOfBounds_SafelyHandlesNegativeAndExceedingIndices()
        {
            string text = "abcd";
            // Negative start clamped to 0, end clamped to 4
            var result1 = ClipboardHelper.ApplyPaste(text, -5, 100, "123");
            Assert.Equal("123", result1.Text);
            Assert.Equal(3, result1.Caret);

            // Reversed selection: selStart > selEnd -> normalized to [1, 3]
            var result2 = ClipboardHelper.ApplyPaste(text, 3, 1, "X");
            Assert.Equal("aXd", result2.Text);
            Assert.Equal(2, result2.Caret);
        }

        [Fact]
        public void ApplyPaste_NullInputs_TreatedAsEmpty()
        {
            var res1 = ClipboardHelper.ApplyPaste(null, 0, 0, null);
            Assert.Equal("", res1.Text);
            Assert.Equal(0, res1.Caret);

            var res2 = ClipboardHelper.ApplyPaste(null, 5, 10, "hello");
            Assert.Equal("hello", res2.Text);
            Assert.Equal(5, res2.Caret);

            var res3 = ClipboardHelper.ApplyPaste("sample", 1, 3, null);
            Assert.Equal("sple", res3.Text);
            Assert.Equal(1, res3.Caret);
        }

        [Fact]
        public void ApplyCopyCut_CopyWithSelection_ReturnsSelectedText_DoesNotModifyOriginal()
        {
            string original = "hello world";
            var result = ClipboardHelper.ApplyCopyCut(original, 0, 5, cut: false);

            Assert.Equal("hello", result.Copied);
            Assert.Equal("hello world", result.Text);
            Assert.Equal(0, result.Caret);
        }

        [Fact]
        public void ApplyCopyCut_CopyWithoutSelection_SingleLine_ReturnsEntireLine()
        {
            string original = "single line text";
            var result = ClipboardHelper.ApplyCopyCut(original, 7, 7, cut: false);

            Assert.Equal("single line text", result.Copied);
            Assert.Equal("single line text", result.Text);
            Assert.Equal(7, result.Caret);
        }

        [Fact]
        public void ApplyCopyCut_CopyWithoutSelection_Multiline_ReturnsLineContainingCaret()
        {
            string original = "line1\nline2 is here\nline3";
            // Caret in line2
            int caretLine2 = "line1\nli".Length;
            var result = ClipboardHelper.ApplyCopyCut(original, caretLine2, caretLine2, cut: false);

            Assert.Equal("line2 is here", result.Copied);
            Assert.Equal(original, result.Text);
            Assert.Equal(caretLine2, result.Caret);

            // Caret in line1
            var resLine1 = ClipboardHelper.ApplyCopyCut(original, 2, 2, cut: false);
            Assert.Equal("line1", resLine1.Copied);
            Assert.Equal(original, resLine1.Text);
            Assert.Equal(2, resLine1.Caret);

            // Caret in line3
            int caretLine3 = "line1\nline2 is here\nli".Length;
            var resLine3 = ClipboardHelper.ApplyCopyCut(original, caretLine3, caretLine3, cut: false);
            Assert.Equal("line3", resLine3.Copied);
            Assert.Equal(original, resLine3.Text);
            Assert.Equal(caretLine3, resLine3.Caret);
        }

        [Fact]
        public void ApplyCopyCut_CutWithSelection_RemovesSelection_SetsCaretToStart()
        {
            string original = "hello world";
            var result = ClipboardHelper.ApplyCopyCut(original, 0, 6, cut: true);

            Assert.Equal("hello ", result.Copied);
            Assert.Equal("world", result.Text);
            Assert.Equal(0, result.Caret);
        }

        [Fact]
        public void ApplyCopyCut_CutWithSelection_InMiddle_RemovesMiddleRange()
        {
            string original = "the quick brown fox";
            var result = ClipboardHelper.ApplyCopyCut(original, 4, 10, cut: true);

            Assert.Equal("quick ", result.Copied);
            Assert.Equal("the brown fox", result.Text);
            Assert.Equal(4, result.Caret);
        }

        [Fact]
        public void ApplyCopyCut_CutWithoutSelection_IsNoOp()
        {
            string original = "hello world";
            var result = ClipboardHelper.ApplyCopyCut(original, 5, 5, cut: true);

            Assert.Equal("", result.Copied);
            Assert.Equal("hello world", result.Text);
            Assert.Equal(5, result.Caret);
        }

        [Fact]
        public void ApplyCopyCut_NullInputs_TreatedAsEmpty()
        {
            var res1 = ClipboardHelper.ApplyCopyCut(null, 0, 0, cut: false);
            Assert.Equal("", res1.Copied);
            Assert.Equal("", res1.Text);
            Assert.Equal(0, res1.Caret);

            var res2 = ClipboardHelper.ApplyCopyCut(null, 5, 10, cut: true);
            Assert.Equal("", res2.Copied);
            Assert.Equal("", res2.Text);
            Assert.Equal(0, res2.Caret);
        }

        [Theory]
        [InlineData(true, false, "V", '\0', ClipboardShortcut.Paste)]
        [InlineData(true, false, "None", '\u0016', ClipboardShortcut.Paste)]
        [InlineData(true, false, "None", '\u043c', ClipboardShortcut.Paste)]
        [InlineData(true, false, "None", '\u041c', ClipboardShortcut.Paste)]
        [InlineData(false, true, "Insert", '\0', ClipboardShortcut.Paste)]
        [InlineData(true, false, "C", '\0', ClipboardShortcut.Copy)]
        [InlineData(true, false, "None", '\u0003', ClipboardShortcut.Copy)]
        [InlineData(true, false, "None", '\u0441', ClipboardShortcut.Copy)]
        [InlineData(true, false, "Insert", '\0', ClipboardShortcut.Copy)]
        [InlineData(true, false, "X", '\0', ClipboardShortcut.Cut)]
        [InlineData(true, false, "None", '\u0447', ClipboardShortcut.Cut)]
        [InlineData(false, true, "Delete", '\0', ClipboardShortcut.Cut)]
        [InlineData(true, false, "A", '\0', ClipboardShortcut.SelectAll)]
        [InlineData(true, false, "None", '\u0444', ClipboardShortcut.SelectAll)]
        [InlineData(false, false, "V", 'v', ClipboardShortcut.None)]
        public void ResolveShortcut_SupportsLatinCyrillicAndLegacyCombos(
            bool ctrl, bool shift, string keyName, char ch, ClipboardShortcut expected)
        {
            Assert.Equal(expected, ClipboardHelper.ResolveShortcut(ctrl, shift, keyName, ch));
        }
    }
}
