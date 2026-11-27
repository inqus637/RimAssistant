using RimAssistant.UI;
using Xunit;

namespace RimAssistant.Tests
{
    public class ChatInputOpsTests
    {
        [Theory]
        [InlineData(true, false, false, true)]   // Enter without shift, not renaming -> Send
        [InlineData(true, true, false, false)]   // Shift + Enter -> Multiline newline, do not send
        [InlineData(true, false, true, false)]   // Enter while renaming -> Rename confirmation, do not send chat
        [InlineData(true, true, true, false)]    // Shift + Enter while renaming -> Do not send chat
        [InlineData(false, false, false, false)] // Non-Enter key -> Do not send
        [InlineData(false, true, false, false)]  // Non-Enter key with shift -> Do not send
        [InlineData(false, false, true, false)]  // Non-Enter key while renaming -> Do not send
        [InlineData(false, true, true, false)]   // Non-Enter key with shift while renaming -> Do not send
        public void ShouldSendOnKeyDown_AllCombinations_MatchExpected(
            bool isEnterOrKeypadEnter,
            bool shiftDown,
            bool renaming,
            bool expected)
        {
            bool actual = ChatInputOps.ShouldSendOnKeyDown(isEnterOrKeypadEnter, shiftDown, renaming);
            Assert.Equal(expected, actual);
        }

        [Fact]
        public void ShouldSendOnKeyDown_EnterWithoutShift_ReturnsTrue()
        {
            Assert.True(ChatInputOps.ShouldSendOnKeyDown(isEnterOrKeypadEnter: true, shiftDown: false, renaming: false));
        }

        [Fact]
        public void ShouldSendOnKeyDown_ShiftEnter_ReturnsFalse_PreservingMultilineInput()
        {
            Assert.False(ChatInputOps.ShouldSendOnKeyDown(isEnterOrKeypadEnter: true, shiftDown: true, renaming: false));
        }

        [Fact]
        public void ShouldSendOnKeyDown_RenamingWithEnter_ReturnsFalse()
        {
            Assert.False(ChatInputOps.ShouldSendOnKeyDown(isEnterOrKeypadEnter: true, shiftDown: false, renaming: true));
        }

        [Fact]
        public void ShouldSendOnKeyDown_NonEnterKey_ReturnsFalse()
        {
            Assert.False(ChatInputOps.ShouldSendOnKeyDown(isEnterOrKeypadEnter: false, shiftDown: false, renaming: false));
        }

        [Theory]
        [InlineData(true, true, true)]    // Banner requested and agent busy -> show banner
        [InlineData(true, false, false)]  // Banner requested but agent idle -> drop banner automatically
        [InlineData(false, true, false)]  // Banner not requested, agent busy -> do not show
        [InlineData(false, false, false)] // Banner not requested, agent idle -> do not show
        public void ShouldShowBusyBanner_AllCombinations_MatchExpected(
            bool bannerRequested,
            bool agentBusy,
            bool expected)
        {
            bool actual = ChatInputOps.ShouldShowBusyBanner(bannerRequested, agentBusy);
            Assert.Equal(expected, actual);
        }

        [Fact]
        public void ShouldShowBusyBanner_DropsBanner_WhenAgentBecomesIdle()
        {
            // When agent is busy and banner was requested
            Assert.True(ChatInputOps.ShouldShowBusyBanner(bannerRequested: true, agentBusy: true));

            // Once agent finishes and becomes idle, banner is immediately dropped
            Assert.False(ChatInputOps.ShouldShowBusyBanner(bannerRequested: true, agentBusy: false));
        }
    }
}
