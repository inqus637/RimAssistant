using System;
using System.Collections.Generic;
using ModAgent.Models;
using RimAssistant.Agent;
using RimAssistant.Core;
using RimAssistant.Tools;
using Xunit;

namespace RimAssistant.Tests
{
    public class AutonomousModeOpsTests
    {
        [Fact]
        public void WorkingNotesOps_SetAppendClear_ValidatesLimitsAndActions()
        {
            Assert.True(WorkingNotesOps.TryApply("", "set", "Plan A: build beds", out string n1, out string err1), err1);
            Assert.Equal("Plan A: build beds", n1);

            Assert.True(WorkingNotesOps.TryApply(n1, "append", "- Next: equip bows", out string n2, out string err2), err2);
            Assert.Equal("Plan A: build beds\n- Next: equip bows", n2);

            Assert.True(WorkingNotesOps.TryApply(n2, "clear", null, out string n3, out string err3), err3);
            Assert.Equal(string.Empty, n3);

            string tooLong = new string('x', WorkingNotesOps.MaxNotesChars + 1);
            Assert.False(WorkingNotesOps.TryApply(n1, "set", tooLong, out string unchanged, out string lenErr));
            Assert.Contains("1200", lenErr);
            Assert.Equal(n1, unchanged);

            Assert.False(WorkingNotesOps.TryApply(new string('y', 1190), "append", "more than 10 chars", out _, out string appendErr));
            Assert.Contains("action='set'", appendErr);

            Assert.False(WorkingNotesOps.TryApply(n1, "bogus", "hi", out _, out string badAct));
            Assert.Contains("allowed: set, append, clear", badAct);
        }

        [Fact]
        public void LiveStateOps_Format_IncludesPrioritiesColonistsNotesAndGuidance()
        {
            var pi = new ColonyPriorityInput
            {
                Colonists = 2,
                DaysWorth = 4.2,
                FoodFarmCells = 44,
                RecommendedFarmCells = 44,
                OpenFarmingViable = true,
                HasCookTable = true,
                HasCookBill = true,
                CapableFighters = 2,
                ArmedCapable = 1,
                UnarmedCapable = 1,
                RangedArmed = 1,
                HuntingReady = true,
                LooseWeapons = 1,
                ForbiddenWeapons = 1,
                RoofedBeds = 2,
                MinMoodPct = 66
            };

            var snap = new LiveStateSnapshot
            {
                Day = 3.5,
                Season = "Spring",
                Hour = 11,
                OutdoorTempC = 16.5,
                TempDayC = 23.0,
                TempNightC = 10.0,
                Weather = "Clear",
                PriorityInput = pi,
                PriorityVerdict = ColonyPriorityOps.Evaluate(pi),
                Alerts = new List<string> { "Need defense" },
                AlertsTotal = 1,
                WoodLog = 200,
                Steel = 120,
                Blocks = 50,
                PowerOutputW = 600,
                PowerDrawW = 400,
                BatteryPct = 0.5,
                ResearchDef = "Electricity",
                ResearchPct = 0.4,
                Colonists = new List<LivePawnDigest>
                {
                    new LivePawnDigest { Id = 1, Name = "Alice", Health = 1.0, MoodPct = 70, Food = 0.8, Weapon = "Bow_Short", Job = "Sow" },
                    new LivePawnDigest { Id = 2, Name = "Bob", Health = 0.95, MoodPct = 66, Food = 0.6, Weapon = null, Job = "Haul" }
                },
                WorkingNotes = "- Room 2 is kitchen"
            };

            string text = LiveStateOps.Format(snap);

            Assert.Contains("[Colony Live State]", text);
            Assert.Contains("Priority: TOP=weapons", text);
            Assert.Contains("StopDoing: expand_farms", text);
            Assert.Contains("- id=1 Alice", text);
            Assert.Contains("eq=NONE", text);
            Assert.Contains("[Agent Working Notes]", text);
            Assert.Contains("- Room 2 is kitchen", text);
            Assert.Contains("[Monitoring Guidance]", text);
        }

