using System;
using System.Linq;
using RimAssistant.Core;
using Xunit;

namespace RimAssistant.Tests
{
    public class AgentLogTests : IDisposable
    {
        public AgentLogTests()
        {
            AgentLog.Clear();
        }

        public void Dispose()
        {
            AgentLog.Clear();
        }

        [Fact]
        public void FillOverCapacity_CappedAtCapacity_OldestDropped()
        {
            AgentLog.Clear();

            // Insert capacity + 100 entries: the ring must keep exactly the newest `capacity` ones.
            int total = AgentLog.Capacity + 100;
            for (int i = 0; i < total; i++)
            {
                AgentLog.Info("test_kind", $"item_{i}");
            }

            var snapshot = AgentLog.Snapshot(total + 100);
            Assert.Equal(AgentLog.Capacity, snapshot.Count);

            // Oldest 100 dropped, so first entry is item_100
            Assert.Equal("item_100", snapshot.First().Detail);
            // Newest entry is the last written one
            Assert.Equal($"item_{total - 1}", snapshot.Last().Detail);
        }

        [Fact]
        public void Snapshot_PreservesChronologicalOrder()
        {
            AgentLog.Clear();

            AgentLog.Info("k1", "first");
            AgentLog.Info("k2", "second");
            AgentLog.Info("k3", "third");

            var snapshot = AgentLog.Snapshot(10);
            Assert.Equal(3, snapshot.Count);
            Assert.Equal("first", snapshot[0].Detail);
            Assert.Equal("second", snapshot[1].Detail);
            Assert.Equal("third", snapshot[2].Detail);
        }

        [Fact]
        public void Snapshot_LimitReturnsLastNEntries()
        {
            AgentLog.Clear();

            for (int i = 0; i < 20; i++)
            {
                AgentLog.Info("test_limit", $"entry_{i}");
            }

            var snapshot = AgentLog.Snapshot(5);
            Assert.Equal(5, snapshot.Count);
            Assert.Equal("entry_15", snapshot[0].Detail);
            Assert.Equal("entry_16", snapshot[1].Detail);
            Assert.Equal("entry_17", snapshot[2].Detail);
            Assert.Equal("entry_18", snapshot[3].Detail);
            Assert.Equal("entry_19", snapshot[4].Detail);
        }

        [Fact]
        public void Snapshot_LimitLessThanOrEqualToZero_DefaultsTo50()
        {
            AgentLog.Clear();

            for (int i = 0; i < 60; i++)
            {
                AgentLog.Info("test_default", $"entry_{i}");
            }

            var snapshotZero = AgentLog.Snapshot(0);
            Assert.Equal(50, snapshotZero.Count);
            Assert.Equal("entry_10", snapshotZero.First().Detail);
            Assert.Equal("entry_59", snapshotZero.Last().Detail);

            var snapshotNegative = AgentLog.Snapshot(-10);
            Assert.Equal(50, snapshotNegative.Count);
        }

        [Fact]
        public void Clear_EmptiesTheBuffer()
        {
            AgentLog.Clear();

            AgentLog.Info("k", "some log message");
            Assert.NotEmpty(AgentLog.Snapshot(10));

            AgentLog.Clear();
            Assert.Empty(AgentLog.Snapshot(10));
        }

        [Fact]
        public void ToolCall_And_Error_RecordExpectedFields()
        {
            AgentLog.Clear();

            AgentLog.ToolCall("chop_wood", "{\"radius\":10}", "ok", "Designated 5 trees");
            AgentLog.Error("llm_error", "Connection timeout");

            var snapshot = AgentLog.Snapshot(10);
            Assert.Equal(2, snapshot.Count);

            var toolEntry = snapshot[0];
            Assert.Equal("tool_call", toolEntry.Kind);
            Assert.Equal("chop_wood", toolEntry.Tool);
            Assert.Equal("{\"radius\":10}", toolEntry.Args);
            Assert.Equal("ok", toolEntry.Status);
            Assert.Equal("Designated 5 trees", toolEntry.Detail);

            var errorEntry = snapshot[1];
            Assert.Equal("llm_error", errorEntry.Kind);
            Assert.Equal("Connection timeout", errorEntry.Detail);
        }

        [Fact]
        public void ToolCall_CheatProperty_RecordsAndSerializesOnlyWhenTrue()
        {
            AgentLog.Clear();

            AgentLog.ToolCall("chop_wood", "{}", "ok", "chopped", cheat: null);
            AgentLog.ToolCall("spawn_thing", "{}", "ok", "spawned", cheat: true);

            var snapshot = AgentLog.Snapshot(10);
            Assert.Equal(2, snapshot.Count);

            Assert.Null(snapshot[0].Cheat);
            Assert.True(snapshot[1].Cheat);

            var resolver = new SnakeCaseContractResolver();
            var jsonSettings = new Newtonsoft.Json.JsonSerializerSettings
            {
                ContractResolver = resolver,
                Formatting = Newtonsoft.Json.Formatting.None
            };

            string jsonNormal = Newtonsoft.Json.JsonConvert.SerializeObject(snapshot[0], jsonSettings);
            string jsonCheat = Newtonsoft.Json.JsonConvert.SerializeObject(snapshot[1], jsonSettings);

            Assert.DoesNotContain("cheat", jsonNormal);
            Assert.Contains("\"cheat\":true", jsonCheat);
        }
    }
}
