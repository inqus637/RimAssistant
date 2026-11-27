using RimAssistant.Tools;
using Xunit;

namespace RimAssistant.Tests
{
    public class WorkPriorityModeOpsTests
    {
        [Fact]
        public void ModeString_ReturnsExpectedValues()
        {
            Assert.Equal("on", WorkPriorityModeOps.ModeString(true));
            Assert.Equal("off", WorkPriorityModeOps.ModeString(false));
            Assert.Equal(WorkPriorityModeOps.ModeOn, WorkPriorityModeOps.ModeString(true));
            Assert.Equal(WorkPriorityModeOps.ModeOff, WorkPriorityModeOps.ModeString(false));
        }

        [Fact]
        public void TurnedOn_ReturnsTrueOnlyOnFalseToTrueTransition()
        {
            Assert.True(WorkPriorityModeOps.TurnedOn(false, true));
            Assert.False(WorkPriorityModeOps.TurnedOn(true, true));
            Assert.False(WorkPriorityModeOps.TurnedOn(false, false));
            Assert.False(WorkPriorityModeOps.TurnedOn(true, false));
        }

        [Fact]
        public void Describe_OffToOnTransition_SetsTurnedOnFlagAndNote()
        {
            var result = WorkPriorityModeOps.Describe(false, true);

            Assert.True(result.TurnedOnFlag);
            Assert.Equal("on", result.Mode);
            Assert.Equal(WorkPriorityModeOps.TurnedOnNote, result.Note);
        }

        [Fact]
        public void Describe_OtherTransitions_DoNotSetTurnedOnFlagOrNote()
        {
            var trueTrue = WorkPriorityModeOps.Describe(true, true);
            Assert.False(trueTrue.TurnedOnFlag);
            Assert.Equal("on", trueTrue.Mode);
            Assert.Null(trueTrue.Note);

            var falseFalse = WorkPriorityModeOps.Describe(false, false);
            Assert.False(falseFalse.TurnedOnFlag);
            Assert.Equal("off", falseFalse.Mode);
            Assert.Null(falseFalse.Note);

            var trueFalse = WorkPriorityModeOps.Describe(true, false);
            Assert.False(trueFalse.TurnedOnFlag);
            Assert.Equal("off", trueFalse.Mode);
            Assert.Null(trueFalse.Note);
        }

        [Fact]
        public void TurnedOnNote_ContainsRequiredPhrases_AndNoApiMention()
        {
            string note = WorkPriorityModeOps.TurnedOnNote;

            Assert.Contains("turned ON", note);
            Assert.Contains("priority 0", note);
            Assert.Contains("turn the priorities mode off", note);
            Assert.DoesNotContain("/api/", note);
        }
    }
}