        [Fact]
        public void ModAgent_TryDeterministicCompact_WithCompactionOptions_PreservesToolCallGroupBoundaries()
        {
            using var session = new ModAgent.AgentSession();
            session.History.Add(ChatMessage.User("[Auto-cycle] check"));
            session.History.Add(ChatMessage.Assistant(null, new List<ToolCall> { new ToolCall { Id = "c1", Function = new ToolCallFunction { Name = "place_blueprint", Arguments = "{}" } } }));
            session.History.Add(ChatMessage.Tool("c1", "place_blueprint", "{\"ok\":true}"));
            session.History.Add(ChatMessage.Assistant("Placed stove."));
            session.History.Add(ChatMessage.User("[Auto-cycle] next"));
            session.History.Add(ChatMessage.Assistant(null, new List<ToolCall> { new ToolCall { Id = "c2", Function = new ToolCallFunction { Name = "add_bill", Arguments = "{}" } } }));
            session.History.Add(ChatMessage.Tool("c2", "add_bill", "{\"bill_id\":9}"));
            session.History.Add(ChatMessage.Assistant("Added cooking bill."));

            var opts = LlmAdapter.CreateCompactionOptions(124000);
            Assert.True(opts.EnableDeterministicFallback);
            Assert.Equal("none", opts.SummarizationReasoningEffort);

            // preserveLastMessages: 2 lands on Tool(c2) at index 6; ModAgent aligns backward to Assistant(c2) at index 5 (keeping 3 messages).
            bool compacted = ModAgent.Compaction.ContextCompactor.TryDeterministicCompact(session, preserveLastMessages: 2, maxSummaryChars: opts.MaxFallbackSummaryChars);

            Assert.True(compacted);
            Assert.NotNull(session.Summary);
            Assert.Contains("place_blueprint", session.Summary);
            Assert.Contains("Placed stove.", session.Summary);
            // Must never leave an orphaned Tool message at index 0 of kept history
            Assert.NotEqual(ChatRole.Tool, session.History[0].Role);
            Assert.Equal(ChatRole.Assistant, session.History[0].Role);
            Assert.Equal(3, session.History.Count);
        }

        [Fact]
        public void AutonomousLoopOps_ShouldTriggerCycle_RespectsPauseBusyTicksWallAndErrors()
        {
            var ready = new AutonomousTriggerInput
            {
                Enabled = true,
                GamePaused = false,
                HasMap = true,
                AgentBusy = false,
                CycleStarting = false,
                CurrentTick = 1000,
                NextAllowedTick = 600,
                ElapsedWallMsSinceLastCycle = 3500,
                ConsecutiveErrors = 0
            };
            Assert.True(AutonomousLoopOps.ShouldTriggerCycle(ready));

            ready.GamePaused = true;
            Assert.False(AutonomousLoopOps.ShouldTriggerCycle(ready));
            ready.GamePaused = false;

            ready.AgentBusy = true;
            Assert.False(AutonomousLoopOps.ShouldTriggerCycle(ready));
            ready.AgentBusy = false;

            ready.CurrentTick = 500;
            Assert.False(AutonomousLoopOps.ShouldTriggerCycle(ready));
            ready.CurrentTick = 1000;

            ready.ElapsedWallMsSinceLastCycle = 1000;
            Assert.False(AutonomousLoopOps.ShouldTriggerCycle(ready));
            ready.ElapsedWallMsSinceLastCycle = 3500;

            ready.ConsecutiveErrors = AutonomousLoopOps.MaxConsecutiveErrors;
            Assert.False(AutonomousLoopOps.ShouldTriggerCycle(ready));

            Assert.Equal(1120, AutonomousLoopOps.ComputeNextAllowedTick(1000, urgent: true));
            Assert.Equal(1600, AutonomousLoopOps.ComputeNextAllowedTick(1000, urgent: false));
            Assert.Equal(AutonomousLoopOps.MaxIterationsPerCycle, AutonomousLoopOps.EffectiveCycleMaxIterations(0));
            Assert.Equal(6, AutonomousLoopOps.EffectiveCycleMaxIterations(6));
        }
    }
}
